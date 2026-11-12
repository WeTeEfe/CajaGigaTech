using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // Identidad visual de GigaTech: verde #18a008, lima #7ac70a, negro #232323,
    // tipografias Quadrillion (marca) y Arboria (texto). Los recursos van incrustados en el .exe.
    static class Brand
    {
        public static readonly Color Dark = Color.FromArgb(35, 35, 35);
        public static readonly Color Green = Color.FromArgb(24, 160, 8);
        public static readonly Color Lima = Color.FromArgb(122, 199, 10);
        public static readonly Color Primary = Color.FromArgb(31, 122, 65);
        public static readonly Color PrimaryHover = Color.FromArgb(42, 144, 84);
        public static readonly Color Bg = Color.FromArgb(212, 219, 214);
        public static readonly Color Panel = Color.FromArgb(236, 240, 237);
        public static readonly Color Muted = Color.FromArgb(160, 160, 160);

        static PrivateFontCollection pfc;

        static Stream Res(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        static void LoadFonts()
        {
            if (pfc != null) return;
            pfc = new PrivateFontCollection();
            foreach (string n in new[] { "Quadrillion-Sb.otf", "Arboria-Medium.otf" })
            {
                try
                {
                    using (Stream s = Res(n))
                    {
                        if (s == null) continue;
                        byte[] data = new byte[s.Length];
                        s.Read(data, 0, data.Length);
                        IntPtr mem = Marshal.AllocCoTaskMem(data.Length);   // debe seguir vivo mientras exista la fuente
                        Marshal.Copy(data, 0, mem, data.Length);
                        pfc.AddMemoryFont(mem, data.Length);
                    }
                }
                catch { }
            }
        }

        static Font Find(string part, float size, FontStyle style, string fallback)
        {
            try
            {
                LoadFonts();
                foreach (FontFamily f in pfc.Families)
                    if (f.Name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0 && f.IsStyleAvailable(style))
                        return new Font(f, size, style, GraphicsUnit.Point);
            }
            catch { }
            return new Font(fallback, size, style);
        }

        public static Font Title(float size) { return Find("Quadrillion", size, FontStyle.Regular, "Segoe UI Semibold"); }
        public static Font Body(float size) { return new Font("Segoe UI", size, FontStyle.Regular, GraphicsUnit.Point); }   // texto normal: legible y nativa de Windows
        public static Font Sub(float size) { return Find("Arboria", size, FontStyle.Regular, "Segoe UI"); }                // subtitulos cortos con el estilo de marca

        public static Image Logo(string resName)
        {
            try
            {
                using (Stream s = Res(resName))
                using (Image im = Image.FromStream(s))
                    return new Bitmap(im);
            }
            catch { return null; }
        }

        public static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            Color bg = primary ? Primary : Panel;
            Color fg = primary ? Color.White : Dark;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(190, 190, 190);
            b.FlatAppearance.MouseOverBackColor = primary ? PrimaryHover : Color.FromArgb(228, 232, 229);
            b.FlatAppearance.MouseDownBackColor = primary ? Green : Color.FromArgb(210, 216, 212);
            Action apply = delegate
            {
                if (b.Enabled) { b.BackColor = bg; b.ForeColor = fg; }
                else { b.BackColor = Color.FromArgb(222, 222, 222); b.ForeColor = Color.FromArgb(140, 140, 140); }
            };
            b.EnabledChanged += delegate { apply(); };
            apply();
        }

        // ---- Progreso: la linea lima bajo la cabecera se convierte en barra de progreso mientras hay trabajo en segundo plano
        static ProgressStrip FindStrip(Control c)
        {
            var s = c as ProgressStrip; if (s != null) return s;
            foreach (Control k in c.Controls) { var r = FindStrip(k); if (r != null) return r; }
            return null;
        }
        // Un hilo de trabajo que enciende la barra de su ventana mientras corre
        public static System.Threading.Thread Work(Control owner, System.Threading.ThreadStart body)
        {
            return new System.Threading.Thread(delegate ()
            {
                Busy(owner, 1);
                try { body(); } finally { Busy(owner, -1); }
            });
        }
        public static void Busy(Control owner, int delta)
        {
            try
            {
                if (owner == null || owner.IsDisposed) return;
                owner.BeginInvoke(new Action(delegate { var s = FindStrip(owner); if (s != null) s.Add(delta); }));
            }
            catch { }
        }
        // Porcentaje real (0-100); -1 vuelve al modo indeterminado
        public static void Percent(Control owner, int pct)
        {
            try
            {
                if (owner == null || owner.IsDisposed) return;
                owner.BeginInvoke(new Action(delegate { var s = FindStrip(owner); if (s != null) s.Pct = pct; }));
            }
            catch { }
        }
        // Texto que se escribe sobre la barra (qué se está haciendo); null/"" lo quita
        public static void Status(Control owner, string text)
        {
            try
            {
                if (owner == null || owner.IsDisposed) return;
                owner.BeginInvoke(new Action(delegate { var s = FindStrip(owner); if (s != null) s.Text = text ?? ""; }));
            }
            catch { }
        }

        // Barra de progreso VISIBLE de toda ventana: ocupa la parte baja de la cabecera. En reposo es la línea lima de siempre;
        // mientras hay trabajo se ve una barra con relleno y, si se conoce, el porcentaje y lo que se está haciendo.
        class ProgressStrip : Control
        {
            int count; public int Pct = -1; float pos; System.Windows.Forms.Timer t; string text = "";
            public override string Text { get { return text; } set { text = value ?? ""; Invalidate(); } }
            public ProgressStrip()
            {
                SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
                t = new System.Windows.Forms.Timer { Interval = 25 };
                t.Tick += delegate { pos += 0.018f; if (pos > 1f) pos = -0.3f; Invalidate(); };
            }
            public void Add(int d)
            {
                count = Math.Max(0, count + d);
                if (count > 0) { if (!t.Enabled) { pos = -0.3f; t.Start(); } }
                else { t.Stop(); Pct = -1; text = ""; }
                Invalidate();
            }
            protected override void Dispose(bool disposing) { if (disposing && t != null) t.Dispose(); base.Dispose(disposing); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; int w = ClientSize.Width, h = ClientSize.Height;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                if (count == 0)
                {
                    using (var b = new SolidBrush(Dark)) g.FillRectangle(b, 0, 0, w, h);                       // reposo: línea lima fina abajo
                    int lh = Math.Max(3, h / 4); using (var b = new SolidBrush(Lima)) g.FillRectangle(b, 0, h - lh, w, lh);
                    return;
                }
                using (var b = new SolidBrush(Color.FromArgb(52, 52, 52))) g.FillRectangle(b, 0, 0, w, h);
                Rectangle fill;
                if (Pct >= 0) fill = new Rectangle(0, 0, (int)(w * Math.Min(100, Pct) / 100.0), h);
                else { int sw = (int)(w * 0.3f), x = (int)(w * pos), x0 = Math.Max(0, x), x1 = Math.Min(w, x + sw); fill = new Rectangle(x0, 0, Math.Max(0, x1 - x0), h); }
                if (fill.Width > 0) using (var b = new SolidBrush(Lima)) g.FillRectangle(b, fill);
                // texto: «Qué se hace · 37 %», claro sobre lo vacío y oscuro sobre el relleno
                string label = (text.Length > 0 ? text : "Trabajando…") + (Pct >= 0 ? "   " + Math.Min(100, Pct) + " %" : "");
                using (var f = new Font("Segoe UI Semibold", 8.5f))
                {
                    var sf = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                    var all = new RectangleF(6, 0, w - 12, h);
                    var st = g.Save();
                    using (var b = new SolidBrush(Color.FromArgb(235, 235, 235))) g.DrawString(label, f, b, all, sf);
                    g.Restore(st);
                    if (fill.Width > 0)
                    {
                        g.SetClip(fill);
                        using (var b = new SolidBrush(Color.FromArgb(25, 40, 10))) g.DrawString(label, f, b, all, sf);
                        g.ResetClip();
                    }
                }
            }
        }

        // Cabecera negra con el logo, el nombre en Quadrillion y la linea lima (que hace de barra de progreso)
        public static Panel Header(string title, string subtitle, Func<int, int> sc)
        {
            var host = new Panel();
            host.Dock = DockStyle.Top; host.Height = sc(54) + sc(20);

            var line = new ProgressStrip(); line.Dock = DockStyle.Bottom; line.Height = sc(20);
            var head = new Panel(); head.Dock = DockStyle.Fill; head.BackColor = Dark;

            var pic = new PictureBox();
            pic.Image = Logo("logo_icono.png"); pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.Size = new Size(sc(36), sc(36)); pic.Location = new Point(sc(14), sc(9));
            pic.BackColor = Dark;

            var t = new Label();
            t.Text = title; t.Font = Title(13f); t.ForeColor = Color.White; t.AutoSize = true;
            t.Location = new Point(sc(58), sc(5));
            var st = new Label();
            st.Text = subtitle; st.Font = Sub(8.5f); st.ForeColor = Lima; st.AutoSize = true;
            st.Location = new Point(sc(60), sc(31));

            // Versión de la Caja, siempre visible arriba a la derecha (se cambia solo en AppInfo.Version)
            var ver = new Label { Text = "v" + AppInfo.Version, Font = Sub(8.5f), ForeColor = Lima, AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, BackColor = Dark };
            ver.Location = new Point(head.Width - sc(60), sc(8));
            head.Resize += delegate { ver.Left = head.Width - ver.Width - sc(14); };
            ver.Cursor = Cursors.Hand; ver.Click += delegate { AppInfo.About(host.FindForm()); };
            new ToolTip().SetToolTip(ver, "Acerca de la Caja de Herramientas");

            head.Controls.Add(pic); head.Controls.Add(t); head.Controls.Add(st); head.Controls.Add(ver);
            host.Controls.Add(head); host.Controls.Add(line);
            return host;
        }
    }
}


