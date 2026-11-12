using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ LIMPIADOR DE WINDOWS (tarjetas)
    class CleanerForm : ToolBase
    {
        CardList list; SummaryStrip strip; Label st; Button bScan, bClean, bAll; volatile bool busy; List<CleanCat> cats;

        static string GlyphFor(CleanCat c)
        {
            if (c.Recycle) return "";                                                   // papelera
            if (c.Name.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0 || c.Name.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 || c.Name.IndexOf("Firefox", StringComparison.OrdinalIgnoreCase) >= 0) return "";     // globo
            if (c.Name.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || c.Name.IndexOf("distribuci", StringComparison.OrdinalIgnoreCase) >= 0) return "";                                                            // sincronizar
            if (c.Name.IndexOf("Registros", StringComparison.OrdinalIgnoreCase) >= 0 || c.Name.IndexOf("errores", StringComparison.OrdinalIgnoreCase) >= 0) return "";                                                              // documento
            return "";                                                                  // carpeta
        }

        public CleanerForm() : base("Limpiador de Windows", "Libera espacio: temporales, cachés, papelera y registros. Marca lo que quieras limpiar", 1180, 720)
        {
            cats = CleanerCore.Categories();
            strip = new SummaryStrip(Sc); strip.Set("…", "midiendo lo que se puede limpiar", "", Brand.Green);
            list = new CardList(Sc);
            foreach (var c in cats)
            {
                var card = list.Add(c.Name, c.Note, GlyphFor(c), c, c.Default); card.SetRight("…", 0);
                if (!c.Default) card.SetBadge("Opcional", 0);
                card.CheckedChanged += delegate { UpdateTotal(); };
            }
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bScan = Btn("Analizar de nuevo", false, 150); bAll = Btn("Desmarcar todo", false, 130); bClean = Btn("Limpiar lo marcado", true, 170);
            var bCm = Btn("Liberador de Windows", false, 170);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bScan, bAll, bClean, bCm, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bClean, bCm, bAll, bScan }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, strip); place();
            bScan.Click += delegate { Scan(); };
            bAll.Click += delegate { bool any = list.Checked.Any(); foreach (var c in list.Cards) c.Checked = !any; bAll.Text = any ? "Marcar todo" : "Desmarcar todo"; };
            bCm.Click += delegate { try { Process.Start("cleanmgr.exe"); } catch { } };
            bClean.Click += delegate { Clean(); };
            Shown += delegate { Scan(); };
        }

        void UpdateTotal()
        {
            long sel = list.Checked.Sum(c => ((CleanCat)c.Data).Size), all = list.Cards.Sum(c => ((CleanCat)c.Data).Size); int n = list.Checked.Count();
            strip.Set(Sys.Fmt(sel), n == 0 ? "nada marcado para limpiar" : "se liberarían al limpiar lo marcado", n + " de " + cats.Count + " categorías marcadas  ·  en total se podrían liberar " + Sys.Fmt(all) + "  ·  los archivos en uso se omiten", sel > 0 ? Brand.Green : Brand.Muted);
            bAll.Text = n > 0 ? "Desmarcar todo" : "Marcar todo";
        }

        void Scan()
        {
            if (busy) return; busy = true; bScan.Enabled = bClean.Enabled = false; st.Text = "Analizando…";
            var th = Brand.Work(this, delegate ()
            {
                var todos = list.Cards.ToList(); int hecho = 0;
                Brand.Percent(this, 0);
                foreach (var card in todos)
                {
                    var c = (CleanCat)card.Data; Brand.Status(this, "Analizando: " + c.Name); CleanerCore.Measure(c); Brand.Percent(this, ++hecho * 100 / todos.Count);
                    UI(delegate { card.SetRight(c.Size > 0 ? Sys.Fmt(c.Size) : "0 KB", c.Size > 1073741824L ? 2 : 0); card.Sub = c.Note + (c.Files > 0 ? "  ·  " + c.Files.ToString("N0") + " archivos" : ""); UpdateTotal(); });
                }
                UI(delegate { busy = false; bScan.Enabled = bClean.Enabled = true; st.Text = "Análisis terminado"; UpdateTotal(); });
            });
            th.IsBackground = true; th.Start();
        }

        void Clean()
        {
            if (busy) return;
            var sel = list.Checked.Select(c => (CleanCat)c.Data).ToList();
            if (sel.Count == 0) { st.Text = "Marca al menos una categoría para limpiar."; return; }
            if (MessageBox.Show(this, "Se borrarán los archivos de:\n\n" + string.Join("\n", sel.Select(c => "  • " + c.Name).ToArray()) + "\n\nLos archivos en uso se omiten. ¿Continuar?", "Limpiar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bScan.Enabled = bClean.Enabled = false; st.Text = "Limpiando…";
            var th = Brand.Work(this, delegate ()
            {
                long freed = 0;
                int hecho = 0; Brand.Percent(this, 0);
                foreach (var c in sel) { UI(delegate { st.Text = "Limpiando: " + c.Name + "…"; }); Brand.Status(this, "Limpiando: " + c.Name); freed += CleanerCore.Clean(c, null); Brand.Percent(this, ++hecho * 100 / sel.Count); }
                UI(delegate { busy = false; bScan.Enabled = bClean.Enabled = true; st.Text = "Liberado: " + Sys.Fmt(freed); Scan(); });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ QUITAR BLOATWARE (tarjetas)
    class BloatForm : ToolBase
    {
        CardList list; SummaryStrip strip; Label st; Button bGo, bReco, bNone, bRef; volatile bool busy;

        // Apps que casi nadie quiere en un equipo de trabajo (con * = cualquier texto). Nunca se marcan Store, Calculadora, Fotos, Terminal...
        static readonly string[] Reco = {
            "Microsoft.Xbox*", "Microsoft.GamingApp", "Microsoft.MicrosoftSolitaireCollection", "*king.com*", "*CandyCrush*", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingFinance", "Microsoft.BingSports",
            "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.Messaging", "Microsoft.Microsoft3DViewer", "Microsoft.MixedReality.Portal", "Microsoft.OneConnect", "Microsoft.People", "Microsoft.Print3D",
            "Microsoft.SkypeApp", "Microsoft.WindowsFeedbackHub", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "Microsoft.549981C3F5F10", "Microsoft.MicrosoftOfficeHub", "Clipchamp.Clipchamp", "MicrosoftTeams",
            "Microsoft.YourPhone", "*TikTok*", "*Disney*", "*Spotify*", "*Facebook*", "*Instagram*", "*Netflix*", "*AmazonPrimeVideo*", "*LinkedIn*", "*McAfee*", "*Twitter*", "*Hulu*", "*Roblox*", "*Duolingo*", "*PicsArt*", "*Flipboard*", "*Dropbox*" };

        // Nombres con los que las conoce el usuario (el identificador del paquete no dice nada)
        static readonly Dictionary<string, string> Friendly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "Microsoft.BingNews", "Noticias" }, { "Microsoft.BingWeather", "El Tiempo" }, { "Microsoft.BingFinance", "Finanzas" }, { "Microsoft.BingSports", "Deportes" },
            { "Microsoft.GetHelp", "Obtener ayuda" }, { "Microsoft.Getstarted", "Consejos" }, { "Microsoft.MicrosoftSolitaireCollection", "Solitario" }, { "Microsoft.MixedReality.Portal", "Portal de realidad mixta" },
            { "Microsoft.People", "Contactos (Personas)" }, { "Microsoft.SkypeApp", "Skype" }, { "Microsoft.WindowsFeedbackHub", "Centro de opiniones" }, { "Microsoft.ZuneMusic", "Groove Música" },
            { "Microsoft.ZuneVideo", "Películas y TV" }, { "Microsoft.MicrosoftOfficeHub", "Office (acceso directo)" }, { "Microsoft.YourPhone", "Enlace con el móvil" }, { "Microsoft.GamingApp", "Xbox" },
            { "Microsoft.549981C3F5F10", "Cortana" }, { "Clipchamp.Clipchamp", "Clipchamp (editor de video)" }, { "MicrosoftTeams", "Microsoft Teams (personal)" }, { "Microsoft.Microsoft3DViewer", "Visor 3D" },
            { "Microsoft.Print3D", "Imprimir en 3D" }, { "Microsoft.OneConnect", "Planes móviles" }, { "Microsoft.Messaging", "Mensajería" }, { "Microsoft.WindowsStore", "Microsoft Store" },
            { "Microsoft.WindowsCalculator", "Calculadora" }, { "Microsoft.Windows.Photos", "Fotos" }, { "Microsoft.WindowsTerminal", "Terminal de Windows" }, { "Microsoft.Paint", "Paint" },
            { "Microsoft.WindowsNotepad", "Bloc de notas" }, { "Microsoft.ScreenSketch", "Recortes" }, { "Microsoft.WindowsMaps", "Mapas" }, { "Microsoft.WindowsAlarms", "Alarmas y reloj" },
            { "Microsoft.WindowsCamera", "Cámara" }, { "Microsoft.windowscommunicationsapps", "Correo y Calendario" }, { "Microsoft.MicrosoftStickyNotes", "Notas rápidas" }, { "Microsoft.Todos", "Microsoft To Do" },
            { "Microsoft.OutlookForWindows", "Outlook (nuevo)" }, { "Microsoft.PowerAutomateDesktop", "Power Automate" }, { "Microsoft.MicrosoftEdge.Stable", "Microsoft Edge" }, { "MicrosoftCorporationII.QuickAssist", "Asistencia rápida" } };

        static string Nice(string name)
        {
            string f; if (Friendly.TryGetValue(name, out f)) return f;
            string n = Regex.Replace(name, @"^(Microsoft\.|MicrosoftCorporationII\.|Windows\.)", "");
            if (n.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase)) return "Xbox: " + Regex.Replace(n.Substring(4).Trim('.', ' '), "(?<=[a-z])(?=[A-Z])", " ");
            return Regex.Replace(n, "(?<=[a-z])(?=[A-Z])|\\.", " ").Trim();
        }

        public BloatForm() : base("Quitar bloatware", "Desinstala apps de la Microsoft Store que vienen de fábrica. Las «Recomendadas» suelen sobrar en un equipo de trabajo", 1180, 720)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "leyendo las apps instaladas", "", Brand.Green);
            list = new CardList(Sc);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Quitar las marcadas", true, 170); bReco = Btn("Marcar recomendadas", false, 170); bNone = Btn("Desmarcar todo", false, 130); bRef = Btn("Actualizar", false, 100);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bReco, bNone, bRef, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bReco, bNone, bRef }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, strip); place();
            bRef.Click += delegate { LoadList(); };
            bReco.Click += delegate { foreach (var c in list.Cards) c.Checked = IsReco(((string[])c.Data)[1]); };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bGo.Click += delegate { Remove(); };
            Shown += delegate { LoadList(); };
        }

        static bool IsReco(string name)
        {
            foreach (string p in Reco) if (Regex.IsMatch(name, "^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase)) return true;
            return false;
        }

        void Count()
        {
            int n = list.Checked.Count(), total = list.Cards.Count(), reco = list.Cards.Count(c => IsReco(((string[])c.Data)[1]));
            strip.Set(n.ToString(), n == 1 ? "app marcada para quitar" : "apps marcadas para quitar", total + " apps quitables  ·  " + reco + " recomendadas  ·  se quitan para todos los usuarios", n > 0 ? Brand.Green : Brand.Muted);
            if (!busy) st.Text = "Marca las que quieras quitar y pulsa «Quitar las marcadas».";
        }

        void LoadList()
        {
            if (busy) return; st.Text = "Leyendo las apps instaladas…"; list.Clear(); bGo.Enabled = bRef.Enabled = false; strip.Set("…", "leyendo las apps instaladas", "esto tarda unos segundos", Brand.Green);
            var th = Brand.Work(this, delegate ()
            {
                string e; string o = Ps.Out("Get-AppxPackage -AllUsers | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | Select-Object Name,PackageFullName,Publisher,Version | ConvertTo-Csv -NoTypeInformation", 180000, out e);
                var recs = Csv.Records(o); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var rows = new List<string[]>();
                foreach (var r in recs.OrderBy(x => x["Name"], StringComparer.OrdinalIgnoreCase))
                {
                    if (!seen.Add(r["Name"])) continue;
                    string pub = (Regex.Match(r["Publisher"], @"CN=([^,]+)").Success ? Regex.Match(r["Publisher"], @"CN=([^,]+)").Groups[1].Value : r["Publisher"]).Trim().Trim('"');
                    if (Regex.IsMatch(pub, @"^[0-9A-Fa-f\-]{20,}$")) pub = "";                          // editores identificados solo por un código: no aportan nada
                    rows.Add(new[] { r["PackageFullName"], r["Name"], pub, r["Version"] });
                }
                UI(delegate
                {
                    list.SuspendLayout();
                    var reco = rows.Where(r => IsReco(r[1])).ToList(); var rest = rows.Where(r => !IsReco(r[1])).ToList();
                    Action<List<string[]>, bool> add = delegate (List<string[]> src, bool isReco)
                    {
                        foreach (var r in src)
                        {
                            var c = list.Add(Nice(r[1]), r[1] + (r[2].Length > 0 ? "  ·  " + r[2] : "") + "  ·  v" + r[3], "", r, isReco);
                            if (isReco) c.SetBadge("Recomendada", 2);
                            c.CheckedChanged += delegate { Count(); };
                        }
                    };
                    if (reco.Count > 0) { list.Header("Recomendadas para quitar (" + reco.Count + ")"); add(reco, true); }
                    if (rest.Count > 0) { list.Header("Otras apps (" + rest.Count + ")"); add(rest, false); }
                    if (rows.Count == 0) list.Note("No se pudo leer la lista" + (e != "" ? ": " + e : "") + ".");
                    list.ResumeLayout(); list.Fit(); list.AutoScrollPosition = new Point(0, 0);
                    bGo.Enabled = bRef.Enabled = true; Count();
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Remove()
        {
            var names = list.Checked.Select(c => ((string[])c.Data)[1]).ToList();
            if (names.Count == 0) { st.Text = "No hay apps marcadas."; return; }
            if (MessageBox.Show(this, "Se desinstalarán " + names.Count + " apps para todos los usuarios y no volverán a instalarse con las cuentas nuevas.\n\n" + string.Join("\n", names.Take(12).Select(Nice).ToArray()) + (names.Count > 12 ? "\n…" : "") + "\n\n¿Continuar?",
                "Quitar bloatware", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = bRef.Enabled = bReco.Enabled = bNone.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                int ok = 0, n = 0;
                foreach (string name in names)
                {
                    n++; string nm = Nice(name); UI(delegate { st.Text = "Quitando " + n + " de " + names.Count + ": " + nm + " …"; });
                    Brand.Percent(this, (n - 1) * 100 / names.Count); Brand.Status(this, "Quitando " + nm + " (" + n + " de " + names.Count + ")");
                    string e;
                    Ps.Out("Get-AppxPackage -AllUsers -Name '" + Ps.Q(name) + "' | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; " +
                           "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq '" + Ps.Q(name) + "' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null", 300000, out e);
                    string left = Ps.Out("(Get-AppxPackage -AllUsers -Name '" + Ps.Q(name) + "' | Measure-Object).Count").Trim();
                    if (left == "0") ok++;
                }
                UI(delegate
                {
                    busy = false; bReco.Enabled = bNone.Enabled = true;
                    MessageBox.Show(this, ok + " de " + names.Count + " apps quitadas." + (ok < names.Count ? "\nLas demás no se dejaron quitar (las protege Windows o están en uso)." : ""), "Quitar bloatware");
                    LoadList();
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ KIT POST-FORMATEO (tarjetas, winget)
    class PostFormatForm : ToolBase
    {
        class App { public string Name, Id, Hint, Info; public bool Def; public App(string n, string i, bool d, string hint, string info) { Name = n; Id = i; Def = d; Hint = hint; Info = info; } }
        static readonly App[] Apps = {
            new App("Google Chrome", "Google.Chrome", true, "Google Chrome", "Navegador"), new App("Brave", "BraveSoftware.BraveBrowser", true, "Brave", "Navegador privado"),
            new App("7-Zip", "7zip.7zip", true, "7-Zip", "Abre y crea archivos comprimidos (zip, rar, 7z)"), new App("WinRAR", "RARLab.WinRAR", true, "WinRAR", "Comprimidos (rar, zip)"),
            new App("VLC media player", "VideoLAN.VLC", true, "VLC media player", "Reproduce casi cualquier video o audio"), new App("PotPlayer", "Daum.PotPlayer", false, "PotPlayer", "Reproductor de video potente"),
            new App("AIMP", "AIMP.AIMP", false, "AIMP", "Reproductor de música versátil"),
            new App("Sumatra PDF", "SumatraPDF.SumatraPDF", true, "Sumatra PDF", "Lector de PDF ligero"), new App("ImageGlass", "ImageGlass.ImageGlass", false, "ImageGlass", "Visor de imágenes moderno"),
            new App("Notepad++", "Notepad++.Notepad++", false, "Notepad++", "Editor de texto y código"),
            new App("RustDesk", "RustDesk.RustDesk", true, "RustDesk", "Escritorio remoto"),
            new App("Zoom", "Zoom.Zoom", true, "Zoom", "Videollamadas"),
            new App("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", true, "CrystalDiskInfo", "Estado de los discos"),
            new App("Java (Runtime)", "Oracle.JavaRuntimeEnvironment", true, "Java", "Necesario para algunos programas antiguos"),
            new App("K-Lite Codec Pack", "CodecGuide.KLiteCodecPackFull", false, "K-Lite Codec Pack", "Codecs para video y audio"),
            new App("EqualizerAPO", "MoogBall.EqualizerAPO", false, "EqualizerAPO", "Ecualizador de audio avanzado"),
            new App("Peace (GUI EqualizerAPO)", "Zaros.Peace", false, "Peace", "Interfaz gráfica para EqualizerAPO"),
            new App(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", true, "Desktop Runtime - 8", "Necesario para programas modernos de Windows"),
            new App("Microsoft Edge Webview2", "Microsoft.EdgeWebView2Runtime", true, "Edge Webview2", "Componente para aplicaciones modernas"),
            new App("Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", true, "Visual C++ 2015-2022 Redistributable (x64)", "Librería que piden muchos programas y juegos"),
            new App("Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", true, "Visual C++ 2015-2022 Redistributable (x86)", "Librería que piden muchos programas de 32 bits") };

        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo; volatile bool busy;

        public PostFormatForm() : base("Kit post-formateo", "Instala programas básicos en lote con winget. Los marcados «Recomendado» son los de un equipo recién formateado", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "comprobando lo que ya está instalado", "", Brand.Green);
            list = new CardList(Sc) { MaxColumns = 3, MinCardWidth = 280 };
            foreach (var a in Apps) { var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, a.Def); if (a.Def) c.SetBadge("Recomendado", 1); c.CheckedChanged += delegate { Count(); }; }
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(170), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);      // el registro solo aparece al instalar
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Instalar lo marcado", true, 180); var bNone = Btn("Desmarcar todo", false, 130); var bDef = Btn("Marcar recomendados", false, 170);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bNone, bDef, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bNone, bDef }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bGo.Click += delegate { Go(); };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bDef.Click += delegate { foreach (var c in list.Cards) c.Checked = ((App)c.Data).Def && c.RightText != "Instalado"; };
            Shown += delegate { Detect(); };
        }

        public static bool HasWinget()
        {
            string o = Sys.Out("cmd.exe", "/c where winget", 15000); return o.ToLower().Contains("winget.exe");
        }

        // Detecta qué está instalado y agrupa: disponibles arriba, instalados abajo
        void Detect()
        {
            st.Text = "Comprobando lo que ya está instalado…";
            var th = Brand.Work(this, delegate ()
            {
                bool w = HasWinget(); var progs = new List<string>(); try { progs = ProgCore.List(true).Select(p => p.Name).ToList(); } catch { }
                UI(delegate
                {
                    // Separa instalados de no instalados
                    var available = new List<App>(); var installed = new List<App>();
                    foreach (var a in Apps)
                    {
                        if (progs.Any(p => p.IndexOf(a.Hint, StringComparison.OrdinalIgnoreCase) >= 0)) installed.Add(a);
                        else available.Add(a);
                    }

                    // Reconstruye la lista: disponibles primero, luego instalados
                    list.SuspendLayout();
                    list.Controls.Clear();

                    foreach (var a in available)
                    {
                        var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, a.Def);
                        if (a.Def) c.SetBadge("Recomendado", 1);
                        c.CheckedChanged += delegate { Count(); };
                    }

                    if (installed.Count > 0)
                    {
                        list.Header("Ya instalado");
                        foreach (var a in installed)
                        {
                            var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, false);
                            c.SetRight("✔ Instalado", 2);
                            c.Enabled = false;
                        }
                    }

                    list.ResumeLayout();
                    st.Text = w ? "winget disponible" : "winget NO está instalado (Windows 10/11 recientes lo traen: instala «Instalador de aplicación» desde Microsoft Store)";
                    Count();
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Count()
        {
            int n = list.Checked.Count(), inst = list.Cards.Count(c => c.RightText == "Instalado");
            strip.Set(n.ToString(), n == 1 ? "programa para instalar" : "programas para instalar", inst + " ya instalados  ·  necesita internet  ·  se instalan uno tras otro, sin preguntas", n > 0 ? Brand.Green : Brand.Muted);
        }

        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void Go()
        {
            if (busy) return; var sel = list.Checked.Select(c => (App)c.Data).ToList(); if (sel.Count == 0) { st.Text = "Marca al menos un programa."; return; }
            if (MessageBox.Show(this, "Se instalarán " + sel.Count + " programas:\n\n" + string.Join("\n", sel.Take(14).Select(a => "  • " + a.Name).ToArray()) + "\n\n(usa internet si está disponible, o caché local)", "Instalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true;
            var th = Brand.Work(this, delegate ()
            {
                bool hasWinget = HasWinget(); int ok = 0, i = 0;
                AppCache.EnsureDirectory();
                foreach (var a in sel)
                {
                    i++; UI(delegate { st.Text = "Instalando " + a.Name + " (" + i + "/" + sel.Count + ")…"; }); L("▶ " + a.Name);
                    Brand.Percent(this, (i - 1) * 100 / sel.Count); Brand.Status(this, "Instalando " + a.Name + " (" + i + " de " + sel.Count + ")");

                    // Intenta instalar con winget primero
                    int rc = -1;
                    if (hasWinget) { rc = Sys.Run("winget.exe", "install --id " + a.Id + " -e --silent --accept-package-agreements --accept-source-agreements", delegate (string s) { if (s.Trim().Length > 3 && !s.Trim().StartsWith("-") && !s.Contains("█")) L("   " + s); }, 1800000, false); }

                    if (rc == 0 || rc == unchecked((int)0x8A150061)) { ok++; L("   ✔ instalado (desde internet)"); }
                    else
                    {
                        // Si falló, intenta desde caché
                        string cached = AppCache.GetPath(a.Id);
                        if (cached != null)
                        {
                            rc = Sys.Run(cached, "", delegate (string s) { if (s.Trim().Length > 3) L("   " + s); }, 1800000, false);
                            if (rc == 0 || rc == 3010) { ok++; L("   ✔ instalado (desde caché local)"); } else L("   ✖ error en caché (código " + rc + ")");
                        }
                        else L("   ✖ winget indisponible y sin caché local");
                    }
                }
                L(""); L("Terminado: " + ok + " de " + sel.Count + " instalados.");
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado"; Detect(); });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
