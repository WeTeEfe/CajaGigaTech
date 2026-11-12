using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        Font fTitle, fSub, fRight, fBadge, fGlyph;
        static readonly StringFormat Line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center },
            Center = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center },
            Right = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        public SelCard(Func<int, int> sc)
        {
            Sc = sc;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            fTitle = Brand.Sub(10.5f); fSub = Brand.Body(8.5f); fRight = new Font("Segoe UI Semibold", 10f); fBadge = new Font("Segoe UI Semibold", 7.5f); fGlyph = new Font("Segoe MDL2 Assets", 15f);
            Height = sc(58); Margin = new Padding(0, 0, 0, sc(6)); Cursor = Cursors.Hand;
        }

        public bool Checked { get { return chk; } set { if (chk == value) return; chk = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
        public string Title { get { return title; } set { title = value ?? ""; Invalidate(); } }
        public string Sub { get { return sub; } set { sub = value ?? ""; Invalidate(); } }
        public string Glyph { get { return glyph; } set { glyph = value ?? ""; Invalidate(); } }
        // dato de la derecha; kind 0 normal, 1 verde, 2 naranja, 3 rojo
        public void SetRight(string text, int kind) { right = text ?? ""; rightKind = kind; Invalidate(); }
        public string RightText { get { return right; } }
        public void SetBadge(string text, int kind) { badge = text ?? ""; badgeKind = kind; Invalidate(); }
        // false = tarjeta informativa (sin casilla; p. ej. un programa que ya está instalado)
        public bool Selectable { get { return selectable; } set { selectable = value; Cursor = value ? Cursors.Hand : Cursors.Default; Invalidate(); } }

        protected override void OnClick(EventArgs e) { base.OnClick(e); if (selectable && Enabled) Checked = !Checked; }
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
            bool on = chk && selectable; int W = Width, H = Height;
            Box(g, new RectangleF(0.5f, 0.5f, W - 1.5f, H - 1.5f), Sc(6), on ? OnBg : Color.White, on ? Brand.Primary : (hover && selectable && Enabled ? Color.FromArgb(150, 170, 156) : Border), on ? 1.6f : 1f);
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
            if (glyph.Length > 0) { T(g, glyph, fGlyph, Enabled ? Brand.Green : Color.Silver, x, 0, Sc(30), H, Center); x += Sc(38); }
            // derecha: dato + etiqueta
            int rx = W - Sc(14);
            if (right.Length > 0)
            {
                int rw = (int)Math.Ceiling(g.MeasureString(right, fRight, 1000, Right).Width) + Sc(4);
                T(g, right, fRight, rightKind == 0 ? Brand.Dark : KindFg[rightKind], rx - rw, 0, rw, H, Right); rx -= rw + Sc(12);
            }
            if (badge.Length > 0)
            {
                int bw = (int)Math.Ceiling(g.MeasureString(badge, fBadge, 1000, Center).Width) + Sc(16), bh = Sc(20);
                Box(g, new RectangleF(rx - bw, (H - bh) / 2f, bw, bh), bh / 2f, KindBg[badgeKind], Color.Empty, 1);
                T(g, badge, fBadge, KindFg[badgeKind], rx - bw, (H - bh) / 2f, bw, bh, Center); rx -= bw + Sc(10);
            }
            int tw = Math.Max(Sc(40), rx - x);
            Color tc = Enabled ? Brand.Dark : Color.Gray;
            if (sub.Length > 0) { T(g, title, fTitle, tc, x, Sc(7), tw, Sc(24), Line); T(g, sub, fSub, Soft, x, Sc(30), tw, Sc(20), Line); }
            else T(g, title, fTitle, tc, x, 0, tw, H, Line);
        }
    }

    // Lista vertical de tarjetas (con títulos de grupo opcionales) que ajusta el ancho de todas al de la ventana
    class CardList : FlowLayoutPanel
    {
        readonly Func<int, int> Sc;
        public CardList(Func<int, int> sc)
        {
            Sc = sc; Dock = DockStyle.Fill; FlowDirection = FlowDirection.TopDown; WrapContents = false; AutoScroll = true; BackColor = Brand.Bg;
            Padding = new Padding(sc(12), sc(4), sc(12), sc(8));
            DoubleBuffered = true;
        }
        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); Fit(); }

        int ItemW() { return Math.Max(Sc(300), ClientSize.Width - Padding.Horizontal - (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth)); }
        public void Fit() { int w = ItemW(); SuspendLayout(); foreach (Control c in Controls) c.Width = w; ResumeLayout(); }

        public IEnumerable<SelCard> Cards { get { return Controls.OfType<SelCard>(); } }
        public IEnumerable<SelCard> Checked { get { return Cards.Where(c => c.Selectable && c.Checked); } }

        public void Clear() { SuspendLayout(); var old = Controls.Cast<Control>().ToList(); Controls.Clear(); foreach (var c in old) c.Dispose(); ResumeLayout(); }

        public SelCard Add(string title, string sub, string glyph, object data, bool check)
        {
            var c = new SelCard(Sc) { Title = title, Sub = sub, Glyph = glyph, Data = data, Width = ItemW() }; c.Checked = check; Controls.Add(c); return c;
        }

        public Label Header(string text)
        {
            var l = new Label { Text = text, AutoSize = false, Height = Sc(30), Width = ItemW(), Font = Brand.Sub(10f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, Controls.Count == 0 ? 0 : Sc(8), 0, Sc(6)) };
            l.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(Color.FromArgb(190, 200, 193))) e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1); };
            Controls.Add(l); return l;
        }
        public Label Note(string text)
        {
            var l = new Label { Text = text, AutoSize = false, Height = Sc(60), Width = ItemW(), Font = Brand.Body(10f), ForeColor = Brand.Muted, TextAlign = ContentAlignment.MiddleCenter };
            Controls.Add(l); return l;
        }
    }

    // Franja de resumen arriba: un número grande y un texto (p. ej. «3,2 GB · se pueden liberar»)
    class SummaryStrip : Panel
    {
        readonly Func<int, int> Sc; string big = "–", text = "", hint = ""; Color bigColor = Brand.Green;
        public SummaryStrip(Func<int, int> sc) { Sc = sc; Dock = DockStyle.Top; Height = sc(70); DoubleBuffered = true; ResizeRedraw = true; }
        public void Set(string bigText, string label, string hintText, Color color) { big = bigText ?? ""; text = label ?? ""; hint = hintText ?? ""; bigColor = color; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Brand.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new RectangleF(Sc(12), Sc(10), Width - Sc(24), Height - Sc(14));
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
    }
}
