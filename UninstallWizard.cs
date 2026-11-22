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

    // Task = tarea programada (Path = «\Carpeta\Nombre» como la muestra el Programador de tareas)
    enum LeftKind { Dir, File, RegKey, RegValue, Service, Task }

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
            FindLocation(p);
            // hora de instalación: cuándo se creó la carpeta del programa (para el rastro retroactivo; se anota ahora porque el desinstalador la borra)
            p.InstallTime = null;
            try { if (p.Location.Length > 0 && Directory.Exists(p.Location)) p.InstallTime = Directory.GetCreationTime(p.Location); } catch { }
        }

        static void FindLocation(ProgInfo p)
        {
            var ex = ProtectedExact();
            if (p.Location.Length > 0 && Directory.Exists(p.Location) && !IsProtected(p.Location, ex)) return;
            p.Location = "";
            // orden: lo que registró Windows Installer → el icono → el desinstalador (subiendo un nivel si está en «uninst\», «remove\»…)
            // Si el icono está en una subcarpeta de la del desinstalador (OBS: «obs-studio\bin\64bit\obs64.exe» y «obs-studio\uninstall.exe»), manda la de arriba.
            string iconDir = UpFromUninstDir(T(DirOfCommand(p.Icon))), unDir = UpFromUninstDir(T(DirOfCommand(p.Uninstall)));
            if (iconDir.Length > 0 && unDir.Length > 0 && Under(iconDir, unDir)) iconDir = unDir;
            foreach (string c0 in new[] { MsiLocation(p), iconDir, unDir })
            {
                string cand = UpFromUninstDir(T(c0));
                if (string.IsNullOrEmpty(cand) || !Directory.Exists(cand) || IsProtected(cand, ex)) continue;
                if (Regex.IsMatch(cand + "\\", @"\\(Package Cache|Installer|Temp|Windows)\\", RegexOptions.IgnoreCase)) continue;
                p.Location = cand; return;
            }
        }

        // «C:\Prog\Foo\uninst» → «C:\Prog\Foo» (Wise usa uninst\unwise.exe, otros remove\remove.exe, uninstall\…)
        static string UpFromUninstDir(string d)
        {
            if (string.IsNullOrEmpty(d)) return d;
            if (Regex.IsMatch(Path.GetFileName(d), @"^_?(uninst|uninstall|uninstaller|remove|unins)$", RegexOptions.IgnoreCase)) return T(Path.GetDirectoryName(d));
            return d;
        }

        // ---------------------------------------------------- Windows Installer (MSI)
        // Código de producto {GUID}: la clave de «Uninstall» de un MSI se llama así; si no, se busca en el comando msiexec
        public static string ProductCode(ProgInfo p)
        {
            if (Regex.IsMatch(p.Key ?? "", @"^\{[0-9A-Fa-f\-]{36}\}$")) return p.Key;
            if ((p.Uninstall ?? "").IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0) { var m = Regex.Match(p.Uninstall, @"\{[0-9A-Fa-f\-]{36}\}"); if (m.Success) return m.Value; }
            return "";
        }

        // Windows Installer guarda los GUID «comprimidos»: {AAAAAAAA-BBBB-CCCC-DDEE-FF0011223344} → AAAAAAAA invertido, BBBB invertido, CCCC invertido, y cada par de bytes restante volteado
        public static string Squish(string guid)
        {
            string g = Regex.Replace(guid ?? "", "[{}-]", ""); if (g.Length != 32) return "";
            Func<string, string> rev = delegate (string s) { var a = s.ToCharArray(); Array.Reverse(a); return new string(a); };
            var sb = new StringBuilder(rev(g.Substring(0, 8)) + rev(g.Substring(8, 4)) + rev(g.Substring(12, 4)));
            for (int i = 16; i < 32; i += 2) { sb.Append(g[i + 1]); sb.Append(g[i]); }
            return sb.ToString().ToUpperInvariant();
        }

        static string MsiLocation(ProgInfo p)
        {
            string sq = Squish(ProductCode(p)); if (sq.Length == 0) return "";
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\S-1-5-18\Products\" + sq + @"\InstallProperties"))
                    if (k != null) return Convert.ToString(k.GetValue("InstallLocation"));
            }
            catch { }
            return "";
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
            // ¿el texto (un comando, una ruta, un valor) apunta a algo DENTRO de la carpeta del programa?
            // Se exige que tras la carpeta venga «\», comillas, coma, espacio o el final: «C:\Prog\Foo» no casa con «C:\Prog\FooBar».
            // También se prueba la forma corta 8.3 (PROGRA~1) y con variables de entorno expandidas.
            public bool Refs(string text)
            {
                if (Loc.Length == 0 || string.IsNullOrEmpty(text)) return false;
                string t = text.IndexOf('%') >= 0 ? Environment.ExpandEnvironmentVariables(text) : text;
                foreach (string loc in Locs)
                {
                    int i = 0;
                    while ((i = t.IndexOf(loc, i, StringComparison.OrdinalIgnoreCase)) >= 0)
                    {
                        int e = i + loc.Length;
                        if (e == t.Length || "\\\"', ;|".IndexOf(t[e]) >= 0) return true;
                        i = e;
                    }
                }
                return false;
            }
            List<string> locs;
            List<string> Locs
            {
                get
                {
                    if (locs != null) return locs;
                    locs = new List<string> { Loc };
                    try { var sb = new StringBuilder(520); if (GetShortPathName(Loc, sb, sb.Capacity) > 0 && !sb.ToString().Equals(Loc, StringComparison.OrdinalIgnoreCase)) locs.Add(T(sb.ToString())); } catch { }
                    return locs;
                }
            }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetShortPathName(string longPath, StringBuilder shortPath, int size);

        // ---------------------------------------------------- referencias a la carpeta del programa
        // Contenedores del sistema en «Classes»: de ellos solo se quita el verbo o el manejador del programa, nunca la clave entera
        static readonly HashSet<string> ShellContainers = new HashSet<string>(new[] { "*", "Directory", @"Directory\Background", "Folder", "Drive", "AllFilesystemObjects", "DesktopBackground", "LibraryFolder", @"LibraryFolder\background" }, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> ClassesSkip = new HashSet<string>(new[] { "CLSID", "TypeLib", "Interface", "Installer", "WOW6432Node", "AppID", "Local Settings", "Extensions", "ActivatableClasses", "PackagedCom", "SystemFileAssociations" }, StringComparer.OrdinalIgnoreCase);

        static string Def(RegistryKey k, string sub)
        {
            try { using (var s = k.OpenSubKey(sub)) return s == null ? "" : Convert.ToString(s.GetValue("")); } catch { return ""; }
        }

        // ---------------------------------------------------- índice de «Classes» (se lee UNA vez; con varios programas se reutiliza)
        // Recorrer HKLM\SOFTWARE\Classes (~300 000 claves) es lo más lento de la búsqueda de restos. Se guarda en memoria solo lo que
        // importa (servidores COM, rutas de TypeLib, comandos e iconos de cada tipo de archivo, manejadores del clic derecho y «Abrir con»)
        // y cada programa se compara contra eso sin volver a tocar el registro.
        public class RefIndex
        {
            public class Cls { public string Path, Guid; public string[] Servers; }
            public class Tlb { public string Path; public List<string> Files = new List<string>(); }
            public class Verb { public string Name, Command, Icon; }
            public class ProgId { public string Root, Name, DefaultIcon; public bool UrlProtocol, Container; public List<Verb> Verbs = new List<Verb>(); public List<KeyValuePair<string, string>> Handlers = new List<KeyValuePair<string, string>>(); }
            public class OpenWith { public string Path, Ext; public string[] Values; }
            public List<Cls> Clsids = new List<Cls>();
            public List<Tlb> TypeLibs = new List<Tlb>();
            public List<ProgId> ProgIds = new List<ProgId>();
            public List<OpenWith> OpenWiths = new List<OpenWith>();
            public List<string> Roots;
            public List<ProgInfo> Programs;          // programas instalados (para el rastro por hora: lo que es de otros no se propone)
        }

        public static RefIndex BuildIndex()
        {
            var ix = new RefIndex { Roots = Roots() };
            var classes = new List<string> { @"HKLM\SOFTWARE\Classes" };
            foreach (string r in ix.Roots) if (r != "HKLM") classes.Add(r + @"\SOFTWARE\Classes");
            foreach (string cr in classes)
                using (var ck = OpenKey(cr, false))
                {
                    if (ck == null) continue;
                    foreach (string clsRoot in new[] { "CLSID", @"WOW6432Node\CLSID" })
                        try
                        {
                            using (var cl = ck.OpenSubKey(clsRoot))
                                if (cl != null)
                                    foreach (string g in cl.GetSubKeyNames())
                                        using (var k = cl.OpenSubKey(g))
                                        {
                                            if (k == null) continue;
                                            var sv = new[] { Def(k, "InprocServer32"), Def(k, "LocalServer32"), Def(k, "InprocHandler32") }.Where(s => s.Length > 0).ToArray();
                                            if (sv.Length > 0) ix.Clsids.Add(new RefIndex.Cls { Path = cr + "\\" + clsRoot + "\\" + g, Guid = g, Servers = sv });
                                        }
                        }
                        catch { }
                    foreach (string tlRoot in new[] { "TypeLib", @"WOW6432Node\TypeLib" })
                        try
                        {
                            using (var tl = ck.OpenSubKey(tlRoot))
                                if (tl != null)
                                    foreach (string g in tl.GetSubKeyNames())
                                        using (var gk = tl.OpenSubKey(g))
                                        {
                                            if (gk == null) continue; var t = new RefIndex.Tlb { Path = cr + "\\" + tlRoot + "\\" + g };
                                            foreach (string ver in gk.GetSubKeyNames())
                                                using (var vk = gk.OpenSubKey(ver))
                                                    if (vk != null) foreach (string lcid in vk.GetSubKeyNames()) foreach (string w in new[] { @"\win32", @"\win64" }) { string f = Def(vk, lcid + w); if (f.Length > 0) t.Files.Add(f); }
                                            if (t.Files.Count > 0) ix.TypeLibs.Add(t);
                                        }
                        }
                        catch { }
                    try
                    {
                        var names = ck.GetSubKeyNames().Where(n => !n.StartsWith(".") && !ClassesSkip.Contains(n)).ToList();
                        names.Add(@"Directory\Background"); names.Add(@"LibraryFolder\background");
                        using (var apps = ck.OpenSubKey("Applications")) if (apps != null) names.AddRange(apps.GetSubKeyNames().Select(a => @"Applications\" + a));
                        foreach (string n in names)
                            using (var pk = ck.OpenSubKey(n))
                            {
                                if (pk == null) continue;
                                var pi = new RefIndex.ProgId { Root = cr, Name = n, DefaultIcon = Def(pk, "DefaultIcon"), UrlProtocol = pk.GetValue("URL Protocol") != null, Container = ShellContainers.Contains(n) };
                                using (var sh = pk.OpenSubKey("shell"))
                                    if (sh != null)
                                        foreach (string v in sh.GetSubKeyNames())
                                            using (var vk = sh.OpenSubKey(v))
                                                if (vk != null) pi.Verbs.Add(new RefIndex.Verb { Name = v, Command = Def(vk, "command"), Icon = Convert.ToString(vk.GetValue("Icon")) });
                                if (pi.Container)
                                    foreach (string hx in new[] { "ContextMenuHandlers", "DragDropHandlers", "PropertySheetHandlers", "CopyHookHandlers" })
                                        using (var hk = pk.OpenSubKey(@"shellex\" + hx))
                                            if (hk != null)
                                                foreach (string h in hk.GetSubKeyNames())
                                                    pi.Handlers.Add(new KeyValuePair<string, string>(@"shellex\" + hx + "\\" + h, Regex.IsMatch(h, @"^\{[0-9A-Fa-f\-]{36}\}$") ? h : Def(hk, h)));
                                // solo se guarda lo que puede apuntar a un programa (con verbos, icono o manejadores)
                                if (pi.Verbs.Count > 0 || pi.DefaultIcon.Length > 0 || pi.Handlers.Count > 0) ix.ProgIds.Add(pi);
                            }
                        foreach (string ext in ck.GetSubKeyNames().Where(x => x.StartsWith(".")))
                            using (var ow = ck.OpenSubKey(ext + @"\OpenWithProgids"))
                                if (ow != null) { var v = ow.GetValueNames(); if (v.Length > 0) ix.OpenWiths.Add(new RefIndex.OpenWith { Path = cr + "\\" + ext + @"\OpenWithProgids", Ext = ext, Values = v }); }
                    }
                    catch { }
                }
            ix.Programs = ProgCore.List(false);
            return ix;
        }

        static string ExeToken(string cmd)
        {
            try { string e = Norm(Path.GetFileNameWithoutExtension(Regex.Replace(ProgCore.ExePath(cmd), @",\s*-?\d+$", ""))); return e.Length >= 3 ? e : null; } catch { return null; }
        }

        static void ScanReferences(Ctx c, List<Leftover> res, RefIndex ix)
        {
            if (c.Loc.Length == 0) return;
            var roots = ix.Roots;
            var deadClsid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deadProgId = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 1) objetos COM (CLSID) cuyo servidor es un archivo del programa: se borra la clave del CLSID
            foreach (var x in ix.Clsids)
                if (x.Servers.Any(c.Refs)) { deadClsid.Add(x.Guid); res.Add(new Leftover { Kind = LeftKind.RegKey, Path = x.Path, Why = "objeto COM del programa", Sure = true }); }
            // 2) bibliotecas de tipos (TypeLib) del programa
            foreach (var t in ix.TypeLibs)
                if (t.Files.Any(c.Refs)) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = t.Path, Why = "biblioteca de tipos COM del programa", Sure = true });
            // 3) tipos de archivo (ProgID), «Applications\x.exe» y entradas del clic derecho que abren el programa
            foreach (var pi in ix.ProgIds)
            {
                var hitVerbs = pi.Verbs.Where(v => c.Refs(v.Command) || c.Refs(v.Icon)).ToList();
                bool icon = c.Refs(pi.DefaultIcon);
                string cr = pi.Root, n = pi.Name;
                if (pi.Container)
                {
                    // contenedor del sistema: solo el verbo del programa y los manejadores que son objetos COM del programa
                    foreach (var v in hitVerbs) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = cr + "\\" + n + @"\shell\" + v.Name, Why = "entrada del clic derecho del programa", Sure = true });
                    foreach (var h in pi.Handlers) if (deadClsid.Contains(h.Value)) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = cr + "\\" + n + "\\" + h.Key, Why = "extensión del clic derecho del programa", Sure = true });
                    continue;
                }
                if (hitVerbs.Count == 0 && !icon) continue;
                if (hitVerbs.Count == pi.Verbs.Count)
                {
                    // todos sus comandos abren el programa. ¿Es SUYO el tipo de archivo, o es de Windows y el programa solo le cambió los verbos
                    // (p. ej. «DVD» o «AudioCD», que VLC secuestra)? Es suyo si: «Applications\x.exe», protocolo propio (URL Protocol),
                    // o el nombre empieza como su ejecutable o como el programa («VLC.mp4» → vlc.exe, «WinRAR.ZIP» → WinRAR).
                    var exes = hitVerbs.Select(v => ExeToken(v.Command)).Concat(icon ? new[] { ExeToken(pi.DefaultIcon) } : new string[0]).Where(e => e != null).ToList();
                    string nn = Norm(n);
                    bool owned = n.StartsWith(@"Applications\", StringComparison.OrdinalIgnoreCase) || pi.UrlProtocol || exes.Any(e => nn.StartsWith(e)) || c.Match(nn) > 0;
                    if (owned)
                    {
                        deadProgId.Add(n);
                        res.Add(new Leftover { Kind = LeftKind.RegKey, Path = cr + "\\" + n, Sure = true, Why = n.StartsWith(@"Applications\", StringComparison.OrdinalIgnoreCase) ? "registro de la aplicación en «Abrir con»" : "tipo de archivo del programa" });
                    }
                    else foreach (var v in hitVerbs) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = cr + "\\" + n + @"\shell\" + v.Name, Why = "acción del programa en un tipo de archivo de Windows", Sure = true });   // la clave (p. ej. «DVD») es de Windows: solo el verbo
                }
                else foreach (var v in hitVerbs) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = cr + "\\" + n + @"\shell\" + v.Name, Why = "acción del programa en un tipo de archivo ajeno", Sure = true });
            }
            // 4) extensiones (.xyz) que ofrecían «Abrir con» ese tipo de archivo
            if (deadProgId.Count > 0)
                foreach (var ow in ix.OpenWiths)
                    foreach (string vn in ow.Values)
                        if (deadProgId.Contains(vn)) res.Add(new Leftover { Kind = LeftKind.RegValue, Path = ow.Path, ValueName = vn, Why = "«Abrir con» del programa para " + ow.Ext, Sure = true });

            // 5) listas de rutas donde el NOMBRE del valor es la ruta de un archivo del programa
            var byName = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs", "biblioteca compartida registrada"),
                new KeyValuePair<string, string>(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\SharedDLLs", "biblioteca compartida registrada"),
                new KeyValuePair<string, string>(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\Folders", "carpeta registrada en Windows Installer"),
                new KeyValuePair<string, string>(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", "modo de compatibilidad del programa"),
            };
            foreach (string r in roots.Where(x => x != "HKLM"))
            {
                byName.Add(new KeyValuePair<string, string>(r + @"\SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", "nombre del programa en la caché de Explorer"));
                byName.Add(new KeyValuePair<string, string>(r + @"\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", "historial del Asistente de compatibilidad"));
                byName.Add(new KeyValuePair<string, string>(r + @"\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", "modo de compatibilidad del programa"));
            }
            foreach (var kv in byName)
                try
                {
                    using (var k = OpenKey(kv.Key, false))
                        if (k != null)
                            foreach (string vn in k.GetValueNames())
                                if (c.Refs(vn)) res.Add(new Leftover { Kind = LeftKind.RegValue, Path = kv.Key, ValueName = vn, Why = kv.Value, Sure = true });
                }
                catch { }

            // 6) reglas del firewall de Windows para ejecutables del programa («…|App=C:\…\foo.exe|…»)
            try
            {
                const string fw = @"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
                using (var k = OpenKey(fw, false))
                    if (k != null)
                        foreach (string vn in k.GetValueNames())
                        {
                            var m = Regex.Match(Convert.ToString(k.GetValue(vn)), @"\|App=([^|]+)", RegexOptions.IgnoreCase);
                            if (m.Success && c.Refs(m.Groups[1].Value)) res.Add(new Leftover { Kind = LeftKind.RegValue, Path = fw, ValueName = vn, Why = "regla del firewall para " + Path.GetFileName(m.Groups[1].Value), Sure = true });
                        }
            }
            catch { }
        }

        // ---------------------------------------------------- registro de Windows Installer que quedó huérfano (MSI ya desinstalado o roto)
        static void ScanMsi(ProgInfo p, List<Leftover> res)
        {
            string sq = Squish(ProductCode(p)); if (sq.Length == 0) return;
            var keys = new List<string>
            {
                @"HKLM\SOFTWARE\Classes\Installer\Products\" + sq, @"HKLM\SOFTWARE\Classes\Installer\Features\" + sq,
                @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\S-1-5-18\Products\" + sq,
            };
            foreach (string r in Roots().Where(x => x != "HKLM")) { keys.Add(r + @"\SOFTWARE\Microsoft\Installer\Products\" + sq); keys.Add(r + @"\SOFTWARE\Microsoft\Installer\Features\" + sq); }
            foreach (string k in keys)
                try { using (var o = OpenKey(k, false)) if (o != null) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = k, Why = "registro de Windows Installer del programa", Sure = true }); } catch { }
            // códigos de actualización: un valor con el producto dentro de cada UpgradeCode (si el código queda vacío, se borra entero)
            foreach (string uc in new[] { @"HKLM\SOFTWARE\Classes\Installer\UpgradeCodes" })
                try
                {
                    using (var u = OpenKey(uc, false))
                        if (u != null)
                            foreach (string g in u.GetSubKeyNames())
                                using (var gk = u.OpenSubKey(g))
                                    if (gk != null && gk.GetValue(sq) != null)
                                    {
                                        if (gk.ValueCount == 1 && gk.SubKeyCount == 0) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = uc + "\\" + g, Why = "código de actualización de Windows Installer", Sure = true });
                                        else res.Add(new Leftover { Kind = LeftKind.RegValue, Path = uc + "\\" + g, ValueName = sq, Why = "código de actualización de Windows Installer", Sure = true });
                                    }
                }
                catch { }
        }

        // ---------------------------------------------------- tareas programadas (se leen los XML de System32\Tasks)
        static void ScanTasks(Ctx c, List<Leftover> res)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
            if (!Directory.Exists(root)) return;
            var files = new List<string>();
            try { files = LnkDirs(root).SelectMany(d => { try { return Directory.GetFiles(d); } catch { return new string[0]; } }).ToList(); } catch { }
            foreach (string f in files)
            {
                string rel = f.Substring(root.Length);                                    // «\Carpeta\Nombre»
                if (rel.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;
                string xml = TaskXml(f); if (xml == null) continue;
                var cmds = Regex.Matches(xml, @"<Command>([^<]*)</Command>").Cast<Match>().Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim().Trim('"'))).ToList();
                var args = Regex.Matches(xml, @"<Arguments>([^<]*)</Arguments>").Cast<Match>().Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
                bool inLoc = cmds.Any(c.Refs) || args.Any(c.Refs);
                bool byName = c.Match(Norm(Path.GetFileName(f))) == 2;
                bool broken = cmds.Count > 0 && cmds.All(x => { string e = Environment.ExpandEnvironmentVariables(x); return e.IndexOf('\\') >= 0 && !File.Exists(e); });
                if (inLoc) res.Add(new Leftover { Kind = LeftKind.Task, Path = rel, Why = "tarea programada que ejecuta el programa", Sure = true });
                else if (byName) res.Add(new Leftover { Kind = LeftKind.Task, Path = rel, Why = broken ? "tarea programada con el nombre del programa (su ejecutable ya no existe)" : "tarea programada con el nombre del programa", Sure = broken });
            }
        }

        // ---------------------------------------------------- rastro retroactivo (programas instalados sin rastreo)
        // La carpeta del programa dice CUÁNDO se instaló. Lo que se creó en esos mismos minutos (carpetas, accesos, claves, servicios, tareas,
        // archivos del diario USN) es muy probablemente del mismo instalador aunque se llame distinto. Como no se sabe QUÉ proceso lo creó
        // (si se instalaron dos cosas a la vez se mezclan), sale como «Revisar», salvo que además coincida por nombre.
        static void ScanByTime(ProgInfo p, Ctx c, List<Leftover> res, List<ProgInfo> programs)
        {
            if (!p.InstallTime.HasValue) return;
            if (programs == null) programs = ProgCore.List(false);
            DateTime t = p.InstallTime.Value, a = t.AddMinutes(-2), b = t.AddMinutes(10);
            Func<DateTime, bool> inW = delegate (DateTime d) { return d >= a && d <= b; };

            // Lo que es de OTRO programa instalado no se propone (en un PC recién formateado se instala todo en el mismo minuto):
            // dentro de su carpeta o conteniéndola («VideoLAN» contiene la de VLC), o con su nombre / el de su carpeta / el de su editor.
            var otherLocs = new List<string>(); var otherNames = new HashSet<string>(); var crowd = new List<string>();
            foreach (var o in programs)
            {
                if (o.RegPath.Equals(p.RegPath, StringComparison.OrdinalIgnoreCase)) continue;
                string ol = T(o.Location);
                if (ol.Length < 8) { string ud = UpFromUninstDir(T(DirOfCommand(o.Uninstall))), id = UpFromUninstDir(T(DirOfCommand(o.Icon))); ol = ud.Length >= 8 && !Regex.IsMatch(ud, @"\\(Package Cache|Installer|Temp|Windows)(\\|$)", RegexOptions.IgnoreCase) ? ud : id; }
                if (ol.Length >= 8 && !IsProtected(ol, c.Ex) && Directory.Exists(ol))
                {
                    otherLocs.Add(ol);
                    try { if (inW(Directory.GetCreationTime(ol))) crowd.Add(o.Name); } catch { }
                    foreach (string lf in new[] { Path.GetFileName(ol), Path.GetFileName(T(Path.GetDirectoryName(ol))) })
                    { string n = Norm(lf); if (n.Length >= 3 && !GenericLeaf.Contains(n)) otherNames.Add(n); }     // 3 letras («vlc») solo casan exactas (ver otherName)
                }
                string on = CleanName(o.Name); if (on.Length >= 4) otherNames.Add(on);
                string op = CleanPublisher(o.Publisher); if (op.Length >= 4) otherNames.Add(op);
            }
            foreach (string n in c.Names) otherNames.Remove(n); if (c.PubN.Length > 0) otherNames.Remove(c.PubN);
            Func<string, bool> otherPath = delegate (string path) { return otherLocs.Any(o => path.Equals(o, StringComparison.OrdinalIgnoreCase) || Under(path, o) || Under(o, path)); };
            Func<string, bool> otherName = delegate (string leaf)
            {
                string n = Norm(leaf); if (n.Length < 3) return false;
                return otherNames.Any(o => n == o || (o.Length >= 5 && n.Contains(o)) || (n.Length >= 5 && o.Contains(n)));
            };

            string why = "creado a la misma hora que el programa (" + t.ToString("dd/MM/yyyy HH:mm") + ")" +
                (crowd.Count > 0 ? " · ojo: a la vez se instaló " + string.Join(", ", crowd.Take(3).ToArray()) + (crowd.Count > 3 ? " y " + (crowd.Count - 3) + " más" : "") : "");
            var have = new HashSet<string>(res.Select(l => l.Path), StringComparer.OrdinalIgnoreCase);
            var haveDirs = res.Where(l => l.Kind == LeftKind.Dir).Select(l => l.Path).ToList();
            Func<string, bool> skip = delegate (string path)
            {
                return have.Contains(path) || haveDirs.Any(d => Under(path, d)) || (c.Loc.Length > 0 && (path.Equals(c.Loc, StringComparison.OrdinalIgnoreCase) || Under(path, c.Loc))) || IsProtected(path, c.Ex) || Usn.Noise(path)
                    || otherPath(path) || (c.Match(Norm(Path.GetFileName(path))) == 0 && otherName(Path.GetFileName(path)));
            };
            // si en esos minutos se instalaron 2 o más programas más (PC recién formateado, Kit post-formateo), la hora ya no distingue nada:
            // solo se propone lo que además coincide por nombre
            bool crowded = crowd.Count >= 2;
            Action<LeftKind, string, string, string> add = delegate (LeftKind k, string path, string value, string name)
            {
                if (crowded && c.Match(Norm(name)) == 0) return;
                if (k == LeftKind.RegKey && c.Match(Norm(name)) == 0 && otherName(name)) return;
                if (!have.Add(path + "|" + value)) return;
                res.Add(new Leftover { Kind = k, Path = path, ValueName = value, Why = why, Sure = c.Match(Norm(name)) > 0 });
                if (k == LeftKind.Dir) haveDirs.Add(path);
            };
            Func<string, DateTime> created = delegate (string path) { try { return File.GetCreationTime(path); } catch { return DateTime.MinValue; } };

            // 1) carpetas de primer nivel (y de segundo, dentro de las que ya existían: «editor\programa»)
            List<string> roots, desktops, startMenus; Places(out roots, out desktops, out startMenus);
            foreach (string root in roots)
                foreach (string d in SafeDirs(root))
                {
                    DateTime cr = created(d);
                    if (inW(cr)) { if (!skip(d)) add(LeftKind.Dir, d, null, Path.GetFileName(d)); }
                    else if (cr < a && !IsProtected(d, c.Ex))
                        foreach (string x in SafeDirs(d)) if (inW(created(x)) && !skip(x)) add(LeftKind.Dir, x, null, Path.GetFileName(x));
                }
            // 2) accesos directos creados en esa ventana (no los anclados a la barra: Windows los rehace solo), salvo los que abren otro programa
            foreach (string dir in startMenus.Where(s => s.EndsWith(@"\Start Menu\Programs", StringComparison.OrdinalIgnoreCase)).SelectMany(LnkDirs).Concat(desktops).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string f in Lnks(dir))
                {
                    if (!inW(created(f)) || skip(f)) continue;
                    string target = LnkTarget(f); if (target.Length > 0 && otherPath(target)) continue;
                    string folder = Path.GetFileName(T(Path.GetDirectoryName(f)));                       // «…\Programs\K-Lite Codec Pack\Configuration\x.lnk»
                    if (Path.GetDirectoryName(f).Split('\\').SkipWhile(s => !s.Equals("Programs", StringComparison.OrdinalIgnoreCase)).Skip(1).Any(otherName)) continue;
                    add(LeftKind.File, f, null, Path.GetFileNameWithoutExtension(f));
                }

            // 3) registro: claves de primer nivel escritas en esa ventana. Si la clave ya existía (editor con otros productos: alguna subclave
            //    es más vieja), solo se proponen las subclaves de la ventana, nunca la del editor entera
            foreach (string par in new[] { @"HKLM\SOFTWARE", @"HKLM\SOFTWARE\WOW6432Node", @"HKCU\SOFTWARE" })
                try
                {
                    using (var pk = OpenKey(par, false))
                        if (pk != null)
                            foreach (string sub in pk.GetSubKeyNames())
                            {
                                if (RegBlock.Contains(Norm(sub))) continue;
                                using (var k = pk.OpenSubKey(sub))
                                {
                                    if (k == null || !inW(InstallTracker.LastWrite(k))) continue;
                                    bool older = false; var hits = new List<string>();
                                    foreach (string s2 in k.GetSubKeyNames())
                                        using (var k2 = k.OpenSubKey(s2))
                                        {
                                            if (k2 == null) continue; DateTime lw2 = InstallTracker.LastWrite(k2);
                                            if (lw2 < a) older = true; else if (inW(lw2)) hits.Add(s2);
                                        }
                                    if (!older) add(LeftKind.RegKey, par + "\\" + sub, null, sub);
                                    else foreach (string h in hits) add(LeftKind.RegKey, par + "\\" + sub + "\\" + h, null, h);
                                }
                            }
                }
                catch { }
            // 4) servicios y drivers cuya clave se escribió en esa ventana y cuyo ejecutable no es de Windows
            try
            {
                string win = T(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                using (var sv = OpenKey(@"HKLM\SYSTEM\CurrentControlSet\Services", false))
                    if (sv != null)
                        foreach (string s in sv.GetSubKeyNames())
                            using (var k = sv.OpenSubKey(s))
                            {
                                if (k == null || !inW(InstallTracker.LastWrite(k))) continue;
                                string img = Environment.ExpandEnvironmentVariables(Convert.ToString(k.GetValue("ImagePath"))).Replace(@"\??\", "");
                                if (img.Length == 0 || img.IndexOf(win + "\\", StringComparison.OrdinalIgnoreCase) >= 0 || img.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) || img.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase)) continue;
                                // el ejecutable del servicio también tiene que ser de esa hora (la clave se reescribe con cualquier cambio de configuración)
                                string exe = ProgCore.ExePath(img); if (exe.Length == 0 || otherPath(exe) || !inW(created(exe))) continue;
                                if (!have.Add("svc|" + s)) continue;
                                res.Add(new Leftover { Kind = LeftKind.Service, Path = s, Why = "servicio " + why, Sure = c.Match(Norm(s)) == 2 });
                            }
            }
            catch { }
            // 5) tareas programadas creadas en esa ventana
            try
            {
                string troot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
                foreach (string d in LnkDirs(troot))
                    foreach (string f in Directory.GetFiles(d))
                    {
                        string rel = f.Substring(troot.Length);
                        if (rel.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || !inW(created(f))) continue;
                        add(LeftKind.Task, rel, null, Path.GetFileName(f));
                    }
            }
            catch { }
            // 6) diario USN: si todavía llega a esa fecha, los archivos y carpetas creados en esa ventana en cualquier sitio
            bool covered;
            foreach (var kv in Usn.CreatedBetween(a, b, out covered))
                if (!skip(kv.Key)) add(kv.Value ? LeftKind.Dir : LeftKind.File, kv.Key, null, Path.GetFileNameWithoutExtension(kv.Key));
        }

        public static List<Leftover> Scan(ProgInfo p, Action<string> say) { return Scan(p, say, null); }

        // ix: índice de «Classes» ya leído (con varios programas se construye una vez y se pasa a todos); null = se lee aquí si hace falta
        public static List<Leftover> Scan(ProgInfo p, Action<string> say, RefIndex ix)
        {
            var res = new List<Leftover>();
            var c = new Ctx { Ex = ProtectedExact() };
            string cn = CleanName(p.Name); if (cn.Length >= 4) c.Names.Add(cn);
            string loc = T(p.Location);
            if (loc.Length >= 8 && !IsProtected(loc, c.Ex)) { c.Loc = loc; string ln = Norm(Path.GetFileName(loc)); if (ln.Length >= 4 && !GenericLeaf.Contains(ln)) c.Names.Add(ln); }
            string pub = CleanPublisher(p.Publisher); if (pub.Length >= 4 && !c.Names.Contains(pub)) c.PubN = pub;
            // 0) rastro de instalación: si el programa se instaló con «Instalar con rastreo», está anotado TODO lo que creó
            var tr = InstallTracker.ForProgram(p);
            if (tr != null)
            {
                if (say != null) say("Usando el rastro de instalación…");
                foreach (var it in tr.Items)
                    if (InstallTracker.Exists(it))
                        res.Add(new Leftover { Kind = it.Kind, Path = it.Path, ValueName = it.Value, Sure = it.Sure, Why = "anotado al instalarlo (rastreo del " + tr.Start.ToString("dd/MM/yyyy HH:mm") + ")" });
            }
            if (c.Names.Count == 0 && c.Loc.Length == 0) { Prune(res); foreach (var l in res) l.Owner = p.Name; return Sorted(res); }

            if (say != null) say("Buscando carpetas y accesos directos…");
            ScanFiles(p, c, res);
            if (say != null) say("Buscando en el registro…");
            ScanRegistry(p, c, res);
            // Además del nombre, se busca POR RUTA: todo lo que en el sistema apunte a la carpeta del programa (COM, menús del clic derecho,
            // asociaciones, firewall, cachés de Explorer, tareas programadas…). Es lo que más restos encuentra y lo más seguro.
            if (say != null) say("Buscando referencias a la carpeta del programa…");
            if (ix == null && c.Loc.Length > 0) ix = BuildIndex();
            if (ix != null) ScanReferences(c, res, ix);
            ScanMsi(p, res);
            if (say != null) say("Buscando tareas programadas…");
            ScanTasks(c, res);
            // sin rastro: lo que se creó a la misma hora que el programa (fechas NTFS, registro, servicios, tareas, diario USN)
            if (tr == null) { if (say != null) say("Buscando lo creado a la misma hora que el programa…"); ScanByTime(p, c, res, ix != null ? ix.Programs : null); }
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
            return res.OrderBy(l => l.Kind == LeftKind.Dir || l.Kind == LeftKind.File ? 0 : l.Kind == LeftKind.Service ? 2 : l.Kind == LeftKind.Task ? 3 : 1).ThenBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ToList();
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

        // Dónde suelen quedar los restos: carpetas raíz (se mira su primer nivel), escritorios y menús Inicio (con anclados)
        static void Places(out List<string> roots, out List<string> desktops, out List<string> startMenus)
        {
            roots = new List<string> { Env("ProgramFiles"), Env("ProgramFiles(x86)"), Env("CommonProgramFiles"), Env("CommonProgramFiles(x86)"), Env("ProgramData"), Env("ProgramData") + @"\Microsoft\Windows\Start Menu\Programs" };
            desktops = new List<string> { Env("Public") + @"\Desktop" };
            startMenus = new List<string> { Env("ProgramData") + @"\Microsoft\Windows\Start Menu\Programs" };
            foreach (var pr in ProfileDirs())
            {
                roots.AddRange(new[] { pr + @"\AppData\Roaming", pr + @"\AppData\Local", pr + @"\AppData\Local\Programs", pr + @"\AppData\LocalLow", pr + @"\AppData\Roaming\Microsoft\Windows\Start Menu\Programs" });
                desktops.Add(pr + @"\Desktop"); startMenus.Add(pr + @"\AppData\Roaming\Microsoft\Windows\Start Menu\Programs");
                startMenus.Add(pr + @"\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch");      // incluye «User Pinned\TaskBar» (anclados a la barra de tareas)
            }
            roots = roots.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static void ScanFiles(ProgInfo p, Ctx c, List<Leftover> res)
        {
            // 1) la propia carpeta de instalación
            if (c.Loc.Length > 0 && Directory.Exists(c.Loc))
            {
                bool known = Under(c.Loc, Env("ProgramFiles")) || Under(c.Loc, Env("ProgramFiles(x86)")) || Under(c.Loc, Env("ProgramData")) || Regex.IsMatch(c.Loc, @"\\AppData\\", RegexOptions.IgnoreCase);
                res.Add(new Leftover { Kind = LeftKind.Dir, Path = c.Loc, Why = "carpeta de instalación del programa", Sure = known || c.Match(Norm(Path.GetFileName(c.Loc))) > 0 });
            }
            // 2) carpetas con el nombre del programa (o del editor / programa) en los lugares habituales
            List<string> roots, desktops, startMenus; Places(out roots, out desktops, out startMenus);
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
            // 3) accesos directos (menú Inicio con TODAS sus subcarpetas, anclados y escritorio): los que apuntan a la carpeta del programa o se llaman como él
            var lnkHits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in startMenus.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(LnkDirs).Concat(desktops.Where(x => x.Length > 0)).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string f in Lnks(dir))
                {
                    int before = res.Count;
                    int m = c.Match(Norm(Path.GetFileNameWithoutExtension(f)));
                    string target = LnkTarget(f); bool inLoc = c.Loc.Length > 0 && target.Length > 0 && (Under(target, c.Loc) || target.Equals(c.Loc, StringComparison.OrdinalIgnoreCase));
                    bool broken = target.Length > 0 && !File.Exists(target) && !Directory.Exists(target);
                    if (inLoc) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo a la carpeta del programa", Sure = true });
                    else if (m > 0 && broken) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo roto con el nombre del programa", Sure = m == 2 });
                    else if (m == 2) res.Add(new Leftover { Kind = LeftKind.File, Path = f, Why = "acceso directo con el nombre del programa (apunta a otro sitio)", Sure = false });
                    if (res.Count > before && res[res.Count - 1].Sure) lnkHits.Add(f);
                }
            // 4) subcarpeta del menú Inicio que se queda vacía al quitar esos accesos (p. ej. «Inicio\Programas\Foo» con «Foo.lnk» y «Desinstalar Foo.lnk»)
            var smRoots = new HashSet<string>(startMenus.Select(T).Where(s => s.EndsWith(@"\Start Menu\Programs", StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);   // nunca Quick Launch / anclados
            foreach (var g in lnkHits.GroupBy(f => T(Path.GetDirectoryName(f)), StringComparer.OrdinalIgnoreCase))
            {
                if (smRoots.Contains(g.Key) || !smRoots.Any(r => Under(g.Key, r)) || IsProtected(g.Key, c.Ex)) continue;
                try
                {
                    var rest = Directory.GetFileSystemEntries(g.Key).Where(e => !Path.GetFileName(e).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && !g.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (rest.Count == 0) res.Add(new Leftover { Kind = LeftKind.Dir, Path = g.Key, Why = "carpeta del menú Inicio del programa (queda vacía)", Sure = true });
                }
                catch { }
            }
        }

        // La carpeta y todas sus subcarpetas (sin seguir enlaces); para recorrer el menú Inicio entero
        static IEnumerable<string> LnkDirs(string root)
        {
            var r = new List<string>(); var st = new Stack<string>(); if (Directory.Exists(root)) st.Push(root);
            while (st.Count > 0 && r.Count < 3000)
            {
                string d = st.Pop(); r.Add(d);
                try { foreach (string s in Directory.GetDirectories(d)) { try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) == 0) st.Push(s); } catch { } } } catch { }
            }
            return r;
        }

        static object wsh;
        // destino de cada acceso directo, recordado mientras el .lnk no cambie (resolverlo por COM es lento y el menú Inicio tiene cientos)
        static readonly Dictionary<string, KeyValuePair<DateTime, string>> lnkCache = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
        public static string LnkTarget(string f)
        {
            DateTime mt; try { mt = File.GetLastWriteTimeUtc(f); } catch { return ""; }
            lock (lnkCache)
            {
                KeyValuePair<DateTime, string> c; if (lnkCache.TryGetValue(f, out c) && c.Key == mt) return c.Value;
                string t = "";
                try
                {
                    if (wsh == null) wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    dynamic sh = wsh; dynamic l = sh.CreateShortcut(f); t = Convert.ToString(l.TargetPath);
                }
                catch { }
                lnkCache[f] = new KeyValuePair<DateTime, string>(mt, t); return t;
            }
        }

        // texto de cada tarea programada, recordado mientras el archivo no cambie
        static readonly Dictionary<string, KeyValuePair<DateTime, string>> taskCache = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
        static string TaskXml(string f)
        {
            DateTime mt; try { mt = File.GetLastWriteTimeUtc(f); } catch { return null; }
            lock (taskCache)
            {
                KeyValuePair<DateTime, string> c; if (taskCache.TryGetValue(f, out c) && c.Key == mt) return c.Value;
                string x; try { x = File.ReadAllText(f); } catch { x = null; }
                taskCache[f] = new KeyValuePair<DateTime, string>(mt, x); return x;
            }
        }

        static void ScanRegistry(ProgInfo p, Ctx c, List<Leftover> res)
        {
            // 1) la entrada de «Programas y características», si todavía está
            try { using (var k = OpenKey(p.RegPath, false)) if (k != null) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = p.RegPath, Why = "entrada en Programas y características", Sure = true }); } catch { }

            foreach (var root in Roots())
            {
                string hn = root; bool lm = hn == "HKLM";
                string dummy;
                using (var bk = OpenRoot(hn + "\\x", out dummy))
                {
                    if (bk == null) continue;
                    // 2) HKLM|HKCU\SOFTWARE[\WOW6432Node]\<programa> y \<editor>\<programa>
                    var parents = lm ? new[] { "SOFTWARE", @"SOFTWARE\WOW6432Node" } : new[] { "SOFTWARE" };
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
                                    bool inLoc = c.Refs(data);
                                    bool byName = c.Match(Norm(vn)) == 2;
                                    if (!inLoc && !byName) continue;
                                    res.Add(new Leftover { Kind = LeftKind.RegValue, Path = hn + "\\" + rp, ValueName = vn, Why = inLoc ? "arranque automático desde la carpeta del programa" : "arranque automático con el nombre del programa", Sure = inLoc });
                                    // el interruptor «activado/desactivado» que guarda el Administrador de tareas para esa misma entrada
                                    foreach (string sa in new[] { "Run", "Run32" })
                                        using (var ak = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + sa))
                                            if (ak != null && ak.GetValue(vn) != null) res.Add(new Leftover { Kind = LeftKind.RegValue, Path = hn + @"\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + sa, ValueName = vn, Why = "estado de arranque (Administrador de tareas)", Sure = inLoc });
                                }
                            }
                        }
                        catch { }

                    // 4) «App Paths» que apuntan a la carpeta del programa (de equipo y de cada usuario)
                    if (c.Loc.Length > 0)
                        try
                        {
                            using (var ap = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                                if (ap != null)
                                    foreach (string s in ap.GetSubKeyNames())
                                        using (var k = ap.OpenSubKey(s))
                                        {
                                            if (k == null) continue;
                                            string d = Convert.ToString(k.GetValue("")) + "|" + Convert.ToString(k.GetValue("Path"));
                                            if (c.Refs(d)) res.Add(new Leftover { Kind = LeftKind.RegKey, Path = hn + @"\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + s, Why = "ruta de aplicación del programa", Sure = true });
                                        }
                        }
                        catch { }

                    // 5) servicios cuyo ejecutable está en la carpeta del programa
                    if (lm && c.Loc.Length > 0)
                        try
                        {
                            using (var sv = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                                if (sv != null)
                                    foreach (string s in sv.GetSubKeyNames())
                                        using (var k = sv.OpenSubKey(s))
                                        {
                                            if (k == null) continue;
                                            string img = Convert.ToString(k.GetValue("ImagePath"));
                                            if (c.Refs(img)) res.Add(new Leftover { Kind = LeftKind.Service, Path = s, Why = "servicio: " + Convert.ToString(k.GetValue("DisplayName")), Sure = true });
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

        // ---------------------------------------------------- registro por ruta completa («HKLM\...», «HKCU\...», «HKU\S-1-5-21-…\...»)
        // Devuelve la raíz abierta (vista de 64 bits) y en «sub» el resto de la ruta. Para HKU la raíz ya es la del usuario.
        public static RegistryKey OpenRoot(string full, out string sub)
        {
            sub = ""; int i = full.IndexOf('\\'); if (i < 0) return null;
            string h = full.Substring(0, i); sub = full.Substring(i + 1);
            if (h.Equals("HKLM", StringComparison.OrdinalIgnoreCase)) return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (h.Equals("HKCU", StringComparison.OrdinalIgnoreCase)) return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            if (h.Equals("HKU", StringComparison.OrdinalIgnoreCase))
            {
                int j = sub.IndexOf('\\'); string sid = j < 0 ? sub : sub.Substring(0, j); sub = j < 0 ? "" : sub.Substring(j + 1);
                using (var u = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64)) return u.OpenSubKey(sid, true) ?? u.OpenSubKey(sid);
            }
            return null;
        }

        public static RegistryKey OpenKey(string full, bool write)
        {
            string sub; using (var b = OpenRoot(full, out sub)) return b == null ? null : (sub.Length == 0 ? null : b.OpenSubKey(sub, write));
        }

        // Raíces que se revisan: el equipo, el usuario actual y los DEMÁS perfiles con sesión cargada (HKU\S-1-5-21-…)
        static List<string> Roots()
        {
            var r = new List<string> { "HKLM", "HKCU" };
            try
            {
                string me = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                using (var u = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
                    foreach (string s in u.GetSubKeyNames())
                        if (Regex.IsMatch(s, @"^S-1-5-21-[\d\-]+$") && !s.Equals(me, StringComparison.OrdinalIgnoreCase)) r.Add(@"HKU\" + s);
            }
            catch { }
            return r;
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
            var tasks = items.Where(l => l.Kind == LeftKind.Task).ToList();
            if (keys.Count > 0 || tasks.Count > 0)
            {
                try
                {
                    string pd = Environment.GetEnvironmentVariable("ProgramData"); if (string.IsNullOrEmpty(pd)) pd = @"C:\ProgramData";
                    backupDir = Path.Combine(pd, @"GigaTech\RespaldoDesinstalar\" + Safe(progName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    Directory.CreateDirectory(backupDir); int n = 0;
                    foreach (string k in keys) Sys.Run("reg.exe", "export \"" + k + "\" \"" + Path.Combine(backupDir, (++n).ToString("00") + ".reg") + "\" /y", null, 60000, false);
                    // tareas: se guarda su XML (se pueden volver a importar con «schtasks /create /xml»)
                    string tdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
                    foreach (var t in tasks) try { File.Copy(tdir + t.Path, Path.Combine(backupDir, "Tarea_" + Safe(t.Path.Trim('\\')) + ".xml"), true); } catch { }
                    log("Copia de seguridad (registro y tareas, para deshacer): " + backupDir);
                }
                catch (Exception ex) { log("No se pudo hacer la copia de seguridad: " + ex.Message); backupDir = null; }
            }
            // 1b) tareas programadas (antes que los archivos: así no vuelven a lanzar el programa)
            foreach (var l in tasks)
            {
                step("Tarea: " + l.Path);
                int rc = Sys.Run("schtasks.exe", "/delete /tn \"" + l.Path + "\" /f", null, 30000, false);
                log((rc == 0 ? "✔ Tarea programada eliminada: " : "✖ No se pudo eliminar la tarea: ") + l.Path);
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
                if (TryDelete(l.Path)) log("✔ " + l.Path);
                else { if (MoveFileEx(l.Path, null, DelayUntilReboot)) { reboot = true; log("⏳ En uso, se borrará al reiniciar: " + l.Path); } else log("✖ No se pudo borrar: " + l.Path); }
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
                    string sub;
                    using (var b = LeftoverScanner.OpenRoot(l.Path, out sub)) { if (b == null || sub.Length == 0) throw new Exception("ruta de registro no válida"); b.DeleteSubKeyTree(sub, false); }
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

        // Borra un archivo; si está en uso, reintenta un momento (un proceso recién cerrado tarda en soltarlo), como hace Uninstall Tool
        static bool TryDelete(string f)
        {
            for (int i = 0; i < 4; i++)
            {
                try { ClearAttr(f); File.Delete(f); return true; }
                catch (FileNotFoundException) { return true; }
                catch (DirectoryNotFoundException) { return true; }
                catch (UnauthorizedAccessException) { if (i == 0) ClearAttr(f); else return false; }      // sin permiso: reintentar no sirve
                catch (IOException) { }
                Thread.Sleep(150);
            }
            return false;
        }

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
                    if (TryDelete(f)) log("  ✔ " + f);
                    else { left.Add(f); log("  ⏳ en uso: " + f); }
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
}
