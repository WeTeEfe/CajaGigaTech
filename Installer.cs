using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

// Versión dentro del propio .exe (Propiedades > Detalles), para poder leerla de la copia instalada
[assembly: AssemblyFileVersion(CajaGigaTech.AppInfo.Version)]
[assembly: AssemblyVersion(CajaGigaTech.AppInfo.Version)]

namespace CajaGigaTech
{
    // ============================================================ INSTALAR / DESINSTALAR / PORTABLE
    // La Caja sigue siendo portable: instalar solo copia el .exe a Program Files\GigaTech y crea accesos directos.
    static class Installer
    {
        const string UKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\GigaTechCaja";
        public static string Dir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GigaTech"); } }
        public static string Exe { get { return System.IO.Path.Combine(Dir, "CajaGigaTech.exe"); } }
        public static bool RunningInstalled { get { return string.Equals(Application.ExecutablePath, Exe, StringComparison.OrdinalIgnoreCase); } }
        public static bool IsInstalled { get { return File.Exists(Exe); } }

        // Versión de la copia instalada: la del registro y, si no está (instalaciones antiguas), la del .exe. null = desconocida (anterior a 1.9.1)
        public static Version InstalledVersion
        {
            get
            {
                if (!IsInstalled) return null;
                try { using (var k = Registry.LocalMachine.OpenSubKey(UKey)) { Version v; if (k != null && Version.TryParse(Convert.ToString(k.GetValue("DisplayVersion")), out v)) return v; } } catch { }
                try { Version v; string f = FileVersionInfo.GetVersionInfo(Exe).FileVersion; if (Version.TryParse(f, out v) && v > new Version(0, 0)) return v; } catch { }
                return null;
            }
        }
        public static Version ThisVersion { get { return new Version(AppInfo.Version); } }
        public static string Txt(Version v) { return v == null ? "versión anterior" : "v" + v.ToString(3); }
        // >0: este .exe es más nuevo que el instalado; 0: misma versión; <0: el instalado es más nuevo
        public static int Compare() { var i = InstalledVersion; return i == null ? 1 : ThisVersion.CompareTo(i); }
        static string DesktopLnk { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Caja GigaTech.lnk"); } }
        static string MenuLnk { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Caja GigaTech.lnk"); } }

        // Ventanas de la Caja instalada que están abiertas (sin contar este proceso ni el vigilante oculto)
        static System.Collections.Generic.List<Process> OpenInstalled()
        {
            var l = new System.Collections.Generic.List<Process>(); int self = Process.GetCurrentProcess().Id;
            try
            {
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name = 'CajaGigaTech.exe'").Get())
                {
                    int pid = Convert.ToInt32(m["ProcessId"]);
                    if (pid == self || !string.Equals(Convert.ToString(m["ExecutablePath"]), Exe, StringComparison.OrdinalIgnoreCase) || Convert.ToString(m["CommandLine"]).Contains("--vigilante")) continue;
                    try { l.Add(Process.GetProcessById(pid)); } catch { }
                }
            }
            catch { }
            return l;
        }

        // Si la Caja instalada está abierta, pide permiso y la cierra (primero normal; si no responde, a la fuerza). false = el técnico no quiso cerrarla
        public static bool CloseInstalled(IWin32Window owner, string forWhat)
        {
            var open = OpenInstalled(); if (open.Count == 0) return true;
            if (MessageBox.Show(owner, "La Caja instalada está abierta (" + open.Count + (open.Count == 1 ? " ventana" : " ventanas") + ").\n\nSe cerrará para " + forWhat + ". Si está haciendo algo (un respaldo, una limpieza…), espera a que termine antes de aceptar.\n\n¿Cerrarla ahora?",
                "Caja abierta", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            foreach (var p in open) { try { p.CloseMainWindow(); } catch { } }
            foreach (var p in open) { try { if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(5000); } } catch { } }
            return true;
        }

        public static void Install()
        {
            if (!RunningInstalled && !CloseInstalled(null, "instalar esta versión")) throw new OperationCanceledException("Se canceló: la Caja instalada sigue abierta.");
            Directory.CreateDirectory(Dir);
            // el vigilante de LDPlayer corre desde el .exe instalado: se detiene para poder reemplazarlo y se vuelve a arrancar
            bool vig = false;
            if (!RunningInstalled)
            {
                try { vig = Vigilante.RunningFrom(Exe); if (vig) Vigilante.StopCaja(); } catch { }
                try { File.Copy(Application.ExecutablePath, Exe, true); }
                finally { if (vig) try { Process.Start(new ProcessStartInfo(Exe, "--vigilante") { UseShellExecute = false, CreateNoWindow = true }); } catch { } }
            }
            try { Shortcut(DesktopLnk, Exe); Shortcut(MenuLnk, Exe); } catch { }
            using (var k = Registry.LocalMachine.CreateSubKey(UKey))
            {
                k.SetValue("DisplayName", "Caja de Herramientas GigaTech");
                k.SetValue("Publisher", "GigaTech");
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // Quita menus, accesos directos y la entrada de Programas; el .exe instalado se borra solo un momento despues
        public static void Uninstall()
        {
            try { ShellMenu.Disable(); } catch { }
            try { CtxMenu.Disable(); } catch { }
            try { if (Vigilante.RunningFrom(Exe)) Vigilante.StopCaja(); Vigilante.SetAtLogon(false, null); } catch { }      // si no, el .exe queda en uso y la tarea apuntaría a un archivo borrado
            try { File.Delete(DesktopLnk); } catch { }
            try { File.Delete(MenuLnk); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(UKey, false); } catch { }
            try
            {
                // toda la carpeta, con la caché del Kit, MENOS la Calculadora (es un programa aparte: misma ruta que la imagen de Windows)
                // (los datos de C:\GigaTech, ProgramData y AppData no se tocan)
                string cmd = Path.Combine(Path.GetTempPath(), "GigaTech_desinstalar_caja.cmd");
                File.WriteAllLines(cmd, new[] {
                    "@echo off",
                    "ping -n 3 127.0.0.1 >nul",
                    "cd /d \"%TEMP%\"",
                    "for /d %%d in (\"" + Dir + "\\*\") do rmdir /s /q \"%%d\"",
                    "for %%f in (\"" + Dir + "\\*\") do if /i not \"%%~nxf\"==\"" + OwnApps.CalcFile + "\" if /i not \"%%~nxf\"==\"" + OwnApps.CalcUninstall + "\" del /f /q \"%%f\"",
                    "rmdir \"" + Dir + "\" 2>nul",
                    "(goto) 2>nul & del /f /q \"%~f0\"" }, System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage));
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch { }
        }

        internal static void Shortcut(string lnk, string target)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
            object s = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            Type st = s.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, s, new object[] { target });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, s, new object[] { System.IO.Path.GetDirectoryName(target) });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, s, new object[] { target + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, s, null);
        }

        // Instala y abre la copia instalada. Devuelve true si hay que cerrar esta ventana.
        public static bool DoInstall(IWin32Window owner)
        {
            try
            {
                bool wasInstalled = IsInstalled; Version before = InstalledVersion;
                Install();
                if (wasInstalled)
                {
                    int c = before == null ? 1 : ThisVersion.CompareTo(before);
                    string m = c > 0 ? "La Caja instalada se actualizó de " + Txt(before) + " a " + Txt(ThisVersion) + "."
                             : c == 0 ? "La Caja instalada se reinstaló (" + Txt(ThisVersion) + ", la misma versión que ya tenías)."
                             : "La Caja instalada se cambió de " + Txt(before) + " a " + Txt(ThisVersion) + " (versión anterior).";
                    MessageBox.Show(owner, m + "\n\nSe abrirá la copia instalada.", "Actualización completa", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                // Si es primera instalación, pregunta si descargar caché
                if (!wasInstalled && MessageBox.Show(owner, "¿Descargar caché de instaladores del Kit post-formateo?\n\n(Se descargará con internet y permitirá instalar sin conexión después)", "Descargar caché", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    // Crea la carpeta de caché
                    Directory.CreateDirectory(Path.Combine(Dir, "KitCache"));
                    // Inicia la Caja instalada con argumento para abrir la herramienta de caché
                    Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Dir, Arguments = "--cache" });
                }
                else
                {
                    // Solo abre la Caja normalmente
                    Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Dir });
                }
                return true;
            }
            catch (Exception ex) { MessageBox.Show(owner, "No se pudo instalar:\n" + ex.Message + (IsInstalled ? "\n\nSi la Caja instalada está abierta, ciérrala y vuelve a intentar." : ""), "GigaTech"); return false; }
        }
        public static bool DoUninstall(IWin32Window owner)
        {
            long cache = 0; string kc = Path.Combine(Dir, "KitCache");
            try { if (Directory.Exists(kc)) foreach (var f in new DirectoryInfo(kc).GetFiles("*", SearchOption.AllDirectories)) cache += f.Length; } catch { }
            if (MessageBox.Show(owner, "Se quitará la Caja de este equipo: accesos directos, menús del clic derecho y la carpeta " + Dir +
                    (cache > 0 ? ", con la caché del Kit post-formateo (" + Sys.Fmt(cache) + ")" : "") + ".\n\nLos diagnósticos y respaldos de C:\\GigaTech no se borran" + (OwnApps.CalcInstalled() ? ", ni la Calculadora científica (es un programa aparte)" : "") + ".\n\n¿Continuar?",
                    "Desinstalar Caja", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            if (!CloseInstalled(owner, "desinstalarla")) return false;      // las demás ventanas de la instalada (esta no cuenta)
            Uninstall();
            MessageBox.Show(owner, "Caja de Herramientas se desinstaló de este equipo.\n\nSe quitaron los accesos directos, los menús del clic derecho y la entrada de «Aplicaciones y características». La carpeta de Program Files (con la caché del Kit) se borra en unos segundos.", "Desinstalación completa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
    }

    // Ventana que sale al abrir la Caja cuando no esta corriendo desde su carpeta instalada
    class InstallPromptForm : Form
    {
        public enum Choice { Portable, Install, Uninstall, OpenInstalled }
        public Choice Result = Choice.Portable;
        float k; int Sc(int v) { return (int)Math.Round(v * k); }

        public InstallPromptForm()
        {
            k = DeviceDpi / 96f; bool inst = Installer.IsInstalled; int cmp = inst ? Installer.Compare() : 1;
            string iv = Installer.Txt(Installer.InstalledVersion), tv = Installer.Txt(Installer.ThisVersion);
            Text = "Caja de Herramientas · GigaTech"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            BackColor = Brand.Bg; Font = Brand.Body(9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var title = new Label { Text = "¿Cómo quieres usar la Caja?", Font = Brand.Sub(12f), ForeColor = Brand.Dark, AutoSize = false, Location = new Point(Sc(18), Sc(14)), Size = new Size(Sc(424), Sc(28)) };
            string head = "Instalada en este equipo: " + iv + "   ·   Este archivo: " + tv + "\n", text;
            if (!inst) text = "No hay ninguna Caja instalada en este equipo. Instalar la deja fija (accesos directos y menú del clic derecho). Portable no cambia nada: la abres y listo.";
            else if (cmp > 0) text = head + "Este archivo es más nuevo: puedes actualizar la instalación.";
            else if (cmp == 0) text = head + "Ya tienes esta misma versión instalada, no hace falta actualizar.";
            else text = head + "La versión instalada es MÁS NUEVA que este archivo.";
            var msg = new Label { Text = text, ForeColor = Brand.Muted, AutoSize = false, Location = new Point(Sc(18), Sc(46)), Size = new Size(Sc(424), Sc(50)) };
            Controls.Add(title); Controls.Add(msg);
            int y = Sc(104);
            if (!inst) Add("Instalar en este equipo", true, ref y, Choice.Install);
            else if (cmp > 0) { Add("Actualizar de " + iv + " a " + tv, true, ref y, Choice.Install); Add("Abrir la instalada sin actualizar", false, ref y, Choice.OpenInstalled); }
            else if (cmp == 0) { Add("Abrir la Caja instalada", true, ref y, Choice.OpenInstalled); Add("Reinstalar la misma versión", false, ref y, Choice.Install); }
            else { Add("Abrir la Caja instalada (" + iv + ")", true, ref y, Choice.OpenInstalled); Add("Reemplazar por esta versión anterior (" + tv + ")", false, ref y, Choice.Install); }
            Add("Usar portable (sin instalar)", false, ref y, Choice.Portable);
            if (inst) Add("Desinstalar de este equipo", false, ref y, Choice.Uninstall);
            ClientSize = new Size(Sc(460), y + Sc(6));
        }

        Button Add(string text, bool primary, ref int y, Choice c)
        {
            var b = new Button { Text = text, Size = new Size(Sc(424), Sc(34)), Location = new Point(Sc(18), y) };
            Brand.StyleButton(b, primary); b.Click += delegate { Result = c; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(b); y += Sc(42); return b;
        }
    }
}
