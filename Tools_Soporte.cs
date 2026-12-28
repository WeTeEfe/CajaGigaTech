using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ AYUDANTES COMUNES
    // PowerShell sin ventana (el script va codificado: no hay problemas de comillas)
    static class Ps
    {
        public static string Out(string script) { string e; return Out(script, 120000, out e); }
        public static string Out(string script, int timeoutMs, out string err)
        {
            string full = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            var so = new StringBuilder(); var se = new StringBuilder(); err = "";
            try
            {
                using (var p = Process.Start(psi))
                {
                    p.OutputDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (so) so.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (se) se.AppendLine(e.Data); };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } se.AppendLine("Tiempo agotado."); } else p.WaitForExit();
                }
            }
            catch (Exception ex) { se.AppendLine("No se pudo ejecutar PowerShell: " + ex.Message); }
            err = Clixml(se.ToString().Trim()); return so.ToString();
        }
        // PowerShell manda los errores como XML («#< CLIXML») cuando stderr está redirigido: se deja solo el mensaje legible
        static string Clixml(string err)
        {
            if (err.IndexOf("#< CLIXML", StringComparison.Ordinal) < 0) return err;
            var sb = new StringBuilder();
            foreach (Match m in Regex.Matches(err, "<S S=\"Error\">(.*?)</S>", RegexOptions.Singleline)) sb.Append(m.Groups[1].Value);
            string t = Regex.Replace(sb.ToString(), "_x([0-9A-Fa-f]{4})_", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            t = System.Net.WebUtility.HtmlDecode(t);
            var lines = new List<string>();
            foreach (string s in t.Split('\n'))
            {
                string x = s.Trim('\r', ' ', '\t');
                if (x.Length == 0 || x.StartsWith("+") || x.StartsWith("~") || x.StartsWith("En l", StringComparison.OrdinalIgnoreCase) && x.Contains(":")
                    || x.StartsWith("At line", StringComparison.OrdinalIgnoreCase) || x.StartsWith("Car", StringComparison.OrdinalIgnoreCase) && x.Contains(":") && x.Length < 20) continue;
                if (!lines.Contains(x)) lines.Add(x);
            }
            return string.Join("\n", lines.ToArray());
        }
        // Ejecuta y manda cada linea (salida y errores) al registro
        public static void Log(string script, Action<string> l) { Log(script, l, 600000); }
        public static void Log(string script, Action<string> l, int timeoutMs)
        {
            string err; string o = Out(script, timeoutMs, out err);
            foreach (string s in o.Split('\n')) { string t = s.TrimEnd('\r', ' '); if (t.Trim().Length > 0) l(t); }
            foreach (string s in err.Split('\n')) { string t = s.TrimEnd('\r', ' '); if (t.Trim().Length > 0) l("⚠ " + t); }
        }
        public static string Q(string s) { return (s ?? "").Replace("'", "''"); }
    }

    // CSV de PowerShell (ConvertTo-Csv): campos entre comillas
    static class Csv
    {
        public static List<string[]> Parse(string t)
        {
            var rows = new List<string[]>(); var cur = new List<string>(); var sb = new StringBuilder(); bool q = false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (q) { if (c == '"') { if (i + 1 < t.Length && t[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
                else if (c == '"') q = true;
                else if (c == ',') { cur.Add(sb.ToString()); sb.Length = 0; }
                else if (c == '\n') { cur.Add(sb.ToString()); sb.Length = 0; rows.Add(cur.ToArray()); cur = new List<string>(); }
                else if (c != '\r') sb.Append(c);
            }
            if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); rows.Add(cur.ToArray()); }
            return rows;
        }
        // Filas como diccionario columna -> valor (la primera fila son los titulos)
        public static List<Dictionary<string, string>> Records(string t)
        {
            var rows = Parse(t); var res = new List<Dictionary<string, string>>(); if (rows.Count < 2) return res;
            string[] h = rows[0];
            for (int r = 1; r < rows.Count; r++)
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < h.Length && c < rows[r].Length; c++) d[h[c]] = rows[r][c];
                res.Add(d);
            }
            return res;
        }
    }

    // Cuadros de dialogo sencillos
    static class Dlg
    {
        public static string Ask(IWin32Window owner, string title, string prompt, string def, bool password)
        {
            // Desde un hilo de trabajo (acciones de ActionForm) el cuadro se abre en el hilo de la ventana: si no, queda
            // escondido detrás o no sale, y la acción se queda esperando sin avisar nada.
            var oc = owner as Control;
            if (oc != null && oc.InvokeRequired)
            {
                string r = null;
                try { oc.Invoke((Action)delegate { r = Ask(owner, title, prompt, def, password); }); } catch { }
                return r;
            }
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Brand.Bg, Font = Brand.Body(9f) })
            {
                // el texto puede ocupar varias líneas: el cuadro crece con él
                int ph = Math.Max(38, TextRenderer.MeasureText(prompt ?? "", f.Font, new Size(372, 1000), TextFormatFlags.WordBreak).Height + 4);
                f.ClientSize = new Size(400, ph + 100);
                var l = new Label { Text = prompt, AutoSize = false, Location = new Point(14, 12), Size = new Size(372, ph) };
                var t = new TextBox { Location = new Point(14, 16 + ph), Width = 372, Text = def ?? "", UseSystemPasswordChar = password };
                var ok = new Button { Text = "Aceptar", DialogResult = DialogResult.OK, Location = new Point(216, 56 + ph), Size = new Size(84, 30) }; Brand.StyleButton(ok, true);
                var no = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Location = new Point(306, 56 + ph), Size = new Size(84, 30) }; Brand.StyleButton(no, false);
                f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text : null;
            }
        }

        // Elegir carpeta desde un hilo de trabajo o desde la ventana
        public static string Folder(Control owner, string description)
        {
            string r = null;
            Action a = delegate { using (var d = new FolderBrowserDialog { Description = description }) if (d.ShowDialog(owner) == DialogResult.OK) r = d.SelectedPath; };
            if (owner.InvokeRequired) owner.Invoke(a); else a();
            return r;
        }
        public static string OpenFile(Control owner, string filter)
        {
            string r = null;
            Action a = delegate { using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(owner) == DialogResult.OK) r = d.FileName; };
            if (owner.InvokeRequired) owner.Invoke(a); else a();
            return r;
        }
    }

    // ============================================================ WINDOWS UPDATE: POSTERGAR POR MESES O AÑOS
    // Combina varias cosas porque ninguna sola aguanta: pausa con fecha lejana (la misma que usa Configuración),
    // aplazamiento maximo de las politicas, version de Windows fijada (no salta a la siguiente), sin reinicios
    // automaticos, "avisar antes de descargar" y sin drivers por Windows Update.
    static class WuPolicy
    {
        public static RegistryKey Hive = Registry.LocalMachine;     // (las pruebas apuntan a una clave temporal de HKCU)
        public static string Prefix = "";
        public static bool Test;

        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        const string PolAU = Pol + @"\AU";
        const string UX = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        const string UXViejo = @"SOFTWARE\Microsoft\Windows\WindowsUpdate\UX\Settings";   // ruta equivocada que usaban las versiones hasta la 1.22.3 (Windows no la lee)
        const string RebootTask = @"\Microsoft\Windows\UpdateOrchestrator\Reboot";

        static readonly string[] UxValues = { "FlightSettingsMaxPauseDays", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime", "PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdates", "PauseQualityUpdates", "TrayIconVisibility" };
        static readonly string[] PolValues = { "DeferFeatureUpdates", "DeferFeatureUpdatesPeriodInDays", "DeferQualityUpdates", "DeferQualityUpdatesPeriodInDays", "ExcludeWUDriversInQualityUpdate", "TargetReleaseVersion", "ProductVersion", "TargetReleaseVersionInfo", "SetUpdateNotificationLevel", "UpdateNotificationLevel" };

        const string DrvSearch = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";   // «Configuración de instalación de dispositivos» del Panel de control

        // on: sin drivers por Windows Update (aunque el servicio vuelva a encenderse) ni búsqueda en internet al conectar un dispositivo
        public static void NoDrivers(bool on, Action<string> l)
        {
            using (var k = Hive.CreateSubKey(P(Pol))) { if (on) k.SetValue("ExcludeWUDriversInQualityUpdate", 1, RegistryValueKind.DWord); else k.DeleteValue("ExcludeWUDriversInQualityUpdate", false); }
            using (var k = Hive.CreateSubKey(P(DrvSearch))) k.SetValue("SearchOrderConfig", on ? 0 : 1, RegistryValueKind.DWord);
            l(on ? "✔ Drivers bloqueados: no llegan por Windows Update ni se buscan en internet al conectar un dispositivo (se usan los que ya tiene el equipo)."
                 : "✔ Drivers permitidos: Windows los busca en internet al conectar un dispositivo.");
        }

        // Modo «solo drivers»: Windows no descarga ni instala nada por su cuenta y la versión queda fijada, pero los drivers sí llegan.
        // Sin pausa ni ExcludeWUDrivers, porque las dos cosas frenan también los drivers.
        public static void DriversOnly(Action<string> l)
        {
            using (var k = Hive.OpenSubKey(P(UX), true)) { if (k != null) foreach (string n in UxValues) if (n != "TrayIconVisibility") k.DeleteValue(n, false); }
            if (!Test) try { Registry.LocalMachine.DeleteSubKeyTree(UXViejo, false); } catch { }
            string prod, ver; WinVersion(out prod, out ver);
            using (var k = Hive.CreateSubKey(P(Pol)))
            {
                k.SetValue("DeferFeatureUpdates", 1, RegistryValueKind.DWord); k.SetValue("DeferFeatureUpdatesPeriodInDays", 365, RegistryValueKind.DWord);
                k.SetValue("DeferQualityUpdates", 1, RegistryValueKind.DWord); k.SetValue("DeferQualityUpdatesPeriodInDays", 30, RegistryValueKind.DWord);
                if (ver != "") { k.SetValue("TargetReleaseVersion", 1, RegistryValueKind.DWord); k.SetValue("ProductVersion", prod); k.SetValue("TargetReleaseVersionInfo", ver); }
            }
            using (var k = Hive.CreateSubKey(P(PolAU)))
            {
                k.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord);
                k.SetValue("NoAutoRebootWithLoggedOnUsers", 1, RegistryValueKind.DWord);
                k.DeleteValue("AUOptions", false);
            }
            l("✔ Windows ya no descarga ni instala actualizaciones por su cuenta" + (ver != "" ? "; versión fijada en " + prod + " " + ver : "") + ".");
            NoDrivers(false, l);
            Silence(l);
            if (!Test) Sys.Run("schtasks.exe", "/Change /TN \"" + RebootTask + "\" /Disable", null, 30000, false);
        }

        // Solo drivers = actualización automática apagada pero sin excluir drivers (el bloqueo total sí los excluye)
        public static bool IsDriversOnly()
        {
            object na = Get(PolAU, "NoAutoUpdate"), dr = Get(Pol, "ExcludeWUDriversInQualityUpdate");
            return na != null && Convert.ToInt32(na) == 1 && (dr == null || Convert.ToInt32(dr) == 0);
        }

        // Quita el icono de Windows Update junto a la hora y los avisos de «faltan actualizaciones importantes»
        public static void Silence(Action<string> l)
        {
            using (var k = Hive.CreateSubKey(P(UX))) k.SetValue("TrayIconVisibility", 0, RegistryValueKind.DWord);
            using (var k = Hive.CreateSubKey(P(Pol))) { k.SetValue("SetUpdateNotificationLevel", 1, RegistryValueKind.DWord); k.SetValue("UpdateNotificationLevel", 2, RegistryValueKind.DWord); }
            if (!Test)
                foreach (string pn in new[] { "MusNotifyIcon", "MusNotification", "MusNotificationUx" })
                    foreach (var p in Process.GetProcessesByName(pn)) try { p.Kill(); } catch { } finally { p.Dispose(); }
            Toasts(false);
            l("Sin icono de Windows Update junto a la hora ni avisos de actualizaciones pendientes.");
        }

        // Notificaciones de Windows Update («Necesitas algunas actualizaciones»): van por usuario, igual que en Configuración > Notificaciones.
        // La Caja corre como administrador, que puede ser otra cuenta: se cambian las de todos los usuarios con sesión abierta.
        const string Toast = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.WindowsUpdate.Notification";
        static List<string> UserSids()
        {
            return Registry.Users.GetSubKeyNames().Where(x => (x.StartsWith("S-1-5-21-") || x.StartsWith("S-1-12-1-")) && !x.EndsWith("_Classes")).ToList();
        }
        static void ToastKey(RegistryKey root, string path, bool on)
        {
            if (on) { using (var k = root.OpenSubKey(path, true)) if (k != null) k.DeleteValue("Enabled", false); }
            else using (var k = root.CreateSubKey(path)) k.SetValue("Enabled", 0, RegistryValueKind.DWord);
        }
        static void Toasts(bool on)
        {
            if (Test) { ToastKey(Hive, P(Toast), on); return; }
            foreach (string sid in UserSids()) try { ToastKey(Registry.Users, sid + @"\" + Toast, on); } catch { }
        }
        static bool ToastOff(RegistryKey root, string path)
        {
            try { using (var k = root.OpenSubKey(path)) return k != null && Is(k.GetValue("Enabled"), 0); } catch { return false; }
        }
        static bool Is(object v, int n) { try { return v != null && Convert.ToInt32(v) == n; } catch { return false; } }

        public static bool NoticesHidden()
        {
            return Is(Get(UX, "TrayIconVisibility"), 0) && Is(Get(Pol, "SetUpdateNotificationLevel"), 1) && Is(Get(Pol, "UpdateNotificationLevel"), 2)
                && (Test ? ToastOff(Hive, P(Toast)) : UserSids().All(x => ToastOff(Registry.Users, x + @"\" + Toast)));
        }

        static bool Future(object v, out DateTime d)
        {
            return DateTime.TryParse(Convert.ToString(v), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) && d > DateTime.UtcNow;
        }
        // La pausa quedó solo en la clave equivocada (Caja 1.22.2 o anterior): Windows no la está respetando
        static bool PauseLost() { DateTime d; return ActiveDays() == 0 && Future(Get(UXViejo, "PauseUpdatesExpiryTime"), out d); }

        // Qué le falta a una postergación hecha con una Caja anterior ("" = nada). Una pausa corta puesta desde Configuración no cuenta.
        public static string Incomplete()
        {
            if (PauseLost()) return "La hizo una Caja antigua y Windows no respeta la pausa";
            bool ours = Is(Get(PolAU, "NoAutoUpdate"), 1) || (ActiveDays() > 0 && Is(Get(PolAU, "AUOptions"), 2));
            return ours && !NoticesHidden() ? "Windows todavía puede avisar de actualizaciones pendientes" : "";
        }

        // Completa lo que falta sin cambiar el modo ni el plazo que ya tenía el equipo
        public static void Repair(Action<string> l)
        {
            if (PauseLost())
            {
                using (var o = Hive.OpenSubKey(P(UXViejo))) using (var k = Hive.CreateSubKey(P(UX)))
                {
                    foreach (string n in UxValues) { object v = o.GetValue(n); if (v != null && n != "TrayIconVisibility") k.SetValue(n, v, o.GetValueKind(n)); }
                    k.SetValue("PauseFeatureUpdates", 1, RegistryValueKind.DWord); k.SetValue("PauseQualityUpdates", 1, RegistryValueKind.DWord);
                }
                DateTime d; Future(Get(UX, "PauseUpdatesExpiryTime"), out d);
                l("✔ Pausa puesta donde Windows la lee, con el mismo plazo: hasta el " + d.ToLocalTime().ToString("dd/MM/yyyy") + ".");
            }
            try { Hive.DeleteSubKeyTree(P(UXViejo), false); } catch { }
            Silence(l);
        }
        static readonly string[] AuValues = { "NoAutoRebootWithLoggedOnUsers", "AUOptions" };      // NoAutoUpdate lo gestiona el bloqueo total

        static string P(string s) { return Prefix + s; }
        static string Iso(DateTime d) { return d.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }

        public static void WinVersion(out string product, out string ver)
        {
            product = "Windows 10"; ver = "";
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build; int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber", "0")), out build);
                    if (build >= 22000) product = "Windows 11";
                    ver = Convert.ToString(k.GetValue("DisplayVersion", ""));
                    if (ver == "") ver = Convert.ToString(k.GetValue("ReleaseId", ""));
                }
            }
            catch { }
        }

        public static void Apply(int days, Action<string> l)
        {
            DateTime now = DateTime.UtcNow, end = now.AddDays(days); string a = Iso(now), b = Iso(end);
            using (var k = Hive.CreateSubKey(P(UX)))
            {
                k.SetValue("FlightSettingsMaxPauseDays", days + 7, RegistryValueKind.DWord);
                k.SetValue("PauseFeatureUpdatesStartTime", a); k.SetValue("PauseFeatureUpdatesEndTime", b);
                k.SetValue("PauseQualityUpdatesStartTime", a); k.SetValue("PauseQualityUpdatesEndTime", b);
                k.SetValue("PauseUpdatesStartTime", a); k.SetValue("PauseUpdatesExpiryTime", b);
                k.SetValue("PauseFeatureUpdates", 1, RegistryValueKind.DWord); k.SetValue("PauseQualityUpdates", 1, RegistryValueKind.DWord);
            }
            if (!Test) try { Registry.LocalMachine.DeleteSubKeyTree(UXViejo, false); } catch { }
            l("Pausa de actualizaciones hasta el " + end.ToLocalTime().ToString("dd/MM/yyyy") + " (" + days + " días).");
            string prod, ver; WinVersion(out prod, out ver);
            using (var k = Hive.CreateSubKey(P(Pol)))
            {
                k.SetValue("DeferFeatureUpdates", 1, RegistryValueKind.DWord); k.SetValue("DeferFeatureUpdatesPeriodInDays", 365, RegistryValueKind.DWord);
                k.SetValue("DeferQualityUpdates", 1, RegistryValueKind.DWord); k.SetValue("DeferQualityUpdatesPeriodInDays", 30, RegistryValueKind.DWord);
                k.SetValue("ExcludeWUDriversInQualityUpdate", 1, RegistryValueKind.DWord);
                if (ver != "")
                {
                    k.SetValue("TargetReleaseVersion", 1, RegistryValueKind.DWord); k.SetValue("ProductVersion", prod); k.SetValue("TargetReleaseVersionInfo", ver);
                    l("Versión fijada: " + prod + " " + ver + " (no saltará a la siguiente versión grande).");
                }
            }
            l("Aplazamiento máximo de las políticas y sin drivers por Windows Update.");
            using (var k = Hive.CreateSubKey(P(PolAU)))
            {
                k.SetValue("NoAutoRebootWithLoggedOnUsers", 1, RegistryValueKind.DWord);
                k.SetValue("AUOptions", 2, RegistryValueKind.DWord);
                k.SetValue("NoAutoUpdate", 0, RegistryValueKind.DWord);
            }
            l("Sin reinicios automáticos con una sesión abierta; Windows solo avisa, no descarga ni instala solo.");
            Silence(l);
            if (!Test) Sys.Run("schtasks.exe", "/Change /TN \"" + RebootTask + "\" /Disable", null, 30000, false);
        }

        public static void Remove(Action<string> l)
        {
            Action<string, string[]> del = delegate (string path, string[] names)
            {
                using (var k = Hive.OpenSubKey(P(path), true)) { if (k != null) foreach (string n in names) k.DeleteValue(n, false); }
            };
            del(UX, UxValues); del(Pol, PolValues); del(PolAU, AuValues);
            if (!Test) try { Registry.LocalMachine.DeleteSubKeyTree(UXViejo, false); } catch { }
            Toasts(true);
            l("Postergación quitada: pausa, aplazamientos, versión fijada, modo «avisar» y avisos ocultos.");
            if (!Test) Sys.Run("schtasks.exe", "/Change /TN \"" + RebootTask + "\" /Enable", null, 30000, false);
        }

        static object Get(string path, string name)
        {
            try { using (var k = Hive.OpenSubKey(P(path))) return k == null ? null : k.GetValue(name); } catch { return null; }
        }

        // Días de la postergación puesta ahora (según el máximo que se fijó al aplicarla), 0 si no hay pausa vigente
        public static int ActiveDays()
        {
            string exp = Convert.ToString(Get(UX, "PauseUpdatesExpiryTime")); DateTime d;
            if (exp == "" || !DateTime.TryParse(exp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) || d <= DateTime.UtcNow) return 0;
            object mx = Get(UX, "FlightSettingsMaxPauseDays"); int days = 0;
            try { days = mx == null ? 0 : Convert.ToInt32(mx) - 7; } catch { }
            return days > 0 ? days : 1;
        }

        public static List<Item> Describe()
        {
            var r = new List<Item>();
            string exp = Convert.ToString(Get(UX, "PauseUpdatesExpiryTime")); DateTime d;
            if (exp != "" && DateTime.TryParse(exp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) && d > DateTime.UtcNow)
            {
                int left = (int)(d - DateTime.UtcNow).TotalDays;
                r.Add(new Item("Postergación", "Pausada hasta", "✔ " + d.ToLocalTime().ToString("dd/MM/yyyy") + "   (faltan " + left.ToString("N0") + " días, ≈ " + (left / 365.0).ToString("0.0") + " años)"));
            }
            else r.Add(new Item("Postergación", "Pausada hasta", "no hay pausa activa"));
            object fv = Get(Pol, "TargetReleaseVersionInfo");
            r.Add(new Item("Postergación", "Versión de Windows fijada", fv == null || Convert.ToString(fv) == "" ? "no" : "✔ " + Convert.ToString(Get(Pol, "ProductVersion")) + " " + fv));
            object df = Get(Pol, "DeferFeatureUpdatesPeriodInDays"), dq = Get(Pol, "DeferQualityUpdatesPeriodInDays");
            r.Add(new Item("Postergación", "Aplazar versiones nuevas", df == null ? "no" : "✔ " + df + " días"));
            r.Add(new Item("Postergación", "Aplazar parches de calidad", dq == null ? "no" : "✔ " + dq + " días"));
            object nr = Get(PolAU, "NoAutoRebootWithLoggedOnUsers");
            r.Add(new Item("Postergación", "Reinicio automático con sesión abierta", nr != null && Convert.ToInt32(nr) == 1 ? "✔ bloqueado" : "permitido"));
            object ao = Get(PolAU, "AUOptions"), na = Get(PolAU, "NoAutoUpdate");
            object dr = Get(Pol, "ExcludeWUDriversInQualityUpdate");
            bool sinDrv = dr != null && Convert.ToInt32(dr) == 1;
            string modo = na != null && Convert.ToInt32(na) == 1 ? (sinDrv ? "⚠ desactivada del todo (bloqueo total)" : "✔ desactivada · solo drivers") : ao != null && Convert.ToInt32(ao) == 2 ? "✔ solo avisar" : "automática (predeterminado de Windows)";
            r.Add(new Item("Postergación", "Instalación automática", modo));
            r.Add(new Item("Postergación", "Drivers por Windows Update", sinDrv ? "✔ excluidos" : "permitidos"));
            object so = Get(DrvSearch, "SearchOrderConfig");
            r.Add(new Item("Postergación", "Buscar drivers al conectar un dispositivo", so != null && Convert.ToInt32(so) == 0 ? "no" : "sí"));
            r.Add(new Item("Postergación", "Icono junto a la hora y avisos", NoticesHidden() ? "✔ ocultos" : Incomplete() != "" ? "⚠ visibles" : "visibles"));
            return r;
        }
    }

    class UpdateControlForm : ActionForm
    {
        static readonly string[] Svcs = { "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS" };
        // WaaSMedicSvc (Medic) vuelve a encender los otros dos si lo dejamos activo; BITS no se toca porque lo usan otros programas
        static readonly string[] SvcsBloqueo = { "wuauserv", "UsoSvc", "WaaSMedicSvc" };

        public UpdateControlForm() : base("Control de Windows Update", "Pospone las actualizaciones automáticas por meses o años", 900, 640, 270)
        {
            StateProvider = State; VerdictProvider = Judge; BusyLine = "Leyendo la postergación y los servicios";
            bFix = AddAction("Corregir la postergación", delegate (Action<string> l)
            {
                WuPolicy.Repair(l);
                string falta = WuPolicy.Incomplete();
                if (falta != "") l("✖ No se pudo completar: " + falta); else l("Listo. No hace falta reiniciar.");
            }, null, true, 210);
            bFix.Visible = false;     // solo aparece si a la postergación le falta algo (Judge)
            var bDrv = AddAction("Solo drivers", delegate (Action<string> l)
            {
                foreach (string s in SvcsBloqueo) if (SvcDisabled(s)) SvcOn(s, false, l);     // si venía de un bloqueo total
                WuPolicy.DriversOnly(l);
                l("Listo. Windows no se actualizará solo, pero los drivers sí llegan: al conectar un dispositivo nuevo o con «Instalar drivers pendientes».");
            }, "Windows dejará de descargar e instalar actualizaciones por su cuenta (incluidos parches de seguridad) y se quedará en su versión actual. " +
               "Los drivers sí se seguirán instalando. ¿Continuar?", true, 170);
            Current(bDrv, delegate { return WuPolicy.IsDriversOnly() && !Blocked(); });
            AddAction("Instalar drivers pendientes", delegate (Action<string> l) { InstallDrivers(l); }, null, false, 210);
            string warn = "Windows no instalará actualizaciones (incluidos parches de seguridad) hasta que termine el plazo o quites la postergación. " +
                          "Conviene instalar las actualizaciones a mano de vez en cuando. ¿Continuar?";
            Action<string, int, bool> plazo = delegate (string txt, int dias, bool main)
            {
                var b = AddAction(txt, delegate (Action<string> l) { WuPolicy.Apply(dias, l); l("Listo. No hace falta reiniciar."); }, warn, main, 170);
                Current(b, delegate { return WuPolicy.ActiveDays() == dias; });
            };
            plazo("Postergar 1 año", 365, true); plazo("Postergar 5 años", 1825, true); plazo("Postergar 10 años", 3650, true);
            var bNone = AddAction("Quitar la postergación", delegate (Action<string> l) { WuPolicy.Remove(l); l("Listo."); }, null, false, 200);
            Current(bNone, delegate { return WuPolicy.ActiveDays() == 0 && !Blocked() && !WuPolicy.IsDriversOnly() && WuPolicy.Incomplete() == ""; });
            var bBlock = AddAction("Bloqueo total (apaga los servicios)", delegate (Action<string> l)
            {
                foreach (string s in SvcsBloqueo) SvcOff(s, l);
                try { using (var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU")) k.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord); l("✔ Política «no actualizar automáticamente» activada"); } catch (Exception ex) { l(ex.Message); }
                try { WuPolicy.NoDrivers(true, l); } catch (Exception ex) { l(ex.Message); }
                try { WuPolicy.Silence(l); } catch (Exception ex) { l(ex.Message); }
                l("Servicios de Windows Update apagados. Ya no se podrá actualizar, ni siquiera drivers ni desde Configuración, hasta reactivarlos.");
            }, "Se apagan los servicios de Windows Update. Es lo más fuerte: tampoco llegarán drivers, ni se actualizarán Microsoft Store y Defender. ¿Continuar?", false, 250);
            Current(bBlock, Blocked);
            AddAction("Reactivar todo", delegate (Action<string> l)
            {
                foreach (string s in Svcs) SvcOn(s, s == "wuauserv" || s == "UsoSvc", l);
                try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", true)) if (k != null) k.DeleteValue("NoAutoUpdate", false); } catch (Exception ex) { l(ex.Message); }
                WuPolicy.Remove(l);
                try { WuPolicy.NoDrivers(false, l); } catch (Exception ex) { l(ex.Message); }
                l("Windows Update vuelve a funcionar con normalidad.");
            }, null, false, 170);
            AddAction("Buscar actualizaciones ahora", delegate (Action<string> l) { Sys.Run("usoclient.exe", "StartScan", l); l("Búsqueda iniciada (mira Configuración > Windows Update)."); }, null, false, 210);
            AddAction("Abrir Windows Update", delegate (Action<string> l) { try { Process.Start("ms-settings:windowsupdate"); } catch { } });
        }

        static string SvcState(string s)
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT State FROM Win32_Service WHERE Name='" + s + "'").Get()) return Convert.ToString(m["State"]); } catch { }
            return "";
        }

        static string SvcName(string s)
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT DisplayName FROM Win32_Service WHERE Name='" + s + "'").Get()) return Convert.ToString(m["DisplayName"]) + " (" + s + ")"; } catch { }
            return s;
        }

        // espera hasta que el servicio llegue al estado pedido (UsoSvc suele quedar unos segundos en «Stop Pending»)
        static bool SvcWait(string s, string want, int secs)
        {
            for (int i = 0; i < secs * 2; i++) { if (SvcState(s) == want) return true; System.Threading.Thread.Sleep(500); }
            return SvcState(s) == want;
        }

        // desactiva y detiene un servicio, con una sola línea de resultado en vez de la salida cruda de sc.exe
        // Start en el registro: 2 automático, 3 manual, 4 desactivado. Medic no deja que sc.exe lo cambie, pero el registro sí
        static bool SvcStartReg(string s, int start)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + s, true)) { if (k == null) return false; k.SetValue("Start", start, RegistryValueKind.DWord); return true; } } catch { return false; }
        }

        static void SvcOff(string s, Action<string> l)
        {
            if (SvcState(s) == "") return;     // no existe en esta versión de Windows
            string n = SvcName(s);
            bool okSc = Sys.Run("sc.exe", "config " + s + " start= disabled", null, 30000, false) == 0;
            if (!SvcStartReg(s, 4) && !okSc) { l("✖ " + n + ": no se pudo desactivar"); return; }
            if (SvcState(s) == "Stopped") { l("✔ " + n + ": desactivado (ya estaba detenido)"); return; }
            Sys.Run("sc.exe", "stop " + s, null, 30000, false);
            if (SvcWait(s, "Stopped", 20)) l("✔ " + n + ": desactivado y detenido");
            else l("✔ " + n + ": desactivado; se terminará de detener solo en unos segundos (o al reiniciar)");
        }

        static void SvcOn(string s, bool start, Action<string> l)
        {
            if (SvcState(s) == "") return;
            string n = SvcName(s);
            // como viene Windows: UsoSvc automático (inicio retrasado), los demás manuales
            string modo = s == "UsoSvc" ? "delayed-auto" : "demand";
            bool okSc = Sys.Run("sc.exe", "config " + s + " start= " + modo, null, 30000, false) == 0;
            if (!SvcStartReg(s, s == "UsoSvc" ? 2 : 3) && !okSc) { l("✖ " + n + ": no se pudo reactivar"); return; }
            if (!start) { l("✔ " + n + ": reactivado (se inicia cuando haga falta)"); return; }
            if (SvcState(s) != "Running") Sys.Run("sc.exe", "start " + s, null, 30000, false);
            l(SvcWait(s, "Running", 15) ? "✔ " + n + ": reactivado e iniciado" : "✔ " + n + ": reactivado (Windows lo iniciará cuando lo necesite)");
        }

        static bool SvcDisabled(string s)
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT StartMode FROM Win32_Service WHERE Name='" + s + "'").Get()) return Convert.ToString(m["StartMode"]) == "Disabled"; } catch { }
            return false;
        }

        // Pide a Windows Update solo los drivers que faltan y los instala (los parches de Windows no se tocan)
        static void InstallDrivers(Action<string> l)
        {
            if (SvcDisabled("wuauserv")) { l("✖ Windows Update está apagado (bloqueo total). Usa «Solo drivers» primero."); return; }
            try
            {
                dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
                session.ClientApplicationID = "Caja GigaTech";
                l("Buscando drivers en Windows Update (puede tardar un par de minutos)…");
                dynamic res = session.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                int count = res.Updates.Count;
                if (count == 0) { l("✔ No hay drivers pendientes: el equipo ya tiene los últimos que ofrece Windows Update."); return; }
                dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                l("Encontrados " + count + ":");
                for (int i = 0; i < count; i++)
                {
                    dynamic u = res.Updates[i];
                    try { if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { }
                    coll.Add(u); l("   • " + (string)u.Title);
                }
                l("Descargando…");
                dynamic dl = session.CreateUpdateDownloader(); dl.Updates = coll; dl.Download();
                l("Instalando…");
                dynamic inst = session.CreateUpdateInstaller(); inst.Updates = coll;
                dynamic r = inst.Install();
                int ok = 0;
                for (int i = 0; i < count; i++)
                {
                    int rc = (int)r.GetUpdateResult(i).ResultCode;
                    if (rc == 2 || rc == 3) ok++; else l("   ✖ No se instaló: " + (string)coll[i].Title);
                }
                l((ok == count ? "✔ " : "⚠ ") + ok + " de " + count + " drivers instalados." + ((bool)r.RebootRequired ? " Hay que reiniciar para terminar." : ""));
            }
            catch (Exception ex)
            {
                var com = ex as System.Runtime.InteropServices.COMException;
                l("✖ No se pudieron instalar los drivers: " + ex.Message + (com != null ? " (0x" + com.ErrorCode.ToString("X8") + ")" : ""));
            }
        }

        // bloqueo total = el servicio de Windows Update está desactivado
        static bool Blocked()
        {
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT StartMode FROM Win32_Service WHERE Name='wuauserv'").Get()) return Convert.ToString(m["StartMode"]) == "Disabled"; } catch { }
            return false;
        }

        Button bFix;
        Verdict Judge(List<Item> items)
        {
            string falta = WuPolicy.Incomplete();
            UI(delegate { bFix.Visible = falta != ""; });
            if (falta != "") return new Verdict(2, "Postergación incompleta", falta, "Pulsa «Corregir la postergación»: conserva el modo y el plazo que ya tenía el equipo.", "", "");
            if (Blocked()) return new Verdict(1, "Bloqueo total", "Los servicios de Windows Update están apagados", "Para volver a actualizar, pulsa «Reactivar todo».", "", "");
            if (WuPolicy.IsDriversOnly()) return new Verdict(1, "Solo drivers", "Windows no se actualiza solo, pero los drivers sí llegan", "", "", "");
            if (WuPolicy.ActiveDays() > 0) return new Verdict(1, "Actualizaciones en pausa", items.Where(x => x.Label == "Pausada hasta").Select(x => "Hasta el " + x.Value.Replace("✔ ", "")).FirstOrDefault(), "Conviene instalar los parches de seguridad a mano de vez en cuando.", "", "");
            return new Verdict(0, "Sin postergación", "Windows se actualiza por su cuenta", "", "", "");
        }

        List<Item> State()
        {
            var r = WuPolicy.Describe();
            foreach (string s in Svcs)
                try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT State, StartMode, DisplayName FROM Win32_Service WHERE Name='" + s + "'").Get()) r.Add(new Item("Servicios", Convert.ToString(m["DisplayName"]), (Convert.ToString(m["StartMode"]) == "Disabled" ? "⚠ desactivado" : "✔ " + m["StartMode"]) + "   " + m["State"])); } catch { }
            return r;
        }
    }

    // ============================================================ REPARAR EXPLORER E ICONOS
    static class ExplorerTools
    {
        public static string ExpDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer"); } }
        public static string IconDb { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IconCache.db"); } }

        public static List<string> IconFiles()
        {
            var l = new List<string>(); try { if (File.Exists(IconDb)) l.Add(IconDb); if (Directory.Exists(ExpDir)) l.AddRange(Directory.GetFiles(ExpDir, "iconcache_*.db")); } catch { }
            return l;
        }
        public static List<string> ThumbFiles()
        {
            var l = new List<string>(); try { if (Directory.Exists(ExpDir)) l.AddRange(Directory.GetFiles(ExpDir, "thumbcache_*.db")); } catch { }
            return l;
        }
        static long Size(List<string> f) { long t = 0; foreach (string s in f) try { t += new FileInfo(s).Length; } catch { } return t; }
        public static long IconBytes() { return Size(IconFiles()); }
        public static long ThumbBytes() { return Size(ThumbFiles()); }

        public static void Stop(Action<string> l)
        {
            foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            l("Explorador detenido."); Thread.Sleep(600);
        }
        // Windows relanza solo el escritorio; si no lo hace, se arranca a mano
        public static void EnsureRunning(Action<string> l)
        {
            for (int i = 0; i < 14; i++) { if (Process.GetProcessesByName("explorer").Length > 0) { l("Explorador en marcha."); return; } Thread.Sleep(500); }
            try { Process.Start("explorer.exe"); l("Explorador iniciado."); } catch (Exception ex) { l("No se pudo iniciar: " + ex.Message); }
        }
        public static void Restart(Action<string> l) { Stop(l); EnsureRunning(l); }

        public static int Delete(List<string> files, Action<string> l)
        {
            int n = 0;
            foreach (string f in files)
            {
                bool ok = false;
                for (int t = 0; t < 4 && !ok; t++) { try { File.Delete(f); ok = true; } catch { Thread.Sleep(400); } }
                if (ok) n++; else l("No se pudo borrar " + Path.GetFileName(f));
            }
            return n;
        }
    }

    class ExplorerFixForm : ActionForm
    {
        public ExplorerFixForm() : base("Reparar Explorer e íconos", "Reinicia el escritorio y limpia las cachés de íconos y miniaturas", 780, 520, 120)
        {
            StateProvider = State;
            AddAction("Reiniciar Explorer", delegate (Action<string> l) { ExplorerTools.Restart(l); }, null, true, 170);
            AddAction("Limpiar caché de íconos", delegate (Action<string> l)
            {
                ExplorerTools.Stop(l); int n = ExplorerTools.Delete(ExplorerTools.IconFiles(), l); l("Archivos de caché de íconos borrados: " + n); ExplorerTools.EnsureRunning(l);
            }, "Se cierra el Explorador un momento (la barra de tareas desaparece unos segundos) y se reconstruye la caché de íconos. ¿Continuar?", false, 200);
            AddAction("Limpiar caché de miniaturas", delegate (Action<string> l)
            {
                ExplorerTools.Stop(l); int n = ExplorerTools.Delete(ExplorerTools.ThumbFiles(), l); l("Archivos de caché de miniaturas borrados: " + n); ExplorerTools.EnsureRunning(l);
            }, "Se cierra el Explorador un momento y se borran las miniaturas guardadas (se vuelven a generar). ¿Continuar?", false, 220);
            AddAction("Limpiar todo y reiniciar", delegate (Action<string> l)
            {
                ExplorerTools.Stop(l);
                int a = ExplorerTools.Delete(ExplorerTools.IconFiles(), l), b = ExplorerTools.Delete(ExplorerTools.ThumbFiles(), l);
                l("Borrados: " + a + " de íconos y " + b + " de miniaturas."); ExplorerTools.EnsureRunning(l);
            }, "Se cierra el Explorador un momento y se borran las cachés de íconos y miniaturas. ¿Continuar?", false, 200);
        }

        List<Item> State()
        {
            var r = new List<Item>();
            r.Add(new Item("", "Caché de íconos", Sys.Fmt(ExplorerTools.IconBytes()) + "  (" + ExplorerTools.IconFiles().Count + " archivos)"));
            r.Add(new Item("", "Caché de miniaturas", Sys.Fmt(ExplorerTools.ThumbBytes()) + "  (" + ExplorerTools.ThumbFiles().Count + " archivos)"));
            try { var p = Process.GetProcessesByName("explorer"); r.Add(new Item("", "Explorador de Windows", p.Length > 0 ? "✔ en marcha desde " + p[0].StartTime.ToString("dd/MM HH:mm") : "⚠ no está en marcha")); } catch { }
            return r;
        }
    }

    // ============================================================ MICROSOFT STORE: REINSTALAR / REPARAR
    class StoreForm : ActionForm
    {
        static readonly string[] Svcs = { "InstallService", "ClipSVC", "AppXSvc", "wlidsvc", "TokenBroker" };

        public StoreForm() : base("Microsoft Store", "Reinstala o repara la Microsoft Store y sus componentes", 880, 640, 230)
        {
            StateProvider = State;
            AddAction("Reinstalar Microsoft Store", delegate (Action<string> l) { Reinstall(l); },
                "Se vuelve a registrar la Microsoft Store con sus componentes y, si no existe, se descarga con wsreset (necesita internet). No se pierde ninguna app ni dato.\n\n" +
                "Cierra otras apps de la Store antes de empezar: si alguna usa el mismo componente compartido (VCLibs, UI.Xaml) que se está reinstalando, ese paso puede fallar mientras la app siga abierta. ¿Continuar?", true, 220);
            AddAction("Reparar servicios y políticas", delegate (Action<string> l) { FixBlocks(l); l("Listo."); }, null, false, 220);
            AddAction("Limpiar caché de la Store", delegate (Action<string> l)
            {
                l("Ejecutando wsreset (se abrirá la Store al terminar)…"); Sys.Run("wsreset.exe", "", l, 180000, false); l("Listo.");
            }, null, false, 200);
            AddAction("Abrir Microsoft Store", delegate (Action<string> l) { try { Process.Start("ms-windows-store:"); } catch (Exception ex) { l(ex.Message); } });
        }

        // Quita lo que bloquea la Store: politicas de "quitar la tienda" y servicios apagados
        static void FixBlocks(Action<string> l)
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Policies\Microsoft\WindowsStore", true))
                        if (k != null) { foreach (string n in new[] { "RemoveWindowsStore", "DisableStoreApps" }) if (k.GetValue(n) != null) { k.DeleteValue(n, false); l("Política quitada: " + n + " (" + (hive == Registry.LocalMachine ? "equipo" : "usuario") + ")"); } }
                }
                catch (Exception ex) { l("No se pudo revisar políticas: " + ex.Message); }
            foreach (string s in Svcs) { Sys.Run("sc.exe", "config " + s + " start= demand", null); Sys.Run("sc.exe", "start " + s, null); }
            l("Servicios de la Store en inicio manual y en marcha.");
        }

        static bool HasStore() { return Ps.Out("(Get-AppxPackage -AllUsers -Name Microsoft.WindowsStore | Measure-Object).Count").Trim() != "0"; }

        static void Reinstall(Action<string> l)
        {
            FixBlocks(l);
            l("Registrando la Store y sus componentes…");
            Ps.Log("$n=0; foreach ($nm in 'Microsoft.VCLibs*','Microsoft.NET.Native.Framework*','Microsoft.NET.Native.Runtime*','Microsoft.UI.Xaml*','Microsoft.Services.Store.Engagement','Microsoft.WindowsStore','Microsoft.StorePurchaseApp','Microsoft.DesktopAppInstaller') {" +
                   " Get-AppxPackage -AllUsers -Name $nm -ErrorAction SilentlyContinue | ForEach-Object {" +
                   "  $m=Join-Path $_.InstallLocation 'AppxManifest.xml';" +
                   "  if ($_.InstallLocation -and (Test-Path $m)) { try { Add-AppxPackage -DisableDevelopmentMode -Register $m -ErrorAction Stop; $n++; 'Registrado: ' + $_.Name + ' ' + $_.Version } catch { 'No se pudo registrar ' + $_.Name + ': ' + $_.Exception.Message } } } };" +
                   " 'Paquetes registrados: ' + $n", l, 900000);
            if (!HasStore())
            {
                l("La Microsoft Store no está instalada: se descarga con «wsreset -i» (puede tardar un par de minutos)…");
                try { Process.Start(new ProcessStartInfo("wsreset.exe", "-i") { CreateNoWindow = true, UseShellExecute = false }); } catch (Exception ex) { l("No se pudo iniciar wsreset: " + ex.Message); }
                for (int i = 0; i < 40; i++) { Thread.Sleep(5000); if (HasStore()) break; if (i % 6 == 5) l("Esperando la instalación…"); }
            }
            string v = Ps.Out("(Get-AppxPackage -AllUsers -Name Microsoft.WindowsStore | Select-Object -First 1).Version").Trim();
            l(v != "" ? "✔ Microsoft Store instalada (versión " + v + ")." : "✖ La Store sigue sin aparecer. Comprueba la conexión a internet, ejecuta «Reparar Windows» (DISM y SFC) y vuelve a intentarlo.");
        }

        List<Item> State()
        {
            var r = new List<Item>(); string e;
            var pk = Csv.Records(Ps.Out("Get-AppxPackage -AllUsers | Where-Object { $_.Name -in 'Microsoft.WindowsStore','Microsoft.StorePurchaseApp','Microsoft.DesktopAppInstaller' } | Select-Object Name,Version,Status | ConvertTo-Csv -NoTypeInformation", 90000, out e));
            foreach (string nm in new[] { "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller" })
            {
                var f = pk.FirstOrDefault(x => x["Name"] == nm);
                string label = nm == "Microsoft.WindowsStore" ? "Microsoft Store" : nm == "Microsoft.StorePurchaseApp" ? "Compras de la Store" : "Instalador de aplicaciones (winget)";
                r.Add(new Item("Componentes", label, f == null ? "⚠ no instalado" : (f["Status"] == "Ok" ? "✔ " : "⚠ ") + f["Version"] + (f["Status"] == "Ok" ? "" : "  (" + f["Status"] + ")")));
            }
            foreach (string s in Svcs)
                try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT State, StartMode, DisplayName FROM Win32_Service WHERE Name='" + s + "'").Get()) r.Add(new Item("Servicios", Convert.ToString(m["DisplayName"]), (Convert.ToString(m["StartMode"]) == "Disabled" ? "⚠ desactivado" : "✔ " + m["StartMode"]) + "   " + m["State"])); } catch { }
            bool blocked = false;
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try { using (var k = hive.OpenSubKey(@"SOFTWARE\Policies\Microsoft\WindowsStore")) if (k != null && (Convert.ToInt32(k.GetValue("RemoveWindowsStore", 0)) == 1 || Convert.ToInt32(k.GetValue("DisableStoreApps", 0)) == 1)) blocked = true; } catch { }
            r.Add(new Item("Bloqueos", "Política que quita la Store", blocked ? "⚠ activa" : "✔ no hay"));
            return r;
        }
    }

    // ============================================================ PUNTOS DE RESTAURACION Y RESPALDO DEL REGISTRO
    class RestoreForm : ActionForm
    {
        public RestoreForm() : base("Restauración y registro", "Punto de restauración y copia de seguridad del registro", 820, 600, 120)
        {
            StateProvider = State;
            AddAction("Crear punto de restauración", delegate (Action<string> l)
            {
                string desc = "GigaTech " + DateTime.Now.ToString("dd-MM-yyyy HH:mm");
                Ps.Log("$k='HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore';" +
                       "try { Enable-ComputerRestore -Drive \"$env:SystemDrive\\\" -ErrorAction Stop } catch { }" +
                       "$old=(Get-ItemProperty $k -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency;" +
                       "Set-ItemProperty $k SystemRestorePointCreationFrequency 0 -Type DWord;" +
                       "try { Checkpoint-Computer -Description '" + desc + "' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop; 'Punto creado: " + desc + "' } catch { 'ERROR: ' + $_.Exception.Message }" +
                       "if ($old -eq $null) { Remove-ItemProperty $k SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue } else { Set-ItemProperty $k SystemRestorePointCreationFrequency $old -Type DWord }", l);
            }, null, true, 220);
            AddAction("Ver puntos de restauración", delegate (Action<string> l)
            {
                Ps.Log("$p=@(Get-ComputerRestorePoint); if ($p.Count -eq 0) { 'No hay puntos de restauración.' } else { $p | ForEach-Object { '{0,4}  {1}  {2}' -f $_.SequenceNumber, ([Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime)).ToString('dd/MM/yyyy HH:mm'), $_.Description } }", l);
            }, null, false, 210);
            AddAction("Abrir Restaurar sistema", delegate (Action<string> l) { try { Process.Start("rstrui.exe"); l("Abierto."); } catch (Exception ex) { l(ex.Message); } }, null, false, 190);
            AddAction("Respaldar el registro", delegate (Action<string> l)
            {
                string dir = Dlg.Folder(this, "Carpeta donde guardar el respaldo del registro");
                if (dir == null) { l("Cancelado."); return; }
                string f = Path.Combine(dir, "Registro_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
                Directory.CreateDirectory(f);
                l("Guardando en " + f + " …");
                Sys.Run("reg.exe", "export HKCU \"" + Path.Combine(f, "HKCU.reg") + "\" /y", l);
                Sys.Run("reg.exe", "save HKLM\\SOFTWARE \"" + Path.Combine(f, "HKLM_SOFTWARE.hiv") + "\" /y", l);
                Sys.Run("reg.exe", "save HKLM\\SYSTEM \"" + Path.Combine(f, "HKLM_SYSTEM.hiv") + "\" /y", l);
                long tot = 0; foreach (string s in Directory.GetFiles(f)) tot += new FileInfo(s).Length;
                l("Listo: " + Directory.GetFiles(f).Length + " archivos, " + Sys.Fmt(tot) + ". Para volver atrás con HKCU usa «Importar .reg»; los .hiv se restauran desde el entorno de recuperación.");
                try { Process.Start("explorer.exe", "\"" + f + "\""); } catch { }
            }, null, false, 190);
            AddAction("Importar archivo .reg", delegate (Action<string> l)
            {
                string f = Dlg.OpenFile(this, "Archivo de registro|*.reg");
                if (f == null) { l("Cancelado."); return; }
                if ((DialogResult)Invoke(new Func<DialogResult>(delegate { return GigaBox.Show(this, "Se importará " + Path.GetFileName(f) + " al registro de Windows. ¿Continuar?", "Importar .reg", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2); })) != DialogResult.Yes) { l("Cancelado."); return; }
                Sys.Run("reg.exe", "import \"" + f + "\"", l);
            }, null, false, 190);
        }

        List<Item> State()
        {
            var r = new List<Item>(); int n = 0; DateTime last = DateTime.MinValue;
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher(@"root\default", "SELECT * FROM SystemRestore").Get())
                {
                    n++; DateTime d = ManagementDateTimeConverter.ToDateTime(Convert.ToString(m["CreationTime"])); if (d > last) last = d;
                }
                r.Add(new Item("", "Puntos de restauración", n == 0 ? "⚠ ninguno (la protección puede estar apagada)" : "✔ " + n));
                if (n > 0) r.Add(new Item("", "El más reciente", last.ToString("dd/MM/yyyy HH:mm")));
            }
            catch (Exception ex) { r.Add(new Item("", "Puntos de restauración", "no se pudo leer: " + ex.Message)); }
            try { var di = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); r.Add(new Item("", "Espacio libre en " + di.Name, Sys.Fmt(di.AvailableFreeSpace))); } catch { }
            return r;
        }
    }

    // ============================================================ DRIVERS: RESPALDAR Y RESTAURAR
    class DriversForm : ActionForm
    {
        public DriversForm() : base("Drivers", "Respalda y restaura los drivers de terceros del equipo", 860, 640, 190)
        {
            StateProvider = State;
            AddAction("Respaldar drivers", delegate (Action<string> l)
            {
                string dir = Dlg.Folder(this, "Carpeta donde guardar los drivers (se crea una subcarpeta con el nombre del equipo)");
                if (dir == null) { l("Cancelado."); return; }
                string f = Path.Combine(dir, "Drivers_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd"));
                Directory.CreateDirectory(f); l("Exportando drivers a " + f + " …");
                int rc = Sys.Run("pnputil.exe", "/export-driver * \"" + f + "\"", delegate (string s) { if (s.Contains("rror") || s.Contains("allo")) l(s); }, 900000, false);
                int n = Directory.GetDirectories(f).Length; long tot = 0;            // cada paquete de driver queda en su propia carpeta
                foreach (string s in Directory.GetFiles(f, "*", SearchOption.AllDirectories)) try { tot += new FileInfo(s).Length; } catch { }
                l(rc == 0 || n > 0 ? "Listo: " + n + " paquetes de drivers, " + Sys.Fmt(tot) + " (los de video y audio pesan mucho)." : "No se exportó ningún driver (código " + rc + ").");
                try { Process.Start("explorer.exe", "\"" + f + "\""); } catch { }
            }, null, true, 170);
            AddAction("Restaurar drivers desde carpeta", delegate (Action<string> l)
            {
                string dir = Dlg.Folder(this, "Carpeta con los drivers respaldados (se buscan los .inf dentro de todas las subcarpetas)");
                if (dir == null) { l("Cancelado."); return; }
                int n = Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories).Length;
                if (n == 0) { l("No hay archivos .inf en esa carpeta."); return; }
                l("Instalando " + n + " drivers…");
                Sys.Run("pnputil.exe", "/add-driver \"" + Path.Combine(dir, "*.inf") + "\" /subdirs /install", delegate (string s) { l(s); }, 1800000, false);
                l("Terminó. Si algún dispositivo sigue con problema, reinicia el equipo.");
            }, "Se instalarán los drivers de la carpeta elegida en este equipo. Usa solo drivers de este mismo modelo. ¿Continuar?", false, 230);
            AddAction("Buscar cambios de hardware", delegate (Action<string> l) { Sys.Run("pnputil.exe", "/scan-devices", l); l("Listo."); }, null, false, 190);
            AddAction("Abrir Administrador de dispositivos", delegate (Action<string> l) { try { Process.Start("devmgmt.msc"); } catch { } }, null, false, 240);
        }

        List<Item> State()
        {
            var r = new List<Item>();
            string o = Sys.Out("pnputil.exe", "/enum-drivers", 120000);
            var inf = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (Match m in Regex.Matches(o, @"oem\d+\.inf", RegexOptions.IgnoreCase)) inf.Add(m.Value);
            r.Add(new Item("Drivers", "De terceros instalados", inf.Count == 0 ? "no se pudo leer" : inf.Count.ToString()));
            int bad = 0;
            try
            {
                foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0").Get())
                {
                    bad++; if (bad <= 12) r.Add(new Item("Dispositivos con problema", Convert.ToString(m["Name"]) == "" ? "(sin nombre)" : Convert.ToString(m["Name"]), "⚠ código " + m["ConfigManagerErrorCode"]));
                }
            }
            catch { }
            if (bad == 0) r.Add(new Item("Dispositivos con problema", "Ninguno", "✔ todos funcionan"));
            else if (bad > 12) r.Add(new Item("Dispositivos con problema", "…y más", (bad - 12) + " adicionales"));
            return r;
        }
    }

    // ============================================================ VISOR DE PANTALLAZOS AZULES
    static class Bsod
    {
        static readonly Dictionary<long, string> Codes = new Dictionary<long, string> {
            { 0x0A, "IRQL_NOT_LESS_OR_EQUAL · driver o RAM defectuosa" }, { 0x1A, "MEMORY_MANAGEMENT · RAM dañada o driver" }, { 0x1E, "KMODE_EXCEPTION_NOT_HANDLED · driver o software" },
            { 0x3B, "SYSTEM_SERVICE_EXCEPTION · driver (a menudo de video)" }, { 0x3F, "NO_MORE_SYSTEM_PTES · fuga de memoria de un driver" }, { 0x50, "PAGE_FAULT_IN_NONPAGED_AREA · RAM, disco o driver" },
            { 0x7A, "KERNEL_DATA_INPAGE_ERROR · disco o cable fallando" }, { 0x7B, "INACCESSIBLE_BOOT_DEVICE · controlador de disco o cambio de modo SATA/AHCI" }, { 0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED · driver" },
            { 0x8E, "KERNEL_MODE_EXCEPTION_NOT_HANDLED · driver o RAM" }, { 0x9F, "DRIVER_POWER_STATE_FAILURE · driver con suspensión/energía" }, { 0xA0, "INTERNAL_POWER_ERROR · energía" },
            { 0xBE, "ATTEMPTED_WRITE_TO_READONLY_MEMORY · driver" }, { 0xC2, "BAD_POOL_CALLER · driver" }, { 0xC5, "DRIVER_CORRUPTED_EXPOOL · driver" },
            { 0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL · driver (red, video o audio)" }, { 0xEF, "CRITICAL_PROCESS_DIED · archivos del sistema o disco" }, { 0xF4, "CRITICAL_OBJECT_TERMINATION · disco o proceso crítico" },
            { 0xFC, "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY · driver" }, { 0x101, "CLOCK_WATCHDOG_TIMEOUT · CPU, BIOS o sobreclock" }, { 0x116, "VIDEO_TDR_FAILURE · driver de video o tarjeta" },
            { 0x117, "VIDEO_TDR_TIMEOUT_DETECTED · driver de video" }, { 0x124, "WHEA_UNCORRECTABLE_ERROR · fallo de hardware (CPU, RAM, placa)" }, { 0x133, "DPC_WATCHDOG_VIOLATION · driver o firmware del SSD" },
            { 0x139, "KERNEL_SECURITY_CHECK_FAILURE · driver o RAM" }, { 0x154, "UNEXPECTED_STORE_EXCEPTION · disco o antivirus" }
        };

        public static string Describe(long code)
        {
            string d; return "0x" + code.ToString("X") + " · " + (Codes.TryGetValue(code, out d) ? d : "código sin descripción en esta herramienta");
        }

        static List<EventRecord> Query(string xpath, int max)
        {
            var l = new List<EventRecord>();
            try
            {
                var q = new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true };
                using (var r = new EventLogReader(q)) { EventRecord e; while (l.Count < max && (e = r.ReadEvent()) != null) l.Add(e); }
            }
            catch { }
            return l;
        }
        static string When(EventRecord e) { return e.TimeCreated.HasValue ? e.TimeCreated.Value.ToString("dd/MM/yyyy HH:mm") : "?"; }

        public static List<Item> Run()
        {
            var r = new List<Item>();
            var bc = Query("*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and (EventID=1001)]]", 400);
            var kp = Query("*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41)]]", 400);
            string mini = @"C:\Windows\Minidump"; string[] dumps = new string[0];
            try { if (Directory.Exists(mini)) dumps = Directory.GetFiles(mini, "*.dmp"); } catch { }
            string full = @"C:\Windows\MEMORY.DMP";

            r.Add(new Item("Resumen", "Pantallazos azules registrados", bc.Count == 0 ? "✔ ninguno en el registro de eventos" : "⚠ " + bc.Count + "  (el último: " + When(bc[0]) + ")"));
            r.Add(new Item("Resumen", "Apagados inesperados (Kernel-Power 41)", kp.Count == 0 ? "✔ ninguno" : "⚠ " + kp.Count + "  (el último: " + When(kp[0]) + ")"));
            r.Add(new Item("Resumen", "Minidumps guardados", dumps.Length == 0 ? "ninguno" : dumps.Length.ToString()));
            try { r.Add(new Item("Resumen", "Volcado completo (MEMORY.DMP)", File.Exists(full) ? new FileInfo(full).LastWriteTime.ToString("dd/MM/yyyy HH:mm") + "  ·  " + Sys.Fmt(new FileInfo(full).Length) : "no existe")); } catch { }

            // causas mas repetidas
            var counts = new Dictionary<long, int>();
            foreach (var e in bc)
            {
                long c = CodeOf(e); if (c > 0) { int n; counts.TryGetValue(c, out n); counts[c] = n + 1; }
            }
            foreach (var kv in counts.OrderByDescending(x => x.Value).Take(5)) r.Add(new Item("Códigos más repetidos", kv.Value + (kv.Value == 1 ? " vez" : " veces"), Describe(kv.Key)));

            int shown = 0;
            foreach (var e in bc)
            {
                if (shown++ >= 15) break;
                long c = CodeOf(e); r.Add(new Item("Pantallazos recientes", When(e), c > 0 ? Describe(c) : "código no legible"));
            }
            shown = 0;
            foreach (var e in kp)
            {
                if (shown++ >= 10) break;
                long c = 0; try { if (e.Properties.Count > 0) c = Convert.ToInt64(e.Properties[0].Value); } catch { }
                r.Add(new Item("Apagados inesperados", When(e), c > 0 ? Describe(c) : "sin código: corte de energía, botón de apagado o bloqueo total"));
            }
            foreach (string d in dumps.OrderByDescending(x => File.GetLastWriteTime(x)).Take(15))
                try { r.Add(new Item("Minidumps", Path.GetFileName(d), File.GetLastWriteTime(d).ToString("dd/MM/yyyy HH:mm") + "  ·  " + Sys.Fmt(new FileInfo(d).Length))); } catch { }
            if (bc.Count > 0 || dumps.Length > 0)
            {
                r.Add(new Item("Qué hacer", "1", "Si el mismo código se repite, actualiza o reinstala el driver que indica (video, red, chipset)."));
                r.Add(new Item("Qué hacer", "2", "Códigos de RAM o disco: prueba la memoria (mdsched.exe) y revisa la Salud de disco de esta Caja."));
                r.Add(new Item("Qué hacer", "3", "Para saber el módulo exacto, abre el .dmp con WinDbg (!analyze -v) o con BlueScreenView."));
            }
            return r;
        }

        static long CodeOf(EventRecord e)
        {
            string s = "";
            try { if (e.Properties.Count > 0) s = Convert.ToString(e.Properties[0].Value); } catch { }
            var m = Regex.Match(s, @"0x([0-9a-fA-F]{1,8})");
            if (!m.Success) { try { m = Regex.Match(e.FormatDescription() ?? "", @"0x([0-9a-fA-F]{1,8})"); } catch { } }
            return m.Success ? Convert.ToInt64(m.Groups[1].Value, 16) : 0;
        }
    }
}
