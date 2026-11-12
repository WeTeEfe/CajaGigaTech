using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // Mapa de bloques (treemap "squarified"): cada carpeta o archivo es un rectangulo proporcional a su tamaño.
    class TreemapPanel : Panel
    {
        List<SizeEntry> items = new List<SizeEntry>(); long total;
        List<RectangleF> rects = new List<RectangleF>();
        int hover = -1, sel = -1;
        ToolTip tip = new ToolTip { InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 15000 };
        string lastTip = "";
        const int MaxBlocks = 220;

        public event Action<SizeEntry> SelectionChanged;
        public event Action<SizeEntry> EntryOpened;
        public event Action<SizeEntry, Point> ContextRequested;

        public TreemapPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(35, 35, 35);
        }

        public void SetData(List<SizeEntry> data, long totalSize) { SetData(data, totalSize, false); }

        // keepSel = true: actualizacion en vivo durante el analisis (se conserva el bloque seleccionado)
        public void SetData(List<SizeEntry> data, long totalSize, bool keepSel)
        {
            string selPath = keepSel && sel >= 0 && sel < items.Count ? items[sel].Path : null;
            var list = data.Where(x => x.Size > 0).OrderByDescending(x => x.Size).ToList();
            if (list.Count > MaxBlocks)
            {
                var rest = list.Skip(MaxBlocks - 1).ToList();
                list = list.Take(MaxBlocks - 1).ToList();
                list.Add(new SizeEntry { Name = "otros (" + rest.Count + ")", Path = null, Size = rest.Sum(x => x.Size), IsDir = false });
            }
            items = list; total = totalSize; hover = sel = -1;
            if (selPath != null) sel = list.FindIndex(x => x.Path == selPath);
            Relayout(); Invalidate();
        }

        void Relayout()
        {
            rects = new List<RectangleF>();
            if (items.Count == 0 || Width < 4 || Height < 4) return;
            var area = new RectangleF(2, 2, Width - 4, Height - 4);
            double sum = items.Sum(x => (double)x.Size);
            var areas = items.Select(x => x.Size / sum * area.Width * area.Height).ToArray();
            rects = Squarify(areas, area);
        }

        static double Worst(List<double> row, double w)
        {
            double s = row.Sum(), mx = row.Max(), mn = row.Min();
            return Math.Max(w * w * mx / (s * s), s * s / (w * w * mn));
        }

        static List<RectangleF> Squarify(double[] a, RectangleF r)
        {
            var res = new RectangleF[a.Length];
            int i = 0; double x = r.X, y = r.Y, w = r.Width, h = r.Height;
            while (i < a.Length)
            {
                double side = Math.Min(w, h);
                var row = new List<double> { a[i] }; int j = i + 1;
                while (j < a.Length)
                {
                    var next = new List<double>(row) { a[j] };
                    if (Worst(next, side) <= Worst(row, side)) { row = next; j++; } else break;
                }
                double s = row.Sum();
                if (w >= h)
                {   // columna a la izquierda
                    double cw = s / h, cy = y;
                    for (int n = 0; n < row.Count; n++) { double ih = row[n] / cw; res[i + n] = new RectangleF((float)x, (float)cy, (float)cw, (float)ih); cy += ih; }
                    x += cw; w -= cw;
                }
                else
                {   // fila arriba
                    double rh = s / w, cx = x;
                    for (int n = 0; n < row.Count; n++) { double iw = row[n] / rh; res[i + n] = new RectangleF((float)cx, (float)y, (float)iw, (float)rh); cx += iw; }
                    y += rh; h -= rh;
                }
                i = j;
                if (w < 0.5 || h < 0.5) { for (int n = i; n < a.Length; n++) res[n] = new RectangleF((float)x, (float)y, 0, 0); break; }
            }
            return res.ToList();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        static readonly Dictionary<string, Color> TypeColors = BuildColors();
        static Dictionary<string, Color> BuildColors()
        {
            var d = new Dictionary<string, Color>();
            Action<string, Color> add = delegate (string exts, Color c) { foreach (string e in exts.Split(' ')) d[e] = c; };
            add("jpg jpeg png gif bmp webp tif tiff ico psd heic raw", Color.FromArgb(150, 90, 190));
            add("mp4 mkv avi mov wmv flv webm m4v ts", Color.FromArgb(200, 70, 70));
            add("mp3 wav flac aac ogg m4a wma", Color.FromArgb(205, 110, 150));
            add("zip rar 7z iso gz tar cab wim vhd vhdx img", Color.FromArgb(220, 140, 40));
            add("exe dll sys msi msu drv", Color.FromArgb(70, 130, 180));
            add("doc docx xls xlsx ppt pptx pdf txt rtf odt csv", Color.FromArgb(60, 110, 200));
            add("cs js ts py cpp c h java json xml html css php sql bat ps1 vbs", Color.FromArgb(40, 150, 140));
            add("log tmp bak old dmp etl", Color.FromArgb(120, 120, 120));
            return d;
        }

        static Color ColorOf(SizeEntry e, int idx)
        {
            if (e.Path == null) return Color.FromArgb(90, 90, 90);
            if (e.IsDir)
            {   // carpetas: verdes de la marca, variando para distinguirlas
                int h = 17; foreach (char ch in e.Name) h = unchecked(h * 31 + ch); idx = h & 0x7fffff;      // color estable: no cambia cuando el bloque cambia de lugar
                double[] hue = { 135, 175, 205, 90, 155, 225, 110, 190 };
                return Hsv(hue[idx % hue.Length], 0.55 + (idx % 3) * 0.07, 0.50 + ((idx / 8) % 3) * 0.08);
            }
            string ext = System.IO.Path.GetExtension(e.Name).TrimStart('.').ToLowerInvariant();
            Color c; return TypeColors.TryGetValue(ext, out c) ? c : Color.FromArgb(100, 120, 130);
        }

        static Color Hsv(double h, double s, double v)
        {
            int hi = (int)(h / 60) % 6; double f = h / 60 - Math.Floor(h / 60);
            double p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
            double r, g, b;
            switch (hi) { case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break; case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break; }
            return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
        }

        static string Fmt(long b)
        {
            double g = b / 1073741824.0; if (g >= 1) return g.ToString("0.0") + " GB";
            double m = b / 1048576.0; if (m >= 1) return m.ToString("0.0") + " MB";
            return (b / 1024.0).ToString("0") + " KB";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, "Sin datos", Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            using (var fb = new Font(Brand.Body(8.5f), FontStyle.Bold)) using (var fs = Brand.Body(7.5f))
            using (var white = new SolidBrush(Color.White)) using (var soft = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                for (int i = 0; i < rects.Count && i < items.Count; i++)
                {
                    var r = rects[i]; if (r.Width < 1 || r.Height < 1) continue;
                    var rr = RectangleF.Inflate(r, -1f, -1f); if (rr.Width < 1 || rr.Height < 1) continue;
                    Color c = ColorOf(items[i], i);
                    using (var br = new LinearGradientBrush(rr, ControlPaint.Light(c, 0.15f), ControlPaint.Dark(c, 0.1f), 90f)) g.FillRectangle(br, rr);
                    if (i == sel || i == hover)
                        using (var pen = new Pen(i == sel ? Brand.Lima : Color.White, i == sel ? 3f : 2f)) g.DrawRectangle(pen, rr.X + 1, rr.Y + 1, rr.Width - 2, rr.Height - 2);
                    if (rr.Width > 46 && rr.Height > 18)
                    {
                        var tr = new RectangleF(rr.X + 4, rr.Y + 3, rr.Width - 8, 16);
                        g.DrawString((items[i].IsDir ? "▸ " : "") + items[i].Name, fb, white, tr, sf);
                        if (rr.Height > 34) g.DrawString(Fmt(items[i].Size), fs, soft, new RectangleF(rr.X + 4, rr.Y + 19, rr.Width - 8, 14), sf);
                    }
                }
            }
        }

        int Hit(Point p)
        {
            for (int i = 0; i < rects.Count && i < items.Count; i++) if (rects[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Hit(e.Location);
            if (h != hover)
            {
                hover = h; Invalidate();
                string t = h < 0 ? "" : items[h].Name + "\n" + Fmt(items[h].Size) + (total > 0 ? "  ·  " + (100.0 * items[h].Size / total).ToString("0.0") + " %" : "") + (items[h].IsDir ? "  ·  " + items[h].Files.ToString("N0") + " archivos" : "") + (items[h].Path != null ? "\n" + items[h].Path : "");
                if (t != lastTip) { lastTip = t; tip.SetToolTip(this, t); }
            }
            Cursor = (h >= 0 && items[h].IsDir && items[h].Path != null) ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            int h = Hit(e.Location);
            sel = h; Invalidate();
            if (SelectionChanged != null) SelectionChanged(h < 0 ? null : items[h]);
            if (e.Button == MouseButtons.Right && ContextRequested != null) ContextRequested(h < 0 ? null : items[h], PointToScreen(e.Location));
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int h = Hit(e.Location);
            if (h >= 0 && e.Button == MouseButtons.Left && EntryOpened != null) EntryOpened(items[h]);
        }
    }
}
