using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // Vista «Todas» del lanzador: TODAS las herramientas a la vista a la vez (columnas por categoría, sin plegar ni bajar)
    // y un buscador que apaga lo que no coincide sin mover nada de sitio. Enter abre la marcada; flechas cambian de resultado.
    class AllToolsView : Panel
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        readonly TextBox q; readonly Label count, info; readonly ToolMap map; readonly Panel recent; readonly Func<int, int> Sc;

        public AllToolsView(Func<int, int> sc)
        {
            Sc = sc; Dock = DockStyle.Fill; BackColor = Brand.Panel; Padding = new Padding(sc(14), sc(10), sc(14), sc(6));

            // ---- buscador
            var top = new Panel { Dock = DockStyle.Top, Height = sc(44) };
            var box = new Panel { BackColor = Color.White, Location = new Point(0, sc(2)), Size = new Size(sc(380), sc(32)) };
            var lens = new Label { Text = "", Font = new Font("Segoe MDL2 Assets", 11f, GraphicsUnit.Point), ForeColor = Brand.Green, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(sc(4), 0), Size = new Size(sc(26), sc(32)) };
            q = new TextBox { BorderStyle = BorderStyle.None, Font = Brand.Body(10.5f), Location = new Point(sc(34), sc(7)), Width = sc(336), BackColor = Color.White };
            box.Controls.Add(q); box.Controls.Add(lens);
            box.Click += delegate { q.Focus(); }; lens.Click += delegate { q.Focus(); };
            count = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(9f), Location = new Point(sc(394), sc(10)) };
            // «Recientes»: en el mismo sitio que el contador (se ven cuando no se está buscando)
            recent = new Panel { Location = new Point(sc(394), sc(2)), Height = sc(32) };
            top.Resize += delegate { recent.Width = Math.Max(0, top.ClientSize.Width - recent.Left); FillRecent(); };
            top.Controls.Add(box); top.Controls.Add(count); top.Controls.Add(recent);
            q.HandleCreated += delegate { SendMessage(q.Handle, 0x1501, (IntPtr)1, "Escribe para buscar…  Enter abre"); };   // EM_SETCUEBANNER

            // ---- línea de abajo: para qué sirve lo señalado
            info = new Label { Dock = DockStyle.Bottom, Height = sc(26), ForeColor = Color.FromArgb(90, 90, 90), Font = Brand.Body(9f), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

            map = new ToolMap(sc) { Dock = DockStyle.Fill };
            map.Pointed += delegate (Tool t) { ShowInfo(t); };
            map.Picked += delegate (Tool t) { Open(t); };

            q.TextChanged += delegate { Filter(); };
            q.KeyDown += delegate (object s, KeyEventArgs e)
            {
                switch (e.KeyCode)
                {
                    case Keys.Escape: q.Clear(); break;
                    case Keys.Enter: if (map.Selected != null) Open(map.Selected); break;
                    case Keys.Down: map.Move(1, false); break;
                    case Keys.Up: map.Move(-1, false); break;
                    case Keys.Right: if (q.SelectionStart < q.TextLength) return; map.Move(1, true); break;
                    case Keys.Left: if (q.SelectionStart > 0 || q.SelectionLength > 0) return; map.Move(-1, true); break;
                    default: return;
                }
                e.SuppressKeyPress = true; e.Handled = true;
                ShowInfo(map.Selected);
            };

            Controls.Add(map); Controls.Add(info); Controls.Add(top);
            Filter();
        }

        public void FocusSearch() { q.Focus(); q.SelectAll(); FillRecent(); }

        void Open(Tool t) { Catalog.Open(t, false); FillRecent(); }

        static readonly Color ChipHot = Color.FromArgb(226, 240, 226);
        // una «ficha» por herramienta reciente, las que quepan a lo ancho
        void FillRecent()
        {
            bool searching = q.Text.Trim().Length > 0;
            count.Visible = searching; recent.Visible = !searching;
            if (searching || recent.Width <= 0) return;
            recent.SuspendLayout();
            foreach (Control c in recent.Controls.Cast<Control>().ToList()) c.Dispose();
            var font = Brand.Body(9f); var gf = new Font("Segoe MDL2 Assets", 10f, GraphicsUnit.Point);
            var title = new Label { Text = "Recientes", AutoSize = true, ForeColor = Brand.Muted, Font = font, Location = new Point(0, Sc(8)) };
            recent.Controls.Add(title);
            int x = title.PreferredWidth + Sc(8), shown = 0;
            foreach (var t in Recent.Load())
            {
                int w = Math.Min(Sc(170), Sc(32) + TextRenderer.MeasureText(t.Name, font).Width);
                if (x + w > recent.Width) break;
                var tool = t;
                var chip = new Label { Location = new Point(x, 0), Size = new Size(w, Sc(32)), BackColor = Color.White, Cursor = Cursors.Hand };
                chip.Paint += delegate (object s, PaintEventArgs e)
                {
                    TextRenderer.DrawText(e.Graphics, Launcher.Glyph(tool.Id), gf, new Rectangle(Sc(6), 0, Sc(20), chip.Height), tool.Available ? Brand.Green : Color.Silver, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(e.Graphics, tool.Name, font, new Rectangle(Sc(28), 0, chip.Width - Sc(32), chip.Height), Brand.Dark, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                };
                chip.MouseEnter += delegate { chip.BackColor = ChipHot; ShowInfo(tool); };
                chip.MouseLeave += delegate { chip.BackColor = Color.White; ShowInfo(map.Selected); };
                chip.Click += delegate { Open(tool); };
                recent.Controls.Add(chip);
                x += w + Sc(6); shown++;
            }
            if (shown == 0) title.Text = "Aquí saldrán las últimas herramientas que abras";
            recent.ResumeLayout();
        }

        void ShowInfo(Tool t)
        {
            if (t == null) { info.Text = q.Text.Trim().Length > 0 ? "" : "Clic para abrir  ·  escribe para buscar  ·  flechas y Enter para abrir sin el ratón  ·  Ctrl+F vuelve aquí"; return; }
            info.Text = t.Name + "  —  " + (t.Available ? t.Desc : "No encontrado (" + t.Exe + ")") + "   ·   " + t.Tab;
        }

        void Filter()
        {
            string[] words = Norm(q.Text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int n = map.SetFilter(words.Length == 0 ? null : (Func<Tool, bool>)(t => Matches(t, words)));
            count.ForeColor = words.Length > 0 && n == 0 ? Color.FromArgb(190, 60, 40) : Brand.Muted;
            count.Text = words.Length == 0 ? Catalog.All.Count + " herramientas"
                       : n == 0 ? "Sin resultados  ·  Esc para borrar"
                       : n + (n == 1 ? " resultado" : " resultados") + "  ·  Enter abre el marcado, flechas para cambiar";
            ShowInfo(map.Selected);
            if (recent != null) FillRecent();
        }

        static bool Matches(Tool t, string[] words)
        {
            string hay = Norm(t.Name + " " + t.Desc + " " + t.Tab + " " + t.Id);
            foreach (string w in words) if (hay.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        // minúsculas y sin tildes: «reparacion» encuentra «Reparación»
        static string Norm(string s)
        {
            var d = (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD); var sb = new StringBuilder(d.Length);
            foreach (char c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString();
        }
    }

    // Mapa de herramientas dibujado a mano: categorías en columnas (sin partir una categoría), filas compactas.
    // No toma el foco: el teclado sigue en el buscador.
    class ToolMap : Panel
    {
        class Cell { public Rectangle R; public Tool T; public string Tab; }

        readonly Func<int, int> Sc;
        readonly Font fCat, fName, fGlyph, fCatGlyph;
        readonly List<Cell> cells = new List<Cell>();
        Func<Tool, bool> filter; Tool hot; int sel = -1;      // sel = índice en Tools()
        int layoutW = -1, layoutH = -1, lastNeed;

        public event Action<Tool> Pointed, Picked;
        public Tool Selected { get { var l = Tools(); return sel >= 0 && sel < l.Count ? l[sel].T : null; } }

        static readonly Color HotBg = Color.FromArgb(226, 240, 226), SelBg = Color.FromArgb(214, 236, 210), Line = Color.FromArgb(214, 222, 216), Off = Color.FromArgb(205, 209, 206);

        public ToolMap(Func<int, int> sc)
        {
            Sc = sc; DoubleBuffered = true; AutoScroll = true; BackColor = Color.FromArgb(246, 248, 246);
            SetStyle(ControlStyles.Selectable, false); SetStyle(ControlStyles.ResizeRedraw, true);
            fCat = Brand.Sub(10.5f); fName = Brand.Body(9.5f);
            fGlyph = new Font("Segoe MDL2 Assets", 12f, GraphicsUnit.Point); fCatGlyph = new Font("Segoe MDL2 Assets", 13f, GraphicsUnit.Point);
        }

        List<Cell> Tools() { Layout0(); return cells.Where(c => c.T != null && (filter == null || filter(c.T))).ToList(); }

        // devuelve cuántas coinciden; marca la primera para que Enter la abra
        public int SetFilter(Func<Tool, bool> f)
        {
            filter = f;
            int n = f == null ? 0 : Tools().Count;
            sel = n > 0 ? 0 : -1;
            EnsureSelVisible(); Invalidate();
            return n;
        }

        // arriba/abajo = siguiente en orden de lectura; izquierda/derecha = la más cercana en la columna de al lado
        public void Move(int d, bool horizontal)
        {
            var l = Tools(); if (l.Count == 0) return;
            if (sel < 0) sel = d > 0 ? 0 : l.Count - 1;
            else if (!horizontal) sel = (sel + d + l.Count) % l.Count;
            else
            {
                var cur = l[sel].R; int best = -1, bestScore = int.MaxValue;
                for (int i = 0; i < l.Count; i++)
                {
                    var r = l[i].R; if (d > 0 ? r.X <= cur.X : r.X >= cur.X) continue;
                    int score = Math.Abs(r.X - cur.X) * 4 + Math.Abs(r.Y - cur.Y);   // primero la columna más cercana, después la fila más parecida
                    if (score < bestScore) { bestScore = score; best = i; }
                }
                if (best >= 0) sel = best;
            }
            EnsureSelVisible(); Invalidate();
        }

        void EnsureSelVisible()
        {
            var l = Tools(); if (sel < 0 || sel >= l.Count) return;
            var r = l[sel].R; int y = -AutoScrollPosition.Y;
            if (r.Top < y) AutoScrollPosition = new Point(0, r.Top - Sc(8));
            else if (r.Bottom > y + ClientSize.Height) AutoScrollPosition = new Point(0, r.Bottom - ClientSize.Height + Sc(8));
        }

        void Layout0()
        {
            // El ancho se toma SIN contar la barra de desplazamiento (si está puesta se le suma): así que aparezca o no no cambia el reparto
            // y no hay bucle «aparece la barra → se achica → cabe → desaparece → se agranda…» que la hacía parpadear.
            int sb = SystemInformation.VerticalScrollBarWidth, full = ClientSize.Width + (VerticalScroll.Visible ? sb : 0), H = ClientSize.Height;
            if (full == layoutW && H == layoutH && cells.Count > 0) return; layoutW = full; layoutH = H;
            var tabs = new List<string>(); var its = new List<List<Tool>>();
            foreach (var tab in Catalog.Tabs) { var l = Catalog.All.Where(t => t.Tab == tab).ToList(); if (l.Count > 0) { tabs.Add(tab); its.Add(l); } }
            // Primero con el tamaño normal; si no cabe en la ventana, se compacta filas y columnas hasta que quepa
            int[][] tries = { new[] { 23, 30, 215 }, new[] { 21, 28, 215 }, new[] { 21, 28, 195 }, new[] { 19, 26, 195 }, new[] { 19, 26, 180 } };
            bool fits = false;
            for (int k = 0; k < tries.Length && !fits; k++)
                { lastNeed = Build(tabs, its, full, Sc(tries[k][0]), Sc(tries[k][1]), Sc(tries[k][2])); fits = lastNeed <= H; }
            int need;
            if (!fits) need = Build(tabs, its, full - sb, Sc(tries[tries.Length - 1][0]), Sc(tries[tries.Length - 1][1]), Sc(tries[tries.Length - 1][2]));      // no cabe: habrá barra y se reparte en lo que queda
            else need = lastNeed;
            AutoScrollMinSize = new Size(0, need);      // UNA sola vez y con el resultado final: las pruebas intermedias no deben encender la barra
        }

        // Reparte las categorías en columnas con esos tamaños y devuelve el alto que ocupa
        int Build(List<string> tabs, List<List<Tool>> items, int W, int rowH, int headH, int colMin)
        {
            cells.Clear();
            int pad = Sc(10), gap = Sc(10), n = tabs.Count;
            Func<int, int> hOf = i => headH + items[i].Count * rowH;

            int cols = Math.Max(1, Math.Min(n, (W - 2 * pad) / colMin));
            // el menor alto de columna que permite repartir las categorías (en orden) en «cols» columnas
            int cap = Enumerable.Range(0, n).Select(hOf).Max();
            for (; ; cap += Sc(4))
            {
                int used = 1, h = 0;
                for (int i = 0; i < n; i++) { int gh = hOf(i); if (h > 0 && h + gap + gh > cap) { used++; h = gh; } else h += (h > 0 ? gap : 0) + gh; }
                if (used <= cols) break;
            }
            int colW = (W - 2 * pad) / cols, col = 0, y = pad, maxY = 0;
            for (int i = 0; i < n; i++)
            {
                int gh = hOf(i);
                if (y > pad && y - pad + gap + gh > cap) { col++; y = pad; }
                else if (y > pad) y += gap;
                int x = pad + col * colW;
                cells.Add(new Cell { R = new Rectangle(x, y, colW - Sc(12), headH), Tab = tabs[i] }); y += headH;
                foreach (var t in items[i]) { cells.Add(new Cell { R = new Rectangle(x, y, colW - Sc(12), rowH), T = t, Tab = tabs[i] }); y += rowH; }
                maxY = Math.Max(maxY, y);
            }
            return maxY + pad;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Layout0();
            var g = e.Graphics; g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
            const TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            const TextFormatFlags cf = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            var selTool = Selected;
            foreach (var c in cells)
            {
                var r = c.R;
                if (c.T == null)
                {   // ---- encabezado de categoría
                    bool any = filter == null || cells.Any(o => o.T != null && o.Tab == c.Tab && filter(o.T));
                    TextRenderer.DrawText(g, Launcher.TabGlyph(c.Tab), fCatGlyph, new Rectangle(r.X, r.Y, Sc(26), r.Height - Sc(4)), any ? Brand.Green : Off, cf);
                    TextRenderer.DrawText(g, c.Tab, fCat, new Rectangle(r.X + Sc(32), r.Y, r.Width - Sc(32), r.Height - Sc(4)), any ? Brand.Dark : Off, tf);
                    using (var p = new Pen(any ? Line : Color.FromArgb(232, 236, 233))) g.DrawLine(p, r.X, r.Bottom - Sc(3), r.Right, r.Bottom - Sc(3));
                    continue;
                }
                // ---- herramienta
                bool match = filter == null || filter(c.T), ok = c.T.Available;
                bool isSel = c.T == selTool, isHot = c.T == hot;
                if (isSel || isHot) using (var b = new SolidBrush(isSel ? SelBg : HotBg)) g.FillRectangle(b, r);
                if (isSel) using (var b = new SolidBrush(Brand.Green)) g.FillRectangle(b, r.X, r.Y, Sc(3), r.Height);
                TextRenderer.DrawText(g, Launcher.Glyph(c.T.Id), fGlyph, new Rectangle(r.X + Sc(4), r.Y, Sc(26), r.Height), !match ? Off : ok ? Brand.Green : Color.Silver, cf);
                TextRenderer.DrawText(g, c.T.Name, fName, new Rectangle(r.X + Sc(34), r.Y, r.Width - Sc(36), r.Height), !match ? Off : ok ? Brand.Dark : Brand.Muted, tf);
            }
        }

        Cell At(Point p)
        {
            p.Offset(-AutoScrollPosition.X, -AutoScrollPosition.Y);
            foreach (var c in cells) if (c.T != null && c.R.Contains(p) && (filter == null || filter(c.T))) return c;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var c = At(e.Location); var t = c == null ? null : c.T;
            Cursor = t != null ? Cursors.Hand : Cursors.Default;
            if (t != hot) { hot = t; Invalidate(); if (Pointed != null) Pointed(t ?? Selected); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot != null) { hot = null; Invalidate(); if (Pointed != null) Pointed(Selected); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            var c = At(e.Location); if (c != null && Picked != null) Picked(c.T);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); layoutW = -1; layoutH = -1; Invalidate(); }
        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    }
}
