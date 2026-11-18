using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ HERRAMIENTAS QUE ANTES ERAN PROGRAMAS APARTE
    // Recolectar Diagnóstico y Respaldo de Impresoras son scripts de PowerShell: van incrustados en la Caja y se sacan
    // a ProgramData al usarlos (funcionan igual que sus .exe). Sin Suspensión (vigilante) y el Limpiador de Autodesk
    // están reescritos aquí en C#.
    static class Scripts
    {
        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\Scripts"); } }
        public static string PowerShell { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"); } }

        // Saca el script incrustado (se reescribe siempre: así una Caja nueva trae la versión nueva del script)
        public static string Extract(string name)
        {
            Directory.CreateDirectory(Dir);
            string path = Path.Combine(Dir, name);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("script_" + name))
            {
                if (s == null) throw new FileNotFoundException("La Caja no trae el script " + name);
                using (var f = File.Create(path)) s.CopyTo(f);
            }
            return path;
        }

        // Carpeta para guardar lo que generan (diagnósticos, respaldos): junto a la Caja si es portable (USB del técnico);
        // si la Caja está instalada, en C:\GigaTech\<sub> (misma ruta en todas las PCs y sin tocar el escritorio ni los documentos del cliente)
        public static string Root { get { return Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "GigaTech"); } }
        public static bool Portable
        {
            get
            {
                string d = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                return !(Installer.RunningInstalled || d.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase)
                         || d.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase));
            }
        }
        public static string OutputDir(string sub)
        {
            string d = Portable ? AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') : Path.Combine(Root, sub);
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }

        // Respaldo de Impresoras: es una ventana WPF propia (el script entero, sin cambios salvo la carpeta de los respaldos)
        public static void LaunchPrinters()
        {
            try
            {
                string ps1 = Extract("RespaldoImpresoras.ps1");
                var psi = new ProcessStartInfo(PowerShell, "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File \"" + ps1 + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir };
                psi.EnvironmentVariables["GT_CARPETA"] = OutputDir("Respaldos de impresoras");
                Process.Start(psi);
            }
            catch (Exception ex) { MessageBox.Show("No se pudo abrir el Respaldo de Impresoras:\n" + ex.Message, "GigaTech"); }
        }

    }

    // ============================================================ PROGRAMAS NUESTROS QUE INSTALA EL KIT (van incrustados en la Caja)
    // Calculadora científica (proyecto Utilidades\Calculadora): versión pequeña que usa el .NET 8 de escritorio del equipo.
    // Va en C:\Program Files\GigaTech\Calculadora.exe, la MISMA ruta que usa la imagen de Windows (así sirven los accesos de la imagen
    // y una PC de imagen ya sale como instalada). Accesos en Inicio y escritorio solo si no hay ya uno que apunte ahí. Sale en «Agregar o
    // quitar programas». Sus datos quedan en %AppData%\Calculadora (no se tocan al reinstalar ni al desinstalar).
    static class OwnApps
    {
        const string CalcKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\GigaTechCalculadora";
        public const string CalcFile = "Calculadora.exe", CalcUninstall = "Desinstalar Calculadora.cmd";     // la desinstalación de la Caja no los borra
        public static string CalcExe { get { return Path.Combine(Installer.Dir, CalcFile); } }
        static string OldDir { get { return Path.Combine(Installer.Dir, "Calculadora"); } }        // 1.18.1 de prueba la ponía en una subcarpeta
        public static bool CalcInstalled() { return File.Exists(CalcExe); }

        public static bool HasDesktop8()
        {
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                string d = Path.Combine(pf, @"dotnet\shared\Microsoft.WindowsDesktop.App");
                try { if (Directory.Exists(d) && Directory.GetDirectories(d, "8.*").Length > 0) return true; } catch { }
            }
            return false;
        }

        // .NET Desktop Runtime 8 desde la caché del Kit o, si no está, con winget
        static bool InstallDesktop8(Action<string> log)
        {
            var app = Kit.Apps.First(a => a.Id == "Microsoft.DotNet.DesktopRuntime.8");
            var c = Kit.Find(app);
            if (c != null) { log("   instalando .NET Desktop Runtime 8 desde la caché…"); if (Kit.InstallOk(Kit.InstallCached(c, null)) && HasDesktop8()) return true; }
            if (!Kit.HasWinget()) return false;
            log("   instalando .NET Desktop Runtime 8 con winget…");
            Sys.Run("winget.exe", "install --id " + app.Id + " -e -s winget --silent --scope machine --accept-package-agreements --accept-source-agreements --disable-interactivity", null, 1800000, false);
            return HasDesktop8();
        }

        // Accesos (.lnk) de Inicio y del escritorio público que ya apuntan a la calculadora (p. ej. los de la imagen)
        static List<string> LinksTo(string target)
        {
            var r = new List<string>();
            Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
            try
            {
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                                            Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
                {
                    string[] files; try { files = Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories); } catch { continue; }
                    foreach (var f in files)
                    {
                        try
                        {
                            object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { f });
                            string tp = (string)l.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null);
                            if (string.Equals(tp, target, StringComparison.OrdinalIgnoreCase)) r.Add(f);
                        }
                        catch { }
                    }
                }
            }
            finally { Marshal.FinalReleaseComObject(sh); }
            return r;
        }

        public static bool InstallCalc(Action<string> log)
        {
            try
            {
                if (!HasDesktop8())
                {
                    log("   necesita .NET Desktop Runtime 8 y este equipo no lo tiene");
                    if (!InstallDesktop8(log)) { log("   ✖ no se pudo instalar .NET 8 (sin internet y sin copia en la caché)"); return false; }
                    log("   ✔ .NET 8 instalado");
                }
                byte[] bytes;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app_Calculadora.exe"))
                {
                    if (s == null) { log("   ✖ esta Caja no trae la Calculadora"); return false; }
                    bytes = new byte[s.Length]; int n = 0; while (n < bytes.Length) n += s.Read(bytes, n, bytes.Length - n);
                }
                string oldExe = Path.Combine(OldDir, CalcFile);
                foreach (var p in Process.GetProcessesByName("Calculadora"))      // la instalada abierta impediría reemplazarla
                    try { string f = p.MainModule.FileName; if (string.Equals(f, CalcExe, StringComparison.OrdinalIgnoreCase) || string.Equals(f, oldExe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch { }
                Directory.CreateDirectory(Installer.Dir);
                File.WriteAllBytes(CalcExe, bytes);
                string ver = "1.0.0"; try { var fv = FileVersionInfo.GetVersionInfo(CalcExe); if (!string.IsNullOrEmpty(fv.FileVersion)) ver = new Version(fv.FileVersion).ToString(3); } catch { }

                // la versión de prueba en subcarpeta: fuera, con sus accesos
                if (Directory.Exists(OldDir))
                {
                    try { foreach (var l in LinksTo(oldExe)) File.Delete(l); } catch { }
                    try { Directory.Delete(OldDir, true); } catch { }
                }

                // accesos: si la imagen ya trae uno que apunta aquí, se respeta; si no, se crean
                string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Calculadora científica.lnk");
                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Calculadora científica.lnk");
                try
                {
                    var have = LinksTo(CalcExe);
                    if (have.Count > 0) log("   ya tiene acceso directo: " + string.Join(", ", have.Select(Path.GetFileNameWithoutExtension).Distinct().ToArray()));
                    else { Installer.Shortcut(menu, CalcExe); Installer.Shortcut(desk, CalcExe); }
                }
                catch (Exception ex) { log("   aviso: no se pudieron crear los accesos directos (" + ex.Message + ")"); }

                // desinstalador: pide admin si hace falta, cierra la calculadora y quita el .exe, los accesos y la entrada (los datos de %AppData% quedan)
                string un = Path.Combine(Installer.Dir, CalcUninstall);
                File.WriteAllLines(un, new[] {
                    "@echo off",
                    "net session >nul 2>&1 || (powershell -NoProfile -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\" & exit /b)",
                    "taskkill /im Calculadora.exe /f >nul 2>&1",
                    "ping -n 2 127.0.0.1 >nul",
                    "del /f /q \"" + CalcExe + "\" >nul 2>&1",
                    "del /f /q \"" + menu + "\" \"" + desk + "\" >nul 2>&1",
                    "reg delete \"HKLM\\" + CalcKey + "\" /f >nul 2>&1",
                    "cd /d \"%TEMP%\"",
                    "(goto) 2>nul & del /f /q \"%~f0\" & rmdir \"" + Installer.Dir + "\" 2>nul" }, Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage));

                using (var k = Registry.LocalMachine.CreateSubKey(CalcKey))
                {
                    k.SetValue("DisplayName", "Calculadora científica · GigaTech"); k.SetValue("DisplayVersion", ver); k.SetValue("Publisher", "GigaTech");
                    k.SetValue("DisplayIcon", CalcExe + ",0"); k.SetValue("InstallLocation", Installer.Dir); k.SetValue("UninstallString", "\"" + un + "\"");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(bytes.Length / 1024), RegistryValueKind.DWord);
                }
                log("   ✔ instalada (v" + ver + ") en " + CalcExe);
                return true;
            }
            catch (Exception ex) { log("   ✖ " + ex.Message); return false; }
        }
    }

    // ============================================================ RECOLECTAR DIAGNÓSTICO (script incrustado)
    class DiagForm : ActionForm
    {
        string lastFile;
        static string chosen;                                     // carpeta elegida con «Cambiar carpeta» (vale mientras la Caja esté abierta)
        static string OutDir { get { return chosen ?? Scripts.OutputDir("Diagnósticos"); } }

        public DiagForm() : base("Recolectar Diagnóstico", "Junta en un archivo los datos del equipo para revisarlos después (solo lectura)", 820, 560, 160)
        {
            StateProvider = State;
            AddAction("Recolectar ahora", delegate (Action<string> l)
            {
                string outDir = OutDir; lastFile = null;
                l("Solo lectura: no se cambia, instala ni borra nada. Tarda 1 o 2 minutos.");
                string ps1 = Scripts.Extract("RecolectarDiagnostico.ps1");
                var before = new HashSet<string>(SafeFiles(outDir));
                var psi = new ProcessStartInfo(Scripts.PowerShell, "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Sys.Oem(), StandardErrorEncoding = Sys.Oem() };
                psi.EnvironmentVariables["GT_SALIDA"] = outDir;
                int rc;
                using (var p = Process.Start(psi))
                {
                    DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e) { if (!string.IsNullOrWhiteSpace(e.Data)) l(e.Data.Trim()); };
                    p.OutputDataReceived += h; p.ErrorDataReceived += h; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(10 * 60 * 1000)) { try { p.Kill(); } catch { } l("Tiempo agotado (10 min)."); }
                    p.WaitForExit(); rc = p.ExitCode;
                }
                lastFile = SafeFiles(outDir).Where(f => !before.Contains(f) || File.GetLastWriteTime(f) > DateTime.Now.AddMinutes(-15))
                                            .OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                if (lastFile != null)
                {
                    var avisos = RunLines.Where(x => x.StartsWith("Avisos:")).ToList();
                    Result("Diagnóstico recolectado", "Archivo: " + lastFile + "  (" + Sys.Fmt(new FileInfo(lastFile).Length) + ")" +
                        (avisos.Count > 0 ? "\n" + avisos[0] : "") + "\nPulsa «Abrir carpeta del archivo» para llevártelo.", avisos.Count == 0);
                }
                else Result("No se generó el archivo del diagnóstico", "Código " + rc + ". Revisa el registro.", false);
            }, null, true, 200);
            AddAction("Abrir carpeta del archivo", delegate (Action<string> l)
            {
                string f = lastFile ?? SafeFiles(OutDir).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                try { if (f != null) Process.Start("explorer.exe", "/select,\"" + f + "\""); else Process.Start("explorer.exe", "\"" + OutDir + "\""); } catch (Exception ex) { l(ex.Message); }
            }, null, false, 200);
            AddAction("Cambiar carpeta (por ejemplo, una USB)…", delegate (Action<string> l)
            {
                string sel = null;
                Invoke((MethodInvoker)delegate
                {
                    using (var d = new FolderBrowserDialog { Description = "Carpeta donde guardar el diagnóstico", SelectedPath = OutDir, ShowNewFolderButton = true })
                        if (d.ShowDialog(this) == DialogResult.OK) sel = d.SelectedPath;
                });
                if (sel == null) { l("Sin cambios: se sigue guardando en " + OutDir); return; }
                chosen = sel; l("Desde ahora el diagnóstico se guarda en " + sel);
            }, null, false, 200);
        }

        static IEnumerable<string> SafeFiles(string dir)
        {
            try { return Directory.GetFiles(dir, "recoleccion_*.json"); } catch { return new string[0]; }
        }

        List<Item> State()
        {
            var r = new List<Item>();
            r.Add(new Item("", "Qué junta", "Sistema, CPU, RAM, GPU, discos (SMART), batería, pantallazos azules, eventos críticos y seguridad"));
            r.Add(new Item("", "Dónde se guarda", OutDir + (chosen != null ? "  (elegida a mano)" : Scripts.Portable ? "  (junto a la Caja portable)" : "")));
            r.Add(new Item("", "Permisos", Sys.IsAdmin() ? "✔ administrador (incluye SMART y temperaturas)" : "⚠ sin administrador: faltarán SMART y temperaturas"));
            var last = SafeFiles(OutDir).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            r.Add(new Item("", "Último archivo", last == null ? "ninguno todavía" : Path.GetFileName(last) + "  ·  " + File.GetLastWriteTime(last).ToString("dd/MM/yyyy HH:mm")));
            return r;
        }
    }

    // ============================================================ SIN SUSPENSIÓN: vigilante de LDPlayer (antes sin_suspension.pyw)
    // Corre oculto (CajaGigaTech.exe --vigilante). Cada 20 s mira si LDPlayer está abierto: si lo está, pide a Windows
    // mantener la pantalla y el equipo encendidos; al cerrarse, lo devuelve. No cambia ninguna configuración de energía.
    static class Vigilante
    {
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;
        const string MutexName = @"Local\SinSuspension_LDPlayer";      // el mismo que usaba el programa anterior: nunca corren dos
        const string StopName = @"Local\GigaTech_VigilanteStop";
        public const string TaskName = @"GigaTech\Vigilante LDPlayer";
        static readonly string[] Programs = { "dnplayer", "dnmultiplayerex" };

        public static void Run()
        {
            bool created; var m = new Mutex(false, MutexName, out created);
            if (!created) return;
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName))
            {
                bool awake = false;
                while (true)
                {
                    bool on = Programs.Any(n => { try { return Process.GetProcessesByName(n).Length > 0; } catch { return false; } });
                    if (on) SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);   // se repite en cada vuelta
                    else if (awake) SetThreadExecutionState(ES_CONTINUOUS);
                    awake = on;
                    if (stop.WaitOne(20000)) break;
                }
                SetThreadExecutionState(ES_CONTINUOUS);
            }
            GC.KeepAlive(m);
        }

        public static bool Running()
        {
            Mutex m; if (Mutex.TryOpenExisting(MutexName, out m)) { m.Dispose(); return true; }
            return false;
        }

        public static void Start() { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--vigilante") { UseShellExecute = false, CreateNoWindow = true }); }

        // ¿Hay un vigilante corriendo desde ese .exe? (para actualizar o desinstalar la Caja sin tocar otras versiones)
        public static bool RunningFrom(string exe)
        {
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT ExecutablePath, CommandLine FROM Win32_Process WHERE Name = 'CajaGigaTech.exe'").Get())
                    if (string.Equals(Convert.ToString(m["ExecutablePath"]), exe, StringComparison.OrdinalIgnoreCase) && Convert.ToString(m["CommandLine"]).Contains("--vigilante")) return true;
            }
            catch { }
            return false;
        }
        // Detiene solo el vigilante de la Caja (el que espera la señal), no las versiones anteriores
        public static void StopCaja()
        {
            EventWaitHandle e; if (EventWaitHandle.TryOpenExisting(StopName, out e)) { e.Set(); e.Dispose(); }
            for (int i = 0; i < 20 && Running(); i++) Thread.Sleep(150);
        }

        public static void Stop()
        {
            EventWaitHandle e; if (EventWaitHandle.TryOpenExisting(StopName, out e)) { e.Set(); e.Dispose(); }
            // las versiones anteriores, si siguen corriendo: SinSuspension.exe y el script sin_suspension.pyw (pythonw)
            foreach (var p in Process.GetProcessesByName("SinSuspension")) { try { p.Kill(); } catch { } }
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE Name LIKE 'python%' AND CommandLine LIKE '%sin_suspension%'").Get())
                    try { Process.GetProcessById(Convert.ToInt32(m["ProcessId"])).Kill(); } catch { }
            }
            catch { }
            for (int i = 0; i < 20 && Running(); i++) Thread.Sleep(150);
        }

        // Arranque con Windows: tarea al iniciar sesión con privilegios (la Caja pide administrador; un acceso en Inicio no arrancaría)
        public static string ExePath { get { return Installer.IsInstalled ? Installer.Exe : Application.ExecutablePath; } }
        public static bool AtLogon() { return Sys.Run("schtasks.exe", "/Query /TN \"" + TaskName + "\"", null, 30000, false) == 0; }
        public static void SetAtLogon(bool on, Action<string> l)
        {
            if (on) Sys.Run("schtasks.exe", "/Create /TN \"" + TaskName + "\" /TR \"\\\"" + ExePath + "\\\" --vigilante\" /SC ONLOGON /RL HIGHEST /F", l, 30000, false);
            else Sys.Run("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", l, 30000, false);
        }
    }

    // ============================================================ LIMPIADOR DE AUTODESK (antes AutodeskCleanup.exe, en Python)
    static class AdskCore
    {
        public static readonly Regex Patron = new Regex(@"autodesk|autocad|adsk|adodis|adapp|genuine ?service|adpclientservice|desktopconnector", RegexOptions.IgnoreCase);
        public static readonly Regex Estricto = new Regex(@"autodesk|autocad|adodis|\badsk", RegexOptions.IgnoreCase);
        public static readonly Regex Clases = new Regex(@"^(autocad|dwgtrueview|autodeskdgn|autolispfile|acadlt|adskidmgr|adsk\.idmgr|dwgviewr|autodesk)", RegexOptions.IgnoreCase);
        public static readonly Regex Flexnet = new Regex(@"flexnet (licensing|publisher)|fnplicensing", RegexOptions.IgnoreCase);
        public static readonly Regex Todo = new Regex(Patron + "|" + Flexnet, RegexOptions.IgnoreCase);
        public static readonly RegistryView[] Vistas = { RegistryView.Registry64, RegistryView.Registry32 };
        public const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        public static readonly string[] Pasos = { "Cerrar procesos", "Desinstalar productos", "Eliminar servicios", "Limpiar Windows Installer", "Limpiar registro", "Tareas programadas", "Eliminar archivos y carpetas" };

        public class Producto { public RegistryHive Hive; public RegistryView Vista; public string Clave, Nombre, Version, Comando; public bool Msi, SoloFlexnet; }
        public class Deteccion { public List<Producto> Productos = new List<Producto>(); public List<string> Servicios, Carpetas, Msi = new List<string>(), Registro = new List<string>(); }

        public static string E(string v, string def) { string s = Environment.GetEnvironmentVariable(v); return string.IsNullOrEmpty(s) ? def : s; }
        public static string PF { get { return E("ProgramW6432", @"C:\Program Files"); } }
        public static string PF86 { get { return E("ProgramFiles(x86)", @"C:\Program Files (x86)"); } }
        public static string PD { get { return E("ProgramData", @"C:\ProgramData"); } }
        public static string Win { get { return E("SystemRoot", @"C:\Windows"); } }
        public static string Users { get { return Path.Combine(E("SystemDrive", "C:") + "\\", "Users"); } }

        public static RegistryKey Base(RegistryHive h, RegistryView v) { return RegistryKey.OpenBaseKey(h, v); }
        public static string[] Sub(RegistryKey k) { try { return k == null ? new string[0] : k.GetSubKeyNames(); } catch { return new string[0]; } }
        public static string Val(RegistryKey k, string n) { try { var o = k == null ? null : k.GetValue(n); return o == null ? "" : Convert.ToString(o); } catch { return ""; } }
        public static bool Exists(RegistryHive h, string path, RegistryView v) { try { using (var b = Base(h, v)) using (var k = b.OpenSubKey(path)) return k != null; } catch { return false; } }

        static List<string> Perfiles()
        {
            try { return new DirectoryInfo(Users).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).Select(d => d.FullName).ToList(); } catch { return new List<string>(); }
        }

        public static List<string> CarpetasAutodesk()
        {
            var r = new List<string>();
            foreach (var p in Perfiles())
                foreach (var rel in new[] { "Autodesk", @"AppData\Local\Autodesk", @"AppData\Roaming\Autodesk", @"AppData\Local\Programs\Autodesk", @"AppData\Local\com.autodesk.cer-dialog", @"Documents\Autodesk" })
                    r.Add(Path.Combine(p, rel));
            Func<string, string> x = Environment.ExpandEnvironmentVariables;
            r.AddRange(new[] {
                Path.Combine(PF, "Autodesk"), Path.Combine(PF86, "Autodesk"),
                Path.Combine(PF, @"Common Files\Autodesk Shared"), Path.Combine(PF86, @"Common Files\Autodesk Shared"),
                Path.Combine(PF, @"Common Files\Autodesk"), Path.Combine(PF86, @"Common Files\Autodesk"),
                Path.Combine(PD, "Autodesk"), @"C:\Autodesk",
                x(@"%AppData%\Autodesk"), x(@"%LocalAppData%\Autodesk"), x(@"%LocalAppData%\Programs\Autodesk"), x(@"%LocalAppData%\com.autodesk.cer-dialog"),
                x(@"%Temp%\odis_download_dest"), x(@"%UserProfile%\Documents\Autodesk"), @"C:\Users\Public\Documents\Autodesk", @"C:\Users\Public\Autodesk",
                Path.Combine(Win, @"System32\config\systemprofile\AppData\Local\Autodesk"), Path.Combine(Win, @"System32\config\systemprofile\AppData\Roaming\Autodesk"),
                Path.Combine(PD, @"Microsoft\Windows\Start Menu\Programs\Autodesk"), x(@"%AppData%\Microsoft\Windows\Start Menu\Programs\Autodesk") });
            return r;
        }
        public static List<string> CarpetasFlexnet() { return new List<string> { Path.Combine(PF, @"Common Files\Macrovision Shared\FlexNet Publisher"), Path.Combine(PF86, @"Common Files\Macrovision Shared\FlexNet Publisher") }; }

        static string ComandoSilencioso(RegistryKey k)
        {
            string quiet = Val(k, "QuietUninstallString"); if (quiet != "") return quiet;
            string normal = Val(k, "UninstallString");
            if (normal.ToLower().Contains("adodis") && !normal.Contains(" -q")) return Regex.Replace(normal, "^(\"[^\"]+\"|\\S+)", "$1 -q");   // instalador ODIS
            return null;
        }

        public static Deteccion Detectar()
        {
            var d = new Deteccion(); var vistos = new HashSet<string>();
            foreach (var h in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var v in Vistas)
                {
                    try
                    {
                        using (var b = Base(h, v)) using (var raiz = b.OpenSubKey(Uninstall))
                            foreach (string n in Sub(raiz))
                                using (var k = raiz.OpenSubKey(n))
                                {
                                    string disp = Val(k, "DisplayName"), ed = Val(k, "Publisher");
                                    if (disp == "" || !Todo.IsMatch(disp + " " + ed)) continue;
                                    if (!vistos.Add(h + "|" + v + "|" + n)) continue;
                                    bool msi = Regex.IsMatch(n, @"^\{[0-9A-Fa-f\-]{36}\}$");
                                    d.Productos.Add(new Producto { Hive = h, Vista = v, Clave = n, Nombre = disp, Version = Val(k, "DisplayVersion"), Msi = msi,
                                        SoloFlexnet = Flexnet.IsMatch(disp) && !Patron.IsMatch(disp + " " + ed), Comando = msi ? null : ComandoSilencioso(k) });
                                }
                    }
                    catch { }
                }
            d.Productos = d.Productos.OrderBy(p => !p.Nombre.ToLower().StartsWith("autocad")).ThenBy(p => p.Nombre.ToLower()).ToList();
            foreach (var x in new[] { new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\Classes\Installer\Products" }, new { H = RegistryHive.CurrentUser, P = @"SOFTWARE\Microsoft\Installer\Products" } })
                try { using (var b = Base(x.H, RegistryView.Registry64)) using (var raiz = b.OpenSubKey(x.P)) foreach (string c in Sub(raiz)) using (var k = raiz.OpenSubKey(c)) { string n = Val(k, "ProductName"); if (Todo.IsMatch(n)) d.Msi.Add(n); } } catch { }
            d.Msi = d.Msi.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var h in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var v in Vistas)
                    if (Exists(h, @"SOFTWARE\Autodesk", v)) d.Registro.Add((h == RegistryHive.LocalMachine ? "HKLM" : "HKCU") + @"\SOFTWARE\Autodesk (" + (v == RegistryView.Registry64 ? "64" : "32") + " bits)");
            d.Servicios = Servicios(Todo);
            d.Carpetas = CarpetasAutodesk().Concat(CarpetasFlexnet()).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => Directory.Exists(c) || File.Exists(c)).ToList();
            return d;
        }

        public static List<string> Servicios(Regex patron)
        {
            var r = new List<string>();
            try
            {
                using (var raiz = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (string n in Sub(raiz))
                    {
                        string t; try { using (var k = raiz.OpenSubKey(n)) t = Val(k, "DisplayName") + " " + Val(k, "ImagePath"); } catch { continue; }
                        if (patron.IsMatch(n) || patron.IsMatch(t)) r.Add(n);
                    }
            }
            catch { }
            return r;
        }
    }

    // Los pasos de la limpieza (mismo orden y mismas reglas que el limpiador en Python)
    class AdskCleaner
    {
        const int Tiempo = 180;        // s que se espera a un desinstalador antes de cortarlo y forzar
        const int MaxDetalle = 15;
        static readonly int[] MsiOk = { 0, 1641, 3010 }, MsiNoInstalado = { 1605, 1614 };
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string a, string b, int flags);

        readonly Action<string> L; readonly Action<int, string> progress; readonly bool flex, datos, propios;
        readonly Regex patron, estricto;
        public int Servicios, Claves, Carpetas, Reinicio, Errores, Paso;
        public List<string> Productos = new List<string>();

        public AdskCleaner(Action<string> log, Action<int, string> progress, bool flex, bool datos, bool propios)
        {
            L = log; this.progress = progress; this.flex = flex; this.datos = datos; this.propios = propios;
            patron = flex ? AdskCore.Todo : AdskCore.Patron;
            estricto = new Regex(AdskCore.Estricto + (flex ? "|flexnet (licensing|publisher)|fnplicensing|macrovision" : ""), RegexOptions.IgnoreCase);
        }

        void Ok(string s) { L("✔ " + s); }
        void Info(string s) { L("   " + s); }
        void Warn(string s) { L("⚠ " + s); }
        void Error(string s) { Errores++; if (Errores <= MaxDetalle) L("✖ " + s); }
        void Prog(double frac, string text) { progress((int)((Paso + frac) * 100 / AdskCore.Pasos.Length), text); }

        // ---- procesos
        static int Ejecutar(string exe, string args, int timeoutS, out bool agotado)
        {
            agotado = false;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (p.WaitForExit(timeoutS * 1000)) return p.ExitCode;
                    agotado = true; Sys.Run("taskkill.exe", "/f /t /pid " + p.Id, null, 30000, false); return -1;
                }
            }
            catch { return int.MinValue; }
        }
        // "C:\ruta\x.exe" -args  →  exe y argumentos
        static void Partir(string cmd, out string exe, out string args)
        {
            cmd = cmd.Trim();
            if (cmd.StartsWith("\"")) { int i = cmd.IndexOf('"', 1); exe = cmd.Substring(1, i - 1); args = cmd.Substring(i + 1).Trim(); return; }
            var m = Regex.Match(cmd, @"^(.+?\.exe)\b(.*)$", RegexOptions.IgnoreCase);
            if (m.Success) { exe = m.Groups[1].Value; args = m.Groups[2].Value.Trim(); return; }
            int sp = cmd.IndexOf(' '); exe = sp < 0 ? cmd : cmd.Substring(0, sp); args = sp < 0 ? "" : cmd.Substring(sp + 1);
        }

        public void CerrarProcesos()
        {
            int self = Process.GetCurrentProcess().Id; var cerrados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName + ".exe"; if (p.Id == self || cerrados.Contains(n)) continue;
                    if (patron.IsMatch(n) || n.Equals("acad.exe", StringComparison.OrdinalIgnoreCase))
                    { progress(-1, "Cerrando " + n); Sys.Run("taskkill.exe", "/f /t /im \"" + n + "\"", null, 30000, false); cerrados.Add(n); Ok("Proceso cerrado: " + n); }
                }
                catch { }
            }
            // con otro nombre pero corriendo desde una carpeta de Autodesk
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath FROM Win32_Process").Get())
                {
                    string path = Convert.ToString(m["ExecutablePath"]), n = Convert.ToString(m["Name"]); int pid = Convert.ToInt32(m["ProcessId"]);
                    if (path == "" || pid == self || !estricto.IsMatch(path)) continue;
                    if (string.Equals(path, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) continue;
                    Sys.Run("taskkill.exe", "/f /t /pid " + pid, null, 30000, false); cerrados.Add(n); Ok("Proceso cerrado (por su ruta): " + n);
                }
            }
            catch { }
            if (cerrados.Count == 0) Info("No había procesos de Autodesk abiertos.");
        }

        public void Desinstalar(List<AdskCore.Producto> lista)
        {
            lista = lista.OrderBy(p => p.Nombre.ToLower().Contains("genuine")).ToList();      // Genuine Service al final, como indica Autodesk
            if (lista.Count == 0) Info("No hay productos de Autodesk en Programas instalados.");
            for (int i = 0; i < lista.Count; i++)
            {
                var p = lista[i]; Prog((double)i / lista.Count, "Desinstalando " + p.Nombre + " (" + (i + 1) + " de " + lista.Count + ")");
                L("▸ Desinstalando " + (p.Nombre + " " + p.Version).Trim());
                string estado = "quitado"; bool agotado = false; int? codigo = null;
                if (p.Msi) codigo = Ejecutar("msiexec.exe", "/x " + p.Clave + " /qn /norestart", Tiempo, out agotado);
                else if (p.Comando != null) { string exe, args; Partir(p.Comando, out exe, out args); codigo = Ejecutar(exe, args, Tiempo, out agotado); }
                if (agotado) Warn("El desinstalador tardó más de " + Tiempo / 60 + " min y se cortó; se fuerza la eliminación.");
                else if (codigo.HasValue && MsiOk.Contains(codigo.Value)) estado = "desinstalado";
                else if (codigo.HasValue && codigo.Value != int.MinValue && !MsiNoInstalado.Contains(codigo.Value)) Warn("El desinstalador terminó con código " + codigo + "; se fuerza la eliminación.");
                string ruta = AdskCore.Uninstall + "\\" + p.Clave;
                BorrarClave(p.Hive, ruta, p.Vista);
                if (AdskCore.Exists(p.Hive, ruta, p.Vista)) { estado = "error"; Error("No se pudo quitar " + p.Nombre); }
                else if (estado == "desinstalado") Ok("Desinstalado: " + p.Nombre); else Ok("Eliminado del sistema: " + p.Nombre);
                Productos.Add(p.Nombre + " — " + estado);
            }
            if (propios) DesinstaladoresPropios();
        }

        void DesinstaladoresPropios()
        {
            var lista = new[] {
                new[] { Path.Combine(AdskCore.PF, @"Autodesk\AdskIdentityManager\uninstall.exe"), "Autodesk Identity Manager" },
                new[] { Path.Combine(AdskCore.PF, @"Autodesk\AdODIS\V1\RemoveODIS.exe"), "Autodesk ODIS (instalador)" },
                new[] { Path.Combine(AdskCore.PF86, @"Common Files\Autodesk Shared\AdskLicensing\uninstall.exe"), "Autodesk Licensing Service" } };
            foreach (var x in lista)
            {
                if (!File.Exists(x[0])) continue;
                progress(-1, "Desinstalando " + x[1]); L("▸ Desinstalando " + x[1]);
                bool agotado; int c = Ejecutar(x[0], "--mode unattended", Tiempo, out agotado);
                if (c == 0) Ok("Desinstalado: " + x[1]);
                else Warn(x[1] + (agotado ? ": tardó más de " + Tiempo / 60 + " min y se cortó" : ": el desinstalador no terminó bien") + "; se fuerza la eliminación.");
            }
        }

        public void EliminarServicios()
        {
            var lista = AdskCore.Servicios(patron);
            if (lista.Count == 0) Info("No hay servicios de Autodesk.");
            foreach (string n in lista)
            {
                progress(-1, "Eliminando servicio " + n);
                Sys.Run("sc.exe", "stop \"" + n + "\"", null, 30000, false);
                if (Sys.Run("sc.exe", "delete \"" + n + "\"", null, 30000, false) == 0) { Servicios++; Ok("Servicio eliminado: " + n); }
                else Error("No se pudo eliminar el servicio " + n);
            }
            CerrarProcesos();      // por si algún desinstalador dejó algo corriendo
        }

        // ---- registro
        bool BorrarClave(RegistryHive h, string ruta, RegistryView v)
        {
            try
            {
                using (var b = AdskCore.Base(h, v))
                {
                    using (var k = b.OpenSubKey(ruta)) if (k == null) return false;
                    b.DeleteSubKeyTree(ruta, false); return true;
                }
            }
            catch (Exception ex) { Error("No se pudo borrar la clave " + ruta + ": " + ex.Message); return false; }
        }
        bool BorrarClave(RegistryHive h, string ruta) { return BorrarClave(h, ruta, RegistryView.Registry64); }

        public void LimpiarMsi()
        {
            var codigos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in new[] { new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\Classes\Installer\Products" }, new { H = RegistryHive.CurrentUser, P = @"SOFTWARE\Microsoft\Installer\Products" } })
            {
                var cand = new List<string[]>();
                try { using (var b = AdskCore.Base(x.H, RegistryView.Registry64)) using (var raiz = b.OpenSubKey(x.P)) foreach (string c in AdskCore.Sub(raiz)) using (var k = raiz.OpenSubKey(c)) { string n = AdskCore.Val(k, "ProductName"); if (patron.IsMatch(n)) cand.Add(new[] { c, n }); } } catch { continue; }
                foreach (var c in cand) { codigos.Add(c[0]); if (BorrarClave(x.H, x.P + "\\" + c[0])) { Claves++; Ok("Registro del instalador eliminado: " + c[1]); } }
            }
            if (codigos.Count == 0) { Info("Windows Installer no tiene restos de Autodesk."); return; }
            foreach (string c in codigos) { BorrarClave(RegistryHive.LocalMachine, @"SOFTWARE\Classes\Installer\Features\" + c); BorrarClave(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Installer\Features\" + c); }
            const string ud = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData";
            string[] sids; using (var b = AdskCore.Base(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.OpenSubKey(ud)) sids = AdskCore.Sub(k);
            foreach (string sid in sids) foreach (string c in codigos) BorrarClave(RegistryHive.LocalMachine, ud + "\\" + sid + @"\Products\" + c);
            // UpgradeCodes: cada clave lista sus productos como nombres de valor
            foreach (var x in new[] { new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\Classes\Installer\UpgradeCodes" }, new { H = RegistryHive.CurrentUser, P = @"SOFTWARE\Microsoft\Installer\UpgradeCodes" } })
            {
                string[] ups; using (var b = AdskCore.Base(x.H, RegistryView.Registry64)) using (var k = b.OpenSubKey(x.P)) ups = AdskCore.Sub(k);
                foreach (string up in ups)
                {
                    try
                    {
                        bool vaciar = false;
                        using (var b = AdskCore.Base(x.H, RegistryView.Registry64)) using (var k = b.OpenSubKey(x.P + "\\" + up, true))
                        {
                            if (k == null) continue;
                            var vals = k.GetValueNames(); var usados = vals.Where(v => codigos.Contains(v)).ToList();
                            foreach (string v in usados) k.DeleteValue(v, false);
                            vaciar = usados.Count > 0 && usados.Count == vals.Length;
                        }
                        if (vaciar && BorrarClave(x.H, x.P + "\\" + up)) Ok("Código de actualización eliminado: " + up);
                    }
                    catch { }
                }
            }
        }

        public void LimpiarRegistro()
        {
            int borradas = 0;
            foreach (var x in new[] { new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\Autodesk" }, new { H = RegistryHive.CurrentUser, P = @"SOFTWARE\Autodesk" }, new { H = RegistryHive.ClassesRoot, P = "Autodesk" } })
                foreach (var v in AdskCore.Vistas)
                {
                    progress(-1, "Eliminando clave " + x.P);
                    if (BorrarClave(x.H, x.P, v)) { borradas++; Ok("Clave eliminada: " + x.P + " (" + (v == RegistryView.Registry64 ? "64" : "32") + " bits)"); }
                }
            Claves += borradas;
            borradas += RegistroExtra();
            if (borradas == 0) Info("El registro no tiene claves de Autodesk.");
        }

        int BorrarValores(RegistryHive h, string ruta, Func<string, string, bool> coincide, RegistryView v)
        {
            int n = 0;
            try
            {
                using (var b = AdskCore.Base(h, v)) using (var k = b.OpenSubKey(ruta, true))
                {
                    if (k == null) return 0;
                    foreach (string nombre in k.GetValueNames())
                    {
                        string dato = Convert.ToString(k.GetValue(nombre, "", RegistryValueOptions.DoNotExpandEnvironmentNames));
                        if (coincide(nombre, dato)) { k.DeleteValue(nombre, false); n++; }
                    }
                }
            }
            catch { }
            return n;
        }

        static string TextoValores(RegistryKey baseKey, string ruta, int prof)
        {
            var sb = new StringBuilder();
            try
            {
                using (var k = baseKey.OpenSubKey(ruta))
                {
                    if (k == null) return "";
                    sb.Append(AdskCore.Val(k, "")).Append(' ');
                    if (prof > 0) foreach (string h in AdskCore.Sub(k)) sb.Append(TextoValores(baseKey, ruta + "\\" + h, prof - 1)).Append(' ');
                }
            }
            catch { }
            return sb.ToString();
        }

        int RegistroExtra()
        {
            int total = 0;
            // extensión de miniaturas DWG del Explorador: se desregistra antes de borrar los archivos
            foreach (string pf in new[] { AdskCore.PF, AdskCore.PF86 })
            {
                string root = Path.Combine(pf, "Autodesk"); if (!Directory.Exists(root)) continue;
                var dlls = new List<string>();
                try { foreach (var d in Directory.GetDirectories(root)) { dlls.AddRange(Directory.GetFiles(d, "AcShellExtension.dll")); foreach (var d2 in Directory.GetDirectories(d)) dlls.AddRange(Directory.GetFiles(d2, "AcShellExtension.dll")); } } catch { }
                foreach (var dll in dlls) { progress(-1, "Desregistrando extensión del Explorador"); Sys.Run("regsvr32.exe", "/u /s \"" + dll + "\"", null, 30000, false); Ok("Extensión del Explorador desregistrada: " + Path.GetFileName(dll)); }
            }
            if (flex)
                foreach (var x in new[] { new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\FLEXlm License Manager" }, new { H = RegistryHive.CurrentUser, P = @"SOFTWARE\FLEXlm License Manager" }, new { H = RegistryHive.LocalMachine, P = @"SOFTWARE\Macrovision" } })
                    foreach (var v in AdskCore.Vistas) if (BorrarClave(x.H, x.P, v)) { total++; Ok("Clave eliminada: " + x.P); }

            progress(-1, "Limpiando asociaciones de archivos");
            foreach (var x in new[] { new { H = RegistryHive.CurrentUser, V = new[] { RegistryView.Registry64 } }, new { H = RegistryHive.LocalMachine, V = AdskCore.Vistas } })
                foreach (var v in x.V)
                {
                    string[] nombres; using (var b = AdskCore.Base(x.H, v)) using (var k = b.OpenSubKey(@"SOFTWARE\Classes")) nombres = AdskCore.Sub(k).Where(n => AdskCore.Clases.IsMatch(n)).ToArray();
                    foreach (string n in nombres) if (BorrarClave(x.H, @"SOFTWARE\Classes\" + n, v)) { total++; Ok("Asociación eliminada: " + n); }
                }

            progress(-1, "Buscando objetos COM de Autodesk");
            int com = 0;
            foreach (var rama in new[] { new { R = "CLSID", P = 1 }, new { R = "TypeLib", P = 3 } })
                foreach (var v in AdskCore.Vistas)
                {
                    string b0 = @"SOFTWARE\Classes\" + rama.R;
                    using (var b = AdskCore.Base(RegistryHive.LocalMachine, v))
                    {
                        string[] guids; using (var k = b.OpenSubKey(b0)) guids = AdskCore.Sub(k);
                        foreach (string g in guids)
                            if (AdskCore.Estricto.IsMatch(TextoValores(b, b0 + "\\" + g, rama.P)) && BorrarClave(RegistryHive.LocalMachine, b0 + "\\" + g, v)) { total++; com++; }
                    }
                }
            if (com > 0) Ok(com + " objetos COM de Autodesk eliminados.");

            foreach (var x in new[] { new { H = Registry.CurrentUser, P = "Environment" }, new { H = Registry.LocalMachine, P = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment" } })
                try { using (var k = x.H.OpenSubKey(x.P, true)) if (k != null && k.GetValue("ADSKFLEX_LICENSE_FILE") != null) { k.DeleteValue("ADSKFLEX_LICENSE_FILE"); total++; Ok("Variable de entorno eliminada: ADSKFLEX_LICENSE_FILE"); } } catch { }

            // valores sueltos: caché de nombres, firewall, extensiones del Explorador, arranque automático (de todos los usuarios con sesión)
            var est = estricto; var solo64 = new[] { RegistryView.Registry64 };
            var reglas = new List<Tuple<RegistryHive, string, Func<string, string, bool>, RegistryView[]>>();
            Action<RegistryHive, string, Func<string, string, bool>, RegistryView[]> add = (h, r, f, vs) => reglas.Add(Tuple.Create(h, r, f, vs));
            const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
            add(RegistryHive.CurrentUser, @"SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", (n, d) => est.IsMatch(n), solo64);
            add(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules", (n, d) => est.IsMatch(d), solo64);
            add(RegistryHive.LocalMachine, run + @"\Shell Extensions\Approved", (n, d) => est.IsMatch(d), AdskCore.Vistas);
            add(RegistryHive.LocalMachine, run + @"\Run", (n, d) => est.IsMatch(n + d), AdskCore.Vistas);
            add(RegistryHive.CurrentUser, run + @"\Run", (n, d) => est.IsMatch(n + d), solo64);
            string[] sids = AdskCore.Sub(Registry.Users).Where(s => s.StartsWith("S-1-5-21") && !s.EndsWith("_Classes")).ToArray();
            foreach (string sid in sids)
            {
                add(RegistryHive.Users, sid + "\\" + run + @"\Run", (n, d) => est.IsMatch(n + d), solo64);
                add(RegistryHive.Users, sid + "\\" + run + @"\RunOnce", (n, d) => est.IsMatch(n + d), solo64);
                add(RegistryHive.Users, sid + "\\" + run + @"\Explorer\StartupApproved\Run", (n, d) => est.IsMatch(n), solo64);
                add(RegistryHive.Users, sid + "\\" + run + @"\Explorer\StartupApproved\StartupFolder", (n, d) => est.IsMatch(n), solo64);
            }
            add(RegistryHive.LocalMachine, run + @"\RunOnce", (n, d) => est.IsMatch(n + d), AdskCore.Vistas);
            add(RegistryHive.LocalMachine, run + @"\Explorer\StartupApproved\Run", (n, d) => est.IsMatch(n), AdskCore.Vistas);
            add(RegistryHive.LocalMachine, run + @"\Explorer\StartupApproved\StartupFolder", (n, d) => est.IsMatch(n), AdskCore.Vistas);
            add(RegistryHive.LocalMachine, run + @"\Explorer\StartupApproved\Run32", (n, d) => est.IsMatch(n), AdskCore.Vistas);
            add(RegistryHive.CurrentUser, run + @"\Explorer\StartupApproved\Run", (n, d) => est.IsMatch(n), solo64);
            foreach (var r in reglas)
                foreach (var v in r.Item4)
                {
                    int n = BorrarValores(r.Item1, r.Item2, r.Item3, v);
                    if (n > 0) { total += n; Ok(n + " entrada(s) de Autodesk eliminadas de " + r.Item2.Substring(r.Item2.LastIndexOf('\\') + 1)); }
                }
            Claves += total;
            return total;
        }

        public void EliminarTareas()
        {
            var sb = new StringBuilder(); Sys.Run("schtasks.exe", "/query /fo csv /nh", s => sb.AppendLine(s), 120000, false);
            var tareas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string linea in sb.ToString().Split('\n'))
            {
                var m = Regex.Match(linea, "^\"([^\"]*)\""); if (m.Success && patron.IsMatch(m.Groups[1].Value)) tareas.Add(m.Groups[1].Value);
            }
            if (tareas.Count == 0) Info("No hay tareas programadas de Autodesk.");
            foreach (string t in tareas)
                if (Sys.Run("schtasks.exe", "/delete /tn \"" + t + "\" /f", null, 60000, false) == 0) Ok("Tarea eliminada: " + t); else Error("No se pudo eliminar la tarea " + t);
        }

        // ---- archivos
        bool AlReiniciar(string ruta)
        {
            if (!MoveFileEx(ruta, null, 4)) return false;           // MOVEFILE_DELAY_UNTIL_REBOOT
            Reinicio++; if (Reinicio <= MaxDetalle) Warn("En uso, se borrará al reiniciar: " + ruta);
            return true;
        }
        void BorrarArchivo(string f)
        {
            try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            catch { if (!AlReiniciar(f)) Error("No se pudo eliminar: " + f); }
        }
        void BorrarArbol(string dir)
        {
            try { foreach (var f in Directory.GetFiles(dir)) BorrarArchivo(f); } catch { }
            try
            {
                foreach (var d in Directory.GetDirectories(dir))
                {
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) { try { Directory.Delete(d); } catch { } continue; }   // enlaces: no se sigue
                    BorrarArbol(d);
                }
            }
            catch { }
            try { File.SetAttributes(dir, FileAttributes.Directory); Directory.Delete(dir, false); } catch { }
        }
        void EliminarRuta(string ruta)
        {
            if (Directory.Exists(ruta) && (File.GetAttributes(ruta) & FileAttributes.ReparsePoint) == 0)
            {
                progress(-1, "Eliminando " + ruta);
                BorrarArbol(ruta);
                if (Directory.Exists(ruta)) { AlReiniciar(ruta); Warn("Carpeta eliminada en parte (se termina al reiniciar): " + ruta); }
                else Ok("Carpeta eliminada: " + ruta);
                Carpetas++;
            }
            else if (File.Exists(ruta)) { BorrarArchivo(ruta); if (!File.Exists(ruta)) Ok("Archivo eliminado: " + ruta); }
        }
        void PorNombre(string carpeta, Regex p)
        {
            if (!Directory.Exists(carpeta)) return;
            string[] items; try { items = Directory.GetFileSystemEntries(carpeta); } catch { return; }
            foreach (string e in items) if (p.IsMatch(Path.GetFileName(e))) EliminarRuta(e);
        }
        static void RmdirSiVacia(string d) { try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { } }

        public void EliminarArchivos()
        {
            var carpetas = AdskCore.CarpetasAutodesk(); if (flex) carpetas.AddRange(AdskCore.CarpetasFlexnet());
            for (int i = 0; i < carpetas.Count; i++) { Prog((double)i / (carpetas.Count + 3), "Eliminando carpetas"); if (Directory.Exists(carpetas[i]) || File.Exists(carpetas[i])) EliminarRuta(carpetas[i]); }
            if (flex) foreach (var c in AdskCore.CarpetasFlexnet()) RmdirSiVacia(Path.GetDirectoryName(c));     // «Macrovision Shared», solo si quedó vacía
            progress(-1, "Limpiando archivos de licencia y temporales");
            PorNombre(Path.Combine(AdskCore.PD, "FLEXnet"), new Regex("^adsk", RegexOptions.IgnoreCase)); RmdirSiVacia(Path.Combine(AdskCore.PD, "FLEXnet"));
            PorNombre(Path.GetTempPath(), AdskCore.Patron);
            PorNombre(Path.Combine(AdskCore.Win, "Temp"), AdskCore.Patron);
            try { foreach (var c in Directory.GetDirectories(Path.Combine(AdskCore.Win, "assembly"), "NativeImages_*")) PorNombre(c, AdskCore.Estricto); } catch { }
            Accesos();
            if (datos)
            {
                string perfil = AdskCore.E("UserProfile", "");
                foreach (string n in new[] { "DC", "ACCDocs" }) if (perfil != "" && Directory.Exists(Path.Combine(perfil, n))) { Warn("Se borra la carpeta de trabajo de Desktop Connector: " + n); EliminarRuta(Path.Combine(perfil, n)); }
            }
            VerificarRestos();
            if (Reinicio > MaxDetalle) Warn(Reinicio + " archivos en uso se borrarán al reiniciar.");
            if (Carpetas == 0) Info("No quedaban carpetas de Autodesk.");
        }

        void Accesos()
        {
            progress(-1, "Eliminando accesos directos");
            string perfil = AdskCore.E("UserProfile", "");
            var escritorios = new List<string> { Path.Combine(perfil, "Desktop"), @"C:\Users\Public\Desktop", Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar") };
            string od = Environment.GetEnvironmentVariable("OneDrive"); if (!string.IsNullOrEmpty(od)) escritorios.Add(Path.Combine(od, "Desktop"));
            foreach (string c in escritorios)
            {
                if (!Directory.Exists(c)) continue;
                string[] fs; try { fs = Directory.GetFiles(c); } catch { continue; }
                foreach (string f in fs) { string n = Path.GetFileName(f); if ((n.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) && estricto.IsMatch(n)) EliminarRuta(f); }
            }
            PorNombre(Path.Combine(AdskCore.PD, @"Microsoft\Windows\Start Menu\Programs"), estricto);
            PorNombre(Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Windows\Start Menu\Programs"), estricto);
            var inicios = new List<string> { Path.Combine(AdskCore.PD, @"Microsoft\Windows\Start Menu\Programs\Startup") };
            try { inicios.AddRange(new DirectoryInfo(AdskCore.Users).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).Select(d => Path.Combine(d.FullName, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup"))); } catch { }
            foreach (string c in inicios) PorNombre(c, estricto);
        }

        void VerificarRestos()
        {
            try
            {
                foreach (string linea in File.ReadAllLines(Path.Combine(AdskCore.Win, @"System32\drivers\etc\hosts")))
                    if (!linea.TrimStart().StartsWith("#") && AdskCore.Estricto.IsMatch(linea)) Warn("El archivo hosts tiene una entrada de Autodesk (no se toca): " + linea.Trim());
            }
            catch { }
            try
            {
                using (var b = AdskCore.Base(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var raiz = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options"))
                    foreach (string n in AdskCore.Sub(raiz))
                        if (AdskCore.Estricto.IsMatch(n) || n.ToLower().StartsWith("acad")) using (var k = raiz.OpenSubKey(n)) if (AdskCore.Val(k, "Debugger") != "") Warn("IFEO redirige " + n + " a otro programa (no se toca).");
            }
            catch { }
        }

        public void Run(List<AdskCore.Producto> productos)
        {
            var pasos = new Action[] { CerrarProcesos, () => Desinstalar(productos), EliminarServicios, LimpiarMsi, LimpiarRegistro, EliminarTareas, EliminarArchivos };
            for (int i = 0; i < pasos.Length; i++)
            {
                Paso = i; L(""); L("▶ " + (i + 1) + ". " + AdskCore.Pasos[i]); Prog(0, AdskCore.Pasos[i]);
                try { pasos[i](); } catch (Exception ex) { Error("Error inesperado en «" + AdskCore.Pasos[i] + "»: " + ex.Message); }
            }
            Paso = pasos.Length; progress(100, "Terminado");
        }
    }

    class AutodeskForm : ActionForm
    {
        CheckBox cFlex, cDatos, cPropios; AdskCore.Deteccion det;

        public AutodeskForm() : base("Limpiador de Autodesk", "Quita AutoCAD y todo Autodesk: productos, servicios, licencias, registro y carpetas", 900, 660, 300)
        {
            StateProvider = State;
            AddGroup("Limpieza");
            AddAction("Quitar Autodesk por completo", delegate (Action<string> l)
            {
                var d = det ?? AdskCore.Detectar(); bool flex = Checked(cFlex), datos = Checked(cDatos), propios = Checked(cPropios);
                var prods = d.Productos.Where(p => flex || !p.SoloFlexnet).ToList();
                var c = new AdskCleaner(l, delegate (int pct, string text) { if (pct >= 0) Brand.Percent(this, pct); Brand.Status(this, text); }, flex, datos, propios);
                c.Run(prods);
                bool ok = c.Errores == 0;
                Result(ok ? "Autodesk quitado por completo" : "Autodesk quitado, con avisos",
                    prods.Count + " productos, " + c.Servicios + " servicios, " + c.Claves + " claves del registro y " + c.Carpetas + " carpetas eliminados." +
                    (c.Reinicio > 0 ? "\n" + c.Reinicio + " archivos en uso se borrarán al reiniciar." : "") +
                    (c.Errores > 0 ? "\n" + c.Errores + " elementos no se pudieron quitar (ver el registro)." : "") +
                    "\nReinicia el equipo antes de volver a instalar AutoCAD.", ok);
            }, "Se cierran los programas de Autodesk, se desinstalan TODOS los productos de Autodesk y se borran sus servicios, licencias, registro, tareas y carpetas.\n\nGuarda antes los dibujos abiertos. ¿Continuar?", true, 260);
            cFlex = AddCheck("Incluir FlexNet (licencias de otros programas también lo usan)", true);
            cDatos = AddCheck("Borrar también las carpetas de trabajo de Desktop Connector (DC, ACCDocs: archivos del usuario)", false);
            cPropios = AddCheck("Usar también los desinstaladores propios de Autodesk (más lento; suelen colgarse)", false);
            AddGroup("Después");
            AddAction("Volver a revisar", delegate (Action<string> l) { l("Revisando la PC…"); }, null, false, 200);
            AddAction("Reiniciar el equipo (en 10 s)", delegate (Action<string> l) { Sys.Run("shutdown.exe", "/r /t 10", l, 10000, false); l("El equipo se reiniciará en 10 segundos."); },
                "Se reiniciará el equipo en 10 segundos. Guarda lo que tengas abierto. ¿Continuar?", false, 220);
        }

        bool Checked(CheckBox c) { bool v = false; try { Invoke((MethodInvoker)delegate { v = c.Checked; }); } catch { } return v; }

        List<Item> State()
        {
            det = AdskCore.Detectar(); var r = new List<Item>();
            if (det.Productos.Count == 0) r.Add(new Item("Productos instalados", "Programas de Autodesk", "✔ ninguno en Programas instalados"));
            foreach (var p in det.Productos) r.Add(new Item("Productos instalados (" + det.Productos.Count + ")", p.Nombre, (p.Version != "" ? p.Version : "") + (p.SoloFlexnet ? "  ·  FlexNet" : "")));
            r.Add(new Item("Restos", "Servicios", det.Servicios.Count == 0 ? "✔ ninguno" : det.Servicios.Count + ": " + string.Join(", ", det.Servicios.Take(6).ToArray()) + (det.Servicios.Count > 6 ? "…" : "")));
            r.Add(new Item("Restos", "Windows Installer", det.Msi.Count == 0 ? "✔ sin restos" : "⚠ " + det.Msi.Count + " registros (hacen que el instalador diga que ya hay una versión)"));
            r.Add(new Item("Restos", "Registro", det.Registro.Count == 0 ? "✔ sin claves" : string.Join("  ·  ", det.Registro.ToArray())));
            r.Add(new Item("Restos", "Carpetas", det.Carpetas.Count == 0 ? "✔ ninguna" : det.Carpetas.Count + " carpetas"));
            foreach (var c in det.Carpetas.Take(12)) r.Add(new Item("Carpetas encontradas", "", c));
            r.Add(new Item("", "Permisos", Sys.IsAdmin() ? "✔ administrador" : "✖ sin administrador: no se podrá limpiar"));
            return r;
        }
    }
}
