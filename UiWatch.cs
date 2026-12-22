using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ REGISTRO DE CONGELAMIENTOS
    // Si la ventana deja de responder 2 s o más, se anota en %LOCALAPPDATA%\GigaTech\congelamientos-caja.log cuándo, cuánto
    // duró y qué ventanas estaban abiertas: sirve para saber qué herramienta se colgó cuando alguien dice «se trabó».
    // Barato: un hilo de fondo le pregunta a la ventana cada segundo (idea de rustyfiles, ui_watch.rs, MIT).
    // Si la PC se suspendió, el hueco no cuenta: el propio hilo de fondo nota que él tampoco corrió.
    // ============================================================ REGISTRO DE CRASHEOS
    // Sin esto, un error no controlado mostraba el cuadro gris de .NET y la Caja se cerraba sin dejar rastro (ni en el Visor de eventos).
    // Ahora: el error de una ventana se anota en %LOCALAPPDATA%\GigaTech\crasheos-caja.log con la pila completa, se avisa con GigaBox
    // y la Caja sigue abierta; el de un hilo de fondo (que sí cierra el proceso) al menos queda anotado.
    static class Crash
    {
        public static string LogPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GigaTech\crasheos-caja.log"); } }
        static int showing;

        // Llamar al inicio de Main, antes de crear cualquier ventana
        public static void Install()
        {
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); } catch { }
            Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e)
            {
                string where = Write(e.Exception, "ventana");
                if (Interlocked.Exchange(ref showing, 1) == 1) return;          // un error en cadena no abre cuadros sin fin
                try
                {
                    GigaBox.Show(Form.ActiveForm, "Algo falló en " + where + ", pero la Caja sigue abierta.\n\n" + e.Exception.GetType().Name + ": " + e.Exception.Message +
                                 "\n\nEl detalle quedó anotado en:\n" + LogPath, "Error inesperado", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                finally { Interlocked.Exchange(ref showing, 0); }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                Write(e.ExceptionObject as Exception, "hilo de fondo (la Caja se cerró)");
            };
        }

        // Devuelve el nombre de la ventana activa (para el aviso)
        static string Write(Exception ex, string kind)
        {
            string active = "-";
            try
            {
                var f = Form.ActiveForm; if (f != null) active = f.Text;
                string windows = "";
                try { windows = string.Join(" | ", Application.OpenForms.Cast<Form>().Where(x => x.Visible).Select(x => x.Text).ToArray()); } catch { }
                string text = "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  v" + AppInfo.Version + "  ·  " + kind +
                              Environment.NewLine + "activa: " + active + "  ·  abiertas: " + windows +
                              Environment.NewLine + (ex == null ? "(sin detalle)" : ex.ToString()) + Environment.NewLine + Environment.NewLine;
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 512 * 1024) { File.Copy(LogPath, LogPath + ".anterior", true); File.Delete(LogPath); }
                File.AppendAllText(LogPath, text);
            }
            catch { }
            return active == "-" ? "la Caja" : "«" + active + "»";
        }
    }

    static class UiWatch
    {
        public static string LogPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GigaTech\congelamientos-caja.log"); } }
        const int Every = 1000, Minimum = 2000;
        static long sent;                                   // ticks de cuando se mandó la pregunta sin respuesta (0 = ninguna)

        public static void Start(Control ui)
        {
            var t = new Thread(delegate ()
            {
                long last = DateTime.UtcNow.Ticks;
                while (true)
                {
                    Thread.Sleep(Every);
                    long now = DateTime.UtcNow.Ticks;
                    if ((now - last) / TimeSpan.TicksPerMillisecond > Every * 4) Interlocked.Exchange(ref sent, 0);   // suspensión: se descarta
                    last = now;
                    if (ui.IsDisposed) return;
                    if (Interlocked.Read(ref sent) != 0) continue;                   // la anterior sigue sin respuesta
                    Interlocked.Exchange(ref sent, now);
                    try { ui.BeginInvoke(new Action(Answer)); } catch { return; }    // la ventana ya se cerró
                }
            });
            t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal; t.Name = "UiWatch"; t.Start();
        }

        // Corre en el hilo de la ventana cuando por fin responde
        static void Answer()
        {
            long s = Interlocked.Exchange(ref sent, 0); if (s == 0) return;
            long ms = (DateTime.UtcNow.Ticks - s) / TimeSpan.TicksPerMillisecond;
            if (ms < Minimum) return;
            try
            {
                var active = Form.ActiveForm;
                string windows = string.Join(" | ", Application.OpenForms.Cast<Form>().Where(f => f.Visible).Select(f => f.Text).ToArray());
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  sin responder " + (ms / 1000.0).ToString("0.0") + " s  ·  v" + AppInfo.Version +
                              "  ·  activa: " + (active == null ? "-" : active.Text) + "  ·  abiertas: " + windows + Environment.NewLine;
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 256 * 1024) { File.Copy(LogPath, LogPath + ".anterior", true); File.Delete(LogPath); }   // no crece sin límite
                File.AppendAllText(LogPath, line);
            }
            catch { }
        }
    }
}
