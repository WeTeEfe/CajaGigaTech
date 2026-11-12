using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ===================================================== SALUD DE DISCO
    static class DiskHealth
    {
        static string S(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? "" : o.ToString().Trim(); } catch { return ""; } }
        static long L(ManagementBaseObject m, string p, long def) { try { object o = m[p]; return o == null ? def : Convert.ToInt64(o); } catch { return def; } }
        static string Gb(long b) { double g = b / 1073741824.0; return g >= 100 ? Math.Round(g).ToString("0") + " GB" : g.ToString("0.#") + " GB"; }

        static List<ManagementObject> Q(string scope, string q)
        {
            var l = new List<ManagementObject>();
            try { foreach (ManagementObject m in new ManagementObjectSearcher(scope, q).Get()) l.Add(m); } catch { }
            return l;
        }

        // Atributos SMART ATA: 12 bytes por entrada desde el byte 2 (id, flags[2], valor, peor, crudo[6], reservado)
        static Dictionary<int, long> Smart(byte[] v)
        {
            var d = new Dictionary<int, long>();
            if (v == null) return d;
            for (int i = 2; i + 11 < v.Length && i < 362; i += 12)
            {
                int id = v[i]; if (id == 0) continue;
                long raw = 0; for (int b = 5; b >= 0; b--) raw = raw * 256 + v[i + 5 + b];
                d[id] = raw;
            }
            return d;
        }

        public static List<Item> Collect()
        {
            var r = new List<Item>();
            var phys = Q(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk");
            var ata = Q(@"root\wmi", "SELECT * FROM MSStorageDriver_ATAPISmartData");
            var pred = Q(@"root\wmi", "SELECT * FROM MSStorageDriver_FailurePredictStatus");

            foreach (var dd in Q("root\\cimv2", "SELECT * FROM Win32_DiskDrive").OrderBy(x => L(x, "Index", 0)))
            {
                string model = S(dd, "Model");
                if (model.IndexOf("Virtual Disk", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string sec = "Disco " + L(dd, "Index", 0) + ": " + model;
                Action<string, string> add = delegate (string l, string v) { if (!string.IsNullOrWhiteSpace(v)) r.Add(new Item(sec, l, v.Trim())); };

                ManagementObject pd = phys.FirstOrDefault(p => S(p, "DeviceId") == L(dd, "Index", 0).ToString());
                string media = "", bus = "", health = "";
                long temp = -1, wear = -1, poh = -1;
                if (pd != null)
                {
                    string mt = S(pd, "MediaType"); media = mt == "4" ? "SSD" : mt == "3" ? "HDD" : "";
                    string bt = S(pd, "BusType"); bus = bt == "17" ? "NVMe" : bt == "11" ? "SATA" : bt == "8" ? "RAID" : bt == "7" ? "USB" : "";
                    health = S(pd, "HealthStatus");
                    try
                    {
                        foreach (ManagementObject rc in pd.GetRelated("MSFT_StorageReliabilityCounter"))
                        {
                            temp = L(rc, "Temperature", -1); wear = L(rc, "Wear", -1); poh = L(rc, "PowerOnHours", -1);
                        }
                    }
                    catch { }
                }

                string pnp = S(dd, "PNPDeviceID");
                Dictionary<int, long> sm = new Dictionary<int, long>();
                var a = ata.FirstOrDefault(x => S(x, "InstanceName").StartsWith(pnp, StringComparison.OrdinalIgnoreCase));
                if (a != null) { try { sm = Smart((byte[])a["VendorSpecific"]); } catch { } }
                bool predFail = false;
                var pf = pred.FirstOrDefault(x => S(x, "InstanceName").StartsWith(pnp, StringComparison.OrdinalIgnoreCase));
                if (pf != null) { try { predFail = Convert.ToBoolean(pf["PredictFailure"]); } catch { } }

                long realloc = sm.ContainsKey(5) ? sm[5] : -1, pending = sm.ContainsKey(197) ? sm[197] : -1, uncorr = sm.ContainsKey(198) ? sm[198] : -1;
                if (poh < 0 && sm.ContainsKey(9)) poh = sm[9] & 0xFFFFFFFFL;
                if (temp <= 0 && sm.ContainsKey(194)) temp = sm[194] & 0xFF;
                if (temp == 0) temp = -1;

                // ---- veredicto
                var bad = new List<string>(); var warn = new List<string>();
                if (health == "1") warn.Add("Windows lo marca con advertencia");
                if (health == "2") bad.Add("Windows lo marca como NO saludable");
                if (predFail) bad.Add("el disco predice un fallo próximo");
                if (realloc >= 50 || pending >= 10 || uncorr >= 10) bad.Add("muchos sectores dañados");
                else if (realloc > 0 || pending > 0 || uncorr > 0) warn.Add("tiene sectores dañados o reasignados");
                if (wear >= 90) bad.Add("desgaste del SSD " + wear + " %");
                else if (wear >= 70) warn.Add("desgaste del SSD " + wear + " %");
                if (temp >= (media == "HDD" ? 55 : 70)) warn.Add("temperatura alta (" + temp + " °C)");
                string verdict;
                if (bad.Count > 0) verdict = "✖ MALO: " + string.Join("; ", bad.ToArray()) + ". Respalda los datos y cambia el disco.";
                else if (warn.Count > 0) verdict = "⚠ ATENCIÓN: " + string.Join("; ", warn.ToArray()) + ". Respalda los datos y vigílalo.";
                else if (pd == null && sm.Count == 0) verdict = "? Sin datos de salud (el controlador no los expone: USB/RAID).";
                else verdict = "✔ BUENO: sin señales de fallo.";
                add("Veredicto", verdict);

                add("Tipo", (media + " " + bus).Trim());
                add("Capacidad", Gb(L(dd, "Size", 0)));
                add("Interfaz", S(dd, "InterfaceType"));
                add("N° de serie", S(dd, "SerialNumber"));
                add("Firmware", S(dd, "FirmwareRevision"));
                add("Estado según Windows", health == "0" ? "Saludable" : health == "1" ? "Advertencia" : health == "2" ? "No saludable" : "");
                if (temp >= 0) add("Temperatura", temp + " °C");
                if (wear >= 0 && media != "HDD") add("Desgaste (vida usada)", wear + " %");
                if (poh >= 0) add("Horas encendido", poh.ToString("N0") + "  (" + Math.Round(poh / 24.0) + " días)");
                if (realloc >= 0) add("Sectores reasignados", realloc.ToString());
                if (pending >= 0) add("Sectores pendientes", pending.ToString());
                if (uncorr >= 0) add("Incorregibles", uncorr.ToString());
                if (sm.ContainsKey(193)) add("Ciclos de estacionamiento", (sm[193] & 0xFFFFFFFFL).ToString("N0"));
                if (sm.ContainsKey(12)) add("Veces encendido", (sm[12] & 0xFFFFFFFFL).ToString("N0"));

                // unidades en este disco
                try
                {
                    var vols = new List<string>();
                    foreach (ManagementObject part in dd.GetRelated("Win32_DiskPartition"))
                        foreach (ManagementObject ld in part.GetRelated("Win32_LogicalDisk"))
                            vols.Add(S(ld, "DeviceID") + " " + Gb(L(ld, "FreeSpace", 0)) + " libres de " + Gb(L(ld, "Size", 0)));
                    add("Unidades", string.Join("   ", vols.ToArray()));
                }
                catch { }
            }
            if (r.Count == 0) r.Add(new Item("Discos", "Sin datos", "No se pudo leer ningún disco"));
            return r;
        }
    }

    class DiskHealthForm : Form
    {
        RichTextBox box; List<Item> items = new List<Item>(); Label st; float k; int Sc(int v) { return (int)Math.Round(v * k); }

        public DiskHealthForm()
        {
            k = DeviceDpi / 96f;
            Text = "Salud de disco · GigaTech";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Sc(700), Sc(560)); MinimumSize = new Size(Sc(540), Sc(380));
            BackColor = Brand.Bg; Font = Brand.Body(9f);
            var head = Brand.Header("Salud de disco", "SMART, temperatura y desgaste de cada disco", Sc);
            box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Brand.Panel, DetectUrls = false };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(6)) }; host.Controls.Add(box);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(48) };
            var bCopy = new Button { Text = "Copiar", Size = new Size(Sc(104), Sc(30)) }; Brand.StyleButton(bCopy, false);
            var bRef = new Button { Text = "Actualizar", Size = new Size(Sc(104), Sc(30)) }; Brand.StyleButton(bRef, true);
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(16)) };
            bar.Controls.AddRange(new Control[] { bRef, bCopy, st });
            Action place = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bRef, bCopy }) { x -= b.Width; b.Location = new Point(x, Sc(9)); x -= Sc(8); } };
            bar.Resize += delegate { place(); };
            Controls.Add(host); Controls.Add(bar); Controls.Add(head); place();
            bRef.Click += delegate { Cargar(); };
            bCopy.Click += delegate { Clipboard.SetText(Plain()); st.Text = "Copiado"; };
            Shown += delegate { Cargar(); };
        }

        void Cargar()
        {
            st.Text = "Leyendo…"; Cursor = Cursors.WaitCursor; Application.DoEvents();
            try { items = DiskHealth.Collect(); } catch (Exception e) { items = new List<Item> { new Item("Error", "No se pudo leer", e.Message) }; }
            Cursor = Cursors.Default; Pintar(); st.Text = "Listo";
        }

        void Add(string t, Font f, Color c)
        {
            box.SelectionStart = box.TextLength; box.SelectionLength = 0; box.SelectionFont = f; box.SelectionColor = c; box.AppendText(t);
        }

        void Pintar()
        {
            box.Clear(); string sec = null;
            Font fSec = Brand.Title(11f), fLab = Brand.Body(9f), fVal = new Font(Brand.Body(9f), FontStyle.Bold);
            foreach (var it in items)
            {
                if (it.Sec != sec) { if (sec != null) Add("\n", fLab, Brand.Dark); Add(it.Sec + "\n", fSec, Brand.Green); sec = it.Sec; }
                Add("  " + it.Label, fLab, Color.FromArgb(110, 110, 110));
                Color c = Brand.Dark;
                if (it.Label == "Veredicto") c = it.Value.StartsWith("✖") ? Color.FromArgb(200, 30, 30) : it.Value.StartsWith("⚠") ? Color.FromArgb(200, 120, 0) : it.Value.StartsWith("✔") ? Brand.Green : Brand.Dark;
                Add("\t" + it.Value + "\n", fVal, c);
            }
            box.SelectAll(); box.SelectionTabs = new[] { Sc(180) }; box.Select(0, 0); box.ScrollToCaret();
        }

        string Plain()
        {
            var sb = new StringBuilder(); string sec = null;
            sb.AppendLine("SALUD DE DISCO · GigaTech · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm")); sb.AppendLine();
            foreach (var it in items) { if (it.Sec != sec) { if (sec != null) sb.AppendLine(); sb.AppendLine("[" + it.Sec + "]"); sec = it.Sec; } sb.AppendLine("  " + it.Label.PadRight(26) + it.Value); }
            return sb.ToString();
        }
    }

    // ===================================================== MAPA DE ESPACIO
    class SizeEntry { public string Name, Path; public long Size; public bool IsDir; public long Files; }

    static class SpaceScanner
    {
        // Tamaño recursivo; ignora enlaces/uniones y carpetas sin permiso. cancel = bandera de cancelacion.
        public static long DirSize(string path, ref long counter, Func<bool> cancel)
        {
            long total = 0;
            try
            {
                var di = new DirectoryInfo(path);
                foreach (var f in di.GetFiles()) { total += f.Length; counter++; }
                foreach (var d in di.GetDirectories())
                {
                    if (cancel()) return total;
                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    total += DirSize(d.FullName, ref counter, cancel);
                }
            }
            catch { }
            return total;
        }

        // ---- Enumeracion rapida con la API nativa (devuelve tamaños sin crear objetos FileInfo; "large fetch")
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct FindData
        {
            public uint Attr; public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Res0, Res1;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileEx(string name, int infoLevel, out FindData data, int searchOp, IntPtr filter, int flags);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool FindNextFile(IntPtr h, out FindData data);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

        // Lista una carpeta: suma el tamaño de sus archivos y devuelve sus subcarpetas (sin enlaces ni uniones)
        static string Ext(string name) { int i = name.LastIndexOf('.'); return i < 0 ? "" : name.Substring(i + 1).ToLowerInvariant(); }

        // exts != null: solo cuentan los archivos de esas extensiones (filtro por tipo)
        static void ListDir(string dir, List<string> subs, HashSet<string> exts, out long bytes, out long files)
        {
            bytes = 0; files = 0;
            string d = dir.TrimEnd('\\');
            string pattern = (d.StartsWith(@"\\") ? @"\\?\UNC\" + d.Substring(2) : @"\\?\" + d) + @"\*";
            FindData fd;
            IntPtr h = FindFirstFileEx(pattern, 1, out fd, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1)) return;
            try
            {
                do
                {
                    if ((fd.Attr & 0x400) != 0) continue;                                  // enlace / union: se ignora
                    if ((fd.Attr & 0x10) != 0) { if (fd.Name != "." && fd.Name != "..") subs.Add(d + "\\" + fd.Name); }
                    else if (exts == null || exts.Contains(Ext(fd.Name))) { bytes += ((long)fd.SizeHigh << 32) | fd.SizeLow; files++; }
                } while (FindNextFile(h, out fd));
            }
            finally { FindClose(h); }
        }

        class ScanNode { public string Path; public SizeEntry Root; }

        // Analiza una carpeta con varios hilos. job.Entries se llena de inmediato y sus tamaños crecen mientras avanza,
        // para poder dibujar el mapa en vivo. Devuelve la lista final ordenada.
        public static List<SizeEntry> Scan(string path, Func<bool> cancel, ScanJob job) { return Scan(path, null, false, cancel, job); }

        // exts != null filtra por tipo de archivo. grouped (solo con filtro): en vez de subcarpetas anidadas, cada carpeta
        // que contiene archivos del tipo (a cualquier profundidad) es un bloque con lo que tiene directamente dentro.
        public static List<SizeEntry> Scan(string path, HashSet<string> exts, bool grouped, Func<bool> cancel, ScanJob job)
        {
            if (grouped && exts != null) return ScanGrouped(path, exts, cancel, job);
            var res = new List<SizeEntry>();
            var subs = new List<string>(); long b0, f0;
            ListDir(path, subs, exts, out b0, out f0);
            try
            {
                var di = new DirectoryInfo(path);
                foreach (var f in di.GetFiles())
                    if (exts == null || exts.Contains(Ext(f.Name))) res.Add(new SizeEntry { Name = f.Name, Path = f.FullName, Size = f.Length, IsDir = false });
            }
            catch { }
            var dirEntries = new List<SizeEntry>();
            foreach (string s in subs) dirEntries.Add(new SizeEntry { Name = System.IO.Path.GetFileName(s), Path = s, IsDir = true });
            res.AddRange(dirEntries);
            System.Threading.Interlocked.Add(ref job.Bytes, b0); System.Threading.Interlocked.Add(ref job.Files, f0);
            job.Entries = res;                                                               // ya se puede mostrar

            var q = new Queue<ScanNode>(); int active = 0; object lk = new object();
            foreach (var e in dirEntries) q.Enqueue(new ScanNode { Path = e.Path, Root = e });
            var threads = new List<Thread>();
            for (int t = 0; t < Math.Max(4, Environment.ProcessorCount * 2); t++)
            {
                var th = new Thread(delegate ()
                {
                    while (true)
                    {
                        ScanNode n;
                        lock (lk)
                        {
                            while (q.Count == 0)
                            {
                                if (active == 0 || cancel()) { Monitor.PulseAll(lk); return; }
                                Monitor.Wait(lk, 50);
                            }
                            if (cancel()) { Monitor.PulseAll(lk); return; }
                            n = q.Dequeue(); active++;
                        }
                        var more = new List<string>(); long bytes, files;
                        try { ListDir(n.Path, more, exts, out bytes, out files); } catch { bytes = 0; files = 0; }
                        System.Threading.Interlocked.Add(ref n.Root.Size, bytes); System.Threading.Interlocked.Add(ref n.Root.Files, files);
                        System.Threading.Interlocked.Add(ref job.Bytes, bytes); System.Threading.Interlocked.Add(ref job.Files, files);
                        lock (lk) { foreach (string s in more) q.Enqueue(new ScanNode { Path = s, Root = n.Root }); active--; Monitor.PulseAll(lk); }
                    }
                });
                th.IsBackground = true; th.Start(); threads.Add(th);
            }
            foreach (var th in threads) th.Join();
            return res.OrderByDescending(x => x.Size).ToList();
        }

        // Agrupado por carpeta: recorre todo el arbol y crea un bloque por cada carpeta con archivos del tipo pedido.
        // El nombre es la ruta relativa a la carpeta analizada; los archivos sueltos de la propia carpeta van en un bloque aparte.
        static List<SizeEntry> ScanGrouped(string path, HashSet<string> exts, Func<bool> cancel, ScanJob job)
        {
            string root = path.TrimEnd('\\'); int rootLen = root.Length;
            job.Entries = new List<SizeEntry>();
            var q = new Queue<string>(); q.Enqueue(root); int active = 0; object lk = new object();
            var threads = new List<Thread>();
            for (int t = 0; t < Math.Max(4, Environment.ProcessorCount * 2); t++)
            {
                var th = new Thread(delegate ()
                {
                    while (true)
                    {
                        string n;
                        lock (lk)
                        {
                            while (q.Count == 0)
                            {
                                if (active == 0 || cancel()) { Monitor.PulseAll(lk); return; }
                                Monitor.Wait(lk, 50);
                            }
                            if (cancel()) { Monitor.PulseAll(lk); return; }
                            n = q.Dequeue(); active++;
                        }
                        var more = new List<string>(); long bytes, files;
                        try { ListDir(n, more, exts, out bytes, out files); } catch { bytes = 0; files = 0; }
                        if (files > 0)
                        {
                            bool isRoot = n.Length <= rootLen;
                            var en = new SizeEntry { Name = isRoot ? "(archivos sueltos aquí)" : n.Substring(rootLen).TrimStart('\\'), Path = isRoot ? path : n, IsDir = true, Size = bytes, Files = files };
                            lock (job.Sync) job.Entries.Add(en);
                            System.Threading.Interlocked.Add(ref job.Bytes, bytes); System.Threading.Interlocked.Add(ref job.Files, files);
                        }
                        lock (lk) { foreach (string s in more) q.Enqueue(s); active--; Monitor.PulseAll(lk); }
                    }
                });
                th.IsBackground = true; th.Start(); threads.Add(th);
            }
            foreach (var th in threads) th.Join();
            lock (job.Sync) return job.Entries.OrderByDescending(x => x.Size).ToList();
        }
    }

    // Estado compartido de un analisis en curso (lo lee la ventana cada pocos cientos de ms)
    class ScanJob
    {
        public volatile List<SizeEntry> Entries = new List<SizeEntry>();
        public long Bytes, Files;
        public readonly object Sync = new object();                  // protege Entries cuando se le agregan bloques en pleno analisis
        public List<SizeEntry> Snapshot()
        {
            var l = new List<SizeEntry>(); SizeEntry[] arr;
            lock (Sync) arr = Entries.ToArray();
            foreach (var e in arr) l.Add(new SizeEntry { Name = e.Name, Path = e.Path, IsDir = e.IsDir, Size = System.Threading.Interlocked.Read(ref e.Size), Files = System.Threading.Interlocked.Read(ref e.Files) });
            return l;
        }
    }

    class SpaceForm : Form
    {
        ListView lv; ComboBox drive; TextBox path; Button bUp, bGo, bOpen, bView; Label st;
        TreemapPanel tm; SizeEntry selEntry;
        float k; int Sc(int v) { return (int)Math.Round(v * k); }
        List<SizeEntry> data = new List<SizeEntry>(); long total;
        volatile bool cancel; volatile int gen; Stack<string> hist = new Stack<string>();
        string current;
        ScanJob job; System.Windows.Forms.Timer liveTimer; long liveUsed;
        ComboBox kind; CheckBox chkGroup; bool updatingFilter, shownGrouped; string shownKind = "";

        // Filtros por tipo: nombre visible + extensiones (la primera entrada, null, es "Todo")
        static readonly string[][] Kinds = new string[][] {
            new string[] { "Todo", null },
            new string[] { "Imágenes", "jpg jpeg jpe jfif png gif bmp webp tif tiff ico psd heic heif svg raw cr2 nef arw dng" },
            new string[] { "Videos", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg ts 3gp" },
            new string[] { "Audio", "mp3 wav flac aac ogg m4a wma opus" },
            new string[] { "Documentos", "doc docx xls xlsx ppt pptx pdf txt rtf odt ods csv" },
            new string[] { "Comprimidos e imágenes de disco", "zip rar 7z iso gz tar cab wim vhd vhdx img" },
            new string[] { "Programas", "exe dll msi sys" } };

        // Extensiones del filtro elegido; null = sin filtro
        HashSet<string> CurrentExts()
        {
            int i = kind == null ? 0 : kind.SelectedIndex;
            if (i <= 0 || Kinds[i][1] == null) return null;
            return new HashSet<string>(Kinds[i][1].Split(' '));
        }

        // Cambio de filtro o de agrupado: se vuelve a analizar la carpeta actual
        void Refilter() { if (current != null) Go(current); }

        public SpaceForm()
        {
            k = DeviceDpi / 96f;
            Text = "Mapa de espacio · GigaTech";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Sc(760), Sc(560)); MinimumSize = new Size(Sc(600), Sc(380));
            BackColor = Brand.Bg; Font = Brand.Body(9f);
            var head = Brand.Header("Mapa de espacio", "Qué carpetas ocupan más en el disco", Sc);

            var top = new Panel { Dock = DockStyle.Top, Height = Sc(44) };
            drive = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(12), Sc(10)), Width = Sc(170) };
            foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed || x.DriveType == DriveType.Removable))
                try { if (d.IsReady) drive.Items.Add(d.Name.TrimEnd('\\') + "  " + (d.VolumeLabel == "" ? "" : d.VolumeLabel + "  ") + (d.TotalSize - d.AvailableFreeSpace) / 1073741824 + "/" + d.TotalSize / 1073741824 + " GB"); } catch { }
            bUp = new Button { Text = "↑ Subir", Location = new Point(Sc(190), Sc(8)), Size = new Size(Sc(70), Sc(28)) }; Brand.StyleButton(bUp, false);
            path = new TextBox { Location = new Point(Sc(268), Sc(11)), Width = Sc(300), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            bGo = new Button { Text = "Analizar", Location = new Point(Sc(576), Sc(8)), Size = new Size(Sc(80), Sc(28)), Anchor = AnchorStyles.Top | AnchorStyles.Right }; Brand.StyleButton(bGo, true);
            bOpen = new Button { Text = "Abrir", Location = new Point(Sc(662), Sc(8)), Size = new Size(Sc(80), Sc(28)), Anchor = AnchorStyles.Top | AnchorStyles.Right }; Brand.StyleButton(bOpen, false);
            top.Controls.AddRange(new Control[] { drive, bUp, path, bGo, bOpen });

            // segunda fila: filtro por tipo de archivo y agrupado por carpeta
            var filt = new Panel { Dock = DockStyle.Top, Height = Sc(34) };
            var lblKind = new Label { Text = "Mostrar:", AutoSize = true, ForeColor = Brand.Muted, Location = new Point(Sc(14), Sc(9)) };
            kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(70), Sc(5)), Width = Sc(230) };
            foreach (var k2 in Kinds) kind.Items.Add(k2[0]);
            kind.SelectedIndex = 0;
            chkGroup = new CheckBox { Text = "Agrupar por carpeta", AutoSize = true, Enabled = false, ForeColor = Brand.Dark, Location = new Point(Sc(316), Sc(7)) };
            filt.Controls.AddRange(new Control[] { lblKind, kind, chkGroup });
            kind.SelectedIndexChanged += delegate
            {
                updatingFilter = true;
                chkGroup.Enabled = kind.SelectedIndex > 0;
                chkGroup.Checked = kind.SelectedIndex > 0;          // al elegir un tipo, por defecto se agrupa por carpeta
                updatingFilter = false;
                Refilter();
            };
            chkGroup.CheckedChanged += delegate { if (!updatingFilter) Refilter(); };

            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, OwnerDraw = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lv.Columns.Add("Nombre", Sc(300)); lv.Columns.Add("Tamaño", Sc(90)); lv.Columns.Add("% de esta carpeta", Sc(230)); lv.Columns.Add("Archivos", Sc(80));
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), 0, Sc(12), Sc(4)) }; host.Controls.Add(lv);
            tm = new TreemapPanel { Dock = DockStyle.Fill }; host.Controls.Add(tm); lv.Visible = false;
            tm.SelectionChanged += delegate (SizeEntry en) { selEntry = en; if (en != null) st.Text = en.Name + "  ·  " + Fmt(en.Size) + (total > 0 ? "  ·  " + (100.0 * en.Size / total).ToString("0.0") + " %" : ""); };
            tm.EntryOpened += delegate (SizeEntry en) { selEntry = en; Drill(); };
            tm.ContextRequested += delegate (SizeEntry en, Point pt) { selEntry = en; ShowMenu(pt); };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(40) };
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(12)) };
            bView = new Button { Text = "Ver como lista", Size = new Size(Sc(120), Sc(28)), Anchor = AnchorStyles.Top | AnchorStyles.Right, Location = new Point(Sc(630), Sc(6)) }; Brand.StyleButton(bView, false);
            bView.Click += delegate
            {
                bool lista = !lv.Visible; lv.Visible = lista; tm.Visible = !lista; bView.Text = lista ? "Ver como bloques" : "Ver como lista";
                if (lista) lv.BringToFront(); else tm.BringToFront();
            };
            bar.Controls.Add(st); bar.Controls.Add(bView);
            Controls.Add(host); Controls.Add(bar); Controls.Add(filt); Controls.Add(top); Controls.Add(head);

            lv.DrawColumnHeader += delegate (object s, DrawListViewColumnHeaderEventArgs e) { e.DrawBackground(); TextRenderer.DrawText(e.Graphics, e.Header.Text, Brand.Body(8.5f), e.Bounds, Brand.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left); };
            lv.DrawItem += delegate (object s, DrawListViewItemEventArgs e) { };
            lv.DrawSubItem += DrawSub;
            lv.DoubleClick += delegate { Drill(); };
            lv.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) Drill(); if (e.KeyCode == Keys.Back) Up(); };
            drive.SelectedIndexChanged += delegate { hist.Clear(); Go(drive.SelectedItem.ToString().Substring(0, 2) + "\\"); };
            bGo.Click += delegate { if (Directory.Exists(path.Text)) Go(path.Text); };
            path.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && Directory.Exists(path.Text)) Go(path.Text); };
            bUp.Click += delegate { Up(); };
            bOpen.Click += delegate { OpenSel(); };
            FormClosing += delegate { cancel = true; if (liveTimer != null) liveTimer.Stop(); };
            Shown += delegate { if (drive.Items.Count > 0) drive.SelectedIndex = 0; };
        }

        void DrawSub(object s, DrawListViewSubItemEventArgs e)
        {
            var en = e.Item.Tag as SizeEntry; if (en == null) return;
            bool sel = e.Item.Selected;
            e.Graphics.FillRectangle(new SolidBrush(sel ? Color.FromArgb(226, 240, 226) : Color.White), e.Bounds);
            var fl = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (e.ColumnIndex == 0) TextRenderer.DrawText(e.Graphics, (en.IsDir ? "📁 " : "      ") + en.Name, Font, Rectangle.Inflate(e.Bounds, -4, 0), Brand.Dark, fl);
            else if (e.ColumnIndex == 1) TextRenderer.DrawText(e.Graphics, Fmt(en.Size), Font, Rectangle.Inflate(e.Bounds, -4, 0), Brand.Dark, fl | TextFormatFlags.Right);
            else if (e.ColumnIndex == 2)
            {
                double pct = total > 0 ? (double)en.Size / total : 0;
                var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 5, e.Bounds.Width - 70, e.Bounds.Height - 10);
                e.Graphics.FillRectangle(new SolidBrush(Color.FromArgb(232, 232, 232)), r);
                Color c = pct > 0.4 ? Color.FromArgb(214, 70, 50) : pct > 0.15 ? Color.FromArgb(230, 150, 20) : Brand.Green;
                e.Graphics.FillRectangle(new SolidBrush(c), new Rectangle(r.X, r.Y, Math.Max(1, (int)(r.Width * pct)), r.Height));
                TextRenderer.DrawText(e.Graphics, (pct * 100).ToString("0.0") + " %", Font, new Rectangle(r.Right + 4, e.Bounds.Y, 60, e.Bounds.Height), Brand.Dark, TextFormatFlags.VerticalCenter);
            }
            else TextRenderer.DrawText(e.Graphics, en.IsDir ? en.Files.ToString("N0") : "", Font, Rectangle.Inflate(e.Bounds, -4, 0), Brand.Muted, fl | TextFormatFlags.Right);
        }

        static string Fmt(long b)
        {
            double g = b / 1073741824.0; if (g >= 1) return g.ToString("0.0") + " GB";
            double m = b / 1048576.0; if (m >= 1) return m.ToString("0.0") + " MB";
            return (b / 1024.0).ToString("0") + " KB";
        }

        void Go(string p)
        {
            current = p; path.Text = p; cancel = true; int my = ++gen;
            lv.Items.Clear(); data.Clear(); total = 0; st.Text = "Analizando…"; Cursor = Cursors.AppStarting;
            tm.SetData(new List<SizeEntry>(), 0);
            var jb = new ScanJob(); job = jb;
            var exts = CurrentExts(); bool grouped = exts != null && chkGroup.Checked;
            shownGrouped = grouped; shownKind = exts == null ? "" : kind.SelectedItem.ToString();
            long used = 0;                                          // si es un disco completo se puede mostrar un porcentaje real
            if (exts == null) try { var root = Path.GetPathRoot(p); if (root != null && string.Equals(root.TrimEnd('\\'), p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { var di = new DriveInfo(root); used = di.TotalSize - di.AvailableFreeSpace; } } catch { }
            if (liveTimer == null)
            {
                liveTimer = new System.Windows.Forms.Timer { Interval = 250 };
                liveTimer.Tick += delegate { LiveTick(); };
            }
            liveUsed = used; liveTimer.Start();
            var th = Brand.Work(this, delegate ()
            {
                Thread.Sleep(60); cancel = false;
                var res = SpaceScanner.Scan(p, exts, grouped, delegate { return cancel || my != gen; }, jb);
                if (my != gen) return;
                try { BeginInvoke(new Action(delegate { if (my == gen) Show(res); })); } catch { }
            });
            th.IsBackground = true; th.Start();
        }

        // Mientras se analiza: el mapa se redibuja cada 250 ms con los tamaños que ya se conocen
        void LiveTick()
        {
            var jb = job; if (jb == null) return;
            var snap = jb.Snapshot(); if (snap.Count == 0) return; long tot = snap.Sum(x => x.Size);
            tm.SetData(snap, tot, true);
            long bytes = System.Threading.Interlocked.Read(ref jb.Bytes);
            st.Text = "Analizando…  " + Fmt(bytes) + " en " + System.Threading.Interlocked.Read(ref jb.Files).ToString("N0") + " archivos";
            if (liveUsed > 0) Brand.Percent(this, (int)Math.Min(99, bytes * 100 / liveUsed));
        }

        void Show(List<SizeEntry> res)
        {
            if (liveTimer != null) liveTimer.Stop(); job = null;
            if (shownKind != "") res = res.Where(x => x.Size > 0).ToList();       // con filtro, fuera lo que no tiene archivos del tipo
            data = res; total = res.Sum(x => x.Size);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var e in res.Take(500)) { var it = new ListViewItem(e.Name) { Tag = e }; it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add(""); lv.Items.Add(it); }
            lv.EndUpdate(); Cursor = Cursors.Default; selEntry = null;
            tm.SetData(res, total);
            if (shownKind == "") st.Text = "Total en esta carpeta: " + Fmt(total) + "   ·   doble clic para entrar, clic derecho para más opciones";
            else if (res.Count == 0) st.Text = "No hay archivos de tipo «" + shownKind + "» aquí";
            else st.Text = shownKind + ": " + Fmt(total) + " en " + res.Sum(x => x.Files).ToString("N0") + " archivos" + (shownGrouped ? ", " + res.Count.ToString("N0") + " carpetas" : "") + "   ·   doble clic para entrar";
        }

        SizeEntry Sel()
        {
            if (lv.Visible) return lv.SelectedItems.Count == 0 ? null : (SizeEntry)lv.SelectedItems[0].Tag;
            return selEntry;
        }

        void ShowMenu(Point screenPt)
        {
            var en = Sel(); var m = new ContextMenuStrip();
            if (en != null && en.Path != null)
            {
                if (en.IsDir) m.Items.Add("Entrar", null, delegate { Drill(); });
                m.Items.Add("Mostrar en el Explorador", null, delegate { OpenSel(); });
                m.Items.Add("Copiar ruta", null, delegate { Clipboard.SetText(en.Path); });
            }
            m.Items.Add("Subir un nivel", null, delegate { Up(); });
            m.Show(screenPt);
        }

        void Drill()
        {
            var en = Sel(); if (en == null || !en.IsDir || en.Path == null) return;
            if (string.Equals(en.Path.TrimEnd('\\'), current.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;   // bloque de "archivos sueltos aquí"
            hist.Push(current); Go(en.Path);
        }
        void Up()
        {
            if (current == null) return;
            var par = Directory.GetParent(current.TrimEnd('\\'));
            if (par != null) Go(par.FullName);
        }
        void OpenSel()
        {
            string p = current; var en = Sel();
            if (en != null && en.Path != null) p = en.Path;
            try { System.Diagnostics.Process.Start("explorer.exe", File.Exists(p) ? "/select,\"" + p + "\"" : "\"" + p + "\""); } catch { }
        }
    }
}

