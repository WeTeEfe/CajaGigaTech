using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ INSTALAR CON RASTREO
    // Idea (la del «Install Tracker» de Uninstall Tool, pero sin driver de kernel):
    //   antes de instalar → foto del registro (un hash por clave) + posición del diario USN de cada disco NTFS;
    //   después          → otra foto + lectura del diario USN desde esa posición.
    // La diferencia es exactamente lo que creó el instalador: carpetas, archivos, claves, valores, servicios y tareas.
    // Se guarda como «rastro» en ProgramData (no junto al exe: así sirve aunque la Caja corra desde un USB) y, al desinstalar ese
    // programa, el asistente lo usa para proponer todos sus restos como «Seguros».

    // ---------------------------------------------------- diario USN de NTFS
    // Windows anota en cada volumen NTFS cada archivo creado, borrado o renombrado (FSCTL_READ_USN_JOURNAL). Leyéndolo desde una
    // posición se sabe qué se creó desde entonces sin recorrer el disco. No dice QUÉ proceso lo hizo.
    static class Usn
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, uint inSize, IntPtr outBuf, uint outSize, out uint ret, IntPtr ov);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct FILE_ID_DESCRIPTOR { [FieldOffset(0)] public int dwSize; [FieldOffset(4)] public int Type; [FieldOffset(8)] public long FileId; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenFileById(IntPtr hint, ref FILE_ID_DESCRIPTOR id, uint access, uint share, IntPtr sec, uint flags);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(IntPtr h, StringBuilder buf, uint size, uint flags);
        const uint FSCTL_QUERY_USN_JOURNAL = 0x000900F4, FSCTL_READ_USN_JOURNAL = 0x000900BB;
        const uint USN_CREATE = 0x100, USN_DELETE = 0x200;
        static readonly IntPtr BAD = new IntPtr(-1);

        public class Mark { public string Drive; public long Journal; public long Next; }
        class Rec { public long Parent; public bool Dir; }

        public static List<string> Drives()
        {
            var r = new List<string>();
            foreach (var d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat == "NTFS") r.Add(d.Name.Substring(0, 1)); } catch { }
            return r;
        }

        static IntPtr Open(string drive) { return CreateFile(@"\\.\" + drive + ":", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }

        static bool Query(IntPtr h, out long id, out long first, out long next)
        {
            id = first = next = 0; IntPtr b = Marshal.AllocHGlobal(128);
            try
            {
                uint ret; if (!DeviceIoControl(h, FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, b, 128, out ret, IntPtr.Zero)) return false;
                id = Marshal.ReadInt64(b, 0); first = Marshal.ReadInt64(b, 8); next = Marshal.ReadInt64(b, 16); return true;
            }
            finally { Marshal.FreeHGlobal(b); }
        }

        // Posición actual del diario en cada disco NTFS fijo
        public static List<Mark> MarkAll()
        {
            var r = new List<Mark>();
            foreach (string d in Drives())
            {
                IntPtr h = Open(d); if (h == BAD) continue;
                try { long id, first, next; if (Query(h, out id, out first, out next)) r.Add(new Mark { Drive = d, Journal = id, Next = next }); }
                finally { CloseHandle(h); }
            }
            return r;
        }

        // Recorre los registros [start, end): cb(frn, padre, hora FILETIME, motivo, atributos)
        static void Read(IntPtr h, long journal, long start, long end, Action<long, long, long, uint, uint> cb)
        {
            const int BUF = 1 << 20;
            IntPtr inb = Marshal.AllocHGlobal(40), buf = Marshal.AllocHGlobal(BUF);
            try
            {
                long cur = start;
                while (cur < end)
                {
                    Marshal.WriteInt64(inb, 0, cur); Marshal.WriteInt32(inb, 8, unchecked((int)0xFFFFFFFF)); Marshal.WriteInt32(inb, 12, 0);
                    Marshal.WriteInt64(inb, 16, 0); Marshal.WriteInt64(inb, 24, 0); Marshal.WriteInt64(inb, 32, journal);
                    uint ret; if (!DeviceIoControl(h, FSCTL_READ_USN_JOURNAL, inb, 40, buf, BUF, out ret, IntPtr.Zero) || ret <= 8) break;
                    long nx = Marshal.ReadInt64(buf, 0); bool stop = false; int off = 8;
                    while (off < ret)
                    {
                        int len = Marshal.ReadInt32(buf, off); if (len <= 0) break;
                        if (Marshal.ReadInt16(buf, off + 4) == 2)                // USN_RECORD_V2 (lo normal en NTFS)
                        {
                            if (Marshal.ReadInt64(buf, off + 24) >= end) { stop = true; break; }
                            cb(Marshal.ReadInt64(buf, off + 8), Marshal.ReadInt64(buf, off + 16), Marshal.ReadInt64(buf, off + 32), (uint)Marshal.ReadInt32(buf, off + 40), (uint)Marshal.ReadInt32(buf, off + 52));
                        }
                        off += len;
                    }
                    if (stop || nx <= cur) break;
                    cur = nx;
                }
            }
            finally { Marshal.FreeHGlobal(inb); Marshal.FreeHGlobal(buf); }
        }

        // Ruta actual de un archivo a partir de su número de referencia NTFS (null si ya no existe)
        static string PathOf(IntPtr vol, long frn)
        {
            var id = new FILE_ID_DESCRIPTOR { dwSize = 24, Type = 0, FileId = frn };
            IntPtr h = OpenFileById(vol, ref id, 0x80 /*leer atributos*/, 7, IntPtr.Zero, 0x02000000 /*BACKUP_SEMANTICS: también carpetas*/);
            if (h == BAD) return null;
            try
            {
                var sb = new StringBuilder(1024); uint n = GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n >= sb.Capacity) return null;
                string s = sb.ToString(); if (s.StartsWith(@"\\?\UNC\")) return null; if (s.StartsWith(@"\\?\")) s = s.Substring(4);
                return s;
            }
            finally { CloseHandle(h); }
        }

        // De lo creado, solo lo de más arriba (si se creó una carpeta, no se listan sus archivos) y que todavía exista
        static List<KeyValuePair<string, bool>> Resolve(IntPtr vol, Dictionary<long, Rec> created)
        {
            var r = new List<KeyValuePair<string, bool>>();
            foreach (var kv in created)
            {
                if (created.ContainsKey(kv.Value.Parent)) continue;
                string p = PathOf(vol, kv.Key); if (p == null || Noise(p)) continue;
                r.Add(new KeyValuePair<string, bool>(p, kv.Value.Dir));
            }
            return r;
        }

        // Lo creado desde las marcas (y que siga existiendo). note: aviso si el diario se llenó y se perdió el principio.
        public static List<KeyValuePair<string, bool>> CreatedSince(List<Mark> marks, out string note)
        {
            note = ""; var r = new List<KeyValuePair<string, bool>>();
            foreach (var m in marks)
            {
                IntPtr h = Open(m.Drive); if (h == BAD) continue;
                try
                {
                    long id, first, next; if (!Query(h, out id, out first, out next)) continue;
                    if (id != m.Journal || first > m.Next) { note += "El diario NTFS de " + m.Drive + ": se reinició o se llenó durante la instalación; la lista de archivos de ese disco puede estar incompleta. "; if (id != m.Journal) continue; }
                    var created = new Dictionary<long, Rec>();
                    Read(h, id, Math.Max(first, m.Next), next, delegate (long frn, long par, long ts, uint reason, uint attr)
                    {
                        if ((reason & USN_CREATE) != 0) created[frn] = new Rec { Parent = par, Dir = (attr & 0x10) != 0 };
                        if ((reason & USN_DELETE) != 0) created.Remove(frn);
                    });
                    r.AddRange(Resolve(h, created));
                }
                finally { CloseHandle(h); }
            }
            return r;
        }

        // Rastro retroactivo: lo creado entre dos horas (si el diario todavía llega tan atrás; covered = llega)
        public static List<KeyValuePair<string, bool>> CreatedBetween(DateTime from, DateTime to, out bool covered)
        {
            covered = false; var r = new List<KeyValuePair<string, bool>>(); long f = from.ToFileTime(), t = to.ToFileTime();
            foreach (string d in Drives())
            {
                IntPtr h = Open(d); if (h == BAD) continue;
                try
                {
                    long id, first, next; if (!Query(h, out id, out first, out next)) continue;
                    var created = new Dictionary<long, Rec>(); bool firstSeen = false, cov = false;
                    Read(h, id, first, next, delegate (long frn, long par, long ts, uint reason, uint attr)
                    {
                        if (!firstSeen) { firstSeen = true; cov = ts <= f; }
                        if ((reason & USN_CREATE) != 0 && ts >= f && ts <= t) created[frn] = new Rec { Parent = par, Dir = (attr & 0x10) != 0 };
                        if ((reason & USN_DELETE) != 0) created.Remove(frn);
                    });
                    if (cov) { covered = true; r.AddRange(Resolve(h, created)); }
                }
                finally { CloseHandle(h); }
            }
            return r;
        }

        // Lo que Windows y otros programas crean solos todo el rato (temporales, cachés, registros, navegadores…): no es del instalador
        static readonly Regex NoiseRx = new Regex(
            @"\\(\$Recycle\.Bin|System Volume Information|\$Extend|Config\.Msi)(\\|$)" +
            @"|\\Windows\\(Temp|Prefetch|Logs|SoftwareDistribution|WinSxS|servicing|ServiceProfiles|Installer|bcastdvr|LiveKernelReports|Minidump|CbsTemp|SystemTemp|INF\\.*\.(PNF|log)$|System32\\(config|winevt|LogFiles|sru|wdi|catroot2?|DriverStore\\Temp|spool\\PRINTERS)|SysWOW64\\config)(\\|$)" +
            @"|\\AppData\\Local\\(Temp|Packages|D3DSCache|CrashDumps|ConnectedDevicesPlatform|IconCache\.db|Google|BraveSoftware|Mozilla|Opera Software|Microsoft\\(Windows\\(INetCache|WebCache|Explorer|Caches|Notifications|ActionCenterCache|History|INetCookies)|Edge|EdgeWebView|OneDrive|Teams|Office\\16\.0\\Licensing|CLR_v4\.0(_32)?\\UsageLogs))(\\|$)" +
            @"|\\AppData\\Roaming\\(Microsoft\\Windows\\(Recent|Cookies)|Opera Software|Mozilla)(\\|$)" +
            @"|\\AppData\\LocalLow\\Microsoft\\CryptnetUrlCache(\\|$)" +
            @"|\\AppData\\.*\\(Cache|CachedData|Code Cache|GPUCache|DawnCache|DawnGraphiteCache|DawnWebGPUCache|GrShaderCache|ShaderCache|GLCache|DXCache|NV_Cache|blob_storage|Service Worker|IndexedDB|Crashpad|logs?)(\\|$)" +
            @"|\\ProgramData\\(GigaTech|Microsoft\\(Windows\\(WER|DeliveryOptimization|Caches|AppRepository|wfp)|Windows Defender|Search|Diagnosis|Network|Crypto|EdgeUpdate|ClickToRun|Windows Security Health)|USOPrivate|USOShared|NVIDIA Corporation\\NvTelemetry)(\\|$)" +
            @"|\.(tmp|etl|log|evtx|pf)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static bool Noise(string path) { return NoiseRx.IsMatch(path ?? ""); }
    }

    // ---------------------------------------------------- rastro
    class TraceItem { public LeftKind Kind; public string Path = "", Value; public bool Sure = true; }

    class InstallTrace
    {
        public string Name = "", Installer = "", File = "", Note = "";
        public DateTime Start, End;
        public List<string> UninstallKeys = new List<string>();
        public List<TraceItem> Items = new List<TraceItem>();
        public int Count(params LeftKind[] k) { return Items.Count(i => k.Contains(i.Kind)); }
    }

    static class InstallTracker
    {
        public static string Folder
        {
            get { string pd = Environment.GetEnvironmentVariable("ProgramData"); if (string.IsNullOrEmpty(pd)) pd = @"C:\ProgramData"; return Path.Combine(pd, @"GigaTech\Rastros"); }
        }

        // ---------------- hora de última escritura de una clave (no la da .NET)
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle h, IntPtr cls, IntPtr clsLen, IntPtr reserved, IntPtr subKeys, IntPtr maxSub, IntPtr maxCls, IntPtr values, IntPtr maxValName, IntPtr maxValLen, IntPtr sec, out long lastWrite);
        public static DateTime LastWrite(RegistryKey k)
        {
            try { long ft; if (RegQueryInfoKey(k.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out ft) == 0) return DateTime.FromFileTime(ft); } catch { }
            return DateTime.MinValue;
        }

        // ---------------- foto del registro
        // De cada clave se guarda solo un hash de 64 bits de su ruta (480 000 claves ≈ 20 MB en vez de 120). De unas pocas claves «lista»
        // (Run, SharedDLLs, reglas del firewall, OpenWithProgids…) se guardan además los nombres de sus valores, porque ahí los
        // instaladores AÑADEN valores en vez de crear claves.
        public class RegSnap
        {
            public HashSet<long> Keys = new HashSet<long>();
            public Dictionary<string, HashSet<string>> Lists = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        }

        static readonly string[] Trees = { @"HKLM\SOFTWARE", @"HKCU\SOFTWARE", @"HKLM\SYSTEM\CurrentControlSet\Services" };

        static readonly Regex ListRx = new Regex(@"(\\CurrentVersion\\(Run|RunOnce|SharedDLLs|Installer\\Folders)|\\Explorer\\StartupApproved\\Run(32)?|\\FirewallPolicy\\FirewallRules|\\OpenWithProgids|\\OpenWithList)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // claves que Windows y otros programas crean solas todo el rato (y los componentes MSI, que msiexec ya quita al desinstalar)
        static readonly Regex RegNoiseRx = new Regex(
            @"\\Installer\\UserData\\[^\\]+\\Components\\|\\Microsoft\\Windows\\CurrentVersion\\(Explorer|WINEVT|Diagnostics|CloudStore|BackgroundModel|DeliveryOptimization|Store|PushNotifications|Notifications|CapabilityAccessManager|SettingSync|Search|AppHost|Authentication|WindowsUpdate|Component Based Servicing|Group Policy|Shell Extensions\\Cached|Internet Settings\\Cache|AppModel|Holographic|Lock Screen)(\\|$)" +
            @"|\\Microsoft\\Windows\\Shell\\(Bags|BagMRU)|\\Microsoft\\Windows NT\\CurrentVersion\\(Notifications|AppCompatFlags|ProfileList|Winlogon\\Notifications|NetworkList|Schedule\\TaskCache)" +
            @"|\\Microsoft\\(Windows Defender|Windows Search|Cryptography|SystemCertificates|Tracing|EdgeUpdate|Edge|WindowsUpdate|Windows Security Health|SQMClient|PolicyManager|Provisioning|DeviceSync|IdentityCRL|OneDrive|Office\\ClickToRun|Input|InputPersonalization|Speech_OneCore|MSIPC|WcmSvc|Windows\\Windows Error Reporting)(\\|$)" +
            @"|\\Classes\\Local Settings\\|\\Policies\\Microsoft\\Cryptography|\\SystemCertificates\\|\\Services\\(bam|SharedAccess\\Epoch|Tcpip|Dnscache|NlaSvc|iphlpsvc|W32Time|WinDefend|wuauserv|BITS|EventLog\\[^\\]+\\[^\\]+\\State)(\\|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // ---------------- lectura rápida del registro
        // API directa de Windows (sin crear un RegistryKey por clave), el hash de cada ruta se calcula a partir del de su padre (sin
        // armar la ruta como texto) y el trabajo se reparte entre los núcleos por claves de 2.º nivel (HKLM\SOFTWARE\Classes sola
        // tiene ~300 000 claves; repartir solo por las de 1.er nivel dejaría a un núcleo con casi todo).
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegOpenKeyEx(IntPtr hKey, string sub, int opt, int sam, out IntPtr res);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegEnumKeyEx(IntPtr hKey, int index, [Out] char[] name, ref int nameLen, IntPtr reserved, IntPtr cls, IntPtr clsLen, IntPtr lastWrite);
        [DllImport("advapi32.dll")] static extern int RegCloseKey(IntPtr h);
        const int KEY_READ_64 = 0x20019 | 0x0100;
        static readonly IntPtr HKLM_ = new IntPtr(unchecked((int)0x80000002)), HKCU_ = new IntPtr(unchecked((int)0x80000001));
        const ulong FNV = 14695981039346656037UL, FNVP = 1099511628211UL;

        static ulong HAdd(ulong h, string s) { foreach (char ch in s) { h ^= char.ToLowerInvariant(ch); h *= FNVP; } return h; }
        static ulong HChild(ulong parent, string name) { parent ^= '\\'; parent *= FNVP; return HAdd(parent, name); }

        static List<string> SubNames(IntPtr h, char[] buf)
        {
            var r = new List<string>();
            for (int i = 0; ; i++)
            {
                int len = buf.Length;
                if (RegEnumKeyEx(h, i, buf, ref len, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) break;    // 259 = no hay más
                r.Add(new string(buf, 0, len));
            }
            return r;
        }

        static readonly HashSet<string> ListLeaves = new HashSet<string>(new[] { "Run", "RunOnce", "Run32", "SharedDLLs", "Folders", "FirewallRules", "OpenWithProgids", "OpenWithList" }, StringComparer.OrdinalIgnoreCase);

        static HashSet<string> ValueNames(string path)
        {
            try { using (var k = LeftoverScanner.OpenKey(path, false)) if (k != null) return new HashSet<string>(k.GetValueNames(), StringComparer.OrdinalIgnoreCase); } catch { }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        // Lo que se hace con cada clave (un objeto por hilo: sin bloqueos mientras se recorre)
        abstract class Visitor { public abstract bool Visit(Walker w, long hash, string leaf); }

        class Walker
        {
            public readonly List<string> Stack = new List<string>(); public string Root; public Visitor V; public int[] Count;
            readonly char[] buf = new char[512];
            public string Path() { return Stack.Count == 0 ? Root : Root + "\\" + string.Join("\\", Stack.ToArray()); }
            public void Walk(IntPtr h, ulong hash)
            {
                foreach (string name in SubNames(h, buf))
                {
                    IntPtr sub; if (RegOpenKeyEx(h, name, 0, KEY_READ_64, out sub) != 0) continue;
                    try
                    {
                        ulong ch = HChild(hash, name); Stack.Add(name); Interlocked.Increment(ref Count[0]);
                        if (V.Visit(this, unchecked((long)ch), name)) Walk(sub, ch);
                        Stack.RemoveAt(Stack.Count - 1);
                    }
                    finally { RegCloseKey(sub); }
                }
            }
        }

        class Item { public string Tree; public IntPtr Root; public string L1, L2; public ulong Hash; }

        // Recorre los 3 árboles: la raíz y el 1.er nivel en este hilo, y cada clave de 2.º nivel (con todo lo que tiene debajo) en paralelo
        static void WalkAll(Func<Visitor> make, Action<Visitor> merge, Action<string> say)
        {
            var count = new int[1]; var main = make(); var items = new List<Item>(); var roots = new List<IntPtr>(); var buf = new char[512];
            try
            {
                foreach (string tree in Trees)
                {
                    IntPtr root; if (RegOpenKeyEx(tree.StartsWith("HKLM") ? HKLM_ : HKCU_, tree.Substring(5), 0, KEY_READ_64, out root) != 0) continue;
                    roots.Add(root);
                    ulong rh = HAdd(FNV, tree); var w = new Walker { Root = tree, V = main, Count = count };
                    if (!main.Visit(w, unchecked((long)rh), tree.Substring(tree.LastIndexOf('\\') + 1))) continue;
                    foreach (string l1 in SubNames(root, buf))
                    {
                        IntPtr h1; if (RegOpenKeyEx(root, l1, 0, KEY_READ_64, out h1) != 0) continue;
                        try
                        {
                            ulong hh1 = HChild(rh, l1); w.Stack.Add(l1);
                            if (main.Visit(w, unchecked((long)hh1), l1))
                                foreach (string l2 in SubNames(h1, buf)) items.Add(new Item { Tree = tree, Root = root, L1 = l1, L2 = l2, Hash = HChild(hh1, l2) });
                            w.Stack.RemoveAt(0);
                        }
                        finally { RegCloseKey(h1); }
                    }
                }
                var sync = new object(); bool stop = false;
                var progress = new Thread(delegate () { while (!stop) { Thread.Sleep(700); if (say != null && !stop) say("Registro: " + count[0].ToString("N0") + " claves…"); } }) { IsBackground = true };
                progress.Start();
                Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, make,
                    delegate (Item it, ParallelLoopState st, Visitor v)
                    {
                        IntPtr h; if (RegOpenKeyEx(it.Root, it.L1 + "\\" + it.L2, 0, KEY_READ_64, out h) != 0) return v;
                        try
                        {
                            var w = new Walker { Root = it.Tree, V = v, Count = count }; w.Stack.Add(it.L1); w.Stack.Add(it.L2); Interlocked.Increment(ref count[0]);
                            if (v.Visit(w, unchecked((long)it.Hash), it.L2)) w.Walk(h, it.Hash);
                        }
                        finally { RegCloseKey(h); }
                        return v;
                    },
                    delegate (Visitor v) { lock (sync) merge(v); });
                stop = true;
                merge(main);
            }
            finally { foreach (var r in roots) RegCloseKey(r); }
        }

        class SnapVisitor : Visitor
        {
            public HashSet<long> Keys = new HashSet<long>(); public Dictionary<string, HashSet<string>> Lists = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            public override bool Visit(Walker w, long hash, string leaf)
            {
                Keys.Add(hash);
                if (ListLeaves.Contains(leaf)) { string p = w.Path(); if (ListRx.IsMatch(p)) Lists[p] = ValueNames(p); }
                return true;
            }
        }

        class DiffVisitor : Visitor
        {
            readonly RegSnap before; public List<string> NewKeys = new List<string>(); public List<KeyValuePair<string, string>> NewVals = new List<KeyValuePair<string, string>>();
            public DiffVisitor(RegSnap b) { before = b; }
            public override bool Visit(Walker w, long hash, string leaf)
            {
                if (!before.Keys.Contains(hash)) { string p = w.Path(); if (!RegNoiseRx.IsMatch(p)) NewKeys.Add(p); return false; }   // clave nueva: no hace falta bajar
                if (ListLeaves.Contains(leaf))
                {
                    string p = w.Path(); HashSet<string> old;
                    if (before.Lists.TryGetValue(p, out old)) foreach (string vn in ValueNames(p)) if (!old.Contains(vn)) NewVals.Add(new KeyValuePair<string, string>(p, vn));
                }
                return true;
            }
        }

        public static RegSnap Snapshot(Action<string> say)
        {
            var s = new RegSnap();
            WalkAll(delegate { return new SnapVisitor(); }, delegate (Visitor v)
            {
                var sv = (SnapVisitor)v; s.Keys.UnionWith(sv.Keys);
                foreach (var kv in sv.Lists) s.Lists[kv.Key] = kv.Value;
            }, say);
            return s;
        }

        // Compara con la foto: claves nuevas (solo las de más arriba) y valores nuevos en las claves «lista»
        static void Diff(RegSnap before, List<string> newKeys, List<KeyValuePair<string, string>> newVals, Action<string> say)
        {
            WalkAll(delegate { return new DiffVisitor(before); }, delegate (Visitor v) { var dv = (DiffVisitor)v; newKeys.AddRange(dv.NewKeys); newVals.AddRange(dv.NewVals); }, say);
        }

        // ---------------- terminar el rastreo: segunda foto + diario USN → rastro
        public static InstallTrace Finish(RegSnap before, List<Usn.Mark> marks, DateTime start, string installer, Action<string> say)
        {
            var tr = new InstallTrace { Installer = installer, Start = start, End = DateTime.Now };
            var newKeys = new List<string>(); var newVals = new List<KeyValuePair<string, string>>();
            Diff(before, newKeys, newVals, say);
            const string svc = @"HKLM\SYSTEM\CurrentControlSet\Services\";
            foreach (string k in newKeys)
            {
                if (k.StartsWith(svc, StringComparison.OrdinalIgnoreCase) && k.IndexOf('\\', svc.Length) < 0) { tr.Items.Add(new TraceItem { Kind = LeftKind.Service, Path = k.Substring(svc.Length) }); continue; }
                tr.Items.Add(new TraceItem { Kind = LeftKind.RegKey, Path = k, Sure = SureKey(k) });
                if (Regex.IsMatch(k, @"\\CurrentVersion\\Uninstall\\[^\\]+$", RegexOptions.IgnoreCase)) tr.UninstallKeys.Add(k);
            }
            foreach (var kv in newVals) tr.Items.Add(new TraceItem { Kind = LeftKind.RegValue, Path = kv.Key, Value = kv.Value });

            if (say != null) say("Leyendo el diario NTFS (archivos creados)…");
            string note; string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            string tasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
            foreach (var kv in Usn.CreatedSince(marks, out note))
            {
                if (kv.Key.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) continue;
                if (kv.Key.StartsWith(tasks + "\\", StringComparison.OrdinalIgnoreCase)) { if (!kv.Value) tr.Items.Add(new TraceItem { Kind = LeftKind.Task, Path = kv.Key.Substring(tasks.Length) }); continue; }
                // lo que cae dentro de Windows (DLL en System32, drivers, fuentes…) puede ser compartido: se anota pero sale como «Revisar»
                bool inWin = kv.Key.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase);
                tr.Items.Add(new TraceItem { Kind = kv.Value ? LeftKind.Dir : LeftKind.File, Path = kv.Key, Sure = !inWin });
            }
            tr.Note = note;

            // ¿qué programa es? La entrada nueva de «Programas y características». Si no hay (reinstalación o actualización), la que se escribió durante el rastreo.
            if (tr.UninstallKeys.Count == 0)
                foreach (string u in new[] { @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" })
                    try
                    {
                        using (var uk = LeftoverScanner.OpenKey(u, false))
                            if (uk != null)
                                foreach (string s in uk.GetSubKeyNames())
                                    using (var k = uk.OpenSubKey(s)) if (k != null && LastWrite(k) >= start.AddMinutes(-1)) tr.UninstallKeys.Add(u + "\\" + s);
                    }
                    catch { }
            foreach (string u in tr.UninstallKeys)
                try { using (var k = LeftoverScanner.OpenKey(u, false)) if (k != null) { string dn = Convert.ToString(k.GetValue("DisplayName")); if (dn.Length > 0 && k.GetValue("SystemComponent") == null) { tr.Name = dn; break; } } } catch { }
            if (tr.Name.Length == 0) foreach (string u in tr.UninstallKeys) try { using (var k = LeftoverScanner.OpenKey(u, false)) if (k != null) { string dn = Convert.ToString(k.GetValue("DisplayName")); if (dn.Length > 0) { tr.Name = dn; break; } } } catch { }
            if (tr.Name.Length == 0) tr.Name = Path.GetFileNameWithoutExtension(installer);
            return tr;
        }

        // claves dentro de «SOFTWARE\Microsoft» pueden ser de Windows trabajando de fondo: «Revisar», salvo las listas típicas de un programa
        static bool SureKey(string k)
        {
            if (!Regex.IsMatch(k, @"\\SOFTWARE\\(WOW6432Node\\)?Microsoft\\", RegexOptions.IgnoreCase)) return true;
            return Regex.IsMatch(k, @"\\CurrentVersion\\(Uninstall|App Paths|Run|RunOnce|SharedDLLs|Installer\\Folders|Explorer\\StartupApproved)\\", RegexOptions.IgnoreCase);
        }

        // ---------------- guardar / leer
        public static string Save(InstallTrace tr)
        {
            Directory.CreateDirectory(Folder);
            string file = Path.Combine(Folder, Regex.Replace(tr.Name, @"[^\w\-\. ]+", "_").Trim() + "_" + tr.Start.ToString("yyyyMMdd_HHmmss") + ".xml");
            var x = new XElement("Rastro", new XAttribute("version", 1), new XAttribute("programa", tr.Name), new XAttribute("instalador", tr.Installer),
                new XAttribute("inicio", tr.Start.ToString("o")), new XAttribute("fin", tr.End.ToString("o")), new XAttribute("nota", tr.Note ?? ""),
                tr.UninstallKeys.Select(u => new XElement("Desinstalar", new XAttribute("clave", u))),
                tr.Items.Select(i => new XElement("Elemento", new XAttribute("tipo", i.Kind.ToString()), new XAttribute("ruta", i.Path), new XAttribute("valor", i.Value ?? ""), new XAttribute("seguro", i.Sure ? 1 : 0))));
            x.Save(file); tr.File = file; return file;
        }

        static InstallTrace Load(string file)
        {
            try
            {
                var x = XElement.Load(file);
                var tr = new InstallTrace { File = file, Name = (string)x.Attribute("programa") ?? "", Installer = (string)x.Attribute("instalador") ?? "", Note = (string)x.Attribute("nota") ?? "" };
                DateTime d; if (DateTime.TryParse((string)x.Attribute("inicio"), null, System.Globalization.DateTimeStyles.RoundtripKind, out d)) tr.Start = d;
                if (DateTime.TryParse((string)x.Attribute("fin"), null, System.Globalization.DateTimeStyles.RoundtripKind, out d)) tr.End = d;
                tr.UninstallKeys = x.Elements("Desinstalar").Select(e => (string)e.Attribute("clave")).Where(s => !string.IsNullOrEmpty(s)).ToList();
                foreach (var e in x.Elements("Elemento"))
                {
                    LeftKind k; if (!Enum.TryParse((string)e.Attribute("tipo"), out k)) continue;
                    string v = (string)e.Attribute("valor");
                    tr.Items.Add(new TraceItem { Kind = k, Path = (string)e.Attribute("ruta") ?? "", Value = string.IsNullOrEmpty(v) ? null : v, Sure = (string)e.Attribute("seguro") != "0" });
                }
                return tr;
            }
            catch { return null; }
        }

        public static List<InstallTrace> All()
        {
            var r = new List<InstallTrace>();
            try { if (Directory.Exists(Folder)) foreach (string f in Directory.GetFiles(Folder, "*.xml")) { var t = Load(f); if (t != null) r.Add(t); } } catch { }
            return r.OrderByDescending(t => t.Start).ToList();
        }

        // Rastro de un programa: el que anotó su entrada de «Programas y características» (el más reciente)
        public static InstallTrace ForProgram(ProgInfo p)
        {
            string rp = p.RegPath;
            return All().FirstOrDefault(t => t.UninstallKeys.Any(u => u.Equals(rp, StringComparison.OrdinalIgnoreCase)));
        }

        // Claves de «Uninstall» con rastro (para marcar la lista de programas)
        public static HashSet<string> TracedKeys()
        {
            return new HashSet<string>(All().SelectMany(t => t.UninstallKeys), StringComparer.OrdinalIgnoreCase);
        }

        public static bool Exists(TraceItem i)
        {
            try
            {
                switch (i.Kind)
                {
                    case LeftKind.Dir: return Directory.Exists(i.Path);
                    case LeftKind.File: return File.Exists(i.Path);
                    case LeftKind.RegKey: using (var k = LeftoverScanner.OpenKey(i.Path, false)) return k != null;
                    case LeftKind.RegValue: using (var k = LeftoverScanner.OpenKey(i.Path, false)) return k != null && k.GetValue(i.Value) != null;
                    case LeftKind.Service: using (var k = LeftoverScanner.OpenKey(@"HKLM\SYSTEM\CurrentControlSet\Services\" + i.Path, false)) return k != null;
                    case LeftKind.Task: return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks") + i.Path);
                }
            }
            catch { }
            return false;
        }
    }

    // ============================================================ VENTANA: INSTALAR CON RASTREO
    class TrackerForm : ToolBase
    {
        TextBox tPath; Button bPick, bStart, bStop, bCancel, bView, bDel, bFolder; PBar pb; RichTextBox log; ListView lv; Label hint;
        volatile bool tracking, stopRequested, cancelRequested;

        public TrackerForm() : base("Instalar con rastreo", "Anota todo lo que crea un instalador (archivos, registro, servicios, tareas) para desinstalarlo después sin dejar restos", 1040, 700)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = Sc(84) };
            top.Controls.Add(new Label { Text = "Instalador (.exe o .msi)", AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(6)) });
            tPath = new TextBox { Location = new Point(Sc(12), Sc(22)), Width = Sc(520), AllowDrop = true };
            bPick = Btn("Elegir…", false, 90); bStart = Btn("Iniciar rastreo", true, 140); bStop = Btn("Terminar rastreo", true, 150); bCancel = Btn("Cancelar", false, 90);
            bStop.Enabled = bCancel.Enabled = false;
            hint = new Label { AutoSize = false, Location = new Point(Sc(12), Sc(56)), Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f),
                Text = "Cierra otros programas mientras instalas: todo lo que se cree en el equipo durante el rastreo se anota. Puedes arrastrar el instalador aquí." };
            top.Controls.AddRange(new Control[] { tPath, bPick, bStart, bStop, bCancel, hint });
            Action placeTop = delegate
            {
                int x = top.ClientSize.Width - Sc(12);
                foreach (var b in new[] { bCancel, bStop, bStart, bPick }) { x -= b.Width; b.Location = new Point(x, Sc(19)); x -= Sc(8); }
                tPath.Width = Math.Max(Sc(200), bPick.Left - Sc(10) - tPath.Left); hint.Width = top.ClientSize.Width - Sc(24);
            };
            top.Resize += delegate { placeTop(); };

            pb = new PBar(Sc) { Visible = false };
            log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.5f), WordWrap = false };
            var logFrame = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(Sc(8), Sc(6), Sc(8), Sc(6)) }; logFrame.Controls.Add(log);
            var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(4), Sc(12), Sc(4)) }; logHost.Controls.Add(logFrame);

            // rastros guardados
            lv = new ListView { BackColor = Brand.Panel, View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, HideSelection = false, MultiSelect = false };
            lv.Columns.Add("Programa rastreado", Sc(330)); lv.Columns.Add("Fecha", Sc(130)); lv.Columns.Add("Archivos y carpetas", Sc(130)); lv.Columns.Add("Registro", Sc(90)); lv.Columns.Add("Servicios y tareas", Sc(120)); lv.Columns.Add("Instalador", Sc(200));
            var listHost = new Panel { Dock = DockStyle.Bottom, Height = Sc(210), Padding = new Padding(Sc(12), Sc(4), Sc(12), 0) };
            listHost.Controls.Add(lv);
            listHost.Controls.Add(new Label { Dock = DockStyle.Top, Height = Sc(20), Text = "Rastros guardados (se usan solos al desinstalar ese programa en «Desinstalar programas»)", ForeColor = Brand.Muted, Font = Brand.Body(8f) });
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
            bView = Btn("Ver rastro", false, 110); bDel = Btn("Borrar rastro", false, 120); bFolder = Btn("Abrir carpeta", false, 120);
            bar.Controls.AddRange(new Control[] { bView, bDel, bFolder });
            Action placeBar = delegate { int x = bar.ClientSize.Width - Sc(12); foreach (var b in new[] { bFolder, bDel, bView }) { x -= b.Width; b.Location = new Point(x, Sc(8)); x -= Sc(8); } };
            bar.Resize += delegate { placeBar(); };

            Compose(logHost, listHost, bar, pb, top); placeTop(); placeBar();

            bPick.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "Instaladores (*.exe;*.msi)|*.exe;*.msi|Todos los archivos|*.*", Title = "Elige el instalador" })
                    if (d.ShowDialog(this) == DialogResult.OK) tPath.Text = d.FileName;
            };
            tPath.DragEnter += delegate (object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            tPath.DragDrop += delegate (object s, DragEventArgs e) { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) tPath.Text = f[0]; };
            bStart.Click += delegate { Start(); };
            bStop.Click += delegate { stopRequested = true; bStop.Enabled = bCancel.Enabled = false; };
            bCancel.Click += delegate
            {
                if (GigaBox.Show(this, "¿Cancelar el rastreo? No se guardará nada (lo instalado se queda instalado).", "Cancelar rastreo", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                { cancelRequested = true; bStop.Enabled = bCancel.Enabled = false; }
            };
            bView.Click += delegate { ShowTrace(); };
            lv.DoubleClick += delegate { ShowTrace(); };
            bDel.Click += delegate
            {
                var t = Selected(); if (t == null) return;
                if (GigaBox.Show(this, "¿Borrar el rastro de «" + t.Name + "»?\n\nNo se desinstala nada: solo se olvida lo que se anotó. Al desinstalarlo se usará la búsqueda normal de restos.", "Borrar rastro", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try { File.Delete(t.File); } catch (Exception ex) { GigaBox.Show(this, "No se pudo borrar: " + ex.Message, "Borrar rastro"); }
                LoadTraces();
            };
            bFolder.Click += delegate { try { Directory.CreateDirectory(InstallTracker.Folder); Process.Start("explorer.exe", "\"" + InstallTracker.Folder + "\""); } catch { } };
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (!tracking) return;
                if (GigaBox.Show(this, "Hay un rastreo en curso. Si cierras ahora no se guardará.\n\n¿Cerrar igualmente?", "Rastreo en curso", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
                else cancelRequested = true;
            };
            Shown += delegate
            {
                LoadTraces();
                L("Cómo funciona:");
                L("  1. Elige el instalador y pulsa «Iniciar rastreo». Se toma una foto del registro (unos 15 s).");
                L("  2. Se abre el instalador: instálalo como siempre.");
                L("  3. Si quieres, abre el programa una vez (así se anota también su configuración) y ciérralo.");
                L("  4. Pulsa «Terminar rastreo»: se compara todo y se guarda el rastro.");
                L("");
                L("Al desinstalar ese programa en «Desinstalar programas» (columna «Rastro» ✔), todo lo anotado sale como resto «Seguro».");
                L("Los rastros se guardan en " + InstallTracker.Folder + " (en este equipo; sirven aunque la Caja se use desde un USB).");
            };
        }

        void L(string s) { UI(delegate { log.AppendText(s + "\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); }
        void Say(int pct, string s) { UI(delegate { pb.Set(pct, s, ""); }); }

        InstallTrace Selected() { return lv.SelectedItems.Count == 0 ? null : (InstallTrace)lv.SelectedItems[0].Tag; }

        void LoadTraces()
        {
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var t in InstallTracker.All())
                lv.Items.Add(new ListViewItem(new[] { t.Name, t.Start.ToString("dd/MM/yyyy HH:mm"), t.Count(LeftKind.Dir, LeftKind.File).ToString(), t.Count(LeftKind.RegKey, LeftKind.RegValue).ToString(), t.Count(LeftKind.Service, LeftKind.Task).ToString(), Path.GetFileName(t.Installer) }) { Tag = t });
            lv.EndUpdate();
        }

        void ShowTrace()
        {
            var t = Selected(); if (t == null) return;
            log.Clear();
            L("Rastro de «" + t.Name + "»  ·  " + t.Start.ToString("dd/MM/yyyy HH:mm") + " → " + t.End.ToString("HH:mm") + "  ·  " + Path.GetFileName(t.Installer));
            if (!string.IsNullOrEmpty(t.Note)) L("⚠ " + t.Note);
            foreach (string u in t.UninstallKeys) L("Entrada en Programas y características: " + u);
            Dump(t);
        }

        void Dump(InstallTrace t)
        {
            foreach (var g in new[] { new { K = new[] { LeftKind.Dir, LeftKind.File }, T = "Archivos y carpetas" }, new { K = new[] { LeftKind.RegKey, LeftKind.RegValue }, T = "Registro" }, new { K = new[] { LeftKind.Service }, T = "Servicios" }, new { K = new[] { LeftKind.Task }, T = "Tareas programadas" } })
            {
                var items = t.Items.Where(i => g.K.Contains(i.Kind)).OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList(); if (items.Count == 0) continue;
                L(""); L("── " + g.T + " (" + items.Count + ")");
                foreach (var i in items) L((i.Sure ? "  " : "  [revisar] ") + i.Path + (i.Value != null ? "  →  " + i.Value : ""));
            }
        }

        void Start()
        {
            if (tracking) return;
            string inst = tPath.Text.Trim().Trim('"');
            if (!File.Exists(inst)) { GigaBox.Show(this, "Elige el instalador (.exe o .msi) con «Elegir…» o arrástralo al cuadro.", "Instalar con rastreo"); return; }
            if (GigaBox.Show(this, "Se va a instalar «" + Path.GetFileName(inst) + "» anotando todo lo que cree en el equipo.\n\n" +
                "1. Primero se toma una foto del registro (unos segundos).\n2. Se abre el instalador: instálalo como siempre.\n" +
                "3. Al terminar, si quieres, abre el programa una vez (así también se anota su configuración) y ciérralo.\n4. Pulsa «Terminar rastreo».\n\n" +
                "Mientras tanto no instales ni actualices otras cosas: también se anotarían. ¿Empezar?", "Instalar con rastreo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            tracking = true; stopRequested = cancelRequested = false;
            bStart.Enabled = bPick.Enabled = tPath.Enabled = bDel.Enabled = false; bCancel.Enabled = true; bStop.Enabled = false;
            log.Clear(); pb.Visible = true; pb.Active = true;
            var th = Brand.Work(this, delegate ()
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    Say(-1, "Foto del registro antes de instalar…");
                    var before = InstallTracker.Snapshot(delegate (string s) { Say(-1, s); });
                    var marks = Usn.MarkAll();
                    L("Foto del registro: " + before.Keys.Count.ToString("N0") + " claves (" + sw.Elapsed.TotalSeconds.ToString("0") + " s). Diario NTFS marcado en: " + (marks.Count > 0 ? string.Join(", ", marks.Select(m => m.Drive + ":").ToArray()) : "ningún disco (no se anotarán archivos)"));
                    if (cancelRequested) { L("Rastreo cancelado."); return; }
                    DateTime start = DateTime.Now;
                    Process ps = null;
                    try
                    {
                        ps = inst.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                            ? Process.Start(new ProcessStartInfo("msiexec.exe", "/i \"" + inst + "\"") { UseShellExecute = false })
                            : Process.Start(new ProcessStartInfo(inst) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(inst) });
                    }
                    catch (Exception ex) { L("No se pudo abrir el instalador: " + ex.Message); return; }
                    L("Instalador abierto: " + Path.GetFileName(inst) + ". Instálalo como siempre.");
                    UI(delegate { bStop.Enabled = true; });
                    bool done = false; var wait = Stopwatch.StartNew();
                    while (!stopRequested && !cancelRequested)
                    {
                        bool running = (ps != null && !ps.HasExited) || UninstallForm.UninstallHelperRunning(start, "") != null;
                        string tm = ((int)wait.Elapsed.TotalMinutes) + ":" + wait.Elapsed.Seconds.ToString("00");
                        if (!running && !done)
                        {
                            done = true;
                            L("El instalador terminó. Si quieres, abre el programa una vez y ciérralo; después pulsa «Terminar rastreo».");
                            UI(delegate { Brand.Done(this, "Instalador terminado", "Pulsa «Terminar rastreo» para guardar lo que se instaló.", true); });
                        }
                        Say(-1, running ? "Instalando… " + tm + "   (pulsa «Terminar rastreo» cuando acabes)" : "Instalador terminado · pulsa «Terminar rastreo»   " + tm);
                        Thread.Sleep(1000);
                    }
                    if (cancelRequested) { L("Rastreo cancelado: no se guardó nada."); return; }
                    sw.Restart();
                    Say(-1, "Foto del registro después de instalar…");
                    var tr = InstallTracker.Finish(before, marks, start, inst, delegate (string s) { Say(-1, s); });
                    string file = InstallTracker.Save(tr);
                    L("");
                    L("✔ Rastro guardado: «" + tr.Name + "»  (" + sw.Elapsed.TotalSeconds.ToString("0") + " s)");
                    L("  " + tr.Count(LeftKind.Dir, LeftKind.File) + " carpetas y archivos · " + tr.Count(LeftKind.RegKey, LeftKind.RegValue) + " claves y valores del registro · " + tr.Count(LeftKind.Service) + " servicios · " + tr.Count(LeftKind.Task) + " tareas");
                    if (tr.UninstallKeys.Count == 0) L("⚠ No apareció ninguna entrada nueva en Programas y características: el rastro se guardó, pero el asistente de desinstalar no podrá asociarlo a un programa.");
                    if (!string.IsNullOrEmpty(tr.Note)) L("⚠ " + tr.Note);
                    L("  Archivo: " + file);
                    Dump(tr);
                    UI(delegate { Brand.Done(this, "Rastro guardado", "«" + tr.Name + "»: " + tr.Items.Count + " elementos anotados.", true); });
                }
                catch (Exception ex) { L("ERROR: " + ex.Message); }
                finally
                {
                    tracking = false;
                    UI(delegate { pb.Active = false; pb.Visible = false; bStart.Enabled = bPick.Enabled = tPath.Enabled = bDel.Enabled = true; bStop.Enabled = bCancel.Enabled = false; LoadTraces(); });
                }
            });
            th.IsBackground = true; th.Start();
        }
    }
}
