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
    // ============================================================ ASISTENTE DE DESINSTALACION (restos de un programa)
    // Idea general (la misma que usan las herramientas de desinstalación a fondo): 1) se ejecuta el desinstalador propio del programa,
    // 2) se buscan los restos que suele dejar (carpetas, accesos directos, claves de registro, servicios, entradas de inicio),
    // 3) se enseñan en una lista para revisarlos y 4) se borran los marcados, con copia de seguridad del registro.
    // Para no borrar de más, solo se marcan por defecto los restos «seguros» (están dentro de la carpeta de instalación o se llaman
    // exactamente como el programa); el resto sale desmarcado como «Revisar». Nunca se tocan carpetas del sistema ni de Microsoft.

    enum LeftKind { Dir, File, RegKey, RegValue, Service }

    class Leftover
    {
        public LeftKind Kind;
        public string Path;          // carpeta o archivo; clave de registro completa (HKLM\...); o nombre del servicio
        public string ValueName;     // solo para RegValue
        public string Why;           // por qué se propone
        public bool Sure;            // alta confianza: va marcado por defecto
        public long Size;
        public string Owner = "";    // programa al que pertenece el resto (se enseña cuando se limpian varios a la vez)
        public string Show { get { return Kind == LeftKind.RegValue ? Path + "  →  " + ValueName : Path; } }
    }

    static class LeftoverScanner
    {
        // ---------------------------------------------------- nombres
        static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); }

        // «Foo Bar 2.1.0 (x64)» → «foobar»
        static string CleanName(string name)
        {
            string n = Regex.Replace(name ?? "", @"\([^)]*\)|\[[^\]]*\]", " ");
            n = Regex.Replace(n, @"\b(x64|x86|amd64|64-?bit|32-?bit)\b", " ", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\bv?\d+(\.\d+)+\b", " ");
            return Norm(n);
        }

        static string CleanPublisher(string pub)
        {
            string n = Regex.Replace(pub ?? "", @"\b(inc|ltd|llc|corp|corporation|co|gmbh|software|s\.?a\.?|limited|the)\b\.?", " ", RegexOptions.IgnoreCase);
            return Norm(n);
        }

        static readonly HashSet<string> GenericLeaf = new HashSet<string>(new[] { "bin", "app", "application", "program", "programs", "setup", "install", "installer", "uninstall", "files", "data", "client", "server", "main", "core", "tools", "common", "shared", "release", "x64", "x86", "win32", "win64" });
        static readonly HashSet<string> RegBlock = new HashSet<string>(new[] { "microsoft", "windows", "classes", "policies", "wow6432node", "clients", "registeredapplications", "odbc", "javasoft", "setup", "software", "system", "default" });

        // ---------------------------------------------------- rutas protegidas
        static string T(string p) { return (p ?? "").Trim().Trim('"').TrimEnd('\\'); }

        static List<string> ProfileDirs()
        {
            var r = new List<string>();
            try
            {
                string users = T(Environment.GetEnvironmentVariable("SystemDrive")) + @"\Users";
                foreach (string d in Directory.GetDirectories(users)) { string n = Path.GetFileName(d); if (n == "Public" || n == "Default" || n == "Default User" || n == "All Users" || n == "defaultuser0") continue; r.Add(d); }
            }
            catch { }
            return r;
        }

        static string Env(string n) { return T(Environment.GetEnvironmentVariable(n)); }

        static HashSet<string> ProtectedExact()
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string sd = Env("SystemDrive");
            foreach (string s in new[] { sd, sd + @"\Users", Env("ProgramFiles"), Env("ProgramFiles(x86)"), Env("ProgramData"), Env("CommonProgramFiles"), Env("CommonProgramFiles(x86)"), Env("ProgramData") + @"\Microsoft\Windows\Start Menu\Programs", Env("Public") + @"\Desktop" }) if (s.Length > 0) h.Add(s);
            foreach (var p in ProfileDirs()) foreach (string s in new[] { "", @"\AppData", @"\AppData\Roaming", @"\AppData\Local", @"\AppData\LocalLow", @"\AppData\Local\Programs", @"\Desktop", @"\Documents", @"\Downloads", @"\Pictures", @"\Music", @"\Videos", @"\AppData\Roaming\Microsoft\Windows\Start Menu\Programs" }) h.Add(p + s);
            foreach (var dr in DriveInfo.GetDrives()) try { h.Add(T(dr.RootDirectory.FullName)); } catch { }
            return h;
        }

        static readonly string[] BadLeaf = { "Microsoft", "Windows", "Windows NT", "Common Files", "WindowsApps", "Internet Explorer", "Windows Defender", "Windows Mail", "Windows Media Player", "Windows Photo Viewer", "Microsoft.NET", "Reference Assemblies", "Temp", "Packages", "Programs", "System32", "SysWOW64", "Users", "Package Cache", "Microsoft Shared", "WinSxS", "Installer" };

        static bool IsProtected(string path, HashSet<string> ex)
        {
            path = T(path); if (path.Length < 4) return true;
            string win = T(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (path.Equals(win, StringComparison.OrdinalIgnoreCase) || path.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (ex.Contains(path)) return true;
            string leaf = Path.GetFileName(path);
            return BadLeaf.Contains(leaf, StringComparer.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------- carpeta de instalación (se llama ANTES de desinstalar, mientras todo existe)
        public static void Prepare(ProgInfo p)
        {
            var ex = ProtectedExact();
            if (p.Location.Length > 0 && Directory.Exists(p.Location) && !IsProtected(p.Location, ex)) return;
            p.Location = "";
            foreach (string cand in new[] { DirOfCommand(p.Icon), DirOfCommand(p.Uninstall) })
            {
                if (string.IsNullOrEmpty(cand) || !Directory.Exists(cand) || IsProtected(cand, ex)) continue;
                if (Regex.IsMatch(cand, @"\\(Package Cache|Installer|Temp|Windows)\\", RegexOptions.IgnoreCase)) continue;
                p.Location = cand; return;
            }
        }

        static string DirOfCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            try
            {
                string s = cmd.Trim(); string exe;
                if (s.StartsWith("\"")) { int e = s.IndexOf('"', 1); exe = e > 0 ? s.Substring(1, e - 1) : s.Trim('"'); }
                else { var m = Regex.Match(s, @"^(.+?\.(exe|ico|dll))", RegexOptions.IgnoreCase); exe = m.Success ? m.Groups[1].Value : s.Split(' ')[0]; }
                exe = Regex.Replace(exe, @",\s*-?\d+$", "");
                return T(Path.GetDirectoryName(exe));
            }
            catch { return ""; }
        }

        // ---------------------------------------------------- busqueda
        class Ctx
        {
            public HashSet<string> Names = new HashSet<string>(); public string PubN = ""; public string Loc = ""; public HashSet<string> Ex;
            // 2 = nombre igual al del programa; 1 = parecido; 0 = nada
            public int Match(string leafNorm)
            {
                if (leafNorm.Length < 4) return 0;
                if (Names.Contains(leafNorm)) return 2;
                foreach (string n in Names) if (n.Length >= 6 && leafNorm.Length >= 6 && (leafNorm.Contains(n) || n.Contains(leafNorm))) return 1;
                return 0;
            }
        }

        public static List<Leftover> Scan(ProgInfo p, Action<string> say)
        {
            var res = new List<Leftover>();
            var c = new Ctx { Ex = ProtectedExact() };
            string cn = CleanName(p.Name); if (cn.Length >= 4) c.Names.Add(cn);
            string loc = T(p.Location);
            if (loc.Length >= 8 && !IsProtected(loc, c.Ex)) { c.Loc = loc; string ln = Norm(Path.GetFileName(loc)); if (ln.Length >= 4 && !GenericLeaf.Contains(ln)) c.Names.Add(ln); }
            string pub = CleanPublisher(p.Publisher); if (pub.Length >= 4 && !c.Names.Contains(pub)) c.PubN = pub;
            if (c.Names.Count == 0 && c.Loc.Length == 0) return res;

            if (say != null) say("Buscando carpetas y accesos directos…");
            ScanFiles(p, c, res);
            if (say != null) say("Buscando en el registro…");
            ScanRegistry(p, c, res);
            Prune(res);

            if (say != null) say("Calculando tamaños…");
            foreach (var l in res)
            {
                try
                {
                    if (l.Kind == LeftKind.Dir) { long cnt = 0; l.Size = SpaceScanner.DirSize(l.Path, ref cnt, delegate { return false; }); }
                    else if (l.Kind == LeftKind.File) l.Size = new FileInfo(l.Path).Length;
                }
                catch { }
            }
            foreach (var l in res) l.Owner = p.Name;
            return Sorted(res);
        }

        static List<Leftover> Sorted(IEnumerable<Leftover> res)
        {
            return res.OrderBy(l => l.Kind == LeftKind.Dir || l.Kind == LeftKind.File ? 0 : l.Kind == LeftKind.Service ? 2 : 1).ThenBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Junta los restos de varios programas en una sola lista: lo repetido se une (con todos sus dueños) y se quita lo que ya cae dentro de otra carpeta o clave
        public static List<Leftover> Merge(IEnumerable<Leftover> all)
        {
            var map = new Dictionary<string, Leftover>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in all)
            {
                string key = l.Kind + "|" + l.Path + "|" + l.ValueName; Leftover o;
                if (!map.TryGetValue(key, out o)) map[key] = l;
                else { if (o.Owner.IndexOf(l.Owner, StringComparison.OrdinalIgnoreCase) < 0) o.Owner += ", " + l.Owner; o.Sure = o.Sure || l.Sure; }
            }
            var res = map.Values.ToList(); Prune(res); return Sorted(res);
        }

        static IEnumerable<string> SafeDirs(string root)
        {
            try { if (root.Length > 0 && Directory.Exists(root)) return Directory.GetDirectories(root); } catch { }
            return new string[0];
        }

        static string[] Lnks(string dir) { try { return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.lnk") : new string[0]; } catch { return new string[0]; } }

        static bool Under(string path, string root) { return root.Length > 0 && path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase); }

        static void ScanFiles(ProgInfo p, Ctx c, List<Leftover> res)
        {
            // 1) la propia carpeta de instalación
            if (c.Loc.Length > 0 && Directory.Exists(c.Loc))
            {
                bool known = Under(c.Loc, Env("ProgramFiles")) || Under(c.Loc, Env("ProgramFiles(x86)")) || Under(c.Loc, Env("ProgramData")) || Regex.IsMatch(c.Loc, @"\\AppData\\", RegexOptions.IgnoreCase);
                res.Add(new Leftover { Kind = LeftKind.Dir, Path = c.Loc, Why = "carpeta de instalación del programa", Sure = known || c.Match(Norm(Path.GetFileName(c.Loc))) > 0 });
            }
            // 2) carpetas con el nombre del programa (o del editor / programa) en los lugares habituales
            var roots = new List<string> { Env("ProgramFiles"), Env("ProgramFiles(x86)"), Env("ProgramData"), Env("ProgramData") + @"\Microsoft\Windows\Start Menu\Programs" };
            var desktops = new List<string> { Env("Public") + @"\Desktop" };
            var startMenus = new List<string> { Env("ProgramData") + @"\Microsoft\Windows\Start Menu\Programs" };
            foreach (var pr in ProfileDirs())
            {
                roots.AddRange(new[] { pr + @"\AppData\Roaming", pr + @"\AppData\Local", pr + @"\AppData\Local\Programs", pr + @"\AppData\LocalLow", pr + @"\AppData\Roaming\Microsoft\Windows\Start Menu\Programs" });
                desktops.Add(pr + @"\Desktop"); startMenus.Add(pr + @"\AppData\Roaming\Microsoft\Windows\Start Menu\Programs");
            }
            foreach (string root in roots.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string d in SafeDirs(root))
                {
                    string leafN = Norm(Path.GetFileName(d)); if (IsProtected(d, c.Ex)) continue;
                    // la carpeta del EDITOR (p. ej. «Oracle») se trata aparte: se borra solo si queda vacía, nunca por parecerse al nombre
                    int m = (c.PubN.Length > 0 && leafN == c.PubN) ? 0 : c.Match(leafN);
                    if (m > 0) { res.Add(new Leftover { Kind = LeftKind.Dir, Path = d, Why = m == 2 ? "carpeta con el nombre del programa" : "carpeta de nombre parecido", Sure = m == 2 }); continue; }
                    if (c.PubN.Length > 0 && leafN == c.PubN)
                    {
                        var inner = SafeDirs(d).Where(x => c.Match(Norm(Path.GetFileName(x))) > 0).ToList();
                        foreach (string x in inner) res.Add(new Leftover { Kind = LeftKind.Dir, Path = x, Why = "carpeta del programa dentro de la del editor", Sure = c.Match(Norm(Path.GetFileName(x))) == 2 });
                        try { if (inner.Count > 0 && Directory.GetFileSystemEntries(d).Length == inner.Count) res.Add(new Leftover { Kind = LeftKind.Dir, Path = d, Why = "carpeta del editor (queda vacía al borrar el programa)", Sure = true }); } catch { }
                    }
                }
            // 3) accesos directos (menú Inicio y escritorio): los que apuntan a la carpeta del programa o se llaman como él
            foreach (string dir in startMenus.Concat(desktops).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string f in Lnks(dir))
                {
                    int m = c.Match(Norm(Path.GetFileNameWithoutExtension(f)));
                    string target = LnkTarget(f); bool inLoc = c.Loc.Length > 0 && target.Length > 0 && (Under(target, c.Loc) || target.Equals(c.Loc, StringComparison.OrdinalIgnoreCase));
                    bool broken = target.Length > 0 && !File.Exists(target) && !Directory.Exists(target);
                    if (inLoc) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo a la carpeta del programa", Sure = true });
                    else if (m > 0 && broken) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo roto con el nombre del programa", Sure = m == 2 });
                    else if (m == 2) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo con el nombre del programa (apunta a otro sitio)", Sure = false });
                }
        }

        static object wsh;
        public static string LnkTarget(string f)
        {
            try
            {
                if (wsh == null) wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic sh = wsh; dynamic l = sh.CreateShortcut(f); return Convert.ToString(l.TargetPath);
            }
            catch { return ""; }
        }

        static void ScanRegistry(ProgInfo p, Ctx c, List<Leftover> res)
        {
            // 1) la entrada de «Programas y características», si todavía está
            try { using (var k = OpenKey(p.RegPath, false)) if (k != null) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = p.RegPath, Why = "entrada en Programas y características", Sure = true }); } catch { }

            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                string hn = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
                using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                {
                    // 2) HKLM|HKCU\SOFTWARE[\WOW6432Node]\<programa> y \<editor>\<programa>
                    var parents = hive == RegistryHive.LocalMachine ? new[] { "SOFTWARE", @"SOFTWARE\WOW6432Node" } : new[] { "SOFTWARE" };
                    foreach (string par in parents)
                        try
                        {
                            using (var pk = bk.OpenSubKey(par))
                            {
                                if (pk == null) continue;
                                foreach (string sub in pk.GetSubKeyNames())
                                {
                                    string n = Norm(sub); if (RegBlock.Contains(n)) continue;
                                    int m = (c.PubN.Length > 0 && n == c.PubN) ? 0 : c.Match(n);      // la clave del editor se trata aparte (solo si queda vacía)
                                    if (m > 0) { res.Add(new Leftover { Kind = LeftKind.RegKey, Path = hn + "\\" + par + "\\" + sub, Why = m == 2 ? "clave con el nombre del programa" : "clave de nombre parecido", Sure = m == 2 }); continue; }
                                    if (c.PubN.Length > 0 && n == c.PubN)
                                        using (var ek = pk.OpenSubKey(sub))
                                        {
                                            var subs = ek.GetSubKeyNames(); var hit = subs.Where(s => c.Match(Norm(s)) > 0).ToList();
                                            foreach (string s in hit) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = hn + "\\" + par + "\\" + sub + "\\" + s, Why = "clave del programa dentro de la del editor", Sure = c.Match(Norm(s)) == 2 });
                                            if (hit.Count > 0 && hit.Count == subs.Length && ek.ValueCount == 0) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = hn + "\\" + par + "\\" + sub, Why = "clave del editor (queda vacía)", Sure = true });
                                        }
                                }
                            }
                        }
                        catch { }

                    // 3) programas que arrancan con Windows (Run / RunOnce)
                    foreach (string rp in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" })
                        try
                        {
                            using (var k = bk.OpenSubKey(rp))
                            {
                                if (k == null) continue;
                                foreach (string vn in k.GetValueNames())
                                {
                                    string data = Convert.ToString(k.GetValue(vn));
                                    bool inLoc = c.Loc.Length > 0 && data.IndexOf(c.Loc, StringComparison.OrdinalIgnoreCase) >= 0;
                                    bool byName = c.Match(Norm(vn)) == 2;
                                    if (inLoc || byName) res.Add(new Leftover { Kind = LeftKind.RegValue, Path = hn + "\\" + rp, ValueName = vn, Why = inLoc ? "arranque automático desde la carpeta del programa" : "arranque automático con el nombre del programa", Sure = inLoc });
                                }
                            }
                        }
                        catch { }

                    // 4) «App Paths» que apuntan a la carpeta del programa
                    if (hive == RegistryHive.LocalMachine && c.Loc.Length > 0)
                        try
                        {
                            using (var ap = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                                if (ap != null)
                                    foreach (string s in ap.GetSubKeyNames())
                                        using (var k = ap.OpenSubKey(s))
                                        {
                                            string d = Convert.ToString(k.GetValue("")) + "|" + Convert.ToString(k.GetValue("Path"));
                                            if (d.IndexOf(c.Loc, StringComparison.OrdinalIgnoreCase) >= 0) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + s, Why = "ruta de aplicación del programa", Sure = true });
                                        }
                        }
                        catch { }

                    // 5) servicios cuyo ejecutable está en la carpeta del programa
                    if (hive == RegistryHive.LocalMachine && c.Loc.Length > 0)
                        try
                        {
                            using (var sv = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                                if (sv != null)
                                    foreach (string s in sv.GetSubKeyNames())
                                        using (var k = sv.OpenSubKey(s))
                                        {
                                            if (k == null) continue;
                                            string img = Convert.ToString(k.GetValue("ImagePath"));
                                            if (img.IndexOf(c.Loc, StringComparison.OrdinalIgnoreCase) >= 0) res.Add(new Leftover { Kind = LeftKind.Service, Path = s, Why = "servicio: " + Convert.ToString(k.GetValue("DisplayName")), Sure = true });
                                        }
                        }
                        catch { }
                }
            }
        }

        // Quita lo repetido y lo que ya está dentro de otro elemento que se borrará entero
        static void Prune(List<Leftover> res)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            res.RemoveAll(l => !seen.Add(l.Kind + "|" + l.Path + "|" + l.ValueName));
            var dirs = res.Where(l => l.Kind == LeftKind.Dir).Select(l => l.Path).ToList();
            var keys = res.Where(l => l.Kind == LeftKind.RegKey).Select(l => l.Path).ToList();
            res.RemoveAll(l =>
            {
                if (l.Kind == LeftKind.Dir || l.Kind == LeftKind.File) return dirs.Any(d => !d.Equals(l.Path, StringComparison.OrdinalIgnoreCase) && Under(l.Path, d));
                if (l.Kind == LeftKind.RegKey) return keys.Any(k => !k.Equals(l.Path, StringComparison.OrdinalIgnoreCase) && l.Path.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase));
                if (l.Kind == LeftKind.RegValue) return keys.Any(k => l.Path.Equals(k, StringComparison.OrdinalIgnoreCase) || l.Path.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase));
                return false;
            });
        }

        // ---------------------------------------------------- registro por ruta completa («HKLM\...», «HKCU\...»)
        public static RegistryKey OpenKey(string full, bool write)
        {
            int i = full.IndexOf('\\'); if (i < 0) return null;
            string h = full.Substring(0, i), sub = full.Substring(i + 1);
            var hive = h.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64)) return b.OpenSubKey(sub, write);
        }

        // Procesos en marcha que se ejecutan desde alguna de esas carpetas (el desinstalador no puede borrar archivos en uso)
        public static List<KeyValuePair<int, string>> RunningFrom(IEnumerable<string> dirs)
        {
            var r = new List<KeyValuePair<int, string>>(); var ds = dirs.Select(T).Where(d => d.Length > 3).ToList(); if (ds.Count == 0) return r;
            try
            {
                int me = Process.GetCurrentProcess().Id;
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath FROM Win32_Process").Get())
                {
                    string exe = Convert.ToString(m["ExecutablePath"]); int pid = Convert.ToInt32(m["ProcessId"]);
                    if (exe.Length == 0 || pid == me) continue;
                    if (ds.Any(d => Under(exe, d))) r.Add(new KeyValuePair<int, string>(pid, exe));
                }
            }
            catch { }
            return r;
        }
    }

    static class LeftoverRemover
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string existing, string newName, int flags);
        const int DelayUntilReboot = 4;

        static string Safe(string s) { return Regex.Replace(s ?? "x", @"[^\w\-]+", "_"); }

        static int CountFiles(string dir) { try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count(); } catch { return 0; } }

        public static bool Run(List<Leftover> items, string progName, Action<string> log, out string backupDir) { return Run(items, progName, log, null, out backupDir); }

        // Borra lo marcado. Devuelve true si algo quedó bloqueado y se borrará al reiniciar.
        // progress(hechos, total, elemento actual) permite enseñar una barra de progreso; log recibe una línea por CADA archivo, clave o servicio.
        public static bool Run(List<Leftover> items, string progName, Action<string> log, Action<int, int, string> progress, out string backupDir)
        {
            bool reboot = false; backupDir = null;
            // cuántas cosas hay que borrar (para el porcentaje): cada archivo suelto, cada archivo dentro de las carpetas, cada clave, valor y servicio
            int total = 0, done = 0;
            if (progress != null) progress(0, 0, "Contando lo que hay que borrar…");
            foreach (var l in items) total += l.Kind == LeftKind.Dir ? CountFiles(l.Path) + 1 : 1;
            Action<string> step = delegate (string what) { done++; if (progress != null) progress(done, total, what); };
            // 1) copia de seguridad de las claves de registro que se van a tocar
            var keys = items.Where(l => l.Kind == LeftKind.RegKey || l.Kind == LeftKind.RegValue).Select(l => l.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (keys.Count > 0)
            {
                try
                {
                    string pd = Environment.GetEnvironmentVariable("ProgramData"); if (string.IsNullOrEmpty(pd)) pd = @"C:\ProgramData";
                    backupDir = Path.Combine(pd, @"GigaTech\RespaldoDesinstalar\" + Safe(progName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    Directory.CreateDirectory(backupDir); int n = 0;
                    foreach (string k in keys) Sys.Run("reg.exe", "export \"" + k + "\" \"" + Path.Combine(backupDir, (++n).ToString("00") + ".reg") + "\" /y", null, 60000, false);
                    log("Copia de seguridad del registro (para deshacer): " + backupDir);
                }
                catch (Exception ex) { log("No se pudo hacer la copia del registro: " + ex.Message); backupDir = null; }
            }
            // 2) servicios (primero, para que suelten sus archivos)
            foreach (var l in items.Where(x => x.Kind == LeftKind.Service))
            {
                step("Servicio: " + l.Path);
                Sys.Run("sc.exe", "stop \"" + l.Path + "\"", null, 20000, false); Thread.Sleep(700);
                int rc = Sys.Run("sc.exe", "delete \"" + l.Path + "\"", null, 20000, false);
                log((rc == 0 ? "✔ Servicio eliminado: " : "✖ No se pudo eliminar el servicio: ") + l.Path);
            }
            // 3) archivos y carpetas: cada archivo se borra y se anota uno por uno (así se ve qué se está quitando)
            foreach (var l in items.Where(x => x.Kind == LeftKind.File))
            {
                step(l.Path);
                try { ClearAttr(l.Path); File.Delete(l.Path); log("✔ " + l.Path); }
                catch { if (MoveFileEx(l.Path, null, DelayUntilReboot)) { reboot = true; log("⏳ En uso, se borrará al reiniciar: " + l.Path); } else log("✖ No se pudo borrar: " + l.Path); }
            }
            foreach (var l in items.Where(x => x.Kind == LeftKind.Dir))
            {
                log("▶ Carpeta: " + l.Path);
                bool rb; bool ok = DeleteDir(l.Path, log, step, out rb);
                if (ok) log("✔ Carpeta eliminada: " + l.Path); else if (rb) { reboot = true; log("⏳ Algunos archivos están en uso; se borrarán al reiniciar: " + l.Path); } else log("✖ No se pudo borrar del todo: " + l.Path);
            }
            // 4) registro
            foreach (var l in items.Where(x => x.Kind == LeftKind.RegKey))
            {
                step(l.Path);
                try
                {
                    int i = l.Path.IndexOf('\\'); var hive = l.Path.Substring(0, i).Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
                    string sub = l.Path.Substring(i + 1);
                    using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64)) b.DeleteSubKeyTree(sub, false);
                    log("✔ Clave de registro: " + l.Path);
                }
                catch (Exception ex) { log("✖ " + l.Path + ": " + ex.Message); }
            }
            foreach (var l in items.Where(x => x.Kind == LeftKind.RegValue))
            {
                step(l.Show);
                try { using (var k = LeftoverScanner.OpenKey(l.Path, true)) if (k != null) k.DeleteValue(l.ValueName, false); log("✔ Valor de registro: " + l.Show); }
                catch (Exception ex) { log("✖ " + l.Show + ": " + ex.Message); }
            }
            return reboot;
        }
        static void ClearAttr(string p) { try { File.SetAttributes(p, FileAttributes.Normal); } catch { } }

        // Borra una carpeta entera. Si algo está en uso, lo programa para el próximo reinicio (rb = true) y devuelve false.
        static bool DeleteDir(string dir, Action<string> log, Action<string> step, out bool rb)
        {
            rb = false;
            if (!Directory.Exists(dir)) return true;
            var left = new List<string>();
            try
            {
                // archivo por archivo (en vez de borrar la carpeta de golpe) para poder enseñar cuál se está quitando y llevar la cuenta
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
                {
                    step(f);
                    try { ClearAttr(f); File.Delete(f); log("  ✔ " + f); }
                    catch { left.Add(f); log("  ⏳ en uso: " + f); }
                }
                var dirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList(); dirs.Add(dir);
                foreach (string d in dirs) { try { Directory.Delete(d, false); } catch { left.Add(d); } }
                step(dir);
            }
            catch { }
            if (!Directory.Exists(dir)) return true;
            foreach (string x in left) { if (MoveFileEx(x, null, DelayUntilReboot)) rb = true; }
            if (rb) MoveFileEx(dir, null, DelayUntilReboot);
            return false;
        }
    }
    // ============================================================ DESINSTALAR PROGRAMAS (lista + asistente)
    class UninstallForm : ToolBase
    {
        ListView lv; TextBox filter; ComboBox cCat; Label st; List<ProgInfo> all = new List<ProgInfo>(); int sortCol = 0; bool desc, busy;
        Button bU, bQ, bF, bE, bX, bR; PBar wiz;

        public UninstallForm() : base("Desinstalar programas", "Desinstala y limpia los restos que deja cada programa: carpetas, accesos directos y registro", 980, 620)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(44) };
            top.Controls.Add(new Label { Text = "Buscar", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(12), Sc(14)) });
            filter = new TextBox { Location = new Point(Sc(62), Sc(10)), Width = Sc(260) }; top.Controls.Add(filter);
            top.Controls.Add(new Label { Text = "Mostrar", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(346), Sc(14)) });
            cCat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(404), Sc(10)), Width = Sc(300) };
            cCat.Items.AddRange(new object[] { "Programas instalados", "Instalados en los últimos 30 días", "Actualizaciones, componentes y ocultos" }); cCat.SelectedIndex = 0; top.Controls.Add(cCat);
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false, MultiSelect = true };       // Ctrl / Mayús = varios programas a la vez
            lv.Columns.Add("Programa", Sc(380)); lv.Columns.Add("Versión", Sc(110)); lv.Columns.Add("Editor", Sc(200)); lv.Columns.Add("Instalado", Sc(90)); lv.Columns.Add("Tamaño", Sc(90));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bU = Btn("Desinstalar", true, 120); bQ = Btn("Silenciosa", false, 100); bF = Btn("Forzar borrado", false, 120); bE = Btn("Quitar de la lista", false, 130); bX = Btn("Exportar", false, 90); bR = Btn("Actualizar", false, 90);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bU, bQ, bF, bE, bX, bR, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bR, bX, bE, bF, bQ, bU }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            wiz = new PBar(Sc) { Visible = false };
            Compose(host, bar, wiz, top); place();
            var tt = new ToolTip();
            tt.SetToolTip(bU, "Ejecuta el desinstalador del programa y luego busca los restos que deje para que elijas qué borrar");
            tt.SetToolTip(bQ, "Igual, pero sin ventanas del desinstalador (si el programa lo permite)");
            tt.SetToolTip(bF, "NO ejecuta el desinstalador: busca y borra lo que pertenece al programa. Para programas rotos o ya borrados a mano");
            tt.SetToolTip(bE, "Solo quita la entrada de esta lista (no borra archivos). Para entradas rotas");
            lv.ColumnClick += delegate (object s, ColumnClickEventArgs e) { if (e.Column == sortCol) desc = !desc; else { sortCol = e.Column; desc = false; } Fill(); };
            filter.TextChanged += delegate { Fill(); };
            cCat.SelectedIndexChanged += delegate { Fill(); };
            bR.Click += delegate { Load(); };
            bU.Click += delegate { Uninstall(false); };
            bQ.Click += delegate { Uninstall(true); };
            bF.Click += delegate { Force(); };
            bE.Click += delegate { RemoveEntry(); };
            lv.DoubleClick += delegate { Uninstall(false); };
            bX.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "Programas_" + Environment.MachineName + ".csv" })
                    if (d.ShowDialog() == DialogResult.OK)
                        File.WriteAllLines(d.FileName, new[] { "Programa;Versión;Editor;Instalado;Tamaño KB" }.Concat(all.Where(p => !p.IsSystem).Select(p => p.Name + ";" + p.Version + ";" + p.Publisher + ";" + p.Date + ";" + p.SizeKb)).ToArray(), Encoding.UTF8);
            };
            Shown += delegate { Load(); };
        }

        void SetBusy(bool b) { busy = b; foreach (var x in new[] { bU, bQ, bF, bE, bR }) x.Enabled = !b; }

        void Load()
        {
            st.Text = "Leyendo…";
            var th = Brand.Work(this, delegate () { var l = ProgCore.List(true); UI(delegate { all = l; Fill(); }); });
            th.IsBackground = true; th.Start();
        }

        void Fill()
        {
            string f = filter.Text.Trim().ToLowerInvariant(); int cat = Math.Max(0, cCat.SelectedIndex); var limit = DateTime.Today.AddDays(-30);
            IEnumerable<ProgInfo> q = all.Where(p => cat == 2 ? p.IsSystem : (!p.IsSystem && (cat == 0 || (p.Installed.HasValue && p.Installed.Value >= limit))));
            q = q.Where(p => f == "" || p.Name.ToLowerInvariant().Contains(f) || p.Publisher.ToLowerInvariant().Contains(f));
            Func<ProgInfo, object> key = delegate (ProgInfo p) { switch (sortCol) { case 1: return p.Version; case 2: return p.Publisher; case 3: return p.Installed.HasValue ? p.Installed.Value : DateTime.MinValue; case 4: return p.SizeKb; default: return p.Name; } };
            q = desc ? q.OrderByDescending(key) : q.OrderBy(key);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var p in q)
            {
                var it = new ListViewItem(new[] { p.Name, p.Version, p.Publisher, p.Date, p.SizeKb > 0 ? Sys.Fmt(p.SizeKb * 1024) : "" }) { Tag = p };
                if (cat == 0 && p.Installed.HasValue && p.Installed.Value >= limit) it.BackColor = Color.FromArgb(232, 244, 232);       // recién instalados, resaltados
                lv.Items.Add(it);
            }
            lv.EndUpdate(); st.Text = lv.Items.Count + " programas  ·  Ctrl o Mayús para elegir varios";
        }

        List<ProgInfo> SelectedProgs()
        {
            var l = lv.SelectedItems.Cast<ListViewItem>().Select(i => (ProgInfo)i.Tag).ToList();
            if (l.Count == 0) st.Text = "Selecciona uno o más programas de la lista (Ctrl o Mayús para elegir varios).";
            return l;
        }

        static string Names(List<ProgInfo> l) { return string.Join("\n", l.Take(12).Select(p => "  • " + p.Name).ToArray()) + (l.Count > 12 ? "\n  … y " + (l.Count - 12) + " más" : ""); }

        void Uninstall(bool quiet)
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            if (sel.Count == 1)
            {
                var p = sel[0];
                if (string.IsNullOrEmpty(p.Uninstall)) { MessageBox.Show(this, "«" + p.Name + "» no tiene desinstalador.\n\nSi quieres limpiarlo igualmente, usa «Forzar borrado».", "Desinstalar"); return; }
                if (quiet && ProgCore.Command(p, true) == null) { MessageBox.Show(this, "Este programa no tiene desinstalación silenciosa conocida. Usa «Desinstalar».", "Silenciosa"); return; }
                if (MessageBox.Show(this, "¿Desinstalar «" + p.Name + "»?\n\nPrimero se ejecuta su desinstalador. Después se buscan los restos que deje (carpetas, accesos directos, registro) y tú eliges qué borrar.", "Desinstalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Wizard(sel, quiet, false); return;
            }
            // varios a la vez
            var ok = sel.Where(p => !string.IsNullOrEmpty(p.Uninstall)).ToList(); int sin = sel.Count - ok.Count;
            if (ok.Count == 0) { MessageBox.Show(this, "Ninguno de los programas elegidos tiene desinstalador. Usa «Forzar borrado».", "Desinstalar"); return; }
            string msg = "Se desinstalarán " + ok.Count + " programas, uno tras otro:\n\n" + Names(ok) + (sin > 0 ? "\n\nSe omiten " + sin + " sin desinstalador (para esos usa «Forzar borrado»)." : "") + "\n\n" +
                (quiet ? "Se usa la desinstalación silenciosa cuando el programa la tiene; los demás mostrarán su ventana." : "Cada desinstalador mostrará su ventana: ve contestándolas una a una.") +
                "\n\nAl terminar verás UNA sola lista con los restos de todos, con los seguros ya marcados. Los que se cancelen o fallen se saltan. ¿Continuar?";
            if (MessageBox.Show(this, msg, "Desinstalar varios programas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Wizard(ok, quiet, false);
        }

        void Force()
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            string que = sel.Count == 1 ? "«" + sel[0].Name + "»" : sel.Count + " programas:\n\n" + Names(sel) + "\n";
            if (MessageBox.Show(this, "Forzar el borrado de " + que + " NO ejecuta " + (sel.Count == 1 ? "su desinstalador" : "sus desinstaladores") + ": solo busca lo que pertenece " + (sel.Count == 1 ? "al programa" : "a esos programas") + " (carpetas, accesos directos, registro) y te lo muestra para borrarlo.\n\nÚsalo solo con programas rotos, que no se desinstalan o que ya se borraron a mano.\n\n¿Continuar?", "Forzar borrado", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Wizard(sel, false, true);
        }

        void RemoveEntry()
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            string que = sel.Count == 1 ? "«" + sel[0].Name + "»" : sel.Count + " programas:\n\n" + Names(sel) + "\n";
            if (MessageBox.Show(this, "Se quitará " + que + " de esta lista (de Programas y características).\n\nNO se borra ningún archivo del programa. Úsalo solo con entradas rotas. Se guarda una copia de las claves para deshacerlo. ¿Continuar?", "Quitar de la lista", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string bk; LeftoverRemover.Run(sel.Select(p => new Leftover { Kind = LeftKind.RegKey, Path = p.RegPath }).ToList(), sel.Count == 1 ? sel[0].Name : sel.Count + " programas", delegate (string s) { }, out bk);
            st.Text = (sel.Count == 1 ? "Entrada quitada" : sel.Count + " entradas quitadas") + (bk != null ? " (copia en " + bk + ")" : ""); Load();
        }

        // Para cada programa: desinstalador (si no es «forzar») → buscar restos. Al final, UNA sola lista de restos para revisar y borrar.
        // En una sola desinstalación, si el programa sigue en la lista al terminar (¿se canceló?) se pregunta; en masa simplemente se salta
        // ese programa y se avisa al final, para no proponer borrar algo cuya desinstalación el usuario canceló.
        void Wizard(List<ProgInfo> progs, bool quiet, bool force)
        {
            SetBusy(true); bool batch = progs.Count > 1; wiz.Visible = true; wiz.Active = true; wiz.Set(-1, "Preparando…", "");
            Action<int, string> stage = delegate (int pct, string text) { UI(delegate { wiz.Set(pct, text, batch ? "" : ""); st.Text = text; }); Brand.Percent(this, pct); Brand.Status(this, text); };
            var th = Brand.Work(this, delegate ()
            {
                var found = new List<Leftover>(); var skipped = new List<string>(); bool skipAll = false; int n = 0;
                try
                {
                    foreach (var p in progs)
                    {
                        n++; string tag = batch ? " (" + n + " de " + progs.Count + ")" : ""; int basePct = batch ? (n - 1) * 100 / progs.Count : -1;
                        LeftoverScanner.Prepare(p);                                                 // se anota la carpeta de instalación mientras todo existe
                        if (!force)
                        {
                            string silent = quiet ? ProgCore.Command(p, true) : null; string cmd = silent ?? ProgCore.Command(p, false);
                            if (cmd == null) { skipped.Add(p.Name + " (sin desinstalador)"); continue; }
                            stage(basePct, "Desinstalando " + p.Name + tag + "  (usa la ventana del desinstalador)");
                            try { var ps = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = silent != null }); ps.WaitForExit(30 * 60 * 1000); } catch { }
                            // algunos desinstaladores se relanzan y terminan antes de acabar: se espera a que su entrada desaparezca
                            for (int i = 0; i < 30; i++) { using (var k = LeftoverScanner.OpenKey(p.RegPath, false)) if (k == null) break; stage(basePct, "Esperando a que termine el desinstalador de " + p.Name + "… " + (i + 1) + " s"); Thread.Sleep(1000); }
                            bool stillThere; using (var k = LeftoverScanner.OpenKey(p.RegPath, false)) stillThere = k != null;
                            if (batch) { if (stillThere) { skipped.Add(p.Name + " (sigue instalado: se canceló o falló)"); continue; } }
                            else
                            {
                                string q = stillThere
                                    ? "El desinstalador terminó pero «" + p.Name + "» sigue en la lista. Puede que lo hayas cancelado o que falle.\n\n¿Buscar restos de todas formas? (se propondría borrar también su carpeta)"
                                    : "«" + p.Name + "» se desinstaló.\n\n¿Buscar ahora los restos que haya dejado en el equipo?";
                                bool go = (bool)Invoke(new Func<bool>(delegate { return MessageBox.Show(this, q, "Buscar restos", MessageBoxButtons.YesNo, stillThere ? MessageBoxIcon.Warning : MessageBoxIcon.Question, stillThere ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) == DialogResult.Yes; }));
                                if (!go) { skipAll = true; continue; }
                            }
                        }
                        stage(batch ? basePct + 50 / progs.Count : -1, "Buscando restos de " + p.Name + tag + ": carpetas, accesos directos y registro…");
                        found.AddRange(LeftoverScanner.Scan(p, null));
                    }
                }
                catch (Exception ex) { UI(delegate { MessageBox.Show(this, "Error: " + ex.Message, "Desinstalar"); }); }
                UI(delegate
                {
                    SetBusy(false); wiz.Active = false; wiz.Visible = false;
                    if (skipped.Count > 0) MessageBox.Show(this, "No se buscaron restos de estos programas:\n\n" + string.Join("\n", skipped.Take(15).Select(s => "  • " + s).ToArray()), "Programas omitidos", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    if (!skipAll)
                    {
                        var items = batch ? LeftoverScanner.Merge(found) : found;
                        if (items.Count == 0) { if (skipped.Count < progs.Count) Brand.Done(this, batch ? "Desinstalación terminada" : "«" + progs[0].Name + "» desinstalado", batch ? "No quedaron restos de los programas procesados." : "No quedaron restos del programa.", true); }
                        else using (var dlg = new LeftoversDialog(batch ? progs.Count + " programas" : progs[0].Name, items, batch)) dlg.ShowDialog(this);
                    }
                    Load();
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ---------------------------------------------------- ventana de revision de restos
    class LeftoversDialog : ToolBase
    {
        ListView lv; Label info, cur; RichTextBox log; Panel logHost; PBar pb; Button bSure, bAll, bNone, bDel, bClose; string label; bool busy; bool updating, multi;
        // borrado en vivo: el hilo de trabajo anota líneas y progreso; un temporizador los pinta por tandas (así miles de archivos no bloquean la ventana)
        readonly System.Collections.Concurrent.ConcurrentQueue<string> q = new System.Collections.Concurrent.ConcurrentQueue<string>();
        volatile int pDone, pTotal; volatile string pCur = ""; System.Windows.Forms.Timer flush; Stopwatch swRemove;

        // label = nombre del programa, o «N programas» cuando es una limpieza en masa (entonces se añade la columna «Programa»)
        public LeftoversDialog(string label, List<Leftover> items, bool multi) : base("Restos de " + label, multi ? "Revisa lo que dejaron los programas y borra solo lo que quieras" : "Revisa lo que dejó el programa y borra solo lo que quieras", 1060, 660)
        {
            this.label = label; this.multi = multi;
            info = new Label { Dock = DockStyle.Top, Height = Sc(48), Padding = new Padding(Sc(14), Sc(6), Sc(14), 0), ForeColor = Brand.Dark };
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, CheckBoxes = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false, ShowGroups = true };
            lv.Columns.Add("Elemento", Sc(multi ? 430 : 520)); lv.Columns.Add("Por qué", Sc(multi ? 220 : 250)); lv.Columns.Add("Tamaño", Sc(80)); lv.Columns.Add("Confianza", Sc(80)); if (multi) lv.Columns.Add("Programa", Sc(190));
            var gF = new ListViewGroup("Archivos y carpetas"); var gR = new ListViewGroup("Registro de Windows"); var gS = new ListViewGroup("Servicios");
            lv.Groups.AddRange(new[] { gF, gR, gS });
            foreach (var l in items)
            {
                var cols = new List<string> { l.Show, l.Why, l.Size > 0 ? Sys.Fmt(l.Size) : "", l.Sure ? "Segura" : "Revisar" }; if (multi) cols.Add(l.Owner);
                var it = new ListViewItem(cols.ToArray()) { Tag = l, Checked = l.Sure };
                it.Group = l.Kind == LeftKind.Dir || l.Kind == LeftKind.File ? gF : l.Kind == LeftKind.Service ? gS : gR;
                if (!l.Sure) it.ForeColor = Color.FromArgb(150, 90, 0);
                lv.Items.Add(it);
            }
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.5f), WordWrap = false };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(240), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);      // el registro en vivo aparece al borrar
            pb = new PBar(Sc) { Visible = false };
            cur = new Label { Dock = DockStyle.Top, Height = Sc(22), Visible = false, AutoEllipsis = true, Font = new Font("Consolas", 8.5f), ForeColor = Color.FromArgb(70, 78, 72), Padding = new Padding(Sc(16), Sc(2), Sc(16), 0), BackColor = Brand.Bg };
            flush = new System.Windows.Forms.Timer { Interval = 100 }; flush.Tick += delegate { Flush(); };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bSure = Btn("Marcar las seguras", false, 140); bAll = Btn("Marcar todo", false, 100); bNone = Btn("Desmarcar todo", false, 120); bDel = Btn("Eliminar lo marcado", true, 160); bClose = Btn("Cerrar", false, 90);
            bar.Controls.AddRange(new Control[] { bSure, bAll, bNone, bDel, bClose });
            bSure.Location = new Point(Sc(12), Sc(8)); bAll.Location = new Point(Sc(160), Sc(8)); bNone.Location = new Point(Sc(268), Sc(8));
            Action place = delegate { bClose.Location = new Point(bar.ClientSize.Width - Sc(12) - bClose.Width, Sc(8)); bDel.Location = new Point(bClose.Left - Sc(8) - bDel.Width, Sc(8)); };
            bar.Resize += delegate { place(); };
            Compose(host, logHost, bar, cur, pb, info); place();
            bSure.Click += delegate { Mark(delegate (Leftover l) { return l.Sure; }); };
            bAll.Click += delegate { Mark(delegate (Leftover l) { return true; }); };
            bNone.Click += delegate { Mark(delegate (Leftover l) { return false; }); };
            bClose.Click += delegate { Close(); };
            bDel.Click += delegate { DoRemove(); };
            lv.ItemChecked += delegate { if (!updating) Refresh2(); };
            Refresh2();
        }

        void Mark(Func<Leftover, bool> f)
        {
            updating = true; foreach (ListViewItem it in lv.Items) it.Checked = f((Leftover)it.Tag); updating = false; Refresh2();
        }

        void Refresh2()
        {
            int n = lv.CheckedItems.Count, dudosos = lv.CheckedItems.Cast<ListViewItem>().Count(i => !((Leftover)i.Tag).Sure);
            long sz = lv.CheckedItems.Cast<ListViewItem>().Sum(i => ((Leftover)i.Tag).Size);
            info.Text = lv.Items.Count == 0 ? "No quedan restos." : "Se encontraron " + lv.Items.Count + " restos posibles. Marcados para borrar: " + n + (sz > 0 ? " (" + Sys.Fmt(sz) + ")" : "") +
                (dudosos > 0 ? "\n⚠ " + dudosos + " marcados son de confianza «Revisar»: confírmalos antes de borrar." : "\nLos de confianza «Revisar» salen desmarcados: míralos antes de marcarlos.");
            bDel.Enabled = n > 0 && !busy;
        }

        void L(string s) { q.Enqueue(s); }

        // pinta por tandas lo que el hilo de borrado va anotando, y mueve la barra con el porcentaje real
        void Flush()
        {
            var sb = new StringBuilder(); string s; int n = 0;
            while (n < 500 && q.TryDequeue(out s)) { sb.AppendLine(s); n++; }
            if (n > 0)
            {
                log.AppendText(sb.ToString());
                if (log.TextLength > 600000) { log.Select(0, 300000); log.SelectedText = ""; }         // no crece sin límite
                log.SelectionStart = log.TextLength; log.ScrollToCaret();
            }
            int d = pDone, t = pTotal; int pct = t > 0 ? (int)(Math.Min(d, t) * 100L / t) : -1;
            pb.Set(pct, t > 0 ? "Borrando " + d.ToString("N0") + " de " + t.ToString("N0") + " elementos" : "Preparando…", swRemove != null ? swRemove.Elapsed.ToString(@"mm\:ss") : "");
            cur.Text = "  " + pCur; Brand.Percent(this, pct); Brand.Status(this, "Borrando restos");
        }

        void DoRemove()
        {
            if (busy) return;
            var chosen = lv.CheckedItems.Cast<ListViewItem>().Select(i => (Leftover)i.Tag).ToList(); if (chosen.Count == 0) return;
            int dud = chosen.Count(l => !l.Sure);
            string msg = "Se borrarán " + chosen.Count + " elementos de " + label + ". Esto no va a la Papelera." + (dud > 0 ? "\n\n⚠ " + dud + " de ellos son de confianza «Revisar»." : "") + "\n\nDe las claves de registro se guarda una copia para poder deshacer. ¿Continuar?";
            if (MessageBox.Show(this, msg, "Eliminar restos", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            // procesos que usan esas carpetas: se cierran antes (un archivo en uso no se puede borrar)
            var run = LeftoverScanner.RunningFrom(chosen.Where(l => l.Kind == LeftKind.Dir).Select(l => l.Path));
            if (run.Count > 0)
            {
                string lst = string.Join("\n", run.Take(12).Select(r => "  • " + Path.GetFileName(r.Value)).ToArray()) + (run.Count > 12 ? "\n  … y " + (run.Count - 12) + " más" : "");
                if (MessageBox.Show(this, "Estos procesos del programa siguen abiertos:\n\n" + lst + "\n\nSe recomienda cerrarlos ahora para poder borrar todo. ¿Cerrarlos?", "Procesos en ejecución", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    foreach (var r in run) { try { Process.GetProcessById(r.Key).Kill(); } catch { } }
                Thread.Sleep(800);
            }
            busy = true; bDel.Enabled = bSure.Enabled = bAll.Enabled = bNone.Enabled = false; log.Clear(); logHost.Visible = true; pb.Visible = cur.Visible = true; pb.Active = true;
            pDone = 0; pTotal = 0; pCur = ""; swRemove = Stopwatch.StartNew(); flush.Start(); L("Eliminando " + chosen.Count + " elementos…");
            var th = Brand.Work(this, delegate ()
            {
                bool reboot = false; string bk = null;
                var all = new List<string>();
                try { reboot = LeftoverRemover.Run(chosen, label, delegate (string s) { all.Add(s); L(s); }, delegate (int d, int t, string c) { pDone = d; pTotal = t; pCur = c; }, out bk); } catch (Exception ex) { L("ERROR: " + ex.Message); all.Add("ERROR: " + ex.Message); }
                try { File.WriteAllLines(Path.Combine(bk ?? Path.GetTempPath(), "RegistroDeBorrado_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"), all.ToArray(), Encoding.UTF8); } catch { }
                UI(delegate
                {
                    flush.Stop(); Flush(); swRemove.Stop(); pb.Set(100, "Borrado terminado", swRemove.Elapsed.ToString(@"mm\:ss")); pb.Active = false; cur.Text = "";
                    busy = false; bSure.Enabled = bAll.Enabled = bNone.Enabled = true;
                    updating = true; var gone = new List<ListViewItem>();
                    foreach (ListViewItem it in lv.Items) { var l = (Leftover)it.Tag; if (chosen.Contains(l) && Gone(l)) gone.Add(it); }
                    foreach (var it in gone) lv.Items.Remove(it); updating = false; Refresh2();
                    L(""); L(lv.Items.Count == 0 ? "✔ Listo: no quedan restos." : "Terminado. Los que siguen en la lista no se pudieron borrar (míralos arriba).");
                    Brand.Done(this, lv.Items.Count == 0 ? "Restos borrados" : "Restos borrados, con avisos",
                        gone.Count + " de " + chosen.Count + " elementos borrados en " + swRemove.Elapsed.ToString(@"mm\:ss") + "." + (lv.Items.Count > 0 ? "\nLos que siguen en la lista no se pudieron borrar." : "") + (reboot ? "\nAlgunos archivos se borrarán al reiniciar." : ""), lv.Items.Count == 0);
                    if (reboot && MessageBox.Show(this, "Algunos archivos estaban en uso y se borrarán al reiniciar el equipo.\n\n¿Reiniciar ahora?", "Reiniciar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        Sys.Run("shutdown.exe", "/r /t 10", null, 10000, false);
                });
            });
            th.IsBackground = true; th.Start();
        }

        // ¿ya no existe?
        static bool Gone(Leftover l)
        {
            try
            {
                switch (l.Kind)
                {
                    case LeftKind.Dir: return !Directory.Exists(l.Path);
                    case LeftKind.File: return !File.Exists(l.Path);
                    case LeftKind.RegKey: using (var k = LeftoverScanner.OpenKey(l.Path, false)) return k == null;
                    case LeftKind.RegValue: using (var k = LeftoverScanner.OpenKey(l.Path, false)) return k == null || k.GetValue(l.ValueName) == null;
                    default: using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + l.Path)) return k == null;
                }
            }
            catch { return false; }
        }
    }
}
