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
            var bPause = AddAction("Pausar Defender por completo", delegate (Action<string> l)
            {
                if (DefenderPolicy.TamperOn())
                {
                    l("La «Protección contra manipulaciones» está ACTIVA. Con ella encendida, Windows ignora cualquier intento de apagar Defender (por script o registro), aunque no muestre error.");
                    l("Apágala tú a mano: Seguridad de Windows → Protección antivirus y contra amenazas → Administrar la configuración → Protección contra manipulaciones (Desactivar). No se puede apagar por programa: Microsoft lo diseñó así.");
                    try { Process.Start("windowsdefender://threatsettings"); } catch { try { Process.Start("windowsdefender:"); } catch { } }
                    // se espera a que el técnico la apague y se sigue solo (hasta 5 minutos)
                    l("Esperando a que la desactives… (hasta 5 minutos; luego se continúa sola)");
                    DateTime limite = DateTime.Now.AddMinutes(5);
                    while (DefenderPolicy.TamperOn() && DateTime.Now < limite && !IsDisposed) System.Threading.Thread.Sleep(1500);
                    if (IsDisposed) return;
                    if (DefenderPolicy.TamperOn())
                    {
                        l("⚠ No se pausó nada: pasaron 5 minutos y la «Protección contra manipulaciones» sigue activa. Cuando la apagues, vuelve a pulsar este botón.");
                        return;
                    }
                    l("✔ Protección contra manipulaciones desactivada. Continuando con la pausa de Defender…");
                    System.Threading.Thread.Sleep(1500);   // Windows tarda un instante en soltar los ajustes
                }
                Ps.Log("Set-MpPreference -DisableRealtimeMonitoring $true -DisableBehaviorMonitoring $true -DisableBlockAtFirstSeen $true -DisableIOAVProtection $true -DisableScriptScanning $true -ErrorAction SilentlyContinue; Start-Sleep 2; " +
                       "if ((Get-MpComputerStatus).RealTimeProtectionEnabled) { 'NO se pudo pausar: Windows lo impide. Apaga primero la Proteccion contra alteraciones en Seguridad de Windows > Proteccion antivirus > Configuracion, y vuelve a intentar.' } else { 'Defender en pausa: proteccion en tiempo real APAGADA. Windows puede reactivarla solo tras reiniciar; usa Reanudar para volver a encenderla.' }", l);
            }, "Esto APAGA la protección en tiempo real de Defender (y la vigilancia de comportamiento, scripts y descargas). El equipo queda sin protección hasta que pulses «Reanudar Defender». ¿Continuar?", false, 300);
            var bResume = AddAction("Reanudar Defender", delegate (Action<string> l)
            {
                Ps.Log("Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableBlockAtFirstSeen $false -DisableIOAVProtection $false -DisableScriptScanning $false -ErrorAction SilentlyContinue; Start-Sleep 2; " +
                       "if ((Get-MpComputerStatus).RealTimeProtectionEnabled) { 'Defender reanudado: proteccion en tiempo real ACTIVA.' } else { 'No se pudo confirmar: revisa Seguridad de Windows.' }", l);
            }, null, true, 200);
            AddAction("Abrir Seguridad de Windows", delegate (Action<string> l) { try { Process.Start("windowsdefender:"); } catch (Exception ex) { l(ex.Message); } }, null, false, 210);
            AddGroup("Control de cuentas (UAC)");
            var bUacNever = AddAction("UAC: nunca notificar", delegate (Action<string> l) { SetUac(0, 0, l); },
                "El control de cuentas (UAC) dejará de pedir confirmación al administrador. Es menos seguro. ¿Continuar?", false, 190);
            var bUacDef = AddAction("UAC: nivel predeterminado", delegate (Action<string> l) { SetUac(5, 1, l); }, null, false, 200);
            AddGroup("Firewall de Windows");
            var bFwOff = AddAction("Firewall: apagar", delegate (Action<string> l)
            {
                Ps.Log("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled False -ErrorAction Stop; 'Firewall apagado en los tres perfiles.'", l);
            }, "Se apaga el Firewall de Windows en todos los perfiles (red de dominio, privada y pública). ¿Continuar?", false, 170);
            var bFwOn = AddAction("Firewall: encender", delegate (Action<string> l)
            {
                Ps.Log("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled True -ErrorAction Stop; 'Firewall encendido en los tres perfiles.'", l);
            }, null, true, 170);

            // la opción puesta ahora se marca con lo que leyó el estado (Defender y Firewall) o con el registro (UAC)
            Current(bPause, delegate { return rt == 0; }); Current(bResume, delegate { return rt == 1; });
            Current(bUacNever, delegate { return UacLevel() == 0; }); Current(bUacDef, delegate { return UacLevel() == 5; });
            Current(bFwOff, delegate { return fwOn == 0 && fwTotal > 0; }); Current(bFwOn, delegate { return fwTotal > 0 && fwOn == fwTotal; });
        }

        volatile int rt = -1;     // protección en tiempo real: 1 activa, 0 apagada, -1 no se sabe
        volatile int fwOn, fwTotal;
        // 0 = nunca notificar, 5 = predeterminado, -1 = otro
        static int UacLevel()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(SysPol))
                {
                    if (k == null) return -1;
                    int c = Convert.ToInt32(k.GetValue("ConsentPromptBehaviorAdmin", 5)), s = Convert.ToInt32(k.GetValue("PromptOnSecureDesktop", 1));
                    if (Convert.ToInt32(k.GetValue("EnableLUA", 1)) == 0 || c == 0) return 0;
                    return c == 5 && s == 1 ? 5 : -1;
                }
            }
            catch { return -1; }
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
            rt = -1;
            if (d.Count == 0) r.Add(new Item("Microsoft Defender", "Estado", "no disponible (apagado por Windows porque hay otro antivirus, o el servicio no responde)"));
            else
            {
                var x = d[0]; Func<string, bool> t = delegate (string n) { string v; return x.TryGetValue(n, out v) && v == "True"; };
                rt = t("RealTimeProtectionEnabled") ? 1 : 0;
                // AntivirusEnabled solo pasa a False cuando Windows retira Defender por otro antivirus; pausado sigue en True
                r.Add(new Item("Microsoft Defender", "Antivirus", !t("AntivirusEnabled") ? "apagado (Windows lo retiró)"
                    : rt == 1 ? "✔ activo" : "⏸ en pausa (instalado, pero sin vigilar en tiempo real)"));
                r.Add(new Item("Microsoft Defender", "Protección en tiempo real", t("RealTimeProtectionEnabled") ? "✔ activa" : "apagada"));
                string up; if (x.TryGetValue("AntivirusSignatureLastUpdated", out up) && up != "") r.Add(new Item("Microsoft Defender", "Firmas actualizadas", up));
            }
            foreach (var it in DefenderPolicy.Describe()) r.Add(it);
            r.Add(new Item("Control de cuentas (UAC)", "Nivel", UacText()));
            string fw = Ps.Out("Get-NetFirewallProfile | Select-Object Name,Enabled | ConvertTo-Csv -NoTypeInformation", 60000, out e);
            var f = Csv.Records(fw);
            if (f.Count == 0) r.Add(new Item("Firewall de Windows", "Estado", "no se pudo leer"));
            fwTotal = f.Count; fwOn = f.Count(p => p.ContainsKey("Enabled") && p["Enabled"] == "True");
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
        // El archivo se guarda como texto normal. Las entradas que se APAGAN desde aquí se dejan comentadas con la marca «#GT# »
        // (así se distinguen de los comentarios de Windows y se pueden volver a encender).
        const string Off = "#GT# ";
        static readonly Regex Entry = new Regex(@"^\s*(#GT#\s*)?(\d{1,3}(?:\.\d{1,3}){3}|[0-9a-fA-F:]*:[0-9a-fA-F:]+)\s+(\S.*?)\s*$");

        List<string> lines = new List<string>(); CardList list; SummaryStrip strip; TextBox box; Panel rawHost; Label st; Button bRaw, bSave; bool rawMode, dirty, building;

        const string Original =
            "# Copyright (c) 1993-2009 Microsoft Corp.\r\n#\r\n# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.\r\n#\r\n" +
            "# This file contains the mappings of IP addresses to host names. Each\r\n# entry should be kept on an individual line. The IP address should\r\n# be placed in the first column followed by the corresponding host name.\r\n" +
            "# The IP address and the host name should be separated by at least one\r\n# space.\r\n#\r\n# Additionally, comments (such as these) may be inserted on individual\r\n" +
            "# lines or following the machine name denoted by a '#' symbol.\r\n#\r\n# For example:\r\n#\r\n#      102.54.94.97     rhino.acme.com          # source server\r\n" +
            "#       38.25.63.10     x.acme.com              # x client host\r\n\r\n# localhost name resolution is handled within DNS itself.\r\n#\t127.0.0.1       localhost\r\n#\t::1             localhost\r\n";

        public HostsForm() : base("Editor del archivo hosts", "Bloquea o redirige nombres de sitios en este equipo. Cada entrada se puede encender o apagar con su casilla", 1100, 680)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "leyendo el archivo hosts", "", Brand.Green);
            list = new CardList(Sc) { MinCardWidth = 360 };
            box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true, Font = new Font("Consolas", 9.5f), BorderStyle = BorderStyle.None, BackColor = Color.White };
            rawHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(14), Sc(4), Sc(14), Sc(6)), Visible = false, BackColor = Brand.Bg };
            var rawFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; rawFrame.Controls.Add(box); rawHost.Controls.Add(rawFrame);
            var center = new Panel { Dock = DockStyle.Fill }; center.Controls.Add(list); center.Controls.Add(rawHost);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(112) };
            bSave = Btn("Guardar", true, 110); var bReload = Btn("Recargar", false, 100); var bBlock = Btn("Bloquear un sitio…", false, 170); var bAdd = Btn("Redirigir un nombre…", false, 180);
            bRaw = Btn("Editar como texto", false, 160); var bDef = Btn("Restaurar original", false, 160); var bFlush = Btn("Vaciar caché DNS", false, 150);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(86)) };
            bar.Controls.AddRange(new Control[] { bSave, bReload, bBlock, bAdd, bRaw, bDef, bFlush, st });
            Action place = delegate
            {
                int x = Sc(14); foreach (var b in new[] { bBlock, bAdd, bRaw }) { b.Location = new Point(x, Sc(8)); x += b.Width + Sc(8); }
                int r = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bSave, bReload }) { r -= b.Width; b.Location = new Point(r, Sc(8)); r -= Sc(8); }
                int y2 = Sc(8) + Sc(36); x = Sc(14); foreach (var b in new[] { bDef, bFlush }) { b.Location = new Point(x, y2 - Sc(0)); x += b.Width + Sc(8); }
                st.Width = Math.Max(Sc(60), bar.ClientSize.Width - Sc(28));
            };
            bar.Resize += delegate { place(); };
            Compose(center, bar, strip); place();
            bSave.Click += delegate { Save(); };
            bReload.Click += delegate { if (!dirty || MessageBox.Show(this, "Hay cambios sin guardar. ¿Descartarlos y volver a leer el archivo?", "Recargar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Load(); };
            bBlock.Click += delegate { Block(); };
            bAdd.Click += delegate { AddLine(); };
            bRaw.Click += delegate { SetRaw(!rawMode); };
            bDef.Click += delegate
            {
                if (MessageBox.Show(this, "Se reemplaza el contenido por el hosts original de Windows (se pierden tus líneas; antes se guarda una copia al pulsar Guardar). ¿Continuar?", "Restaurar original", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                { lines = Split(Original); dirty = true; if (rawMode) box.Text = Original; Render(); st.Text = "Contenido original cargado: pulsa Guardar para aplicarlo."; }
            };
            bFlush.Click += delegate { Sys.Run("ipconfig.exe", "/flushdns", null); st.Text = "Caché DNS vaciada."; };
            Shown += delegate { Load(); };
        }

        static List<string> Split(string t) { var l = (t ?? "").Replace("\r\n", "\n").Split('\n').ToList(); if (l.Count > 0 && l[l.Count - 1] == "") l.RemoveAt(l.Count - 1); return l; }

        void Load()
        {
            try
            {
                lines = Split(File.Exists(HostsPath) ? File.ReadAllText(HostsPath, Encoding.UTF8) : ""); dirty = false; if (rawMode) box.Text = string.Join("\r\n", lines.ToArray());
                st.Text = HostsPath + (File.Exists(HostsPath) ? "" : "  (no existe: se creará al guardar)"); Render();
            }
            catch (Exception ex) { st.Text = "No se pudo leer: " + ex.Message; }
        }

        void SetRaw(bool on)
        {
            if (on) { box.Text = string.Join("\r\n", lines.ToArray()); }
            else { lines = Split(box.Text); Render(); }
            rawMode = on; rawHost.Visible = on; list.Visible = !on; bRaw.Text = on ? "Volver a las tarjetas" : "Editar como texto";
            if (on) box.Focus();
        }

        void Render()
        {
            building = true; list.SuspendLayout(); list.Clear(); int act = 0, off = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                var m = Entry.Match(lines[i]); if (!m.Success) continue;
                bool disabled = m.Groups[1].Success; string ip = m.Groups[2].Value, rest = m.Groups[3].Value, hosts = rest, note = "";
                int h = rest.IndexOf('#'); if (h >= 0) { hosts = rest.Substring(0, h).Trim(); note = rest.Substring(h + 1).Trim(); }
                if (hosts.Length == 0) continue;
                bool block = (ip == "0.0.0.0" || ip == "127.0.0.1" || ip == "::1") && hosts.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) < 0;
                bool local = hosts.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0;
                int idx = i;
                var c = list.Add(hosts, ip + (note.Length > 0 ? "  ·  " + note : ""), block ? "\uE711" : "\uE774", idx, !disabled);
                c.SetBadge(local ? "Sistema" : block ? "Bloquea el sitio" : "Redirige a " + ip, local ? 0 : block ? 3 : 2);
                if (disabled) off++; else act++;
                var cm = new ContextMenuStrip(); cm.Items.Add("Eliminar esta entrada", null, delegate { lines.RemoveAt(idx); dirty = true; Render(); st.Text = "Entrada eliminada: pulsa Guardar para aplicarlo."; });
                cm.Items.Add("Copiar la línea", null, delegate { try { Clipboard.SetText(lines[idx]); } catch { } }); c.ContextMenuStrip = cm;
                c.CheckedChanged += delegate
                {
                    if (building) return; string l = lines[idx], clean = Regex.Replace(l, @"^\s*#GT#\s*", "");
                    lines[idx] = c.Checked ? clean : Off + clean; dirty = true; st.Text = (c.Checked ? "Activada" : "Desactivada") + ": " + hosts + "  ·  pulsa Guardar para aplicarlo.";
                    Counts();
                };
            }
            if (act + off == 0) list.Note("No hay entradas en el archivo hosts. Usa «Bloquear un sitio…» o «Redirigir un nombre…» para agregar una.");
            list.ResumeLayout(); list.Fit(); building = false; Counts();
        }

        void Counts()
        {
            int act = list.Cards.Count(c => c.Checked), total = list.Cards.Count();
            strip.Set(act.ToString(), act == 1 ? "entrada activa" : "entradas activas", total + " en total  ·  clic derecho sobre una tarjeta para eliminarla" + (dirty ? "  ·  ● hay cambios sin guardar" : ""), dirty ? Color.FromArgb(190, 110, 0) : Brand.Green);
        }

        void Save()
        {
            try
            {
                if (rawMode) lines = Split(box.Text);
                if (File.Exists(HostsPath))
                {
                    string bak = HostsPath + ".gigatech_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak"; File.Copy(HostsPath, bak, true);
                    File.SetAttributes(HostsPath, FileAttributes.Normal);
                }
                File.WriteAllText(HostsPath, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
                Sys.Run("ipconfig.exe", "/flushdns", null); dirty = false; Counts();
                st.Text = "Guardado " + DateTime.Now.ToString("HH:mm:ss") + " (copia de seguridad junto al archivo; caché DNS vaciada).";
            }
            catch (Exception ex) { st.Text = "No se pudo guardar: " + ex.Message + "  (Defender u otro antivirus puede proteger el archivo hosts)"; }
        }

        void Add(string line) { if (rawMode) SetRaw(false); lines.Add(line); dirty = true; Render(); st.Text = "Entrada agregada: pulsa Guardar para aplicarla."; list.ScrollControlIntoView(list.Controls[list.Controls.Count - 1]); }

        void Block()
        {
            string s = Dlg.Ask(this, "Bloquear un sitio", "Nombre del sitio a bloquear (sin http://).\nEjemplo: sitio-a-bloquear.com", "", false);
            if (s == null) return; s = s.Trim().ToLowerInvariant().Replace("http://", "").Replace("https://", "").TrimEnd('/');
            if (!Regex.IsMatch(s, @"^[a-z0-9][a-z0-9\.\-_]*\.[a-z]{2,}$")) { MessageBox.Show(this, "Escribe un nombre de sitio válido, por ejemplo: ejemplo.com", "Bloquear un sitio"); return; }
            Add("0.0.0.0 " + s); if (!s.StartsWith("www.")) Add("0.0.0.0 www." + s);
        }

        void AddLine()
        {
            string s = Dlg.Ask(this, "Redirigir un nombre", "Escribe la IP y el nombre separados por un espacio.\nEjemplo: 192.168.1.20 servidor-oficina", "127.0.0.1 ", false);
            if (s == null) return; s = s.Trim();
            if (!Regex.IsMatch(s, @"^\S+\s+\S+")) { MessageBox.Show(this, "Formato no válido. Usa: IP nombre", "Redirigir un nombre"); return; }
            Add(s);
        }
    }

    // ============================================================ CUENTAS LOCALES
    class AccountsForm : ToolBase
    {
        const string AdminSid = "S-1-5-32-544", UsersSid = "S-1-5-32-545";
        CardList lv; SummaryStrip strip; Label st;

        public AccountsForm() : base("Cuentas locales", "Elige una cuenta y usa los botones: activar, contraseña, administrador, cambiar nombre…", 1180, 700)
        {
            lv = new CardList(Sc) { Radio = true, MinCardWidth = 340 };
            strip = new SummaryStrip(Sc); strip.Set("…", "leyendo las cuentas", "", Brand.Green);
            var host = new Panel { Dock = DockStyle.Fill }; host.Controls.Add(lv); host.Controls.Add(strip);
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
            var c = lv.Selected; if (c == null) { st.Text = "Elige una cuenta de la lista."; return null; }
            return (string[])c.Data;       // { sid, nombre }
        }

        void LoadList()
        {
            string keep = null; { var cur = lv.Selected; if (cur != null) keep = ((string[])cur.Data)[0]; }
            lv.SuspendLayout(); lv.Clear(); int nAct = 0, nAdm = 0, total = 0;
            try
            {
                using (var ctx = new PrincipalContext(ContextType.Machine))
                {
                    var admins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try { using (var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.Sid, AdminSid)) if (g != null) foreach (Principal m in g.GetMembers()) admins.Add(m.Sid.Value); } catch { }
                    var users = new List<UserPrincipal>();
                    using (var searcher = new PrincipalSearcher(new UserPrincipal(ctx)))
                        foreach (Principal pr in searcher.FindAll()) { var u = pr as UserPrincipal; if (u != null) users.Add(u); }
                    foreach (var u in users.OrderByDescending(x => x.Enabled ?? false).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        bool noPw = u.PasswordNotRequired || !u.LastPasswordSet.HasValue, en = u.Enabled ?? false, adm = admins.Contains(u.Sid.Value);
                        string last = u.LastLogon.HasValue ? "último inicio " + u.LastLogon.Value.ToString("dd/MM/yyyy HH:mm") : "nunca ha iniciado sesión";
                        string desc = string.IsNullOrWhiteSpace(u.Description) ? "" : "  ·  " + u.Description;
                        var c = lv.Add(u.Name, (noPw ? "sin contraseña" : "con contraseña") + "  ·  " + last + desc, adm ? "" : "", new[] { u.Sid.Value, u.Name }, u.Sid.Value == keep);
                        c.SetRight(adm ? "Administrador" : "Estándar", adm ? 2 : 0); c.SetBadge(en ? "Activa" : "Desactivada", en ? 1 : 0);
                        if (noPw && en) c.SetBadge("Activa · sin contraseña", 2);
                        total++; if (en) nAct++; if (adm) nAdm++;
                    }
                }
                st.Text = total + " cuentas locales.";
            }
            catch (Exception ex) { st.Text = "No se pudieron leer las cuentas: " + ex.Message; }
            lv.ResumeLayout(); lv.Fit();
            strip.Set(total.ToString(), total == 1 ? "cuenta local" : "cuentas locales", nAct + " activas  ·  " + nAdm + " administradoras  ·  elige una y usa los botones de la izquierda", Brand.Green);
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
            foreach (var other in lv.Cards) if (other != lv.Selected && string.Equals(other.Title, nn, StringComparison.OrdinalIgnoreCase)) { st.Text = "Ya existe una cuenta llamada «" + nn + "»."; return; }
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

    // (Quitar bloatware está en Tools_Cards.cs)
}
