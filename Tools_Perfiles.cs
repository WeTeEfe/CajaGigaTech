using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ PERFILES: tú eliges qué se hace y se guarda con nombre
    // Cada programa del Kit y cada ajuste de «Optimizar Windows» se marca por separado. Lo marcado se recuerda solo (por perfil)
    // y se puede guardar como un perfil nuevo. Al ejecutar, todo corre en orden y sin preguntas; las confirmaciones van antes.
    class PItem
    {
        public string Id, Group, Title, Info; public bool Irreversible, Recommended;
        public KitApp App; public OptTweak Tweak;
    }

    // Lo que se guarda en %ProgramData%\GigaTech\perfiles.json
    class ProfStore
    {
        public string Last; public Dictionary<string, List<string>> Profiles = new Dictionary<string, List<string>>();
        static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\perfiles.json"); } }
        public static ProfStore Load()
        {
            try { if (File.Exists(FilePath)) { var s = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ProfStore>(File.ReadAllText(FilePath)); if (s != null) { if (s.Profiles == null) s.Profiles = new Dictionary<string, List<string>>(); return s; } } } catch { }
            return new ProfStore();
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(this)); } catch { }
        }
    }

    class ProfilesForm : ToolBase
    {
        public const string Builtin = "Equipo recién formateado";
        const string RestoreId = "step:restore", LongId = "step:longpaths", AssocId = "step:assoc", ReportId = "step:report";
        static string ReportDir { get { return @"C:\GigaTech\Informes"; } }
        static string LogFile { get { return PostFormatForm.LogFile; } }

        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo, bSaveAs, bDel; ComboBox combo; BigBar big; volatile bool busy;
        ProfStore store = ProfStore.Load(); List<PItem> items = new List<PItem>(); Dictionary<string, SelCard> cards = new Dictionary<string, SelCard>();
        bool loading = true; System.Windows.Forms.Timer saveTimer; string cur;

        public ProfilesForm() : base("Perfiles", "Marca qué se instala y qué se ajusta, guárdalo como perfil y repítelo en cada equipo", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "preparando la lista", "", Brand.Green);
            list = new CardList(Sc) { MaxColumns = 3, MinCardWidth = 300 };

            var top = new Panel { Dock = DockStyle.Top, Height = Sc(46), BackColor = Brand.Bg };
            var lbl = new Label { Text = "Perfil:", AutoSize = true, Font = Brand.Sub(10f), ForeColor = Brand.Dark, Location = new Point(Sc(12), Sc(13)) };
            combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Brand.Body(10f), Width = Sc(320), Location = new Point(Sc(64), Sc(9)) };
            bSaveAs = Btn("Guardar como perfil nuevo…", false, 210); bSaveAs.Location = new Point(Sc(64) + Sc(320) + Sc(10), Sc(6));
            bDel = Btn("Eliminar", false, 110); bDel.Location = new Point(bSaveAs.Right + Sc(8), Sc(6));
            top.Controls.AddRange(new Control[] { lbl, combo, bSaveAs, bDel });

            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(190), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Ejecutar perfil", true, 160); var bNone = Btn("Desmarcar todo", false, 130); var bAll = Btn("Marcar todo", false, 120); var bRec = Btn("Solo recomendados", false, 170);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)), Text = "Lo que marques se recuerda solo. Antes de ejecutar se pide confirmación." };
            bar.Controls.AddRange(new Control[] { bGo, bNone, bAll, bRec, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bNone, bAll, bRec }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            big = new BigBar(Sc);
            Compose(list, big, logHost, bar, top, strip); place();

            saveTimer = new System.Windows.Forms.Timer { Interval = 700 };
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveCurrent(); };
            combo.SelectedIndexChanged += delegate { if (!loading && combo.SelectedItem != null) { saveTimer.Stop(); SaveCurrent(); Select(combo.SelectedItem.ToString()); } };
            bGo.Click += delegate { Go(); };
            bNone.Click += delegate { Mark(delegate (PItem i) { return false; }); };
            bAll.Click += delegate { Mark(delegate (PItem i) { return true; }); };
            bRec.Click += delegate { Mark(delegate (PItem i) { return i.Recommended; }); };
            bSaveAs.Click += delegate { SaveAs(); };
            bDel.Click += delegate { Delete(); };
            Shown += delegate { Build(); };
        }

        protected override void Dispose(bool disposing) { if (disposing && saveTimer != null) saveTimer.Dispose(); base.Dispose(disposing); }

        // ---------------------------------------------------------------- lista
        void Build()
        {
            st.Text = "Revisando qué hay instalado y aplicado…";
            var th = Brand.Work(this, delegate ()
            {
                var progs = new List<string>(); try { progs = ProgCore.List(true).Select(p => p.Name).ToList(); } catch { }
                var inst = new HashSet<string>(Kit.Apps.Where(a => { try { return Kit.IsInstalled(a, progs); } catch { return false; } }).Select(a => a.Id));
                Optimizar.ResetSlowState();
                var tw = new List<OptTweak>(); var ap = new HashSet<OptTweak>(); var rec = new HashSet<OptTweak>();
                foreach (var t in Optimizar.All)
                {
                    bool v = true; try { v = t.Visible == null || t.Visible(); } catch { }
                    if (!v) continue;
                    tw.Add(t); try { if (Optimizar.Applied(t)) ap.Add(t); } catch { }
                    try { if (Optimizar.Recommended(t)) rec.Add(t); } catch { }
                }
                UI(delegate { Fill(inst, tw, ap, rec); });
            });
            th.IsBackground = true; th.Start();
        }

        void Fill(HashSet<string> inst, List<OptTweak> tw, HashSet<OptTweak> ap, HashSet<OptTweak> rec)
        {
            loading = true; list.SuspendLayout(); list.Clear(); items.Clear(); cards.Clear();
            Action<string, PItem, Image, string> add = delegate (string right, PItem it, Image pic, string badge)
            {
                items.Add(it);
                var c = list.Add(it.Title, it.Info, "", it, false); if (pic != null) c.Pic = pic;
                if (it.Irreversible) c.SetBadge("Sin deshacer", 2); else if (it.Recommended) c.SetBadge("Recomendado", 1);
                if (right != null) c.SetRight(right, 1);
                c.CheckedChanged += delegate { if (!loading) Changed(); };
                cards[it.Id] = c;
            };
            list.Header("Antes de empezar y al final");
            add(null, new PItem { Id = RestoreId, Title = "Punto de restauración", Info = "La red de seguridad antes de cambiar nada", Recommended = true }, null, null);
            add(null, new PItem { Id = LongId, Title = "Rutas largas", Info = "Quita el límite de 260 caracteres", Recommended = true }, null, null);
            add(null, new PItem { Id = AssocId, Title = "Programas predeterminados", Info = "Fotos, videos, música y comprimidos abren con lo que marcaste abajo", Recommended = true }, null, null);
            add(null, new PItem { Id = ReportId, Title = "Informe del equipo", Info = "Se guarda en C:\\GigaTech\\Informes", Recommended = true }, null, null);
            string g = null;
            foreach (var t in tw)
            {
                if (t.Group != g) { g = t.Group; list.Header("Ajustes de Windows · " + g); }
                add(ap.Contains(t) ? "✔ aplicado" : null, new PItem { Id = "opt:" + t.Title, Group = g, Title = t.Title, Info = t.Info, Irreversible = t.Irreversible, Recommended = rec.Contains(t), Tweak = t }, null, null);
            }
            list.Header("Programas");
            foreach (var a in Kit.Apps)
                add(inst.Contains(a.Id) ? "✔ instalado" : null, new PItem { Id = "app:" + a.Id, Group = "Programas", Title = a.Name, Info = a.Info, Recommended = a.Def, App = a }, Kit.Logo(a), null);
            list.ResumeLayout(); list.Fit();

            combo.Items.Clear(); combo.Items.Add(Builtin);
            foreach (var n in store.Profiles.Keys.OrderBy(x => x)) if (n != Builtin) combo.Items.Add(n);
            string start = store.Last != null && combo.Items.Contains(store.Last) ? store.Last : Builtin;
            combo.SelectedItem = start; Select(start, true);
            loading = false; Count(); st.Text = "Lo que marques se recuerda solo. Antes de ejecutar se pide confirmación.";
        }

        // marca la lista según un perfil: el guardado, o los recomendados si es el de fábrica y aún no se tocó
        void Select(string name, bool initial = false)
        {
            bool was = loading; loading = true; cur = name;
            HashSet<string> ids;
            if (store.Profiles.ContainsKey(name)) ids = new HashSet<string>(store.Profiles[name]);
            else ids = new HashSet<string>(items.Where(i => i.Recommended).Select(i => i.Id));
            foreach (var i in items) cards[i.Id].Checked = ids.Contains(i.Id);
            store.Last = name; if (!initial) store.Save();
            bDel.Text = name == Builtin ? "Restablecer" : "Eliminar";
            loading = was; Count();
        }

        void Mark(Func<PItem, bool> f)
        {
            loading = true; foreach (var i in items) cards[i.Id].Checked = f(i); loading = false; Changed();
        }

        void Changed() { Count(); saveTimer.Stop(); saveTimer.Start(); }

        void SaveCurrent()
        {
            if (cur == null) return;
            store.Profiles[cur] = items.Where(i => cards[i.Id].Checked).Select(i => i.Id).ToList(); store.Last = cur; store.Save();
        }

        void SaveAs()
        {
            string n = Dlg.Ask(this, "Guardar como perfil nuevo", "Nombre del perfil (por ejemplo: «Oficina», «Cliente gamer»):", "", false);
            if (n == null) return; n = n.Trim(); if (n.Length == 0) return;
            if (n == Builtin || store.Profiles.ContainsKey(n) || combo.Items.Contains(n))
            {
                if (GigaBox.Show(this, "Ya existe un perfil llamado «" + n + "».\n\n¿Reemplazarlo con lo que tienes marcado?", "Guardar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            saveTimer.Stop(); string prev = cur; cur = n; SaveCurrent();
            if (prev != null && prev != n && prev != Builtin) { }             // el perfil anterior queda como estaba guardado
            bool was = loading; loading = true;
            if (!combo.Items.Contains(n)) combo.Items.Add(n); combo.SelectedItem = n; bDel.Text = n == Builtin ? "Restablecer" : "Eliminar"; loading = was;
            st.Text = "Perfil «" + n + "» guardado.";
        }

        void Delete()
        {
            if (cur == null) return;
            if (cur == Builtin)
            {
                if (GigaBox.Show(this, "Se vuelve a marcar lo recomendado en «" + Builtin + "».\n\n¿Restablecer?", "Restablecer perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                saveTimer.Stop(); store.Profiles.Remove(Builtin); store.Save(); Select(Builtin); return;
            }
            if (GigaBox.Show(this, "Se elimina el perfil «" + cur + "». Esto no desinstala nada.\n\n¿Continuar?", "Eliminar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            saveTimer.Stop(); store.Profiles.Remove(cur); string gone = cur; cur = null; bool was = loading; loading = true; combo.Items.Remove(gone); combo.SelectedItem = Builtin; loading = was; Select(Builtin);
        }

        void Count()
        {
            var sel = items.Where(i => cards.ContainsKey(i.Id) && cards[i.Id].Checked).ToList();
            int tw = sel.Count(i => i.Tweak != null), ap = sel.Count(i => i.App != null), ot = sel.Count - tw - ap;
            strip.Set(sel.Count.ToString(), sel.Count == 1 ? "elemento marcado" : "elementos marcados", ap + " programas  ·  " + tw + " ajustes de Windows  ·  " + ot + " pasos extra   —   perfil «" + (cur ?? Builtin) + "»", sel.Count > 0 ? Brand.Green : Brand.Muted);
        }

        void L(string s)
        {
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, s + "\r\n", new UTF8Encoding(false)); } catch { }
            UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        // ---------------------------------------------------------------- ejecutar
        void Go()
        {
            if (busy) return; SaveCurrent();
            var sel = items.Where(i => cards[i.Id].Checked).ToList(); if (sel.Count == 0) { st.Text = "Marca al menos un elemento."; return; }
            bool restore = sel.Any(i => i.Id == RestoreId), longp = sel.Any(i => i.Id == LongId), assoc = sel.Any(i => i.Id == AssocId), report = sel.Any(i => i.Id == ReportId);
            var tweaks = sel.Where(i => i.Tweak != null).Select(i => i.Tweak).ToList(); var apps = sel.Where(i => i.App != null).Select(i => i.App).ToList();
            var steps = new List<string>();
            if (restore) steps.Add("Punto de restauración");
            if (tweaks.Count > 0) steps.Add("Ajustes de Windows (" + tweaks.Count + ")");
            if (longp) steps.Add("Rutas largas");
            if (apps.Count > 0) steps.Add("Programas (" + apps.Count + "): " + string.Join(", ", apps.Take(6).Select(a => a.Name).ToArray()) + (apps.Count > 6 ? "…" : ""));
            if (assoc) steps.Add("Programas predeterminados");
            if (report) steps.Add("Informe del equipo");
            if (GigaBox.Show(this, "Se ejecutará el perfil «" + (cur ?? Builtin) + "» en este orden:\n\n" + string.Join("\n", steps.Select((s, i) => "  " + (i + 1) + ". " + s).ToArray()) +
                "\n\nPuede tardar bastante y quizá pida reiniciar al final. Si algo falla, sigue con lo siguiente.", "Ejecutar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            // confirmación extra de lo delicado, ahora: así el perfil corre sin interrumpirse después
            var irr = tweaks.Where(t => t.Irreversible).ToList();
            if (tweaks.Count > 0)
            {
                string msg = "Los " + tweaks.Count + " ajustes de Windows cambian servicios, tareas y registro. Se guarda cómo estaba cada cosa para «Deshacer»" + (irr.Count > 0 ? ", salvo estos:\n\n" + string.Join("\n", irr.Select(t => "  • " + t.Title).ToArray()) : ".");
                if (GigaBox.Show(this, msg + "\n\n¿Aplicar los ajustes de Windows?", "Ajustes de Windows", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { tweaks.Clear(); steps.RemoveAll(s => s.StartsWith("Ajustes de Windows")); }
            }
            int total = (restore ? 1 : 0) + (tweaks.Count > 0 ? 1 : 0) + (longp ? 1 : 0) + (apps.Count > 0 ? 1 : 0) + (assoc ? 1 : 0) + (report ? 1 : 0);
            if (total == 0) { st.Text = "No quedó nada por ejecutar."; return; }
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true; big.Start(); Brand.Plain(this, true);
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, "\r\n==== Perfil «" + (cur ?? Builtin) + "» · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · " + Environment.MachineName + " · Caja " + AppInfo.Version + " ====\r\n", new UTF8Encoding(false)); } catch { }
            var th = Brand.Work(this, delegate ()
            {
                int n = 0, ok = 0; var bad = new List<string>(); var appIds = apps.Select(a => a.Id).ToList();
                Action<string, Func<Action<double, string>, bool>> run = delegate (string title, Func<Action<double, string>, bool> body)
                {
                    int ci = n++; string t = title;
                    UI(delegate { st.Text = "Paso " + (ci + 1) + " de " + total + ": " + t + "…"; big.Step(ci / (double)total, (ci + 1) / (double)total, t, "Paso " + (ci + 1) + " de " + total); });
                    Brand.Percent(this, ci * 100 / total); L("▶ " + (ci + 1) + "/" + total + "  " + t);
                    bool good = false;
                    try { good = body(delegate (double f, string d) { UI(delegate { big.Step((ci + f) / total, (ci + 1) / (double)total, t, d); }); }); }
                    catch (Exception ex) { L("   ✖ error: " + ex.Message); }
                    if (good) ok++; else bad.Add(t);
                };
                if (restore) run("Punto de restauración", delegate (Action<double, string> sub)
                {
                    bool r = OptimizarForm.RestorePoint(); L(r ? "   ✔ punto de restauración creado" : "   ✖ no se pudo crear (¿Restaurar sistema está desactivado?). Sigue con lo demás."); return r;
                });
                if (tweaks.Count > 0) run("Ajustes de Windows", delegate (Action<double, string> sub)
                {
                    var fail = new List<string>(); bool ex;
                    int done = Optimizar.ApplyAll(tweaks, fail, out ex, delegate (int k, int tt, string name) { sub((k - 1) / (double)tt, name + " (" + k + " de " + tt + ")"); L("   " + name); });
                    foreach (var f in fail) L("   ✖ " + f);
                    L("   " + done + " de " + tweaks.Count + " ajustes aplicados (efectos visuales: al cerrar sesión; servicios y componentes: al reiniciar)"); return fail.Count == 0;
                });
                if (longp) run("Rutas largas", delegate (Action<double, string> sub) { TweaksForm.LongPaths(1, delegate (string s) { L("   " + s); }); return true; });
                if (apps.Count > 0) run("Programas", delegate (Action<double, string> sub)
                {
                    var progs = new List<string>(); try { progs = ProgCore.List(true).Select(x => x.Name).ToList(); } catch { }
                    var todo = apps.Where(a => !Kit.IsInstalled(a, progs)).ToList();
                    foreach (var a in apps.Except(todo)) L("   ya instalado: " + a.Name);
                    if (todo.Count == 0) { L("   no falta ninguno"); return true; }
                    int k = PostFormatForm.InstallBatch(todo, L, delegate (int i, int tt, KitApp a) { sub((i - 1) / (double)tt, "Instalando " + a.Name + " (" + i + " de " + tt + ")"); });
                    L("   " + k + " de " + todo.Count + " programas instalados"); return k == todo.Count;
                });
                if (assoc) run("Programas predeterminados", delegate (Action<double, string> sub)
                {
                    Assoc.ApplyDefaults(appIds, L); return true;
                });
                if (report) run("Informe del equipo", delegate (Action<double, string> sub)
                {
                    var data = FullReport.Run(); Directory.CreateDirectory(ReportDir);
                    string f = Path.Combine(ReportDir, "Informe_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".txt");
                    File.WriteAllText(f, ReportRender.Plain("Informe completo", data), Encoding.UTF8); L("   ✔ guardado en " + f); return true;
                });
                Brand.Percent(this, 100);
                UI(delegate { big.Finish(ok == total ? "Perfil terminado" : "Perfil terminado, con avisos", ok + " de " + total + " pasos sin problemas"); });
                L(""); L("Terminado: " + ok + " de " + total + " pasos sin problemas.");
                UI(delegate { log.AppendText("(registro guardado en " + LogFile + ")\n"); });
                Brand.Done(this, ok == total ? "Perfil terminado" : "Perfil terminado, con avisos",
                    ok + " de " + total + " pasos sin problemas." + (bad.Count > 0 ? "\n\nCon avisos:\n" + string.Join("\n", bad.Select(f => "  • " + f).ToArray()) : "") + "\n\nSi se instalaron programas o se cambiaron ajustes, conviene reiniciar el equipo.", ok == total);
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado"; Build2(); });
            });
            th.IsBackground = true; th.Start();
        }

        // tras ejecutar se vuelve a revisar qué quedó instalado/aplicado, conservando lo marcado
        void Build2() { SaveCurrent(); store = ProfStore.Load(); Build(); }
    }
}
