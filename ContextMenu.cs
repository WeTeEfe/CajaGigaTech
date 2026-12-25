using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ MENU DE CLIC DERECHO PARA ARCHIVOS Y CARPETAS
    // Cada entrada lanza esta misma Caja con "--ctx <accion> <ruta>" (ya va como administrador por su manifiesto).
    class CtxVerb
    {
        public string Id, Label; public string[] Targets;
        public CtxVerb(string id, string label, params string[] targets) { Id = id; Label = label; Targets = targets; }
    }

    static class CtxMenu
    {
        public const string Bg = @"Directory\Background";
        public static string KeyName = "GigaTechAcciones";
        public static string Root = @"SOFTWARE\Classes\";          // (las pruebas lo cambian a una clave temporal)
        public static RegistryKey Hive = Registry.LocalMachine;

        public static readonly CtxVerb[] Verbs = {
            new CtxVerb("cmd", "Abrir CMD aquí (administrador)", "Directory", Bg, "Drive"),
            new CtxVerb("ps", "Abrir PowerShell aquí (administrador)", "Directory", Bg, "Drive"),
            new CtxVerb("takeown", "Tomar propiedad y permisos", "*", "Directory", "Drive"),
            new CtxVerb("unblock", "Desbloquear (quitar marca de Internet)", "*", "Directory"),
            new CtxVerb("hash", "Calcular hash (MD5, SHA-1, SHA-256)", "*"),
            new CtxVerb("copyto", "Copiar a carpeta…", "*", "Directory"),
            new CtxVerb("moveto", "Mover a carpeta…", "*", "Directory"),
            new CtxVerb("rename", "Renombrar (admite rutas largas)…", "*", "Directory"),
            new CtxVerb("delete", "Borrar (admite rutas largas)", "*", "Directory"),
            new CtxVerb("hidden", "Mostrar / ocultar archivos ocultos", Bg),
            new CtxVerb("fileext", "Mostrar / ocultar extensiones de archivo", Bg),
            new CtxVerb("explorer", "Reiniciar el Explorador de Windows", Bg) };

        // iconos incluidos en Windows (imageres.dll / powershell.exe), sirven en cualquier PC
        static readonly Dictionary<string, string> Icons = new Dictionary<string, string> {
            { "cmd", "imageres.dll,263" }, { "ps", "powershell.exe,0" }, { "takeown", "imageres.dll,77" }, { "unblock", "imageres.dll,54" },
            { "hash", "imageres.dll,101" }, { "copyto", "imageres.dll,244" }, { "moveto", "imageres.dll,243" }, { "hidden", "imageres.dll,153" },
            { "fileext", "imageres.dll,107" }, { "explorer", "imageres.dll,228" }, { "rename", "imageres.dll,89" }, { "delete", "shell32.dll,131" } };

        static string Path(string target) { return Root + target + @"\shell\" + KeyName; }

        // Copia esta Caja a una carpeta fija (Program Files\GigaTech) para que el menu no dependa de donde este el .exe
        public static string EnsureInstalled()
        {
            Installer.Install();
            return Installer.Exe;
        }

        public static HashSet<string> Installed()
        {
            var ids = new HashSet<string>();
            foreach (var t in Verbs.SelectMany(v => v.Targets).Distinct())
                try
                {
                    using (var k = Hive.OpenSubKey(Path(t) + @"\shell"))
                        if (k != null) foreach (string n in k.GetSubKeyNames()) { int i = n.IndexOf('_'); if (i >= 0 && Verbs.Any(v => v.Id == n.Substring(i + 1))) ids.Add(n.Substring(i + 1)); }
                }
                catch { }
            return ids;
        }

        public static void Disable()
        {
            foreach (var t in Verbs.SelectMany(v => v.Targets).Distinct())
                try { Hive.DeleteSubKeyTree(Path(t), false); } catch { }
        }

        // iconos de las herramientas: por categoria, y algunos propios
        public static readonly Dictionary<string, string> TabIcons = new Dictionary<string, string> {
            { "Perfiles", "imageres.dll,84" }, { "Sistema", "imageres.dll,104" }, { "Discos", "imageres.dll,28" }, { "Programas", "imageres.dll,84" }, { "Reparación", "imageres.dll,109" },
            { "Respaldos", "imageres.dll,277" }, { "Seguridad", "imageres.dll,73" },
            { "Red", "imageres.dll,20" }, { "Rendimiento", "imageres.dll,144" }, { "Utilidades", "imageres.dll,124" } };
        public static readonly Dictionary<string, string> ToolIcons = new Dictionary<string, string> {
            // Sistema
            { "hw", "imageres.dll,104" }, { "report", "imageres.dll,85" }, { "licenses", "shell32.dll,44" }, { "win11", "imageres.dll,1" }, { "bsod", "imageres.dll,102" }, { "sensors", "imageres.dll,144" }, { "diag", "imageres.dll,62" },
            // Disco
            { "search", "imageres.dll,168" }, { "space", "imageres.dll,187" }, { "diskhealth", "imageres.dll,23" }, { "backup", "imageres.dll,277" },
            // Mantenimiento
            { "office", "imageres.dll,106" }, { "uninstall", "imageres.dll,84" }, { "startup", "imageres.dll,111" }, { "cleaner", "imageres.dll,49" }, { "printfix", "imageres.dll,71" },
            { "winrepair", "imageres.dll,109" }, { "drvclean", "imageres.dll,29" }, { "wupdate", "imageres.dll,228" }, { "drivers", "imageres.dll,29" }, { "restore", "imageres.dll,292" }, { "explorer", "imageres.dll,264" },
            { "bloat", "imageres.dll,245" }, { "store", "imageres.dll,124" }, { "postformat", "imageres.dll,175" }, { "printers", "imageres.dll,44" }, { "autodesk", "imageres.dll,162" },
            // Seguridad
            { "security", "imageres.dll,99" }, { "accounts", "imageres.dll,83" }, { "hosts", "imageres.dll,242" }, { "identity", "imageres.dll,104" },
            // Red
            { "lan", "imageres.dll,20" }, { "ipcfg", "imageres.dll,20" }, { "dns", "imageres.dll,114" }, { "wifi", "imageres.dll,170" }, { "netfix", "imageres.dll,94" }, { "mac", "imageres.dll,74" },
            // Rendimiento
            { "tweaks", "imageres.dll,252" }, { "cpulimit", "imageres.dll,144" }, { "nosleep", "imageres.dll,193" },
            // Utilidades
            { "quick", "imageres.dll,248" }, { "ctxmenu", "imageres.dll,243" }, { "notes", "imageres.dll,289" } };

        // ¿Estan las herramientas por categorias dentro del menu del fondo de carpeta / escritorio?
        public static bool ProgramsOn()
        {
            try
            {
                using (var k = Hive.OpenSubKey(Path(Bg) + @"\shell"))
                    if (k != null) foreach (string n in k.GetSubKeyNames()) if (n.StartsWith("5")) return true;
            }
            catch { }
            return false;
        }

        static void AddPrograms(RegistryKey k, string exe)
        {
            // Windows corta a 16 las entradas de un menu en cascada del registro: por eso las herramientas van en un menu propio (--popup)
            using (var s = k.CreateSubKey(@"shell\50_tools"))
            {
                s.SetValue("MUIVerb", "Herramientas…"); s.SetValue("Icon", "imageres.dll,109");
                using (var c = s.CreateSubKey("command")) c.SetValue("", "\"" + exe + "\" --popup");
            }
            using (var s = k.CreateSubKey(@"shell\99_caja"))
            {
                s.SetValue("MUIVerb", "Abrir la Caja de Herramientas…"); s.SetValue("Icon", "\"" + exe + "\""); s.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);   // separador arriba
                using (var c = s.CreateSubKey("command")) c.SetValue("", "\"" + exe + "\"");
            }
        }

        // Deja instaladas solo las acciones elegidas (y, si se pide, las herramientas por categorias) en un unico submenu «GigaTech»
        public static void Apply(HashSet<string> ids, string exe, bool programs)
        {
            Disable();
            try { Hive.DeleteSubKeyTree(Root + Bg + @"\shell\GigaTech", false); } catch { }        // el menu antiguo, que salia aparte
            if (ids.Count == 0 && !programs) return;
            var targets = Verbs.Where(v => ids.Contains(v.Id)).SelectMany(v => v.Targets).ToList(); if (programs) targets.Add(Bg);
            foreach (string t in targets.Distinct())
            {
                using (var k = Hive.CreateSubKey(Path(t)))
                {
                    k.SetValue("MUIVerb", "GigaTech"); k.SetValue("Icon", "\"" + exe + "\""); k.SetValue("SubCommands", "");
                    if (programs && t == Bg) AddPrograms(k, exe);
                    int i = 0;
                    foreach (var v in Verbs)
                    {
                        i++; if (!ids.Contains(v.Id) || Array.IndexOf(v.Targets, t) < 0) continue;
                        using (var s = k.CreateSubKey(string.Format(@"shell\{0:00}_{1}", i, v.Id)))
                        {
                            s.SetValue("MUIVerb", v.Label);
                            string ico; if (Icons.TryGetValue(v.Id, out ico)) s.SetValue("Icon", ico);
                            using (var c = s.CreateSubKey("command")) c.SetValue("", "\"" + exe + "\" --ctx " + v.Id + " \"" + (t == Bg ? "%V" : "%1") + "\"");
                        }
                    }
                }
            }
        }
    }

    // ---- lo que hace cada entrada cuando se elige en el menu
    static class CtxActions
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeleteFileW(string path);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int evt, int flags, IntPtr a, IntPtr b);
        const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public static void Handle(string[] args)
        {
            string id = args[1], path = args.Length > 2 ? args[2] : "";
            switch (id)
            {
                case "hidden": ToggleAdv("Hidden", 1, 2); return;                 // 1 = mostrar, 2 = ocultar
                case "fileext": ToggleAdv("HideFileExt", 0, 1); return;           // 0 = mostrar extensiones, 1 = ocultarlas
                case "explorer": ExplorerTools.Restart(delegate (string s) { }); return;
                case "cmd": StartHere("cmd.exe", "/k", path); return;
                case "ps": StartHere("powershell.exe", "-NoExit", path); return;
            }
            // Acciones con archivos: Windows lanza un proceso por cada elemento elegido; el primero junta a todos y actua una sola vez
            string[] paths = Collect(id, path); if (paths == null) return;
            switch (id)
            {
                case "takeown": TakeOwn(paths); break;
                case "unblock": Unblock(paths); break;
                case "hash": Application.Run(new ReportForm("Hash de archivos", "MD5, SHA-1 y SHA-256 de lo elegido", delegate { return HashItems(paths); }, 860, 560)); break;
                case "copyto": CopyMove(paths, false); break;
                case "moveto": CopyMove(paths, true); break;
                case "rename": if (paths.Length > 0) LongOps.RenameUI(paths[0]); break;
                case "delete": LongOps.DeleteUI(paths); break;
            }
        }

        static string[] Collect(string id, string path)
        {
            string list = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gt_ctx_" + id + ".lst");
            for (int i = 0; i < 20; i++) { try { File.AppendAllText(list, path + "\n", Encoding.UTF8); break; } catch (IOException) { Thread.Sleep(50); } }
            bool leader;
            using (var m = new Mutex(true, "GigaTech_ctx_" + id, out leader))
            {
                if (!leader) return null;
                Thread.Sleep(900);
                var res = new List<string>();
                try { foreach (string s in File.ReadAllLines(list, Encoding.UTF8)) if (s.Trim().Length > 0 && !res.Contains(s.Trim())) res.Add(s.Trim()); File.Delete(list); } catch { }
                return res.ToArray();
            }
        }

        static void StartHere(string exe, string flag, string path)
        {
            string dir = path.Trim('"'); if (File.Exists(dir)) dir = System.IO.Path.GetDirectoryName(dir);
            try { Process.Start(new ProcessStartInfo(exe, flag) { WorkingDirectory = dir, UseShellExecute = true }); } catch (Exception ex) { GigaBox.Show(ex.Message, "GigaTech"); }
        }

        static void ToggleAdv(string name, int on, int off)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Adv))
            {
                int v = Convert.ToInt32(k.GetValue(name, name == "Hidden" ? 2 : 1));
                k.SetValue(name, v == on ? off : on, RegistryValueKind.DWord);
            }
            IntPtr r; SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ShellState", 2, 3000, out r);     // WM_SETTINGCHANGE
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);                                               // SHCNE_ASSOCCHANGED
        }

        static void TakeOwn(string[] paths)
        {
            int ok = 0; var fails = new List<string>();
            foreach (string p in paths)
            {
                bool dir = Directory.Exists(p); var log = new StringBuilder();
                // Administradores (SID fijo, sirve en cualquier idioma): propietario y control total, con todo lo que contiene
                int a = Sys.Run("icacls.exe", "\"" + p + "\" /setowner \"*S-1-5-32-544\"" + (dir ? " /t" : "") + " /c /q", delegate (string s) { log.AppendLine(s); }, 600000, false);
                int b = Sys.Run("icacls.exe", "\"" + p + "\" /grant \"*S-1-5-32-544:" + (dir ? "(OI)(CI)F" : "F") + "\"" + (dir ? " /t" : "") + " /c /q", delegate (string s) { log.AppendLine(s); }, 600000, false);
                if (a == 0 && b == 0) ok++; else fails.Add(System.IO.Path.GetFileName(p.TrimEnd('\\')) + ": " + log.ToString().Trim().Split('\n').FirstOrDefault());
            }
            GigaBox.Show(ok + " de " + paths.Length + " elementos: ahora los administradores son propietarios y tienen control total." + (fails.Count > 0 ? "\n\nProblemas:\n" + string.Join("\n", fails.Take(5).ToArray()) : ""), "Tomar propiedad · GigaTech");
        }

        static void Unblock(string[] paths)
        {
            int n = 0;
            foreach (string p in paths)
            {
                var files = new List<string>();
                if (Directory.Exists(p)) { try { files.AddRange(Directory.EnumerateFiles(p, "*", System.IO.SearchOption.AllDirectories)); } catch { } } else files.Add(p);
                foreach (string f in files) if (DeleteFileW(f + ":Zone.Identifier")) n++;      // el "candado" de los archivos descargados
            }
            GigaBox.Show(n == 0 ? "Ninguno de los archivos tenía la marca de Internet." : n + " archivos desbloqueados.", "Desbloquear · GigaTech");
        }

        static List<Item> HashItems(string[] paths)
        {
            var r = new List<Item>();
            foreach (string p in paths)
            {
                string name = System.IO.Path.GetFileName(p);
                if (!File.Exists(p)) { r.Add(new Item(name == "" ? p : name, "Aviso", "no es un archivo (los hash son solo de archivos)")); continue; }
                try
                {
                    using (var md5 = MD5.Create()) using (var sha1 = SHA1.Create()) using (var sha256 = SHA256.Create()) using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        byte[] buf = new byte[1 << 20]; int n;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0) { md5.TransformBlock(buf, 0, n, null, 0); sha1.TransformBlock(buf, 0, n, null, 0); sha256.TransformBlock(buf, 0, n, null, 0); }
                        md5.TransformFinalBlock(buf, 0, 0); sha1.TransformFinalBlock(buf, 0, 0); sha256.TransformFinalBlock(buf, 0, 0);
                        r.Add(new Item(name, "Ruta", p)); r.Add(new Item(name, "Tamaño", Sys.Fmt(fs.Length)));
                        r.Add(new Item(name, "MD5", Hex(md5.Hash))); r.Add(new Item(name, "SHA-1", Hex(sha1.Hash))); r.Add(new Item(name, "SHA-256", Hex(sha256.Hash)));
                    }
                }
                catch (Exception ex) { r.Add(new Item(name, "Error", ex.Message)); }
            }
            return r;
        }
        static string Hex(byte[] b) { var sb = new StringBuilder(); foreach (byte x in b) sb.Append(x.ToString("X2")); return sb.ToString(); }

        // Copia o mueve con los cuadros de progreso y de conflicto de Windows
        static void CopyMove(string[] paths, bool move)
        {
            string dest;
            using (var d = new FolderBrowserDialog { Description = (move ? "Mover" : "Copiar") + " " + paths.Length + (paths.Length == 1 ? " elemento a…" : " elementos a…") })
            {
                if (d.ShowDialog() != DialogResult.OK) return; dest = d.SelectedPath;
            }
            // si algo pasa de 260 caracteres (en el origen o como quedaría en el destino), los cuadros de Windows fallan: va el motor propio
            if (LongOps.NeedsLong(paths, dest)) { LongOps.CopyMoveUI(paths, dest, move); return; }
            foreach (string p in paths)
            {
                try
                {
                    string target = System.IO.Path.Combine(dest, System.IO.Path.GetFileName(p.TrimEnd('\\')));
                    if (Directory.Exists(p)) { if (move) FileSystem.MoveDirectory(p, target, UIOption.AllDialogs); else FileSystem.CopyDirectory(p, target, UIOption.AllDialogs); }
                    else if (File.Exists(p)) { if (move) FileSystem.MoveFile(p, target, UIOption.AllDialogs); else FileSystem.CopyFile(p, target, UIOption.AllDialogs); }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { GigaBox.Show(ex.Message, "GigaTech"); }
            }
        }
    }

    // ---- menu propio con TODAS las herramientas (el del registro de Windows se corta a 16 entradas)
    static class ToolPopup
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, int n);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        // "imageres.dll,104" -> imagen de 16 px
        static Image Ico(string spec)
        {
            try
            {
                if (spec == null) return null;
                int i = spec.LastIndexOf(','); string file = i > 0 ? spec.Substring(0, i) : spec; int idx = 0; if (i > 0) int.TryParse(spec.Substring(i + 1), out idx);
                var small = new IntPtr[1];
                if (ExtractIconEx(file.Trim('"'), idx, null, small, 1) > 0 && small[0] != IntPtr.Zero)
                {
                    try { using (var ic = Icon.FromHandle(small[0])) return ic.ToBitmap(); } finally { DestroyIcon(small[0]); }
                }
            }
            catch { }
            return null;
        }

        public static void Show()
        {
            var host = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), Size = new Size(1, 1) };
            var m = new ContextMenuStrip { Font = new Font("Segoe UI", 9.5f), ShowImageMargin = true };
            foreach (string tab in Catalog.Tabs)
            {
                var items = Catalog.All.Where(x => x.Tab == tab && (x.Available || x.Make != null)).ToList(); if (items.Count == 0) continue;
                string ti; CtxMenu.TabIcons.TryGetValue(tab, out ti);
                var cat = new ToolStripMenuItem(tab, Ico(ti));
                foreach (var t in items)
                {
                    string ic; if (!CtxMenu.ToolIcons.TryGetValue(t.Id, out ic)) ic = ti;
                    var id = t.Id; var it = new ToolStripMenuItem(t.Name, Ico(ic)) { ToolTipText = t.Desc };
                    it.Click += delegate { try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--run " + id) { UseShellExecute = true }); } catch { } };
                    cat.DropDownItems.Add(it);
                }
                m.Items.Add(cat);
            }
            m.Items.Add(new ToolStripSeparator());
            var open = new ToolStripMenuItem("Abrir la Caja de Herramientas…", Ico("\"" + Application.ExecutablePath + "\",0"));
            open.Click += delegate { try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--portable") { UseShellExecute = true }); } catch { } };
            m.Items.Add(open);
            var pos = Control.MousePosition;
            // se cierra el proceso un instante despues de cerrarse el menu (para que alcance a lanzar la herramienta elegida)
            m.Closed += delegate { var t = new System.Windows.Forms.Timer { Interval = 400 }; t.Tick += delegate { Application.Exit(); }; t.Start(); };
            host.Shown += delegate { host.Activate(); m.Show(pos); };
            Application.Run(host);
        }
    }

    // ---- ventana para elegir que entradas aparecen en el menu
    class CtxMenuForm : ToolBase
    {
        CardList list; SummaryStrip strip; Label st; CheckBox chkProg;

        public CtxMenuForm() : base("Menú del clic derecho", "Agrega acciones útiles al menú de archivos, carpetas y escritorio", 1180, 720)
        {
            string note = "Marca las acciones que quieres y pulsa «Aplicar». Aparecen en un submenú «GigaTech» al hacer clic derecho sobre archivos, carpetas, discos o el fondo de una carpeta.\n" +
                          "En Windows 11 busca el menú en «Mostrar más opciones» (o pulsa Shift + clic derecho).";
            strip = new SummaryStrip(Sc); strip.Height = Sc(88); strip.Set("0", "acciones marcadas", note, Brand.Green);
            list = new CardList(Sc) { MinCardWidth = 340 };
            var host = new Panel { Dock = DockStyle.Fill }; host.Controls.Add(list);
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            var bApply = Btn("Aplicar", true, 110); var bAll = Btn("Marcar todo", false, 120); var bClear = Btn("Quitar el menú", false, 140);
            int x = Sc(12); foreach (var b in new[] { bApply, bAll, bClear }) { b.Location = new Point(x, Sc(9)); x += b.Width + Sc(8); bar.Controls.Add(b); }
            chkProg = new CheckBox { Text = "Incluir las herramientas de la Caja por categorías (en el fondo de carpeta y el escritorio)", AutoSize = false, Size = new Size(Sc(330), Sc(36)), Location = new Point(x + Sc(8), Sc(6)), Checked = CtxMenu.ProgramsOn() || CtxMenu.Installed().Count == 0 };
            bar.Controls.Add(chkProg);
            Compose(host, st, bar, strip);
            Reload();
            bAll.Click += delegate { bool any = list.Checked.Any(); foreach (var c in list.Cards) c.Checked = !any; bAll.Text = any ? "Marcar todo" : "Desmarcar todo"; };
            bApply.Click += delegate
            {
                try
                {
                    var ids = new HashSet<string>(list.Checked.Select(c => ((CtxVerb)c.Data).Id));
                    bool prog = chkProg.Checked, nada = ids.Count == 0 && !prog;
                    string exe = nada ? Application.ExecutablePath : CtxMenu.EnsureInstalled();
                    CtxMenu.Apply(ids, exe, prog);
                    st.Text = nada ? "Menú quitado." : "Listo: un solo submenú «GigaTech» con " + ids.Count + " acciones" + (prog ? " y las herramientas por categorías" : "") + ". Caja quedó instalada en " + exe + " (puedes mover o borrar este .exe).";
                }
                catch (Exception ex) { st.Text = "Error: " + ex.Message; }
            };
            bClear.Click += delegate { try { CtxMenu.Disable(); Reload(); st.Text = "Menú quitado."; } catch (Exception ex) { st.Text = "Error: " + ex.Message; } };
        }

        void Reload()
        {
            var inst = CtxMenu.Installed(); list.SuspendLayout(); list.Clear();
            foreach (var v in CtxMenu.Verbs)
            {
                string where = string.Join(", ", v.Targets.Select(t => t == "*" ? "archivos" : t == "Directory" ? "carpetas" : t == "Drive" ? "discos" : "fondo de carpeta").ToArray());
                var c = list.Add(v.Label, "aparece en: " + where, "", v, inst.Contains(v.Id));
                if (inst.Contains(v.Id)) c.SetBadge("Instalada", 1);
                c.CheckedChanged += delegate { Count(); };
            }
            list.ResumeLayout(); list.Fit(); Count();
        }

        void Count()
        {
            int n = list.Checked.Count();
            strip.Set(n.ToString(), n == 1 ? "acción marcada" : "acciones marcadas", "Marca las acciones que quieres y pulsa «Aplicar». Aparecen en un submenú «GigaTech» al hacer clic derecho. En Windows 11 busca el menú en «Mostrar más opciones» (Shift + clic derecho).", n > 0 ? Brand.Green : Brand.Muted);
        }
    }
}
