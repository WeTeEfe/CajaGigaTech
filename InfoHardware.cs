using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    class Item { public string Sec, Label, Value; public Item(string s, string l, string v) { Sec = s; Label = l; Value = v; } }

    // ------------------------------------------------------------ datos del equipo (estructurados)
    class HwCpu
    {
        public string Name = "", Socket = "", Cores = "", Threads = ""; public ulong Mhz;
        public bool Amd, Hv; public int Virt;      // 0 = activada, 1 = desactivada en BIOS, 2 = no soportada
        public int Slat = -1;                      // -1 = sin dato, 0 = no, 1 = si
        public string Tec { get { return Amd ? "AMD-V (SVM)" : "Intel VT-x"; } }
        public string BiosOption { get { return Amd ? "\"SVM Mode\"" : "\"Intel Virtualization Technology\""; } }
        public string VirtText()
        {
            if (Virt == 0) return "ACTIVADA en BIOS" + (Hv ? "  (Windows ya usa el hipervisor: Hyper-V / WSL2 / Sandbox)" : "");
            if (Virt == 2) return "El procesador no la soporta";
            return "DESACTIVADA en BIOS  (actívala: " + BiosOption + ")";
        }
        public string ShortName()
        {
            string s = Regex.Replace(Name, @"\((R|TM|C)\)", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"@.*$", "");
            s = Regex.Replace(s, @"\b(CPU|Processor|\d+-Core)\b", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }
    class HwMod
{
    public string Loc = "", Type = "", Form = "", Maker = "", Part = "", Timing = ""; public ulong Bytes, Mhz;
    public int Fix;   // 0 = no se puede saber, 1 = reemplazable (módulo en ranura), 2 = soldada a la placa
    public string FixText { get { return Fix == 2 ? "Soldada" : Fix == 1 ? "Reemplazable" : ""; } }
    public string FixLong { get { return Fix == 2 ? "Soldada a la placa (no se puede cambiar)" : Fix == 1 ? "Reemplazable (módulo en ranura)" : "No determinado"; } }
}
    class HwGpu
{
    public string Name = "", Driver = "", Chip = "", Board = ""; public ulong Bytes;   // Chip = fabricante del chip (NVIDIA/AMD/Intel), Board = marca de la tarjeta o placa
    public string Brands { get { return string.Join(" · ", new[] { Chip, Board != "" ? "tarjeta " + Board : "" }.Where(x => x != "").ToArray()); } }
}
    class HwDisk { public string Name = "", Media = "", Bus = ""; public ulong Bytes; }

    class HwInfo
    {
        public string BoardMaker = "", BoardModel = "", BoardVer = "", BoardSerial = "";
        public string SysMaker = "", SysModel = "", Sku = "";
        public string BiosMaker = "", BiosVer = "", BiosDate = "", SysSerial = "";
        public bool Uefi;
        public List<HwCpu> Cpus = new List<HwCpu>();
        public int Slots; public ulong RamBytes, RamMaxBytes; public string Channel = ""; public int ChannelKind;   // 0 = bien, 1 = aviso, 2 = sin dato
        public List<HwMod> Mods = new List<HwMod>();
        public List<HwGpu> Gpus = new List<HwGpu>();
        public List<HwDisk> Disks = new List<HwDisk>();
        public string OsName = "", OsVer = "", OsArch = "", Machine = "";

        public bool Branded { get { return !Collector.IsGeneric(SysMaker) || !Collector.IsGeneric(SysModel); } }

        // Lista plana seccion / etiqueta / valor: la usan Copiar, Guardar .txt y el Informe completo
        public List<Item> ToItems()
        {
            var r = new List<Item>();
            Action<string, string, string> add = delegate (string s, string l, string v) { if (!string.IsNullOrWhiteSpace(v)) r.Add(new Item(s, l, v.Trim())); };

            const string PB = "Placa base y BIOS";
            add(PB, "Fabricante de la placa", BoardMaker);
            add(PB, "Modelo de la placa", BoardModel);
            add(PB, "Revisión", BoardVer);
            add(PB, "N° de serie placa", BoardSerial);
            if (Branded) { add(PB, "Equipo (fabricante)", SysMaker); add(PB, "Equipo (modelo)", SysModel); }
            add(PB, "Producto / SKU", Sku);
            add(PB, "Fabricante BIOS", BiosMaker);
            add(PB, "Versión de BIOS", BiosVer);
            add(PB, "Fecha de BIOS", BiosDate);
            add(PB, "N° de serie equipo", SysSerial);
            add(PB, "Modo de arranque", Uefi ? "UEFI" : "BIOS heredado (Legacy)");

            const string CP = "Procesador";
            foreach (var c in Cpus)
            {
                add(CP, "Modelo", c.Name);
                add(CP, "Socket", c.Socket);
                add(CP, "Núcleos / hilos", c.Cores + " / " + c.Threads);
                add(CP, "Velocidad máx.", c.Mhz > 0 ? c.Mhz + " MHz" : "");
                add(CP, "Virtualización " + c.Tec, c.VirtText());
                if (c.Slat >= 0) add(CP, "     SLAT (necesario p/ Hyper-V)", c.Slat == 1 ? "Sí" : "No");
            }

            const string RM = "Memoria RAM";
            add(RM, "Slots totales", Slots > 0 ? Slots.ToString() : "");
            add(RM, "Slots ocupados", Mods.Count.ToString());
            if (Slots > 0) add(RM, "Slots libres", Math.Max(0, Slots - Mods.Count).ToString());
            add(RM, "Capacidad instalada", Collector.Gb(RamBytes));
            if (RamMaxBytes > 0) add(RM, "Capacidad máxima soportada", Collector.Gb(RamMaxBytes));
            add(RM, "Modo de canal", Channel);
            int i = 0;
            foreach (var m in Mods)
            {
                i++;
                add(RM, "Módulo " + i + " (" + m.Loc + ")", Collector.Gb(m.Bytes) + (m.Type != "" ? "  " + m.Type : "") + (m.Form != "" ? "  " + m.Form : "") + (m.Mhz > 0 ? "  " + m.Mhz + " MHz" : ""));
                add(RM, "     tipo de montaje", m.FixLong);
                add(RM, "     tiempos del módulo", m.Timing);
                add(RM, "     fabricante / parte", (m.Maker + " " + m.Part).Trim());
            }

            const string GP = "Gráficos";
            foreach (var g in Gpus)
            {
                add(GP, "Adaptador", g.Name + (g.Bytes > 0 ? "  (" + Collector.Gb(g.Bytes) + ")" : ""));
                add(GP, "     marca", g.Brands);
                add(GP, "     controlador", g.Driver);
            }

            const string DK = "Almacenamiento";
            foreach (var d in Disks) add(DK, d.Name, Collector.Gb(d.Bytes) + (d.Media != "" ? "  " + d.Media : "") + (d.Bus != "" ? "  " + d.Bus : ""));

            const string OS = "Sistema operativo";
            add(OS, "Sistema", OsName);
            if (OsVer != "") add(OS, "Versión / compilación", OsVer + " (" + OsArch + ")");
            add(OS, "Nombre del equipo", Machine);
            return r;
        }
    }

    static class Collector
    {
        static readonly string[] Generic = { "system manufacturer", "system product name", "to be filled", "default string", "o.e.m", "not applicable", "none", "unknown", "system version", "serial number", "0123456789" };
        public static bool IsGeneric(string s) { s = (s ?? "").Trim().ToLowerInvariant(); return s == "" || Generic.Any(g => s.Contains(g)); }

        static List<ManagementObject> Q(string cls, string scope = null)
        {
            var l = new List<ManagementObject>();
            try
            {
                var s = scope == null ? new ManagementObjectSearcher("SELECT * FROM " + cls) : new ManagementObjectSearcher(scope, "SELECT * FROM " + cls);
                foreach (ManagementObject m in s.Get()) l.Add(m);
            }
            catch { }
            return l;
        }
        static string S(ManagementBaseObject m, string p)
        {
            try { object o = m[p]; return o == null ? "" : o.ToString().Trim(); } catch { return ""; }
        }
        static ulong U(ManagementBaseObject m, string p)
        {
            try { object o = m[p]; return o == null ? 0 : Convert.ToUInt64(o); } catch { return 0; }
        }
        public static string Gb(ulong bytes)
        {
            double g = bytes / 1073741824.0;
            return g >= 100 ? Math.Round(g).ToString("0") + " GB" : g.ToString("0.#") + " GB";
        }

        static string MemType(ulong t)
        {
            switch (t)
            {
                case 20: return "DDR"; case 21: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4"; case 34: return "DDR5";
                case 27: return "LPDDR"; case 28: return "LPDDR2"; case 29: return "LPDDR3"; case 30: return "LPDDR4"; case 35: return "LPDDR5";
                default: return "";
            }
        }
        static string PnpHex(string pnp, string key)
        {
            var m = Regex.Match(pnp ?? "", key + "([0-9A-Fa-f]+)"); return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
        }
        // ID de fabricante PCI -> nombre (los que no están en la lista no se muestran)
        static string Vendor(string id)
        {
            switch ((id ?? "").ToUpperInvariant())
            {
                case "10DE": return "NVIDIA"; case "1002": case "1022": return "AMD"; case "8086": return "Intel";
                case "1043": return "ASUS"; case "1462": return "MSI"; case "1458": return "Gigabyte"; case "3842": return "EVGA";
                case "19DA": return "Zotac"; case "1569": return "Palit"; case "10B0": return "Gainward"; case "1682": return "XFX";
                case "1DA2": return "Sapphire"; case "148C": return "PowerColor"; case "1787": return "HIS"; case "7377": return "Colorful";
                case "1B4C": return "KFA2 / Galax"; case "196E": return "PNY"; case "107D": return "Leadtek";
                case "103C": return "HP"; case "1028": return "Dell"; case "17AA": return "Lenovo"; case "1025": return "Acer";
                case "144D": return "Samsung"; case "1179": return "Toshiba"; case "104D": return "Sony"; case "1414": return "Microsoft";
                case "1849": return "ASRock"; case "1565": return "Biostar"; case "15BD": return "DFI";
                case "1558": return "Clevo"; case "1854": return "LG"; case "19E5": return "Huawei"; case "1297": return "Shuttle";
                default: return "";
            }
        }
        // Soldada o en ranura: Windows no lo dice, se deduce de lo que declara la BIOS (SMBIOS)
        static int Fijacion(ulong form, ulong smType, string loc)
        {
            if (smType >= 27 && smType != 34 && smType <= 35 && smType != 31 && smType != 32 && smType != 33) return 2;   // LPDDR / LPDDR2-5: casi siempre soldada
            if (form == 8 || form == 12 || form == 13) return 1;                                                         // DIMM, SO-DIMM, Micro-DIMM
            if (form == 9 || form == 14 || form == 16 || form == 17 || form == 18 || form == 21 || form == 22 || form == 23) return 2;   // chips: TSOP, SMD, QFP, SOIC, BGA...
            if (Regex.IsMatch(loc ?? "", @"on-?board|solder|memory ?down|soldad", RegexOptions.IgnoreCase)) return 2;
            if (Regex.IsMatch(loc ?? "", @"DIMM|slot", RegexOptions.IgnoreCase)) return 1;
            return 0;
        }
        static string Form(ulong f) { return f == 8 ? "DIMM" : f == 12 ? "SO-DIMM" : f == 13 ? "Micro-DIMM" : f == 0 || f == 2 ? "" : "Tipo " + f; }

        public static string BoardMaker = "", BoardModel = "", SysMaker = "", SysModel = "", BiosVer = "";

        public static List<Item> Collect() { var h = Read(); try { SensorEngine.RamTimings(h.Mods); } catch { } return h.ToItems(); }

        public static HwInfo Read()
        {
            var h = new HwInfo();

            // ---- Placa base y BIOS
            var bb = Q("Win32_BaseBoard").FirstOrDefault();
            if (bb != null)
            {
                h.BoardMaker = BoardMaker = S(bb, "Manufacturer"); h.BoardModel = BoardModel = S(bb, "Product");
                h.BoardVer = S(bb, "Version"); h.BoardSerial = S(bb, "SerialNumber");
            }
            var cs = Q("Win32_ComputerSystem").FirstOrDefault();
            if (cs != null) { h.SysMaker = SysMaker = S(cs, "Manufacturer"); h.SysModel = SysModel = S(cs, "Model"); }
            var csp = Q("Win32_ComputerSystemProduct").FirstOrDefault();
            if (csp != null && !IsGeneric(S(csp, "Name")) && S(csp, "Name") != SysModel) h.Sku = S(csp, "Name");
            var bios = Q("Win32_BIOS").FirstOrDefault();
            if (bios != null)
            {
                h.BiosVer = BiosVer = S(bios, "SMBIOSBIOSVersion");
                h.BiosMaker = S(bios, "Manufacturer");
                try { h.BiosDate = ManagementDateTimeConverter.ToDateTime(S(bios, "ReleaseDate")).ToString("dd/MM/yyyy"); } catch { }
                h.SysSerial = IsGeneric(S(bios, "SerialNumber")) ? "" : S(bios, "SerialNumber");
            }
            h.Uefi = IsUefi();

            // ---- Procesador
            bool hv = false;
            try { hv = cs != null && cs["HypervisorPresent"] != null && Convert.ToBoolean(cs["HypervisorPresent"]); } catch { }
            foreach (var c in Q("Win32_Processor"))
            {
                var p = new HwCpu();
                p.Name = Regex1(S(c, "Name")); p.Socket = S(c, "SocketDesignation");
                p.Cores = S(c, "NumberOfCores"); p.Threads = S(c, "NumberOfLogicalProcessors"); p.Mhz = U(c, "MaxClockSpeed");
                // Virtualizacion: Intel VT-x o AMD-V (SVM)
                p.Amd = (S(c, "Manufacturer") + S(c, "Name")).IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0;
                p.Hv = hv;
                bool fw = false; try { fw = c["VirtualizationFirmwareEnabled"] != null && Convert.ToBoolean(c["VirtualizationFirmwareEnabled"]); } catch { }
                bool soporta = true; try { if (c["VMMonitorModeExtensions"] != null) soporta = Convert.ToBoolean(c["VMMonitorModeExtensions"]); } catch { }
                p.Virt = (hv || fw) ? 0 : !soporta ? 2 : 1;
                try { if (c["SecondLevelAddressTranslationExtensions"] != null) p.Slat = (hv || Convert.ToBoolean(c["SecondLevelAddressTranslationExtensions"])) ? 1 : 0; } catch { }
                h.Cpus.Add(p);
            }

            // ---- Memoria
            ulong maxKb = 0;
            foreach (var a in Q("Win32_PhysicalMemoryArray"))
            {
                ulong use = U(a, "Use");
                if (use != 0 && use != 3) continue;              // solo memoria de sistema
                h.Slots += (int)U(a, "MemoryDevices");
                ulong ex = U(a, "MaxCapacityEx"), mx = U(a, "MaxCapacity");
                maxKb += (mx == 0x80000000UL && ex > 0) ? ex : mx;
            }
            h.RamMaxBytes = maxKb * 1024;
            var mods = Q("Win32_PhysicalMemory");
            foreach (var m in mods) h.RamBytes += U(m, "Capacity");
            h.Channel = ChannelMode(mods, out h.ChannelKind);
            foreach (var m in mods.OrderBy(x => S(x, "DeviceLocator")))
            {
                var d = new HwMod();
                d.Bytes = U(m, "Capacity");
                d.Mhz = U(m, "ConfiguredClockSpeed") > 0 ? U(m, "ConfiguredClockSpeed") : U(m, "Speed");
                d.Type = MemType(U(m, "SMBIOSMemoryType")); d.Form = Form(U(m, "FormFactor"));
                d.Loc = S(m, "DeviceLocator"); if (d.Loc == "") d.Loc = S(m, "BankLabel");
                d.Fix = Fijacion(U(m, "FormFactor"), U(m, "SMBIOSMemoryType"), d.Loc + " " + S(m, "BankLabel"));
                d.Maker = S(m, "Manufacturer"); d.Part = S(m, "PartNumber");
                h.Mods.Add(d);
            }

            // ---- Gráficos
            foreach (var g in Q("Win32_VideoController"))
            {
                var v = new HwGpu { Name = S(g, "Name"), Driver = S(g, "DriverVersion") };
                string pnp = S(g, "PNPDeviceID"), ven = PnpHex(pnp, "VEN_"), sub = PnpHex(pnp, "SUBSYS_");
                v.Chip = Vendor(ven);
                if (v.Chip == "") { string ac = S(g, "AdapterCompatibility"); if (!ac.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) v.Chip = ac; }
                if (sub.Length == 8) v.Board = Vendor(sub.Substring(4, 4));      // SUBSYS = ID del dispositivo (4) + ID del fabricante de la tarjeta (4)
                if (string.Equals(v.Board, v.Chip, StringComparison.OrdinalIgnoreCase)) v.Board = "";
                v.Bytes = VramReg(v.Name);                       // AdapterRAM de WMI es de 32 bits: se queda en 4 GB
                if (v.Bytes == 0) v.Bytes = U(g, "AdapterRAM");
                if (v.Name != "") h.Gpus.Add(v);
            }

            // ---- Almacenamiento
            foreach (var d in Q("MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage").OrderBy(x => S(x, "FriendlyName")))
            {
                if (S(d, "FriendlyName") == "") continue;
                h.Disks.Add(new HwDisk
                {
                    Name = S(d, "FriendlyName"), Bytes = U(d, "Size"),
                    Media = S(d, "MediaType") == "4" ? "SSD" : S(d, "MediaType") == "3" ? "HDD" : "",
                    Bus = S(d, "BusType") == "17" ? "NVMe" : S(d, "BusType") == "11" ? "SATA" : S(d, "BusType") == "7" ? "USB" : ""
                });
            }
            if (h.Disks.Count == 0)
                foreach (var d in Q("Win32_DiskDrive")) if (S(d, "Model") != "") h.Disks.Add(new HwDisk { Name = S(d, "Model"), Bytes = U(d, "Size") });

            // ---- Sistema operativo
            var o = Q("Win32_OperatingSystem").FirstOrDefault();
            if (o != null) { h.OsName = S(o, "Caption"); h.OsVer = S(o, "Version"); h.OsArch = S(o, "OSArchitecture"); }
            h.Machine = Environment.MachineName;
            return h;
        }

        // Memoria de video real (64 bits) que el driver deja en el registro
        static ulong VramReg(string name)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (k == null) return 0;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        try
                        {
                            using (var s = k.OpenSubKey(sub))
                            {
                                if (s == null || !string.Equals(Convert.ToString(s.GetValue("DriverDesc")), name, StringComparison.OrdinalIgnoreCase)) continue;
                                object q = s.GetValue("HardwareInformation.qwMemorySize");
                                var b = q as byte[];
                                if (b != null) { if (b.Length >= 8) return BitConverter.ToUInt64(b, 0); }
                                else if (q != null) return Convert.ToUInt64(q);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return 0;
        }

        // Canal de un modulo segun el nombre de su ranura (ChannelA-DIMM2, DIMM_B1, A1_DIMM0, Controller0-ChannelB...)
        static string ChannelOf(ManagementBaseObject m)
        {
            string loc = S(m, "DeviceLocator") + " | " + S(m, "BankLabel");
            var rx = Regex.Match(loc, @"(Controller\s*\d+)?[\s_\-]*Channel\s*([A-D0-9])", RegexOptions.IgnoreCase);
            if (rx.Success) return rx.Groups[1].Value.ToUpperInvariant() + rx.Groups[2].Value.ToUpperInvariant();
            rx = Regex.Match(loc, @"DIMM[\s_\-]*([A-D])\d", RegexOptions.IgnoreCase);
            if (rx.Success) return rx.Groups[1].Value.ToUpperInvariant();
            rx = Regex.Match(loc, @"(^|[\s_\-])([A-D])\d?[\s_\-]*DIMM", RegexOptions.IgnoreCase);
            if (rx.Success) return rx.Groups[2].Value.ToUpperInvariant();
            return null;
        }

        static string ChannelMode(List<ManagementObject> mods, out int kind)
        {
            kind = 2;
            if (mods.Count == 0) return "";
            kind = 1;
            if (mods.Count == 1) return "Single channel (un solo módulo)";
            var cap = new Dictionary<string, ulong>();
            foreach (var m in mods)
            {
                string c = ChannelOf(m);
                if (c == null) { kind = 2; return "No se pudo determinar (la BIOS no informa el canal de cada ranura)"; }
                ulong v; cap.TryGetValue(c, out v); cap[c] = v + U(m, "Capacity");
            }
            int n = cap.Count;
            if (n == 1) return "Single channel (los " + mods.Count + " módulos están en el mismo canal)";
            string[] names = { "", "", "Dual channel", "Triple channel", "Quad channel" };
            string nm = n < names.Length ? names[n] : n + " canales";
            bool iguales = cap.Values.Distinct().Count() == 1;
            var vel = mods.Select(x => U(x, "ConfiguredClockSpeed") > 0 ? U(x, "ConfiguredClockSpeed") : U(x, "Speed")).Distinct().Count();
            if (iguales) { kind = 0; return nm + " ACTIVO" + (vel > 1 ? "  (velocidades distintas: corren a la menor)" : ""); }
            return nm + " parcial / asimétrico (canales con capacidad distinta)";
        }

        static string Regex1(string s) { return Regex.Replace(s ?? "", @"\s+", " ").Trim(); }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern uint GetFirmwareEnvironmentVariable(string name, string guid, IntPtr buf, uint size);
        public static bool IsUefi()
        {
            try
            {
                GetFirmwareEnvironmentVariable("", "{00000000-0000-0000-0000-000000000000}", IntPtr.Zero, 0);
                return System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 1;   // 1 = ERROR_INVALID_FUNCTION (BIOS heredado)
            }
            catch { return false; }
        }

        // Texto de busqueda para encontrar el BIOS: equipo de marca -> su modelo; si no, la placa
        public static string BiosQuery()
        {
            string q;
            if (!IsGeneric(SysModel) && !IsGeneric(SysMaker)) q = SysMaker + " " + SysModel;
            else q = BoardMaker + " " + BoardModel;
            return q.Trim();
        }
    }

    // ------------------------------------------------------------ panel visual: resumen arriba y tarjetas por seccion
    class HwView : Control
    {
        class Row { public string Label, Value, Note, Copy; public int Pill; public Row(string l, string v, int pill = 0, string note = null) { Label = l; Value = v; Pill = pill; Note = note; } }
        class Dev { public string Title = "", Sub = "", Right = ""; public string[] Chips = new string[0]; }
        class Card { public string Glyph, Title; public int Col; public Func<Graphics, bool, int, int, int, int> Body; }
        class Hit { public Rectangle R; public string Value; }

        static readonly Color CardBg = Color.White, Border = Color.FromArgb(201, 209, 203), Sep = Color.FromArgb(228, 233, 229),
            LabelC = Color.FromArgb(104, 112, 106), Soft = Color.FromArgb(128, 136, 130), HoverC = Color.FromArgb(232, 244, 230);
        // etiquetas de estado: 1 bien, 2 aviso, 3 mal, 4 neutro
        static readonly Color[] PillBg = { Color.Empty, Color.FromArgb(222, 243, 219), Color.FromArgb(255, 237, 203), Color.FromArgb(252, 224, 222), Color.FromArgb(229, 234, 230) };
        static readonly Color[] PillFg = { Color.Empty, Color.FromArgb(18, 118, 8), Color.FromArgb(158, 92, 0), Color.FromArgb(180, 35, 30), Color.FromArgb(78, 86, 80) };

        readonly Func<int, int> Sc;
        HwInfo info; List<Card> cards = new List<Card>(); string[][] tiles = new string[0][];
        List<Hit> hits = new List<Hit>(); int hover = -1; int contentH;
        VScrollBar sb;
        Font fCap, fBig, fSub, fTitle, fLab, fVal, fSmall, fIcon, fIconBig, fPill, fSlot;
        StringFormat sfWrap = new StringFormat(), sfLine = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter },
            sfCenter = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter },
            sfRight = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far };
        public Action<string> Copied;

        public HwView(Func<int, int> sc)
        {
            Sc = sc;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Brand.Bg;
            fCap = new Font("Segoe UI", 7.5f, FontStyle.Bold); fBig = Brand.Sub(12f); fSub = Brand.Body(8.5f); fTitle = Brand.Sub(11f);
            fLab = Brand.Body(9f); fVal = new Font("Segoe UI Semibold", 9f); fSmall = Brand.Body(8f); fPill = new Font("Segoe UI Semibold", 8f); fSlot = new Font("Segoe UI Semibold", 11f);
            fIcon = new Font("Segoe MDL2 Assets", 12f); fIconBig = new Font("Segoe MDL2 Assets", 18f);
            sb = new VScrollBar { Dock = DockStyle.Right, Visible = false };
            sb.ValueChanged += delegate { hover = -1; Invalidate(); };
            Controls.Add(sb);
        }

        int ScrollY { get { return sb.Visible ? sb.Value : 0; } }
        int ViewW { get { return ClientSize.Width - (sb.Visible ? sb.Width : 0); } }

        public void SetInfo(HwInfo h) { info = h; Model(); Relayout(); Invalidate(); }

        // ---------------- modelo: que muestra cada mosaico y cada tarjeta
        static string Join(string sep, params string[] parts) { return string.Join(sep, parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray()); }
        static string Total(ulong bytes)
        {
            double g = bytes / 1073741824.0;
            return g >= 1000 ? (g / 1024).ToString("0.##") + " TB" : Collector.Gb(bytes);
        }
        static string Ghz(ulong mhz) { return mhz > 0 ? (mhz / 1000.0).ToString("0.00") + " GHz" : ""; }
        static string ShortChannel(string s) { int i = s.IndexOf('('); return (i > 0 ? s.Substring(0, i) : s).Trim(); }

        void Model()
        {
            var h = info; cards.Clear();
            var cpu = h.Cpus.FirstOrDefault();
            string ramType = h.Mods.Select(m => m.Type).FirstOrDefault(t => t != "") ?? "";
            int nSlots = Math.Max(h.Slots, h.Mods.Count);

            // mosaicos de resumen: glifo, titulo, valor, detalle
            string dk = Join(" · ", h.Disks.GroupBy(d => d.Media == "" ? "disco" : d.Media).Select(g => g.Count() + " " + g.Key).ToArray());
            tiles = new[] {
                h.Branded ? new[] { "", "EQUIPO", Join(" ", h.SysMaker, h.SysModel), Join(" ", "Placa", h.BoardModel) }
                          : new[] { "", "PLACA BASE", h.BoardModel, h.BoardMaker },
                new[] { "", "PROCESADOR", cpu == null ? "—" : cpu.ShortName(), cpu == null ? "" : Join(" · ", cpu.Cores + " núcleos", cpu.Threads + " hilos", Ghz(cpu.Mhz)) },
                new[] { "", "MEMORIA RAM", Join(" ", Collector.Gb(h.RamBytes), ramType), Join(" · ", h.Mods.Count + " de " + nSlots + " slots", ShortChannel(h.Channel).Replace(" ACTIVO", "")) },
                new[] { "", "ALMACENAMIENTO", Total(h.Disks.Aggregate(0UL, (a, d) => a + d.Bytes)), dk }
            };

            // ---- Placa base y BIOS
            var rb = new List<Row>();
            Action<List<Row>, string, string> add = delegate (List<Row> l, string a, string b) { if (!string.IsNullOrWhiteSpace(b)) l.Add(new Row(a, b.Trim())); };
            // los que más se buscan en internet: clic = copiar (de la BIOS solo la versión, sin la fecha)
            Action<string, string, string> addCopy = delegate (string a, string b, string copy) { if (!string.IsNullOrWhiteSpace(b)) rb.Add(new Row(a, b.Trim()) { Copy = (copy ?? b).Trim() }); };
            add(rb, "Fabricante", h.BoardMaker); addCopy("Modelo", h.BoardModel, null); add(rb, "Revisión", h.BoardVer); addCopy("N° de serie placa", h.BoardSerial, null);
            if (h.Branded) add(rb, "Equipo", Join(" ", h.SysMaker, h.SysModel));
            add(rb, "Producto / SKU", h.Sku); addCopy("N° de serie equipo", h.SysSerial, null);
            addCopy("BIOS", Join("  ·  ", h.BiosVer, h.BiosDate), string.IsNullOrWhiteSpace(h.BiosVer) ? null : h.BiosVer); add(rb, "Fabricante BIOS", h.BiosMaker);
            rb.Add(new Row("Modo de arranque", h.Uefi ? "UEFI" : "BIOS heredado (Legacy)", h.Uefi ? 1 : 4));
            cards.Add(new Card { Glyph = "", Title = "Placa base y BIOS", Col = 0, Body = delegate (Graphics g, bool p, int x, int y, int w) { return Rows(g, p, rb, x, y, w); } });

            // ---- Procesador
            var rc = new List<Row>();
            foreach (var c in h.Cpus)
            {
                add(rc, "Modelo", c.Name); add(rc, "Socket", c.Socket);
                add(rc, "Núcleos / hilos", c.Cores + " núcleos  ·  " + c.Threads + " hilos"); add(rc, "Velocidad máx.", Ghz(c.Mhz));
                rc.Add(new Row("Virtualización", c.Tec + (c.Virt == 0 ? " activada" : c.Virt == 1 ? " desactivada en BIOS" : " no soportada"), c.Virt == 0 ? 1 : c.Virt == 1 ? 3 : 4,
                    c.Virt == 1 ? "Actívala en la BIOS: " + c.BiosOption : c.Virt == 0 && c.Hv ? "Windows ya usa el hipervisor (Hyper-V / WSL2 / Sandbox)" : null));
                if (c.Slat >= 0) rc.Add(new Row("SLAT (para Hyper-V)", c.Slat == 1 ? "Sí" : "No", c.Slat == 1 ? 1 : 4));
            }
            cards.Add(new Card { Glyph = "", Title = "Procesador", Col = 0, Body = delegate (Graphics g, bool p, int x, int y, int w) { return Rows(g, p, rc, x, y, w); } });

            // ---- Memoria RAM
            var pills = new List<Row>();
            if (h.Channel != "") pills.Add(new Row("", ShortChannel(h.Channel).Replace("ACTIVO", "activo"), h.ChannelKind == 0 ? 1 : h.ChannelKind == 1 ? 2 : 4));
            if (h.Mods.Count > 0 && h.Mods.All(m => m.Fix == 2)) pills.Add(new Row("", "RAM soldada · no ampliable", 3));
            else if (h.Mods.Any(m => m.Fix == 2)) pills.Add(new Row("", "Parte soldada, parte con ranura", 2));
            else if (h.Mods.Count > 0 && h.Mods.All(m => m.Fix == 1)) pills.Add(new Row("", "RAM reemplazable", 1));
            pills.Add(new Row("", h.Mods.Count + " de " + nSlots + " slots ocupados", 4));
            if (nSlots > h.Mods.Count) pills.Add(new Row("", (nSlots - h.Mods.Count) + (nSlots - h.Mods.Count == 1 ? " libre" : " libres"), 1));
            var rm = new List<Row>();
            if (h.Channel.IndexOf('(') > 0) add(rm, "Modo de canal", h.Channel.Replace("ACTIVO", "activo"));
            int i = 0;
            foreach (var m in h.Mods) { i++; add(rm, "Módulo " + i, Join(" · ", Join(" ", m.Maker, m.Part), m.Timing, m.FixText)); }
            cards.Add(new Card
            {
                Glyph = "", Title = "Memoria RAM", Col = 1,
                Body = delegate (Graphics g, bool p, int x, int y, int w)
                {
                    int y0 = y;
                    y += Pills(g, p, pills, x, y, w);
                    y += Slots(g, p, x, y, w);
                    y += Bar(g, p, x, y, w);
                    y += Rows(g, p, rm, x, y, w);
                    return y - y0;
                }
            });

            // ---- Almacenamiento
            var dd = h.Disks.Select(d => new Dev { Title = d.Name, Right = Collector.Gb(d.Bytes), Chips = new[] { d.Media, d.Bus }.Where(s => s != "").ToArray() }).ToList();
            cards.Add(new Card { Glyph = "", Title = "Almacenamiento", Col = 1, Body = delegate (Graphics g, bool p, int x, int y, int w) { return Devs(g, p, dd, x, y, w); } });

            // ---- Gráficos
            var dg = h.Gpus.Select(v => new Dev { Title = v.Name, Right = v.Bytes > 0 ? Collector.Gb(v.Bytes) : "", Sub = v.Driver != "" ? "Controlador " + v.Driver : "", Chips = new[] { v.Chip, v.Board != "" ? "Tarjeta " + v.Board : "" }.Where(c => c != "").ToArray() }).ToList();
            cards.Add(new Card { Glyph = "", Title = "Gráficos", Col = 1, Body = delegate (Graphics g, bool p, int x, int y, int w) { return Devs(g, p, dg, x, y, w); } });

            // ---- Sistema operativo
            var ro = new List<Row>();
            add(ro, "Sistema", h.OsName); add(ro, "Versión", Join("  ·  ", h.OsVer, h.OsArch)); add(ro, "Nombre del equipo", h.Machine);
            cards.Add(new Card { Glyph = "", Title = "Sistema operativo", Col = 0, Body = delegate (Graphics g, bool p, int x, int y, int w) { return Rows(g, p, ro, x, y, w); } });
        }

        // ---------------- distribucion
        void Relayout()
        {
            if (info == null || ClientSize.Width < 10) return;
            using (var g = CreateGraphics())
            {
                sb.Visible = false;
                contentH = Build(g, false, ViewW);
                if (contentH > ClientSize.Height) { sb.Visible = true; contentH = Build(g, false, ViewW); }
            }
            if (sb.Visible)
            {
                int max = Math.Max(0, contentH - ClientSize.Height);
                if (sb.Value > max) sb.Value = max;
                sb.Maximum = contentH - 1; sb.LargeChange = Math.Max(1, ClientSize.Height); sb.SmallChange = Sc(40);
            }
            else sb.Value = 0;
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        // Dibuja (o solo mide) todo el contenido con el ancho dado; devuelve la altura total
        int Build(Graphics g, bool paint, int width)
        {
            int M = Sc(14), G = Sc(12), inner = width - 2 * M, y = M;
            int tc = inner >= Sc(820) ? 4 : inner >= Sc(420) ? 2 : 1, tw = (inner - G * (tc - 1)) / tc, th = Sc(80);
            for (int i = 0; i < tiles.Length; i++)
                if (paint) Tile(g, tiles[i], M + (i % tc) * (tw + G), y + (i / tc) * (th + G), tw, th);
            y += ((tiles.Length + tc - 1) / tc) * (th + G);

            int cc = inner >= Sc(700) ? 2 : 1, cw = (inner - G * (cc - 1)) / cc;
            var cy = new int[cc]; for (int i = 0; i < cc; i++) cy[i] = y;
            foreach (var c in cards)
            {
                int col = cc == 1 ? 0 : c.Col;
                cy[col] += DrawCard(g, paint, c, M + col * (cw + G), cy[col], cw) + G;
            }
            return cy.Max() - G + M;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Brand.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (info == null) { T(g, "Leyendo el hardware…", fTitle, Soft, 0, 0, ClientSize.Width, ClientSize.Height, sfCenter); return; }
            hits.Clear();
            g.TranslateTransform(0, -ScrollY);
            Build(g, true, ViewW);
        }

        // ---------------- piezas
        static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        void Box(Graphics g, RectangleF r, float rad, Color fill, Color border, bool dashed = false)
        {
            using (var p = RR(r, rad))
            {
                if (fill != Color.Empty) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty) using (var pen = new Pen(border, 1f)) { if (dashed) pen.DashStyle = DashStyle.Dash; g.DrawPath(pen, p); }
            }
        }
        void T(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, StringFormat sf)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s ?? "", f, b, new RectangleF(x, y, w, h), sf);
        }
        int MH(Graphics g, string s, Font f, int w) { return (int)Math.Ceiling(g.MeasureString(s ?? "", f, new SizeF(Math.Max(10, w), 10000), sfWrap).Height); }
        int MW(Graphics g, string s, Font f) { return (int)Math.Ceiling(g.MeasureString(s ?? "", f, new SizeF(10000, 1000), sfLine).Width); }

        void Tile(Graphics g, string[] t, int x, int y, int w, int h)
        {
            Box(g, new RectangleF(x, y, w, h), Sc(6), CardBg, Border);
            using (var b = new SolidBrush(Brand.Green)) g.FillRectangle(b, x + 1, y + Sc(14), Sc(3), h - Sc(28));
            T(g, t[0], fIconBig, Brand.Green, x + Sc(10), y, Sc(40), h, sfCenter);
            int tx = x + Sc(56), tw = w - Sc(56) - Sc(8);
            T(g, t[1], fCap, Soft, tx, y + Sc(11), tw, Sc(16), sfLine);
            T(g, t[2], fBig, Brand.Dark, tx - Sc(1), y + Sc(26), tw, Sc(26), sfLine);
            T(g, t[3], fSub, LabelC, tx, y + Sc(53), tw, Sc(18), sfLine);
        }

        int DrawCard(Graphics g, bool paint, Card c, int x, int y, int w)
        {
            int pad = Sc(14), head = Sc(38), top = Sc(6);
            int bodyH = c.Body(g, false, x + pad, y + head + top, w - 2 * pad);
            int total = head + top + bodyH + Sc(8);
            if (!paint) return total;
            Box(g, new RectangleF(x, y, w, total), Sc(6), CardBg, Border);
            T(g, c.Glyph, fIcon, Brand.Green, x + pad - Sc(4), y + Sc(1), Sc(26), head, sfCenter);
            T(g, c.Title, fTitle, Brand.Dark, x + pad + Sc(26), y + Sc(9), w - 2 * pad - Sc(26), Sc(24), sfLine);
            using (var pen = new Pen(Sep)) g.DrawLine(pen, x + 1, y + head, x + w - 1, y + head);
            if (bodyH == 0) return total;
            c.Body(g, true, x + pad, y + head + top, w - 2 * pad);
            return total;
        }

        void AddHit(Graphics g, Rectangle r, string value)
        {
            if (hits.Count == hover) Box(g, r, Sc(4), HoverC, Color.Empty);
            hits.Add(new Hit { R = r, Value = value });
        }

        int PillW(Graphics g, string s) { return MW(g, s, fPill) + Sc(14); }
        void Pill(Graphics g, string s, int kind, int x, int y, int w)
        {
            int h = Sc(20);
            Box(g, new RectangleF(x, y, w, h), h / 2f, PillBg[kind], Color.Empty);
            T(g, s, fPill, PillFg[kind], x, y, w, h, sfCenter);
        }

        // Filas etiqueta / valor; el valor puede ser una etiqueta de estado y llevar una nota debajo
        int Rows(Graphics g, bool paint, List<Row> rows, int x, int y, int w)
        {
            int y0 = y, lw = Math.Min(Sc(150), w * 42 / 100), vw = w - lw, padY = Sc(5);
            foreach (var r in rows)
            {
                int iw = r.Copy != null ? Sc(22) : 0;     // hueco para el icono de copiar
                int vh = r.Pill > 0 ? Sc(20) : MH(g, r.Value, fVal, vw - iw);
                int nh = r.Note != null ? MH(g, r.Note, fSmall, vw) + Sc(2) : 0;
                int rh = Math.Max(MH(g, r.Label, fLab, lw - Sc(6)), vh + nh) + 2 * padY;
                if (paint)
                {
                    if (r.Copy != null)
                    {
                        bool hot = hits.Count == hover;
                        AddHit(g, new Rectangle(x - Sc(6), y, w + Sc(12), rh), r.Copy);
                        T(g, "", fIcon, hot ? Brand.Green : Soft, x + w - iw, y + padY - Sc(1), iw, Sc(20), sfRight);
                    }
                    T(g, r.Label, fLab, LabelC, x, y + padY, lw - Sc(6), rh, sfWrap);
                    if (r.Pill > 0) Pill(g, r.Value, r.Pill, x + lw, y + padY, Math.Min(vw, PillW(g, r.Value)));
                    else T(g, r.Value, fVal, Brand.Dark, x + lw, y + padY, vw - iw, vh + Sc(2), sfWrap);
                    if (r.Note != null) T(g, r.Note, fSmall, Soft, x + lw, y + padY + vh + Sc(2), vw, nh + Sc(2), sfWrap);
                }
                y += rh;
            }
            return y - y0;
        }

        // Dispositivos: nombre a la izquierda; etiquetas y tamaño a la derecha; detalle debajo
        int Devs(Graphics g, bool paint, List<Dev> devs, int x, int y, int w)
        {
            int y0 = y;
            for (int i = 0; i < devs.Count; i++)
            {
                var d = devs[i]; int rh = Sc(32) + (d.Sub != "" ? Sc(16) : 0);
                if (paint)
                {
                    if (i > 0) using (var pen = new Pen(Sep)) g.DrawLine(pen, x, y, x + w, y);
                    int right = x + w;
                    if (d.Right != "") { int rw = Math.Max(Sc(58), MW(g, d.Right, fVal)); T(g, d.Right, fVal, Brand.Dark, right - rw, y + Sc(8), rw, Sc(20), sfRight); right -= rw + Sc(8); }
                    foreach (string ch in d.Chips.Reverse()) { int pw = PillW(g, ch); Pill(g, ch, ch == "SSD" || ch == "NVMe" ? 1 : 4, right - pw, y + Sc(6), pw); right -= pw + Sc(6); }
                    T(g, d.Title, fVal, Brand.Dark, x, y + Sc(8), right - x - Sc(4), Sc(20), sfLine);
                    if (d.Sub != "") T(g, d.Sub, fSmall, Soft, x, y + Sc(27), w, Sc(16), sfLine);
                }
                y += rh;
            }
            return y - y0;
        }

        int Pills(Graphics g, bool paint, List<Row> pills, int x, int y, int w)
        {
            if (pills.Count == 0) return 0;
            int px = x, py = y + Sc(4);
            foreach (var p in pills)
            {
                int pw = PillW(g, p.Value);
                if (px > x && px + pw > x + w) { px = x; py += Sc(26); }
                if (paint) Pill(g, p.Value, p.Pill, px, py, pw);
                px += pw + Sc(6);
            }
            return py + Sc(20) + Sc(10) - y;
        }

        // Las ranuras de la placa: las ocupadas con su modulo, las libres punteadas
        int Slots(Graphics g, bool paint, int x, int y, int w)
        {
            int n = Math.Max(info.Slots, info.Mods.Count); if (n == 0) return 0;
            int per = Math.Min(n, 4), gap = Sc(8), bw = (w - gap * (per - 1)) / per, bh = Sc(70);
            if (paint)
                for (int i = 0; i < n; i++)
                {
                    int bx = x + (i % per) * (bw + gap), by = y + (i / per) * (bh + gap);
                    var r = new RectangleF(bx, by, bw, bh);
                    if (i < info.Mods.Count)
                    {
                        var m = info.Mods[i];
                        Box(g, r, Sc(5), Color.FromArgb(236, 247, 233), Color.FromArgb(120, 190, 110));
                        using (var b = new SolidBrush(Brand.Green)) g.FillRectangle(b, bx + Sc(8), by + bh - Sc(5), bw - Sc(16), Sc(2));   // contactos del modulo
                        T(g, Collector.Gb(m.Bytes), fSlot, Brand.Dark, bx + Sc(6), by + Sc(5), bw - Sc(12), Sc(22), sfLine);
                        T(g, string.Join(" · ", new[] { m.Type, m.Mhz > 0 ? m.Mhz + " MHz" : "", m.FixText }.Where(s => s != "").ToArray()), fSmall, LabelC, bx + Sc(7), by + Sc(28), bw - Sc(12), Sc(16), sfLine);
                        T(g, m.Loc, fSmall, Soft, bx + Sc(7), by + Sc(44), bw - Sc(12), Sc(16), sfLine);
                    }
                    else
                    {
                        Box(g, r, Sc(5), Color.FromArgb(247, 249, 247), Color.FromArgb(176, 186, 179), true);
                        T(g, "Libre", fLab, Soft, bx, by, bw, bh, sfCenter);
                    }
                }
            return ((n + per - 1) / per) * (bh + gap) - gap + Sc(12);
        }

        // Instalado frente al maximo que admite la placa
        int Bar(Graphics g, bool paint, int x, int y, int w)
        {
            if (info.RamMaxBytes == 0 || info.RamMaxBytes < info.RamBytes) return 0;
            if (paint)
            {
                T(g, Collector.Gb(info.RamBytes) + " instalados", fSmall, LabelC, x, y, w, Sc(16), sfLine);
                T(g, "la placa admite hasta " + Collector.Gb(info.RamMaxBytes), fSmall, LabelC, x, y, w, Sc(16), sfRight);
                var tr = new RectangleF(x, y + Sc(19), w, Sc(6));
                Box(g, tr, Sc(3), Color.FromArgb(226, 231, 227), Color.Empty);
                float fw = Math.Max(Sc(6), w * (float)((double)info.RamBytes / info.RamMaxBytes));
                Box(g, new RectangleF(x, tr.Y, fw, tr.Height), Sc(3), Brand.Green, Color.Empty);
            }
            return Sc(38);
        }

        // ---------------- raton: resaltar la fila, clic = copiar, rueda = desplazar
        int HitAt(Point p)
        {
            if (p.X >= ViewW) return -1;
            p.Y += ScrollY;
            for (int i = 0; i < hits.Count; i++) if (hits[i].R.Contains(p)) return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitAt(e.Location);
            if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!Focused && Form.ActiveForm == FindForm()) Focus(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int h = HitAt(e.Location);
            if (h < 0 || e.Button != MouseButtons.Left || string.IsNullOrEmpty(hits[h].Value)) return;
            try { Clipboard.SetText(hits[h].Value); if (Copied != null) Copied(hits[h].Value); } catch { }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!sb.Visible) return;
            int max = Math.Max(0, sb.Maximum - sb.LargeChange + 1);
            sb.Value = Math.Max(0, Math.Min(max, sb.Value - e.Delta * Sc(60) / 120));
        }
    }

    class HardwareForm : ToolBase
    {
        const string Hint = "Clic en un dato para copiarlo";
        HwView view; HwInfo info;
        Button bBios, bCopy, bSave, bRefresh; Label status;

        public HardwareForm() : base("Info de Hardware", "Placa, BIOS, RAM y más del equipo", 1000, 880)
        {
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Height > wa.Height - Sc(16)) Height = wa.Height - Sc(16);
            if (Width > wa.Width - Sc(16)) Width = wa.Width - Sc(16);

            view = new HwView(Sc) { Dock = DockStyle.Fill };
            view.Copied = delegate (string v) { status.Text = "Copiado: " + (v.Length > 70 ? v.Substring(0, 70) + "…" : v); };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bBios = Btn("Buscar BIOS", true, 110); bCopy = Btn("Copiar todo", false, 104); bSave = Btn("Guardar .txt", false, 104); bRefresh = Btn("Actualizar", false, 104);
            status = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Color.FromArgb(104, 112, 106), Font = Brand.Body(8.5f), Location = new Point(Sc(14), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bBios, bCopy, bSave, bRefresh, status });
            Action place = delegate
            {
                int x = bar.ClientSize.Width - Sc(14);
                foreach (var b in new[] { bRefresh, bSave, bCopy, bBios }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); }
                status.Width = Math.Max(0, x - Sc(14));      // el texto de estado nunca se mete debajo de los botones
            };
            bar.Resize += delegate { place(); };
            Compose(view, bar); place();

            bBios.Click += delegate { BuscarBios(); };
            bCopy.Click += delegate { if (info == null) return; try { Clipboard.SetText(PlainText()); status.Text = "Informe completo copiado al portapapeles"; } catch { } };
            bSave.Click += delegate { Guardar(); };
            bRefresh.Click += delegate { Cargar(); };
            Shown += delegate { Cargar(); };
        }

        void Cargar()
        {
            status.Text = "Leyendo…";
            var th = Brand.Work(this, delegate ()
            {
                HwInfo r = null; string err = null;
                try { r = Collector.Read(); } catch (Exception e) { err = e.Message; }
                UI(delegate
                {
                    if (r == null) { status.Text = "No se pudo leer: " + err; return; }
                    info = r; view.SetInfo(r); status.Text = PawnIo.Ready ? "Leyendo los tiempos de la RAM…" : Hint;
                });
                // los tiempos (CL) tardan unos segundos: se agregan cuando ya se ve todo lo demás. Solo si ya está el driver PawnIO
                if (r == null || !PawnIo.Ready) return;
                try { SensorEngine.RamTimings(r.Mods); } catch { }
                UI(delegate { if (info != r) return; if (r.Mods.Any(m => m.Timing != "")) view.SetInfo(r); status.Text = Hint; });
            });
            th.IsBackground = true; th.Start();
        }

        string PlainText() { return ReportRender.Plain("Info de Hardware", info.ToItems()); }

        void Guardar()
        {
            if (info == null) return;
            using (var d = new SaveFileDialog())
            {
                d.Filter = "Texto|*.txt"; d.FileName = "Hardware_" + Environment.MachineName + ".txt";
                if (d.ShowDialog() == DialogResult.OK) { File.WriteAllText(d.FileName, PlainText(), Encoding.UTF8); status.Text = "Guardado"; }
            }
        }

        void BuscarBios()
        {
            string q = Collector.BiosQuery();
            if (q == "") { GigaBox.Show("No se pudo identificar el modelo."); return; }
            string url = "https://www.google.com/search?q=" + Uri.EscapeDataString(q + " BIOS download");
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            status.Text = "Buscando: " + q;
        }
    }
}
