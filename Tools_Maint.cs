using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ LIMPIADOR DE WINDOWS
    class CleanCat
    {
        public string Name, Note; public Func<List<string>> Dirs; public string[] Patterns; public bool Recycle, StopWU, Default = true;
        public long Size; public int Files;
    }

    static class CleanerCore
    {
        [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        static string E(string v) { return Environment.ExpandEnvironmentVariables(v); }
        static List<string> Exists(params string[] d) { return d.Where(Directory.Exists).ToList(); }

        // perfiles de navegador: User Data\Default, Profile 1, ...
        static List<string> BrowserDirs(string userData, params string[] sub)
        {
            var l = new List<string>();
            try
            {
                if (!Directory.Exists(userData)) return l;
                foreach (string p in Directory.GetDirectories(userData))
                {
                    string n = Path.GetFileName(p);
                    if (n != "Default" && !n.StartsWith("Profile ")) continue;
                    foreach (string s in sub) { string x = Path.Combine(p, s); if (Directory.Exists(x)) l.Add(x); }
                }
            }
            catch { }
            return l;
        }

        public static List<CleanCat> Categories()
        {
            string la = E("%LocalAppData%"), win = E("%SystemRoot%"), pd = E("%ProgramData%");
            return new List<CleanCat> {
                new CleanCat { Name = "Archivos temporales del usuario", Note = "%TEMP%", Dirs = delegate { return Exists(E("%TEMP%")); } },
                new CleanCat { Name = "Archivos temporales de Windows", Note = "C:\\Windows\\Temp", Dirs = delegate { return Exists(win + @"\Temp"); } },
                new CleanCat { Name = "Papelera de reciclaje", Note = "todas las unidades", Recycle = true },
                new CleanCat { Name = "Descargas de Windows Update", Note = "SoftwareDistribution\\Download (detiene el servicio un momento)", StopWU = true, Dirs = delegate { return Exists(win + @"\SoftwareDistribution\Download"); } },
                new CleanCat { Name = "Optimización de distribución (Delivery Optimization)", Note = "caché de actualizaciones entre equipos", Dirs = delegate { return Exists(win + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"); } },
                new CleanCat { Name = "Registros de Windows (CBS, DISM)", Note = "*.log antiguos", Patterns = new[] { "*.log", "*.cab" }, Dirs = delegate { return Exists(win + @"\Logs\CBS", win + @"\Logs\DISM"); } },
                new CleanCat { Name = "Informes de errores de Windows", Note = "WER", Dirs = delegate { return Exists(pd + @"\Microsoft\Windows\WER\ReportArchive", pd + @"\Microsoft\Windows\WER\ReportQueue", la + @"\Microsoft\Windows\WER"); } },
                new CleanCat { Name = "Volcados de memoria", Note = "Minidump, MEMORY.DMP", Default = false, Dirs = delegate { return Exists(win + @"\Minidump", win + @"\LiveKernelReports"); } },
                new CleanCat { Name = "Miniaturas e iconos en caché", Note = "thumbcache / iconcache (se regeneran solos)", Patterns = new[] { "thumbcache_*.db", "iconcache_*.db" }, Dirs = delegate { return Exists(la + @"\Microsoft\Windows\Explorer"); } },
                new CleanCat { Name = "Caché de Google Chrome", Note = "cierra Chrome antes", Dirs = delegate { return BrowserDirs(la + @"\Google\Chrome\User Data", "Cache", "Code Cache", "GPUCache"); } },
                new CleanCat { Name = "Caché de Microsoft Edge", Note = "cierra Edge antes", Dirs = delegate { return BrowserDirs(la + @"\Microsoft\Edge\User Data", "Cache", "Code Cache", "GPUCache"); } },
                new CleanCat { Name = "Caché de Mozilla Firefox", Note = "cierra Firefox antes", Dirs = delegate
                {
                    var l = new List<string>(); string root = la + @"\Mozilla\Firefox\Profiles";
                    try { if (Directory.Exists(root)) foreach (string p in Directory.GetDirectories(root)) { string c = p + @"\cache2"; if (Directory.Exists(c)) l.Add(c); } } catch { }
                    return l;
                } },
            };
        }

        // ---- medir
        public static void Measure(CleanCat c)
        {
            long size = 0; int files = 0;
            if (c.Recycle)
            {
                try { var i = new SHQUERYRBINFO(); i.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)); if (SHQueryRecycleBin(null, ref i) == 0) { size = i.i64Size; files = (int)i.i64NumItems; } } catch { }
            }
            else foreach (string d in c.Dirs()) size += Sum(d, c.Patterns, ref files);
            c.Size = size; c.Files = files;
        }

        public static long Sum(string dir, string[] pats, ref int count)
        {
            long total = 0;
            try
            {
                if (pats == null) foreach (string f in Directory.GetFiles(dir)) { try { total += new FileInfo(f).Length; count++; } catch { } }
                else foreach (string p in pats) foreach (string f in Directory.GetFiles(dir, p)) { try { total += new FileInfo(f).Length; count++; } catch { } }
                foreach (string s in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    total += Sum(s, pats, ref count);
                }
            }
            catch { }
            return total;
        }

        // ---- limpiar: devuelve bytes liberados
        public static long DeleteContents(string dir, string[] pats, ref int failed)
        {
            long freed = 0;
            try
            {
                var files = new List<string>();
                if (pats == null) files.AddRange(Directory.GetFiles(dir)); else foreach (string p in pats) files.AddRange(Directory.GetFiles(dir, p));
                foreach (string f in files)
                {
                    try { long len = new FileInfo(f).Length; File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); freed += len; } catch { failed++; }
                }
                foreach (string s in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    freed += DeleteContents(s, pats, ref failed);
                    if (pats == null) { try { Directory.Delete(s, false); } catch { } }
                }
            }
            catch { failed++; }
            return freed;
        }

        public static long Clean(CleanCat c, Action<string> log)
        {
            long freed = 0; int failed = 0;
            if (c.Recycle)
            {
                try { SHEmptyRecycleBin(IntPtr.Zero, null, 7); freed = c.Size; } catch { }
                return freed;
            }
            if (c.StopWU) Sys.Run("net.exe", "stop wuauserv", null);
            foreach (string d in c.Dirs()) freed += DeleteContents(d, c.Patterns, ref failed);
            if (c.StopWU) Sys.Run("net.exe", "start wuauserv", null);
            if (failed > 0 && log != null) log("   " + failed + " elementos en uso no se pudieron borrar (normal)");
            return freed;
        }
    }

    class CleanerForm : ToolBase
    {
        ListView lv; List<CleanCat> cats; Label st, total; Button bScan, bClean, bAll; volatile bool busy;

        public CleanerForm() : base("Limpiador de Windows", "Libera espacio: temporales, cachés, papelera y registros", 780, 520)
        {
            cats = CleanerCore.Categories();
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lv.Columns.Add("Qué se limpia", Sc(340)); lv.Columns.Add("Tamaño", Sc(90)); lv.Columns.Add("Archivos", Sc(80)); lv.Columns.Add("Detalle", Sc(240));
            foreach (var c in cats) { var it = new ListViewItem(new[] { c.Name, "…", "", c.Note }) { Checked = c.Default, Tag = c }; lv.Items.Add(it); }
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(4)) }; host.Controls.Add(lv);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(64) };
            bScan = Btn("Analizar", false, 100); bAll = Btn("Marcar todo", false, 110); bClean = Btn("Limpiar seleccionado", true, 170);
            var bCm = Btn("Liberador de Windows", false, 170);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(44)) };
            total = new Label { AutoSize = true, Font = Brand.Title(10f), ForeColor = Brand.Green, Location = new Point(Sc(12), Sc(12)) };
            bar.Controls.AddRange(new Control[] { bScan, bAll, bClean, bCm, st, total });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bClean, bCm, bAll, bScan }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar); place();
            bScan.Click += delegate { Scan(); };
            bAll.Click += delegate { bool v = lv.Items.Cast<ListViewItem>().Any(i => !i.Checked); foreach (ListViewItem i in lv.Items) i.Checked = v; bAll.Text = v ? "Desmarcar todo" : "Marcar todo"; };
            bCm.Click += delegate { try { Process.Start("cleanmgr.exe"); } catch { } };
            bClean.Click += delegate { Clean(); };
            lv.ItemChecked += delegate { UpdateTotal(); };
            Shown += delegate { Scan(); };
        }

        void UpdateTotal()
        {
            long s = lv.CheckedItems.Cast<ListViewItem>().Sum(i => ((CleanCat)i.Tag).Size);
            total.Text = "Seleccionado: " + Sys.Fmt(s);
        }

        void Scan()
        {
            if (busy) return; busy = true; bScan.Enabled = bClean.Enabled = false; st.Text = "Analizando…";
            var th = Brand.Work(this, delegate ()
            {
                var todos = lv.Items.Cast<ListViewItem>().ToList(); int hecho = 0;
                Brand.Percent(this, 0);
                foreach (ListViewItem it in todos)
                {
                    var c = (CleanCat)it.Tag; CleanerCore.Measure(c); Brand.Percent(this, ++hecho * 100 / todos.Count);
                    UI(delegate { it.SubItems[1].Text = Sys.Fmt(c.Size); it.SubItems[2].Text = c.Files > 0 ? c.Files.ToString("N0") : ""; UpdateTotal(); });
                }
                UI(delegate { busy = false; bScan.Enabled = bClean.Enabled = true; st.Text = "Análisis terminado"; UpdateTotal(); });
            });
            th.IsBackground = true; th.Start();
        }

        void Clean()
        {
            if (busy) return;
            var sel = lv.CheckedItems.Cast<ListViewItem>().Select(i => (CleanCat)i.Tag).ToList();
            if (sel.Count == 0) return;
            if (MessageBox.Show(this, "Se borrarán los archivos de:\n\n" + string.Join("\n", sel.Select(c => "  • " + c.Name).ToArray()) + "\n\nLos archivos en uso se omiten. ¿Continuar?", "Limpiar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bScan.Enabled = bClean.Enabled = false; st.Text = "Limpiando…";
            var th = Brand.Work(this, delegate ()
            {
                long freed = 0;
                int hecho = 0; Brand.Percent(this, 0);
                foreach (var c in sel) { UI(delegate { st.Text = "Limpiando: " + c.Name + "…"; }); freed += CleanerCore.Clean(c, null); Brand.Percent(this, ++hecho * 100 / sel.Count); }
                UI(delegate { busy = false; bScan.Enabled = bClean.Enabled = true; st.Text = "Liberado: " + Sys.Fmt(freed); busy = false; Scan(); });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ REPARADOR DE IMPRESION
    class PrinterFixForm : ActionForm
    {
        public PrinterFixForm() : base("Reparador de impresión", "Cola atascada, spooler y errores comunes de impresoras", 780, 600, 200)
        {
            StateProvider = State;
            AddAction("Vaciar cola y reiniciar spooler", delegate (Action<string> l) { FlushSpooler(l); },
                "Se cancelarán TODOS los trabajos pendientes de impresión y se reiniciará el servicio. ¿Continuar?", true, 230);
            AddAction("Reiniciar servicio de impresión", delegate (Action<string> l) { Sys.Run("net.exe", "stop spooler", l); Sys.Run("net.exe", "start spooler", l); }, null, false, 230);
            AddAction("Página de prueba (predeterminada)", delegate (Action<string> l)
            {
                string def = DefaultPrinter(); if (def == null) { l("No hay impresora predeterminada."); return; }
                Sys.Run("rundll32.exe", "printui.dll,PrintUIEntry /k /n\"" + def + "\"", l); l("Enviada a " + def);
            }, null, false, 240);
            AddAction("Arreglar error 0x0000011b (compartida)", delegate (Action<string> l)
            {
                Sys.Run("reg.exe", "add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\Print\" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f", l);
                l("Aplicado. Reinicia el spooler o el equipo.");
            }, "Desactiva el cifrado RPC obligatorio de impresión (corrige 0x0000011b al conectar a impresoras compartidas). ¿Aplicar?", false, 270);
            AddAction("Abrir impresoras de Windows", delegate (Action<string> l) { try { Process.Start("ms-settings:printers"); } catch { } }, null, false, 230);
        }

        static string DefaultPrinter()
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name FROM Win32_Printer WHERE Default=TRUE").Get()) return Convert.ToString(m["Name"]); } catch { }
            return null;
        }

        public static void FlushSpooler(Action<string> l)
        {
            Sys.Run("net.exe", "stop spooler", l);
            string dir = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\spool\PRINTERS"); int n = 0, bad = 0;
            try { foreach (string f in Directory.GetFiles(dir)) { try { File.Delete(f); n++; } catch { bad++; } } } catch (Exception ex) { l("No se pudo leer la cola: " + ex.Message); }
            l("Archivos de cola eliminados: " + n + (bad > 0 ? " (no se pudieron borrar " + bad + ")" : ""));
            Sys.Run("net.exe", "start spooler", l);
        }

        List<Item> State()
        {
            var r = new List<Item>();
            string spool = "?";
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT State, StartMode FROM Win32_Service WHERE Name='Spooler'").Get()) spool = (Convert.ToString(m["State"]) == "Running" ? "✔ en ejecución" : "✖ " + m["State"]) + "  (inicio " + m["StartMode"] + ")"; } catch { }
            r.Add(new Item("Servicio", "Cola de impresión (Spooler)", spool));
            int stuck = 0; try { stuck = Directory.GetFiles(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\spool\PRINTERS")).Length; } catch { }
            r.Add(new Item("Servicio", "Archivos en la cola", stuck == 0 ? "✔ ninguno" : "⚠ " + stuck + " (si no imprime, vacía la cola)"));
            var jobs = new Dictionary<string, int>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name FROM Win32_PrintJob").Get()) { string n = Convert.ToString(m["Name"]); n = n.Substring(0, Math.Max(0, n.LastIndexOf(','))); int c; jobs.TryGetValue(n, out c); jobs[n] = c + 1; } } catch { }
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name, Default, WorkOffline, PortName, PrinterStatus FROM Win32_Printer").Get().Cast<ManagementObject>().OrderBy(x => Convert.ToString(x["Name"])))
                {
                    string n = Convert.ToString(m["Name"]); int j; jobs.TryGetValue(n, out j);
                    bool off = m["WorkOffline"] != null && Convert.ToBoolean(m["WorkOffline"]);
                    r.Add(new Item("Impresoras", n + (Convert.ToBoolean(m["Default"]) ? "  (predeterminada)" : ""), (off ? "⚠ sin conexión" : "✔ en línea") + "   puerto " + m["PortName"] + (j > 0 ? "   ⚠ " + j + " trabajos" : "")));
                }
            }
            catch { }
            return r;
        }
    }

    // ============================================================ REPARAR WINDOWS (SFC / DISM / chkdsk / Windows Update)
    class WinRepairForm : ActionForm
    {
        public WinRepairForm() : base("Reparar Windows", "SFC, DISM, comprobación de disco y componentes de Windows Update", 820, 620, 150)
        {
            StateProvider = State;
            AddAction("SFC /scannow", delegate (Action<string> l) { l("Puede tardar 10-20 minutos…"); Sys.Run("sfc.exe", "/scannow", l, 3600000, true); }, null, false, 150);
            AddAction("DISM: comprobar estado", delegate (Action<string> l) { Sys.Run("dism.exe", "/Online /Cleanup-Image /CheckHealth", l); Sys.Run("dism.exe", "/Online /Cleanup-Image /ScanHealth", l, 3600000, false); }, null, false, 190);
            AddAction("DISM: reparar imagen", delegate (Action<string> l) { l("Necesita internet o Windows Update. Puede tardar bastante…"); Sys.Run("dism.exe", "/Online /Cleanup-Image /RestoreHealth", l, 5400000, false); }, null, false, 170);
            AddAction("Reparación completa (DISM + SFC)", delegate (Action<string> l)
            {
                Sys.Run("dism.exe", "/Online /Cleanup-Image /RestoreHealth", l, 5400000, false); l("— ahora SFC —"); Sys.Run("sfc.exe", "/scannow", l, 3600000, true);
                l("Terminado. Reinicia el equipo.");
            }, "Ejecuta DISM /RestoreHealth y luego SFC /scannow. Puede tardar una hora. ¿Continuar?", true, 240);
            AddAction("Comprobar disco C: (solo lectura)", delegate (Action<string> l) { Sys.Run("chkdsk.exe", "C:", l, 3600000, false); }, null, false, 230);
            AddAction("Programar chkdsk /f al reiniciar", delegate (Action<string> l)
            {
                Sys.Run("cmd.exe", "/c echo S| chkdsk C: /f", l); Sys.Run("cmd.exe", "/c echo Y| chkdsk C: /f", l);
                l("Se revisará C: en el próximo arranque.");
            }, "Se programará la reparación de C: en el próximo reinicio (el arranque tardará más). ¿Continuar?", false, 230);
            AddAction("Reiniciar Windows Update", delegate (Action<string> l)
            {
                foreach (string s in new[] { "wuauserv", "bits", "cryptsvc", "msiserver" }) Sys.Run("net.exe", "stop " + s, l);
                string win = Environment.ExpandEnvironmentVariables("%SystemRoot%"); string stamp = DateTime.Now.ToString("yyyyMMddHHmm");
                try { if (Directory.Exists(win + @"\SoftwareDistribution")) Directory.Move(win + @"\SoftwareDistribution", win + @"\SoftwareDistribution.bak" + stamp); l("SoftwareDistribution renombrada"); } catch (Exception ex) { l("SoftwareDistribution: " + ex.Message); }
                try { if (Directory.Exists(win + @"\System32\catroot2")) Directory.Move(win + @"\System32\catroot2", win + @"\System32\catroot2.bak" + stamp); l("catroot2 renombrada"); } catch (Exception ex) { l("catroot2: " + ex.Message); }
                foreach (string s in new[] { "cryptsvc", "bits", "wuauserv", "msiserver" }) Sys.Run("net.exe", "start " + s, l);
                l("Listo: Windows Update empezará de cero.");
            }, "Detiene los servicios de actualización y renombra sus carpetas de caché (se recrean solas). ¿Continuar?", false, 190);
        }

        static bool Pending(out string why)
        {
            why = "";
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) if (k != null) { why = "actualización de componentes"; return true; }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) if (k != null) { why = "Windows Update"; return true; }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager")) if (k != null && k.GetValue("PendingFileRenameOperations") != null) { why = "archivos pendientes de reemplazar"; return true; }
            }
            catch { }
            return false;
        }

        List<Item> State()
        {
            var r = new List<Item>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Caption, Version, OSArchitecture, LastBootUpTime FROM Win32_OperatingSystem").Get()) { r.Add(new Item("", "Sistema", m["Caption"] + "  " + m["Version"] + "  " + m["OSArchitecture"])); r.Add(new Item("", "Encendido desde", ManagementDateTimeConverter.ToDateTime(Convert.ToString(m["LastBootUpTime"])).ToString("dd/MM/yyyy HH:mm"))); } } catch { }
            string why; r.Add(new Item("", "Reinicio pendiente", Pending(out why) ? "⚠ sí (" + why + ")" : "✔ no"));
            try { var d = new DriveInfo("C"); r.Add(new Item("", "Espacio libre en C:", (d.AvailableFreeSpace < 5L * 1073741824 ? "⚠ " : "✔ ") + Sys.Fmt(d.AvailableFreeSpace) + " de " + Sys.Fmt(d.TotalSize))); } catch { }
            r.Add(new Item("", "Permisos", Sys.IsAdmin() ? "✔ administrador" : "✖ sin administrador (SFC/DISM no funcionarán)"));
            return r;
        }
    }

    // (el Control de Windows Update, con la postergación larga, está en Tools_Soporte.cs)

    // ============================================================ DESINSTALAR PROGRAMAS
    class ProgInfo { public string Name = "", Version = "", Publisher = "", Date = "", Uninstall = "", Quiet = "", Key = ""; public long SizeKb; public bool Hklm, V64; }

    static class ProgCore
    {
        public static List<ProgInfo> List()
        {
            var l = new List<ProgInfo>(); var seen = new HashSet<string>();
            Action<RegistryHive, RegistryView> scan = delegate (RegistryHive h, RegistryView v)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(h, v)) using (var u = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (u == null) return;
                        foreach (string n in u.GetSubKeyNames())
                            using (var k = u.OpenSubKey(n))
                            {
                                string name = Convert.ToString(k.GetValue("DisplayName")); if (string.IsNullOrWhiteSpace(name)) continue;
                                if (Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1 || k.GetValue("ParentKeyName") != null) continue;
                                string us = Convert.ToString(k.GetValue("UninstallString")); if (string.IsNullOrEmpty(us)) continue;
                                string key = name + "|" + Convert.ToString(k.GetValue("DisplayVersion")); if (!seen.Add(key)) continue;
                                string d = Convert.ToString(k.GetValue("InstallDate")); if (d.Length == 8) d = d.Substring(6, 2) + "/" + d.Substring(4, 2) + "/" + d.Substring(0, 4);
                                long sz = 0; try { sz = Convert.ToInt64(k.GetValue("EstimatedSize", 0)); } catch { }
                                l.Add(new ProgInfo { Name = name, Version = Convert.ToString(k.GetValue("DisplayVersion")), Publisher = Convert.ToString(k.GetValue("Publisher")), Date = d, Uninstall = us, Quiet = Convert.ToString(k.GetValue("QuietUninstallString")), SizeKb = sz, Key = n, Hklm = h == RegistryHive.LocalMachine, V64 = v == RegistryView.Registry64 });
                            }
                    }
                }
                catch { }
            };
            scan(RegistryHive.LocalMachine, RegistryView.Registry64); scan(RegistryHive.LocalMachine, RegistryView.Registry32); scan(RegistryHive.CurrentUser, RegistryView.Registry64);
            return l.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Command(ProgInfo p, bool quiet)
        {
            string us = p.Uninstall; var m = Regex.Match(us, @"\{[0-9A-Fa-f\-]{36}\}");
            if (us.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0 && m.Success) return "msiexec.exe /x " + m.Value + (quiet ? " /qn /norestart" : "");
            if (!quiet) return us;
            if (!string.IsNullOrEmpty(p.Quiet)) return p.Quiet;
            if (us.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) return us + " /VERYSILENT /NORESTART";
            return null;
        }
    }

    class UninstallForm : ToolBase
    {
        ListView lv; TextBox filter; Label st; List<ProgInfo> all = new List<ProgInfo>(); int sortCol = 0; bool desc;

        public UninstallForm() : base("Desinstalar programas", "Lista de programas instalados con desinstalación normal o silenciosa", 900, 580)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(40) };
            top.Controls.Add(new Label { Text = "Filtrar", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(12), Sc(13)) });
            filter = new TextBox { Location = new Point(Sc(58), Sc(9)), Width = Sc(300) }; top.Controls.Add(filter);
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false };
            lv.Columns.Add("Programa", Sc(330)); lv.Columns.Add("Versión", Sc(110)); lv.Columns.Add("Editor", Sc(180)); lv.Columns.Add("Instalado", Sc(80)); lv.Columns.Add("Tamaño", Sc(80));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            var bU = Btn("Desinstalar", true, 110); var bQ = Btn("Silenciosa", false, 100); var bX = Btn("Exportar lista", false, 120); var bR = Btn("Actualizar", false, 100);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bU, bQ, bX, bR, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bU, bQ, bX, bR }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar, top); place();
            lv.ColumnClick += delegate (object s, ColumnClickEventArgs e) { if (e.Column == sortCol) desc = !desc; else { sortCol = e.Column; desc = false; } Fill(); };
            filter.TextChanged += delegate { Fill(); };
            bR.Click += delegate { Load(); };
            bU.Click += delegate { Uninstall(false); };
            bQ.Click += delegate { Uninstall(true); };
            lv.DoubleClick += delegate { Uninstall(false); };
            bX.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "Programas_" + Environment.MachineName + ".csv" })
                    if (d.ShowDialog() == DialogResult.OK)
                        File.WriteAllLines(d.FileName, new[] { "Programa;Versión;Editor;Instalado;Tamaño KB" }.Concat(all.Select(p => p.Name + ";" + p.Version + ";" + p.Publisher + ";" + p.Date + ";" + p.SizeKb)).ToArray(), Encoding.UTF8);
            };
            Shown += delegate { Load(); };
        }

        void Load()
        {
            st.Text = "Leyendo…";
            var th = Brand.Work(this, delegate () { var l = ProgCore.List(); UI(delegate { all = l; Fill(); }); });
            th.IsBackground = true; th.Start();
        }

        void Fill()
        {
            string f = filter.Text.Trim().ToLowerInvariant();
            IEnumerable<ProgInfo> q = all.Where(p => f == "" || p.Name.ToLowerInvariant().Contains(f) || p.Publisher.ToLowerInvariant().Contains(f));
            Func<ProgInfo, object> key = delegate (ProgInfo p) { switch (sortCol) { case 1: return p.Version; case 2: return p.Publisher; case 3: return p.Date.Length == 10 ? p.Date.Substring(6) + p.Date.Substring(3, 2) + p.Date.Substring(0, 2) : ""; case 4: return p.SizeKb; default: return p.Name; } };
            q = desc ? q.OrderByDescending(key) : q.OrderBy(key);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var p in q) lv.Items.Add(new ListViewItem(new[] { p.Name, p.Version, p.Publisher, p.Date, p.SizeKb > 0 ? Sys.Fmt(p.SizeKb * 1024) : "" }) { Tag = p });
            lv.EndUpdate(); st.Text = lv.Items.Count + " programas";
        }

        void Uninstall(bool quiet)
        {
            if (lv.SelectedItems.Count == 0) return; var p = (ProgInfo)lv.SelectedItems[0].Tag;
            string cmd = ProgCore.Command(p, quiet);
            if (cmd == null) { MessageBox.Show(this, "Este programa no tiene desinstalación silenciosa conocida. Usa «Desinstalar».", "Silenciosa"); return; }
            if (MessageBox.Show(this, "¿Desinstalar " + p.Name + "?", "Desinstalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            st.Text = "Desinstalando " + p.Name + "…";
            var th = Brand.Work(this, delegate ()
            {
                try { var ps = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = quiet }); ps.WaitForExit(30 * 60 * 1000); } catch { }
                var l = ProgCore.List(); UI(delegate { all = l; Fill(); st.Text = "Listo"; });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ PROGRAMAS DE INICIO
    class StartupEntry { public string Name, Command, Source; public RegistryHive Hive; public string ApprovedPath, ValueName; }

    static class StartupCore
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Appr = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupEntry> List()
        {
            var l = new List<StartupEntry>();
            Action<RegistryHive, RegistryView, string, string, string> reg = delegate (RegistryHive h, RegistryView v, string src, string path, string approved)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(h, v)) using (var k = b.OpenSubKey(path))
                        if (k != null) foreach (string n in k.GetValueNames()) l.Add(new StartupEntry { Name = n, Command = Convert.ToString(k.GetValue(n)), Source = src, Hive = h, ApprovedPath = Appr + approved, ValueName = n });
                }
                catch { }
            };
            reg(RegistryHive.CurrentUser, RegistryView.Registry64, "Usuario", Run, "Run");
            reg(RegistryHive.LocalMachine, RegistryView.Registry64, "Equipo", Run, "Run");
            reg(RegistryHive.LocalMachine, RegistryView.Registry32, "Equipo (32 bits)", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run32");
            Action<string, string, RegistryHive> folder = delegate (string dir, string src, RegistryHive h)
            {
                try { if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir)) { if (Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue; l.Add(new StartupEntry { Name = Path.GetFileNameWithoutExtension(f), Command = f, Source = src, Hive = h, ApprovedPath = Appr + "StartupFolder", ValueName = Path.GetFileName(f) }); } } catch { }
            };
            folder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Carpeta Inicio (usuario)", RegistryHive.CurrentUser);
            folder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Carpeta Inicio (equipo)", RegistryHive.LocalMachine);
            return l;
        }

        public static bool IsEnabled(StartupEntry e)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(e.Hive, RegistryView.Registry64)) using (var k = b.OpenSubKey(e.ApprovedPath))
                {
                    if (k == null) return true; var v = k.GetValue(e.ValueName) as byte[];
                    return v == null || v.Length == 0 || (v[0] & 1) == 0;
                }
            }
            catch { return true; }
        }

        public static void SetEnabled(StartupEntry e, bool on)
        {
            using (var b = RegistryKey.OpenBaseKey(e.Hive, RegistryView.Registry64)) using (var k = b.CreateSubKey(e.ApprovedPath))
            {
                var v = new byte[12]; v[0] = (byte)(on ? 0x02 : 0x03);
                if (!on) { long ft = DateTime.Now.ToFileTime(); Array.Copy(BitConverter.GetBytes(ft), 0, v, 4, 8); }
                k.SetValue(e.ValueName, v, RegistryValueKind.Binary);
            }
        }
    }

    class StartupForm : ToolBase
    {
        ListView lv; Label st; bool loading;

        public StartupForm() : base("Programas de inicio", "Qué se ejecuta al encender: activa o desactiva cada uno", 860, 520)
        {
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
            lv.Columns.Add("Programa", Sc(200)); lv.Columns.Add("Origen", Sc(150)); lv.Columns.Add("Comando", Sc(460));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(4)) }; host.Controls.Add(lv);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            var bT = Btn("Administrador de tareas", false, 190); var bF = Btn("Carpeta de inicio", false, 140); var bR = Btn("Actualizar", false, 100);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bT, bF, bR, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bT, bF, bR }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar); place();
            bR.Click += delegate { Load(); };
            bT.Click += delegate { try { Process.Start("taskmgr.exe", "/0 /startup"); } catch { } };
            bF.Click += delegate { try { Process.Start("explorer.exe", "shell:startup"); } catch { } };
            lv.ItemChecked += delegate (object s, ItemCheckedEventArgs e)
            {
                if (loading) return; var en = (StartupEntry)e.Item.Tag;
                try { StartupCore.SetEnabled(en, e.Item.Checked); st.Text = (e.Item.Checked ? "Activado: " : "Desactivado: ") + en.Name; }
                catch (Exception ex) { st.Text = "No se pudo cambiar: " + ex.Message; }
            };
            Shown += delegate { Load(); };
        }

        void Load()
        {
            loading = true; lv.Items.Clear();
            foreach (var e in StartupCore.List().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                lv.Items.Add(new ListViewItem(new[] { e.Name, e.Source, e.Command }) { Checked = StartupCore.IsEnabled(e), Tag = e });
            loading = false; st.Text = lv.Items.Count + " programas de inicio  ·  marcado = se ejecuta al iniciar";
        }
    }

    // ============================================================ KIT POST-FORMATEO (winget)
    class PostFormatForm : ToolBase
    {
        class App { public string Name, Id; public bool Def; public App(string n, string i, bool d) { Name = n; Id = i; Def = d; } }
        static readonly App[] Apps = {
            new App("Google Chrome", "Google.Chrome", true), new App("Mozilla Firefox", "Mozilla.Firefox", false), new App("7-Zip", "7zip.7zip", true),
            new App("VLC media player", "VideoLAN.VLC", true), new App("Adobe Acrobat Reader", "Adobe.Acrobat.Reader.64-bit", true), new App("Notepad++", "Notepad++.Notepad++", false),
            new App("RustDesk", "RustDesk.RustDesk", false), new App("AnyDesk", "AnyDeskSoftwareGmbH.AnyDesk", false), new App("Telegram", "Telegram.TelegramDesktop", false),
            new App("Zoom", "Zoom.Zoom", false), new App("LibreOffice", "TheDocumentFoundation.LibreOffice", false), new App("WinRAR", "RARLab.WinRAR", false),
            new App("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", false), new App("Java (Runtime)", "Oracle.JavaRuntimeEnvironment", false),
            new App(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", true), new App("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", true),
            new App("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", true) };

        ListView lv; RichTextBox log; Label st; Button bGo; volatile bool busy;

        public PostFormatForm() : base("Kit post-formateo", "Instala programas básicos en lote con winget", 780, 600)
        {
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Top, Height = Sc(240), BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lv.Columns.Add("Programa", Sc(300)); lv.Columns.Add("Id de winget", Sc(320));
            foreach (var a in Apps) lv.Items.Add(new ListViewItem(new[] { a.Name, a.Id }) { Checked = a.Def, Tag = a });
            var lvHost = new Panel { Dock = DockStyle.Top, Height = Sc(250), Padding = new Padding(Sc(12), Sc(10), Sc(12), 0) }; lvHost.Controls.Add(lv);
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Brand.Panel, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(6), Sc(12), Sc(4)) }; logHost.Controls.Add(log);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bGo = Btn("Instalar seleccionados", true, 180);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, st });
            bar.Resize += delegate { bGo.Location = new Point(bar.ClientSize.Width - Sc(12) - bGo.Width, Sc(8)); };
            Compose(logHost, bar, lvHost); bGo.Location = new Point(bar.ClientSize.Width - Sc(12) - bGo.Width, Sc(8));
            bGo.Click += delegate { Go(); };
            Shown += delegate { st.Text = HasWinget() ? "winget disponible" : "winget NO está instalado (Windows 10/11 recientes lo traen: instala «Instalador de aplicación» desde Microsoft Store)"; };
        }

        public static bool HasWinget()
        {
            string o = Sys.Out("cmd.exe", "/c where winget", 15000); return o.ToLower().Contains("winget.exe");
        }

        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void Go()
        {
            if (busy) return; var sel = lv.CheckedItems.Cast<ListViewItem>().Select(i => (App)i.Tag).ToList(); if (sel.Count == 0) return;
            if (MessageBox.Show(this, "Se instalarán " + sel.Count + " programas (necesita internet). ¿Continuar?", "Instalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = false; log.Clear();
            var th = Brand.Work(this, delegate ()
            {
                if (!HasWinget()) { L("winget no está disponible en este equipo."); UI(delegate { busy = false; bGo.Enabled = true; }); return; }
                int ok = 0, i = 0;
                foreach (var a in sel)
                {
                    i++; UI(delegate { st.Text = "Instalando " + a.Name + " (" + i + "/" + sel.Count + ")…"; }); L("▶ " + a.Name);
                    int rc = Sys.Run("winget.exe", "install --id " + a.Id + " -e --silent --accept-package-agreements --accept-source-agreements", delegate (string s) { if (s.Trim().Length > 3 && !s.Trim().StartsWith("-") && !s.Contains("█")) L("   " + s); }, 1800000, false);
                    if (rc == 0 || rc == unchecked((int)0x8A150061)) { ok++; L("   ✔ listo"); } else L("   ✖ código " + rc);
                }
                L(""); L("Terminado: " + ok + " de " + sel.Count + " instalados.");
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado"; });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ RESPALDO DE DATOS DEL CLIENTE
    // Reg = nombre del valor en "User Shell Folders" donde Windows guarda la ruta REAL de esa carpeta (puede estar movida a otro disco u OneDrive)
    class BackupItem { public string Name, Rel, Reg; public string[] ExcludeDirs; public BackupItem(string n, string r, params string[] x) { Name = n; Rel = r; ExcludeDirs = x; } public BackupItem Known(string reg) { Reg = reg; return this; } }
    // Perfil de usuario a respaldar: nombre y carpeta (en cualquier disco)
    class BackupProfile { public string Name, Path; public override string ToString() { return string.Equals(Path, System.IO.Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") + @"\Users", Name), StringComparison.OrdinalIgnoreCase) ? Name : Name + "   (" + Path + ")"; } }

    class BackupForm : ToolBase
    {
        static readonly BackupItem[] Items = {
            new BackupItem("Escritorio", "Desktop").Known("Desktop"), new BackupItem("Documentos", "Documents").Known("Personal"), new BackupItem("Descargas", "Downloads").Known("{374DE290-123F-4565-9164-39C4925E467B}|{7D83EE9B-2244-4E70-B1F5-5393042AF1E4}"),
            new BackupItem("Imágenes", "Pictures").Known("My Pictures"), new BackupItem("Música", "Music").Known("My Music"), new BackupItem("Videos", "Videos").Known("My Video"), new BackupItem("Favoritos", "Favorites").Known("Favorites"),
            new BackupItem("Firefox (perfiles)", @"AppData\Roaming\Mozilla\Firefox", "cache2"),
            new BackupItem("Firmas de Outlook", @"AppData\Roaming\Microsoft\Signatures"),
            new BackupItem("Notas adhesivas", @"AppData\Local\Packages\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe\LocalState") };

        ComboBox cUser; TextBox tDest; ListView lv; RichTextBox log; Label st; Button bSim, bRun, bRes, bSize; volatile bool busy;

        public BackupForm() : base("Respaldo de datos del cliente", "Copia (y restaura) escritorio, documentos y perfiles de navegador", 860, 640)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(84) };
            top.Controls.Add(new Label { Text = "Usuario", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(8)) });
            cUser = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(12), Sc(24)), Width = Sc(190), DropDownWidth = Sc(460) };
            var bOther = Btn("…", false, 36); bOther.Location = new Point(Sc(206), Sc(21));
            top.Controls.Add(bOther);
            top.Controls.Add(new Label { Text = "Guardar en (disco externo o red)", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(250), Sc(8)) });
            tDest = new TextBox { Location = new Point(Sc(250), Sc(24)), Width = Sc(470) };
            var bBrowse = Btn("Elegir…", false, 90); bBrowse.Location = new Point(Sc(730), Sc(21));
            top.Controls.AddRange(new Control[] { cUser, tDest, bBrowse });
            top.Resize += delegate { bBrowse.Left = top.ClientSize.Width - Sc(12) - bBrowse.Width; tDest.Width = Math.Max(Sc(120), bBrowse.Left - Sc(8) - tDest.Left); };
            foreach (var bp in FindProfiles()) cUser.Items.Add(bp);
            int ix = -1; for (int i = 0; i < cUser.Items.Count; i++) if (string.Equals(((BackupProfile)cUser.Items[i]).Path, Environment.GetEnvironmentVariable("USERPROFILE"), StringComparison.OrdinalIgnoreCase)) ix = i;
            cUser.SelectedIndex = ix >= 0 ? ix : (cUser.Items.Count > 0 ? 0 : -1);
            // «…» = apuntar a mano a la carpeta de un usuario (otro disco, Windows viejo montado, etc.)
            bOther.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = "Carpeta del usuario (la que contiene Desktop, Documents, AppData…)" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string path = d.SelectedPath.TrimEnd('\\'); if (path.Length < 3) path = d.SelectedPath;
                    for (int i = 0; i < cUser.Items.Count; i++) if (string.Equals(((BackupProfile)cUser.Items[i]).Path, path, StringComparison.OrdinalIgnoreCase)) { cUser.SelectedIndex = i; return; }
                    cUser.Items.Add(new BackupProfile { Name = Path.GetFileName(path).Length > 0 ? Path.GetFileName(path) : path.Replace(":", "").Replace("\\", ""), Path = path }); cUser.SelectedIndex = cUser.Items.Count - 1;
                }
            };
            var chip = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(58)), Text = "Marca lo que quieres copiar. Se crea una carpeta con el nombre del equipo y la fecha." };
            top.Controls.Add(chip);

            lv = new ListView { BackColor = Brand.Panel, View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Top, Height = Sc(230), BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lv.Columns.Add("Qué copiar", Sc(240)); lv.Columns.Add("Tamaño", Sc(100)); lv.Columns.Add("Ruta", Sc(440));
            foreach (var it in Items) lv.Items.Add(new ListViewItem(new[] { it.Name, "", "" }) { Checked = it.Rel.IndexOf("AppData") < 0 || it.Name.StartsWith("Firmas"), Tag = it });
            var lvHost = new Panel { Dock = DockStyle.Top, Height = Sc(240), Padding = new Padding(Sc(12), Sc(4), Sc(12), 0) }; lvHost.Controls.Add(lv);
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Brand.Panel, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(6), Sc(12), Sc(4)) }; logHost.Controls.Add(log);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bSize = Btn("Calcular tamaños", false, 150); bSim = Btn("Simular", false, 90); bRes = Btn("Restaurar…", false, 110); bRun = Btn("Respaldar", true, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bSize, bSim, bRes, bRun, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRun, bRes, bSim, bSize }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(logHost, bar, lvHost, top); place();

            cUser.SelectedIndexChanged += delegate { ShowPaths(); };
            bBrowse.Click += delegate { using (var d = new FolderBrowserDialog { Description = "Carpeta donde guardar el respaldo" }) if (d.ShowDialog(this) == DialogResult.OK) tDest.Text = d.SelectedPath; };
            bSize.Click += delegate { Sizes(); };
            bSim.Click += delegate { Backup(true); };
            bRun.Click += delegate { Backup(false); };
            bRes.Click += delegate { Restore(); };
            ShowPaths();
        }

        string Profile() { return cUser.SelectedIndex < 0 ? null : ((BackupProfile)cUser.SelectedItem).Path; }
        string UserName() { return cUser.SelectedIndex < 0 ? "" : ((BackupProfile)cUser.SelectedItem).Name; }

        // Perfiles de TODOS los discos: los registrados en Windows (ProfileList, donde sea que estén) + \Users de cada disco fijo
        // (por ejemplo un Windows viejo conectado como segundo disco).
        static List<BackupProfile> FindProfiles()
        {
            var r = new List<BackupProfile>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate (string path)
            {
                try
                {
                    path = Environment.ExpandEnvironmentVariables(path ?? "").TrimEnd('\\'); if (path.Length < 4 || !Directory.Exists(path) || !seen.Add(path)) return;
                    string n = Path.GetFileName(path); string[] skip = { "Public", "Default", "Default User", "All Users", "defaultuser0", "WsiAccount" };
                    if (skip.Contains(n, StringComparer.OrdinalIgnoreCase) || path.IndexOf(@"\systemprofile", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf(@"\ServiceProfiles", StringComparison.OrdinalIgnoreCase) >= 0) return;
                    r.Add(new BackupProfile { Name = n, Path = path });
                }
                catch { }
            };
            try { using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")) if (pl != null) foreach (string sid in pl.GetSubKeyNames()) using (var k = pl.OpenSubKey(sid)) if (k != null) add(Convert.ToString(k.GetValue("ProfileImagePath"))); } catch { }
            try { foreach (var dr in DriveInfo.GetDrives()) if (dr.DriveType == DriveType.Fixed && dr.IsReady) { string u = Path.Combine(dr.RootDirectory.FullName, "Users"); if (Directory.Exists(u)) foreach (string d in Directory.GetDirectories(u)) add(d); } } catch { }
            return r.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Ruta REAL de cada carpeta del usuario: Windows la guarda en su registro (User Shell Folders) y el técnico o OneDrive pueden haberla movido
        // a otro disco. Si el usuario no ha iniciado sesión se carga su NTUSER.DAT un momento (reg load) y se descarga.
        static readonly Dictionary<string, Dictionary<string, string>> ShellCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, string> LoadShell(string profile)
        {
            Dictionary<string, string> m;
            if (ShellCache.TryGetValue(profile, out m)) return m;
            m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            const string Sub = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
            Action<RegistryKey> read = delegate (RegistryKey k)
            {
                if (k == null) return;
                foreach (string v in k.GetValueNames())
                {
                    string s = k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string; if (string.IsNullOrEmpty(s)) continue;
                    s = Regex.Replace(s, "%USERPROFILE%", profile.Replace("$", "$$"), RegexOptions.IgnoreCase);
                    if (s.IndexOf('%') >= 0) continue;                      // variable que no se puede resolver para otro usuario: se usa la ruta normal
                    m[v] = s;
                }
            };
            try
            {
                string sid = null;
                using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    if (pl != null) foreach (string s in pl.GetSubKeyNames()) using (var k = pl.OpenSubKey(s)) if (k != null && string.Equals(Convert.ToString(k.GetValue("ProfileImagePath")).TrimEnd('\\'), profile, StringComparison.OrdinalIgnoreCase)) { sid = s; break; }
                bool ok = false;
                if (sid != null) using (var k = Registry.Users.OpenSubKey(sid + "\\" + Sub)) if (k != null) { read(k); ok = true; }      // sesión cargada
                if (!ok)
                {
                    string dat = Path.Combine(profile, "NTUSER.DAT");
                    if (File.Exists(dat) && Sys.Run("reg.exe", "load HKU\\GT_RESPALDO \"" + dat + "\"", null, 20000, false) == 0)
                    {
                        try { using (var k = Registry.Users.OpenSubKey("GT_RESPALDO\\" + Sub)) read(k); }
                        finally { for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); if (Sys.Run("reg.exe", "unload HKU\\GT_RESPALDO", null, 20000, false) == 0) break; Thread.Sleep(400); } }
                    }
                }
            }
            catch { }
            ShellCache[profile] = m; return m;
        }

        // Carpeta de origen de un elemento para ese perfil: la real del registro si existe, si no la clásica dentro del perfil
        static string Src(string profile, BackupItem b)
        {
            if (b.Reg != null)
            {
                var map = LoadShell(profile);
                foreach (string name in b.Reg.Split('|')) { string v; if (map.TryGetValue(name, out v) && Directory.Exists(v)) return v; }    // Reg admite varios nombres alternos separados por |
            }
            return Path.Combine(profile, b.Rel);
        }
        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void ShowPaths()
        {
            string p = Profile(); if (p == null) return;
            foreach (ListViewItem i in lv.Items) { var b = (BackupItem)i.Tag; string src = Src(p, b); i.SubItems[2].Text = src; i.SubItems[1].Text = Directory.Exists(src) ? "" : "no existe"; }
        }

        void Sizes()
        {
            string p = Profile(); if (p == null || busy) return; st.Text = "Calculando tamaños…"; bSize.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                var todos = lv.Items.Cast<ListViewItem>().ToList(); int hecho = 0; Brand.Percent(this, 0);
                foreach (ListViewItem i in todos)
                {
                    Brand.Percent(this, hecho++ * 100 / todos.Count);
                    var b = (BackupItem)i.Tag; string src = Src(p, b); if (!Directory.Exists(src)) continue;
                    long c = 0; long s = SpaceScanner.DirSize(src, ref c, delegate { return IsDisposed; });
                    UI(delegate { i.SubItems[1].Text = Sys.Fmt(s); });
                }
                UI(delegate { st.Text = "Tamaños calculados"; bSize.Enabled = true; });
            });
            th.IsBackground = true; th.Start();
        }

        static string Q(string s) { return "\"" + s.TrimEnd('\\') + "\""; }

        static string RoboArgs(string src, string dst, BackupItem b, bool dry)
        {
            string x = b.ExcludeDirs != null && b.ExcludeDirs.Length > 0 ? " /XD " + string.Join(" ", b.ExcludeDirs.Select(d => Q(d)).ToArray()) : "";
            return Q(src) + " " + Q(dst) + " /E /XJ /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NP /NDL /NJH /MT:8 /XF Thumbs.db desktop.ini" + x + (dry ? " /L" : "");
        }

        void Backup(bool dry)
        {
            if (busy) return; string p = Profile(); string dest = tDest.Text.Trim();
            if (p == null || dest == "") { st.Text = "Elige el usuario y la carpeta de destino"; return; }
            var sel = lv.CheckedItems.Cast<ListViewItem>().Select(i => (BackupItem)i.Tag).Where(b => Directory.Exists(Src(p, b))).ToList();
            if (sel.Count == 0) { st.Text = "No hay nada que copiar"; return; }
            string root = Path.Combine(dest, Environment.MachineName + "_" + UserName() + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
            busy = true; bRun.Enabled = bSim.Enabled = bRes.Enabled = bSize.Enabled = false; log.Clear(); st.Text = dry ? "Simulando…" : "Copiando…";
            var th = Brand.Work(this, delegate ()
            {
                try
                {
                    L((dry ? "SIMULACIÓN (no se copia nada) → " : "Respaldo → ") + root);
                    if (!dry) { Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "Respaldo_info.txt"), "Equipo: " + Environment.MachineName + "\r\nUsuario: " + UserName() + "\r\nCarpeta de origen: " + p + "\r\nFecha: " + DateTime.Now + "\r\nElementos: " + string.Join(", ", sel.Select(b => b.Name).ToArray()) + "\r\n", Encoding.UTF8); }
                    int bad = 0, hecho = 0; Brand.Percent(this, 0);
                    foreach (var b in sel)
                    {
                        Brand.Percent(this, hecho++ * 100 / sel.Count);
                        L(""); L("▶ " + b.Name);
                        string dst = Path.Combine(root, b.Name.Replace(" (perfil)", "").Replace(" (perfiles)", ""));
                        int rc = Sys.Run("robocopy.exe", RoboArgs(Src(p, b), dst, b, dry), delegate (string s) { L("   " + s.Trim()); }, 6 * 3600000, false);
                        if (rc >= 8) { bad++; L("   ✖ errores al copiar (código " + rc + ")"); }
                    }
                    L(""); L(bad == 0 ? "✔ Terminado sin errores." : "⚠ Terminado con " + bad + " elementos con errores.");
                }
                catch (Exception ex) { L("ERROR: " + ex.Message); }
                UI(delegate { busy = false; bRun.Enabled = bSim.Enabled = bRes.Enabled = bSize.Enabled = true; st.Text = "Listo"; });
            });
            th.IsBackground = true; th.Start();
        }

        void Restore()
        {
            if (busy) return; string p = Profile(); if (p == null) return;
            string src; using (var d = new FolderBrowserDialog { Description = "Carpeta del respaldo (la que contiene Escritorio, Documentos…)" }) { if (d.ShowDialog(this) != DialogResult.OK) return; src = d.SelectedPath; }
            var plan = Items.Select(b => new { b, dir = Path.Combine(src, b.Name.Replace(" (perfil)", "").Replace(" (perfiles)", "")) }).Where(x => Directory.Exists(x.dir)).ToList();
            if (plan.Count == 0) { MessageBox.Show(this, "Esa carpeta no parece un respaldo de GigaTech.", "Restaurar"); return; }
            if (MessageBox.Show(this, "Se copiará hacia el perfil de " + UserName() + " (" + p + "):\n\n" + string.Join("\n", plan.Select(x => "  • " + x.b.Name).ToArray()) + "\n\nLos archivos existentes más antiguos se reemplazan. Cierra Chrome/Edge/Firefox antes. ¿Continuar?", "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bRun.Enabled = bSim.Enabled = bRes.Enabled = bSize.Enabled = false; log.Clear(); st.Text = "Restaurando…";
            var th = Brand.Work(this, delegate ()
            {
                int hecho = 0; Brand.Percent(this, 0);
                foreach (var x in plan)
                {
                    Brand.Percent(this, hecho++ * 100 / plan.Count);
                    L("▶ " + x.b.Name);
                    string dst = Src(p, x.b);
                    int rc = Sys.Run("robocopy.exe", Q(x.dir) + " " + Q(dst) + " /E /XJ /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NP /NDL /NJH /MT:8", delegate (string s) { L("   " + s.Trim()); }, 6 * 3600000, false);
                    if (rc >= 8) L("   ✖ errores (código " + rc + ")");
                }
                L(""); L("✔ Restauración terminada.");
                UI(delegate { busy = false; bRun.Enabled = bSim.Enabled = bRes.Enabled = bSize.Enabled = true; st.Text = "Listo"; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
