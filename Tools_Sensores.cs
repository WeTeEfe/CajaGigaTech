using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using LHM = LibreHardwareMonitor.Hardware;

namespace CajaGigaTech
{
    // ============================================================ TEMPERATURAS Y PILA
    // Lee los sensores con LibreHardwareMonitorLib (MPL 2.0), que va dentro del .exe comprimida (ver compilar.ps1 y assets\sensores).
    // La CPU y la placa (ventiladores, pila) necesitan además el driver PawnIO: se instala solo si el técnico acepta y se puede quitar.

    // Las DLL incrustadas se cargan cuando .NET las pide. Llamar a Init() ANTES de tocar SensorEngine.
    static class SensorLibs
    {
        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(); static bool ready;
        public static void Init()
        {
            lock (loaded) { if (ready) return; ready = true; }
            AppDomain.CurrentDomain.AssemblyResolve += delegate (object s, ResolveEventArgs e)
            {
                string name = new AssemblyName(e.Name).Name;
                lock (loaded)
                {
                    Assembly a; if (loaded.TryGetValue(name, out a)) return a;
                    using (var r = typeof(SensorLibs).Assembly.GetManifestResourceStream("sensor_" + name + ".dll.gz"))
                    {
                        if (r == null) return null;
                        using (var z = new GZipStream(r, CompressionMode.Decompress)) using (var m = new MemoryStream()) { z.CopyTo(m); a = Assembly.Load(m.ToArray()); }
                    }
                    loaded[name] = a; return a;
                }
            };
        }
    }

    class SensorRow
    {
        public string Sec, Name, Unit, Text; public double Value, Max; public bool Generic, Alert;      // Text = valor ya escrito (sin máximo)
        public string Now { get { return Text ?? Value.ToString("0") + " " + Unit; } }
        public string Top { get { return Text != null ? "" : "máx. " + Max.ToString("0"); } }
    }
    class GpuTemp { public string Name; public double Value, Max; public double? Load, Mem, MemTotal, Mhz; }

    // Ventilador parado: giraba mientras se miraba, ahora marca 0 RPM en 3 lecturas seguidas y lo que enfría está caliente.
    // Con el equipo frío no se avisa (muchos se detienen a propósito). Uno que nunca giró no se distingue de un conector vacío.
    class FanWatch
    {
        readonly Dictionary<string, int> zeros = new Dictionary<string, int>();
        public bool Seen(string id, double rpm)
        {
            if (rpm >= 200) zeros[id] = 0; else if (zeros.ContainsKey(id)) zeros[id] = rpm <= 0 ? zeros[id] + 1 : 0;
            return zeros.ContainsKey(id);
        }
        public bool Stopped(string id, bool hot) { int n; return hot && zeros.TryGetValue(id, out n) && n >= 3; }
    }

    // Foto de los sensores en un momento
    class SensorSnap
    {
        public string CpuName = "", Error = "";
        public double? Cpu, CpuMax, CpuLoad, CpuWatts, CpuMhz, CpuLimit, Battery; public bool CpuFromBoard; public int Hidden;
        public List<GpuTemp> Gpus = new List<GpuTemp>(); public List<SensorRow> Rows = new List<SensorRow>(); public List<string> Stopped = new List<string>();
        public ClockJumps Jumps; public Bateria Laptop;      // Laptop = null si el equipo no tiene batería

        // 0 bien, 1 atención, 2 mal, 3 sin dato
        public static int CpuLevel(double t) { return t >= 95 ? 2 : t >= 85 ? 1 : 0; }
        public static int GpuLevel(double t) { return t >= 90 ? 2 : t >= 84 ? 1 : 0; }
        public static int BatLevel(double v) { return v < 2.7 ? 2 : v < 2.9 ? 1 : 0; }
        public static string BatText(double v) { return v < 2.7 ? "agotada: hay que cambiarla" : v < 2.9 ? "por agotarse: cámbiala pronto" : "bien"; }

        public List<Item> ToItems()
        {
            const string S = "Temperaturas y pila"; var r = new List<Item>();
            r.Add(new Item(S, "Procesador", Cpu.HasValue ? Cpu.Value.ToString("0") + " °C  (máx. " + CpuMax.Value.ToString("0") + " °C)" + (CpuFromBoard ? "  según la placa" : "") : PawnIo.Ready ? "sin lectura" : "sin lectura: falta el driver PawnIO"));
            foreach (var g in Gpus) r.Add(new Item(S, g.Name, g.Value.ToString("0") + " °C  (máx. " + g.Max.ToString("0") + " °C)"));
            r.Add(new Item(S, "Pila de la placa (CMOS)", Battery.HasValue ? Battery.Value.ToString("0.00") + " V  (" + BatText(Battery.Value) + ")" : PawnIo.Ready ? "este equipo no informa el voltaje" : "sin lectura: falta el driver PawnIO"));
            if (Jumps != null) r.Add(new Item(S, "Saltos de fecha del reloj", Jumps.Text()));
            if (Laptop != null) r.Add(new Item(S, "Batería de la laptop", Laptop.Text()));
            foreach (var x in Rows) r.Add(new Item(x.Sec, x.Name, x.Now + (x.Top != "" ? "  (" + x.Top + ")" : "") + (x.Alert ? "  ⚠ parado" : "")));
            return r;
        }
    }

