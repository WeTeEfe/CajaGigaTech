using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ CAMBIAR IP: datos y motor (sin ventanas)
    // Configuración IPv4 de un adaptador tal como está guardada en Windows (sirve para restaurarla igual)
    class IpConf
    {
        public bool Dhcp = true;
        public List<string> Ips = new List<string>(), Masks = new List<string>(), Gateways = new List<string>(), Dns = new List<string>();   // Dns vacío = automático
        public static IpConf Fixed(string ip, string mask, string gw, params string[] dns)
        {
            var c = new IpConf { Dhcp = false };
            c.Ips.Add(ip); c.Masks.Add(mask); if (!string.IsNullOrEmpty(gw)) c.Gateways.Add(gw);
            c.Dns.AddRange(dns.Where(d => !string.IsNullOrEmpty(d)));
            return c;
        }
        public string Text()
        {
            if (Dhcp) return "Automático (DHCP)" + (Dns.Count > 0 ? "  ·  DNS " + string.Join(", ", Dns.ToArray()) : "");
            return (Ips.Count > 0 ? Ips[0] : "?") + "  ·  máscara " + (Masks.Count > 0 ? Masks[0] : "?") + "  ·  puerta " + (Gateways.Count > 0 ? Gateways[0] : "ninguna");
        }
    }

    // Lo que se guarda en %ProgramData%\GigaTech\ip.json
    class IpStore
    {
        public Dictionary<string, IpConf> Profiles = new Dictionary<string, IpConf>();
        public List<string> History = new List<string>();               // redes («192.168.18») que esta PC ya usó: se prueban primero
        public IpConf Undo; public string UndoAdapter;                  // configuración anterior al último cambio
        public IpConf Pending; public string PendingAdapter;            // búsqueda a medias (se cerró el programa o se fue la luz)
        static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GigaTech\ip.json"); } }
        public static IpStore Load()
        {
            IpStore s = null;
            try { if (File.Exists(FilePath)) s = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<IpStore>(File.ReadAllText(FilePath)); } catch { }
            if (s == null) s = new IpStore();
            if (s.Profiles == null) s.Profiles = new Dictionary<string, IpConf>();
            if (s.History == null) s.History = new List<string>();
            return s;
        }
        public bool Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(this)); return true; }
            catch { return false; }
        }
        public void Remember(string ip)
        {
            string n = IpCfg.Net24(ip); if (n == null || n.StartsWith("169.254") || n.StartsWith("127.")) return;
            History.Remove(n); History.Insert(0, n); if (History.Count > 12) History.RemoveRange(12, History.Count - 12);
        }
    }

    class FoundRouter
    {
        public string Ip = "", Mac = "", Vendor = "", Title = "", FreeIp = ""; public bool Internet;
    }

    static class IpCfg
    {
        [DllImport("iphlpapi.dll")] static extern int SendARP(int dest, int src, byte[] mac, ref int len);

        static int Raw(string ip) { return BitConverter.ToInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }
        // MAC de quien tiene esa IP en el mismo cable ("" = nadie contesta). src = IP propia desde la que se pregunta
        public static string Arp(string ip, string src)
        {
            try
            {
                var mac = new byte[6]; int len = 6;
                if (SendARP(Raw(ip), src == null ? 0 : Raw(src), mac, ref len) != 0 || len != 6) return "";
                return string.Join(":", mac.Select(b => b.ToString("X2")).ToArray());
            }
            catch { return ""; }
        }

        public static bool ValidIp(string s)
        {
            IPAddress a; if (s == null || s.Split('.').Length != 4 || !IPAddress.TryParse(s, out a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes(); return b[0] != 0 && b[0] != 127 && b[0] < 224;
        }
        public static uint ToU(string ip) { var b = IPAddress.Parse(ip).GetAddressBytes(); return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3]; }
        public static bool ValidMask(string s)
        {
            IPAddress a; if (s == null || s.Split('.').Length != 4 || !IPAddress.TryParse(s, out a)) return false;
            uint m = ToU(s); return m != 0 && m != 0xFFFFFFFFu && (~m & (~m + 1)) == 0;      // unos seguidos y después ceros
        }
        public static bool SameNet(string a, string b, string mask) { return ValidIp(a) && ValidIp(b) && ValidMask(mask) && (ToU(a) & ToU(mask)) == (ToU(b) & ToU(mask)); }
        public static string Net24(string ip) { if (!ValidIp(ip)) return null; var p = ip.Split('.'); return p[0] + "." + p[1] + "." + p[2]; }

        public static List<NetworkInterface> Adapters()
        {
            Func<NetworkInterface, int> rank = delegate (NetworkInterface n)
            {
                bool virt = Regex.IsMatch(n.Name + " " + n.Description, "VMware|VirtualBox|Hyper-V|vEthernet|Virtual|WSL|Npcap|Loopback|Bluetooth|TAP-|VPN", RegexOptions.IgnoreCase);
                return virt ? 2 : NetUtil.Gateway(n) != "" ? 0 : 1;
            };
            return NetUtil.ActiveAdapters().OrderBy(rank).ToList();
        }
        public static NetworkInterface ById(string id) { try { return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == id); } catch { return null; } }
        public static int Index(NetworkInterface n) { return n.GetIPProperties().GetIPv4Properties().Index; }

        public static IpConf Read(NetworkInterface n)
        {
            var c = new IpConf();
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + n.Id))
            {
                if (k == null) throw new InvalidOperationException("Windows no tiene la configuración de este adaptador.");
                c.Dhcp = Convert.ToInt32(k.GetValue("EnableDHCP", 1)) != 0;
                if (!c.Dhcp)
                {
                    var ips = k.GetValue("IPAddress") as string[] ?? new string[0]; var ms = k.GetValue("SubnetMask") as string[] ?? new string[0];
                    for (int i = 0; i < ips.Length && i < ms.Length; i++) if (ValidIp(ips[i])) { c.Ips.Add(ips[i]); c.Masks.Add(ms[i]); }
                    foreach (var g in k.GetValue("DefaultGateway") as string[] ?? new string[0]) if (ValidIp(g)) c.Gateways.Add(g);
                }
                foreach (var d in (Convert.ToString(k.GetValue("NameServer", "")) ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)) if (ValidIp(d)) c.Dns.Add(d);
            }
            return c;
        }

        // Órdenes de netsh que dejan el adaptador con esa configuración (se usa el número de interfaz: sin problemas de tildes)
        public static List<string> Commands(IpConf c, int index)
        {
            var l = new List<string>(); string n = " name=" + index;
            if (c.Dhcp) l.Add("interface ipv4 set address" + n + " source=dhcp");
            else
            {
                l.Add("interface ipv4 set address" + n + " source=static address=" + c.Ips[0] + " mask=" + c.Masks[0] + (c.Gateways.Count > 0 ? " gateway=" + c.Gateways[0] : ""));
                for (int i = 1; i < c.Ips.Count; i++) l.Add("interface ipv4 add address" + n + " address=" + c.Ips[i] + " mask=" + c.Masks[i]);
                for (int i = 1; i < c.Gateways.Count; i++) l.Add("interface ipv4 add address" + n + " gateway=" + c.Gateways[i] + " gwmetric=1");
            }
            if (c.Dns.Count == 0) l.Add("interface ipv4 set dnsservers" + n + " source=dhcp");
            else
            {
                l.Add("interface ipv4 set dnsservers" + n + " source=static address=" + c.Dns[0] + " validate=no");
                for (int i = 1; i < c.Dns.Count; i++) l.Add("interface ipv4 add dnsservers" + n + " address=" + c.Dns[i] + " index=" + (i + 1) + " validate=no");
            }
            return l;
        }

        // Aplica y comprueba leyendo lo que quedó (netsh se queja también cuando «ya estaba así»). Devuelve "" o el error
        public static string Apply(string adapterId, IpConf c)
        {
            var n = ById(adapterId); if (n == null) return "El adaptador ya no está.";
            var sb = new StringBuilder();
            foreach (var cmd in Commands(c, Index(n))) sb.Append(Sys.Out("netsh.exe", cmd));
            Thread.Sleep(600);
            try
            {
                var now = Read(ById(adapterId));
                if (now.Dhcp != c.Dhcp || (!c.Dhcp && (now.Ips.Count == 0 || now.Ips[0] != c.Ips[0]))) return sb.ToString().Trim().Length > 0 ? sb.ToString().Trim() : "Windows no aceptó el cambio.";
            }
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        // IPv4 en uso ahora mismo ("" si no hay o es 169.254). duplicate = Windows detectó otro equipo con la misma
        public static string LiveIp(string adapterId, out bool duplicate)
        {
            duplicate = false;
            var n = ById(adapterId); if (n == null) return "";
            string ip = "";
            foreach (var u in n.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                try { if (u.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Duplicate) duplicate = true; } catch { }
                string s = u.Address.ToString(); if (ip == "" && !s.StartsWith("169.254.")) ip = s;
            }
            return ip;
        }

        public static bool GatewayAnswers(string gw, string src, int seconds)
        {
            if (!ValidIp(gw)) return false;
            var end = DateTime.Now.AddSeconds(seconds);
            do
            {
                Sys.Out("netsh.exe", "interface ip delete arpcache", 10000);
                if (Arp(gw, src) != "" || NetUtil.PingMs(gw, 800) >= 0) return true;
                Thread.Sleep(800);
            } while (DateTime.Now < end);
            return false;
        }

        // ¿Hay salida a internet DESDE esa IP? (se amarra la conexión a ella para no salir por otro adaptador)
        public static bool Internet(string localIp)
        {
            foreach (var host in new[] { "1.1.1.1", "8.8.8.8" })
                try
                {
                    using (var t = new TcpClient(new IPEndPoint(IPAddress.Parse(localIp), 0)))
                    {
                        var r = t.BeginConnect(IPAddress.Parse(host), 443, null, null);
                        if (r.AsyncWaitHandle.WaitOne(2500) && t.Connected) return true;
                    }
                }
                catch { }
            return false;
        }

        // IP que nadie contesta en la red de «net» (a.b.c). Orden: 200-250, 50-99 y el resto (los routers suelen repartir desde 100)
        public static string FreeIp(string net, string src, HashSet<string> skip, Func<bool> cancel)
        {
            var order = Enumerable.Range(200, 51).Concat(Enumerable.Range(50, 50)).Concat(Enumerable.Range(2, 48)).Concat(Enumerable.Range(100, 100));
            var all = order.Select(i => net + "." + i).Where(ip => !skip.Contains(ip) && ip != src).ToList();
            DevId.Boost();
            for (int i = 0; i < all.Count; i += 24)
            {
                if (cancel != null && cancel()) return "";
                var block = all.Skip(i).Take(24).ToArray(); var used = new bool[block.Length];
                Parallel.For(0, block.Length, new ParallelOptions { MaxDegreeOfParallelism = 24 }, delegate (int j) { used[j] = Arp(block[j], src) != "" || NetUtil.PingMs(block[j], 600) >= 0; });
                for (int j = 0; j < block.Length; j++) if (!used[j]) return block[j];
            }
            return "";
        }

        // Último conflicto de IP anotado por Windows (eventos Tcpip 4198/4199 de los últimos 7 días): { IP, MAC del otro, cuándo }
        public static string[] LastConflict()
        {
            try
            {
                var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Tcpip'] and (EventID=4198 or EventID=4199) and TimeCreated[timediff(@SystemTime) <= 604800000]]]") { ReverseDirection = true };
                using (var r = new EventLogReader(q))
                using (var e = r.ReadEvent())
                {
                    if (e == null) return null;
                    string all = string.Join(" ", e.Properties.Select(p => Convert.ToString(p.Value)).ToArray());
                    var ip = Regex.Match(all, @"\b\d{1,3}(\.\d{1,3}){3}\b"); var mac = Regex.Match(all, @"\b[0-9A-Fa-f]{2}([-:][0-9A-Fa-f]{2}){5}\b");
                    if (!ip.Success) return null;
                    return new[] { ip.Value, mac.Success ? mac.Value.Replace('-', ':').ToUpperInvariant() : "", e.TimeCreated.HasValue ? e.TimeCreated.Value.ToString("dd/MM HH:mm") : "" };
                }
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ BUSCAR ROUTER
        // Redes de fábrica más comunes (se prueban después de las que esta PC ya usó)
        public static readonly string[] Common = { "192.168.1", "192.168.0", "192.168.100", "192.168.18", "192.168.8", "192.168.3", "192.168.88", "192.168.50", "192.168.31", "192.168.10", "192.168.2", "192.168.254", "10.0.0", "10.1.1" };
        const int Me = 237;      // último número de la IP provisional con la que se pregunta

        // Pone a la vez todas las IP provisionales de la tanda (la 1.ª reemplaza lo que hubiera) con un solo netsh
        static void SetTemp(int index, List<string> ips, string mask)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < ips.Count; i++)
                sb.AppendLine("interface ipv4 " + (i == 0 ? "set address name=" + index + " source=static" : "add address name=" + index) + " address=" + ips[i] + " mask=" + mask);
            string f = Path.Combine(Path.GetTempPath(), "gt_ip_" + Process.GetCurrentProcess().Id + ".txt");
            File.WriteAllText(f, sb.ToString(), Encoding.ASCII);
            try { Sys.Out("netsh.exe", "-f \"" + f + "\"", 120000); }
            finally { try { File.Delete(f); } catch { } }
            // sin la IP provisional puesta no se puede preguntar: mejor decirlo que terminar con «no hay router»
            var now = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(a => a.Supports(NetworkInterfaceComponent.IPv4) && Index(a) == index);
            var conf = now == null ? null : Read(now);
            if (conf == null || conf.Dhcp || !conf.Ips.Contains(ips[0])) throw new InvalidOperationException("Windows no aceptó la IP provisional (" + ips[0] + "). No se pudo buscar.");
            Thread.Sleep(3500);      // Windows tarda unos segundos en dar por buena una IP nueva
            Sys.Out("netsh.exe", "interface ip delete arpcache", 10000);
        }

        // targets: { IP a preguntar, IP propia desde la que se pregunta }
        static void Probe(List<string[]> targets, List<FoundRouter> found, Func<bool> cancel)
        {
            DevId.Boost();
            Parallel.ForEach(targets, new ParallelOptions { MaxDegreeOfParallelism = 64 }, delegate (string[] t, ParallelLoopState s)
            {
                if (cancel()) { s.Stop(); return; }
                string mac = Arp(t[0], t[1]); if (mac == "") return;
                lock (found) if (!found.Any(f => f.Ip == t[0])) found.Add(new FoundRouter { Ip = t[0], Mac = mac, Vendor = DevId.Vendor(mac) });
            });
        }

        // Cambia la configuración del adaptador mientras busca: quien llama DEBE restaurarla después (pase lo que pase)
        public static List<FoundRouter> FindRouters(string adapterId, List<string> history, List<string> knownGateways, Func<bool> cancel, Action<int, string> progress)
        {
            var n = ById(adapterId); if (n == null) return new List<FoundRouter>();
            int index = Index(n);
            var found = new List<FoundRouter>();
            var own = new HashSet<string>(NetworkInterface.GetAllNetworkInterfaces().SelectMany(a => a.GetIPProperties().UnicastAddresses).Select(u => u.Address.ToString()));

            // 1.ª pasada: las redes que esta PC ya usó + las comunes
            var first = history.Concat(knownGateways.Select(g => Net24(g)).Where(x => x != null)).Concat(Common).Distinct().ToList();
            progress(5, "Probando las " + first.Count + " redes más comunes…");
            SetTemp(index, first.Select(x => x + "." + Me).ToList(), "255.255.255.0");
            var targets = new List<string[]>();
            foreach (var x in first)
            {
                foreach (var h in new[] { 1, 254 }) targets.Add(new[] { x + "." + h, x + "." + Me });
                foreach (var g in knownGateways) if (Net24(g) == x && !g.EndsWith(".1") && !g.EndsWith(".254")) targets.Add(new[] { g, x + "." + Me });
            }
            Probe(targets, found, cancel);

            // 2.ª pasada: todo 192.168.x
            var rest = Enumerable.Range(0, 256).Select(i => "192.168." + i).Where(x => !first.Contains(x)).ToList();
            for (int i = 0; i < rest.Count && found.Count == 0 && !cancel(); i += 32)
            {
                var block = rest.Skip(i).Take(32).ToList();
                progress(15 + i * 55 / rest.Count, "Probando " + block[0] + ".x a " + block[block.Count - 1] + ".x…");
                SetTemp(index, block.Select(x => x + "." + Me).ToList(), "255.255.255.0");
                Probe(block.SelectMany(x => new[] { new[] { x + ".1", x + "." + Me }, new[] { x + ".254", x + "." + Me } }).ToList(), found, cancel);
            }

            // 3.ª pasada: 172.16 a 172.31 (una IP provisional por bloque, con máscara /16)
            for (int b = 16; b <= 31 && found.Count == 0 && !cancel(); b++)
            {
                progress(70 + (b - 16), "Probando 172." + b + ".x.x…");
                string src = "172." + b + ".0." + Me;
                SetTemp(index, new List<string> { src }, "255.255.0.0");
                Probe(Enumerable.Range(0, 256).SelectMany(c => new[] { new[] { "172." + b + "." + c + ".1", src }, new[] { "172." + b + "." + c + ".254", src } }).ToList(), found, cancel);
            }

            // un mismo aparato puede contestar en .1 y .254: una sola vez por MAC. Las IP de esta PC no cuentan
            var list = found.Where(f => !own.Contains(f.Ip)).GroupBy(f => f.Mac).Select(g => g.OrderBy(f => f.Ip.EndsWith(".1") ? 0 : 1).First()).Take(6).ToList();

            // cuál da internet: se configura de verdad con cada uno
            for (int i = 0; i < list.Count && !cancel(); i++)
            {
                var r = list[i]; string net = Net24(r.Ip);
                progress(88 + i * 11 / list.Count, "Comprobando " + r.Ip + ": ¿da internet?");
                SetTemp(index, new List<string> { net + "." + Me }, "255.255.255.0");
                r.FreeIp = FreeIp(net, net + "." + Me, new HashSet<string> { r.Ip, net + "." + Me }, cancel);
                if (r.FreeIp == "") continue;
                Apply(adapterId, IpConf.Fixed(r.FreeIp, "255.255.255.0", r.Ip, "1.1.1.1", "8.8.8.8"));
                Thread.Sleep(3500);
                r.Internet = Internet(r.FreeIp);
                r.Title = DevId.HttpTitle(r.Ip, 80);
            }
            return list.OrderByDescending(r => r.Internet).ToList();
        }
    }

    // ============================================================ CAMBIAR IP: ventana
    class IpForm : ToolBase
    {
        ComboBox cAd, cProf; TextBox tIp, tMask, tGw, tD1, tD2; SummaryStrip strip; CardList list; PBar bar; Label st;
        Button bApply, bFree, bWho, bAuto, bFind, bUndo, bSave, bDel;
        List<NetworkInterface> ads = new List<NetworkInterface>(); IpStore store = IpStore.Load();
        bool busy, searching, loading, closeWhenDone; volatile bool cancel;

        public IpForm() : base("Cambiar IP", "IP fija o automática, IP libre, conflictos y búsqueda del router cuando no hay DHCP", 1100, 700)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(56) };
            top.Controls.Add(new Label { Text = "Adaptador", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(6)) });
            cAd = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(14), Sc(22)), Width = Sc(560), DropDownWidth = Sc(760) };
            var bRef = Btn("Actualizar", false, 100); bRef.Location = new Point(Sc(582), Sc(19));
            top.Controls.Add(cAd); top.Controls.Add(bRef);
            strip = new SummaryStrip(Sc);
            bar = new PBar(Sc) { Visible = false };

            var left = new Panel { Dock = DockStyle.Left, Width = Sc(400), AutoScroll = true };
            int y = Sc(8);
            Action<string> head = delegate (string t)
            {
                left.Controls.Add(new Label { Text = t, AutoSize = true, ForeColor = Brand.Green, Font = Brand.Sub(10f), Location = new Point(Sc(14), y) }); y += Sc(28);
            };
            Func<string, TextBox> field = delegate (string t)
            {
                left.Controls.Add(new Label { Text = t, AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(9f), Location = new Point(Sc(14), y + Sc(4)) });
                var b = new TextBox { Location = new Point(Sc(140), y), Width = Sc(230), Font = Brand.Body(10f) }; left.Controls.Add(b); y += Sc(32); return b;
            };
            head("IP fija");
            tIp = field("Dirección IP"); tMask = field("Máscara"); tGw = field("Puerta de enlace"); tD1 = field("DNS principal"); tD2 = field("DNS secundario");
            bFree = Btn("Buscar IP libre", false, 173); bFree.Location = new Point(Sc(14), y + Sc(4));
            bWho = Btn("¿Quién usa esta IP?", false, 175); bWho.Location = new Point(Sc(195), y + Sc(4)); y += Sc(42);
            bApply = Btn("Aplicar IP fija", true, 356); bApply.Location = new Point(Sc(14), y); y += Sc(46);
            head("Perfiles guardados");
            cProf = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Location = new Point(Sc(14), y + Sc(2)), Width = Sc(180) };
            bSave = Btn("Guardar", false, 85); bSave.Location = new Point(Sc(200), y); bDel = Btn("Borrar", false, 85); bDel.Location = new Point(Sc(285), y);
            left.Controls.AddRange(new Control[] { bFree, bWho, bApply, cProf, bSave, bDel });

            list = new CardList(Sc) { MinCardWidth = 320 };

            var foot = new Panel { Dock = DockStyle.Bottom, Height = Sc(78) };
            bAuto = Btn("Volver a automático (DHCP)", true, 220); bFind = Btn("Buscar router", false, 150); bUndo = Btn("Deshacer último cambio", false, 190);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(52)) };
            foot.Controls.AddRange(new Control[] { bAuto, bFind, bUndo, st });
            bAuto.Location = new Point(Sc(14), Sc(10)); bFind.Location = new Point(Sc(242), Sc(10)); bUndo.Location = new Point(Sc(400), Sc(10));
            foot.Resize += delegate { st.Width = Math.Max(Sc(60), foot.ClientSize.Width - Sc(28)); };
            Compose(list, left, foot, bar, strip, top);

            cAd.SelectedIndexChanged += delegate { if (!loading) ShowCurrent(); };
            bRef.Click += delegate { if (!busy) LoadAdapters(); };
            bFree.Click += delegate { Free(); };
            bWho.Click += delegate { Who(); };
            bApply.Click += delegate { ApplyFixed(); };
            bAuto.Click += delegate { Auto(); };
            bFind.Click += delegate { if (searching) { cancel = true; bFind.Enabled = false; st.Text = "Deteniendo y restaurando…"; } else Find(); };
            bUndo.Click += delegate { Undo(); };
            bSave.Click += delegate { SaveProfile(); };
            bDel.Click += delegate { if (store.Profiles.Remove(cProf.Text.Trim())) { store.Save(); FillProfiles(""); st.Text = "Perfil borrado"; } };
            cProf.SelectedIndexChanged += delegate { IpConf c; if (store.Profiles.TryGetValue(cProf.Text, out c)) { Fill(c); st.Text = "Perfil cargado: revisa y pulsa «Aplicar IP fija»"; } };
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (!busy) return;
                // cerrar a medias dejaría la PC con una IP provisional: primero se restaura
                e.Cancel = true; cancel = true; closeWhenDone = true; st.Text = "Terminando antes de cerrar…";
            };
            Shown += delegate { LoadAdapters(); FillProfiles(""); Note(); CheckPending(); };
        }

        // ------------------------------------------------------------ mostrar
        NetworkInterface Sel() { return cAd.SelectedIndex < 0 || cAd.SelectedIndex >= ads.Count ? null : ads[cAd.SelectedIndex]; }

        void LoadAdapters()
        {
            string keep = Sel() == null ? null : Sel().Id;
            loading = true;
            ads = IpCfg.Adapters(); cAd.Items.Clear();
            foreach (var a in ads) cAd.Items.Add(a.Name + "  —  " + NetUtil.Ipv4(a) + "  (" + a.Description + ")");
            int i = ads.FindIndex(a => a.Id == keep);
            if (ads.Count > 0) cAd.SelectedIndex = i < 0 ? 0 : i;
            loading = false;
            ShowCurrent();
        }

        void ShowCurrent()
        {
            var n = Sel();
            if (n == null) { strip.Set("—", "no hay adaptadores conectados", "conecta el cable o el Wi-Fi y pulsa «Actualizar»", Brand.Muted); return; }
            try
            {
                var p = n.GetIPProperties(); var conf = IpCfg.Read(n);
                var u = p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
                string ip = u == null ? "" : u.Address.ToString(), mask = u == null || u.IPv4Mask == null ? "255.255.255.0" : u.IPv4Mask.ToString(), gw = NetUtil.Gateway(n);
                var dns = p.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()).ToArray();
                bool apipa = ip.StartsWith("169.254.");
                string mac = string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")).ToArray());
                string hint = "máscara " + mask + "  ·  puerta " + (gw == "" ? "ninguna" : gw) + "  ·  DNS " + (dns.Length == 0 ? "ninguno" : string.Join(", ", dns)) + "  ·  MAC " + mac;
                string text = apipa ? "sin IP: nadie repartió una (DHCP no responde). Prueba «Buscar router»" : conf.Dhcp ? "automática (DHCP)" : "fija (puesta a mano)";
                Color col = apipa ? Color.FromArgb(206, 120, 0) : Brand.Green;
                var cf = IpCfg.LastConflict();
                if (cf != null && cf[0] == ip)
                {
                    string v = cf[1] == "" ? "" : DevId.Vendor(cf[1]);
                    text = "CONFLICTO (" + cf[2] + "): otro equipo usa esta IP" + (cf[1] == "" ? "" : "  ·  " + cf[1] + (v == "" ? "" : " " + v));
                    col = Color.FromArgb(190, 36, 30);
                }
                strip.Set(ip == "" ? "—" : ip, text, hint, col);
                // los campos quedan con lo que hay ahora: solo se cambia el número que haga falta
                tIp.Text = apipa ? "" : ip; tMask.Text = apipa ? "255.255.255.0" : mask; tGw.Text = gw;
                tD1.Text = dns.Length > 0 ? dns[0] : ""; tD2.Text = dns.Length > 1 ? dns[1] : "";
                if (!apipa) store.Remember(ip);
                bUndo.Enabled = !busy && store.Undo != null && IpCfg.ById(store.UndoAdapter) != null;
            }
            catch (Exception ex) { strip.Set("—", "no se pudo leer el adaptador", ex.Message, Brand.Muted); }
        }

        void Note()
        {
            list.Clear(); list.Header("Si te quedaste sin red");
            list.Note("1. «Volver a automático» pide una IP al router.\n2. Si no responde, «Buscar router» averigua en qué red está\n    y te deja entrar a su página para reactivar el DHCP.");
            list.Header("Para que no se repita");
            list.Note("Reserva las IP en el router, o deja las fijas fuera\ndel rango que reparte (p. ej. fijas .2 a .99).");
        }

        void Fill(IpConf c)
        {
            if (c.Dhcp || c.Ips.Count == 0) return;
            tIp.Text = c.Ips[0]; tMask.Text = c.Masks[0]; tGw.Text = c.Gateways.Count > 0 ? c.Gateways[0] : "";
            tD1.Text = c.Dns.Count > 0 ? c.Dns[0] : ""; tD2.Text = c.Dns.Count > 1 ? c.Dns[1] : "";
        }
        void FillProfiles(string select)
        {
            cProf.Items.Clear(); foreach (var k in store.Profiles.Keys.OrderBy(x => x)) cProf.Items.Add(k);
            cProf.Text = select;
        }

        // Lee los campos. error = por qué no sirven
        IpConf FromFields(out string error)
        {
            string ip = tIp.Text.Trim(), mask = tMask.Text.Trim(), gw = tGw.Text.Trim(), d1 = tD1.Text.Trim(), d2 = tD2.Text.Trim();
            error = null;
            if (!IpCfg.ValidIp(ip)) error = "Escribe una dirección IP válida (ej. 192.168.1.50)";
            else if (!IpCfg.ValidMask(mask)) error = "Escribe una máscara válida (normalmente 255.255.255.0)";
            else if (gw != "" && !IpCfg.ValidIp(gw)) error = "La puerta de enlace no es válida";
            else if (gw != "" && !IpCfg.SameNet(ip, gw, mask)) error = "La puerta de enlace no está en la misma red que la IP";
            else if (gw == ip) error = "La IP no puede ser la misma que la puerta de enlace";
            else if ((IpCfg.ToU(ip) & ~IpCfg.ToU(mask)) == 0 || (IpCfg.ToU(ip) | IpCfg.ToU(mask)) == 0xFFFFFFFFu) error = "Esa IP está reservada por la red: usa otra";
            else if ((d1 != "" && !IpCfg.ValidIp(d1)) || (d2 != "" && !IpCfg.ValidIp(d2))) error = "Revisa los DNS";
            if (error != null) return null;
            if (d1 == "") { d1 = d2 != "" ? d2 : (gw != "" ? gw : "1.1.1.1"); d2 = ""; }      // sin DNS no se navega
            return IpConf.Fixed(ip, mask, gw, d1, d2 == d1 ? "" : d2);
        }

        // ------------------------------------------------------------ trabajo en segundo plano
        void Run(string status, Action work)
        {
            busy = true; cancel = false; st.Text = status; Enable(false);
            var th = Brand.Work(this, delegate ()
            {
                try { work(); }
                catch (Exception ex) { Brand.Done(this, "No se pudo completar", ex.Message, false); }
                UI(delegate
                {
                    busy = false; searching = false; bar.Visible = false; bar.Active = false; bFind.Text = "Buscar router"; Enable(true); LoadAdapters();
                    if (closeWhenDone) Close();
                });
            });
            th.IsBackground = true; th.Start();
        }
        void Enable(bool on)
        {
            foreach (var b in new[] { bApply, bFree, bWho, bAuto, bFind, bUndo, bSave, bDel }) b.Enabled = on;
            cAd.Enabled = on;
        }
        void Status(string s) { UI(delegate { st.Text = s; }); }

        // Cambia y comprueba. Si antes había red y con lo nuevo no, vuelve solo a lo anterior
        void Change(string adapterId, IpConf next, string what)
        {
            var n = IpCfg.ById(adapterId); if (n == null) { st.Text = "El adaptador ya no está"; return; }
            IpConf old = IpCfg.Read(n); string oldGw = NetUtil.Gateway(n);
            bool dupOld; string oldIp = IpCfg.LiveIp(adapterId, out dupOld);
            store.Undo = old; store.UndoAdapter = adapterId; store.Remember(oldIp); store.Save();
            Run("Aplicando…", delegate
            {
                bool worked = oldIp != "" && IpCfg.GatewayAnswers(oldGw, oldIp, 3);
                string err = IpCfg.Apply(adapterId, next);
                if (err != "") { IpCfg.Apply(adapterId, old); Brand.Done(this, "No se pudo cambiar la IP", err, false); return; }
                if (next.Dhcp)
                {
                    Status("Pidiendo una IP al router…");
                    var a = IpCfg.ById(adapterId); if (a != null) Sys.Run("ipconfig.exe", "/renew \"" + a.Name + "\"", null, 30000, false);
                }
                Status("Comprobando la conexión…");
                bool dup = false; string ip = "";
                var end = DateTime.Now.AddSeconds(12);
                do { Thread.Sleep(1500); ip = IpCfg.LiveIp(adapterId, out dup); } while (ip == "" && !dup && DateTime.Now < end);
                var now = IpCfg.ById(adapterId);
                string gw = !next.Dhcp ? (next.Gateways.Count > 0 ? next.Gateways[0] : "") : (now == null ? "" : NetUtil.Gateway(now));
                bool ok = ip != "" && !dup && (gw == "" ? !next.Dhcp : IpCfg.GatewayAnswers(gw, ip, 8));
                string problem = dup ? "Otro equipo ya está usando esa IP." : ip == "" ? "Nadie entregó una IP: el router no tiene el DHCP activo o no responde." : "La puerta de enlace " + gw + " no responde.";
                if (ok) { Sys.Out("ipconfig.exe", "/flushdns"); Brand.Done(this, what, "Ahora: " + ip + (gw == "" ? "  ·  sin puerta de enlace" : "  ·  puerta " + gw + " responde") + ".", true); }
                else if (worked || dup)
                {
                    Status("No funcionó: volviendo a lo anterior…");
                    string back = IpCfg.Apply(adapterId, old);
                    Brand.Done(this, "No funcionó: se restauró lo anterior", problem + (back == "" ? "\nQuedó como estaba antes: " + old.Text() : "\nNo se pudo restaurar: " + back), false);
                }
                else Brand.Done(this, "Cambiado, pero sin conexión", problem + "\nAntes tampoco había red, así que se dejó lo nuevo. Prueba «Buscar router».", false);
                Status(ok ? "Listo" : problem);
            });
        }

        void ApplyFixed()
        {
            var n = Sel(); if (n == null) return;
            string error; var c = FromFields(out error); if (c == null) { st.Text = error; return; }
            // si esa IP ya contesta en esta red, se avisa antes de pisarla
            bool dup; string cur = IpCfg.LiveIp(n.Id, out dup), other = "";
            if (cur != "" && c.Ips[0] != cur && IpCfg.SameNet(cur, c.Ips[0], c.Masks[0])) other = IpCfg.Arp(c.Ips[0], cur);
            string warn = other == "" ? "" : "\n\n¡OJO! Esa IP ya la usa otro equipo: " + other + " " + DevId.Vendor(other) + ". Habrá conflicto.";
            if (GigaBox.Show(this, "Se pondrá IP fija en «" + n.Name + "»\n\n" + c.Text() + warn + "\n\nLa conexión se corta unos segundos. Si ahora hay red y con el cambio no, se restaura solo.", "Aplicar IP fija",
                MessageBoxButtons.YesNo, other == "" ? MessageBoxIcon.Question : MessageBoxIcon.Warning, other == "" ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Change(n.Id, c, "IP fija aplicada");
        }

        void Auto()
        {
            var n = Sel(); if (n == null) return;
            if (GigaBox.Show(this, "«" + n.Name + "» volverá a automático\n\nEl router entregará la IP y el DNS. La conexión se corta unos segundos; si ahora hay red y el router no responde, se restaura solo.", "Volver a automático", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Change(n.Id, new IpConf(), "IP automática activada");
        }

        void Undo()
        {
            var n = store.Undo == null ? null : IpCfg.ById(store.UndoAdapter); if (n == null) { st.Text = "No hay ningún cambio que deshacer"; return; }
            var c = store.Undo;
            if (GigaBox.Show(this, "Volver a la configuración anterior de «" + n.Name + "»\n\n" + c.Text(), "Deshacer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Change(n.Id, c, "Configuración anterior restaurada");
        }

        void Free()
        {
            var n = Sel(); if (n == null) return;
            bool dup; string cur = IpCfg.LiveIp(n.Id, out dup), gw = NetUtil.Gateway(n);
            if (cur == "") { st.Text = "Sin IP en esta red no se puede preguntar quién está: usa «Buscar router»"; return; }
            Run("Buscando una IP libre en " + IpCfg.Net24(cur) + ".x…", delegate
            {
                string free = IpCfg.FreeIp(IpCfg.Net24(cur), cur, new HashSet<string> { gw }, delegate { return cancel; });
                // LoadAdapters (al terminar) rellena los campos con la IP actual: la libre se escribe después
                UI(delegate
                {
                    BeginInvoke((Action)delegate
                    {
                        if (free == "") { st.Text = "No encontré ninguna IP libre"; return; }
                        tIp.Text = free; st.Text = free + " no contesta nadie. Ojo: un equipo apagado también parece libre. Pulsa «Aplicar IP fija» para usarla.";
                    });
                });
            });
        }

        void Who()
        {
            var n = Sel(); if (n == null) return;
            string ip = tIp.Text.Trim(); if (!IpCfg.ValidIp(ip)) { st.Text = "Escribe la IP que quieres revisar"; return; }
            bool dup; string cur = IpCfg.LiveIp(n.Id, out dup);
            if (ip == cur)
            {
                var cf = IpCfg.LastConflict();
                if (cf != null && cf[0] == ip) GigaBox.Show(this, "Hubo un conflicto con tu IP (" + cf[2] + ")\n\nEl otro equipo: " + (cf[1] == "" ? "sin MAC anotada" : cf[1] + "  " + DevId.Vendor(cf[1])), "¿Quién usa esta IP?");
                else GigaBox.Show(this, "Es la IP de esta PC\n\nWindows no tiene anotado ningún conflicto con ella en los últimos 7 días.", "¿Quién usa esta IP?");
                return;
            }
            Run("Preguntando quién usa " + ip + "…", delegate
            {
                string mac = cur == "" ? "" : IpCfg.Arp(ip, cur); bool ping = NetUtil.PingMs(ip, 1200) >= 0;
                string v = mac == "" ? "" : DevId.Vendor(mac);
                Brand.Done(this, mac != "" || ping ? ip + " está ocupada" : ip + " no contesta",
                    mac != "" ? "MAC " + mac + (v == "" ? "" : "\nFabricante: " + v) + "\nPara saber qué equipo es, usa el «Escáner de LAN»."
                    : ping ? "Responde al ping, pero está en otra red (no se puede leer su MAC desde aquí)." : "Nadie responde: está libre o el equipo está apagado.", true);
                Status("Listo");
            });
        }

        void SaveProfile()
        {
            string name = cProf.Text.Trim(); if (name == "") { st.Text = "Escribe un nombre para el perfil (ej. Oficina)"; cProf.Focus(); return; }
            string error; var c = FromFields(out error); if (c == null) { st.Text = error; return; }
            store.Profiles[name] = c;
            st.Text = store.Save() ? "Perfil «" + name + "» guardado" : "No se pudo guardar el perfil";
            FillProfiles(name);
        }

        // ------------------------------------------------------------ buscar router
        void Find()
        {
            var n = Sel(); if (n == null) return;
            if (GigaBox.Show(this, "Buscar el router por «" + n.Name + "»\n\nSe pondrán IP provisionales para preguntar en cada red, así que la conexión se corta mientras dura (de 1 minuto a varios). Al terminar se restaura lo que tienes ahora.\n\nSi buscas por cable, desconecta antes el Wi-Fi. Si estás conectado por escritorio remoto a esta PC, la sesión se interrumpirá.", "Buscar router", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string id = n.Id; IpConf old; string oldGw = NetUtil.Gateway(n);
            try { old = IpCfg.Read(n); } catch (Exception ex) { st.Text = ex.Message; return; }
            bool dup; store.Remember(IpCfg.LiveIp(id, out dup));
            store.Pending = old; store.PendingAdapter = id;
            if (!store.Save()) { st.Text = "No se pudo guardar el respaldo de la configuración: no se toca la red"; return; }
            var known = new List<string>(old.Gateways); if (IpCfg.ValidIp(oldGw)) known.Add(oldGw);
            known.AddRange(store.Profiles.Values.SelectMany(p => p.Gateways));
            var history = store.History.ToList();
            list.Clear(); bar.Visible = true; bar.Active = true; bar.Set(0, "Preparando…", "");
            searching = true;
            Run("Buscando el router… no desconectes el cable", delegate
            {
                var found = new List<FoundRouter>(); string back = "";
                try { found = IpCfg.FindRouters(id, history, known.Distinct().ToList(), delegate { return cancel; }, delegate (int p, string t) { UI(delegate { bar.Set(p, t, ""); }); }); }
                finally
                {
                    UI(delegate { bar.Set(99, "Restaurando tu configuración…", ""); });
                    back = IpCfg.Apply(id, old);
                    if (back == "") { store.Pending = null; store.PendingAdapter = null; store.Save(); }
                }
                bool stopped = cancel;
                UI(delegate { ShowFound(id, found); st.Text = back != "" ? "No se pudo restaurar: " + back : (stopped ? "Detenido" : "Listo") + "  ·  tu configuración anterior quedó restaurada"; });
                if (back != "") Brand.Done(this, "No se pudo restaurar la configuración", back + "\nAnterior: " + old.Text(), false);
                else if (!stopped) Brand.Done(this, found.Count == 0 ? "No apareció ningún router" : found.Count == 1 ? "Router encontrado: " + found[0].Ip : found.Count + " equipos encontrados",
                    found.Count == 0 ? "Revisa el cable y que el router esté encendido. Si usa una red poco común, mira la etiqueta del equipo y escribe los datos en «IP fija»." : "Pulsa su tarjeta para conectarte con él.", found.Count > 0);
            });
            bFind.Enabled = true; bFind.Text = "Detener";
        }

        void ShowFound(string adapterId, List<FoundRouter> found)
        {
            list.Clear();
            if (found.Count == 0) { Note(); return; }
            list.Header("Encontrados: pulsa uno para conectarte");
            foreach (var f in found)
            {
                var r = f;
                string who = (r.Title != "" ? r.Title : r.Vendor != "" ? r.Vendor : "fabricante desconocido") + "  ·  " + r.Mac;
                var card = list.AddAction(r.Ip, who, "", delegate { Use(adapterId, r); });
                card.SetBadge(r.Internet ? "Da internet" : "Sin internet", r.Internet ? 1 : 2);
            }
        }

        void Use(string adapterId, FoundRouter r)
        {
            if (busy) return;
            if (r.FreeIp == "") { st.Text = "No hay una IP libre comprobada en esa red"; return; }
            var c = IpConf.Fixed(r.FreeIp, "255.255.255.0", r.Ip, r.Internet ? "1.1.1.1" : r.Ip, r.Internet ? "8.8.8.8" : "");
            int pick = GigaBox.Caja(this, "Usar este router", "Conectarse con " + r.Ip,
                "Se pondrá IP fija " + r.FreeIp + " y se abrirá la página del router.\n\nAllí reactiva el DHCP y después pulsa «Volver a automático».",
                null, new[] { "Conectar y abrir", "Solo conectar", "Cancelar" }, 0, 2, false, null);
            if (pick == 2) return;
            tIp.Text = r.FreeIp; tMask.Text = "255.255.255.0"; tGw.Text = r.Ip; tD1.Text = c.Dns[0]; tD2.Text = c.Dns.Count > 1 ? c.Dns[1] : "";
            Change(adapterId, c, "Conectado con el router " + r.Ip);
            if (pick == 0) OpenWhenReady(r.Ip);
        }
        // abre la página cuando termina el cambio (si el cambio no funcionó, no hay nada que abrir)
        void OpenWhenReady(string ip)
        {
            var t = new System.Windows.Forms.Timer { Interval = 500 };
            t.Tick += delegate
            {
                if (busy) return;
                t.Stop(); t.Dispose();
                var n = Sel();
                if (n != null && NetUtil.Gateway(n) == ip) try { Process.Start("http://" + ip); } catch { }
            };
            t.Start();
        }

        // Quedó una búsqueda a medias (se cerró a la fuerza o se apagó): ofrecer volver a lo de antes
        void CheckPending()
        {
            if (store.Pending == null) return;
            var n = IpCfg.ById(store.PendingAdapter);
            if (n == null) return;      // el adaptador no está ahora: se pregunta cuando vuelva
            var c = store.Pending; string id = n.Id;
            if (GigaBox.Show(this, "Quedó una búsqueda sin terminar\n\n«" + n.Name + "» puede tener una IP provisional. ¿Restaurar lo que tenía antes?\n\n" + c.Text(), "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Run("Restaurando…", delegate
                {
                    string err = IpCfg.Apply(id, c);
                    if (err == "") { store.Pending = null; store.PendingAdapter = null; store.Save(); }
                    Brand.Done(this, err == "" ? "Configuración restaurada" : "No se pudo restaurar", err == "" ? c.Text() : err, err == "");
                });
            else { store.Pending = null; store.PendingAdapter = null; store.Save(); }
        }
    }
}
