using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ PERFILES: una lista de pasos que tú armas, ordenas y guardas con nombre
    // Cada paso es algo que la Caja ya sabe hacer (punto de restauración, ajustes, programas, energía, limpieza…) o algo propio
    // (un instalador, un comando, un script, copiar archivos). Se ejecutan en el orden de la lista y sin preguntar nada:
    // las confirmaciones se piden antes de empezar.
    class StepDef
    {
        public string Type = "", Arg = "", Arg2 = ""; public bool On = true;
        public StepDef() { }
        public StepDef(string type, string arg, string arg2) { Type = type; Arg = arg ?? ""; Arg2 = arg2 ?? ""; }
        public StepDef Copy() { return new StepDef(Type, Arg, Arg2) { On = On }; }
    }

    // Lo que se guarda en %ProgramData%\GigaTech\perfiles.json
    class ProfStore
    {
        public string Last;
        public Dictionary<string, List<StepDef>> Builds = new Dictionary<string, List<StepDef>>();
        public Dictionary<string, List<string>> Profiles = new Dictionary<string, List<string>>();       // formato de la 1.32.1 (marcas): se convierte al abrir
        static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\perfiles.json"); } }
        public static ProfStore Load()
        {
            ProfStore s = null;
            try { if (File.Exists(FilePath)) s = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ProfStore>(File.ReadAllText(FilePath)); } catch { }
            if (s == null) s = new ProfStore();
            if (s.Builds == null) s.Builds = new Dictionary<string, List<StepDef>>();
            if (s.Profiles != null)
            {
                foreach (var kv in s.Profiles) if (!s.Builds.ContainsKey(kv.Key)) s.Builds[kv.Key] = Convert(kv.Value);
                s.Profiles = new Dictionary<string, List<string>>();
            }
            return s;
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(this)); } catch { }
        }
        // marcas de la 1.32.1 («step:…», «opt:Título», «app:Id») → pasos
        static List<StepDef> Convert(List<string> ids)
        {
            var l = new List<StepDef>();
            if (ids.Contains("step:restore")) l.Add(new StepDef("restore", "", ""));
            if (ids.Contains("step:longpaths")) l.Add(new StepDef("longpaths", "", ""));
            var opt = ids.Where(i => i.StartsWith("opt:")).Select(i => i.Substring(4)).ToList(); if (opt.Count > 0) l.Add(new StepDef("optimize", string.Join("|", opt.ToArray()), ""));
            var app = ids.Where(i => i.StartsWith("app:")).Select(i => i.Substring(4)).ToList(); if (app.Count > 0) l.Add(new StepDef("kit", string.Join("|", app.ToArray()), ""));
            if (ids.Contains("step:assoc")) l.Add(new StepDef("assoc", "", ""));
            if (ids.Contains("step:report")) l.Add(new StepDef("report", "", ""));
            return l;
        }
    }

    // Ventana para marcar elementos de una lista (programas del Kit, ajustes de Windows, herramientas)
    class PickForm : Form
    {
        CheckedListBox box; List<string> ids; public List<string> Result = new List<string>(); public bool UseRecommended; CheckBox cRec;
        public PickForm(string title, string info, List<string> ids, List<string> labels, HashSet<string> marked, HashSet<string> recommended, bool single, bool recommendedNow)
        {
            this.ids = ids; Text = title + " · GigaTech"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            BackColor = Brand.Bg; Font = Brand.Body(9f); ClientSize = new Size(620, 560);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var l = new Label { Text = info, AutoSize = false, Location = new Point(14, 10), Size = new Size(592, 36), ForeColor = Brand.Dark };
            box = new CheckedListBox { Location = new Point(14, 50), Size = new Size(592, 410), CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle, Font = Brand.Body(9.5f), IntegralHeight = false };
            for (int i = 0; i < ids.Count; i++) box.Items.Add(labels[i], marked.Contains(ids[i]));
            if (single) box.ItemCheck += delegate (object s, ItemCheckEventArgs e) { if (e.NewValue == CheckState.Checked) for (int k = 0; k < box.Items.Count; k++) if (k != e.Index) box.SetItemChecked(k, false); };
            Controls.AddRange(new Control[] { l, box });
            int y = 470;
            if (recommended != null)
            {
                cRec = new CheckBox { Text = "Usar siempre los recomendados (se calculan al ejecutar)", AutoSize = true, Location = new Point(14, y), Checked = recommendedNow, ForeColor = Brand.Dark };
                cRec.CheckedChanged += delegate { box.Enabled = !cRec.Checked; };
                Controls.Add(cRec); box.Enabled = !recommendedNow; y += 28;
                var bR = new Button { Text = "Marcar recomendados", Size = new Size(170, 30), Location = new Point(14, y) }; Brand.StyleButton(bR, false);
                bR.Click += delegate { cRec.Checked = false; for (int i = 0; i < this.ids.Count; i++) box.SetItemChecked(i, recommended.Contains(this.ids[i])); };
                Controls.Add(bR);
            }
            if (!single)
            {
                var bA = new Button { Text = "Todos", Size = new Size(90, 30), Location = new Point(recommended != null ? 192 : 14, y) }; Brand.StyleButton(bA, false);
                bA.Click += delegate { CrecOff(); for (int i = 0; i < this.ids.Count; i++) box.SetItemChecked(i, true); };
                var bN = new Button { Text = "Ninguno", Size = new Size(90, 30), Location = new Point(bA.Right + 8, y) }; Brand.StyleButton(bN, false);
                bN.Click += delegate { CrecOff(); for (int i = 0; i < this.ids.Count; i++) box.SetItemChecked(i, false); };
                Controls.AddRange(new Control[] { bA, bN });
            }
            var ok = new Button { Text = "Aceptar", Size = new Size(110, 32), Location = new Point(606 - 110 - 118, 516), DialogResult = DialogResult.OK }; Brand.StyleButton(ok, true);
            var no = new Button { Text = "Cancelar", Size = new Size(110, 32), Location = new Point(606 - 110, 516), DialogResult = DialogResult.Cancel }; Brand.StyleButton(no, false);
            Controls.AddRange(new Control[] { ok, no }); AcceptButton = ok; CancelButton = no;
            FormClosing += delegate
            {
                if (DialogResult == DialogResult.OK)
                {
                    UseRecommended = cRec != null && cRec.Checked;
                    Result = Enumerable.Range(0, this.ids.Count).Where(i => box.GetItemChecked(i)).Select(i => this.ids[i]).ToList();
                }
            };
        }
        void CrecOff() { if (cRec != null) cRec.Checked = false; }
    }

    static class Steps
    {
        public const string Rec = "@recomendados";
        public static string ReportDir { get { return @"C:\GigaTech\Informes"; } }
        public static List<StepDef> Running = new List<StepDef>();       // los pasos del perfil que se está ejecutando («predeterminados» los necesita)

        public static List<StepDef> Default()
        {
            return new List<StepDef> { new StepDef("restore", "", ""), new StepDef("longpaths", "", ""), new StepDef("optimize", Rec, ""), new StepDef("kit", Rec, ""), new StepDef("assoc", "", ""), new StepDef("report", "", "") };
        }

        public static string Title(StepDef s)
        {
            switch (s.Type)
            {
                case "restore": return "Punto de restauración";
                case "longpaths": return "Rutas largas";
                case "optimize": return "Ajustes de Windows (Optimizar)";
                case "kit": return "Programas del Kit";
                case "assoc": return "Programas predeterminados";
                case "report": return "Informe del equipo";
                case "power": return s.Arg == "bal" ? "Plan de energía: Equilibrado" : "Plan de energía: Alto rendimiento";
                case "nosleep": return "Nunca suspender con corriente";
                case "hibernate": return "Desactivar hibernación";
                case "clean": return "Limpiar Windows (lo habitual)";
                case "wupdate": return "Pausar Windows Update";
                case "rename": return "Nombre del equipo";
                case "winget": return "Programa de winget";
                case "installer": return "Instalador propio";
                case "command": return "Comando de PowerShell";
                case "script": return "Script (.ps1 / .bat / .cmd)";
                case "copy": return "Copiar archivos o carpeta";
                case "open": return "Abrir una herramienta (manual)";
            }
            return s.Type;
        }

        static string Names(string arg, Func<string, string> nice)
        {
            var l = arg.Split('|').Where(x => x.Length > 0).Select(nice).ToList();
            return l.Count + (l.Count == 1 ? " elemento: " : " elementos: ") + string.Join(", ", l.Take(5).ToArray()) + (l.Count > 5 ? "…" : "");
        }
        public static string Detail(StepDef s)
        {
            switch (s.Type)
            {
                case "restore": return "La red de seguridad antes de cambiar nada";
                case "longpaths": return "Quita el límite de 260 caracteres";
                case "optimize": return s.Arg == Rec ? "Los recomendados que falten (se calculan al ejecutar)" : s.Arg.Length == 0 ? "(ninguno marcado)" : Names(s.Arg, x => x);
                case "kit": return s.Arg == Rec ? "Los «Recomendado» que falten (se calculan al ejecutar)" : s.Arg.Length == 0 ? "(ninguno marcado)" : Names(s.Arg, x => { var a = Kit.Apps.FirstOrDefault(k => k.Id == x); return a != null ? a.Name : x; });
                case "assoc": return "Fotos, videos, música y comprimidos abren con los programas del Kit";
                case "report": return "Se guarda en " + ReportDir;
                case "nosleep": return "Sin suspensión ni apagado de pantalla con corriente";
                case "hibernate": return "Libera hiberfil.sys";
                case "clean": return "Temporales, cachés y papelera";
                case "wupdate": return s.Arg + " días";
                case "rename": return s.Arg;
                case "winget": return s.Arg;
                case "installer": return s.Arg + (s.Arg2.Length > 0 ? "   " + s.Arg2 : "");
                case "command": return s.Arg;
                case "script": return s.Arg;
                case "copy": return s.Arg + "  →  " + s.Arg2;
                case "open": { var t = Catalog.Find(s.Arg); return t != null ? t.Name + " (se espera a que la cierres)" : s.Arg; }
                case "power": return s.Arg == "bal" ? "Plan Equilibrado" : "Plan Alto rendimiento";
            }
            return "";
        }
        // pasos que cambian el sistema o ejecutan algo que indicó el usuario: llevan confirmación extra
        public static bool Delicate(StepDef s) { return new[] { "optimize", "winget", "installer", "command", "script", "copy", "rename", "wupdate" }.Contains(s.Type); }

        // Ajustes de «Optimizar Windows» recomendados y todavía sin aplicar en este equipo
        public static List<OptTweak> OptRecommended()
        {
            Optimizar.ResetSlowState(); var r = new List<OptTweak>();
            foreach (var t in Optimizar.All)
            {
                bool v = true; try { v = t.Visible == null || t.Visible(); } catch { }
                if (!v) continue;
                try { if (Optimizar.Recommended(t) && !Optimizar.Applied(t)) r.Add(t); } catch { }
            }
            return r;
        }
        public static List<OptTweak> OptSelected(StepDef s)
        {
            if (s.Arg == Rec) return OptRecommended();
            var want = new HashSet<string>(s.Arg.Split('|').Where(x => x.Length > 0));
            return Optimizar.All.Where(t => want.Contains(t.Title)).Where(t => { try { return t.Visible == null || t.Visible(); } catch { return true; } }).ToList();
        }
        public static List<KitApp> KitSelected(StepDef s)
        {
            if (s.Arg == Rec) return Kit.Apps.Where(a => a.Def).ToList();
            var want = new HashSet<string>(s.Arg.Split('|').Where(x => x.Length > 0));
            return Kit.Apps.Where(a => want.Contains(a.Id)).ToList();
        }

        static string Enc(string ps) { return System.Convert.ToBase64String(Encoding.Unicode.GetBytes(ps)); }

        // Ejecuta un paso; devuelve si salió bien. sub(0-1, detalle) avisa del avance dentro del paso.
        public static bool Run(StepDef s, Action<string> L, Action<double, string> sub, Control ui)
        {
            int rc;
            switch (s.Type)
            {
                case "restore":
                    { bool ok = OptimizarForm.RestorePoint(); L(ok ? "   ✔ punto de restauración creado" : "   ✖ no se pudo crear (¿Restaurar sistema está desactivado?). Sigue con lo demás."); return ok; }
                case "longpaths": TweaksForm.LongPaths(1, delegate (string x) { L("   " + x); }); return true;
                case "optimize":
                    {
                        var todo = OptSelected(s); if (todo.Count == 0) { L("   no hay ajustes por aplicar"); return true; }
                        var fail = new List<string>(); bool ex;
                        int done = Optimizar.ApplyAll(todo, fail, out ex, delegate (int n, int total, string name) { sub((n - 1) / (double)total, name + " (" + n + " de " + total + ")"); L("   " + name); });
                        foreach (var f in fail) L("   ✖ " + f);
                        L("   " + done + " de " + todo.Count + " ajustes aplicados (efectos visuales: al cerrar sesión; servicios y componentes: al reiniciar)"); return fail.Count == 0;
                    }
                case "kit":
                    {
                        var progs = new List<string>(); try { progs = ProgCore.List(true).Select(x => x.Name).ToList(); } catch { }
                        var all = KitSelected(s); var todo = all.Where(a => !Kit.IsInstalled(a, progs)).ToList();
                        foreach (var a in all.Except(todo)) L("   ya instalado: " + a.Name);
                        if (todo.Count == 0) { L("   no falta ninguno"); return true; }
                        int k = PostFormatForm.InstallBatch(todo, L, delegate (int i, int total, KitApp a) { sub((i - 1) / (double)total, "Instalando " + a.Name + " (" + i + " de " + total + ")"); });
                        L("   " + k + " de " + todo.Count + " programas instalados"); return k == todo.Count;
                    }
                case "assoc":
                    {
                        var ids = new List<string>(); foreach (var st in Running) if (st.On && st.Type == "kit") ids.AddRange(KitSelected(st).Select(a => a.Id));
                        Assoc.ApplyDefaults(ids.Distinct().ToList(), L); return true;
                    }
                case "report":
                    {
                        var data = FullReport.Run(); Directory.CreateDirectory(ReportDir);
                        string f = Path.Combine(ReportDir, "Informe_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".txt");
                        File.WriteAllText(f, ReportRender.Plain("Informe completo", data), Encoding.UTF8); L("   ✔ guardado en " + f); return true;
                    }
                case "power":
                    if (s.Arg == "bal") { Sys.Run("powercfg.exe", "/setactive SCHEME_BALANCED", L); return true; }
                    else
                    {
                        string o = Sys.Out("powercfg.exe", "/setactive SCHEME_MIN");
                        if (o.Trim().Length > 0) { L("   creando el plan Alto rendimiento…"); string dup = Sys.Out("powercfg.exe", "-duplicatescheme 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); var g = System.Text.RegularExpressions.Regex.Match(dup, @"[0-9a-fA-F\-]{36}"); if (g.Success) Sys.Run("powercfg.exe", "/setactive " + g.Value, L); }
                        L("   ✔ plan de energía puesto"); return true;
                    }
                case "nosleep":
                    Sys.Run("powercfg.exe", "/change standby-timeout-ac 0", L); Sys.Run("powercfg.exe", "/change monitor-timeout-ac 0", L); Sys.Run("powercfg.exe", "/change disk-timeout-ac 0", L); L("   ✔ con corriente: no se suspende ni se apaga la pantalla"); return true;
                case "hibernate": Sys.Run("powercfg.exe", "/hibernate off", L); L("   ✔ hibernación desactivada"); return true;
                case "clean":
                    {
                        long freed = 0; var cats = CleanerCore.Categories().Where(c => c.Default).ToList(); int i = 0;
                        foreach (var c in cats) { sub(i++ / (double)cats.Count, "Limpiando " + c.Name); try { freed += CleanerCore.Clean(c, null); } catch { } }
                        L("   ✔ liberados " + Sys.Fmt(freed)); return true;
                    }
                case "wupdate":
                    { int d; if (!int.TryParse(s.Arg, out d) || d < 1) d = 35; WuPolicy.Apply(d, delegate (string x) { L("   " + x); }); return true; }
                case "rename":
                    {
                        string e; string o = Ps.Out("try { Rename-Computer -NewName '" + s.Arg.Replace("'", "") + "' -Force -ErrorAction Stop; 'OK' } catch { 'ERROR ' + $_.Exception.Message }", 60000, out e);
                        bool ok = o.Contains("OK") && !o.Contains("ERROR"); L(ok ? "   ✔ el nombre cambia al reiniciar: " + s.Arg : "   ✖ " + o.Trim()); return ok;
                    }
                case "winget":
                    if (!Kit.HasWinget()) { L("   ✖ winget no está disponible en este equipo"); return false; }
                    rc = Sys.Run(Kit.WingetExe, "install --id " + s.Arg + " -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", L, 1800000, false);
                    if (rc == 0 || rc == unchecked((int)0x8A150061)) { L("   ✔ instalado"); return true; }
                    L("   ✖ winget falló (código " + rc + ")"); return false;
                case "installer":
                    {
                        if (!File.Exists(s.Arg)) { L("   ✖ no se encontró " + s.Arg); return false; }
                        bool msi = s.Arg.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
                        rc = msi ? Sys.Run("msiexec.exe", "/i \"" + s.Arg + "\" " + (s.Arg2.Length > 0 ? s.Arg2 : "/qn /norestart"), L, 1800000, false) : Sys.Run(s.Arg, s.Arg2, L, 1800000, false);
                        if (Kit.InstallOk(rc)) { L("   ✔ listo" + (rc != 0 ? " (pide reiniciar)" : "")); return true; }
                        L("   ✖ terminó con código " + rc); return false;
                    }
                case "command":
                    rc = Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + Enc(s.Arg), L, 1800000, true);
                    L(rc == 0 ? "   ✔ listo" : "   ✖ terminó con código " + rc); return rc == 0;
                case "script":
                    {
                        if (!File.Exists(s.Arg)) { L("   ✖ no se encontró " + s.Arg); return false; }
                        bool ps = s.Arg.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);
                        rc = ps ? Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + s.Arg + "\"", L, 1800000, true) : Sys.Run("cmd.exe", "/c \"\"" + s.Arg + "\"\"", L, 1800000, false);
                        L(rc == 0 ? "   ✔ listo" : "   ✖ terminó con código " + rc); return rc == 0;
                    }
                case "copy":
                    {
                        if (Directory.Exists(s.Arg)) { rc = Sys.Run("robocopy.exe", "\"" + s.Arg.TrimEnd('\\') + "\" \"" + s.Arg2.TrimEnd('\\') + "\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP", L, 1800000, false); bool ok = rc < 8; L(ok ? "   ✔ copiado" : "   ✖ robocopy terminó con código " + rc); return ok; }
                        if (File.Exists(s.Arg)) { string dst = s.Arg2; if (Directory.Exists(dst) || dst.EndsWith("\\")) dst = Path.Combine(dst, Path.GetFileName(s.Arg)); Directory.CreateDirectory(Path.GetDirectoryName(dst)); File.Copy(s.Arg, dst, true); L("   ✔ copiado a " + dst); return true; }
                        L("   ✖ no se encontró " + s.Arg); return false;
                    }
                case "open":
                    {
                        var t = Catalog.Find(s.Arg); if (t == null || t.Make == null) { L("   ✖ herramienta no disponible"); return false; }
                        var done = new System.Threading.ManualResetEvent(false);
                        ui.Invoke((MethodInvoker)delegate
                        {
                            var f = t.Make(); if (f == null) { done.Set(); return; }
                            try { var wi = WinIcon.For(t.Id, t.Tab, Launcher.Glyph(t.Id)); if (wi != null) f.Icon = wi; } catch { }
                            f.FormClosed += delegate { done.Set(); }; f.Show();
                        });
                        L("   abierta «" + t.Name + "»: haz lo que necesites y ciérrala para continuar"); done.WaitOne(); L("   ✔ cerrada"); return true;
                    }
            }
            L("   ✖ paso desconocido: " + s.Type); return false;
        }
    }

    class ProfilesForm : ToolBase
    {
        public const string Builtin = "Equipo recién formateado";
        static string LogFile { get { return PostFormatForm.LogFile; } }

        ListView lv; SummaryStrip strip; RichTextBox log; Panel logHost; Label st; Button bGo, bAdd, bEdit, bDel, bUp, bDown, bSaveAs, bProfDel; ComboBox combo; BigBar big; volatile bool busy;
        ProfStore store = ProfStore.Load(); List<StepDef> steps = new List<StepDef>(); string cur; bool loading = true; System.Windows.Forms.Timer saveTimer;

        public ProfilesForm() : base("Perfiles", "Arma una lista de pasos, ordénala y guárdala como perfil. Se ejecuta en orden y se recuerda sola", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "", "", Brand.Green);
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(46), BackColor = Brand.Bg };
            var lbl = new Label { Text = "Perfil:", AutoSize = true, Font = Brand.Sub(10f), ForeColor = Brand.Dark, Location = new Point(Sc(12), Sc(13)) };
            combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Brand.Body(10f), Width = Sc(320), Location = new Point(Sc(64), Sc(9)) };
            bSaveAs = Btn("Guardar como perfil nuevo…", false, 210); bSaveAs.Location = new Point(Sc(64) + Sc(320) + Sc(10), Sc(6));
            bProfDel = Btn("Eliminar", false, 110); bProfDel.Location = new Point(bSaveAs.Right + Sc(8), Sc(6));
            top.Controls.AddRange(new Control[] { lbl, combo, bSaveAs, bProfDel });

            // columna de botones a la derecha de la lista
            var side = new Panel { Dock = DockStyle.Right, Width = Sc(190), BackColor = Brand.Bg, Padding = new Padding(Sc(8), Sc(8), Sc(12), 0) };
            bAdd = Btn("Agregar paso ▾", true, 170); bEdit = Btn("Editar", false, 170); bDel = Btn("Quitar", false, 170); bUp = Btn("Subir ▲", false, 170); bDown = Btn("Bajar ▼", false, 170);
            int y = Sc(8); foreach (var b in new[] { bAdd, bEdit, bDel, bUp, bDown }) { b.Location = new Point(Sc(8), y); y += Sc(40); side.Controls.Add(b); }
            var hint = new Label { Text = "Marca o desmarca cada paso con su casilla para usarlo o saltarlo sin quitarlo. Doble clic = editar.", AutoSize = false, Location = new Point(Sc(8), y + Sc(10)), Size = new Size(Sc(172), Sc(90)), ForeColor = Brand.Muted, Font = Brand.Body(8.5f) };
            side.Controls.Add(hint);

            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.None, Font = Brand.Body(10f), BackColor = Color.White };
            lv.Columns.Add("#", Sc(46)); lv.Columns.Add("Paso", Sc(300)); lv.Columns.Add("Detalle", Sc(560));
            var lvFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(2), 0, Sc(6)), BackColor = Brand.Bg }; lvFrame.Controls.Add(lv);
            var middle = new Panel { Dock = DockStyle.Fill }; middle.Controls.Add(lvFrame); middle.Controls.Add(side);
            lv.Resize += delegate { if (lv.Columns.Count == 3) lv.Columns[2].Width = Math.Max(Sc(200), lv.ClientSize.Width - lv.Columns[0].Width - lv.Columns[1].Width - Sc(4)); };

            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(190), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Ejecutar perfil", true, 170);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)), Text = "Los cambios se guardan solos en el perfil elegido. Antes de ejecutar se pide confirmación." };
            bar.Controls.AddRange(new Control[] { bGo, st });
            Action place = delegate { bGo.Location = new Point(bar.ClientSize.Width - bGo.Width - Sc(12), Sc(8)); st.Width = Math.Max(Sc(60), bGo.Left - Sc(24)); };
            bar.Resize += delegate { place(); };
            big = new BigBar(Sc);
            Compose(middle, big, logHost, bar, top, strip); place();

            saveTimer = new System.Windows.Forms.Timer { Interval = 600 }; saveTimer.Tick += delegate { saveTimer.Stop(); SaveCurrent(); };
            combo.SelectedIndexChanged += delegate { if (!loading && combo.SelectedItem != null) { saveTimer.Stop(); SaveCurrent(); Select(combo.SelectedItem.ToString(), false); } };
            lv.ItemChecked += delegate (object s, ItemCheckedEventArgs e) { if (!loading && e.Item.Tag is StepDef) { ((StepDef)e.Item.Tag).On = e.Item.Checked; e.Item.ForeColor = e.Item.Checked ? Color.Black : Color.Gray; Changed(); } };
            lv.DoubleClick += delegate { EditSel(); };
            lv.SelectedIndexChanged += delegate { Buttons(); };
            bAdd.Click += delegate { AddMenu().Show(bAdd, new Point(0, bAdd.Height)); };
            bEdit.Click += delegate { EditSel(); };
            bDel.Click += delegate { RemoveSel(); };
            bUp.Click += delegate { Move(-1); }; bDown.Click += delegate { Move(1); };
            bGo.Click += delegate { Go(); };
            bSaveAs.Click += delegate { SaveAs(); };
            bProfDel.Click += delegate { DeleteProfile(); };

            loading = true; combo.Items.Add(Builtin); foreach (var n in store.Builds.Keys.OrderBy(x => x)) if (n != Builtin) combo.Items.Add(n);
            string start = store.Last != null && combo.Items.Contains(store.Last) ? store.Last : Builtin; combo.SelectedItem = start; loading = false; Select(start, true);
        }

        protected override void Dispose(bool disposing) { if (disposing && saveTimer != null) saveTimer.Dispose(); base.Dispose(disposing); }

        // ---------------------------------------------------------------- lista de pasos
        void Select(string name, bool initial)
        {
            cur = name; steps = store.Builds.ContainsKey(name) ? store.Builds[name].Select(x => x.Copy()).ToList() : (name == Builtin ? Steps.Default() : new List<StepDef>());
            store.Last = name; if (!initial) store.Save(); bProfDel.Text = name == Builtin ? "Restablecer" : "Eliminar"; Reload(-1);
        }

        void Reload(int sel)
        {
            loading = true; lv.BeginUpdate(); lv.Items.Clear(); int n = 0;
            foreach (var s in steps)
            {
                var it = new ListViewItem((++n).ToString()) { Tag = s, Checked = s.On };
                it.SubItems.Add(Steps.Title(s)); it.SubItems.Add(Steps.Detail(s));
                if (!s.On) it.ForeColor = Color.Gray;
                lv.Items.Add(it);
            }
            lv.EndUpdate(); loading = false;
            if (sel >= 0 && sel < lv.Items.Count) { lv.Items[sel].Selected = true; lv.EnsureVisible(sel); }
            Count(); Buttons();
        }
        int Sel() { return lv.SelectedIndices.Count > 0 ? lv.SelectedIndices[0] : -1; }
        void Buttons() { int i = Sel(); bEdit.Enabled = bDel.Enabled = i >= 0; bUp.Enabled = i > 0; bDown.Enabled = i >= 0 && i < steps.Count - 1; }
        void Count()
        {
            int on = steps.Count(s => s.On);
            strip.Set(on.ToString(), on == 1 ? "paso activo" : "pasos activos", steps.Count + " en la lista  ·  se ejecutan en orden, de arriba abajo   —   perfil «" + (cur ?? Builtin) + "»", on > 0 ? Brand.Green : Brand.Muted);
        }
        void Changed() { Count(); saveTimer.Stop(); saveTimer.Start(); }
        void SaveCurrent() { if (cur == null) return; store.Builds[cur] = steps.Select(x => x.Copy()).ToList(); store.Last = cur; store.Save(); }

        void Move(int d)
        {
            int i = Sel(); int j = i + d; if (i < 0 || j < 0 || j >= steps.Count) return;
            var t = steps[i]; steps[i] = steps[j]; steps[j] = t; Reload(j); Changed();
        }
        void RemoveSel()
        {
            int i = Sel(); if (i < 0) return; steps.RemoveAt(i); Reload(Math.Min(i, steps.Count - 1)); Changed();
        }
        void AddStep(StepDef s) { int i = Sel(); int at = i >= 0 ? i + 1 : steps.Count; steps.Insert(at, s); Reload(at); Changed(); }

        // ---------------------------------------------------------------- agregar y editar
        ContextMenuStrip AddMenu()
        {
            var m = new ContextMenuStrip { Font = Brand.Body(9.5f) };
            Action<ToolStripItemCollection, string, Action> add = delegate (ToolStripItemCollection c, string text, Action a) { var it = new ToolStripMenuItem(text); it.Click += delegate { a(); }; c.Add(it); };
            var sys = new ToolStripMenuItem("Del sistema"); var prog = new ToolStripMenuItem("Programas"); var adv = new ToolStripMenuItem("Propios (avanzado)");
            m.Items.AddRange(new ToolStripItem[] { sys, prog, adv });
            add(sys.DropDownItems, "Punto de restauración", delegate { AddStep(new StepDef("restore", "", "")); });
            add(sys.DropDownItems, "Ajustes de Windows (Optimizar)…", delegate { var s = new StepDef("optimize", "", ""); if (PickOptimize(s)) AddStep(s); });
            add(sys.DropDownItems, "Rutas largas", delegate { AddStep(new StepDef("longpaths", "", "")); });
            add(sys.DropDownItems, "Plan de energía: Alto rendimiento", delegate { AddStep(new StepDef("power", "high", "")); });
            add(sys.DropDownItems, "Plan de energía: Equilibrado", delegate { AddStep(new StepDef("power", "bal", "")); });
            add(sys.DropDownItems, "Nunca suspender con corriente", delegate { AddStep(new StepDef("nosleep", "", "")); });
            add(sys.DropDownItems, "Desactivar hibernación", delegate { AddStep(new StepDef("hibernate", "", "")); });
            add(sys.DropDownItems, "Pausar Windows Update…", delegate { var s = new StepDef("wupdate", "35", ""); if (EditText(s, "Pausar Windows Update", "¿Cuántos días se pospone? (por ejemplo 35, o 365 para un año)")) AddStep(s); });
            add(sys.DropDownItems, "Nombre del equipo…", delegate { var s = new StepDef("rename", "", ""); if (EditText(s, "Nombre del equipo", "Nombre nuevo (se aplica al reiniciar):")) AddStep(s); });
            add(sys.DropDownItems, "Limpiar Windows (lo habitual)", delegate { AddStep(new StepDef("clean", "", "")); });
            add(sys.DropDownItems, "Informe del equipo", delegate { AddStep(new StepDef("report", "", "")); });
            add(prog.DropDownItems, "Programas del Kit…", delegate { var s = new StepDef("kit", "", ""); if (PickKit(s)) AddStep(s); });
            add(prog.DropDownItems, "Programa de winget por su id…", delegate { var s = new StepDef("winget", "", ""); if (EditText(s, "Programa de winget", "Id del paquete (por ejemplo: Notepad++.Notepad++). Se ve con «winget search»:")) AddStep(s); });
            add(prog.DropDownItems, "Instalador propio (.exe / .msi)…", delegate { var s = new StepDef("installer", "", ""); if (EditInstaller(s)) AddStep(s); });
            add(prog.DropDownItems, "Programas predeterminados", delegate { AddStep(new StepDef("assoc", "", "")); });
            add(adv.DropDownItems, "Comando de PowerShell…", delegate { var s = new StepDef("command", "", ""); if (EditText(s, "Comando de PowerShell", "Comando a ejecutar:")) AddStep(s); });
            add(adv.DropDownItems, "Script (.ps1 / .bat / .cmd)…", delegate { var s = new StepDef("script", "", ""); if (EditScript(s)) AddStep(s); });
            add(adv.DropDownItems, "Copiar una carpeta…", delegate { var s = new StepDef("copy", "", ""); if (EditCopy(s, true)) AddStep(s); });
            add(adv.DropDownItems, "Copiar un archivo…", delegate { var s = new StepDef("copy", "", ""); if (EditCopy(s, false)) AddStep(s); });
            add(adv.DropDownItems, "Abrir una herramienta de la Caja (paso manual)…", delegate { var s = new StepDef("open", "", ""); if (PickTool(s)) AddStep(s); });
            return m;
        }

        void EditSel()
        {
            int i = Sel(); if (i < 0) return; var s = steps[i]; bool ok = false;
            switch (s.Type)
            {
                case "optimize": ok = PickOptimize(s); break;
                case "kit": ok = PickKit(s); break;
                case "wupdate": ok = EditText(s, "Pausar Windows Update", "¿Cuántos días se pospone?"); break;
                case "rename": ok = EditText(s, "Nombre del equipo", "Nombre nuevo (se aplica al reiniciar):"); break;
                case "winget": ok = EditText(s, "Programa de winget", "Id del paquete:"); break;
                case "command": ok = EditText(s, "Comando de PowerShell", "Comando a ejecutar:"); break;
                case "installer": ok = EditInstaller(s); break;
                case "script": ok = EditScript(s); break;
                case "copy": ok = EditCopy(s, Directory.Exists(s.Arg)); break;
                case "open": ok = PickTool(s); break;
                default: st.Text = "Este paso no tiene opciones: se activa o se quita."; return;
            }
            if (ok) { Reload(i); Changed(); }
        }

        bool EditText(StepDef s, string title, string prompt)
        {
            string v = Dlg.Ask(this, title, prompt, s.Arg, false); if (v == null) return false; v = v.Trim(); if (v.Length == 0) return false; s.Arg = v; return true;
        }
        bool EditInstaller(StepDef s)
        {
            using (var d = new OpenFileDialog { Title = "Instalador", Filter = "Instaladores|*.exe;*.msi|Todos|*.*", FileName = s.Arg }) { if (d.ShowDialog(this) != DialogResult.OK) return false; s.Arg = d.FileName; }
            string a = Dlg.Ask(this, "Instalador propio", "Parámetros para instalar sin preguntas (por ejemplo /S o /VERYSILENT; para .msi se usa /qn si lo dejas vacío):", s.Arg2, false); if (a == null) return false; s.Arg2 = a.Trim(); return true;
        }
        bool EditScript(StepDef s)
        {
            using (var d = new OpenFileDialog { Title = "Script", Filter = "Scripts|*.ps1;*.bat;*.cmd|Todos|*.*", FileName = s.Arg }) { if (d.ShowDialog(this) != DialogResult.OK) return false; s.Arg = d.FileName; }
            return true;
        }
        bool EditCopy(StepDef s, bool folder)
        {
            if (folder) { using (var d = new FolderBrowserDialog { Description = "Carpeta que se copia", SelectedPath = s.Arg }) { if (d.ShowDialog(this) != DialogResult.OK) return false; s.Arg = d.SelectedPath; } }
            else using (var d = new OpenFileDialog { Title = "Archivo que se copia", FileName = s.Arg }) { if (d.ShowDialog(this) != DialogResult.OK) return false; s.Arg = d.FileName; }
            using (var d = new FolderBrowserDialog { Description = "¿A qué carpeta se copia?", SelectedPath = s.Arg2 }) { if (d.ShowDialog(this) != DialogResult.OK) return false; s.Arg2 = d.SelectedPath; }
            return true;
        }
        bool PickKit(StepDef s)
        {
            var ids = Kit.Apps.Select(a => a.Id).ToList(); var labels = Kit.Apps.Select(a => a.Name + "   —   " + a.Info).ToList();
            var marked = new HashSet<string>(s.Arg == Steps.Rec ? Kit.Apps.Where(a => a.Def).Select(a => a.Id) : s.Arg.Split('|').Where(x => x.Length > 0));
            using (var f = new PickForm("Programas del Kit", "Marca los programas que este paso instala (los que ya estén instalados se saltan).", ids, labels, marked, new HashSet<string>(Kit.Apps.Where(a => a.Def).Select(a => a.Id)), false, s.Arg == Steps.Rec))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                s.Arg = f.UseRecommended ? Steps.Rec : string.Join("|", f.Result.ToArray()); return s.Arg.Length > 0;
            }
        }
        bool PickOptimize(StepDef s)
        {
            var tw = Optimizar.All.Where(t => { try { return t.Visible == null || t.Visible(); } catch { return true; } }).ToList();
            var ids = tw.Select(t => t.Title).ToList(); var labels = tw.Select(t => t.Group + "  ·  " + t.Title + (t.Irreversible ? "   (sin deshacer)" : "") + "   —   " + t.Info).ToList();
            var rec = new HashSet<string>(tw.Where(t => t.Profile).Select(t => t.Title));
            var marked = new HashSet<string>(s.Arg == Steps.Rec ? rec : new HashSet<string>(s.Arg.Split('|').Where(x => x.Length > 0)));
            using (var f = new PickForm("Ajustes de Windows", "Marca los ajustes de «Optimizar Windows» que este paso aplica. Se guarda cómo estaba cada cosa para poder deshacerlo.", ids, labels, marked, rec, false, s.Arg == Steps.Rec))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                s.Arg = f.UseRecommended ? Steps.Rec : string.Join("|", f.Result.ToArray()); return s.Arg.Length > 0;
            }
        }
        bool PickTool(StepDef s)
        {
            var ts = Catalog.All.Where(t => t.Make != null && t.Id != "profiles").ToList();
            using (var f = new PickForm("Abrir una herramienta", "Elige la herramienta que se abre en este paso. El perfil espera a que la cierres y sigue.", ts.Select(t => t.Id).ToList(), ts.Select(t => t.Tab + "  ·  " + t.Name).ToList(), new HashSet<string>(new[] { s.Arg }), null, true, false))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Result.Count == 0) return false; s.Arg = f.Result[0]; return true;
            }
        }

        // ---------------------------------------------------------------- perfiles guardados
        void SaveAs()
        {
            string n = Dlg.Ask(this, "Guardar como perfil nuevo", "Nombre del perfil (por ejemplo: «Oficina», «Cliente gamer»):", "", false);
            if (n == null) return; n = n.Trim(); if (n.Length == 0) return;
            if ((n == Builtin || combo.Items.Contains(n)) && GigaBox.Show(this, "Ya existe un perfil llamado «" + n + "».\n\n¿Reemplazarlo con esta lista?", "Guardar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            saveTimer.Stop(); cur = n; SaveCurrent();
            loading = true; if (!combo.Items.Contains(n)) combo.Items.Add(n); combo.SelectedItem = n; loading = false;
            bProfDel.Text = n == Builtin ? "Restablecer" : "Eliminar"; Count(); st.Text = "Perfil «" + n + "» guardado.";
        }
        void DeleteProfile()
        {
            if (cur == null) return;
            if (cur == Builtin)
            {
                if (GigaBox.Show(this, "La lista de «" + Builtin + "» vuelve a la de fábrica.\n\n¿Restablecer?", "Restablecer perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                saveTimer.Stop(); store.Builds.Remove(Builtin); store.Save(); Select(Builtin, false); return;
            }
            if (GigaBox.Show(this, "Se elimina el perfil «" + cur + "». Esto no desinstala nada.\n\n¿Continuar?", "Eliminar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            saveTimer.Stop(); string gone = cur; store.Builds.Remove(gone); cur = null; loading = true; combo.Items.Remove(gone); combo.SelectedItem = Builtin; loading = false; Select(Builtin, false);
        }

        // ---------------------------------------------------------------- ejecutar
        void L(string s)
        {
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, s + "\r\n", new UTF8Encoding(false)); } catch { }
            UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); });
        }

        void Go()
        {
            if (busy) return; saveTimer.Stop(); SaveCurrent();
            var run = steps.Where(s => s.On).ToList(); if (run.Count == 0) { st.Text = "No hay pasos activos."; return; }
            if (GigaBox.Show(this, "Se ejecutará el perfil «" + (cur ?? Builtin) + "» con " + run.Count + " pasos, en este orden:\n\n" + string.Join("\n", run.Select((s, i) => "  " + (i + 1) + ". " + Steps.Title(s)).ToArray()) +
                "\n\nPuede tardar bastante y quizá pida reiniciar al final. Si un paso falla, sigue con el siguiente.", "Ejecutar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            // confirmación extra de lo delicado, ahora: así el perfil corre sin interrumpirse después
            var del = run.Where(s => Steps.Delicate(s)).ToList();
            if (del.Count > 0)
            {
                Cursor = Cursors.WaitCursor; st.Text = "Revisando los pasos delicados…"; Application.DoEvents();
                var lines = new List<string>();
                try
                {
                    foreach (var s in del)
                    {
                        if (s.Type == "optimize") { var tw = Steps.OptSelected(s); var irr = tw.Where(t => t.Irreversible).ToList(); lines.Add("  • Ajustes de Windows: " + tw.Count + " por aplicar" + (irr.Count > 0 ? " (SIN deshacer: " + string.Join(", ", irr.Select(t => t.Title).ToArray()) + ")" : " (se pueden deshacer)")); }
                        else lines.Add("  • " + Steps.Title(s) + ": " + Steps.Detail(s));
                    }
                }
                finally { Cursor = Cursors.Default; }
                if (GigaBox.Show(this, "Estos pasos cambian el sistema o ejecutan lo que indicaste:\n\n" + string.Join("\n", lines.ToArray()) + "\n\n¿Seguro que quieres ejecutarlos?", "Pasos delicados", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { st.Text = "Cancelado."; return; }
            }
            busy = true; bGo.Enabled = false; log.Clear(); logHost.Visible = true; big.Start(); Brand.Plain(this, true); Steps.Running = run;
            try { Directory.CreateDirectory(Kit.CacheDir); File.AppendAllText(LogFile, "\r\n==== Perfil «" + (cur ?? Builtin) + "» · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · " + Environment.MachineName + " · Caja " + AppInfo.Version + " ====\r\n", new UTF8Encoding(false)); } catch { }
            var th = Brand.Work(this, delegate ()
            {
                int total = run.Count, ok = 0; var bad = new List<string>();
                for (int i = 0; i < total; i++)
                {
                    var s = run[i]; int ci = i; string t = Steps.Title(s);
                    UI(delegate { st.Text = "Paso " + (ci + 1) + " de " + total + ": " + t + "…"; big.Step(ci / (double)total, (ci + 1) / (double)total, t, "Paso " + (ci + 1) + " de " + total); });
                    Brand.Percent(this, ci * 100 / total); L("▶ " + (ci + 1) + "/" + total + "  " + t + (s.Type != "optimize" && s.Type != "kit" && Steps.Detail(s).Length > 0 ? "  ·  " + Steps.Detail(s) : ""));
                    bool good = false;
                    try { good = Steps.Run(s, L, delegate (double f, string d) { UI(delegate { big.Step((ci + f) / total, (ci + 1) / (double)total, t, d); }); }, this); }
                    catch (Exception ex) { L("   ✖ error: " + ex.Message); }
                    if (good) ok++; else bad.Add(t);
                }
                Brand.Percent(this, 100);
                UI(delegate { big.Finish(ok == total ? "Perfil terminado" : "Perfil terminado, con avisos", ok + " de " + total + " pasos sin problemas"); });
                L(""); L("Terminado: " + ok + " de " + total + " pasos sin problemas.");
                UI(delegate { log.AppendText("(registro guardado en " + LogFile + ")\n"); });
                Brand.Done(this, ok == total ? "Perfil terminado" : "Perfil terminado, con avisos",
                    ok + " de " + total + " pasos sin problemas." + (bad.Count > 0 ? "\n\nCon avisos:\n" + string.Join("\n", bad.Select(f => "  • " + f).ToArray()) : "") + "\n\nSi se instalaron programas o se cambiaron ajustes, conviene reiniciar el equipo.", ok == total);
                UI(delegate { busy = false; bGo.Enabled = true; st.Text = "Terminado"; });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
