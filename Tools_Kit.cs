using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ KIT POST-FORMATEO: programas y caché de instaladores
    class KitApp
    {
        public string Name, Id, Hint, Info; public bool Def;
        public string Url, UrlVersion, UrlType;   // descarga directa (no está en winget): se guarda en la caché igual que los demás. Url «github:dueño/repo|final» = última versión publicada
        public string Feature;              // característica de Windows (DISM): no usa caché
        public string LogoId;               // logo de otro paquete del Kit
        public Func<bool> Check;            // detección propia cuando no sale en «Programas y características»
        public string[] Desk;               // acceso del menú Inicio que se copia al escritorio (los instaladores silenciosos no lo crean)
        public Func<Action<string>, bool> Own;  // programa nuestro incluido en la Caja: se instala con esto (no usa caché ni winget)
        public string StorePkg;             // app de la Microsoft Store (Id = id de la Store): inicio del nombre del paquete. Sin caché: se instala con internet y se actualiza sola desde la Store
        public bool Winget { get { return Url == null && Feature == null && Own == null && StorePkg == null; } }
        public KitApp(string n, string i, bool d, string hint, string info) { Name = n; Id = i; Def = d; Hint = hint; Info = info; }
    }

    // Instalador guardado en KitCache\<Id>\ junto con el manifiesto .yaml que deja «winget download»
    class CachedInstaller
    {
        public string File, Type, Silent, Custom, Version; public long Size;
        public string NestedType, NestedFile;      // instalador dentro de un .zip
    }

    // .NET Framework 4.8 (Release 528040 o más; 4.8.1 también cuenta). El lanzador de Windows 7 busca su instalador en KitCache\<Id>
    static class NetFx48
    {
        public const string Id = "Microsoft.DotNet.Framework.4.8";
        public static bool Installed()
        {
            try { using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full")) return k != null && Convert.ToInt32(k.GetValue("Release", 0)) >= 528040; }
            catch { return false; }
        }
    }

    static class Kit
    {
        public static readonly KitApp[] Apps = {
            new KitApp("Google Chrome", "Google.Chrome", true, "Google Chrome", "Navegador") { Desk = new[] { "Google Chrome" } },
            new KitApp("Brave", "Brave.Brave", true, "Brave", "Navegador privado") { Desk = new[] { "Brave" } },
            new KitApp("7-Zip", "7zip.7zip", true, "7-Zip", "Abre y crea archivos comprimidos (zip, rar, 7z)") { Desk = new[] { "7-Zip File Manager", "7-Zip" } },
            new KitApp("WinRAR", "RARLab.WinRAR", true, "WinRAR", "Comprimidos (rar, zip)") { Desk = new[] { "WinRAR" } },
            new KitApp("VLC media player", "VideoLAN.VLC", true, "VLC media player", "Reproduce casi cualquier video o audio") { Desk = new[] { "VLC media player" } },
            new KitApp("PotPlayer", "Daum.PotPlayer", false, "PotPlayer", "Reproductor de video potente") { Desk = new[] { "PotPlayer" } },
            new KitApp("AIMP", "AIMP.AIMP", false, "AIMP", "Reproductor de música") { Desk = new[] { "AIMP" } },
            new KitApp("Sumatra PDF", "SumatraPDF.SumatraPDF", true, "SumatraPDF", "Lector de PDF ligero") { Desk = new[] { "SumatraPDF" } },
            new KitApp("ImageGlass", "DuongDieuPhap.ImageGlass", false, "ImageGlass", "Visor de imágenes moderno") { Desk = new[] { "ImageGlass" } },
            new KitApp("Notepad++", "Notepad++.Notepad++", false, "Notepad++", "Editor de texto y código") { Desk = new[] { "Notepad++" } },
            new KitApp("Zoom", "Zoom.Zoom", true, "Zoom", "Videollamadas") { Desk = new[] { "Zoom Workplace", "Zoom", "Start Zoom" } },
            new KitApp("WhatsApp", "9NKSQGP7F2NH", true, null, "Mensajería. Desde la Microsoft Store: se actualiza sola. Necesita internet")
            { StorePkg = "5319275A.WhatsAppDesktop_", Check = delegate { return StoreInstalled("5319275A.WhatsAppDesktop_"); } },
            new KitApp("Spotify", "9NCBCSZSJRSB", true, null, "Música y podcasts. Desde la Microsoft Store: se actualiza sola. Necesita internet")
            { StorePkg = "SpotifyAB.SpotifyMusic_", Check = delegate { return StoreInstalled("SpotifyAB.SpotifyMusic_"); } },
            new KitApp("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", true, "CrystalDiskInfo", "Estado de los discos") { Desk = new[] { "CrystalDiskInfo" } },
            new KitApp("Java (Runtime)", "Oracle.JavaRuntimeEnvironment", true, "Java", "Necesario para algunos programas antiguos"),
            new KitApp("K-Lite Codec Pack Full", "CodecGuide.K-LiteCodecPack.Full", false, "K-Lite Codec Pack", "Codecs para video y audio"),
            new KitApp(".NET Desktop Runtime 6", "Microsoft.DotNet.DesktopRuntime.6", true, "Desktop Runtime - 6.", "Lo piden programas hechos entre 2021 y 2023") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", true, "Desktop Runtime - 8.", "Necesario para programas modernos de Windows"),
            new KitApp(".NET Desktop Runtime 9", "Microsoft.DotNet.DesktopRuntime.9", true, "Desktop Runtime - 9.", "Lo piden programas recientes") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp(".NET Desktop Runtime 10", "Microsoft.DotNet.DesktopRuntime.10", true, "Desktop Runtime - 10.", "La versión más nueva, para programas recién salidos") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp("Microsoft Edge WebView2", "Microsoft.EdgeWebView2Runtime", true, "WebView2", "Componente que piden muchas apps modernas"),
            new KitApp("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", true, "Visual C++ 2015-2022 Redistributable (x64)", "Librería que piden muchos programas y juegos"),
            new KitApp("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", true, "Visual C++ 2015-2022 Redistributable (x86)", "Librería que piden muchos programas de 32 bits"),
            new KitApp("Visual C++ 2005 (x64)", "Microsoft.VCRedist.2005.x64", true, @"re:Visual C\+\+ 2005 Redistributable \(x64\)", "Librería para programas y juegos antiguos") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2005 (x86)", "Microsoft.VCRedist.2005.x86", true, @"re:Visual C\+\+ 2005 Redistributable$", "Librería para programas y juegos antiguos de 32 bits") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2008 (x64)", "Microsoft.VCRedist.2008.x64", true, @"re:Visual C\+\+ 2008 Redistributable - x64", "Librería para programas y juegos antiguos") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2008 (x86)", "Microsoft.VCRedist.2008.x86", true, @"re:Visual C\+\+ 2008 Redistributable - x86", "Librería para programas y juegos antiguos de 32 bits") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2010 (x64)", "Microsoft.VCRedist.2010.x64", true, @"re:Visual C\+\+ 2010\s+x64 Redistributable", "Librería para programas y juegos antiguos") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2010 (x86)", "Microsoft.VCRedist.2010.x86", true, @"re:Visual C\+\+ 2010\s+x86 Redistributable", "Librería para programas y juegos antiguos de 32 bits") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2012 (x64)", "Microsoft.VCRedist.2012.x64", true, @"re:Visual C\+\+ 2012 Redistributable \(x64\)", "Librería para programas y juegos antiguos") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2012 (x86)", "Microsoft.VCRedist.2012.x86", true, @"re:Visual C\+\+ 2012 Redistributable \(x86\)", "Librería para programas y juegos antiguos de 32 bits") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2013 (x64)", "Microsoft.VCRedist.2013.x64", true, @"re:Visual C\+\+ 2013 Redistributable \(x64\)", "Librería para programas y juegos antiguos") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("Visual C++ 2013 (x86)", "Microsoft.VCRedist.2013.x86", true, @"re:Visual C\+\+ 2013 Redistributable \(x86\)", "Librería para programas y juegos antiguos de 32 bits") { LogoId = "Microsoft.VCRedist.2015+.x64" },
            new KitApp("DirectX (junio 2010)", "Microsoft.DirectX.Jun2010", true, null, "d3dx9/10/11, XInput, XAudio: lo piden juegos y programas antiguos")
            {
                Url = "https://download.microsoft.com/download/8/4/A/84A35BF1-DAFE-4AE8-82AF-AD2AE20B6B14/directx_Jun2010_redist.exe", UrlVersion = "9.29.1974", UrlType = "dxredist",
                Check = delegate { return File.Exists(Path.Combine(Environment.SystemDirectory, "d3dx9_43.dll")) && File.Exists(Path.Combine(Environment.SystemDirectory, "d3dx11_43.dll")); }
            },
            new KitApp("OpenAL", "CreativeTechnology.OpenAL", false, "OpenAL", "Audio 3D para juegos antiguos (error «falta OpenAL32.dll»)"),
            new KitApp("XNA Framework 4.0", "Microsoft.XNARedist", false, "XNA Framework Redistributable 4.0", "Lo piden juegos indie antiguos"),
            new KitApp("NVIDIA PhysX (antiguo)", "Nvidia.PhysXLegacy", false, "PhysX (Legacy)", "Física de juegos de 2008 a 2015, aunque la tarjeta no sea NVIDIA"),
            new KitApp("RustDesk", "RustDesk.RustDesk", false, "RustDesk", "Escritorio remoto gratis (alternativa a AnyDesk)") { Url = "github:rustdesk/rustdesk|x86_64.msi", UrlType = "msi", Desk = new[] { "RustDesk" } },
            new KitApp(".NET Framework 3.5", "Windows.NetFx3", true, null, "Incluye 2.0 y 3.0. Lo piden programas antiguos (contables, facturación). Necesita internet")
            {
                Feature = "NetFx3", LogoId = "Microsoft.DotNet.DesktopRuntime.8",
                Check = delegate
                {
                    try { using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5")) return k != null && Convert.ToInt32(k.GetValue("Install", 0)) == 1; }
                    catch { return false; }
                }
            },
            // .NET Framework 4.8: el último que funciona en Windows 7 SP1. En la caché lo usa «Abrir Caja (Windows 7).exe» para que la Caja pueda arrancar allí
            new KitApp(".NET Framework 4.8", NetFx48.Id, true, null, "Lo necesita la Caja (y muchos programas) en Windows 7. En Windows 10/11 ya viene")
            {
                Url = "https://download.microsoft.com/download/f/3/a/f3a6af84-da23-40a5-8d1c-49cc10c8e76f/NDP48-x86-x64-AllOS-ENU.exe", UrlVersion = "4.8", UrlType = "netfx",
                LogoId = "Microsoft.DotNet.DesktopRuntime.8", Check = NetFx48.Installed
            },
            // nuestros (al final: si en el mismo lote va .NET 8, ya está instalado cuando llega aquí)
            new KitApp("Calculadora científica · GigaTech", "GigaTech.Calculadora", false, null, "Nuestra calculadora: gráficas, ecuaciones, matrices y estadística. Va incluida en la Caja")
            { Own = OwnApps.InstallCalc, Check = OwnApps.CalcInstalled } };

        // Detecta si ya está instalado (progs = nombres de «Programas y características»)
        public static bool IsInstalled(KitApp a, List<string> progs)
        {
            if (a.Check != null) { try { return a.Check(); } catch { return false; } }
            if (a.Hint.StartsWith("re:")) { var rx = new System.Text.RegularExpressions.Regex(a.Hint.Substring(3), System.Text.RegularExpressions.RegexOptions.IgnoreCase); return progs.Any(p => rx.IsMatch(p.Trim())); }
            return progs.Any(p => p.IndexOf(a.Hint, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // App de la Store instalada para este usuario: sus paquetes salen en el repositorio AppModel de HKCU (sin lanzar PowerShell)
        public static bool StoreInstalled(string pkg)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    return k != null && k.GetSubKeyNames().Any(n => n.StartsWith(pkg, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        // Instala una app de la Microsoft Store con winget (fuente msstore). No pide cuenta Microsoft para las gratuitas
        public static int InstallStore(KitApp a, Action<string> log)
        {
            return Sys.Run("winget.exe", "install --id " + a.Id + " -e -s msstore --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", log, 1800000, false);
        }

        // Activa una característica de Windows con DISM (la baja de Windows Update)
        public static int EnableFeature(KitApp a, Action<string> log)
        {
            return Sys.Run("dism.exe", "/Online /Enable-Feature /FeatureName:" + a.Feature + " /All /NoRestart /Quiet", log, 1800000, false);
        }

        // Junto a la Caja: portable (USB, Release…) o instalada (Program Files\GigaTech)
        public static string CacheDir { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "KitCache"); } }
        static string AppDir(KitApp a) { return Path.Combine(CacheDir, a.Id); }

        // Logo real del programa, incrustado en el .exe como kit_<Id>.png (sacado del manifiesto de winget)
        static readonly Dictionary<string, Image> logos = new Dictionary<string, Image>();
        public static Image Logo(KitApp a)
        {
            Image img;
            string id = a.LogoId ?? a.Id;
            if (logos.TryGetValue(id, out img)) return img;
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("kit_" + id + ".png"))
                    if (s != null) using (var b = new Bitmap(s)) img = new Bitmap(b);
            }
            catch { }
            logos[id] = img; return img;
        }

        public static bool HasWinget()
        {
            string o = Sys.Out("cmd.exe", "/c where winget", 15000); return o.ToLower().Contains("winget.exe");
        }

        public static CachedInstaller Find(KitApp a)
        {
            if (a.Feature != null || a.Own != null || a.StorePkg != null) return null;
            string d = AppDir(a);
            if (!Directory.Exists(d)) return null;
            var file = Directory.GetFiles(d).FirstOrDefault(f => !f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
            if (file == null) return null;
            var c = new CachedInstaller { File = file, Size = new FileInfo(file).Length };
            var yaml = Directory.GetFiles(d, "*.yaml").FirstOrDefault();
            if (yaml != null)
            {
                int skip = -1;      // sangría de «AppsAndFeaturesEntries:»: lo que cuelga de ahí describe lo instalado, no el instalador
                foreach (string raw in File.ReadAllLines(yaml))
                {
                    if (raw.Trim().Length == 0) continue;
                    int ind = raw.Length - raw.TrimStart().Length; bool dash = raw.TrimStart().StartsWith("-");
                    if (skip >= 0) { if (ind > skip || (ind == skip && dash)) continue; skip = -1; }
                    if (raw.TrimStart().TrimStart('-').Trim().StartsWith("AppsAndFeaturesEntries:")) { skip = ind; continue; }
                    string l = raw.Trim().TrimStart('-').Trim();
                    // la última aparición gana: los valores del instalador concreto pisan a los generales
                    if (l.StartsWith("InstallerType:")) c.Type = Val(l);
                    else if (l.StartsWith("Silent:")) c.Silent = Val(l);
                    else if (l.StartsWith("Custom:")) c.Custom = Val(l);
                    else if (l.StartsWith("PackageVersion:")) c.Version = Val(l);
                    else if (l.StartsWith("NestedInstallerType:")) c.NestedType = Val(l);
                    else if (l.StartsWith("RelativeFilePath:") && c.NestedFile == null) c.NestedFile = Val(l);
                }
            }
            if (c.Type == null) c.Type = Path.GetExtension(file).TrimStart('.').ToLower();
            return c;
        }
        static string Val(string l)
        {
            string v = l.Substring(l.IndexOf(':') + 1).Trim();
            if (v.Length >= 2 && (v[0] == '\'' || v[0] == '"') && v[v.Length - 1] == v[0]) v = v.Substring(1, v.Length - 2);
            return v;
        }

        // Descarga la última versión a una carpeta temporal y solo reemplaza la caché si salió bien
        public static bool Download(KitApp a, Action<string> log)
        {
            if (a.Feature != null || a.Own != null || a.StorePkg != null) return false;
            Directory.CreateDirectory(CacheDir);
            string tmp = AppDir(a) + ".nuevo";
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            if (a.Url != null) return DownloadUrl(a, tmp, log);
            string args = "download --id " + a.Id + " -e -s winget -d \"" + tmp + "\" --skip-dependencies --accept-package-agreements --accept-source-agreements --disable-interactivity";
            // winget escribe en UTF-8 y Sys.Run lee en OEM: se recodifica para que salgan bien las tildes
            var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            Action<string> f = delegate (string s) { string t = System.Text.Encoding.UTF8.GetString(oem.GetBytes(s)).Trim(); if (log != null && t.Length > 3 && !t.StartsWith("-") && t.IndexOf('█') < 0 && t.IndexOf('▒') < 0) log("   " + t); };
            int rc = Sys.Run("winget.exe", args + " --scope machine", f, 1800000, false);
            if (rc != 0) rc = Sys.Run("winget.exe", args, f, 1800000, false);        // hay paquetes que solo se publican para el usuario
            bool got = rc == 0 && Directory.Exists(tmp) && Directory.GetFiles(tmp).Any(x => !x.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
            if (!got) { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } return false; }
            try { if (Directory.Exists(AppDir(a))) Directory.Delete(AppDir(a), true); Directory.Move(tmp, AppDir(a)); return true; }
            catch (Exception ex) { if (log != null) log("   No se pudo reemplazar la caché: " + ex.Message); return false; }
        }

        // Descarga directa: el instalador + un kit.yaml con la versión y el tipo, para que Find() lo lea como los de winget
        static bool DownloadUrl(KitApp a, string tmp, Action<string> log)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;     // TLS 1.2
                string url = a.Url, ver = a.UrlVersion;
                if (url.StartsWith("github:")) { if (!GitHubLatest(url.Substring(7), out url, out ver)) { if (log != null) log("   no se encontró la última versión en GitHub"); return false; } }
                var have = Find(a);
                if (have != null && have.Version == ver) { if (log != null) log("   ya está en la caché (es la última versión)"); return true; }
                Directory.CreateDirectory(tmp);
                string file = Path.Combine(tmp, Path.GetFileName(new Uri(url).LocalPath));
                if (log != null) log("   descargando de " + new Uri(url).Host + "…");
                using (var wc = new System.Net.WebClient()) wc.DownloadFile(url, file);
                File.WriteAllLines(Path.Combine(tmp, "kit.yaml"), new[] { "PackageVersion: " + ver, "InstallerType: " + a.UrlType });
                if (Directory.Exists(AppDir(a))) Directory.Delete(AppDir(a), true);
                Directory.Move(tmp, AppDir(a)); return true;
            }
            catch (Exception ex)
            {
                if (log != null) log("   " + ex.Message);
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                return false;
            }
        }

        // Última versión publicada en GitHub: «dueño/repo|final del nombre del archivo»
        static bool GitHubLatest(string spec, out string url, out string ver)
        {
            url = ver = null;
            string repo = spec.Split('|')[0], end = spec.Split('|')[1];
            string json;
            using (var wc = new System.Net.WebClient())
            {
                wc.Headers["User-Agent"] = "CajaGigaTech"; wc.Encoding = System.Text.Encoding.UTF8;
                json = wc.DownloadString("https://api.github.com/repos/" + repo + "/releases/latest");
            }
            var t = System.Text.RegularExpressions.Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([^\"]+)\"");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
                if (m.Groups[1].Value.EndsWith(end, StringComparison.OrdinalIgnoreCase)) { url = m.Groups[1].Value; break; }
            if (t.Success) ver = t.Groups[1].Value;
            return url != null && ver != null;
        }

        // Instala en silencio desde la caché según el tipo de instalador. Devuelve el código de salida (0/3010/1641 = bien).
        public static int InstallCached(CachedInstaller c, Action<string> log)
        {
            string t = (c.Type ?? "").ToLower(), q = "\"" + c.File + "\"", custom = string.IsNullOrEmpty(c.Custom) ? "" : c.Custom + " ";
            switch (t)
            {
                case "msi": case "wix":
                    return Sys.Run("msiexec.exe", "/i " + q + " " + custom + (c.Silent ?? "/qn /norestart"), log, 1800000, false);
                case "msix": case "appx":
                    return Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Add-AppxPackage -Path '" + c.File.Replace("'", "''") + "'\"", log, 1800000, false);
                case "nullsoft": return Sys.Run(c.File, custom + (c.Silent ?? "/S"), log, 1800000, false);
                case "inno": return Sys.Run(c.File, custom + (c.Silent ?? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-"), log, 1800000, false);
                case "zip":             // se descomprime y se instala lo que trae dentro, con los mismos parámetros
                    {
                        if (string.IsNullOrEmpty(c.NestedFile) || string.IsNullOrEmpty(c.NestedType)) { if (log != null) log("   el .zip no dice qué instalador trae dentro"); return -3; }
                        string x = Path.Combine(Path.GetTempPath(), "GigaTech_Kit_zip");
                        try { if (Directory.Exists(x)) Directory.Delete(x, true); } catch { }
                        int r = Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -LiteralPath '" + c.File.Replace("'", "''") + "' -DestinationPath '" + x.Replace("'", "''") + "' -Force\"", log, 600000, false);
                        string inner = Path.Combine(x, c.NestedFile.Replace('/', '\\'));
                        if (!File.Exists(inner)) return r != 0 ? r : -4;
                        r = InstallCached(new CachedInstaller { File = inner, Type = c.NestedType, Silent = c.Silent, Custom = c.Custom, Version = c.Version }, log);
                        try { Directory.Delete(x, true); } catch { }
                        return r;
                    }
                case "dxredist":        // DirectX: se descomprime y se ejecuta DXSETUP en silencio
                    {
                        string x = Path.Combine(Path.GetTempPath(), "GigaTech_DirectX");
                        try { if (Directory.Exists(x)) Directory.Delete(x, true); } catch { }
                        int r = Sys.Run(c.File, "/Q /T:\"" + x + "\"", log, 600000, false);
                        string setup = Path.Combine(x, "DXSETUP.exe");
                        if (!File.Exists(setup)) return r != 0 ? r : -4;
                        r = Sys.Run(setup, "/silent", log, 1800000, false);
                        try { Directory.Delete(x, true); } catch { }
                        return r;
                    }
                case "burn": return Sys.Run(c.File, custom + (c.Silent ?? "/quiet /norestart"), log, 1800000, false);
                case "netfx": return Sys.Run(c.File, "/q /norestart", log, 3600000, false);   // instalador sin conexión de .NET Framework 4.x
                default:
                    if (string.IsNullOrEmpty(c.Silent)) { if (log != null) log("   No se sabe instalarlo en silencio (tipo «" + t + "»)."); return -3; }
                    return Sys.Run(c.File, c.Silent + (string.IsNullOrEmpty(c.Custom) ? "" : " " + c.Custom), log, 1800000, false);
            }
        }
        public static bool InstallOk(int rc) { return rc == 0 || rc == 3010 || rc == 1641; }

        // Copia al escritorio público el acceso del menú Inicio, si en el escritorio no hay ya uno al mismo programa
        public static void DesktopShortcut(KitApp a, Action<string> log)
        {
            if (a.Desk == null) return;
            try
            {
                var menus = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) };
                var desks = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
                var lnks = new List<string>();
                foreach (var d in menus) try { lnks.AddRange(Directory.GetFiles(d, "*.lnk", SearchOption.AllDirectories)); } catch { }
                string src = null;
                foreach (var n in a.Desk)       // primero el nombre exacto, luego el que empiece así (p. ej. «PotPlayer 64 bit»)
                {
                    src = lnks.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), n, StringComparison.OrdinalIgnoreCase))
                       ?? lnks.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).StartsWith(n, StringComparison.OrdinalIgnoreCase) && !Junk(f));
                    if (src != null) break;
                }
                if (src == null) { if (log != null) log("   (no se encontró su acceso en el menú Inicio para ponerlo en el escritorio)"); return; }
                string target = LinkTarget(src);
                foreach (var d in desks)
                {
                    string[] have; try { have = Directory.GetFiles(d, "*.lnk"); } catch { continue; }
                    if (have.Any(f => string.Equals(Path.GetFileName(f), Path.GetFileName(src), StringComparison.OrdinalIgnoreCase) || (target != null && string.Equals(LinkTarget(f), target, StringComparison.OrdinalIgnoreCase)))) return;
                }
                File.Copy(src, Path.Combine(desks[0], Path.GetFileName(src)), true);
                if (log != null) log("   acceso directo en el escritorio: " + Path.GetFileNameWithoutExtension(src));
            }
            catch (Exception ex) { if (log != null) log("   (no se pudo poner el acceso en el escritorio: " + ex.Message + ")"); }
        }
        static bool Junk(string f)
        {
            string n = Path.GetFileNameWithoutExtension(f).ToLower();
            return n.Contains("uninstall") || n.Contains("desinstal") || n.Contains("help") || n.Contains("ayuda") || n.Contains("readme") || n.Contains("léame") || n.Contains("website") || n.Contains("manual");
        }
        static string LinkTarget(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
                try
                {
                    object l = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                    string tp = (string)l.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, l, null);
                    return string.IsNullOrEmpty(tp) ? null : tp;
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh); }
            }
            catch { return null; }
        }
    }

    // ============================================================ ACTUALIZAR CACHÉ DEL KIT
    class CacheUpdaterForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox logBox; Panel logHost; Label st; Button bGo, bOpen; volatile bool busy;

        public CacheUpdaterForm() : base("Actualizar caché del Kit", "Descarga los instaladores del Kit post-formateo a la carpeta KitCache, junto a la Caja, para instalar sin internet", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "revisando la caché", "", Brand.Green);
            list = new CardList(Sc);
            logBox = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(logBox);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(170), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Descargar / actualizar lo marcado", true, 260); bOpen = Btn("Abrir carpeta", false, 130);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bOpen, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bOpen }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bGo.Click += delegate { Go(); };
            bOpen.Click += delegate { try { Directory.CreateDirectory(Kit.CacheDir); Process.Start("explorer.exe", "\"" + Kit.CacheDir + "\""); } catch { } };
            Shown += delegate { Fill(); };
        }

        void L(string s) { UI(delegate { logBox.AppendText(s + "\n"); logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); }); }

        void Fill()
        {
            list.Clear(); int n = 0; long total = 0;
            foreach (var a in Kit.Apps.Where(x => x.Feature == null && x.Own == null && x.StorePkg == null))
            {
                var c = Kit.Find(a); var card = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, true); card.Pic = Kit.Logo(a);
                if (c != null) { n++; total += c.Size; card.SetRight("✔ " + Sys.Fmt(c.Size), 1); card.Sub = a.Info + "  ·  v" + (c.Version ?? "?"); }
                else card.SetRight("Sin descargar", 2);
            }
            int all = Kit.Apps.Count(x => x.Feature == null && x.Own == null && x.StorePkg == null);
            strip.Set(n + " de " + all, "programas en caché", Sys.Fmt(total) + "  ·  " + Kit.CacheDir, n == all ? Brand.Green : Brand.Muted);
            st.Text = "Con internet, «Descargar / actualizar» baja la última versión de cada uno y reemplaza la anterior.";
        }

        void Go()
        {
            if (busy) return;
            var sel = list.Checked.Select(c => (KitApp)c.Data).ToList();
            if (sel.Count == 0) { st.Text = "Marca al menos un programa."; return; }
            busy = true; bGo.Enabled = false; logBox.Clear(); logHost.Visible = true;
            var th = Brand.Work(this, delegate ()
            {
                bool wg = Kit.HasWinget();
                if (!wg && sel.All(a => a.Winget)) { L("winget no está disponible en este equipo: no se puede descargar."); UI(delegate { busy = false; bGo.Enabled = true; }); return; }
                int ok = 0, i = 0;
                foreach (var a in sel)
                {
                    i++; Brand.Percent(this, (i - 1) * 100 / sel.Count); Brand.Status(this, "Descargando " + a.Name + " (" + i + " de " + sel.Count + ")");
                    L("▶ " + a.Name);
                    if (a.Winget && !wg) { L("   ✖ sin winget no se puede descargar"); continue; }
                    if (Kit.Download(a, L)) { ok++; var c = Kit.Find(a); L("   ✔ " + (c != null ? c.Version + "  ·  " + Sys.Fmt(c.Size) : "descargado")); }
                    else L("   ✖ no se pudo descargar (se conserva la versión anterior si había)");
                }
                Brand.Percent(this, 100);
                L(""); L("Terminado: " + ok + " de " + sel.Count + " descargados.");
                Brand.Done(this, ok == sel.Count ? "Caché del Kit actualizada" : "Caché actualizada, con avisos", ok + " de " + sel.Count + " instaladores descargados." + (ok < sel.Count ? "\nLos que fallaron salen con ✖ en el registro (se conserva la versión anterior)." : ""), ok == sel.Count);
                UI(delegate { busy = false; bGo.Enabled = true; Fill(); });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
