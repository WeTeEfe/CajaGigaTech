using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ------------------------------------------------------------ control de instalaciones en lote (pausar / saltar / detener)
    // Solo actúa mientras una pantalla lo activa con Begin(); el resto de Sys.Run no se ve afectado.
    static class InstallCtl
    {
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
        public static volatile bool Active, Paused, SkipCur, StopAll;
        static Process cur; static readonly object lk = new object();

        public static void Begin() { Paused = false; SkipCur = false; StopAll = false; Active = true; }
        public static void End() { Active = false; Paused = false; SkipCur = false; StopAll = false; lock (lk) cur = null; }
        public static void NextProgram() { SkipCur = false; while (Paused && !StopAll) Thread.Sleep(200); }   // al empezar cada programa: espera si está en pausa
        public static void Register(Process p) { if (Active) lock (lk) cur = p; }
        public static void Unregister(Process p) { lock (lk) if (cur == p) cur = null; }

        public static void Skip() { if (Paused) SetPaused(false); SkipCur = true; }
        public static void Stop() { StopAll = true; Skip(); }
        public static void SetPaused(bool pause)
        {
            Paused = pause;
            Process p; lock (lk) p = cur; if (p == null) return;
            foreach (int pid in Tree(p.Id))
            {
                try { using (var q = Process.GetProcessById(pid)) { if (pause) NtSuspendProcess(q.Handle); else NtResumeProcess(q.Handle); } } catch { }
            }
        }
        // el proceso y todos sus descendientes (los instaladores lanzan otros procesos)
        static List<int> Tree(int root)
        {
            var all = new Dictionary<int, int>();
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process"))
                    foreach (System.Management.ManagementObject o in s.Get()) all[Convert.ToInt32(o["ProcessId"])] = Convert.ToInt32(o["ParentProcessId"]);
            }
            catch { }
            var r = new List<int> { root };
            for (int i = 0; i < r.Count; i++) foreach (var kv in all) if (kv.Value == r[i] && !r.Contains(kv.Key)) r.Add(kv.Key);
            return r;
        }
        public static void KillTree(Process p)
        {
            try { foreach (int pid in Tree(p.Id).AsEnumerable().Reverse()) { try { using (var q = Process.GetProcessById(pid)) { if (Paused) NtResumeProcess(q.Handle); q.Kill(); } } catch { } } } catch { }
            try { p.Kill(); } catch { }
        }
    }

    // ------------------------------------------------------------ utilidades de sistema
    static class Sys
    {
        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        public static Encoding Oem()
        {
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { return Encoding.Default; }
        }

        // Ejecuta un programa y devuelve su codigo de salida; cada linea de salida va a log. unicode = salida UTF-16 (sfc.exe)
        public static int Run(string exe, string args, Action<string> log, int timeoutMs, bool unicode)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                psi.StandardOutputEncoding = unicode ? Encoding.Unicode : Oem(); psi.StandardErrorEncoding = psi.StandardOutputEncoding;
                using (var p = Process.Start(psi))
                {
                    DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null || log == null) return;
                        string t = e.Data.Replace("\0", "").TrimEnd('\r', '\n', ' ');
                        if (t.Trim().Length > 0) log(t);
                    };
                    p.OutputDataReceived += h; p.ErrorDataReceived += h; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    InstallCtl.Register(p);
                    try
                    {
                        // el tiempo en pausa no cuenta para el límite; «Saltar» o «Detener» matan el proceso y sus hijos
                        long ms = 0;
                        while (!p.WaitForExit(250))
                        {
                            if (InstallCtl.Active && InstallCtl.SkipCur) { InstallCtl.KillTree(p); if (log != null) log("Omitido."); return -5; }
                            if (!InstallCtl.Paused) ms += 250;
                            if (ms >= timeoutMs) { InstallCtl.KillTree(p); if (log != null) log("Tiempo agotado."); return -1; }
                        }
                        p.WaitForExit(); return p.ExitCode;
                    }
                    finally { InstallCtl.Unregister(p); }
                }
            }
            catch (Exception ex) { if (log != null) log("No se pudo ejecutar " + exe + ": " + ex.Message); return -2; }
        }

        public static int Run(string exe, string args, Action<string> log) { return Run(exe, args, log, 600000, false); }

        public static string Out(string exe, string args, int timeoutMs)
        {
            var sb = new StringBuilder(); Run(exe, args, delegate (string s) { lock (sb) sb.AppendLine(s); }, timeoutMs, false); return sb.ToString();
        }
        public static string Out(string exe, string args) { return Out(exe, args, 60000); }

        public static string Fmt(long b)
        {
            double g = b / 1073741824.0; if (g >= 1) return g.ToString("0.0") + " GB";
            double m = b / 1048576.0; if (m >= 1) return m.ToString("0.0") + " MB";
            return Math.Max(0, (long)Math.Ceiling(b / 1024.0)) + " KB";
        }

        // Valor "actual" (corriente alterna) de un ajuste de powercfg /q: se busca LÍNEA POR LÍNEA la que diga
        // "alterna" y "actual" (nunca cruzando líneas, y nunca por una coincidencia parcial de "AC" dentro de una
        // palabra como "configuración"), y de esa línea se saca el 0x... Devuelve el porcentaje, o -1 si no se halló.
        public static int PowercfgAcPercent(string salidaQ)
        {
            foreach (string linea in salidaQ.Split('\n'))
            {
                bool es = linea.IndexOf("alterna", StringComparison.OrdinalIgnoreCase) >= 0 && linea.IndexOf("actual", StringComparison.OrdinalIgnoreCase) >= 0;
                bool en = linea.IndexOf("Current AC Power", StringComparison.OrdinalIgnoreCase) >= 0;      // Windows en inglés
                if (!es && !en) continue;
                var m = System.Text.RegularExpressions.Regex.Match(linea, @"0x([0-9a-fA-F]+)");
                if (m.Success) return Convert.ToInt32(m.Groups[1].Value, 16);
            }
            return -1;
        }
    }

    // ------------------------------------------------------------ texto plano de informes (para copiar / guardar)
    static class ReportRender
    {
        public static string Plain(string title, List<Item> items)
        {
            var sb = new StringBuilder(); string sec = null;
            sb.AppendLine(title.ToUpperInvariant() + " · GigaTech · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm")); sb.AppendLine();
            foreach (var it in items)
            {
                if (it.Sec != sec && !string.IsNullOrEmpty(it.Sec)) { if (sec != null) sb.AppendLine(); sb.AppendLine("[" + it.Sec + "]"); sec = it.Sec; }
                sb.AppendLine("  " + (it.Label ?? "").PadRight(32) + it.Value);
            }
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------ base de las ventanas de herramienta
    class ToolBase : Form
    {
        protected float k; protected int Sc(int v) { return (int)Math.Round(v * k); }
        Control header;

        protected ToolBase(string title, string subtitle, int w, int h)
        {
            k = DeviceDpi / 96f;
            Text = title + " · GigaTech";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Sc(w), Sc(h)); MinimumSize = new Size(Sc(Math.Min(w, 560)), Sc(Math.Min(h, 380)));
            BackColor = Brand.Bg; Font = Brand.Body(9f);
            header = Brand.Header(title, subtitle, Sc);
        }

        // Se agregan primero el control que rellena y despues los anclados; la cabecera siempre al final
        protected void Compose(params Control[] fillFirst)
        {
            foreach (var c in fillFirst) Controls.Add(c);
            Controls.Add(header);
        }

        // Columna de botones a la izquierda, con titulos de grupo (para ventanas con lista o editor a la derecha)
        protected FlowLayoutPanel SidePanel()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Left, Width = Sc(290), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(8), Sc(8), Sc(4), Sc(8)) };
        }
        protected Button Btn(string text, bool primary, int w)
        {
            var b = new Button { Text = text, Size = new Size(Sc(w), Sc(30)) }; Brand.StyleButton(b, primary); return b;
        }

        // Crece en alto (una sola vez, al abrir) lo que le falte al contenido, sin pasarse de la pantalla, y se vuelve a centrar.
        // Así las ventanas no quedan anchas y bajas con barra de desplazamiento cuando en Full HD sobra alto.
        bool grown;
        public void GrowToFit(int missing)
        {
            if (grown) return;
            grown = true;     // solo con lo primero que se muestra: después no se mueve mientras se usa
            if (missing <= 0 || WindowState != FormWindowState.Normal) return;
            var wa = Screen.FromControl(this).WorkingArea;
            int h = Math.Min(Height + missing + Sc(8), wa.Height - Sc(40));
            if (h <= Height) return;
            Bounds = new Rectangle(Left, Math.Max(wa.Top + Sc(20), wa.Top + (wa.Height - h) / 2), Width, h);
        }

        protected void UI(Action a)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(a); } catch { } } else a();
        }
    }

    // ------------------------------------------------------------ ventana "botones de accion + estado + registro"
    class ActionForm : ToolBase
    {
        // Disposición: columna de acciones a la izquierda (agrupadas, a todo el ancho); a la derecha el ESTADO en tarjetas
        // ocupa casi todo, y el REGISTRO de lo que se hizo va abajo, plegado hasta que se ejecuta una acción.
        protected RichTextBox log; protected ItemsView state; Panel logHost, logHead; Label logTitle; FlowLayoutPanel btns; List<Button> all = new List<Button>(); volatile bool busy; Label status;
        bool logOpen; ToolTip tips = new ToolTip();
        public Func<List<Item>> StateProvider;
        // Veredicto opcional sacado del estado: se muestra en un banner grande arriba (gira mientras se lee el estado)
        public Func<List<Item>, Verdict> VerdictProvider; protected string BusyTitle = "Revisando…", BusyLine = "Leyendo el estado del equipo"; protected VerdictBanner banner;

        // ---- Resultado de la acción en curso (lo muestra el aviso de «Terminado»)
        List<string> runLines = new List<string>(); string resTitle, resDetail; bool resOk = true, resSet;
        // La acción puede dar su propio resultado (si no, se usa la última línea del registro y se buscan errores)
        protected void Result(string title, string detail, bool ok) { resTitle = title; resDetail = detail; resOk = ok; resSet = true; }
        protected List<string> RunLines { get { lock (runLines) return new List<string>(runLines); } }

        // ---- Opciones de encender/apagar: se marca la que está puesta ahora (se revisa con el estado)
        class Mark { public Button B; public Func<bool> On; public string Text; public bool Primary; public bool Now; }
        List<Mark> marks = new List<Mark>();
        protected void Current(Button b, Func<bool> isOn) { if (b != null) marks.Add(new Mark { B = b, On = isOn, Text = b.Text, Primary = b.FlatAppearance.BorderSize == 0 }); }
        void ApplyMarks()
        {
            foreach (var m in marks)
            {
                var b = m.B; if (b.IsDisposed) continue;
                b.Text = m.Now ? "✔  " + m.Text + "   · actual" : m.Text;
                if (m.Now && b.Enabled)
                {
                    b.BackColor = Color.FromArgb(214, 236, 210); b.ForeColor = Brand.Primary;
                    b.FlatAppearance.BorderSize = 2; b.FlatAppearance.BorderColor = Brand.Green; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(200, 228, 196);
                }
                else
                {   // estilo normal (sin volver a llamar a StyleButton, que sumaría otro manejador)
                    b.FlatAppearance.BorderSize = m.Primary ? 0 : 1; b.FlatAppearance.BorderColor = Color.FromArgb(190, 190, 190);
                    b.FlatAppearance.MouseOverBackColor = m.Primary ? Brand.PrimaryHover : Color.FromArgb(228, 232, 229);
                    if (b.Enabled) { b.BackColor = m.Primary ? Brand.Primary : Brand.Panel; b.ForeColor = m.Primary ? Color.White : Brand.Dark; }
                }
            }
            if (marks.Count > 0) FitButtons();
        }

        public ActionForm(string title, string subtitle, int w, int h, int stateHeight) : base(title, subtitle, w, h)
        {
            state = new ItemsView(Sc) { Dock = DockStyle.Fill, Visible = stateHeight > 0 };
            // registro plegable
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(8)), BackColor = Brand.Bg }; var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log); logBody.Controls.Add(logFrame);
            logHead = new Panel { Dock = DockStyle.Top, Height = Sc(26), Cursor = Cursors.Hand, BackColor = Brand.Bg };
            logTitle = new Label { Dock = DockStyle.Fill, Text = "▸  Registro de lo que se hizo", Font = Brand.Body(8.5f), ForeColor = Brand.Primary, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Sc(12), 0, 0, 0), Cursor = Cursors.Hand };
            var logCopy = new LinkLabel { Dock = DockStyle.Right, Width = Sc(60), Text = "Copiar", Font = Brand.Body(8.5f), LinkColor = Brand.Muted, ActiveLinkColor = Brand.Primary, TextAlign = ContentAlignment.MiddleLeft, LinkBehavior = LinkBehavior.HoverUnderline };
            logCopy.Click += delegate { try { if (log.Text.Trim().Length > 0) { Clipboard.SetText(log.Text); status.Text = "Registro copiado"; } } catch { } };
            logHead.Controls.Add(logTitle); logHead.Controls.Add(logCopy);
            logHost = new Panel { Dock = DockStyle.Bottom, BackColor = Brand.Bg }; logHost.Controls.Add(logBody); logHost.Controls.Add(logHead);
            EventHandler toggle = delegate { SetLog(!logOpen); }; logHead.Click += toggle; logTitle.Click += toggle;
            SetLog(false);
            // columna de acciones
            btns = new FlowLayoutPanel { Dock = DockStyle.Left, Width = Sc(316), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(12), Sc(10), Sc(4), Sc(8)), BackColor = Brand.Bg };
            btns.ClientSizeChanged += delegate { FitButtons(); };
            status = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Sc(2), 0, 0) }; right.Controls.Add(state); right.Controls.Add(logHost);
            banner = new VerdictBanner(Sc) { Visible = false };
            Compose(right, btns, status, banner);
            Shown += delegate { RefreshState(); FitButtons(); };
        }

        void SetLog(bool open)
        {
            logOpen = open; logHost.Height = open ? Sc(190) : Sc(26);
            logTitle.Text = (open ? "▾" : "▸") + "  Registro de lo que se hizo";
        }

        // sfc, DISM, chkdsk… imprimen su avance como «Verificación 45 % completado» o «[====  30,0%  ]»: se pasa a la barra de progreso
        static readonly System.Text.RegularExpressions.Regex PctLine = new System.Text.RegularExpressions.Regex(@"(\d{1,3})(?:[.,]\d)?\s*%", System.Text.RegularExpressions.RegexOptions.Compiled);
        protected void Log(string s)
        {
            if (s != null && (s.IndexOf("complet", StringComparison.OrdinalIgnoreCase) >= 0 || (s.IndexOf('[') >= 0 && s.IndexOf(']') >= 0) || s.IndexOf("verific", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("progres", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var m = PctLine.Match(s); int v;
                if (m.Success && int.TryParse(m.Groups[1].Value, out v) && v >= 0 && v <= 100) Brand.Percent(this, v);
            }
            lock (runLines) runLines.Add(s ?? "");
            UI(delegate { if (!logOpen) SetLog(true); log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        // Los botones ocupan todo el ancho de la columna; la altura se ajusta al texto (dos líneas si hace falta)
        int BtnW() { return Math.Max(Sc(120), btns.ClientSize.Width - btns.Padding.Horizontal - Sc(8)); }
        void FitButtons()
        {
            int w = BtnW(); btns.SuspendLayout();
            foreach (Control c in btns.Controls)
            {
                c.Width = w;
                var cb = c as CheckBox;
                if (cb != null) { cb.Height = TextRenderer.MeasureText(cb.Text, cb.Font, new Size(w - Sc(24), 1000), TextFormatFlags.WordBreak).Height + Sc(8); continue; }
                var b = c as Button; if (b == null) continue;
                int lines = TextRenderer.MeasureText(b.Text, b.Font, new Size(w - Sc(26), 1000), TextFormatFlags.WordBreak).Height;
                b.Height = Math.Max(Sc(36), lines + Sc(16));
            }
            btns.ResumeLayout();
        }

        // Sin resultado propio: se avisa con la última línea del registro; si alguna línea parece un error, el aviso sale en ámbar
        static readonly string[] Bad = { "ERROR", "No se pudo", "no se pudo", "✖", "⚠", "Acceso denegado", "denegado", "falló", "Error " };
        void Finish(string action, DateTime t0)
        {
            var lines = RunLines.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("▶")).ToList();
            string title = resTitle, detail = resDetail; bool ok = resOk;
            if (!resSet)
            {
                var bad = lines.Where(x => Bad.Any(b => x.IndexOf(b, StringComparison.Ordinal) >= 0)).ToList();
                ok = bad.Count == 0;
                title = (ok ? "Listo: " : "Terminó con avisos: ") + action;
                detail = ok ? (lines.Count > 0 ? lines[lines.Count - 1] : "") : string.Join("\n", bad.Take(3).ToArray()) + (bad.Count > 3 ? "\n… (ver el registro)" : "");
            }
            if (detail != null && detail.Length > 600) detail = detail.Substring(0, 600) + "…";
            // las acciones rápidas que salen bien solo avisan abajo (sin ventana); las largas, las que dan resultado y las que fallan, con ventana
            if (resSet || !ok || (DateTime.Now - t0).TotalSeconds >= 3) Brand.Done(this, title, detail, ok);
            UI(delegate { status.Text = (ok ? "✔ " : "⚠ ") + title + "  ·  " + DateTime.Now.ToString("HH:mm"); status.ForeColor = ok ? Brand.Primary : Color.FromArgb(190, 110, 0); });
        }

        public Button AddAction(string text, Action<Action<string>> run, string confirm, bool primary, int width)
        {
            var b = Btn(text, primary, 256); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); all.Add(b);
            b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            if (confirm != null) tips.SetToolTip(b, "Pide confirmación antes de hacerlo.");
            b.Click += delegate
            {
                if (busy) return;
                if (confirm != null && GigaBox.Show(this, confirm, text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                lock (runLines) runLines.Clear(); resSet = false; resOk = true; resTitle = resDetail = null; DateTime t0 = DateTime.Now;
                busy = true; foreach (var x in all) x.Enabled = false; status.Text = "Trabajando…"; status.ForeColor = Brand.Muted; SetLog(true); log.AppendText((log.TextLength > 0 ? "\n" : "") + "▶ " + text + "\n"); Brand.Plain(this, true);
                var th = Brand.Work(this, delegate ()
                {
                    try { run(Log); } catch (Exception ex) { Log("ERROR: " + ex.Message); }
                    Finish(text, t0);
                    UI(delegate { busy = false; foreach (var x in all) x.Enabled = true; ApplyMarks(); RefreshState(); });
                });
                th.IsBackground = true; th.Start();
            };
            btns.Controls.Add(b); if (IsHandleCreated) FitButtons();
            return b;
        }
        // Botón para detener la acción en curso: solo se puede pulsar mientras hay una (la acción lo activa y desactiva)
        protected Button AddStop(string text, Action stop)
        {
            var b = Btn(text, false, 256); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0); b.Enabled = false;
            b.Click += delegate { b.Enabled = false; stop(); }; btns.Controls.Add(b); return b;
        }
        // Titulo de grupo en la columna de acciones (ordena los botones por tema)
        public void AddGroup(string title)
        {
            var l = new Label { Text = title, AutoSize = false, Size = new Size(Sc(256), Sc(26)), Margin = new Padding(Sc(4), Sc(btns.Controls.Count == 0 ? 0 : 12), Sc(4), Sc(2)), Font = Brand.Sub(9.5f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft };
            l.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(Color.FromArgb(201, 209, 203))) e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1); };
            btns.Controls.Add(l);
        }
        // Opción marcable en la columna de acciones (se lee con Checked desde la acción)
        protected CheckBox AddCheck(string text, bool on)
        {
            var c = new CheckBox { Text = text, Checked = on, AutoSize = false, Font = Brand.Body(8.5f), ForeColor = Brand.Dark, Margin = new Padding(Sc(8), Sc(2), Sc(4), Sc(2)), Cursor = Cursors.Hand };
            c.Size = new Size(Sc(256), Sc(34)); btns.Controls.Add(c);
            return c;
        }
        public Button AddAction(string text, Action<Action<string>> run) { return AddAction(text, run, null, false, 170); }
        public Button AddAction(string text, Action<Action<string>> run, string confirm) { return AddAction(text, run, confirm, false, 170); }

        public void RefreshState()
        {
            if (StateProvider == null) return;
            if (VerdictProvider != null) { banner.Visible = true; banner.Busy(BusyTitle, BusyLine, ""); }
            var th = Brand.Work(this, delegate ()
            {
                List<Item> items; try { items = StateProvider(); } catch (Exception ex) { items = new List<Item> { new Item("", "No se pudo leer el estado", ex.Message) }; }
                foreach (var m in marks) { try { m.Now = m.On(); } catch { m.Now = false; } }   // después del estado: puede usar lo que este leyó
                Verdict v = null;
                if (VerdictProvider != null) try { v = VerdictProvider(items); } catch { v = null; }
                UI(delegate
                {
                    if (VerdictProvider != null) banner.Set(v ?? new Verdict(0, "Sin datos", "No se pudo sacar un resultado del estado", "", "", ""));
                    state.Set(items); ApplyMarks();
                    // lo que falta para ver todo el estado o todos los botones (lo que sea más)
                    int btnsH = 0; foreach (Control c in btns.Controls) btnsH = Math.Max(btnsH, c.Bottom + c.Margin.Bottom - btns.AutoScrollPosition.Y);
                    GrowToFit(Math.Max(state.Visible ? state.MissingHeight : 0, btnsH + btns.Padding.Bottom - btns.ClientSize.Height));
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ------------------------------------------------------------ ventana de informe (se recalcula con "Actualizar")
    class ReportForm : ToolBase
    {
        ItemsView box; List<Item> items = new List<Item>(); Label st; Func<List<Item>> collect; string title;
        Func<List<Item>, Verdict> verdict; VerdictBanner banner;

        public ReportForm(string title, string subtitle, Func<List<Item>> collect) : this(title, subtitle, collect, 700, 560) { }
        public ReportForm(string title, string subtitle, Func<List<Item>> collect, int w, int h) : this(title, subtitle, collect, w, h, null) { }
        // verdict: resultado en un banner grande arriba (gira mientras lee)
        public ReportForm(string title, string subtitle, Func<List<Item>> collect, int w, int h, Func<List<Item>, Verdict> verdict) : base(title, subtitle, w, h)
        {
            this.collect = collect; this.title = title; this.verdict = verdict;
            box = new ItemsView(Sc) { Dock = DockStyle.Fill, DefaultTitle = title };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Sc(2), 0, 0) }; host.Controls.Add(box);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            var bRef = Btn("Actualizar", true, 104); var bCopy = Btn("Copiar", false, 104); var bSave = Btn("Guardar .txt", false, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bRef, bCopy, bSave, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRef, bCopy, bSave }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            if (verdict != null) { banner = new VerdictBanner(Sc); Compose(host, bar, banner); } else Compose(host, bar);
            place();
            bRef.Click += delegate { Cargar(); };
            bCopy.Click += delegate { Clipboard.SetText(ReportRender.Plain(title, items)); st.Text = "Copiado al portapapeles"; };
            bSave.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "Texto|*.txt", FileName = title.Replace(" ", "_") + "_" + Environment.MachineName + ".txt" })
                    if (d.ShowDialog() == DialogResult.OK) { File.WriteAllText(d.FileName, ReportRender.Plain(title, items), Encoding.UTF8); st.Text = "Guardado"; }
            };
            Shown += delegate { Cargar(); };
        }

        void Cargar()
        {
            st.Text = "Leyendo…";
            if (banner != null) banner.Busy("Revisando…", "Leyendo los datos del equipo", "");
            var th = Brand.Work(this, delegate ()
            {
                List<Item> r; try { r = collect(); } catch (Exception ex) { r = new List<Item> { new Item("Error", "No se pudo leer", ex.Message) }; }
                Verdict v = null; if (verdict != null) try { v = verdict(r); } catch { }
                UI(delegate
                {
                    if (banner != null) banner.Set(v ?? new Verdict(0, "Sin datos", "No se pudo sacar un resultado", "", "", ""));
                    items = r; box.Set(items); st.Text = "Listo"; GrowToFit(box.MissingHeight);
                });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
