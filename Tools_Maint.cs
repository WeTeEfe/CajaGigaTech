using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ LIMPIADOR DE WINDOWS
    class CleanCat
    {
        public string Name, Note; public Func<List<string>> Dirs; public string[] Patterns; public bool Recycle, StopWU, Default = true;
        public long Size; public int Files;
    }

    static class CleanerCore
    {
        [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        static string E(string v) { return Environment.ExpandEnvironmentVariables(v); }
        static List<string> Exists(params string[] d) { return d.Where(Directory.Exists).ToList(); }

        // perfiles de navegador: User Data\Default, Profile 1, ...
        static List<string> BrowserDirs(string userData, params string[] sub)
        {
            var l = new List<string>();
            try
            {
                if (!Directory.Exists(userData)) return l;
                foreach (string p in Directory.GetDirectories(userData))
                {
                    string n = Path.GetFileName(p);
                    if (n != "Default" && !n.StartsWith("Profile ")) continue;
                    foreach (string s in sub) { string x = Path.Combine(p, s); if (Directory.Exists(x)) l.Add(x); }
                }
            }
            catch { }
            return l;
        }

        public static List<CleanCat> Categories()
        {
            string la = E("%LocalAppData%"), win = E("%SystemRoot%"), pd = E("%ProgramData%");
            return new List<CleanCat> {
                new CleanCat { Name = "Archivos temporales del usuario", Note = "%TEMP%", Dirs = delegate { return Exists(E("%TEMP%")); } },
                new CleanCat { Name = "Archivos temporales de Windows", Note = "C:\\Windows\\Temp", Dirs = delegate { return Exists(win + @"\Temp"); } },
                new CleanCat { Name = "Papelera de reciclaje", Note = "todas las unidades", Recycle = true },
                new CleanCat { Name = "Descargas de Windows Update", Note = "SoftwareDistribution\\Download (detiene el servicio un momento)", StopWU = true, Dirs = delegate { return Exists(win + @"\SoftwareDistribution\Download"); } },
                new CleanCat { Name = "Optimización de distribución (Delivery Optimization)", Note = "caché de actualizaciones entre equipos", Dirs = delegate { return Exists(win + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"); } },
                new CleanCat { Name = "Registros de Windows (CBS, DISM)", Note = "*.log antiguos", Patterns = new[] { "*.log", "*.cab" }, Dirs = delegate { return Exists(win + @"\Logs\CBS", win + @"\Logs\DISM"); } },
                new CleanCat { Name = "Informes de errores de Windows", Note = "WER", Dirs = delegate { return Exists(pd + @"\Microsoft\Windows\WER\ReportArchive", pd + @"\Microsoft\Windows\WER\ReportQueue", la + @"\Microsoft\Windows\WER"); } },
                new CleanCat { Name = "Volcados de memoria", Note = "Minidump, MEMORY.DMP", Default = false, Dirs = delegate { return Exists(win + @"\Minidump", win + @"\LiveKernelReports"); } },
                new CleanCat { Name = "Miniaturas e iconos en caché", Note = "thumbcache / iconcache (se regeneran solos)", Patterns = new[] { "thumbcache_*.db", "iconcache_*.db" }, Dirs = delegate { return Exists(la + @"\Microsoft\Windows\Explorer"); } },
                new CleanCat { Name = "Caché de Google Chrome", Note = "cierra Chrome antes", Dirs = delegate { return BrowserDirs(la + @"\Google\Chrome\User Data", "Cache", "Code Cache", "GPUCache"); } },
                new CleanCat { Name = "Caché de Microsoft Edge", Note = "cierra Edge antes", Dirs = delegate { return BrowserDirs(la + @"\Microsoft\Edge\User Data", "Cache", "Code Cache", "GPUCache"); } },
                new CleanCat { Name = "Caché de Mozilla Firefox", Note = "cierra Firefox antes", Dirs = delegate
                {
                    var l = new List<string>(); string root = la + @"\Mozilla\Firefox\Profiles";
                    try { if (Directory.Exists(root)) foreach (string p in Directory.GetDirectories(root)) { string c = p + @"\cache2"; if (Directory.Exists(c)) l.Add(c); } } catch { }
                    return l;
                } },
            };
        }

        // ---- medir
        public static void Measure(CleanCat c)
        {
            long size = 0; int files = 0;
            if (c.Recycle)
            {
                try { var i = new SHQUERYRBINFO(); i.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)); if (SHQueryRecycleBin(null, ref i) == 0) { size = i.i64Size; files = (int)i.i64NumItems; } } catch { }
            }
            else foreach (string d in c.Dirs()) size += Sum(d, c.Patterns, ref files);
            c.Size = size; c.Files = files;
        }

        public static long Sum(string dir, string[] pats, ref int count)
        {
            long total = 0;
            try
            {
                if (pats == null) foreach (string f in Directory.GetFiles(dir)) { try { total += new FileInfo(f).Length; count++; } catch { } }
                else foreach (string p in pats) foreach (string f in Directory.GetFiles(dir, p)) { try { total += new FileInfo(f).Length; count++; } catch { } }
                foreach (string s in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    total += Sum(s, pats, ref count);
                }
            }
            catch { }
            return total;
        }

        // ---- limpiar: devuelve bytes liberados
        public static long DeleteContents(string dir, string[] pats, ref int failed)
        {
            long freed = 0;
            try
            {
                var files = new List<string>();
                if (pats == null) files.AddRange(Directory.GetFiles(dir)); else foreach (string p in pats) files.AddRange(Directory.GetFiles(dir, p));
                foreach (string f in files)
                {
                    try { long len = new FileInfo(f).Length; File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); freed += len; } catch { failed++; }
                }
                foreach (string s in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    freed += DeleteContents(s, pats, ref failed);
                    if (pats == null) { try { Directory.Delete(s, false); } catch { } }
                }
            }
            catch { failed++; }
            return freed;
        }

        public static long Clean(CleanCat c, Action<string> log)
        {
            long freed = 0; int failed = 0;
            if (c.Recycle)
            {
                try { SHEmptyRecycleBin(IntPtr.Zero, null, 7); freed = c.Size; } catch { }
                return freed;
            }
            if (c.StopWU) Sys.Run("net.exe", "stop wuauserv", null);
            foreach (string d in c.Dirs()) freed += DeleteContents(d, c.Patterns, ref failed);
            if (c.StopWU) Sys.Run("net.exe", "start wuauserv", null);
            if (failed > 0 && log != null) log("   " + failed + " elementos en uso no se pudieron borrar (normal)");
            return freed;
        }
    }

    // (La ventana del Limpiador está en Tools_Cards.cs)

    // ============================================================ REPARADOR DE IMPRESION
    class PrinterFixForm : ActionForm
    {
        public PrinterFixForm() : base("Reparador de impresión", "Cola atascada, spooler y errores comunes de impresoras", 780, 600, 200)
        {
            StateProvider = State;
            AddAction("Vaciar cola y reiniciar spooler", delegate (Action<string> l) { FlushSpooler(l); },
                "Se cancelarán TODOS los trabajos pendientes de impresión y se reiniciará el servicio. ¿Continuar?", true, 230);
            AddAction("Reiniciar servicio de impresión", delegate (Action<string> l) { Sys.Run("net.exe", "stop spooler", l); Sys.Run("net.exe", "start spooler", l); }, null, false, 230);
            AddAction("Página de prueba (predeterminada)", delegate (Action<string> l)
            {
                string def = DefaultPrinter(); if (def == null) { l("No hay impresora predeterminada."); return; }
                Sys.Run("rundll32.exe", "printui.dll,PrintUIEntry /k /n\"" + def + "\"", l); l("Enviada a " + def);
            }, null, false, 240);
            AddAction("Arreglar error 0x0000011b (compartida)", delegate (Action<string> l)
            {
                Sys.Run("reg.exe", "add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\Print\" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f", l);
                l("Aplicado. Reinicia el spooler o el equipo.");
            }, "Desactiva el cifrado RPC obligatorio de impresión (corrige 0x0000011b al conectar a impresoras compartidas). ¿Aplicar?", false, 270);
            AddAction("Abrir impresoras de Windows", delegate (Action<string> l) { try { Process.Start("ms-settings:printers"); } catch { } }, null, false, 230);
        }

        static string DefaultPrinter()
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name FROM Win32_Printer WHERE Default=TRUE").Get()) return Convert.ToString(m["Name"]); } catch { }
            return null;
        }

        public static void FlushSpooler(Action<string> l)
        {
            Sys.Run("net.exe", "stop spooler", l);
            string dir = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\spool\PRINTERS"); int n = 0, bad = 0;
            try { foreach (string f in Directory.GetFiles(dir)) { try { File.Delete(f); n++; } catch { bad++; } } } catch (Exception ex) { l("No se pudo leer la cola: " + ex.Message); }
            l("Archivos de cola eliminados: " + n + (bad > 0 ? " (no se pudieron borrar " + bad + ")" : ""));
            Sys.Run("net.exe", "start spooler", l);
        }

        List<Item> State()
        {
            var r = new List<Item>();
            string spool = "?";
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT State, StartMode FROM Win32_Service WHERE Name='Spooler'").Get()) spool = (Convert.ToString(m["State"]) == "Running" ? "✔ en ejecución" : "✖ " + m["State"]) + "  (inicio " + m["StartMode"] + ")"; } catch { }
            r.Add(new Item("Servicio", "Cola de impresión (Spooler)", spool));
            int stuck = 0; try { stuck = Directory.GetFiles(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\spool\PRINTERS")).Length; } catch { }
            r.Add(new Item("Servicio", "Archivos en la cola", stuck == 0 ? "✔ ninguno" : "⚠ " + stuck + " (si no imprime, vacía la cola)"));
            var jobs = new Dictionary<string, int>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name FROM Win32_PrintJob").Get()) { string n = Convert.ToString(m["Name"]); n = n.Substring(0, Math.Max(0, n.LastIndexOf(','))); int c; jobs.TryGetValue(n, out c); jobs[n] = c + 1; } } catch { }
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name, Default, WorkOffline, PortName, PrinterStatus FROM Win32_Printer").Get().Cast<ManagementObject>().OrderBy(x => Convert.ToString(x["Name"])))
                {
                    string n = Convert.ToString(m["Name"]); int j; jobs.TryGetValue(n, out j);
                    bool off = m["WorkOffline"] != null && Convert.ToBoolean(m["WorkOffline"]);
                    r.Add(new Item("Impresoras", n + (Convert.ToBoolean(m["Default"]) ? "  (predeterminada)" : ""), (off ? "⚠ sin conexión" : "✔ en línea") + "   puerto " + m["PortName"] + (j > 0 ? "   ⚠ " + j + " trabajos" : "")));
                }
            }
            catch { }
            return r;
        }
    }

    // ============================================================ REPARAR WINDOWS (SFC / DISM / chkdsk / Windows Update)
    class WinRepairForm : ActionForm
    {
        public WinRepairForm() : base("Reparar Windows", "SFC, DISM, comprobación de disco y componentes de Windows Update", 820, 620, 150)
        {
            StateProvider = State;
            AddAction("SFC /scannow", delegate (Action<string> l)
            {
                l("Puede tardar 10-20 minutos…"); int rc = Sys.Run("sfc.exe", "/scannow", l, 3600000, true);
                var r = Sfc(RunLines, rc); Result(r[0], r[1], r[2] == "ok");
            }, null, false, 150);
            AddAction("DISM: comprobar estado", delegate (Action<string> l)
            {
                Sys.Run("dism.exe", "/Online /Cleanup-Image /CheckHealth", l); int rc = Sys.Run("dism.exe", "/Online /Cleanup-Image /ScanHealth", l, 3600000, false);
                var r = DismCheck(RunLines, rc); Result(r[0], r[1], r[2] == "ok");
            }, null, false, 190);
            AddAction("DISM: reparar imagen", delegate (Action<string> l)
            {
                l("Necesita internet o Windows Update. Puede tardar bastante…"); int rc = Sys.Run("dism.exe", "/Online /Cleanup-Image /RestoreHealth", l, 5400000, false);
                var r = DismRestore(RunLines, rc); Result(r[0], r[1], r[2] == "ok");
            }, null, false, 170);
            AddAction("Reparación completa (DISM + SFC)", delegate (Action<string> l)
            {
                int rc1 = Sys.Run("dism.exe", "/Online /Cleanup-Image /RestoreHealth", l, 5400000, false);
                var dism = DismRestore(RunLines, rc1); int from = RunLines.Count;
                l("— ahora SFC —"); int rc2 = Sys.Run("sfc.exe", "/scannow", l, 3600000, true);
                var sfc = Sfc(RunLines.Skip(from).ToList(), rc2);
                bool ok = dism[2] == "ok" && sfc[2] == "ok";
                Result(ok ? "Reparación completa terminada" : "Reparación completa terminada con avisos",
                       "DISM: " + dism[0] + "\n" + dism[1] + "\n\nSFC: " + sfc[0] + "\n" + sfc[1] + "\n\nReinicia el equipo para terminar de aplicar los cambios.", ok);
            }, "Ejecuta DISM /RestoreHealth y luego SFC /scannow. Puede tardar una hora. ¿Continuar?", true, 240);
            AddAction("Comprobar disco C: (solo lectura)", delegate (Action<string> l)
            {
                int rc = Sys.Run("chkdsk.exe", "C:", l, 3600000, false);
                var r = ChkRead(RunLines, rc); Result(r[0], r[1], r[2] == "ok");
            }, null, false, 230);
            AddAction("Programar chkdsk /f al reiniciar", delegate (Action<string> l)
            {
                Sys.Run("cmd.exe", "/c echo S| chkdsk C: /f", l); Sys.Run("cmd.exe", "/c echo Y| chkdsk C: /f", l);
                string boot = ""; try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager")) { var v = k == null ? null : k.GetValue("BootExecute") as string[]; if (v != null) boot = string.Join(" ", v); } } catch { }
                bool sched = Has(RunLines, "próxima vez", "proxima vez", "next time the system restarts", "se comprobará", "will be checked") || boot.IndexOf(@"\??\C:", StringComparison.OrdinalIgnoreCase) >= 0;
                Result(sched ? "chkdsk quedó programado" : "No se pudo confirmar que chkdsk quedó programado",
                       sched ? "La unidad C: se revisará y reparará en el próximo reinicio. El arranque tardará más de lo normal: no apagues el equipo mientras tanto."
                             : "Revisa el registro. Puedes probar de nuevo o ejecutar «chkdsk C: /f» en un CMD como administrador.", sched);
            }, "Se programará la reparación de C: en el próximo reinicio (el arranque tardará más). ¿Continuar?", false, 230);
            AddAction("Reiniciar Windows Update", delegate (Action<string> l)
            {
                foreach (string s in new[] { "wuauserv", "bits", "cryptsvc", "msiserver" }) Sys.Run("net.exe", "stop " + s, l);
                string win = Environment.ExpandEnvironmentVariables("%SystemRoot%"); string stamp = DateTime.Now.ToString("yyyyMMddHHmm");
                try { if (Directory.Exists(win + @"\SoftwareDistribution")) Directory.Move(win + @"\SoftwareDistribution", win + @"\SoftwareDistribution.bak" + stamp); l("SoftwareDistribution renombrada"); } catch (Exception ex) { l("SoftwareDistribution: " + ex.Message); }
                try { if (Directory.Exists(win + @"\System32\catroot2")) Directory.Move(win + @"\System32\catroot2", win + @"\System32\catroot2.bak" + stamp); l("catroot2 renombrada"); } catch (Exception ex) { l("catroot2: " + ex.Message); }
                foreach (string s in new[] { "cryptsvc", "bits", "wuauserv", "msiserver" }) Sys.Run("net.exe", "start " + s, l);
                l("Listo: Windows Update empezará de cero.");
            }, "Detiene los servicios de actualización y renombra sus carpetas de caché (se recrean solas). ¿Continuar?", false, 190);
        }

        // ---- Lectura de lo que respondieron SFC, DISM y chkdsk (en español o inglés): {título, detalle, "ok" | "warn"}
        static bool Has(List<string> lines, params string[] keys)
        {
            foreach (var x in lines) foreach (var k in keys) if (x.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        static string[] R(string t, string d, bool ok) { return new[] { t, d, ok ? "ok" : "warn" }; }

        static string[] Sfc(List<string> L, int rc)
        {
            if (Has(L, "ninguna infracción", "ninguna infraccion", "did not find any integrity"))
                return R("SFC no encontró archivos dañados", "Los archivos de sistema de Windows están bien. No hay que hacer nada más.", true);
            if (Has(L, "reparó correctamente", "reparo correctamente", "los reparó", "successfully repaired"))
                return R("SFC encontró archivos dañados y los reparó", "Reinicia el equipo para terminar de aplicar la reparación.", true);
            if (Has(L, "no pudo corregir", "no pudo reparar", "unable to fix"))
                return R("SFC encontró archivos dañados que no pudo reparar", "Ejecuta «DISM: reparar imagen» (necesita internet) y después SFC otra vez, o usa «Reparación completa».", false);
            if (Has(L, "reparación del sistema pendiente", "reparacion del sistema pendiente", "repair pending"))
                return R("SFC no se ejecutó: hay una reparación pendiente", "Reinicia el equipo y vuelve a ejecutar SFC.", false);
            if (Has(L, "no pudo realizar", "could not perform"))
                return R("SFC no pudo hacer la revisión", "Reinicia y vuelve a probar. Si sigue igual, ejecútalo en Modo seguro.", false);
            if (Has(L, "administrador", "administrator"))
                return R("SFC necesita permisos de administrador", "Abre la Caja como administrador y vuelve a probar.", false);
            return R("SFC terminó sin un resultado claro", "Código de salida " + rc + ". Revisa el registro para ver qué respondió Windows.", false);
        }

        static string[] DismCheck(List<string> L, int rc)
        {
            if (Has(L, "no se puede reparar", "not repairable"))
                return R("DISM: la imagen de Windows está dañada y NO se puede reparar", "Hace falta reparar con un medio de instalación (USB de Windows) o reinstalar.", false);
            if (Has(L, "se puede reparar", "is repairable"))
                return R("DISM encontró daños que se pueden reparar", "Pulsa «DISM: reparar imagen» (necesita internet) y después «SFC /scannow».", false);
            if (Has(L, "no se detectó ningún daño", "no se detecto ningun daño", "no component store corruption"))
                return R("DISM: la imagen de Windows está sana", "No se detectaron daños en el almacén de componentes.", true);
            return R("DISM terminó sin un resultado claro", "Código de salida " + rc + ". Revisa el registro.", rc == 0);
        }

        static string[] DismRestore(List<string> L, int rc)
        {
            if (Has(L, "0x800f081f", "0x800f0906", "0x800f0907", "no se encontraron los archivos de origen", "source files could not be found"))
                return R("DISM no pudo reparar: no encontró los archivos de reparación", "Revisa la conexión a internet y que Windows Update funcione (prueba «Reiniciar Windows Update»), o repara con una USB de Windows.", false);
            if (Has(L, "restauración se completó correctamente", "restauracion se completo correctamente", "restore operation completed successfully"))
                return R("DISM reparó la imagen de Windows", "Ahora conviene ejecutar «SFC /scannow» para reparar los archivos con la imagen ya sana.", true);
            if (rc == 0 || Has(L, "operación se completó correctamente", "operacion se completo correctamente", "operation completed successfully"))
                return R("DISM terminó correctamente", "La imagen de Windows quedó revisada y reparada.", true);
            return R("DISM terminó con error (código " + rc + ")", "Revisa el registro. Suele arreglarse con «Reiniciar Windows Update» y volviendo a intentar.", false);
        }

        static string[] ChkRead(List<string> L, int rc)
        {
            if (Has(L, "no encontró problemas", "no encontro problemas", "sin encontrar problemas", "found no problems"))
                return R("chkdsk: el disco C: está bien", "Windows revisó el sistema de archivos y no encontró problemas.", true);
            if (Has(L, "encontró problemas", "encontro problemas", "found problems", "errores en el sistema de archivos", "errors in the file system"))
                return R("chkdsk encontró errores en C:", "Pulsa «Programar chkdsk /f al reiniciar» para repararlos en el próximo arranque.", false);
            if (rc == 0) return R("chkdsk: el disco C: está bien", "La revisión de solo lectura terminó sin errores.", true);
            return R("chkdsk terminó con código " + rc, "Revisa el registro. Si hay errores, programa la reparación al reiniciar.", false);
        }

        static bool Pending(out string why)
        {
            why = "";
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) if (k != null) { why = "actualización de componentes"; return true; }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) if (k != null) { why = "Windows Update"; return true; }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager")) if (k != null && k.GetValue("PendingFileRenameOperations") != null) { why = "archivos pendientes de reemplazar"; return true; }
            }
            catch { }
            return false;
        }

        List<Item> State()
        {
            var r = new List<Item>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Caption, Version, OSArchitecture, LastBootUpTime FROM Win32_OperatingSystem").Get()) { r.Add(new Item("", "Sistema", m["Caption"] + "  " + m["Version"] + "  " + m["OSArchitecture"])); r.Add(new Item("", "Encendido desde", ManagementDateTimeConverter.ToDateTime(Convert.ToString(m["LastBootUpTime"])).ToString("dd/MM/yyyy HH:mm"))); } } catch { }
            string why; r.Add(new Item("", "Reinicio pendiente", Pending(out why) ? "⚠ sí (" + why + ")" : "✔ no"));
            try { var d = new DriveInfo("C"); r.Add(new Item("", "Espacio libre en C:", (d.AvailableFreeSpace < 5L * 1073741824 ? "⚠ " : "✔ ") + Sys.Fmt(d.AvailableFreeSpace) + " de " + Sys.Fmt(d.TotalSize))); } catch { }
            r.Add(new Item("", "Permisos", Sys.IsAdmin() ? "✔ administrador" : "✖ sin administrador (SFC/DISM no funcionarán)"));
            return r;
        }
    }

    // (el Control de Windows Update, con la postergación larga, está en Tools_Soporte.cs)

    // ============================================================ DESINSTALAR PROGRAMAS
    class ProgInfo
    {
        public string Name = "", Version = "", Publisher = "", Date = "", Uninstall = "", Quiet = "", Key = "", Location = "", Icon = ""; public long SizeKb; public bool Hklm, V64;
        public bool IsSystem;                // componente de Windows, actualización o entrada oculta (SystemComponent / ParentKeyName / sin nombre de desinstalación)
        public DateTime? Installed;          // fecha de instalación si el programa la registró (para resaltar los recientes)
        public DateTime? InstallTime;        // hora exacta de instalación (creación de su carpeta), la anota el asistente antes de desinstalar
        // Ruta completa de su clave de «Uninstall» (para quitarla o comprobar si sigue ahí)
        public string RegPath { get { return (Hklm ? @"HKLM\" : @"HKCU\") + @"SOFTWARE\" + (Hklm && !V64 ? @"WOW6432Node\" : "") + @"Microsoft\Windows\CurrentVersion\Uninstall\" + Key; } }
    }

    static class ProgCore
    {
        public static List<ProgInfo> List() { return List(false); }

        // includeSystem = true: incluye actualizaciones, componentes de Windows y entradas ocultas (marcadas con IsSystem)
        public static List<ProgInfo> List(bool includeSystem)
        {
            var l = new List<ProgInfo>(); var seen = new HashSet<string>();
            Action<RegistryHive, RegistryView> scan = delegate (RegistryHive h, RegistryView v)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(h, v)) using (var u = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (u == null) return;
                        foreach (string n in u.GetSubKeyNames())
                            using (var k = u.OpenSubKey(n))
                            {
                                string name = Convert.ToString(k.GetValue("DisplayName")); if (string.IsNullOrWhiteSpace(name)) continue;
                                bool sys = false; try { sys = Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1 || k.GetValue("ParentKeyName") != null; } catch { }
                                string us = Convert.ToString(k.GetValue("UninstallString"));
                                if (sys && !includeSystem) continue;
                                if (string.IsNullOrEmpty(us)) { if (!includeSystem) continue; sys = true; }       // sin desinstalador: solo se ofrece en «Sistema y ocultos» (para forzar el borrado)
                                string key = name + "|" + Convert.ToString(k.GetValue("DisplayVersion")); if (!seen.Add(key)) continue;
                                string d = Convert.ToString(k.GetValue("InstallDate")); DateTime? inst = null;
                                if (d.Length == 8) { DateTime dt; if (DateTime.TryParseExact(d, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt)) inst = dt; d = d.Substring(6, 2) + "/" + d.Substring(4, 2) + "/" + d.Substring(0, 4); }
                                long sz = 0; try { sz = Convert.ToInt64(k.GetValue("EstimatedSize", 0)); } catch { }
                                l.Add(new ProgInfo { Name = name, Version = Convert.ToString(k.GetValue("DisplayVersion")), Publisher = Convert.ToString(k.GetValue("Publisher")), Date = d, Installed = inst, Uninstall = us, Quiet = Convert.ToString(k.GetValue("QuietUninstallString")), SizeKb = sz, Key = n, Hklm = h == RegistryHive.LocalMachine, V64 = v == RegistryView.Registry64,
                                    Location = FirstPath(k, "InstallLocation", "Inno Setup: App Path", "InstallDir"), Icon = Convert.ToString(k.GetValue("DisplayIcon")), IsSystem = sys });
                            }
                    }
                }
                catch { }
            };
            scan(RegistryHive.LocalMachine, RegistryView.Registry64); scan(RegistryHive.LocalMachine, RegistryView.Registry32); scan(RegistryHive.CurrentUser, RegistryView.Registry64);
            return l.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Primer valor con ruta (InstallLocation; si falta, el que dejan Inno Setup u otros instaladores)
        static string FirstPath(RegistryKey k, params string[] names)
        {
            foreach (string n in names) { string v = Convert.ToString(k.GetValue(n)).Trim().Trim('"'); if (v.Length > 3) return v; }
            return "";
        }

        public enum Kind { Other, Msi, Inno, Nsis }

        // Tipo de desinstalador: MSI por el comando; Inno y NSIS por la firma que llevan dentro del .exe
        public static Kind Detect(ProgInfo p)
        {
            string us = p.Uninstall ?? "";
            if (us.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0 && Regex.IsMatch(us, @"\{[0-9A-Fa-f\-]{36}\}")) return Kind.Msi;
            string exe = ExePath(us); if (exe.Length == 0 || !File.Exists(exe)) return Kind.Other;
            if (Regex.IsMatch(Path.GetFileName(exe), @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase)) return Kind.Inno;
            try
            {
                using (var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buf = new byte[Math.Min(fs.Length, 4 * 1024 * 1024)]; int n = fs.Read(buf, 0, buf.Length);
                    string s = Encoding.ASCII.GetString(buf, 0, n);
                    if (s.Contains("Nullsoft") || s.Contains("NSIS Error")) return Kind.Nsis;
                    if (s.Contains("Inno Setup")) return Kind.Inno;
                }
            }
            catch { }
            return Kind.Other;
        }

        // Ruta del .exe de un comando («"C:\x\uninst.exe" /arg» o «C:\x\uninst.exe /arg»)
        public static string ExePath(string cmd)
        {
            string s = (cmd ?? "").Trim(); if (s.Length == 0) return "";
            if (s.StartsWith("\"")) { int e = s.IndexOf('"', 1); return e > 0 ? s.Substring(1, e - 1) : s.Trim('"'); }
            var m = Regex.Match(s, @"^(.+?\.exe)", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : s.Split(' ')[0];
        }

        public static string Command(ProgInfo p, bool quiet)
        {
            string us = p.Uninstall; var m = Regex.Match(us, @"\{[0-9A-Fa-f\-]{36}\}");
            var kind = Detect(p);
            if (kind == Kind.Msi) return "msiexec.exe /x " + m.Value + (quiet ? " /qn /norestart" : "");
            // NSIS: el desinstalador se copia a %TEMP% y termina al instante; «_?=carpeta» hace que corra en su sitio y ESPERE hasta acabar
            if (kind == Kind.Nsis)
            {
                string exe = ExePath(us); string dir = Path.GetDirectoryName(exe);
                if (us.IndexOf("_?=", StringComparison.Ordinal) < 0) us = "\"" + exe + "\"" + us.Substring(us.StartsWith("\"") ? exe.Length + 2 : exe.Length) + (quiet ? " /S" : "") + " _?=" + dir;
                else if (quiet) us = us.Replace("_?=", "/S _?=");
                return us;
            }
            if (!quiet) return us;
            if (!string.IsNullOrEmpty(p.Quiet)) return p.Quiet;
            if (kind == Kind.Inno) return us + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            return null;
        }
    }

    // (Programas de inicio está en StartupTools.cs)

    // (Kit post-formateo está en Tools_Cards.cs)

    // ============================================================ RESPALDO DE DATOS DEL CLIENTE
    // Reg = nombre del valor en "User Shell Folders" donde Windows guarda la ruta REAL de esa carpeta (puede estar movida a otro disco u OneDrive)
    class BackupItem { public string Name, Rel, Reg; public string[] ExcludeDirs; public BackupItem(string n, string r, params string[] x) { Name = n; Rel = r; ExcludeDirs = x; } public BackupItem Known(string reg) { Reg = reg; return this; } }
    // Perfil de usuario a respaldar: nombre y carpeta (en cualquier disco)
    class BackupProfile { public string Name, Path; public override string ToString() { return string.Equals(Path, System.IO.Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") + @"\Users", Name), StringComparison.OrdinalIgnoreCase) ? Name : Name + "   (" + Path + ")"; } }

    class BackupForm : ToolBase
    {
        static readonly BackupItem[] Items = {
            new BackupItem("Escritorio", "Desktop").Known("Desktop"), new BackupItem("Documentos", "Documents").Known("Personal"), new BackupItem("Descargas", "Downloads").Known("{374DE290-123F-4565-9164-39C4925E467B}|{7D83EE9B-2244-4E70-B1F5-5393042AF1E4}"),
            new BackupItem("Imágenes", "Pictures").Known("My Pictures"), new BackupItem("Música", "Music").Known("My Music"), new BackupItem("Videos", "Videos").Known("My Video"), new BackupItem("Favoritos", "Favorites").Known("Favorites"),
            new BackupItem("Firefox (perfiles)", @"AppData\Roaming\Mozilla\Firefox", "cache2"),
            new BackupItem("Firmas de Outlook", @"AppData\Roaming\Microsoft\Signatures"),
            new BackupItem("Notas adhesivas", @"AppData\Local\Packages\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe\LocalState") };

        ComboBox cUser; TextBox tDest; CardList lv; SummaryStrip strip; PBar pbar; RichTextBox log; Panel logHost; Label st; Button bSim, bRun, bRes, bOpen, bDetail; volatile bool busy;
        readonly Dictionary<BackupItem, long> sizes = new Dictionary<BackupItem, long>(); int sizeGen; string lastRoot; DateTime sizesAt;

        public BackupForm() : base("Respaldo de datos del cliente", "Copia (y restaura) escritorio, documentos y perfiles de navegador. Los tamaños se calculan solos", 1180, 740)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(62) };
            top.Controls.Add(new Label { Text = "Usuario", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(6)) });
            cUser = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(12), Sc(22)), Width = Sc(260), DropDownWidth = Sc(520) };
            var bOther = Btn("…", false, 36); bOther.Location = new Point(Sc(278), Sc(19));
            top.Controls.Add(bOther);
            top.Controls.Add(new Label { Text = "Guardar en (disco externo o red)", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(330), Sc(6)) });
            tDest = new TextBox { Location = new Point(Sc(330), Sc(22)), Width = Sc(470) };
            var bBrowse = Btn("Elegir…", false, 90); bBrowse.Location = new Point(Sc(810), Sc(19));
            top.Controls.AddRange(new Control[] { cUser, tDest, bBrowse });
            top.Resize += delegate { bBrowse.Left = top.ClientSize.Width - Sc(12) - bBrowse.Width; tDest.Width = Math.Max(Sc(120), bBrowse.Left - Sc(8) - tDest.Left); };
            foreach (var bp in FindProfiles()) cUser.Items.Add(bp);
            int ix = -1; for (int i = 0; i < cUser.Items.Count; i++) if (string.Equals(((BackupProfile)cUser.Items[i]).Path, Environment.GetEnvironmentVariable("USERPROFILE"), StringComparison.OrdinalIgnoreCase)) ix = i;
            cUser.SelectedIndex = ix >= 0 ? ix : (cUser.Items.Count > 0 ? 0 : -1);
            // «…» = apuntar a mano a la carpeta de un usuario (otro disco, Windows viejo montado, etc.)
            bOther.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = "Carpeta del usuario (la que contiene Desktop, Documents, AppData…)" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string path = d.SelectedPath.TrimEnd('\\'); if (path.Length < 3) path = d.SelectedPath;
                    for (int i = 0; i < cUser.Items.Count; i++) if (string.Equals(((BackupProfile)cUser.Items[i]).Path, path, StringComparison.OrdinalIgnoreCase)) { cUser.SelectedIndex = i; return; }
                    cUser.Items.Add(new BackupProfile { Name = Path.GetFileName(path).Length > 0 ? Path.GetFileName(path) : path.Replace(":", "").Replace("\\", ""), Path = path }); cUser.SelectedIndex = cUser.Items.Count - 1;
                }
            };

            strip = new SummaryStrip(Sc); strip.Set("…", "calculando lo que se va a copiar", "", Brand.Green);
            pbar = new PBar(Sc) { Visible = false };
            lv = new CardList(Sc) { MinCardWidth = 330 };
            string[] glyphs = { "", "", "", "", "", "", "", "", "", "" };      // escritorio, documentos, descargas, imágenes, música, videos, favoritos, navegador, firmas, notas
            for (int gi = 0; gi < Items.Length; gi++)
            {
                var it = Items[gi]; bool dflt = it.Rel.IndexOf("AppData") < 0 || it.Name.StartsWith("Firmas");
                var c = lv.Add(it.Name, "", glyphs[Math.Min(gi, glyphs.Length - 1)], it, dflt); if (!dflt) c.SetBadge("Opcional", 0);
                c.CheckedChanged += delegate { UpdateStrip(); };
            }
            var lvHost = new Panel { Dock = DockStyle.Fill }; lvHost.Controls.Add(lv);
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            logHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(180), Padding = new Padding(Sc(12), Sc(2), Sc(12), Sc(6)), BackColor = Brand.Bg, Visible = false }; logHost.Controls.Add(logFrame);      // detalle técnico: solo si se pide
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bSim = Btn("Simular", false, 90); bRes = Btn("Restaurar…", false, 110); bRun = Btn("Respaldar", true, 130); bOpen = Btn("Abrir carpeta del respaldo", false, 210); bDetail = Btn("Ver detalle", false, 110);
            bOpen.Visible = false;
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bSim, bRes, bRun, bOpen, bDetail, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRun, bRes, bSim, bDetail, bOpen }) { if (!b.Visible) continue; x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            bOpen.VisibleChanged += delegate { place(); };
            Compose(lvHost, logHost, bar, pbar, strip, top); place();

            cUser.SelectedIndexChanged += delegate { ShowPaths(); AutoSizes(); };
            tDest.TextChanged += delegate { UpdateStrip(); };
            bBrowse.Click += delegate { using (var d = new FolderBrowserDialog { Description = "Carpeta donde guardar el respaldo" }) if (d.ShowDialog(this) == DialogResult.OK) tDest.Text = d.SelectedPath; };
            bSim.Click += delegate { Backup(true); };
            bRun.Click += delegate { Backup(false); };
            bRes.Click += delegate { Restore(); };
            bDetail.Click += delegate { logHost.Visible = !logHost.Visible; bDetail.Text = logHost.Visible ? "Ocultar detalle" : "Ver detalle"; place(); };
            bOpen.Click += delegate { try { if (lastRoot != null && Directory.Exists(lastRoot)) Process.Start("explorer.exe", "\"" + lastRoot + "\""); } catch { } };
            ShowPaths();
            Shown += delegate { place(); AutoSizes(); };
        }

        string Profile() { return cUser.SelectedIndex < 0 ? null : ((BackupProfile)cUser.SelectedItem).Path; }
        string UserName() { return cUser.SelectedIndex < 0 ? "" : ((BackupProfile)cUser.SelectedItem).Name; }

        // Perfiles de TODOS los discos: los registrados en Windows (ProfileList, donde sea que estén) + \Users de cada disco fijo
        // (por ejemplo un Windows viejo conectado como segundo disco).
        static List<BackupProfile> FindProfiles()
        {
            var r = new List<BackupProfile>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate (string path)
            {
                try
                {
                    path = Environment.ExpandEnvironmentVariables(path ?? "").TrimEnd('\\'); if (path.Length < 4 || !Directory.Exists(path) || !seen.Add(path)) return;
                    string n = Path.GetFileName(path); string[] skip = { "Public", "Default", "Default User", "All Users", "defaultuser0", "WsiAccount" };
                    if (skip.Contains(n, StringComparer.OrdinalIgnoreCase) || path.IndexOf(@"\systemprofile", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf(@"\ServiceProfiles", StringComparison.OrdinalIgnoreCase) >= 0) return;
                    r.Add(new BackupProfile { Name = n, Path = path });
                }
                catch { }
            };
            try { using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")) if (pl != null) foreach (string sid in pl.GetSubKeyNames()) using (var k = pl.OpenSubKey(sid)) if (k != null) add(Convert.ToString(k.GetValue("ProfileImagePath"))); } catch { }
            try { foreach (var dr in DriveInfo.GetDrives()) if (dr.DriveType == DriveType.Fixed && dr.IsReady) { string u = Path.Combine(dr.RootDirectory.FullName, "Users"); if (Directory.Exists(u)) foreach (string d in Directory.GetDirectories(u)) add(d); } } catch { }
            return r.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Ruta REAL de cada carpeta del usuario: Windows la guarda en su registro (User Shell Folders) y el técnico o OneDrive pueden haberla movido
        // a otro disco. Si el usuario no ha iniciado sesión se carga su NTUSER.DAT un momento (reg load) y se descarga.
        static readonly Dictionary<string, Dictionary<string, string>> ShellCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, string> LoadShell(string profile)
        {
            Dictionary<string, string> m;
            if (ShellCache.TryGetValue(profile, out m)) return m;
            m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            const string Sub = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
            Action<RegistryKey> read = delegate (RegistryKey k)
            {
                if (k == null) return;
                foreach (string v in k.GetValueNames())
                {
                    string s = k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string; if (string.IsNullOrEmpty(s)) continue;
                    s = Regex.Replace(s, "%USERPROFILE%", profile.Replace("$", "$$"), RegexOptions.IgnoreCase);
                    if (s.IndexOf('%') >= 0) continue;                      // variable que no se puede resolver para otro usuario: se usa la ruta normal
                    m[v] = s;
                }
            };
            try
            {
                string sid = null;
                using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    if (pl != null) foreach (string s in pl.GetSubKeyNames()) using (var k = pl.OpenSubKey(s)) if (k != null && string.Equals(Convert.ToString(k.GetValue("ProfileImagePath")).TrimEnd('\\'), profile, StringComparison.OrdinalIgnoreCase)) { sid = s; break; }
                bool ok = false;
                if (sid != null) using (var k = Registry.Users.OpenSubKey(sid + "\\" + Sub)) if (k != null) { read(k); ok = true; }      // sesión cargada
                if (!ok)
                {
                    string dat = Path.Combine(profile, "NTUSER.DAT");
                    if (File.Exists(dat) && Sys.Run("reg.exe", "load HKU\\GT_RESPALDO \"" + dat + "\"", null, 20000, false) == 0)
                    {
                        try { using (var k = Registry.Users.OpenSubKey("GT_RESPALDO\\" + Sub)) read(k); }
                        finally { for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); if (Sys.Run("reg.exe", "unload HKU\\GT_RESPALDO", null, 20000, false) == 0) break; Thread.Sleep(400); } }
                    }
                }
            }
            catch { }
            ShellCache[profile] = m; return m;
        }

        // Carpeta de origen de un elemento para ese perfil: la real del registro si existe, si no la clásica dentro del perfil
        static string Src(string profile, BackupItem b)
        {
            if (b.Reg != null)
            {
                var map = LoadShell(profile);
                foreach (string name in b.Reg.Split('|')) { string v; if (map.TryGetValue(name, out v) && Directory.Exists(v)) return v; }    // Reg admite varios nombres alternos separados por |
            }
            return Path.Combine(profile, b.Rel);
        }
        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }

        void ShowPaths()
        {
            string p = Profile(); if (p == null) return;
            foreach (var c in lv.Cards) { var b = (BackupItem)c.Data; string src = Src(p, b); bool ex = Directory.Exists(src); c.Sub = src; c.SetRight(ex ? "calculando…" : "no existe", ex ? 0 : 2); }
        }

        // ---- tamaños: se calculan solos (al abrir y al cambiar de usuario), en segundo plano y de uno en uno
        void AutoSizes()
        {
            string p = Profile(); if (p == null) return;
            int gen = ++sizeGen; lock (sizes) sizes.Clear(); UpdateStrip();
            var cards = lv.Cards.ToList();
            var th = Brand.Work(this, delegate ()
            {
                int hecho = 0; Brand.Percent(this, 0);
                foreach (var card in cards)
                {
                    if (gen != sizeGen || IsDisposed) return;
                    var b = (BackupItem)card.Data; string src = Src(p, b); Brand.Status(this, "Midiendo " + b.Name); Brand.Percent(this, hecho++ * 100 / cards.Count);
                    if (!Directory.Exists(src)) continue;
                    long c = 0; long s = SpaceScanner.DirSize(src, ref c, delegate { return IsDisposed || gen != sizeGen; });
                    if (gen != sizeGen) return;
                    lock (sizes) sizes[b] = s;
                    UI(delegate { if (gen != sizeGen) return; card.SetRight(Sys.Fmt(s), s > 5368709120L ? 2 : 0); UpdateStrip(); });
                }
                UI(delegate { if (gen == sizeGen) { sizesAt = DateTime.Now; UpdateStrip(); } });
            });
            th.IsBackground = true; th.Start();
        }

        static long FreeAt(string dest)
        {
            try { string root = Path.GetPathRoot(Path.GetFullPath(dest)); if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\")) return -1; return new DriveInfo(root).AvailableFreeSpace; } catch { return -1; }
        }

        void UpdateStrip()
        {
            if (busy) return;
            long sum = 0; int n = 0, medidos = 0, total = lv.Cards.Count();
            lock (sizes) foreach (var c in lv.Checked) { n++; long s; if (sizes.TryGetValue((BackupItem)c.Data, out s)) { sum += s; medidos++; } }
            bool pend = lv.Checked.Any(c => { lock (sizes) return !sizes.ContainsKey((BackupItem)c.Data) && Directory.Exists(Src(Profile() ?? "", (BackupItem)c.Data)); });
            string dest = tDest == null ? "" : tDest.Text.Trim(); long free = dest.Length > 0 ? FreeAt(dest) : -1;
            string hint = n + " de " + total + " carpetas marcadas";
            Color col = Brand.Green;
            if (free >= 0) { hint += "  ·  el destino tiene " + Sys.Fmt(free) + " libres"; if (!pend && sum > free) { hint += "  ⚠ NO CABE"; col = Color.FromArgb(190, 35, 30); } }
            else if (dest.Length == 0) hint += "  ·  elige dónde guardar el respaldo";
            strip.Set(Sys.Fmt(sum) + (pend ? "…" : ""), pend ? "midiendo lo que se va a copiar" : n == 0 ? "nada marcado para copiar" : "es lo que se copiará", hint, n == 0 ? Brand.Muted : col);
        }

        static string Q(string s) { return "\"" + s.TrimEnd('\\') + "\""; }

        // /NFL /NDL: sin lista de archivos (el resultado se resume por carpeta); /BYTES: cifras exactas para el resumen
        static string RoboArgs(string src, string dst, BackupItem b, bool dry)
        {
            string x = b.ExcludeDirs != null && b.ExcludeDirs.Length > 0 ? " /XD " + string.Join(" ", b.ExcludeDirs.Select(d => Q(d)).ToArray()) : "";
            return Q(src) + " " + Q(dst) + " /E /XJ /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NP /NFL /NDL /NJH /BYTES /MT:8 /XF Thumbs.db desktop.ini" + x + (dry ? " /L" : "");
        }

        // Resumen de robocopy: busca las líneas de totales «Dirs / Files / Bytes» (con o sin idioma) → [archivos, copiados, omitidos, fallidos, bytes copiados]
        class Stat { public long Files, Copied, Skipped, Failed, Bytes; public List<string> Errors = new List<string>(); }
        static readonly System.Text.RegularExpressions.Regex Tot = new System.Text.RegularExpressions.Regex(@"^\s*[^:\d]+:\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*$");
        static void Feed(Stat s, List<long[]> rows, string line)
        {
            var m = Tot.Match(line);
            if (m.Success) { rows.Add(new[] { long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value), long.Parse(m.Groups[4].Value), long.Parse(m.Groups[5].Value) }); return; }
            if (line.IndexOf("ERROR", StringComparison.Ordinal) >= 0 && s.Errors.Count < 40) s.Errors.Add(line.Trim());
        }
        static Stat Finish(Stat s, List<long[]> rows)
        {
            // filas en este orden: Dirs, Files, Bytes (columnas: total, copiados, omitidos, no coinciden, fallidos)
            if (rows.Count >= 3) { var f = rows[1]; var by = rows[2]; s.Files = f[0]; s.Copied = f[1]; s.Skipped = f[2]; s.Failed = f[4]; s.Bytes = by[1]; }
            return s;
        }

        static string Plural(long n, string one, string many) { return n.ToString("N0") + " " + (n == 1 ? one : many); }

        // Pone el progreso en la ventana: barra grande + barra de la cabecera con el mismo porcentaje
        void Progress(int pct, string label, string extra) { UI(delegate { pbar.Set(pct, label, extra); }); Brand.Percent(this, pct); Brand.Status(this, label); }

        void SetBusy(bool on)
        {
            busy = on; bRun.Enabled = bSim.Enabled = bRes.Enabled = !on; cUser.Enabled = tDest.Enabled = !on;
            pbar.Active = on; if (on) { pbar.Visible = true; bOpen.Visible = false; }
        }

        void Backup(bool dry)
        {
            if (busy) return; string p = Profile(); string dest = tDest.Text.Trim();
            if (p == null || dest == "") { st.Text = "Elige el usuario y la carpeta de destino"; return; }
            var cards = lv.Checked.Where(c => Directory.Exists(Src(p, (BackupItem)c.Data))).ToList();
            if (cards.Count == 0) { st.Text = "No hay nada que copiar"; return; }
            long sumKnown; lock (sizes) sumKnown = cards.Where(c => sizes.ContainsKey((BackupItem)c.Data)).Sum(c => sizes[(BackupItem)c.Data]);
            long free = FreeAt(dest);
            if (!dry && free >= 0 && sumKnown > free && GigaBox.Show(this, "Lo marcado ocupa " + Sys.Fmt(sumKnown) + " y el destino solo tiene " + Sys.Fmt(free) + " libres.\n\n¿Intentar copiar de todas formas?", "Poco espacio en el destino", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string root = Path.Combine(dest, Environment.MachineName + "_" + UserName() + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
            sizeGen++;                                                        // detiene el cálculo automático si seguía en marcha
            log.Clear(); SetBusy(true); st.Text = dry ? "Simulando…" : "Copiando…"; foreach (var c in cards) c.SetRight("en espera", 0);
            strip.Set("…", dry ? "simulando (no se copia nada)" : "respaldando", "no desconectes el disco de destino hasta que termine", Brand.Green);
            var th = Brand.Work(this, delegate ()
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); long copiedBytes = 0, copiedFiles = 0; int okItems = 0, badItems = 0; var plan = cards.Select(c => new { card = c, b = (BackupItem)c.Data }).ToList();
                try
                {
                    L((dry ? "SIMULACIÓN (no se copia nada) → " : "Respaldo → ") + root);
                    if (!dry) { Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "Respaldo_info.txt"), "Equipo: " + Environment.MachineName + "\r\nUsuario: " + UserName() + "\r\nCarpeta de origen: " + p + "\r\nFecha: " + DateTime.Now + "\r\nElementos: " + string.Join(", ", plan.Select(x => x.b.Name).ToArray()) + "\r\n", Encoding.UTF8); }
                    // tamaño de cada carpeta (casi siempre ya está medido; si no, se mide ahora) para poder dar un porcentaje real
                    Progress(0, "Preparando…", "");
                    var size = new Dictionary<BackupItem, long>();
                    foreach (var x in plan)
                    {
                        long s; lock (sizes) { if (!sizes.TryGetValue(x.b, out s)) s = -1; }
                        if (s < 0) { long c0 = 0; s = SpaceScanner.DirSize(Src(p, x.b), ref c0, delegate { return IsDisposed; }); }
                        size[x.b] = s;
                    }
                    long total = Math.Max(1, size.Values.Sum()), done = 0; int n = 0;
                    foreach (var x in plan)
                    {
                        n++; var b = x.b; var card = x.card; string label = (dry ? "Simulando " : "Copiando ") + b.Name + " (" + n + " de " + plan.Count + ")";
                        UI(delegate { card.SetRight("copiando…", 0); });
                        Progress((int)(done * 100 / total), label, Sys.Fmt(done) + " de " + Sys.Fmt(total));
                        string dst = Path.Combine(root, b.Name.Replace(" (perfil)", "").Replace(" (perfiles)", ""));
                        // mientras robocopy copia, se mide cuánto va ya en el destino para mover la barra
                        long cur = 0; bool polling = false; long itemSize = size[b];
                        System.Threading.Timer tm = null;
                        if (!dry) tm = new System.Threading.Timer(delegate
                        {
                            if (polling) return; polling = true;
                            try { long c1 = 0; long s2 = SpaceScanner.DirSize(dst, ref c1, delegate { return false; }); cur = Math.Min(s2, itemSize); Progress((int)(Math.Min(total, done + cur) * 100 / total), label, Sys.Fmt(Math.Min(total, done + cur)) + " de " + Sys.Fmt(total)); }
                            catch { }
                            finally { polling = false; }
                        }, null, 800, 900);
                        var stat = new Stat(); var rows = new List<long[]>();
                        int rc = Sys.Run("robocopy.exe", RoboArgs(Src(p, b), dst, b, dry), delegate (string s) { Feed(stat, rows, s); }, 6 * 3600000, false);
                        if (tm != null) tm.Dispose();
                        Finish(stat, rows); done += itemSize; copiedBytes += stat.Bytes; copiedFiles += stat.Copied;
                        bool bad = rc >= 8 || stat.Failed > 0;
                        if (bad) badItems++; else okItems++;
                        string res = dry ? (stat.Copied > 0 ? "se copiarían " + Plural(stat.Copied, "archivo", "archivos") + " · " + Sys.Fmt(stat.Bytes) : "nada nuevo que copiar")
                                         : (stat.Copied > 0 ? Sys.Fmt(stat.Bytes) + " · " + Plural(stat.Copied, "archivo", "archivos") : (stat.Skipped > 0 ? "ya estaba al día" : "vacía"));
                        UI(delegate { card.SetRight(bad ? "⚠ " + (stat.Failed > 0 ? Plural(stat.Failed, "error", "errores") : "con errores") : "✔ " + res, bad ? 2 : 1); });
                        L("[" + b.Name + "] " + (dry ? "se copiarían " : "copiados ") + stat.Copied.ToString("N0") + " de " + stat.Files.ToString("N0") + " archivos (" + Sys.Fmt(stat.Bytes) + "), omitidos " + stat.Skipped.ToString("N0") + ", fallidos " + stat.Failed.ToString("N0") + (rc >= 8 ? "  ·  robocopy código " + rc : ""));
                        foreach (string er in stat.Errors) L("    " + er);
                        Progress((int)(Math.Min(total, done) * 100 / total), label, Sys.Fmt(Math.Min(total, done)) + " de " + Sys.Fmt(total));
                    }
                    L(""); L(badItems == 0 ? "✔ Terminado sin errores." : "⚠ Terminado con " + badItems + " carpetas con errores.");
                }
                catch (Exception ex) { L("ERROR: " + ex.Message); badItems++; }
                string took = sw.Elapsed.TotalMinutes >= 1 ? (int)sw.Elapsed.TotalMinutes + " min " + sw.Elapsed.Seconds + " s" : sw.Elapsed.Seconds + " s";
                UI(delegate
                {
                    SetBusy(false); lastRoot = dry ? null : root; bOpen.Visible = !dry && Directory.Exists(root);
                    pbar.Set(100, badItems == 0 ? (dry ? "Simulación terminada" : "Respaldo terminado") : "Terminado con avisos", took); pbar.Active = false;
                    strip.Set(Sys.Fmt(copiedBytes), dry ? "se copiarían (simulación)" : (badItems == 0 ? "copiados correctamente" : "copiados, con avisos"),
                        okItems + " de " + plan.Count + " carpetas sin problema  ·  " + Plural(copiedFiles, "archivo", "archivos") + "  ·  " + took + (dry ? "" : "  ·  " + root), badItems == 0 ? Brand.Green : Color.FromArgb(190, 110, 0));
                    st.Text = "Listo";
                    Brand.Done(this, dry ? "Simulación terminada" : badItems == 0 ? "Respaldo terminado" : "Respaldo terminado, con avisos",
                        Sys.Fmt(copiedBytes) + (dry ? " se copiarían" : " copiados") + " (" + Plural(copiedFiles, "archivo", "archivos") + ").\n" + okItems + " de " + plan.Count + " carpetas sin problema." +
                        (dry ? "" : "\nGuardado en: " + root) + (badItems > 0 ? "\nRevisa en el registro las carpetas con errores." : ""), badItems == 0);
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Restore()
        {
            if (busy) return; string p = Profile(); if (p == null) return;
            string src; using (var d = new FolderBrowserDialog { Description = "Carpeta del respaldo (la que contiene Escritorio, Documentos…)" }) { if (d.ShowDialog(this) != DialogResult.OK) return; src = d.SelectedPath; }
            var plan = Items.Select(b => new { b, dir = Path.Combine(src, b.Name.Replace(" (perfil)", "").Replace(" (perfiles)", "")) }).Where(x => Directory.Exists(x.dir)).ToList();
            if (plan.Count == 0) { GigaBox.Show(this, "Esa carpeta no parece un respaldo de GigaTech.", "Restaurar"); return; }
            if (GigaBox.Show(this, "Se copiará hacia el perfil de " + UserName() + " (" + p + "):\n\n" + string.Join("\n", plan.Select(x => "  • " + x.b.Name).ToArray()) + "\n\nLos archivos existentes más antiguos se reemplazan. Cierra Chrome/Edge/Firefox antes. ¿Continuar?", "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            sizeGen++; log.Clear(); SetBusy(true); st.Text = "Restaurando…";
            var cardOf = lv.Cards.ToDictionary(c => (BackupItem)c.Data);
            foreach (var x in plan) cardOf[x.b].SetRight("en espera", 0);
            strip.Set("…", "restaurando", "cierra los navegadores y no apagues el equipo", Brand.Green);
            var th = Brand.Work(this, delegate ()
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); long bytes = 0, files = 0; int bad = 0, n = 0;
                try
                {
                    Progress(0, "Midiendo el respaldo…", "");
                    var size = plan.ToDictionary(x => x.b, x => { long c0 = 0; return SpaceScanner.DirSize(x.dir, ref c0, delegate { return IsDisposed; }); });
                    long total = Math.Max(1, size.Values.Sum()), done = 0;
                    foreach (var x in plan)
                    {
                        n++; var card = cardOf[x.b]; string label = "Restaurando " + x.b.Name + " (" + n + " de " + plan.Count + ")";
                        UI(delegate { card.SetRight("copiando…", 0); }); Progress((int)(done * 100 / total), label, Sys.Fmt(done) + " de " + Sys.Fmt(total));
                        var stat = new Stat(); var rows = new List<long[]>();
                        int rc = Sys.Run("robocopy.exe", Q(x.dir) + " " + Q(Src(p, x.b)) + " /E /XJ /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NP /NFL /NDL /NJH /BYTES /MT:8", delegate (string s) { Feed(stat, rows, s); }, 6 * 3600000, false);
                        Finish(stat, rows); done += size[x.b]; bytes += stat.Bytes; files += stat.Copied; bool b2 = rc >= 8 || stat.Failed > 0; if (b2) bad++;
                        UI(delegate { card.SetRight(b2 ? "⚠ con errores" : "✔ " + (stat.Copied > 0 ? Sys.Fmt(stat.Bytes) + " · " + Plural(stat.Copied, "archivo", "archivos") : "ya estaba al día"), b2 ? 2 : 1); });
                        L("[" + x.b.Name + "] restaurados " + stat.Copied.ToString("N0") + " de " + stat.Files.ToString("N0") + " archivos (" + Sys.Fmt(stat.Bytes) + "), omitidos " + stat.Skipped.ToString("N0") + ", fallidos " + stat.Failed.ToString("N0"));
                        foreach (string er in stat.Errors) L("    " + er);
                        Progress((int)(Math.Min(total, done) * 100 / total), label, Sys.Fmt(Math.Min(total, done)) + " de " + Sys.Fmt(total));
                    }
                    L(""); L(bad == 0 ? "✔ Restauración terminada." : "⚠ Restauración terminada con " + bad + " carpetas con errores.");
                }
                catch (Exception ex) { L("ERROR: " + ex.Message); bad++; }
                string took = sw.Elapsed.TotalMinutes >= 1 ? (int)sw.Elapsed.TotalMinutes + " min " + sw.Elapsed.Seconds + " s" : sw.Elapsed.Seconds + " s";
                UI(delegate
                {
                    SetBusy(false); pbar.Set(100, bad == 0 ? "Restauración terminada" : "Terminada con avisos", took); pbar.Active = false;
                    strip.Set(Sys.Fmt(bytes), bad == 0 ? "restaurados correctamente" : "restaurados, con avisos", plan.Count + " carpetas  ·  " + Plural(files, "archivo", "archivos") + "  ·  " + took, bad == 0 ? Brand.Green : Color.FromArgb(190, 110, 0)); st.Text = "Listo";
                    Brand.Done(this, bad == 0 ? "Restauración terminada" : "Restauración terminada, con avisos",
                        Sys.Fmt(bytes) + " restaurados (" + Plural(files, "archivo", "archivos") + ") en " + plan.Count + " carpetas." + (bad > 0 ? "\n" + bad + " carpetas tuvieron errores: revisa el registro." : ""), bad == 0);
                });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
