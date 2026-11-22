using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ CATEGORÍAS DE PROGRAMAS
    // Se deducen del nombre y del editor. El ORDEN importa: gana la primera que coincide (p. ej. «Java 8 Update» es un runtime
    // aunque «Java Development Kit» sea de desarrollo; «Epson Scan» es de impresoras antes que de drivers).
    static class ProgCats
    {
        public class Cat { public string Name, Glyph; public Regex Rx; public Cat(string n, string g, string rx) { Name = n; Glyph = g; Rx = rx == null ? null : new Regex(rx, RegexOptions.IgnoreCase | RegexOptions.Compiled); } }

        public static readonly Cat[] All =
        {
            new Cat("Herramientas GigaTech", "", @"gigatech"),
            new Cat("Runtimes y librerías", "", @"visual c\+\+|redistributable|\.net (runtime|desktop runtime|framework)|desktop runtime|windows desktop runtime|\bjava \d+ update|directx|webview2|vc_?redist|\bxna\b|openal|asp\.net core|localservicecomponents|access database engine"),
            new Cat("Impresoras y escáneres", "", @"epson|\bscan\b|escáner|scanner|twain|printer|impresora|konica|minolta|\bhp\b|hewlett|canon|brother|ricoh|kyocera|xerox|lexmark|pantum"),
            new Cat("Drivers y hardware", "", @"driver|controlador|nvidia|realtek|intel\(r\)|\bintel\b|\bamd\b|radeon|chipset|bluetooth|barrot|synaptics|\belan\b|logitech|razer|corsair|steelseries|wacom|rapid storage|management engine|thunderbolt"),
            new Cat("Navegadores e internet", "", @"chrome|firefox|brave|opera|\bedge\b|vivaldi|tor browser|chromium|waterfox|librewolf|maxthon|internet download|download manager|torrent|jdownloader|google drive|onedrive|dropbox|\bmega(sync)?\b"),
            new Cat("Comunicación", "", @"telegram|whatsapp|discord|\bzoom\b|teams|skype|slack|signal|viber|messenger|thunderbird"),
            new Cat("Acceso remoto", "", @"anydesk|teamviewer|rustdesk|ultraviewer|\bvnc\b|parsec|remote desktop|splashtop|supremo|radmin|dameware|aeroadmin|ammyy"),
            new Cat("Oficina y PDF", "", @"office|\bword\b|excel|powerpoint|libreoffice|openoffice|\bwps\b|onlyoffice|acrobat|pdf|sumatra|foxit|nitro|notepad\+\+|zettlr|pandoc|miktex|\blatex\b|\btex\b|ghostscript|google keep|evernote|obsidian|onenote|calibre|curriculum|\bcv\b"),
            new Cat("Multimedia", "", @"\bvlc\b|potplayer|\baimp\b|k-lite|codec|\bmpc\b|media player|spotify|audacity|obs studio|handbrake|winamp|foobar|equalizer|kmplayer|\bgom\b|capcut|filmora|bandicam|camtasia|shotcut|davinci|itunes|grabador|peace"),
            new Cat("Diseño y fotografía", "", @"corel|photoshop|illustrator|premiere|after effects|lightroom|indesign|\bgimp\b|inkscape|krita|blender|autocad|autodesk|sketchup|canva|silhouette|imageglass|irfanview|xnview|faststone|paint\.net|artcraft|openelement|figma|affinity"),
            new Cat("Desarrollo", "", @"visual studio|vs ?code|python|node\.?js|\bgit\b|\bjdk\b|development kit|temurin|\.net sdk|\bsdk\b|android studio|sqlite|db browser|docker|ollama|virtualbox|vmware|cmake|postman|jetbrains|intellij|pycharm|eclipse|arduino|xampp|mysql|postgres|deployment kit"),
            new Cat("Juegos y emuladores", "", @"steam|epic games|ldplayer|bluestacks|\bnox\b|memu|riot|valorant|league of legends|\bea app\b|\borigin\b|ubisoft|\bgog\b|minecraft|roblox|battle\.net|xbox|emulat|retroarch|pcsx|dolphin|\bgames?\b"),
            new Cat("Utilidades y sistema", "", @"winrar|7-?zip|\bzip\b|ccleaner|cpu-?z|crystaldisk|hwinfo|hwmonitor|rufus|everything|powertoys|revo|iobit|glary|teracopy|treesize|windirstat|aomei|easeus|macrium|minitool|recuva|speccy|unlocker|autohotkey|uninstall tool"),
            new Cat("Seguridad", "", @"antivirus|\beset\b|kaspersky|avast|\bavg\b|norton|mcafee|malwarebytes|bitdefender|defender|\bvpn\b|security|seguridad|firewall|panda|sophos|trend micro|webroot|adwcleaner"),
            new Cat("Otros", "", null),
        };
        // Orden en pantalla (distinto del de detección): primero lo que más se suele quitar; drivers, runtimes y lo nuestro al final
        public static readonly int[] Display = { 4, 5, 7, 8, 9, 10, 11, 6, 12, 13, 2, 3, 1, 0, 14 };
        public static int Rank(int cat) { int i = Array.IndexOf(Display, cat); return i < 0 ? 99 : i; }

        public static int Of(ProgInfo p)
        {
            string s = p.Name + " | " + p.Publisher;
            for (int i = 0; i < All.Length - 1; i++) if (All[i].Rx.IsMatch(s)) return i;
            return All.Length - 1;
        }
    }

    // ============================================================ BARRA LATERAL DE CATEGORÍAS
    // Filas dibujadas a mano: títulos de bloque y entradas con icono, nombre y contador. La elegida va en blanco con una franja verde.
    class CatNav : Control
    {
        public class Row { public string Text, Glyph, Key; public int Count; public bool Header; }
        readonly Func<int, int> Sc; List<Row> rows = new List<Row>(); int sel = -1, hover = -1;
        Font fItem, fBold, fHead, fGlyph, fCount;
        public event EventHandler SelectedChanged;
        public CatNav(Func<int, int> sc)
        {
            Sc = sc; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            fItem = Brand.Body(9.5f); fBold = new Font("Segoe UI Semibold", 9.5f); fHead = Brand.Sub(9f); fGlyph = new Font("Segoe MDL2 Assets", 11.5f); fCount = new Font("Segoe UI Semibold", 8f);
        }
        int RowH(Row r) { return r.Header ? Sc(32) : Sc(34); }
        public void SetRows(List<Row> list)
        {
            string key = SelectedKey; rows = list; sel = rows.FindIndex(r => !r.Header && r.Key == key);
            if (sel < 0) sel = rows.FindIndex(r => !r.Header);
            Height = rows.Sum(r => RowH(r)) + Sc(8); Invalidate();
        }
        public string SelectedKey { get { return sel >= 0 && sel < rows.Count ? rows[sel].Key : null; } }
        int At(int y) { int t = Sc(4); for (int i = 0; i < rows.Count; i++) { int h = RowH(rows[i]); if (y >= t && y < t + h) return i; t += h; } return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = At(e.Y); if (h >= 0 && rows[h].Header) h = -1; if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); int i = At(e.Y); if (i < 0 || rows[i].Header || i == sel) return;
            sel = i; Invalidate(); if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Brand.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var mid = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            var cen = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Center };
            int y = Sc(4), W = Width;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; int h = RowH(r);
                if (r.Header)
                {
                    using (var b = new SolidBrush(Brand.Green)) g.DrawString(r.Text.ToUpperInvariant(), fHead, b, new RectangleF(Sc(10), y + Sc(6), W - Sc(20), h - Sc(6)), mid);
                }
                else
                {
                    bool on = i == sel, hv = i == hover;
                    var box = new RectangleF(Sc(4), y + Sc(2), W - Sc(8), h - Sc(4));
                    if (on || hv)
                        using (var p = Round(box, Sc(6)))
                        {
                            using (var b = new SolidBrush(on ? Color.White : Color.FromArgb(226, 233, 228))) g.FillPath(b, p);
                            if (on) using (var pen = new Pen(Color.FromArgb(201, 209, 203))) g.DrawPath(pen, p);
                        }
                    if (on) using (var b = new SolidBrush(Brand.Primary)) g.FillRectangle(b, box.X + 1, box.Y + Sc(7), Sc(3), box.Height - Sc(14));
                    Color fg = r.Count == 0 && !on ? Color.FromArgb(150, 156, 152) : Brand.Dark;
                    using (var b = new SolidBrush(on ? Brand.Primary : Color.FromArgb(90, 120, 98))) g.DrawString(r.Glyph ?? "", fGlyph, b, new RectangleF(box.X + Sc(10), box.Y, Sc(22), box.Height), cen);
                    string cnt = r.Count.ToString(); float cw = g.MeasureString(cnt, fCount).Width + Sc(12);
                    var cr = new RectangleF(box.Right - Sc(8) - cw, box.Y + (box.Height - Sc(20)) / 2f, cw, Sc(20));
                    using (var p = Round(cr, Sc(10))) using (var b = new SolidBrush(on ? SelCard.KindBg[1] : Color.FromArgb(222, 228, 224))) g.FillPath(b, p);
                    using (var b = new SolidBrush(on ? SelCard.KindFg[1] : Color.FromArgb(90, 98, 92))) g.DrawString(cnt, fCount, b, cr, cen);
                    using (var b = new SolidBrush(fg)) g.DrawString(r.Text, on ? fBold : fItem, b, new RectangleF(box.X + Sc(38), box.Y, cr.X - box.X - Sc(44), box.Height), mid);
                }
                y += h;
            }
        }
        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
    }

    // ============================================================ DESINSTALAR PROGRAMAS (lista por categorías + asistente)
    class UninstallForm : ToolBase
    {
        CatNav nav; CardList list; SummaryStrip strip; TextBox filter; ComboBox cSort; Label st; PBar wiz; CheckBox cRestore;
        Button bU, bQ, bF, bE, bX, bR, bNone;
        List<ProgInfo> all = new List<ProgInfo>(); bool busy;
        HashSet<string> traced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);       // claves de «Uninstall» que tienen rastro de instalación
        readonly Dictionary<string, SelCard> cards = new Dictionary<string, SelCard>(StringComparer.OrdinalIgnoreCase);   // una tarjeta por programa, se reutiliza al filtrar
        readonly HashSet<string> marked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);                          // programas marcados (se conservan al cambiar de vista)
        readonly Dictionary<string, int> cat = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> broken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<Control> headers = new List<Control>();
        System.Windows.Forms.Timer searchDelay; ContextMenuStrip menu; int loadGen;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        public UninstallForm() : base("Desinstalar programas", "Desinstala y limpia los restos que deja cada programa: carpetas, accesos directos, registro, servicios y tareas", 1360, 820)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "leyendo los programas instalados", "", Brand.Green);
            // barra lateral
            nav = new CatNav(Sc) { Dock = DockStyle.Top };
            var side = new Panel { Dock = DockStyle.Left, Width = Sc(300), AutoScroll = true, Padding = new Padding(Sc(10), Sc(2), Sc(2), Sc(8)) };
            side.Controls.Add(nav);
            // herramientas sobre las tarjetas: buscar, ordenar, instalar con rastreo
            var tools = new Panel { Dock = DockStyle.Top, Height = Sc(46) };
            filter = new TextBox { Location = new Point(Sc(12), Sc(10)), Width = Sc(320), Font = Brand.Body(10f) };
            var lSort = new Label { Text = "Ordenar", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(348), Sc(14)) };
            cSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(404), Sc(10)), Width = Sc(170) };
            cSort.Items.AddRange(new object[] { "Por nombre", "Más grandes primero", "Más recientes primero", "Por editor" }); cSort.SelectedIndex = 0;
            var bTrack = Btn("Instalar con rastreo…", false, 170);
            // punto de restauración antes de desinstalar: desmarcado por defecto (tarda y casi no se usa); se recuerda lo elegido
            cRestore = new CheckBox { Text = "Crear punto de restauración antes", AutoSize = true, ForeColor = Brand.Dark, Checked = Pref("PuntoRestauracionAlDesinstalar") };
            cRestore.CheckedChanged += delegate { SetPref("PuntoRestauracionAlDesinstalar", cRestore.Checked); };
            tools.Controls.AddRange(new Control[] { filter, lSort, cSort, cRestore, bTrack });
            tools.Resize += delegate { bTrack.Location = new Point(tools.ClientSize.Width - Sc(12) - bTrack.Width, Sc(8)); cRestore.Location = new Point(bTrack.Left - Sc(16) - cRestore.Width, Sc(14)); };
            list = new CardList(Sc) { MinCardWidth = 330, MaxColumns = 3 };
            // botones
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(50) };
            bU = Btn("Desinstalar", true, 150); bQ = Btn("Silenciosa", false, 100); bF = Btn("Forzar borrado", false, 120); bE = Btn("Quitar de la lista", false, 130);
            bNone = Btn("Desmarcar", false, 100); bX = Btn("Exportar", false, 90); bR = Btn("Actualizar", false, 90);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8.5f), Location = new Point(Sc(12), Sc(17)) };
            bar.Controls.AddRange(new Control[] { bU, bQ, bF, bE, bNone, bX, bR, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bU, bQ, bF, bE, bNone, bX, bR }) { x -= b.Width; b.Location = new Point(x, Sc(10)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            wiz = new PBar(Sc) { Visible = false };
            Compose(list, tools, side, bar, wiz, strip); place();
            try { SendMessage(filter.Handle, 0x1501, (IntPtr)1, "🔍  Buscar programa o editor…"); } catch { }

            var tt = new ToolTip();
            tt.SetToolTip(bU, "Ejecuta el desinstalador de los programas marcados y luego busca los restos que dejen para que elijas qué borrar");
            tt.SetToolTip(bQ, "Igual, pero sin ventanas del desinstalador (si el programa lo permite)");
            tt.SetToolTip(bF, "NO ejecuta el desinstalador: busca y borra lo que pertenece al programa. Para programas rotos o ya borrados a mano");
            tt.SetToolTip(bE, "Solo quita la entrada de la lista de Windows (no borra archivos). Para entradas rotas");
            tt.SetToolTip(bTrack, "Instala un programa anotando todo lo que crea, para poder quitarlo después sin dejar restos");

            // menú del clic derecho en una tarjeta
            menu = new ContextMenuStrip();
            var mOne = menu.Items.Add("Desinstalar solo este"); var mFolder = menu.Items.Add("Abrir la carpeta del programa"); var mWeb = menu.Items.Add("Buscar en internet");
            menu.Opening += delegate (object s, System.ComponentModel.CancelEventArgs e)
            {
                var p = MenuProg(); if (p == null) { e.Cancel = true; return; }
                mFolder.Enabled = Folder(p) != null;
            };
            mOne.Click += delegate { var p = MenuProg(); if (p == null) return; marked.Clear(); marked.Add(p.RegPath); SyncChecks(); Uninstall(false); };
            mFolder.Click += delegate { var p = MenuProg(); string f = p == null ? null : Folder(p); if (f != null) try { Process.Start("explorer.exe", "\"" + f + "\""); } catch { } };
            mWeb.Click += delegate { var p = MenuProg(); if (p != null) try { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(p.Name + " " + p.Publisher)); } catch { } };

            searchDelay = new System.Windows.Forms.Timer { Interval = 220 }; searchDelay.Tick += delegate { searchDelay.Stop(); Fill(); };
            filter.TextChanged += delegate { searchDelay.Stop(); searchDelay.Start(); };
            cSort.SelectedIndexChanged += delegate { Fill(); };
            nav.SelectedChanged += delegate { Fill(); };
            bTrack.Click += delegate { using (var f = new TrackerForm()) f.ShowDialog(this); Load(); };
            bR.Click += delegate { Load(); };
            bU.Click += delegate { Uninstall(false); };
            bQ.Click += delegate { Uninstall(true); };
            bF.Click += delegate { Force(); };
            bE.Click += delegate { RemoveEntry(); };
            bNone.Click += delegate { marked.Clear(); SyncChecks(); };
            bX.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "Programas_" + Environment.MachineName + ".csv" })
                    if (d.ShowDialog() == DialogResult.OK)
                        File.WriteAllLines(d.FileName, new[] { "Programa;Categoría;Versión;Editor;Instalado;Tamaño KB" }.Concat(all.Where(p => !p.IsSystem).Select(p => p.Name + ";" + ProgCats.All[CatOf(p)].Name + ";" + p.Version + ";" + p.Publisher + ";" + p.Date + ";" + p.SizeKb)).ToArray(), Encoding.UTF8);
            };
            Shown += delegate { Load(); };
            FormClosed += delegate { foreach (var c in cards.Values) { if (c.Pic != null) c.Pic.Dispose(); c.Dispose(); } };
        }

        // preferencias de la Caja (HKCU\Software\GigaTech\CajaGigaTech)
        const string PrefKey = @"Software\GigaTech\CajaGigaTech";
        static bool Pref(string name) { try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PrefKey)) return k != null && Convert.ToInt32(k.GetValue(name, 0)) == 1; } catch { return false; } }
        static void SetPref(string name, bool v) { try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(PrefKey)) k.SetValue(name, v ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord); } catch { } }

        ProgInfo MenuProg() { var c = menu.SourceControl as SelCard; return c == null ? null : c.Data as ProgInfo; }
        static string Folder(ProgInfo p) { string l = (p.Location ?? "").Trim().Trim('"'); return l.Length > 3 && Directory.Exists(l) ? l : null; }
        int CatOf(ProgInfo p) { int c; return cat.TryGetValue(p.RegPath, out c) ? c : ProgCats.All.Length - 1; }

        void SetBusy(bool b) { busy = b; foreach (var x in new[] { bU, bQ, bF, bE, bR }) x.Enabled = !b; if (!b) UpdateSelection(); }

        // ¿Sigue vivo algún proceso del desinstalador lanzado después de «since»? (copias en %TEMP%, msiexec, o algo de la carpeta del programa)
        // Devuelve el nombre del proceso, o null si no queda ninguno.
        public static string UninstallHelperRunning(DateTime since, string loc)
        {
            try
            {
                int me = Process.GetCurrentProcess().Id; loc = (loc ?? "").TrimEnd('\\');
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CreationDate, CommandLine FROM Win32_Process").Get())
                {
                    if (Convert.ToInt32(m["ProcessId"]) == me) continue;
                    // el servicio de Windows Installer («msiexec /V») se queda abierto ~10 min tras cualquier MSI: no es el instalador
                    if (Regex.IsMatch(Convert.ToString(m["CommandLine"]), @"msiexec(\.exe)?""?\s+/V\b", RegexOptions.IgnoreCase)) continue;
                    DateTime created; try { created = ManagementDateTimeConverter.ToDateTime(Convert.ToString(m["CreationDate"])); } catch { continue; }
                    if (created < since.AddSeconds(-2)) continue;
                    string exe = Convert.ToString(m["ExecutablePath"]), name = Convert.ToString(m["Name"]);
                    bool temp = Regex.IsMatch(exe, @"\\(AppData\\Local\\Temp|Windows\\Temp)\\", RegexOptions.IgnoreCase);
                    bool inLoc = loc.Length > 3 && exe.StartsWith(loc + "\\", StringComparison.OrdinalIgnoreCase);
                    bool known = Regex.IsMatch(name, @"^(_iu|au_|un_a|unins|uninst)", RegexOptions.IgnoreCase) || name.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) && created > since;
                    if (temp || inLoc || known) return name;
                }
            }
            catch { }
            return null;
        }

        // ---------------------------------------------------- iconos de los programas
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, int n);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        // Icono del programa: el que registró (DisplayIcon «ruta,índice»); si no, el de su desinstalador
        static Image IconOf(ProgInfo p)
        {
            foreach (string src in new[] { p.Icon, ProgCore.ExePath(p.Uninstall) })
            {
                if (string.IsNullOrWhiteSpace(src)) continue;
                var m = Regex.Match(src.Trim(), @"^""?(.+?)""?(?:\s*,\s*(-?\d+))?$"); if (!m.Success) continue;
                string file = Environment.ExpandEnvironmentVariables(m.Groups[1].Value.Trim().Trim('"')); int idx = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                if (!File.Exists(file) || Regex.IsMatch(Path.GetFileName(file), @"^(msiexec|rundll32|cmd)\.exe$", RegexOptions.IgnoreCase)) continue;
                try
                {
                    if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) using (var ic = new Icon(file, 32, 32)) return ic.ToBitmap();
                    var large = new IntPtr[1];
                    if (ExtractIconEx(file, idx, large, null, 1) > 0 && large[0] != IntPtr.Zero)
                        try { using (var ic = Icon.FromHandle(large[0])) return new Bitmap(ic.ToBitmap()); } finally { DestroyIcon(large[0]); }
                }
                catch { }
            }
            return null;
        }

        // ¿Entrada rota? Su desinstalador o su carpeta ya no existen (programa borrado a mano)
        static bool IsBroken(ProgInfo p)
        {
            if (p.IsSystem) return false;
            string exe = ProgCore.ExePath(p.Uninstall);
            bool exeGone = exe.Length > 3 && exe.IndexOf('\\') >= 0 && !Regex.IsMatch(Path.GetFileName(exe), @"^(msiexec|rundll32|cmd)\.exe$", RegexOptions.IgnoreCase) && !File.Exists(Environment.ExpandEnvironmentVariables(exe));
            string loc = (p.Location ?? "").Trim().Trim('"');
            bool locGone = loc.Length > 3 && !Directory.Exists(loc);
            return exeGone || (locGone && exe.Length == 0);
        }

        // ---------------------------------------------------- cargar
        void Load()
        {
            st.Text = "Leyendo los programas instalados…"; int gen = ++loadGen;
            var th = Brand.Work(this, delegate ()
            {
                var l = ProgCore.List(true); var tk = InstallTracker.TracedKeys();
                var cats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); var br = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in l) { cats[p.RegPath] = ProgCats.Of(p); if (IsBroken(p)) br.Add(p.RegPath); }
                UI(delegate
                {
                    if (gen != loadGen) return;
                    all = l; traced = tk; cat.Clear(); foreach (var kv in cats) cat[kv.Key] = kv.Value; broken.Clear(); broken.UnionWith(br);
                    // tarjetas: se crean las nuevas, se quitan las de programas que ya no están
                    var keys = new HashSet<string>(all.Select(p => p.RegPath), StringComparer.OrdinalIgnoreCase);
                    foreach (var k in cards.Keys.Where(k => !keys.Contains(k)).ToList()) { var c = cards[k]; list.Controls.Remove(c); if (c.Pic != null) c.Pic.Dispose(); c.Dispose(); cards.Remove(k); }
                    marked.RemoveWhere(k => !keys.Contains(k));
                    foreach (var p in all)
                    {
                        SelCard c;
                        if (!cards.TryGetValue(p.RegPath, out c))
                        {
                            c = new SelCard(Sc) { Glyph = ProgCats.All[CatOf(p)].Glyph, ContextMenuStrip = menu };
                            c.CheckedChanged += delegate (object s, EventArgs e) { var sc = (SelCard)s; var pp = (ProgInfo)sc.Data; if (sc.Checked) marked.Add(pp.RegPath); else marked.Remove(pp.RegPath); UpdateSelection(); };
                            cards[p.RegPath] = c;
                        }
                        c.Data = p; Describe(c, p);
                    }
                    BuildNav(); Fill(); LoadIcons(gen);
                });
            });
            th.IsBackground = true; th.Start();
        }

        // Texto de la tarjeta: nombre; editor · versión · fecha; tamaño a la derecha y una etiqueta (Roto / Rastro / Nuevo)
        void Describe(SelCard c, ProgInfo p)
        {
            c.Title = p.Name;
            var parts = new List<string>(); if (p.Publisher.Length > 0) parts.Add(p.Publisher); if (p.Version.Length > 0) parts.Add("v" + p.Version.TrimStart('v', 'V')); if (p.Date.Length > 0) parts.Add(p.Date);
            c.Sub = parts.Count > 0 ? string.Join("  ·  ", parts.ToArray()) : ProgCats.All[CatOf(p)].Name;
            c.SetRight(p.SizeKb > 0 ? Sys.Fmt(p.SizeKb * 1024) : "", p.SizeKb > 1024 * 1024 ? 2 : 0);
            if (broken.Contains(p.RegPath)) c.SetBadge("Roto", 3);
            else if (traced.Contains(p.RegPath)) c.SetBadge("Rastro", 1);
            else if (p.Installed.HasValue && p.Installed.Value >= DateTime.Today.AddDays(-30)) c.SetBadge("Nuevo", 2);
            else if (p.IsSystem) c.SetBadge("Sistema", 0);
            else c.SetBadge("", 0);
            c.Checked = marked.Contains(p.RegPath);
        }

        // Iconos en segundo plano: la lista aparece al instante y los iconos van llegando
        void LoadIcons(int gen)
        {
            var todo = all.Where(p => cards.ContainsKey(p.RegPath) && cards[p.RegPath].Pic == null).ToList();
            var th = new Thread(delegate ()
            {
                foreach (var p in todo)
                {
                    if (gen != loadGen || IsDisposed) return;
                    var img = IconOf(p); if (img == null) continue;
                    string key = p.RegPath;
                    UI(delegate { SelCard c; if (cards.TryGetValue(key, out c) && c.Pic == null) c.Pic = img; else img.Dispose(); });
                }
            }) { IsBackground = true };
            th.Start();
        }

        // ---------------------------------------------------- vistas y categorías
        static bool IsNew(ProgInfo p) { return p.Installed.HasValue && p.Installed.Value >= DateTime.Today.AddDays(-30); }
        const long BigKb = 500 * 1024;

        IEnumerable<ProgInfo> InView(string key)
        {
            var apps = all.Where(p => !p.IsSystem);
            switch (key)
            {
                case "v:all": return apps;
                case "v:new": return apps.Where(IsNew);
                case "v:big": return apps.Where(p => p.SizeKb >= BigKb);
                case "v:traced": return all.Where(p => traced.Contains(p.RegPath));
                case "v:broken": return all.Where(p => broken.Contains(p.RegPath));
                case "v:system": return all.Where(p => p.IsSystem);
            }
            if (key != null && key.StartsWith("c:")) { int ci = int.Parse(key.Substring(2)); return apps.Where(p => CatOf(p) == ci); }
            return apps;
        }

        void BuildNav()
        {
            var rows = new List<CatNav.Row> { new CatNav.Row { Header = true, Text = "Vistas" } };
            Action<string, string, string> view = delegate (string k, string g, string t) { rows.Add(new CatNav.Row { Key = k, Glyph = g, Text = t, Count = InView(k).Count() }); };
            view("v:all", "", "Todos los programas"); view("v:new", "", "Nuevos (30 días)"); view("v:big", "", "Grandes (+500 MB)");
            view("v:traced", "", "Con rastro"); view("v:broken", "", "Rotos o huérfanos"); view("v:system", "", "Sistema y actualizaciones");
            rows.Add(new CatNav.Row { Header = true, Text = "Categorías" });
            foreach (int i in ProgCats.Display)
            {
                int n = InView("c:" + i).Count(); if (n == 0) continue;
                rows.Add(new CatNav.Row { Key = "c:" + i, Glyph = ProgCats.All[i].Glyph, Text = ProgCats.All[i].Name, Count = n });
            }
            nav.SetRows(rows);
        }

        IEnumerable<ProgInfo> Sorted(IEnumerable<ProgInfo> q)
        {
            switch (cSort.SelectedIndex)
            {
                case 1: return q.OrderByDescending(p => p.SizeKb).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
                case 2: return q.OrderByDescending(p => p.Installed.HasValue ? p.Installed.Value : DateTime.MinValue).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
                case 3: return q.OrderBy(p => p.Publisher.Length == 0 ? "￿" : p.Publisher, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
                default: return q.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
            }
        }

        // Coloca las tarjetas de la vista elegida. Las tarjetas NO se recrean (cada una tiene sus fuentes): solo se reordenan.
        void Fill()
        {
            string key = nav.SelectedKey ?? "v:all", f = filter.Text.Trim();
            var q = InView(key).Where(p => f.Length == 0 || p.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || p.Publisher.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            list.SuspendLayout();
            list.Controls.Clear(); foreach (var h in headers) h.Dispose(); headers.Clear();
            bool group = !key.StartsWith("c:") && cSort.SelectedIndex != 3;      // en una categoría (u ordenando por editor) no se agrupa
            if (q.Count == 0) headers.Add(list.Note(f.Length > 0 ? "Ningún programa coincide con «" + f + "»." : "No hay programas en esta vista."));
            else if (group)
                foreach (var g in q.GroupBy(CatOf).OrderBy(g => ProgCats.Rank(g.Key)))
                {
                    var sz = g.Sum(p => p.SizeKb);
                    headers.Add(list.Header(ProgCats.All[g.Key].Name + "   ·   " + g.Count() + (g.Count() == 1 ? " programa" : " programas") + (sz > 0 ? "   ·   " + Sys.Fmt(sz * 1024) : "")));
                    foreach (var p in Sorted(g)) list.Controls.Add(cards[p.RegPath]);
                }
            else foreach (var p in Sorted(q)) list.Controls.Add(cards[p.RegPath]);
            list.Fit(); list.ResumeLayout(); list.AutoScrollPosition = new Point(0, 0);
            UpdateSelection();
        }

        void SyncChecks() { foreach (var kv in cards) kv.Value.Checked = marked.Contains(kv.Key); UpdateSelection(); }

        // Franja de arriba y botones según lo marcado
        void UpdateSelection()
        {
            var sel = all.Where(p => marked.Contains(p.RegPath)).ToList();
            if (sel.Count > 0)
            {
                long kb = sel.Sum(p => p.SizeKb);
                strip.Set(sel.Count.ToString(), sel.Count == 1 ? "programa marcado: " + sel[0].Name : "programas marcados para desinstalar",
                    (kb > 0 ? Sys.Fmt(kb * 1024) + " en total  ·  " : "") + "se desinstalan uno tras otro y al final eliges qué restos borrar", Brand.Green);
                bU.Text = "Desinstalar (" + sel.Count + ")";
            }
            else
            {
                var apps = all.Where(p => !p.IsSystem).ToList(); long kb = apps.Sum(p => p.SizeKb);
                int nNew = apps.Count(IsNew), nTr = all.Count(p => traced.Contains(p.RegPath)), nBr = broken.Count;
                strip.Set(apps.Count.ToString(), "programas instalados", Sys.Fmt(kb * 1024) + " en total  ·  " + nNew + " nuevos en 30 días  ·  " + nTr + " con rastro" + (nBr > 0 ? "  ·  " + nBr + " rotos" : ""), Brand.Green);
                bU.Text = "Desinstalar";
            }
            if (!busy)
            {
                int shown = list.Controls.OfType<SelCard>().Count();
                st.Text = sel.Count > 0 ? sel.Count + " marcados  ·  clic derecho en un programa para más opciones" : shown + " programas en esta vista  ·  haz clic en las tarjetas para marcar los que quieras quitar";
            }
            bNone.Enabled = sel.Count > 0;
        }

        List<ProgInfo> SelectedProgs()
        {
            var l = all.Where(p => marked.Contains(p.RegPath)).ToList();
            if (l.Count == 0) { st.Text = "Marca uno o más programas (clic en su tarjeta)."; GigaBox.Show(this, "Marca primero los programas que quieres quitar: haz clic en sus tarjetas.", "Desinstalar"); }
            return l;
        }

        static string Names(List<ProgInfo> l) { return string.Join("\n", l.Take(12).Select(p => "  • " + p.Name).ToArray()) + (l.Count > 12 ? "\n  … y " + (l.Count - 12) + " más" : ""); }

        void Uninstall(bool quiet)
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            if (sel.Count == 1)
            {
                var p = sel[0];
                if (string.IsNullOrEmpty(p.Uninstall)) { GigaBox.Show(this, "«" + p.Name + "» no tiene desinstalador.\n\nSi quieres limpiarlo igualmente, usa «Forzar borrado».", "Desinstalar"); return; }
                if (quiet && ProgCore.Command(p, true) == null) { GigaBox.Show(this, "Este programa no tiene desinstalación silenciosa conocida. Usa «Desinstalar».", "Silenciosa"); return; }
                if (GigaBox.Show(this, "¿Desinstalar «" + p.Name + "»?\n\nPrimero se ejecuta su desinstalador. Después se buscan los restos que deje (carpetas, accesos directos, registro) y tú eliges qué borrar.", "Desinstalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Wizard(sel, quiet, false); return;
            }
            // varios a la vez
            var ok = sel.Where(p => !string.IsNullOrEmpty(p.Uninstall)).ToList(); int sin = sel.Count - ok.Count;
            if (ok.Count == 0) { GigaBox.Show(this, "Ninguno de los programas elegidos tiene desinstalador. Usa «Forzar borrado».", "Desinstalar"); return; }
            string msg = "Se desinstalarán " + ok.Count + " programas, uno tras otro:\n\n" + Names(ok) + (sin > 0 ? "\n\nSe omiten " + sin + " sin desinstalador (para esos usa «Forzar borrado»)." : "") + "\n\n" +
                (quiet ? "Se usa la desinstalación silenciosa cuando el programa la tiene; los demás mostrarán su ventana." : "Cada desinstalador mostrará su ventana: ve contestándolas una a una.") +
                "\n\nAl terminar verás UNA sola lista con los restos de todos, con los seguros ya marcados. Los que se cancelen o fallen se saltan. ¿Continuar?";
            if (GigaBox.Show(this, msg, "Desinstalar varios programas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Wizard(ok, quiet, false);
        }

        void Force()
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            string que = sel.Count == 1 ? "«" + sel[0].Name + "»" : sel.Count + " programas:\n\n" + Names(sel) + "\n";
            if (GigaBox.Show(this, "Forzar el borrado de " + que + " NO ejecuta " + (sel.Count == 1 ? "su desinstalador" : "sus desinstaladores") + ": solo busca lo que pertenece " + (sel.Count == 1 ? "al programa" : "a esos programas") + " (carpetas, accesos directos, registro) y te lo muestra para borrarlo.\n\nÚsalo solo con programas rotos, que no se desinstalan o que ya se borraron a mano.\n\n¿Continuar?", "Forzar borrado", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Wizard(sel, false, true);
        }

        void RemoveEntry()
        {
            if (busy) return; var sel = SelectedProgs(); if (sel.Count == 0) return;
            string que = sel.Count == 1 ? "«" + sel[0].Name + "»" : sel.Count + " programas:\n\n" + Names(sel) + "\n";
            if (GigaBox.Show(this, "Se quitará " + que + " de esta lista (de Programas y características).\n\nNO se borra ningún archivo del programa. Úsalo solo con entradas rotas. Se guarda una copia de las claves para deshacerlo. ¿Continuar?", "Quitar de la lista", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string bk; LeftoverRemover.Run(sel.Select(p => new Leftover { Kind = LeftKind.RegKey, Path = p.RegPath }).ToList(), sel.Count == 1 ? sel[0].Name : sel.Count + " programas", delegate (string s) { }, out bk);
            st.Text = (sel.Count == 1 ? "Entrada quitada" : sel.Count + " entradas quitadas") + (bk != null ? " (copia en " + bk + ")" : ""); Load();
        }

        // Para cada programa: desinstalador (si no es «forzar») → buscar restos. Al final, UNA sola lista de restos para revisar y borrar.
        // En una sola desinstalación, si el programa sigue en la lista al terminar (¿se canceló?) se pregunta; en masa simplemente se salta
        // ese programa y se avisa al final, para no proponer borrar algo cuya desinstalación el usuario canceló.
        void Wizard(List<ProgInfo> progs, bool quiet, bool force)
        {
            SetBusy(true); bool batch = progs.Count > 1; wiz.Visible = true; wiz.Active = true; wiz.Set(-1, "Preparando…", "");
            bool restorePoint = cRestore.Checked;
            Action<int, string> stage = delegate (int pct, string text) { UI(delegate { wiz.Set(pct, text, batch ? "" : ""); st.Text = text; }); Brand.Percent(this, pct); Brand.Status(this, text); };
            var th = Brand.Work(this, delegate ()
            {
                var found = new List<Leftover>(); var skipped = new List<string>(); bool skipAll = false; int n = 0; var toScan = new List<ProgInfo>();
                try
                {
                    // punto de restauración (solo si está marcada la casilla y Restaurar sistema está activo): la red de seguridad por si un desinstalador rompe algo
                    if (restorePoint)
                    {
                    stage(-1, "Creando punto de restauración…");
                    string rpErr; string rp = Ps.Out("$k='HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore';" +
                        "$old=(Get-ItemProperty $k -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency;" +
                        "Set-ItemProperty $k SystemRestorePointCreationFrequency 0 -Type DWord -ErrorAction SilentlyContinue;" +
                        "try { Checkpoint-Computer -Description 'GigaTech: antes de desinstalar " + (batch ? progs.Count + " programas" : progs[0].Name.Replace("'", "")) + "' -RestorePointType APPLICATION_UNINSTALL -ErrorAction Stop; 'OK' } catch { 'ERROR' }" +
                        "if ($old -eq $null) { Remove-ItemProperty $k SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue } else { Set-ItemProperty $k SystemRestorePointCreationFrequency $old -Type DWord }", 180000, out rpErr);
                    stage(-1, rp.Contains("OK") ? "Punto de restauración creado" : "No se pudo crear el punto de restauración (¿Restaurar sistema desactivado?); se continúa");
                    }
                    foreach (var p in progs)
                    {
                        n++; string tag = batch ? " (" + n + " de " + progs.Count + ")" : ""; int basePct = batch ? (n - 1) * 70 / progs.Count : -1;      // desinstalar = 0–70 %, buscar restos = 70–100 %
                        LeftoverScanner.Prepare(p);                                                 // se anota la carpeta de instalación mientras todo existe
                        if (!force)
                        {
                            string silent = quiet ? ProgCore.Command(p, true) : null; string cmd = silent ?? ProgCore.Command(p, false);
                            if (cmd == null) { skipped.Add(p.Name + " (sin desinstalador)"); continue; }
                            stage(basePct, "Desinstalando " + p.Name + tag + "  (usa la ventana del desinstalador)");
                            DateTime started = DateTime.Now;
                            try { var ps = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = silent != null }); ps.WaitForExit(30 * 60 * 1000); } catch { }
                            // Inno y NSIS se copian a %TEMP% (_iu14D2N.tmp, Au_.exe) y el proceso original termina enseguida: esperar a esas copias
                            for (int w = 0; w < 30 * 60; w++)
                            {
                                using (var k = LeftoverScanner.OpenKey(p.RegPath, false)) if (k == null) break;
                                string helper = UninstallHelperRunning(started, p.Location);
                                if (helper == null) break;
                                stage(basePct, "El desinstalador de " + p.Name + " sigue trabajando (" + helper + ")…  " + (w / 60) + ":" + (w % 60).ToString("00"));
                                Thread.Sleep(1000);
                            }
                            // algunos desinstaladores se relanzan y terminan antes de acabar: se espera a que su entrada desaparezca
                            for (int i = 0; i < 30; i++) { using (var k = LeftoverScanner.OpenKey(p.RegPath, false)) if (k == null) break; stage(basePct, "Esperando a que termine el desinstalador de " + p.Name + "… " + (i + 1) + " s"); Thread.Sleep(1000); }
                            bool stillThere; using (var k = LeftoverScanner.OpenKey(p.RegPath, false)) stillThere = k != null;
                            if (batch) { if (stillThere) { skipped.Add(p.Name + " (sigue instalado: se canceló o falló)"); continue; } }
                            else
                            {
                                string q = stillThere
                                    ? "El desinstalador terminó pero «" + p.Name + "» sigue en la lista. Puede que lo hayas cancelado o que falle.\n\n¿Buscar restos de todas formas? (se propondría borrar también su carpeta)"
                                    : "«" + p.Name + "» se desinstaló.\n\n¿Buscar ahora los restos que haya dejado en el equipo?";
                                bool go = (bool)Invoke(new Func<bool>(delegate { return GigaBox.Show(this, q, "Buscar restos", MessageBoxButtons.YesNo, stillThere ? MessageBoxIcon.Warning : MessageBoxIcon.Question, stillThere ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) == DialogResult.Yes; }));
                                if (!go) { skipAll = true; continue; }
                            }
                        }
                        toScan.Add(p);
                    }
                    // 2.ª fase: con TODOS los desinstaladores ya terminados se lee el registro de tipos/COM una sola vez (refleja lo que ya
                    // borraron) y con eso se buscan los restos de cada programa
                    if (toScan.Count > 0)
                    {
                        stage(-1, "Preparando la búsqueda de restos (registro de tipos de archivo y COM)…");
                        var ix = LeftoverScanner.BuildIndex(); int m = 0;
                        foreach (var p in toScan)
                        {
                            m++;
                            stage(batch ? 70 + m * 30 / toScan.Count : -1, "Buscando restos de " + p.Name + (batch ? " (" + m + " de " + toScan.Count + ")" : "") + ": carpetas, accesos directos y registro…");
                            found.AddRange(LeftoverScanner.Scan(p, null, ix));
                        }
                    }
                }
                catch (Exception ex) { UI(delegate { GigaBox.Show(this, "Error: " + ex.Message, "Desinstalar"); }); }
                UI(delegate
                {
                    SetBusy(false); wiz.Active = false; wiz.Visible = false;
                    if (skipped.Count > 0) GigaBox.Show(this, "No se buscaron restos de estos programas:\n\n" + string.Join("\n", skipped.Take(15).Select(s => "  • " + s).ToArray()), "Programas omitidos", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    if (!skipAll)
                    {
                        var items = batch ? LeftoverScanner.Merge(found) : found;
                        if (items.Count == 0) { if (skipped.Count < progs.Count) Brand.Done(this, batch ? "Desinstalación terminada" : "«" + progs[0].Name + "» desinstalado", batch ? "No quedaron restos de los programas procesados." : "No quedaron restos del programa.", true); }
                        else using (var dlg = new LeftoversDialog(batch ? progs.Count + " programas" : progs[0].Name, items, batch)) dlg.ShowDialog(this);
                    }
                    Load();
                });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
