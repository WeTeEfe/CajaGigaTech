using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ OPTIMIZAR WINDOWS (lo mismo que el ISO personalizado de GigaTech)
    // Las optimizaciones de D:\Proyectos\GigaTech\ISO-Personalizado (2-optimizar.ps1 y primer-inicio.ps1) para un Windows ya instalado.
    // Cada ajuste es una lista de operaciones (registro, servicio, tarea programada o comando) que saben si ya están puestas y,
    // al aplicarse, devuelven cómo estaba antes: eso se guarda en %ProgramData%\GigaTech\optimizar-windows.json para «Deshacer».
    // Los ajustes de usuario van a la cuenta actual y al perfil por defecto (C:\Users\Default), para las cuentas que se creen después.
    class OptOp
    {
        public string Key;                                  // identifica la operación en el archivo de deshacer
        public Func<bool> Applied;                          // ¿ya está como la deja el ajuste?
        public Func<Action<string>, string> Apply;          // la aplica y devuelve cómo estaba (null = nada que deshacer)
        public Action<string, Action<string>> Undo;         // vuelve a dejarla como estaba; null = no se puede deshacer
        public bool Def;                                    // va al perfil por defecto (solo con el registro de ese perfil cargado)
    }

    class OptTweak
    {
        public string Group, Title, Glyph, Info; public bool Profile = true, Explorer, Irreversible;
        public List<OptOp> Ops = new List<OptOp>();
        public Func<bool> Visible;                          // null = siempre (p. ej. «quedarse en 22H2» solo en Windows 10)
        public Func<bool> Recommend;                        // null = según Profile; si no, se decide al revisar el equipo
    }

    static class Optimizar
    {
        const string DefHive = "GigaTech_DefaultUser";
        public static bool DefLoaded;
        static readonly string Sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
        public static string UndoFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\optimizar-windows.json"); } }
        // compilación real del registro (Environment.OSVersion depende del manifiesto del proceso que cargue la Caja)
        public static bool IsWin10 { get { try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) return int.Parse(Convert.ToString(k.GetValue("CurrentBuildNumber"))) < 22000; } catch { return Environment.OSVersion.Version.Build < 22000; } } }

        // ---------------------------------------------------------------- registro
        static RegistryKey Root(string hive)
        {
            if (hive == "HKLM") return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (hive == "HKCU") return Registry.CurrentUser;
            return DefLoaded ? Registry.Users.OpenSubKey(DefHive, true) : null;
        }
        static bool Same(object cur, object val)
        {
            if (cur == null || val == null) return cur == null && val == null;
            if (val is byte[]) return cur is byte[] && ((byte[])cur).SequenceEqual((byte[])val);
            if (val is int) { try { return Convert.ToInt32(cur) == (int)val; } catch { return false; } }
            return string.Equals(Convert.ToString(cur), Convert.ToString(val), StringComparison.OrdinalIgnoreCase);
        }
        static string Token(object v, RegistryValueKind kind)
        {
            if (v == null) return "-";
            if (v is byte[]) return "B|" + Convert.ToBase64String((byte[])v);
            return (kind == RegistryValueKind.DWord ? "D|" : kind == RegistryValueKind.ExpandString ? "E|" : "S|") + Convert.ToString(v);
        }
        static void FromToken(RegistryKey root, string key, string name, string t)
        {
            if (t == "-") { using (var k = root.OpenSubKey(key, true)) if (k != null) k.DeleteValue(name, false); return; }
            using (var k = root.CreateSubKey(key))
            {
                string v = t.Substring(2);
                if (t[0] == 'B') k.SetValue(name, Convert.FromBase64String(v), RegistryValueKind.Binary);
                else if (t[0] == 'D') k.SetValue(name, unchecked((int)Convert.ToInt64(v)), RegistryValueKind.DWord);
                else if (t[0] == 'E') k.SetValue(name, v, RegistryValueKind.ExpandString);
                else k.SetValue(name, v, RegistryValueKind.String);
            }
        }
        // val null = el valor no debe existir
        public static OptOp Reg(string hive, string key, string name, object val)
        {
            RegistryValueKind kind = val is int ? RegistryValueKind.DWord : val is byte[] ? RegistryValueKind.Binary : RegistryValueKind.String;
            return new OptOp
            {
                Key = (hive == "HKCU" ? "HKCU:" + Sid : hive) + "\\" + key + "|" + name, Def = hive == "DEF",
                Applied = delegate
                {
                    var root = Root(hive); if (root == null) return true;
                    try { using (var k = root.OpenSubKey(key)) return Same(k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), val); }
                    finally { if (hive == "DEF") root.Dispose(); }
                },
                Apply = delegate (Action<string> l)
                {
                    var root = Root(hive); if (root == null) return null;
                    try
                    {
                        string old; using (var k = root.OpenSubKey(key)) old = k == null ? "-" : Token(k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), k.GetValue(name) == null ? RegistryValueKind.String : k.GetValueKind(name));
                        if (val == null) { using (var k = root.OpenSubKey(key, true)) if (k != null) k.DeleteValue(name, false); }
                        else using (var k = root.CreateSubKey(key)) k.SetValue(name, val, kind);
                        return old;
                    }
                    finally { if (hive == "DEF") root.Dispose(); }
                },
                Undo = delegate (string t, Action<string> l)
                {
                    var root = Root(hive); if (root == null) return;
                    try { FromToken(root, key, name, t); } finally { if (hive == "DEF") root.Dispose(); }
                }
            };
        }
        // ajuste de usuario: cuenta actual + perfil por defecto (rel = ruta dentro de HKCU)
        public static IEnumerable<OptOp> U(string rel, string name, object val) { return new[] { Reg("HKCU", rel, name, val), Reg("DEF", rel, name, val) }; }
        const string CV = @"Software\Microsoft\Windows\CurrentVersion";
        public static OptOp M(string key, string name, object val) { return Reg("HKLM", key, name, val); }
        public static OptOp P(string key, string name, object val) { return Reg("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\" + key, name, val); }

        // ---------------------------------------------------------------- servicios (Start = 4: desactivado)
        public static OptOp Svc(string name)
        {
            string key = @"SYSTEM\CurrentControlSet\Services\" + name;
            Func<int> start = delegate { try { using (var k = Root("HKLM").OpenSubKey(key)) return k == null ? -1 : Convert.ToInt32(k.GetValue("Start", -1)); } catch { return -1; } };
            return new OptOp
            {
                Key = "SVC:" + name,
                Applied = delegate { int s = start(); return s == -1 || s == 4; },          // si el servicio no existe, no hay nada que hacer
                Apply = delegate (Action<string> l)
                {
                    int s = start(); if (s == -1) return null;
                    using (var k = Root("HKLM").OpenSubKey(key, true)) k.SetValue("Start", 4, RegistryValueKind.DWord);
                    Sys.Out("sc.exe", "stop " + name, 30000);
                    l("  servicio " + name + " desactivado");
                    return s.ToString();
                },
                Undo = delegate (string t, Action<string> l)
                {
                    using (var k = Root("HKLM").OpenSubKey(key, true)) if (k != null) k.SetValue("Start", int.Parse(t), RegistryValueKind.DWord);
                    if (int.Parse(t) <= 2) Sys.Out("sc.exe", "start " + name, 30000);
                }
            };
        }

        // ---------------------------------------------------------------- tareas programadas
        static dynamic Task(string path)
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); s.Connect();
            int i = path.LastIndexOf('\\');
            return s.GetFolder(path.Substring(0, i)).GetTask(path.Substring(i + 1));
        }
        static bool? TaskOn(string path) { try { return (bool)Task(path).Enabled; } catch { return null; } }
        static void TaskSet(string path, bool on)
        {
            try { Task(path).Enabled = on; }
            catch { Sys.Out("schtasks.exe", "/Change /TN \"" + path + "\" " + (on ? "/Enable" : "/Disable"), 30000); }
        }
        public static OptOp Tarea(string path)
        {
            return new OptOp
            {
                Key = "TASK:" + path,
                Applied = delegate { return TaskOn(path) != true; },
                Apply = delegate (Action<string> l) { if (TaskOn(path) != true) return null; TaskSet(path, false); l("  tarea " + path.Substring(path.LastIndexOf('\\') + 1) + " desactivada"); return "1"; },
                Undo = delegate (string t, Action<string> l) { TaskSet(path, true); }
            };
        }

        // ---------------------------------------------------------------- registro del perfil por defecto (C:\Users\Default)
        public static void LoadDefault(Action<string> l)
        {
            if (DefLoaded) return;
            string dat = Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), @"Default\NTUSER.DAT");
            if (!File.Exists(dat)) { l("No se encontró el perfil por defecto: los ajustes de usuario solo van a esta cuenta."); return; }
            DefLoaded = Sys.Run("reg.exe", "load HKU\\" + DefHive + " \"" + dat + "\"", delegate (string s) { }) == 0;
            if (!DefLoaded) l("No se pudo abrir el perfil por defecto: los ajustes de usuario solo van a esta cuenta.");
        }
        public static void UnloadDefault()
        {
            if (!DefLoaded) return;
            GC.Collect(); GC.WaitForPendingFinalizers();
            for (int i = 0; i < 5; i++) { if (Sys.Run("reg.exe", "unload HKU\\" + DefHive, delegate (string s) { }) == 0) break; System.Threading.Thread.Sleep(500); GC.Collect(); }
            DefLoaded = false;
        }

        // ---------------------------------------------------------------- deshacer
        public static Dictionary<string, string> LoadUndo()
        {
            try { if (File.Exists(UndoFile)) return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(UndoFile)); } catch { }
            return new Dictionary<string, string>();
        }
        public static void SaveUndo(Dictionary<string, string> d)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UndoFile));
            if (d.Count == 0) { try { File.Delete(UndoFile); } catch { } return; }
            File.WriteAllText(UndoFile, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d));
        }

        // ---------------------------------------------------------------- comandos con estado propio
        static int PowerAc(string q) { return Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT " + q)); }
        const string UsbSub = "2a737441-1930-4402-8d77-b2bebba308a3", UsbSel = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", HighPlan = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        static string ActivePlan() { var m = Regex.Match(Sys.Out("powercfg.exe", "/getactivescheme"), @"[0-9a-fA-F]{8}-[0-9a-fA-F\-]{27}"); return m.Success ? m.Value.ToLowerInvariant() : ""; }
        static bool IsHighPlan()
        {
            string o = Sys.Out("powercfg.exe", "/getactivescheme");
            return o.IndexOf(HighPlan, StringComparison.OrdinalIgnoreCase) >= 0 || o.IndexOf("e9a42b02-d5df-448d-aa00-03f14749eb61", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   Regex.IsMatch(o, "alto rendimiento|máximo rendimiento|high performance|ultimate performance", RegexOptions.IgnoreCase);
        }
        const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";
        static int PowerReg(string n, int def) { try { using (var k = Root("HKLM").OpenSubKey(PowerKey)) return k == null ? def : Convert.ToInt32(k.GetValue(n, def)); } catch { return def; } }

        // estado de lo que se lee con PowerShell (lento): se calcula una vez por revisión
        static string featState;
        public static void ResetSlowState() { featState = null; reservedState = null; }
        static string Features()
        {
            if (featState == null)
            {
                string e; featState = Ps.Out("$ie=(Get-WindowsOptionalFeature -Online -FeatureName Internet-Explorer-Optional-amd64 -ErrorAction SilentlyContinue).State;" +
                    "$c=@(Get-WindowsCapability -Online -ErrorAction SilentlyContinue | Where-Object { \"$($_.State)\" -eq 'Installed' -and ($_.Name -like 'App.StepsRecorder*' -or $_.Name -like 'MathRecognizer*' -or $_.Name -like 'Hello.Face*') } | ForEach-Object { $_.Name }) -join ';';" +
                    "'IE=' + $ie; 'CAP=' + $c", 240000, out e);
            }
            return featState;
        }
        static bool IeOn() { return Regex.IsMatch(Features(), @"IE=Enabled", RegexOptions.IgnoreCase); }
        static string[] Caps(string like) { var m = Regex.Match(Features(), @"CAP=([^\r\n]*)"); return m.Success ? m.Groups[1].Value.Split(';').Where(c => c.StartsWith(like, StringComparison.OrdinalIgnoreCase)).ToArray() : new string[0]; }
        static string reservedState;
        static string Reserved() { if (reservedState == null) { string e; reservedState = Ps.Out("try { \"RS=\" + (Get-WindowsReservedStorageState -ErrorAction Stop).ReservedStorageState } catch { 'RS=?' }", 60000, out e); } return reservedState; }

        static string OneDriveExe()
        {
            foreach (string p in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive\OneDrive.exe"),
                                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe"),
                                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe") })
                if (File.Exists(p)) return p;
            return null;
        }
        // ¿alguien inició sesión en OneDrive en esta cuenta? Entonces no se recomienda quitarlo (el cliente puede tener sus archivos ahí)
        static bool OneDriveInUse()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts")) if (k != null) foreach (string a in k.GetSubKeyNames()) using (var s = k.OpenSubKey(a)) if (s != null && Convert.ToString(s.GetValue("UserEmail", "")).Length > 0) return true; } catch { }
            return false;
        }

        static OptOp Cmd(string key, Func<bool> applied, Func<Action<string>, string> apply, Action<string, Action<string>> undo)
        {
            return new OptOp { Key = key, Applied = applied, Apply = apply, Undo = undo };
        }

        // ---------------------------------------------------------------- el catálogo (mismo orden y valores que 2-optimizar.ps1)
        static List<OptTweak> all;
        public static List<OptTweak> All { get { if (all == null) all = Build(); return all; } }

        static OptTweak T(string group, string title, string glyph, string info, params object[] ops)
        {
            var t = new OptTweak { Group = group, Title = title, Glyph = glyph, Info = info };
            foreach (var o in ops) { if (o is OptOp) t.Ops.Add((OptOp)o); else t.Ops.AddRange((IEnumerable<OptOp>)o); }
            return t;
        }

        static List<OptTweak> Build()
        {
            var l = new List<OptTweak>();
            string adv = CV + @"\Explorer\Advanced";

            // ---- Windows Update
            l.Add(T("Windows Update", "Sin drivers automáticos", "\uE772", "Windows Update no cambia los drivers (sensores, placas, impresoras) ni los busca al conectar un equipo",
                P(@"WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1), M(@"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0)));
            l.Add(T("Windows Update", "Sin reinicios sorpresa", "\uE777", "Las actualizaciones esperan a que el equipo se reinicie a mano",
                P(@"WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1)));
            var pin = T("Windows Update", "Quedarse en Windows 10", "\uE72E", "No ofrece pasar a Windows 11",
                P(@"WindowsUpdate", "TargetReleaseVersion", 1), P(@"WindowsUpdate", "ProductVersion", "Windows 10"), P(@"WindowsUpdate", "TargetReleaseVersionInfo", "22H2"));
            pin.Visible = delegate { return IsWin10; }; l.Add(pin);
            var eos = T("Windows Update", "Sin aviso de fin de soporte", "\uE7BA", "Ni la pantalla «termina de configurar tu dispositivo»",
                M(CV + @"\EOSNotify", "DiscontinueEOS", 1), U(CV + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
                Tarea(@"\Microsoft\Windows\Setup\EOSNotify"), Tarea(@"\Microsoft\Windows\Setup\EOSNotify2"));
            eos.Visible = delegate { return IsWin10; }; l.Add(eos);

            // ---- Privacidad y publicidad
            l.Add(T("Privacidad y publicidad", "Telemetría mínima", "\uE9D9", "Servicio de telemetría, encuestas de opinión y tareas de recolección de datos apagados",
                P("DataCollection", "AllowTelemetry", 0), P("DataCollection", "DoNotShowFeedbackNotifications", 1),
                U(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0), U(CV + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                Svc("DiagTrack"), Svc("dmwappushservice"),
                Tarea(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser"), Tarea(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater"),
                Tarea(@"\Microsoft\Windows\Application Experience\StartupAppTask"), Tarea(@"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator"),
                Tarea(@"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip"), Tarea(@"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask"),
                Tarea(@"\Microsoft\Windows\Autochk\Proxy"), Tarea(@"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector"),
                Tarea(@"\Microsoft\Windows\Feedback\Siuf\DmClient"), Tarea(@"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload"),
                Tarea(@"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem")));
            var ads = T("Privacidad y publicidad", "Sin publicidad", "\uE8EC", "Candy Crush y similares no vuelven, sin sugerencias en Inicio ni id. de publicidad",
                P("CloudContent", "DisableWindowsConsumerFeatures", 1), P("CloudContent", "DisableSoftLanding", 1), P("CloudContent", "DisableCloudOptimizedContent", 1),
                P("AdvertisingInfo", "DisabledByGroupPolicy", 1), U(CV + @"\AdvertisingInfo", "Enabled", 0));
            foreach (string n in new[] { "ContentDeliveryAllowed", "OemPreInstalledAppsEnabled", "PreInstalledAppsEnabled", "PreInstalledAppsEverEnabled", "SilentInstalledAppsEnabled",
                                         "SubscribedContentEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled", "FeatureManagementEnabled", "SubscribedContent-310093Enabled",
                                         "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled",
                                         "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled" })
                ads.Ops.AddRange(U(CV + @"\ContentDeliveryManager", n, 0));
            l.Add(ads);
            l.Add(T("Privacidad y publicidad", "Bloqueo sin Spotlight", "\uE706", "Sin fotos con anuncios ni notificaciones de sugerencias",
                U(CV + @"\ContentDeliveryManager", "RotatingLockScreenEnabled", 0), U(CV + @"\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", 0),
                U(CV + @"\ContentDeliveryManager", "SubscribedContent-338387Enabled", 0),
                U(@"Software\Policies\Microsoft\Windows\CloudContent", "DisableWindowsSpotlightFeatures", 1), U(@"Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1),
                U(CV + @"\Notifications\Settings\Windows.SystemToast.Suggested", "Enabled", 0)));
            l.Add(T("Privacidad y publicidad", "Sin reporte de errores", "\uE730", "Windows no envía informes de errores a Microsoft",
                P("Windows Error Reporting", "Disabled", 1), M(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1),
                Svc("WerSvc"), Tarea(@"\Microsoft\Windows\Windows Error Reporting\QueueReporting")));
            l.Add(T("Privacidad y publicidad", "Actualizaciones sin P2P", "\uE968", "Optimización de distribución: no sube actualizaciones a otros equipos",
                P("DeliveryOptimization", "DODownloadMode", 0)));

            // ---- Barra de tareas e Inicio
            var tb = T("Barra de tareas e Inicio", "Barra de tareas limpia", "\uE75B", "Sin Noticias e intereses, Reunirse ahora, Cortana, Vista de tareas, Personas ni Windows Ink; búsqueda como ícono",
                P("Windows Feeds", "EnableFeeds", 0), M(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "HideSCAMeetNow", 1),
                U(adv, "ShowCortanaButton", 0), U(adv, "ShowTaskViewButton", 0), U(adv + @"\People", "PeopleBand", 0),
                U(CV + @"\PenWorkspace", "PenWorkspaceButtonDesiredVisibility", 0), U(CV + @"\Search", "SearchboxTaskbarMode", 1));
            if (!IsWin10) { tb.Ops.Add(M(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)); tb.Ops.AddRange(U(adv, "TaskbarMn", 0)); tb.Info = "Sin Widgets, Chat, Vista de tareas ni Cortana; búsqueda como ícono"; }
            tb.Explorer = true; l.Add(tb);
            var bing = T("Barra de tareas e Inicio", "Inicio sin Bing", "\uE721", "Busca solo en el equipo: sin resultados web ni sugerencias",
                P("Windows Search", "AllowCortana", 0), P("Windows Search", "DisableWebSearch", 1), P("Windows Search", "ConnectedSearchUseWeb", 0),
                U(CV + @"\Search", "BingSearchEnabled", 0), U(CV + @"\Search", "CortanaConsent", 0), U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1));
            bing.Explorer = true; l.Add(bing);

            // ---- Explorador
            var ex = T("Explorador", "Ver extensiones de archivo", "\uE8A5", "Se ve si un archivo es .pdf o .exe; el Explorador abre en las unidades",
                U(adv, "HideFileExt", 0), U(adv, "LaunchTo", 1));
            ex.Explorer = true; l.Add(ex);
            var pc = T("Explorador", "Este equipo en el escritorio", "\uE7F4", "Ícono de Este equipo en el escritorio",
                U(CV + @"\Explorer\HideDesktopIcons\NewStartPanel", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 0));
            pc.Explorer = true; l.Add(pc);
            var pv = T("Explorador", "Visor de fotos clásico", "\uE91B", "Aparece en «Abrir con» para JPG, PNG, BMP, GIF y TIFF (más rápido que Fotos)");
            foreach (string e in new[] { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico", ".wdp" })
                pv.Ops.Add(M(@"SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities\FileAssociations", e, "PhotoViewer.FileAssoc.Tiff"));
            l.Add(pv);

            // ---- Rendimiento
            l.Add(T("Rendimiento", "Alto rendimiento y USB", "\uE945", "Los sensores y equipos USB no se «desconectan solos» para ahorrar energía",
                Cmd("POWER:plan", delegate { return IsHighPlan() && PowerAc(UsbSub + " " + UsbSel) == 0; },
                    delegate (Action<string> lg)
                    {
                        string before = ActivePlan();
                        if (!IsHighPlan() && Sys.Out("powercfg.exe", "/setactive SCHEME_MIN").Trim().Length > 0)
                        {   // en portátiles el plan puede no existir: se crea
                            var g = Regex.Match(Sys.Out("powercfg.exe", "-duplicatescheme " + HighPlan), @"[0-9a-fA-F\-]{36}");
                            if (g.Success) Sys.Out("powercfg.exe", "/setactive " + g.Value);
                        }
                        Sys.Out("powercfg.exe", "/setacvalueindex SCHEME_CURRENT " + UsbSub + " " + UsbSel + " 0"); Sys.Out("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT " + UsbSub + " " + UsbSel + " 0");
                        Sys.Out("powercfg.exe", "/setactive SCHEME_CURRENT");
                        lg("  plan de energía: Alto rendimiento, USB sin suspensión selectiva");
                        return before;
                    },
                    delegate (string t, Action<string> lg) { if (t.Length > 0) Sys.Out("powercfg.exe", "/setactive " + t); })));
            l.Add(T("Rendimiento", "Hibernación reducida", "\uE708", "hiberfil.sys más chico y el inicio rápido sigue funcionando (apagar la hibernación lo desactiva)",
                Cmd("POWER:hiber", delegate { return PowerReg("HibernateEnabled", 0) == 1 && PowerReg("HiberFileType", 2) == 1; },
                    delegate (Action<string> lg)
                    {
                        string before = PowerReg("HibernateEnabled", 0) != 1 ? "off" : PowerReg("HiberFileType", 2) == 1 ? "reduced" : "full";
                        Sys.Out("powercfg.exe", "/h on");
                        // con un tamaño personalizado (HiberFileSizePercent) «/type reduced» falla con «El parámetro no es correcto»
                        Sys.Out("powercfg.exe", "/h /size 0");
                        string o = Sys.Out("powercfg.exe", "/h /type reduced");
                        if (PowerReg("HiberFileType", 2) != 1) throw new Exception("hibernación reducida: " + (o.Trim().Length > 0 ? o.Trim() : "powercfg no aplicó el cambio"));
                        lg("  hibernación reducida"); return before;
                    },
                    delegate (string t, Action<string> lg) { if (t == "off") Sys.Out("powercfg.exe", "/h off"); else Sys.Out("powercfg.exe", "/h /type " + t); })));
            l.Add(T("Rendimiento", "Arranque sin espera", "\uE916", "Los programas de inicio arrancan sin la pausa de 10 s; el disco no anota cada lectura",
                U(CV + @"\Explorer\Serialize", "StartupDelayInMSec", 0), M(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", unchecked((int)0x80000001))));
            var fx = T("Rendimiento", "Efectos visuales mínimos", "\uE790", "Sin animaciones, sombras ni transparencias; conserva letras suavizadas y miniaturas (se ve al cerrar sesión)",
                U(CV + @"\Explorer\VisualEffects", "VisualFXSetting", 3),
                U(@"Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 }),
                U(@"Control Panel\Desktop", "FontSmoothing", "2"), U(@"Control Panel\Desktop", "FontSmoothingType", 2), U(@"Control Panel\Desktop", "MenuShowDelay", "100"),
                U(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
                U(adv, "TaskbarAnimations", 0), U(adv, "ListviewAlphaSelect", 0), U(adv, "ListviewShadow", 0), U(adv, "IconsOnly", 0),
                U(@"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0));
            fx.Explorer = true; l.Add(fx);
            l.Add(T("Rendimiento", "Sin apps en segundo plano", "\uE71D", "Las apps de la Store no corren cerradas; Edge no queda abierto al cerrarlo ni arranca con Windows",
                U(CV + @"\BackgroundAccessApplications", "GlobalUserDisabled", 1), U(CV + @"\Search", "BackgroundAppGlobalToggle", 0),
                U(@"System\GameConfigStore", "GameDVR_Enabled", 0), U(CV + @"\GameDVR", "AppCaptureEnabled", 0), P("GameDVR", "AllowGameDVR", 0),
                M(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0), M(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0), M(@"SOFTWARE\Policies\Microsoft\Edge", "HideFirstRunExperience", 1)));
            l.Add(T("Rendimiento", "Liberar 7 GB reservados", "\uEDA2", "Libera unos 7 GB que Windows aparta para actualizaciones",
                Cmd("RESERVED", delegate { return !Reserved().Contains("RS=Enabled"); },
                    delegate (Action<string> lg)
                    {
                        string e, o = Ps.Out("try { Set-WindowsReservedStorageState -State Disabled -ErrorAction Stop; 'OK' } catch { 'ERR ' + $_.Exception.Message }", 120000, out e);
                        if (!o.Contains("OK")) throw new Exception("almacenamiento reservado: " + o.Replace("ERR", "").Trim() + " (si hay actualizaciones pendientes, reinicia y vuelve a intentar)");
                        lg("  almacenamiento reservado desactivado"); return "Enabled";
                    },
                    delegate (string t, Action<string> lg) { string e; Ps.Out("Set-WindowsReservedStorageState -State Enabled -ErrorAction SilentlyContinue", 120000, out e); })));

            // ---- Servicios
            l.Add(T("Servicios", "SysMain apagado", "\uE950", "Menos uso de disco y memoria al arrancar", Svc("SysMain")));
            l.Add(T("Servicios", "Indexado apagado", "\uE773", "Menos uso de disco; la búsqueda del Inicio y de Outlook se vuelve más lenta", Svc("WSearch")));
            l.Add(T("Servicios", "Xbox apagado", "\uE7FC", "Inicio de sesión, partidas guardadas y red de Xbox",
                Svc("XblAuthManager"), Svc("XblGameSave"), Svc("XboxNetApiSvc"), Svc("XboxGipSvc"), Tarea(@"\Microsoft\XblGameSave\XblGameSaveTask")));
            l.Add(T("Servicios", "Servicios sin uso", "\uE713", "Mapas, ubicación, modo demo, control parental, teléfono, pagos NFC e Insider",
                Svc("MapsBroker"), Svc("RetailDemo"), Svc("lfsvc"), Svc("WpcMonSvc"), Svc("PhoneSvc"), Svc("SEMgrSvc"), Svc("wisvc"),
                Tarea(@"\Microsoft\Windows\Maps\MapsUpdateTask"), Tarea(@"\Microsoft\Windows\Maps\MapsToastTask")));

            // ---- Quitar de Windows (no se deshace)
            var od = T("Quitar de Windows", "Quitar OneDrive", "\uE753", "Se desinstala y no se vuelve a instalar en cuentas nuevas. No se marca si hay una cuenta de OneDrive iniciada",
                Cmd("ONEDRIVE", delegate { return OneDriveExe() == null; },
                    delegate (Action<string> lg)
                    {
                        Sys.Out("taskkill.exe", "/f /im OneDrive.exe", 15000);
                        var setups = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SysWOW64\OneDriveSetup.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OneDriveSetup.exe") };
                        string ex2 = OneDriveExe(); if (ex2 != null) try { setups.AddRange(Directory.GetFiles(Path.GetDirectoryName(ex2), "OneDriveSetup.exe", SearchOption.AllDirectories)); } catch { }
                        foreach (string s in setups.Where(File.Exists)) { Sys.Run(s, "/uninstall" + (s.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ? " /allusers" : ""), delegate (string x) { }, 180000, false); if (OneDriveExe() == null) break; }
                        if (OneDriveExe() != null) throw new Exception("OneDrive no se desinstaló");
                        lg("  OneDrive desinstalado"); return null;
                    }, null),
                P("OneDrive", "DisableFileSyncNGSC", 1), Reg("DEF", CV + @"\Run", "OneDriveSetup", null));
            od.Irreversible = true; od.Recommend = delegate { return !OneDriveInUse(); }; l.Add(od);
            var ft = T("Quitar de Windows", "Quitar Internet Explorer", "\uE774", "Componentes antiguos que no se usan",
                Cmd("FEATURES", delegate { return !IeOn() && Caps("App.StepsRecorder").Length == 0 && Caps("MathRecognizer").Length == 0; },
                    delegate (Action<string> lg)
                    {
                        string e, sc = "";
                        if (IeOn()) sc += "Disable-WindowsOptionalFeature -Online -FeatureName Internet-Explorer-Optional-amd64 -NoRestart -ErrorAction SilentlyContinue | Out-Null;";
                        foreach (string c in Caps("App.StepsRecorder").Concat(Caps("MathRecognizer"))) sc += "Remove-WindowsCapability -Online -Name '" + Ps.Q(c) + "' -ErrorAction SilentlyContinue | Out-Null;";
                        if (sc.Length > 0) Ps.Out(sc, 600000, out e);
                        featState = null; lg("  componentes antiguos quitados (algunos terminan al reiniciar)"); return null;
                    }, null));
            ft.Irreversible = true; ft.Visible = delegate { return IeOn() || Caps("App.StepsRecorder").Length > 0 || Caps("MathRecognizer").Length > 0; }; l.Add(ft);
            var hf = T("Quitar de Windows", "Quitar Hello facial", "\uE722", "Solo en equipos sin cámara de Windows Hello: si el cliente entra con la cara, deja de poder",
                Cmd("HELLOFACE", delegate { return Caps("Hello.Face").Length == 0; },
                    delegate (Action<string> lg)
                    {
                        string e; foreach (string c in Caps("Hello.Face")) Ps.Out("Remove-WindowsCapability -Online -Name '" + Ps.Q(c) + "' -ErrorAction SilentlyContinue | Out-Null", 600000, out e);
                        featState = null; lg("  Hello facial quitado"); return null;
                    }, null));
            hf.Irreversible = true; hf.Profile = false; hf.Visible = delegate { return Caps("Hello.Face").Length > 0; }; l.Add(hf);
            return l;
        }

        // Aplica los ajustes uno tras otro (guardando cómo estaba cada cosa para «Deshacer») y devuelve cuántos se aplicaron.
        // Lo usan la ventana «Optimizar Windows» y los Perfiles. step(n, total, título) avisa antes de cada ajuste.
        public static int ApplyAll(List<OptTweak> sel, List<string> fail, out bool explorer, Action<int, int, string> step)
        {
            int done = 0; explorer = false; Action<string> lg = delegate (string s) { };
            var undo = LoadUndo();
            try
            {
                LoadDefault(delegate (string s) { fail.Add(s); });
                int n = 0;
                foreach (var t in sel)
                {
                    n++; string tt = t.Title; step(n, sel.Count, tt);
                    bool ok = true;
                    foreach (var op in t.Ops)
                    {
                        if (op.Def && !DefLoaded) continue;
                        try
                        {
                            if (op.Applied()) continue;
                            string tok = op.Apply(lg);
                            if (tok != null && op.Undo != null && !undo.ContainsKey(op.Key)) undo[op.Key] = tok;     // se guarda el estado ORIGINAL: aplicar dos veces no lo pisa
                        }
                        catch (Exception ex) { ok = false; fail.Add(tt + ": " + ex.Message); break; }
                    }
                    if (ok) { done++; if (t.Explorer) explorer = true; }
                    try { SaveUndo(undo); } catch { }
                }
            }
            finally { UnloadDefault(); }
            return done;
        }

        public static bool Applied(OptTweak t) { return t.Ops.Where(o => !o.Def).All(o => { try { return o.Applied(); } catch { return false; } }); }
        public static bool Recommended(OptTweak t) { return t.Recommend != null ? t.Profile && t.Recommend() : t.Profile; }
    }

    class OptimizarForm : ToolBase
    {
        ToolTip tip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 300 }; CardList list; SummaryStrip strip; Label st; Button bGo, bProfile, bNone, bUndo; volatile bool busy, undoMode;      // undoMode: la lista muestra solo lo que se puede deshacer
        List<OptTweak> shown = new List<OptTweak>();

        public OptimizarForm() : base("Optimizar Windows", "Lo mismo que el Windows personalizado de GigaTech, en un equipo ya instalado", 1180, 760)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "revisando el equipo", "", Brand.Green);
            list = new CardList(Sc) { MinCardWidth = 300, MaxColumns = 2, Sections = true };   // grupos en dos columnas, un ajuste por fila
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bGo = Btn("Aplicar lo marcado", true, 190); bProfile = Btn("Marcar perfil GigaTech", false, 180); bNone = Btn("Desmarcar todo", false, 130); bUndo = Btn("Deshacer", false, 200);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bGo, bProfile, bNone, bUndo, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bGo, bProfile, bNone, bUndo }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, strip); place();
            bProfile.Click += delegate { if (undoMode) { foreach (var c in list.Cards) c.Checked = true; return; } foreach (var c in list.Cards) { var t = (OptTweak)c.Data; c.Checked = !applied.Contains(t) && recommended.Contains(t); } };
            bNone.Click += delegate { foreach (var c in list.Cards) c.Checked = false; };
            bGo.Click += delegate { if (undoMode) UndoSelected(list.Checked.Select(c => (OptTweak)c.Data).ToList()); else Go(); };
            bUndo.Click += delegate { if (undoMode) { SetMode(false); Check(false); } else if (MarkedUndoable().Count > 0) UndoSelected(MarkedUndoable()); else EnterUndo(); };
            Shown += delegate { Check(true); };
        }

        HashSet<OptTweak> applied = new HashSet<OptTweak>(), recommended = new HashSet<OptTweak>();

        void Enable(bool on) { bGo.Enabled = bProfile.Enabled = bNone.Enabled = on; bUndo.Enabled = on && (undoMode || Optimizar.LoadUndo().Count > 0); }

        // Revisa qué está puesto (lento por PowerShell: en segundo plano) y arma las tarjetas; markProfile = marcar el perfil al terminar
        void Check(bool markProfile)
        {
            busy = true; Enable(false); st.Text = "Revisando qué ya está optimizado en este equipo…"; list.Clear(); strip.Set("…", "revisando el equipo", "unos segundos", Brand.Green);
            var th = Brand.Work(this, delegate ()
            {
                Optimizar.ResetSlowState();
                var vis = new List<OptTweak>(); var ap = new HashSet<OptTweak>(); var rec = new HashSet<OptTweak>();
                foreach (var t in Optimizar.All)
                {
                    bool v = true; try { v = t.Visible == null || t.Visible(); } catch { }
                    if (!v) continue;
                    vis.Add(t); if (Optimizar.Applied(t)) ap.Add(t);
                    try { if (Optimizar.Recommended(t)) rec.Add(t); } catch { }
                }
                UI(delegate
                {
                    shown = vis; applied = ap; recommended = rec;
                    list.SuspendLayout(); string g = null;
                    foreach (var t in vis)
                    {
                        if (t.Group != g) { g = t.Group; string gg = g; list.Header(g + "   ·   " + vis.Count(x => x.Group == gg && ap.Contains(x)) + " de " + vis.Count(x => x.Group == gg)); }
                        var c = list.Add(t.Title, "", t.Glyph, t, markProfile && !ap.Contains(t) && rec.Contains(t)); c.Height = Sc(46);
                        tip.SetToolTip(c, t.Info + (t.Irreversible ? "\nNo se puede deshacer." : "") + (ap.Contains(t) ? "\nYa está aplicado en este equipo. Márcalo y pulsa «Deshacer lo marcado» para devolverlo a como estaba." : ""));
                        if (ap.Contains(t)) c.SetRight("✔", 1);
                        if (t.Irreversible) c.SetBadge("Sin deshacer", 2); else if (!t.Profile) c.SetBadge("Opcional", 0);
                        c.CheckedChanged += delegate { Count(); };
                    }
                    list.ResumeLayout(); list.Fit(); list.AutoScrollPosition = new Point(0, 0);
                    busy = false; Enable(true); Count();
                });
            });
            th.IsBackground = true; th.Start();
        }

        // Ajustes ya aplicados (✔) que están marcados y tienen guardado cómo estaban: se pueden deshacer directamente desde la lista
        List<OptTweak> MarkedUndoable()
        {
            var undo = Optimizar.LoadUndo();
            return list.Checked.Select(c => (OptTweak)c.Data).Where(t => applied.Contains(t) && t.Ops.Any(o => o.Undo != null && undo.ContainsKey(o.Key))).ToList();
        }

        void SetMode(bool undo)
        {
            undoMode = undo;
            bGo.Text = undo ? "Deshacer lo marcado" : "Aplicar lo marcado";
            bProfile.Text = undo ? "Marcar todo" : "Marcar perfil GigaTech";
            if (undo) bUndo.Text = "Volver";
        }

        // Lista solo los ajustes que la Caja aplicó y se pueden devolver, para elegir cuáles deshacer
        void EnterUndo()
        {
            var undo = Optimizar.LoadUndo();
            var items = Optimizar.All.Where(t => t.Ops.Any(o => o.Undo != null && undo.ContainsKey(o.Key))).ToList();
            if (items.Count == 0) { st.Text = "No hay cambios de la Caja para deshacer."; return; }
            list.SuspendLayout(); list.Clear(); string g = null;
            foreach (var t in items)
            {
                if (t.Group != g) { g = t.Group; string gg = g; list.Header(g + "   ·   " + items.Count(x => x.Group == gg)); }
                var c = list.Add(t.Title, "", t.Glyph, t, false); c.Height = Sc(46);
                tip.SetToolTip(c, t.Info + "\nSe devolverá a como estaba antes de aplicarlo.");
                c.CheckedChanged += delegate { Count(); };
            }
            list.ResumeLayout(); list.Fit(); list.AutoScrollPosition = new Point(0, 0);
            SetMode(true); Count();
        }

        void Count()
        {
            if (undoMode)
            {
                int m = list.Checked.Count(), tot = list.Cards.Count();
                strip.Set(m.ToString(), m == 1 ? "ajuste marcado para deshacer" : "ajustes marcados para deshacer", tot + " se pueden deshacer  ·  marca los que quieras devolver a como estaban", m > 0 ? Brand.Primary : Brand.Muted);
                if (!busy) st.Text = "Marca los ajustes a deshacer y pulsa «Deshacer lo marcado», o «Volver».";
                return;
            }
            int n = list.Checked.Count(), ok = shown.Count(t => applied.Contains(t)), undo = Optimizar.LoadUndo().Count;
            strip.Set(ok + "/" + shown.Count, "ya optimizado en este equipo", n == 0 ? "nada marcado" : n == 1 ? "1 ajuste marcado para aplicar" : n + " ajustes marcados para aplicar", ok == shown.Count ? Brand.Green : Brand.Primary);
            int mk = MarkedUndoable().Count; bUndo.Text = mk > 0 ? "Deshacer lo marcado (" + mk + ")" : undo > 0 ? "Deshacer (" + undo + ")" : "Deshacer";
            if (!busy) st.Text = "Pasa el mouse por un ajuste para ver qué hace.";
        }

        // punto de restauración: la red de seguridad además de «Deshacer»
        public static bool RestorePoint()
        {
            string e; return Ps.Out("$k='HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore';" +
                "$old=(Get-ItemProperty $k -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency;" +
                "Set-ItemProperty $k SystemRestorePointCreationFrequency 0 -Type DWord -ErrorAction SilentlyContinue;" +
                "try { Checkpoint-Computer -Description 'GigaTech: antes de optimizar Windows' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop; 'OK' } catch { 'ERROR' }" +
                "if ($old -eq $null) { Remove-ItemProperty $k SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue } else { Set-ItemProperty $k SystemRestorePointCreationFrequency $old -Type DWord }", 240000, out e).Contains("OK");
        }

        void Go()
        {
            var sel = list.Checked.Select(c => (OptTweak)c.Data).ToList();
            if (sel.Count == 0) { st.Text = "No hay ajustes marcados."; return; }
            var irr = sel.Where(t => t.Irreversible).Select(t => "•  " + t.Title).ToList();
            if (GigaBox.Show(this, "Se aplicarán " + sel.Count + " ajustes. Antes se crea un punto de restauración y se guarda cómo estaba cada cosa para poder deshacerlo." +
                    (irr.Count > 0 ? "\n\nEstos no se pueden deshacer con «Deshacer»:\n" + string.Join("\n", irr) : "") + "\n\n¿Continuar?",
                    "Optimizar Windows", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; Enable(false);
            var th = Brand.Work(this, delegate ()
            {
                var fail = new List<string>(); bool rp; bool explorer = false;
                Action<string> lg = delegate (string s) { };
                UI(delegate { st.Text = "Creando punto de restauración…"; }); Brand.Status(this, "Creando punto de restauración");
                rp = RestorePoint();
                int done = Optimizar.ApplyAll(sel, fail, out explorer, delegate (int n, int total, string tt)
                {
                    UI(delegate { st.Text = "Aplicando " + n + " de " + total + ": " + tt + "…"; });
                    Brand.Percent(this, (n - 1) * 100 / total);
                });
                UI(delegate
                {
                    busy = false;
                    if (explorer && GigaBox.Show(this, "Algunos cambios de la barra de tareas y del Explorador se ven al reiniciar el Explorador (se cierran las carpetas abiertas).\n\n¿Reiniciarlo ahora?",
                            "Optimizar Windows", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        RestartExplorer();
                    string msg = done + " de " + sel.Count + " ajustes aplicados." + (rp ? " Se creó un punto de restauración." : " No se pudo crear el punto de restauración (¿Restaurar sistema desactivado?).") +
                                 "\n\nLos efectos visuales se ven al cerrar sesión; los servicios y componentes quitados, al reiniciar.";
                    if (fail.Count > 0) msg += "\n\nAvisos:\n" + string.Join("\n", fail.Take(8).ToArray());
                    Brand.Done(this, fail.Count == 0 ? "Windows optimizado" : "Windows optimizado, con avisos", msg, fail.Count == 0);
                    Check(false);
                });
            });
            th.IsBackground = true; th.Start();
        }

        void UndoSelected(List<OptTweak> sel)
        {
            if (sel.Count == 0) { st.Text = "Marca al menos un ajuste para deshacer."; return; }
            if (GigaBox.Show(this, "Se devolverán a como estaban " + sel.Count + " ajustes:\n\n" + string.Join("\n", sel.Take(14).Select(t => "  •  " + t.Title).ToArray()) + (sel.Count > 14 ? "\n  …y " + (sel.Count - 14) + " más" : "") + "\n\nOneDrive y los componentes quitados no vuelven: se reinstalan aparte.\n\n¿Continuar?",
                    "Deshacer ajustes", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var keys = new HashSet<string>(sel.SelectMany(t => t.Ops.Select(o => o.Key)));
            DoUndo(keys);
        }

        void DoUndo(HashSet<string> only)
        {
            var undo = Optimizar.LoadUndo(); if (undo.Count == 0) { st.Text = "No hay cambios de la Caja para deshacer."; return; }
            busy = true; Enable(false); st.Text = "Deshaciendo…";
            var th = Brand.Work(this, delegate ()
            {
                var ops = new Dictionary<string, OptOp>();
                foreach (var t in Optimizar.All) foreach (var op in t.Ops) if (!ops.ContainsKey(op.Key)) ops[op.Key] = op;
                var fail = new List<string>(); int ok = 0; int otherUser = 0;
                try
                {
                    Optimizar.LoadDefault(delegate (string s) { fail.Add(s); });
                    foreach (var kv in undo.ToList())
                    {
                        if (only != null && !only.Contains(kv.Key)) continue;
                        OptOp op;
                        if (!ops.TryGetValue(kv.Key, out op)) { if (kv.Key.StartsWith("HKCU:")) otherUser++; continue; }      // HKCU de otra cuenta: se deshace desde esa cuenta
                        if (op.Def && !Optimizar.DefLoaded) continue;
                        try { op.Undo(kv.Value, delegate (string s) { }); undo.Remove(kv.Key); ok++; }
                        catch (Exception ex) { fail.Add(kv.Key + ": " + ex.Message); }
                    }
                }
                finally { Optimizar.UnloadDefault(); try { Optimizar.SaveUndo(undo); } catch { } }
                UI(delegate
                {
                    busy = false; SetMode(false);
                    string msg = ok + " cambios devueltos a como estaban." + (otherUser > 0 ? "\n\n" + otherUser + " cambios son de otra cuenta de usuario: abre la Caja desde esa cuenta para deshacerlos." : "") +
                                 "\n\nReinicia el equipo para que todo vuelva del todo.";
                    if (fail.Count > 0) msg += "\n\nNo se pudieron devolver:\n" + string.Join("\n", fail.Take(8).ToArray());
                    Brand.Done(this, only != null ? "Ajustes deshechos" : "Optimización deshecha", msg, fail.Count == 0);
                    Check(false);
                });
            });
            th.IsBackground = true; th.Start();
        }

        static void RestartExplorer() { ExplorerTools.Restart(delegate (string x) { }); }     // Windows relanza el escritorio sin elevar
    }
}
