using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ LIMPIADOR DE DRIVERS
    // 1) Versiones antiguas en el almacén de drivers (DriverStore): de cada driver (mismo .inf original, fabricante y clase)
    //    se conserva la versión más nueva y nunca se toca uno que esté usando un dispositivo conectado. Antes de quitarlo se
    //    exporta a ProgramData\GigaTech\Drivers quitados. Se quita con «pnputil /delete-driver» sin /force: si Windows lo
    //    considera en uso, se niega solo.
    // 2) Dispositivos fantasma (desconectados que Windows sigue recordando): «pnputil /remove-device». Si se vuelven a
    //    conectar, Windows los reinstala.
    static class DrvClean
    {
        public class Pkg { public string Inf, Original, Folder, Provider, Cls, ClsDesc, Date, NewerVer; public Version Ver; public long Size; public bool InUse; }
        public class Ghost { public string Id, Name, Cls, Group; }     // Group: la clase, o «_printer» si es de una impresora instalada
        public const string PrinterGroup = "_printer";

        public static string BackupRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\Drivers quitados"); } }
        public static bool CanRemoveDevices { get { return Build() >= 19041; } }       // «pnputil /remove-device» llegó en Windows 10 2004
        static int Build()
        {
            try { using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) return Convert.ToInt32(k.GetValue("CurrentBuildNumber")); }
            catch { return 0; }
        }

        // Tipos de dispositivo fantasma: nombre en español y si es seguro quitarlos
        static readonly Dictionary<string, string> ClassNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "Volume", "Volúmenes (letras de USB y discos antiguos)" }, { "USB", "Controladores y puertos USB" }, { "HIDClass", "Dispositivos HID (teclados, mandos, lectores)" },
            { "WPD", "Celulares y reproductores (WPD)" }, { "DiskDrive", "Memorias USB y discos" }, { "Keyboard", "Teclados" }, { "Mouse", "Mouse" },
            { "Image", "Escáneres y cámaras" }, { "Camera", "Cámaras web" }, { "PrintQueue", "Colas de impresión" }, { "Printer", "Impresoras" },
            { "Monitor", "Monitores" }, { "AudioEndpoint", "Salidas y entradas de audio" }, { "Bluetooth", "Bluetooth" }, { "Ports", "Puertos COM y LPT" },
            { "Net", "Adaptadores de red" }, { "System", "Dispositivos del sistema" }, { "Processor", "Procesadores" }, { "MEDIA", "Audio y video" },
            { "SoftwareDevice", "Dispositivos de software" }, { "SoftwareComponent", "Componentes de software" }, { "Display", "Tarjetas de video" },
            { "HDC", "Controladoras de disco" }, { "SCSIAdapter", "Controladoras de almacenamiento" }, { "Battery", "Baterías" }, { "Biometric", "Lectores de huella" },
            { "SmartCardReader", "Lectores de tarjetas" }, { "Sensor", "Sensores" }, { "Firmware", "Firmware" }, { "Computer", "Equipo" } };
        static readonly HashSet<string> SafeClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Volume", "USB", "HIDClass", "WPD", "DiskDrive", "Keyboard", "Mouse", "Image", "Camera", "Monitor", "AudioEndpoint", "Bluetooth", "Ports" };     // impresoras: «con cuidado»
        public static string ClassName(string c) { string n; return c == PrinterGroup ? "Impresoras y escáneres" : string.IsNullOrEmpty(c) ? "Sin tipo" : ClassNames.TryGetValue(c, out n) ? n : c; }
        public static bool Safe(string c) { return SafeClasses.Contains(c ?? ""); }

        // ---------------------------------------------------------------- lectura (PowerShell → CSV en UTF-8, sin depender del idioma)
        static List<string[]> Ps(string cmd, string file)
        {
            string csv = Path.Combine(Path.GetTempPath(), file);
            try { File.Delete(csv); } catch { }
            Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + cmd.Replace("\"", "\\\"") + " | Export-Csv -NoTypeInformation -Encoding UTF8 -LiteralPath '" + csv + "'\"", null, 300000, false);
            var rows = new List<string[]>();
            try { var lines = File.ReadAllLines(csv, Encoding.UTF8); for (int i = 1; i < lines.Length; i++) rows.Add(Csv(lines[i])); File.Delete(csv); } catch { }
            return rows;
        }
        static string[] Csv(string line)
        {
            var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
                else if (c == '"') q = true; else if (c == ',') { r.Add(sb.ToString()); sb.Clear(); } else sb.Append(c);
            }
            r.Add(sb.ToString()); return r.ToArray();
        }

        public static List<Pkg> OldDrivers(out int total)
        {
            var all = new List<Pkg>();
            foreach (var r in Ps("Get-WindowsDriver -Online | % { [pscustomobject]@{ D = $_.Driver; O = $_.OriginalFileName; P = $_.ProviderName; C = $_.ClassName; CD = $_.ClassDescription; V = $_.Version; T = $_.Date.ToString('yyyy-MM-dd') } }", "gt_drv.csv"))
            {
                if (r.Length < 7) continue;
                Version v; if (!Version.TryParse(r[5], out v)) v = new Version(0, 0);
                all.Add(new Pkg { Inf = r[0], Original = Path.GetFileName(r[1]), Folder = Path.GetDirectoryName(r[1]), Provider = r[2], Cls = r[3], ClsDesc = r[4], Ver = v, Date = r[6] });
            }
            total = all.Count;
            var used = UsedInfs(); var printerFolders = PrinterDriverFolders();
            var old = new List<Pkg>();
            foreach (var g in all.GroupBy(p => (p.Original + "|" + p.Provider + "|" + p.Cls).ToLower()))
            {
                var list = g.OrderByDescending(p => p.Ver).ThenByDescending(p => p.Date).ToList();
                if (list.Count < 2) continue;
                foreach (var p in list.Skip(1))
                {
                    p.NewerVer = list[0].Ver.ToString();
                    p.InUse = used.Contains(p.Inf) || (p.Folder != null && printerFolders.Contains(p.Folder.TrimEnd('\\')));
                    try { if (Directory.Exists(p.Folder)) p.Size = Directory.GetFiles(p.Folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); } catch { }
                    old.Add(p);
                }
            }
            return old.OrderBy(p => p.ClsDesc).ThenBy(p => p.Original).ThenByDescending(p => p.Ver).ToList();
        }

        // Drivers asignados a CUALQUIER dispositivo que Windows recuerde, conectado o no (una impresora apagada, un disco
        // externo guardado…): cada instancia de driver tiene su «InfPath» en Control\Class. Más los de los conectados por WMI.
        static HashSet<string> UsedInfs()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class"))
                    foreach (string g in cls.GetSubKeyNames())
                        try
                        {
                            using (var gk = cls.OpenSubKey(g))
                                foreach (string n in gk.GetSubKeyNames())
                                    try { using (var ik = gk.OpenSubKey(n)) { string inf = ik == null ? null : Convert.ToString(ik.GetValue("InfPath")); if (!string.IsNullOrEmpty(inf)) used.Add(inf); } } catch { }
                        }
                        catch { }
            }
            catch { }
            try { using (var q = new ManagementObjectSearcher("SELECT InfName FROM Win32_PnPSignedDriver")) foreach (ManagementObject m in q.Get()) { string i = Convert.ToString(m["InfName"]); if (i != "") used.Add(i); } } catch { }
            return used;
        }
        // Drivers que usan las impresoras instaladas (el administrador de impresión guarda la ruta de su .inf en el almacén)
        static HashSet<string> PrinterDriverFolders()
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var env in new[] { "Windows x64", "Windows NT x86" })
                foreach (var ver in new[] { "Version-3", "Version-4" })
                    try
                    {
                        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Environments\" + env + @"\Drivers\" + ver))
                            if (k != null)
                                foreach (string d in k.GetSubKeyNames())
                                    try { using (var dk = k.OpenSubKey(d)) { string inf = Convert.ToString(dk.GetValue("InfPath")); if (inf.Length > 0) r.Add(Path.GetDirectoryName(inf).TrimEnd('\\')); } } catch { }
                    }
                    catch { }
            return r;
        }

        // Aviso para los tipos delicados
        public static string Warning(string cls)
        {
            switch ((cls ?? "").ToLower())
            {
                case PrinterGroup: case "printer": case "printqueue": return "Restos de impresoras de este equipo (p. ej. de cuando estuvieron por USB). Las que se usan por red o Wi-Fi no salen aquí y no se tocan. Si quitas una que solo está desconectada, al volver a conectarla puede aparecer como «Copia 1»";
                case "net": return "Adaptadores de red que no están: quitar los viejos arregla nombres como «Ethernet 2»";
                case "system": case "processor": case "": return "Componentes del equipo; quítalos solo si cambiaste la placa o el procesador";
                default: return null;
            }
        }

        public static List<Ghost> Ghosts()
        {
            var r = new List<Ghost>(); var models = PrinterModels();
            foreach (var x in Ps("Get-PnpDevice | ? { -not $_.Present } | Select-Object InstanceId, FriendlyName, Class", "gt_ghost.csv"))
                if (x.Length >= 3 && x[0] != "")
                {
                    var g = new Ghost { Id = x[0], Name = x[1], Cls = x[2] };
                    bool printer = string.Equals(g.Cls, "Printer", StringComparison.OrdinalIgnoreCase) || string.Equals(g.Cls, "PrintQueue", StringComparison.OrdinalIgnoreCase) ||
                                   models.Any(m => (g.Name ?? "").IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
                    g.Group = printer ? PrinterGroup : g.Cls;
                    r.Add(g);
                }
            return r;
        }

        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Microsoft", "Adobe", "Send", "Fax", "OneNote", "Nitro", "PDF", "PDF24", "PDFCreator", "Foxit", "CutePDF", "Universal", "Generic", "Generico", "Genérico", "Remote", "Root", "Bullzip", "doPDF", "Snagit", "Copia" };

        // Modelos de las impresoras instaladas («L3250», «bizhub», «363»…): palabras con número o nombres de serie conocidos
        static List<string> PrinterModels()
        {
            var r = new List<string>();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name, DriverName FROM Win32_Printer"))
                    foreach (ManagementObject m in q.Get())
                        foreach (string s in new[] { Convert.ToString(m["Name"]), Convert.ToString(m["DriverName"]) })
                        {
                            var words = s.Split(new[] { ' ', '(', ')', '-', '_', ',' }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (string w in words)
                                if (w.Length >= 3 && w.Any(char.IsDigit) && w.Any(char.IsLetter) || w.Equals("bizhub", StringComparison.OrdinalIgnoreCase)) r.Add(w);
                            // la marca (primera palabra), salvo las de impresoras virtuales
                            if (words.Length > 0 && words[0].Length >= 2 && words[0].All(char.IsLetter) && !Generic.Contains(words[0])) r.Add(words[0]);
                        }
            }
            catch { }
            return r.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ---------------------------------------------------------------- acciones
        public static string NewBackup() { string d = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss")); Directory.CreateDirectory(d); return d; }

        // Respaldos de limpiezas anteriores (una carpeta por limpieza, con un paquete por driver quitado)
        public class Backup { public string Folder; public DateTime When; public long Size; public int Drivers; }
        public static List<Backup> Backups()
        {
            var r = new List<Backup>();
            try
            {
                if (!Directory.Exists(BackupRoot)) return r;
                foreach (var d in Directory.GetDirectories(BackupRoot))
                {
                    var b = new Backup { Folder = d };
                    DateTime w; b.When = DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd HH.mm.ss", null, System.Globalization.DateTimeStyles.None, out w) ? w : Directory.GetCreationTime(d);
                    try { b.Drivers = Directory.GetDirectories(d).Length; b.Size = Directory.GetFiles(d, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); } catch { }
                    r.Add(b);
                }
            }
            catch { }
            return r.OrderByDescending(b => b.When).ToList();
        }
        public static bool DeleteBackup(Backup b)
        {
            try
            {
                foreach (var f in Directory.GetFiles(b.Folder, "*", SearchOption.AllDirectories)) try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                Directory.Delete(b.Folder, true); return true;
            }
            catch { return false; }
        }

        public static bool RemoveDriver(Pkg p, string backup, Action<string> log)
        {
            string dst = Path.Combine(backup, Path.GetFileNameWithoutExtension(p.Inf) + " - " + p.Original);
            Directory.CreateDirectory(dst);
            int e = Sys.Run("pnputil.exe", "/export-driver " + p.Inf + " \"" + dst + "\"", null, 300000, false);
            if (e != 0 || !Directory.EnumerateFileSystemEntries(dst).Any()) { log("   ✖ " + p.Inf + ": no se pudo respaldar, no se quita"); try { Directory.Delete(dst, true); } catch { } return false; }
            int rc = Sys.Run("pnputil.exe", "/delete-driver " + p.Inf, null, 300000, false);
            if (rc == 0) { log("   ✔ quitado " + p.Inf + "  " + p.Original + "  v" + p.Ver + "  (" + Sys.Fmt(p.Size) + ")"); return true; }
            try { Directory.Delete(dst, true); } catch { }
            log("   ✖ " + p.Inf + " " + p.Original + ": Windows no dejó quitarlo (código " + rc + ", probablemente en uso)"); return false;
        }

        public static bool RemoveGhost(Ghost g)
        {
            return Sys.Run("pnputil.exe", "/remove-device \"" + g.Id + "\"", null, 60000, false) == 0;
        }
    }

    class DrvCleanForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo, bBk; volatile bool busy;
        List<DrvClean.Pkg> old = new List<DrvClean.Pkg>(); List<DrvClean.Ghost> ghosts = new List<DrvClean.Ghost>(); List<DrvClean.Backup> backups = new List<DrvClean.Backup>(); int total;

        public DrvCleanForm() : base("Limpiador de drivers", "Quita versiones antiguas de drivers que ya no se usan y dispositivos desconectados que Windows sigue recordando", 1180, 780)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "revisando el almacén de drivers (unos segundos)", "", Brand.Green);
            list = new CardList(Sc) { MaxColumns = 3, MinCardWidth = 300 };
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(170), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Limpiar lo marcado", true, 180); bBk = Btn("Abrir respaldos", false, 150); var bNone = Btn("Desmarcar todo", false, 140);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bBk, bNone, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bBk, bNone }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bGo.Enabled = false;
            bGo.Click += delegate { Go(); };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bBk.Click += delegate { try { Directory.CreateDirectory(DrvClean.BackupRoot); Process.Start("explorer.exe", "\"" + DrvClean.BackupRoot + "\""); } catch { } };
            Shown += delegate { Analyze(); };
        }

        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void Analyze()
        {
            busy = true; bGo.Enabled = false; st.Text = "Revisando el almacén de drivers y los dispositivos…";
            var th = Brand.Work(this, delegate ()
            {
                Brand.Status(this, "Leyendo el almacén de drivers…");
                int t; var o = DrvClean.OldDrivers(out t);
                Brand.Status(this, "Buscando dispositivos desconectados…");
                var g = DrvClean.Ghosts();
                var b = DrvClean.Backups();
                UI(delegate { old = o; ghosts = g; backups = b; total = t; Render(); busy = false; });
            });
            th.IsBackground = true; th.Start();
        }

        void Render()
        {
            list.SuspendLayout(); list.Clear();
            list.Header("Versiones antiguas de drivers   ·   se conserva siempre la más nueva de cada uno");
            if (old.Count == 0) list.Note("No hay versiones antiguas: cada driver tiene una sola versión guardada.");
            foreach (var p in old)
            {
                var c = list.Add((p.ClsDesc != "" ? p.ClsDesc : p.Cls) + " · " + p.Provider, "v" + p.Ver + " (" + p.Date + ")  ·  " + p.Original + "  ·  " + p.Inf + "  ·  la más nueva: v" + p.NewerVer, "\uE7F8", p, !p.InUse);
                c.SetRight(Sys.Fmt(p.Size), 0);
                if (p.InUse) { c.SetBadge("En uso", 2); c.Enabled = false; c.Sub = "Lo usa un dispositivo o impresora del equipo (aunque esté desconectado): no se toca  ·  " + p.Original + "  ·  " + p.Inf; }
                c.CheckedChanged += delegate { Count(); };
            }
            list.Header("Dispositivos desconectados (fantasma)   ·   si se vuelven a conectar, Windows los reinstala");
            if (!DrvClean.CanRemoveDevices) list.Note("Esta versión de Windows no permite quitarlos desde aquí (hace falta Windows 10 2004 o más nuevo).");
            else if (ghosts.Count == 0) list.Note("No hay dispositivos desconectados.");
            else
                foreach (var g in ghosts.GroupBy(x => x.Group ?? "").OrderByDescending(x => DrvClean.Safe(x.Key)).ThenByDescending(x => x.Count()))
                {
                    bool safe = DrvClean.Safe(g.Key);
                    var names = g.Select(x => x.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().Take(3).ToArray();
                    string warn = DrvClean.Warning(g.Key), who = names.Length > 0 ? string.Join(" · ", names) + (g.Count() > names.Length ? " …" : "") : "dispositivos sin nombre";
                    var c = list.Add(DrvClean.ClassName(g.Key), warn != null ? "⚠ " + warn + "  ·  " + who : who, "", g.ToList(), safe);
                    c.SetRight(g.Count().ToString(), 0);
                    c.SetBadge(safe ? "Recomendado" : "Con cuidado", safe ? 1 : 2);
                    c.CheckedChanged += delegate { Count(); };
                }
            if (backups.Count > 0)
            {
                list.Header("Respaldos de drivers quitados   ·   " + Sys.Fmt(backups.Sum(b => b.Size)) + " en ProgramData\\GigaTech");
                for (int i = 0; i < backups.Count; i++)
                {
                    var b = backups[i]; int days = (int)(DateTime.Now - b.When).TotalDays; bool latest = i == 0;
                    var c = list.Add("Respaldo del " + b.When.ToString("dd/MM/yyyy HH:mm"), b.Drivers + (b.Drivers == 1 ? " driver" : " drivers") + "  ·  hace " + (days == 0 ? "menos de un día" : days == 1 ? "1 día" : days + " días") +
                                     (latest ? "  ·  el más reciente: sirve para deshacer la última limpieza" : ""), "", b, !latest && days > 30);
                    c.SetRight(Sys.Fmt(b.Size), 0);
                    if (latest) c.SetBadge("Último", 0); else if (days > 30) c.SetBadge("Antiguo", 1);
                    c.CheckedChanged += delegate { Count(); };
                }
            }
            list.ResumeLayout(); list.Fit(); Count();
            st.Text = "Se respalda cada driver antes de quitarlo (botón «Abrir respaldos»). Los que están en uso no se tocan.";
            bGo.Enabled = old.Any(p => !p.InUse) || ghosts.Count > 0 || backups.Count > 0;
        }

        void Count()
        {
            var sel = list.Checked.Select(c => c.Data).ToList();
            int nb = sel.OfType<DrvClean.Backup>().Count();
            long bytes = sel.OfType<DrvClean.Pkg>().Sum(p => p.Size) + sel.OfType<DrvClean.Backup>().Sum(b => b.Size); int nd = sel.OfType<DrvClean.Pkg>().Count();
            int ng = sel.OfType<List<DrvClean.Ghost>>().Sum(g => g.Count);
            strip.Set(Sys.Fmt(bytes), "a liberar  ·  " + nd + (nd == 1 ? " driver antiguo" : " drivers antiguos") + "  ·  " + ng + " dispositivos fantasma" + (nb > 0 ? "  ·  " + nb + (nb == 1 ? " respaldo" : " respaldos") : ""),
                      total + " paquetes de drivers de terceros  ·  " + old.Count(p => !p.InUse) + " versiones antiguas sin uso  ·  " + ghosts.Count + " dispositivos desconectados  ·  " + backups.Count + " respaldos guardados", nd + ng + nb > 0 ? Brand.Green : Brand.Muted);
        }

        void Go()
        {
            if (busy) return;
            var drv = list.Checked.Select(c => c.Data).OfType<DrvClean.Pkg>().ToList();
            var gh = list.Checked.Select(c => c.Data).OfType<List<DrvClean.Ghost>>().SelectMany(x => x).ToList();
            var bks = list.Checked.Select(c => c.Data).OfType<DrvClean.Backup>().ToList();
            if (drv.Count + gh.Count + bks.Count == 0) { st.Text = "Marca al menos algo."; return; }
            var what = new List<string>();
            if (drv.Count > 0) what.Add("  • " + drv.Count + " versiones antiguas de drivers (" + Sys.Fmt(drv.Sum(p => p.Size)) + "), con respaldo previo");
            if (gh.Count > 0) what.Add("  • " + gh.Count + " dispositivos desconectados");
            if (bks.Count > 0) what.Add("  • " + bks.Count + (bks.Count == 1 ? " respaldo" : " respaldos") + " de drivers quitados (" + Sys.Fmt(bks.Sum(b => b.Size)) + "): ya no se podrán reinstalar esos drivers");
            if (MessageBox.Show(this, "Se quitarán:\n\n" + string.Join("\n", what.ToArray()) + "\n\n¿Continuar?", "Limpiador de drivers", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true;
            var th = Brand.Work(this, delegate ()
            {
                int okD = 0, okG = 0, i = 0, n = drv.Count + gh.Count; long freed = 0;
                if (drv.Count > 0)
                {
                    string bk = DrvClean.NewBackup(); L("▶ Versiones antiguas de drivers (respaldo en " + bk + ")");
                    foreach (var p in drv)
                    {
                        Brand.Percent(this, i++ * 100 / n); Brand.Status(this, "Quitando " + p.Original + " v" + p.Ver);
                        if (DrvClean.RemoveDriver(p, bk, L)) { okD++; freed += p.Size; }
                    }
                    try { if (!Directory.EnumerateFileSystemEntries(bk).Any()) Directory.Delete(bk); } catch { }
                }
                if (gh.Count > 0)
                {
                    L("▶ Dispositivos desconectados");
                    foreach (var g in gh.GroupBy(x => x.Cls ?? ""))
                    {
                        int ok = 0;
                        foreach (var x in g) { Brand.Percent(this, i++ * 100 / n); Brand.Status(this, "Quitando " + (x.Name ?? x.Id)); if (DrvClean.RemoveGhost(x)) ok++; }
                        okG += ok; L("   " + (ok == g.Count() ? "✔ " : "⚠ ") + DrvClean.ClassName(g.Key) + ": " + ok + " de " + g.Count());
                    }
                }
                int okB = 0;
                if (bks.Count > 0)
                {
                    L("▶ Respaldos de drivers quitados");
                    foreach (var b in bks)
                    {
                        Brand.Status(this, "Borrando el respaldo del " + b.When.ToString("dd/MM/yyyy"));
                        if (DrvClean.DeleteBackup(b)) { okB++; freed += b.Size; L("   ✔ borrado el respaldo del " + b.When.ToString("dd/MM/yyyy HH:mm") + " (" + Sys.Fmt(b.Size) + ")"); }
                        else L("   ✖ no se pudo borrar " + b.Folder);
                    }
                }
                Brand.Percent(this, 100);
                L(""); L("Terminado: " + okD + " drivers quitados, " + okG + " dispositivos fantasma quitados" + (bks.Count > 0 ? ", " + okB + " respaldos borrados" : "") + "  ·  " + Sys.Fmt(freed) + " liberados.");
                bool allOk = okD == drv.Count && okG == gh.Count && okB == bks.Count;
                Brand.Done(this, allOk ? "Limpieza de drivers terminada" : "Limpieza de drivers terminada, con avisos",
                    okD + " de " + drv.Count + " drivers antiguos quitados, " + okG + " de " + gh.Count + " dispositivos fantasma" + (bks.Count > 0 ? ", " + okB + " de " + bks.Count + " respaldos borrados" : "") + ".\n" + Sys.Fmt(freed) + " liberados." +
                    (allOk ? "" : "\nLos que Windows considera en uso no se tocaron (ver el registro)."), allOk);
                UI(delegate { busy = false; string keep = log.Text; Analyze(); log.Text = keep; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
