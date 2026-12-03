using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace CajaGigaTech
{
    static class NetUtil
    {
        // Adaptadores activos con IPv4 (no loopback ni tuneles)
        public static List<NetworkInterface> ActiveAdapters()
        {
            var l = new List<NetworkInterface>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (!n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
                    l.Add(n);
                }
            }
            catch { }
            return l;
        }

        public static string Ipv4(NetworkInterface n)
        {
            var a = n.GetIPProperties().UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
            return a == null ? "" : a.Address.ToString();
        }
        public static string Gateway(NetworkInterface n)
        {
            var g = n.GetIPProperties().GatewayAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
            return g == null ? "" : g.Address.ToString();
        }

        public static long PingMs(string host, int timeout)
        {
            try { using (var p = new Ping()) { var r = p.Send(host, timeout); return r.Status == IPStatus.Success ? r.RoundtripTime : -1; } } catch { return -1; }
        }
    }

    // ============================================================ IDENTIFICAR DISPOSITIVOS DE LA RED
    // Junta pistas de cada equipo para decir qué es: fabricante por MAC (tabla IEEE incluida, assets\oui.gz), MAC privada
    // (teléfonos), puertos abiertos, TTL del ping (sistema operativo), SNMP (modelo exacto de impresoras y equipos de red)
    // y UPnP (el propio equipo dice su nombre y modelo: TVs, routers, cámaras, NAS).
    class LanHost
    {
        public string Ip = "", Name = "", Mac = "", Vendor = "", Note = "";
        public HashSet<int> Ports = new HashSet<int>(); public bool PortsTried; public int Ttl;
        public string UpType = "", UpName = "", UpMaker = "", UpModel = "", SnmpDescr = "", SnmpDev = "", SnmpName = "", Title = "";
        public string Type = "", Glyph = "", Model = ""; public bool Self, Gateway;
    }

    static class DevId
    {
        public static readonly int[] Ports = { 21, 22, 23, 80, 104, 135, 139, 443, 445, 515, 548, 554, 631, 3389, 5000, 5001, 5900, 8000, 8001, 8008, 8009, 8080, 9100, 11112, 34567, 37777, 62078 };
        // El grupo de hilos de .NET arranca con tantos hilos como núcleos y agrega los demás despacio (unos 2 por segundo).
        // Como cada sondeo se queda esperando (ping, ARP), sin esto el barrido de un /24 tarda un minuto en vez de segundos.
        public static void Boost()
        {
            int w, io; ThreadPool.GetMinThreads(out w, out io);
            if (w < 96) ThreadPool.SetMinThreads(96, Math.Max(io, 96));
        }

        public static string PortName(int p)
        {
            switch (p)
            {
                case 21: return "FTP"; case 22: return "SSH"; case 23: return "Telnet"; case 80: return "HTTP"; case 104: case 11112: return "DICOM"; case 135: return "RPC"; case 139: return "NetBIOS"; case 443: return "HTTPS";
                case 445: return "SMB"; case 515: return "LPD"; case 548: return "AFP"; case 554: return "RTSP"; case 631: return "IPP"; case 3389: return "RDP"; case 5000: case 5001: return "NAS";
                case 5900: return "VNC"; case 8000: return "Hik"; case 8001: return "Samsung TV"; case 8008: case 8009: return "Cast"; case 8080: return "HTTP-alt"; case 9100: return "Impresora"; case 34567: return "DVR";
                case 37777: return "Dahua"; case 62078: return "iPhone"; default: return p.ToString();
            }
        }

        // ------------------------------------------------------------ fabricante por MAC
        static Dictionary<int, string> oui; static readonly object ouiLock = new object();
        static void LoadOui()
        {
            lock (ouiLock)
            {
                if (oui != null) return;
                var d = new Dictionary<int, string>(42000);
                try
                {
                    using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.gz"))
                    using (var z = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress))
                    using (var r = new StreamReader(z, Encoding.UTF8))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            int t = line.IndexOf('\t'); if (t != 6) continue;
                            int k; if (int.TryParse(line.Substring(0, 6), System.Globalization.NumberStyles.HexNumber, null, out k)) d[k] = line.Substring(7);
                        }
                    }
                }
                catch { }
                oui = d;
            }
        }
        static byte[] MacBytes(string mac)
        {
            string h = System.Text.RegularExpressions.Regex.Replace(mac ?? "", "[^0-9A-Fa-f]", "");
            if (h.Length != 12) return null;
            var b = new byte[6]; for (int i = 0; i < 6; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16); return b;
        }
        public static string Vendor(string mac)
        {
            var b = MacBytes(mac); if (b == null) return "";
            LoadOui(); string v; return oui.TryGetValue((b[0] << 16) | (b[1] << 8) | b[2], out v) ? v : "";
        }
        // MAC «administrada localmente» (segundo bit del primer byte): la usan Android 10+ e iOS 14+ para ocultar la real
        public static bool PrivateMac(string mac) { var b = MacBytes(mac); return b != null && (b[0] & 2) != 0; }

        // ------------------------------------------------------------ ping con TTL
        public static long Ping(string ip, int timeout, out int ttl)
        {
            ttl = 0;
            try
            {
                using (var p = new System.Net.NetworkInformation.Ping())
                {
                    var r = p.Send(ip, timeout); if (r.Status != IPStatus.Success) return -1;
                    if (r.Options != null) ttl = r.Options.Ttl; return r.RoundtripTime;
                }
            }
            catch { return -1; }
        }
        // TTL de origen típico: 64 (Linux, Android, iOS, macOS, cámaras), 128 (Windows), 255 (equipos de red, impresoras)
        public static int TtlBase(int ttl) { return ttl <= 0 ? 0 : ttl <= 64 ? 64 : ttl <= 128 ? 128 : 255; }

        // ------------------------------------------------------------ puertos (todos a la vez, con un solo plazo)
        public static HashSet<int> OpenPorts(string ip, int timeout)
        {
            var res = new HashSet<int>(); var tries = new List<Tuple<int, TcpClient, IAsyncResult>>();
            foreach (int p in Ports)
            {
                var c = new TcpClient();
                try { tries.Add(Tuple.Create(p, c, c.BeginConnect(ip, p, null, null))); } catch { c.Close(); }
            }
            var end = DateTime.Now.AddMilliseconds(timeout);
            while (DateTime.Now < end && tries.Any(t => !t.Item3.IsCompleted)) Thread.Sleep(20);
            foreach (var t in tries)
            {
                try { if (t.Item3.IsCompleted && t.Item2.Connected) res.Add(t.Item1); } catch { }
                try { t.Item2.Close(); } catch { }
            }
            return res;
        }

        // ------------------------------------------------------------ SNMP v1 (comunidad «public»): sysDescr, sysName, hrDeviceDescr.1
        static readonly byte[][] Oids = {
            new byte[] { 0x2B, 6, 1, 2, 1, 1, 1, 0 },                 // sysDescr.0
            new byte[] { 0x2B, 6, 1, 2, 1, 1, 5, 0 },                 // sysName.0
            new byte[] { 0x2B, 6, 1, 2, 1, 25, 3, 2, 1, 3, 1 } };     // hrDeviceDescr.1 (modelo de la impresora)
        static byte[] Tlv(byte tag, params byte[][] parts)
        {
            int len = parts.Sum(p => p.Length); var b = new List<byte> { tag };
            if (len < 128) b.Add((byte)len); else { b.Add(0x82); b.Add((byte)(len >> 8)); b.Add((byte)len); }
            foreach (var p in parts) b.AddRange(p); return b.ToArray();
        }
        public static string[] Snmp(string ip, int timeout)
        {
            var res = new string[3];
            try
            {
                var binds = Oids.Select(o => Tlv(0x30, Tlv(0x06, o), new byte[] { 0x05, 0 })).ToArray();
                byte[] pdu = Tlv(0xA0, Tlv(0x02, new byte[] { 0x12, 0x34 }), new byte[] { 2, 1, 0 }, new byte[] { 2, 1, 0 }, Tlv(0x30, binds));
                byte[] msg = Tlv(0x30, new byte[] { 2, 1, 0 }, Tlv(0x04, Encoding.ASCII.GetBytes("public")), pdu);
                using (var u = new UdpClient())
                {
                    u.Client.ReceiveTimeout = timeout; u.Send(msg, msg.Length, ip, 161);
                    var ep = new IPEndPoint(IPAddress.Any, 0); byte[] r = u.Receive(ref ep);
                    Walk(r, 0, r.Length, res);
                }
            }
            catch { }
            return res;
        }
        // Recorre el BER buscando pares (OID, OCTET STRING) y guarda el texto del OID que coincide
        static void Walk(byte[] b, int pos, int end, string[] res)
        {
            while (pos < end - 1)
            {
                byte tag = b[pos]; int len = b[pos + 1], hdr = 2;
                if ((len & 0x80) != 0) { int n = len & 0x7F; if (n == 0 || n > 2 || pos + 2 + n > end) return; len = 0; for (int i = 0; i < n; i++) len = (len << 8) | b[pos + 2 + i]; hdr = 2 + n; }
                int start = pos + hdr; if (start + len > end) return;
                if (tag == 0x30 && len > 2 && b[start] == 0x06)
                {
                    int ol = b[start + 1]; int vs = start + 2 + ol;
                    if (vs + 1 < start + len && b[vs] == 0x04 && b[vs + 1] < 0x80)
                    {
                        var oid = new byte[ol]; Array.Copy(b, start + 2, oid, 0, ol);
                        for (int k = 0; k < Oids.Length; k++)
                            if (oid.SequenceEqual(Oids[k])) res[k] = Clean(Encoding.UTF8.GetString(b, vs + 2, Math.Min(b[vs + 1], start + len - vs - 2)));
                    }
                    else if (vs + 3 < start + len && b[vs] == 0x04 && b[vs + 1] == 0x81)
                    {
                        var oid = new byte[ol]; Array.Copy(b, start + 2, oid, 0, ol); int sl = b[vs + 2];
                        for (int k = 0; k < Oids.Length; k++)
                            if (oid.SequenceEqual(Oids[k])) res[k] = Clean(Encoding.UTF8.GetString(b, vs + 3, Math.Min(sl, start + len - vs - 3)));
                    }
                }
                else if (tag == 0x30 || tag == 0xA2) Walk(b, start, start + len, res);
                pos = start + len;
            }
        }
        static string Clean(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", @"[\x00-\x1F]+", " ").Trim(); }

        // ------------------------------------------------------------ UPnP: quién se anuncia y su descripción
        // Devuelve IP → dirección de su descripción XML (escucha unos segundos tras preguntar a todos)
        public static Dictionary<string, string> SsdpAll(IEnumerable<string> localIps, int ms)
        {
            var found = new Dictionary<string, string>(); var socks = new List<UdpClient>();
            byte[] q = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: ssdp:all\r\n\r\n");
            var ep = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
            foreach (string l in localIps)
                try { var u = new UdpClient(new IPEndPoint(IPAddress.Parse(l), 0)); u.Send(q, q.Length, ep); socks.Add(u); } catch { }
            var end = DateTime.Now.AddMilliseconds(ms); bool again = false;
            while (DateTime.Now < end)
            {
                if (!again && DateTime.Now > end.AddMilliseconds(-ms / 2)) { again = true; foreach (var u in socks) try { u.Send(q, q.Length, ep); } catch { } }
                bool any = false;
                foreach (var u in socks)
                    try
                    {
                        while (u.Available > 0)
                        {
                            any = true; var from = new IPEndPoint(IPAddress.Any, 0); string resp = Encoding.ASCII.GetString(u.Receive(ref from));
                            var m = System.Text.RegularExpressions.Regex.Match(resp, @"^LOCATION:\s*(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);
                            string ip = from.Address.ToString();
                            if (m.Success && !found.ContainsKey(ip)) found[ip] = m.Groups[1].Value;
                        }
                    }
                    catch { }
                if (!any) Thread.Sleep(40);
            }
            foreach (var u in socks) try { u.Close(); } catch { }
            return found;
        }
        // { deviceType, friendlyName, manufacturer, modelName } del dispositivo raíz
        public static string[] Describe(string url)
        {
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create(url); rq.Timeout = 2500; rq.ReadWriteTimeout = 2500; rq.Proxy = null;
                string xml; using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) xml = sr.ReadToEnd();
                var d = new XmlDocument(); d.LoadXml(xml);
                var dev = d.SelectSingleNode("//*[local-name()='device']"); if (dev == null) return null;
                Func<string, string> f = delegate (string n) { var x = dev.SelectSingleNode("*[local-name()='" + n + "']"); return x == null ? "" : Clean(x.InnerText); };
                string type = f("deviceType"); var tm = System.Text.RegularExpressions.Regex.Match(type, @":device:([^:]+)");
                return new[] { tm.Success ? tm.Groups[1].Value : type, f("friendlyName"), f("manufacturer"), f("modelName") };
            }
            catch { return null; }
        }

        // Título de la página web del equipo (impresoras, cámaras, DRYSTAR y routers suelen decir ahí su modelo)
        public static string HttpTitle(string ip, int port)
        {
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create("http://" + ip + (port == 80 ? "" : ":" + port) + "/"); rq.Timeout = 1500; rq.ReadWriteTimeout = 1500; rq.Proxy = null; rq.AllowAutoRedirect = true;
                string html;
                using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream()))
                { var buf = new char[32768]; int n = sr.ReadBlock(buf, 0, buf.Length); html = new string(buf, 0, n); }
                var m = System.Text.RegularExpressions.Regex.Match(html, @"<title[^>]*>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
                return m.Success ? Clean(WebUtility.HtmlDecode(m.Groups[1].Value)) : "";
            }
            catch { return ""; }
        }

        // ------------------------------------------------------------ clasificación
        static bool Rx(string s, string pat) { return System.Text.RegularExpressions.Regex.IsMatch(s ?? "", pat, System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
        const string VCam = @"hikvision|dahua|uniview|ezviz|imou|tiandy|hanwha|axis comm|^axis|reolink|xiongmai|provision|vivotek|milesight|uniarch|tvt|jovision|annke|amcrest|foscam|wansview|hdcvi|ipc";
        const string VPrint = @"epson|canon|brother|^hp$|hewlett|xerox|lexmark|kyocera|ricoh|konica|sharp|zebra|pantum|^oki|toshiba tec|sindoh|evolis|fargo|hid global|datacard|entrust|magicard|ultra electronics|^matica|dai nippon|^dnp|hiti|tsc auto|^tsc$|^sato$|bixolon|citizen|intermec|honeywell";
        const string VRouter = @"tp-link|mikrotik|ubiquiti|cisco|tenda|mercusys|d-link|netgear|fiberhome|sagemcom|arris|technicolor|askey|aruba|ruijie|cambium|commscope|linksys|totolink|cudy|zyxel|juniper|fortinet|sophos|draytek|mitrastar|calix|nokia shanghai|alcatel-lucent|grandstream";
        const string VPhone = @"xiaomi|motorola|oppo|vivo|realme|oneplus|honor|tecno|infinix|itel|nothing|transsion|blu products|zte";
        const string VTv = @"^lg$|tcl|hisense|roku|sony|vizio|philips|panasonic|skyworth|amazon|google|chromecast|vestel|funai|fn-link|amlogic|rockchip|allwinner";
        const string VPc = @"intel|realtek|dell|lenovo|asus|gigabyte|msi|asrock|lite-on|azurewave|foxconn|hon hai|pegatron|wistron|quanta|compal|qualcomm|mediatek|micro-star|biostar|elitegroup|clevo|acer|toshiba|vmware|microsoft|cloud network|liteon|chicony|universal global";
        const string VNas = @"synology|qnap|western digital|seagate|buffalo|asustor|terramaster";
        const string VIot = @"espressif|tuya|shelly|sonoff|itead|broadlink|ring llc|nest labs|wiz|yeelight|lifx|tp-link kasa|sengled|govee|meross";
        const string VConsole = @"nintendo|playstation|sony interactive";

        // Impresoras: de tarjetas (carnés), de etiquetas/tickets, fotográficas o de papel
        static string PrinterKind(string t)
        {
            if (Rx(t, @"card printer|evolis|fargo|hid global|datacard|entrust|magicard|ultra electronics|\bmatica\b|primacy|zenius|zxp|zc[13]\d0|sd[23]60|cr805|dtc\d")) return "Impresora de tarjetas";
            if (Rx(t, @"dai nippon|\bdnp\b|ds-?rx|ds620|ds820|qw410|hiti|mitsubishi.*cp|cp-[dm]\d|kodak 6|photo printer|sublimat")) return "Impresora fotográfica";
            if (Rx(t, @"label|etiquet|zebra z[dtm]|\bg[kxt]4|\btsc\b|tsc auto|\bsato\b|bixolon|citizen|intermec|honeywell|tm-t\d|thermal|ticket|receipt|pos printer")) return "Impresora de etiquetas / tickets";
            if (Rx(t, @"zebra")) return "Impresora Zebra (etiquetas o tarjetas)";
            return "Impresora";
        }

        public static void Classify(LanHost h)
        {
            string v = h.Vendor ?? "";
            string up = (h.UpType + " " + h.UpName + " " + h.UpMaker + " " + h.UpModel).Trim();
            string sn = (h.SnmpDescr + " " + h.SnmpDev + " " + h.Title).Trim();
            string all = (v + " " + up + " " + sn).Trim();
            string nm = (h.Name ?? "").ToLowerInvariant();
            Func<int, bool> P = delegate (int p) { return h.Ports.Contains(p); };
            int ttl = TtlBase(h.Ttl);

            // marca / modelo
            string maker = v != "" ? v : h.UpMaker;
            string model = h.UpModel != "" ? h.UpModel : "";
            if (model == "" && h.SnmpDev != "" && !Rx(h.SnmpDev, @"^(network interface|cpu|processor|disk|memory)")) model = h.SnmpDev;
            if (model == "" && h.Title.Length > 2 && h.Title.Length <= 50 && !Rx(h.Title, @"^(index|home|login|log in|web|welcome|default|untitled|document|404|401|403|error)\b")) model = h.Title;
            if (model == "" && h.SnmpDescr != "") model = h.SnmpDescr.Length > 60 ? h.SnmpDescr.Substring(0, 60) + "…" : h.SnmpDescr;
            if (maker != "" && model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) model = model.Substring(maker.Length).Trim(' ', '-', ',');
            h.Model = maker + (model != "" ? (maker != "" ? " · " : "") + model : "");
            // si el modelo ya trae su marca («AGFA DRYSTAR 5302»), la de la placa de red (p. ej. Kontron) sobra
            if (Rx(model, @"^(agfa|fuji|fujifilm|hp|epson|canon|brother|zebra|konica|kyocera|ricoh|xerox|lexmark|samsung|lg|sony|dahua|hikvision|tp-link|huawei|zte|synology|qnap|codonics|carestream|evolis|fargo|datacard|dnp)\b")) h.Model = model;
            if (h.Model == "" && PrivateMac(h.Mac)) h.Model = "MAC privada (sin marca)";

            Action<string, string> set = delegate (string t, string g) { h.Type = t; h.Glyph = g; };
            if (h.Self)
            {
                // la marca de la MAC propia puede confundir (MAC cambiada o de otra marca): se muestra el adaptador real
                try
                {
                    var ad = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(u => u.Address.ToString() == h.Ip));
                    if (ad != null) h.Model = ad.Description;
                }
                catch { }
                set("Este equipo", ""); return;
            }

            // impresoras de placas médicas (película seca, por DICOM) y otros equipos DICOM
            bool dicom = P(104) || P(11112);
            if (Rx(all + " " + sn, @"drystar|drypix|drypro|dryview|codonics|horizon ?(xl|g|ci)|film (printer|imager)|dicom print") || (dicom && Rx(v, @"agfa|codonics|carestream|konica|fuji")))
            { set("Impresora de placas (DICOM)", "\uE749"); return; }
            if (dicom) { set("Equipo médico DICOM (impresora de placas o PACS)", "\uE95E"); return; }
            // impresoras
            if (P(9100) || P(631) || P(515) || Rx(up, "printer") || Rx(sn, @"printer|laserjet|officejet|deskjet|designjet|ecotank|workforce|imageclass|imagerunner|pixma|bizhub|taskalfa|ecosys|aficio|versalink|workcentre|zebra|evolis|fargo|datacard"))
            { set(PrinterKind(all), ""); return; }
            // cámaras y grabadores
            if (P(37777) || P(34567) || Rx(v, VCam) || Rx(up, @"camera|nvr|dvr|xvr|ipc|network video") || (P(554) && !Rx(v, VTv)))
            { set(Rx(up + " " + sn, @"nvr|dvr|xvr|recorder") ? "Grabador DVR / NVR" : "Cámara / DVR", ""); return; }
            // routers y equipo de red
            if (h.Gateway || Rx(up, @"internetgatewaydevice|wlanaccesspoint|wanconnectiondevice") || Rx(sn, @"routeros|mikrotik|edgeos|unifi|cisco ios|huawei versatile|zxhn|hg8\d|echolife|fiberhome|airos"))
            { set(h.Gateway ? "Router / módem" : "Router / punto de acceso", ""); return; }
            if (Rx(v, VRouter) && !Rx(v, @"grandstream") && (P(80) || P(443) || P(23) || P(22) || ttl >= 64)) { set("Equipo de red (router / AP / switch)", ""); return; }
            if (Rx(v, @"grandstream|yealink|fanvil|polycom|avaya|snom")) { set("Teléfono IP", ""); return; }
            // NAS
            if (Rx(v + " " + up + " " + sn, VNas) || ((P(5000) || P(5001)) && Rx(sn + " " + up, "synology|qnap|nas"))) { set("NAS / almacenamiento", ""); return; }
            // PCs con Windows
            if (P(3389) || (P(135) && P(445)) || Rx(sn, "windows")) { set("PC con Windows", ""); return; }
            if (Rx(v, VPrint) && !Rx(v, @"hewlett|^hp$|sharp|toshiba|honeywell|citizen")) { set(PrinterKind(all), "\uE749"); return; }
            // Apple
            if (P(62078)) { set("iPhone / iPad", ""); return; }
            if (Rx(v, "apple")) { set(P(22) || P(445) || P(548) || P(5900) ? "Mac" : "Apple (iPhone, iPad o Mac)", P(22) || P(445) || P(548) || P(5900) ? "" : ""); return; }
            // TV y multimedia
            if (P(8008) || P(8009) || Rx(up, @"mediarenderer|mediaserver|dial|\btv\b|television|bravia|webos|tizen|roku|android tv|chromecast|fire tv") || Rx(nm, @"\btv\b|chromecast|roku|firetv"))
            { set("TV / multimedia", ""); return; }
            if (Rx(v, VConsole)) { set("Consola de juegos", ""); return; }
            if (Rx(v, VIot)) { set("Dispositivo inteligente (IoT)", ""); return; }
            if (Rx(v, "raspberry")) { set("Raspberry Pi", ""); return; }
            // teléfonos
            if (Rx(nm, @"android|iphone|ipad|galaxy|redmi|xiaomi|poco|moto|huawei|honor|oppo|vivo|realme|pixel")) { set("Teléfono / tablet", ""); return; }
            if (Rx(v, VPhone) || PrivateMac(h.Mac)) { set(PrivateMac(h.Mac) ? "Teléfono / tablet (MAC privada)" : "Teléfono / tablet", ""); return; }
            if (Rx(v, "huawei")) { set("Huawei (teléfono o equipo de red)", ""); return; }
            if (Rx(v, "samsung")) { set(P(8001) || P(8002) || Rx(up, @"\btv\b|mediarenderer|(^|\s)(un|qn|ue|qe|ua|qa)\d{2}") ? "TV / multimedia" : "Samsung (teléfono, tablet o TV)", ""); return; }
            if (Rx(v, VTv)) { set("TV / multimedia", ""); return; }
            // PCs y portátiles por la marca de la placa de red
            if (Rx(v, VPc) || Rx(nm, @"^desktop-|^laptop-|^pc-|^notebook")) { set(ttl == 64 ? "PC (Linux) / laptop" : "PC / laptop", ""); return; }
            if (Rx(v, @"hewlett|^hp$")) { set("HP (PC o impresora)", ""); return; }
            if (ttl == 255) { set("Equipo de red", ""); return; }
            set(ttl == 64 ? "Desconocido (Linux / Android / embebido)" : "Desconocido", "");
        }

        // Grupo corto para el resumen («3 PC · 2 cámaras…»)
        public static string Group(string type)
        {
            if (type.StartsWith("Impresora")) return "impresoras";
            if (type.StartsWith("Cámara") || type.StartsWith("Grabador")) return "cámaras / DVR";
            if (type.StartsWith("Router") || type.StartsWith("Equipo de red")) return "equipos de red";
            if (type.StartsWith("PC") || type == "Mac" || type == "Este equipo") return "PC";
            if (type.StartsWith("Teléfono") || type.StartsWith("iPhone") || type.StartsWith("Apple") || type.StartsWith("Samsung") || type.StartsWith("Huawei")) return "teléfonos / tablets";
            if (type.StartsWith("TV")) return "TV / multimedia";
            if (type.StartsWith("NAS")) return "NAS";
            if (type.StartsWith("Desconocido")) return "sin identificar";
            return "otros";
        }
    }

    // ============================================================ ESCANER DE LAN
    class LanScanForm : ToolBase
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)] static extern int SendARP(int dest, int src, byte[] mac, ref int len);

        ListView lv; TextBox tBase; NumericUpDown nFrom, nTo; CheckBox cPorts; Button bGo, bCopy, bCsv, bRefresh; Label st; ComboBox cNet; Panel top; Control[] manual; SummaryStrip strip;
        volatile bool cancel, running; HashSet<string> myIps = new HashSet<string>(), gws = new HashSet<string>();
        List<LanHost> hosts = new List<LanHost>(); ImageList icons;

        // Rango a escanear ofrecido al técnico, calculado de la IP y la máscara reales de un adaptador
        class NetOpt
        {
            public string Text; public uint From, To; public bool Custom;
            public override string ToString() { return Text; }
        }

        public LanScanForm() : base("Escáner de LAN", "Equipos de la red local: qué son (PC, impresora, cámara, teléfono…), marca, IP, MAC y puertos", 1280, 720)
        {
            strip = new SummaryStrip(Sc); strip.Set("—", "elige la red y pulsa «Escanear»", "se identifica cada equipo por su marca, puertos, SNMP y UPnP", Brand.Muted);
            top = new Panel { Dock = DockStyle.Top, Height = Sc(52) };
            var l1 = new Label { Text = "Red a escanear", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(2)) };
            cNet = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(12), Sc(18)), Width = Sc(520), DropDownWidth = Sc(700) };
            bRefresh = Btn("↻", false, 34); bRefresh.Location = new Point(Sc(538), Sc(15)); new ToolTip().SetToolTip(bRefresh, "Volver a leer los adaptadores de red");
            cPorts = new CheckBox { Text = "Probar puertos (identifica mejor)", AutoSize = true, Checked = true, Location = new Point(Sc(584), Sc(20)) };
            bGo = Btn("Escanear", true, 110); bGo.Location = new Point(Sc(740), Sc(15));
            // Rango a mano: solo aparece al elegir «Personalizado…»
            var l0 = new Label { Text = "Rango personalizado:", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(12), Sc(54)) };
            tBase = new TextBox { Location = new Point(Sc(150), Sc(50)), Width = Sc(120) };
            var l2 = new Label { Text = ".", AutoSize = true, Location = new Point(Sc(272), Sc(54)) };
            nFrom = new NumericUpDown { Minimum = 1, Maximum = 254, Value = 1, Location = new Point(Sc(282), Sc(50)), Width = Sc(56) };
            var l3 = new Label { Text = "a", AutoSize = true, Location = new Point(Sc(344), Sc(54)) };
            nTo = new NumericUpDown { Minimum = 1, Maximum = 254, Value = 254, Location = new Point(Sc(360), Sc(50)), Width = Sc(56) };
            var l4 = new Label { Text = "(3 primeros números de la red, ej. 192.168.1)", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(426), Sc(54)) };
            manual = new Control[] { l0, tBase, l2, nFrom, l3, nTo, l4 }; foreach (var c in manual) c.Visible = false;
            top.Controls.AddRange(new Control[] { l1, cNet, bRefresh, cPorts, bGo }); top.Controls.AddRange(manual);
            top.Resize += delegate { bGo.Left = top.ClientSize.Width - Sc(12) - bGo.Width; cPorts.Left = bGo.Left - Sc(12) - cPorts.Width; bRefresh.Left = Math.Min(Sc(538), cPorts.Left - Sc(12) - bRefresh.Width); cNet.Width = Math.Max(Sc(200), bRefresh.Left - Sc(6) - cNet.Left); };
            cNet.SelectedIndexChanged += delegate { var o = cNet.SelectedItem as NetOpt; bool c = o != null && o.Custom; foreach (var x in manual) x.Visible = c; top.Height = Sc(c ? 80 : 52); };
            bRefresh.Click += delegate { if (!running) LoadNets(); };

            icons = new ImageList { ImageSize = new Size(Sc(22), Sc(22)), ColorDepth = ColorDepth.Depth32Bit };
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false, SmallImageList = icons };
            lv.Columns.Add("IP", Sc(130)); lv.Columns.Add("Tipo", Sc(250)); lv.Columns.Add("Marca / modelo", Sc(260)); lv.Columns.Add("Nombre", Sc(180));
            lv.Columns.Add("MAC", Sc(130)); lv.Columns.Add("Puertos abiertos", Sc(200)); lv.Columns.Add("Nota", Sc(110));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bCopy = Btn("Copiar lista", false, 110); bCsv = Btn("Guardar .csv", false, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bCopy, bCsv, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bCsv, bCopy }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar, top, strip); place();

            var m = new ContextMenuStrip();
            m.Items.Add("Copiar IP", null, delegate { var i = Sel(); if (i != null) Clipboard.SetText(i.Text); });
            m.Items.Add("Abrir su página (http)", null, delegate { var i = Sel(); if (i != null) try { Process.Start("http://" + i.Text); } catch { } });
            m.Items.Add("Escritorio remoto", null, delegate { var i = Sel(); if (i != null) try { Process.Start("mstsc.exe", "/v:" + i.Text); } catch { } });
            m.Items.Add("Hacer ping continuo", null, delegate { var i = Sel(); if (i != null) try { Process.Start("cmd.exe", "/k ping -t " + i.Text); } catch { } });
            lv.ContextMenuStrip = m;

            LoadNets();
            bGo.Click += delegate { if (running) cancel = true; else Scan(); };
            bCopy.Click += delegate { Clipboard.SetText(Plain()); st.Text = "Copiado"; };
            bCsv.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "LAN_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv" })
                    if (d.ShowDialog() == DialogResult.OK) File.WriteAllText(d.FileName, Plain().Replace('\t', ';'), Encoding.UTF8);
            };
            FormClosing += delegate { cancel = true; };
        }

        ListViewItem Sel() { return lv.SelectedItems.Count == 0 ? null : lv.SelectedItems[0]; }

        static uint ToU(IPAddress a) { var b = a.GetAddressBytes(); return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3]; }
        static string FromU(uint u) { return ((u >> 24) & 255) + "." + ((u >> 16) & 255) + "." + ((u >> 8) & 255) + "." + (u & 255); }

        // Una opción por cada adaptador activo (con su IP y máscara reales) + «Todas las redes» + «Personalizado…».
        // Los adaptadores con puerta de enlace y no virtuales van primero: normalmente es la red que se quiere escanear.
        void LoadNets()
        {
            var opts = new List<NetOpt>(); myIps.Clear(); gws.Clear();
            var rows = new List<Tuple<NetOpt, bool>>();
            foreach (var n in NetUtil.ActiveAdapters())
            {
                string gwa = NetUtil.Gateway(n); if (gwa != "") gws.Add(gwa);
                bool virt = System.Text.RegularExpressions.Regex.IsMatch(n.Name + " " + n.Description, "VMware|VirtualBox|Hyper-V|vEthernet|Virtual|WSL|Npcap|Loopback", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var ua in n.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    uint ip = ToU(ua.Address), mask = ToU(ua.IPv4Mask), net = ip & mask, bc = net | ~mask;
                    int prefix = 0; for (uint mm = mask; mm != 0; mm <<= 1) prefix++;
                    myIps.Add(ua.Address.ToString());
                    string nota = "";
                    if (prefix < 22) { net = ip & 0xFFFFFF00u; bc = net | 255u; prefix = 24; nota = "  · red grande: se ofrece solo tu /24"; }   // /16 = 65 mil direcciones: demasiado lento
                    if (bc <= net + 1) continue;                                                                                         // /31 y /32: sin equipos que escanear
                    uint from = net + 1, to = bc - 1; int count = (int)(to - from + 1);
                    string t = n.Name + "  ·  " + FromU(from) + " a " + FromU(to) + "  (" + FromU(net) + "/" + prefix + ", " + count + " direcciones)  ·  tu IP " + ua.Address + (gwa != "" ? "  ·  puerta " + gwa : "") + (virt ? "  · virtual" : "") + (ip >> 16 == 0xA9FE ? "  · sin DHCP (169.254)" : "") + nota;
                    if (rows.Any(r => r.Item1.From == from && r.Item1.To == to)) continue;
                    rows.Add(Tuple.Create(new NetOpt { Text = t, From = from, To = to }, gwa != "" && !virt));
                }
            }
            opts.AddRange(rows.OrderByDescending(r => r.Item2).Select(r => r.Item1));
            if (opts.Count > 1) opts.Add(new NetOpt { Text = "Todas las redes de arriba (" + opts.Sum(o => (long)(o.To - o.From + 1)) + " direcciones)", From = 0, To = 0 });
            opts.Add(new NetOpt { Text = "Personalizado…  (escribir el rango a mano)", Custom = true });
            cNet.Items.Clear(); foreach (var o in opts) cNet.Items.Add(o);
            cNet.SelectedIndex = 0;
            if (tBase.Text == "") tBase.Text = "192.168.1";
            if (opts.Count == 1) st.Text = "No se detectó ningún adaptador con red activa; escribe el rango a mano.";
        }

        // Rangos elegidos para escanear (uno por red; «Todas» los junta)
        List<uint[]> ChosenRanges(out string error)
        {
            error = null; var r = new List<uint[]>(); var o = cNet.SelectedItem as NetOpt;
            if (o == null) { error = "Elige la red a escanear"; return r; }
            if (o.Custom)
            {
                string b = tBase.Text.Trim().TrimEnd('.'); IPAddress ip; int a = (int)nFrom.Value, z = (int)nTo.Value;
                if (b.Split('.').Length != 3 || !IPAddress.TryParse(b + ".1", out ip)) { error = "Escribe los 3 primeros números de la red (ej. 192.168.1)"; return r; }
                if (a > z) { int t = a; a = z; z = t; }
                uint bu = ToU(ip) & 0xFFFFFF00u; r.Add(new[] { bu + (uint)a, bu + (uint)z });
            }
            else if (o.From == 0) { foreach (NetOpt x in cNet.Items) if (!x.Custom && x.From != 0) r.Add(new[] { x.From, x.To }); }
            else r.Add(new[] { o.From, o.To });
            return r;
        }

        string Plain()
        {
            var sb = new StringBuilder(); sb.AppendLine(string.Join("\t", lv.Columns.Cast<ColumnHeader>().Select(c => c.Text).ToArray()));
            foreach (ListViewItem i in lv.Items) sb.AppendLine(string.Join("\t", i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text).ToArray()));
            return sb.ToString();
        }

        public static string MacOf(string ip)
        {
            try
            {
                byte[] mac = new byte[6]; int len = 6;
                int dest = BitConverter.ToInt32(IPAddress.Parse(ip).GetAddressBytes(), 0);
                if (SendARP(dest, 0, mac, ref len) != 0) return "";
                return string.Join(":", mac.Take(len).Select(b => b.ToString("X2")).ToArray());
            }
            catch { return ""; }
        }

        static string NameOf(string ip)
        {
            try
            {
                var t = Task.Factory.StartNew(delegate () { try { return Dns.GetHostEntry(ip).HostName; } catch { return ""; } });
                return t.Wait(1800) ? t.Result : "";
            }
            catch { return ""; }
        }

        // ---- Tabla ARP de Windows (IP → MAC) de una sola lectura
        [StructLayout(LayoutKind.Sequential)]
        struct MIB_IPNETROW { public int dwIndex, dwPhysAddrLen; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] bPhysAddr; public uint dwAddr; public int dwType; }
        [DllImport("iphlpapi.dll")] static extern int GetIpNetTable(IntPtr table, ref int size, bool order);
        public static Dictionary<string, string> ArpTable()
        {
            var r = new Dictionary<string, string>(); int size = 0;
            GetIpNetTable(IntPtr.Zero, ref size, false); if (size <= 0) return r;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIpNetTable(buf, ref size, false) != 0) return r;
                int n = Marshal.ReadInt32(buf), rs = Marshal.SizeOf(typeof(MIB_IPNETROW));
                for (int i = 0; i < n; i++)
                {
                    var row = (MIB_IPNETROW)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + 4 + i * rs), typeof(MIB_IPNETROW));
                    if (row.dwType != 3 && row.dwType != 4) continue;                      // 3 dinámica, 4 estática (2 = inválida)
                    var mac = row.bPhysAddr.Take(Math.Min(6, row.dwPhysAddrLen)).ToArray();
                    if (mac.Length != 6 || mac.All(b => b == 0) || mac.All(b => b == 255) || (mac[0] & 1) != 0) continue;   // vacía, difusión o multidifusión
                    r[new IPAddress(row.dwAddr).ToString()] = string.Join(":", mac.Select(b => b.ToString("X2")).ToArray());
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            return r;
        }

        // MAC de las tarjetas de este equipo (la tabla ARP no tiene la propia)
        static Dictionary<string, string> OwnMacs()
        {
            var r = new Dictionary<string, string>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    var b = n.GetPhysicalAddress().GetAddressBytes(); if (b.Length != 6) continue;
                    foreach (var ua in n.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) r[ua.Address.ToString()] = string.Join(":", b.Select(x => x.ToString("X2")).ToArray());
                }
            }
            catch { }
            return r;
        }

        // Paso 1: ping a todas las direcciones a la vez y luego la tabla ARP (ahí salen también los que no responden al ping).
        // progress(hechas) se llama durante el barrido. Devuelve los equipos encontrados, con IP, MAC, TTL y marca.
        public static List<LanHost> Sweep(List<string> ips, Func<bool> cancel, Action<int> progress)
        {
            DevId.Boost();
            var ttls = new Dictionary<string, int>(); int done = 0;
            Parallel.ForEach(ips, new ParallelOptions { MaxDegreeOfParallelism = 96 }, delegate (string ip, ParallelLoopState s)
            {
                if (cancel()) { s.Stop(); return; }
                int ttl; if (DevId.Ping(ip, 900, out ttl) >= 0) lock (ttls) ttls[ip] = ttl;
                int d = Interlocked.Increment(ref done); if (progress != null && d % 8 == 0) progress(d);
            });
            Thread.Sleep(400);                                                                        // últimas respuestas ARP
            var arp = ArpTable(); var own = OwnMacs(); var set = new HashSet<string>(ips);
            var res = new List<LanHost>();
            foreach (string ip in ips)
            {
                string mac; bool inArp = arp.TryGetValue(ip, out mac) || own.TryGetValue(ip, out mac);
                if (!ttls.ContainsKey(ip) && !inArp) continue;
                if (!inArp) mac = MacOf(ip);                                                           // respondió pero aún no está en la tabla
                int ttl; ttls.TryGetValue(ip, out ttl);
                res.Add(new LanHost { Ip = ip, Mac = mac ?? "", Ttl = ttl, Vendor = DevId.Vendor(mac) });
            }
            if (progress != null) progress(ips.Count);
            return res;
        }

        // Paso 2: nombre y puertos de un equipo ya encontrado
        public static void Detail(LanHost h, bool ports)
        {
            h.Name = NameOf(h.Ip);
            if (ports) { h.Ports = DevId.OpenPorts(h.Ip, 450); h.PortsTried = true; }
        }

        // Datos extra que hacen falta para identificar: SNMP de cada equipo encontrado y la descripción UPnP de los que se anunciaron
        public static void Enrich(List<LanHost> list, Dictionary<string, string> ssdp)
        {
            Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 32 }, delegate (LanHost h)
            {
                if (h.Self) return;
                var s = DevId.Snmp(h.Ip, 900); h.SnmpDescr = s[0] ?? ""; h.SnmpName = s[1] ?? ""; h.SnmpDev = s[2] ?? "";
                if (h.Ports.Contains(80)) h.Title = DevId.HttpTitle(h.Ip, 80);
                if (h.Title == "" && h.Ports.Contains(8080)) h.Title = DevId.HttpTitle(h.Ip, 8080);
                string loc; if (ssdp != null && ssdp.TryGetValue(h.Ip, out loc))
                {
                    var d = DevId.Describe(loc);
                    if (d != null) { h.UpType = d[0]; h.UpName = d[1]; h.UpMaker = d[2]; h.UpModel = d[3]; }
                }
                if (h.Name == "" && h.SnmpName != "") h.Name = h.SnmpName;
                if (h.Name == "" && h.UpName != "") h.Name = h.UpName;
            });
            foreach (var h in list) DevId.Classify(h);
        }

        int IconOf(string glyph)
        {
            if (string.IsNullOrEmpty(glyph)) glyph = "";
            int i = icons.Images.IndexOfKey(glyph); if (i >= 0) return i;
            int s = icons.ImageSize.Width; var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b)) using (var f = new Font("Segoe MDL2 Assets", s * 0.62f, GraphicsUnit.Pixel)) using (var br = new SolidBrush(Brand.Primary))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            { g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.DrawString(glyph, f, br, new RectangleF(0, 0, s, s), sf); }
            icons.Images.Add(glyph, b); return icons.Images.IndexOfKey(glyph);
        }

        ListViewItem Row(LanHost h)
        {
            string ports = !h.PortsTried ? "" : string.Join(", ", h.Ports.OrderBy(p => p).Select(p => DevId.PortName(p) + " (" + p + ")").ToArray());
            var it = new ListViewItem(new[] { h.Ip, h.Type == "" ? "identificando…" : h.Type, h.Model, h.Name, h.Mac, ports, h.Note }) { ImageIndex = IconOf(h.Glyph), Tag = h };
            if (h.Self || h.Gateway) it.BackColor = Color.FromArgb(232, 244, 232);
            return it;
        }

        static string Summary(List<LanHost> l)
        {
            var g = l.GroupBy(h => DevId.Group(h.Type)).OrderByDescending(x => x.Count()).Select(x => x.Count() + " " + (x.Count() == 1 ? One(x.Key) : x.Key)).ToArray();
            return string.Join("  ·  ", g);
        }
        static string One(string grp)
        {
            switch (grp) { case "impresoras": return "impresora"; case "cámaras / DVR": return "cámara / DVR"; case "equipos de red": return "equipo de red"; case "teléfonos / tablets": return "teléfono / tablet"; default: return grp; }
        }

        void Scan()
        {
            bool ports = cPorts.Checked; string err; var ranges = ChosenRanges(out err);
            if (err != null || ranges.Count == 0) { st.Text = err ?? "Elige la red a escanear"; return; }
            var targets = new List<uint>(); foreach (var rg in ranges) for (uint u = rg[0]; u <= rg[1]; u++) targets.Add(u);
            lv.Items.Clear(); hosts.Clear(); cancel = false; running = true; bGo.Text = "Detener"; int total = targets.Count;
            st.Text = ""; strip.Set("…", "buscando equipos en la red", "0 de " + total + " direcciones", Brand.Green);
            var locals = myIps.Where(i => !i.StartsWith("169.254.")).ToList();
            var ips = targets.Select(u => FromU(u)).ToList();
            var th = Brand.Work(this, delegate ()
            {
                // UPnP en paralelo con el barrido: los equipos se anuncian solos
                Dictionary<string, string> ssdp = null;
                var tSsdp = Task.Factory.StartNew(delegate { ssdp = DevId.SsdpAll(locals, 4000); });
                var res = new List<LanHost>();
                try
                {
                    // 1) quién está: ping a todos a la vez + tabla ARP
                    res = Sweep(ips, delegate { return cancel; }, delegate (int d) { UI(delegate { if (running) strip.Set("…", "buscando equipos en la red", d + " de " + total + " direcciones", Brand.Green); }); });
                    foreach (var h in res)
                    {
                        h.Self = myIps.Contains(h.Ip); h.Gateway = gws.Contains(h.Ip);
                        if (h.Self) h.Note = "Este equipo"; else if (h.Gateway) h.Note = "Puerta de enlace";
                    }
                    var first = res.ToList();
                    UI(delegate { lv.BeginUpdate(); foreach (var h in first) lv.Items.Add(Row(h)); lv.EndUpdate(); });
                    // 2) nombre y puertos de cada uno
                    int det = 0, n = res.Count;
                    Parallel.ForEach(res, new ParallelOptions { MaxDegreeOfParallelism = 48 }, delegate (LanHost h, ParallelLoopState s)
                    {
                        if (cancel) { s.Stop(); return; }
                        Detail(h, ports); int d = Interlocked.Increment(ref det);
                        UI(delegate { if (running) strip.Set("…", "revisando cada equipo", d + " de " + n + " equipos  ·  nombre y puertos", Brand.Green); });
                    });
                }
                catch { }
                int found = res.Count;
                if (!cancel)
                {
                    UI(delegate { strip.Set("…", "identificando los equipos", found + " equipos  ·  preguntando su modelo por SNMP y UPnP", Brand.Green); });
                    try { tSsdp.Wait(6000); } catch { }
                    try { Enrich(res, ssdp); } catch { }
                }
                else foreach (var h in res) DevId.Classify(h);
                UI(delegate
                {
                    running = false; bGo.Text = "Escanear";
                    hosts = res.OrderBy(h => IpKey(h.Ip)).ToList();
                    lv.BeginUpdate(); lv.Items.Clear(); foreach (var h in hosts) lv.Items.Add(Row(h)); lv.EndUpdate();
                    strip.Set(hosts.Count.ToString(), hosts.Count == 1 ? "equipo en la red" : "equipos en la red", Summary(hosts), hosts.Count > 0 ? Brand.Green : Brand.Muted);
                    st.Text = (cancel ? "Detenido" : "Listo") + "  ·  clic derecho en un equipo para abrir su página, escritorio remoto o ping";
                    if (!cancel) Brand.Done(this, "Escaneo de la red terminado", hosts.Count + (hosts.Count == 1 ? " equipo encontrado" : " equipos encontrados") + " en " + total + " direcciones.\n" + Summary(hosts), true, 5);
                });
            });
            th.IsBackground = true; th.Start();
        }

        static long IpKey(string ip) { try { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes().Reverse().ToArray(), 0); } catch { return 0; } }
    }

    // ============================================================ CAMBIADOR DE DNS
    class DnsForm : ToolBase
    {
        class Preset { public string Name, P, S, Info; public Preset(string n, string p, string s, string i) { Name = n; P = p; S = s; Info = i; } }
        static readonly Preset[] Presets = {
            new Preset("Automático (DHCP)", "", "", "el que da el router o la red"), new Preset("Google", "8.8.8.8", "8.8.4.4", "rápido y estable"), new Preset("Cloudflare", "1.1.1.1", "1.0.0.1", "rápido y privado"),
            new Preset("Cloudflare (bloquea malware)", "1.1.1.2", "1.0.0.2", "filtra sitios peligrosos"), new Preset("Quad9", "9.9.9.9", "149.112.112.112", "filtra sitios peligrosos"),
            new Preset("OpenDNS", "208.67.222.222", "208.67.220.220", "con filtros opcionales"), new Preset("AdGuard (bloquea anuncios)", "94.140.14.14", "94.140.15.15", "bloquea anuncios y rastreadores"),
            new Preset("Personalizado…", "", "", "escribe tus propios servidores abajo") };

        ComboBox cAd; CardList list; SummaryStrip strip; TextBox tP, tS; Label st; Button bApply, bTest, bFlush; List<NetworkInterface> ads = new List<NetworkInterface>();

        public DnsForm() : base("Cambiador de DNS", "Elige un servidor DNS, mide cuál responde más rápido y aplícalo al adaptador", 1100, 680)
        {
            strip = new SummaryStrip(Sc); strip.Set("DNS", "actuales del adaptador", "", Brand.Green);
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(56) };
            top.Controls.Add(new Label { Text = "Adaptador", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(6)) });
            cAd = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(14), Sc(22)), Width = Sc(520), DropDownWidth = Sc(700) };
            top.Controls.Add(cAd);

            list = new CardList(Sc) { Radio = true, MinCardWidth = 320 };
            for (int i = 0; i < Presets.Length; i++)
            {
                var p = Presets[i]; var c = list.Add(p.Name, (p.P != "" ? p.P + (p.S != "" ? "  ·  " + p.S : "") + "  ·  " : "") + p.Info, "", i, i == 0);
                if (i == Presets.Length - 1) c.CheckedChanged += delegate { UpdateCustom(); };
                c.CheckedChanged += delegate { UpdateCustom(); };
            }

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(88) };
            var l0 = new Label { Text = "Personalizado:", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(12)) };
            tP = new TextBox { Location = new Point(Sc(104), Sc(8)), Width = Sc(130) }; tS = new TextBox { Location = new Point(Sc(244), Sc(8)), Width = Sc(130) };
            bTest = Btn("Medir velocidad", false, 140); bFlush = Btn("Vaciar caché DNS", false, 150); bApply = Btn("Aplicar al adaptador", true, 170);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(64)) };
            bar.Controls.AddRange(new Control[] { l0, tP, tS, bTest, bFlush, bApply, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bApply, bFlush, bTest }) { x -= b.Width; b.Location = new Point(x, Sc(28)); x -= Sc(8); } st.Width = Math.Max(Sc(60), bar.ClientSize.Width - Sc(28)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, top, strip); place();

            ads = NetUtil.ActiveAdapters();
            foreach (var a in ads) cAd.Items.Add(a.Name + "  —  " + NetUtil.Ipv4(a) + "  (" + a.Description + ")");
            if (cAd.Items.Count > 0) cAd.SelectedIndex = 0;
            cAd.SelectedIndexChanged += delegate { ShowCurrent(); };
            ShowCurrent(); UpdateCustom();
            bTest.Click += delegate { Measure(); };
            bFlush.Click += delegate { var o = Sys.Out("ipconfig.exe", "/flushdns"); st.Text = o.Contains("correctamente") || o.ToLower().Contains("success") ? "Caché DNS vaciada" : o.Trim(); };
            bApply.Click += delegate { Apply(); };
        }

        int SelIdx() { var c = list.Selected; return c == null ? 0 : (int)c.Data; }
        void UpdateCustom() { bool custom = SelIdx() == Presets.Length - 1; tP.Enabled = tS.Enabled = custom; }

        void ShowCurrent()
        {
            if (cAd.SelectedIndex < 0) { strip.Set("DNS", "no hay adaptadores activos", "", Brand.Muted); return; }
            var dns = ads[cAd.SelectedIndex].GetIPProperties().DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()).ToArray();
            string known = ""; int knownIdx = -1; for (int i = 0; i < Presets.Length; i++) if (Presets[i].P != "" && dns.Contains(Presets[i].P)) { known = Presets[i].Name; knownIdx = i; }
            // se preselecciona el servidor que ya está en uso (si es uno de la lista) para no aplicar otro sin querer
            if (knownIdx >= 0) { var cc = list.Cards.FirstOrDefault(c => (int)c.Data == knownIdx); if (cc != null) cc.Checked = true; }
            strip.Set(dns.Length == 0 ? "—" : dns[0], dns.Length == 0 ? "sin DNS configurado" : "DNS principal en uso" + (known != "" ? "  ·  " + known : ""), dns.Length > 1 ? "también: " + string.Join("  ·  ", dns.Skip(1).ToArray()) : "adaptador: " + ads[cAd.SelectedIndex].Name, Brand.Green);
        }

        void Measure()
        {
            bTest.Enabled = false; st.Text = "Midiendo…";
            var th = Brand.Work(this, delegate ()
            {
                var res = new List<KeyValuePair<int, long>>();
                for (int i = 1; i < Presets.Length - 1; i++)
                {
                    var p = Presets[i]; long sum = 0; int ok = 0;
                    for (int k2 = 0; k2 < 4; k2++) { long ms = NetUtil.PingMs(p.P, 1500); if (ms >= 0) { sum += ms; ok++; } }
                    res.Add(new KeyValuePair<int, long>(i, ok == 0 ? -1 : sum / ok));
                }
                UI(delegate
                {
                    long best = res.Where(r => r.Value >= 0).Select(r => r.Value).DefaultIfEmpty(-1).Min();
                    foreach (var c in list.Cards)
                    {
                        var r = res.FirstOrDefault(x => x.Key == (int)c.Data); if (r.Key == 0) continue;
                        c.SetRight(r.Value < 0 ? "sin respuesta" : r.Value + " ms", r.Value < 0 ? 3 : (r.Value == best ? 1 : 0));
                        c.SetBadge(r.Value >= 0 && r.Value == best ? "Más rápido" : "", 1);
                    }
                    bTest.Enabled = true; st.Text = "Listo: menor latencia = más rápido para ti";
                    Brand.Done(this, "Medición terminada", best < 0 ? "Ningún DNS respondió: revisa la conexión a internet." : "El más rápido para esta conexión: " + Presets[res.First(x => x.Value == best).Key].Name + " (" + best + " ms).", best >= 0, 3);
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Apply()
        {
            if (cAd.SelectedIndex < 0) return;
            string name = ads[cAd.SelectedIndex].Name; int idx = SelIdx(); var p = Presets[idx];
            string pr = p.P, se = p.S;
            if (idx == Presets.Length - 1) { pr = tP.Text.Trim(); se = tS.Text.Trim(); IPAddress t; if (!IPAddress.TryParse(pr, out t)) { st.Text = "Escribe un DNS primario válido"; return; } }
            if (GigaBox.Show(this, "Se cambiará el DNS del adaptador:\n" + name + "\n\n→ " + (idx == 0 ? "Automático (DHCP)" : pr + (se != "" ? " , " + se : "")), "Aplicar DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            bApply.Enabled = false; st.Text = "Aplicando…";
            var th = Brand.Work(this, delegate ()
            {
                string res;
                if (idx == 0) res = Sys.Out("netsh.exe", "interface ip set dns name=\"" + name + "\" dhcp");
                else
                {
                    res = Sys.Out("netsh.exe", "interface ip set dns name=\"" + name + "\" static " + pr + " validate=no");
                    if (se != "") res += Sys.Out("netsh.exe", "interface ip add dns name=\"" + name + "\" " + se + " index=2 validate=no");
                }
                Sys.Out("ipconfig.exe", "/flushdns");
                Thread.Sleep(1200);
                bool dnsOk = res.Trim().Length == 0;
                Brand.Done(this, dnsOk ? "DNS aplicado" : "No se pudo aplicar el DNS", dnsOk ? "«" + name + "» ahora usa " + (idx == 0 ? "el DNS automático (DHCP)" : pr + (se != "" ? " y " + se : "")) + ". La caché DNS se vació." : res.Trim(), dnsOk);
                UI(delegate { bApply.Enabled = true; int keep = cAd.SelectedIndex; ads = NetUtil.ActiveAdapters(); st.Text = res.Trim().Length == 0 ? "DNS aplicado y caché vaciada" : res.Trim(); ShowCurrent(); });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ CLAVES WI-FI GUARDADAS
    class WifiForm : ToolBase
    {
        CardList list; SummaryStrip strip; Label st; Button bRead, bCopy, bSave; TextBox filter; List<string[]> rows = new List<string[]>();

        public WifiForm() : base("Claves Wi-Fi", "Redes Wi-Fi guardadas en este equipo y sus contraseñas: pulsa una tarjeta para copiar su clave", 1100, 680)
        {
            strip = new SummaryStrip(Sc); strip.Set("…", "leyendo las redes guardadas", "", Brand.Green);
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(40) };
            top.Controls.Add(new Label { Text = "Buscar", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(14), Sc(12)) });
            filter = new TextBox { Location = new Point(Sc(66), Sc(8)), Width = Sc(260) }; top.Controls.Add(filter);
            list = new CardList(Sc) { MinCardWidth = 340 };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            bRead = Btn("Leer redes", true, 110); bCopy = Btn("Copiar todas", false, 120); bSave = Btn("Guardar .txt", false, 120);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bRead, bCopy, bSave, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRead, bCopy, bSave }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } st.Width = Math.Max(Sc(60), x - Sc(12)); };
            bar.Resize += delegate { place(); };
            Compose(list, bar, top, strip); place();
            bRead.Click += delegate { Read(); };
            filter.TextChanged += delegate { Show2(); };
            bCopy.Click += delegate { Clipboard.SetText(Plain()); st.Text = "Copiadas " + rows.Count + " redes"; };
            bSave.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "Texto|*.txt", FileName = "WiFi_" + Environment.MachineName + ".txt" })
                    if (d.ShowDialog() == DialogResult.OK) File.WriteAllText(d.FileName, Plain(), Encoding.UTF8);
            };
            Shown += delegate { Read(); };
        }

        string Plain() { return string.Join("\r\n", rows.Select(r => r[0] + "\t" + r[1] + "\t" + (r[2] == "" ? "(sin clave)" : r[2])).ToArray()); }

        // Extrae (ssid, seguridad, clave) de un perfil XML exportado por netsh (independiente del idioma de Windows)
        public static string[] ParseProfile(string xml)
        {
            var d = new XmlDocument(); d.LoadXml(xml);
            Func<string, string> first = delegate (string n) { var x = d.SelectSingleNode("//*[local-name()='" + n + "']"); return x == null ? "" : x.InnerText; };
            string ssid = first("name"), auth = first("authentication"), enc = first("encryption"), key = first("keyMaterial");
            return new[] { ssid, auth + (enc != "" ? " / " + enc : ""), key };
        }

        void Show2()
        {
            string f = filter.Text.Trim().ToLowerInvariant();
            list.SuspendLayout(); list.Clear();
            foreach (var r in rows.Where(x => f == "" || x[0].ToLowerInvariant().Contains(f)))
            {
                string[] rr = r; bool open = rr[2] == "";
                var c = list.AddAction(rr[0], open ? "red abierta o sin clave guardada" : "Clave: " + rr[2], "", delegate { if (!open) { Clipboard.SetText(rr[2]); st.Text = "Clave de «" + rr[0] + "» copiada"; } else st.Text = "«" + rr[0] + "» no tiene clave guardada."; });
                string sec = rr[1].Replace("WPA2PSK", "WPA2").Replace("WPA3SAE", "WPA3").Replace("/ AES", "").Trim();
                c.SetBadge(open ? "Sin clave" : (sec.Length > 18 ? sec.Substring(0, 18) : sec), open ? 2 : 0);
            }
            if (rows.Count == 0) list.Note(filter.Text.Trim() != "" ? "Ninguna red coincide con lo que buscas." : "No hay redes Wi-Fi guardadas en este equipo (o el equipo no tiene Wi-Fi).");
            list.ResumeLayout(); list.Fit(); list.AutoScrollPosition = new Point(0, 0);
            strip.Set(rows.Count.ToString(), rows.Count == 1 ? "red guardada" : "redes guardadas", Sys.IsAdmin() ? "pulsa una tarjeta para copiar su clave" : "sin administrador no se ven las claves", rows.Count > 0 ? Brand.Green : Brand.Muted);
        }

        void Read()
        {
            list.Clear(); st.Text = "Leyendo…"; bRead.Enabled = false;
            var th = Brand.Work(this, delegate ()
            {
                string dir = Path.Combine(Path.GetTempPath(), "gt_wifi_" + Guid.NewGuid().ToString("N").Substring(0, 8)); var res = new List<string[]>();
                try
                {
                    Directory.CreateDirectory(dir);
                    Sys.Out("netsh.exe", "wlan export profile key=clear folder=\"" + dir + "\"");
                    foreach (string f in Directory.GetFiles(dir, "*.xml")) { try { res.Add(ParseProfile(File.ReadAllText(f, Encoding.UTF8))); } catch { } }
                }
                catch { }
                finally { try { Directory.Delete(dir, true); } catch { } }
                UI(delegate
                {
                    rows = res.OrderBy(x => x[0], StringComparer.OrdinalIgnoreCase).ToList(); bRead.Enabled = true; Show2();
                    st.Text = rows.Count == 0 ? "No hay redes Wi-Fi guardadas (o el equipo no tiene Wi-Fi)" : "Listo";
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ REPARAR RED
    class NetRepairForm : ActionForm
    {
        public NetRepairForm() : base("Reparar red", "Diagnostica la conexión y restablece la pila de red", 1000, 700, 190)
        {
            StateProvider = State; VerdictProvider = Judge; BusyTitle = "Probando…"; BusyLine = "Probando el router, internet y los DNS";
            AddAction("Renovar IP", delegate (Action<string> l) { Sys.Run("ipconfig.exe", "/release", l); Sys.Run("ipconfig.exe", "/renew", l); l("Listo."); });
            AddAction("Vaciar caché DNS", delegate (Action<string> l) { Sys.Run("ipconfig.exe", "/flushdns", l); Sys.Run("ipconfig.exe", "/registerdns", l); });
            AddAction("Reiniciar adaptadores", delegate (Action<string> l)
            {
                foreach (var a in NetUtil.ActiveAdapters())
                {
                    l("Reiniciando " + a.Name + "…");
                    Sys.Run("netsh.exe", "interface set interface name=\"" + a.Name + "\" admin=disabled", l); Thread.Sleep(2500);
                    Sys.Run("netsh.exe", "interface set interface name=\"" + a.Name + "\" admin=enabled", l); Thread.Sleep(2500);
                }
            }, "Se cortará la conexión unos segundos (también si estás conectado por acceso remoto). ¿Continuar?");
            AddAction("Restablecer Winsock", delegate (Action<string> l) { Sys.Run("netsh.exe", "winsock reset", l); l("Requiere reiniciar el equipo."); }, "Restablece el catálogo Winsock. Requiere reiniciar. ¿Continuar?");
            AddAction("Restablecer TCP/IP", delegate (Action<string> l) { Sys.Run("netsh.exe", "int ip reset", l); Sys.Run("netsh.exe", "int ipv6 reset", l); l("Requiere reiniciar el equipo."); }, "Restablece la pila TCP/IP (la IP fija se pierde). Requiere reiniciar. ¿Continuar?");
            AddAction("Reparación completa", delegate (Action<string> l)
            {
                Sys.Run("ipconfig.exe", "/flushdns", l); Sys.Run("netsh.exe", "winsock reset", l); Sys.Run("netsh.exe", "int ip reset", l);
                Sys.Run("ipconfig.exe", "/release", l); Sys.Run("ipconfig.exe", "/renew", l); l("Terminado. Reinicia el equipo para aplicar todo.");
            }, "Hace todo: vaciar DNS, Winsock, TCP/IP, liberar y renovar IP. La IP fija se pierde y hay que reiniciar. ¿Continuar?", true, 170);
            AddAction("Abrir conexiones de red", delegate (Action<string> l) { try { Process.Start("ncpa.cpl"); } catch { } });
        }

        static string Fmt(long ms) { return ms >= 0 ? "✔ responde (" + ms + " ms)" : "✖ sin respuesta"; }

        List<Item> State()
        {
            var r = new List<Item>();
            string gw = "";
            foreach (var a in NetUtil.ActiveAdapters())
            {
                var ip = a.GetIPProperties(); string g = NetUtil.Gateway(a); if (gw == "" && g != "") gw = g;
                r.Add(new Item("Adaptadores activos", a.Name, NetUtil.Ipv4(a) + (g != "" ? "   puerta " + g : "") + "   DNS " + string.Join(", ", ip.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()).ToArray())));
            }
            if (r.Count == 0) r.Add(new Item("Adaptadores activos", "(ninguno)", "✖ sin conexión de red"));
            r.Add(new Item("Pruebas", "Puerta de enlace", gw == "" ? "✖ no hay puerta de enlace" : Fmt(NetUtil.PingMs(gw, 1500))));
            r.Add(new Item("Pruebas", "Internet (1.1.1.1)", Fmt(NetUtil.PingMs("1.1.1.1", 2000))));
            string dnsr; try { dnsr = Dns.GetHostAddresses("www.google.com").Length > 0 ? "✔ resuelve nombres" : "✖ no resuelve"; } catch { dnsr = "✖ no resuelve nombres (problema de DNS)"; }
            r.Add(new Item("Pruebas", "Resolución DNS", dnsr));
            string web;
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create("http://www.msftconnecttest.com/connecttest.txt"); rq.Timeout = 5000; rq.Proxy = null;
                using (var rs = (HttpWebResponse)rq.GetResponse()) web = rs.StatusCode == HttpStatusCode.OK ? "✔ acceso web correcto" : "⚠ respuesta " + (int)rs.StatusCode;
            }
            catch (Exception ex) { web = "✖ sin acceso web (" + ex.Message + ")"; }
            r.Add(new Item("Pruebas", "Acceso web", web));
            return r;
        }

        // ¿Hay internet? Se mira de lo más completo (web) a lo más básico (router) para decir dónde se corta
        static Verdict Judge(List<Item> r)
        {
            Func<string, bool> ok = delegate (string label) { var i = r.FirstOrDefault(x => x.Sec == "Pruebas" && x.Label == label); return i != null && i.Value.StartsWith("✔", StringComparison.Ordinal); };
            var ad = r.FirstOrDefault(x => x.Sec == "Adaptadores activos");
            string hint = ad == null || ad.Label == "(ninguno)" ? "" : ad.Label + "  ·  " + ad.Value;
            const string Q = "¿Hay internet?";
            if (ad == null || ad.Label == "(ninguno)") return new Verdict(3, "Sin red", "No hay ningún adaptador conectado", "Revisa el cable o el Wi-Fi, o usa «Reiniciar adaptadores»", Q, "NO");
            if (ok("Acceso web")) return new Verdict(1, "Con internet", "Router, internet y DNS responden bien", hint, Q, "SÍ");
            if (ok("Internet (1.1.1.1)") && !ok("Resolución DNS")) return new Verdict(2, "Problema de DNS", "Hay conexión, pero no se resuelven los nombres de las páginas", "Prueba «Vaciar caché DNS» o cambia el DNS con el Cambiador de DNS", Q, "A MEDIAS");
            if (ok("Internet (1.1.1.1)")) return new Verdict(2, "Internet a medias", "Responde internet pero las páginas no cargan (proxy, portal cautivo o firewall)", hint, Q, "A MEDIAS");
            if (ok("Puerta de enlace")) return new Verdict(3, "Sin internet", "Llega al router, pero el router no sale a internet", "Reinicia el módem o revisa el servicio del proveedor", Q, "NO");
            return new Verdict(3, "Sin internet", "Ni siquiera responde el router", "Revisa el cable o el Wi-Fi; si sigue, usa «Reparación completa»", Q, "NO");
        }
    }

    // ============================================================ CAMBIADOR DE MAC
    // (antes era el programa aparte MacChanger.exe). Escribe «NetworkAddress» en la clave del adaptador, lo reinicia
    // y comprueba que Windows reporte la MAC pedida. Restaurar = borrar ese valor.
    class MacForm : ToolBase
    {
        const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        class Ad { public string Name = "", Desc = "", Mac = "", Guid = "", Status = "", Red = "", Perm = ""; }

        CardList lv; TextBox tMac; Button bApply, bRestore, bRandom, bRefresh; Label st, lSel, aviso;
        List<Ad> ads = new List<Ad>(); bool busy;
        static readonly Random rnd = new Random();
        static readonly Color Ok = Color.FromArgb(21, 122, 58), Warn = Color.FromArgb(154, 103, 0), Err = Color.FromArgb(179, 38, 30);

        public MacForm() : base("Cambiador de MAC", "Elige un adaptador, escribe la nueva MAC (o una aleatoria) y se verifica el cambio", 1100, 700)
        {
            lv = new CardList(Sc) { Radio = true, MinCardWidth = 400 };
            var host = new Panel { Dock = DockStyle.Fill }; host.Controls.Add(lv);

            var edit = new Panel { Dock = DockStyle.Bottom, Height = Sc(164) };
            var l1 = new Label { Text = "Adaptador", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(12), Sc(10)) };
            lSel = new Label { Text = "Elige uno en la lista", AutoSize = true, Font = new Font(Brand.Body(9.5f), FontStyle.Bold), ForeColor = Brand.Dark, Location = new Point(Sc(100), Sc(9)) };
            var l2 = new Label { Text = "Nueva MAC", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(12), Sc(44)) };
            tMac = new TextBox { Location = new Point(Sc(100), Sc(39)), Width = Sc(190), Font = new Font("Consolas", 11.5f), BorderStyle = BorderStyle.FixedSingle, MaxLength = 17 };
            bRandom = Btn("Aleatoria", false, 100); bRandom.Location = new Point(Sc(300), Sc(38));
            var l3 = new Label { Text = "12 dígitos hexadecimales; el primer byte debe ser par (ej. 02, 06, 0A, 0E).", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8.25f), Location = new Point(Sc(412), Sc(45)) };
            aviso = new Label { Location = new Point(Sc(12), Sc(76)), Size = new Size(Sc(870), Sc(36)), Font = Brand.Body(9f) };
            bApply = Btn("Aplicar cambio", true, 140); bRestore = Btn("Restaurar original", false, 150); bRefresh = Btn("Actualizar lista", false, 130);
            bApply.Location = new Point(Sc(12), Sc(120)); bRestore.Location = new Point(Sc(160), Sc(120));
            edit.Controls.AddRange(new Control[] { l1, lSel, l2, tMac, bRandom, l3, aviso, bApply, bRestore, bRefresh });
            Action place = delegate { bRefresh.Location = new Point(edit.ClientSize.Width - Sc(12) - bRefresh.Width, Sc(120)); aviso.Width = edit.ClientSize.Width - Sc(24); };
            edit.Resize += delegate { place(); };

            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
            Compose(host, edit, st); place();

            tMac.TextChanged += delegate { RefreshUi(); };
            bRandom.Click += delegate { tMac.Text = Format(RandomMac()); };
            bRefresh.Click += delegate { Cargar(null); };
            bApply.Click += delegate { var a = Sel(); string m = Valid(tMac.Text); if (a != null && m != null) Ejecutar(a, m); };
            bRestore.Click += delegate
            {
                var a = Sel();
                if (a != null && GigaBox.Show(this, "¿Volver a la MAC original de «" + a.Name + "»?", "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Ejecutar(a, null);
            };
            Shown += delegate { Cargar(null); };
            RefreshUi();
        }

        // ------------------------------------------------------------ logica
        static string Norm(string mac) { return System.Text.RegularExpressions.Regex.Replace(mac ?? "", @"[-:.\s]", "").ToUpperInvariant(); }
        static string Valid(string t)
        {
            string m = Norm(t);
            if (!System.Text.RegularExpressions.Regex.IsMatch(m, "^[0-9A-F]{12}$")) return null;
            return (Convert.ToInt32(m.Substring(0, 2), 16) & 1) != 0 ? null : m;                 // multicast no permitida
        }
        static string Format(string m12) { return string.Join("-", Enumerable.Range(0, 6).Select(i => m12.Substring(i * 2, 2)).ToArray()); }
        // Administrada localmente y unicast: segundo digito 2, 6, A o E (lo exigen muchos adaptadores Wi-Fi)
        static string RandomMac()
        {
            const string hex = "0123456789ABCDEF"; var sb = new StringBuilder();
            lock (rnd) { sb.Append(hex[rnd.Next(16)]).Append("26AE"[rnd.Next(4)]); for (int i = 0; i < 10; i++) sb.Append(hex[rnd.Next(16)]); }
            return sb.ToString();
        }
        static string Origen(Ad a) { string p = Norm(a.Perm); return p == "" ? "—" : (Norm(a.Mac) == p ? "Original" : "Modificada"); }
        static string Estado(Ad a)
        {
            if (a.Status == "Up") return a.Red != "" ? "Conectado · " + a.Red : "Enlace activo, sin red";
            return a.Status == "Disconnected" ? "Desconectado" : a.Status;
        }

        static List<Ad> Listar(out string err)
        {
            string o = Ps.Out("$p=@{}; Get-NetConnectionProfile -ErrorAction SilentlyContinue | ForEach-Object { $p[[int]$_.InterfaceIndex]=$_.Name }; " +
                "Get-NetAdapter | ForEach-Object { ($_.Name, $_.InterfaceDescription, $_.MacAddress, $_.InterfaceGuid, $_.Status, $p[[int]$_.ifIndex], $_.PermanentAddress) -join \"`t\" }", 60000, out err);
            var l = new List<Ad>();
            foreach (string line in o.Split('\n'))
            {
                string[] c = line.TrimEnd('\r').Split('\t'); if (c.Length < 7 || c[3].Trim() == "") continue;
                l.Add(new Ad { Name = c[0], Desc = c[1], Mac = c[2].Trim(), Guid = c[3].Trim(), Status = c[4].Trim(), Red = c[5].Trim(), Perm = c[6].Trim() });
            }
            return l;
        }

        // mac12 = null borra el valor (vuelve a la MAC de fabrica)
        static void EscribirMac(string guid, string mac12)
        {
            using (var hk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
            using (var raiz = hk.OpenSubKey(ClassKey))
            {
                if (raiz != null)
                    foreach (string sub in raiz.GetSubKeyNames())
                    {
                        if (!sub.All(char.IsDigit)) continue;
                        try
                        {
                            using (var k = raiz.OpenSubKey(sub))
                                if (k == null || !string.Equals(Convert.ToString(k.GetValue("NetCfgInstanceId")), guid, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        catch { continue; }                                                       // subclaves sin permiso de lectura
                        using (var k = raiz.OpenSubKey(sub, true))
                        {
                            if (mac12 == null) k.DeleteValue("NetworkAddress", false);
                            else k.SetValue("NetworkAddress", mac12, Microsoft.Win32.RegistryValueKind.String);
                        }
                        return;
                    }
            }
            throw new Exception("No se encontró la clave del adaptador en el registro.");
        }

        // ------------------------------------------------------------ interfaz
        Ad Sel() { var c = lv.Selected; return c == null ? null : (Ad)c.Data; }

        void RefreshUi()
        {
            var a = Sel(); bool hay = !busy && a != null; string t = tMac.Text.Trim();
            lSel.Text = a == null ? "Elige uno en la lista" : a.Name + "  ·  " + a.Desc;
            tMac.ForeColor = t == "" || Valid(t) != null ? Brand.Dark : Err;
            bApply.Enabled = hay && Valid(t) != null; bRestore.Enabled = hay; bRandom.Enabled = hay; bRefresh.Enabled = !busy; lv.Enabled = !busy;
        }

        void Aviso(Color c, string t) { aviso.ForeColor = c; aviso.Text = t; }

        void Llenar(List<Ad> lista, string selGuid)
        {
            ads = lista; lv.SuspendLayout(); lv.Clear();
            bool any = false;
            foreach (var a in lista)
            {
                bool up = a.Status == "Up"; string org = Origen(a);
                bool sel = selGuid != null && string.Equals(a.Guid, selGuid, StringComparison.OrdinalIgnoreCase); any |= sel;
                var c = lv.Add(a.Name, "MAC " + (Norm(a.Mac).Length == 12 ? Format(Norm(a.Mac)) : "—") + "  ·  " + a.Desc, "", a, sel);
                c.SetRight(org == "—" ? "" : org, org == "Modificada" ? 1 : 0);
                c.SetBadge(Estado(a), up ? 1 : 0);
                if (!up) c.Enabled = true;
                c.CheckedChanged += delegate { if (c.Checked) { var s = Sel(); if (s != null) tMac.Text = s.Mac; aviso.Text = ""; } RefreshUi(); };
            }
            // si no había ninguno elegido, se preselecciona el primero con conexión activa
            if (!any) { var first = lv.Cards.FirstOrDefault(c => ((Ad)c.Data).Status == "Up") ?? lv.Cards.FirstOrDefault(); if (first != null) first.Checked = true; }
            lv.ResumeLayout(); lv.Fit(); RefreshUi();
        }

        void Cargar(string selGuid)
        {
            if (busy) return;
            if (selGuid == null) { var s = Sel(); if (s != null) selGuid = s.Guid; }
            busy = true; RefreshUi(); st.Text = "Leyendo adaptadores…";
            var th = Brand.Work(this, delegate ()
            {
                string err; List<Ad> l; try { l = Listar(out err); } catch (Exception ex) { l = new List<Ad>(); err = ex.Message; }
                UI(delegate
                {
                    busy = false; Llenar(l, selGuid);
                    if (l.Count == 0 && err != "") { st.Text = ""; Aviso(Err, "No se pudieron listar los adaptadores: " + err); }
                    else st.Text = l.Count + " adaptador(es) encontrado(s).";
                });
            });
            th.IsBackground = true; th.Start();
        }

        void Ejecutar(Ad a, string mac12)
        {
            if (busy) return;
            string antes = Norm(a.Mac);
            busy = true; RefreshUi(); aviso.Text = ""; st.Text = "Aplicando en «" + a.Name + "»… la conexión se cortará unos segundos.";
            var th = Brand.Work(this, delegate ()
            {
                string error = null, e; Ad nuevo = null; List<Ad> lista = null;
                try
                {
                    EscribirMac(a.Guid, mac12);
                    string n = Ps.Q(a.Name);
                    Ps.Out("Disable-NetAdapter -Name '" + n + "' -Confirm:$false; Start-Sleep -Seconds 2; Enable-NetAdapter -Name '" + n + "' -Confirm:$false", 90000, out e);
                    if (e != "") error = e;
                    for (int i = 0; i < 15; i++)                                                 // espera a que el adaptador vuelva a estar activo
                    {
                        lista = Listar(out e);
                        nuevo = lista.FirstOrDefault(x => string.Equals(x.Guid, a.Guid, StringComparison.OrdinalIgnoreCase));
                        if (nuevo != null && nuevo.Status == "Up") break;
                        Thread.Sleep(1000);
                    }
                }
                catch (Exception ex) { error = ex.Message; }
                UI(delegate
                {
                    busy = false; st.Text = "";
                    if (lista != null) Llenar(lista, a.Guid); else RefreshUi();
                    if (nuevo == null) { Aviso(Err, error ?? "El adaptador no volvió a aparecer tras reiniciarlo."); return; }
                    string actual = Norm(nuevo.Mac), perm = Norm(nuevo.Perm);
                    bool logrado = mac12 != null ? actual == mac12 : (perm != "" ? actual == perm : actual != antes);
                    if (logrado)
                    {
                        tMac.Text = Format(actual);
                        Aviso(Ok, "Verificado: " + (mac12 != null ? "MAC cambiada" : "MAC original restaurada") + ". Windows reporta " + Format(actual) + ".\nEstado: " + Estado(nuevo) + ".");
                    }
                    else
                        Aviso(Warn, "La MAC no cambió: se esperaba " + (mac12 != null ? Format(mac12) : "la MAC original") + " y Windows reporta " + (actual.Length == 12 ? Format(actual) : "ninguna") + ". " +
                            (error != null ? error : "El controlador de este adaptador probablemente ignora el cambio (común en Wi-Fi, Bluetooth y adaptadores virtuales)."));
                });
            });
            th.IsBackground = true; th.Start();
        }
    }

    // ============================================================ DETECTOR DE CGNAT
    // Averigua si el proveedor comparte la IP pública entre varios clientes (CGNAT), lo que impide abrir puertos
    // (cámaras/DVR, servidores, escritorio remoto). Cruza cuatro pruebas:
    //  1. IP pública vista desde internet (y el proveedor)
    //  2. IP WAN del router preguntada por UPnP (la prueba más segura si el router la tiene activa)
    //  3. En qué salto responde nuestra propia IP pública (salto 1 = la tiene el router)
    //  4. Ruta hacia internet: un salto en 100.64.0.0/10 es CGNAT seguro
    class CgnatForm : ToolBase
    {
        public class Res
        {
            public string LocalIp = "", Adapter = "", Gw = "", PubIp = "", Isp = "", Upnp, UpnpDev = "", V6 = "";
            public string[] Hops = new string[9];      // índice = salto (TTL); [0] sin usar
            public int SelfHop = -1;                    // salto en que responde la IP pública (-1 = no responde)
            public string Verdict = "", Detail = "", Advice = ""; public int Kind;   // 0 sin datos, 1 bien, 2 aviso, 3 CGNAT
        }

        CardList list; VerdictBanner strip; Label advice, st; Button bRun, bCopy; Res last; bool busy;
        static readonly Color Warn = Color.FromArgb(158, 92, 0);

        public CgnatForm() : base("Detector de CGNAT", "Comprueba si el proveedor comparte tu IP pública (CGNAT): con CGNAT no se pueden abrir puertos", 1100, 640)
        {
            strip = new VerdictBanner(Sc);
            list = new CardList(Sc) { MinCardWidth = 440, MaxColumns = 2 };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(150) };
            advice = new Label { Location = new Point(Sc(14), Sc(6)), Height = Sc(98), Font = Brand.Body(9.5f), ForeColor = Brand.Dark };
            bRun = Btn("Volver a probar", true, 150); bCopy = Btn("Copiar informe", false, 140);
            st = new Label { AutoSize = false, AutoEllipsis = true, Height = Sc(18), ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(14), Sc(118)) };
            bar.Controls.AddRange(new Control[] { advice, bRun, bCopy, st });
            Action place = delegate
            {
                int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRun, bCopy }) { x -= b.Width; b.Location = new Point(x, Sc(110)); x -= Sc(8); }
                advice.Width = bar.ClientSize.Width - Sc(28); st.Width = Math.Max(Sc(60), x - Sc(14));
            };
            bar.Resize += delegate { place(); };
            Compose(list, bar, strip); place();
            bRun.Click += delegate { Run(); };
            bCopy.Click += delegate { if (last != null) { Clipboard.SetText(Report(last)); st.Text = "Informe copiado"; } };
            Shown += delegate { Run(); };
        }

        // ------------------------------------------------------------ clasificación de direcciones
        // 0 pública, 1 CGNAT (100.64.0.0/10), 2 privada (RFC 1918), 3 especial o no válida
        public static int Cls(string ip)
        {
            IPAddress a; if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out a) || a.AddressFamily != AddressFamily.InterNetwork) return 3;
            var b = a.GetAddressBytes();
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return 1;
            if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)) return 2;
            if (b[0] == 0 || b[0] == 127 || (b[0] == 169 && b[1] == 254) || b[0] >= 224) return 3;
            return 0;
        }
        static string ClsName(int c) { return c == 0 ? "pública" : c == 1 ? "rango CGNAT" : c == 2 ? "privada" : "especial"; }

        // ------------------------------------------------------------ pruebas
        static string Http(string url, int timeout)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;     // TLS 1.2
                var rq = (HttpWebRequest)WebRequest.Create(url); rq.Timeout = timeout; rq.ReadWriteTimeout = timeout; rq.Proxy = null; rq.UserAgent = "CajaGigaTech";
                using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) return sr.ReadToEnd();
            }
            catch { return ""; }
        }

        // IP pública y proveedor. ip-api.com da también el nombre del proveedor; si falla, otros servicios solo con la IP
        static void PublicIp(Res r)
        {
            string j = Http("http://ip-api.com/json/?fields=status,query,isp,org,as", 5000);
            var m = System.Text.RegularExpressions.Regex.Match(j, "\"query\"\\s*:\\s*\"([0-9.]+)\"");
            if (m.Success)
            {
                r.PubIp = m.Groups[1].Value;
                var isp = System.Text.RegularExpressions.Regex.Match(j, "\"isp\"\\s*:\\s*\"([^\"]*)\""); var asn = System.Text.RegularExpressions.Regex.Match(j, "\"as\"\\s*:\\s*\"([^\"]*)\"");
                r.Isp = (isp.Success ? isp.Groups[1].Value : "") + (asn.Success && asn.Groups[1].Value != "" ? "  ·  " + asn.Groups[1].Value : "");
                return;
            }
            foreach (string u in new[] { "https://api.ipify.org", "https://checkip.amazonaws.com", "https://icanhazip.com" })
            {
                string t = Http(u, 5000).Trim(); IPAddress a;
                if (IPAddress.TryParse(t, out a) && a.AddressFamily == AddressFamily.InterNetwork) { r.PubIp = t; return; }
            }
        }

        // Dirección que responde en un salto: la del equipo que descarta el paquete (TTL agotado) o la del destino si llega
        static string Hop(string target, int ttl, out bool reached)
        {
            reached = false;
            for (int t = 0; t < 2; t++)
                try
                {
                    using (var p = new Ping())
                    {
                        var r = p.Send(target, 1200, new byte[32], new PingOptions(ttl, true));
                        if (r.Status == IPStatus.Success) { reached = true; return r.Address.ToString(); }
                        if (r.Status == IPStatus.TtlExpired) return r.Address.ToString();
                    }
                }
                catch { }
            return "";
        }

        static void Route(Res r)
        {
            var hops = new string[9]; var done = new bool[9];
            Parallel.For(1, 9, delegate (int ttl) { bool ok; hops[ttl] = Hop("8.8.8.8", ttl, out ok); done[ttl] = ok; });
            for (int i = 1; i < 9; i++) { r.Hops[i] = hops[i]; if (done[i]) { for (int j = i + 1; j < 9; j++) r.Hops[j] = ""; break; } }
        }

        // Salto en el que responde nuestra propia IP pública: si es el 1, el router la tiene; si es más lejos, hay otro NAT en medio
        static void SelfHop(Res r)
        {
            if (r.PubIp == "") return;
            var ok = new bool[6];
            Parallel.For(1, 6, delegate (int ttl) { bool reached; Hop(r.PubIp, ttl, out reached); ok[ttl] = reached; });
            for (int i = 1; i < 6; i++) if (ok[i]) { r.SelfHop = i; return; }
        }

        // IP WAN del router por UPnP (SSDP + SOAP GetExternalIPAddress)
        static void Upnp(Res r)
        {
            var locs = new List<string>();
            try
            {
                IPAddress local; if (!IPAddress.TryParse(r.LocalIp, out local)) local = IPAddress.Any;
                using (var u = new UdpClient(new IPEndPoint(local, 0)))
                {
                    var ep = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                    foreach (string stt in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
                                                   "urn:schemas-upnp-org:service:WANIPConnection:1", "urn:schemas-upnp-org:service:WANPPPConnection:1" })
                    {
                        byte[] q = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nST: " + stt + "\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\n\r\n");
                        u.Send(q, q.Length, ep);
                    }
                    var end = DateTime.Now.AddSeconds(3);
                    while (DateTime.Now < end)
                    {
                        if (u.Available == 0) { Thread.Sleep(50); continue; }
                        var from = new IPEndPoint(IPAddress.Any, 0); string resp = Encoding.ASCII.GetString(u.Receive(ref from));
                        var m = System.Text.RegularExpressions.Regex.Match(resp, @"^LOCATION:\s*(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);
                        if (m.Success && !locs.Contains(m.Groups[1].Value)) locs.Add(m.Groups[1].Value);
                    }
                }
            }
            catch { }
            // primero el que está en la puerta de enlace (si hay doble NAT, el otro router no interesa)
            foreach (string loc in locs.OrderBy(l => { try { return new Uri(l).Host == r.Gw ? 0 : 1; } catch { return 1; } }))
            {
                try
                {
                    string xml = Http(loc, 4000); if (xml == "") continue;
                    var d = new XmlDocument(); d.LoadXml(xml);
                    var baseN = d.SelectSingleNode("//*[local-name()='URLBase']");
                    var uri = new Uri(baseN != null && baseN.InnerText.Trim() != "" ? baseN.InnerText.Trim() : loc);
                    var fn = d.SelectSingleNode("//*[local-name()='device']/*[local-name()='friendlyName']"); var mn = d.SelectSingleNode("//*[local-name()='device']/*[local-name()='modelName']");
                    foreach (XmlNode s in d.SelectNodes("//*[local-name()='service']"))
                    {
                        var tN = s.SelectSingleNode("*[local-name()='serviceType']"); var cN = s.SelectSingleNode("*[local-name()='controlURL']");
                        if (tN == null || cN == null) continue; string type = tN.InnerText.Trim();
                        if (type.IndexOf("WANIPConnection", StringComparison.OrdinalIgnoreCase) < 0 && type.IndexOf("WANPPPConnection", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string ip = Soap(new Uri(uri, cN.InnerText.Trim()), type);
                        if (ip == "" || ip == "0.0.0.0") continue;
                        r.Upnp = ip;
                        r.UpnpDev = (fn != null ? fn.InnerText.Trim() : "") + (mn != null && (fn == null || fn.InnerText.Trim() != mn.InnerText.Trim()) ? "  ·  " + mn.InnerText.Trim() : "");
                        if (r.UpnpDev == "") r.UpnpDev = uri.Host;
                        return;
                    }
                }
                catch { }
            }
        }

        static string Soap(Uri ctl, string type)
        {
            try
            {
                string body = "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                              "<s:Body><u:GetExternalIPAddress xmlns:u=\"" + type + "\"></u:GetExternalIPAddress></s:Body></s:Envelope>";
                var rq = (HttpWebRequest)WebRequest.Create(ctl); rq.Method = "POST"; rq.Timeout = 4000; rq.Proxy = null; rq.ServicePoint.Expect100Continue = false;
                rq.ContentType = "text/xml; charset=\"utf-8\""; rq.Headers.Add("SOAPAction", "\"" + type + "#GetExternalIPAddress\"");
                byte[] b = Encoding.UTF8.GetBytes(body); rq.ContentLength = b.Length;
                using (var s = rq.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream()))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(sr.ReadToEnd(), "<NewExternalIPAddress>\\s*([0-9.]*)\\s*</NewExternalIPAddress>");
                    return m.Success ? m.Groups[1].Value : "";
                }
            }
            catch { return ""; }
        }

        static void Local(Res r)
        {
            var ads = NetUtil.ActiveAdapters();
            var a = ads.FirstOrDefault(n => NetUtil.Gateway(n) != "") ?? ads.FirstOrDefault();
            if (a != null) { r.LocalIp = NetUtil.Ipv4(a); r.Gw = NetUtil.Gateway(a); r.Adapter = a.Name + "  ·  " + a.Description; }
            // IPv6 global (2000::/3): con CGNAT en IPv4, el acceso remoto por IPv6 puede seguir funcionando
            try
            {
                foreach (var n in ads)
                    foreach (var ua in n.GetIPProperties().UnicastAddresses)
                    {
                        var ad = ua.Address; if (ad.AddressFamily != AddressFamily.InterNetworkV6) continue;
                        byte b0 = ad.GetAddressBytes()[0];
                        if ((b0 & 0xE0) == 0x20 && !ad.ToString().StartsWith("2001:0:") && !ad.ToString().StartsWith("2002:")) { r.V6 = ad.ToString(); return; }   // sin Teredo ni 6to4
                    }
            }
            catch { }
        }

        public static Res Probe()
        {
            var r = new Res(); Local(r);
            var t1 = Task.Factory.StartNew(delegate { PublicIp(r); });
            var t2 = Task.Factory.StartNew(delegate { Upnp(r); });
            var t3 = Task.Factory.StartNew(delegate { Route(r); });
            t1.Wait(); var t4 = Task.Factory.StartNew(delegate { SelfHop(r); });
            Task.WaitAll(t2, t3, t4);
            Decide(r); return r;
        }

        // ------------------------------------------------------------ veredicto
        public static void Decide(Res r)
        {
            string h2 = r.Hops[2] ?? ""; int c2 = h2 == "" ? -1 : Cls(h2);
            string cgHop = r.Hops.Skip(1).FirstOrDefault(h => !string.IsNullOrEmpty(h) && Cls(h) == 1);
            const string NoPorts = "Con CGNAT no se pueden abrir puertos: no funcionan desde fuera las cámaras/DVR por IP, servidores de juegos, escritorio remoto directo ni el NAS. " +
                                   "Solución: pedir al proveedor una IP pública (a veces es gratis o tiene un costo pequeño), o usar servicios que no necesitan abrir puertos (P2P/nube de las cámaras, Tailscale, ZeroTier, AnyDesk).";
            const string DoubleNat = "Hay dos routers haciendo NAT. Para abrir puertos: pon el módem del proveedor en modo puente (bridge), o pon tu router en la DMZ del módem, o abre el puerto en los dos.";
            const string Ok = "Se pueden abrir puertos (redirección) en el router. Si la IP pública cambia al reiniciar el módem, usa un DDNS (No-IP, DuckDNS o el del propio router).";

            if (r.LocalIp == "" && r.PubIp == "") { Set(r, 0, "Sin red", "No hay ningún adaptador con conexión ni respuesta de internet.", "Revisa el cable o el Wi-Fi y vuelve a probar."); return; }
            if (r.PubIp != "" && r.LocalIp == r.PubIp) { Set(r, 1, "Sin NAT", "Este equipo tiene directamente la IP pública " + r.PubIp + " (módem en modo puente o conexión directa).", "No hay NAT: los puertos llegan directo a esta PC. Asegúrate de tener el Firewall de Windows activo."); return; }

            if (r.Upnp != null)
            {
                int cu = Cls(r.Upnp);
                if (r.Upnp == r.PubIp) { Set(r, 1, "Sin CGNAT", "El router tiene la IP pública " + r.PubIp + " (confirmado: el router lo informó por UPnP).", Ok); return; }
                if (cu == 1) { Set(r, 3, "CGNAT", "El router recibe " + r.Upnp + ", una dirección del rango CGNAT (100.64.0.0/10) del proveedor. La IP pública " + (r.PubIp != "" ? r.PubIp + " " : "") + "la comparten varios clientes (confirmado por UPnP).", NoPorts); return; }
                if (cu == 2)
                {
                    if (cgHop != null) { Set(r, 3, "CGNAT", "Doble NAT y además CGNAT: el router recibe " + r.Upnp + " (privada) y la ruta pasa por " + cgHop + ", del rango CGNAT del proveedor.", NoPorts); return; }
                    if (r.SelfHop >= 3) { Set(r, 3, "CGNAT", "El router recibe " + r.Upnp + " (privada) y tu IP pública " + r.PubIp + " la tiene un equipo del proveedor a " + r.SelfHop + " saltos: es compartida.", NoPorts); return; }
                    if (r.SelfHop == 2) { Set(r, 2, "Doble NAT", "El router recibe " + r.Upnp + " (privada) de otro equipo, que sí tiene la IP pública " + r.PubIp + " (responde en el salto 2). Si ese equipo es el módem de tu casa, no es CGNAT.", DoubleNat); return; }
                    Set(r, 3, "CGNAT probable", "El router recibe una IP privada (" + r.Upnp + ") y la IP pública " + r.PubIp + " no responde en ningún equipo cercano: lo más probable es que el proveedor haga NAT (CGNAT).", NoPorts); return;
                }
                if (cu == 0 && r.PubIp != "") { Set(r, 3, "CGNAT", "El router tiene " + r.Upnp + " pero internet te ve como " + r.PubIp + ": el proveedor traduce la dirección (IP compartida). Si en esta PC hay una VPN o proxy activos, apágalos y vuelve a probar.", NoPorts); return; }
            }

            if (r.PubIp == "")
            {
                if (cgHop != null) { Set(r, 3, "CGNAT", "La ruta pasa por " + cgHop + ", del rango CGNAT (100.64.0.0/10). No se pudo obtener la IP pública.", NoPorts); return; }
                Set(r, 0, "Sin datos", "No se pudo obtener la IP pública: parece que no hay internet o algo bloquea la consulta.", "Revisa la conexión con «Reparar red» y vuelve a probar."); return;
            }
            if (r.SelfHop == 1) { Set(r, 1, "Sin CGNAT", "El router responde en tu IP pública " + r.PubIp + ": la tiene él directamente.", Ok); return; }
            if (cgHop != null) { Set(r, 3, "CGNAT", "La ruta hacia internet pasa por " + cgHop + ", una dirección del rango reservado para CGNAT (100.64.0.0/10). Tu IP pública " + r.PubIp + " es compartida.", NoPorts); return; }
            if (r.SelfHop >= 3) { Set(r, 3, "CGNAT", "Tu IP pública " + r.PubIp + " no la tiene tu router: responde un equipo del proveedor a " + r.SelfHop + " saltos" + (c2 == 2 ? ", después de una red privada (" + h2 + ")" : "") + ". Esa IP es compartida con otros clientes.", NoPorts); return; }
            if (r.SelfHop == 2) { Set(r, 2, "Doble NAT", "Tu IP pública " + r.PubIp + " la tiene el equipo del salto 2 (" + (h2 != "" ? h2 : "sin nombre") + "), no tu router. Si ese equipo es el módem de tu casa, no es CGNAT.", DoubleNat); return; }
            if (c2 == 2) { Set(r, 3, "CGNAT probable", "Después del router, el siguiente salto (" + h2 + ") es una dirección privada y tu IP pública " + r.PubIp + " no responde en ningún equipo cercano. El router no responde por UPnP, así que no se pudo confirmar al 100 %.", NoPorts + " Para confirmarlo: activa UPnP en el router y vuelve a probar, o mira la «IP WAN» en la página del router."); return; }
            if (c2 == 0) { Set(r, 1, "Probablemente sin CGNAT", "Después del router la ruta sale directo a internet (" + h2 + " es pública). No se pudo confirmar: el router no responde por UPnP ni en su IP pública.", Ok + " Para confirmarlo: compara la «IP WAN» en la página del router con " + r.PubIp + "."); return; }
            Set(r, 0, "Sin determinar", "Las pruebas no fueron concluyentes (el router no responde por UPnP ni a los pings con tiempo de vida limitado).", "Entra a la página del router y compara su «IP WAN» con " + r.PubIp + ": si son iguales no hay CGNAT; si empieza por 100.64–100.127 o es privada (10., 172.16–31., 192.168.), sí.");
        }

        static void Set(Res r, int kind, string verdict, string detail, string adv)
        {
            r.Kind = kind; r.Verdict = verdict; r.Detail = detail;
            r.Advice = adv + (kind >= 2 && r.V6 != "" ? " Este equipo tiene IPv6 pública: el acceso remoto por IPv6 sí puede funcionar." : "");
        }

        static string RouteText(Res r)
        {
            var l = r.Hops.Skip(1).TakeWhile(h => h != null).ToList();
            while (l.Count > 0 && l[l.Count - 1] == "") l.RemoveAt(l.Count - 1);
            return l.Count == 0 ? "" : string.Join("  →  ", l.Select(h => h == "" ? "*" : h).ToArray());
        }

        public static string Report(Res r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Detector de CGNAT · " + Environment.MachineName + " · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            sb.AppendLine("Resultado: " + r.Verdict); sb.AppendLine(r.Detail); sb.AppendLine();
            sb.AppendLine("IP de este equipo:   " + r.LocalIp + "  (" + r.Adapter + ")");
            sb.AppendLine("Router:              " + r.Gw);
            sb.AppendLine("IP pública:          " + (r.PubIp == "" ? "no se pudo obtener" : r.PubIp) + (r.Isp != "" ? "  ·  " + r.Isp : ""));
            sb.AppendLine("IP WAN del router:   " + (r.Upnp == null ? "el router no responde por UPnP" : r.Upnp + " (" + ClsName(Cls(r.Upnp)) + ")  ·  " + r.UpnpDev));
            sb.AppendLine("IP pública responde: " + (r.SelfHop < 0 ? "no responde" : "en el salto " + r.SelfHop));
            sb.AppendLine("Ruta a 8.8.8.8:      " + RouteText(r));
            sb.AppendLine("IPv6 pública:        " + (r.V6 == "" ? "no" : r.V6));
            sb.AppendLine(); sb.AppendLine(r.Advice);
            return sb.ToString();
        }

        // ------------------------------------------------------------ interfaz
        void Run()
        {
            if (busy) return; busy = true; bRun.Enabled = false; bCopy.Enabled = false;
            list.Clear(); list.Note("Probando: IP pública, router (UPnP) y ruta hacia internet…  (unos 10 segundos)");
            strip.Busy("Probando…", "Probando la conexión… (unos segundos)", "IP pública, router y ruta hacia internet"); advice.Text = ""; st.Text = "";
            var th = Brand.Work(this, delegate ()
            {
                Res r; try { r = Probe(); } catch (Exception ex) { r = new Res(); Set(r, 0, "Error", ex.Message, ""); }
                UI(delegate { busy = false; bRun.Enabled = true; bCopy.Enabled = true; Show2(r); });
            });
            th.IsBackground = true; th.Start();
        }

        SelCard Card(string title, string sub, string glyph, string right, int rightKind, string copy)
        {
            var c = list.AddAction(title, sub, glyph, delegate { if (!string.IsNullOrEmpty(copy)) { Clipboard.SetText(copy); st.Text = "Copiado: " + copy; } });
            c.SetRight(right, rightKind); return c;
        }

        void Show2(Res r)
        {
            last = r;
            strip.Set(new Verdict(r.Kind, r.Verdict, r.Kind == 3 ? "Tu IP pública es compartida con otros clientes" : r.Kind == 2 ? "Hay dos routers haciendo NAT en tu red" : r.Kind == 1 ? "Tu conexión tiene IP pública propia" : r.Detail,
                      r.PubIp == "" ? "" : "IP pública " + r.PubIp + (r.Isp != "" ? "  ·  " + r.Isp : ""),
                      "¿Abrir puertos?", r.Kind == 3 ? "NO" : r.Kind == 2 ? "CON UN PASO EXTRA" : r.Kind == 1 ? "SÍ" : ""));
            advice.ForeColor = Brand.Dark; advice.Text = (r.Kind == 0 ? "" : r.Detail + "\n\n") + r.Advice;

            list.SuspendLayout(); list.Clear();
            list.Header("Pruebas");
            Card("Este equipo", r.Adapter == "" ? "sin adaptador con red" : r.Adapter, "", r.LocalIp == "" ? "—" : r.LocalIp, 0, r.LocalIp);
            Card("Router (puerta de enlace)", r.Gw == "" ? "no hay puerta de enlace" : "el primer equipo hacia internet", "", r.Gw == "" ? "—" : r.Gw, 0, r.Gw);
            Card("IP pública", r.PubIp == "" ? "no se pudo consultar (¿hay internet?)" : (r.Isp != "" ? r.Isp : "cómo te ve internet"), "", r.PubIp == "" ? "—" : r.PubIp, r.PubIp == "" ? 3 : 0, r.PubIp);
            int cu = r.Upnp == null ? -1 : Cls(r.Upnp);
            var cw = Card("IP WAN del router (UPnP)", r.Upnp == null ? "el router no responde por UPnP (apagado o no lo tiene)" : r.UpnpDev, "",
                          r.Upnp ?? "—", r.Upnp == null ? 0 : (r.Upnp == r.PubIp ? 1 : 3), r.Upnp);
            if (cu >= 0) cw.SetBadge(r.Upnp == r.PubIp ? "Igual a la pública" : ClsName(cu), r.Upnp == r.PubIp ? 1 : cu == 2 ? 2 : 3);
            var cs = Card("Tu IP pública dentro de tu red", "en qué salto responde: 1 = la tiene tu router", "",
                          r.PubIp == "" ? "—" : r.SelfHop < 0 ? "no responde" : "salto " + r.SelfHop, r.SelfHop == 1 ? 1 : r.SelfHop == 2 ? 2 : r.SelfHop > 2 ? 3 : 0, null);
            if (r.SelfHop == 1) cs.SetBadge("El router la tiene", 1); else if (r.SelfHop == 2) cs.SetBadge("Hay otro NAT antes", 2); else if (r.SelfHop > 2) cs.SetBadge("Está en la red del proveedor", 3);
            string rt = RouteText(r); string cg = r.Hops.Skip(1).FirstOrDefault(h => !string.IsNullOrEmpty(h) && Cls(h) == 1);
            var cr = Card("Ruta hacia internet", rt == "" ? "sin respuesta de los saltos" : rt, "", "", 0, rt);
            if (cg != null) cr.SetBadge("Pasa por " + cg + " (CGNAT)", 3);
            else if (!string.IsNullOrEmpty(r.Hops[2])) cr.SetBadge("Salto 2: " + ClsName(Cls(r.Hops[2])), Cls(r.Hops[2]) == 0 ? 1 : 2);
            Card("IPv6", r.V6 == "" ? "este equipo no tiene IPv6 pública" : r.V6, "", r.V6 == "" ? "no" : "sí", r.V6 == "" ? 0 : 1, r.V6);
            list.ResumeLayout(); list.Fit();
            st.Text = "Pulsa una tarjeta para copiar su dato.";
        }
    }
}
