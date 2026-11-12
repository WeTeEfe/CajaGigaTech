using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Management;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ===================================================== SALUD DE DISCO
    // Datos de un disco físico (SMART + contadores de fiabilidad de Windows) y su veredicto en lenguaje claro
    class DiskVol { public string Letter = "", Label = ""; public long Free, Size; }
    class DiskData
    {
        public long Index, Size, Temp = -1, Wear = -1, Poh = -1, Realloc = -1, Pending = -1, Uncorr = -1, Cycles = -1, Parks = -1;
        public string Model = "", Media = "", Bus = "", Serial = "", Firmware = "", Iface = "", WinHealth = "";
        public bool PredFail, NoData;
        public int Level;                                  // 0 bueno, 1 atención, 2 malo, 3 sin datos
        public List<string> Bad = new List<string>(), Warn = new List<string>();
        public List<DiskVol> Vols = new List<DiskVol>();
        public bool HotLimit { get { return Temp >= (Media == "HDD" ? 55 : 70); } }
        public long Damaged { get { long s = 0; bool any = false; foreach (long v in new[] { Realloc, Pending, Uncorr }) if (v >= 0) { s += v; any = true; } return any ? s : -1; } }
        public string Verdict
        {
            get
            {
                switch (Level)
                {
                    case 2: return "Disco en mal estado: " + string.Join("; ", Bad.ToArray()) + ".";
                    case 1: return "Necesita atención: " + string.Join("; ", Warn.ToArray()) + ".";
                    case 3: return "Este disco no informa de su estado de salud.";
                    default: return "El disco está bien: sin señales de fallo.";
                }
            }
        }
        public string Advice
        {
            get
            {
                switch (Level)
                {
                    case 2: return "Respalda los datos cuanto antes y cambia el disco.";
                    case 1: return "Haz una copia de los datos importantes y vuelve a revisarlo en unas semanas.";
                    case 3: return "Suele pasar con discos USB o en RAID: el controlador no deja leer los datos SMART.";
                    default: return "No hay que hacer nada.";
                }
            }
        }
    }

    static class DiskHealth
    {
        static string S(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? "" : o.ToString().Trim(); } catch { return ""; } }
        static long L(ManagementBaseObject m, string p, long def) { try { object o = m[p]; return o == null ? def : Convert.ToInt64(o); } catch { return def; } }
        public static string Gb(long b) { double g = b / 1073741824.0; return g >= 1000 ? (g / 1024).ToString("0.##") + " TB" : g >= 100 ? Math.Round(g).ToString("0") + " GB" : g.ToString("0.#") + " GB"; }

        static List<ManagementObject> Q(string scope, string q)
        {
            var l = new List<ManagementObject>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher(scope, q).Get()) l.Add(m); } catch { }
            return l;
        }

        // Atributos SMART ATA: 12 bytes por entrada desde el byte 2 (id, flags[2], valor, peor, crudo[6], reservado)
        static Dictionary<int, long> Smart(byte[] v)
        {
            var d = new Dictionary<int, long>();
            if (v == null) return d;
            for (int i = 2; i + 11 < v.Length && i < 362; i += 12)
            {
                int id = v[i]; if (id == 0) continue;
                long raw = 0; for (int b = 5; b >= 0; b--) raw = raw * 256 + v[i + 5 + b];
                d[id] = raw;
            }
            return d;
        }

        public static List<DiskData> Read()
        {
            var r = new List<DiskData>();
            var phys = Q(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk");
            var ata = Q(@"root\wmi", "SELECT * FROM MSStorageDriver_ATAPISmartData");
            var pred = Q(@"root\wmi", "SELECT * FROM MSStorageDriver_FailurePredictStatus");

            foreach (var dd in Q("root\\cimv2", "SELECT * FROM Win32_DiskDrive").OrderBy(x => L(x, "Index", 0)))
            {
                var d = new DiskData { Index = L(dd, "Index", 0), Model = S(dd, "Model"), Size = L(dd, "Size", 0), Serial = S(dd, "SerialNumber"), Firmware = S(dd, "FirmwareRevision"), Iface = S(dd, "InterfaceType") };
                if (d.Model.IndexOf("Virtual Disk", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                ManagementObject pd = phys.FirstOrDefault(p => S(p, "DeviceId") == d.Index.ToString());
                if (pd != null)
                {
                    string mt = S(pd, "MediaType"); d.Media = mt == "4" ? "SSD" : mt == "3" ? "HDD" : "";
                    string bt = S(pd, "BusType"); d.Bus = bt == "17" ? "NVMe" : bt == "11" ? "SATA" : bt == "8" ? "RAID" : bt == "7" ? "USB" : "";
                    d.WinHealth = S(pd, "HealthStatus");
                    try { foreach (ManagementObject rc in pd.GetRelated("MSFT_StorageReliabilityCounter")) { d.Temp = L(rc, "Temperature", -1); d.Wear = L(rc, "Wear", -1); d.Poh = L(rc, "PowerOnHours", -1); } } catch { }
                }

                string pnp = S(dd, "PNPDeviceID");
                var sm = new Dictionary<int, long>();
                var a = ata.FirstOrDefault(x => S(x, "InstanceName").StartsWith(pnp, StringComparison.OrdinalIgnoreCase));
                if (a != null) { try { sm = Smart((byte[])a["VendorSpecific"]); } catch { } }
                var pf = pred.FirstOrDefault(x => S(x, "InstanceName").StartsWith(pnp, StringComparison.OrdinalIgnoreCase));
                if (pf != null) { try { d.PredFail = Convert.ToBoolean(pf["PredictFailure"]); } catch { } }

                if (sm.ContainsKey(5)) d.Realloc = sm[5]; if (sm.ContainsKey(197)) d.Pending = sm[197]; if (sm.ContainsKey(198)) d.Uncorr = sm[198];
                if (d.Poh < 0 && sm.ContainsKey(9)) d.Poh = sm[9] & 0xFFFFFFFFL;
                if (d.Temp <= 0 && sm.ContainsKey(194)) d.Temp = sm[194] & 0xFF;
                if (d.Temp == 0) d.Temp = -1;
                if (sm.ContainsKey(12)) d.Cycles = sm[12] & 0xFFFFFFFFL;
                if (sm.ContainsKey(193)) d.Parks = sm[193] & 0xFFFFFFFFL;
                d.NoData = pd == null && sm.Count == 0;

                // ---- veredicto
                if (d.WinHealth == "1") d.Warn.Add("Windows lo marca con advertencia");
                if (d.WinHealth == "2") d.Bad.Add("Windows lo marca como no saludable");
                if (d.PredFail) d.Bad.Add("el propio disco avisa de un fallo próximo");
                if (d.Realloc >= 50 || d.Pending >= 10 || d.Uncorr >= 10) d.Bad.Add("muchos sectores dañados");
                else if (d.Realloc > 0 || d.Pending > 0 || d.Uncorr > 0) d.Warn.Add("tiene sectores dañados o reasignados");
                if (d.Wear >= 90) d.Bad.Add("el SSD ha gastado el " + d.Wear + " % de su vida");
                else if (d.Wear >= 70) d.Warn.Add("el SSD ha gastado el " + d.Wear + " % de su vida");
                if (d.Temp > 0 && d.HotLimit) d.Warn.Add("temperatura alta (" + d.Temp + " °C)");
                d.Level = d.Bad.Count > 0 ? 2 : d.Warn.Count > 0 ? 1 : d.NoData ? 3 : 0;

                try
                {
                    foreach (ManagementObject part in dd.GetRelated("Win32_DiskPartition"))
                        foreach (ManagementObject ld in part.GetRelated("Win32_LogicalDisk"))
                            d.Vols.Add(new DiskVol { Letter = S(ld, "DeviceID"), Label = S(ld, "VolumeName"), Free = L(ld, "FreeSpace", 0), Size = L(ld, "Size", 0) });
                    d.Vols = d.Vols.OrderBy(v => v.Letter).ToList();
                }
                catch { }
                r.Add(d);
            }
            return r;
        }

        // Versión en texto (para el Informe completo y para «Copiar»)
        public static List<Item> Collect() { return ToItems(Read()); }

        public static List<Item> ToItems(List<DiskData> disks)
        {
            var r = new List<Item>();
            foreach (var d in disks)
            {
                string sec = "Disco " + d.Index + ": " + d.Model;
                Action<string, string> add = delegate (string l, string v) { if (!string.IsNullOrWhiteSpace(v)) r.Add(new Item(sec, l, v.Trim())); };
                string mark = d.Level == 2 ? "✖ MALO: " : d.Level == 1 ? "⚠ ATENCIÓN: " : d.Level == 3 ? "? " : "✔ BUENO: ";
                add("Veredicto", mark + d.Verdict + " " + d.Advice);
                add("Tipo", (d.Media + " " + d.Bus).Trim());
                add("Capacidad", Gb(d.Size));
                add("Interfaz", d.Iface);
                add("N° de serie", d.Serial);
                add("Firmware", d.Firmware);
                add("Estado según Windows", d.WinHealth == "0" ? "Saludable" : d.WinHealth == "1" ? "Advertencia" : d.WinHealth == "2" ? "No saludable" : "");
                if (d.Temp >= 0) add("Temperatura", d.Temp + " °C");
                if (d.Wear >= 0 && d.Media != "HDD") add("Desgaste (vida usada)", d.Wear + " %");
                if (d.Poh >= 0) add("Horas encendido", d.Poh.ToString("N0") + "  (" + Math.Round(d.Poh / 24.0) + " días)");
                if (d.Realloc >= 0) add("Sectores reasignados", d.Realloc.ToString());
                if (d.Pending >= 0) add("Sectores pendientes", d.Pending.ToString());
                if (d.Uncorr >= 0) add("Incorregibles", d.Uncorr.ToString());
                if (d.Parks >= 0) add("Ciclos de estacionamiento", d.Parks.ToString("N0"));
                if (d.Cycles >= 0) add("Veces encendido", d.Cycles.ToString("N0"));
                add("Unidades", string.Join("   ", d.Vols.Select(v => v.Letter + " " + Gb(v.Free) + " libres de " + Gb(v.Size)).ToArray()));
            }
            if (r.Count == 0) r.Add(new Item("Discos", "Sin datos", "No se pudo leer ningún disco"));
            return r;
        }
    }

    // ---------------------------------------------------- tarjeta dibujada de un disco
    class DiskCard : Control
    {
        static readonly Color Border = Color.FromArgb(201, 209, 203), Sep = Color.FromArgb(228, 233, 229), Soft = Color.FromArgb(118, 126, 120), Track = Color.FromArgb(232, 236, 233);
        // por nivel: 0 bueno, 1 atención, 2 malo, 3 sin datos
        static readonly Color[] Fg = { Color.FromArgb(18, 118, 8), Color.FromArgb(190, 110, 0), Color.FromArgb(190, 35, 30), Color.FromArgb(110, 118, 112) };
        static readonly Color[] Bg = { Color.FromArgb(232, 246, 229), Color.FromArgb(255, 241, 214), Color.FromArgb(252, 228, 226), Color.FromArgb(236, 240, 237) };
        static readonly string[] Word = { "BUENO", "ATENCIÓN", "MALO", "SIN DATOS" }, Mark = { "✔", "!", "✖", "?" };

        readonly DiskData d; readonly Func<int, int> Sc; bool open; Rectangle linkR;
        Font fTitle, fSub, fCap, fBig, fBody, fBold, fMark, fPill, fSmall, fIcon;
        StringFormat wrap = new StringFormat(), line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter },
            center = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center },
            right = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter };

        public DiskCard(DiskData disk, Func<int, int> sc)
        {
            d = disk; Sc = sc;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            fTitle = Brand.Sub(12.5f); fSub = Brand.Body(9f); fCap = new Font("Segoe UI", 7.5f, FontStyle.Bold); fBig = Brand.Sub(15f); fBody = Brand.Body(9.5f);
            fBold = new Font("Segoe UI Semibold", 10f); fMark = new Font("Segoe UI", 20f, FontStyle.Bold); fPill = new Font("Segoe UI Semibold", 8.5f); fSmall = Brand.Body(8.5f);
            fIcon = new Font("Segoe MDL2 Assets", 14f);
            BackColor = Color.White; Margin = new Padding(0, 0, 0, sc(12));
        }

        // Se mide con el ancho dado; la altura cambia al abrir o cerrar «Detalles técnicos»
        public void Fit(int width) { Width = width; using (var g = CreateGraphics()) Height = Build(g, false); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Brand.Bg);
            Build(g, true);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = linkR.Contains(e.Location) ? Cursors.Hand : Cursors.Default; }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (linkR.Contains(e.Location)) { open = !open; Fit(Width); if (Parent != null) Parent.PerformLayout(); }
        }

        static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float k = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (k < 1) k = 1;
            p.AddArc(r.X, r.Y, k, k, 180, 90); p.AddArc(r.Right - k, r.Y, k, k, 270, 90); p.AddArc(r.Right - k, r.Bottom - k, k, k, 0, 90); p.AddArc(r.X, r.Bottom - k, k, k, 90, 90);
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

        static string Join(params string[] p) { return string.Join("  ·  ", p.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray()); }

        static string Hours(long h)
        {
            double days = h / 24.0;
            if (days >= 365) return "≈ " + (days / 365).ToString("0.#") + " años de uso";
            if (days >= 1) return "≈ " + Math.Round(days) + " días de uso";
            return "menos de un día";
        }

        // Mosaicos con las cifras que importan (solo las que el disco informa): título, valor, detalle, nivel, % de barra (-1 sin barra)
        List<object[]> Metrics()
        {
            var m = new List<object[]>();
            if (d.Temp > 0) m.Add(new object[] { "TEMPERATURA", d.Temp + " °C", d.HotLimit ? "alta: revisa la ventilación" : "normal", d.HotLimit ? 1 : 0, -1 });
            if (d.Wear >= 0 && d.Media != "HDD") { long life = Math.Max(0, 100 - d.Wear); m.Add(new object[] { "VIDA ÚTIL RESTANTE", life + " %", "usado " + d.Wear + " %", d.Wear >= 90 ? 2 : d.Wear >= 70 ? 1 : 0, (int)life }); }
            if (d.Poh >= 0) m.Add(new object[] { "TIEMPO ENCENDIDO", d.Poh.ToString("N0") + " h", Hours(d.Poh), 0, -1 });
            long dmg = d.Damaged;
            if (dmg >= 0) m.Add(new object[] { "SECTORES DAÑADOS", dmg.ToString("N0"), dmg == 0 ? "ninguno" : (d.Level == 2 ? "demasiados" : "hay que vigilarlo"), dmg == 0 ? 0 : (d.Realloc >= 50 || d.Pending >= 10 || d.Uncorr >= 10 ? 2 : 1), -1 });
            if (d.Cycles >= 0 && m.Count < 4) m.Add(new object[] { "VECES ENCENDIDO", d.Cycles.ToString("N0"), "arranques del disco", 0, -1 });
            return m;
        }

        List<string[]> Details()
        {
            var l = new List<string[]>();
            Action<string, string> a = delegate (string k, string v) { if (!string.IsNullOrWhiteSpace(v)) l.Add(new[] { k, v }); };
            a("N° de serie", d.Serial); a("Firmware", d.Firmware); a("Interfaz", d.Iface);
            a("Estado según Windows", d.WinHealth == "0" ? "Saludable" : d.WinHealth == "1" ? "Advertencia" : d.WinHealth == "2" ? "No saludable" : "");
            a("Predicción de fallo", d.NoData ? "" : d.PredFail ? "Sí" : "No");
            if (d.Realloc >= 0) a("Sectores reasignados", d.Realloc.ToString());
            if (d.Pending >= 0) a("Sectores pendientes", d.Pending.ToString());
            if (d.Uncorr >= 0) a("Sectores incorregibles", d.Uncorr.ToString());
            if (d.Parks >= 0) a("Ciclos de estacionamiento", d.Parks.ToString("N0"));
            if (d.Cycles >= 0) a("Veces encendido", d.Cycles.ToString("N0"));
            return l;
        }

        int Build(Graphics g, bool paint)
        {
            int W = Width, pad = Sc(18), x = pad, inner = W - 2 * pad, y = pad, lvl = d.Level;
            if (paint) Box(g, new RectangleF(0, 0, W - 1, Height - 1), Sc(8), Color.White, Border);
            if (paint) using (var b = new SolidBrush(Fg[lvl])) g.FillRectangle(b, 1, Sc(16), Sc(4), Sc(52));

            // ---- cabecera: sello de estado, modelo, tipo / capacidad, etiqueta
            int badge = Sc(52);
            if (paint)
            {
                using (var b = new SolidBrush(Fg[lvl])) g.FillEllipse(b, x, y, badge, badge);
                T(g, Mark[lvl], fMark, Color.White, x, y, badge, badge, center);
            }
            string pill = Word[lvl]; int pw = MW(g, pill, fPill) + Sc(20), ph = Sc(24);
            int tx = x + badge + Sc(14), tw = inner - badge - Sc(14) - pw - Sc(12);
            if (paint)
            {
                T(g, d.Model, fTitle, Brand.Dark, tx, y + Sc(2), tw, Sc(26), line);
                T(g, Join(d.Media, d.Bus, DiskHealth.Gb(d.Size), "Disco " + d.Index), fSub, Soft, tx, y + Sc(29), tw, Sc(20), line);
                Box(g, new RectangleF(W - pad - pw, y + Sc(4), pw, ph), ph / 2f, Bg[lvl], Color.Empty);
                T(g, pill, fPill, Fg[lvl], W - pad - pw, y + Sc(4), pw, ph, center);
            }
            y += badge + Sc(14);

            // ---- veredicto + qué hacer
            int vp = Sc(12), vw = inner - 2 * vp;
            int h1 = MH(g, d.Verdict, fBold, vw), h2 = MH(g, d.Advice, fBody, vw), vh = vp + h1 + Sc(2) + h2 + vp;
            if (paint)
            {
                Box(g, new RectangleF(x, y, inner, vh), Sc(6), Bg[lvl], Color.Empty);
                T(g, d.Verdict, fBold, Fg[lvl], x + vp, y + vp, vw, h1 + Sc(2), wrap);
                T(g, d.Advice, fBody, Brand.Dark, x + vp, y + vp + h1 + Sc(2), vw, h2 + Sc(2), wrap);
            }
            y += vh + Sc(14);

            // ---- mosaicos
            var met = Metrics();
            if (met.Count > 0)
            {
                int G = Sc(10), cols = inner >= Sc(620) ? Math.Min(4, met.Count) : Math.Min(2, met.Count), tw2 = (inner - G * (cols - 1)) / cols, th = Sc(76);
                for (int i = 0; i < met.Count; i++)
                {
                    int cx = x + (i % cols) * (tw2 + G), cy = y + (i / cols) * (th + G); var mm = met[i]; int ml = (int)mm[3], bar = (int)mm[4];
                    if (!paint) continue;
                    Box(g, new RectangleF(cx, cy, tw2, th), Sc(6), Color.FromArgb(248, 250, 248), Sep);
                    using (var b = new SolidBrush(Fg[ml])) g.FillRectangle(b, cx + 1, cy + Sc(12), Sc(3), th - Sc(24));
                    T(g, (string)mm[0], fCap, Soft, cx + Sc(14), cy + Sc(10), tw2 - Sc(20), Sc(16), line);
                    T(g, (string)mm[1], fBig, ml == 0 ? Brand.Dark : Fg[ml], cx + Sc(13), cy + Sc(26), tw2 - Sc(20), Sc(28), line);
                    if (bar >= 0)
                    {
                        int bw = tw2 - Sc(28), by = cy + th - Sc(16);
                        Box(g, new RectangleF(cx + Sc(14), by, bw, Sc(6)), Sc(3), Track, Color.Empty);
                        if (bar > 0) Box(g, new RectangleF(cx + Sc(14), by, Math.Max(Sc(6), bw * bar / 100f), Sc(6)), Sc(3), Fg[ml], Color.Empty);
                        T(g, (string)mm[2], fSmall, Fg[ml], cx + Sc(14), cy + Sc(36), tw2 - Sc(20), Sc(18), right);
                    }
                    else T(g, (string)mm[2], fSmall, ml == 0 ? Soft : Fg[ml], cx + Sc(14), cy + Sc(52), tw2 - Sc(20), Sc(18), line);
                }
                y += ((met.Count + cols - 1) / cols) * (th + G) + Sc(4);
            }

            // ---- unidades (espacio)
            if (d.Vols.Count > 0)
            {
                if (paint) T(g, "ESPACIO EN LAS UNIDADES", fCap, Soft, x, y, inner, Sc(16), line);
                y += Sc(20);
                foreach (var v in d.Vols)
                {
                    int rh = Sc(28), lw = Sc(46), txw = Sc(200), bx = x + lw + Sc(150), bw = inner - lw - Sc(150) - txw - Sc(12);
                    double used = v.Size > 0 ? 1 - (double)v.Free / v.Size : 0; bool full = used >= 0.9;
                    if (paint)
                    {
                        T(g, v.Letter, fBold, Brand.Dark, x, y + Sc(4), lw, Sc(22), line);
                        T(g, v.Label.Length > 0 ? v.Label : "Disco local", fSub, Soft, x + lw, y + Sc(5), Sc(144), Sc(20), line);
                        if (bw > Sc(40))
                        {
                            Box(g, new RectangleF(bx, y + Sc(9), bw, Sc(10)), Sc(5), Track, Color.Empty);
                            if (used > 0) Box(g, new RectangleF(bx, y + Sc(9), (float)Math.Max(Sc(10), bw * used), Sc(10)), Sc(5), full ? Fg[1] : Brand.Primary, Color.Empty);
                        }
                        T(g, DiskHealth.Gb(v.Free) + " libres de " + DiskHealth.Gb(v.Size), fSub, full ? Fg[1] : Brand.Dark, x + inner - txw, y + Sc(5), txw, Sc(20), right);
                    }
                    y += rh;
                }
                y += Sc(6);
            }

            // ---- detalles técnicos (plegables)
            if (paint) using (var pen = new Pen(Sep)) g.DrawLine(pen, x, y, x + inner, y);
            y += Sc(8);
            string link = (open ? "▾  Ocultar detalles técnicos" : "▸  Detalles técnicos");
            int lw2 = MW(g, link, fSub) + Sc(8); linkR = new Rectangle(x, y, lw2, Sc(22));
            if (paint) T(g, link, fSub, Brand.Green, x, y + Sc(2), lw2, Sc(20), line);
            y += Sc(24);
            if (open)
            {
                var det = Details(); int cols = inner >= Sc(560) ? 2 : 1, cw = inner / cols, rh = Sc(22);
                for (int i = 0; i < det.Count; i++)
                {
                    int cx = x + (i % cols) * cw, cy = y + (i / cols) * rh;
                    if (!paint) continue;
                    T(g, det[i][0], fSub, Soft, cx, cy, Sc(180), rh, line);
                    T(g, det[i][1], fSub, Brand.Dark, cx + Sc(180), cy, cw - Sc(190), rh, line);
                }
                y += ((det.Count + cols - 1) / cols) * rh + Sc(4);
            }
            return y + pad - Sc(8);
        }
    }

    class DiskHealthForm : ToolBase
    {
        FlowLayoutPanel list; Label st, summary; List<DiskData> disks = new List<DiskData>(); Button bRef;

        public DiskHealthForm() : base("Salud de disco", "Estado de cada disco en lenguaje claro: si está bien, si hay que vigilarlo o si hay que cambiarlo", 900, 680)
        {
            summary = new Label { Dock = DockStyle.Top, Height = Sc(40), Padding = new Padding(Sc(16), Sc(10), Sc(16), 0), Font = Brand.Sub(10.5f), ForeColor = Brand.Dark, Text = "Leyendo los discos…" };
            list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(14), Sc(2), Sc(14), Sc(6)), BackColor = Brand.Bg };
            list.Resize += delegate { FitAll(); };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            var bCopy = Btn("Copiar informe", false, 130); bRef = Btn("Actualizar", true, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bRef, bCopy, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRef, bCopy }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(list, bar, summary); place();
            bRef.Click += delegate { Cargar(); };
            bCopy.Click += delegate { try { Clipboard.SetText(ReportRender.Plain("Salud de disco", DiskHealth.ToItems(disks))); st.Text = "Informe copiado al portapapeles"; } catch { } };
            Shown += delegate { Cargar(); };
        }

        int CardW() { return Math.Max(Sc(420), list.ClientSize.Width - Sc(28) - (list.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth)); }
        void FitAll() { int w = CardW(); list.SuspendLayout(); foreach (Control c in list.Controls) { var dc = c as DiskCard; if (dc != null) dc.Fit(w); } list.ResumeLayout(); }

        void Cargar()
        {
            st.Text = "Leyendo…"; bRef.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                List<DiskData> l; try { l = DiskHealth.Read(); } catch { l = new List<DiskData>(); }
                UI(delegate { disks = l; Pintar(); bRef.Enabled = true; st.Text = "Actualizado " + DateTime.Now.ToString("HH:mm"); });
            });
            th.IsBackground = true; th.Start();
        }

        void Pintar()
        {
            list.SuspendLayout();
            var old = list.Controls.Cast<Control>().ToList(); list.Controls.Clear(); foreach (var c in old) c.Dispose();
            int w = CardW();
            foreach (var d in disks) { var c = new DiskCard(d, Sc); list.Controls.Add(c); c.Fit(w); }
            list.ResumeLayout();
            list.AutoScrollPosition = new Point(0, 0);                 // empezar siempre por el primer disco
            if (disks.Count == 0) { summary.Text = "No se pudo leer ningún disco."; summary.ForeColor = Brand.Muted; return; }
            int bad = disks.Count(x => x.Level == 2), warn = disks.Count(x => x.Level == 1), ok = disks.Count(x => x.Level == 0), nd = disks.Count(x => x.Level == 3);
            var parts = new List<string>();
            if (ok > 0) parts.Add(ok + (ok == 1 ? " bien" : " bien"));
            if (warn > 0) parts.Add(warn + " necesita" + (warn == 1 ? "" : "n") + " atención");
            if (bad > 0) parts.Add(bad + " en mal estado");
            if (nd > 0) parts.Add(nd + " sin datos");
            summary.Text = (disks.Count == 1 ? "1 disco: " : disks.Count + " discos: ") + string.Join(" · ", parts.ToArray());
            summary.ForeColor = bad > 0 ? Color.FromArgb(190, 35, 30) : warn > 0 ? Color.FromArgb(190, 110, 0) : Brand.Green;
        }
    }
}
