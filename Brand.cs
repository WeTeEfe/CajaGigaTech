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
        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);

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
                        // Los controles de WinForms dibujan el texto con GDI (TextRenderer), que NO ve las fuentes de un
                        // PrivateFontCollection: en PCs sin Quadrillion/Arboria instaladas salía la fuente de reemplazo.
                        // Registrarlas también en GDI (solo para este proceso) lo arregla.
                        uint cuantas = 0; AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref cuantas);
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

        // Botón principal de una acción destructiva (borrar, desinstalar): rojo, como en los cuadros de mensaje
        public static readonly Color Danger = Color.FromArgb(185, 45, 40), DangerHover = Color.FromArgb(205, 60, 52);
        public static void StyleDanger(Button b)
        {
            StyleButton(b, true);
            b.FlatAppearance.MouseOverBackColor = DangerHover; b.FlatAppearance.MouseDownBackColor = Color.FromArgb(160, 35, 30);
            Action apply = delegate { if (b.Enabled) { b.BackColor = Danger; b.ForeColor = Color.White; } };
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
        // ---- Aviso de «Terminado»: ventana con el resultado, cuánto tardó y, si la Caja estaba detrás, parpadeo en la barra
        // de tareas y sonido. Se puede llamar desde el hilo de trabajo.
        public static void Done(Control owner, string title, string detail, bool ok) { Done(owner, title, detail, ok, 0); }
        // minSeconds > 0: solo avisa si el trabajo tardó al menos eso (análisis y escaneos: si fue instantáneo, no hace falta)
        public static void Done(Control owner, string title, string detail, bool ok, int minSeconds)
        {
            try
            {
                if (owner == null || owner.IsDisposed) return;
                owner.BeginInvoke(new Action(delegate
                {
                    var f = owner.FindForm(); if (f == null || f.IsDisposed) return;
                    var s = FindStrip(f); TimeSpan took = s != null && s.Started != DateTime.MinValue ? DateTime.Now - s.Started : TimeSpan.Zero;
                    if (minSeconds > 0 && took.TotalSeconds < minSeconds) return;
                    if (!f.ContainsFocus) Flash(f);
                    try { if (ok) System.Media.SystemSounds.Asterisk.Play(); else System.Media.SystemSounds.Exclamation.Play(); } catch { }
                    using (var d = new DoneDialog(f, title, detail, ok, took)) d.ShowDialog(f);
                }));
            }
            catch { }
        }
        public static string Took(TimeSpan t)
        {
            if (t.TotalSeconds < 60) return Math.Max(1, (int)Math.Round(t.TotalSeconds)) + " s";
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min " + t.Seconds + " s";
            return (int)t.TotalHours + " h " + t.Minutes + " min";
        }

        [StructLayout(LayoutKind.Sequential)] struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags, uCount, dwTimeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO f);
        // parpadea en la barra de tareas hasta que se vuelva a la ventana
        static void Flash(Form f)
        {
            try { var fi = new FLASHWINFO { hwnd = f.Handle, dwFlags = 3 | 12, uCount = uint.MaxValue }; fi.cbSize = (uint)Marshal.SizeOf(fi); FlashWindowEx(ref fi); } catch { }
        }

        class DoneDialog : Form
        {
            public DoneDialog(Form owner, string title, string detail, bool ok, TimeSpan took)
            {
                float k = owner.DeviceDpi / 96f; Func<int, int> sc = v => (int)Math.Round(v * k);
                Text = (ok ? "Terminado" : "Terminado con avisos") + " · GigaTech"; Icon = owner.Icon; ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
                BackColor = Color.White; Font = Body(9.5f);
                Color accent = ok ? Green : Color.FromArgb(214, 140, 0);
                int W = sc(480), x = sc(84), tw = W - x - sc(22);
                var fT = Sub(12.5f); var fD = Body(9.5f);
                int th = TextRenderer.MeasureText(title, fT, new Size(tw, 2000), TextFormatFlags.WordBreak).Height;
                int dh = string.IsNullOrEmpty(detail) ? 0 : TextRenderer.MeasureText(detail, fD, new Size(tw, 2000), TextFormatFlags.WordBreak).Height;
                var icon = new Label { Text = ok ? "" : "", Font = new Font("Segoe MDL2 Assets", 20f, GraphicsUnit.Point), ForeColor = Color.White, BackColor = accent, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(sc(22), sc(22)), Size = new Size(sc(46), sc(46)) };
                using (var gp = new System.Drawing.Drawing2D.GraphicsPath()) { gp.AddEllipse(0, 0, icon.Width, icon.Height); icon.Region = new Region(gp); }
                var lt = new Label { Text = title, Font = fT, ForeColor = Dark, Location = new Point(x, sc(22)), Size = new Size(tw, th) };
                int y = sc(22) + th + sc(6);
                var ld = new Label { Text = detail ?? "", Font = fD, ForeColor = Color.FromArgb(70, 70, 70), Location = new Point(x, y), Size = new Size(tw, dh) };
                y += dh + (dh > 0 ? sc(8) : 0);
                var lw = new Label { Text = took.TotalSeconds >= 3 ? "Tardó " + Took(took) + "  ·  terminó a las " + DateTime.Now.ToString("HH:mm") : "Terminó a las " + DateTime.Now.ToString("HH:mm"), Font = Body(8.5f), ForeColor = Muted, AutoSize = true, Location = new Point(x, y) };
                y = Math.Max(y + sc(30), sc(22) + sc(46) + sc(16));
                var bar = new System.Windows.Forms.Panel { BackColor = Panel, Location = new Point(0, y), Size = new Size(W, sc(54)) };
                var bOk = new Button { Text = "Aceptar", Size = new Size(sc(110), sc(32)), Location = new Point(W - sc(110) - sc(16), sc(11)) }; StyleButton(bOk, true);
                bOk.Click += delegate { Close(); }; bar.Controls.Add(bOk);
                Controls.AddRange(new Control[] { icon, lt, ld, lw, bar });
                ClientSize = new Size(W, y + bar.Height); AcceptButton = bOk; CancelButton = bOk;
            }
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
        // La ventana ya tiene su propio indicador (banner «Cargando…», barra grande): la barra del encabezado solo anima, sin texto ni círculo
        public static void Plain(Control owner, bool on)
        {
            try
            {
                if (owner == null || owner.IsDisposed) return;
                owner.BeginInvoke(new Action(delegate { var s = FindStrip(owner); if (s != null) s.Plain = on; }));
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
            int count, pct = -1; public DateTime Started = DateTime.MinValue; public bool Plain; float ang; System.Windows.Forms.Timer t; string text = "";
            public override string Text { get { return text; } set { text = value ?? ""; Invalidate(); } }
            public ProgressStrip()
            {
                SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
                t = new System.Windows.Forms.Timer { Interval = 30 };
                t.Tick += delegate { ang = (ang + 9) % 360; Invalidate(); };
            }
            public int Pct { get { return pct; } set { pct = value; Taskbar(); } }
            public void Add(int d)
            {
                count = Math.Max(0, count + d);
                if (count > 0) { if (!t.Enabled) { t.Start(); Started = DateTime.Now; } }
                else { t.Stop(); pct = -1; text = ""; Plain = false; }
                Taskbar();
                Invalidate();
            }
            // El mismo avance en el boton de la ventana en la barra de tareas (como el Explorador al copiar)
            void Taskbar()
            {
                var f = FindForm(); if (f == null || !f.IsHandleCreated) return;
                if (count == 0) TaskbarProgress.Set(f.Handle, 0, -1);
                else if (pct < 0) TaskbarProgress.Set(f.Handle, 1, -1);
                else TaskbarProgress.Set(f.Handle, 2, Math.Min(100, pct));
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
                // trabajando: fondo gris oscuro en degradado, el círculo con el arco que gira junto al texto y, si se conoce, el relleno lima
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var all = new Rectangle(0, 0, w, h);
                using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(all, Color.FromArgb(84, 92, 87), Color.FromArgb(46, 50, 48), 0f)) g.FillRectangle(b, all);
                Rectangle fill = Pct >= 0 ? new Rectangle(0, 0, (int)(w * Math.Min(100, Pct) / 100.0), h) : Rectangle.Empty;
                if (fill.Width > 0) using (var b = new SolidBrush(Lima)) g.FillRectangle(b, fill);
                // sin texto (o con otro indicador en la ventana): solo el relleno y un brillo que recorre la barra, sin repetir «Trabajando…»
                if (Plain || (text.Length == 0 && Pct < 0))
                {
                    float sx = (ang / 360f) * (w + h * 6) - h * 3;
                    var sr = new RectangleF(sx, 0, h * 3, h);
                    using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(sr, Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                    {
                        b.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend(3) { Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }, Positions = new[] { 0f, 0.5f, 1f } };
                        g.FillRectangle(b, sr);
                    }
                    return;
                }
                // texto: «Qué se hace · 37 %», claro sobre lo vacío y oscuro sobre el relleno
                string label = (text.Length > 0 ? text : "Trabajando…") + (Pct >= 0 ? "   " + Math.Min(100, Pct) + " %" : "");
                using (var f = new Font("Segoe UI Semibold", 8.5f))
                {
                    float d = h - 6, lw = Math.Min(w - d - 30, g.MeasureString((text.Length > 0 ? text : "Trabajando…") + (Pct >= 0 ? "   100 %" : ""), f).Width);     // ancho con «100 %»: el texto no se corre al cambiar de dígitos
                    float x0 = Math.Max(6, (w - (d + 8 + lw)) / 2);
                    // círculo blanco con el arco que gira (el mismo dibujo que la animación de carga)
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x0, 3, d, d);
                    using (var pen = new Pen(Color.FromArgb(104, 114, 108), Math.Max(1.6f, d * 0.16f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                        g.DrawArc(pen, x0 + d * 0.22f, 3 + d * 0.22f, d * 0.56f, d * 0.56f, ang, 270);
                    var sf = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                    var tr = new RectangleF(x0 + d + 8, 0, lw + 4, h);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var b = new SolidBrush(Color.White)) g.DrawString(label, f, b, tr, sf);
                    if (fill.Width > 0)
                    {
                        g.SetClip(fill);
                        using (var b = new SolidBrush(Color.FromArgb(25, 40, 10))) g.DrawString(label, f, b, tr, sf);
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
// Progreso en el boton de la barra de tareas (ITaskbarList3). Estado: 0 nada, 1 sin total (animado), 2 normal.
    static class TaskbarProgress
    {
        [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList3
        {
            void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h);
            void MarkFullscreenWindow(IntPtr h, [MarshalAs(UnmanagedType.Bool)] bool full);
            void SetProgressValue(IntPtr h, ulong done, ulong total); void SetProgressState(IntPtr h, int flags);
        }
        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)] class TaskbarList { }
        static ITaskbarList3 tb; static bool broken;
        public static void Set(IntPtr hwnd, int state, int pct)
        {
            if (broken) return;
            try
            {
                if (tb == null) { tb = (ITaskbarList3)new TaskbarList(); tb.HrInit(); }
                tb.SetProgressState(hwnd, state);
                if (state == 2) tb.SetProgressValue(hwnd, (ulong)pct, 100);
            }
            catch { broken = true; }
        }
    }
    // Icono propio de la ventana de cada herramienta (barra de tareas, vista previa y Alt+Tab): un cuadro redondeado del color de su
    // categoría con el mismo símbolo de su tarjeta. Así, varias ventanas abiertas a la vez no se ven todas iguales.
    static class WinIcon
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        static readonly System.Collections.Generic.Dictionary<string, Icon> cache = new System.Collections.Generic.Dictionary<string, Icon>();
        static Color TabColor(string tab)
        {
            switch (tab)
            {
                case "Perfiles": return Color.FromArgb(24, 160, 8);     case "Sistema": return Color.FromArgb(37, 99, 235);
                case "Discos": return Color.FromArgb(226, 112, 0);      case "Programas": return Color.FromArgb(70, 140, 10);
                case "Reparación": return Color.FromArgb(196, 52, 46);  case "Respaldos": return Color.FromArgb(118, 78, 196);
                case "Seguridad": return Color.FromArgb(14, 118, 118);  case "Red": return Color.FromArgb(0, 140, 196);
                case "Rendimiento": return Color.FromArgb(206, 140, 0); default: return Color.FromArgb(84, 96, 106);
            }
        }
        public static Icon For(string id, string tab, string glyph)
        {
            Icon ic; if (cache.TryGetValue(id, out ic)) return ic;
            try
            {
                using (var bmp = new Bitmap(32, 32))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.Clear(Color.Transparent);
                        using (var p = new System.Drawing.Drawing2D.GraphicsPath())
                        {
                            int r = 8, d = r * 2, W = 31;
                            p.AddArc(0, 0, d, d, 180, 90); p.AddArc(W - d, 0, d, d, 270, 90); p.AddArc(W - d, W - d, d, d, 0, 90); p.AddArc(0, W - d, d, d, 90, 90); p.CloseFigure();
                            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 32, 32), ControlPaint.Light(TabColor(tab), 0.2f), ControlPaint.Dark(TabColor(tab), 0.1f), 90f)) g.FillPath(b, p);
                        }
                        using (var f = new Font("Segoe MDL2 Assets", 19f, FontStyle.Regular, GraphicsUnit.Pixel))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(glyph ?? "", f, Brushes.White, new RectangleF(0, 1, 32, 32), sf);
                    }
                    IntPtr h = bmp.GetHicon();
                    try { using (var tmp = Icon.FromHandle(h)) ic = (Icon)tmp.Clone(); } finally { DestroyIcon(h); }
                }
            }
            catch { ic = null; }
            cache[id] = ic; return ic;
        }
    }
}


