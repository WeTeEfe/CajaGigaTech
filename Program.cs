extern alias WPF;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    class Tool
    {
        public string Id, Name, Desc, Tab, Exe;          // Exe = programa externo (si no es modulo interno)
        public Func<Form> Make;                           // modulo interno
        public Tool(string id, string tab, string name, string desc, Func<Form> make, string exe = null) { Id = id; Tab = tab; Name = name; Desc = desc; Make = make; Exe = exe; }

        public string FindExe()
        {
            if (Exe == null) return null;
            foreach (string d in new[] { AppDomain.CurrentDomain.BaseDirectory, @"C:\Users\Win10\Desktop\Release" })
            { string p = Path.Combine(d, Exe); if (File.Exists(p)) return p; }
            return null;
        }
        public bool Available { get { return Make != null || FindExe() != null; } }
    }

    // Única fuente de la versión: súbela aquí en cada entrega (y anótala en CAMBIOS.md y en el commit/tag de git)
    static class AppInfo
    {
        public const string Version = "1.35.0";

        public static void About(IWin32Window owner)
        {
            string exe = Application.ExecutablePath; string fecha = "";
            try { fecha = File.GetLastWriteTime(exe).ToString("dd/MM/yyyy HH:mm"); } catch { }
            int r = GigaBox.Caja(owner, "Acerca de · v" + Version, "Caja de Herramientas · GigaTech",
                "Programa portable de soporte técnico.\n\n" +
                "Compilada:  " + fecha + "\n" +
                "Ejecutándose desde:  " + exe + "\n" +
                "Windows:  " + Environment.OSVersion.Version + (Environment.Is64BitOperatingSystem ? " (64 bits)" : " (32 bits)") + "\n\n© GigaTech",
                "Versión " + Version, new[] { "Cerrar", "Novedades", "Buscar actualizaciones" }, 0, 0, false, null);
            if (r == 1) Cambios.Mostrar(owner);
            if (r == 2) { var f = owner as Form; if (f == null && owner != null) f = Control.FromHandle(owner.Handle) as Form; if (f != null) Actualizador.Buscar(f.FindForm(), true); }
        }
    }

    static class Catalog
    {
        public static readonly string[] Tabs = { "Perfiles", "Sistema", "Discos", "Programas", "Reparación", "Respaldos", "Seguridad", "Red", "Rendimiento", "Utilidades" };
        public static List<Tool> All = new List<Tool> {
            // ---- Perfiles
            new Tool("profiles", "Perfiles", "Perfiles de configuración", "Marca qué instalar y ajustar, guárdalo como perfil (p. ej. equipo recién formateado) y repítelo en cada equipo", delegate { return new ProfilesForm(); }),
            // ---- Sistema
            new Tool("hw", "Sistema", "Info de Hardware", "Placa, BIOS, RAM, canal y VT-x", delegate { return new HardwareForm(); }),
            new Tool("report", "Sistema", "Informe completo del equipo", "Hardware, discos, red y programas en un solo informe", delegate { return new ReportForm("Informe completo", "Hardware, discos, red y programas del equipo", FullReport.Run, 780, 640); }),
            new Tool("licenses", "Sistema", "Licencias y claves", "Windows y Office: estado y claves", delegate { return new ReportForm("Licencias y claves", "Estado de activación y claves de Windows y Office", LicenseCheck.Run, 780, 540); }),
            new Tool("win11", "Sistema", "Compatibilidad con Windows 11", "TPM, Secure Boot, UEFI, CPU, RAM y disco", delegate { return new ReportForm("Compatibilidad con Windows 11", "Comprueba si el equipo puede pasar a Windows 11", Win11Check.Run, 900, 640, Win11Check.Verdict); }),
            new Tool("bsod", "Sistema", "Pantallazos azules", "Qué código falló, cuándo y qué hacer", delegate { return new ReportForm("Pantallazos azules", "Historial de pantallazos azules y apagados inesperados", Bsod.Run, 860, 640); }),
            new Tool("diag", "Sistema", "Recolectar Diagnóstico", "Informe del equipo para soporte", delegate { return new DiagForm(); }),
            new Tool("identity", "Sistema", "Identidad del equipo", "Nombre del equipo, grupo, nombre e imagen de usuario, fabricante y logo", delegate { return new IdentityForm(); }),
            new Tool("sensors", "Sistema", "Temperaturas y pila", "Procesador, gráfica, ventiladores, pila y batería, en vivo", delegate { return new SensorForm(); }),
            // ---- Discos
            new Tool("search", "Discos", "Buscador de archivos", "Búsqueda instantánea con vista previa", delegate { return new FileSearchForm(); }),
            new Tool("space", "Discos", "Mapa de espacio", "Qué carpetas ocupan más (bloques)", delegate { return new SpaceForm(); }),
            new Tool("diskhealth", "Discos", "Salud de disco", "SMART, temperatura y desgaste", delegate { return new DiskHealthForm(); }),
            new Tool("cleaner", "Discos", "Limpiador de Windows", "Temporales, cachés, papelera y registros", delegate { return new CleanerForm(); }),
            // ---- Programas
            new Tool("postformat", "Programas", "Kit post-formateo", "Instala programas básicos en lote (internet o caché)", delegate { return new PostFormatForm(); }),
            new Tool("assoc", "Programas", "Programas predeterminados", "Que fotos, videos, música y comprimidos abran con el programa correcto", delegate { return new AssocForm(); }),
            new Tool("cacheupd", "Programas", "Actualizar caché del Kit", "Descarga los instaladores del Kit para usar sin internet", delegate { return new CacheUpdaterForm(); }),
            new Tool("uninstall", "Programas", "Desinstalar programas", "Lista completa, normal o silenciosa", delegate { return new UninstallForm(); }),
            new Tool("insttrack", "Programas", "Instalar con rastreo", "Anota todo lo que instala un programa para quitarlo sin restos", delegate { return new TrackerForm(); }),
            new Tool("office", "Programas", "Desinstalador de Office", "Quita Office y sus restos (C2R y MSI)", delegate { return new OfficeForm(); }),
            new Tool("startup", "Programas", "Programas de inicio", "Qué arranca con Windows, activar o quitar", delegate { return new StartupForm(); }),
            new Tool("bloat", "Programas", "Quitar bloatware", "Desinstala apps de fábrica de la Store", delegate { return new BloatForm(); }),
            new Tool("store", "Programas", "Microsoft Store", "Reinstala o repara la Store y sus componentes", delegate { return new StoreForm(); }),
            new Tool("autodesk", "Programas", "Limpiador de Autodesk", "Quita AutoCAD y todo Autodesk con sus restos", delegate { return new AutodeskForm(); }),
            // ---- Reparación
            new Tool("winrepair", "Reparación", "Reparar Windows", "SFC, DISM, chkdsk y Windows Update", delegate { return new WinRepairForm(); }),
            new Tool("drvclean", "Reparación", "Limpiador de drivers", "Quita versiones antiguas de drivers y dispositivos fantasma", delegate { return new DrvCleanForm(); }),
            new Tool("wupdate", "Reparación", "Control de Windows Update", "Pospone las actualizaciones meses o años", delegate { return new UpdateControlForm(); }),
            new Tool("explorer", "Reparación", "Reparar Explorer e íconos", "Reinicia el escritorio y limpia cachés", delegate { return new ExplorerFixForm(); }),
            new Tool("printfix", "Reparación", "Reparador de impresión", "Cola atascada, spooler y errores comunes", delegate { return new PrinterFixForm(); }),
            // ---- Respaldos
            new Tool("backup", "Respaldos", "Respaldo de datos del cliente", "Copia y restaura escritorio, documentos y navegadores", delegate { return new BackupForm(); }),
            new Tool("drivers", "Respaldos", "Drivers", "Respalda y restaura los drivers del equipo", delegate { return new DriversForm(); }),
            new Tool("printers", "Respaldos", "Respaldo de Impresoras", "Copia y restaura impresoras", delegate { Scripts.LaunchPrinters(); return null; }),     // ventana propia (script incluido)
            new Tool("restore", "Respaldos", "Restauración y registro", "Punto de restauración y respaldo del registro", delegate { return new RestoreForm(); }),
            // ---- Seguridad
            new Tool("security", "Seguridad", "Defender, UAC y Firewall", "Ver y cambiar las protecciones de Windows", delegate { return new SecurityForm(); }),
            new Tool("accounts", "Seguridad", "Cuentas locales", "Activar, contraseñas, permisos, cambiar nombre y cuentas nuevas", delegate { return new AccountsForm(); }),
            new Tool("usbfix", "Seguridad", "Recuperar USB", "Quita el virus de accesos directos y devuelve los archivos ocultos", delegate { return new UsbFixForm(); }),
            new Tool("hosts", "Seguridad", "Editor de hosts", "Redirige o bloquea nombres de sitios", delegate { return new HostsForm(); }),
            // ---- Red
            new Tool("lan", "Red", "Escáner de LAN", "Equipos de la red y qué son: PC, impresora, cámara, teléfono, TV…", delegate { return new LanScanForm(); }),
            new Tool("ipcfg", "Red", "Cambiar IP", "IP fija o automática, IP libre, conflictos y buscar el router", delegate { return new IpForm(); }),
            new Tool("dns", "Red", "Cambiador de DNS", "Cambia y mide servidores DNS", delegate { return new DnsForm(); }),
            new Tool("wifi", "Red", "Claves Wi-Fi", "Redes guardadas y sus contraseñas", delegate { return new WifiForm(); }),
            new Tool("netfix", "Red", "Reparar red", "Diagnóstico y restablecimiento de la red", delegate { return new NetRepairForm(); }),
            new Tool("cgnat", "Red", "Detector de CGNAT", "Comprueba si el proveedor comparte tu IP pública y si se pueden abrir puertos", delegate { return new CgnatForm(); }),
            new Tool("mac", "Red", "Cambiador de MAC", "Cambia la dirección MAC de un adaptador y verifica el cambio", delegate { return new MacForm(); }),
            // ---- Rendimiento
            new Tool("optimize", "Rendimiento", "Optimizar Windows", "Las optimizaciones del Windows personalizado de GigaTech, con deshacer", delegate { return new OptimizarForm(); }),
            new Tool("tweaks", "Rendimiento", "Ajustes rápidos", "Energía, hibernación, núcleos, efectos y rutas largas", delegate { return new TweaksForm(); }),
            new Tool("cpulimit", "Rendimiento", "Límite de CPU", "Mide si el calor o un cargador débil limitan la velocidad", delegate { return new CpuLimitForm(); }),
            new Tool("nosleep", "Rendimiento", "Sin Suspensión", "Para LDPlayer: evita que el equipo se duerma mientras esté abierto", delegate { return new NoSleepForm(); }),
            // ---- Utilidades
            new Tool("quick", "Utilidades", "Herramientas de Windows", "Accesos rápidos y acciones de un clic", delegate { return new QuickToolsForm(); }),
            new Tool("ctxmenu", "Utilidades", "Menú del clic derecho", "CMD admin, tomar propiedad, hash y más", delegate { return new CtxMenuForm(); }),
            new Tool("notes", "Utilidades", "Notas", "Bloc de notas con guardado automático", delegate { return new NotesForm(); }),
        };
        public static Tool Find(string id) { return All.FirstOrDefault(t => t.Id == id); }

        public static void Open(Tool t, bool blocking)
        {
            Recent.Add(t.Id);
            if (t.Make != null)
            {
                var f = t.Make();
                if (f == null) return;               // herramienta que abre su propia ventana (Respaldo de Impresoras)
                try { var wi = WinIcon.For(t.Id, t.Tab, Launcher.Glyph(t.Id)); if (wi != null) f.Icon = wi; } catch { }
                if (blocking) { f.Shown += delegate { UiWatch.Start(f); }; Application.Run(f); } else f.Show();
                return;
            }
            string p = t.FindExe();
            if (p == null) { GigaBox.Show("No se encontró " + t.Exe + "\nColócalo junto a la Caja o en Release.", "GigaTech"); return; }
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(p) }); } catch (Exception ex) { GigaBox.Show(ex.Message); }
        }
    }

    // Últimas herramientas abiertas (desde «Todas», las tarjetas o el clic derecho), la más reciente primero
    static class Recent
    {
        const int Max = 8;
        static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GigaTech", "recientes.txt"); } }

        public static List<Tool> Load()
        {
            try { if (File.Exists(FilePath)) return File.ReadAllLines(FilePath).Select(Catalog.Find).Where(t => t != null).Distinct().Take(Max).ToList(); }
            catch { }
            return new List<Tool>();
        }

        public static void Add(string id)
        {
            try
            {
                var ids = new List<string> { id }; ids.AddRange(Load().Select(t => t.Id).Where(x => x != id));
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, ids.Take(Max).ToArray());
            }
            catch { }   // sin permiso o disco lleno: no es motivo para no abrir la herramienta
            UpdateJumpList();
        }

        // Clic derecho en el botón de la Caja en la barra de tareas: las últimas herramientas (abren con --run <id>)
        public static void UpdateJumpList()
        {
            try { ApplyJumpList(); } catch { }   // sin WPF o sin barra de tareas: no pasa nada
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void ApplyJumpList()
        {
            var jl = new WPF::System.Windows.Shell.JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            string exe = Application.ExecutablePath;
            foreach (var t in Load())
                jl.JumpItems.Add(new WPF::System.Windows.Shell.JumpTask
                {
                    Title = t.Name, Description = t.Desc, Arguments = "--run " + t.Id, ApplicationPath = exe,
                    IconResourcePath = exe, IconResourceIndex = 0, CustomCategory = "Herramientas recientes",
                });
            jl.Apply();
        }
    }

    // Menu Shift + clic derecho en el escritorio / fondo de carpeta (HKLM\Software\Classes\Directory\Background)
    static class ShellMenu
    {
        // Las herramientas por categorias viven dentro del MISMO submenu «GigaTech» que las acciones (ver CtxMenu)
        public static bool Enabled() { return CtxMenu.ProgramsOn(); }
        public static void Enable()
        {
            Installer.Install();                 // el menu apunta siempre a la copia fija de Program Files
            CtxMenu.Apply(CtxMenu.Installed(), Installer.Exe, true);
        }
        public static void Disable()
        {
            try { CtxMenu.Apply(CtxMenu.Installed(), Application.ExecutablePath, false); } catch { }
        }
    }

    class Launcher : Form
    {
        float k; int Sc(int v) { return (int)Math.Round(v * k); }
        Button bMenu; Label st;

        public Launcher()
        {
            k = DeviceDpi / 96f;
            Text = "Caja de Herramientas · GigaTech";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Sc(1160), Sc(640)); MinimumSize = new Size(Sc(560), Sc(540));
            BackColor = Brand.Bg; Font = Brand.Body(9f);

            var head = Brand.Header("Caja de Herramientas", "Soporte técnico · GigaTech", Sc);
            // categorias en una columna a la izquierda; la activa se ilumina y a la derecha salen sus herramientas
            var content = new Panel { Dock = DockStyle.Fill, BackColor = Brand.Panel, Padding = new Padding(Sc(4)) };
            var side = new FlowLayoutPanel { Dock = DockStyle.Left, Width = Sc(190), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(10), Sc(12), Sc(6), Sc(8)) };
            var panels = new Dictionary<string, Control>(); var cats = new Dictionary<string, Label>();
            string current = null;
            Color idle = Brand.Bg, hover = Color.FromArgb(226, 240, 226);
            Action<string> show = delegate (string tn)
            {
                current = tn;
                foreach (var kv in cats) { bool on = kv.Key == tn; kv.Value.BackColor = on ? Brand.Primary : idle; kv.Value.ForeColor = on ? Color.White : Brand.Dark; }
                content.Controls.Clear(); content.Controls.Add(panels[tn]);
                var all = panels[tn] as AllToolsView; if (all != null) all.FocusSearch();
            };
            // «Todas» (arriba): todas las herramientas en un árbol con buscador; después, una entrada por categoría
            foreach (string tn in new[] { AllTab }.Concat(Catalog.Tabs))
            {
                if (tn == AllTab) panels[tn] = new AllToolsView(Sc);
                else
                {
                    var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(Sc(10)), AutoScroll = true, BackColor = Brand.Panel };
                    foreach (var t in Catalog.All.Where(x => x.Tab == tn)) fl.Controls.Add(Tile(t));
                    panels[tn] = fl;
                }
                string name = tn;
                var b = new Label { Text = tn, AutoSize = false, Size = new Size(Sc(172), Sc(40)), Margin = new Padding(0, Sc(2), 0, tn == AllTab ? Sc(12) : Sc(2)), Font = Brand.Sub(10.5f), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Sc(44), 0, 0, 0), BackColor = idle, ForeColor = Brand.Dark, Cursor = Cursors.Hand };
                b.Paint += delegate (object s, PaintEventArgs e)
                {
                    bool on = current == name;
                    TextRenderer.DrawText(e.Graphics, TabGlyph(name), tabFont, new Rectangle(Sc(10), 0, Sc(28), b.Height), on ? Color.White : Brand.Green, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                };
                b.Click += delegate { show(name); };
                b.MouseEnter += delegate { if (current != name) b.BackColor = hover; };
                b.MouseLeave += delegate { if (current != name) b.BackColor = idle; };
                cats[tn] = b; side.Controls.Add(b);
            }
            show(AllTab);     // abre en «Todas»: todo a la vista y el cursor ya en el buscador
            Shown += delegate { var a = panels[AllTab] as AllToolsView; if (current == AllTab && a != null) a.FocusSearch(); };
            KeyPreview = true;     // Ctrl+F: ir a «Todas» y escribir para buscar
            KeyDown += delegate (object s, KeyEventArgs e) { if (e.Control && e.KeyCode == Keys.F) { show(AllTab); e.SuppressKeyPress = true; } };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bMenu = new Button { Size = new Size(Sc(260), Sc(30)), Location = new Point(Sc(12), Sc(9)) }; Brand.StyleButton(bMenu, false);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(284), Sc(16)) };
            bar.Controls.Add(bMenu); bar.Controls.Add(st);
            var bInst = new Button { Size = new Size(Sc(190), Sc(30)) }; Brand.StyleButton(bInst, false);
            bar.Resize += delegate { bInst.Location = new Point(bar.ClientSize.Width - bInst.Width - Sc(12), Sc(9)); };
            bInst.Text = Installer.RunningInstalled ? "Desinstalar de este equipo" : (!Installer.IsInstalled ? "Instalar en este equipo" : Installer.Compare() > 0 ? "Actualizar instalación (" + Installer.Txt(Installer.InstalledVersion) + ")" : "Reinstalar en este equipo");
            bInst.Click += delegate
            {
                bool close = Installer.RunningInstalled ? Installer.DoUninstall(this) : Installer.DoInstall(this);
                if (close) Close();
            };
            bar.Controls.Add(bInst);
            bMenu.Click += delegate { Toggle(); };
            Controls.Add(content); Controls.Add(side); Controls.Add(bar); Controls.Add(head);
            RefreshMenuButton();
        }

        Control Tile(Tool t)
        {
            var p = new Panel { Size = new Size(Sc(236), Sc(104)), Margin = new Padding(Sc(6)), BackColor = Color.FromArgb(246, 248, 246), Cursor = Cursors.Hand };
            bool ok = t.Available;
            // el nombre puede ocupar 2 lineas (no se corta); la descripcion va debajo
            var ic = new Label { Text = Glyph(t.Id), Font = new Font("Segoe MDL2 Assets", 20f, GraphicsUnit.Point), ForeColor = ok ? Brand.Green : Color.Silver, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(Sc(10), Sc(8)), Size = new Size(Sc(40), Sc(40)) };
            var n = new Label { Text = t.Name, Font = Brand.Sub(10.5f), ForeColor = ok ? Brand.Dark : Brand.Muted, AutoSize = false, Location = new Point(Sc(54), Sc(8)), Size = new Size(Sc(174), Sc(40)), TextAlign = ContentAlignment.MiddleLeft };
            var d = new Label { Text = ok ? t.Desc : "No encontrado (" + t.Exe + ")", Font = Brand.Body(8f), ForeColor = Brand.Muted, AutoSize = false, Location = new Point(Sc(12), Sc(52)), Size = new Size(Sc(216), Sc(46)) };
            var bar = new Panel { Dock = DockStyle.Left, Width = Sc(4), BackColor = ok ? Brand.Green : Color.Silver };
            p.Controls.Add(ic); p.Controls.Add(n); p.Controls.Add(d); p.Controls.Add(bar);
            EventHandler go = delegate { Catalog.Open(t, false); };
            foreach (Control c in new Control[] { p, ic, n, d }) { c.Click += go; c.Cursor = Cursors.Hand; }
            Action<bool> hov = delegate (bool on) { p.BackColor = on ? Color.FromArgb(226, 240, 226) : Color.FromArgb(246, 248, 246); };
            foreach (Control c in new Control[] { p, ic, n, d }) { c.MouseEnter += delegate { hov(true); }; c.MouseLeave += delegate { hov(false); }; }
            return p;
        }

        public const string AllTab = "Todas";
        readonly Font tabFont = new Font("Segoe MDL2 Assets", 14f, GraphicsUnit.Point);
        internal static string TabGlyph(string tab)
        {
            switch (tab)
            {
                case AllTab: return "";

                case "Perfiles": return "";
                case "Sistema": return "";     case "Discos": return "";      case "Programas": return "";
                case "Reparación": return "";  case "Respaldos": return "";   case "Seguridad": return "";
                case "Red": return "";         case "Rendimiento": return ""; default: return "";
            }
        }

        // Iconos de las tarjetas: glifos de la fuente Segoe MDL2 Assets (incluida en Windows 10/11, no pesa en el .exe)
        internal static string Glyph(string id)
        {
            string c;
            switch (id)
            {
                case "profiles": c = ""; break;
                case "hw": c = ""; break;        case "report": c = ""; break;     case "licenses": c = ""; break;
                case "win11": c = ""; break;     case "diag": c = ""; break;
                case "search": c = ""; break;    case "space": c = ""; break;     case "diskhealth": c = ""; break;
                case "backup": c = ""; break;
                case "office": c = ""; break;    case "uninstall": c = ""; break;  case "startup": c = ""; break;
                case "cleaner": c = ""; break;   case "printfix": c = ""; break;   case "winrepair": c = ""; break;
                case "wupdate": c = ""; break;   case "postformat": c = ""; break; case "printers": c = ""; break;
                case "autodesk": c = ""; break;
                case "lan": c = ""; break;       case "dns": c = ""; break;        case "wifi": c = ""; break;
                case "netfix": c = ""; break;    case "mac": c = ""; break;
                case "tweaks": c = ""; break;    case "nosleep": c = ""; break;
                case "quick": c = ""; break;     case "notes": c = ""; break;
                default: c = ""; break;
            }
            switch (id)     // herramientas nuevas (los glifos se escriben con \u para no depender de la codificación)
            {
                case "sensors": c = "\uE9CA"; break;
                case "assoc": c = "\uE7AC"; break;
                case "ipcfg": c = "\uE968"; break;
                case "optimize": c = "\uE9F5"; break;
                case "usbfix": c = "\uE88E"; break;
                case "drvclean": c = "\uE74D"; break;
                case "cacheupd": c = ""; break;
                case "identity": c = ""; break;
                case "bsod": c = ""; break;       case "drivers": c = ""; break;      case "restore": c = ""; break;
                case "explorer": c = ""; break;   case "bloat": c = ""; break;        case "security": c = ""; break;
                case "store": c = ""; break;      case "accounts": c = ""; break;        case "cpulimit": c = ""; break;   case "hosts": c = ""; break;        case "ctxmenu": c = ""; break;
            }
            return c;
        }

        void RefreshMenuButton()
        {
            bMenu.Text = ShellMenu.Enabled() ? "Quitar herramientas del clic derecho" : "Poner herramientas en el clic derecho";
        }
        void Toggle()
        {
            try
            {
                if (ShellMenu.Enabled()) { ShellMenu.Disable(); st.Text = "Menú quitado"; }
                else { ShellMenu.Enable(); st.Text = "Listo: clic derecho en el Escritorio, submenú GigaTech"; }
            }
            catch (Exception ex) { st.Text = "Error: " + ex.Message; }
            RefreshMenuButton();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // rutas «\\?\» y largas: el compilador no marca la versión de .NET y por defecto quedaría el modo antiguo
            try { AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false); AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Crash.Install();                                                               // errores no controlados → crasheos-caja.log (UiWatch.cs)
            Cambios.Recurso = "CAMBIOS.md";                                                // GigaBox.cs compartido: nombre, versión y
            Cambios.Configurar("Caja de Herramientas", AppInfo.Version, "CajaGigaTech");   // dónde anota la versión vista
            if (args.Length >= 2 && args[0] == "--run")
            {
                var t = Catalog.Find(args[1]);
                if (t != null) { Catalog.Open(t, t.Make != null); return; }
            }
            if (args.Length >= 1 && args[0] == "--vigilante") { Vigilante.Run(); return; }                 // Sin Suspensión: vigilante oculto de LDPlayer
            if (args.Length >= 1 && args[0] == "--cache") { Application.Run(new CacheUpdaterForm()); return; }  // herramienta de caché del Kit
            if (args.Length >= 1 && args[0] == "--popup") { ToolPopup.Show(); return; }                  // menú propio con todas las herramientas
            if (args.Length >= 2 && args[0] == "--ctx") { CtxActions.Handle(args); return; }          // acciones del menú de clic derecho
            if (args.Length >= 1 && args[0] == "--menu-on") { try { ShellMenu.Enable(); } catch { } return; }
            if (args.Length >= 1 && args[0] == "--menu-off") { try { ShellMenu.Disable(); } catch { } return; }
            if (args.Length >= 1 && args[0] == "--uninstall") { Installer.DoUninstall(null); return; }
            if (args.Length >= 1 && args[0] == "--actualizar") { Actualizador.Aplicar(args); return; }       // el .exe que bajó «Buscar actualizaciones»
            // Una sola Caja (el lanzador): si ya hay una abierta, se le pide que salga al frente y esta copia se cierra.
            // Las llamadas con argumentos de arriba (--run, --ctx, vigilante…) sí pueden convivir: son ventanas sueltas o acciones rápidas.
            // El mutex se toma DESPUÉS del aviso de instalación: ese aviso puede abrir la Caja instalada y esta copia no debe bloquearla.
            const string MutexName = @"Local\CajaGigaTech_Lanzador";
            var showEvent = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, @"Local\CajaGigaTech_Mostrar");
            System.Threading.Mutex probe;
            if (System.Threading.Mutex.TryOpenExisting(MutexName, out probe)) { probe.Dispose(); try { showEvent.Set(); } catch { } return; }
            if (!Installer.RunningInstalled && !(args.Length >= 1 && args[0] == "--portable"))
            {
                using (var d = new InstallPromptForm())
                {
                    d.ShowDialog();
                    if (d.Result == InstallPromptForm.Choice.Install && Installer.DoInstall(null)) return;
                    if (d.Result == InstallPromptForm.Choice.Uninstall && Installer.DoUninstall(null)) return;
                    if (d.Result == InstallPromptForm.Choice.OpenInstalled)
                    {
                        try { Process.Start(new ProcessStartInfo(Installer.Exe) { UseShellExecute = true, WorkingDirectory = Installer.Dir }); return; }
                        catch (Exception ex) { GigaBox.Show("No se pudo abrir la Caja instalada:\n" + ex.Message, "GigaTech"); }
                    }
                }
            }
            bool firstInstance;
            var single = new System.Threading.Mutex(true, MutexName, out firstInstance);
            if (!firstInstance) { try { showEvent.Set(); } catch { } return; }      // otra se abrió mientras se mostraba el aviso
            var lanzador = new Launcher();
            lanzador.Shown += delegate { lanzador.BeginInvoke((Action)delegate { Cambios.AvisarSiCambio(lanzador); }); };   // «se actualizó: esto es lo nuevo» (una vez)
            // otra copia pidió abrirse: traer esta ventana al frente (restaurándola si estaba minimizada)
            var waiter = new System.Threading.Thread(delegate ()
            {
                while (true)
                {
                    try { showEvent.WaitOne(); } catch { return; }
                    try
                    {
                        lanzador.BeginInvoke((Action)delegate
                        {
                            if (lanzador.WindowState == FormWindowState.Minimized) lanzador.WindowState = FormWindowState.Normal;
                            lanzador.Show(); lanzador.TopMost = true; lanzador.Activate(); lanzador.TopMost = false;
                        });
                    }
                    catch { return; }
                }
            }) { IsBackground = true };
            waiter.Start();
            lanzador.Shown += delegate { lanzador.BeginInvoke((Action)Recent.UpdateJumpList); };
            lanzador.Shown += delegate { Actualizador.Iniciar(lanzador); };          // revisa GitHub a los 20 s y cada 6 h (solo la instalada)
            lanzador.Shown += delegate { UiWatch.Start(lanzador); };                  // anota si la ventana deja de responder (congelamientos-caja.log)   // lista del clic derecho en la barra de tareas
            Application.Run(lanzador);
            GC.KeepAlive(single);
        }
    }
}


