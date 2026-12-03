using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ ACTUALIZAR DESDE GITHUB (igual que GigaWalls)
    // Cada versión se publica en GitHub Releases (WeTeEfe/CajaGigaTech) con CajaGigaTech.exe adjunto (release.ps1).
    // La copia instalada revisa releases/latest a los 20 s de abrir y cada 6 h; «Acerca de > Buscar actualizaciones» lo hace a pedido.
    // Para actualizar: baja el .exe nuevo a %TEMP%, lo abre con «--actualizar <pid>» y esta Caja se cierra; el nuevo espera
    // a que salga, se instala encima (Installer.Install) y abre la copia instalada, que muestra las Novedades una vez.
    static class Actualizador
    {
        public const string Repo = "WeTeEfe/CajaGigaTech";
        const string Archivo = "CajaGigaTech.exe";

        class Info { public Version Version; public string Url, Sha256; public long Tamano; public List<string> Notas = new List<string>(); }

        static bool buscando; static string pospuesta; static Timer reloj;

        static Info Ultima()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2 (GitHub no acepta menos)
            var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
            req.Accept = "application/vnd.github+json"; req.UserAgent = "GigaTech-actualizador"; req.Timeout = 20000;
            string json;
            using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
            var d = (Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json);
            var info = new Info { Version = new Version(Convert.ToString(d["tag_name"]).TrimStart('v', 'V')) };
            object assets; Dictionary<string, object> a = null;
            if (d.TryGetValue("assets", out assets) && assets is object[])
                a = ((object[])assets).Cast<Dictionary<string, object>>().FirstOrDefault(x => string.Equals(Convert.ToString(x["name"]), Archivo, StringComparison.OrdinalIgnoreCase));
            if (a == null) throw new Exception("La versión publicada no trae " + Archivo + ".");
            info.Url = Convert.ToString(a["browser_download_url"]);
            object v; if (a.TryGetValue("size", out v)) info.Tamano = Convert.ToInt64(v);
            if (a.TryGetValue("digest", out v) && Convert.ToString(v).StartsWith("sha256:")) info.Sha256 = Convert.ToString(v).Substring(7).ToLowerInvariant();
            object body; if (d.TryGetValue("body", out body) && body != null)
                foreach (string l in Convert.ToString(body).Split('\n'))
                    if (l.TrimStart().StartsWith("- ") && !l.StartsWith(" ")) info.Notas.Add(l.Trim().Substring(2).Replace("**", ""));   // solo las líneas principales
            return info;
        }

        // Al abrir el lanzador (solo la copia instalada): borra descargas viejas y programa las revisiones automáticas
        public static void Iniciar(Form lanzador)
        {
            if (!Installer.RunningInstalled) return;
            try { foreach (var f in Directory.GetFiles(Path.GetTempPath(), "CajaGigaTech-*.exe")) try { File.Delete(f); } catch { } } catch { }
            var primera = new Timer { Interval = 20000 };
            primera.Tick += delegate { primera.Stop(); primera.Dispose(); Buscar(lanzador, false); };
            primera.Start();
            reloj = new Timer { Interval = 6 * 3600 * 1000 };
            reloj.Tick += delegate { Buscar(lanzador, false); };
            reloj.Start();
        }

        // manual («Buscar actualizaciones»): siempre responde; la automática solo habla si hay una versión nueva
        public static void Buscar(Form owner, bool manual)
        {
            string chip = "Versión " + AppInfo.Version;
            if (!Installer.RunningInstalled)
            {
                if (manual) GigaBox.Caja(owner, "Buscar actualizaciones", "Esta copia no está instalada",
                    "Solo la Caja instalada se actualiza sola. Instálala en este equipo (botón «Instalar en este equipo») y desde ahí se mantendrá al día.\n\n" +
                    "La última versión siempre está en github.com/" + Repo + "/releases.", chip, new[] { "Entendido" }, 0, 0, false, null);
                return;
            }
            if (buscando) return;
            buscando = true;
            new System.Threading.Thread(delegate ()
            {
                Info info = null; Exception error = null;
                try { info = Ultima(); } catch (Exception ex) { error = ex; }
                try
                {
                    owner.BeginInvoke((Action)delegate
                    {
                        buscando = false;
                        if (error != null)
                        {
                            if (manual) GigaBox.Caja(owner, "Buscar actualizaciones", "No se pudo revisar ahora",
                                "Revisa la conexión a Internet e inténtalo de nuevo en un rato.\n\nDetalle: " + error.Message, chip, new[] { "Entendido" }, 0, 0, false, null);
                            return;
                        }
                        if (info.Version <= Installer.ThisVersion)
                        {
                            if (manual) GigaBox.Caja(owner, "Buscar actualizaciones", "Ya tienes la versión más actual",
                                "La Caja revisa sola cada pocas horas y te avisa cuando salga una nueva.", "✔  " + AppInfo.Version + " instalada", new[] { "Entendido" }, 0, 0, false, null);
                            return;
                        }
                        if (!manual && pospuesta == info.Version.ToString()) return;   // ya dijo «Más tarde» a esta versión
                        Ofrecer(owner, info);
                    });
                }
                catch { buscando = false; }   // la ventana se cerró mientras se consultaba
            }) { IsBackground = true }.Start();
        }

        static void Ofrecer(Form owner, Info info)
        {
            string nueva = info.Version.ToString(3);
            string mb = info.Tamano > 0 ? " (" + (info.Tamano / 1e6).ToString("0.0") + " MB)" : "";
            string notas = info.Notas.Count == 0 ? "" : "Novedades:\n" + string.Join("\n", info.Notas.Take(8).Select(n => "•  " + (n.Length > 140 ? n.Substring(0, 137) + "…" : n))) + "\n\n";
            int r = GigaBox.Caja(owner, "Actualización disponible", "Hay una versión nueva de la Caja",
                notas + "Se descarga" + mb + ", se cierra esta ventana y se abre la Caja actualizada. Si estás usando una herramienta (un respaldo, una limpieza…), espera a que termine.",
                AppInfo.Version + "  →  " + nueva, new[] { "Actualizar", "Más tarde" }, 0, 1, false, null);
            if (r != 0) { pospuesta = info.Version.ToString(); return; }
            Descargar(owner, info);
        }

        static void Descargar(Form owner, Info info)
        {
            string destino = Path.Combine(Path.GetTempPath(), "CajaGigaTech-" + info.Version.ToString(3) + ".exe");
            float k = owner.DeviceDpi / 96f; Func<int, int> Sc = v => (int)Math.Round(v * k);
            var f = new Form { Text = "Actualizando la Caja", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                               StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(Sc(420), Sc(110)), BackColor = Brand.Bg, Font = Brand.Body(9.5f) };
            var lbl = new Label { Text = "Descargando la versión " + info.Version.ToString(3) + "…", Location = new Point(Sc(18), Sc(18)), AutoSize = true, ForeColor = Brand.Dark };
            var bar = new ProgressBar { Location = new Point(Sc(18), Sc(48)), Size = new Size(Sc(384), Sc(18)), Maximum = 1000 };
            var cancelar = new Button { Text = "Cancelar", Location = new Point(Sc(312), Sc(74)), Size = new Size(Sc(90), Sc(28)), FlatStyle = FlatStyle.Flat };
            f.Controls.AddRange(new Control[] { lbl, bar, cancelar });
            var wc = new WebClient(); wc.Headers[HttpRequestHeader.UserAgent] = "GigaTech-actualizador";
            bool listo = false; Exception error = null;
            cancelar.Click += delegate { wc.CancelAsync(); };
            f.FormClosing += delegate (object s, FormClosingEventArgs e) { if (!listo && error == null) { wc.CancelAsync(); } };
            wc.DownloadProgressChanged += delegate (object s, DownloadProgressChangedEventArgs e)
            {
                long total = e.TotalBytesToReceive > 0 ? e.TotalBytesToReceive : info.Tamano;
                if (total > 0) bar.Value = (int)Math.Min(1000, e.BytesReceived * 1000 / total);
                lbl.Text = "Descargando la versión " + info.Version.ToString(3) + "…  " + (e.BytesReceived / 1e6).ToString("0.0") + (total > 0 ? " de " + (total / 1e6).ToString("0.0") : "") + " MB";
            };
            wc.DownloadFileCompleted += delegate (object s, System.ComponentModel.AsyncCompletedEventArgs e)
            {
                if (e.Cancelled) { f.Close(); return; }
                if (e.Error != null) error = e.Error;
                else
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(info.Sha256))
                            using (var sha = System.Security.Cryptography.SHA256.Create()) using (var fs = File.OpenRead(destino))
                                if (BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant() != info.Sha256) throw new Exception("el archivo descargado no coincide con el publicado (descarga dañada)");
                        if (info.Tamano > 0 && new FileInfo(destino).Length != info.Tamano) throw new Exception("la descarga quedó incompleta");
                        listo = true;
                    }
                    catch (Exception ex) { error = ex; }
                }
                f.Close();
            };
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            f.Shown += delegate { wc.DownloadFileAsync(new Uri(info.Url), destino); };
            f.ShowDialog(owner);
            wc.Dispose();
            if (error != null)
            {
                try { File.Delete(destino); } catch { }
                GigaBox.Caja(owner, "Actualización", "No se pudo descargar la actualización", "Inténtalo de nuevo en un rato.\n\nDetalle: " + error.Message, "Versión " + AppInfo.Version, new[] { "Entendido" }, 0, 0, false, null);
                return;
            }
            if (!listo) { try { File.Delete(destino); } catch { } return; }
            try
            {
                Process.Start(new ProcessStartInfo(destino, "--actualizar " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            }
            catch (Exception ex)
            {
                GigaBox.Caja(owner, "Actualización", "No se pudo abrir la actualización", ex.Message, "Versión " + AppInfo.Version, new[] { "Entendido" }, 0, 0, false, null);
                return;
            }
            Environment.Exit(0);   // suelta el .exe instalado para que el nuevo lo reemplace
        }

        // «--actualizar <pid>»: el .exe descargado espera a que la Caja que lo abrió se cierre, se instala encima y abre la instalada
        public static void Aplicar(string[] args)
        {
            int pid;
            if (args.Length >= 2 && int.TryParse(args[1], out pid))
                try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(15000); } catch { }
            try
            {
                Installer.Install();
                Process.Start(new ProcessStartInfo(Installer.Exe) { UseShellExecute = true, WorkingDirectory = Installer.Dir });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                GigaBox.Caja(null, "Actualización", "No se pudo actualizar la Caja", ex.Message + "\n\nVuelve a intentarlo desde «Acerca de > Buscar actualizaciones».", "Versión " + AppInfo.Version, new[] { "Entendido" }, 0, 0, false, null);
            }
        }
    }
}
