using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ COMPATIBILIDAD CON WINDOWS 11
    static class Win11Check
    {
        static string S(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? "" : o.ToString().Trim(); } catch { return ""; } }

        // Devuelve texto del veredicto del procesador segun su familia (heuristica por generacion)
        public static string CpuVerdict(string name)
        {
            string n = name ?? "";
            var m = Regex.Match(n, @"Core\(TM\)\s*(?:i[3579]|Ultra)[ -]*(\d{4,5})", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string num = m.Groups[1].Value; int gen = num.Length == 5 ? int.Parse(num.Substring(0, 2)) : int.Parse(num.Substring(0, 1));
                if (gen >= 8) return "✔ Intel Core de " + gen + "ª generación (compatible)";
                return "✖ Intel Core de " + gen + "ª generación: Microsoft exige 8ª o superior";
            }
            m = Regex.Match(n, @"Ryzen\s*\d\s*(?:PRO\s*)?(\d{4})", RegexOptions.IgnoreCase);
            if (m.Success) { int s = int.Parse(m.Groups[1].Value); return s >= 2000 ? "✔ AMD Ryzen serie " + (s / 1000) + "000 (compatible)" : "✖ AMD Ryzen serie 1000: Microsoft exige Zen+ (serie 2000) o superior"; }
            if (Regex.IsMatch(n, @"Xeon|Pentium|Celeron|Atom|Athlon|EPYC|Threadripper|Snapdragon", RegexOptions.IgnoreCase)) return "⚠ " + n + ": verifica el modelo en la lista oficial de Microsoft";
            return "⚠ No se pudo clasificar el procesador; verifica la lista oficial de Microsoft";
        }

        public static List<Item> Run()
        {
            var r = new List<Item>(); const string S1 = "Requisitos de Windows 11";
            // CPU
            string cpu = "", cores = ""; ulong mhz = 0; bool is64 = Environment.Is64BitOperatingSystem;
            try { foreach (var c in new ManagementObjectSearcher("SELECT Name, NumberOfCores, MaxClockSpeed FROM Win32_Processor").Get().Cast<ManagementObject>()) { cpu = S(c, "Name"); cores = S(c, "NumberOfCores"); try { mhz = Convert.ToUInt64(c["MaxClockSpeed"]); } catch { } break; } } catch { }
            r.Add(new Item(S1, "Procesador", Regex.Replace(cpu, @"\s+", " ")));
            r.Add(new Item(S1, "   compatibilidad", CpuVerdict(cpu)));
            int nc = 0; int.TryParse(cores, out nc);
            r.Add(new Item(S1, "   núcleos (mín. 2) / velocidad (mín. 1 GHz)", (nc >= 2 && mhz >= 1000 ? "✔ " : "✖ ") + nc + " núcleos, " + (mhz / 1000.0).ToString("0.0") + " GHz"));
            r.Add(new Item(S1, "   64 bits", is64 ? "✔ sí" : "✖ sistema de 32 bits"));
            // RAM
            ulong ram = 0; try { foreach (var c in new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem").Get().Cast<ManagementObject>()) ram = Convert.ToUInt64(c["TotalPhysicalMemory"]); } catch { }
            r.Add(new Item(S1, "Memoria RAM (mín. 4 GB)", (ram >= 3900000000UL ? "✔ " : "✖ ") + (ram / 1073741824.0).ToString("0.0") + " GB"));
            // Disco
            try { var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); long gb = d.TotalSize / 1073741824; r.Add(new Item(S1, "Almacenamiento (mín. 64 GB)", (gb >= 64 ? "✔ " : "✖ ") + gb + " GB en " + d.Name)); } catch { }
            // UEFI / Secure Boot
            bool uefi = Collector.IsUefi();
            r.Add(new Item(S1, "Arranque UEFI", uefi ? "✔ UEFI" : "✖ BIOS heredado (Legacy): hay que convertir el disco a GPT y activar UEFI"));
            string sb = "⚠ no se pudo leer";
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State")) { if (k == null) sb = uefi ? "✖ no compatible o desactivado en BIOS" : "✖ no disponible (BIOS heredado)"; else sb = Convert.ToInt32(k.GetValue("UEFISecureBootEnabled", 0)) == 1 ? "✔ activado" : "✖ desactivado (actívalo en la BIOS)"; } } catch { }
            r.Add(new Item(S1, "Arranque seguro (Secure Boot)", sb));
            // TPM
            string tpm = "⚠ no se pudo leer (ejecuta como administrador)";
            try
            {
                var tp = new ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftTpm", "SELECT * FROM Win32_Tpm").Get().Cast<ManagementObject>().FirstOrDefault();
                if (tp == null) tpm = "✖ no hay TPM (revisa si está desactivado en BIOS: «PTT» en Intel, «fTPM» en AMD)";
                else
                {
                    string ver = S(tp, "SpecVersion"); bool en = false; try { en = Convert.ToBoolean(tp["IsEnabled_InitialValue"]); } catch { }
                    bool v2 = ver.StartsWith("2."); tpm = (v2 && en ? "✔ " : "✖ ") + "TPM " + (ver == "" ? "?" : ver.Split(',')[0]) + (en ? ", activado" : ", desactivado") + (v2 ? "" : "  (se necesita 2.0)");
                }
            }
            catch { }
            r.Add(new Item(S1, "TPM 2.0", tpm));
            // Veredicto
            int bad = r.Count(i => i.Value.StartsWith("✖", StringComparison.Ordinal)), warn = r.Count(i => i.Value.StartsWith("⚠", StringComparison.Ordinal));
            r.Insert(0, new Item("Resultado", "Veredicto", bad > 0 ? "✖ NO cumple " + bad + " requisito(s) de Windows 11" : warn > 0 ? "⚠ Cumple lo comprobado, revisa " + warn + " punto(s) dudoso(s)" : "✔ Cumple los requisitos de Windows 11"));
            r.Insert(1, new Item("Resultado", "Nota", "Comprobación orientativa; la lista oficial de procesadores es la que manda."));
            return r;
        }

        // Nombre corto de cada requisito y si se puede saltar al instalar con Rufus (TPM, Secure Boot, UEFI y CPU sí; RAM, disco, 64 bits y núcleos no)
        static string Short(string label, out bool hard)
        {
            string l = label.Trim(); hard = true;
            if (l.StartsWith("compatibilidad", StringComparison.Ordinal)) { hard = false; return "procesador"; }
            if (l.StartsWith("núcleos", StringComparison.Ordinal)) return "núcleos o velocidad";
            if (l.StartsWith("64 bits", StringComparison.Ordinal)) return "64 bits";
            if (l.StartsWith("Memoria RAM", StringComparison.Ordinal)) return "RAM (4 GB)";
            if (l.StartsWith("Almacenamiento", StringComparison.Ordinal)) return "disco (64 GB)";
            hard = false;
            if (l.StartsWith("Arranque UEFI", StringComparison.Ordinal)) return "UEFI";
            if (l.StartsWith("Arranque seguro", StringComparison.Ordinal)) return "Secure Boot";
            if (l.StartsWith("TPM", StringComparison.Ordinal)) return "TPM 2.0";
            return l;
        }

        public static Verdict Verdict(List<Item> r)
        {
            var req = r.Where(i => i.Sec == "Requisitos de Windows 11").ToList();
            if (req.Count == 0) return null;
            string cpu = req.Where(i => i.Label == "Procesador").Select(i => i.Value).FirstOrDefault() ?? "";
            var bad = new List<string>(); var warn = new List<string>(); bool hardBad = false;
            foreach (var i in req)
            {
                bool hard; string n = Short(i.Label, out hard);
                if (i.Value.StartsWith("✖", StringComparison.Ordinal)) { bad.Add(n); hardBad |= hard; } else if (i.Value.StartsWith("⚠", StringComparison.Ordinal)) warn.Add(n);
            }
            const string Q = "¿Pasar a Windows 11?";
            if (bad.Count == 0 && warn.Count == 0) return new Verdict(1, "Compatible", "Cumple todos los requisitos de Windows 11", cpu, Q, "SÍ");
            if (bad.Count == 0) return new Verdict(2, "Casi seguro", "Cumple lo comprobado; revisa: " + string.Join(", ", warn.ToArray()), "Verifica el procesador en la lista oficial de Microsoft  ·  " + cpu, Q, "PROBABLEMENTE");
            if (hardBad) return new Verdict(3, "No compatible", "No cumple: " + string.Join(", ", bad.ToArray()), "Le falta hardware que Windows 11 necesita de verdad: mejor quedarse en Windows 10", Q, "NO");
            return new Verdict(3, "No compatible", "No cumple: " + string.Join(", ", bad.ToArray()), "Se puede instalar con Rufus quitando esos requisitos (sin soporte oficial)", Q, "CON RUFUS");
        }
    }

    // ============================================================ LICENCIAS Y CLAVES
    static class LicenseCheck
    {
        static string S(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? "" : o.ToString().Trim(); } catch { return ""; } }

        public static string DecodeKey(byte[] id)
        {
            if (id == null || id.Length < 67) return "";
            const string chars = "BCDFGHJKMPQRTVWXY2346789";
            var d = (byte[])id.Clone();
            int isWin8 = (d[66] / 6) & 1; d[66] = (byte)((d[66] & 0xF7) | ((isWin8 & 2) * 4));
            string key = ""; int last = 0;
            for (int i = 24; i >= 0; i--)
            {
                int cur = 0;
                for (int j = 14; j >= 0; j--) { cur = cur * 256; cur = d[j + 52] + cur; d[j + 52] = (byte)(cur / 24); cur = cur % 24; last = cur; }
                key = chars[cur] + key;
            }
            if (isWin8 == 1)
            {
                string k1 = key.Substring(1, last);
                key = key.Substring(1).Replace(k1, k1 + "N"); if (last == 0) key = "N" + key;
            }
            if (key.Length != 25) return "";
            return string.Join("-", Enumerable.Range(0, 5).Select(i => key.Substring(i * 5, 5)).ToArray());
        }

        public static List<Item> Run()
        {
            var r = new List<Item>(); const string W = "Windows", O = "Office";
            try { foreach (var m in new ManagementObjectSearcher("SELECT Caption, Version FROM Win32_OperatingSystem").Get().Cast<ManagementObject>()) r.Add(new Item(W, "Edición", S(m, "Caption") + "  " + S(m, "Version"))); } catch { }
            try
            {
                foreach (var m in new ManagementObjectSearcher("SELECT Name, Description, LicenseStatus, PartialProductKey, ProductKeyChannel FROM SoftwareLicensingProduct WHERE PartialProductKey IS NOT NULL AND ApplicationId='55c92734-d682-4d71-983e-d6ec3f16059f'").Get().Cast<ManagementObject>())
                {
                    int st = 0; try { st = Convert.ToInt32(m["LicenseStatus"]); } catch { }
                    string[] names = { "sin licencia", "ACTIVADO", "período de gracia", "período de gracia (adicional)", "no genuino", "notificación", "gracia extendida" };
                    r.Add(new Item(W, "Activación", (st == 1 ? "✔ " : "✖ ") + (st < names.Length ? names[st] : "estado " + st)));
                    r.Add(new Item(W, "Tipo de licencia", S(m, "Description")));
                    r.Add(new Item(W, "Canal", S(m, "ProductKeyChannel")));
                    r.Add(new Item(W, "Últimos 5 caracteres de la clave", S(m, "PartialProductKey")));
                    break;
                }
            }
            catch { }
            try { foreach (var m in new ManagementObjectSearcher("SELECT OA3xOriginalProductKey FROM SoftwareLicensingService").Get().Cast<ManagementObject>()) { string k = S(m, "OA3xOriginalProductKey"); r.Add(new Item(W, "Clave del equipo (grabada en la BIOS/UEFI)", k == "" ? "(este equipo no trae clave en la BIOS)" : k)); } } catch { }
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string dec = k == null ? "" : DecodeKey(k.GetValue("DigitalProductId") as byte[]);
                    r.Add(new Item(W, "Clave instalada (decodificada)", dec == "" ? "(no disponible)" : dec + "   ⚠ en licencias digitales suele ser genérica, no la de compra"));
                }
            }
            catch { }
            // Office
            try
            {
                var prods = OfficeCleaner.Detect(); foreach (var p in prods) r.Add(new Item(O, "Instalado", p.Name + "  " + p.Version));
                if (prods.Count == 0) r.Add(new Item(O, "Instalado", "(no se detectó Office)"));
                string pf = Environment.ExpandEnvironmentVariables("%ProgramFiles%"), pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? pf; string ospp = null;
                foreach (string root in new[] { pf, pf86 }) foreach (string sub in new[] { @"\Microsoft Office\Office16\OSPP.VBS", @"\Microsoft Office\root\Office16\OSPP.VBS", @"\Microsoft Office\Office15\OSPP.VBS" }) if (ospp == null && File.Exists(root + sub)) ospp = root + sub;
                if (ospp != null)
                {
                    string o = Sys.Out("cscript.exe", "//nologo \"" + ospp + "\" /dstatus", 60000);
                    foreach (Match m in Regex.Matches(o, @"LICENSE NAME:\s*(.+)|LICENSE STATUS:\s*(.+)|Last 5 characters of installed product key:\s*(\w+)", RegexOptions.IgnoreCase))
                    {
                        if (m.Groups[1].Success) r.Add(new Item(O, "Licencia", m.Groups[1].Value.Trim()));
                        else if (m.Groups[2].Success) { string v = m.Groups[2].Value.Trim(); r.Add(new Item(O, "   estado", (v.Contains("LICENSED") && !v.Contains("UN") ? "✔ " : "⚠ ") + v)); }
                        else r.Add(new Item(O, "   últimos 5 de la clave", m.Groups[3].Value.Trim()));
                    }
                }
            }
            catch { }
            return r;
        }
    }

    // ============================================================ INFORME COMPLETO DEL EQUIPO
    static class FullReport
    {
        public static List<Item> Run()
        {
            var r = new List<Item>();
            r.Add(new Item("Equipo", "Nombre", Environment.MachineName)); r.Add(new Item("Equipo", "Usuario", Environment.UserName)); r.Add(new Item("Equipo", "Fecha del informe", DateTime.Now.ToString("dd/MM/yyyy HH:mm")));
            try { r.AddRange(Collector.Collect()); } catch { }
            try { r.AddRange(SensorEngine.Collect()); } catch { }
            try { r.AddRange(DiskHealth.Collect()); } catch { }
            foreach (var a in NetUtil.ActiveAdapters())
                r.Add(new Item("Red", a.Name, NetUtil.Ipv4(a) + "   MAC " + string.Join(":", a.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")).ToArray()) + (NetUtil.Gateway(a) != "" ? "   puerta " + NetUtil.Gateway(a) : "")));
            try
            {
                var progs = ProgCore.List();
                r.Add(new Item("Programas instalados (" + progs.Count + ")", "Total", progs.Count.ToString()));
                foreach (var p in progs) r.Add(new Item("Programas instalados (" + progs.Count + ")", p.Name, p.Version));
            }
            catch { }
            return r;
        }
    }

    // ============================================================ AJUSTES RAPIDOS (rendimiento)
    class TweaksForm : ActionForm
    {
        const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";

        public TweaksForm() : base("Ajustes rápidos", "Energía, hibernación, núcleos, efectos visuales y rutas largas", 800, 680, 190)
        {
            StateProvider = State;
            AddGroup("Plan de energía");
            var bHigh = AddAction("Plan: Alto rendimiento", delegate (Action<string> l)
            {
                string o = Sys.Out("powercfg.exe", "/setactive SCHEME_MIN");
                if (o.Trim().Length > 0) { l("Creando el plan Alto rendimiento…"); string dup = Sys.Out("powercfg.exe", "-duplicatescheme 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); var g = Regex.Match(dup, @"[0-9a-fA-F\-]{36}"); if (g.Success) Sys.Run("powercfg.exe", "/setactive " + g.Value, l); }
                l("Hecho.");
            }, null, false, 190);
            var bBal = AddAction("Plan: Equilibrado", delegate (Action<string> l) { Sys.Run("powercfg.exe", "/setactive SCHEME_BALANCED", l); l("Hecho."); });
            var bCores = AddAction("Desbloquear núcleos (100 %)", delegate (Action<string> l)
            {
                Sys.Run("powercfg.exe", "-attributes SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 -ATTRIB_HIDE", l);
                Sys.Run("powercfg.exe", "-setacvalueindex SCHEME_CURRENT SUB_PROCESSOR CPMINCORES 100", l); Sys.Run("powercfg.exe", "-setactive SCHEME_CURRENT", l);
                l("Núcleos mínimos activos con corriente: 100 % (ningún núcleo se aparca).");
            }, null, false, 210);
            AddGroup("Hibernación e inicio rápido");
            var bHibOff = AddAction("Desactivar hibernación", delegate (Action<string> l) { Sys.Run("powercfg.exe", "/hibernate off", l); l("Se libera hiberfil.sys (≈ 40-75 % de la RAM)."); }, "Se desactiva la hibernación y el Inicio rápido, y se borra hiberfil.sys. ¿Continuar?");
            var bHibOn = AddAction("Activar hibernación", delegate (Action<string> l) { Sys.Run("powercfg.exe", "/hibernate on", l); l("Hecho."); });
            var bFastOff = AddAction("Inicio rápido: desactivar", delegate (Action<string> l) { SetFast(0, l); }, null, false, 190);
            var bFastOn = AddAction("Inicio rápido: activar", delegate (Action<string> l) { SetFast(1, l); }, null, false, 190);
            AddGroup("Suspensión y pantalla");
            var bNever = AddAction("Nunca suspender (corriente)", delegate (Action<string> l)
            {
                Sys.Run("powercfg.exe", "/change standby-timeout-ac 0", l); Sys.Run("powercfg.exe", "/change monitor-timeout-ac 0", l); Sys.Run("powercfg.exe", "/change disk-timeout-ac 0", l); l("Con corriente: no se suspende ni se apaga la pantalla.");
            }, null, false, 210);
            var bTimes = AddAction("Restaurar tiempos (30 / 15 min)", delegate (Action<string> l)
            {
                Sys.Run("powercfg.exe", "/change standby-timeout-ac 30", l); Sys.Run("powercfg.exe", "/change monitor-timeout-ac 15", l); l("Restaurado.");
            }, null, false, 230);
            AddGroup("Efectos visuales");
            var bTrOff = AddAction("Desactivar transparencias", delegate (Action<string> l) { Transp(0, l); }, null, false, 190);
            var bTrOn = AddAction("Activar transparencias", delegate (Action<string> l) { Transp(1, l); }, null, false, 190);
            AddGroup("Archivos");
            var bLpOn = AddAction("Activar rutas largas", delegate (Action<string> l) { LongPaths(1, l); }, null, false, 190);
            var bLpOff = AddAction("Desactivar rutas largas", delegate (Action<string> l) { LongPaths(0, l); }, null, false, 190);

            // la opción que está puesta ahora se marca (se revisa al abrir y después de cada acción)
            Current(bHigh, delegate { return PlanNow() == "high"; }); Current(bBal, delegate { return PlanNow() == "balanced"; });
            Current(bCores, delegate { return Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT SUB_PROCESSOR CPMINCORES")) == 100; });
            Current(bHibOn, delegate { return HibOn(); }); Current(bHibOff, delegate { return !HibOn(); });
            Current(bFastOn, delegate { return RegInt(Registry.LocalMachine, PowerKey, "HiberbootEnabled", 1) == 1; }); Current(bFastOff, delegate { return RegInt(Registry.LocalMachine, PowerKey, "HiberbootEnabled", 1) == 0; });
            Current(bNever, delegate { return AcSeconds("SUB_SLEEP STANDBYIDLE") == 0 && AcSeconds("SUB_VIDEO VIDEOIDLE") == 0; });
            Current(bTimes, delegate { return AcSeconds("SUB_SLEEP STANDBYIDLE") == 1800 && AcSeconds("SUB_VIDEO VIDEOIDLE") == 900; });
            Current(bTrOn, delegate { return RegInt(Registry.CurrentUser, ThemeKey, "EnableTransparency", 1) == 1; }); Current(bTrOff, delegate { return RegInt(Registry.CurrentUser, ThemeKey, "EnableTransparency", 1) == 0; });
            Current(bLpOn, delegate { return RegInt(Registry.LocalMachine, FsKey, "LongPathsEnabled", 0) == 1; }); Current(bLpOff, delegate { return RegInt(Registry.LocalMachine, FsKey, "LongPathsEnabled", 0) == 0; });
        }

        const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        static int RegInt(RegistryKey hive, string key, string name, int def)
        {
            try { using (var k = hive.OpenSubKey(key)) return k == null ? def : Convert.ToInt32(k.GetValue(name, def)); } catch { return def; }
        }
        static bool HibOn()
        {
            bool hib = File.Exists(@"C:\hiberfil.sys");
            return RegInt(Registry.LocalMachine, PowerKey, "HibernateEnabled", hib ? 1 : 0) == 1;
        }
        // segundos con corriente (0 = nunca) de un ajuste de energía del plan actual; -1 si no se pudo leer
        static int AcSeconds(string subAndSetting) { return Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT " + subAndSetting)); }
        // "high" (Alto o Máximo rendimiento), "balanced" u otro
        static string PlanNow()
        {
            string o = Sys.Out("powercfg.exe", "/getactivescheme");
            if (o.IndexOf("381b4222-f694-41f1-8a5d-c2a2b8436cf5", StringComparison.OrdinalIgnoreCase) >= 0) return "balanced";
            if (o.IndexOf("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", StringComparison.OrdinalIgnoreCase) >= 0 || o.IndexOf("e9a42b02-d5df-448d-aa00-03f14749eb61", StringComparison.OrdinalIgnoreCase) >= 0) return "high";
            if (Regex.IsMatch(o, @"alto rendimiento|máximo rendimiento|maximo rendimiento|high performance|ultimate performance", RegexOptions.IgnoreCase)) return "high";
            if (Regex.IsMatch(o, @"equilibrado|balanced", RegexOptions.IgnoreCase)) return "balanced";
            return "";
        }

        // Quita el límite de 260 caracteres para los programas que lo admiten (7-Zip, robocopy, PowerShell, programas
        // modernos y la Caja). El Explorador de Windows y los programas antiguos siguen con el límite.
        const string FsKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";
        public static void LongPaths(int v, Action<string> l)
        {
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(FsKey)) k.SetValue("LongPathsEnabled", v, RegistryValueKind.DWord);
                l(v == 1 ? "Rutas largas activadas: los programas que lo admiten ya pueden usar rutas de más de 260 caracteres. El Explorador de Windows sigue con el límite. Los programas que ya estaban abiertos deben reiniciarse."
                         : "Rutas largas desactivadas (límite clásico de 260 caracteres).");
            }
            catch (Exception ex) { l("No se pudo: " + ex.Message); }
        }

        static void SetFast(int v, Action<string> l)
        {
            try { using (var k = Registry.LocalMachine.CreateSubKey(PowerKey)) k.SetValue("HiberbootEnabled", v, RegistryValueKind.DWord); l(v == 0 ? "Inicio rápido desactivado (los apagados serán completos)." : "Inicio rápido activado."); }
            catch (Exception ex) { l("No se pudo: " + ex.Message); }
        }
        static void Transp(int v, Action<string> l)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) k.SetValue("EnableTransparency", v, RegistryValueKind.DWord); l(v == 0 ? "Transparencias desactivadas." : "Transparencias activadas."); }
            catch (Exception ex) { l("No se pudo: " + ex.Message); }
        }

        List<Item> State()
        {
            var r = new List<Item>();
            string plan = Sys.Out("powercfg.exe", "/getactivescheme").Trim(); var m = Regex.Match(plan, @"\((.+)\)"); r.Add(new Item("", "Plan de energía activo", m.Success ? m.Groups[1].Value : plan));
            bool hib = File.Exists(@"C:\hiberfil.sys"); try { using (var k = Registry.LocalMachine.OpenSubKey(PowerKey)) if (k != null) hib = Convert.ToInt32(k.GetValue("HibernateEnabled", hib ? 1 : 0)) == 1; } catch { }
            r.Add(new Item("", "Hibernación", hib ? "activada (ocupa espacio en C:)" : "✔ desactivada"));
            int fast = 1; try { using (var k = Registry.LocalMachine.OpenSubKey(PowerKey)) if (k != null) fast = Convert.ToInt32(k.GetValue("HiberbootEnabled", 1)); } catch { }
            r.Add(new Item("", "Inicio rápido", fast == 1 ? "activado" : "desactivado"));
            int ac = Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT SUB_PROCESSOR CPMINCORES"));
            r.Add(new Item("", "Núcleos mínimos (corriente)", ac < 0 ? "oculto por Windows (se muestra tras «Desbloquear núcleos»)" : ac + " %"));
            int tr = 1; try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) if (k != null) tr = Convert.ToInt32(k.GetValue("EnableTransparency", 1)); } catch { }
            r.Add(new Item("", "Transparencias", tr == 1 ? "activadas" : "✔ desactivadas"));
            int lp = 0; try { using (var k = Registry.LocalMachine.OpenSubKey(FsKey)) if (k != null) lp = Convert.ToInt32(k.GetValue("LongPathsEnabled", 0)); } catch { }
            r.Add(new Item("", "Rutas largas (más de 260 caracteres)", lp == 1 ? "✔ activadas" : "desactivadas (límite de 260)"));
            return r;
        }
    }

    // ============================================================ LIMITE DE CPU (cargador debil, plan de energia, nucleos)
    // Con el driver PawnIO (ver Tools_Sensores.cs) lee además temperatura, MHz y vatios, y permite la prueba larga con la causa probable.
    // Sin él, MIDE el techo real de velocidad bajo carga con el contador "% Processor Performance" de Windows
    // (el mismo dato que usa el Administrador de tareas) y deja comparar ese techo entre dos cargadores: si el equipo
    // rinde claramente mas con uno que con otro, confirma con certeza que el cargador debil era el limitante. Es el
    // mismo metodo que usa un tecnico a mano, con numeros en vez de "se siente mas rapido".
    class CpuLimitForm : ActionForm
    {
        const string SubProc = "SUB_PROCESSOR";
        double? ultimaMedicion; string ultimoRotulo; Verdict ultimaLarga; List<Item> datosLarga; volatile bool detener; Button bStop;

        class Medida { public double Pct; public double? Temp, Watts, Mhz; public string Extra() { return (Temp.HasValue ? "  ·  " + Temp.Value.ToString("0") + " °C" : "") + (Mhz.HasValue ? "  ·  " + Mhz.Value.ToString("0") + " MHz" : "") + (Watts.HasValue ? "  ·  " + Watts.Value.ToString("0") + " W" : ""); } }

        public CpuLimitForm() : base("Límite de CPU", "Mide si el calor, un cargador débil o el plan de energía limitan la velocidad", 1000, 760, 230)
        {
            StateProvider = State; VerdictProvider = Judge; BusyLine = "Leyendo el procesador y el plan de energía";
            AddAction("Medir el techo real ahora (5 s de carga)", delegate (Action<string> l) { Medir(l, null); }, null, true, 230);
            AddAction("Prueba larga con temperatura (3 min)", PruebaLarga, "Pone el procesador al 100 % durante 3 minutos con una carga pesada y vigila temperatura, velocidad y vatios.\n\nSe detiene sola si se acerca al límite de temperatura. Guarda antes lo que tengas abierto.\n\n¿Empezar?", false, 230);
            bStop = AddStop("Detener la prueba", delegate { detener = true; });
            FormClosed += delegate { detener = true; };
            AddAction("Comparar con otro cargador", delegate (Action<string> l) { Comparar(l); },
                "Mide con el cargador actual, te pide cambiarlo y mide otra vez con el otro, para comparar los dos resultados.", false, 220);
            AddAction("Plan: Alto rendimiento + estado máximo 100 %", delegate (Action<string> l)
            {
                string o = Sys.Out("powercfg.exe", "/setactive SCHEME_MIN");
                if (o.Trim().Length > 0) { l("Creando el plan Alto rendimiento…"); string dup = Sys.Out("powercfg.exe", "-duplicatescheme 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); var g = Regex.Match(dup, @"[0-9a-fA-F\-]{36}"); if (g.Success) Sys.Run("powercfg.exe", "/setactive " + g.Value, l); }
                Sys.Run("powercfg.exe", "-setacvalueindex SCHEME_CURRENT " + SubProc + " PROCTHROTTLEMAX 100", l); Sys.Run("powercfg.exe", "-setdcvalueindex SCHEME_CURRENT " + SubProc + " PROCTHROTTLEMAX 100", l);
                Sys.Run("powercfg.exe", "-setactive SCHEME_CURRENT", l); l("Hecho: estado máximo del procesador al 100 % en corriente y batería.");
            }, null, false, 260);
            AddAction("Desbloquear núcleos (mínimo 100 %)", delegate (Action<string> l)
            {
                Sys.Run("powercfg.exe", "-attributes " + SubProc + " 0cc5b647-c1df-4637-891a-dec35c318583 -ATTRIB_HIDE", l);
                Sys.Run("powercfg.exe", "-setacvalueindex SCHEME_CURRENT " + SubProc + " CPMINCORES 100", l); Sys.Run("powercfg.exe", "-setactive SCHEME_CURRENT", l);
                l("Núcleos mínimos activos con corriente: 100 % (ningún núcleo se aparca).");
            }, null, false, 230);
        }

        // Pone a trabajar todos los hilos logicos un rato y mide, con el contador de Windows, que porcentaje de su
        // velocidad maxima alcanza el CPU durante esa carga. Es el mismo numero que muestra el Administrador de tareas.
        static Medida MedirTecho(Action<string> l, int segundos)
        {
            bool stop = false;
            var hilos = new List<Thread>();
            for (int i = 0; i < Environment.ProcessorCount; i++)
            {
                var th = new Thread(delegate ()
                {
                    double x = 1.23456789;
                    while (!stop) { x = Math.Sqrt(x) + 1.0; if (x > 1e18 || double.IsNaN(x)) x = 1.23456789; }
                });
                th.IsBackground = true; th.Priority = ThreadPriority.Normal; th.Start(); hilos.Add(th);
            }
            var sen = AbrirSensores(); var r = new Medida();
            try
            {
                using (var pc = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total"))
                {
                    pc.NextValue(); Thread.Sleep(400);     // el primer valor de un contador de tasa siempre es 0: se descarta
                    double max = 0;
                    int pasos = Math.Max(3, segundos * 2);
                    for (int i = 0; i < pasos; i++)
                    {
                        Thread.Sleep(500); double v = pc.NextValue(); if (v > max) max = v;
                        var s = Leer(sen); if (s != null && s.Cpu.HasValue) { r.Temp = Math.Max(r.Temp ?? 0, s.Cpu.Value); r.Mhz = s.CpuMhz ?? r.Mhz; r.Watts = s.CpuWatts ?? r.Watts; }
                        if (l != null) l("  midiendo… " + v.ToString("0") + " %" + (s == null ? "" : new Medida { Temp = s.Cpu, Mhz = s.CpuMhz, Watts = s.CpuWatts }.Extra()));
                    }
                    r.Pct = max; return r;
                }
            }
            finally { stop = true; foreach (var th in hilos) th.Join(1500); if (sen != null) sen.Dispose(); }
        }

        // Sensores del procesador; null si falta el driver o no cargan (la medición sigue sin ellos)
        static SensorEngine AbrirSensores()
        {
            if (!PawnIo.Ready) return null;
            try { SensorLibs.Init(); var e = new SensorEngine(); e.Open(true); return e; } catch { return null; }
        }
        static SensorSnap Leer(SensorEngine e) { if (e == null) return null; try { return e.Read(); } catch { return null; } }

        // Carga pesada: multiplicaciones y sumas vectoriales con lectura de memoria. En un i7-7700 gasta 79 W; la raíz cuadrada de la medición corta, 46 W.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static double Quemar(Func<bool> seguir)
        {
            int n = System.Numerics.Vector<double>.Count; var b = new double[2048]; for (int i = 0; i < b.Length; i++) b[i] = 1 + i * 1e-6;
            var m = new System.Numerics.Vector<double>(0.9999); var a0 = new System.Numerics.Vector<double>(1e-4); var a1 = a0; var a2 = a0; var a3 = a0; var a4 = a0; var a5 = a0; var a6 = a0; var a7 = a0; int lim = b.Length - 8 * n;
            while (seguir())
                for (int r = 0; r < 200; r++)
                    for (int i = 0; i <= lim; i += 8 * n)
                    {
                        a0 = a0 * m + new System.Numerics.Vector<double>(b, i); a1 = a1 * m + new System.Numerics.Vector<double>(b, i + n); a2 = a2 * m + new System.Numerics.Vector<double>(b, i + 2 * n); a3 = a3 * m + new System.Numerics.Vector<double>(b, i + 3 * n);
                        a4 = a4 * m + new System.Numerics.Vector<double>(b, i + 4 * n); a5 = a5 * m + new System.Numerics.Vector<double>(b, i + 5 * n); a6 = a6 * m + new System.Numerics.Vector<double>(b, i + 6 * n); a7 = a7 * m + new System.Numerics.Vector<double>(b, i + 7 * n);
                    }
            return (a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7)[0];      // se usa el resultado para que el compilador no elimine el cálculo
        }

        int segundosLarga = 180;
        void PruebaLarga(Action<string> l)
        {
            if (!PawnIo.Ready) { Result("Falta el driver de sensores", "Sin leer la temperatura no es seguro cargar el equipo 3 minutos.\n\nInstálalo en Sistema > Temperaturas y pila y vuelve a intentarlo.", false); return; }
            var sen = AbrirSensores(); if (sen == null) { Result("No se pudieron abrir los sensores", "La prueba larga no se hizo.", false); return; }
            bool fin = false; var hilos = new List<Thread>(); detener = false;
            try
            {
                sen.Read(); Thread.Sleep(500); var s = sen.Read();
                if (!s.Cpu.HasValue) { Result("Este equipo no informa la temperatura", "Sin ese dato no es seguro cargarlo 3 minutos. La medición de 5 segundos sí funciona.", false); return; }
                double tope = Math.Min(97, (s.CpuLimit ?? 100) - 3), inicio = s.Cpu.Value, maxT = inicio, maxW = 0; bool calor = false; int seg = 0, sinDato = 0;
                var pct = new List<double>(); var mhz = new List<double>();
                l("Antes de empezar: " + inicio.ToString("0") + " °C. Se detiene sola a los " + tope.ToString("0") + " °C.");
                for (int i = 0; i < Environment.ProcessorCount; i++) { var th = new Thread(delegate () { Quemar(delegate { return !Volatile.Read(ref fin); }); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; th.Start(); hilos.Add(th); }
                UI(delegate { bStop.Enabled = true; });
                using (var pc = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total"))
                {
                    pc.NextValue(); var reloj = Stopwatch.StartNew();
                    while (!detener && reloj.Elapsed.TotalSeconds < segundosLarga)
                    {
                        Thread.Sleep(1000); seg = (int)reloj.Elapsed.TotalSeconds; double v = pc.NextValue(); pct.Add(v); s = Leer(sen);
                        if (s == null || !s.Cpu.HasValue) { if (++sinDato >= 3) { Result("Se perdió la lectura de temperatura", "La prueba se detuvo por seguridad.", false); return; } continue; }
                        sinDato = 0; double t = s.Cpu.Value; maxT = Math.Max(maxT, t); maxW = Math.Max(maxW, s.CpuWatts ?? 0); if (s.CpuMhz.HasValue) mhz.Add(s.CpuMhz.Value);
                        string ex = new Medida { Mhz = s.CpuMhz, Watts = s.CpuWatts }.Extra();
                        if (pct.Count % 10 == 0) l("  " + seg + " s  ·  " + t.ToString("0") + " °C" + ex + "  ·  velocidad " + v.ToString("0") + " %");
                        Brand.Percent(this, Math.Min(99, seg * 100 / segundosLarga));
                        UI(delegate { banner.Busy(t.ToString("0") + " °C", "Prueba en curso: " + seg + " de " + segundosLarga + " s" + ex, "Máxima hasta ahora: " + maxT.ToString("0") + " °C  ·  se detiene sola a los " + tope.ToString("0") + " °C"); });
                        if (t >= tope) { calor = true; break; }
                    }
                }
                Volatile.Write(ref fin, true);
                if (pct.Count < 5) { l("Prueba detenida antes de tener datos."); Result("Prueba detenida", "No alcanzó a medir.", false); return; }
                double antes = pct.Skip(2).Take(10).Average(), final = pct.Skip(Math.Max(0, pct.Count - 20)).Average(); var ps = SystemInformation.PowerStatus;
                bool laptop = ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery && ps.BatteryChargeStatus != BatteryChargeStatus.Unknown;
                ultimaLarga = Diagnosticar(antes, final, maxT, tope + 3, calor, seg, seg < segundosLarga - 2, Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT " + SubProc + " PROCTHROTTLEMAX")), laptop, laptop && ps.PowerLineStatus != PowerLineStatus.Online);
                const string S = "Prueba larga"; datosLarga = new List<Item> { new Item(S, "Duración", seg + " s"), new Item(S, "Temperatura", "de " + inicio.ToString("0") + " a " + maxT.ToString("0") + " °C (máx.)"), new Item(S, "Velocidad", "al inicio " + antes.ToString("0") + " %, al final " + final.ToString("0") + " % de la base") };
                if (mhz.Count > 0) datosLarga.Add(new Item(S, "Frecuencia al final", mhz.Skip(Math.Max(0, mhz.Count - 20)).Average().ToString("0") + " MHz"));
                if (maxW > 0) datosLarga.Add(new Item(S, "Consumo máximo", maxW.ToString("0") + " W"));
                foreach (var it in datosLarga) l(it.Label + ": " + it.Value);
                Result(ultimaLarga.Title, ultimaLarga.Line + (ultimaLarga.Hint != "" ? "\n\n" + ultimaLarga.Hint : ""), ultimaLarga.Kind == 1);
            }
            finally { Volatile.Write(ref fin, true); foreach (var th in hilos) th.Join(1500); sen.Dispose(); Brand.Percent(this, -1); UI(delegate { bStop.Enabled = false; }); }
        }

        // Causa probable. antes / final = % de la velocidad base al inicio y al final. Por encima de 100 es turbo: que baje hasta la base es normal;
        // por debajo de la base (menos de 90 %) algo lo está frenando. limite = temperatura a la que el procesador se protege.
        static Verdict Diagnosticar(double antes, double final, double maxT, double limite, bool calor, int seg, bool incompleta, int planMax, bool laptop, bool enBateria)
        {
            const string Q = "¿Aguanta la carga?"; const string Limpiar = "Revisa polvo, ventilador, disipador y pasta térmica; luego repite la prueba para comparar";
            string t = maxT.ToString("0") + " °C", v = final.ToString("0") + " %"; bool caliente = maxT >= limite - 7, lenta = final < 90;
            if (calor) return new Verdict(3, "Se calienta demasiado", "Llegó a " + t + " en " + seg + " s y la prueba se detuvo", Limpiar, Q, "NO");
            if (lenta && caliente) return new Verdict(3, "Frenado por calor", "Con " + t + " baja al " + v + " de su velocidad base", Limpiar, Q, "NO");
            if (lenta && enBateria) return new Verdict(2, "Limitado en batería", "Se queda en el " + v + " de su velocidad base", "Conecta el cargador y repite la prueba", Q, "NO");
            if (lenta && planMax >= 0 && planMax < 100) return new Verdict(2, "Limitado por el plan", "El plan de energía no deja pasar del " + planMax + " %", "Usa «Plan: Alto rendimiento + estado máximo 100 %»", Q, "NO");
            if (lenta) return new Verdict(2, "Limitado por energía", "Está a " + t + " pero se queda en el " + v + " de su velocidad base", laptop ? "Lo más probable es el cargador: usa «Comparar con otro cargador»" : "Lo más probable es un límite de energía de la placa o la BIOS", Q, "NO");
            if (caliente) return new Verdict(2, "Aguanta, pero muy caliente", "Mantiene la velocidad, pero llega a " + t, Limpiar, Q, "CASI");
            if (incompleta) return new Verdict(0, "Prueba incompleta", "Se detuvo a los " + seg + " s: hasta ahí todo iba bien", "Máxima: " + t, "", "");
            return new Verdict(1, "Aguanta bien", "Máxima de " + t + " y mantiene la velocidad (" + v + " de la base)", antes - final > 15 ? "Empezó al " + antes.ToString("0") + " %: es normal que el turbo baje tras unos segundos" : "", Q, "SÍ");
        }

        void Medir(Action<string> l, string etiqueta)
        {
            l("Cargando los " + Environment.ProcessorCount + " hilos durante 5 s y midiendo con el contador de Windows…");
            var md = MedirTecho(l, 5); double v = md.Pct;
            ultimaMedicion = v; ultimoRotulo = etiqueta; ultimaLarga = null;
            l("Techo alcanzado" + (etiqueta != null ? " (" + etiqueta + ")" : "") + ": " + v.ToString("0") + " % de la velocidad máxima" + md.Extra() + ".");
            if (v < 60 && md.Temp >= 90) l("Estaba a " + md.Temp.Value.ToString("0") + " °C: lo más probable es el calor. Confírmalo con la prueba larga.");
            if (v < 60) l("Es bajo: puede ser un límite de energía del cargador/firmware, el plan de energía, o temperatura. Sigue con «Comparar con otro cargador» si sospechas del cargador.");
            if (v >= 95)
            {
                string plan = Sys.Out("powercfg.exe", "/getactivescheme");
                if (plan.IndexOf("endimiento", StringComparison.OrdinalIgnoreCase) >= 0 && plan.IndexOf("Alto", StringComparison.OrdinalIgnoreCase) < 0)
                    l("Nota: el plan «Máximo rendimiento» ignora el límite del plan de energía, así que esta cifra alta no descarta un límite del cargador/firmware (ese opera por debajo del plan). Si sospechas del cargador, usa igual «Comparar con otro cargador».");
            }
        }

        void Comparar(Action<string> l)
        {
            l("Paso 1 de 2: con el cargador que tiene puesto ahora.");
            var ma = MedirTecho(l, 5); double a = ma.Pct;
            l("Techo con el cargador actual: " + a.ToString("0") + " %" + ma.Extra() + ".");
            bool ok = (bool)Invoke(new Func<bool>(delegate
            {
                return GigaBox.Show(this, "Cambia ahora al otro cargador (o al original) y espera unos segundos a que el equipo lo reconozca.\n\nPulsa Aceptar cuando ya esté conectado.", "Comparar con otro cargador", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK;
            }));
            if (!ok) { l("Cancelado."); return; }
            l("Paso 2 de 2: con el otro cargador.");
            var mb = MedirTecho(l, 5); double b = mb.Pct;
            l("Techo con el otro cargador: " + b.ToString("0") + " %" + mb.Extra() + ".");
            double dif = b - a;
            l("—");
            l("Cargador 1 (el de antes): " + a.ToString("0") + " %    ·    Cargador 2 (el de ahora): " + b.ToString("0") + " %");
            if (Math.Abs(dif) < 12) l("✔ Resultado: casi igual con los dos. El cargador NO parece ser la causa; revisa el plan de energía, los núcleos, el polvo o la pasta térmica.");
            else if (dif > 0) l("⚠ Resultado: con el cargador de ahora el CPU llega " + dif.ToString("0") + " puntos más alto. CONFIRMADO: el cargador anterior limitaba al CPU. Usa siempre un cargador del vataje original (o mayor) de este equipo.");
            else l("⚠ Resultado: con el cargador de ahora el CPU rinde " + (-dif).ToString("0") + " puntos MENOS. Ese cargador nuevo es el que está limitando: vuelve al anterior o usa uno del vataje original.");
            ultimaMedicion = b; ultimoRotulo = "última comparación"; ultimaLarga = null;
        }

        List<Item> State()
        {
            var r = new List<Item>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher("SELECT Name, MaxClockSpeed, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor").Get())
                { r.Add(new Item("CPU", "Modelo", Convert.ToString(m["Name"]).Trim())); r.Add(new Item("CPU", "Velocidad base anunciada", m["MaxClockSpeed"] + " MHz  (el turbo real no siempre lo informa Windows)")); r.Add(new Item("CPU", "Núcleos / hilos", m["NumberOfCores"] + " / " + m["NumberOfLogicalProcessors"])); } } catch { }
            try
            {
                var ps = SystemInformation.PowerStatus;
                r.Add(new Item("Alimentación", "Fuente", ps.PowerLineStatus == PowerLineStatus.Online ? "✔ corriente (cargador)" : "⚠ batería"));
                if (ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery) r.Add(new Item("Alimentación", "Batería", ps.BatteryLifePercent.ToString("0%") + ((ps.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0 ? "  (cargando)" : "")));
            }
            catch { }
            string plan = Sys.Out("powercfg.exe", "/getactivescheme").Trim(); var mm = Regex.Match(plan, @"\((.+)\)"); r.Add(new Item("Plan de energía", "Plan activo", mm.Success ? mm.Groups[1].Value : plan));
            int acMax = Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT " + SubProc + " PROCTHROTTLEMAX"));
            r.Add(new Item("Plan de energía", "Estado máximo (corriente)", acMax < 0 ? "no se pudo leer" : acMax + " %" + (acMax < 100 ? "  ⚠ limita la velocidad" : "  ✔")));
            int acCores = Sys.PowercfgAcPercent(Sys.Out("powercfg.exe", "/q SCHEME_CURRENT " + SubProc + " CPMINCORES"));
            r.Add(new Item("Plan de energía", "Núcleos mínimos (corriente)", acCores < 0 ? "oculto por Windows (usa «Desbloquear núcleos»)" : acCores + " %"));
            if (datosLarga != null) r.InsertRange(0, datosLarga);
            if (ultimaMedicion.HasValue) r.Add(new Item("Última medición", ultimoRotulo ?? "Techo alcanzado", ultimaMedicion.Value.ToString("0") + " % de la velocidad máxima"));
            r.Add(new Item("Qué hacer", "Cargador débil sospechoso", "usa «Comparar con otro cargador» con uno original o del mismo vataje."));
            r.Add(new Item("Qué hacer", "Sin cargador de repuesto", "compara los vatios de la etiqueta del cargador con los que pide la placa o el manual del equipo."));
            return r;
        }

        // ¿El CPU va a toda velocidad? Manda la última medición; sin ella, solo se puede avisar del plan de energía
        Verdict Judge(List<Item> r)
        {
            if (ultimaLarga != null) return ultimaLarga;
            const string Q = "¿Velocidad completa?";
            var plan = r.FirstOrDefault(x => x.Label == "Estado máximo (corriente)"); bool planLimit = plan != null && plan.Value.Contains("⚠");
            var src = r.FirstOrDefault(x => x.Label == "Fuente"); bool bat = src != null && src.Value.Contains("batería");
            string cpu = r.Where(x => x.Label == "Modelo").Select(x => x.Value).FirstOrDefault() ?? "";
            string hint = cpu + (bat ? "  ·  en batería: conecta el cargador para medir" : "");
            if (!ultimaMedicion.HasValue)
            {
                if (planLimit) return new Verdict(2, "Limitada por el plan", "El plan de energía no deja pasar del " + plan.Value.Split(' ')[0] + " %", "Usa «Plan: Alto rendimiento + estado máximo 100 %»", Q, "NO");
                return new Verdict(0, "Sin medir", "Pulsa «Medir el techo real ahora» para saber si algo la limita", hint, "", "");
            }
            double m = ultimaMedicion.Value; string pct = m.ToString("0") + " %";
            if (m < 60) return new Verdict(3, "Limitada", "Con carga solo llega al " + pct + " de su velocidad máxima", planLimit ? "El plan de energía también la limita" : "Sospecha del cargador: usa «Comparar con otro cargador»", Q, "NO");
            if (m < 85 || planLimit) return new Verdict(2, "Algo limitada", "Con carga llega al " + pct + " de su velocidad máxima", planLimit ? "El plan de energía la limita" : hint, Q, "CASI");
            return new Verdict(1, "Sin límite", "Con carga llega al " + pct + " de su velocidad máxima", hint, Q, "SÍ");
        }
    }

    // ============================================================ SIN SUSPENSION
    // Antes esta herramienta solo lanzaba SinSuspension.exe, un vigilante sin ventana que actua unicamente mientras LDPlayer
    // esta abierto: al hacer clic parecia que no pasaba nada. Ahora hay una ventana con estado visible y dos modos:
    //  - manual: mantiene el equipo despierto mientras esta ventana siga abierta (o hasta pulsar «Dejar de mantener despierto»);
    //  - vigilante: arranca/detiene SinSuspension.exe (solo mantiene despierto mientras LDPlayer este abierto).
    class NoSleepForm : ActionForm
    {
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;
        // El estado de ejecucion es POR HILO: un hilo propio lo fija y espera; al liberarlo, lo devuelve a lo normal
        Thread holder; ManualResetEvent release;
        bool Manual { get { return holder != null && holder.IsAlive; } }

        public NoSleepForm() : base("Sin Suspensión", "Pensado para LDPlayer: evita que el equipo se duerma o apague la pantalla mientras esté abierto", 820, 560, 190)
        {
            StateProvider = State;
            var bOn = AddAction("Mantener despierto ahora", delegate (Action<string> l)
            {
                if (Manual) { l("Ya estaba activo."); return; }
                release = new ManualResetEvent(false); var ev = release; var ready = new ManualResetEvent(false);
                holder = new Thread(delegate ()
                {
                    SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED); ready.Set();
                    ev.WaitOne(); SetThreadExecutionState(ES_CONTINUOUS);
                }); holder.IsBackground = true; holder.Start(); ready.WaitOne(3000);
                l("✔ Activo: el equipo no se suspenderá y la pantalla no se apagará mientras esta ventana esté abierta.");
            }, null, true, 230);
            var bOff = AddAction("Dejar de mantener despierto", delegate (Action<string> l)
            {
                if (!Manual) { l("No estaba activo."); return; }
                release.Set(); holder.Join(2000); l("Desactivado: Windows vuelve a suspender según tu plan de energía.");
            }, null, false, 230);
            AddGroup("Vigilante de LDPlayer (automático)");
            var bWOn = AddAction("Iniciar vigilante de LDPlayer", delegate (Action<string> l)
            {
                if (Vigilante.Running()) { l("El vigilante ya está corriendo."); return; }
                try { Vigilante.Start(); } catch (Exception ex) { l("No se pudo iniciar: " + ex.Message); return; }
                for (int i = 0; i < 20 && !Vigilante.Running(); i++) Thread.Sleep(150);
                l(Vigilante.Running() ? "✔ Vigilante iniciado (corre oculto, dentro de la Caja; mantiene despierto solo mientras LDPlayer esté abierto)." : "No se pudo confirmar que el vigilante arrancó.");
            }, null, false, 230);
            var bWOff = AddAction("Detener vigilante de LDPlayer", delegate (Action<string> l)
            {
                if (!Vigilante.Running()) { l("El vigilante no estaba corriendo."); return; }
                Vigilante.Stop(); l(Vigilante.Running() ? "No se pudo detener el vigilante." : "Vigilante detenido.");
            }, null, false, 230);
            var bAuto = AddAction("Arrancar el vigilante con Windows", delegate (Action<string> l)
            {
                // la tarea tiene que apuntar a una Caja fija: si esta es portable (USB), se ofrece instalarla primero
                if (!Installer.IsInstalled)
                {
                    var r = DialogResult.No;
                    Invoke((MethodInvoker)delegate { r = GigaBox.Show(this, "Para que el vigilante arranque con Windows, la Caja tiene que estar instalada en este equipo (si queda en una USB, al sacarla el vigilante ya no arrancaría).\n\n¿Instalar la Caja ahora?", "Instalar la Caja", MessageBoxButtons.YesNo, MessageBoxIcon.Question); });
                    if (r != DialogResult.Yes) { l("No se instaló la Caja: el vigilante no se programó para arrancar con Windows."); return; }
                    try { Installer.Install(); l("✔ Caja instalada en " + Installer.Exe); } catch (Exception ex) { l("No se pudo instalar la Caja: " + ex.Message); return; }
                }
                Vigilante.SetAtLogon(true, l);
                l(Vigilante.AtLogon() ? "✔ El vigilante arrancará solo al iniciar sesión (" + Vigilante.ExePath + ")." : "No se pudo crear la tarea de inicio.");
                // si ya corría desde esta copia portable, se pasa a la instalada
                if (Vigilante.RunningFrom(Application.ExecutablePath) && !Installer.RunningInstalled) Vigilante.StopCaja();
                if (!Vigilante.Running()) { try { Process.Start(new ProcessStartInfo(Vigilante.ExePath, "--vigilante") { UseShellExecute = false, CreateNoWindow = true }); } catch { } }
            }, null, false, 230);
            var bNoAuto = AddAction("No arrancar con Windows", delegate (Action<string> l)
            {
                Vigilante.SetAtLogon(false, l); l(Vigilante.AtLogon() ? "No se pudo quitar la tarea de inicio." : "El vigilante ya no arranca con Windows.");
            }, null, false, 230);
            Current(bOn, delegate { return Manual; }); Current(bOff, delegate { return !Manual; });
            Current(bWOn, delegate { return Vigilante.Running(); }); Current(bWOff, delegate { return !Vigilante.Running(); });
            Current(bAuto, delegate { return Vigilante.AtLogon(); }); Current(bNoAuto, delegate { return !Vigilante.AtLogon(); });
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (Manual) { try { release.Set(); } catch { } }
            base.OnFormClosed(e);
        }

        List<Item> State()
        {
            var r = new List<Item>();
            r.Add(new Item("Qué hace", "Para qué sirve", "mantiene el equipo despierto mientras LDPlayer está abierto (si no, Windows suspende y se cortan las instancias)"));
            r.Add(new Item("Qué hace", "Automático", "«Iniciar vigilante de LDPlayer»: vigila dnplayer.exe y dnmultiplayerex.exe, sin que tengas que hacer nada"));
            r.Add(new Item("Modo manual", "Estado", Manual ? "✔ activo: el equipo no se duerme" : "inactivo"));
            r.Add(new Item("Modo manual", "Dura", "mientras esta ventana esté abierta"));
            bool v = Vigilante.Running(), ld = Process.GetProcessesByName("dnplayer").Length + Process.GetProcessesByName("dnmultiplayerex").Length > 0;
            r.Add(new Item("Vigilante de LDPlayer", "Estado", v ? "✔ corriendo en segundo plano" : "detenido"));
            r.Add(new Item("Vigilante de LDPlayer", "Con Windows", Vigilante.AtLogon() ? "✔ arranca solo al iniciar sesión" : "no arranca solo"));
            r.Add(new Item("Vigilante de LDPlayer", "LDPlayer", ld ? "abierto" : "cerrado"));
            if (v) r.Add(new Item("Vigilante de LDPlayer", "Manteniendo despierto", ld ? "✔ sí" : "no (LDPlayer está cerrado)"));
            return r;
        }
    }

    // ============================================================ HERRAMIENTAS DE WINDOWS (accesos rapidos)
    class QuickToolsForm : ToolBase
    {
        class QT { public string Name, File, Args, Group; public QT(string g, string n, string f, string a) { Group = g; Name = n; File = f; Args = a; } }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, int extra);

        static readonly QT[] Tools = {
            new QT("Administración", "Administrador de dispositivos", "devmgmt.msc", ""), new QT("Administración", "Administración de discos", "diskmgmt.msc", ""),
            new QT("Administración", "Servicios", "services.msc", ""), new QT("Administración", "Visor de eventos", "eventvwr.msc", ""),
            new QT("Administración", "Usuarios y grupos locales", "lusrmgr.msc", ""), new QT("Administración", "Directivas de grupo", "gpedit.msc", ""),
            new QT("Administración", "Programador de tareas", "taskschd.msc", ""), new QT("Administración", "Administración de equipos", "compmgmt.msc", ""),
            new QT("Sistema", "Administrador de tareas", "taskmgr.exe", ""), new QT("Sistema", "Monitor de recursos", "resmon.exe", ""),
            new QT("Sistema", "Información del sistema", "msinfo32.exe", ""), new QT("Sistema", "Configuración del sistema (msconfig)", "msconfig.exe", ""),
            new QT("Sistema", "Propiedades del sistema", "sysdm.cpl", ""), new QT("Sistema", "Editor del Registro", "regedit.exe", ""),
            new QT("Sistema", "Herramienta DirectX (dxdiag)", "dxdiag.exe", ""), new QT("Sistema", "Opciones de energía", "powercfg.cpl", ""),
            new QT("Red y seguridad", "Conexiones de red", "ncpa.cpl", ""), new QT("Red y seguridad", "Firewall avanzado", "wf.msc", ""),
            new QT("Red y seguridad", "Escritorio remoto", "mstsc.exe", ""), new QT("Red y seguridad", "Impresoras", "control.exe", "printers"),
            new QT("Disco", "Optimizar unidades", "dfrgui.exe", ""), new QT("Disco", "Liberador de espacio", "cleanmgr.exe", ""),
            new QT("Disco", "Programas y características", "appwiz.cpl", ""), new QT("Disco", "Windows Defender (Seguridad)", "windowsdefender:", ""),
            new QT("Consola", "Símbolo del sistema (admin)", "cmd.exe", ""), new QT("Consola", "PowerShell (admin)", "powershell.exe", "") };

        Label st;

        public QuickToolsForm() : base("Herramientas de Windows", "Accesos rápidos y acciones de un clic para soporte: pulsa una tarjeta y se abre o se hace al instante", 1180, 720)
        {
            var list = new CardList(Sc) { MinCardWidth = 260, MaxColumns = 4 };     // tarjetas de texto corto: 4 por fila, menos desplazamiento
            string[] glyph = { "", "", "", "", "" };       // por grupo: ajustes, sistema, red, disco, consola
            var groups = Tools.Select(t => t.Group).Distinct().ToList();
            for (int gi = 0; gi < groups.Count; gi++)
            {
                list.Header(groups[gi]);
                foreach (var t in Tools.Where(x => x.Group == groups[gi])) { var tt = t; list.AddAction(t.Name, t.File + (t.Args != "" ? " " + t.Args : ""), glyph[Math.Min(gi, glyph.Length - 1)], delegate { Launch(tt); }); }
            }
            list.Header("Acciones rápidas");
            Action<string, string, string, Action> act = delegate (string n, string s, string g, Action a)
            {
                list.AddAction(n, s, g, delegate { try { a(); } catch (Exception ex) { Say("Error: " + ex.Message); } });
            };
            act("Reiniciar el Explorador", "reinicia el escritorio y la barra", "", delegate { Sys.Out("taskkill.exe", "/f /im explorer.exe"); Process.Start("explorer.exe"); Say("Explorador reiniciado"); });
            act("Mostrar extensiones de archivo", "ver .pdf, .exe… (reinicia el Explorador)", "", delegate { SetAdv("HideFileExt", 0); Say("Extensiones visibles (reinicia el Explorador)"); });
            act("Mostrar archivos ocultos", "ver los archivos y carpetas ocultos", "", delegate { SetAdv("Hidden", 1); Say("Archivos ocultos visibles (reinicia el Explorador)"); });
            act("Apagar la pantalla", "no suspende el equipo", "", delegate { SendMessage((IntPtr)0xFFFF, 0x112, (IntPtr)0xF170, (IntPtr)2); });
            act("Bloquear el equipo", "pide la contraseña al volver", "", delegate { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); });
            act("Silenciar / activar volumen", "alterna el sonido", "", delegate { keybd_event(0xAD, 0, 0, 0); keybd_event(0xAD, 0, 2, 0); });
            act("Vaciar el portapapeles", "borra lo copiado", "", delegate { Clipboard.Clear(); Say("Portapapeles vacío"); });
            act("Apagar en 30 minutos", "programa el apagado", "", delegate { if (Confirm("Se apagará el equipo en 30 minutos.")) { Sys.Out("shutdown.exe", "/s /t 1800"); Say("Apagado programado"); } });
            act("Cancelar apagado programado", "anula el apagado en curso", "", delegate { Sys.Out("shutdown.exe", "/a"); Say("Apagado cancelado"); });
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(24), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            Compose(list, st);
        }

        bool Confirm(string m) { return GigaBox.Show(this, m + " ¿Continuar?", "GigaTech", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes; }
        void Say(string s) { st.Text = s; }

        static void SetAdv(string name, int v)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced")) k.SetValue(name, v, RegistryValueKind.DWord); } catch { }
        }

        void Launch(QT t)
        {
            try { Process.Start(new ProcessStartInfo(t.File, t.Args) { UseShellExecute = true }); Say("Abierto: " + t.Name); }
            catch (Exception ex) { Say("No se pudo abrir " + t.Name + ": " + ex.Message); }
        }
    }

    // ============================================================ NOTAS
    class NotesForm : ToolBase
    {
        TextBox box; string path; System.Windows.Forms.Timer save = new System.Windows.Forms.Timer { Interval = 800 }; Label st;

        public NotesForm() : base("Notas", "Bloc de notas con guardado automático", 560, 520)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GigaTech"); path = Path.Combine(dir, "notas.txt");
            try { Directory.CreateDirectory(dir); } catch { }
            box = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 10f), BorderStyle = BorderStyle.None, AcceptsTab = true, BackColor = Color.FromArgb(255, 252, 225) };
            try { if (File.Exists(path)) box.Text = File.ReadAllText(path, Encoding.UTF8); } catch { }
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(4)), BackColor = Color.FromArgb(255, 252, 225) }; host.Controls.Add(box);
            st = new Label { Dock = DockStyle.Bottom, Height = Sc(24), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Text = path };
            Compose(host, st); box.SelectionStart = box.TextLength;
            box.TextChanged += delegate { save.Stop(); save.Start(); };
            save.Tick += delegate { save.Stop(); try { File.WriteAllText(path, box.Text, Encoding.UTF8); st.Text = "Guardado " + DateTime.Now.ToString("HH:mm:ss") + "  ·  " + path; } catch { } };
            FormClosing += delegate { try { File.WriteAllText(path, box.Text, Encoding.UTF8); } catch { } };
        }
    }
}
