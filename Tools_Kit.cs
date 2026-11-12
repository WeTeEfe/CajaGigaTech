using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ GESTOR DE CACHÉ DEL KIT POST-FORMATEO
    static class AppCache
    {
        static string CachePath { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "KitCache"); } }

        public static bool Exists(string appId)
        {
            return GetPath(appId) != null;
        }

        public static string GetPath(string appId)
        {
            if (!Directory.Exists(CachePath)) return null;
            var exes = Directory.GetFiles(CachePath, appId + "*.exe");
            return exes.Length > 0 ? exes[0] : null;
        }

        public static void EnsureDirectory()
        {
            if (!Directory.Exists(CachePath)) Directory.CreateDirectory(CachePath);
        }

        public static string CacheDir { get { return CachePath; } }
    }

    // ============================================================ ACTUALIZADOR DE CACHÉ (herramienta nueva)
    class CacheUpdaterForm : ActionForm
    {
        class CacheApp { public string Name, Id, Path; public long Size; public CacheApp(string n, string i) { Name = n; Id = i; } }

        List<CacheApp> apps; CardList list; SummaryStrip strip; RichTextBox logBox; Panel logHost; Label st; Button bCheck, bUpdate; volatile bool busy;

        public CacheUpdaterForm() : base("Actualizador de caché del Kit", "Descarga/actualiza los instaladores del Kit post-formateo. Se guardan en KitCache/ junto a la Caja", 1180, 760, 0)
        {
            apps = new List<CacheApp>();
            strip = new SummaryStrip(Sc); strip.Set("…", "cargando lista de programas…", "", Brand.Green);
            list = new CardList(Sc);
            logBox = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(logBox);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(170), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bUpdate = Btn("Descargar seleccionados", true, 200); bCheck = Btn("Verificar caché", false, 150);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bUpdate, bCheck, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bUpdate, bCheck }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bUpdate.Click += delegate { DoUpdate(); };
            bCheck.Click += delegate { Verify(); };
            Shown += delegate { LoadApps(); };
        }

        void L(string s) { UI(delegate { logBox.AppendText(s + "\n"); logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); }); }

        void LoadApps()
        {
            st.Text = "Cargando lista de programas del Kit…";
            apps.Clear(); list.Clear();

            // Obtener lista del PostFormatForm (necesitamos acceso a Apps[])
            // Por ahora, asumimos una lista estática en AppCache
            foreach (var item in GetKitApps())
            {
                apps.Add(item);
                var cached = AppCache.GetPath(item.Id);
                var card = list.Add(item.Name, item.Id, cached != null ? "✔ en caché" : "○ descarga pendiente", item, false);
                if (cached != null) card.SetBadge("En caché", 1);
            }

            st.Text = apps.Count + " programas disponibles";
        }

        void Verify()
        {
            if (busy) return;
            busy = true; bCheck.Enabled = false; bUpdate.Enabled = false; log.Clear(); logHost.Visible = true;
            var th = Brand.Work(this, delegate ()
            {
                L("Verificando caché del Kit…"); L("");
                AppCache.EnsureDirectory();
                var cache = AppCache.CacheDir;
                if (!Directory.Exists(cache)) { L("Carpeta KitCache no existe: " + cache); UI(delegate { busy = false; bCheck.Enabled = true; bUpdate.Enabled = true; }); return; }

                var files = Directory.GetFiles(cache, "*.exe");
                L("Archivos en caché: " + files.Length);
                long total = 0;
                foreach (var f in files)
                {
                    var fi = new FileInfo(f);
                    total += fi.Length;
                    L("  • " + Path.GetFileName(f) + "  (" + FormatSize(fi.Length) + ")");
                }
                L("");
                L("Tamaño total: " + FormatSize(total));
                L("Ubicación: " + cache);
                UI(delegate { busy = false; bCheck.Enabled = true; bUpdate.Enabled = true; st.Text = "Verificación completada"; });
            });
            th.IsBackground = true; th.Start();
        }

        void DoUpdate()
        {
            if (busy) return;
            var sel = list.Checked.Select(c => (CacheApp)c.Data).ToList();
            if (sel.Count == 0) { st.Text = "Marca al menos un programa."; return; }
            if (MessageBox.Show(this, "Descargará " + sel.Count + " instaladores (necesita internet):\n\n" + string.Join("\n", sel.Take(14).Select(a => "  • " + a.Name).ToArray()) + "\n\n¿Continuar?", "Descargar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            busy = true; bUpdate.Enabled = false; bCheck.Enabled = false; logBox.Clear(); logHost.Visible = true;

            var th = Brand.Work(this, delegate ()
            {
                AppCache.EnsureDirectory();
                int ok = 0, i = 0;
                foreach (var a in sel)
                {
                    i++; UI(delegate { st.Text = "Descargando " + a.Name + " (" + i + "/" + sel.Count + ")…"; }); L("▶ " + a.Name);
                    Brand.Percent(this, (i - 1) * 100 / sel.Count); Brand.Status(this, "Descargando " + a.Name + " (" + i + " de " + sel.Count + ")");

                    // Intenta descargar con winget
                    var cache = AppCache.CacheDir;
                    int rc = Sys.Run("winget.exe", "download --id " + a.Id + " -e --output-file " + Path.Combine(cache, a.Id + ".exe") + " --accept-package-agreements --accept-source-agreements",
                        delegate (string s) { if (s.Trim().Length > 3 && !s.Trim().StartsWith("-")) L("   " + s); }, 1800000, false);

                    if (rc == 0 || rc == unchecked((int)0x8A150061)) { ok++; L("   ✔ descargado"); } else L("   ✖ código " + rc + " (verifica que winget esté instalado)");
                }
                L(""); L("Terminado: " + ok + " de " + sel.Count + " descargados.");
                UI(delegate { busy = false; bUpdate.Enabled = true; bCheck.Enabled = true; st.Text = "Terminado"; LoadApps(); });
            });
            th.IsBackground = true; th.Start();
        }

        static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024) + " KB";
            if (bytes < 1024 * 1024 * 1024) return (bytes / (1024 * 1024)) + " MB";
            return (bytes / (1024 * 1024 * 1024)) + " GB";
        }

        // Lista de apps del Kit (debe coincidir con PostFormatForm.Apps)
        static List<CacheApp> GetKitApps()
        {
            return new List<CacheApp> {
                new CacheApp("Google Chrome", "Google.Chrome"), new CacheApp("Brave", "BraveSoftware.BraveBrowser"),
                new CacheApp("7-Zip", "7zip.7zip"), new CacheApp("WinRAR", "RARLab.WinRAR"),
                new CacheApp("VLC media player", "VideoLAN.VLC"), new CacheApp("PotPlayer", "Daum.PotPlayer"),
                new CacheApp("AIMP", "AIMP.AIMP"),
                new CacheApp("Sumatra PDF", "SumatraPDF.SumatraPDF"), new CacheApp("ImageGlass", "ImageGlass.ImageGlass"),
                new CacheApp("Notepad++", "Notepad++.Notepad++"),
                new CacheApp("RustDesk", "RustDesk.RustDesk"),
                new CacheApp("Zoom", "Zoom.Zoom"),
                new CacheApp("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo"),
                new CacheApp("Java (Runtime)", "Oracle.JavaRuntimeEnvironment"),
                new CacheApp("K-Lite Codec Pack", "CodecGuide.KLiteCodecPackFull"),
                new CacheApp("EqualizerAPO", "MoogBall.EqualizerAPO"),
                new CacheApp("Peace (GUI EqualizerAPO)", "Zaros.Peace"),
                new CacheApp(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8"),
                new CacheApp("Microsoft Edge Webview2", "Microsoft.EdgeWebView2Runtime"),
                new CacheApp("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64"),
                new CacheApp("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86")
            };
        }
    }
}
