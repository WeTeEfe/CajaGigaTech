using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ TARJETAS SELECCIONABLES (sustituyen a las listas con casillas)
    // Cada tarjeta: casilla, icono, nombre, detalle debajo, etiqueta opcional (p. ej. «Recomendado») y un dato a la derecha
    // (tamaño, estado…). Un clic en cualquier parte de la tarjeta la marca o desmarca.
    class SelCard : Control
    {
        static readonly Color Border = Color.FromArgb(201, 209, 203), OnBg = Color.FromArgb(244, 250, 243), Soft = Color.FromArgb(118, 126, 120);
        public static readonly Color[] KindFg = { Color.FromArgb(78, 86, 80), Color.FromArgb(18, 118, 8), Color.FromArgb(158, 92, 0), Color.FromArgb(180, 35, 30) };
        public static readonly Color[] KindBg = { Color.FromArgb(229, 234, 230), Color.FromArgb(222, 243, 219), Color.FromArgb(255, 237, 203), Color.FromArgb(252, 224, 222) };

        readonly Func<int, int> Sc;
        bool chk; string title = "", sub = "", right = "", badge = "", glyph = "";
        int badgeKind = 1, rightKind = 0; bool selectable = true, hover;
        public object Data;
        public event EventHandler CheckedChanged;
        public event EventHandler Activated;          // clic en una tarjeta «de acción» (sin casilla)
        Font fTitle, fSub, fRight, fBadge, fGlyph;
        static Font sTitle, sSub, sRight, sBadge, sGlyph;
        static readonly StringFormat Line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center },
            Center = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center },
            Right = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        public SelCard(Func<int, int> sc)
        {
            Sc = sc;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // fuentes compartidas por todas las tarjetas (con cientos de tarjetas, una copia por tarjeta gastaba miles de objetos GDI)
            if (sTitle == null) { sTitle = Brand.Sub(10.5f); sSub = Brand.Body(8.5f); sRight = new Font("Segoe UI Semibold", 10f); sBadge = new Font("Segoe UI Semibold", 7.5f); sGlyph = new Font("Segoe MDL2 Assets", 15f); }
            fTitle = sTitle; fSub = sSub; fRight = sRight; fBadge = sBadge; fGlyph = sGlyph;
            Height = sc(62); Margin = new Padding(0, 0, sc(10), sc(10)); Cursor = Cursors.Hand;
        }

        public bool Checked { get { return chk; } set { if (chk == value) return; chk = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
        public string Title { get { return title; } set { title = value ?? ""; Invalidate(); } }
        public string Sub { get { return sub; } set { sub = value ?? ""; Invalidate(); } }
        public string Glyph { get { return glyph; } set { glyph = value ?? ""; Invalidate(); } }
        Image pic;
        public Image Pic { get { return pic; } set { pic = value; Invalidate(); } }
        // dato de la derecha; kind 0 normal, 1 verde, 2 naranja, 3 rojo
        public void SetRight(string text, int kind) { right = text ?? ""; rightKind = kind; Invalidate(); }
        public string RightText { get { return right; } }
        public void SetBadge(string text, int kind) { badge = text ?? ""; badgeKind = kind; Invalidate(); }
        // false = sin casilla: tarjeta informativa o, si tiene Clickable, un botón (p. ej. abrir una herramienta de Windows)
        bool clickable;
        public bool Selectable { get { return selectable; } set { selectable = value; Cursor = value || clickable ? Cursors.Hand : Cursors.Default; Invalidate(); } }
        public bool Clickable { get { return clickable; } set { clickable = value; Cursor = value || selectable ? Cursors.Hand : Cursors.Default; Invalidate(); } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e); if (!Enabled) return;
            if (selectable) Checked = !Checked; else if (clickable && Activated != null) Activated(this, EventArgs.Empty);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (d < 1) d = 1;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        static void Box(Graphics g, RectangleF r, float rad, Color fill, Color border, float bw)
        {
            using (var p = RR(r, rad))
            {
                if (fill != Color.Empty) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty) using (var pen = new Pen(border, bw)) g.DrawPath(pen, p);
            }
        }
        static void T(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, StringFormat sf) { using (var b = new SolidBrush(c)) g.DrawString(s ?? "", f, b, new RectangleF(x, y, w, h), sf); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Brand.Bg);
            bool on = chk && selectable; int W = Width, H = Height; bool live = (selectable || clickable) && Enabled;
            Box(g, new RectangleF(0.5f, 0.5f, W - 1.5f, H - 1.5f), Sc(6), on ? OnBg : (hover && clickable && Enabled ? Color.FromArgb(244, 250, 243) : Color.White), on ? Brand.Primary : (hover && live ? Color.FromArgb(150, 170, 156) : Border), on ? 1.6f : 1f);
            int x = Sc(14);
            if (selectable)
            {
                int cb = Sc(20), cy = (H - cb) / 2;
                if (on)
                {
                    Box(g, new RectangleF(x, cy, cb, cb), Sc(4), Enabled ? Brand.Primary : Color.Silver, Color.Empty, 1);
                    using (var pen = new Pen(Color.White, Sc(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(x + cb * 0.24f, cy + cb * 0.52f), new PointF(x + cb * 0.43f, cy + cb * 0.70f), new PointF(x + cb * 0.77f, cy + cb * 0.32f) });
                }
                else Box(g, new RectangleF(x, cy, cb, cb), Sc(4), Color.White, Color.FromArgb(150, 158, 152), 1.4f);
                x += cb + Sc(12);
            }
            if (pic != null)
            {
                int s = Sc(32); var r = new Rectangle(x, (H - s) / 2, s, s);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (Enabled) g.DrawImage(pic, r);
                else using (var ia = new ImageAttributes())       // instalado: el logo se ve apagado
                {
                    ia.SetColorMatrix(new ColorMatrix(new[] { new[] { .3f, .3f, .3f, 0, 0 }, new[] { .59f, .59f, .59f, 0, 0 }, new[] { .11f, .11f, .11f, 0, 0 }, new[] { 0, 0, 0, .55f, 0 }, new[] { 0, 0, 0, 0, 1f } }));
                    g.DrawImage(pic, r, 0, 0, pic.Width, pic.Height, GraphicsUnit.Pixel, ia);
                }
                x += s + Sc(10);
            }
            else if (glyph.Length > 0) { T(g, glyph, fGlyph, Enabled ? Brand.Green : Color.Silver, x, 0, Sc(28), H, Center); x += Sc(36); }
            int rx = W - Sc(14), avail = rx - x;
            int rw = right.Length > 0 ? Math.Min((int)Math.Ceiling(g.MeasureString(right, fRight, 1000, Right).Width) + Sc(4), avail * 6 / 10) : 0;
            int bw = badge.Length > 0 ? Math.Min((int)Math.Ceiling(g.MeasureString(badge, fBadge, 1000, Center).Width) + Sc(16), avail / 2) : 0, bh = Sc(18);
            Color tc = Enabled ? Brand.Dark : Color.Gray;
            if (sub.Length > 0)
            {
                // 1.ª línea: el nombre, con todo el ancho. 2.ª línea: detalle a la izquierda y, a la derecha, la etiqueta y el dato (tamaño, estado…)
                T(g, title, fTitle, tc, x, Sc(7), Math.Max(Sc(40), avail), Sc(24), Line);
                int r2 = rx;
                if (rw > 0) { T(g, right, fRight, rightKind == 0 ? Brand.Dark : KindFg[rightKind], rx - rw, Sc(31), rw, Sc(22), Right); r2 = rx - rw - Sc(8); }
                if (bw > 0) { Box(g, new RectangleF(r2 - bw, Sc(33), bw, bh), bh / 2f, KindBg[badgeKind], Color.Empty, 1); T(g, badge, fBadge, KindFg[badgeKind], r2 - bw, Sc(33), bw, bh, Center); r2 -= bw + Sc(8); }
                T(g, sub, fSub, Soft, x, Sc(31), Math.Max(Sc(40), r2 - x), Sc(22), Line);
            }
            else
            {
                // sin detalle: todo en una línea, centrado en vertical
                int r1 = rx;
                if (rw > 0) { T(g, right, fRight, rightKind == 0 ? Brand.Dark : KindFg[rightKind], rx - rw, 0, rw, H, Right); r1 = rx - rw - Sc(8); }
                if (bw > 0) { Box(g, new RectangleF(r1 - bw, (H - bh) / 2f, bw, bh), bh / 2f, KindBg[badgeKind], Color.Empty, 1); T(g, badge, fBadge, KindFg[badgeKind], r1 - bw, (H - bh) / 2f, bw, bh, Center); r1 -= bw + Sc(8); }
                T(g, title, fTitle, tc, x, 0, Math.Max(Sc(40), r1 - x), H, Line);
            }
        }
    }

    // Rejilla de tarjetas: se reparten en 1 a 4 columnas según el ancho de la ventana (en Full HD caben 3-4), con títulos de grupo
    // que ocupan una fila entera. Con Radio = true solo una tarjeta puede estar marcada (elegir un adaptador, un perfil…).
    class CardList : FlowLayoutPanel
    {
        readonly Func<int, int> Sc;
        public bool Radio; public int MinCardWidth = 280, MaxColumns = 3;
        bool guard;
        public CardList(Func<int, int> sc)
        {
            Sc = sc; Dock = DockStyle.Fill; FlowDirection = FlowDirection.LeftToRight; WrapContents = true; AutoScroll = true; BackColor = Brand.Bg;
            Padding = new Padding(sc(12), sc(4), sc(2), sc(8));
            DoubleBuffered = true;
        }
        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); Fit(); }

        // Cuando terminan de llegar las primeras tarjetas, la ventana crece en alto lo que falte (una sola vez, sin pasarse de la pantalla)
        System.Windows.Forms.Timer growT; bool growDone;
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (growDone || !Cards.Any()) return;
            if (growT == null) { growT = new System.Windows.Forms.Timer { Interval = 400 }; growT.Tick += delegate { growT.Stop(); GrowNow(); }; }
            growT.Stop(); growT.Start();      // espera a que dejen de llegar tarjetas
        }
        void GrowNow()
        {
            if (growDone || IsDisposed) return; growDone = true;
            var f = FindForm() as ToolBase; if (f == null) return;
            int bottom = 0; foreach (Control c in Controls) bottom = Math.Max(bottom, c.Bottom + c.Margin.Bottom - AutoScrollPosition.Y);
            f.GrowToFit(bottom + Padding.Bottom - ClientSize.Height);
        }
        protected override void Dispose(bool disposing) { if (disposing && growT != null) growT.Dispose(); base.Dispose(disposing); }

        int Avail() { return Math.Max(Sc(300), ClientSize.Width - Padding.Horizontal - (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth)); }
        int Cols() { int gap = Sc(10), min = Sc(MinCardWidth); return Math.Max(1, Math.Min(MaxColumns, (Avail() + gap) / (min + gap))); }
        int CardW() { int gap = Sc(10), c = Cols(); return (Avail() - gap * c) / c; }
        // Sections = true: cada Header abre un bloque (título + sus tarjetas) que ocupa media fila, así los grupos de 1-2 tarjetas
        // van de dos en dos en vez de dejar media ventana vacía (Programas predeterminados)
        public bool Sections;
        FlowLayoutPanel cur;
        int SecCols() { return Avail() >= Sc(2 * MinCardWidth + 40) ? 2 : 1; }
        int SecW() { int c = SecCols(); return (Avail() - Sc(10) * c) / c; }
        Control.ControlCollection Target { get { return cur != null ? cur.Controls : Controls; } }

        public void Fit()
        {
            int cw = CardW(), full = Avail() - Sc(10); SuspendLayout();
            if (Sections)
            {
                int sw = SecW(), gap = Sc(10), ic = Math.Max(1, (sw + gap) / (Sc(MinCardWidth) + gap)), icw = (sw - gap * ic) / ic;
                foreach (Control c in Controls)
                {
                    var p = c as FlowLayoutPanel;
                    if (p == null) { c.Width = full; continue; }
                    p.MinimumSize = new Size(sw, 0); p.MaximumSize = new Size(sw, 0);
                    foreach (Control x in p.Controls) x.Width = x is SelCard ? icw : sw - Sc(4);
                }
            }
            else foreach (Control c in Controls) c.Width = c is SelCard ? cw : full;
            ResumeLayout();
        }

        public IEnumerable<SelCard> Cards { get { return Controls.OfType<SelCard>().Concat(Controls.OfType<FlowLayoutPanel>().SelectMany(p => p.Controls.OfType<SelCard>())); } }
        public IEnumerable<SelCard> Checked { get { return Cards.Where(c => c.Selectable && c.Checked); } }
        public SelCard Selected { get { return Checked.FirstOrDefault(); } }

        public void Clear() { cur = null; SuspendLayout(); var old = Controls.Cast<Control>().ToList(); Controls.Clear(); foreach (var c in old) c.Dispose(); ResumeLayout(); }

        public SelCard Add(string title, string sub, string glyph, object data, bool check)
        {
            var c = new SelCard(Sc) { Title = title, Sub = sub, Glyph = glyph, Data = data, Width = CardW() };
            if (Radio)
                c.CheckedChanged += delegate
                {
                    if (guard) return; guard = true;
                    try
                    {
                        if (c.Checked) { foreach (var o in Cards) if (o != c && o.Checked) o.Checked = false; }
                        else if (!Cards.Any(o => o.Checked)) c.Checked = true;                          // en modo «elegir uno» no se puede dejar sin elegir
                    }
                    finally { guard = false; }
                };
            c.Checked = check; Target.Add(c); return c;
        }

        // Tarjeta que hace algo al pulsarla (sin casilla), p. ej. abrir una herramienta
        public SelCard AddAction(string title, string sub, string glyph, Action act)
        {
            var c = new SelCard(Sc) { Title = title, Sub = sub, Glyph = glyph, Width = CardW(), Selectable = false, Clickable = true };
            c.Activated += delegate { act(); }; Target.Add(c); return c;
        }

        public Label Header(string text)
        {
            if (Sections)
            {
                cur = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                            Margin = new Padding(0, 0, Sc(10), Sc(4)), Padding = new Padding(0), BackColor = Brand.Bg,
                                            MinimumSize = new Size(SecW(), 0), MaximumSize = new Size(SecW(), 0) };
                Controls.Add(cur);
            }
            var l = new Label { Text = text, AutoSize = false, Height = Sc(30), Width = Sections ? SecW() - Sc(4) : Avail() - Sc(10), Font = Brand.Sub(10f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft, AutoEllipsis = true,
                                Margin = new Padding(0, Sections || Controls.Count <= 1 ? 0 : Sc(6), 0, Sc(8)) };
            l.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(Color.FromArgb(190, 200, 193))) e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1); };
            Target.Add(l); if (cur != null) cur.SetFlowBreak(l, true); else SetFlowBreak(l, true);
            return l;
        }
        public Label Note(string text)
        {
            var l = new Label { Text = text, AutoSize = false, Height = Sc(60), Width = Sections && cur != null ? SecW() - Sc(4) : Avail() - Sc(10), Font = Brand.Body(10f), ForeColor = Brand.Muted, TextAlign = ContentAlignment.MiddleCenter };
            Target.Add(l); if (cur != null) cur.SetFlowBreak(l, true); else SetFlowBreak(l, true);
            return l;
        }
    }

    // Barra de progreso grande para dentro de una ventana, con el mismo estilo que la animación de carga: tarjeta gris con un
    // círculo blanco a la izquierda. Sin porcentaje (Pct = -1) gira un arco; con porcentaje se llena un anillo y una línea abajo.
    // Al terminar (100 % y ya no activa) se pone verde con un ✓. A la derecha, el porcentaje grande y un dato extra
    // (p. ej. «1,2 GB de 4,6 GB»).
    class PBar : Control
    {
        readonly Func<int, int> Sc; int pct = -1; string text = "", extra = ""; bool active; float ang; System.Windows.Forms.Timer t;
        readonly Font fText, fPct, fExtra;
        public PBar(Func<int, int> sc)
        {
            Sc = sc; Height = sc(64); Dock = DockStyle.Top; BackColor = Brand.Bg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            fText = Brand.Sub(10.5f); fPct = Brand.Title(15f); fExtra = Brand.Body(8.5f);
            t = new System.Windows.Forms.Timer { Interval = 30 }; t.Tick += delegate { ang = (ang + 9) % 360; Invalidate(); };
        }
        public void Set(int percent, string label, string right)
        {
            pct = percent; text = label ?? ""; extra = right ?? ""; Sync(); Invalidate();
        }
        public bool Active { get { return active; } set { active = value; Sync(); Invalidate(); } }
        void Sync() { if (active && pct < 0) { if (!t.Enabled) t.Start(); } else t.Stop(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (t != null) t.Dispose(); fText.Dispose(); fPct.Dispose(); fExtra.Dispose(); }
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.Clear(Parent != null ? Parent.BackColor : Brand.Bg);
            bool done = !active && pct >= 100;
            Color c = VerdictBanner.Fill[done ? 1 : 0];
            var r = new RectangleF(Sc(12), Sc(4), Width - Sc(24), Height - Sc(8));
            using (var p = VerdictBanner.Round(r, Sc(12)))
            using (var b = new LinearGradientBrush(r, ControlPaint.Light(c, 0.25f), ControlPaint.Dark(c, 0.12f), LinearGradientMode.Horizontal)) g.FillPath(b, p);

            // círculo: arco que gira, anillo de porcentaje o ✓
            float d = r.Height - Sc(14), cx = r.X + Sc(10), cy = r.Y + (r.Height - d) / 2, pw = Math.Max(2, d * 0.13f);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx, cy, d, d);
            var ring = new RectangleF(cx + d * 0.2f, cy + d * 0.2f, d * 0.6f, d * 0.6f);
            if (done)
                using (var pen = new Pen(c, pw * 1.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float ox = cx + d / 2, oy = cy + d / 2, s = d * 0.2f;
                    g.DrawLines(pen, new[] { new PointF(ox - s * 1.1f, oy + s * 0.05f), new PointF(ox - s * 0.3f, oy + s * 0.85f), new PointF(ox + s * 1.15f, oy - s * 0.8f) });
                }
            else if (pct < 0)
                using (var pen = new Pen(c, pw) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, ring, ang, 270);
            else
            {
                using (var pen = new Pen(Color.FromArgb(222, 228, 223), pw)) g.DrawEllipse(pen, ring);
                if (pct > 0) using (var pen = new Pen(Brand.Green, pw) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, ring, -90, Math.Min(100, pct) * 3.6f);
            }

            // porcentaje grande a la derecha
            float right = r.Right - Sc(14);
            if (pct >= 0)
            {
                string ps = Math.Min(100, pct) + " %"; float w = g.MeasureString(ps, fPct).Width;
                using (var b = new SolidBrush(Color.White)) using (var sf = new StringFormat { LineAlignment = StringAlignment.Center })
                    g.DrawString(ps, fPct, b, new RectangleF(right - w, r.Y, w + Sc(4), r.Height - Sc(6)), sf);
                right -= w + Sc(14);
            }
            // texto, dato extra y línea de avance
            float tx = cx + d + Sc(14), tw = Math.Max(Sc(40), right - tx);
            var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            bool hasExtra = extra.Length > 0, hasTrack = pct >= 0 && !done;
            float top = r.Y + Sc(2), bottom = hasTrack ? r.Bottom - Sc(13) : r.Bottom - Sc(2);       // texto centrado en lo que deja libre la línea de avance
            if (hasExtra)
            {
                float y = top + (bottom - top - Sc(40)) / 2;
                using (var b = new SolidBrush(Color.White)) g.DrawString(text, fText, b, new RectangleF(tx, y, tw, Sc(22)), one);
                using (var b = new SolidBrush(Color.FromArgb(215, Color.White))) g.DrawString(extra, fExtra, b, new RectangleF(tx, y + Sc(22), tw, Sc(18)), one);
            }
            else using (var b = new SolidBrush(Color.White)) g.DrawString(text, fText, b, new RectangleF(tx, top, tw, bottom - top), one);
            if (hasTrack)
            {
                var track = new RectangleF(tx, r.Bottom - Sc(11), Math.Max(Sc(40), r.Right - Sc(14) - tx), Sc(5));
                using (var p = VerdictBanner.Round(track, Sc(5))) using (var b = new SolidBrush(Color.FromArgb(70, Color.White))) g.FillPath(b, p);
                if (pct > 0)
                {
                    var f = new RectangleF(track.X, track.Y, Math.Max(Sc(5), track.Width * Math.Min(100, pct) / 100f), track.Height);
                    using (var p = VerdictBanner.Round(f, Sc(5))) using (var b = new SolidBrush(Brand.Lima)) g.FillPath(b, p);
                }
            }
        }
    }

    // Franja de resumen arriba: un número grande y un texto (p. ej. «3,2 GB · se pueden liberar»)
    // Mientras el número grande es «…» (cargando), la franja se pone gris con un círculo que gira, como el banner de veredicto.
    class SummaryStrip : Panel
    {
        readonly Func<int, int> Sc; string big = "–", text = "", hint = ""; Color bigColor = Brand.Green;
        System.Windows.Forms.Timer spin; float ang; Font fBusy;
        public SummaryStrip(Func<int, int> sc)
        {
            Sc = sc; Dock = DockStyle.Top; Height = sc(70); DoubleBuffered = true; ResizeRedraw = true;
            spin = new System.Windows.Forms.Timer { Interval = 30 }; spin.Tick += delegate { ang = (ang + 9) % 360; Invalidate(); };
            fBusy = Brand.Sub(11f);
        }
        bool Loading { get { return big == "…"; } }
        public void Set(string bigText, string label, string hintText, Color color)
        {
            big = bigText ?? ""; text = label ?? ""; hint = hintText ?? ""; bigColor = color;
            if (Loading) spin.Start(); else spin.Stop();
            Invalidate();
        }
        protected override void Dispose(bool disposing) { if (disposing) { spin.Dispose(); fBusy.Dispose(); } base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Brand.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new RectangleF(Sc(12), Sc(10), Width - Sc(24), Height - Sc(14));
            if (Loading) { PaintLoading(g, r); return; }
            using (var p = new GraphicsPath())
            {
                float d = Sc(12); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, p); using (var pen = new Pen(Color.FromArgb(201, 209, 203))) g.DrawPath(pen, p);
            }
            using (var b = new SolidBrush(bigColor)) g.FillRectangle(b, r.X + 1, r.Y + Sc(12), Sc(4), r.Height - Sc(24));
            var fBig = Brand.Title(17f); var fTxt = Brand.Sub(10.5f); var fHint = Brand.Body(8.5f);
            float bw = g.MeasureString(big, fBig).Width;
            var mid = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            using (var b = new SolidBrush(bigColor)) g.DrawString(big, fBig, b, new RectangleF(r.X + Sc(18), r.Y, bw + Sc(4), r.Height), mid);
            float tx = r.X + Sc(18) + bw + Sc(14);
            using (var b = new SolidBrush(Brand.Dark)) g.DrawString(text, fTxt, b, new RectangleF(tx, r.Y + Sc(8), r.Right - tx - Sc(10), Sc(22)), mid);
            using (var b = new SolidBrush(Color.FromArgb(118, 126, 120))) g.DrawString(hint, fHint, b, new RectangleF(tx, r.Y + Sc(30), r.Right - tx - Sc(10), Sc(20)), mid);
        }

        void PaintLoading(Graphics g, RectangleF r)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Color c = VerdictBanner.Fill[0];
            using (var p = VerdictBanner.Round(r, Sc(12)))
            using (var b = new LinearGradientBrush(r, ControlPaint.Light(c, 0.25f), ControlPaint.Dark(c, 0.12f), LinearGradientMode.Horizontal)) g.FillPath(b, p);
            float d = r.Height - Sc(16), cx = r.X + Sc(14), cy = r.Y + Sc(8);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx, cy, d, d);
            using (var pen = new Pen(c, Math.Max(2, d * 0.13f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, cx + d * 0.22f, cy + d * 0.22f, d * 0.56f, d * 0.56f, ang, 270);
            float tx = cx + d + Sc(16), tw = Math.Max(Sc(40), r.Right - tx - Sc(10));
            var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            string t = text == "" ? "Cargando…" : char.ToUpper(text[0]) + text.Substring(1) + (text.EndsWith("…") ? "" : "…");
            using (var b = new SolidBrush(Color.White)) g.DrawString(t, fBusy, b, new RectangleF(tx, r.Y + Sc(hint == "" ? 0 : 6), tw, hint == "" ? r.Height : Sc(24)), one);
            if (hint != "") using (var f = Brand.Body(8.5f)) using (var b = new SolidBrush(Color.FromArgb(215, Color.White))) g.DrawString(hint, f, b, new RectangleF(tx, r.Y + Sc(30), tw, Sc(20)), one);
        }
    }

    // Veredicto para el banner grande. Kind: 0 sin datos (gris), 1 bien (verde), 2 aviso (naranja), 3 mal (rojo).
    // Box/Value: recuadro blanco de la derecha con la respuesta práctica («¿ABRIR PUERTOS?» → «NO»); vacío = sin recuadro.
    class Verdict
    {
        public int Kind; public string Title, Line, Hint, Box, Value;
        public Verdict(int kind, string title, string line, string hint, string box, string value)
        { Kind = kind; Title = title ?? ""; Line = line ?? ""; Hint = hint ?? ""; Box = box ?? ""; Value = value ?? ""; }
    }

    // Banner grande del resultado: fondo del color del veredicto, icono en un círculo, título grande y a la derecha el
    // recuadro con la respuesta. Mientras carga, gris con un arco que gira dentro del círculo (Busy).
    class VerdictBanner : Control
    {
        readonly Func<int, int> Sc; int kind = -1; string title = "", line = "", hint = "", box = "", value = ""; float ang; System.Windows.Forms.Timer spin;
        readonly Font fT1, fT2, fLine, fHint, fPBig, fPSmall, fLbl;
        public static readonly Color[] Fill = { Color.FromArgb(104, 114, 108), Color.FromArgb(22, 142, 8), Color.FromArgb(206, 120, 0), Color.FromArgb(190, 36, 30) };
        public VerdictBanner(Func<int, int> sc)
        {
            Sc = sc; Dock = DockStyle.Top; Height = sc(150);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            fT1 = Brand.Title(26f); fT2 = Brand.Title(22f); fLine = Brand.Sub(12f); fHint = Brand.Body(9f); fPBig = Brand.Title(24f); fPSmall = Brand.Title(14f); fLbl = Brand.Body(8.5f);
            spin = new System.Windows.Forms.Timer { Interval = 30 }; spin.Tick += delegate { ang = (ang + 9) % 360; Invalidate(); };
            Busy("Revisando…", "", "");
        }
        public void Busy(string t, string l, string h) { kind = -1; title = (t ?? "").ToUpperInvariant(); line = l ?? ""; hint = h ?? ""; box = value = ""; spin.Start(); Invalidate(); }
        public void Set(Verdict v) { spin.Stop(); kind = v.Kind; title = v.Title.ToUpperInvariant(); line = v.Line; hint = v.Hint; box = v.Box.ToUpperInvariant(); value = v.Value.ToUpperInvariant(); Invalidate(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { spin.Dispose(); foreach (var f in new[] { fT1, fT2, fLine, fHint, fPBig, fPSmall, fLbl }) f.Dispose(); }
            base.Dispose(disposing);
        }

        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Brand.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Color c = Fill[kind < 0 ? 0 : kind];
            var r = new RectangleF(Sc(12), Sc(10), Width - Sc(24), Height - Sc(16));
            using (var p = Round(r, Sc(18)))
            using (var b = new LinearGradientBrush(r, ControlPaint.Light(c, 0.25f), ControlPaint.Dark(c, 0.12f), LinearGradientMode.Horizontal)) g.FillPath(b, p);

            // círculo con el icono
            float d = r.Height - Sc(36), cx = r.X + Sc(22), cy = r.Y + (r.Height - d) / 2;
            using (var b = new SolidBrush(Color.FromArgb(60, Color.White))) g.FillEllipse(b, cx - Sc(6), cy - Sc(6), d + Sc(12), d + Sc(12));
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx, cy, d, d);
            if (kind < 0)
                using (var pen = new Pen(c, Sc(7)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, cx + Sc(16), cy + Sc(16), d - Sc(32), d - Sc(32), ang, 270);
            else
            {
                // icono con trazo grueso: ✓ bien, ! aviso, ✕ mal, ? sin datos
                float m = d / 2, ox = cx + m, oy = cy + m, s = d * 0.2f;
                using (var pen = new Pen(c, d * 0.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var b = new SolidBrush(c))
                {
                    if (kind == 3) { g.DrawLine(pen, ox - s, oy - s, ox + s, oy + s); g.DrawLine(pen, ox + s, oy - s, ox - s, oy + s); }
                    else if (kind == 1) g.DrawLines(pen, new[] { new PointF(ox - s * 1.15f, oy + s * 0.05f), new PointF(ox - s * 0.3f, oy + s * 0.9f), new PointF(ox + s * 1.2f, oy - s * 0.85f) });
                    else if (kind == 2) { g.DrawLine(pen, ox, oy - s * 1.2f, ox, oy + s * 0.3f); float r2 = d * 0.065f; g.FillEllipse(b, ox - r2, oy + s * 1.05f - r2, r2 * 2, r2 * 2); }
                    else using (var fq = new Font(fT1.FontFamily, d * 0.42f, GraphicsUnit.Pixel)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("?", fq, b, new RectangleF(cx, cy + d * 0.03f, d, d), sf);
                }
            }

            // recuadro de la derecha con la respuesta práctica
            float right = r.Right - Sc(22);
            if (value != "")
            {
                var fp = value.Length <= 3 ? fPBig : fPSmall;
                float pw = Math.Max(Sc(170), Math.Max(g.MeasureString(value, fp).Width, g.MeasureString(box, fLbl).Width) + Sc(36)), ph = r.Height - Sc(44);
                var pr = new RectangleF(r.Right - Sc(22) - pw, r.Y + (r.Height - ph) / 2, pw, ph);
                using (var p = Round(pr, Sc(14))) using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    using (var b = new SolidBrush(Color.FromArgb(110, 118, 112))) g.DrawString(box, fLbl, b, new RectangleF(pr.X, pr.Y + Sc(8), pr.Width, Sc(20)), sf);
                    using (var b = new SolidBrush(c)) g.DrawString(value, fp, b, new RectangleF(pr.X + Sc(6), pr.Y + Sc(26), pr.Width - Sc(12), pr.Height - Sc(32)), sf);
                }
                right = pr.X - Sc(20);
            }

            // textos
            float tx = cx + d + Sc(28), tw = Math.Max(Sc(80), right - tx);
            var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Color.White))
            {
                g.DrawString(title, kind < 0 ? fT2 : fT1, b, new RectangleF(tx, r.Y + Sc(14), tw, Sc(48)), one);
                g.DrawString(line, fLine, b, new RectangleF(tx, r.Y + Sc(62), tw, Sc(26)), one);
            }
            using (var b = new SolidBrush(Color.FromArgb(215, Color.White))) g.DrawString(hint, fHint, b, new RectangleF(tx, r.Y + Sc(90), tw, Sc(22)), one);
        }
    }
}
