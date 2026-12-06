using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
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
        public class StartItem { public string Display, Command, RegHive, RegKey, RegValue, FilePath, TargetExe; }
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

        public static bool Blank(string name)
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
                    else if (ScriptExt.Contains(ext) && HS(at)) s.Threats.Add(new Threat { Path = e, Reason = "script escondido (" + ext + ")" });
                }
            }
            RootDecoys(s, xr, folderNames);
            if (status != null) status("Revisando procesos y arranque de Windows…");
            s.Procs = Processes(root);
            s.Startup = StartupItems(root);
            return s;
        }

        // Gusano que se disfraza de carpetas: mete todo en una carpeta oculta+sistema (nombre en blanco o al azar, p. ej.
        // «RpjLsDtaW») y deja en la raíz un .exe por cada carpeta o programa, con su nombre e icono. Cada copia cambia
        // unos bytes (hash distinto) pero todas miden igual. Su cuerpo queda dentro de la carpeta con otro nombre al azar.
        static void RootDecoys(Scan s, string xr, HashSet<string> folderNames)
        {
            var known = new HashSet<string>(s.Threats.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = delegate (string p, string why) { if (known.Add(p)) s.Threats.Add(new Threat { Path = p, Reason = why }); };
            string[] files, dirs;
            try { files = Directory.GetFiles(xr); dirs = Directory.GetDirectories(xr); } catch { return; }
            var exes = files.Where(f => Path.GetExtension(f).ToLower() == ".exe").ToList();

            // nombres de lo que hay dentro de cada carpeta oculta+sistema de la raíz
            var inside = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs)
            {
                string n = Path.GetFileName(d);
                if (Skip.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)) || string.Equals(n, "autorun.inf", StringComparison.OrdinalIgnoreCase)) continue;
                if (!HS(SafeAttr(d)) && !Blank(n)) continue;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var c in Directory.GetFileSystemEntries(d)) { string cn = Path.GetFileName(c); set.Add(cn); set.Add(Path.GetFileNameWithoutExtension(cn)); } } catch { }
                inside[d] = set;
            }

            var decoys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in exes)
            {
                string fn = Path.GetFileName(e), bn = Path.GetFileNameWithoutExtension(e);
                // la carpeta escondida donde está el original se marca para rescatarla, sea cual sea la señal que delató la copia
                var hit = inside.FirstOrDefault(kv => kv.Value.Contains(fn) || kv.Value.Contains(bn));
                if (hit.Key != null && !s.BlankFolders.Contains(hit.Key, StringComparer.OrdinalIgnoreCase)) s.BlankFolders.Add(hit.Key);
                string stamp = VirusStamp(e);
                if (stamp != null) { decoys.Add(e); add(e, "copia del virus: lleva su marca en las propiedades (empresa «" + stamp + "», versión 0.0.0.0)"); }
                else if (folderNames.Contains(bn)) { decoys.Add(e); add(e, "programa con el mismo nombre que una carpeta (se disfraza de carpeta)"); }
                else if (hit.Key != null) { decoys.Add(e); add(e, "copia del virus con el nombre de «" + bn + "», que está escondido en «" + Path.GetFileName(hit.Key) + "»"); }
            }

            // varias copias del mismo tamaño creadas casi a la vez (el gusano se copia a sí mismo)
            foreach (var g in exes.Select(e => new FileInfo(e)).GroupBy(f => f.Length).Where(g => g.Count() >= 3))
            {
                var t = g.Select(f => f.CreationTimeUtc).ToList();
                if ((t.Max() - t.Min()).TotalMinutes > 10) continue;
                foreach (var f in g) { decoys.Add(f.FullName); add(f.FullName, "una de " + g.Count() + " copias del mismo programa (" + Sys.Fmt(g.Key) + ") creadas a la vez: el virus copiándose"); }
            }

            // el cuerpo del virus dentro de la carpeta escondida: programa con nombre al azar que no tiene «disfraz» en la raíz
            var decoyNames = new HashSet<string>(decoys.Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            foreach (var c in s.BlankFolders)
            {
                string[] cf; try { cf = Directory.GetFiles(c); } catch { continue; }
                foreach (var f in cf)
                {
                    string ext = Path.GetExtension(f).ToLower(), bn = Path.GetFileNameWithoutExtension(f);
                    if ((ext == ".exe" || ext == ".scr" || ext == ".dll" || ScriptExt.Contains(ext)) && !decoyNames.Contains(bn) && RandomName(bn))
                        add(f, "programa con nombre al azar dentro de la carpeta escondida: el cuerpo del virus");
                }
            }
        }
        // Los disfraces que fabrica el virus llevan versión 0.0.0.0 y como empresa un nombre al azar (con eso evita
        // volver a infectar sus propias copias). Devuelve esa «empresa», o null si el programa no la tiene.
        public static string VirusStamp(string exe)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(D(exe));
                string co = (v.CompanyName ?? "").Trim();
                return (v.FileVersion ?? "").Trim() == "0.0.0.0" && RandomName(co) ? co : null;
            }
            catch { return null; }
        }

        // Programa compilado con AutoIt (lo usan muchos virus de USB). Solo se lee el archivo, nunca se ejecuta.
        public static bool IsAutoIt(string exe)
        {
            try
            {
                var fi = new FileInfo(exe);
                if (!fi.Exists || fi.Length > 15 * 1024 * 1024) return false;
                string t = Encoding.ASCII.GetString(File.ReadAllBytes(exe));
                return t.Contains("AU3!EA06") || t.Contains("AU3!EA05");
            }
            catch { return false; }
        }

        // Programa que arranca desde AppData, Temp, ProgramData o Public y es un virus de AutoIt o una copia marcada
        static bool UserDir(string p) { string l = (p ?? "").ToLower(); return l.Contains("\\appdata\\") || l.Contains("\\temp\\") || l.Contains("\\programdata\\") || l.Contains("\\users\\public\\"); }
        public static bool SuspiciousExe(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe) || !UserDir(exe)) return false;
            if (Path.GetFileName(exe).StartsWith("winlogoo", StringComparison.OrdinalIgnoreCase)) return true;     // nombre fijo del troyano de USB visto en 2026
            return VirusStamp(exe) != null || IsAutoIt(exe);
        }
        // Primer programa de una línea de comandos: «"C:\a b\x.exe" -s» o «C:\x.exe /y»
        static string CmdExe(string cmd)
        {
            cmd = (cmd ?? "").Trim();
            if (cmd.StartsWith("\"")) { int q = cmd.IndexOf('"', 1); return q > 0 ? cmd.Substring(1, q - 1) : null; }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); return i > 0 ? cmd.Substring(0, i + 4) : null;
        }
        static string LnkTarget(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                string target = Convert.ToString(sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null));
                Release(sc); Release(sh); return target;
            }
            catch { return null; }
        }
        // Acceso .url que abre un archivo local («URL=file:///C:/Users/…/winlogoo2.exe»)
        static string UrlTarget(string url)
        {
            try
            {
                foreach (string line in File.ReadAllLines(url))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    {
                        string u = line.Substring(4).Trim();
                        if (u.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return new Uri(u).LocalPath;
                        if (u.Length > 2 && u[1] == ':') return u;
                    }
            }
            catch { }
            return null;
        }

        // Servidores de control de virus de USB ya analizados: se bloquean en el archivo hosts para que no reciban órdenes
        public static readonly string[] KnownC2 = { "winmicrosoft.sytes.net" };
        public static List<string> C2NotBlocked()
        {
            var r = new List<string>(KnownC2);
            try
            {
                if (File.Exists(HostsForm.HostsPath))
                    foreach (string line in File.ReadAllLines(HostsForm.HostsPath))
                    {
                        string l = line.Trim(); int h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h);
                        var parts = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1"))
                            r.RemoveAll(x => parts.Skip(1).Contains(x, StringComparer.OrdinalIgnoreCase));
                    }
            }
            catch { }
            return r;
        }
        public static void BlockC2(Action<string> log)
        {
            var add = C2NotBlocked(); if (add.Count == 0) { log("   ✔ los servidores del virus ya estaban bloqueados"); return; }
            try
            {
                string hp = HostsForm.HostsPath;
                if (File.Exists(hp)) { File.Copy(hp, hp + ".gigatech_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak", true); File.SetAttributes(hp, FileAttributes.Normal); }
                string cur = File.Exists(hp) ? File.ReadAllText(hp, Encoding.UTF8) : "";
                var sb = new StringBuilder(cur); if (cur.Length > 0 && !cur.EndsWith("\n")) sb.Append("\r\n");
                foreach (var h in add) sb.Append("0.0.0.0 " + h + "    # GigaTech: servidor de control de un virus de USB\r\n");
                File.WriteAllText(hp, sb.ToString(), new UTF8Encoding(false));
                log("   ✔ bloqueado en el archivo hosts: " + string.Join(", ", add.ToArray()));
            }
            catch (Exception ex) { log("   ✖ no se pudo escribir el archivo hosts: " + ex.Message + " (el antivirus puede protegerlo)"); }
        }

        // «lzAXrNifF», «RpjLsDtaW»: solo letras, mayúsculas y minúsculas mezcladas sin forma de palabra
        static bool RandomName(string n)
        {
            if (n.Length < 5 || n.Length > 16 || !n.All(char.IsLetter)) return false;
            if (Regex.IsMatch(n, "^[A-Z]?[a-z]+([A-Z][a-z]{2,})*$")) return false;     // palabras normales: «CajaGigaTech», «setupTool»
            int up = n.Count(char.IsUpper), lo = n.Count(char.IsLower), flips = 0;
            for (int i = 1; i < n.Length; i++) if (char.IsUpper(n[i]) != char.IsUpper(n[i - 1])) flips++;
            return up >= 2 && lo >= 2 && flips >= 4;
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
                        bool trojan = !fromUsb && !script && SuspiciousExe(exe);      // la copia que el virus deja en AppData
                        if (fromUsb || script || trojan) r.Add(new ProcItem { Pid = pid, Name = name, Line = line });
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
                                string cmd = Convert.ToString(rk.GetValue(v)), exe = CmdExe(cmd);
                                bool trojan = SuspiciousExe(exe);
                                if (BadCommand(cmd, root) || trojan) r.Add(new StartItem { Display = k.N + "\\…\\" + Path.GetFileName(k.K) + "  «" + v + "»", Command = cmd, RegHive = k.N, RegKey = k.K, RegValue = v, TargetExe = trojan ? exe : null });
                            }
                }
                catch { }
            foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
                try
                {
                    foreach (var f in Directory.GetFiles(dir))
                    {
                        string ext = Path.GetExtension(f).ToLower(), cmd = f, target = null;
                        if (ext == ".ini") continue;
                        if (ext == ".lnk")
                        {
                            string why = BadShortcut(f, root);
                            if (why == null) { string t = LnkTarget(f); if (!SuspiciousExe(t)) continue; target = t; why = "abre " + t + " (virus de AutoIt escondido en el perfil)"; }
                            cmd = why;
                        }
                        else if (ext == ".url")
                        {
                            // el troyano de USB se pone en Inicio como «winlogoo.url» apuntando a su copia en AppData
                            string t = UrlTarget(f);
                            if (t == null || !(SuspiciousExe(t) || t.StartsWith(root, StringComparison.OrdinalIgnoreCase))) continue;
                            target = SuspiciousExe(t) ? t : null; cmd = "abre " + t;
                        }
                        else if (!ScriptExt.Contains(ext) && ext != ".exe") continue;
                        else if (ext == ".exe") { if (!SuspiciousExe(f)) continue; cmd = "virus de AutoIt en la carpeta de Inicio"; }   // un .exe en Inicio suele ser legítimo: solo si es claramente el virus
                        r.Add(new StartItem { Display = "Inicio: " + Path.GetFileName(f), Command = cmd, FilePath = f, TargetExe = target });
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
                    // y el programa del virus al que apuntaba (ya detenido en el paso anterior)
                    if (it.TargetExe != null && File.Exists(it.TargetExe))
                    {
                        string dst = Path.Combine(q, "PC - " + Path.GetFileName(it.TargetExe) + ".cuarentena");
                        try { File.SetAttributes(it.TargetExe, FileAttributes.Normal); } catch { }
                        File.Move(it.TargetExe, dst); Note(q, "PROGRAMA  " + it.TargetExe + "  ->  " + dst);
                        log("   ✔ a cuarentena: " + it.TargetExe);
                    }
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
        CardList list; VerdictBanner strip; RichTextBox log; Panel logHost; Label st; Button bGo, bScan, bQ; ComboBox drive; volatile bool busy;
        UsbFix.Scan scan; List<DriveInfo> drives = new List<DriveInfo>();
        SelCard cProc, cStart, cThreat, cBlank, cUnhide, cVac, cAuto, cHosts, cDef;

        public UsbFixForm() : base("Recuperar USB", "Quita el virus de accesos directos y de carpetas disfrazadas: lo detiene, limpia el PC, pone en cuarentena lo sospechoso y devuelve tus archivos", 1180, 860)
        {
            strip = new VerdictBanner(Sc); strip.Busy("Buscando USB…", "Leyendo las unidades conectadas", "");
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
            if (drives.Count == 0) { list.Clear(); list.Note("Conecta la USB: aparecerá aquí sola."); strip.Set(new Verdict(0, "Sin USB", "Conecta la USB: aparecerá aquí sola", "", "", "")); bGo.Enabled = false; return; }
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
            strip.Busy("Analizando USB…", "Buscando el virus en " + root + " y en este PC", "");
            L("Analizando " + root + " …");
            var th = Brand.Work(this, delegate ()
            {
                var s = UsbFix.Analyze(root, delegate (string t) { Brand.Plain(this, true); });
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
            foreach (var b in s.BlankFolders)
            {
                string bn = Path.GetFileName(b);
                L(UsbFix.Blank(bn) ? "  ⚠ carpeta escondida sin nombre (" + string.Join(" ", bn.Select(ch => "U+" + ((int)ch).ToString("X4")).ToArray()) + ")"
                            : "  ⚠ carpeta escondida «" + bn + "»: el virus metió ahí tus archivos");
            }
            if (s.Hidden.Count > 0) L("  · " + s.Hidden.Count + " archivos o carpetas ocultos");

            list.SuspendLayout(); list.Clear();
            list.Header("Detener y limpiar el virus");
            cProc = Card(s.Procs.Count > 0, "Detener el virus", s.Procs.Count > 0 ? s.Procs.Count + " en ejecución: " + string.Join(", ", s.Procs.Select(p => p.Name).Distinct().ToArray()) : "No hay procesos sospechosos en ejecución", "", s.Procs.Count);
            cStart = Card(s.Startup.Count > 0, "Limpiar el arranque del PC", s.Startup.Count > 0 ? string.Join(" · ", s.Startup.Select(x => x.Display).Take(3).ToArray()) : "Windows no arranca nada sospechoso", "", s.Startup.Count);
            cThreat = Card(s.Threats.Count > 0, "Mover a cuarentena lo sospechoso", s.Threats.Count > 0 ? "Accesos directos falsos, scripts, autorun.inf y programas disfrazados (no se borra: se puede recuperar)" : "No hay accesos directos falsos ni scripts", "", s.Threats.Count);
            list.Header("Recuperar los archivos");
            int inside = 0; foreach (var b in s.BlankFolders) try { inside += Directory.GetFileSystemEntries(b).Length; } catch { }
            cBlank = Card(s.BlankFolders.Count > 0, "Sacar los archivos de la carpeta escondida", s.BlankFolders.Count > 0 ? inside + " elementos dentro de la carpeta escondida por el virus: se pasan a la raíz" : "No hay carpeta escondida por el virus", "", s.BlankFolders.Count);
            cUnhide = Card(s.Hidden.Count > 0, "Mostrar los archivos ocultos", s.Hidden.Count > 0 ? s.Hidden.Count + " archivos o carpetas con atributo oculto/sistema" : "No hay archivos ocultos", "", s.Hidden.Count);
            list.Header("Proteger");
            cVac = Card(!s.Vaccinated, "Vacunar la USB", s.Vaccinated ? "Ya está vacunada" : "Carpeta autorun.inf protegida: el virus ya no puede crear ese archivo", "", -1);
            if (s.Vaccinated) cVac.SetRight("✔ vacunada", 1);
            bool ap = UsbFix.AutoplayOff();
            cAuto = Card(!ap, "Desactivar la reproducción automática en este PC", ap ? "Ya está desactivada" : "Así una USB infectada no se ejecuta sola al conectarla", "", -1);
            if (ap) cAuto.SetRight("✔ desactivada", 1);
            var c2 = UsbFix.C2NotBlocked();
            cHosts = Card(c2.Count > 0, "Bloquear los servidores de virus conocidos", c2.Count > 0 ? "Si el PC ya está infectado, el virus no podrá recibir órdenes de su dueño (" + string.Join(", ", c2.ToArray()) + ")" : "Ya están bloqueados en el archivo hosts", "", -1);
            if (c2.Count == 0) cHosts.SetRight("✔ bloqueados", 1);
            bool def = UsbFix.DefenderExe() != null;
            cDef = Card(false, "Analizar la USB con Windows Defender", def ? "Busca otros virus además del de accesos directos. Tarda según el tamaño" : "Windows Defender no está disponible en este equipo", "", -1);
            cDef.Enabled = def;
            list.ResumeLayout(); list.Fit();

            int bad = s.Threats.Count + s.Procs.Count + s.Startup.Count + s.BlankFolders.Count;
            string info = s.Root + "  ·  " + s.Files + " archivos  ·  " + s.Hidden.Count + " ocultos  ·  cuarentena en ProgramData\\GigaTech";
            const string Q = "¿Tiene virus?";
            if (bad > 0)
            {
                var what = new List<string>();
                if (s.Procs.Count > 0) what.Add(s.Procs.Count + " en ejecución");
                if (s.Startup.Count > 0) what.Add(s.Startup.Count + " en el arranque del PC");
                if (s.Threats.Count > 0) what.Add(s.Threats.Count + " archivos del virus");
                if (s.BlankFolders.Count > 0) what.Add("carpeta escondida con tus archivos");
                strip.Set(new Verdict(3, "Infectada", bad + " señales del virus: " + string.Join(", ", what.ToArray()), info, Q, "SÍ"));
            }
            else if (s.Hidden.Count > 0) strip.Set(new Verdict(2, "Archivos ocultos", "Sin señales del virus, pero hay " + s.Hidden.Count + " archivos o carpetas ocultos", info, Q, "NO"));
            else strip.Set(new Verdict(1, "Limpia", "No se encontró nada: la USB está limpia", info, Q, "NO"));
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
            var s = scan; bool proc = cProc.Checked, start = cStart.Checked, thr = cThreat.Checked, blank = cBlank.Checked, unh = cUnhide.Checked, vac = cVac.Checked, auto = cAuto.Checked, hosts = cHosts.Checked, def = cDef.Checked && cDef.Enabled;
            if (!(proc || start || thr || blank || unh || vac || auto || hosts || def)) { st.Text = "Marca al menos una opción."; return; }
            busy = true; bGo.Enabled = false; bScan.Enabled = false; log.Clear();
            strip.Busy("Limpiando…", "Limpiando " + s.Root + " y recuperando los archivos", "");
            var th = Brand.Work(this, delegate ()
            {
                string q = (thr && s.Threats.Count > 0) || (start && s.Startup.Count > 0) ? UsbFix.NewQuarantine() : null;
                int steps = 9, i = 0; Action<string> step = delegate (string t) { Brand.Percent(this, i++ * 100 / steps); Brand.Plain(this, true); L("▶ " + t); };
                if (proc && s.Procs.Count > 0) { step("Deteniendo el virus"); UsbFix.KillProcs(s, L); }
                if (start && s.Startup.Count > 0) { step("Limpiando el arranque del PC"); UsbFix.CleanStartup(s, q, L); }
                if (thr && s.Threats.Count > 0) { step("Moviendo a cuarentena"); UsbFix.QuarantineThreats(s, q, L); }
                if (blank && s.BlankFolders.Count > 0) { step("Sacando los archivos de la carpeta escondida"); UsbFix.RescueBlank(s, L); }
                if (unh) { step("Mostrando los archivos ocultos"); UsbFix.Unhide(s.Root, s.Vaccinated, L, delegate (string t) { Brand.Plain(this, true); }); }
                if (vac) { step("Vacunando la USB"); UsbFix.Vaccinate(s.Root, L); }
                if (auto) { step("Desactivando la reproducción automática"); UsbFix.DisableAutoplay(L); }
                if (hosts) { step("Bloqueando los servidores de virus conocidos"); UsbFix.BlockC2(L); }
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
