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

        // Directivas que dejan a Defender sin funcionar (suelen ponerlas optimizadores, "debloaters" o activadores).
        // Devuelve "clave\valor" de cada una que está en 1. DisableEnhancedNotifications no cuenta: solo quita avisos.
        static readonly string[] PolMain = { "DisableAntiSpyware", "DisableAntiVirus", "DisableRoutinelyTakingAction" };
        const string Rtp = Pol + @"\Real-Time Protection";
        public static List<string> BlockingPolicies()
        {
            var r = new List<string>();
            try
            {
                using (var k = Hive.OpenSubKey(P(Pol)))
                    if (k != null) foreach (string n in k.GetValueNames()) if (PolMain.Contains(n, StringComparer.OrdinalIgnoreCase) && IsOne(k.GetValue(n))) r.Add(n);
                using (var k = Hive.OpenSubKey(P(Rtp)))
                    if (k != null) foreach (string n in k.GetValueNames()) if (n.StartsWith("Disable", StringComparison.OrdinalIgnoreCase) && IsOne(k.GetValue(n))) r.Add(@"Real-Time Protection\" + n);
            }
            catch { }
            return r;
        }
        static bool IsOne(object v) { try { return v != null && Convert.ToInt32(v) == 1; } catch { return false; } }

        // Inicio del servicio WinDefend: 2 = automático (lo normal), 3 = manual, 4 = deshabilitado, -1 = no existe
        public static int ServiceStart()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDefend")) { object v = k == null ? null : k.GetValue("Start"); return v == null ? -1 : Convert.ToInt32(v); } }
            catch { return -1; }
        }
        public static bool EngineRunning() { try { return Process.GetProcessesByName("MsMpEng").Length > 0; } catch { return false; } }
        public static bool Installed() { return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MsMpEng.exe")) || ServiceStart() != -1; }

        // ¿Algo impide que Defender funcione, aparte de un antivirus de otra marca (ese caso es normal)?
        public static bool Blocked() { return BlockingPolicies().Count > 0 || (Installed() && !EngineRunning() && ThirdPartyAv().Count == 0); }

        // Deshace lo que dejó a Defender apagado: quita las directivas, pone el servicio en automático y lo arranca
        public static void Restore(Action<string> l)
        {
            var pols = BlockingPolicies();
            if (pols.Count > 0)
            {
                try
                {
                    using (var k = Hive.OpenSubKey(P(Pol), true)) if (k != null) foreach (string n in PolMain) k.DeleteValue(n, false);
                    using (var k = Hive.OpenSubKey(P(Rtp), true)) if (k != null) foreach (string n in k.GetValueNames()) if (n.StartsWith("Disable", StringComparison.OrdinalIgnoreCase)) k.DeleteValue(n, false);
                    l("✔ Quitadas las directivas que bloqueaban a Defender: " + string.Join(", ", pols.ToArray()) + ".");
                }
                catch (Exception ex) { l("⚠ No se pudieron quitar las directivas (" + string.Join(", ", pols.ToArray()) + "): " + ex.Message); }
            }
            if (Test) return;
            if (!Installed()) { l("⚠ Defender no está en este equipo (lo eliminaron por completo). Hay que repararlo con «DISM /Online /Cleanup-Image /RestoreHealth» o reinstalar Windows."); return; }
            if (ServiceStart() != 2)
            {
                if (Sys.Run("sc.exe", "config WinDefend start= auto", null, 30000, false) == 0) l("✔ Servicio de Defender en inicio automático.");
                else l("⚠ Windows no dejó cambiar el inicio del servicio (está protegido). Se intenta arrancarlo igual.");
            }
            if (!EngineRunning())
            {
                Sys.Run("sc.exe", "start WinDefend", null, 30000, false);
                DateTime limite = DateTime.Now.AddSeconds(30);
                while (!EngineRunning() && DateTime.Now < limite) System.Threading.Thread.Sleep(1000);
                l(EngineRunning() ? "✔ Servicio de Defender arrancado." : "⚠ El servicio de Defender no arrancó. Reinicia el equipo: al volver, Windows lo enciende solo ahora que ya no hay directivas que lo impidan.");
            }
        }

        // Pausa / reanuda la vigilancia hablando directo con Defender por WMI (MSFT_MpPreference.Set).
        // No se usa PowerShell: Defender bloquea al arrancar («Acceso denegado») un powershell que intenta apagarlo.
        const string MpNs = @"root\Microsoft\Windows\Defender";
        static readonly string[] MpSwitches = { "DisableRealtimeMonitoring", "DisableBehaviorMonitoring", "DisableBlockAtFirstSeen", "DisableIOAVProtection", "DisableScriptScanning" };
        public static bool SetMonitoring(bool disable, Action<string> l)
        {
            try
            {
                using (var mc = new System.Management.ManagementClass(MpNs, "MSFT_MpPreference", null))
                using (var inp = mc.GetMethodParameters("Set"))
                {
                    foreach (string s in MpSwitches) inp[s] = disable;
                    // protección en la nube (MAPS): 0 = apagada, 2 = avanzada (la de fábrica)
                    // envío de muestras: 2 = no enviar nunca, 1 = enviar las seguras automáticamente (la de fábrica)
                    // al pausar se guarda lo que tenía el equipo y al reanudar se devuelve eso (si no hay nada guardado, lo de fábrica)
                    int maps, samples;
                    if (disable)
                    {
                        ReadCloud(out maps, out samples);
                        if (maps > 0) SaveCloud(maps, samples);   // si ya estaba apagada (pausa repetida) no se pisa lo guardado
                        maps = 0; samples = 2;
                    }
                    else LoadCloud(out maps, out samples);
                    inp["MAPSReporting"] = (byte)maps;
                    inp["SubmitSamplesConsent"] = (byte)samples;
                    using (var outp = mc.InvokeMethod("Set", inp, null))
                    {
                        uint rc = outp == null || outp["ReturnValue"] == null ? 0u : Convert.ToUInt32(outp["ReturnValue"]);
                        if (rc != 0) { l("⚠ " + MpError(rc)); return false; }
                    }
                }
                return true;
            }
            catch (System.Management.ManagementException ex)
            {
                l(ex.ErrorCode == System.Management.ManagementStatus.InvalidNamespace || ex.ErrorCode == System.Management.ManagementStatus.InvalidClass
                    ? "⚠ Este Windows no tiene Defender disponible (lo quitaron o es una edición recortada)."
                    : "⚠ " + MpError((uint)ex.ErrorCode) + " (" + ex.Message.Trim() + ")");
                return false;
            }
            catch (UnauthorizedAccessException) { l("⚠ " + MpError(0x80070005)); return false; }
            catch (System.Runtime.InteropServices.COMException ex) { l("⚠ " + MpError((uint)ex.ErrorCode)); return false; }
            catch (Exception ex) { l("⚠ Defender rechazó el cambio: " + ex.Message); return false; }
        }
        static string MpError(uint rc)
        {
            switch (rc)
            {
                case 0x800106ba: return "El servicio de Defender no está en marcha (puede que Windows lo haya retirado por otro antivirus).";
                case 0x80070005: return "Windows no dejó cambiarlo (acceso denegado): revisa la «Protección contra manipulaciones» o una directiva de la empresa.";
                case 0x80070422: case 0x8007139f: return "El servicio de Defender está deshabilitado en este equipo.";
                default: return "Defender rechazó el cambio (código 0x" + rc.ToString("X8") + ").";
            }
        }
        // Protección en tiempo real por WMI: 1 activa, 0 apagada, -1 no responde. Tras un cambio el servicio
        // tarda en contestar, así que se reintenta hasta waitSec segundos.
        public static int RealTime(int waitSec)
        {
            DateTime limite = DateTime.Now.AddSeconds(waitSec);
            do
            {
                try
                {
                    foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(MpNs, "SELECT RealTimeProtectionEnabled FROM MSFT_MpComputerStatus").Get())
                        return Convert.ToBoolean(m["RealTimeProtectionEnabled"]) ? 1 : 0;
                }
                catch { }
                if (DateTime.Now >= limite) break;
                System.Threading.Thread.Sleep(2000);
            } while (true);
            return -1;
        }

        // Nombres legibles de cada interruptor de MpSwitches, en el mismo orden.
        static readonly string[] MpSwitchNames = { "tiempo real", "comportamiento", "bloqueo a primera vista", "descargas y adjuntos", "scripts" };
        // Tras pausar, comprueba cuáles volvió a encender Defender por su cuenta (lo marca como «DefenderTamperingRestore»).
        // Devuelve la lista de los que NO quedaron apagados; vacía = la pausa quedó entera.
        public static List<string> PauseReverted()
        {
            var r = new List<string>();
            try
            {
                string cols = string.Join(", ", MpSwitches);
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(MpNs, "SELECT " + cols + " FROM MSFT_MpPreference").Get())
                {
                    for (int i = 0; i < MpSwitches.Length; i++)
                    {
                        object v = m[MpSwitches[i]];
                        if (v == null || !Convert.ToBoolean(v)) r.Add(MpSwitchNames[i]);
                    }
                    break;
                }
            }
            catch { }
            return r;
        }

        const string CloudKey = @"SOFTWARE\GigaTech\CajaGigaTech\Defender";
        static void ReadCloud(out int maps, out int samples)
        {
            maps = -1; samples = -1;
            try
            {
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(MpNs, "SELECT MAPSReporting, SubmitSamplesConsent FROM MSFT_MpPreference").Get())
                { maps = Convert.ToInt32(m["MAPSReporting"]); samples = Convert.ToInt32(m["SubmitSamplesConsent"]); }
            }
            catch { }
        }
        static void SaveCloud(int maps, int samples)
        {
            try { using (var k = Registry.LocalMachine.CreateSubKey(CloudKey)) { k.SetValue("MAPSReporting", maps, RegistryValueKind.DWord); k.SetValue("SubmitSamplesConsent", samples, RegistryValueKind.DWord); } } catch { }
        }
        static void LoadCloud(out int maps, out int samples)
        {
            maps = 2; samples = 1;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(CloudKey))
                    if (k != null)
                    {
                        int m = Convert.ToInt32(k.GetValue("MAPSReporting", 2)), s = Convert.ToInt32(k.GetValue("SubmitSamplesConsent", 1));
                        if (m >= 1 && m <= 2) maps = m;
                        if (s >= 0 && s <= 3) samples = s;
                    }
            }
            catch { }
        }

        // Avisos de Seguridad de Windows («la protección en tiempo real está desactivada»…). Al pausar se ocultan con las
        // directivas oficiales; al reanudar se quitan, pero solo las que puso la Caja (si ya estaban por la empresa, se respetan).
        const string NotifKey = @"SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications";
        static readonly string[] NotifVals = { "DisableNotifications", "DisableEnhancedNotifications" };
        public static void HideNotifications(bool hide, Action<string> l)
        {
            try
            {
                if (hide)
                {
                    using (var k = Registry.LocalMachine.CreateSubKey(NotifKey))
                    using (var mine = Registry.LocalMachine.CreateSubKey(CloudKey))
                        foreach (string n in NotifVals)
                        {
                            if (IsOne(k.GetValue(n))) continue;                       // ya estaba: no es nuestro, no se anota
                            k.SetValue(n, 1, RegistryValueKind.DWord);
                            mine.SetValue("Puso_" + n, 1, RegistryValueKind.DWord);
                        }
                    l("✔ Avisos de Seguridad de Windows ocultos mientras dure la pausa (puede tardar un momento en aplicarse).");
                }
                else
                {
                    bool any = false;
                    using (var mine = Registry.LocalMachine.OpenSubKey(CloudKey, true))
                    using (var k = Registry.LocalMachine.OpenSubKey(NotifKey, true))
                        if (mine != null)
                            foreach (string n in NotifVals)
                            {
                                if (!IsOne(mine.GetValue("Puso_" + n))) continue;
                                if (k != null) k.DeleteValue(n, false);
                                mine.DeleteValue("Puso_" + n, false); any = true;
                            }
                    if (any) l("✔ Avisos de Seguridad de Windows activados otra vez.");
                    else if (NotifVals.Any(n => { using (var k = Registry.LocalMachine.OpenSubKey(NotifKey)) return k != null && IsOne(k.GetValue(n)); }))
                        l("Nota: los avisos de Seguridad de Windows siguen ocultos por una directiva que no puso la Caja (de la empresa u otro programa); se deja como está.");
                }
            }
            catch (Exception ex) { l("⚠ No se pudieron " + (hide ? "ocultar" : "volver a activar") + " los avisos de Seguridad de Windows: " + ex.Message); }
        }

        // Tareas programadas de Defender que lanzan exámenes solos. Durante la pausa se desactivan para que no
        // reaparezca el consumo (si no, Defender reintenta un examen rápido cada pocos minutos). Al reanudar se reactivan.
        static readonly string[] ScanTaskNames = { "Windows Defender Scheduled Scan", "Windows Defender Cache Maintenance", "Windows Defender Cleanup", "Windows Defender Verification" };
        public static void PauseScanTasks(bool pause, Action<string> l)
        {
            if (Test) return;
            int ok = 0;
            foreach (string t in ScanTaskNames)
            {
                string tn = @"\Microsoft\Windows\Windows Defender\" + t;
                if (Sys.Run("schtasks.exe", "/Change /TN \"" + tn + "\" /" + (pause ? "DISABLE" : "ENABLE"), null, 30000, false) == 0) ok++;
            }
            if (pause) l(ok > 0 ? "✔ Exámenes programados de Defender desactivados mientras dure la pausa (" + ok + " tarea(s))." : "Nota: no se pudieron desactivar los exámenes programados (Windows los protege); el consumo puede reaparecer.");
            else l(ok > 0 ? "✔ Exámenes programados de Defender reactivados." : "Nota: no se pudieron reactivar los exámenes programados; revísalos en el Programador de tareas.");
        }

        // Protección en la nube (MAPSReporting): 1 encendida, 0 apagada, -1 no se sabe
        public static int Cloud()
        {
            try
            {
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(MpNs, "SELECT MAPSReporting FROM MSFT_MpPreference").Get())
                    return Convert.ToInt32(m["MAPSReporting"]) == 0 ? 0 : 1;
            }
            catch { }
            return -1;
        }

        // Ajustes de bajo consumo: 1 puestos (sin exámenes de recuperación y examen con poca CPU), 0 no, -1 no se sabe
        public static int LowImpactOn()
        {
            try
            {
                foreach (System.Management.ManagementObject m in new System.Management.ManagementObjectSearcher(MpNs, "SELECT DisableCatchupQuickScan, ScanAvgCPULoadFactor FROM MSFT_MpPreference").Get())
                    return Convert.ToBoolean(m["DisableCatchupQuickScan"]) && Convert.ToInt32(m["ScanAvgCPULoadFactor"]) <= 10 ? 1 : 0;
            }
            catch { }
            return -1;
        }

        public static bool DefenderActive()
        {
            var d = Csv.Records(Ps.Out("Get-MpComputerStatus -ErrorAction SilentlyContinue | Select-Object AntivirusEnabled | ConvertTo-Csv -NoTypeInformation"));
            return d.Count > 0 && d[0]["AntivirusEnabled"] == "True";
        }

        // Baja el consumo sin dejar la PC sin protección. Pensado para equipos flojos (4 GB): la protección en tiempo
        // real se queda ACTIVA, pero se quita lo que de verdad ahoga una PC vieja:
        //  - Exámenes de recuperación («catch-up»): en una PC que se apaga de noche, Defender lanza el examen perdido
        //    en cuanto la encienden por la mañana. Es el que más la arrastra. Se desactiva.
        //  - El examen programado se pasa a las 3 de la madrugada, a poca CPU (factor 10) y solo cuando la PC está en reposo.
        //  - No mira dentro de comprimidos ni archivos de red en el examen programado (más rápido, apenas baja la protección).
        //  - Exclusiones de las carpetas de confianza que indique el técnico.
        public static void LowImpact(string[] excludePaths, int scanHour, Action<string> l)
        {
            if (TamperOn()) l("Nota: la «Protección contra manipulaciones» está activa; eso es correcto, protege estos mismos ajustes.");
            using (var k = Hive.CreateSubKey(P(Excl)))
                foreach (string p in excludePaths) if (!string.IsNullOrWhiteSpace(p)) k.SetValue(p.Trim(), 0, RegistryValueKind.DWord);
            l("Exclusiones agregadas: " + excludePaths.Count(x => !string.IsNullOrWhiteSpace(x)) + " rutas.");
            if (!Test)
            {
                // La hora del examen cambió de tipo entre plataformas: las nuevas (26100+) piden DateTime, las viejas TimeSpan. Se prueban ambas.
                Ps.Log("try { Set-MpPreference -ScanScheduleQuickScanTime (Get-Date -Hour " + scanHour + " -Minute 0 -Second 0) -ErrorAction Stop } catch { Set-MpPreference -ScanScheduleQuickScanTime (New-TimeSpan -Hours " + scanHour + ") -ErrorAction SilentlyContinue }; " +
                       "Set-MpPreference -ScanScheduleDay 0 -ScanAvgCPULoadFactor 10 -ScanOnlyIfIdleEnabled $true -ErrorAction SilentlyContinue; " +
                       "Set-MpPreference -DisableCatchupQuickScan $true -DisableCatchupFullScan $true -ErrorAction SilentlyContinue; " +
                       "Set-MpPreference -DisableArchiveScanning $true -DisableScanningNetworkFiles $true -DisableRemovableDriveScanning $false -ErrorAction SilentlyContinue; " +
                       "'Ajustes de bajo consumo aplicados: examen a las " + scanHour.ToString("00") + ":00 con poca CPU, sin exámenes de recuperación al encender.'", l);
            }
            l("Protección en tiempo real se deja ACTIVA (apagarla sin otro antivirus deja la PC expuesta). El USB se sigue analizando.");
        }

        public static void ClearLowImpact(Action<string> l)
        {
            try { using (var k = Hive.OpenSubKey(P(Pol), true)) if (k != null) k.DeleteSubKeyTree("Exclusions", false); } catch (Exception ex) { l("No se pudieron quitar las exclusiones: " + ex.Message); }
            l("Exclusiones de Defender quitadas.");
            if (!Test) Ps.Log("Set-MpPreference -ScanScheduleQuickScanTime $null -ScanAvgCPULoadFactor 50 -ScanOnlyIfIdleEnabled $true -ErrorAction SilentlyContinue; " +
                              "Set-MpPreference -DisableCatchupQuickScan $false -DisableCatchupFullScan $false -DisableArchiveScanning $false -DisableScanningNetworkFiles $false -ErrorAction SilentlyContinue; " +
                              "'Ajustes de Defender restaurados a los de fábrica.'", l);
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
            int lo = LowImpactOn();
            if (lo != -1) r.Add(new Item("Microsoft Defender", "Bajo consumo", lo == 1 ? "✔ puesto (examen a poca CPU, sin exámenes al encender)" : "no (ajustes de fábrica)"));
            var ex = Exclusions();
            r.Add(new Item("Microsoft Defender", "Exclusiones de bajo consumo", ex.Count == 0 ? "ninguna" : ex.Count + " ruta(s): " + string.Join("; ", ex.Take(4).ToArray()) + (ex.Count > 4 ? "…" : "")));
            return r;
        }
    }

    // ============================================================ DEFENDER, UAC Y FIREWALL
    class SecurityForm : ActionForm
    {
        const string SysPol = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        public SecurityForm() : base("Defender, UAC y Firewall", "Ve y cambia las protecciones de seguridad de Windows", 1000, 780, 220)
        {
            StateProvider = State; VerdictProvider = Judge; BusyLine = "Revisando el antivirus, el UAC y el Firewall";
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
            var bLow = AddAction("Bajar consumo de Defender (sin otro antivirus)", delegate (Action<string> l)
            {
                string carpetas = Dlg.Ask(this, "Bajar consumo de Defender", "Carpetas a excluir del análisis en tiempo real, separadas por ;\n(usa solo carpetas de confianza: de programas conocidos, no de descargas)", @"C:\ProgramData\GigaTech", false);
                if (carpetas == null) { l("Cancelado: no se cambió nada."); return; }
                var paths = carpetas.Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                DefenderPolicy.LowImpact(paths, 3, l);
                System.Threading.Thread.Sleep(1000);
                int lo = DefenderPolicy.LowImpactOn();
                if (lo == 1) Result("Bajo consumo de Defender aplicado", "Examen a las 03:00 con poca CPU y solo en reposo, sin exámenes al encender. " + paths.Length + " carpeta(s) excluida(s). La protección en tiempo real sigue activa.", true);
                else if (lo == 0) Result("No se aplicó el bajo consumo", "Windows rechazó los ajustes de Defender (puede ser la «Protección contra manipulaciones» o una directiva de la empresa). Las exclusiones sí quedaron.", false);
                else Result("Bajo consumo: no se pudo comprobar", "No se pudo leer la configuración de Defender para confirmar los cambios (el servicio no responde). Revisa el registro.", false);
            },"Para equipos flojos (4 GB). Esto NO apaga Defender (sin otro antivirus, apagarlo del todo deja la PC expuesta y Windows lo reactiva solo consumiendo recursos). En su lugar deja la protección en tiempo real activa pero: programa el examen a las 3 de la madrugada con poca CPU y solo en reposo, QUITA los exámenes de recuperación que se lanzan al encender la PC (lo que más la ahoga), y excluye las carpetas de confianza que indiques. ¿Continuar?", false, 300);
            var bLowOff = AddAction("Quitar exclusiones y horario", delegate (Action<string> l) { DefenderPolicy.ClearLowImpact(l); }, null, false, 200);
            Current(bLow, delegate { return lowOn == 1; }); Current(bLowOff, delegate { return lowOn == 0 && DefenderPolicy.Exclusions().Count == 0; });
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
                if (!DefenderPolicy.SetMonitoring(true, l)) return;
                System.Threading.Thread.Sleep(1500);
                int r = DefenderPolicy.RealTime(20);
                l(r == -1 ? "No se pudo leer el estado de Defender (el servicio no responde): revisa Seguridad de Windows."
                  : r == 1 ? "⚠ NO se pudo pausar: Windows lo impide. Apaga primero la «Protección contra manipulaciones» en Seguridad de Windows → Protección antivirus → Administrar la configuración, y vuelve a intentar."
                  : "✔ Defender en pausa: protección en tiempo real APAGADA. Windows puede reactivarla solo tras reiniciar; usa «Reanudar Defender» para volver a encenderla.");
                int c = DefenderPolicy.Cloud();
                if (c != -1) l(c == 0 ? "✔ Protección basada en la nube y envío de muestras: APAGADOS." : "⚠ La protección basada en la nube sigue ACTIVA (Windows o una directiva no dejó apagarla).");
                if (r == 0)
                {
                    DefenderPolicy.HideNotifications(true, l);   // solo si de verdad quedó en pausa
                    DefenderPolicy.PauseScanTasks(true, l);      // que no reaparezca el consumo con exámenes programados
                    // Defender puede revertir parte de la pausa por su cuenta; se comprueba tras un momento
                    System.Threading.Thread.Sleep(2500);
                    var revert = DefenderPolicy.PauseReverted();
                    if (revert.Count > 0) l("⚠ Defender volvió a encender por su cuenta: " + string.Join(", ", revert.ToArray()) + ". Es su «protección contra manipulaciones» reponiendo ajustes; esas partes pueden seguir consumiendo CPU. Para una pausa completa, apaga la «Protección contra manipulaciones» en Seguridad de Windows y vuelve a pulsar «Pausar».");
                }
            }, "Esto APAGA la protección en tiempo real de Defender, la protección basada en la nube y el envío de muestras (y la vigilancia de comportamiento, scripts y descargas), y oculta los avisos de Seguridad de Windows. El equipo queda sin protección (y sin avisarlo) hasta que pulses «Reanudar Defender». ¿Continuar?", false, 300);
            var bResume = AddAction("Reanudar Defender", delegate (Action<string> l)
            {
                DefenderPolicy.HideNotifications(false, l);   // los avisos vuelven siempre, aunque lo demás falle
                DefenderPolicy.PauseScanTasks(false, l);      // vuelven los exámenes programados que se desactivaron al pausar
                // si lo dejaron apagado a fondo (directivas o servicio detenido), Set-MpPreference no basta: primero se restaura
                if (DefenderPolicy.Blocked())
                {
                    l("Defender está desactivado a fondo en este equipo (no solo en pausa). Restaurándolo…");
                    DefenderPolicy.Restore(l);
                    if (!DefenderPolicy.EngineRunning()) return;
                }
                if (!DefenderPolicy.SetMonitoring(false, l)) return;
                System.Threading.Thread.Sleep(1500);
                int r = DefenderPolicy.RealTime(20);
                int c = DefenderPolicy.Cloud();
                if (c != -1) l(c == 1 ? "✔ Protección basada en la nube y envío de muestras: ACTIVOS." : "⚠ La protección basada en la nube sigue APAGADA (puede haber una directiva que la desactiva).");
                l(r == 1 ? "✔ Defender reanudado: protección en tiempo real ACTIVA."
                  : r == -1 ? "El servicio de Defender no responde todavía. Espera un minuto y abre Seguridad de Windows; si sigue apagado, reinicia el equipo."
                  : "⚠ La protección en tiempo real sigue APAGADA: revisa Seguridad de Windows (puede haber otro antivirus o una directiva que la desactiva).");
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
        volatile int lowOn = -1;  // ajustes de bajo consumo: 1 puestos, 0 no, -1 no se sabe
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
            var pols = DefenderPolicy.BlockingPolicies();
            if (d.Count == 0)
            {
                string why;
                if (!DefenderPolicy.Installed()) why = "⚠ no está instalado (lo eliminaron de Windows)";
                else if (pols.Count > 0) why = "⚠ desactivado por directivas: el equipo está sin antivirus. Usa «Reanudar Defender» para restaurarlo";
                else if (!DefenderPolicy.EngineRunning() && DefenderPolicy.ThirdPartyAv().Count == 0) why = "⚠ servicio detenido y sin otro antivirus. Usa «Reanudar Defender» para arrancarlo";
                else if (!DefenderPolicy.EngineRunning()) why = "apagado por Windows porque hay otro antivirus (normal)";
                else why = "no disponible (el servicio no responde)";
                r.Add(new Item("Microsoft Defender", "Estado", why));
                int st = DefenderPolicy.ServiceStart();
                if (st == 3 || st == 4) r.Add(new Item("Microsoft Defender", "Inicio del servicio", st == 4 ? "⚠ deshabilitado (lo normal es automático)" : "⚠ manual (lo normal es automático)"));
            }
            if (pols.Count > 0) r.Add(new Item("Microsoft Defender", "Directivas que lo bloquean", "⚠ " + string.Join(", ", pols.ToArray())));
            if (d.Count > 0)
            {
                var x = d[0]; Func<string, bool> t = delegate (string n) { string v; return x.TryGetValue(n, out v) && v == "True"; };
                rt = t("RealTimeProtectionEnabled") ? 1 : 0;
                // AntivirusEnabled solo pasa a False cuando Windows retira Defender por otro antivirus; pausado sigue en True
                r.Add(new Item("Microsoft Defender", "Antivirus", !t("AntivirusEnabled") ? "apagado (Windows lo retiró)"
                    : rt == 1 ? "✔ activo" : "⏸ en pausa (instalado, pero sin vigilar en tiempo real)"));
                r.Add(new Item("Microsoft Defender", "Protección en tiempo real", t("RealTimeProtectionEnabled") ? "✔ activa" : "apagada"));
                string up; if (x.TryGetValue("AntivirusSignatureLastUpdated", out up) && up != "") r.Add(new Item("Microsoft Defender", "Firmas actualizadas", up));
            }
            lowOn = DefenderPolicy.LowImpactOn();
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

        // Resultado del banner: ¿el equipo está protegido? (antivirus primero; luego Firewall y UAC)
        Verdict Judge(List<Item> r)
        {
            Func<string, string> v = delegate (string label) { var i = r.FirstOrDefault(x => x.Sec == "Microsoft Defender" && x.Label == label); return i == null ? null : i.Value; };
            string other = v("Otro antivirus detectado"), av = v("Antivirus"), estado = v("Estado");
            bool third = other != null && other.StartsWith("✔", StringComparison.Ordinal);
            string avName = third ? other.Substring(1).Trim() : "Microsoft Defender";
            const string Q = "¿Equipo protegido?";
            bool noAv = (estado != null && estado.StartsWith("⚠", StringComparison.Ordinal)) || (av != null && av.StartsWith("apagado", StringComparison.Ordinal) && !third) || (av == null && estado == null && !third);
            if (av != null && av.StartsWith("⏸", StringComparison.Ordinal) && !third)
                return new Verdict(2, "Defender en pausa", "El antivirus está instalado pero no vigila en tiempo real", "Usa «Reanudar Defender» cuando termines", Q, "A MEDIAS");
            if (noAv)
                return new Verdict(3, "Sin antivirus", estado != null && estado.StartsWith("⚠", StringComparison.Ordinal) ? estado.Substring(1).Trim() : "Defender está apagado y no hay otro antivirus", "Usa «Reanudar Defender» para restaurarlo", Q, "NO");
            var issues = new List<string>();
            if (fwTotal > 0 && fwOn < fwTotal) issues.Add("Firewall apagado en " + (fwTotal - fwOn) + " de " + fwTotal + " redes");
            string uac = r.Where(x => x.Sec == "Control de cuentas (UAC)").Select(x => x.Value).FirstOrDefault();
            if (uac != null && uac.StartsWith("⚠", StringComparison.Ordinal)) issues.Add("UAC " + uac.Substring(1).Trim());
            if (issues.Count > 0) return new Verdict(2, "Protegido a medias", string.Join("  ·  ", issues.ToArray()), "Antivirus: " + avName, Q, "A MEDIAS");
            return new Verdict(1, "Protegido", "Antivirus, Firewall y UAC activos", "Antivirus: " + avName, Q, "SÍ");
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
            list = new CardList(Sc) { MinCardWidth = 300 };     // entradas cortas: 3 por fila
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
            bReload.Click += delegate { if (!dirty || GigaBox.Show(this, "Hay cambios sin guardar. ¿Descartarlos y volver a leer el archivo?", "Recargar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Load(); };
            bBlock.Click += delegate { Block(); };
            bAdd.Click += delegate { AddLine(); };
            bRaw.Click += delegate { SetRaw(!rawMode); };
            bDef.Click += delegate
            {
                if (GigaBox.Show(this, "Se reemplaza el contenido por el hosts original de Windows (se pierden tus líneas; antes se guarda una copia al pulsar Guardar). ¿Continuar?", "Restaurar original", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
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
            if (!Regex.IsMatch(s, @"^[a-z0-9][a-z0-9\.\-_]*\.[a-z]{2,}$")) { GigaBox.Show(this, "Escribe un nombre de sitio válido, por ejemplo: ejemplo.com", "Bloquear un sitio"); return; }
            Add("0.0.0.0 " + s); if (!s.StartsWith("www.")) Add("0.0.0.0 www." + s);
        }

        void AddLine()
        {
            string s = Dlg.Ask(this, "Redirigir un nombre", "Escribe la IP y el nombre separados por un espacio.\nEjemplo: 192.168.1.20 servidor-oficina", "127.0.0.1 ", false);
            if (s == null) return; s = s.Trim();
            if (!Regex.IsMatch(s, @"^\S+\s+\S+")) { GigaBox.Show(this, "Formato no válido. Usa: IP nombre", "Redirigir un nombre"); return; }
            Add(s);
        }
    }

    // ============================================================ CUENTAS LOCALES
    // ============================================================ CAMBIAR NOMBRE DE UNA CUENTA LOCAL
    // Renombra la cuenta SIN crear otra: el SID no cambia, y los permisos y propietarios de los archivos van atados al SID,
    // asi que todo lo que era de la cuenta sigue siendo suyo (a diferencia de crear un usuario nuevo y mover los archivos).
    // Lo usan «Cuentas locales» e «Identidad del equipo». Devuelve el mensaje para la barra de estado, o null si se cancelo.
    static class UserRename
    {
        const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

        public static string Run(IWin32Window owner, string sid, string oldName, out string newName)
        {
            newName = null;
            string nn = Dlg.Ask(owner, "Cambiar nombre de usuario", "Nuevo nombre para «" + oldName + "»:", oldName, false); if (nn == null) return null; nn = nn.Trim();
            if (nn.Length == 0 || nn.Length > 20 || nn.IndexOfAny("\"/\\[]:;|=,+*?<>@".ToCharArray()) >= 0 || nn.EndsWith("."))
                return "Nombre no válido: máximo 20 caracteres y sin \" / \\ [ ] : ; | = , + * ? < > @";
            if (nn == oldName) return "Es el mismo nombre.";
            if (!string.Equals(nn, oldName, StringComparison.OrdinalIgnoreCase))
                try
                {
                    using (var ctx = new PrincipalContext(ContextType.Machine))
                    using (var other = Principal.FindByIdentity(ctx, IdentityType.SamAccountName, nn))
                        if (other != null && other.Sid.Value != sid) return "Ya existe una cuenta o grupo llamado «" + nn + "».";
                }
                catch { }
            if (GigaBox.Show(owner, "«" + oldName + "» pasará a llamarse «" + nn + "».\n\n• La cuenta conserva su identidad interna (SID): sus archivos y permisos siguen siendo suyos.\n• La carpeta C:\\Users\\" + oldName + " mantiene su nombre (es lo normal y funciona bien; renombrarla a mano suele romper programas).\n• Si la cuenta tiene la sesión abierta, el cambio se ve al cerrar sesión.\n\n¿Continuar?",
                "Cambiar nombre de usuario", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;
            // Autologin: si Winlogon tiene el nombre viejo como usuario de inicio automatico, el arranque automatico fallaria tras renombrar.
            bool autoLogin = false;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(WinlogonKey))
                    if (k != null)
                        autoLogin = Convert.ToString(k.GetValue("AutoAdminLogon") ?? "0") == "1" && string.Equals(Convert.ToString(k.GetValue("DefaultUserName") ?? ""), oldName, StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            bool fixAuto = autoLogin && GigaBox.Show(owner, "«" + oldName + "» tiene el inicio de sesión automático activado con ese nombre.\n\nSi no se actualiza, Windows no podrá iniciar sesión solo tras el cambio.\n\n¿Actualizar también el usuario del inicio automático a «" + nn + "»?",
                "Inicio de sesión automático", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            string e; string o = Ps.Out("$ErrorActionPreference='Stop'; try { Get-LocalUser -SID '" + Ps.Q(sid) + "' | Rename-LocalUser -NewName '" + Ps.Q(nn) + "'; $n = Get-LocalUser -SID '" + Ps.Q(sid) + "'; 'OK|' + $n.Name + '|' + $n.SID.Value } catch { 'ERR|' + $_.Exception.Message }", 60000, out e);
            string line = o.Replace("\r", "").Split('\n').FirstOrDefault(x => x.StartsWith("OK|") || x.StartsWith("ERR|")) ?? "";
            if (!line.StartsWith("OK|"))
                return "No se pudo: " + (line.Length > 4 ? line.Substring(4) : (e != "" ? e : o.Trim())) + " (las cuentas ligadas a un correo Microsoft se renombran desde la cuenta en línea).";
            var p = line.Split('|'); newName = p[1];
            string autoMsg = "";
            if (autoLogin)
            {
                if (fixAuto)
                {
                    try { using (var k = Registry.LocalMachine.OpenSubKey(WinlogonKey, true)) k.SetValue("DefaultUserName", p[1], RegistryValueKind.String); autoMsg = " Inicio automático actualizado."; }
                    catch (Exception ex) { autoMsg = " No se pudo actualizar el inicio automático (" + ex.Message + ")."; }
                }
                else autoMsg = " Aviso: el inicio automático sigue con el nombre viejo.";
            }
            return (p[2] == sid ? "Listo: «" + oldName + "» ahora es «" + p[1] + "». Mismo SID, así que los archivos conservan su propietario." : "Renombrada, pero el SID cambió (revisa la cuenta).") + autoMsg;
        }
    }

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
                if (now && GigaBox.Show(this, "¿Desactivar la cuenta «" + s[1] + "»? No podrá iniciar sesión hasta que la actives.", "Cuentas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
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
                    if (GigaBox.Show(this, "¿Quitar «" + s[1] + "» del grupo Administradores?", "Cuentas", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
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
            if (GigaBox.Show(this, "«" + s[1] + "» quedará SIN contraseña (también se pierden los datos cifrados con ella, como contraseñas guardadas del navegador). ¿Continuar?", "Quitar contraseña", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var sb = new StringBuilder(); int rc = Sys.Run("net.exe", "user \"" + s[1] + "\" \"\"", delegate (string l) { sb.AppendLine(l); }, 30000, false);
            st.Text = rc == 0 ? "«" + s[1] + "» ya no tiene contraseña." : "No se pudo: " + sb.ToString().Replace("\r\n", " ").Trim();
            LoadList();
        }

        void RenameUser()
        {
            var s = Sel(); if (s == null) return;
            string nn; string msg = UserRename.Run(this, s[0], s[1], out nn);
            if (msg == null) return;
            st.Text = msg; LoadList();
        }

        void NewAccount()
        {
            string name = Dlg.Ask(this, "Nueva cuenta local", "Nombre de la cuenta:", "", false); if (string.IsNullOrWhiteSpace(name)) return; name = name.Trim();
            string pw = Dlg.Ask(this, "Nueva cuenta local", "Contraseña de «" + name + "» (déjala vacía para crearla sin contraseña):", "", true); if (pw == null) return;
            var sb = new StringBuilder(); int rc = Sys.Run("net.exe", "user \"" + name + "\" \"" + pw + "\" /add", delegate (string l) { sb.AppendLine(l); }, 30000, false);
            if (rc != 0) { st.Text = "No se pudo crear: " + sb.ToString().Replace("\r\n", " ").Trim(); return; }
            if (GigaBox.Show(this, "¿Hacer a «" + name + "» administrador?", "Nueva cuenta local", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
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
