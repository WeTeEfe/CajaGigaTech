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
    // ------------------------------------------------------------ utilidades de sistema
    static class Sys
    {
        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        static Encoding Oem()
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
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } if (log != null) log("Tiempo agotado."); return -1; }
                    p.WaitForExit(); return p.ExitCode;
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
                if (linea.IndexOf("alterna", StringComparison.OrdinalIgnoreCase) < 0 || linea.IndexOf("actual", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var m = System.Text.RegularExpressions.Regex.Match(linea, @"0x([0-9a-fA-F]+)");
                if (m.Success) return Convert.ToInt32(m.Groups[1].Value, 16);
            }
            return -1;
        }
    }

    // ------------------------------------------------------------ dibujo de informes (secciones + etiqueta/valor)
    static class ReportRender
    {
        public static void Render(RichTextBox box, List<Item> items, int tab)
        {
            box.Clear(); string sec = null;
            Font fSec = Brand.Title(11f), fLab = Brand.Body(9f), fVal = new Font(Brand.Body(9f), FontStyle.Bold);
            foreach (var it in items)
            {
                if (it.Sec != sec && !string.IsNullOrEmpty(it.Sec))
                {
                    if (sec != null) Add(box, "\n", fLab, Brand.Dark);
                    Add(box, it.Sec + "\n", fSec, Brand.Green); sec = it.Sec;
                }
                Add(box, "  " + it.Label, fLab, Color.FromArgb(110, 110, 110));
                Color c = Brand.Dark; string v = it.Value ?? "";
                if (v.StartsWith("✔")) c = Brand.Green; else if (v.StartsWith("✖")) c = Color.FromArgb(200, 30, 30); else if (v.StartsWith("⚠")) c = Color.FromArgb(200, 120, 0);
                Add(box, "\t" + v + "\n", fVal, c);
            }
            // Sangría francesa: si un valor largo se parte en varias líneas, las siguientes quedan alineadas bajo la columna del valor
            box.SelectAll(); box.SelectionTabs = new[] { tab }; box.SelectionIndent = 0; box.SelectionHangingIndent = tab; box.Select(0, 0); box.ScrollToCaret();
        }
        static void Add(RichTextBox box, string t, Font f, Color c)
        {
            box.SelectionStart = box.TextLength; box.SelectionLength = 0; box.SelectionFont = f; box.SelectionColor = c; box.AppendText(t);
        }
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
        protected void SideGroup(FlowLayoutPanel p, string title)
        {
            p.Controls.Add(new Label { Text = title, AutoSize = false, Size = new Size(Sc(246), Sc(24)), Margin = new Padding(Sc(4), Sc(p.Controls.Count == 0 ? 0 : 10), Sc(4), 0), Font = Brand.Sub(9.5f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft });
        }
        protected void SideAdd(FlowLayoutPanel p, Button b)
        {
            b.Size = new Size(Sc(246), Sc(34)); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            p.Controls.Add(b);
        }

        protected Button Btn(string text, bool primary, int w)
        {
            var b = new Button { Text = text, Size = new Size(Sc(w), Sc(30)) }; Brand.StyleButton(b, primary); return b;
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
        public string StateTitle { get { return state.DefaultTitle; } set { state.DefaultTitle = value; } }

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
            Compose(right, btns, status);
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
                var b = c as Button; if (b == null) continue;
                int lines = TextRenderer.MeasureText(b.Text, b.Font, new Size(w - Sc(26), 1000), TextFormatFlags.WordBreak).Height;
                b.Height = Math.Max(Sc(36), lines + Sc(16));
            }
            btns.ResumeLayout();
        }

        public void AddAction(string text, Action<Action<string>> run, string confirm, bool primary, int width)
        {
            var b = Btn(text, primary, 256); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); all.Add(b);
            b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            if (confirm != null) tips.SetToolTip(b, "Pide confirmación antes de hacerlo.");
            b.Click += delegate
            {
                if (busy) return;
                if (confirm != null && MessageBox.Show(this, confirm, text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                busy = true; foreach (var x in all) x.Enabled = false; status.Text = "Trabajando…"; SetLog(true); log.AppendText((log.TextLength > 0 ? "\n" : "") + "▶ " + text + "\n"); Brand.Status(this, text);
                var th = Brand.Work(this, delegate ()
                {
                    try { run(Log); } catch (Exception ex) { Log("ERROR: " + ex.Message); }
                    UI(delegate { busy = false; foreach (var x in all) x.Enabled = true; status.Text = "Listo"; RefreshState(); });
                });
                th.IsBackground = true; th.Start();
            };
            btns.Controls.Add(b); if (IsHandleCreated) FitButtons();
        }
        // Titulo de grupo en la columna de acciones (ordena los botones por tema)
        public void AddGroup(string title)
        {
            var l = new Label { Text = title, AutoSize = false, Size = new Size(Sc(256), Sc(26)), Margin = new Padding(Sc(4), Sc(btns.Controls.Count == 0 ? 0 : 12), Sc(4), Sc(2)), Font = Brand.Sub(9.5f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft };
            l.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(Color.FromArgb(201, 209, 203))) e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1); };
            btns.Controls.Add(l);
        }
        public void AddAction(string text, Action<Action<string>> run) { AddAction(text, run, null, false, 170); }
        public void AddAction(string text, Action<Action<string>> run, string confirm) { AddAction(text, run, confirm, false, 170); }

        public void RefreshState()
        {
            if (StateProvider == null) return;
            var th = Brand.Work(this, delegate ()
            {
                List<Item> items; try { items = StateProvider(); } catch (Exception ex) { items = new List<Item> { new Item("", "No se pudo leer el estado", ex.Message) }; }
                UI(delegate { state.Set(items); });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ------------------------------------------------------------ ventana de informe (se recalcula con "Actualizar")
    class ReportForm : ToolBase
    {
        ItemsView box; List<Item> items = new List<Item>(); Label st; Func<List<Item>> collect; string title;

        public ReportForm(string title, string subtitle, Func<List<Item>> collect) : this(title, subtitle, collect, 700, 560) { }
        public ReportForm(string title, string subtitle, Func<List<Item>> collect, int w, int h) : base(title, subtitle, w, h)
        {
            this.collect = collect; this.title = title;
            box = new ItemsView(Sc) { Dock = DockStyle.Fill, DefaultTitle = title };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Sc(2), 0, 0) }; host.Controls.Add(box);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            var bRef = Btn("Actualizar", true, 104); var bCopy = Btn("Copiar", false, 104); var bSave = Btn("Guardar .txt", false, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bRef, bCopy, bSave, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRef, bCopy, bSave }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar); place();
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
            var th = Brand.Work(this, delegate ()
            {
                List<Item> r; try { r = collect(); } catch (Exception ex) { r = new List<Item> { new Item("Error", "No se pudo leer", ex.Message) }; }
                UI(delegate { items = r; box.Set(items); st.Text = "Listo"; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
