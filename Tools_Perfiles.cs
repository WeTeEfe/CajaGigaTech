using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ PERFILES: una receta de pasos que se ejecutan en orden
    // Cada paso reutiliza una herramienta que la Caja ya tiene (Kit, Optimizar, Predeterminados, informe…), sin pantallas ni preguntas.
    // Los pasos delicados piden su confirmación ANTES de empezar, para que luego corra sin interrumpir.
    class ProfStep
    {
        public string Id, Title, Info; public bool Delicate, Def = true;
        public Func<string> Confirm;                                                      // texto de la confirmación extra (solo pasos delicados); null = no hace falta
        public Func<Action<string>, Action<double, string>, bool> Run;                    // (registro, avance 0-1 con detalle) → ¿salió bien?
    }

    class Profile
    {
        public string Name, Info; public List<ProfStep> Steps = new List<ProfStep>();
    }

    static class Profiles
    {
        public static string ReportDir { get { return @"C:\GigaTech\Informes"; } }

        public static Profile PostFormat()
        {
            var p = new Profile { Name = "Equipo recién formateado", Info = "De un Windows recién instalado a un equipo listo para entregar: protección, ajustes, programas, predeterminados e informe" };
            p.Steps.Add(new ProfStep
            {
                Id = "restore", Title = "Punto de restauración", Info = "La red de seguridad antes de cambiar nada.",
                Run = delegate (Action<string> L, Action<double, string> sub)
                {
                    bool ok = OptimizarForm.RestorePoint();
                    L(ok ? "   ✔ punto de restauración creado" : "   ✖ no se pudo crear (¿Restaurar sistema está desactivado?). El resto sigue.");
                    return ok;
                }
            });
            p.Steps.Add(new ProfStep
            {
                Id = "longpaths", Title = "Rutas largas", Info = "Quita el límite de 260 caracteres para los programas que lo admiten.",
                Run = delegate (Action<string> L, Action<double, string> sub) { TweaksForm.LongPaths(1, delegate (string s) { L("   " + s); }); return true; }
            });
            p.Steps.Add(new ProfStep
            {
                Id = "optimize", Title = "Optimizar Windows (perfil GigaTech)", Info = "Los ajustes recomendados que aún no estén aplicados. Se guardan para poder deshacerlos.", Delicate = true,
                Confirm = delegate
                {
                    var todo = Pending(); if (todo.Count == 0) return null;
                    var irr = todo.Where(t => t.Irreversible).Select(t => "  • " + t.Title).ToList();
                    return "Se aplicarán " + todo.Count + " ajustes de «Optimizar Windows» (cambian servicios, tareas y registro)." +
                        (irr.Count > 0 ? "\n\nEstos NO se pueden deshacer:\n" + string.Join("\n", irr.ToArray()) : "\n\nTodos se pueden deshacer desde «Optimizar Windows».");
                },
                Run = delegate (Action<string> L, Action<double, string> sub)
                {
                    var todo = Pending(); if (todo.Count == 0) { L("   ya estaba todo optimizado"); return true; }
                    var fail = new List<string>(); bool explorer;
                    int done = Optimizar.ApplyAll(todo, fail, out explorer, delegate (int n, int total, string tt) { sub((n - 1) / (double)total, tt); L("   " + tt); });
                    foreach (var f in fail) L("   ✖ " + f);
                    L("   " + done + " de " + todo.Count + " ajustes aplicados (los efectos visuales se ven al cerrar sesión; servicios y componentes, al reiniciar)");
                    return fail.Count == 0;
                }
            });
            p.Steps.Add(new ProfStep
            {
                Id = "kit", Title = "Programas básicos (Kit post-formateo)", Info = "Los «Recomendado» que falten: con internet baja lo último, sin internet usa la caché.",
                Run = delegate (Action<string> L, Action<double, string> sub)
                {
                    var progs = new List<string>(); try { progs = ProgCore.List(true).Select(x => x.Name).ToList(); } catch { }
                    var sel = Kit.Apps.Where(a => a.Def && !Kit.IsInstalled(a, progs)).ToList();
                    if (sel.Count == 0) { L("   ya están instalados todos los recomendados"); return true; }
                    int ok = PostFormatForm.InstallBatch(sel, L, delegate (int n, int total, KitApp a) { sub((n - 1) / (double)total, "Instalando " + a.Name + " (" + n + " de " + total + ")"); });
                    L("   " + ok + " de " + sel.Count + " programas instalados");
                    return ok == sel.Count;
                }
            });
            p.Steps.Add(new ProfStep
            {
                Id = "assoc", Title = "Programas predeterminados", Info = "Que fotos, videos, música y comprimidos abran con los programas recién instalados.",
                Run = delegate (Action<string> L, Action<double, string> sub)
                {
                    Assoc.ApplyDefaults(Kit.Apps.Where(a => a.Def).Select(a => a.Id).ToList(), L); return true;
                }
            });
            p.Steps.Add(new ProfStep
            {
                Id = "report", Title = "Informe del equipo", Info = "Hardware, discos, red y programas, guardado en C:\\GigaTech\\Informes.",
                Run = delegate (Action<string> L, Action<double, string> sub)
                {
                    var items = FullReport.Run();
                    Directory.CreateDirectory(ReportDir);
                    string f = Path.Combine(ReportDir, "Informe_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".txt");
                    File.WriteAllText(f, ReportRender.Plain("Informe completo", items), Encoding.UTF8);
                    L("   ✔ guardado en " + f); return true;
                }
            });
            return p;
        }

        // Ajustes de «Optimizar Windows» recomendados y todavía sin aplicar en este equipo
        static List<OptTweak> Pending()
        {
            Optimizar.ResetSlowState(); var r = new List<OptTweak>();
            foreach (var t in Optimizar.All)
            {
                bool v = true; try { v = t.Visible == null || t.Visible(); } catch { }
                if (!v) continue;
                try { if (Optimizar.Recommended(t) && !Optimizar.Applied(t)) r.Add(t); } catch { }
            }
            return r;
        }

        public static string LogFile { get { return PostFormatForm.LogFile; } }
    }

    class ProfilesForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo; BigBar big; volatile bool busy;
        Profile prof = Profiles.PostFormat();

        public ProfilesForm() : base("Perfiles", "Una receta de pasos que se ejecutan uno tras otro. Marca o desmarca los que quieras", 1180, 760)
        {
            strip = new SummaryStrip(Sc);
            list = new CardList(Sc) { MaxColumns = 1, MinCardWidth = 520 };
            list.Header(prof.Name + "   ·   " + prof.Info);
            foreach (var s in prof.Steps)
            {
                var c = list.Add(s.Title, s.Info, "", s, s.Def); c.Height = Sc(58);
                if (s.Delicate) c.SetBadge("Pide confirmación", 2);
                c.CheckedChanged += delegate { Count(); };
            }
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(190), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Ejecutar perfil", true, 160); var bNone = Btn("Desmarcar todo", false, 130); var bAll = Btn("Marcar todo", false, 120);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)), Text = "Se pide una confirmación antes de empezar y otra para los pasos delicados." };
            bar.Controls.AddRange(new Control[] { bGo, bNone, bAll, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bNone, bAll }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            big = new BigBar(Sc);
            Compose(list, big, logHost, bar, strip); place(); Count();
            bGo.Click += delegate { Go(); };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bAll.Click += delegate { foreach (var c in list.Cards) c.Checked = true; };
        }

        void Count()
        {
            int n = list.Checked.Count();
            strip.Set(n.ToString(), n == 1 ? "paso para ejecutar" : "pasos para ejecutar", "uno tras otro, en este orden  ·  si un paso falla, sigue con el siguiente", n > 0 ? Brand.Green : Brand.Muted);
        }

        void L(string s)
        {
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(Profiles.LogFile, s + "\r\n", new UTF8Encoding(false)); } catch { }
            UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        void Go()
        {
            if (busy) return;
            var sel = list.Checked.Select(c => (ProfStep)c.Data).ToList(); if (sel.Count == 0) { st.Text = "Marca al menos un paso."; return; }
            if (GigaBox.Show(this, "Se ejecutará «" + prof.Name + "» con " + sel.Count + " pasos, en este orden:\n\n" + string.Join("\n", sel.Select((s, i) => "  " + (i + 1) + ". " + s.Title).ToArray()) +
                "\n\nPuede tardar bastante y algunos pasos piden reiniciar al final. Si un paso falla, sigue con el siguiente.", "Ejecutar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            // confirmaciones de los pasos delicados, todas ahora: así el perfil corre sin interrumpirse después
            foreach (var s in sel.Where(x => x.Delicate && x.Confirm != null).ToList())
            {
                string msg = null; Cursor = Cursors.WaitCursor; st.Text = "Revisando «" + s.Title + "»…"; Application.DoEvents();
                try { msg = s.Confirm(); } catch { } finally { Cursor = Cursors.Default; }
                if (msg == null) continue;
                if (GigaBox.Show(this, msg + "\n\n¿Incluir este paso?", s.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { sel.Remove(s); }
            }
            if (sel.Count == 0) { st.Text = "No quedó ningún paso."; return; }
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true; big.Start(); Brand.Plain(this, true);
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(Profiles.LogFile, "\r\n==== Perfil «" + prof.Name + "» · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · " + Environment.MachineName + " · Caja " + AppInfo.Version + " ====\r\n", new UTF8Encoding(false)); } catch { }
            var th = Brand.Work(this, delegate ()
            {
                int ok = 0, n = sel.Count; var failed = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var s = sel[i]; int ci = i;
                    UI(delegate { st.Text = "Paso " + (ci + 1) + " de " + n + ": " + s.Title + "…"; big.Step(ci / (double)n, (ci + 1) / (double)n, s.Title, "Paso " + (ci + 1) + " de " + n); });
                    Brand.Percent(this, ci * 100 / n); L("▶ " + (ci + 1) + "/" + n + "  " + s.Title);
                    bool good = false;
                    try
                    {
                        good = s.Run(L, delegate (double f, string detail)
                        {
                            UI(delegate { big.Step((ci + f) / n, (ci + 1) / (double)n, s.Title, detail); });
                        });
                    }
                    catch (Exception ex) { L("   ✖ error: " + ex.Message); }
                    if (good) ok++; else failed.Add(s.Title);
                }
                Brand.Percent(this, 100);
                UI(delegate { big.Finish(ok == n ? "Perfil terminado" : "Perfil terminado, con avisos", ok + " de " + n + " pasos sin problemas"); });
                L(""); L("Terminado: " + ok + " de " + n + " pasos sin problemas.");
                UI(delegate { log.AppendText("(registro guardado en " + Profiles.LogFile + ")\n"); });
                Brand.Done(this, ok == n ? "Perfil terminado" : "Perfil terminado, con avisos",
                    ok + " de " + n + " pasos sin problemas." + (failed.Count > 0 ? "\n\nCon avisos:\n" + string.Join("\n", failed.Select(f => "  • " + f).ToArray()) : "") + "\n\nSi se instalaron programas o se cambiaron ajustes, conviene reiniciar el equipo.", ok == n);
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado"; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
