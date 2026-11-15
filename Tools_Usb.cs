using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ RECUPERAR USB (virus de accesos directos)
    // El virus esconde los archivos (oculto + sistema), deja accesos directos que lo ejecutan, se copia al PC para
    // arrancar con Windows y reinfecta cada USB. Aquí se ataca todo: procesos, arranque, cuarentena, archivos y vacuna.
    // Nada se borra: lo sospechoso se mueve a la cuarentena con un registro de dónde estaba.
    static class UsbFix
    {
        public class Threat { public string Path, Reason; }
        public class StartItem { public string Display, Command, RegHive, RegKey, RegValue, FilePath; }
        public class ProcItem { public int Pid; public string Name, Line; }
        public class Scan
        {
            public string Root; public int Files, Folders;
            public List<string> Hidden = new List<string>();
            public List<string> BlankFolders = new List<string>();
            public List<Threat> Threats = new List<Threat>();
            public List<ProcItem> Procs = new List<ProcItem>();
            public List<StartItem> Startup = new List<StartItem>();
            public bool Vaccinated;
        }

        static readonly string[] ScriptExt = { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".scr", ".pif", ".bat", ".cmd", ".ps1" };
        static readonly string[] Launchers = { "cmd.exe", "wscript.exe", "cscript.exe", "rundll32.exe", "powershell.exe", "mshta.exe", "regsvr32.exe" };
        static readonly string[] Skip = { "System Volume Information", "$RECYCLE.BIN", "RECYCLER" };

        public static string QuarantineRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\Cuarentena USB"); } }

        // Unidades que se pueden revisar: extraíbles y discos externos (nunca la del sistema)
        public static List<DriveInfo> Drives()
        {
            string sys = Path.GetPathRoot(Environment.SystemDirectory);
            return DriveInfo.GetDrives().Where(d =>
            {
                try { return d.IsReady && !string.Equals(d.Name, sys, StringComparison.OrdinalIgnoreCase) && (d.DriveType == DriveType.Removable || d.DriveType == DriveType.Fixed); }
                catch { return false; }
            }).OrderBy(d => d.DriveType == DriveType.Removable ? 0 : 1).ThenBy(d => d.Name).ToList();
        }
        public static string Label(DriveInfo d)
        {
            string name = ""; try { name = d.VolumeLabel; } catch { }
            long size = 0; try { size = d.TotalSize; } catch { }
            return d.Name.TrimEnd('\\') + "  " + (name == "" ? "(sin nombre)" : name) + "  ·  " + Sys.Fmt(size) + "  ·  " + (d.DriveType == DriveType.Removable ? "USB / memoria" : "disco externo o secundario");
        }

        // Rutas «\\?\»: Windows las usa tal cual. Sin esto, una carpeta llamada «U+00A0» (la que crea el virus) se
        // interpreta como su carpeta padre y se leería la raíz en su lugar.
        static string X(string p) { return p.StartsWith(@"\\?\") ? p : @"\\?\" + p; }
        public static string D(string p) { return p.StartsWith(@"\\?\") ? p.Substring(4) : p; }

        static bool Blank(string name)
        {
            // nombre sin letras ni números (espacios raros, U+00A0, U+3164, «_»…): la carpeta donde el virus esconde todo
            return name.Length > 0 && !name.Any(char.IsLetterOrDigit);
        }
        static bool HS(FileAttributes a) { return (a & (FileAttributes.Hidden | FileAttributes.System)) != 0; }

        // ---------------------------------------------------------------- análisis
        public static Scan Analyze(string root, Action<string> status)
        {
            var s = new Scan { Root = root }; string xr = X(root);
            var folderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var d in Directory.GetDirectories(xr)) folderNames.Add(Path.GetFileName(d)); } catch { }
            string au = Path.Combine(xr, "autorun.inf");
            s.Vaccinated = Directory.Exists(au);
            if (File.Exists(au)) s.Threats.Add(new Threat { Path = au, Reason = "autorun.inf: ejecuta el virus al conectar la USB" });

            var stack = new Stack<string>(); stack.Push(xr);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] entries; try { entries = Directory.GetFileSystemEntries(dir); } catch { continue; }
                foreach (var e in entries)
                {
                    string name = Path.GetFileName(e);
                    if (dir == xr && Skip.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) continue;
                    if (dir == xr && s.Vaccinated && string.Equals(name, "autorun.inf", StringComparison.OrdinalIgnoreCase)) continue;
                    FileAttributes at; try { at = File.GetAttributes(e); } catch { continue; }
                    bool isDir = (at & FileAttributes.Directory) != 0;
                    if (isDir)
                    {
                        s.Folders++;
                        if ((at & FileAttributes.ReparsePoint) == 0) stack.Push(e);
                        if (HS(at)) s.Hidden.Add(e);
                        if (dir == xr && Blank(name)) s.BlankFolders.Add(e);
                        continue;
                    }
                    s.Files++;
                    if (s.Files % 500 == 0 && status != null) status("Revisando " + s.Files + " archivos…");
                    if (HS(at)) s.Hidden.Add(e);
                    string ext = Path.GetExtension(e).ToLower();
                    if (ext == ".lnk") { string why = BadShortcut(D(e), root); if (why != null) s.Threats.Add(new Threat { Path = e, Reason = why }); }
                    else if (dir == xr && ScriptExt.Contains(ext)) s.Threats.Add(new Threat { Path = e, Reason = "script en la raíz de la USB (" + ext + ")" });
                    else if (ext == ".exe" && dir == xr && HS(at)) s.Threats.Add(new Threat { Path = e, Reason = "programa escondido en la raíz" });
                    else if (ext == ".exe" && folderNames.Contains(Path.GetFileNameWithoutExtension(e))) s.Threats.Add(new Threat { Path = e, Reason = "programa con el mismo nombre que una carpeta (se disfraza de carpeta)" });
                    else if (ScriptExt.Contains(ext) && HS(at)) s.Threats.Add(new Threat { Path = e, Reason = "script escondido (" + ext + ")" });
                }
            }
            if (status != null) status("Revisando procesos y arranque de Windows…");
            s.Procs = Processes(root);
            s.Startup = StartupItems(root);
            return s;
        }

        // Acceso directo falso: lanza cmd/wscript/rundll32…, o un script/programa de la propia USB
        static string BadShortcut(string lnk, string root)
        {
            string target = "", args = "";
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                target = Convert.ToString(sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null));
                args = Convert.ToString(sc.GetType().InvokeMember("Arguments", BindingFlags.GetProperty, null, sc, null));
                Release(sc); Release(sh);
            }
            catch { return null; }
            string tn = Path.GetFileName(target ?? "").ToLower(), all = (target + " " + args).ToLower();
            if (Launchers.Contains(tn)) return "acceso directo que ejecuta " + tn + (args.Length > 0 ? " " + Short(args) : "");
            if (ScriptExt.Any(x => all.Contains(x)) && all.Contains(root.Substring(0, 2).ToLower())) return "acceso directo que ejecuta un script de la USB";
            if (target.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Path.GetExtension(target).ToLower() == ".exe" && HS(SafeAttr(target))) return "acceso directo a un programa escondido de la USB";
            return null;
        }
        static void Release(object o) { try { System.Runtime.InteropServices.Marshal.ReleaseComObject(o); } catch { } }
        static FileAttributes SafeAttr(string p) { try { return File.GetAttributes(p); } catch { return 0; } }
        static string Short(string s) { return s.Length > 70 ? s.Substring(0, 70) + "…" : s; }

        // Procesos que corren desde la USB, o scripts lanzados por wscript/cscript/mshta desde la USB, AppData o Temp
        static List<ProcItem> Processes(string root)
        {
            var r = new List<ProcItem>(); int me = Process.GetCurrentProcess().Id;
            string drv = root.Substring(0, 2).ToLower();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process"))
                    foreach (ManagementObject m in q.Get())
                    {
                        int pid = Convert.ToInt32(m["ProcessId"]); if (pid == me) continue;
                        string name = Convert.ToString(m["Name"]), exe = Convert.ToString(m["ExecutablePath"]), line = Convert.ToString(m["CommandLine"]);
                        string ln = (line ?? "").ToLower(), nm = (name ?? "").ToLower();
                        bool fromUsb = exe.ToLower().StartsWith(drv);
                        bool script = (nm == "wscript.exe" || nm == "cscript.exe" || nm == "mshta.exe") &&
                                      (ln.Contains(drv + "\\") || ln.Contains("\\appdata\\") || ln.Contains("\\temp\\"));
                        if (fromUsb || script) r.Add(new ProcItem { Pid = pid, Name = name, Line = line });
                    }
            }
            catch { }
            return r;
        }

        // Arranque de Windows: lo que lance scripts o apunte a la USB
        static bool BadCommand(string cmd, string root)
        {
            string c = (cmd ?? "").ToLower(); string drv = root.Substring(0, 2).ToLower();
            if (c.Contains(drv + "\\")) return true;
            bool launcher = c.Contains("wscript") || c.Contains("cscript") || c.Contains("mshta");
            bool scriptFile = new[] { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta" }.Any(x => c.Contains(x + " ") || c.EndsWith(x) || c.Contains(x + "\""));
            return launcher && scriptFile || scriptFile && (c.Contains("\\appdata\\") || c.Contains("\\temp\\"));
        }
        static List<StartItem> StartupItems(string root)
        {
            var r = new List<StartItem>();
            var keys = new[] {
                new { H = Registry.CurrentUser, N = "HKCU", K = @"Software\Microsoft\Windows\CurrentVersion\Run" },
                new { H = Registry.CurrentUser, N = "HKCU", K = @"Software\Microsoft\Windows\CurrentVersion\RunOnce" },
                new { H = Registry.LocalMachine, N = "HKLM", K = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run" },
                new { H = Registry.LocalMachine, N = "HKLM", K = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" } };
            foreach (var k in keys)
                try
                {
                    using (var rk = k.H.OpenSubKey(k.K))
                        if (rk != null)
                            foreach (string v in rk.GetValueNames())
                            {
                                string cmd = Convert.ToString(rk.GetValue(v));
                                if (BadCommand(cmd, root)) r.Add(new StartItem { Display = k.N + "\\…\\" + Path.GetFileName(k.K) + "  «" + v + "»", Command = cmd, RegHive = k.N, RegKey = k.K, RegValue = v });
                            }
                }
                catch { }
            foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
                try
                {
                    foreach (var f in Directory.GetFiles(dir))
                    {
                        string ext = Path.GetExtension(f).ToLower(), cmd = f;
                        if (ext == ".ini") continue;
                        if (ext == ".lnk")
                        {
                            string why = BadShortcut(f, root); if (why == null) continue; cmd = why;
                        }
                        else if (!ScriptExt.Contains(ext) && ext != ".exe") continue;
                        else if (ext == ".exe") continue;      // un .exe en Inicio suele ser legítimo: no se toca
                        r.Add(new StartItem { Display = "Inicio: " + Path.GetFileName(f), Command = cmd, FilePath = f });
                    }
                }
                catch { }
            return r;
        }

        // ---------------------------------------------------------------- acciones
        public static string NewQuarantine()
        {
            string d = Path.Combine(QuarantineRoot, DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"));
            Directory.CreateDirectory(d); return d;
        }
        static void Note(string q, string line) { try { File.AppendAllText(Path.Combine(q, "registro.txt"), line + "\r\n", Encoding.UTF8); } catch { } }

        public static int KillProcs(Scan s, Action<string> log)
        {
            int n = 0;
            foreach (var p in s.Procs)
                try { Process.GetProcessById(p.Pid).Kill(); n++; log("   ✔ cerrado " + p.Name + " (" + p.Pid + ")  " + Short(p.Line ?? "")); }
                catch (Exception ex) { log("   ✖ " + p.Name + ": " + ex.Message); }
            return n;
        }

        public static int CleanStartup(Scan s, string q, Action<string> log)
        {
            int n = 0;
            foreach (var it in s.Startup)
                try
                {
                    if (it.FilePath != null)
                    {
                        string dst = Path.Combine(q, "Inicio - " + Path.GetFileName(it.FilePath) + ".cuarentena");
                        File.Move(it.FilePath, dst); Note(q, "INICIO  " + it.FilePath + "  ->  " + dst);
                    }
                    else
                    {
                        var hive = it.RegHive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
                        using (var k = hive.OpenSubKey(it.RegKey, true)) k.DeleteValue(it.RegValue, false);
                        Note(q, "REGISTRO  " + it.RegHive + "\\" + it.RegKey + "  «" + it.RegValue + "» = " + it.Command);
                    }
                    n++; log("   ✔ quitado del arranque: " + it.Display);
                }
                catch (Exception ex) { log("   ✖ " + it.Display + ": " + ex.Message); }
            return n;
        }

        public static int QuarantineThreats(Scan s, string q, Action<string> log)
        {
            int n = 0;
            foreach (var t in s.Threats)
                try
                {
                    if (!File.Exists(t.Path)) continue;
                    try { File.SetAttributes(t.Path, FileAttributes.Normal); } catch { }
                    string rel = Rel(s, t.Path).Replace('\\', '_').Replace(':', '_');
                    string dst = Path.Combine(q, rel + ".cuarentena");
                    for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(q, rel + " (" + i + ").cuarentena");
                    File.Copy(t.Path, dst); File.Delete(t.Path);                // copiar y borrar: la cuarentena está en otro disco
                    Note(q, "ARCHIVO  " + D(t.Path) + "  ->  " + dst + "   (" + t.Reason + ")");
                    n++; log("   ✔ a cuarentena: " + Rel(s, t.Path) + "  — " + t.Reason);
                }
                catch (Exception ex) { log("   ✖ " + D(t.Path) + ": " + ex.Message); }
            return n;
        }

        public static string Rel(Scan s, string p) { p = D(p); return p.StartsWith(s.Root, StringComparison.OrdinalIgnoreCase) ? p.Substring(s.Root.Length) : p; }

        // Saca el contenido de la carpeta sin nombre a la raíz (si un nombre ya existe, se le agrega « (2)»)
        public static int RescueBlank(Scan s, Action<string> log)
        {
            int n = 0;
            foreach (var b in s.BlankFolders)
            {
                try { File.SetAttributes(b, FileAttributes.Directory); } catch { }
                string[] items; try { items = Directory.GetFileSystemEntries(b); } catch { continue; }
                foreach (var it in items)
                    try
                    {
                        bool dir = Directory.Exists(it); string name = Path.GetFileName(it), dst = Path.Combine(X(s.Root), name);
                        for (int i = 2; File.Exists(dst) || Directory.Exists(dst); i++)
                            dst = Path.Combine(X(s.Root), dir ? name + " (" + i + ")" : Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
                        if (dir) Directory.Move(it, dst); else File.Move(it, dst);
                        n++;
                    }
                    catch (Exception ex) { log("   ✖ " + Rel(s, it) + ": " + ex.Message); }
                try { if (!Directory.EnumerateFileSystemEntries(b).Any()) Directory.Delete(b); } catch { }
                log("   ✔ sacados " + n + " elementos de la carpeta escondida");
            }
            return n;
        }

        public static int Unhide(string root, bool vaccinated, Action<string> log, Action<string> status)
        {
            string xr = X(root); int n = 0, err = 0; var stack = new Stack<string>(); stack.Push(xr);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] entries; try { entries = Directory.GetFileSystemEntries(dir); } catch { continue; }
                foreach (var e in entries)
                {
                    string name = Path.GetFileName(e);
                    if (dir == xr && Skip.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) continue;
                    if (dir == xr && string.Equals(name, "autorun.inf", StringComparison.OrdinalIgnoreCase) && Directory.Exists(e)) continue;     // la vacuna se queda oculta
                    FileAttributes at; try { at = File.GetAttributes(e); } catch { continue; }
                    bool isDir = (at & FileAttributes.Directory) != 0;
                    if (isDir && (at & FileAttributes.ReparsePoint) == 0) stack.Push(e);
                    if (!HS(at)) continue;
                    try { File.SetAttributes(e, at & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly)); n++; if (n % 200 == 0 && status != null) status("Mostrando archivos: " + n + "…"); }
                    catch { err++; }
                }
            }
            log("   ✔ " + n + " archivos y carpetas visibles otra vez" + (err > 0 ? " (" + err + " no se pudieron)" : ""));
            return n;
        }

        // Carpeta autorun.inf con una subcarpeta de nombre reservado: el virus ya no puede crear ni borrar el archivo
        public static bool Vaccinate(string root, Action<string> log)
        {
            try
            {
                string au = Path.Combine(X(root), "autorun.inf");
                if (File.Exists(au)) { File.SetAttributes(au, FileAttributes.Normal); File.Delete(au); }
                Directory.CreateDirectory(au);
                Sys.Run("cmd.exe", "/c mkdir \"" + au + "\\con\\\"", null, 15000, false);
                File.SetAttributes(au, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly);
                log("   ✔ USB vacunada (carpeta autorun.inf protegida)"); return true;
            }
            catch (Exception ex) { log("   ✖ no se pudo vacunar: " + ex.Message); return false; }
        }

        public static bool AutoplayOff()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer")) return k != null && Convert.ToInt32(k.GetValue("NoDriveTypeAutoRun", 0)) == 255; }
            catch { return false; }
        }
        public static void DisableAutoplay(Action<string> log)
        {
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer")) k.SetValue("NoDriveTypeAutoRun", 255, RegistryValueKind.DWord);
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers")) k.SetValue("DisableAutoplay", 1, RegistryValueKind.DWord);
                log("   ✔ reproducción automática desactivada en este PC");
            }
            catch (Exception ex) { log("   ✖ " + ex.Message); }
        }

        public static string DefenderExe()
        {
            string p = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
            return File.Exists(p) ? p : null;
        }
        public static void DefenderScan(string root, Action<string> log)
        {
            string mp = DefenderExe(); if (mp == null) { log("   ✖ Windows Defender no está disponible"); return; }
            int rc = Sys.Run(mp, "-Scan -ScanType 3 -File \"" + root.TrimEnd('\\') + "\\\"", delegate (string l) { l = l.Trim(); if (l.Length > 0) log("   " + l); }, 3600000, false);
            log(rc == 0 ? "   ✔ Defender no encontró amenazas" : rc == 2 ? "   ⚠ Defender encontró amenazas y las trató (ver Seguridad de Windows > Historial de protección)" : "   ⚠ Defender terminó con código " + rc);
        }
    }

    class UsbFixForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo, bScan, bQ; ComboBox drive; volatile bool busy;
        UsbFix.Scan scan; List<DriveInfo> drives = new List<DriveInfo>();
        SelCard cProc, cStart, cThreat, cBlank, cUnhide, cVac, cAuto, cDef;

        public UsbFixForm() : base("Recuperar USB", "Quita el virus de accesos directos: lo detiene, limpia el PC, pone en cuarentena lo sospechoso y devuelve tus archivos", 1180, 780)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "elige la USB", "", Brand.Green);
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(46), BackColor = Brand.Bg };
            var lbl = new Label { Text = "Unidad:", AutoSize = true, Location = new Point(Sc(14), Sc(15)), ForeColor = Brand.Dark };
            drive = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(72), Sc(11)), Width = Sc(520) };
            bScan = Btn("Analizar", false, 110); bScan.Location = new Point(Sc(602), Sc(9));
            top.Controls.AddRange(new Control[] { lbl, drive, bScan });
            list = new CardList(Sc) { MaxColumns = 2, MinCardWidth = 380 };
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(210), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Limpiar y recuperar", true, 190); bQ = Btn("Abrir cuarentena", false, 150);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bQ, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bQ }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, top, logHost, bar, strip); place();
            bGo.Enabled = false;
            bScan.Click += delegate { Analyze(); };
            drive.SelectedIndexChanged += delegate { if (!busy && drive.Focused) Analyze(); };
            bGo.Click += delegate { Go(); };
            bQ.Click += delegate { try { Directory.CreateDirectory(UsbFix.QuarantineRoot); Process.Start("explorer.exe", "\"" + UsbFix.QuarantineRoot + "\""); } catch { } };
            Shown += delegate { LoadDrives(true); };
        }

        // Se actualiza la lista al conectar o quitar una USB
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            int ev = m.Msg == 0x0219 ? m.WParam.ToInt32() : 0;
            if ((ev == 0x8000 || ev == 0x8004) && !busy)      // WM_DEVICECHANGE: llegada / retiro
                BeginInvoke((MethodInvoker)delegate { LoadDrives(ev == 0x8000); });
        }

        void LoadDrives(bool analyze)
        {
            string prev = drive.SelectedIndex >= 0 && drive.SelectedIndex < drives.Count ? drives[drive.SelectedIndex].Name : null;
            drives = UsbFix.Drives(); drive.Items.Clear();
            foreach (var d in drives) drive.Items.Add(UsbFix.Label(d));
            if (drives.Count == 0) { list.Clear(); list.Note("Conecta la USB: aparecerá aquí sola."); strip.Set("—", "no hay USB conectada", "", Brand.Muted); bGo.Enabled = false; return; }
            int i = prev == null ? 0 : Math.Max(0, drives.FindIndex(d => d.Name == prev));
            drive.SelectedIndex = i;
            if (analyze || prev == null || drives[i].Name != prev) Analyze();
        }

        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void Analyze()
        {
            if (busy || drive.SelectedIndex < 0) return;
            string root = drives[drive.SelectedIndex].Name;
            busy = true; bGo.Enabled = false; bScan.Enabled = false; log.Clear(); st.Text = "Analizando " + root + "…";
            L("Analizando " + root + " …");
            var th = Brand.Work(this, delegate ()
            {
                var s = UsbFix.Analyze(root, delegate (string t) { Brand.Status(this, t); });
                UI(delegate { scan = s; Render(s); busy = false; bScan.Enabled = true; });
            });
            th.IsBackground = true; th.Start();
        }

        void Render(UsbFix.Scan s)
        {
            log.Clear();
            L(s.Root + ": " + s.Files + " archivos y " + s.Folders + " carpetas revisados.");
            foreach (var t in s.Threats) L("  ⚠ " + UsbFix.Rel(s, t.Path) + "  — " + t.Reason);
            foreach (var p in s.Procs) L("  ⚠ proceso " + p.Name + " (" + p.Pid + ")  " + (p.Line ?? ""));
            foreach (var it in s.Startup) L("  ⚠ arranque: " + it.Display + "  →  " + it.Command);
            foreach (var b in s.BlankFolders) L("  ⚠ carpeta escondida sin nombre (" + string.Join(" ", Path.GetFileName(b).Select(ch => "U+" + ((int)ch).ToString("X4")).ToArray()) + ")");
            if (s.Hidden.Count > 0) L("  · " + s.Hidden.Count + " archivos o carpetas ocultos");

            list.SuspendLayout(); list.Clear();
            list.Header("Detener y limpiar el virus");
            cProc = Card(s.Procs.Count > 0, "Detener el virus", s.Procs.Count > 0 ? s.Procs.Count + " en ejecución: " + string.Join(", ", s.Procs.Select(p => p.Name).Distinct().ToArray()) : "No hay procesos sospechosos en ejecución", "", s.Procs.Count);
            cStart = Card(s.Startup.Count > 0, "Limpiar el arranque del PC", s.Startup.Count > 0 ? string.Join(" · ", s.Startup.Select(x => x.Display).Take(3).ToArray()) : "Windows no arranca nada sospechoso", "", s.Startup.Count);
            cThreat = Card(s.Threats.Count > 0, "Mover a cuarentena lo sospechoso", s.Threats.Count > 0 ? "Accesos directos falsos, scripts, autorun.inf y programas disfrazados (no se borra: se puede recuperar)" : "No hay accesos directos falsos ni scripts", "", s.Threats.Count);
            list.Header("Recuperar los archivos");
            int inside = 0; foreach (var b in s.BlankFolders) try { inside += Directory.GetFileSystemEntries(b).Length; } catch { }
            cBlank = Card(s.BlankFolders.Count > 0, "Sacar los archivos de la carpeta escondida", s.BlankFolders.Count > 0 ? inside + " elementos dentro de una carpeta sin nombre: se pasan a la raíz" : "No hay carpeta escondida sin nombre", "", s.BlankFolders.Count);
            cUnhide = Card(s.Hidden.Count > 0, "Mostrar los archivos ocultos", s.Hidden.Count > 0 ? s.Hidden.Count + " archivos o carpetas con atributo oculto/sistema" : "No hay archivos ocultos", "", s.Hidden.Count);
            list.Header("Proteger");
            cVac = Card(!s.Vaccinated, "Vacunar la USB", s.Vaccinated ? "Ya está vacunada" : "Carpeta autorun.inf protegida: el virus ya no puede crear ese archivo", "", -1);
            if (s.Vaccinated) cVac.SetRight("✔ vacunada", 1);
            bool ap = UsbFix.AutoplayOff();
            cAuto = Card(!ap, "Desactivar la reproducción automática en este PC", ap ? "Ya está desactivada" : "Así una USB infectada no se ejecuta sola al conectarla", "", -1);
            if (ap) cAuto.SetRight("✔ desactivada", 1);
            bool def = UsbFix.DefenderExe() != null;
            cDef = Card(false, "Analizar la USB con Windows Defender", def ? "Busca otros virus además del de accesos directos. Tarda según el tamaño" : "Windows Defender no está disponible en este equipo", "", -1);
            cDef.Enabled = def;
            list.ResumeLayout(); list.Fit();

            int bad = s.Threats.Count + s.Procs.Count + s.Startup.Count + s.BlankFolders.Count;
            strip.Set(bad > 0 ? bad.ToString() : s.Hidden.Count > 0 ? s.Hidden.Count.ToString() : "✔",
                      bad > 0 ? "señales del virus" : s.Hidden.Count > 0 ? "archivos ocultos" : "la USB está limpia",
                      s.Root + "  ·  " + s.Files + " archivos  ·  " + s.Hidden.Count + " ocultos  ·  cuarentena en ProgramData\\GigaTech", bad > 0 ? Color.FromArgb(180, 35, 30) : Brand.Green);
            st.Text = bad > 0 || s.Hidden.Count > 0 ? "Revisa lo marcado y pulsa «Limpiar y recuperar»." : "No se encontró nada. Puedes vacunarla igualmente.";
            bGo.Enabled = true;
        }

        SelCard Card(bool check, string title, string sub, string glyph, int count)
        {
            var c = list.Add(title, sub, glyph, null, check);
            if (count > 0) c.SetRight(count.ToString(), 3); else if (count == 0) { c.SetRight("✔ nada", 1); c.Checked = false; }
            if (check && count != 0) c.SetBadge("Recomendado", 1);
            return c;
        }

        void Go()
        {
            if (busy || scan == null) return;
            var s = scan; bool proc = cProc.Checked, start = cStart.Checked, thr = cThreat.Checked, blank = cBlank.Checked, unh = cUnhide.Checked, vac = cVac.Checked, auto = cAuto.Checked, def = cDef.Checked && cDef.Enabled;
            if (!(proc || start || thr || blank || unh || vac || auto || def)) { st.Text = "Marca al menos una opción."; return; }
            busy = true; bGo.Enabled = false; bScan.Enabled = false; log.Clear();
            var th = Brand.Work(this, delegate ()
            {
                string q = (thr && s.Threats.Count > 0) || (start && s.Startup.Count > 0) ? UsbFix.NewQuarantine() : null;
                int steps = 8, i = 0; Action<string> step = delegate (string t) { Brand.Percent(this, i++ * 100 / steps); Brand.Status(this, t); L("▶ " + t); };
                if (proc && s.Procs.Count > 0) { step("Deteniendo el virus"); UsbFix.KillProcs(s, L); }
                if (start && s.Startup.Count > 0) { step("Limpiando el arranque del PC"); UsbFix.CleanStartup(s, q, L); }
                if (thr && s.Threats.Count > 0) { step("Moviendo a cuarentena"); UsbFix.QuarantineThreats(s, q, L); }
                if (blank && s.BlankFolders.Count > 0) { step("Sacando los archivos de la carpeta escondida"); UsbFix.RescueBlank(s, L); }
                if (unh) { step("Mostrando los archivos ocultos"); UsbFix.Unhide(s.Root, s.Vaccinated, L, delegate (string t) { Brand.Status(this, t); }); }
                if (vac) { step("Vacunando la USB"); UsbFix.Vaccinate(s.Root, L); }
                if (auto) { step("Desactivando la reproducción automática"); UsbFix.DisableAutoplay(L); }
                if (def) { step("Analizando con Windows Defender (puede tardar)"); UsbFix.DefenderScan(s.Root, L); }
                Brand.Percent(this, 100);
                if (q != null) L("Cuarentena: " + q);
                L(""); L("Revisando otra vez…");
                var again = UsbFix.Analyze(s.Root, null);
                int left = again.Threats.Count + again.Procs.Count + again.Startup.Count + again.BlankFolders.Count;
                L(left == 0 && again.Hidden.Count == 0 ? "✔ Listo: la USB quedó limpia y con los archivos visibles."
                  : "⚠ Quedan " + left + " señales y " + again.Hidden.Count + " ocultos (ver arriba). Si persisten, analiza con Defender o con el antivirus del cliente.");
                bool clean = left == 0 && again.Hidden.Count == 0;
                Brand.Done(this, clean ? "USB recuperada" : "USB revisada, con avisos",
                    clean ? "La USB quedó limpia y con los archivos visibles." + (q != null ? "\nLo quitado quedó en cuarentena: " + q : "")
                          : "Quedan " + left + " señales del virus y " + again.Hidden.Count + " archivos ocultos. Analiza con Defender o con el antivirus del cliente.", clean);
                UI(delegate
                {
                    busy = false; bScan.Enabled = true; scan = again;
                    string keep = log.Text; Render(again); log.Clear(); log.AppendText(keep);
                    try { Process.Start("explorer.exe", "\"" + s.Root + "\""); } catch { }
                });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
