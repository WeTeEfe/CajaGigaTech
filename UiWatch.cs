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
