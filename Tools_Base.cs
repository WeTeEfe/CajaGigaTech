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
        protected RichTextBox log, state; Panel stHost; FlowLayoutPanel btns; List<Button> all = new List<Button>(); volatile bool busy; Label status;
        public Func<List<Item>> StateProvider;
        public string StateTitle = "Estado actual";

        public ActionForm(string title, string subtitle, int w, int h, int stateHeight) : base(title, subtitle, w, h)
        {
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Brand.Panel, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(4), Sc(12), Sc(8)) }; logHost.Controls.Add(log);
            state = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Brand.Panel, BorderStyle = BorderStyle.None };
            stHost = new Panel { Dock = DockStyle.Top, Height = Sc(stateHeight), Padding = new Padding(Sc(12), Sc(8), Sc(12), Sc(2)), Visible = stateHeight > 0 }; stHost.Controls.Add(state);
            // columna de acciones a la izquierda; a la derecha el estado (arriba) y el registro (abajo)
            btns = new FlowLayoutPanel { Dock = DockStyle.Left, Width = Sc(300), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(8), Sc(8), Sc(4), Sc(8)) };
            status = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            Compose(logHost, stHost, btns, status);
            Shown += delegate { RefreshState(); };
        }

        protected void Log(string s)
        {
            UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        public void AddAction(string text, Action<Action<string>> run, string confirm, bool primary, int width)
        {
            var b = Btn(text, primary, 256); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); all.Add(b);
            b.Height = Sc(text.Length > 30 ? 48 : 34); b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            b.Click += delegate
            {
                if (busy) return;
                if (confirm != null && MessageBox.Show(this, confirm, text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                busy = true; foreach (var x in all) x.Enabled = false; status.Text = "Trabajando…"; log.AppendText("\n▶ " + text + "\n");
                var th = Brand.Work(this, delegate ()
                {
                    try { run(Log); } catch (Exception ex) { Log("ERROR: " + ex.Message); }
                    UI(delegate { busy = false; foreach (var x in all) x.Enabled = true; status.Text = "Listo"; RefreshState(); });
                });
                th.IsBackground = true; th.Start();
            };
            btns.Controls.Add(b);
        }
        // Titulo de grupo en la columna de acciones (ordena los botones por tema)
        public void AddGroup(string title)
        {
            btns.Controls.Add(new Label { Text = title, AutoSize = false, Size = new Size(Sc(256), Sc(24)), Margin = new Padding(Sc(4), Sc(btns.Controls.Count == 0 ? 0 : 10), Sc(4), 0), Font = Brand.Sub(9.5f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft });
        }
        public void AddAction(string text, Action<Action<string>> run) { AddAction(text, run, null, false, 170); }
        public void AddAction(string text, Action<Action<string>> run, string confirm) { AddAction(text, run, confirm, false, 170); }

        public void RefreshState()
        {
            if (StateProvider == null) return;
            var th = Brand.Work(this, delegate ()
            {
                List<Item> items; try { items = StateProvider(); } catch (Exception ex) { items = new List<Item> { new Item("", "No se pudo leer el estado", ex.Message) }; }
                UI(delegate { ReportRender.Render(state, items, Sc(220)); FitState(); });
            });
            th.IsBackground = true; th.Start();
        }

        // El panel de estado crece hasta mostrar todo su contenido (sin scroll), con tope del 70 % de la ventana
        int minState = -1;
        void FitState()
        {
            if (!stHost.Visible) return;
            if (minState < 0) minState = stHost.Height;
            try
            {
                int need = state.GetPositionFromCharIndex(Math.Max(0, state.TextLength - 1)).Y + state.Font.Height * 2 + Sc(26);
                int max = (int)((ClientSize.Height - Sc(110)) * 0.7);
                stHost.Height = Math.Max(minState, Math.Min(need, Math.Max(minState, max)));
            }
            catch { }
        }
    }

    // ------------------------------------------------------------ ventana de informe (se recalcula con "Actualizar")
    class ReportForm : ToolBase
    {
        RichTextBox box; List<Item> items = new List<Item>(); Label st; Func<List<Item>> collect; string title;

        public ReportForm(string title, string subtitle, Func<List<Item>> collect) : this(title, subtitle, collect, 700, 560) { }
        public ReportForm(string title, string subtitle, Func<List<Item>> collect, int w, int h) : base(title, subtitle, w, h)
        {
            this.collect = collect; this.title = title;
            box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Brand.Panel, DetectUrls = false };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(6)) }; host.Controls.Add(box);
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
                UI(delegate { items = r; ReportRender.Render(box, items, Sc(250)); st.Text = "Listo"; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
