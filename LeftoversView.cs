using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ VENTANA DE REVISIÓN DE RESTOS
    // Mismo estilo que «Desinstalar programas»: franja de resumen, barra lateral para filtrar (seguros / revisar, tipo, programa)
    // y tarjetas agrupadas por TEMA (carpetas, accesos, COM, tipos de archivo, Windows Installer, arranque, firewall…), cada grupo
    // con su contador. Al borrar aparece el registro en vivo y la barra de progreso.
    class LeftoversDialog : ToolBase
    {
        // ---------------------------------------------------- temas (según el tipo y el motivo de cada resto)
        static readonly string[] Topics = {
            "Anotado por el rastreo de instalación", "Carpetas y archivos", "Accesos directos", "Registro del programa", "Tipos de archivo y clic derecho",
            "Objetos COM", "Windows Installer", "Arranque con Windows", "Firewall", "Servicios", "Tareas programadas",
            "Cachés y compatibilidad de Windows", "Creado a la misma hora que el programa" };
        static readonly string[] TopicGlyph = { "", "", "", "", "", "", "", "", "", "", "", "", "" };

        static int Topic(Leftover l)
        {
            string w = l.Why ?? "";
            if (w.StartsWith("anotado al instalarlo")) return 0;
            if (w.Contains("a la misma hora")) return 12;
            if (l.Kind == LeftKind.Service) return 9;
            if (l.Kind == LeftKind.Task) return 10;
            if (l.Kind == LeftKind.File && l.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return 2;
            if (l.Kind == LeftKind.Dir || l.Kind == LeftKind.File) return w.Contains("menú Inicio") ? 2 : 1;
            if (w.Contains("COM")) return 5;
            if (w.Contains("tipo de archivo") || w.Contains("clic derecho") || w.Contains("Abrir con") || w.Contains("acción del programa")) return 4;
            if (w.Contains("Windows Installer") || w.Contains("biblioteca compartida") || w.Contains("actualización de Windows Installer")) return 6;
            if (w.Contains("arranque")) return 7;
            if (w.Contains("firewall")) return 8;
            if (w.Contains("caché") || w.Contains("compatibilidad") || w.Contains("Asistente")) return 11;
            return 3;
        }

        static string KindGlyph(Leftover l)
        {
            switch (l.Kind)
            {
                case LeftKind.Dir: return "";
                case LeftKind.File: return l.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? "" : "";
                case LeftKind.Service: return "";
                case LeftKind.Task: return "";
                default: return TopicGlyph[Topic(l)];
            }
        }

        // Nombre corto de la tarjeta: la carpeta / archivo / clave / valor final
        static string Short(Leftover l)
        {
            if (l.Kind == LeftKind.RegValue)
            {
                string v = l.ValueName ?? "(predeterminado)";
                return v.IndexOf('\\') >= 0 ? Path.GetFileName(v.TrimEnd('\\')) : v;
            }
            string p = (l.Path ?? "").TrimEnd('\\'); int i = p.LastIndexOf('\\');
            return i >= 0 && i < p.Length - 1 ? p.Substring(i + 1) : p;
        }

        // ---------------------------------------------------- ventana
        CatNav nav; CardList list; SummaryStrip strip; Label cur, st; RichTextBox log; Panel logHost; PBar pb;
        Button bSure, bAll, bNone, bDel, bClose; ContextMenuStrip menu; ToolTip tips = new ToolTip { AutoPopDelay = 15000 };
        readonly string label; readonly bool multi; bool busy, updating;
        readonly List<Leftover> items; readonly Dictionary<Leftover, SelCard> cards = new Dictionary<Leftover, SelCard>();
        readonly HashSet<Leftover> marked = new HashSet<Leftover>(); readonly List<Control> headers = new List<Control>();
        // borrado en vivo: el hilo de trabajo anota líneas y progreso; un temporizador los pinta por tandas (así miles de archivos no bloquean la ventana)
        readonly System.Collections.Concurrent.ConcurrentQueue<string> q = new System.Collections.Concurrent.ConcurrentQueue<string>();
        volatile int pDone, pTotal; volatile string pCur = ""; System.Windows.Forms.Timer flush; Stopwatch swRemove;

        // label = nombre del programa, o «N programas» cuando es una limpieza en masa (entonces se puede filtrar por programa)
        public LeftoversDialog(string label, List<Leftover> items, bool multi)
            : base("Restos de " + label, multi ? "Revisa lo que dejaron los programas y borra solo lo que quieras" : "Revisa lo que dejó el programa y borra solo lo que quieras", 1360, 820)
        {
            this.label = label; this.multi = multi; this.items = items;
            foreach (var l in items) if (l.Sure) marked.Add(l);

            strip = new SummaryStrip(Sc);
            nav = new CatNav(Sc) { Dock = DockStyle.Top };
            var side = new Panel { Dock = DockStyle.Left, Width = Sc(300), AutoScroll = true, Padding = new Padding(Sc(10), Sc(2), Sc(2), Sc(8)) };
            side.Controls.Add(nav);
            list = new CardList(Sc) { MinCardWidth = 430, MaxColumns = 2 };

            // registro en vivo (aparece al borrar)
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.5f), WordWrap = false };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(240), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            pb = new PBar(Sc) { Visible = false };
            cur = new Label { Dock = DockStyle.Top, Height = Sc(22), Visible = false, AutoEllipsis = true, Font = new Font("Consolas", 8.5f), ForeColor = Color.FromArgb(70, 78, 72), Padding = new Padding(Sc(16), Sc(2), Sc(16), 0), BackColor = Brand.Bg };
            flush = new System.Windows.Forms.Timer { Interval = 100 }; flush.Tick += delegate { Flush(); };

            // botones
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(50) };
            bDel = Btn("Eliminar lo marcado", true, 190); bClose = Btn("Cerrar", false, 90); bSure = Btn("Marcar los seguros", false, 150); bAll = Btn("Marcar todo lo visible", false, 170); bNone = Btn("Desmarcar todo", false, 130);
            Brand.StyleDanger(bDel);   // borrar = rojo
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8.5f), Location = new Point(Sc(12), Sc(17)) };
            bar.Controls.AddRange(new Control[] { bDel, bClose, bSure, bAll, bNone, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bDel, bClose, bNone, bAll, bSure }) { x -= b.Width; b.Location = new Point(x, Sc(10)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, side, logHost, bar, cur, pb, strip); place();

            // clic derecho: abrir la ubicación o copiar la ruta
            menu = new ContextMenuStrip();
            var mOpen = menu.Items.Add("Abrir la ubicación"); var mCopy = menu.Items.Add("Copiar la ruta");
            mOpen.Click += delegate { var l = MenuItem(); if (l != null) OpenLocation(l); };
            mCopy.Click += delegate { var l = MenuItem(); if (l != null) try { Clipboard.SetText(l.Show); } catch { } };
            menu.Opening += delegate (object s, System.ComponentModel.CancelEventArgs e) { if (MenuItem() == null) e.Cancel = true; };

            foreach (var l in items)
            {
                var c = new SelCard(Sc) { Data = l, Glyph = KindGlyph(l), Title = Short(l), Sub = l.Show + (multi && l.Owner.Length > 0 ? "   ·   " + l.Owner : ""), ContextMenuStrip = menu };
                c.SetRight(l.Size > 0 ? Sys.Fmt(l.Size) : "", 0);
                c.SetBadge(l.Sure ? "Seguro" : "Revisar", l.Sure ? 1 : 2);
                c.Checked = l.Sure;
                c.CheckedChanged += delegate (object s, EventArgs e) { var sc = (SelCard)s; var ll = (Leftover)sc.Data; if (sc.Checked) marked.Add(ll); else marked.Remove(ll); if (!updating) Refresh2(); };
                tips.SetToolTip(c, (l.Sure ? "Seguro" : "Revisar") + ": " + l.Why + "\n" + l.Show + (multi ? "\nPrograma: " + l.Owner : ""));
                cards[l] = c;
            }

            bSure.Click += delegate { Mark(delegate (Leftover l) { return l.Sure; }, false); };
            bAll.Click += delegate { Mark(delegate (Leftover l) { return true; }, true); };
            bNone.Click += delegate { Mark(delegate (Leftover l) { return false; }, false); };
            bClose.Click += delegate { Close(); };
            bDel.Click += delegate { DoRemove(); };
            nav.SelectedChanged += delegate { Fill(); };
            FormClosed += delegate { foreach (var c in cards.Values) c.Dispose(); };
            BuildNav(); Fill();
        }

        Leftover MenuItem() { var c = menu.SourceControl as SelCard; return c == null ? null : c.Data as Leftover; }

        static void OpenLocation(Leftover l)
        {
            try
            {
                switch (l.Kind)
                {
                    case LeftKind.Dir: if (Directory.Exists(l.Path)) Process.Start("explorer.exe", "\"" + l.Path + "\""); break;
                    case LeftKind.File: Process.Start("explorer.exe", "/select,\"" + l.Path + "\""); break;
                    case LeftKind.RegKey: case LeftKind.RegValue: case LeftKind.Service:
                        // el Editor del Registro abre en la última clave que se vio: se le deja apuntada antes de abrirlo
                        string key = l.Kind == LeftKind.Service ? @"HKLM\SYSTEM\CurrentControlSet\Services\" + l.Path : l.Path;
                        key = key.Replace(@"HKLM\", @"HKEY_LOCAL_MACHINE\").Replace(@"HKCU\", @"HKEY_CURRENT_USER\").Replace(@"HKU\", @"HKEY_USERS\");
                        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit")) k.SetValue("LastKey", @"Equipo\" + key);
                        Process.Start("regedit.exe", "-m"); break;
                    case LeftKind.Task: Process.Start("taskschd.msc"); break;
                }
            }
            catch { }
        }

        // ---------------------------------------------------- filtros
        IEnumerable<Leftover> InView(string key)
        {
            switch (key)
            {
                case "a:sure": return items.Where(l => l.Sure);
                case "a:check": return items.Where(l => !l.Sure);
                case "k:files": return items.Where(l => l.Kind == LeftKind.Dir || l.Kind == LeftKind.File);
                case "k:reg": return items.Where(l => l.Kind == LeftKind.RegKey || l.Kind == LeftKind.RegValue);
                case "k:svc": return items.Where(l => l.Kind == LeftKind.Service);
                case "k:task": return items.Where(l => l.Kind == LeftKind.Task);
            }
            if (key != null && key.StartsWith("o:")) { string o = key.Substring(2); return items.Where(l => l.Owner.Split(new[] { ", " }, StringSplitOptions.None).Contains(o)); }
            return items;
        }

        void BuildNav()
        {
            var rows = new List<CatNav.Row> { new CatNav.Row { Header = true, Text = "Mostrar" } };
            Action<string, string, string> add = delegate (string k, string g, string t) { int n = InView(k).Count(); if (n > 0 || k == "a:all") rows.Add(new CatNav.Row { Key = k, Glyph = g, Text = t, Count = n }); };
            add("a:all", "", "Todos los restos"); add("a:sure", "", "Seguros"); add("a:check", "", "Para revisar");
            rows.Add(new CatNav.Row { Header = true, Text = "Tipo" });
            add("k:files", "", "Carpetas y archivos"); add("k:reg", "", "Registro de Windows"); add("k:svc", "", "Servicios"); add("k:task", "", "Tareas programadas");
            if (multi)
            {
                rows.Add(new CatNav.Row { Header = true, Text = "Programa" });
                foreach (string o in items.SelectMany(l => l.Owner.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)).Distinct().OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
                    add("o:" + o, "", o);
            }
            nav.SetRows(rows);
        }

        // Coloca las tarjetas de la vista, agrupadas por tema. No se recrean: solo se reordenan.
        void Fill()
        {
            string key = nav.SelectedKey ?? "a:all";
            var q = InView(key).ToList();
            list.SuspendLayout();
            list.Controls.Clear(); foreach (var h in headers) h.Dispose(); headers.Clear();
            if (q.Count == 0) headers.Add(list.Note(items.Count == 0 ? "✔ No quedan restos." : "No hay restos en esta vista."));
            foreach (var g in q.GroupBy(Topic).OrderBy(g => g.Key))
            {
                long sz = g.Sum(l => l.Size); int rev = g.Count(l => !l.Sure);
                headers.Add(list.Header(Topics[g.Key] + "   ·   " + g.Count() + (sz > 0 ? "   ·   " + Sys.Fmt(sz) : "") + (rev > 0 ? "   ·   " + rev + " para revisar" : "")));
                foreach (var l in g.OrderBy(l => l.Sure ? 0 : 1).ThenBy(l => l.Show, StringComparer.OrdinalIgnoreCase)) list.Controls.Add(cards[l]);
            }
            list.Fit(); list.ResumeLayout(); list.AutoScrollPosition = new Point(0, 0);
            Refresh2();
        }

        void Mark(Func<Leftover, bool> f, bool onlyVisible)
        {
            updating = true;
            var vis = new HashSet<Leftover>(list.Controls.OfType<SelCard>().Select(c => (Leftover)c.Data));
            foreach (var kv in cards) { if (onlyVisible && !vis.Contains(kv.Key)) continue; kv.Value.Checked = f(kv.Key); }
            updating = false; Refresh2();
        }

        void Refresh2()
        {
            int n = marked.Count, dud = marked.Count(l => !l.Sure), sure = items.Count(l => l.Sure), rev = items.Count - sure;
            long sz = marked.Sum(l => l.Size);
            if (items.Count == 0) strip.Set("✔", "no quedan restos", "todo lo que se encontró ya está borrado", Brand.Green);
            else strip.Set(n.ToString(), n == 1 ? "resto marcado para borrar" : "restos marcados para borrar",
                "de " + items.Count + " encontrados  ·  " + sure + " seguros  ·  " + rev + " para revisar (salen desmarcados)" + (sz > 0 ? "  ·  " + Sys.Fmt(sz) + " de disco" : "") + (dud > 0 ? "  ·  ⚠ " + dud + " marcados son «Revisar»" : ""),
                dud > 0 ? Color.FromArgb(200, 120, 0) : Brand.Green);
            bDel.Text = n > 0 ? "Eliminar " + n + (n == 1 ? " resto" : " restos") : "Eliminar lo marcado";
            bDel.Enabled = n > 0 && !busy;
            if (!busy) st.Text = "Clic en una tarjeta para marcarla  ·  pasa el ratón para ver por qué se propone  ·  clic derecho para abrir su ubicación";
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
            var chosen = items.Where(l => marked.Contains(l)).ToList(); if (chosen.Count == 0) return;
            int dud = chosen.Count(l => !l.Sure);
            string msg = "Se borrarán " + chosen.Count + " elementos de " + label + ". Esto no va a la Papelera." + (dud > 0 ? "\n\n⚠ " + dud + " de ellos son de confianza «Revisar»." : "") + "\n\nDel registro y de las tareas se guarda una copia para poder deshacer. ¿Continuar?";
            if (GigaBox.Show(this, msg, "Eliminar restos", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            // procesos que usan esas carpetas: se cierran antes (un archivo en uso no se puede borrar)
            var run = LeftoverScanner.RunningFrom(chosen.Where(l => l.Kind == LeftKind.Dir).Select(l => l.Path));
            if (run.Count > 0)
            {
                string lst = string.Join("\n", run.Take(12).Select(r => "  • " + Path.GetFileName(r.Value)).ToArray()) + (run.Count > 12 ? "\n  … y " + (run.Count - 12) + " más" : "");
                if (GigaBox.Show(this, "Estos procesos del programa siguen abiertos:\n\n" + lst + "\n\nSe recomienda cerrarlos ahora para poder borrar todo. ¿Cerrarlos?", "Procesos en ejecución", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    foreach (var r in run) { try { Process.GetProcessById(r.Key).Kill(); } catch { } }
                Thread.Sleep(800);
            }
            busy = true; bDel.Enabled = bSure.Enabled = bAll.Enabled = bNone.Enabled = false; list.Enabled = nav.Enabled = false;
            log.Clear(); logHost.Visible = true; pb.Visible = cur.Visible = true; pb.Active = true;
            pDone = 0; pTotal = 0; pCur = ""; swRemove = Stopwatch.StartNew(); flush.Start(); L("Eliminando " + chosen.Count + " elementos…");
            var th = Brand.Work(this, delegate ()
            {
                bool reboot = false; string bk = null;
                var lines = new List<string>();
                try { reboot = LeftoverRemover.Run(chosen, label, delegate (string s) { lines.Add(s); L(s); }, delegate (int d, int t, string c) { pDone = d; pTotal = t; pCur = c; }, out bk); } catch (Exception ex) { L("ERROR: " + ex.Message); lines.Add("ERROR: " + ex.Message); }
                try { File.WriteAllLines(Path.Combine(bk ?? Path.GetTempPath(), "RegistroDeBorrado_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"), lines.ToArray(), Encoding.UTF8); } catch { }
                UI(delegate
                {
                    flush.Stop(); Flush(); swRemove.Stop(); pb.Set(100, "Borrado terminado", swRemove.Elapsed.ToString(@"mm\:ss")); pb.Active = false; cur.Text = "";
                    busy = false; bSure.Enabled = bAll.Enabled = bNone.Enabled = true; list.Enabled = nav.Enabled = true;
                    // lo que ya no existe sale de la lista; lo que no se pudo borrar se queda (y sigue marcado)
                    var gone = chosen.Where(Gone).ToList();
                    foreach (var l in gone) { items.Remove(l); marked.Remove(l); SelCard c; if (cards.TryGetValue(l, out c)) { cards.Remove(l); c.Dispose(); } }
                    BuildNav(); Fill();
                    L(""); L(items.Count == 0 ? "✔ Listo: no quedan restos." : "Terminado. Los que siguen en la lista no se pudieron borrar (míralos arriba).");
                    Brand.Done(this, items.Count == 0 ? "Restos borrados" : "Restos borrados, con avisos",
                        gone.Count + " de " + chosen.Count + " elementos borrados en " + swRemove.Elapsed.ToString(@"mm\:ss") + "." + (chosen.Count > gone.Count ? "\nLos que siguen en la lista no se pudieron borrar." : "") + (reboot ? "\nAlgunos archivos se borrarán al reiniciar." : ""), chosen.Count == gone.Count);
                    if (reboot && GigaBox.Show(this, "Algunos archivos estaban en uso y se borrarán al reiniciar el equipo.\n\n¿Reiniciar ahora?", "Reiniciar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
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
                    case LeftKind.Task: return !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks") + l.Path);
                    default: using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + l.Path)) return k == null;
                }
            }
            catch { return false; }
        }
    }
}
