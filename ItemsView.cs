using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // Visor de estado / informe en tarjetas: una tarjeta por sección, filas «etiqueta → valor», y los valores que empiezan
    // por ✔ ⚠ ✖ ? se dibujan como etiqueta de color en vez de texto plano. Sustituye al RichTextBox de las ventanas de
    // acciones (ActionForm) y de informes (ReportForm), con el mismo aspecto que Info de hardware y Salud de disco.
    class ItemsView : Control
    {
        static readonly Color Border = Color.FromArgb(201, 209, 203), Sep = Color.FromArgb(228, 233, 229), Soft = Color.FromArgb(104, 112, 106);
        // 0 texto normal, 1 bien, 2 aviso, 3 mal, 4 neutro
        static readonly Color[] PillBg = { Color.Empty, Color.FromArgb(222, 243, 219), Color.FromArgb(255, 237, 203), Color.FromArgb(252, 224, 222), Color.FromArgb(229, 234, 230) };
        static readonly Color[] PillFg = { Color.Empty, Color.FromArgb(18, 118, 8), Color.FromArgb(158, 92, 0), Color.FromArgb(180, 35, 30), Color.FromArgb(78, 86, 80) };
        static readonly string[] MarkTxt = { "", "✔", "!", "✖", "?" };

        readonly Func<int, int> Sc;
        List<Item> items; VScrollBar sb; int contentH;
        Font fTitle, fLab, fVal, fPill, fMark, fEmpty;
        StringFormat wrap = new StringFormat(), line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter },
            center = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        public string DefaultTitle = "Estado actual", EmptyText = "Leyendo…";

        public ItemsView(Func<int, int> sc)
        {
            Sc = sc;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Brand.Bg;
            fTitle = Brand.Sub(11f); fLab = Brand.Body(9f); fVal = new Font("Segoe UI Semibold", 9f); fPill = new Font("Segoe UI Semibold", 8.5f); fMark = new Font("Segoe UI", 9f, FontStyle.Bold); fEmpty = Brand.Body(10f);
            sb = new VScrollBar { Dock = DockStyle.Right, Visible = false }; sb.ValueChanged += delegate { Invalidate(); }; Controls.Add(sb);
        }

        public void Set(List<Item> list) { items = list; Relayout(); Invalidate(); }
        public List<Item> Items { get { return items; } }
        // Alto que le falta para mostrar todo sin barra (0 si ya cabe)
        public int MissingHeight { get { return items == null ? 0 : Math.Max(0, contentH - ClientSize.Height); } }

        int ViewW { get { return ClientSize.Width - (sb.Visible ? sb.Width : 0); } }

        void Relayout()
        {
            if (items == null || !IsHandleCreated) { sb.Visible = false; return; }
            using (var g = CreateGraphics()) { contentH = Build(g, false, ClientSize.Width); if (contentH > ClientSize.Height) contentH = Build(g, false, ClientSize.Width - sb.Width); }
            bool need = contentH > ClientSize.Height;
            sb.Visible = need;
            if (need) { int max = Math.Max(0, contentH - ClientSize.Height); if (sb.Value > max) sb.Value = max; sb.Maximum = contentH - 1; sb.LargeChange = Math.Max(1, ClientSize.Height); sb.SmallChange = Sc(40); }
            else sb.Value = 0;
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Relayout(); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!sb.Visible) return;
            int v = sb.Value - Math.Sign(e.Delta) * Sc(60); sb.Value = Math.Max(0, Math.Min(sb.Maximum - sb.LargeChange + 1, v));
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); var f = FindForm(); if (f != null && f == Form.ActiveForm && !ContainsFocus) Focus(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (items == null) { T(g, EmptyText, fEmpty, Soft, 0, 0, ClientSize.Width, ClientSize.Height, center); return; }
            g.TranslateTransform(0, -(sb.Visible ? sb.Value : 0));
            Build(g, true, ViewW);
        }

        // ---- piezas de dibujo
        static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (d < 1) d = 1;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        static void Box(Graphics g, RectangleF r, float rad, Color fill, Color border)
        {
            using (var p = RR(r, rad))
            {
                if (fill != Color.Empty) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty) using (var pen = new Pen(border)) g.DrawPath(pen, p);
            }
        }
        static void T(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, StringFormat sf) { using (var b = new SolidBrush(c)) g.DrawString(s ?? "", f, b, new RectangleF(x, y, w, h), sf); }
        int MH(Graphics g, string s, Font f, int w) { return (int)Math.Ceiling(g.MeasureString(s ?? "", f, new SizeF(Math.Max(10, w), 10000), wrap).Height); }
        int MW(Graphics g, string s, Font f) { return (int)Math.Ceiling(g.MeasureString(s ?? "", f, new SizeF(10000, 1000), line).Width); }

        // Marca al inicio del valor → tipo de etiqueta y texto sin la marca
        static int Kind(string v, out string rest)
        {
            rest = v ?? "";
            if (rest.StartsWith("✔")) { rest = rest.Substring(1).Trim(); return 1; }
            if (rest.StartsWith("⚠")) { rest = rest.Substring(1).Trim(); return 2; }
            if (rest.StartsWith("✖")) { rest = rest.Substring(1).Trim(); return 3; }
            if (rest.StartsWith("? ") || rest.StartsWith("⏳")) { rest = rest.Substring(1).Trim(); return 4; }
            return 0;
        }

        // Dibuja (o solo mide) todo con el ancho dado; devuelve la altura total
        int Build(Graphics g, bool paint, int width)
        {
            int M = Sc(12), G = Sc(10), inner = width - 2 * M, y = M;
            if (inner < Sc(120)) return 0;
            // secciones en orden de aparición (una sección vacía usa el título por defecto)
            var secs = new List<string>(); foreach (var it in items) { string s = string.IsNullOrEmpty(it.Sec) ? DefaultTitle : it.Sec; if (!secs.Contains(s)) secs.Add(s); }
            foreach (string sec in secs)
            {
                var rows = items.Where(it => (string.IsNullOrEmpty(it.Sec) ? DefaultTitle : it.Sec) == sec).ToList();
                int pad = Sc(14), head = Sc(36), x = M + pad, w = inner - 2 * pad;
                int lw = Math.Min(Sc(200), w * 38 / 100), vw = w - lw - Sc(8), padY = Sc(6);
                // medir filas
                var hs = new List<int>();
                foreach (var r in rows)
                {
                    string rest; int k = Kind(r.Value, out rest); bool noLabel = string.IsNullOrEmpty(r.Label);
                    int vwid = noLabel ? w : vw;
                    bool pill = k > 0 && rest.Length <= 34 && rest.IndexOf('\n') < 0;
                    int vh = pill ? Sc(22) : MH(g, rest, fVal, k > 0 ? vwid - Sc(24) : vwid);
                    int lh = noLabel ? 0 : MH(g, r.Label, fLab, lw - Sc(6));
                    hs.Add(Math.Max(Math.Max(vh, lh), Sc(20)) + 2 * padY);
                }
                int bodyH = hs.Sum(); int total = head + Sc(4) + bodyH + Sc(8);
                if (paint)
                {
                    Box(g, new RectangleF(M, y, inner, total), Sc(6), Color.White, Border);
                    using (var b = new SolidBrush(Brand.Green)) g.FillRectangle(b, M + 1, y + Sc(10), Sc(4), head - Sc(20));
                    T(g, sec, fTitle, Brand.Dark, x, y + Sc(8), w, Sc(24), line);
                    using (var pen = new Pen(Sep)) g.DrawLine(pen, M + 1, y + head, M + inner - 1, y + head);
                    int ry = y + head + Sc(4);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        var r = rows[i]; int rh = hs[i]; string rest; int k = Kind(r.Value, out rest); bool noLabel = string.IsNullOrEmpty(r.Label);
                        if (i > 0) using (var pen = new Pen(Sep)) g.DrawLine(pen, x, ry, x + w, ry);
                        int vx = noLabel ? x : x + lw + Sc(8), vwid = noLabel ? w : vw, ty = ry + padY;
                        if (!noLabel) T(g, r.Label, fLab, Soft, x, ty + Sc(1), lw - Sc(6), rh - 2 * padY, wrap);
                        bool pill = k > 0 && rest.Length <= 34 && rest.IndexOf('\n') < 0;
                        if (pill)
                        {
                            int pw = Math.Min(vwid, MW(g, rest, fPill) + Sc(30)), ph = Sc(22);
                            Box(g, new RectangleF(vx, ty, pw, ph), ph / 2f, PillBg[k], Color.Empty);
                            T(g, MarkTxt[k], fMark, PillFg[k], vx + Sc(4), ty, Sc(18), ph, center);
                            T(g, rest, fPill, PillFg[k], vx + Sc(20), ty, pw - Sc(24), ph, new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter });
                        }
                        else if (k > 0)
                        {
                            // texto largo con marca: círculo de color + texto en ese color
                            int d = Sc(16);
                            using (var b = new SolidBrush(PillFg[k])) g.FillEllipse(b, vx, ty + Sc(1), d, d);
                            T(g, MarkTxt[k], new Font("Segoe UI", 7.5f, FontStyle.Bold), Color.White, vx, ty + Sc(1), d, d, center);
                            T(g, rest, fVal, PillFg[k], vx + Sc(24), ty, vwid - Sc(24), rh - 2 * padY, wrap);
                        }
                        else T(g, rest, fVal, Brand.Dark, vx, ty, vwid, rh - 2 * padY, wrap);
                        ry += rh;
                    }
                }
                y += total + G;
            }
            return y - G + M;
        }
    }
}
