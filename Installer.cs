using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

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
        static string DesktopLnk { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Caja GigaTech.lnk"); } }
        static string MenuLnk { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Caja GigaTech.lnk"); } }

        public static void Install()
        {
            Directory.CreateDirectory(Dir);
            if (!RunningInstalled) File.Copy(Application.ExecutablePath, Exe, true);
            try { Shortcut(DesktopLnk, Exe); Shortcut(MenuLnk, Exe); } catch { }
            using (var k = Registry.LocalMachine.CreateSubKey(UKey))
            {
                k.SetValue("DisplayName", "Caja de Herramientas GigaTech");
                k.SetValue("Publisher", "GigaTech");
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
            try { File.Delete(DesktopLnk); } catch { }
            try { File.Delete(MenuLnk); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(UKey, false); } catch { }
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + Exe + "\" & rmdir \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch { }
        }

        static void Shortcut(string lnk, string target)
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
                bool wasInstalled = IsInstalled;
                Install();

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
            if (MessageBox.Show(owner, "Se quitará la Caja de este equipo (accesos directos, menús del clic derecho y la copia en Program Files).\n¿Continuar?", "Desinstalar Caja", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            Uninstall();
            MessageBox.Show(owner, "Caja de Herramientas se desinstaló de este equipo.\n\nSe quitaron los accesos directos, los menús del clic derecho y la entrada de «Aplicaciones y características». La copia de Program Files se borra en unos segundos.", "Desinstalación completa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
    }

    // Ventana que sale al abrir la Caja cuando no esta corriendo desde su carpeta instalada
    class InstallPromptForm : Form
    {
        public enum Choice { Portable, Install, Uninstall }
        public Choice Result = Choice.Portable;
        float k; int Sc(int v) { return (int)Math.Round(v * k); }

        public InstallPromptForm()
        {
            k = DeviceDpi / 96f; bool inst = Installer.IsInstalled;
            Text = "Caja de Herramientas · GigaTech"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(Sc(460), Sc(inst ? 250 : 200)); BackColor = Brand.Bg; Font = Brand.Body(9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var title = new Label { Text = "¿Cómo quieres usar la Caja?", Font = Brand.Sub(12f), ForeColor = Brand.Dark, AutoSize = false, Location = new Point(Sc(18), Sc(14)), Size = new Size(Sc(424), Sc(28)) };
            var msg = new Label
            {
                Text = inst ? "Ya hay una copia instalada en este equipo. Puedes actualizarla con esta versión, quitarla o seguir sin instalar."
                            : "Instalar la deja fija en este equipo (accesos directos y menú del clic derecho). Portable no cambia nada: la abres y listo.",
                ForeColor = Brand.Muted, AutoSize = false, Location = new Point(Sc(18), Sc(46)), Size = new Size(Sc(424), Sc(50))
            };
            Controls.Add(title); Controls.Add(msg);
            int y = Sc(104);
            var bInst = Add(inst ? "Actualizar la instalación" : "Instalar en este equipo", true, ref y, Choice.Install);
            Add("Usar portable (sin instalar)", false, ref y, Choice.Portable);
            if (inst) Add("Desinstalar de este equipo", false, ref y, Choice.Uninstall);
        }

        Button Add(string text, bool primary, ref int y, Choice c)
        {
            var b = new Button { Text = text, Size = new Size(Sc(424), Sc(34)), Location = new Point(Sc(18), y) };
            Brand.StyleButton(b, primary); b.Click += delegate { Result = c; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(b); y += Sc(42); return b;
        }
    }
}
