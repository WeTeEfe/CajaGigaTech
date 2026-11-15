using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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

    // ============================================================ ESCANER DE LAN
    class LanScanForm : ToolBase
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)] static extern int SendARP(int dest, int src, byte[] mac, ref int len);

        ListView lv; TextBox tBase; NumericUpDown nFrom, nTo; CheckBox cPorts; Button bGo, bCopy, bCsv, bRefresh; Label st; ComboBox cNet; Panel top; Control[] manual;
        volatile bool cancel, running; HashSet<string> myIps = new HashSet<string>(), gws = new HashSet<string>();

        // Rango a escanear ofrecido al técnico, calculado de la IP y la máscara reales de un adaptador
        class NetOpt
        {
            public string Text; public uint From, To; public bool Custom;
            public override string ToString() { return Text; }
        }
        static readonly int[] Ports = { 21, 22, 23, 80, 135, 139, 443, 445, 515, 631, 3389, 5900, 8080, 9100 };

        public LanScanForm() : base("Escáner de LAN", "Equipos de la red local: IP, nombre, MAC y puertos", 860, 560)
        {
            top = new Panel { Dock = DockStyle.Top, Height = Sc(78) };
            var l1 = new Label { Text = "Red a escanear", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(8)) };
            cNet = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(12), Sc(24)), Width = Sc(520), DropDownWidth = Sc(640) };
            bRefresh = Btn("↻", false, 34); bRefresh.Location = new Point(Sc(538), Sc(21)); new ToolTip().SetToolTip(bRefresh, "Volver a leer los adaptadores de red");
            cPorts = new CheckBox { Text = "Probar puertos comunes", AutoSize = true, Checked = true, Location = new Point(Sc(584), Sc(26)) };
            bGo = Btn("Escanear", true, 100); bGo.Location = new Point(Sc(740), Sc(21));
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
            cNet.SelectedIndexChanged += delegate { var o = cNet.SelectedItem as NetOpt; bool c = o != null && o.Custom; foreach (var x in manual) x.Visible = c; top.Height = Sc(c ? 78 : 52); };
            bRefresh.Click += delegate { if (!running) LoadNets(); };

            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false };
            lv.Columns.Add("IP", Sc(120)); lv.Columns.Add("Nombre", Sc(210)); lv.Columns.Add("MAC", Sc(130)); lv.Columns.Add("Puertos abiertos", Sc(230)); lv.Columns.Add("Nota", Sc(110));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bCopy = Btn("Copiar lista", false, 110); bCsv = Btn("Guardar .csv", false, 110);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bCopy, bCsv, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bCsv, bCopy }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Compose(host, bar, top); place();

            var m = new ContextMenuStrip();
            m.Items.Add("Copiar IP", null, delegate { var i = Sel(); if (i != null) Clipboard.SetText(i.Text); });
            m.Items.Add("Abrir en el navegador (http)", null, delegate { var i = Sel(); if (i != null) try { Process.Start("http://" + i.Text); } catch { } });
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
                    int prefix = 0; for (uint m = mask; m != 0; m <<= 1) prefix++;
                    myIps.Add(ua.Address.ToString());
                    string nota = "";
                    if (prefix < 22) { net = ip & 0xFFFFFF00u; bc = net | 255u; prefix = 24; nota = "  · red grande: se ofrece solo tu /24"; }   // /16 = 65 mil direcciones: demasiado lento
                    if (bc <= net + 1) continue;                                                                                         // /31 y /32: sin equipos que escanear
                    uint from = net + 1, to = bc - 1; int hosts = (int)(to - from + 1);
                    string t = n.Name + "  ·  " + FromU(from) + " a " + FromU(to) + "  (" + FromU(net) + "/" + prefix + ", " + hosts + " direcciones)  ·  tu IP " + ua.Address + (gwa != "" ? "  ·  puerta " + gwa : "") + (virt ? "  · virtual" : "") + (ip >> 16 == 0xA9FE ? "  · sin DHCP (169.254)" : "") + nota;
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
            var sb = new StringBuilder(); sb.AppendLine("IP\tNombre\tMAC\tPuertos\tNota");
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

        static bool PortOpen(string ip, int port)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var r = c.BeginConnect(ip, port, null, null);
                    bool ok = r.AsyncWaitHandle.WaitOne(300) && c.Connected; try { c.Close(); } catch { } return ok;
                }
            }
            catch { return false; }
        }

        static string PortName(int p)
        {
            switch (p) { case 21: return "FTP"; case 22: return "SSH"; case 23: return "Telnet"; case 80: return "HTTP"; case 135: return "RPC"; case 139: return "NetBIOS"; case 443: return "HTTPS"; case 445: return "SMB"; case 515: return "LPD"; case 631: return "IPP"; case 3389: return "RDP"; case 5900: return "VNC"; case 8080: return "HTTP-alt"; case 9100: return "Impresora"; default: return p.ToString(); }
        }

        // Lectura de un host (publica para poder probarla)
        public static string[] Probe(string ip, bool ports)
        {
            long ms = NetUtil.PingMs(ip, 700);
            string mac = MacOf(ip);
            if (ms < 0 && mac == "") return null;
            string name = NameOf(ip); string open = "";
            if (ports) open = string.Join(", ", Ports.Where(p => PortOpen(ip, p)).Select(p => PortName(p) + " (" + p + ")").ToArray());
            return new[] { ip, name, mac, open, "" };
        }

        void Scan()
        {
            bool ports = cPorts.Checked; string err; var ranges = ChosenRanges(out err);
            if (err != null || ranges.Count == 0) { st.Text = err ?? "Elige la red a escanear"; return; }
            var targets = new List<uint>(); foreach (var rg in ranges) for (uint u = rg[0]; u <= rg[1]; u++) targets.Add(u);
            lv.Items.Clear(); cancel = false; running = true; bGo.Text = "Detener"; int done = 0, found = 0, total = targets.Count; st.Text = "Escaneando " + total + " direcciones…";
            var th = Brand.Work(this, delegate ()
            {
                try
                {
                    Parallel.For(0, total, new ParallelOptions { MaxDegreeOfParallelism = 48 }, delegate (int i, ParallelLoopState state)
                    {
                        if (cancel) { state.Stop(); return; }
                        string ip = FromU(targets[i]); var r = Probe(ip, ports);
                        int d = Interlocked.Increment(ref done);
                        if (r != null)
                        {
                            if (myIps.Contains(ip)) r[4] = "Este equipo"; else if (gws.Contains(ip)) r[4] = "Puerta de enlace";
                            Interlocked.Increment(ref found);
                            UI(delegate { var it = new ListViewItem(r); if (r[4] != "") it.BackColor = Color.FromArgb(232, 244, 232); lv.Items.Add(it); });
                        }
                        UI(delegate { st.Text = "Escaneando… " + d + " / " + total + "  ·  " + found + " equipos"; });
                    });
                }
                catch { }
                UI(delegate
                {
                    running = false; bGo.Text = "Escanear";
                    var sorted = lv.Items.Cast<ListViewItem>().OrderBy(i => IpKey(i.Text)).ToList();
                    lv.BeginUpdate(); lv.Items.Clear(); foreach (var i in sorted) lv.Items.Add(i); lv.EndUpdate();
                    st.Text = (cancel ? "Detenido" : "Listo") + "  ·  " + lv.Items.Count + " equipos encontrados";
                    if (!cancel) Brand.Done(this, "Escaneo de la red terminado", lv.Items.Count + (lv.Items.Count == 1 ? " equipo encontrado" : " equipos encontrados") + " en " + total + " direcciones.", true, 5);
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
            if (MessageBox.Show(this, "Se cambiará el DNS del adaptador:\n" + name + "\n\n→ " + (idx == 0 ? "Automático (DHCP)" : pr + (se != "" ? " , " + se : "")), "Aplicar DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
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
        public NetRepairForm() : base("Reparar red", "Diagnostica la conexión y restablece la pila de red", 780, 600, 190)
        {
            StateProvider = State;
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
                if (a != null && MessageBox.Show(this, "¿Volver a la MAC original de «" + a.Name + "»?", "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Ejecutar(a, null);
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
}