    // Única clase que toca la librería (así, si no carga, el resto de la Caja no se entera)
    class SensorEngine : IDisposable
    {
        LHM.Computer pc; readonly FanWatch fans = new FanWatch();
        // La librería guarda datos comunes a todo el programa y los libera al cerrar: con dos ventanas leyendo a la vez, la primera
        // que cerrara dejaba a la otra sin ellos. Por eso se cuenta cuántas hay y solo la última cierra de verdad.
        static readonly object gate = new object(); static int alive;
        public static bool OthersOpen { get { lock (gate) return alive > 0; } }
        public static volatile SensorSnap Last;        // lo último que leyó la ventana abierta: lo reutiliza el Informe completo

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Open(bool cpuOnly = false, bool memory = false)
        {
            // Sin PawnIO no se abren CPU ni placa: no darían lectura
            bool drv = PawnIo.Ready;
            var c = new LHM.Computer { IsGpuEnabled = !cpuOnly && !memory, IsCpuEnabled = drv && !memory, IsMotherboardEnabled = drv && !cpuOnly && !memory, IsMemoryEnabled = drv && memory };
            lock (gate) { c.Open(); pc = c; alive++; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Close()
        {
            lock (gate)
            {
                if (pc == null) return; alive--;
                try { if (alive == 0) pc.Close(); else pc.IsCpuEnabled = pc.IsGpuEnabled = pc.IsMotherboardEnabled = pc.IsMemoryEnabled = false; } catch { }
                pc = null;
            }
        }
        public void Dispose() { Close(); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void ResetMax() { lock (gate) if (pc != null) foreach (var h in All()) foreach (var s in h.Sensors) s.ResetMax(); }

        IEnumerable<LHM.IHardware> All()
        {
            foreach (var h in pc.Hardware) { yield return h; foreach (var s in h.SubHardware) yield return s; }
        }

        static bool Temp(double v) { return v >= 10 && v <= 105; }       // fuera de esto es una entrada sin sensor conectado

        // Tiempos de cada módulo de RAM leídos de su chip (SPD): parte del módulo -> «CL16-18-18-39 a 2666 MHz»
        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<KeyValuePair<string, string>> Ram()
        {
            var r = new List<KeyValuePair<string, string>>();
            using (var e = new SensorEngine())
            {
                e.Open(false, true);
                lock (gate) foreach (var h in e.pc.Hardware)
                {
                    h.Update(); var t = h.Sensors.Where(s => s.SensorType.ToString() == "Timing" && s.Value.HasValue).ToList();
                    Func<string, double> v = delegate (string n) { var s = t.FirstOrDefault(x => x.Name.StartsWith(n + " ") || x.Name == n); return s == null ? 0 : s.Value.Value; };
                    string txt = RamText(v("tCKAVGmin"), v("tAA"), v("tRCD"), v("tRP"), v("tRAS")); if (txt != "") r.Add(new KeyValuePair<string, string>(h.Name, txt));
                }
            }
            return r;
        }
        static readonly int[] Jedec = { 800, 1066, 1333, 1600, 1866, 2133, 2400, 2666, 2933, 3200, 3600, 4000, 4400, 4800, 5200, 5600, 6000, 6400, 7200, 8000 };
        // De nanosegundos a ciclos de reloj, redondeando hacia arriba como pide JEDEC
        public static string RamText(double tck, params double[] ns)
        {
            if (tck <= 0.1 || ns.Any(x => x <= 0)) return "";
            return "CL" + string.Join("-", ns.Select(x => Math.Ceiling(x / tck - 0.03).ToString("0")).ToArray()) + " a " + Jedec.OrderBy(x => Math.Abs(x - 2000 / tck)).First() + " MHz";
        }
        static volatile List<KeyValuePair<string, string>> ram;
        public static void RamTimings(List<HwMod> mods)
        {
            if (mods.Count == 0 || !PawnIo.Ready) return;
            // Tarda unos segundos y mientras tanto nadie más puede leer: no se hace si otra ventana vigila las temperaturas. Se lee una vez por sesión
            var l = ram; if (l == null) { if (OthersOpen) return; SensorLibs.Init(); l = Ram(); if (l.Count > 0) ram = l; }
            foreach (var x in l) foreach (var m in mods) { string p = (m.Part ?? "").Trim(); if (p.Length > 3 && x.Key.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) m.Timing = x.Value; }
        }

        public SensorSnap Read() { lock (gate) return ReadAll(); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        SensorSnap ReadAll()
        {
            var r = new SensorSnap(); SensorRow boardCpu = null; var fanRows = new List<object[]>();      // fila, id, temperatura de su gráfica (null = de la placa)
            foreach (var h in All())
            {
                try { h.Update(); } catch { continue; }
                bool cpu = h.HardwareType == LHM.HardwareType.Cpu, gpu = h.HardwareType.ToString().StartsWith("Gpu"), board = !cpu && !gpu;
                string sec = (cpu ? "Procesador · " : gpu ? "Gráfica · " : "Placa · ") + h.Name;
                var temps = new List<SensorRow>(); var extra = new List<SensorRow>(); var gt = new GpuTemp { Name = h.Name }; int fan0 = fanRows.Count; var clocks = new List<double>(); string dName = null; double dist = 0;
                foreach (var s in h.Sensors)
                {
                    if (!s.Value.HasValue || float.IsNaN(s.Value.Value) || float.IsInfinity(s.Value.Value)) continue;
                    double v = s.Value.Value, mx = s.Max.HasValue ? s.Max.Value : v; string n = s.Name;
                    if (s.SensorType == LHM.SensorType.Temperature)
                    {
                        int di = n.IndexOf(" Distance", StringComparison.OrdinalIgnoreCase);
                        if (di >= 0) { if (dName == null) { dName = n.Substring(0, di); dist = v; } continue; }
                        if (cpu || gpu ? v < 5 || v > 125 : !Temp(v)) { r.Hidden++; continue; }
                        if (board && mx > 105) mx = v;                    // un pico imposible no cuenta como máximo
                        temps.Add(new SensorRow { Sec = sec, Name = n, Unit = "°C", Value = v, Max = mx, Generic = Regex.IsMatch(n, @"^Temperature\s*#?\d*$") });
                    }
                    else if (s.SensorType == LHM.SensorType.Fan && v >= 0 && v < 20000)
                    {
                        string id = s.Identifier.ToString(); bool seen = fans.Seen(id, v); if (v == 0 && !seen) continue;      // 0 desde el principio: conector vacío
                        var fr = new SensorRow { Sec = "Ventiladores", Name = (gpu ? "Gráfica: " : "") + Regex.Replace(n, @"^Fan\s*#?(\d+)$", "Ventilador $1"), Unit = "RPM", Value = v, Max = mx }; r.Rows.Add(fr); fanRows.Add(new object[] { fr, id, null });
                    }
                    else if (gpu && s.SensorType == LHM.SensorType.Load && n == "GPU Core") { gt.Load = v; extra.Add(new SensorRow { Sec = sec, Name = "Uso", Unit = "%", Value = v, Max = mx }); }
                    else if (gpu && s.SensorType == LHM.SensorType.Clock && n == "GPU Core" && v > 0) { gt.Mhz = v; extra.Add(new SensorRow { Sec = sec, Name = "Velocidad", Unit = "MHz", Value = v, Max = mx }); }
                    else if (gpu && s.SensorType == LHM.SensorType.Power && (n == "GPU Package" || n == "GPU Power") && v > 0) extra.Add(new SensorRow { Sec = sec, Name = "Consumo", Unit = "W", Value = v, Max = mx });
                    else if (gpu && s.SensorType == LHM.SensorType.SmallData && n == "GPU Memory Used") gt.Mem = v;
                    else if (gpu && s.SensorType == LHM.SensorType.SmallData && n == "GPU Memory Total" && v > 0) gt.MemTotal = v;
                    else if (board && s.SensorType == LHM.SensorType.Voltage && Regex.IsMatch(n, @"CMOS|\bV?BAT(TERY)?\b", RegexOptions.IgnoreCase) && v > 0.2 && v < 3.8)
                        r.Battery = v;
                    else if (cpu && s.SensorType == LHM.SensorType.Load && n == "CPU Total") r.CpuLoad = v;
                    else if (cpu && s.SensorType == LHM.SensorType.Power && (n == "CPU Package" || n == "Package") && v > 0) r.CpuWatts = v;
                    else if (cpu && s.SensorType == LHM.SensorType.Clock && n.Contains("Core") && v > 100) clocks.Add(v);
                }
                if (cpu)
                {
                    if (r.CpuName == "") r.CpuName = h.Name;
                    var best = temps.FirstOrDefault(x => x.Name.Contains("Package")) ?? temps.FirstOrDefault(x => x.Name.Contains("Tctl") || x.Name.Contains("Tdie")) ?? temps.OrderByDescending(x => x.Value).FirstOrDefault();
                    var dt = temps.FirstOrDefault(x => x.Name == dName); if (dt != null) r.CpuLimit = Math.Round(dt.Value + dist);      // límite propio del procesador (TjMax)
                    if (clocks.Count > 0) r.CpuMhz = clocks.Average();
                    if (best != null && (!r.Cpu.HasValue || best.Value > r.Cpu.Value)) { r.Cpu = best.Value; r.CpuMax = best.Max; }
                }
                else if (gpu)
                {
                    var best = temps.FirstOrDefault(x => x.Name == "GPU Core") ?? temps.FirstOrDefault();
                    if (best != null) { gt.Value = best.Value; gt.Max = best.Max; r.Gpus.Add(gt); for (int i = fan0; i < fanRows.Count; i++) fanRows[i][2] = best.Value; }
                    if (gt.Mem.HasValue && gt.MemTotal.HasValue) extra.Add(new SensorRow { Sec = sec, Name = "Memoria de video ocupada", Text = gt.Mem.Value.ToString("0") + " de " + gt.MemTotal.Value.ToString("0") + " MB  (" + (gt.Mem.Value / gt.MemTotal.Value * 100).ToString("0") + " %)" });
                }
                else if (boardCpu == null) boardCpu = temps.FirstOrDefault(x => x.Name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase));
                foreach (var t in temps) if (t.Generic) t.Name = "Sensor " + Regex.Match(t.Name, @"\d*$").Value + " (sin identificar)";
                r.Rows.AddRange(temps); if (temps.Count > 0) r.Rows.AddRange(extra);
            }
            if (!r.Cpu.HasValue && boardCpu != null) { r.Cpu = boardCpu.Value; r.CpuMax = boardCpu.Max; r.CpuFromBoard = true; }
            foreach (var f in fanRows)
            {
                bool hot = f[2] != null ? (double)f[2] >= 75 : r.Cpu.HasValue && r.Cpu.Value >= 70; var row = (SensorRow)f[0];
                if (fans.Stopped((string)f[1], hot)) { row.Alert = true; r.Stopped.Add(row.Name); }
            }
            r.Rows = r.Rows.OrderBy(x => x.Sec.StartsWith("Proc") ? 0 : x.Sec.StartsWith("Gr") ? 1 : x.Sec.StartsWith("Vent") ? 2 : 3).ToList();
            return r;
        }

        // Lectura única para el Informe completo (no instala nada)
        public static List<Item> Collect()
        {
            var l = Last; if (l != null) return l.ToItems();
            SensorLibs.Init(); return Once();
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<Item> Once()
        {
            using (var e = new SensorEngine()) { e.Open(); e.Read(); Thread.Sleep(600); var s = e.Read(); s.Jumps = ClockJumps.Read(); s.Laptop = Bateria.Read(); return s.ToItems(); }
        }
    }

    // Saltos grandes de fecha hacia adelante: con la pila agotada el reloj arranca atrasado y Windows lo corrige por internet.
    // Es un indicio (también lo deja quien corrige la fecha a mano), no una medición.
    class ClockJumps
    {
        public int Count; public DateTime Last; public bool Failed;
        public string Text()
        {
            if (Failed) return "no se pudo leer el registro de Windows";
            return Count == 0 ? "ninguno en 6 meses" : Count + (Count == 1 ? " salto" : " saltos") + " de más de un día en 6 meses (el último, " + Last.ToString("dd/MM/yyyy") + ")";
        }
        public static ClockJumps Read()
        {
            var r = new ClockJumps();
            try
            {
                var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and (EventID=1)]]") { ReverseDirection = true };
                using (var rd = new EventLogReader(q))
                    for (int i = 0; i < 5000; i++)
                        using (var ev = rd.ReadEvent())
                        {
                            if (ev == null) break;
                            var p = ev.Properties; if (p.Count < 2 || !(p[0].Value is DateTime) || !(p[1].Value is DateTime)) continue;
                            DateTime now = (DateTime)p[0].Value, old = (DateTime)p[1].Value;
                            // Motivo 1 = lo cambió un programa o servicio; al volver de una suspensión es otro motivo y no cuenta
                            bool known = p.Count > 2 && p[2].Value is uint;
                            if (known && (uint)p[2].Value != 1) continue;
                            if ((now - old).TotalDays < (known ? 1 : 30) || now < DateTime.UtcNow.AddMonths(-6) || now > DateTime.UtcNow.AddDays(1)) continue;
                            r.Count++; if (now > r.Last) r.Last = now;
                        }
                r.Last = r.Last.ToLocalTime();
            }
            catch { r.Failed = true; }
            return r;
        }
    }

    // Batería de la laptop: capacidad actual frente a la de fábrica (informe de powercfg, igual que Recolectar Diagnóstico)
    class Bateria
    {
        public double Design, Full; public int Cycles;
        public double? Health { get { return Design > 0 && Full > 0 ? Math.Min(100, Full / Design * 100) : (double?)null; } }
        public static int Level(double h) { return h < 50 ? 2 : h < 75 ? 1 : 0; }
        public static string Word(double h) { return h < 50 ? "muy gastada" : h < 75 ? "gastada" : "bien"; }
        public string State()
        {
            var p = SystemInformation.PowerStatus; string c = p.BatteryLifePercent <= 1 ? "carga " + (p.BatteryLifePercent * 100).ToString("0") + " %" : "";
            return c + ((p.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0 ? ", cargando" : p.PowerLineStatus == PowerLineStatus.Online ? ", con cargador" : ", sin cargador");
        }
        public string Text()
        {
            return (Health.HasValue ? "conserva el " + Health.Value.ToString("0") + " % de su capacidad de fábrica (" + Word(Health.Value) + "; " + (Full / 1000).ToString("0.0") + " de " + (Design / 1000).ToString("0.0") + " Wh)" : "no informa su desgaste")
                + (Cycles > 0 ? "  ·  " + Cycles + " ciclos" : "") + "  ·  " + State();
        }
        public static Bateria Read()
        {
            try
            {
                var st = SystemInformation.PowerStatus.BatteryChargeStatus;
                if (st == BatteryChargeStatus.NoSystemBattery || st == BatteryChargeStatus.Unknown) return null;
                string f = Path.Combine(Path.GetTempPath(), "bat_" + Guid.NewGuid().ToString("N") + ".xml");
                try { Sys.Run("powercfg.exe", "/batteryreport /xml /output \"" + f + "\"", null, 30000, false); return File.Exists(f) ? Parse(File.ReadAllText(f)) : new Bateria(); }
                finally { try { File.Delete(f); } catch { } }
            }
            catch { return null; }
        }
        // Con dos baterías se suman las capacidades
        public static Bateria Parse(string xml)
        {
            var b = new Bateria(); var x = new System.Xml.XmlDocument { XmlResolver = null }; x.LoadXml(xml);
            foreach (System.Xml.XmlNode n in x.SelectNodes("//*[local-name()='Battery'][*[local-name()='DesignCapacity']]"))
            {
                Func<string, double> g = delegate (string t) { var e = n.SelectSingleNode("*[local-name()='" + t + "']"); double v; return e != null && double.TryParse(e.InnerText, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; };
                b.Design += g("DesignCapacity"); b.Full += g("FullChargeCapacity"); b.Cycles = Math.Max(b.Cycles, (int)g("CycleCount"));
            }
            return b;
        }
    }

    // Guarda las lecturas en un .csv (se abre con Excel). Cada línea se escribe al disco al momento: si el equipo se apaga de golpe, queda la última lectura
    class SensorLog : IDisposable
    {
        readonly FileStream f; readonly string sep = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator; public int Count; public readonly string Path;
        public SensorLog(string path)
        {
            Path = path; f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read); var bom = Encoding.UTF8.GetPreamble(); f.Write(bom, 0, bom.Length);
            Line("Fecha", "Procesador °C", "Uso %", "MHz", "Vatios", "Gráfica °C", "Gráfica uso %", "Memoria de video MB", "Pila V", "Ventiladores RPM");
        }
        void Line(params string[] c) { var b = Encoding.UTF8.GetBytes(string.Join(sep, c) + "\r\n"); f.Write(b, 0, b.Length); f.Flush(true); }
        static string N(double? v, string fmt) { return v.HasValue ? v.Value.ToString(fmt) : ""; }
        public void Add(SensorSnap s)
        {
            var g = s.Gpus.OrderByDescending(x => x.Value).FirstOrDefault();
            Line(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), N(s.Cpu, "0"), N(s.CpuLoad, "0"), N(s.CpuMhz, "0"), N(s.CpuWatts, "0.0"), N(g == null ? null : (double?)g.Value, "0"), N(g == null ? null : g.Load, "0"), N(g == null ? null : g.Mem, "0"), N(s.Battery, "0.00"),
                string.Join(" / ", s.Rows.Where(x => x.Unit == "RPM").Select(x => x.Value.ToString("0")).ToArray())); Count++;
        }
        public void Dispose() { f.Dispose(); }
    }

    // Driver PawnIO (firmado, GPL): se baja el instalador oficial, versión fija y con el SHA-256 comprobado
    static class PawnIo
    {
        const string Ver = "2.2.0", Url = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe",
            Sha = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032", Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

        static string Reg(string value)
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view)) using (var k = b.OpenSubKey(Key)) if (k != null) return Convert.ToString(k.GetValue(value)); } catch { }
            return null;
        }
        public static bool Installed { get { return Reg("DisplayVersion") != null; } }
        public static bool Ready { get { Version v; return Version.TryParse(Reg("DisplayVersion") ?? "", out v) && v.Major >= 2; } }
        // PawnIO pide Windows 10 o superior de 64 bits
        public static bool Supported
        {
            get
            {
                if (!Environment.Is64BitOperatingSystem) return false;
                try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) return k.GetValue("CurrentMajorVersionNumber") != null; }
                catch { return false; }
            }
        }

        static bool HashOk(Stream s) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant() == Sha; }
        static bool FileOk(string f) { try { using (var s = File.OpenRead(f)) return HashOk(s); } catch { return false; } }

        // Devuelve null si quedó instalado; si no, qué pasó
        public static string Install(out bool reboot)
        {
            reboot = false; string tmp = null;
            try
            {
                string kit = PostFormatCache(), cached = Path.Combine(kit, @"_PawnIO\PawnIO_setup.exe"), file = cached;
                if (!FileOk(cached))
                {
                    tmp = Path.Combine(Path.GetTempPath(), "CajaPawnIO_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp); file = Path.Combine(tmp, "PawnIO_setup.exe");
                    System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;     // TLS 1.2
                    try { using (var wc = new System.Net.WebClient()) wc.DownloadFile(Url, file); }
                    catch (Exception ex) { return "No se pudo descargar PawnIO: " + ex.Message; }
                }
                int code;
                using (var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))     // abierto mientras se instala: nadie lo cambia después de comprobarlo
                {
                    if (!HashOk(hold)) return "El instalador de PawnIO no coincide con el oficial. No se ejecutó.";
                    code = Sys.Run(file, "-install -silent", null, 180000, false);
                }
                if (file != cached && Directory.Exists(kit)) try { Directory.CreateDirectory(Path.GetDirectoryName(cached)); File.Copy(file, cached, true); } catch { }   // para usarlo sin internet
                reboot = code == 3010;
                return Ready ? null : "El instalador de PawnIO terminó con el código " + code + ".";
            }
            catch (Exception ex) { return ex.Message; }
            finally { if (tmp != null) try { Directory.Delete(tmp, true); } catch { } }
        }
        static string PostFormatCache() { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "KitCache"); }

        public static string Uninstall()
        {
            var m = Regex.Match(Reg("UninstallString") ?? "", "^\"([^\"]+)\"");
            if (!m.Success || !File.Exists(m.Groups[1].Value)) return "No se encontró el desinstalador de PawnIO.";
            int code = Sys.Run(m.Groups[1].Value, "-uninstall -silent", null, 180000, false);
            for (int i = 0; i < 20 && Installed; i++) Thread.Sleep(250);
            return Installed ? "El desinstalador de PawnIO terminó con el código " + code + "." : null;
        }
    }

    // Mosaicos arriba (procesador, gráfica, pila) y debajo todas las lecturas
    class SensorView : Control
    {
        readonly Func<int, int> Sc; SensorSnap d;
        static readonly Color Soft = Color.FromArgb(104, 112, 106), Border = Color.FromArgb(201, 209, 203), Sep = Color.FromArgb(228, 233, 229);
        static readonly Color[] Fg = { Color.FromArgb(18, 118, 8), Color.FromArgb(158, 92, 0), Color.FromArgb(180, 35, 30), Color.FromArgb(104, 112, 106) };
        readonly Font fCap = new Font("Segoe UI", 8f, FontStyle.Bold), fBig = Brand.Sub(24f), fSub = Brand.Body(9f), fRow = Brand.Body(9.5f), fSec = new Font("Segoe UI Semibold", 10f);
        readonly StringFormat line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center },
            right = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };

        public SensorView(Func<int, int> sc)
        {
            Sc = sc; BackColor = Brand.Bg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void Dispose(bool disposing) { if (disposing) foreach (var f in new[] { fCap, fBig, fSub, fRow, fSec }) f.Dispose(); base.Dispose(disposing); }
        public void Set(SensorSnap s) { d = s; Fit(); Invalidate(); }
        public void Fit() { int h = Build(null); if (Height != h) Height = h; }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; e.Graphics.Clear(Brand.Bg); Build(e.Graphics);
        }
        void T(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, StringFormat sf) { using (var b = new SolidBrush(c)) g.DrawString(s ?? "", f, b, new RectangleF(x, y, w, h), sf); }
        void Box(Graphics g, float x, float y, float w, float h) { using (var p = VerdictBanner.Round(new RectangleF(x, y, w, h), Sc(14))) using (var pen = new Pen(Border)) { g.FillPath(Brushes.White, p); g.DrawPath(pen, p); } }

        // título, valor, detalle, nivel
        List<object[]> Tiles()
        {
            var l = new List<object[]>(); string no = PawnIo.Ready ? "este equipo no la informa" : PawnIo.Supported ? "falta el driver PawnIO" : "necesita Windows 10 u 11 de 64 bits";
            if (d.Cpu.HasValue) l.Add(new object[] { "PROCESADOR", d.Cpu.Value.ToString("0") + " °C", "máx. " + d.CpuMax.Value.ToString("0") + " °C" + (d.CpuLoad.HasValue ? "  ·  uso " + d.CpuLoad.Value.ToString("0") + " %" : "") + (d.CpuFromBoard ? "  ·  según la placa" : ""), SensorSnap.CpuLevel(d.Cpu.Value) });
            else l.Add(new object[] { "PROCESADOR", "—", no, 3 });
            foreach (var x in d.Gpus.Take(2)) l.Add(new object[] { x.Name.ToUpperInvariant(), x.Value.ToString("0") + " °C", "máx. " + x.Max.ToString("0") + " °C" + (x.Load.HasValue ? "  ·  uso " + x.Load.Value.ToString("0") + " %" : ""), SensorSnap.GpuLevel(x.Value) });
            bool jumps = d.Jumps != null && d.Jumps.Count > 0;
            if (d.Battery.HasValue) l.Add(new object[] { "PILA DE LA PLACA", d.Battery.Value.ToString("0.00") + " V", SensorSnap.BatText(d.Battery.Value), SensorSnap.BatLevel(d.Battery.Value) });
            else l.Add(new object[] { "PILA DE LA PLACA", jumps ? "¿Agotada?" : "—", jumps ? "el reloj perdió la fecha " + (d.Jumps.Count == 1 ? "1 vez" : d.Jumps.Count + " veces") : no, jumps ? 1 : 3 });
            if (d.Laptop != null)
            {
                var h = d.Laptop.Health; string det = (h.HasValue ? Bateria.Word(h.Value) + "  ·  " : "") + (d.Laptop.Cycles > 0 ? d.Laptop.Cycles + " ciclos  ·  " : "") + d.Laptop.State();
                l.Add(new object[] { "BATERÍA (CAPACIDAD QUE CONSERVA)", h.HasValue ? h.Value.ToString("0") + " %" : "—", det, h.HasValue ? Bateria.Level(h.Value) : 3 });
            }
            return l;
        }

        int Build(Graphics g)
        {
            int y = Sc(4); if (d == null) return Sc(40);
            // hasta 3 mosaicos por fila; con 4 (laptop con gráfica), dos filas de 2
            var tiles = Tiles(); int gap = Sc(10), n = tiles.Count, per = n == 4 ? 2 : Math.Min(3, n), tw = (Width - gap * (per - 1)) / per, th = Sc(108), y0 = y;
            if (g != null) for (int i = 0; i < n; i++)
            {
                int x = i % per * (tw + gap), lv = (int)tiles[i][3]; y = y0 + i / per * (th + gap); Box(g, x, y, tw - 1, th);
                using (var b = new SolidBrush(Fg[lv])) g.FillRectangle(b, x + 1, y + Sc(16), Sc(4), th - Sc(32));
                T(g, (string)tiles[i][0], fCap, Soft, x + Sc(18), y + Sc(10), tw - Sc(26), Sc(20), line);
                T(g, (string)tiles[i][1], fBig, lv == 0 ? Brand.Dark : Fg[lv], x + Sc(16), y + Sc(31), tw - Sc(24), Sc(42), line);
                T(g, (string)tiles[i][2], fSub, Fg[lv], x + Sc(18), y + Sc(76), tw - Sc(26), Sc(20), line);
            }
            y = y0 + (n + per - 1) / per * (th + gap);

            // tarjetas en dos columnas (una si la ventana es angosta): cada una va a la columna más corta
            int rh = Sc(25), pad = Sc(16), cols = Width >= Sc(700) ? 2 : 1, cw = (Width - gap * (cols - 1)) / cols; var colY = new int[cols]; for (int c = 0; c < cols; c++) colY[c] = y;
            foreach (var sec in d.Rows.GroupBy(r => r.Sec))
            {
                int c = Array.IndexOf(colY, colY.Min()), cx = c * (cw + gap), cy = colY[c], x = cx + pad, w = cw - 2 * pad; var rows = sec.ToList(); int h = Sc(38) + rows.Count * rh + Sc(10);
                if (g != null)
                {
                    Box(g, cx, cy, cw - 1, h); T(g, sec.Key, fSec, Brand.Primary, x, cy + Sc(8), w, Sc(24), line);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        int ry = cy + Sc(36) + i * rh; var r = rows[i];
                        using (var p = new Pen(Sep)) g.DrawLine(p, x, ry, x + w, ry);
                        Color c1 = r.Alert ? Fg[2] : Brand.Dark;
                        T(g, r.Name + (r.Alert ? "  ·  parado" : ""), fRow, r.Generic ? Soft : c1, x, ry, w - Sc(190), rh, line);
                        if (r.Text != null) { T(g, r.Text, fRow, c1, x + w - Sc(200), ry, Sc(200), rh, right); continue; }
                        T(g, r.Now, fRow, c1, x + w - Sc(190), ry, Sc(95), rh, right);
                        T(g, r.Top, fSub, Soft, x + w - Sc(90), ry, Sc(90), rh, right);
                    }
                }
                colY[c] += h + gap;
            }
            y = colY.Max();
            var notes = new List<string>();
            if (d.Hidden > 0) notes.Add(d.Hidden == 1 ? "Se ocultó 1 lectura imposible (entrada de la placa sin sensor conectado)." : "Se ocultaron " + d.Hidden + " lecturas imposibles (entradas de la placa sin sensor conectado).");
            if (d.Jumps != null) notes.Add("Saltos de fecha del reloj: " + d.Jumps.Text() + ". Si hay varios, suele ser la pila.");
            notes.Add("Lectura de sensores: LibreHardwareMonitor (licencia MPL 2.0).");
            foreach (string s in notes) { if (g != null) T(g, s, fSub, Soft, Sc(4), y, Width - Sc(8), Sc(20), line); y += Sc(20); }
            return y + Sc(6);
        }
    }

    class SensorForm : ToolBase
    {
        readonly VerdictBanner banner; readonly SensorView view; readonly Panel host; readonly Label st; readonly Button bDrv, bReset, bCopy, bRec;
        readonly AutoResetEvent wake = new AutoResetEvent(false); readonly object lk = new object(); Func<string> job; Action<string> jobDone;     // instalar / quitar PawnIO: lo hace el hilo lector, con los sensores cerrados
        SensorLog rec; readonly object recLk = new object(); volatile bool stop, reset; bool installedNow, working, closeAsked; SensorSnap snap;

        public SensorForm() : base("Temperaturas y pila", "Procesador, gráfica, ventiladores, pila y batería, en vivo", 960, 720)
        {
            banner = new VerdictBanner(Sc); banner.Busy("Leyendo sensores…", "Buscando los sensores del equipo", "");
            view = new SensorView(Sc) { Location = new Point(Sc(14), 0) };
            host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Brand.Bg }; host.Controls.Add(view);
            host.Resize += delegate { FitView(); };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bCopy = Btn("Copiar informe", false, 130); bReset = Btn("Reiniciar máximos", false, 150); bRec = Btn("Grabar registro", false, 140); bDrv = Btn("", true, 190); bDrv.Visible = false;
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bDrv, bRec, bReset, bCopy, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bCopy, bReset, bRec, bDrv }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar, banner); place(); MinimumSize = new Size(Sc(860), Sc(420));
            new ToolTip().SetToolTip(bRec, "Guarda las lecturas cada 2 segundos en un archivo para Excel, mientras esta ventana siga abierta.\nSirve para equipos que se apagan o se ponen lentos de vez en cuando.");

            bRec.Click += delegate { if (rec == null) StartRec(); else StopRec(null); };
            bReset.Click += delegate { reset = true; wake.Set(); };
            bCopy.Click += delegate { if (snap != null) try { Clipboard.SetText(ReportRender.Plain("Temperaturas y pila", snap.ToItems())); st.Text = "Informe copiado"; } catch { } };
            bDrv.Click += delegate { if (PawnIo.Ready) AskRemove(); else AskInstall(); };
            Shown += delegate { DrvButton(); new Thread(Loop) { IsBackground = true }.Start(); };
            FormClosing += OnClosingAsk;
            FormClosed += delegate { stop = true; wake.Set(); lock (recLk) if (rec != null) { rec.Dispose(); rec = null; } };
        }

        void StartRec()
        {
            using (var d = new SaveFileDialog { Filter = "Excel (CSV)|*.csv", FileName = "Temperaturas_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { lock (recLk) rec = new SensorLog(d.FileName); bRec.Text = "Detener registro"; wake.Set(); }
                catch (Exception ex) { GigaBox.Show(this, ex.Message, "No se pudo crear el registro", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }
        void StopRec(string error)
        {
            string path; int n; lock (recLk) { if (rec == null) return; path = rec.Path; n = rec.Count; try { rec.Dispose(); } catch { } rec = null; }
            bRec.Text = "Grabar registro";
            if (error != null) GigaBox.Show(this, "Se detuvo el registro: " + error + "\n\nLo grabado está en:\n" + path, "Registro detenido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else GigaBox.Show(this, n + " lecturas guardadas en:\n" + path, "Registro guardado", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void FitView() { view.Width = Math.Max(Sc(420), host.ClientSize.Width - Sc(28)); view.Fit(); }
        void DrvButton()
        {
            bool r = PawnIo.Ready; bDrv.Visible = r || PawnIo.Supported; bDrv.Enabled = !working;
            bDrv.Text = r ? "Quitar driver PawnIO" : PawnIo.Installed ? "Actualizar driver PawnIO" : "Instalar driver PawnIO";
            bDrv.BackColor = r ? Brand.Panel : Brand.Primary; bDrv.ForeColor = r ? Brand.Dark : Color.White;      // instalar destaca; quitar, no
            bDrv.FlatAppearance.BorderSize = r ? 1 : 0; bDrv.FlatAppearance.BorderColor = Color.FromArgb(190, 190, 190); bDrv.FlatAppearance.MouseOverBackColor = r ? Color.FromArgb(228, 232, 229) : Brand.PrimaryHover;
        }

        void Queue(string title, string text, Func<string> work, Action<string> done)
        {
            working = true; DrvButton(); banner.Busy(title, text, ""); Brand.Busy(this, 1);
            lock (lk) { job = work; jobDone = done; } wake.Set();
        }
        void AskInstall()
        {
            if (GigaBox.Show(this, "Para leer el procesador, los ventiladores y la pila hace falta PawnIO, un driver firmado de código abierto.\n\nSe descargará el instalador oficial (3,3 MB) y se instalará en este equipo. Al cerrar esta ventana podrás quitarlo.\n\n¿Instalar PawnIO?",
                "Driver de sensores", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            bool had = PawnIo.Installed, reboot = false;
            Queue("Instalando PawnIO…", "Descargando y comprobando el instalador oficial", delegate { return PawnIo.Install(out reboot); }, delegate (string err)
            {
                if (err != null) GigaBox.Show(this, err, "No se instaló PawnIO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else { installedNow = !had; if (reboot) GigaBox.Show(this, "PawnIO quedó instalado, pero Windows pide reiniciar para que funcione.", "Falta reiniciar", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            });
        }
        void AskRemove()
        {
            string t = installedNow ? "¿Quitar PawnIO de este equipo?" : "PawnIO ya estaba en este equipo. Otros programas (FanControl, LibreHardwareMonitor…) pueden necesitarlo.\n\n¿Quitarlo de todos modos?";
            if (GigaBox.Show(this, t, "Quitar driver PawnIO", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes) Remove(null);
        }
        void Remove(Action after)
        {
            Queue("Quitando PawnIO…", "Desinstalando el driver de sensores", PawnIo.Uninstall, delegate (string err)
            {
                if (err == null) installedNow = false; else GigaBox.Show(this, err, "No se pudo quitar PawnIO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (after != null) after();
            });
        }
        // Si PawnIO se puso en esta sesión, al cerrar se ofrece dejar el equipo como estaba
        void OnClosingAsk(object s, FormClosingEventArgs e)
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            if (working) { e.Cancel = true; return; }
            if (!installedNow || closeAsked) return;
            closeAsked = true;
            if (GigaBox.Show(this, "Se instaló el driver PawnIO para leer los sensores.\n\n¿Quitarlo antes de cerrar?", "Quitar driver PawnIO", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            e.Cancel = true; Remove(delegate { Close(); });
        }

        void Loop() { try { SensorLibs.Init(); Poll(); } catch (Exception ex) { Fail(ex); } }
        void Fail(Exception ex) { UI(delegate { working = false; bDrv.Enabled = bReset.Enabled = bRec.Enabled = false; banner.Set(new Verdict(0, "Sin datos", "No se pudieron leer los sensores", ex.Message, "", "")); }); }

        // Todo lo que toca los sensores pasa en este hilo
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Poll()
        {
            var jumps = ClockJumps.Read(); var bat = Bateria.Read();
            using (var en = new SensorEngine())
            {
                try
                {
                    en.Open(); bool first = true;
                    while (!stop)
                    {
                        Func<string> w; Action<string> dn; lock (lk) { w = job; dn = jobDone; job = null; jobDone = null; }
                        if (w != null)
                        {
                            en.Close(); string err; try { err = SensorEngine.OthersOpen ? "Otra ventana de la Caja está leyendo los sensores. Ciérrala y vuelve a intentarlo." : w(); } catch (Exception ex) { err = ex.Message; }
                            en.Open(); first = true;
                            UI(delegate { working = false; Brand.Busy(this, -1); DrvButton(); dn(err); });
                        }
                        if (reset) { reset = false; en.ResetMax(); }
                        var s = en.Read(); if (first) { first = false; Thread.Sleep(500); s = en.Read(); }
                        s.Jumps = jumps; s.Laptop = bat;
                        lock (recLk) if (rec != null) try { rec.Add(s); } catch (Exception ex) { string m = ex.Message; UI(delegate { StopRec(m); }); }
                        SensorEngine.Last = s; UI(delegate { Pintar(s); });
                        wake.WaitOne(2000);
                    }
                }
                finally { SensorEngine.Last = null; }
            }
        }

        void Pintar(SensorSnap s)
        {
            if (working) return;
            bool firstTime = snap == null; snap = s; view.Set(s); if (firstTime) FitView(); banner.Set(Judge(s)); st.Text = "En vivo · " + DateTime.Now.ToString("HH:mm:ss") + (rec != null ? "  ·  grabando (" + rec.Count + ")" : "");
            if (firstTime) GrowToFit(view.Height - host.ClientSize.Height);
        }

        public static Verdict Judge(SensorSnap s)
        {
            const string Q = "¿Todo bien?"; const string Heat = "Si se mantiene así, revisa polvo, ventilador y pasta térmica", Coin = "La pila de casi todas las placas es una CR2032 de 3 V";
            var p = new List<object[]>();      // nivel, título, detalle, consejo (en orden de importancia)
            if (s.Cpu.HasValue) { int l = SensorSnap.CpuLevel(s.Cpu.Value); p.Add(new object[] { l, l == 2 ? "Muy caliente" : "Caliente", "procesador a " + s.Cpu.Value.ToString("0") + " °C", Heat }); }
            foreach (var g in s.Gpus) { int l = SensorSnap.GpuLevel(g.Value); p.Add(new object[] { l, l == 2 ? "Muy caliente" : "Caliente", "gráfica a " + g.Value.ToString("0") + " °C", Heat }); }
            if (s.Stopped.Count > 0) p.Insert(0, new object[] { 2, "Ventilador parado", "dejó de girar: " + string.Join(", ", s.Stopped.ToArray()), "Apaga el equipo y revisa el ventilador y su cable antes de seguir usándolo" });
            if (s.Battery.HasValue) { int l = SensorSnap.BatLevel(s.Battery.Value); p.Add(new object[] { l, l == 2 ? "Pila agotada" : "Revisar la pila", "pila en " + s.Battery.Value.ToString("0.00") + " V", Coin }); }
            else if (s.Jumps != null && s.Jumps.Count > 0) p.Add(new object[] { 1, "Revisar la pila", "el reloj perdió la fecha: posible pila agotada", Coin });
            if (s.Laptop != null && s.Laptop.Health.HasValue) { int l = Bateria.Level(s.Laptop.Health.Value); p.Add(new object[] { l, "Batería gastada", "la batería conserva el " + s.Laptop.Health.Value.ToString("0") + " % de su capacidad", "Dura menos que de fábrica: conviene cambiarla si el cliente la usa sin cargador" }); }
            p = p.Where(x => (int)x[0] > 0).OrderByDescending(x => (int)x[0]).ToList();
            if (p.Count > 0)
            {
                string todo = string.Join("  ·  ", p.Select(x => (string)x[2]).ToArray()); bool bad = (int)p[0][0] == 2;
                return new Verdict(bad ? 3 : 2, (string)p[0][1], char.ToUpper(todo[0]) + todo.Substring(1), (string)p[0][3], Q, bad ? "NO" : "REVISAR");
            }
            if (!s.Cpu.HasValue)
                return new Verdict(0, "Lectura parcial", PawnIo.Ready ? "Este equipo no informa la temperatura del procesador" : PawnIo.Supported ? "Falta el driver para leer el procesador y la pila" : "Este Windows no admite el driver de sensores",
                    !PawnIo.Ready && PawnIo.Supported ? "Pulsa «Instalar driver PawnIO»: se puede quitar al terminar" : "", "", "");
            return new Verdict(1, "Todo normal", "Procesador a " + s.Cpu.Value.ToString("0") + " °C" + (s.Battery.HasValue ? "  ·  pila en " + s.Battery.Value.ToString("0.00") + " V" : ""), s.CpuName, Q, "SÍ");
        }
    }
}
