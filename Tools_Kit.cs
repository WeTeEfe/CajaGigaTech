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
        public KitApp(string n, string i, bool d, string hint, string info) { Name = n; Id = i; Def = d; Hint = hint; Info = info; }
    }

    // Instalador guardado en KitCache\<Id>\ junto con el manifiesto .yaml que deja «winget download»
    class CachedInstaller
    {
        public string File, Type, Silent, Custom, Version; public long Size;
    }

    static class Kit
    {
        public static readonly KitApp[] Apps = {
            new KitApp("Google Chrome", "Google.Chrome", true, "Google Chrome", "Navegador"),
            new KitApp("Brave", "Brave.Brave", true, "Brave", "Navegador privado"),
            new KitApp("7-Zip", "7zip.7zip", true, "7-Zip", "Abre y crea archivos comprimidos (zip, rar, 7z)"),
            new KitApp("WinRAR", "RARLab.WinRAR", true, "WinRAR", "Comprimidos (rar, zip)"),
            new KitApp("VLC media player", "VideoLAN.VLC", true, "VLC media player", "Reproduce casi cualquier video o audio"),
            new KitApp("PotPlayer", "Daum.PotPlayer", false, "PotPlayer", "Reproductor de video potente"),
            new KitApp("AIMP", "AIMP.AIMP", false, "AIMP", "Reproductor de música"),
            new KitApp("Sumatra PDF", "SumatraPDF.SumatraPDF", true, "SumatraPDF", "Lector de PDF ligero"),
            new KitApp("ImageGlass", "DuongDieuPhap.ImageGlass", false, "ImageGlass", "Visor de imágenes moderno"),
            new KitApp("Notepad++", "Notepad++.Notepad++", false, "Notepad++", "Editor de texto y código"),
            new KitApp("Zoom", "Zoom.Zoom", true, "Zoom", "Videollamadas"),
            new KitApp("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", true, "CrystalDiskInfo", "Estado de los discos"),
            new KitApp("Java (Runtime)", "Oracle.JavaRuntimeEnvironment", true, "Java", "Necesario para algunos programas antiguos"),
            new KitApp("K-Lite Codec Pack Full", "CodecGuide.K-LiteCodecPack.Full", false, "K-Lite Codec Pack", "Codecs para video y audio"),
            new KitApp(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", true, "Desktop Runtime - 8", "Necesario para programas modernos de Windows"),
            new KitApp("Microsoft Edge WebView2", "Microsoft.EdgeWebView2Runtime", true, "WebView2", "Componente que piden muchas apps modernas"),
            new KitApp("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", true, "Visual C++ 2015-2022 Redistributable (x64)", "Librería que piden muchos programas y juegos"),
            new KitApp("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", true, "Visual C++ 2015-2022 Redistributable (x86)", "Librería que piden muchos programas de 32 bits") };

        // Junto a la Caja: portable (USB, Release…) o instalada (Program Files\GigaTech)
        public static string CacheDir { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "KitCache"); } }
        static string AppDir(KitApp a) { return Path.Combine(CacheDir, a.Id); }

        // Logo real del programa, incrustado en el .exe como kit_<Id>.png (sacado del manifiesto de winget)
        static readonly Dictionary<string, Image> logos = new Dictionary<string, Image>();
        public static Image Logo(KitApp a)
        {
            Image img;
            if (logos.TryGetValue(a.Id, out img)) return img;
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("kit_" + a.Id + ".png"))
                    if (s != null) using (var b = new Bitmap(s)) img = new Bitmap(b);
            }
            catch { }
            logos[a.Id] = img; return img;
        }

        public static bool HasWinget()
        {
            string o = Sys.Out("cmd.exe", "/c where winget", 15000); return o.ToLower().Contains("winget.exe");
        }

        public static CachedInstaller Find(KitApp a)
        {
            string d = AppDir(a);
            if (!Directory.Exists(d)) return null;
            var file = Directory.GetFiles(d).FirstOrDefault(f => !f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
            if (file == null) return null;
            var c = new CachedInstaller { File = file, Size = new FileInfo(file).Length };
            var yaml = Directory.GetFiles(d, "*.yaml").FirstOrDefault();
            if (yaml != null)
                foreach (string raw in File.ReadAllLines(yaml))
                {
                    string l = raw.Trim().TrimStart('-').Trim();
                    // la última aparición gana: los valores del instalador concreto pisan a los generales
                    if (l.StartsWith("InstallerType:")) c.Type = Val(l);
                    else if (l.StartsWith("Silent:")) c.Silent = Val(l);
                    else if (l.StartsWith("Custom:")) c.Custom = Val(l);
                    else if (l.StartsWith("PackageVersion:")) c.Version = Val(l);
                }
            if (c.Type == null) c.Type = Path.GetExtension(file).TrimStart('.').ToLower();
            return c;
        }
        static string Val(string l) { return l.Substring(l.IndexOf(':') + 1).Trim().Trim('\'', '"'); }

        // Descarga la última versión a una carpeta temporal y solo reemplaza la caché si salió bien
        public static bool Download(KitApp a, Action<string> log)
        {
            Directory.CreateDirectory(CacheDir);
            string tmp = AppDir(a) + ".nuevo";
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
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
                case "burn": return Sys.Run(c.File, custom + (c.Silent ?? "/quiet /norestart"), log, 1800000, false);
                default:
                    if (string.IsNullOrEmpty(c.Silent)) { if (log != null) log("   No se sabe instalarlo en silencio (tipo «" + t + "»)."); return -3; }
                    return Sys.Run(c.File, custom + c.Silent, log, 1800000, false);
            }
        }
        public static bool InstallOk(int rc) { return rc == 0 || rc == 3010 || rc == 1641; }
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
            foreach (var a in Kit.Apps)
            {
                var c = Kit.Find(a); var card = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, true); card.Pic = Kit.Logo(a);
                if (c != null) { n++; total += c.Size; card.SetRight("✔ " + Sys.Fmt(c.Size), 1); card.Sub = a.Info + "  ·  v" + (c.Version ?? "?"); }
                else card.SetRight("Sin descargar", 2);
            }
            strip.Set(n + " de " + Kit.Apps.Length, "programas en caché", Sys.Fmt(total) + "  ·  " + Kit.CacheDir, n == Kit.Apps.Length ? Brand.Green : Brand.Muted);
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
                if (!Kit.HasWinget()) { L("winget no está disponible en este equipo: no se puede descargar."); UI(delegate { busy = false; bGo.Enabled = true; }); return; }
                int ok = 0, i = 0;
                foreach (var a in sel)
                {
                    i++; Brand.Percent(this, (i - 1) * 100 / sel.Count); Brand.Status(this, "Descargando " + a.Name + " (" + i + " de " + sel.Count + ")");
                    L("▶ " + a.Name);
                    if (Kit.Download(a, L)) { ok++; var c = Kit.Find(a); L("   ✔ " + (c != null ? c.Version + "  ·  " + Sys.Fmt(c.Size) : "descargado")); }
                    else L("   ✖ no se pudo descargar (se conserva la versión anterior si había)");
                }
                Brand.Percent(this, 100);
                L(""); L("Terminado: " + ok + " de " + sel.Count + " descargados.");
                UI(delegate { busy = false; bGo.Enabled = true; Fill(); });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
