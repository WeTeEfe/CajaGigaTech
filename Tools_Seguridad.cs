using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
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
    // ============================================================ MICROSOFT DEFENDER
    // Defender no se puede "apagar del todo y para siempre" por software: si no hay otro antivirus activo, Windows lo
    // reactiva solo (es la protección contra manipulaciones / "Tamper Protection", y existe justo para evitar esto).
    // El único apagado permanente y soportado es que Windows detecte un antivirus de terceros; ahí Defender se retira solo.
    // Por eso esta Caja ofrece dos caminos, no un botón "apagar":
    //  1) Si ya hay otro antivirus: comprobarlo y, si Defender sigue encima, es porque el otro no quedó bien registrado.
    //  2) Si no hay otro antivirus: NO apagarlo (la PC quedaría sin protección), sino bajar su consumo con exclusiones
    //     y un horario de análisis fuera de las horas de uso — manteniendo la protección en tiempo real activa.
    static class DefenderPolicy
    {
        public static RegistryKey Hive = Registry.LocalMachine;     // (las pruebas apuntan a una clave temporal de HKCU)
        public static string Prefix = "";
        public static bool Test;

        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows Defender";
        const string Excl = Pol + @"\Exclusions\Paths";
        static string P(string s) { return Prefix + s; }

        // 5 / 1 = activa, 4 / 0 = apagada, -1 = no se sabe (Defender no presente)
        public static int Tamper()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Features")) { object v = k == null ? null : k.GetValue("TamperProtection"); return v == null ? -1 : Convert.ToInt32(v); } }
            catch { return -1; }
        }
        public static bool TamperOn() { int t = Tamper(); return t == 5 || t == 1; }

        // Antivirus que Windows tiene registrados, sin contar a Defender mismo (si hay uno, Defender se apaga solo)
        public static List<string> ThirdPartyAv()
        {
            var names = new List<string>();
            try
            {
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct").Get())
                {
                    string n = Convert.ToString(m["displayName"]);
                    if (n != "" && n.IndexOf("Defender", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Windows Security", StringComparison.OrdinalIgnoreCase) < 0) names.Add(n);
                }
            }
            catch { }
            return names.Distinct().ToList();
        }

        public static bool DefenderActive()
        {
            var d = Csv.Records(Ps.Out("Get-MpComputerStatus -ErrorAction SilentlyContinue | Select-Object AntivirusEnabled | ConvertTo-Csv -NoTypeInformation"));
            return d.Count > 0 && d[0]["AntivirusEnabled"] == "True";
        }

        // Baja el consumo sin dejar la PC sin protección: exclusiones de carpetas pesadas/seguras + análisis programado
        // fuera de horario (en vez de "siempre que el equipo esté libre", que es cuando más molesta al usuario).
        public static void LowImpact(string[] excludePaths, int scanHour, Action<string> l)
        {
            if (TamperOn()) l("Nota: la «Protección contra manipulaciones» está activa; eso es correcto, protege estos mismos ajustes.");
            using (var k = Hive.CreateSubKey(P(Excl)))
                foreach (string p in excludePaths) if (!string.IsNullOrWhiteSpace(p)) k.SetValue(p.Trim(), 0, RegistryValueKind.DWord);
            l("Exclusiones agregadas: " + excludePaths.Count(x => !string.IsNullOrWhiteSpace(x)) + " rutas.");
            if (!Test)
            {
                Ps.Log("Set-MpPreference -ScanScheduleDay 0 -ScanScheduleQuickScanTime (New-TimeSpan -Hours " + scanHour + ") -ScanAvgCPULoadFactor 20 -ErrorAction SilentlyContinue; " +
                       "Set-MpPreference -DisableRemovableDriveScanning $false -ErrorAction SilentlyContinue; 'Análisis rápido diario programado a las " + scanHour.ToString("00") + ":00, usando poca CPU.'", l);
            }
            l("Protección en tiempo real se deja ACTIVA (apagarla sin otro antivirus deja la PC expuesta).");
        }

        public static void ClearLowImpact(Action<string> l)
        {
            try { using (var k = Hive.OpenSubKey(P(Pol), true)) if (k != null) k.DeleteSubKeyTree("Exclusions", false); } catch (Exception ex) { l("No se pudieron quitar las exclusiones: " + ex.Message); }
            l("Exclusiones de Defender quitadas.");
            if (!Test) Ps.Log("Set-MpPreference -ScanScheduleQuickScanTime $null -ScanAvgCPULoadFactor 50 -ErrorAction SilentlyContinue; 'Horario de análisis restaurado al predeterminado.'", l);
        }

        public static List<string> Exclusions()
        {
            var r = new List<string>();
            try { using (var k = Hive.OpenSubKey(P(Excl))) if (k != null) r.AddRange(k.GetValueNames()); } catch { }
            return r;
        }

        public static List<Item> Describe()
        {
            var r = new List<Item>();
            int t = Tamper();
            r.Add(new Item("Microsoft Defender", "Protección contra manipulaciones", t == -1 ? "sin datos" : (t == 5 || t == 1) ? "activa (normal: protege de cambios no autorizados)" : "apagada"));
            var third = ThirdPartyAv();
            r.Add(new Item("Microsoft Defender", "Otro antivirus detectado", third.Count == 0 ? "ninguno" : "✔ " + string.Join(", ", third.ToArray())));
            var ex = Exclusions();
            r.Add(new Item("Microsoft Defender", "Exclusiones de bajo consumo", ex.Count == 0 ? "ninguna" : ex.Count + " ruta(s): " + string.Join("; ", ex.Take(4).ToArray()) + (ex.Count > 4 ? "…" : "")));
            return r;
        }
    }

    // ============================================================ DEFENDER, UAC Y FIREWALL
    class SecurityForm : ActionForm
    {
        const string SysPol = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        public SecurityForm() : base("Defender, UAC y Firewall", "Ve y cambia las protecciones de seguridad de Windows", 880, 680, 220)
        {
            StateProvider = State;
            AddGroup("Microsoft Defender");
            AddAction("Comprobar si hay otro antivirus instalado", delegate (Action<string> l)
            {
                var third = DefenderPolicy.ThirdPartyAv();
                if (third.Count == 0) { l("No se detectó ningún otro antivirus registrado en Windows. Sin uno, Defender no se puede apagar de forma permanente: Windows lo reactiva solo y, mientras lo intenta, consume recursos."); return; }
                l("Antivirus de terceros detectado: " + string.Join(", ", third.ToArray()));
                bool activo = DefenderPolicy.DefenderActive();
                l(activo ? "Defender SIGUE activo. Revisa que el otro antivirus esté bien instalado y registrado en el Centro de seguridad; cuando Windows lo reconozca, Defender se retira solo (no hace falta forzarlo)."
                          : "Defender ya está apagado por Windows porque reconoce al otro antivirus. No hace falta tocar nada más: así se queda, sin que vuelva a encenderse.");
            }, null, true, 270);
            AddAction("Bajar consumo de Defender (sin otro antivirus)", delegate (Action<string> l)
            {
                string carpetas = Dlg.Ask(this, "Bajar consumo de Defender", "Carpetas a excluir del análisis en tiempo real, una por línea o separadas por ;\n(usa solo carpetas de confianza: de programas conocidos, no de descargas)", @"C:\ProgramData\GigaTech", false);
                if (carpetas == null) return;
                var paths = carpetas.Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                DefenderPolicy.LowImpact(paths, 3, l);
            }, "Esto NO apaga Defender (sin otro antivirus, apagarlo del todo deja la PC expuesta y Windows lo reactiva solo consumiendo recursos mientras tanto). En su lugar: excluye las carpetas que indiques y programa el análisis completo a las 3 de la madrugada con poca CPU. ¿Continuar?", false, 300);
            AddAction("Quitar exclusiones y horario", delegate (Action<string> l) { DefenderPolicy.ClearLowImpact(l); }, null, false, 200);
            AddAction("Pausar Defender por completo", delegate (Action<string> l)
            {
                if (DefenderPolicy.TamperOn()) l("Aviso: la «Protección contra manipulaciones» está activa y puede impedir el cambio.");
                Ps.Log("Set-MpPreference -DisableRealtimeMonitoring $true -DisableBehaviorMonitoring $true -DisableBlockAtFirstSeen $true -DisableIOAVProtection $true -DisableScriptScanning $true -ErrorAction SilentlyContinue; Start-Sleep 2; " +
                       "if ((Get-MpComputerStatus).RealTimeProtectionEnabled) { 'NO se pudo pausar: Windows lo impide. Apaga primero la Proteccion contra alteraciones en Seguridad de Windows > Proteccion antivirus > Configuracion, y vuelve a intentar.' } else { 'Defender en pausa: proteccion en tiempo real APAGADA. Windows puede reactivarla solo tras reiniciar; usa Reanudar para volver a encenderla.' }", l);
            }, "Esto APAGA la protección en tiempo real de Defender (y la vigilancia de comportamiento, scripts y descargas). El equipo queda sin protección hasta que pulses «Reanudar Defender». ¿Continuar?", false, 300);
            AddAction("Reanudar Defender", delegate (Action<string> l)
            {
                Ps.Log("Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableBlockAtFirstSeen $false -DisableIOAVProtection $false -DisableScriptScanning $false -ErrorAction SilentlyContinue; Start-Sleep 2; " +
                       "if ((Get-MpComputerStatus).RealTimeProtectionEnabled) { 'Defender reanudado: proteccion en tiempo real ACTIVA.' } else { 'No se pudo confirmar: revisa Seguridad de Windows.' }", l);
            }, null, true, 200);
            AddAction("Abrir Seguridad de Windows", delegate (Action<string> l) { try { Process.Start("windowsdefender:"); } catch (Exception ex) { l(ex.Message); } }, null, false, 210);
            AddGroup("Control de cuentas (UAC)");
            AddAction("UAC: nunca notificar", delegate (Action<string> l) { SetUac(0, 0, l); },
                "El control de cuentas (UAC) dejará de pedir confirmación al administrador. Es menos seguro. ¿Continuar?", false, 190);
            AddAction("UAC: nivel predeterminado", delegate (Action<string> l) { SetUac(5, 1, l); }, null, false, 200);
            AddGroup("Firewall de Windows");
            AddAction("Firewall: apagar", delegate (Action<string> l)
            {
                Ps.Log("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled False -ErrorAction Stop; 'Firewall apagado en los tres perfiles.'", l);
            }, "Se apaga el Firewall de Windows en todos los perfiles (red de dominio, privada y pública). ¿Continuar?", false, 170);
            AddAction("Firewall: encender", delegate (Action<string> l)
            {
                Ps.Log("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled True -ErrorAction Stop; 'Firewall encendido en los tres perfiles.'", l);
            }, null, true, 170);
        }

        static void SetUac(int consent, int secure, Action<string> l)
        {
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(SysPol))
                {
                    k.SetValue("ConsentPromptBehaviorAdmin", consent, RegistryValueKind.DWord); k.SetValue("PromptOnSecureDesktop", secure, RegistryValueKind.DWord);
                }
                l(consent == 0 ? "UAC: no notificar (aplicado)." : "UAC: nivel predeterminado (aplicado).");
            }
            catch (Exception ex) { l("No se pudo: " + ex.Message); }
        }

        static string UacText()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(SysPol))
                {
                    if (k == null) return "sin datos";
                    if (Convert.ToInt32(k.GetValue("EnableLUA", 1)) == 0) return "⚠ desactivado del todo (EnableLUA = 0)";
                    int c = Convert.ToInt32(k.GetValue("ConsentPromptBehaviorAdmin", 5)), s = Convert.ToInt32(k.GetValue("PromptOnSecureDesktop", 1));
                    if (c == 0) return "⚠ nunca notificar";
                    if (c == 5 && s == 1) return "✔ nivel predeterminado (avisa cuando una app cambia el equipo)";
                    if (c == 2) return "✔ siempre notificar";
                    return "personalizado (consentimiento " + c + ", escritorio seguro " + s + ")";
                }
            }
            catch { return "no se pudo leer"; }
        }

        List<Item> State()
        {
            var r = new List<Item>();
            string e; string def = Ps.Out("Get-MpComputerStatus | Select-Object AntivirusEnabled,RealTimeProtectionEnabled,IsTamperProtected,AntivirusSignatureLastUpdated | ConvertTo-Csv -NoTypeInformation", 60000, out e);
            var d = Csv.Records(def);
            if (d.Count == 0) r.Add(new Item("Microsoft Defender", "Estado", "no disponible (apagado por Windows porque hay otro antivirus, o el servicio no responde)"));
            else
            {
                var x = d[0]; Func<string, bool> t = delegate (string n) { string v; return x.TryGetValue(n, out v) && v == "True"; };
                r.Add(new Item("Microsoft Defender", "Antivirus", t("AntivirusEnabled") ? "✔ activo" : "apagado"));
                r.Add(new Item("Microsoft Defender", "Protección en tiempo real", t("RealTimeProtectionEnabled") ? "✔ activa" : "apagada"));
                string up; if (x.TryGetValue("AntivirusSignatureLastUpdated", out up) && up != "") r.Add(new Item("Microsoft Defender", "Firmas actualizadas", up));
            }
            foreach (var it in DefenderPolicy.Describe()) r.Add(it);
            r.Add(new Item("Control de cuentas (UAC)", "Nivel", UacText()));
            string fw = Ps.Out("Get-NetFirewallProfile | Select-Object Name,Enabled | ConvertTo-Csv -NoTypeInformation", 60000, out e);
            var f = Csv.Records(fw);
            if (f.Count == 0) r.Add(new Item("Firewall de Windows", "Estado", "no se pudo leer"));
            foreach (var p in f)
            {
                string n = p["Name"] == "Domain" ? "Red de dominio (trabajo)" : p["Name"] == "Private" ? "Red privada (casa / oficina)" : p["Name"] == "Public" ? "Red pública" : "Perfil " + p["Name"];
                r.Add(new Item("Firewall de Windows", n, p["Enabled"] == "True" ? "✔ encendido" : "⚠ apagado"));
            }
            return r;
        }
    }

    // ============================================================ EDITOR DEL ARCHIVO HOSTS
    class HostsForm : ToolBase
    {
        public static string HostsPath = @"C:\Windows\System32\drivers\etc\hosts";
        TextBox box; Label st;

        const string Original =
            "# Copyright (c) 1993-2009 Microsoft Corp.\r\n#\r\n# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.\r\n#\r\n" +
            "# This file contains the mappings of IP addresses to host names. Each\r\n# entry should be kept on an individual line. The IP address should\r\n# be placed in the first column followed by the corresponding host name.\r\n" +
            "# The IP address and the host name should be separated by at least one\r\n# space.\r\n#\r\n# Additionally, comments (such as these) may be inserted on individual\r\n" +
            "# lines or following the machine name denoted by a '#' symbol.\r\n#\r\n# For example:\r\n#\r\n#      102.54.94.97     rhino.acme.com          # source server\r\n" +
            "#       38.25.63.10     x.acme.com              # x client host\r\n\r\n# localhost name resolution is handled within DNS itself.\r\n#\t127.0.0.1       localhost\r\n#\t::1             localhost\r\n";

        public HostsForm() : base("Editor del archivo hosts", "Redirige o bloquea nombres de sitios en este equipo", 840, 600)
        {
            box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true, Font = new Font("Consolas", 9.5f), BorderStyle = BorderStyle.None, BackColor = Brand.Panel };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(6)) }; host.Controls.Add(box);
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            var bar = SidePanel();
            var bSave = Btn("Guardar", true, 100); var bReload = Btn("Recargar", false, 100); var bAdd = Btn("Agregar línea…", false, 130); var bDef = Btn("Restaurar original", false, 150); var bFlush = Btn("Vaciar caché DNS", false, 150);
            SideGroup(bar, "Archivo"); SideAdd(bar, bSave); SideAdd(bar, bReload); SideAdd(bar, bDef);
            SideGroup(bar, "Editar"); SideAdd(bar, bAdd);
            SideGroup(bar, "Red"); SideAdd(bar, bFlush);
            Compose(host, bar, st);
            bSave.Click += delegate { Save(); };
            bReload.Click += delegate { Load(); };
            bAdd.Click += delegate { AddLine(); };
            bDef.Click += delegate
            {
                if (MessageBox.Show(this, "Se reemplaza el contenido por el hosts original de Windows (se pierden tus líneas; antes se guarda una copia al pulsar Guardar). ¿Continuar?", "Restaurar original", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                { box.Text = Original; st.Text = "Contenido original cargado: pulsa Guardar para aplicarlo."; }
            };
            bFlush.Click += delegate { Sys.Run("ipconfig.exe", "/flushdns", null); st.Text = "Caché DNS vaciada."; };
            Shown += delegate { Load(); };
        }

        void Load()
        {
            try { box.Text = File.Exists(HostsPath) ? File.ReadAllText(HostsPath, Encoding.UTF8) : ""; box.SelectionStart = 0; box.SelectionLength = 0; st.Text = HostsPath + (File.Exists(HostsPath) ? "" : "  (no existe: se creará al guardar)"); }
            catch (Exception ex) { st.Text = "No se pudo leer: " + ex.Message; }
        }

        void Save()
        {
            try
            {
                if (File.Exists(HostsPath))
                {
                    string bak = HostsPath + ".gigatech_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak"; File.Copy(HostsPath, bak, true);
                    File.SetAttributes(HostsPath, FileAttributes.Normal);
                }
                File.WriteAllText(HostsPath, box.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false));
                Sys.Run("ipconfig.exe", "/flushdns", null);
                st.Text = "Guardado " + DateTime.Now.ToString("HH:mm:ss") + " (copia de seguridad junto al archivo; caché DNS vaciada).";
            }
            catch (Exception ex) { st.Text = "No se pudo guardar: " + ex.Message + "  (Defender u otro antivirus puede proteger el archivo hosts)"; }
        }

        void AddLine()
        {
            string s = Dlg.Ask(this, "Agregar línea", "Escribe la IP y el nombre separados por un espacio.\nEjemplo: 127.0.0.1 sitio-a-bloquear.com", "127.0.0.1 ", false);
            if (s == null) return; s = s.Trim();
            if (!Regex.IsMatch(s, @"^\S+\s+\S+")) { MessageBox.Show(this, "Formato no válido. Usa: IP nombre", "Agregar línea"); return; }
            string t = box.Text; if (t.Length > 0 && !t.EndsWith("\n")) t += "\r\n";
            box.Text = t + s + "\r\n"; box.SelectionStart = box.TextLength; box.ScrollToCaret(); st.Text = "Línea agregada: pulsa Guardar para aplicarla.";
        }
    }

    // ============================================================ CUENTAS LOCALES
    class AccountsForm : ToolBase
    {
        const string AdminSid = "S-1-5-32-544", UsersSid = "S-1-5-32-545";
        ListView lv; Label st;

        public AccountsForm() : base("Cuentas locales", "Activa, desactiva, cambia contraseñas y permisos de las cuentas del equipo", 940, 580)
        {
            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BackColor = Brand.Panel, BorderStyle = BorderStyle.None };
            lv.Columns.Add("Cuenta", Sc(170)); lv.Columns.Add("Estado", Sc(100)); lv.Columns.Add("Tipo", Sc(110)); lv.Columns.Add("Contraseña", Sc(120)); lv.Columns.Add("Último inicio", Sc(130)); lv.Columns.Add("Descripción", Sc(250));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(6)) }; host.Controls.Add(lv);
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            // columna de acciones a la izquierda, agrupadas por tema (igual que las demás ventanas)
            var bar = new FlowLayoutPanel { Dock = DockStyle.Left, Width = Sc(290), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(Sc(8), Sc(8), Sc(4), Sc(8)) };
            Action<string> group = delegate (string title)
            {
                bar.Controls.Add(new Label { Text = title, AutoSize = false, Size = new Size(Sc(246), Sc(24)), Margin = new Padding(Sc(4), Sc(bar.Controls.Count == 0 ? 0 : 10), Sc(4), 0), Font = Brand.Sub(9.5f), ForeColor = Brand.Green, TextAlign = ContentAlignment.BottomLeft });
            };
            Action<string, bool, Action> add = delegate (string text, bool primary, Action a)
            {
                var b = Btn(text, primary, 246); b.Height = Sc(34); b.Margin = new Padding(Sc(4), Sc(3), Sc(4), Sc(3)); b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
                b.Click += delegate { try { a(); } catch (Exception ex) { st.Text = "Error: " + ex.Message; } }; bar.Controls.Add(b);
            };
            group("Cuenta elegida");
            add("Activar / desactivar", true, ToggleEnabled);
            add("Hacer / quitar administrador", false, ToggleAdmin);
            add("Cambiar nombre de usuario…", false, RenameUser);
            group("Contraseña");
            add("Cambiar contraseña…", false, SetPassword);
            add("Quitar contraseña", false, ClearPassword);
            group("Cuentas del equipo");
            add("Nueva cuenta…", false, NewAccount);
            add("Activar Administrador integrado", false, EnableBuiltin);
            add("Actualizar lista", false, LoadList);
            Compose(host, bar, st);
            Shown += delegate { LoadList(); };
        }

        string[] Sel()
        {
            if (lv.SelectedItems.Count == 0) { st.Text = "Elige una cuenta de la lista."; return null; }
            return (string[])lv.SelectedItems[0].Tag;       // { sid, nombre }
        }

        void LoadList()
        {
            lv.Items.Clear();
            try
            {
                using (var ctx = new PrincipalContext(ContextType.Machine))
                {
                    var admins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try { using (var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.Sid, AdminSid)) if (g != null) foreach (Principal m in g.GetMembers()) admins.Add(m.Sid.Value); } catch { }
                    using (var searcher = new PrincipalSearcher(new UserPrincipal(ctx)))
                        foreach (Principal pr in searcher.FindAll())
                        {
                            var u = pr as UserPrincipal; if (u == null) continue;
                            string pw = u.PasswordNotRequired ? "sin contraseña" : (u.LastPasswordSet.HasValue ? "establecida" : "sin contraseña");
                            bool en = u.Enabled ?? false;
                            var it = new ListViewItem(u.Name) { Tag = new[] { u.Sid.Value, u.Name } };
                            it.SubItems.Add(en ? "Activa" : "Desactivada"); it.SubItems.Add(admins.Contains(u.Sid.Value) ? "Administrador" : "Estándar"); it.SubItems.Add(pw);
                            it.SubItems.Add(u.LastLogon.HasValue ? u.LastLogon.Value.ToString("dd/MM/yyyy HH:mm") : "nunca"); it.SubItems.Add(u.Description ?? "");
                            if (!en) it.ForeColor = Color.Gray;
                            lv.Items.Add(it);
                        }
                }
                st.Text = lv.Items.Count + " cuentas locales.";
            }
            catch (Exception ex) { st.Text = "No se pudieron leer las cuentas: " + ex.Message; }
        }

        void ToggleEnabled()
        {
            var s = Sel(); if (s == null) return;
            using (var ctx = new PrincipalContext(ContextType.Machine)) using (var u = UserPrincipal.FindByIdentity(ctx, IdentityType.Sid, s[0]))
            {
                bool now = u.Enabled ?? false;
                if (now && MessageBox.Show(this, "¿Desactivar la cuenta «" + s[1] + "»? No podrá iniciar sesión hasta que la actives.", "Cuentas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                u.Enabled = !now; u.Save(); st.Text = "«" + s[1] + "» " + (now ? "desactivada." : "activada.");
            }
            LoadList();
        }

        void ToggleAdmin()
        {
            var s = Sel(); if (s == null) return;
            using (var ctx = new PrincipalContext(ContextType.Machine)) using (var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.Sid, AdminSid))
            {
                bool isAdmin = false; foreach (Principal m in g.GetMembers()) if (m.Sid.Value == s[0]) { isAdmin = true; break; }
                if (isAdmin)
                {
                    if (MessageBox.Show(this, "¿Quitar «" + s[1] + "» del grupo Administradores?", "Cuentas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    g.Members.Remove(ctx, IdentityType.Sid, s[0]); g.Save(); st.Text = "«" + s[1] + "» ahora es estándar.";
                }
                else { g.Members.Add(ctx, IdentityType.Sid, s[0]); g.Save(); st.Text = "«" + s[1] + "» ahora es administrador."; }
            }
            LoadList();
        }

        void SetPassword()
        {
            var s = Sel(); if (s == null) return;
            string pw = Dlg.Ask(this, "Cambiar contraseña", "Nueva contraseña para «" + s[1] + "»:", "", true); if (pw == null) return;
            if (pw.Length == 0) { st.Text = "Escribe una contraseña (o usa «Quitar contraseña»)."; return; }
            using (var ctx = new PrincipalContext(ContextType.Machine)) using (var u = UserPrincipal.FindByIdentity(ctx, IdentityType.Sid, s[0])) { u.SetPassword(pw); u.UnlockAccount(); }
            st.Text = "Contraseña de «" + s[1] + "» cambiada."; LoadList();
        }

        void ClearPassword()
        {
            var s = Sel(); if (s == null) return;
            if (MessageBox.Show(this, "«" + s[1] + "» quedará SIN contraseña (también se pierden los datos cifrados con ella, como contraseñas guardadas del navegador). ¿Continuar?", "Quitar contraseña", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var sb = new StringBuilder(); int rc = Sys.Run("net.exe", "user \"" + s[1] + "\" \"\"", delegate (string l) { sb.AppendLine(l); }, 30000, false);
            st.Text = rc == 0 ? "«" + s[1] + "» ya no tiene contraseña." : "No se pudo: " + sb.ToString().Replace("\r\n", " ").Trim();
            LoadList();
        }

        // Renombra la cuenta SIN crear otra: el SID no cambia, y los permisos y propietarios de los archivos van atados al SID,
        // asi que todo lo que era de la cuenta sigue siendo suyo (a diferencia de crear un usuario nuevo y mover los archivos).
        void RenameUser()
        {
            var s = Sel(); if (s == null) return;
            string nn = Dlg.Ask(this, "Cambiar nombre de usuario", "Nuevo nombre para «" + s[1] + "»:", s[1], false); if (nn == null) return; nn = nn.Trim();
            if (nn.Length == 0 || nn.Length > 20 || nn.IndexOfAny("\"/\\[]:;|=,+*?<>@".ToCharArray()) >= 0 || nn.EndsWith("."))
            { st.Text = "Nombre no válido: máximo 20 caracteres y sin \" / \\ [ ] : ; | = , + * ? < > @"; return; }
            if (string.Equals(nn, s[1], StringComparison.OrdinalIgnoreCase) && nn == s[1]) { st.Text = "Es el mismo nombre."; return; }
            foreach (ListViewItem it in lv.Items) if (it != lv.SelectedItems[0] && string.Equals(it.Text, nn, StringComparison.OrdinalIgnoreCase)) { st.Text = "Ya existe una cuenta llamada «" + nn + "»."; return; }
            if (MessageBox.Show(this, "«" + s[1] + "» pasará a llamarse «" + nn + "».\n\n• La cuenta conserva su identidad interna (SID): sus archivos y permisos siguen siendo suyos.\n• La carpeta C:\\Users\\" + s[1] + " mantiene su nombre (es lo normal y funciona bien; renombrarla a mano suele romper programas).\n• Si la cuenta tiene la sesión abierta, el cambio se ve al cerrar sesión.\n\n¿Continuar?",
                "Cambiar nombre de usuario", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            // Autologin: si Winlogon tiene el nombre viejo como usuario de inicio automatico, el arranque automatico fallaria tras renombrar.
            const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
            bool autoLogin = false;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(WinlogonKey))
                {
                    if (k != null)
                    {
                        string al = Convert.ToString(k.GetValue("AutoAdminLogon") ?? "0");
                        string du = Convert.ToString(k.GetValue("DefaultUserName") ?? "");
                        autoLogin = al == "1" && string.Equals(du, s[1], StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch { }
            bool fixAuto = false;
            if (autoLogin)
                fixAuto = MessageBox.Show(this, "«" + s[1] + "» tiene el inicio de sesión automático activado con ese nombre.\n\nSi no se actualiza, Windows no podrá iniciar sesión solo tras el cambio.\n\n¿Actualizar también el usuario del inicio automático a «" + nn + "»?",
                    "Inicio de sesión automático", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            string e; string o = Ps.Out("$ErrorActionPreference='Stop'; try { Get-LocalUser -SID '" + Ps.Q(s[0]) + "' | Rename-LocalUser -NewName '" + Ps.Q(nn) + "'; $n = Get-LocalUser -SID '" + Ps.Q(s[0]) + "'; 'OK|' + $n.Name + '|' + $n.SID.Value } catch { 'ERR|' + $_.Exception.Message }", 60000, out e);
            string line = o.Replace("\r", "").Split('\n').FirstOrDefault(x => x.StartsWith("OK|") || x.StartsWith("ERR|")) ?? "";
            if (line.StartsWith("OK|"))
            {
                var p = line.Split('|');
                string autoMsg = "";
                if (autoLogin)
                {
                    if (fixAuto)
                    {
                        try { using (var k = Registry.LocalMachine.OpenSubKey(WinlogonKey, true)) { k.SetValue("DefaultUserName", p[1], RegistryValueKind.String); } autoMsg = " Inicio automático actualizado."; }
                        catch (Exception ex) { autoMsg = " No se pudo actualizar el inicio automático (" + ex.Message + ")."; }
                    }
                    else autoMsg = " Aviso: el inicio automático sigue con el nombre viejo.";
                }
                st.Text = (p[2] == s[0] ? "Listo: «" + s[1] + "» ahora es «" + p[1] + "». Mismo SID, así que los archivos conservan su propietario." : "Renombrada, pero el SID cambió (revisa la cuenta).") + autoMsg;
            }
            else st.Text = "No se pudo: " + (line.Length > 4 ? line.Substring(4) : (e != "" ? e : o.Trim())) + " (las cuentas ligadas a un correo Microsoft se renombran desde la cuenta en línea).";
            LoadList();
        }

        void NewAccount()
        {
            string name = Dlg.Ask(this, "Nueva cuenta local", "Nombre de la cuenta:", "", false); if (string.IsNullOrWhiteSpace(name)) return; name = name.Trim();
            string pw = Dlg.Ask(this, "Nueva cuenta local", "Contraseña de «" + name + "» (déjala vacía para crearla sin contraseña):", "", true); if (pw == null) return;
            var sb = new StringBuilder(); int rc = Sys.Run("net.exe", "user \"" + name + "\" \"" + pw + "\" /add", delegate (string l) { sb.AppendLine(l); }, 30000, false);
            if (rc != 0) { st.Text = "No se pudo crear: " + sb.ToString().Replace("\r\n", " ").Trim(); return; }
            if (MessageBox.Show(this, "¿Hacer a «" + name + "» administrador?", "Nueva cuenta local", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                using (var ctx = new PrincipalContext(ContextType.Machine)) using (var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.Sid, AdminSid)) { g.Members.Add(ctx, IdentityType.Name, name); g.Save(); }
            st.Text = "Cuenta «" + name + "» creada."; LoadList();
        }

        void EnableBuiltin()
        {
            using (var ctx = new PrincipalContext(ContextType.Machine))
            using (var searcher = new PrincipalSearcher(new UserPrincipal(ctx)))
                foreach (Principal pr in searcher.FindAll())
                {
                    var u = pr as UserPrincipal; if (u == null || !u.Sid.Value.EndsWith("-500")) continue;
                    u.Enabled = true; u.Save(); st.Text = "Administrador integrado («" + u.Name + "») activado. Conviene ponerle contraseña.";
                    LoadList(); return;
                }
            st.Text = "No se encontró la cuenta de administrador integrado.";
        }
    }

    // ============================================================ QUITAR BLOATWARE (apps de Microsoft Store)
    class BloatForm : ToolBase
    {
        ListView lv; Label st; Button bGo, bReco, bNone, bRef; volatile bool busy;

        // Apps que casi nadie quiere en un equipo de trabajo (con * = cualquier texto). Nunca se marcan Store, Calculadora, Fotos, Terminal...
        static readonly string[] Reco = {
            "Microsoft.Xbox*", "Microsoft.GamingApp", "Microsoft.MicrosoftSolitaireCollection", "*king.com*", "*CandyCrush*", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingFinance", "Microsoft.BingSports",
            "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.Messaging", "Microsoft.Microsoft3DViewer", "Microsoft.MixedReality.Portal", "Microsoft.OneConnect", "Microsoft.People", "Microsoft.Print3D",
            "Microsoft.SkypeApp", "Microsoft.WindowsFeedbackHub", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "Microsoft.549981C3F5F10", "Microsoft.MicrosoftOfficeHub", "Clipchamp.Clipchamp", "MicrosoftTeams",
            "Microsoft.YourPhone", "*TikTok*", "*Disney*", "*Spotify*", "*Facebook*", "*Instagram*", "*Netflix*", "*AmazonPrimeVideo*", "*LinkedIn*", "*McAfee*", "*Twitter*", "*Hulu*", "*Roblox*", "*Duolingo*", "*PicsArt*", "*Flipboard*", "*Dropbox*" };

        public BloatForm() : base("Quitar bloatware", "Desinstala apps de la Microsoft Store que vienen de fábrica", 900, 620)
        {
            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, BackColor = Brand.Panel, BorderStyle = BorderStyle.None };
            lv.Columns.Add("Aplicación", Sc(330)); lv.Columns.Add("Editor", Sc(260)); lv.Columns.Add("Versión", Sc(160));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(6)) }; host.Controls.Add(lv);
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            var bar = SidePanel();
            bGo = Btn("Quitar marcadas", true, 150); bReco = Btn("Marcar recomendadas", false, 170); bNone = Btn("Desmarcar todo", false, 140); bRef = Btn("Actualizar lista", false, 140);
            SideGroup(bar, "Selección"); SideAdd(bar, bReco); SideAdd(bar, bNone);
            SideGroup(bar, "Acción"); SideAdd(bar, bGo); SideAdd(bar, bRef);
            Compose(host, bar, st);
            bRef.Click += delegate { LoadList(); };
            bReco.Click += delegate { foreach (ListViewItem it in lv.Items) it.Checked = IsReco(((string[])it.Tag)[1]); Count(); };
            bNone.Click += delegate { foreach (ListViewItem it in lv.Items) it.Checked = false; Count(); };
            lv.ItemChecked += delegate { Count(); };
            bGo.Click += delegate { Remove(); };
            Shown += delegate { LoadList(); };
        }

        static bool IsReco(string name)
        {
            foreach (string p in Reco) if (Regex.IsMatch(name, "^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase)) return true;
            return false;
        }

        void Count()
        {
            if (busy) return; int n = lv.CheckedItems.Count; st.Text = lv.Items.Count + " apps quitables · " + n + " marcadas";
        }

        void LoadList()
        {
            if (busy) return; st.Text = "Leyendo las apps instaladas…"; lv.Items.Clear(); bGo.Enabled = bRef.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                string e; string o = Ps.Out("Get-AppxPackage -AllUsers | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | Select-Object Name,PackageFullName,Publisher,Version | ConvertTo-Csv -NoTypeInformation", 180000, out e);
                var recs = Csv.Records(o); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var rows = new List<ListViewItem>();
                foreach (var r in recs.OrderBy(x => x["Name"], StringComparer.OrdinalIgnoreCase))
                {
                    if (!seen.Add(r["Name"])) continue;
                    string pub = Regex.Match(r["Publisher"], @"CN=([^,]+)").Success ? Regex.Match(r["Publisher"], @"CN=([^,]+)").Groups[1].Value : r["Publisher"];
                    var it = new ListViewItem(r["Name"]) { Tag = new[] { r["PackageFullName"], r["Name"] }, Checked = IsReco(r["Name"]) };
                    it.SubItems.Add(pub); it.SubItems.Add(r["Version"]); rows.Add(it);
                }
                UI(delegate
                {
                    lv.Items.AddRange(rows.ToArray()); bGo.Enabled = bRef.Enabled = true;
                    st.Text = rows.Count == 0 ? "No se pudo leer la lista" + (e != "" ? ": " + e : "") : rows.Count + " apps quitables · " + lv.CheckedItems.Count + " marcadas";
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Remove()
        {
            var names = new List<string>(); foreach (ListViewItem it in lv.CheckedItems) names.Add(((string[])it.Tag)[1]);
            if (names.Count == 0) { st.Text = "No hay apps marcadas."; return; }
            if (MessageBox.Show(this, "Se desinstalarán " + names.Count + " apps para todos los usuarios y no volverán a instalarse con las cuentas nuevas.\n\n" + string.Join("\n", names.Take(12).ToArray()) + (names.Count > 12 ? "\n…" : "") + "\n\n¿Continuar?",
                "Quitar bloatware", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; bGo.Enabled = bRef.Enabled = bReco.Enabled = bNone.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                int ok = 0, n = 0;
                foreach (string name in names)
                {
                    n++; string nm = name; UI(delegate { st.Text = "Quitando " + n + " de " + names.Count + ": " + nm + " …"; });
                    string e;
                    Ps.Out("Get-AppxPackage -AllUsers -Name '" + Ps.Q(name) + "' | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; " +
                           "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq '" + Ps.Q(name) + "' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null", 300000, out e);
                    string left = Ps.Out("(Get-AppxPackage -AllUsers -Name '" + Ps.Q(name) + "' | Measure-Object).Count").Trim();
                    if (left == "0") ok++;
                }
                UI(delegate
                {
                    busy = false; bReco.Enabled = bNone.Enabled = true;
                    MessageBox.Show(this, ok + " de " + names.Count + " apps quitadas." + (ok < names.Count ? "\nLas demás no se dejaron quitar (las protege Windows o están en uso)." : ""), "Quitar bloatware");
                    LoadList();
                });
            });
            th.IsBackground = true; th.Start();
        }
    }
}
