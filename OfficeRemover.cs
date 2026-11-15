using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    class OfficeProduct
    {
        public string Name, Publisher, Version, Uninstall, KeyName;
        public bool Hive64;
    }

    class RegTarget
    {
        public RegistryHive Hive; public RegistryView View; public string Path;
        public RegTarget(RegistryHive h, RegistryView v, string p) { Hive = h; View = v; Path = p; }
        public string Label { get { return (Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU") + (View == RegistryView.Registry32 ? "(32) " : " ") + "\\" + Path; } }
        public bool Exists()
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(Hive, View))
                using (var k = b.OpenSubKey(Path)) return k != null;
            }
            catch { return false; }
        }
        public void Delete()
        {
            using (var b = RegistryKey.OpenBaseKey(Hive, View)) b.DeleteSubKeyTree(Path, false);
        }
    }

    // Limpieza de Office Click-to-Run y MSI. Orden y rutas tomados del comportamiento documentado del
    // script oficial de Microsoft (OffScrubC2R); implementacion propia. Nunca toca los datos de Outlook (.pst/.ost).
    static class OfficeCleaner
    {
        static readonly string[] Procs = {
            "winword","excel","powerpnt","outlook","onenote","onenotem","msaccess","mspub","visio","winproj","lync","communicator","groove",
            "msosync","msouc","integratedoffice","integrator","firstrun","perfboost","roamingoffice","officeclicktorun","officeondemand",
            "officec2rclient","appvshnotify","mavinject32","officeclicktorun","ose","ose64","teams","onedrive_office" };

        static string E(string v) { return Environment.ExpandEnvironmentVariables(v); }

        public static List<string> Folders()
        {
            string pf = E("%ProgramFiles%"), pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? pf;
            string pd = E("%ProgramData%"), cpf = E("%CommonProgramFiles%");
            string cpf86 = Environment.GetEnvironmentVariable("CommonProgramFiles(x86)") ?? cpf;
            var l = new List<string>();
            foreach (string root in new[] { pf, pf86 })
            {
                l.Add(root + @"\Microsoft Office 15"); l.Add(root + @"\Microsoft Office 16");
                foreach (string s in new[] { "root", "PackageManifests", "PackageSunrisePolicies", "Office15", "Office16" }) l.Add(root + @"\Microsoft Office\" + s);
                l.Add(root + @"\Microsoft Office\AppXManifest.xml"); l.Add(root + @"\Microsoft Office\FileSystemMetadata.xml");
            }
            l.Add(cpf86 + @"\Microsoft Office 15"); l.Add(cpf86 + @"\Microsoft Office 16");
            l.Add(pd + @"\Microsoft\ClickToRun"); l.Add(cpf + @"\microsoft shared\ClickToRun");
            l.Add(pd + @"\Microsoft\office\FFPackageLocker"); l.Add(pd + @"\Microsoft\office\ClickToRunPackageLocker"); l.Add(pd + @"\Microsoft\office\Heartbeat");
            l.Add(pd + @"\Microsoft\office\FFStatePBLocker");
            // Limpieza profunda (solo se usa cuando se quitan TODOS los productos): carpetas completas de Office
            l.Add(pf + @"\Microsoft Office"); l.Add(pf86 + @"\Microsoft Office"); l.Add(pd + @"\Microsoft\Office");
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<RegTarget> RegKeys(bool keepLicense, bool userConfig)
        {
            var l = new List<RegTarget>();
            foreach (var v in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                string o = @"SOFTWARE\Microsoft\Office";
                foreach (string s in new[] { "ClickToRun", "15.0\\ClickToRun", "16.0\\ClickToRun", "ClickToRunStore", "15.0\\ClickToRunStore", "16.0\\ClickToRunStore",
                                              "Common\\InstallRoot\\Virtual", "15.0\\Common\\InstallRoot\\Virtual", "16.0\\Common\\InstallRoot\\Virtual" })
                    l.Add(new RegTarget(RegistryHive.LocalMachine, v, o + "\\" + s));
                if (!keepLicense)
                    foreach (string s in new[] { "Registration", "15.0\\Registration", "16.0\\Registration" }) l.Add(new RegTarget(RegistryHive.LocalMachine, v, o + "\\" + s));
                foreach (string c in new[] { "{2027FC3B-CF9D-4ec7-A823-38BA308625CC}", "{573FFD05-2805-47C2-BCE0-5F19512BEB8D}", "{8BA85C75-763B-4103-94EB-9470F12FE0F7}",
                                              "{CD55129A-B1A1-438E-A425-CEBC7DC684EE}", "{D0498E0A-45B7-42AE-A9AA-ABA463DBD3BF}", "{E768CD3B-BDDC-436D-9C13-E1B39CA257B1}" })
                    l.Add(new RegTarget(RegistryHive.LocalMachine, v, @"SOFTWARE\Classes\CLSID\" + c));
                l.Add(new RegTarget(RegistryHive.LocalMachine, v, @"SOFTWARE\Classes\Protocols\Handler\osf"));
                string cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\";
                foreach (string b in new[] { "{31D09BA0-12F5-4CCE-BE8A-2923E76605DA}", "{B4F3A835-0E21-4959-BA22-42B3008E02FF}", "{D0498E0A-45B7-42AE-A9AA-ABA463DBD3BF}" })
                    l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"Browser Helper Objects\" + b));
                l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"Desktop\NameSpace\{0875DCB6-C686-4243-9432-ADCCF0B9F2D7}"));
                l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"Desktop\Namespace\{B28AA736-876B-46DA-B3A8-84C5E30BA492}"));
                l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"NetworkNeighborhood\Namespace\{46137B78-0EC3-426D-8B89-FF7C3A458B5E}"));
                foreach (string n in new[] { "1 (ErrorConflict)", "2 (SyncInProgress)", "3 (InSync)" })
                    l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"ShellIconOverlayIdentifiers\Microsoft SPFS Icon Overlay " + n));
                l.Add(new RegTarget(RegistryHive.LocalMachine, v, cv + @"VolumeCaches\Microsoft Office Temp Files"));
                // Limpieza profunda: toda la rama de Office de la maquina (14.0, 15.0, 16.0, Common, Word, Excel...)
                if (!keepLicense) l.Add(new RegTarget(RegistryHive.LocalMachine, v, o));
            }
            if (!keepLicense)
                foreach (string s in new[] { "15.0", "16.0" })
                    l.Add(new RegTarget(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Office\" + s + @"\Registration"));
            if (userConfig)
            {
                foreach (string s in new[] { "15.0", "16.0" })
                    l.Add(new RegTarget(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Office\" + s));
                // Limpieza profunda de usuario: ClickToRun, Common y claves de cada aplicacion (no toca archivos .pst/.ost)
                l.Add(new RegTarget(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Office"));
            }
            return l;
        }

        public static string[] Services = { "ClickToRunSvc", "OfficeSvc" };
        public static string[] Tasks = {
            "FF_INTEGRATEDstreamSchedule", "FF_INTEGRATEDUPDATEDETECTION", "C2RAppVLoggingStart", "Office 15 Subscription Heartbeat",
            "Microsoft Office 15 Sync Maintenance for {d068b555-9700-40b8-992c-f866287b06c1}",
            @"\Microsoft\Office\OfficeInventoryAgentFallBack", @"\Microsoft\Office\OfficeTelemetryAgentFallBack",
            @"\Microsoft\Office\OfficeInventoryAgentLogOn", @"\Microsoft\Office\OfficeTelemetryAgentLogOn",
            @"\Microsoft\Office\Office Automatic Updates", @"\Microsoft\Office\Office Automatic Updates 2.0", @"\Microsoft\Office\Office ClickToRun Service Monitor",
            @"\Microsoft\Office\Office Feature Updates", @"\Microsoft\Office\Office Feature Updates Logon", @"\Microsoft\Office\Office Subscription Maintenance" };

        // ---- Deteccion de productos instalados (Panel de control > Programas)
        public static List<OfficeProduct> Detect()
        {
            var l = new List<OfficeProduct>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var u = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (u == null) continue;
                    foreach (string n in u.GetSubKeyNames())
                        using (var k = u.OpenSubKey(n))
                        {
                            string name = Convert.ToString(k.GetValue("DisplayName")), pub = Convert.ToString(k.GetValue("Publisher"));
                            string us = Convert.ToString(k.GetValue("UninstallString"));
                            if (string.IsNullOrEmpty(name) || pub.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            if (!Regex.IsMatch(name, @"^(Microsoft (Office|365|Visio|Project)|Office 1[56])", RegexOptions.IgnoreCase)) continue;
                            if (Regex.IsMatch(name, @"Click-to-Run|Visual Studio|Compatibility|Update for", RegexOptions.IgnoreCase)) continue;   // componentes: se quitan con el producto
                            if (l.Any(x => x.Name == name)) continue;
                            l.Add(new OfficeProduct { Name = name, Publisher = pub, Version = Convert.ToString(k.GetValue("DisplayVersion")), Uninstall = us, KeyName = n, Hive64 = view == RegistryView.Registry64 });
                        }
                }
            return l.OrderBy(x => x.Name).ToList();
        }

        public static string UninstallCommand(OfficeProduct p)
        {
            string us = p.Uninstall ?? "";
            if (us.IndexOf("OfficeClickToRun.exe", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (us.IndexOf("DisplayLevel", StringComparison.OrdinalIgnoreCase) < 0) us += " DisplayLevel=False";
                if (us.IndexOf("forceappshutdown", StringComparison.OrdinalIgnoreCase) < 0) us += " forceappshutdown=True";
                return us;
            }
            var m = Regex.Match(us, @"\{[0-9A-Fa-f\-]{36}\}");
            if (us.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0 && m.Success) return "msiexec.exe /x " + m.Value + " /qn /norestart";
            return null;
        }

        // ---- Ejecucion de comandos
        public static int Run(string cmd, int timeoutMs, Action<string> log, out string output)
        {
            output = "";
            try
            {
                string file, args; cmd = cmd.Trim();
                if (cmd.StartsWith("\"")) { int q = cmd.IndexOf('"', 1); file = cmd.Substring(1, q - 1); args = cmd.Substring(q + 1); }
                else { int sp = cmd.IndexOf(' '); file = sp < 0 ? cmd : cmd.Substring(0, sp); args = sp < 0 ? "" : cmd.Substring(sp + 1); }
                var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var sb = new StringBuilder();
                    p.OutputDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "Tiempo agotado"; return -1; }
                    p.WaitForExit(); output = sb.ToString(); return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -2; }
        }

        static bool ServiceExists(string n)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + n)) return k != null; } catch { return false; }
        }

        static List<string> AllTasks()
        {
            var l = new List<string>(Tasks); string o;
            if (Run("schtasks.exe /Query /FO CSV /NH", 30000, null, out o) == 0)
                foreach (string line in o.Split('\n'))
                {
                    var m = Regex.Match(line, "^\"(\\\\Microsoft\\\\Office\\\\[^\"]+)\"");
                    if (m.Success) l.Add(m.Groups[1].Value);
                }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        static bool TaskExists(string t)
        {
            string o; return Run("schtasks.exe /Query /TN \"" + t + "\"", 15000, null, out o) == 0;
        }

        // ---- Vista previa: solo describe lo que se encontro
        public static void Preview(IEnumerable<OfficeProduct> sel, bool keepLicense, bool userConfig, Action<string> log)
        {
            log("== PRODUCTOS que se desinstalarían ==");
            foreach (var p in sel) { string c = UninstallCommand(p); log("  • " + p.Name + (p.Version != "" ? "  (" + p.Version + ")" : "") + (c == null ? "   [sin desinstalador compatible]" : "")); }
            log("");
            bool partial = false;
            try { partial = Detect().Count > sel.Count(); } catch { }
            if (partial)
            {
                log("Selección parcial: solo se desinstalan los productos marcados; no se borra nada más.");
                log("Esto fue solo una vista previa: no se cambió nada.");
                return;
            }
            log("== SERVICIOS ==");
            int n = 0; foreach (string s in Services) if (ServiceExists(s)) { log("  • " + s); n++; }
            if (n == 0) log("  (ninguno)");
            log(""); log("== TAREAS PROGRAMADAS ==");
            n = 0; foreach (string t in AllTasks()) if (TaskExists(t)) { log("  • " + t); n++; }
            if (n == 0) log("  (ninguna)");
            log(""); log("== CARPETAS Y ARCHIVOS (se borran tras desinstalar) ==");
            n = 0; foreach (string f in Folders()) if (Directory.Exists(f) || File.Exists(f)) { log("  • " + f); n++; }
            if (n == 0) log("  (ninguna)");
            log(""); log("== CLAVES DE REGISTRO ==");
            n = 0; foreach (var r in RegKeys(keepLicense, userConfig)) if (r.Exists()) { log("  • " + r.Label); n++; }
            if (n == 0) log("  (ninguna)");
            log(""); log("Licencias: " + (keepLicense ? "se CONSERVAN" : "se quitarán (clave instalada vía ospp.vbs y registro)"));
            log("Outlook: los archivos .pst / .ost y los perfiles NO se tocan" + (userConfig ? " (salvo configuración de usuario: marcada)" : "") + ".");
            log("Esto fue solo una vista previa: no se cambió nada.");
        }

        // ---- Limpieza real
        public static void Clean(IEnumerable<OfficeProduct> sel, bool keepLicense, bool userConfig, bool restore, bool export, Action<string> log)
        {
            var products = sel.ToList();
            // Si NO se marcaron todos los productos detectados, solo se quitan los marcados: la limpieza global
            // (servicios, tareas, carpetas y registro compartidos) destruiria el Office que se quiere conservar.
            bool partial = false;
            try { partial = Detect().Count > products.Count; } catch { }
            if (partial)
            {
                log("ℹ Selección parcial: solo se desinstalan los productos marcados. No se borran carpetas, servicios ni registro compartidos.");
                restore = true; keepLicense = true;
            }
            if (restore)
            {
                log("▶ Punto de restauración…"); string o;
                int rc = Run("powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"Checkpoint-Computer -Description 'GigaTech: antes de quitar Office' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop\"", 180000, log, out o);
                log(rc == 0 ? "  ✓ creado" : "  ! no se pudo crear (Windows limita uno cada 24 h o la protección está apagada); se continúa");
            }
            if (export)
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Respaldo_Office_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
                try
                {
                    Directory.CreateDirectory(dir); string o;
                    Run("reg.exe export \"HKLM\\SOFTWARE\\Microsoft\\Office\" \"" + dir + "\\HKLM_Office.reg\" /y", 60000, log, out o);
                    Run("reg.exe export \"HKCU\\Software\\Microsoft\\Office\" \"" + dir + "\\HKCU_Office.reg\" /y", 60000, log, out o);
                    log("▶ Claves exportadas a: " + dir);
                }
                catch (Exception ex) { log("  ! no se pudo exportar: " + ex.Message); }
            }

            if (!keepLicense) { log("▶ Quitando licencias (ospp.vbs)…"); UnpkeyAll(log); }

            if (!partial)
            {
                log("▶ Cerrando procesos de Office…");
                foreach (string pn in Procs.Distinct())
                    foreach (var p in Process.GetProcessesByName(pn))
                        try { p.Kill(); log("  - " + pn); } catch { }
            }

            log("▶ Desinstalación oficial de productos…");
            foreach (var p in products)
            {
                string cmd = UninstallCommand(p);
                if (cmd == null) { log("  ! " + p.Name + ": sin desinstalador compatible, se limpia a mano"); continue; }
                log("  … " + p.Name);
                string o; int rc = Run(cmd, 20 * 60 * 1000, log, out o);
                log("    " + (rc == 0 || rc == 3010 ? "✓ listo" : "! código " + rc + " (se sigue con la limpieza)"));
            }

            if (partial)
            {
                log("");
                log("✔ Terminado (selección parcial). El resto de Office no se tocó.");
                return;
            }

            log("▶ Servicios…");
            foreach (string s in Services)
                if (ServiceExists(s)) { string o; Run("sc.exe stop " + s, 30000, log, out o); Run("sc.exe delete " + s, 30000, log, out o); log("  - " + s); }
            log("▶ Tareas programadas…");
            foreach (string t in AllTasks())
                if (TaskExists(t)) { string o; Run("schtasks.exe /Delete /TN \"" + t + "\" /F", 15000, log, out o); log("  - " + t); }

            log("▶ Carpetas y archivos…");
            foreach (string f in Folders())
            {
                try
                {
                    if (Directory.Exists(f)) { Directory.Delete(f, true); log("  - " + f); }
                    else if (File.Exists(f)) { File.Delete(f); log("  - " + f); }
                }
                catch (Exception ex) { log("  ! " + f + ": " + ex.Message + " (puede borrarse tras reiniciar)"); }
            }

            log("▶ Registro…");
            foreach (var r in RegKeys(keepLicense, userConfig))
                if (r.Exists()) { try { r.Delete(); log("  - " + r.Label); } catch (Exception ex) { log("  ! " + r.Label + ": " + ex.Message); } }
            foreach (var p in products)       // entrada huerfana en Programas y caracteristicas
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    var t = new RegTarget(RegistryHive.LocalMachine, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + p.KeyName);
                    if (t.Exists()) { try { t.Delete(); log("  - entrada de Programas: " + p.Name); } catch { } }
                }

            log("");
            log("✔ Terminado. Conviene REINICIAR el equipo antes de reinstalar Office.");
        }

        static void UnpkeyAll(Action<string> log)
        {
            string pf = E("%ProgramFiles%"), pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? pf;
            string ospp = null;
            foreach (string root in new[] { pf, pf86 })
                foreach (string sub in new[] { @"\Microsoft Office\Office16\OSPP.VBS", @"\Microsoft Office\root\Office16\OSPP.VBS", @"\Microsoft Office\Office15\OSPP.VBS", @"\Microsoft Office\root\Office15\OSPP.VBS" })
                    if (ospp == null && File.Exists(root + sub)) ospp = root + sub;
            if (ospp == null) { log("  (no hay ospp.vbs: sin licencias que quitar por este método)"); return; }
            string o; Run("cscript.exe //nologo \"" + ospp + "\" /dstatus", 60000, log, out o);
            foreach (Match m in Regex.Matches(o, @"Last 5 characters of installed product key:\s*(\w{5})", RegexOptions.IgnoreCase))
            {
                string o2; Run("cscript.exe //nologo \"" + ospp + "\" /unpkey:" + m.Groups[1].Value, 60000, log, out o2);
                log("  - clave ****-" + m.Groups[1].Value);
            }
        }
    }

    class OfficeForm : ToolBase
    {
        CardList list; SummaryStrip strip; RichTextBox log; Panel logHost; Button bPrev, bGo, bRef; Label st;
        List<OfficeProduct> found = new List<OfficeProduct>();
        volatile bool busy;
        // opciones (se recuerdan al volver a detectar)
        bool oLic, oUser, oRest = true, oExp = true;

        public OfficeForm() : base("Desinstalador de Office", "Quita Office (Click-to-Run y MSI) y sus restos. Marca qué se desinstala y con qué opciones", 1100, 740)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "buscando Office instalado", "", Brand.Green);
            list = new CardList(Sc) { MinCardWidth = 420 };
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(210), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bPrev = Btn("Vista previa", false, 120); bGo = Btn("Desinstalar y limpiar", true, 180); bRef = Btn("Detectar de nuevo", false, 150);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bPrev, bRef, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bPrev, bRef }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, logHost, bar, strip); place();
            bRef.Click += delegate { Detectar(); };
            bPrev.Click += delegate { Ejecutar(false); };
            bGo.Click += delegate { Ejecutar(true); };
            Shown += delegate { Detectar(); };
        }

        void L(string s)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(L), s); return; }
            log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret();
        }

        void Count()
        {
            int n = list.Checked.Count(c => c.Data is OfficeProduct);
            strip.Set(found.Count.ToString(), found.Count == 1 ? "producto de Office detectado" : "productos de Office detectados", found.Count == 0 ? "no se detectó Office instalado (se pueden limpiar restos igualmente)" : n + " marcados para desinstalar  ·  Word, Excel y Outlook se cierran sin guardar  ·  los .pst y .ost no se tocan", found.Count > 0 ? Brand.Green : Brand.Muted);
        }

        void Detectar()
        {
            try { found = OfficeCleaner.Detect(); } catch (Exception ex) { found = new List<OfficeProduct>(); L("Error al detectar: " + ex.Message); }
            list.SuspendLayout(); list.Clear();
            list.Header("Productos detectados");
            if (found.Count == 0) list.Note("No se detectó ningún producto de Office. Puedes ejecutar igualmente para limpiar restos.");
            foreach (var p in found)
            {
                bool c2r = p.Uninstall != null && p.Uninstall.IndexOf("ClickToRun", StringComparison.OrdinalIgnoreCase) >= 0;
                var c = list.Add(p.Name, "versión " + p.Version, "", p, true); c.SetBadge(c2r ? "Click-to-Run" : "MSI", 0);
                c.CheckedChanged += delegate { Count(); };
            }
            list.Header("Opciones");
            Action<string, string, string, bool, string, int, Action<bool>> opt = delegate (string title, string sub, string glyph, bool on, string badge, int bk, Action<bool> set)
            {
                var c = list.Add(title, sub, glyph, "opt", on); if (badge != null) c.SetBadge(badge, bk);
                c.CheckedChanged += delegate { set(c.Checked); };
            };
            opt("Conservar la licencia", "no quita las claves de activación de Office", "", oLic, null, 0, delegate (bool v) { oLic = v; });
            opt("Borrar también la configuración de usuario", "puede reiniciar los perfiles de Outlook", "", oUser, "Con cuidado", 2, delegate (bool v) { oUser = v; });
            opt("Crear un punto de restauración antes", "para poder volver atrás si algo sale mal", "", oRest, "Recomendado", 1, delegate (bool v) { oRest = v; });
            opt("Exportar las claves de registro al Escritorio", "copia de seguridad de lo que se va a borrar", "", oExp, "Recomendado", 1, delegate (bool v) { oExp = v; });
            list.ResumeLayout(); list.Fit(); list.AutoScrollPosition = new Point(0, 0); Count();
            st.Text = found.Count == 0 ? "No se detectó Office instalado" : found.Count + " producto(s) detectado(s)";
        }

        void Ejecutar(bool real)
        {
            if (busy) return;
            var sel = list.Checked.Where(c => c.Data is OfficeProduct).Select(c => (OfficeProduct)c.Data).ToList();
            if (real)
            {
                string msg = "Se cerrarán Word, Excel, Outlook y el resto de Office SIN guardar, y se desinstalará:\n\n" +
                    (sel.Count == 0 ? "(ningún producto: solo se limpiarán restos)" : string.Join("\n", sel.Select(p => "  • " + p.Name).ToArray())) +
                    "\n\nLos archivos .pst / .ost de Outlook no se tocan. ¿Continuar?";
                if (MessageBox.Show(this, msg, "Confirmar desinstalación", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            busy = true; bGo.Enabled = bPrev.Enabled = bRef.Enabled = false; log.Clear(); logHost.Visible = true; st.Text = real ? "Trabajando…" : "Analizando…";
            bool keep = oLic, user = oUser, rest = oRest, exp = oExp;
            var th = Brand.Work(this, delegate ()
            {
                string err = null;
                try
                {
                    if (real) OfficeCleaner.Clean(sel, keep, user, rest, exp, L);
                    else OfficeCleaner.Preview(sel, keep, user, L);
                }
                catch (Exception ex) { L("ERROR: " + ex.Message); err = ex.Message; }
                if (real) Brand.Done(this, err == null ? "Desinstalación de Office terminada" : "Desinstalación de Office con errores",
                    err == null ? "Se quitó Office y sus restos. Reinicia el equipo antes de instalar otra versión." : err + "\nRevisa el registro.", err == null);
                else Brand.Done(this, "Vista previa lista", "Revisa en el registro lo que se quitaría. No se borró nada.", err == null, 5);
                BeginInvoke(new Action(delegate { busy = false; bGo.Enabled = bPrev.Enabled = bRef.Enabled = true; st.Text = "Listo"; if (real) Detectar(); }));
            });
            th.IsBackground = true; th.Start();
        }
    }
}
