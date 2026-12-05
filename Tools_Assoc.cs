using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ PROGRAMAS PREDETERMINADOS (asociación de archivos)
    // Desde Windows 8 el programa predeterminado de cada extensión se guarda en
    // HKCU\...\Explorer\FileExts\<ext>\UserChoice junto con una firma (Hash) que calcula Windows a partir de la
    // extensión, el SID del usuario, el ProgId, la hora (al minuto) en que se escribió la clave y un texto fijo de shell32.
    // Los instaladores no pueden escribirla y por eso «marcar que abra las imágenes» casi nunca funciona.
    // Aquí se calcula igual que Windows (comprobado contra las asociaciones reales del equipo) y se verifica después.
    // Límite: el controlador UCPD de Windows 11 (y Windows 10 desde 2024) bloquea cambiar así .pdf, http y https.
    static class Assoc
    {
        const string FileExts = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";

        public class Category { public string Id, Name, Glyph; public string[] Exts; public string[] Prefer; public bool Protected; }
        public class App { public string Id, Name, KitId; public string[] Paths; public string[] Cats; public string Exe; }

        public static readonly Category[] Categories = {
            new Category { Id = "img", Name = "Imágenes", Glyph = "", Prefer = new[] { "imageglass" },
                Exts = new[] { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".avif" } },
            new Category { Id = "vid", Name = "Video", Glyph = "", Prefer = new[] { "vlc", "potplayer" },
                Exts = new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp", ".ts", ".vob" } },
            new Category { Id = "aud", Name = "Música", Glyph = "", Prefer = new[] { "aimp", "vlc", "potplayer" },
                Exts = new[] { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".wma", ".opus" } },
            new Category { Id = "zip", Name = "Comprimidos", Glyph = "", Prefer = new[] { "7zip", "winrar" },
                Exts = new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz" } },
            new Category { Id = "txt", Name = "Texto", Glyph = "", Prefer = new[] { "npp" },
                Exts = new[] { ".txt", ".log", ".ini", ".cfg", ".xml", ".json", ".md" } },
            new Category { Id = "pdf", Name = "PDF", Glyph = "", Prefer = new[] { "sumatra" }, Protected = true,
                Exts = new[] { ".pdf" } },
        };

        static readonly App[] apps = {
            new App { Id = "imageglass", Name = "ImageGlass", KitId = "DuongDieuPhap.ImageGlass", Cats = new[] { "img" }, Paths = new[] { @"%PF%\ImageGlass\ImageGlass.exe", @"%LAD%\Programs\ImageGlass\ImageGlass.exe" } },
            new App { Id = "vlc", Name = "VLC media player", KitId = "VideoLAN.VLC", Cats = new[] { "vid", "aud" }, Paths = new[] { @"%PF%\VideoLAN\VLC\vlc.exe", @"%PF86%\VideoLAN\VLC\vlc.exe" } },
            new App { Id = "potplayer", Name = "PotPlayer", KitId = "Daum.PotPlayer", Cats = new[] { "vid", "aud" }, Paths = new[] { @"%PF%\DAUM\PotPlayer\PotPlayerMini64.exe", @"%PF86%\DAUM\PotPlayer\PotPlayerMini.exe" } },
            new App { Id = "aimp", Name = "AIMP", KitId = "AIMP.AIMP", Cats = new[] { "aud" }, Paths = new[] { @"%PF%\AIMP\AIMP.exe", @"%PF86%\AIMP\AIMP.exe" } },
            new App { Id = "7zip", Name = "7-Zip", KitId = "7zip.7zip", Cats = new[] { "zip" }, Paths = new[] { @"%PF%\7-Zip\7zFM.exe", @"%PF86%\7-Zip\7zFM.exe" } },
            new App { Id = "winrar", Name = "WinRAR", KitId = "RARLab.WinRAR", Cats = new[] { "zip" }, Paths = new[] { @"%PF%\WinRAR\WinRAR.exe", @"%PF86%\WinRAR\WinRAR.exe" } },
            new App { Id = "npp", Name = "Notepad++", KitId = "Notepad++.Notepad++", Cats = new[] { "txt" }, Paths = new[] { @"%PF%\Notepad++\notepad++.exe", @"%PF86%\Notepad++\notepad++.exe" } },
            new App { Id = "sumatra", Name = "Sumatra PDF", KitId = "SumatraPDF.SumatraPDF", Cats = new[] { "pdf" }, Paths = new[] { @"%PF%\SumatraPDF\SumatraPDF.exe", @"%LAD%\SumatraPDF\SumatraPDF.exe", @"%PF86%\SumatraPDF\SumatraPDF.exe" } },
        };

        // Programas compatibles que están instalados en este equipo (se buscan cada vez: el Kit puede acabar de instalarlos)
        public static List<App> Installed()
        {
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var r = new List<App>();
            foreach (var a in apps)
            {
                a.Exe = null;
                foreach (var p in a.Paths)
                {
                    string f = p.Replace("%PF86%", pf86).Replace("%PF%", pf).Replace("%LAD%", lad);
                    if (File.Exists(f)) { a.Exe = f; break; }
                }
                if (a.Exe == null) a.Exe = AppPath(Path.GetFileName(a.Paths[0]));
                if (a.Exe != null) r.Add(a);
            }
            return r;
        }
        static string AppPath(string exe)
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    { string v = k == null ? null : Convert.ToString(k.GetValue("")).Trim('"'); if (!string.IsNullOrEmpty(v) && File.Exists(v)) return v; }
                }
                catch { }
            return null;
        }
        public static string Names(Category c) { return string.Join(", ", apps.Where(a => a.Cats.Contains(c.Id)).Select(a => a.Name).ToArray()); }
        public static Image Logo(App a) { var k = Kit.Apps.FirstOrDefault(x => x.Id == a.KitId); return k == null ? null : Kit.Logo(k); }

        // ¿Está activo el controlador que protege PDF y navegador?
        public static bool UcpdActive()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\UCPD")) return k != null && Convert.ToInt32(k.GetValue("Start", 4)) != 4; }
            catch { return false; }
        }

        // ---------------------------------------------------------------- navegadores
        public class Browser { public string Name, ProgId, KitId; public bool User; }
        public static List<Browser> Browsers()
        {
            var r = new List<Browser>();
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using (var ra = hive.OpenSubKey(@"SOFTWARE\RegisteredApplications"))
                        if (ra != null)
                            foreach (string n in ra.GetValueNames())
                            {
                                if (n.IndexOf("Internet Explorer", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                try
                                {
                                    string cap = Convert.ToString(ra.GetValue(n)).TrimEnd('\\');
                                    using (var u = hive.OpenSubKey(cap + @"\URLAssociations"))
                                    {
                                        string pid = u == null ? null : Convert.ToString(u.GetValue("https"));
                                        if (string.IsNullOrEmpty(pid) || r.Any(b => b.Name == n)) continue;
                                        string kit = n.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0 ? "Google.Chrome" : n.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0 ? "Brave.Brave" : null;
                                        r.Add(new Browser { Name = n, ProgId = pid, KitId = kit, User = hive == Registry.CurrentUser });
                                    }
                                }
                                catch { }
                            }
                }
                catch { }
            return r;
        }
        public static string CurrentBrowserProgId()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")) return k == null ? "" : Convert.ToString(k.GetValue("ProgId")); }
            catch { return ""; }
        }
        public static bool IsWin11()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) return Convert.ToInt32(k.GetValue("CurrentBuildNumber")) >= 22000; }
            catch { return false; }
        }
        // Configuración en la página del navegador (Windows 11); en Windows 10 abre la principal, donde está «Explorador web»
        public static void OpenBrowserSettings(Browser b)
        {
            string url = "ms-settings:defaultapps" + (b == null ? "" : "?" + (b.User ? "registeredAppUser=" : "registeredAppMachine=") + Uri.EscapeDataString(b.Name));
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        // Ventana «¿Cómo quieres abrir este archivo?» de Windows con un archivo de prueba: es el camino que Windows sí deja
        // para los tipos protegidos (la abre OpenWith.exe, no la Caja). Espera a que se cierre.
        public static void ChooseWithWindows(string ext)
        {
            // la ventana solo ofrece los programas de «OpenWithProgids»: se agregan los compatibles instalados (p. ej. Sumatra no se anota solo)
            foreach (var a in Installed().Where(x => x.Cats.Any(cid => Categories.First(c => c.Id == cid).Exts.Contains(ext))))
                try
                {
                    string pid = ProgIdFor(a, ext);
                    if (pid != null) using (var o = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids")) o.SetValue(pid, new byte[0], RegistryValueKind.None);
                }
                catch { }
            Notify();
            string f = Path.Combine(Path.GetTempPath(), "GigaTech - prueba" + ext);
            try { if (ext == ".pdf") File.WriteAllBytes(f, SamplePdf()); else File.WriteAllText(f, "GigaTech"); } catch { }
            try { using (var pr = Process.Start(Path.Combine(Environment.SystemDirectory, "OpenWith.exe"), "\"" + f + "\"")) pr.WaitForExit(); } catch { }
        }
        // PDF mínimo válido, para que el programa elegido lo abra sin error
        static byte[] SamplePdf()
        {
            string text = "BT /F1 18 Tf 40 130 Td (Listo: el PDF ya abre con este programa.) Tj 0 -30 Td /F1 12 Tf (Caja de Herramientas GigaTech - puedes cerrar esta ventana.) Tj ET";
            var objs = new[] {
                "<</Type/Catalog/Pages 2 0 R>>",
                "<</Type/Pages/Kids[3 0 R]/Count 1>>",
                "<</Type/Page/Parent 2 0 R/MediaBox[0 0 560 220]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
                "<</Length " + text.Length + ">>stream\n" + text + "\nendstream",
                "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>" };
            var sb = new StringBuilder("%PDF-1.4\n"); var offs = new List<int>();
            for (int i = 0; i < objs.Length; i++) { offs.Add(sb.Length); sb.Append(i + 1).Append(" 0 obj\n").Append(objs[i]).Append("\nendobj\n"); }
            int x = sb.Length;
            sb.Append("xref\n0 ").Append(objs.Length + 1).Append("\n0000000000 65535 f \n");
            foreach (int o in offs) sb.Append(o.ToString("D10")).Append(" 00000 n \n");
            sb.Append("trailer\n<</Size ").Append(objs.Length + 1).Append("/Root 1 0 R>>\nstartxref\n").Append(x).Append("\n%%EOF\n");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        // ---------------------------------------------------------------- qué abre hoy cada extensión
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outStr, ref int outLen);
        static string Query(string ext, int what)
        {
            try { int n = 1024; var sb = new StringBuilder(n); return AssocQueryString(0, what, ext, null, sb, ref n) == 0 ? sb.ToString() : ""; }
            catch { return ""; }
        }
        public static string CurrentExe(string ext) { return Query(ext, 2); }          // ASSOCSTR_EXECUTABLE
        public static string CurrentName(string ext) { return Query(ext, 4); }         // ASSOCSTR_FRIENDLYAPPNAME
        public static bool OpensWith(string ext, App a) { return string.Equals(Path.GetFileName(CurrentExe(ext)), Path.GetFileName(a.Exe), StringComparison.OrdinalIgnoreCase); }

        // ---------------------------------------------------------------- ProgId del programa para una extensión
        // Primero uno que el propio programa haya registrado (conserva sus iconos por tipo de archivo); si no hay, uno propio.
        public static string ProgIdFor(App a, string ext)
        {
            var cands = new List<string>();
            try { using (var k = Registry.ClassesRoot.OpenSubKey(ext + @"\OpenWithProgids")) if (k != null) cands.AddRange(k.GetValueNames()); } catch { }
            try { using (var k = Registry.ClassesRoot.OpenSubKey(ext)) if (k != null) cands.Add(Convert.ToString(k.GetValue(""))); } catch { }
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using (var ra = hive.OpenSubKey(@"SOFTWARE\RegisteredApplications"))
                        if (ra != null)
                            foreach (string n in ra.GetValueNames())
                                try       // uno mal registrado (p. ej. AIMP deja una \ al final) no debe cortar la búsqueda
                                {
                                    string cap = Convert.ToString(ra.GetValue(n)).TrimEnd('\\');
                                    using (var fa = hive.OpenSubKey(cap + @"\FileAssociations")) if (fa != null && fa.GetValue(ext) != null) cands.Add(Convert.ToString(fa.GetValue(ext)));
                                }
                                catch { }
                }
                catch { }
            string exe = Path.GetFileName(a.Exe);
            // algunos declaran «Programa» y registran «Programa.ext» (Sumatra): se prueban las dos formas
            foreach (string p in cands.Where(x => !string.IsNullOrEmpty(x)).SelectMany(x => new[] { x, x + ext }).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Command(p).IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0) return p;
            // app MSIX: su ruta cambia con cada actualización. Si no registró sus tipos (ImageGlass 10 lo hace al abrirse la primera vez),
            // se usa su alias de ejecución, que no cambia; sin alias no hay forma estable de abrirla
            if (a.Exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps", exe);
                return File.Exists(alias) ? OwnProgId(a, ext, alias) : null;
            }
            return OwnProgId(a, ext, a.Exe);
        }
        static string Command(string progId)
        {
            try
            {
                using (var sh = Registry.ClassesRoot.OpenSubKey(progId + @"\shell"))
                {
                    if (sh == null) return "";
                    string verb = Convert.ToString(sh.GetValue("")); if (string.IsNullOrEmpty(verb) || sh.OpenSubKey(verb) == null) verb = "open";
                    using (var c = sh.OpenSubKey(verb + @"\command")) return c == null ? "" : Convert.ToString(c.GetValue(""));
                }
            }
            catch { return ""; }
        }
        static string OwnProgId(App a, string ext, string run)
        {
            string id = "GigaTech." + a.Id + ext;
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + id))
            {
                k.SetValue("", ext.TrimStart('.').ToUpper() + " (" + a.Name + ")");
                using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", "\"" + a.Exe + "\",0");
                using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + run + "\" \"%1\"");
            }
            using (var o = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids")) o.SetValue(id, new byte[0], RegistryValueKind.None);
            return id;
        }

        // ---------------------------------------------------------------- escribir la elección con su firma
        public static bool Set(string ext, string progId)
        {
            string path = FileExts + ext;
            try { Registry.CurrentUser.DeleteSubKey(path + @"\UserChoiceLatest", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKey(path + @"\UserChoice", false); } catch { return false; }       // si Windows lo protege, falla aquí
            for (int intento = 0; intento < 2; intento++)
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(path + @"\UserChoice"))
                    {
                        k.SetValue("ProgId", progId);
                        k.SetValue("Hash", HashFor(ext, progId, LastWrite(k)));
                        k.Flush();
                        if ((string)k.GetValue("Hash") == HashFor(ext, progId, LastWrite(k))) return true;     // cambió el minuto justo al escribir: se repite
                    }
                }
                catch { return false; }
            }
            return false;
        }
        public static void Notify() { try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }     // SHCNE_ASSOCCHANGED
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, int flags, IntPtr i1, IntPtr i2);

        static string HashFor(string ext, string progId, DateTime written)
        {
            var t = new DateTime(written.Year, written.Month, written.Day, written.Hour, written.Minute, 0, DateTimeKind.Local);
            long ft = t.ToFileTime();
            string hex = ((uint)(ft >> 32)).ToString("x8") + ((uint)ft).ToString("x8");
            string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            return Hash((ext + sid + progId + hex + Experience()).ToLower());
        }

        static string ux;
        static string Experience()
        {
            if (ux != null) return ux;
            ux = "User Choice set via Windows User Experience {D18B6DD5-6124-4341-9318-804003BAFA0B}";
            try
            {
                string text = Encoding.Unicode.GetString(File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "shell32.dll")));
                int i = text.IndexOf("User Choice set via Windows User Experience", StringComparison.Ordinal);
                if (i >= 0) { int j = text.IndexOf('}', i); if (j > i && j - i < 120) ux = text.Substring(i, j - i + 1); }
            }
            catch { }
            return ux;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle h, IntPtr c, IntPtr cc, IntPtr r, IntPtr a, IntPtr b, IntPtr d, IntPtr e, IntPtr f, IntPtr g, IntPtr s, out long ft);
        static DateTime LastWrite(RegistryKey k)
        {
            long ft; RegQueryInfoKey(k.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out ft);
            return DateTime.FromFileTime(ft);
        }

        static uint U(byte[] b, int i) { return i + 4 <= b.Length ? BitConverter.ToUInt32(b, i) : 0; }
        static string Hash(string baseInfo)
        {
            byte[] b = Encoding.Unicode.GetBytes(baseInfo + "\0");
            byte[] md5; using (var m = System.Security.Cryptography.MD5.Create()) md5 = m.ComputeHash(b);
            int lengthBase = baseInfo.Length * 2 + 2;
            int length = ((lengthBase & 4) <= 1 ? 1 : 0) + (lengthBase >> 2) - 1;
            if (length <= 1) return "";
            unchecked
            {
                int count0 = ((length - 2) >> 1) + 1;
                uint md51 = (U(md5, 0) | 1) + 0x69FB0000u, md52 = (U(md5, 4) | 1) + 0x13DB0000u;
                uint cache = 0, out1 = 0, out2 = 0; int p = 0, count = count0;
                while (count-- > 0)
                {
                    uint r0 = U(b, p) + out1, r1 = U(b, p + 4); p += 8;
                    uint r2a = r0 * md51 - 0x10FA9605u * (r0 >> 16);
                    uint r2b = 0x79F8A395u * r2a + 0x689B6B9Fu * (r2a >> 16);
                    uint r3 = 0xEA970001u * r2b - 0x3C101569u * (r2b >> 16);
                    uint r4 = r3 + r1, r5 = cache + r3;
                    uint r6a = r4 * md52 - 0x3CE8EC25u * (r4 >> 16);
                    uint r6b = 0x59C3AF2Du * r6a - 0x2232E0F1u * (r6a >> 16);
                    out1 = 0x1EC90001u * r6b + 0x35BD1EC9u * (r6b >> 16);
                    out2 = r5 + out1; cache = out2;
                }
                uint h0 = out1, h1 = out2;
                md51 = U(md5, 0) | 1; md52 = U(md5, 4) | 1; cache = 0; out1 = 0; out2 = 0; p = 0; count = count0;
                while (count-- > 0)
                {
                    uint r0 = U(b, p) + out1; p += 8;
                    uint r1a = r0 * md51;
                    uint r1b = 0xB1110000u * r1a - 0x30674EEFu * (r1a >> 16);
                    uint r2a = 0x5B9F0000u * r1b - 0x78F7A461u * (r1b >> 16);
                    uint r2b = 0x12CEB96Du * (r2a >> 16) - 0x46930000u * r2a;
                    uint r3 = 0x1D830000u * r2b + 0x257E1D83u * (r2b >> 16);
                    uint r4a = md52 * (r3 + U(b, p - 4));
                    uint r4b = 0x16F50000u * r4a - 0x5D8BE90Bu * (r4a >> 16);
                    uint r5a = 0x96FF0000u * r4b - 0x2C7C6901u * (r4b >> 16);
                    uint r5b = 0x2B890000u * r5a + 0x7C932B89u * (r5a >> 16);
                    out1 = 0x9F690000u * r5b - 0x405B6097u * (r5b >> 16);
                    out2 = out1 + cache + r3; cache = out2;
                }
                byte[] o = new byte[8];
                BitConverter.GetBytes(out1 ^ h0).CopyTo(o, 0);
                BitConverter.GetBytes(out2 ^ h1).CopyTo(o, 4);
                return Convert.ToBase64String(o);
            }
        }

        // ---------------------------------------------------------------- aplicar una categoría completa
        // Devuelve cuántas extensiones quedaron abriendo con el programa (verificado con lo que responde Windows)
        public static int Apply(Category c, App a, Action<string> log)
        {
            var skipped = new List<string>();
            foreach (var ext in c.Exts)
            {
                try { string pid = ProgIdFor(a, ext); if (pid == null) skipped.Add(ext); else Set(ext, pid); } catch { }
            }
            Notify();
            var todo = c.Exts.Where(e => !skipped.Contains(e)).ToArray();
            int ok = todo.Count(e => OpensWith(e, a));
            if (log != null)
            {
                string skip = skipped.Count > 0 ? "  (" + a.Name + " no abre " + string.Join(" ", skipped.ToArray()) + ")" : "";
                if (todo.Length > 0 && ok == todo.Length) log("   ✔ " + c.Name + ": todo abre con " + a.Name + " (" + string.Join(" ", todo) + ")" + skip);
                else if (ok > 0) log("   ⚠ " + c.Name + ": " + ok + " de " + todo.Length + " con " + a.Name + ". No se pudo: " + string.Join(" ", todo.Where(e => !OpensWith(e, a)).ToArray()) + skip);
                else log("   ✖ " + c.Name + ": Windows no dejó cambiarlo" + (c.Protected ? " (está protegido: elígelo en Configuración)" : "") + skip);
            }
            return todo.Length > 0 && ok == todo.Length ? c.Exts.Length : ok;
        }

        // El primero instalado según la preferencia de la categoría (los recién instalados por el Kit van primero si se indican)
        public static App DefaultFor(Category c, List<App> inst, IEnumerable<string> prefer)
        {
            var mine = inst.Where(a => a.Cats.Contains(c.Id)).ToList();
            if (prefer != null) foreach (var id in prefer) { var a = mine.FirstOrDefault(x => x.KitId == id); if (a != null) return a; }
            foreach (var id in c.Prefer) { var a = mine.FirstOrDefault(x => x.Id == id); if (a != null) return a; }
            return mine.FirstOrDefault();
        }

        // Para el Kit: aplica lo recomendado con los programas instalados. kitIds = lo que se acaba de instalar.
        public static void ApplyDefaults(IEnumerable<string> kitIds, Action<string> log)
        {
            var inst = Installed(); bool ucpd = UcpdActive();
            foreach (var c in Categories)
            {
                if (c.Protected && ucpd) continue;
                var a = DefaultFor(c, inst, kitIds); if (a == null) continue;
                if (c.Exts.All(e => OpensWith(e, a))) { if (log != null) log("   · " + c.Name + ": ya abre con " + a.Name); continue; }
                Apply(c, a, log);
            }
        }
    }

    class AssocForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo; volatile bool busy;
        List<Assoc.App> inst = new List<Assoc.App>(); bool recheck;

        public AssocForm() : base("Programas predeterminados", "Que las fotos, videos, música, comprimidos y textos abran con el programa correcto. Se aplica al usuario actual", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "revisando con qué se abre cada tipo de archivo", "", Brand.Green);
            list = new CardList(Sc) { MaxColumns = 3, MinCardWidth = 300, Sections = true };    // categorías de dos en dos
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(150), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Aplicar lo marcado", true, 180); var bSet = Btn("Abrir Configuración de Windows", false, 240);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bSet, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bSet }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bGo.Click += delegate { Go(); };
            bSet.Click += delegate { OpenSettings(); };
            Shown += delegate { Fill(); };
            Activated += delegate { if (recheck && !busy) { recheck = false; Fill(); } };      // al volver de Configuración se revisa otra vez
        }

        void ChoosePdf()
        {
            if (busy) return; busy = true; st.Text = "Elige el programa en la ventana de Windows y marca «Usar siempre esta aplicación»…";
            var th = Brand.Work(this, delegate () { Assoc.ChooseWithWindows(".pdf"); UI(delegate { busy = false; Fill(); }); });
            th.IsBackground = true; th.Start();
        }

        static void OpenSettings() { try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { } }
        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void Fill()
        {
            var th = Brand.Work(this, delegate ()
            {
                inst = Assoc.Installed(); bool ucpd = Assoc.UcpdActive(), win11 = Assoc.IsWin11();
                var browsers = Assoc.Browsers(); string curBrowser = Assoc.CurrentBrowserProgId();
                // con qué abre hoy cada categoría y cuántas extensiones ya están con cada programa
                var now = Assoc.Categories.ToDictionary(c => c.Id, c => Assoc.CurrentName(c.Exts[0]));
                var have = new Dictionary<string, int>();
                foreach (var c in Assoc.Categories) foreach (var a in inst.Where(x => x.Cats.Contains(c.Id))) have[c.Id + "|" + a.Id] = c.Exts.Count(e => Assoc.OpensWith(e, a));
                UI(delegate
                {
                    list.SuspendLayout(); list.Clear();
                    int pend = 0;
                    foreach (var c in Assoc.Categories)
                    {
                        var opts = inst.Where(a => a.Cats.Contains(c.Id)).ToList();
                        list.Header(c.Name + "   ·   ahora abre con: " + (string.IsNullOrEmpty(now[c.Id]) ? "nada" : now[c.Id]));
                        if (c.Protected && ucpd)
                        {
                            var pc = list.AddAction("Elegir el lector de PDF", "Abre la ventana «¿Cómo quieres abrir?» de Windows con un PDF de prueba: elige el programa y marca «Usar siempre»", c.Glyph, ChoosePdf);
                            var sp = opts.FirstOrDefault(); if (sp != null) pc.Pic = Assoc.Logo(sp);
                            pc.SetRight(opts.Any(a => have[c.Id + "|" + a.Id] == c.Exts.Length) ? "✔ " + now[c.Id] : "ahora: " + (string.IsNullOrEmpty(now[c.Id]) ? "nada" : now[c.Id]), opts.Any(a => have[c.Id + "|" + a.Id] == c.Exts.Length) ? 1 : 2);
                            continue;
                        }
                        if (opts.Count == 0) { list.Note("Ningún programa compatible instalado (" + Assoc.Names(c) + "). Se instala con el Kit post-formateo."); continue; }
                        var def = Assoc.DefaultFor(c, inst, null);
                        foreach (var a in opts)
                        {
                            int n = have[c.Id + "|" + a.Id]; bool all = n == c.Exts.Length;
                            var card = list.Add(a.Name, string.Join(" ", c.Exts), c.Glyph, new object[] { c, a }, a == def && !all && !opts.Any(o => have[c.Id + "|" + o.Id] == c.Exts.Length));
                            card.Pic = Assoc.Logo(a);
                            if (all) card.SetRight("✔ ya es el predeterminado", 1); else if (n > 0) card.SetRight(n + " de " + c.Exts.Length, 2);
                            if (a == def) card.SetBadge("Recomendado", 1);
                            card.CheckedChanged += delegate
                            {
                                if (card.Checked) foreach (var o in list.Cards) if (o != card && o.Checked && o.Data is object[] && ((object[])o.Data)[0] == c) o.Checked = false;   // uno por categoría
                                Count();
                            };
                            if (card.Checked) pend++;
                        }
                    }
                    // navegador: cuál está ahora y una tarjeta por cada uno instalado
                    var cur = browsers.FirstOrDefault(b => string.Equals(b.ProgId, curBrowser, StringComparison.OrdinalIgnoreCase));
                    list.Header("Navegador   ·   ahora: " + (cur != null ? cur.Name : string.IsNullOrEmpty(curBrowser) ? "el de Windows (Edge)" : curBrowser));
                    foreach (var b in browsers)
                    {
                        var bb = b; bool isCur = bb == cur;
                        var card = list.AddAction(bb.Name, isCur ? "Es el navegador predeterminado"
                                                               : win11 ? "Abre Configuración en su página: pulsa «Establecer como predeterminado»"
                                                                       : "Abre Configuración: en «Explorador web» elige " + bb.Name, "\uE774",
                                                  delegate { recheck = true; Assoc.OpenBrowserSettings(bb); });
                        if (bb.KitId != null) { var ka = Kit.Apps.FirstOrDefault(x => x.Id == bb.KitId); if (ka != null) card.Pic = Kit.Logo(ka); }
                        if (isCur) card.SetRight("✔ predeterminado", 1);
                    }
                    list.ResumeLayout(); list.Fit();
                    st.Text = ucpd ? "Este Windows protege PDF y navegador: el PDF se elige con la ventana de Windows y el navegador en Configuración." : "Marca un programa por tipo de archivo y pulsa «Aplicar».";
                    Count();
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Count()
        {
            int n = list.Checked.Count();
            strip.Set(n.ToString(), n == 1 ? "tipo de archivo para cambiar" : "tipos de archivo para cambiar", "un programa por tipo  ·  se verifica después con lo que responde Windows  ·  usuario: " + Environment.UserName, n > 0 ? Brand.Green : Brand.Muted);
        }

        void Go()
        {
            if (busy) return;
            var sel = list.Checked.Select(c => (object[])c.Data).ToList();
            if (sel.Count == 0) { st.Text = "Marca al menos un programa."; return; }
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true;
            var th = Brand.Work(this, delegate ()
            {
                int ok = 0;
                foreach (var d in sel)
                {
                    var c = (Assoc.Category)d[0]; var a = (Assoc.App)d[1];
                    Brand.Status(this, "Asociando " + c.Name + " con " + a.Name);
                    L("▶ " + c.Name + " → " + a.Name);
                    if (Assoc.Apply(c, a, L) == c.Exts.Length) ok++;
                }
                L(""); L("Terminado: " + ok + " de " + sel.Count + " tipos de archivo cambiados por completo.");
                Brand.Done(this, ok == sel.Count ? "Programas predeterminados aplicados" : "Programas predeterminados aplicados, con avisos",
                    ok + " de " + sel.Count + " tipos de archivo quedaron con el programa elegido." + (ok < sel.Count ? "\nRevisa en el registro las extensiones que no se pudieron cambiar." : "") + "\nSi el Explorador sigue mostrando el icono anterior, se corrige al reiniciar sesión.", ok == sel.Count);
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado. Si el Explorador sigue mostrando el icono anterior, se corrige solo al reiniciar sesión."; Fill(); });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
