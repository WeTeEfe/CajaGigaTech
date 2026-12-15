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
                    var c = (CleanCat)card.Data; Brand.Plain(this, true); CleanerCore.Measure(c); Brand.Percent(this, ++hecho * 100 / todos.Count);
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
            if (GigaBox.Show(this, "Se borrarán los archivos de:\n\n" + string.Join("\n", sel.Select(c => "  • " + c.Name).ToArray()) + "\n\nLos archivos en uso se omiten. ¿Continuar?", "Limpiar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bScan.Enabled = bClean.Enabled = false; st.Text = "Limpiando…";
            var th = Brand.Work(this, delegate ()
            {
                long freed = 0;
                int hecho = 0; Brand.Percent(this, 0);
                foreach (var c in sel) { UI(delegate { st.Text = "Limpiando: " + c.Name + "…"; }); Brand.Plain(this, true); freed += CleanerCore.Clean(c, null); Brand.Percent(this, ++hecho * 100 / sel.Count); }
                Brand.Done(this, "Limpieza terminada", "Se liberaron " + Sys.Fmt(freed) + " en " + sel.Count + (sel.Count == 1 ? " categoría." : " categorías.") + "\nLos archivos que estaban en uso se dejaron.", true);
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
        // Spotify y WhatsApp no van aquí: el Kit post-formateo los instala como recomendados.
        static readonly string[] Reco = {
            "Microsoft.Xbox*", "Microsoft.GamingApp", "Microsoft.MicrosoftSolitaireCollection", "*king.com*", "*CandyCrush*", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingFinance", "Microsoft.BingSports",
            "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.Messaging", "Microsoft.Microsoft3DViewer", "Microsoft.MixedReality.Portal", "Microsoft.OneConnect", "Microsoft.People", "Microsoft.Print3D",
            "Microsoft.SkypeApp", "Microsoft.WindowsFeedbackHub", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "Microsoft.549981C3F5F10", "Microsoft.MicrosoftOfficeHub", "Clipchamp.Clipchamp", "MicrosoftTeams",
            "Microsoft.YourPhone", "*TikTok*", "*Disney*","*Facebook*", "*Instagram*", "*Netflix*", "*AmazonPrimeVideo*", "*LinkedIn*", "*McAfee*", "*Twitter*", "*Hulu*", "*Roblox*", "*Duolingo*", "*PicsArt*", "*Flipboard*", "*Dropbox*" };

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
            list = new CardList(Sc) { MinCardWidth = 260, MaxColumns = 4 };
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
                string e; string o = Ps.Out("Get-AppxPackage -AllUsers | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' -and ($null -eq $_.PackageUserInformation -or @($_.PackageUserInformation).Count -eq 0 -or @($_.PackageUserInformation | Where-Object { \"$($_.InstallState)\" -eq 'Installed' }).Count -gt 0) } | Select-Object Name,PackageFullName,Publisher,Version | ConvertTo-Csv -NoTypeInformation", 180000, out e);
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
            if (GigaBox.Show(this, "Se desinstalarán " + names.Count + " apps para todos los usuarios y no volverán a instalarse con las cuentas nuevas.\n\n" + string.Join("\n", names.Take(12).Select(Nice).ToArray()) + (names.Count > 12 ? "\n…" : "") + "\n\n¿Continuar?",
                "Quitar bloatware", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = bRef.Enabled = bReco.Enabled = bNone.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                int ok = 0, n = 0; var fail = new List<string>(); var others = new List<string>();
                foreach (string name in names)
                {
                    n++; string nm = Nice(name); UI(delegate { st.Text = "Quitando " + n + " de " + names.Count + ": " + nm + " …"; });
                    Brand.Percent(this, (n - 1) * 100 / names.Count); Brand.Plain(this, true);
                    // Cada paquete por su nombre completo: primero para todos los usuarios y, si Windows no deja, al menos para este.
                    // Luego se quita el aprovisionado (para que no vuelva en cuentas nuevas) y se revisa dónde sigue INSTALADO de verdad:
                    // un paquete «Staged» o de una cuenta ya borrada no cuenta como instalado (antes eso hacía decir «0 de 12»).
                    string q = Ps.Q(name), e;
                    string o = Ps.Out("$n='" + q + "'; $err='';" +
                        "foreach($x in @(Get-AppxPackage -AllUsers -Name $n)){ try { Remove-AppxPackage -Package $x.PackageFullName -AllUsers -ErrorAction Stop } catch { try { Remove-AppxPackage -Package $x.PackageFullName -ErrorAction Stop } catch { $err=$_.Exception.Message } } };" +
                        "foreach($x in @(Get-AppxPackage -Name $n)){ try { Remove-AppxPackage -Package $x.PackageFullName -ErrorAction Stop } catch { $err=$_.Exception.Message } };" +
                        "Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $n } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null;" +
                        "$yo=[bool](Get-AppxPackage -Name $n);" +
                        "$otros=@(Get-AppxPackage -AllUsers -Name $n | ForEach-Object { $_.PackageUserInformation } | Where-Object { \"$($_.InstallState)\" -eq 'Installed' } | ForEach-Object { $u=\"$($_.UserSecurityId.Username)\"; if(-not $u){ $u=\"$($_.UserSecurityId.Sid)\" }; ($u -split '\\\\')[-1] } | Where-Object { $_ -and $_ -ne $env:USERNAME } | Sort-Object -Unique) -join ', ';" +
                        "'RES|' + $yo + '|' + $otros + '|' + ($err -replace '[\\r\\n|]+',' ')", 300000, out e);
                    var m = Regex.Match(o, @"RES\|(\w+)\|([^|\r\n]*)\|([^\r\n]*)");
                    if (m.Success && m.Groups[1].Value.Equals("False", StringComparison.OrdinalIgnoreCase))
                    {
                        ok++; if (m.Groups[2].Value.Trim().Length > 0) others.Add(nm + " (sigue en: " + m.Groups[2].Value.Trim() + ")");
                    }
                    else
                    {
                        string why = m.Success ? m.Groups[3].Value.Trim() : e.Trim();
                        if (why.Length > 140) why = why.Substring(0, 140) + "…";
                        fail.Add(nm + (why.Length > 0 ? ": " + why : ""));
                    }
                }
                UI(delegate
                {
                    busy = false; bReco.Enabled = bNone.Enabled = true;
                    string msg = ok + " de " + names.Count + " apps quitadas.";
                    if (fail.Count > 0) msg += "\n\nNo se pudieron quitar:\n" + string.Join("\n", fail.Take(8).ToArray()) + (fail.Count > 8 ? "\n…" : "");
                    if (others.Count > 0) msg += "\n\nQuitadas de esta cuenta, pero siguen en otras cuentas del equipo:\n" + string.Join("\n", others.Take(8).ToArray()) + (others.Count > 8 ? "\n…" : "");
                    Brand.Done(this, fail.Count == 0 ? "Bloatware quitado" : "Bloatware quitado, con avisos", msg, fail.Count == 0);
                    LoadList();
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // Barra de carga grande del Kit: porcentaje enorme, qué programa se instala y avance suave (entre programas "avanza sola" hacia el siguiente tramo)
    class BigBar : Control
    {
        double val, target, ceil; string title = "", sub = ""; readonly System.Windows.Forms.Timer t; readonly Func<int, int> sc;
        public BigBar(Func<int, int> sc)
        {
            this.sc = sc; Height = sc(64); Dock = DockStyle.Bottom; Visible = false;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            t = new System.Windows.Forms.Timer { Interval = 40 };
            t.Tick += delegate
            {
                double before = val;
                if (val < target) val += Math.Max((target - val) * 0.25, 0.002);
                else if (val < ceil - 0.004) val += (ceil - val) * 0.004;      // avanza despacio dentro del programa actual
                if (val > target && val > ceil) val = ceil;
                if (val > 1) val = 1;
                // solo se redibuja si cambió algo visible (el píxel del relleno o el porcentaje): sin parpadeo ni temblor en reposo
                if (Width > 0 && ((int)(Width * val) != (int)(Width * before) || (int)(val * 100) != (int)(before * 100))) Invalidate();
            };
        }
        public void Start() { val = target = ceil = 0; title = "Preparando…"; sub = ""; Visible = true; t.Start(); Invalidate(); }
        // from..to = tramo (0-1) que ocupa el programa actual
        public void Step(double from, double to, string ttl, string s) { target = from; ceil = to; title = ttl; sub = s; Invalidate(); }
        public void Finish(string ttl, string s) { target = ceil = 1; title = ttl; sub = s; Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing && t != null) t.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Brand.Bg);
            var r = new Rectangle(sc(12), sc(6), Width - sc(24), Height - sc(12)); if (r.Width < 20) return;
            int rad = r.Height / 2;
            Func<Rectangle, System.Drawing.Drawing2D.GraphicsPath> pill = delegate (Rectangle q)
            {
                var p = new System.Drawing.Drawing2D.GraphicsPath(); int d = Math.Min(rad * 2, q.Height);
                p.AddArc(q.X, q.Y, d, d, 90, 180); p.AddArc(q.Right - d, q.Y, d, d, 270, 180); p.CloseFigure(); return p;
            };
            using (var p = pill(r)) using (var b = new SolidBrush(Color.FromArgb(52, 58, 54))) g.FillPath(b, p);
            int fw = (int)(r.Width * Math.Min(1.0, val));
            if (fw > 4)
            {
                var fr = new Rectangle(r.X, r.Y, fw, r.Height);
                using (var p = pill(fr)) using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(fr, Color.FromArgb(150, 220, 30), Brand.Lima, 90f)) g.FillPath(b, p);
            }
            string pct = (int)(Math.Min(1.0, val) * 100) + " %";
            using (var fb = new Font("Segoe UI Semibold", 15f)) using (var ft = new Font("Segoe UI Semibold", 10f)) using (var fs = new Font("Segoe UI", 8.5f))
            {
                var sf = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                float pw = (float)Math.Ceiling(g.MeasureString("100 %", fb).Width);     // ancho fijo: el porcentaje no se mueve al cambiar de dígitos
                var rp = new RectangleF((float)Math.Round(r.Right - pw - rad * 0.6f), r.Y, pw + 4, r.Height);
                var sfr = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                var rt = new RectangleF((float)Math.Round(r.X + rad * 0.7f), r.Y + 2, Math.Max(10, rp.X - r.X - rad), r.Height * 0.55f);
                var rs = new RectangleF(r.X + rad * 0.7f, r.Y + r.Height * 0.52f, rt.Width, r.Height * 0.40f);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (int pass = 0; pass < 2; pass++)
                {
                    if (pass == 1) { if (fw <= 4) break; g.SetClip(new Rectangle(r.X, r.Y, fw, r.Height)); }
                    Color c1 = pass == 0 ? Color.White : Color.FromArgb(25, 40, 10), c2 = pass == 0 ? Color.FromArgb(205, 212, 207) : Color.FromArgb(45, 70, 15);
                    using (var b = new SolidBrush(c1)) { g.DrawString(pct, fb, b, rp, sfr); g.DrawString(title, ft, b, rt, sf); }
                    using (var b = new SolidBrush(c2)) g.DrawString(sub, fs, b, rs, sf);
                    if (pass == 1) g.ResetClip();
                }
            }
        }
    }

    // ============================================================ KIT POST-FORMATEO (tarjetas, winget)
    class PostFormatForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo, bNone, bDef, bPause, bSkip, bStop; volatile bool busy; BigBar big; Action relayout;
        void Relayout() { if (relayout != null) relayout(); }

        public PostFormatForm() : base("Kit post-formateo", "Instala programas básicos en lote con winget. Los marcados «Recomendado» son los de un equipo recién formateado", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "comprobando lo que ya está instalado", "", Brand.Green);
            list = new CardList(Sc) { MaxColumns = 3, MinCardWidth = 280 };
            foreach (var a in Kit.Apps) { var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, a.Def); c.Pic = Kit.Logo(a); if (a.Def) c.SetBadge("Recomendado", 1); c.CheckedChanged += delegate { Count(); }; }
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(170), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);      // el registro solo aparece al instalar
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Instalar lo marcado", true, 180); bNone = Btn("Desmarcar todo", false, 130); bDef = Btn("Marcar recomendados", false, 170);
            bPause = Btn("Pausar", false, 110); bSkip = Btn("Saltar este", false, 120); bStop = Btn("Detener", false, 110);
            bPause.Visible = bSkip.Visible = bStop.Visible = false;      // solo aparecen mientras se instala
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bNone, bDef, bPause, bSkip, bStop, st });
            Action place = null; relayout = delegate { place(); };
            place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bNone, bDef, bStop, bSkip, bPause }.Where(q => q.Visible)) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            big = new BigBar(Sc);
            Compose(list, big, logHost, bar, strip); place();
            bGo.Click += delegate { Go(); };
            bPause.Click += delegate
            {
                bool p = !InstallCtl.Paused; InstallCtl.SetPaused(p);
                bPause.Text = p ? "Reanudar" : "Pausar"; st.Text = p ? "En pausa: el instalador actual está detenido hasta que reanudes" : "Instalando…";
                L(p ? "⏸ En pausa" : "▶ Reanudado");
            };
            bSkip.Click += delegate { L("⏭ Saltando el programa actual…"); InstallCtl.Skip(); bPause.Text = "Pausar"; };
            bStop.Click += delegate
            {
                if (GigaBox.Show(this, "Se cancela el programa que se está instalando y no se instala ninguno más.\n\nLos que ya terminaron se quedan instalados.", "Detener", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                L("■ Deteniendo…"); InstallCtl.Stop(); bPause.Text = "Pausar";
            };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bDef.Click += delegate { foreach (var c in list.Cards) if (c.Enabled) c.Checked = ((KitApp)c.Data).Def; };
            Shown += delegate { Detect(); };
        }

        // Detecta qué está instalado y agrupa: disponibles arriba, instalados abajo
        void Detect()
        {
            st.Text = "Comprobando lo que ya está instalado…";
            var th = Brand.Work(this, delegate ()
            {
                bool w = Kit.HasWinget(); var progs = new List<string>(); try { progs = ProgCore.List(true).Select(p => p.Name).ToList(); } catch { }
                UI(delegate
                {
                    var available = new List<KitApp>(); var installed = new List<KitApp>();
                    foreach (var a in Kit.Apps)
                    {
                        if (Kit.IsInstalled(a, progs)) installed.Add(a);
                        else available.Add(a);
                    }

                    list.SuspendLayout();
                    list.Clear();

                    foreach (var a in available)
                    {
                        var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, a.Def); c.Pic = Kit.Logo(a);
                        if (a.Def) c.SetBadge("Recomendado", 1);
                        var ci = Kit.Find(a); if (ci != null) { c.SetRight("en caché", 0); c.Sub = a.Info + "  ·  v" + (ci.Version ?? "?"); }
                        c.CheckedChanged += delegate { Count(); };
                    }

                    if (installed.Count > 0)
                    {
                        list.Header("Ya instalado");
                        foreach (var a in installed)
                        {
                            var c = list.Add(a.Name, a.Info + "  ·  " + a.Id, "", a, false); c.Pic = Kit.Logo(a);
                            c.SetRight("✔ Instalado", 1);
                            c.Enabled = false;
                        }
                    }

                    list.ResumeLayout();
                    st.Text = w ? "winget disponible: se descarga la última versión (y se guarda en la caché)" : "winget no está disponible: se instalará solo lo que haya en la caché";
                    Count();
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Count()
        {
            int n = list.Checked.Count(), inst = list.Cards.Count(c => !c.Enabled);
            strip.Set(n.ToString(), n == 1 ? "programa para instalar" : "programas para instalar", inst + " ya instalados  ·  con internet baja lo último, sin internet usa la caché  ·  uno tras otro, sin preguntas", n > 0 ? Brand.Green : Brand.Muted);
        }

        // Lo que sale en pantalla también queda en KitCache\registro-instalaciones.log (cada instalación se agrega al final con fecha y equipo)
        public static string LogFile { get { return Path.Combine(Kit.CacheDir, "registro-instalaciones.log"); } }
        void L(string s)
        {
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, s + "\r\n", new System.Text.UTF8Encoding(false)); } catch { }
            UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        // Instala los programas uno tras otro (caché, winget, Store o característica de Windows) y devuelve cuántos quedaron instalados.
        // step(n, total, programa) avisa antes de cada uno. Lo usan este Kit y los Perfiles.
        public static int InstallBatch(List<KitApp> sel, Action<string> L, Action<int, int, KitApp> step)
        {
            bool net = Kit.HasInternet(), wg = Kit.HasWinget(); int ok = 0, i = 0;
            if (!net) L("⚠ Sin conexión a internet: se instala solo lo que haya en la caché.");
            // tras formatear, winget suele faltar o no estar registrado todavía: se activa o se instala antes de empezar
            if (!wg && sel.Any(a => a.Winget || a.StorePkg != null)) { wg = Kit.EnsureWinget(L); L(""); }
            Action<string> quiet = delegate (string s) { };
            foreach (var a in sel)
            {
                InstallCtl.NextProgram();
                if (InstallCtl.StopAll) { L("■ Detenido por el usuario: quedan sin instalar los programas siguientes."); break; }
                i++; step(i, sel.Count, a); L("▶ " + a.Name);

                if (a.Own != null)           // programa nuestro incluido en la Caja
                {
                    if (a.Own(L)) ok++;
                    continue;
                }
                if (a.Feature != null)       // característica de Windows: se activa con DISM
                {
                    L("   activando la característica de Windows (la baja Windows Update, puede tardar)…");
                    int fr = Kit.EnableFeature(a, quiet);
                    if (fr == -5) { L("   ⏭ omitido"); continue; }
                    if (Kit.InstallOk(fr)) { ok++; L("   ✔ activado" + (fr != 0 ? " (pide reiniciar)" : "")); }
                    else L("   ✖ no se pudo activar (código " + fr + "). Necesita internet o el DVD/USB de Windows.");
                    continue;
                }
                if (a.StorePkg != null)      // app de la Microsoft Store: sin caché, solo con internet
                {
                    if (!wg) { L("   ✖ sin winget no se puede instalar desde la Microsoft Store"); continue; }
                    L("   instalando desde la Microsoft Store (necesita internet)…");
                    int sr = Kit.InstallStore(a, quiet);
                    if (sr == -5) { L("   ⏭ omitido"); continue; }
                    if (sr == 0 || sr == unchecked((int)0x8A150061) || Kit.StoreInstalled(a.StorePkg)) { ok++; L("   ✔ instalado (lo encuentras en el menú Inicio; se actualiza solo desde la Store)"); }
                    else L("   ✖ no se pudo instalar (código " + sr + "). Revisa la conexión o instálalo desde la Microsoft Store.");
                    continue;
                }
                // con internet, primero se actualiza la caché; si no se puede, se usa lo que ya había
                // las descargas directas (a.Url) no necesitan winget
                bool fresh = net && (wg || !a.Winget) && Kit.Download(a, quiet);
                if (InstallCtl.SkipCur) { L("   ⏭ omitido"); continue; }
                var c = Kit.Find(a);
                if (c != null) L("   " + (fresh ? "descargada la versión " : (net ? "no se pudo bajar la última: se usa la caché, versión " : "sin conexión: se usa la caché, versión ")) + (c.Version ?? "?") + " (" + Sys.Fmt(c.Size) + ")");
                int rc = c != null ? Kit.InstallCached(c, quiet) : -1;
                if (rc == -5 || InstallCtl.SkipCur) { L("   ⏭ omitido"); continue; }
                if (Kit.InstallOk(rc)) { ok++; L("   ✔ instalado" + (rc != 0 ? " (pide reiniciar)" : "")); Kit.AfterInstall(a, L); continue; }
                if (c != null) L("   instalador de la caché falló (código " + rc + ")");
                if (net && wg && a.Winget)
                {
                    L("   probando con winget install…");
                    rc = Sys.Run(Kit.WingetExe, "install --id " + a.Id + " -e -s winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", quiet, 1800000, false);
                    if (rc == -5) { L("   ⏭ omitido"); continue; }
                    if (rc == 0 || rc == unchecked((int)0x8A150061)) { ok++; L("   ✔ instalado con winget"); Kit.AfterInstall(a, L); continue; }
                    L("   ✖ winget también falló (código " + rc + ")");
                }
                else if (c == null) L(!net ? "   ✖ sin internet y sin copia en la caché"
                                     : a.Winget && !wg ? "   ✖ sin winget no se puede descargar y no hay copia en la caché"
                                     : "   ✖ no se pudo descargar y no hay copia en la caché");
                else if (!a.Winget) L("   ✖ no se pudo instalar");
            }
            return ok;
        }

        void Go()
        {
            if (busy) return; var sel = list.Checked.Select(c => (KitApp)c.Data).ToList(); if (sel.Count == 0) { st.Text = "Marca al menos un programa."; return; }
            if (GigaBox.Show(this, "Se instalarán " + sel.Count + " programas:\n\n" + string.Join("\n", sel.Take(14).Select(a => "  • " + a.Name).ToArray()) + "\n\nCon internet se baja la última versión; sin internet se usa la caché.", "Instalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            busy = true; InstallCtl.Begin(); bGo.Visible = bNone.Visible = bDef.Visible = false; bPause.Visible = bSkip.Visible = bStop.Visible = true; bPause.Text = "Pausar"; Relayout(); log.Clear(); logHost.Visible = true; big.Start(); Brand.Plain(this, true);
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, "\r\n==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · " + Environment.MachineName + " · Caja " + AppInfo.Version + " ====\r\n", new System.Text.UTF8Encoding(false)); } catch { }
            var th = Brand.Work(this, delegate ()
            {
                int ok = InstallBatch(sel, L, delegate (int ci, int cn, KitApp a)
                {
                    UI(delegate { st.Text = "Instalando " + a.Name + " (" + ci + "/" + cn + ")…"; });
                    Brand.Percent(this, (ci - 1) * 100 / cn);
                    UI(delegate { big.Step((ci - 1) / (double)cn, ci / (double)cn, "Instalando " + a.Name, "Programa " + ci + " de " + cn + "  ·  " + (cn - ci) + " pendientes después de este"); });
                });
                Brand.Percent(this, 100);
                { int fok = ok, fn = sel.Count; UI(delegate { big.Finish(fok == fn ? "Instalación terminada" : "Instalación terminada, con avisos", fok + " de " + fn + " programas instalados"); }); }
                L(""); L("Terminado: " + ok + " de " + sel.Count + " instalados.");
                UI(delegate { log.AppendText("(registro guardado en " + LogFile + ")\n"); });

                // Los instaladores no pueden dejarse como predeterminados (Windows lo impide): se hace aquí, con permiso
                var ids = sel.Select(a => a.Id).ToList();
                var useful = Assoc.Installed().Where(a => ids.Contains(a.KitId)).ToList();
                if (useful.Count > 0)
                {
                    var r = DialogResult.No;
                    try { Invoke((MethodInvoker)delegate { r = GigaBox.Show(this, "¿Dejar como programas predeterminados lo que se acaba de instalar?\n\n" + string.Join("\n", useful.Select(a => "  • " + a.Name).ToArray()) + "\n\n(Así las fotos, videos, música y comprimidos abren con ellos y no con los de Windows.)", "Programas predeterminados", MessageBoxButtons.YesNo, MessageBoxIcon.Question); }); } catch { }
                    if (r == DialogResult.Yes) { L(""); L("▶ Programas predeterminados"); Assoc.ApplyDefaults(ids, L); }
                }
                Brand.Done(this, ok == sel.Count ? "Instalación terminada" : "Instalación terminada, con avisos",
                    ok + " de " + sel.Count + " programas instalados." + (ok < sel.Count ? "\nLos que fallaron salen con ✖ en el registro." : ""), ok == sel.Count);
                UI(delegate { busy = false; InstallCtl.End(); bPause.Visible = bSkip.Visible = bStop.Visible = false; bGo.Visible = bNone.Visible = bDef.Visible = true; bGo.Enabled = true; Relayout(); st.Text = "Terminado"; Detect(); });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
