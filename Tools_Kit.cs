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
                                                  // Url «redir:enlace|cambiar|por» = el archivo al que redirige el enlace (con «cambiar» reemplazado); la versión sale del nombre
        public string UrlSilent;            // parámetros silenciosos de una descarga directa tipo «exe»
        public string AppId;                // id de app (AUMID) de un paquete MSIX: el acceso del escritorio se crea a mano
        public string[] DeskExe;            // dónde queda su .exe (%PF%, %PF86%, %LAD%, %AD%): acceso al escritorio si el instalador no dejó uno en el menú Inicio
        public Action<Action<string>> After;    // ajuste propio después de instalar (p. ej. ImageGlass sin buscar actualizaciones)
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
            new KitApp("Google Chrome", "Google.Chrome", true, "Google Chrome", "Navegador") { Desk = new[] { "Google Chrome" }, DeskExe = new[] { @"%PF%\Google\Chrome\Application\chrome.exe", @"%PF86%\Google\Chrome\Application\chrome.exe" } },
            new KitApp("Brave", "Brave.Brave", true, "Brave", "Navegador privado") { Desk = new[] { "Brave" }, DeskExe = new[] { @"%PF%\BraveSoftware\Brave-Browser\Application\brave.exe", @"%LAD%\BraveSoftware\Brave-Browser\Application\brave.exe" } },
            new KitApp("7-Zip", "7zip.7zip", true, "7-Zip", "Abre y crea archivos comprimidos (zip, rar, 7z)") { Desk = new[] { "7-Zip File Manager", "7-Zip" }, DeskExe = new[] { @"%PF%\7-Zip\7zFM.exe", @"%PF86%\7-Zip\7zFM.exe" } },
            new KitApp("WinRAR", "RARLab.WinRAR", true, "WinRAR", "Comprimidos (rar, zip)") { Desk = new[] { "WinRAR" }, DeskExe = new[] { @"%PF%\WinRAR\WinRAR.exe", @"%PF86%\WinRAR\WinRAR.exe" } },
            new KitApp("VLC media player", "VideoLAN.VLC", true, "VLC media player", "Reproduce casi cualquier video o audio") { Desk = new[] { "VLC media player" }, DeskExe = new[] { @"%PF%\VideoLAN\VLC\vlc.exe", @"%PF86%\VideoLAN\VLC\vlc.exe" } },
            new KitApp("PotPlayer", "Daum.PotPlayer", false, "PotPlayer", "Reproductor de video potente") { Desk = new[] { "PotPlayer" }, DeskExe = new[] { @"%PF%\DAUM\PotPlayer\PotPlayerMini64.exe", @"%PF86%\DAUM\PotPlayer\PotPlayerMini.exe" }, After = PotPlayerUnaVentana },
            // el manifiesto de winget se quedó en 5.10 con un enlace que aimp.ru ya borró (404): se baja la última estable de su web
            new KitApp("AIMP", "AIMP.AIMP", false, "AIMP", "Reproductor de música")
                { Url = "redir:https://aimp.ru/?do=download.file&id=4|_w32.exe|_w64.exe", UrlType = "exe", UrlSilent = "/AUTO /SILENT", Desk = new[] { "AIMP" }, DeskExe = new[] { @"%PF86%\AIMP\AIMP.exe", @"%PF%\AIMP\AIMP.exe" } },
            new KitApp("Sumatra PDF", "SumatraPDF.SumatraPDF", true, "SumatraPDF", "Lector de PDF ligero") { Desk = new[] { "SumatraPDF" }, DeskExe = new[] { @"%PF%\SumatraPDF\SumatraPDF.exe", @"%LAD%\SumatraPDF\SumatraPDF.exe", @"%PF86%\SumatraPDF\SumatraPDF.exe" } },
            // desde la 10 es un paquete MSIX: no sale en «Programas y características» ni deja acceso .lnk en el menú Inicio
            new KitApp("ImageGlass", "DuongDieuPhap.ImageGlass", false, "ImageGlass", "Visor de imágenes moderno")
                { Desk = new[] { "ImageGlass" }, AppId = "DuongDieuPhap.ImageGlass_dhvarhd5k2r8t!IMAGEGLASS", Check = delegate { return StoreInstalled("DuongDieuPhap.ImageGlass_"); }, After = ImageGlassSinActualizar },
            new KitApp("Notepad++", "Notepad++.Notepad++", false, "Notepad++", "Editor de texto y código") { Desk = new[] { "Notepad++" }, DeskExe = new[] { @"%PF%\Notepad++\notepad++.exe", @"%PF86%\Notepad++\notepad++.exe" } },
            new KitApp("Zoom", "Zoom.Zoom", true, "Zoom", "Videollamadas") { Desk = new[] { "Zoom Workplace", "Zoom", "Start Zoom" }, DeskExe = new[] { @"%PF%\Zoom\bin\Zoom.exe", @"%PF86%\Zoom\bin\Zoom.exe", @"%AD%\Zoom\bin\Zoom.exe" } },
            new KitApp("WhatsApp", "9NKSQGP7F2NH", true, null, "Mensajería. Desde la Microsoft Store: se actualiza sola. Necesita internet")
            { StorePkg = "5319275A.WhatsAppDesktop_", Check = delegate { return StoreInstalled("5319275A.WhatsAppDesktop_"); } },
            new KitApp("Spotify", "9NCBCSZSJRSB", true, null, "Música y podcasts. Desde la Microsoft Store: se actualiza sola. Necesita internet")
            { StorePkg = "SpotifyAB.SpotifyMusic_", Check = delegate { return StoreInstalled("SpotifyAB.SpotifyMusic_"); } },
            new KitApp("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", true, "CrystalDiskInfo", "Estado de los discos") { Desk = new[] { "CrystalDiskInfo" }, DeskExe = new[] { @"%PF%\CrystalDiskInfo\DiskInfo64.exe", @"%PF86%\CrystalDiskInfo\DiskInfo64.exe", @"%PF%\CrystalDiskInfo\DiskInfo32.exe" } },
            new KitApp("Java (Runtime)", "Oracle.JavaRuntimeEnvironment", true, "Java", "Necesario para algunos programas antiguos"),
            new KitApp("K-Lite Codec Pack Full", "CodecGuide.K-LiteCodecPack.Full", false, "K-Lite Codec Pack", "Codecs para video y audio"),
            new KitApp(".NET Desktop Runtime 6", "Microsoft.DotNet.DesktopRuntime.6", true, "Desktop Runtime - 6.", "Lo piden programas hechos entre 2021 y 2023") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", true, "Desktop Runtime - 8.", "Necesario para programas modernos de Windows"),
            new KitApp(".NET Desktop Runtime 9", "Microsoft.DotNet.DesktopRuntime.9", true, "Desktop Runtime - 9.", "Lo piden programas recientes") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp(".NET Desktop Runtime 10", "Microsoft.DotNet.DesktopRuntime.10", true, "Desktop Runtime - 10.", "La versión más nueva, para programas recién salidos") { LogoId = "Microsoft.DotNet.DesktopRuntime.8" },
            new KitApp("Microsoft Edge WebView2", "Microsoft.EdgeWebView2Runtime", true, "WebView2", "Componente que piden muchas apps modernas"),
            new KitApp("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", true, @"re:Visual C\+\+ (2015-20\d\d|v14) Redistributable \(x64\)", "Librería que piden muchos programas y juegos"),
            new KitApp("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", true, @"re:Visual C\+\+ (2015-20\d\d|v14) Redistributable \(x86\)", "Librería que piden muchos programas de 32 bits"),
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
            new KitApp("RustDesk", "RustDesk.RustDesk", false, "RustDesk", "Escritorio remoto gratis (alternativa a AnyDesk)") { Url = "github:rustdesk/rustdesk|x86_64.msi", UrlType = "msi", Desk = new[] { "RustDesk" }, DeskExe = new[] { @"%PF%\RustDesk\RustDesk.exe" } },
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
            if (a.Check != null) { try { if (a.Check()) return true; } catch { } if (a.Hint == null) return false; }   // con Hint también vale lo de «Programas y características»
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
            return Sys.Run(Kit.WingetExe, "install --id " + a.Id + " -e -s msstore --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", log, 1800000, false);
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

        // Ruta de winget que se usa en todas las llamadas (en un Windows recién formateado no siempre está en el PATH)
        static string wingetExe;
        public static string WingetExe { get { return wingetExe ?? "winget.exe"; } }

        public static bool HasWinget()
        {
            if (wingetExe != null && File.Exists(wingetExe)) return true;
            wingetExe = FindWinget(); return wingetExe != null;
        }

        static string FindWinget()
        {
            // 1) en el PATH
            foreach (string l in Sys.Out("cmd.exe", "/c where winget", 15000).Split('\n'))
            { string p = l.Trim(); if (p.EndsWith("winget.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(p)) return p; }
            // 2) el alias del usuario, que no siempre entra en el PATH de un proceso de administrador
            try { string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); if (File.Exists(p)) return p; } catch { }
            // 3) la carpeta del paquete App Installer (el alias aún no existe tras formatear, o la Caja corre con otra cuenta)
            string e;
            foreach (string l in Ps.Out("Get-AppxPackage -AllUsers -Name Microsoft.DesktopAppInstaller -ErrorAction SilentlyContinue | Sort-Object Version -Descending | ForEach-Object { $_.InstallLocation }", 60000, out e).Split('\n'))
            { string d = l.Trim(); if (d.Length > 0) try { string p = Path.Combine(d, "winget.exe"); if (File.Exists(p)) return p; } catch { } }
            return null;
        }

        // ¿Hay internet? (la misma prueba que usa Windows para el icono de red)
        public static bool HasInternet()
        {
            try
            {
                var q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://www.msftconnecttest.com/connecttest.txt");
                q.Timeout = 8000; q.UserAgent = "CajaGigaTech";
                using (var r = (System.Net.HttpWebResponse)q.GetResponse()) return r.StatusCode == System.Net.HttpStatusCode.OK;
            }
            catch { }
            try { System.Net.Dns.GetHostEntry("www.microsoft.com"); return true; } catch { return false; }
        }

        static string WingetDir { get { return Path.Combine(CacheDir, "_WinGet"); } }
        const string WingetBundle = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle", WingetDeps = "DesktopAppInstaller_Dependencies.zip";

        // Baja el instalador oficial de winget (GitHub de Microsoft) a KitCache\_WinGet, para poder ponerlo también sin internet
        public static bool DownloadWinget(Action<string> L)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
                string json;
                using (var wc = new System.Net.WebClient())
                { wc.Headers["User-Agent"] = "CajaGigaTech"; wc.Encoding = System.Text.Encoding.UTF8; json = wc.DownloadString("https://api.github.com/repos/microsoft/winget-cli/releases/latest"); }
                var t = System.Text.RegularExpressions.Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([^\"]+)\"");
                string ver = t.Success ? t.Groups[1].Value : "?", bundle = null, deps = null;
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
                {
                    string u = m.Groups[1].Value;
                    if (u.EndsWith("/" + WingetBundle, StringComparison.OrdinalIgnoreCase)) bundle = u;
                    else if (u.EndsWith("/" + WingetDeps, StringComparison.OrdinalIgnoreCase)) deps = u;
                }
                if (bundle == null || deps == null) { L("   no se encontró el instalador de winget en GitHub"); return false; }
                string vf = Path.Combine(WingetDir, "version.txt");
                if (File.Exists(vf) && File.ReadAllText(vf).Trim() == ver && File.Exists(Path.Combine(WingetDir, WingetBundle)) && File.Exists(Path.Combine(WingetDir, WingetDeps)))
                { L("   winget " + ver + " ya está en la caché"); return true; }
                string tmp = WingetDir + ".nuevo";
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                Directory.CreateDirectory(tmp);
                L("   descargando winget " + ver + " de github.com (unos 300 MB)…");
                using (var wc = new System.Net.WebClient()) { wc.DownloadFile(deps, Path.Combine(tmp, WingetDeps)); wc.DownloadFile(bundle, Path.Combine(tmp, WingetBundle)); }
                File.WriteAllText(Path.Combine(tmp, "version.txt"), ver);
                if (Directory.Exists(WingetDir)) Directory.Delete(WingetDir, true);
                Directory.Move(tmp, WingetDir); return true;
            }
            catch (Exception ex) { L("   no se pudo descargar winget: " + ex.Message); return false; }
        }

        // Deja winget listo: registra App Installer si ya viene en Windows; si no, lo instala desde la caché o lo baja
        public static bool EnsureWinget(Action<string> L)
        {
            if (HasWinget()) return true;
            L("winget no está disponible: intento activarlo…");
            string e;
            Ps.Out("Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe -ErrorAction SilentlyContinue", 180000, out e);
            for (int i = 0; i < 6 && !HasWinget(); i++) System.Threading.Thread.Sleep(2000);
            if (HasWinget()) { L("   ✔ winget activado"); return true; }

            bool cached = File.Exists(Path.Combine(WingetDir, WingetBundle)) && File.Exists(Path.Combine(WingetDir, WingetDeps));
            if (HasInternet()) { if (DownloadWinget(L)) cached = true; }
            else if (!cached) { L("   ✖ sin internet y sin winget en la caché (usa «Actualizar caché del Kit» en otro equipo)"); return false; }
            if (!cached) return false;

            L("   instalando winget…");
            string d = Ps.Q(WingetDir);
            string err; string o = Ps.Out(
                "$d='" + d + "'; $x=Join-Path $env:TEMP 'CajaWinGetDeps'; Remove-Item $x -Recurse -Force -ErrorAction SilentlyContinue;" +
                " Expand-Archive -Force (Join-Path $d '" + WingetDeps + "') $x;" +
                " $a = if ([Environment]::Is64BitOperatingSystem) { 'x64' } else { 'x86' };" +
                " $deps = @(Get-ChildItem (Join-Path $x $a) -Filter *.appx -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName });" +
                " $b = Join-Path $d '" + WingetBundle + "';" +
                " try { Add-AppxPackage -Path $b -DependencyPath $deps -ForceApplicationShutdown -ErrorAction Stop; 'OK' } catch { $_.Exception.Message };" +
                " try { Add-AppxProvisionedPackage -Online -PackagePath $b -DependencyPackagePath $deps -SkipLicense -ErrorAction Stop | Out-Null } catch { }", 900000, out err);
            for (int i = 0; i < 10 && !HasWinget(); i++) System.Threading.Thread.Sleep(2000);
            if (HasWinget()) { L("   ✔ winget instalado"); return true; }
            string why = (o + " " + err).Replace("OK", "").Trim();
            L("   ✖ no se pudo instalar winget" + (why.Length > 0 ? ": " + why.Split('\n')[0].Trim() : ""));
            return false;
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
            int rc = Sys.Run(Kit.WingetExe, args + " --scope machine", f, 1800000, false);
            if (rc != 0) rc = Sys.Run(Kit.WingetExe, args, f, 1800000, false);        // hay paquetes que solo se publican para el usuario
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
                else if (url.StartsWith("redir:")) { if (!RedirectLatest(url.Substring(6), out url, out ver)) { if (log != null) log("   no se encontró la última versión en su web"); return false; } }
                var have = Find(a);
                if (have != null && have.Version == ver) { if (log != null) log("   ya está en la caché (es la última versión)"); return true; }
                Directory.CreateDirectory(tmp);
                string file = Path.Combine(tmp, Path.GetFileName(new Uri(url).LocalPath));
                if (log != null) log("   descargando de " + new Uri(url).Host + "…");
                using (var wc = new System.Net.WebClient()) wc.DownloadFile(url, file);
                var yaml = new List<string> { "PackageVersion: " + ver, "InstallerType: " + a.UrlType };
                if (a.UrlSilent != null) yaml.Add("Silent: " + a.UrlSilent);
                File.WriteAllLines(Path.Combine(tmp, "kit.yaml"), yaml);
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

        // Enlace fijo de «descargar la última» que redirige al archivo: «enlace|cambiar|por». La versión es lo numérico del nombre (aimp_5.40.2731_w64.exe → 5.40.2731)
        static bool RedirectLatest(string spec, out string url, out string ver)
        {
            url = ver = null;
            var p = spec.Split('|');
            var q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(p[0]);
            q.Method = "HEAD"; q.AllowAutoRedirect = false; q.UserAgent = "CajaGigaTech"; q.Timeout = 30000;
            string loc;
            using (var r = (System.Net.HttpWebResponse)q.GetResponse()) loc = r.Headers["Location"];
            if (string.IsNullOrEmpty(loc)) return false;
            loc = new Uri(new Uri(p[0]), loc).AbsoluteUri;
            if (p.Length >= 3) loc = loc.Replace(p[1], p[2]);
            var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(new Uri(loc).LocalPath), @"\d+(\.\d+)+");
            if (!m.Success) return false;
            url = loc; ver = m.Value; return true;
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

        // ImageGlass sin buscar actualizaciones («AutoUpdate": "0"). Como app MSIX guarda su configuración dentro del paquete
        // (LocalCache\Local\ImageGlass); si aún no se ha abierto, se crea con solo ese ajuste y lo demás lo completa ImageGlass
        static void ImageGlassSinActualizar(Action<string> log)
        {
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var files = new List<string> { Path.Combine(lad, @"Packages\DuongDieuPhap.ImageGlass_dhvarhd5k2r8t\LocalCache\Local\ImageGlass\igconfig.json") };
            string old = Path.Combine(lad, @"ImageGlass\igconfig.json");      // ImageGlass 9 (instalador clásico)
            if (File.Exists(old)) files.Add(old);
            foreach (string f in files)
            {
                string j = File.Exists(f) ? File.ReadAllText(f) : "{\r\n}";
                var rx = new System.Text.RegularExpressions.Regex("\"AutoUpdate\"\\s*:\\s*\"[^\"]*\"");
                if (rx.IsMatch(j)) j = rx.Replace(j, "\"AutoUpdate\": \"0\"", 1);
                else { int i = j.IndexOf('{'); if (i < 0) continue; j = j.Insert(i + 1, "\r\n  \"AutoUpdate\": \"0\"" + (j.Substring(i + 1).Trim().StartsWith("}") ? "" : ",")); }
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllText(f, j, new System.Text.UTF8Encoding(false));
            }
            if (log != null) log("   ImageGlass: sin buscar actualizaciones");
        }

        // PotPlayer en una sola ventana: lo que se abre va a la que ya está abierta («AllowMultiple» = 0). 64 y 32 bits guardan en claves distintas
        static void PotPlayerUnaVentana(Action<string> log)
        {
            foreach (string k in new[] { @"Software\DAUM\PotPlayerMini64\Settings", @"Software\DAUM\PotPlayerMini\Settings" })
                using (var s = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(k)) s.SetValue("AllowMultiple", 0, Microsoft.Win32.RegistryValueKind.DWord);
            if (log != null) log("   PotPlayer: abre todo en una sola ventana");
        }

        // Después de instalar: el ajuste propio del programa (si tiene) y su acceso en el escritorio
        public static void AfterInstall(KitApp a, Action<string> log)
        {
            if (a.After != null) try { a.After(log); } catch (Exception ex) { if (log != null) log("   (no se pudo aplicar su ajuste: " + ex.Message + ")"); }
            DesktopShortcut(a, log);
        }

        // Acceso en el escritorio: se copia el del menú Inicio; si el instalador no dejó uno (o tarda en crearlo), se crea uno al .exe.
        // No se pone si en el escritorio ya hay uno al mismo programa
        public static void DesktopShortcut(KitApp a, Action<string> log)
        {
            if (a.Desk == null) return;
            try
            {
                var desks = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
                string src = null, exe = null;
                for (int i = 0; i < 15; i++)        // hay instaladores que crean el acceso unos segundos después de terminar
                {
                    src = StartLink(a); exe = src == null ? ExePath(a) : null;
                    if (src != null || exe != null || a.AppId != null) break;
                    System.Threading.Thread.Sleep(1000);
                }
                if (src != null)
                {
                    if (OnDesktop(desks, Path.GetFileNameWithoutExtension(src), LinkTarget(src))) return;
                    File.Copy(src, Path.Combine(desks[0], Path.GetFileName(src)), true);
                    if (log != null) log("   acceso directo en el escritorio: " + Path.GetFileNameWithoutExtension(src));
                }
                else if (exe != null)
                {
                    if (OnDesktop(desks, a.Desk[0], exe)) return;
                    MakeLink(Path.Combine(desks[0], a.Desk[0] + ".lnk"), exe, null, exe + ",0", Path.GetDirectoryName(exe));
                    if (log != null) log("   acceso directo en el escritorio: " + a.Desk[0]);
                }
                else if (a.AppId != null)       // app MSIX: abre shell:AppsFolder\<AppId>. Va al escritorio del usuario: el paquete se instala solo para él
                {
                    if (OnDesktop(desks, a.Desk[0], null)) return;
                    MakeLink(Path.Combine(desks[1], a.Desk[0] + ".lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:AppsFolder\\" + a.AppId, MsixIcon(a.AppId), null);
                    if (log != null) log("   acceso directo en el escritorio: " + a.Desk[0]);
                }
                else if (log != null) log("   (no se encontró el programa para ponerlo en el escritorio)");
            }
            catch (Exception ex) { if (log != null) log("   (no se pudo poner el acceso en el escritorio: " + ex.Message + ")"); }
        }
        // Acceso del menú Inicio: primero el nombre exacto, luego el que empiece así (p. ej. «PotPlayer 64 bit»)
        static string StartLink(KitApp a)
        {
            var lnks = new List<string>();
            foreach (var d in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) })
                try { lnks.AddRange(Directory.GetFiles(d, "*.lnk", SearchOption.AllDirectories)); } catch { }
            foreach (var n in a.Desk)
            {
                string f = lnks.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x), n, StringComparison.OrdinalIgnoreCase))
                        ?? lnks.FirstOrDefault(x => Path.GetFileNameWithoutExtension(x).StartsWith(n, StringComparison.OrdinalIgnoreCase) && !Junk(x));
                if (f != null) return f;
            }
            return null;
        }
        // .exe del programa: rutas conocidas (%PF%, %PF86%, %LAD%, %AD%)
        static string ExePath(KitApp a)
        {
            if (a.DeskExe == null) return null;
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (var p in a.DeskExe)
            {
                string f = p.Replace("%PF86%", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)).Replace("%PF%", pf)
                            .Replace("%LAD%", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)).Replace("%AD%", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
                if (File.Exists(f)) return f;
            }
            return null;
        }
        static bool OnDesktop(string[] desks, string name, string target)
        {
            foreach (var d in desks)
            {
                string[] have; try { have = Directory.GetFiles(d, "*.lnk"); } catch { continue; }
                if (have.Any(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase) || (target != null && string.Equals(LinkTarget(f), target, StringComparison.OrdinalIgnoreCase)))) return true;
            }
            return false;
        }
        static void MakeLink(string lnk, string target, string args, string icon, string dir)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
            try
            {
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                var st = sc.GetType(); var set = System.Reflection.BindingFlags.SetProperty;
                st.InvokeMember("TargetPath", set, null, sc, new object[] { target });
                if (args != null) st.InvokeMember("Arguments", set, null, sc, new object[] { args });
                if (icon != null) st.InvokeMember("IconLocation", set, null, sc, new object[] { icon });
                if (dir != null) st.InvokeMember("WorkingDirectory", set, null, sc, new object[] { dir });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh); }
        }
        // Carpeta de un paquete MSIX instalado para este usuario (AppId «Familia_editor!App»)
        public static string MsixRoot(string appId)
        {
            string pkg = appId.Split('!')[0], fam = pkg.Split('_')[0] + "_", pub = pkg.Split('_')[1];
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    string full = k == null ? null : k.GetSubKeyNames().Where(n => n.StartsWith(fam, StringComparison.OrdinalIgnoreCase) && n.EndsWith(pub, StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n).FirstOrDefault();
                    if (full != null) using (var p = k.OpenSubKey(full)) return p.GetValue("PackageRootFolder") as string;
                }
            }
            catch { }
            return null;
        }
        static string MsixIcon(string appId)
        {
            try
            {
                string root = MsixRoot(appId); if (root == null) return null;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(root, "AppxManifest.xml")), "<Application[^>]*Executable=\"([^\"]+)\"");
                string exe = m.Success ? Path.Combine(root, m.Groups[1].Value) : null;
                return exe != null && File.Exists(exe) ? exe + ",0" : null;
            }
            catch { return null; }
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
                if (!Kit.HasInternet()) { L("Sin conexión a internet: no se puede actualizar la caché."); UI(delegate { busy = false; bGo.Enabled = true; }); return; }
                bool wg = Kit.HasWinget() || (sel.Any(a => a.Winget) && Kit.EnsureWinget(L));
                L("▶ WinGet (para instalarlo en equipos recién formateados, también sin internet)");
                Kit.DownloadWinget(L);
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
