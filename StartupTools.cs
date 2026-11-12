using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ PROGRAMAS DE INICIO
    class StartupEntry
    {
        public string Name, Command, Source; public RegistryHive Hive; public string ApprovedPath, ValueName;
        public RegistryView View; public string RegPath; public bool IsFolder;        // de dónde sale (para poder eliminarla)
        public bool IsTask; public string TaskPath = "", When = "";                    // tarea programada que arranca al iniciar sesión / al encender
        // datos para enseñar (los rellena StartupCore.Resolve)
        public string Exe = "", Title = "", Company = ""; public bool Missing, Enabled, Empty;
    }

    static class StartupCore
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Appr = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupEntry> List()
        {
            var l = new List<StartupEntry>();
            Action<RegistryHive, RegistryView, string, string, string> reg = delegate (RegistryHive h, RegistryView v, string src, string path, string approved)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(h, v)) using (var k = b.OpenSubKey(path))
                        if (k != null) foreach (string n in k.GetValueNames()) l.Add(new StartupEntry { Name = n, Command = Convert.ToString(k.GetValue(n)), Source = src, Hive = h, ApprovedPath = Appr + approved, ValueName = n, View = v, RegPath = path });
                }
                catch { }
            };
            reg(RegistryHive.CurrentUser, RegistryView.Registry64, "Usuario", Run, "Run");
            reg(RegistryHive.LocalMachine, RegistryView.Registry64, "Equipo", Run, "Run");
            reg(RegistryHive.LocalMachine, RegistryView.Registry32, "Equipo (32 bits)", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run32");
            Action<string, string, RegistryHive> folder = delegate (string dir, string src, RegistryHive h)
            {
                try { if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir)) { if (Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue; l.Add(new StartupEntry { Name = Path.GetFileNameWithoutExtension(f), Command = f, Source = src, Hive = h, ApprovedPath = Appr + "StartupFolder", ValueName = Path.GetFileName(f), IsFolder = true }); } } catch { }
            };
            folder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Carpeta Inicio (usuario)", RegistryHive.CurrentUser);
            folder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Carpeta Inicio (equipo)", RegistryHive.LocalMachine);
            Tasks(l);
            return l;
        }

        // ---- tareas programadas (Programador de tareas, vía COM): solo las que se disparan al iniciar sesión o al encender.
        // Las de \Microsoft\ son de Windows y se omiten (tocarlas puede romper el sistema).
        static dynamic Svc() { dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); s.Connect(); return s; }

        static void Tasks(List<StartupEntry> l)
        {
            try { dynamic s = Svc(); Walk(s.GetFolder("\\"), l); } catch { }
        }

        static void Walk(dynamic folder, List<StartupEntry> l)
        {
            string fp = Convert.ToString(folder.Path);
            if (fp.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                foreach (dynamic t in folder.GetTasks(1))                // 1 = incluye las ocultas
                {
                    try
                    {
                        dynamic def = t.Definition; string when = null;
                        foreach (dynamic tr in def.Triggers) { int ty = (int)tr.Type; if (ty == 9) when = "al iniciar sesión"; else if (ty == 8 && when == null) when = "al encender el equipo"; }
                        if (when == null) continue;
                        string cmd = "";
                        foreach (dynamic a in def.Actions)
                            if ((int)a.Type == 0) { string p = Convert.ToString(a.Path).Trim().Trim('"'), ar = Convert.ToString(a.Arguments); cmd = "\"" + p + "\"" + (string.IsNullOrEmpty(ar) ? "" : " " + ar); break; }
                        if (cmd == "") cmd = "(acción interna de Windows, sin ejecutable)";
                        l.Add(new StartupEntry { Name = Convert.ToString(t.Name), Command = cmd, Source = "Tarea programada (" + when + ")", IsTask = true, TaskPath = Convert.ToString(t.Path), When = when, Hive = RegistryHive.LocalMachine });
                    }
                    catch { }
                }
                foreach (dynamic sub in folder.GetFolders(0)) Walk(sub, l);
            }
            catch { }
        }

        static dynamic GetTask(string path) { dynamic s = Svc(); return s.GetFolder("\\").GetTask(path); }

        public static bool IsEnabled(StartupEntry e)
        {
            if (e.IsTask) { try { return (bool)GetTask(e.TaskPath).Enabled; } catch { return true; } }
            try
            {
                using (var b = RegistryKey.OpenBaseKey(e.Hive, RegistryView.Registry64)) using (var k = b.OpenSubKey(e.ApprovedPath))
                {
                    if (k == null) return true; var v = k.GetValue(e.ValueName) as byte[];
                    return v == null || v.Length == 0 || (v[0] & 1) == 0;
                }
            }
            catch { return true; }
        }

        public static void SetEnabled(StartupEntry e, bool on)
        {
            if (e.IsTask) { dynamic t = GetTask(e.TaskPath); t.Enabled = on; return; }
            using (var b = RegistryKey.OpenBaseKey(e.Hive, RegistryView.Registry64)) using (var k = b.CreateSubKey(e.ApprovedPath))
            {
                var v = new byte[12]; v[0] = (byte)(on ? 0x02 : 0x03);
                if (!on) { long ft = DateTime.Now.ToFileTime(); Array.Copy(BitConverter.GetBytes(ft), 0, v, 4, 8); }
                k.SetValue(e.ValueName, v, RegistryValueKind.Binary);
            }
        }

        // Quita la entrada del arranque para siempre (el programa sigue instalado). Los accesos de la carpeta Inicio van a la Papelera.
        public static void Delete(StartupEntry e)
        {
            if (e.IsTask)
            {
                int i = e.TaskPath.LastIndexOf('\\'); string parent = i <= 0 ? "\\" : e.TaskPath.Substring(0, i);
                dynamic s = Svc(); s.GetFolder(parent).DeleteTask(e.TaskPath.Substring(i + 1), 0); return;
            }
            if (e.IsFolder) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(e.Command, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else using (var b = RegistryKey.OpenBaseKey(e.Hive, e.View)) using (var k = b.OpenSubKey(e.RegPath, true)) if (k != null) k.DeleteValue(e.ValueName, false);
            try { using (var b = RegistryKey.OpenBaseKey(e.Hive, RegistryView.Registry64)) using (var k = b.OpenSubKey(e.ApprovedPath, true)) if (k != null) k.DeleteValue(e.ValueName, false); } catch { }
        }

        static readonly string[] Hosts = { "rundll32.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "msiexec.exe", "explorer.exe", "regsvr32.exe", "mshta.exe", "conhost.exe" };

        // Ejecutable real de un comando de arranque: «"C:\x\app.exe" /min» → C:\x\app.exe
        static string ExeOf(string cmd)
        {
            try
            {
                string s = Environment.ExpandEnvironmentVariables((cmd ?? "").Trim()); if (s.Length == 0) return "";
                string exe;
                if (s.StartsWith("\"")) { int q = s.IndexOf('"', 1); exe = q > 0 ? s.Substring(1, q - 1) : s.Trim('"'); }
                else { var m = Regex.Match(s, @"^(.+?\.(exe|bat|cmd|com|vbs|lnk))(\s|$)", RegexOptions.IgnoreCase); exe = m.Success ? m.Groups[1].Value : s.Split(' ')[0]; }
                if (!Path.IsPathRooted(exe))
                {
                    string sys = Path.Combine(Environment.SystemDirectory, exe); if (File.Exists(sys)) return sys;
                    if (File.Exists(sys + ".exe")) return sys + ".exe";
                    return "";                                         // no se sabe dónde está: no se marca como roto
                }
                return exe;
            }
            catch { return ""; }
        }

        // Rellena lo que se enseña: ejecutable, nombre legible, editor, si el archivo falta y si está activo
        public static void Resolve(StartupEntry e)
        {
            try
            {
                string target = e.IsFolder ? (e.Command.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? LeftoverScanner.LnkTarget(e.Command) : e.Command) : ExeOf(e.Command);
                if (e.IsFolder && string.IsNullOrEmpty(target)) target = e.Command;
                e.Exe = target ?? ""; e.Missing = e.Exe.Length > 0 && !File.Exists(e.Exe) && !Directory.Exists(e.Exe);
                e.Title = string.IsNullOrWhiteSpace(e.Name) ? "(entrada sin nombre)" : e.Name;
                if (string.IsNullOrWhiteSpace(e.Command)) { e.Missing = true; e.Empty = true; }       // entrada vacía: no ejecuta nada
                if (e.Exe.Length > 0 && File.Exists(e.Exe))
                {
                    var fv = FileVersionInfo.GetVersionInfo(e.Exe); e.Company = (fv.CompanyName ?? "").Trim();
                    string desc = (fv.FileDescription ?? "").Trim();
                    // rundll32, cmd, powershell… son solo el «lanzador»: su descripción no dice nada del programa, se deja el nombre de la entrada
                    if (desc.Length > 0 && !Hosts.Contains(Path.GetFileName(e.Exe), StringComparer.OrdinalIgnoreCase)) e.Title = desc;
                }
            }
            catch { if (string.IsNullOrEmpty(e.Title)) e.Title = string.IsNullOrWhiteSpace(e.Name) ? "(entrada sin nombre)" : e.Name; }
            e.Enabled = IsEnabled(e);
        }
    }

    // Interruptor encendido / apagado (más claro que una casilla)
    class ToggleSwitch : Control
    {
        bool on; public bool On { get { return on; } set { on = value; Invalidate(); } }
        public event EventHandler Toggled;
        public ToggleSwitch() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }
        protected override void OnClick(EventArgs e) { base.OnClick(e); on = !on; Invalidate(); if (Toggled != null) Toggled(this, EventArgs.Empty); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent != null ? Parent.BackColor : Color.White);
            int h = Height - 1, w = Width - 1;
            using (var p = new GraphicsPath())
            {
                p.AddArc(0, 0, h, h, 90, 180); p.AddArc(w - h, 0, h, h, 270, 180); p.CloseFigure();
                using (var b = new SolidBrush(on ? Brand.Primary : Color.FromArgb(186, 193, 188))) g.FillPath(b, p);
            }
            int d = h - 6, x = on ? w - d - 3 : 3;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, 3, d, d);
        }
    }

    class StartupForm : ToolBase
    {
        static readonly Color CardBorder = Color.FromArgb(201, 209, 203), Warn = Color.FromArgb(200, 120, 0), Off = Color.FromArgb(186, 193, 188);
        FlowLayoutPanel list; Label st; TextBox filter; List<StartupEntry> all = new List<StartupEntry>();
        Panel[] tiles = new Panel[3]; Label[] nums = new Label[3]; int mode = -1;          // mode: -1 todos, 0 activos, 1 desactivados, 2 con problemas
        ToolTip tt = new ToolTip();

        public StartupForm() : base("Programas de inicio", "Qué arranca solo al encender el equipo: enciende o apaga cada uno con su interruptor", 920, 640)
        {
            // ---- arriba: contadores (clic = filtrar) y buscador
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(84) };
            string[] caps = { "Se inician con Windows", "Desactivados", "Con problemas" };
            for (int i = 0; i < 3; i++)
            {
                int ix = i;
                var t = new Panel { Location = new Point(Sc(12) + i * Sc(202), Sc(10)), Size = new Size(Sc(192), Sc(62)), BackColor = Color.White, Cursor = Cursors.Hand };
                var n = new Label { Text = "–", Font = Brand.Title(18f), ForeColor = i == 2 ? Warn : (i == 0 ? Brand.Green : Brand.Dark), AutoSize = false, Location = new Point(Sc(12), Sc(6)), Size = new Size(Sc(56), Sc(50)), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
                var c = new Label { Text = caps[i], Font = Brand.Body(9f), ForeColor = Brand.Dark, AutoSize = false, Location = new Point(Sc(70), Sc(6)), Size = new Size(Sc(116), Sc(50)), TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
                t.Controls.Add(n); t.Controls.Add(c); tiles[i] = t; nums[i] = n;
                t.Paint += delegate (object s, PaintEventArgs e)
                {
                    bool sel = mode == ix;
                    using (var p = new Pen(sel ? Brand.Primary : CardBorder, sel ? Sc(2) : 1)) e.Graphics.DrawRectangle(p, sel ? 1 : 0, sel ? 1 : 0, t.Width - (sel ? 3 : 1), t.Height - (sel ? 3 : 1));
                };
                EventHandler pick = delegate { mode = mode == ix ? -1 : ix; foreach (var x in tiles) x.Invalidate(); Rebuild(); };
                t.Click += pick; n.Click += pick; c.Click += pick;
                tt.SetToolTip(t, "Clic para ver solo estos (otro clic = ver todos)"); tt.SetToolTip(c, "Clic para ver solo estos (otro clic = ver todos)");
                top.Controls.Add(t);
            }
            var lf = new Label { Text = "Buscar", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            filter = new TextBox { Width = Sc(230), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            top.Controls.Add(lf); top.Controls.Add(filter);
            top.Resize += delegate { filter.Location = new Point(top.ClientSize.Width - Sc(12) - filter.Width, Sc(38)); lf.Location = new Point(filter.Left, Sc(20)); };

            // ---- centro: una tarjeta por programa
            list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg };
            list.Resize += delegate { FitCards(); };

            // ---- abajo
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            var bT = Btn("Administrador de tareas", false, 190); var bF = Btn("Carpeta de inicio", false, 140); var bR = Btn("Actualizar", false, 100);
            var bS = Btn("Programador de tareas", false, 180); bS.Click += delegate { try { Process.Start("taskschd.msc"); } catch { } };
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bT, bS, bF, bR, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bT, bS, bF, bR }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, top); place();
            bR.Click += delegate { Load(); };
            bT.Click += delegate { try { Process.Start("taskmgr.exe", "/0 /startup"); } catch { } };
            bF.Click += delegate { try { Process.Start("explorer.exe", "shell:startup"); } catch { } };
            filter.TextChanged += delegate { Rebuild(); };
            Shown += delegate { Load(); };
        }

        const string Hint = "Apagar no desinstala: solo evita que arranque solo.";

        void Load()
        {
            st.Text = "Leyendo…";
            var th = Brand.Work(this, delegate ()
            {
                var l = StartupCore.List(); foreach (var e in l) StartupCore.Resolve(e);
                l = l.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
                UI(delegate { all = l; Rebuild(); });
            });
            th.IsBackground = true; th.Start();
        }

        void Counts()
        {
            nums[0].Text = all.Count(e => e.Enabled).ToString(); nums[1].Text = all.Count(e => !e.Enabled).ToString(); nums[2].Text = all.Count(e => e.Missing).ToString();
        }

        int CardWidth() { return Math.Max(Sc(400), list.ClientSize.Width - Sc(24) - (list.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth)); }
        void FitCards() { int w = CardWidth(); list.SuspendLayout(); foreach (Control c in list.Controls) c.Width = w; list.ResumeLayout(); }

        void Rebuild()
        {
            Counts();
            string f = filter.Text.Trim().ToLowerInvariant();
            var q = all.Where(e => (mode == -1 || (mode == 0 && e.Enabled) || (mode == 1 && !e.Enabled) || (mode == 2 && e.Missing)) &&
                (f == "" || (e.Title + " " + e.Name + " " + e.Company + " " + e.Command).ToLowerInvariant().Contains(f))).ToList();
            list.SuspendLayout();
            var old = list.Controls.Cast<Control>().ToList(); list.Controls.Clear(); foreach (var c in old) c.Dispose();
            int w = CardWidth();
            foreach (var e in q) list.Controls.Add(Card(e, w));
            if (q.Count == 0) list.Controls.Add(new Label { Text = all.Count == 0 ? "No hay programas que arranquen solos con Windows." : "Ningún programa coincide con lo que buscas.", AutoSize = false, Size = new Size(w, Sc(60)), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Brand.Muted });
            list.ResumeLayout();
            st.Text = (q.Count == all.Count ? all.Count + " programas" : q.Count + " de " + all.Count + " programas") + "  ·  " + Hint;
        }

        static string Where(StartupEntry e) { if (e.IsTask) return "Tarea programada · " + e.When; return (e.Hive == RegistryHive.CurrentUser ? "Solo este usuario" : "Todos los usuarios") + (e.IsFolder ? " · carpeta Inicio" : ""); }

        Control Card(StartupEntry e, int w)
        {
            var p = new Panel { Size = new Size(w, Sc(62)), Margin = new Padding(0, 0, 0, Sc(6)), BackColor = Color.White, Tag = e };
            var pic = new PictureBox { Size = new Size(Sc(32), Sc(32)), Location = new Point(Sc(16), Sc(15)), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            try { if (e.Exe.Length > 0 && File.Exists(e.Exe)) using (var ic = Icon.ExtractAssociatedIcon(e.Exe)) pic.Image = ic.ToBitmap(); } catch { }
            int right = w - Sc(12);
            var more = new Button { Text = "•••", Size = new Size(Sc(36), Sc(28)), Location = new Point(right - Sc(36), Sc(17)), Anchor = AnchorStyles.Top | AnchorStyles.Right }; Brand.StyleButton(more, false);
            more.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            var sw = new ToggleSwitch { Size = new Size(Sc(46), Sc(24)), Location = new Point(more.Left - Sc(12) - Sc(46), Sc(19)), Anchor = AnchorStyles.Top | AnchorStyles.Right, On = e.Enabled };
            var state = new Label { AutoSize = false, Size = new Size(Sc(96), Sc(24)), Location = new Point(sw.Left - Sc(8) - Sc(96), Sc(19)), TextAlign = ContentAlignment.MiddleRight, Font = Brand.Body(9f), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            int tx = Sc(60), tw = state.Left - Sc(8) - tx;
            var title = new Label { Text = e.Title, Font = Brand.Sub(10.5f), ForeColor = Brand.Dark, AutoSize = false, AutoEllipsis = true, Location = new Point(tx, Sc(9)), Size = new Size(tw, Sc(24)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            string who = e.Company.Length > 0 ? e.Company : (e.Title != e.Name ? e.Name : "Editor desconocido");
            var sub = new Label { Text = e.Empty ? "⚠ Entrada vacía: no ejecuta nada y se puede eliminar  ·  " + Where(e) : e.Missing ? "⚠ El archivo ya no existe: esta entrada no hace nada y se puede eliminar  ·  " + Where(e) : who + "  ·  " + Where(e), Font = Brand.Body(8.5f), ForeColor = e.Missing ? Warn : Brand.Muted, AutoSize = false, AutoEllipsis = true, Location = new Point(tx, Sc(34)), Size = new Size(tw, Sc(20)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Action paintState = delegate
            {
                state.Text = e.Enabled ? "Encendido" : "Apagado"; state.ForeColor = e.Enabled ? Brand.Green : Brand.Muted;
                title.ForeColor = e.Enabled ? Brand.Dark : Brand.Muted; p.Invalidate();
            };
            p.Paint += delegate (object s, PaintEventArgs pe)
            {
                using (var pen = new Pen(CardBorder)) pe.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
                using (var b = new SolidBrush(e.Missing ? Warn : (e.Enabled ? Brand.Green : Off))) pe.Graphics.FillRectangle(b, 1, Sc(10), Sc(4), p.Height - Sc(20));      // barra de estado a la izquierda
            };
            p.Resize += delegate { p.Invalidate(); };
            sw.Toggled += delegate
            {
                try { StartupCore.SetEnabled(e, sw.On); e.Enabled = sw.On; st.Text = (e.Enabled ? "Encendido: " : "Apagado: ") + e.Title + (e.Enabled ? "  ·  arrancará la próxima vez que inicies sesión" : "  ·  ya no arrancará solo"); }
                catch (Exception ex) { sw.On = e.Enabled; st.Text = "No se pudo cambiar: " + ex.Message; }
                paintState(); Counts();
            };
            var m = new ContextMenuStrip();
            m.Items.Add("Abrir la ubicación del archivo", null, delegate { try { if (e.Exe.Length > 0 && (File.Exists(e.Exe) || Directory.Exists(e.Exe))) Process.Start("explorer.exe", "/select,\"" + e.Exe + "\""); else st.Text = "No se encontró el archivo de este programa."; } catch { } });
            m.Items.Add("Ver el comando completo", null, delegate { MessageBox.Show(this, e.Command + "\n\nOrigen: " + e.Source + (e.IsTask ? "\nTarea: " + e.TaskPath : e.IsFolder ? "" : "\nNombre de la entrada: " + e.Name), e.Title, MessageBoxButtons.OK, MessageBoxIcon.Information); });
            m.Items.Add("Copiar el comando", null, delegate { try { Clipboard.SetText(e.Command); st.Text = "Comando copiado."; } catch { } });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Eliminar del inicio…", null, delegate
            {
                if (MessageBox.Show(this, "Se eliminará «" + e.Title + "» de la lista de inicio para siempre.\n\nEl programa NO se desinstala; solo deja de arrancar solo. Si únicamente quieres pausarlo, usa el interruptor.\n\n¿Eliminar?", "Eliminar del inicio", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try { StartupCore.Delete(e); all.Remove(e); Rebuild(); st.Text = "Eliminado del inicio: " + e.Title; }
                catch (Exception ex) { st.Text = "No se pudo eliminar: " + ex.Message; }
            });
            more.Click += delegate { m.Show(more, new Point(0, more.Height)); };
            p.ContextMenuStrip = m; title.ContextMenuStrip = m; sub.ContextMenuStrip = m;
            tt.SetToolTip(more, "Más opciones"); tt.SetToolTip(sw, "Encender o apagar el arranque automático"); tt.SetToolTip(title, e.Command); tt.SetToolTip(sub, e.Command);
            p.Controls.AddRange(new Control[] { pic, title, sub, state, sw, more });
            paintState();
            return p;
        }
    }
}
