using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CajaGigaTech
{
    // ============================================================ INDICE
    // Lee la tabla maestra de archivos (MFT) de cada volumen NTFS con FSCTL_ENUM_USN_DATA, la guarda en disco y la mantiene al
    // dia con el diario de cambios NTFS (USN): al abrir solo se aplican los cambios desde la ultima vez (1–2 s en vez de ~30 s)
    // y con la ventana abierta los archivos nuevos, borrados o renombrados se ven en vivo. Sin MFT (otros formatos, sin
    // permisos) recorre las carpetas.
    //
    // Formato compacto: los nombres repetidos («index.js», «desktop.ini»…) se guardan una sola vez; cada elemento lleva solo el
    // numero de su nombre, el de su carpeta y si es carpeta. Los numeros de los elementos no cambian mientras la ventana esta
    // abierta: lo borrado queda con nombre vacio (la busqueda ya lo salta) y lo nuevo se agrega al final.
    sealed class NameView
    {
        readonly IndexStore s; readonly bool low;
        public NameView(IndexStore s, bool low) { this.s = s; this.low = low; }
        public string this[int i] { get { return low ? s.Lowers[s.NameId[i]] : s.Names[s.NameId[i]]; } }
    }

    // Arreglos con espacio de sobra. Se escriben en su sitio (solo el hilo del indice); una vista vieja que mira el mismo
    // almacen ve los cambios, y si hay que agrandar se crea uno nuevo (las vistas viejas siguen con el suyo, intacto).
    sealed class IndexStore
    {
        public string[] Names, Lowers; public int NameCount;
        public int[] NameId, Parent; public bool[] IsDir; public int Count;
        public IndexStore(int names, int items)
        {
            Names = new string[Math.Max(16, names)]; Lowers = new string[Names.Length];
            NameId = new int[Math.Max(16, items)]; Parent = new int[NameId.Length]; IsDir = new bool[NameId.Length];
            Names[0] = ""; Lowers[0] = ""; NameCount = 1;
        }
        public IndexStore Grow(int names, int items)
        {
            var g = new IndexStore(Math.Max(Names.Length, names), Math.Max(NameId.Length, items));
            Array.Copy(Names, g.Names, NameCount); Array.Copy(Lowers, g.Lowers, NameCount); g.NameCount = NameCount;
            Array.Copy(NameId, g.NameId, Count); Array.Copy(Parent, g.Parent, Count); Array.Copy(IsDir, g.IsDir, Count); g.Count = Count;
            return g;
        }
    }

    class FileIndex
    {
        readonly IndexStore s;
        public readonly NameView Name, Lower;
        public int[] Parent { get { return s.Parent; } }
        public bool[] IsDir { get { return s.IsDir; } }
        public readonly int Count, NameCount;
        public string Info = "";
        public bool UsedMft;
        internal FileIndex(IndexStore s, string info, bool mft)
        {
            this.s = s; Count = s.Count; NameCount = s.NameCount; Info = info; UsedMft = mft;
            Name = new NameView(s, false); Lower = new NameView(s, true);
        }
        // Para comparar una sola vez cada nombre distinto
        public int NameIdOf(int i) { return s.NameId[i]; }
        public string LowerOfId(int id) { return s.Lowers[id]; }
        public string NameOfId(int id) { return s.Names[id]; }

        public string PathOf(int i)
        {
            var parts = new List<string>(); int guard = 0;
            while (i >= 0 && guard++ < 512) { parts.Add(Name[i]); i = Parent[i]; }
            parts.Reverse();
            string p = string.Join("\\", parts.ToArray());
            return p.Length == 2 && p[1] == ':' ? p + "\\" : p;
        }
        public string DirOf(int i) { return Parent[i] < 0 ? "" : PathOf(Parent[i]); }

        // Compatibilidad: indexar todo de cero (o solo una carpeta, en pruebas)
        public static FileIndex Build(string onlyRoot, Action<string> progress, Func<bool> cancel)
        {
            var t = new IndexTracker(); return t.Open(onlyRoot, false, progress, cancel);
        }
    }

    // ============================================================ ARMADO, DISCO Y DIARIO USN
    class IndexTracker : IDisposable
    {
        public static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GigaTech\indice-archivos.bin"); } }
        const int Magic = 0x58495447, Version = 1;          // "GTIX"
        const long KeyMask = 0x0000FFFFFFFFFFFF;             // numero de registro de la MFT (sin el numero de secuencia)

        class Vol
        {
            public string Letter; public int Root = -1; public long RootKey = -1;
            public bool Journal; public long JournalId, NextUsn;
            public int Base; public long[] Keys = new long[0];                  // Keys[k] es el elemento Base+k (ordenadas)
            public Dictionary<long, int> Extra = new Dictionary<long, int>();   // lo agregado despues
            public IntPtr H = new IntPtr(-1);
        }

        IndexStore s = new IndexStore(1 << 16, 1 << 16);
        Dictionary<string, int> dedupe = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly List<Vol> vols = new List<Vol>();
        readonly List<string> parts = new List<string>();
        bool mft; string info = "";
        Thread live; volatile bool stop; readonly object gate = new object();
        public volatile bool Dirty;                          // hay cambios sin guardar
        public volatile bool NeedRebuild;                    // el diario se corto: hay que leer todo de nuevo
        List<int> touched = new List<int>();                 // elementos que cambiaron desde el ultimo aviso (en vivo)

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, uint inSize, IntPtr outBuf, uint outSize, out uint ret, IntPtr ov);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static readonly IntPtr Bad = new IntPtr(-1);

        // ---------------------------------------------------- almacen
        int NameIdFor(string name)
        {
            if (name.Length == 0) return 0;
            int id;
            if (dedupe != null && dedupe.TryGetValue(name, out id)) return id;
            if (s.NameCount == s.Names.Length) s = s.Grow(s.Names.Length + s.Names.Length / 2, 0);
            id = s.NameCount;
            string lw = name.ToLowerInvariant();
            s.Names[id] = name; s.Lowers[id] = string.Equals(lw, name, StringComparison.Ordinal) ? name : lw;
            s.NameCount = id + 1;                            // se publica despues de escribir el nombre
            if (dedupe != null) dedupe[name] = id;
            return id;
        }
        int Add(string name, int parent, bool dir)
        {
            int nid = NameIdFor(name);
            if (s.Count == s.NameId.Length) s = s.Grow(0, s.Count + s.Count / 2);
            int i = s.Count; s.NameId[i] = nid; s.Parent[i] = parent; s.IsDir[i] = dir; s.Count = i + 1;
            return i;
        }

        public FileIndex Snapshot() { lock (gate) return new FileIndex(s, info, mft); }

        // ---------------------------------------------------- abrir: disco + diario, o leer todo
        // useSaved = false: lee todo de cero (boton Reindexar)
        public FileIndex Open(string onlyRoot, bool useSaved, Action<string> progress, Func<bool> cancel)
        {
            var sw = Stopwatch.StartNew();
            if (onlyRoot != null) { Walk(onlyRoot, progress, cancel); parts.Add(onlyRoot + " (recorrido)"); }
            else
            {
                Dictionary<string, SavedVol> saved = useSaved ? LoadSaved() : null;
                foreach (var dr in DriveInfo.GetDrives())
                {
                    if (cancel()) break;
                    if (dr.DriveType != DriveType.Fixed && dr.DriveType != DriveType.Removable) continue;
                    try { if (!dr.IsReady) continue; } catch { continue; }
                    string letter = dr.Name.Substring(0, 1).ToUpperInvariant();
                    string fmt = ""; try { fmt = dr.DriveFormat; } catch { }
                    bool ok = false; string how = "recorrido";
                    if (fmt == "NTFS")
                    {
                        var v = new Vol { Letter = letter };
                        try
                        {
                            v.H = CreateFile(@"\\.\" + letter + ":", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                            if (v.H != Bad)
                            {
                                long first;
                                v.Journal = QueryJournal(v.H, out v.JournalId, out first, out v.NextUsn);
                                SavedVol sv;
                                if (v.Journal && saved != null && saved.TryGetValue(letter, out sv) && sv.JournalId == v.JournalId && sv.NextUsn >= first && sv.NextUsn <= v.NextUsn)
                                {
                                    if (progress != null) progress("Poniendo al día " + letter + ": …");
                                    long now = v.NextUsn;
                                    LoadVol(v, sv); v.NextUsn = sv.NextUsn;
                                    int changes;
                                    ok = ReadJournal(v, out changes) && v.NextUsn >= now;
                                    if (ok) how = "guardado + " + changes.ToString("N0") + " cambios";
                                    else { RemoveVolEntries(v); }
                                }
                                if (!ok)
                                {
                                    if (progress != null) progress("Leyendo " + letter + ": …");
                                    if (v.Journal) { long f2; QueryJournal(v.H, out v.JournalId, out f2, out v.NextUsn); }
                                    ok = EnumMft(v);
                                    if (ok)
                                    {
                                        how = "MFT"; int ch;
                                        if (v.Journal && !ReadJournal(v, out ch)) v.Journal = false;     // lo que cambio mientras se leia
                                    }
                                    else RemoveVolEntries(v);
                                }
                            }
                        }
                        catch { ok = false; }
                        if (ok) { vols.Add(v); mft = true; if (!v.Journal) how += ", sin diario"; }
                        else if (v.H != Bad) { CloseHandle(v.H); v.H = Bad; }
                    }
                    if (!ok) Walk(dr.Name, progress, cancel);
                    parts.Add(letter + ": (" + how + ")");
                }
            }
            dedupe = null;                                   // ya no hace falta: lo que llegue en vivo se agrega sin buscar repetidos
            info = s.Count.ToString("N0") + " elementos  ·  " + string.Join(", ", parts.ToArray()) + "  ·  " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s";
            Dirty = true;
            return Snapshot();
        }

        // Borra lo que se cargo de un volumen que al final no sirvio (solo puede ser lo ultimo agregado)
        void RemoveVolEntries(Vol v)
        {
            if (v.Root >= 0 && v.Root <= s.Count) s.Count = v.Root;
            v.Root = -1;
            v.Keys = new long[0]; v.Extra.Clear(); v.RootKey = -1;
        }

        // ---------------------------------------------------- MFT
        bool EnumMft(Vol v)
        {
            v.Root = s.Count; Add(v.Letter + ":", -1, true);
            IntPtr inb = Marshal.AllocHGlobal(24), buf = Marshal.AllocHGlobal(1 << 16);
            var keys = new List<long>(1 << 16); var pkeys = new List<long>(1 << 16); var nids = new List<int>(1 << 16); var dirs = new List<bool>(1 << 16);
            bool good = true;
            try
            {
                Marshal.WriteInt64(inb, 0, 0); Marshal.WriteInt64(inb, 8, 0); Marshal.WriteInt64(inb, 16, long.MaxValue);
                while (true)
                {
                    uint ret;
                    if (!DeviceIoControl(v.H, 0x900B3, inb, 24, buf, 1 << 16, out ret, IntPtr.Zero)) break;
                    if (ret <= 8) break;
                    Marshal.WriteInt64(inb, 0, Marshal.ReadInt64(buf, 0));
                    int off = 8;
                    while (off < ret)
                    {
                        int len = Marshal.ReadInt32(buf, off); if (len <= 0) break;
                        if (Marshal.ReadInt16(buf, off + 4) != 2) { good = false; break; }
                        long frn = Marshal.ReadInt64(buf, off + 8) & KeyMask, pfrn = Marshal.ReadInt64(buf, off + 16) & KeyMask;
                        int attr = Marshal.ReadInt32(buf, off + 52); int nl = Marshal.ReadInt16(buf, off + 56), no = Marshal.ReadInt16(buf, off + 58);
                        if (frn == pfrn) v.RootKey = frn;
                        else
                        {
                            keys.Add(frn); pkeys.Add(pfrn); dirs.Add((attr & 0x10) != 0);
                            nids.Add(NameIdFor(Marshal.PtrToStringUni(IntPtr.Add(buf, off + no), nl / 2)));
                        }
                        off += len;
                    }
                    if (!good) break;
                }
            }
            finally { Marshal.FreeHGlobal(inb); Marshal.FreeHGlobal(buf); }
            if (!good || keys.Count == 0) return false;
            if (v.RootKey < 0) v.RootKey = 5;                // la raiz de NTFS es siempre el registro 5
            // Ordenadas por numero de registro: el elemento de cada clave es Base + su posicion (busqueda binaria, sin diccionario)
            var ka = keys.ToArray(); var order = new int[ka.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort((long[])ka.Clone(), order);
            v.Base = s.Count; v.Keys = new long[ka.Length];
            if (s.Count + ka.Length > s.NameId.Length) s = s.Grow(0, s.Count + ka.Length + (1 << 16));
            for (int k = 0; k < order.Length; k++) { int o = order[k]; v.Keys[k] = ka[o]; }
            for (int k = 0; k < order.Length; k++)
            {
                int o = order[k], i = v.Base + k;
                s.NameId[i] = nids[o]; s.IsDir[i] = dirs[o]; s.Parent[i] = v.Root;
            }
            s.Count = v.Base + ka.Length;
            for (int k = 0; k < order.Length; k++)
            {
                int p = Find(v, pkeys[order[k]]); s.Parent[v.Base + k] = p >= 0 ? p : v.Root;
            }
            return true;
        }

        // Elemento vivo con esa clave, o -1
        int Find(Vol v, long key)
        {
            if (key == v.RootKey) return v.Root;
            int i;
            if (v.Extra.TryGetValue(key, out i)) return i;
            int k = Array.BinarySearch(v.Keys, key);
            if (k < 0) return -1;
            i = v.Base + k;
            return s.NameId[i] == 0 ? -1 : i;
        }

        // ---------------------------------------------------- diario USN
        static bool QueryJournal(IntPtr h, out long id, out long first, out long next)
        {
            id = first = next = 0;
            IntPtr buf = Marshal.AllocHGlobal(80);
            try
            {
                uint ret;
                if (!DeviceIoControl(h, 0x900F4, IntPtr.Zero, 0, buf, 80, out ret, IntPtr.Zero) || ret < 24) return false;
                id = Marshal.ReadInt64(buf, 0); first = Marshal.ReadInt64(buf, 8); next = Marshal.ReadInt64(buf, 16);
                return true;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // Aplica los cambios desde v.NextUsn hasta el final del diario. false = el diario ya no tiene esos cambios (hay que
        // leer todo de nuevo). Los registros se aplican igual aunque se repitan: cada uno dice el nombre y carpeta actuales.
        bool ReadJournal(Vol v, out int changes)
        {
            changes = 0;
            if (!v.Journal || v.H == Bad) return true;
            const int Size = 1 << 16;
            IntPtr inb = Marshal.AllocHGlobal(40), buf = Marshal.AllocHGlobal(Size);
            try
            {
                while (true)
                {
                    Marshal.WriteInt64(inb, 0, v.NextUsn); Marshal.WriteInt32(inb, 8, -1); Marshal.WriteInt32(inb, 12, 0);
                    Marshal.WriteInt64(inb, 16, 0); Marshal.WriteInt64(inb, 24, 0); Marshal.WriteInt64(inb, 32, v.JournalId);
                    uint ret;
                    if (!DeviceIoControl(v.H, 0x900BB, inb, 40, buf, Size, out ret, IntPtr.Zero))
                    {
                        return false;                        // diario borrado, recortado o reiniciado: hay que leer todo
                    }
                    if (ret < 8) return true;
                    long next = Marshal.ReadInt64(buf, 0);
                    int off = 8;
                    lock (gate)
                        while (off < ret)
                        {
                            int len = Marshal.ReadInt32(buf, off); if (len <= 0) break;
                            if (Marshal.ReadInt16(buf, off + 4) == 2 && Apply(v, buf, off)) changes++;
                            off += len;
                        }
                    if (next == v.NextUsn) return true;
                    v.NextUsn = next;
                    if (ret == 8) return true;
                }
            }
            finally { Marshal.FreeHGlobal(inb); Marshal.FreeHGlobal(buf); }
        }

        bool Apply(Vol v, IntPtr buf, int off)
        {
            const int Create = 0x100, Delete = 0x200, RenameOld = 0x1000;
            long key = Marshal.ReadInt64(buf, off + 8) & KeyMask, pkey = Marshal.ReadInt64(buf, off + 16) & KeyMask;
            int reason = Marshal.ReadInt32(buf, off + 40), attr = Marshal.ReadInt32(buf, off + 52);
            if (key == v.RootKey) return false;
            int i = Find(v, key);
            if ((reason & Delete) != 0)
            {
                if (i < 0) return false;
                s.NameId[i] = 0; v.Extra.Remove(key); Dirty = true; if (live != null) touched.Add(i); return true;
            }
            if ((reason & RenameOld) != 0) return false;     // viene seguido del nombre nuevo
            int nl = Marshal.ReadInt16(buf, off + 56), no = Marshal.ReadInt16(buf, off + 58);
            string name = Marshal.PtrToStringUni(IntPtr.Add(buf, off + no), nl / 2);
            int p = Find(v, pkey); if (p < 0) p = v.Root;
            bool dir = (attr & 0x10) != 0;
            if (i >= 0)
            {
                if (s.Parent[i] == p && string.Equals(s.Names[s.NameId[i]], name, StringComparison.Ordinal)) return false;
                int nid = NameIdFor(name);                   // antes de tomar los arreglos: puede agrandar el almacen
                s.Parent[i] = p; s.IsDir[i] = dir; s.NameId[i] = nid; Dirty = true; if (live != null) touched.Add(i); return true;
            }
            if ((reason & Create) == 0 && name.Length == 0) return false;
            int ni = Add(name, p, dir); v.Extra[key] = ni; Dirty = true; if (live != null) touched.Add(ni); return true;
        }

        // ---------------------------------------------------- en vivo
        // Revisa el diario cada ~1,5 s mientras la ventana esta abierta y avisa si hubo cambios
        public void StartLive(Action<FileIndex, int[]> changed)
        {
            if (live != null || vols.Count == 0) return;
            live = new Thread(delegate ()
            {
                while (!stop)
                {
                    for (int w = 0; w < 15 && !stop; w++) Thread.Sleep(100);
                    if (stop) break;
                    int total = 0;
                    foreach (var v in vols)
                    {
                        if (!v.Journal) continue;
                        int ch;
                        try { if (!ReadJournal(v, out ch)) { NeedRebuild = true; v.Journal = false; } total += ch; } catch { }
                    }
                    if (stop) break;
                    if (total > 0 || NeedRebuild)
                    {
                        string head = info; int cut = head.IndexOf("  ·  "); if (cut > 0) head = head.Substring(cut);
                        int[] ch; FileIndex snap;
                        lock (gate) { info = s.Count.ToString("N0") + " elementos" + head; ch = touched.ToArray(); touched.Clear(); snap = new FileIndex(s, info, mft); }
                        try { changed(snap, ch); } catch { }
                    }
                }
            });
            live.IsBackground = true; live.Priority = ThreadPriority.BelowNormal; live.Start();
        }

        public void Dispose()
        {
            stop = true;
            if (live != null) { try { live.Join(3000); } catch { } }
            foreach (var v in vols) if (v.H != Bad) { CloseHandle(v.H); v.H = Bad; }
        }

        // ---------------------------------------------------- recorrido normal (sin MFT)
        void Walk(string rootPath, Action<string> progress, Func<bool> cancel)
        {
            int root = Add(rootPath.TrimEnd('\\'), -1, true);
            var st = new Stack<KeyValuePair<string, int>>(); st.Push(new KeyValuePair<string, int>(rootPath, root)); int c = 0;
            while (st.Count > 0 && !cancel())
            {
                var cur = st.Pop();
                try
                {
                    var di = new DirectoryInfo(cur.Key);
                    foreach (var sd in di.EnumerateDirectories())
                    {
                        int idx = Add(sd.Name, cur.Value, true);
                        if ((sd.Attributes & FileAttributes.ReparsePoint) == 0) st.Push(new KeyValuePair<string, int>(sd.FullName, idx));
                    }
                    foreach (var f in di.EnumerateFiles()) Add(f.Name, cur.Value, false);
                }
                catch { }
                if (++c % 500 == 0 && progress != null) progress(s.Count.ToString("N0") + " elementos…");
            }
        }

        // ---------------------------------------------------- archivo en disco
        // Formato: GTIX, version, nombres distintos, y por volumen NTFS con diario: letra, id del diario, siguiente USN, clave
        // de la raiz y sus elementos ordenados por clave (clave, nombre, posicion de la carpeta o -1 = raiz, carpeta si/no).
        // Los volumenes que se recorren (USB FAT, exFAT…) no se guardan: se recorren cada vez.
        // GigaInicio lee este mismo archivo (sin escribirlo).
        public class SavedVol
        {
            public string Letter; public long JournalId, NextUsn, RootKey;
            public long[] Keys; public int[] NameId, Parent; public bool[] IsDir;
            public string[] Names;                           // tabla comun
        }

        public static Dictionary<string, SavedVol> LoadSaved() { return LoadSaved(FilePath); }
        public static Dictionary<string, SavedVol> LoadSaved(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var r = new BinaryReader(fs, System.Text.Encoding.UTF8))
                {
                    if (r.ReadInt32() != Magic || r.ReadInt32() != Version) return null;
                    int nn = r.ReadInt32(); var names = new string[nn]; names[0] = "";
                    for (int i = 1; i < nn; i++) names[i] = r.ReadString();
                    int nv = r.ReadInt32(); var res = new Dictionary<string, SavedVol>(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < nv; k++)
                    {
                        var v = new SavedVol { Letter = r.ReadString(), JournalId = r.ReadInt64(), NextUsn = r.ReadInt64(), RootKey = r.ReadInt64(), Names = names };
                        int n = r.ReadInt32();
                        v.Keys = new long[n]; v.NameId = new int[n]; v.Parent = new int[n]; v.IsDir = new bool[n];
                        var b = r.ReadBytes(n * 8); Buffer.BlockCopy(b, 0, v.Keys, 0, b.Length);
                        b = r.ReadBytes(n * 4); Buffer.BlockCopy(b, 0, v.NameId, 0, b.Length);
                        b = r.ReadBytes(n * 4); Buffer.BlockCopy(b, 0, v.Parent, 0, b.Length);
                        b = r.ReadBytes(n); for (int i = 0; i < n; i++) v.IsDir[i] = b[i] != 0;
                        if (b.Length != n) return null;
                        res[v.Letter] = v;
                    }
                    return res;
                }
            }
            catch { return null; }
        }

        void LoadVol(Vol v, SavedVol sv)
        {
            v.Root = Add(v.Letter + ":", -1, true); v.RootKey = sv.RootKey;
            int n = sv.Keys.Length;
            var map = new int[sv.Names.Length];                // id guardado -> id actual (primero: puede agrandar el almacen)
            for (int k = 0; k < n; k++)
            {
                int old = sv.NameId[k];
                if (old > 0 && old < map.Length && map[old] == 0) map[old] = NameIdFor(sv.Names[old]);
            }
            if (s.Count + n > s.NameId.Length) s = s.Grow(0, s.Count + n + (1 << 16));
            v.Base = s.Count; v.Keys = sv.Keys;
            for (int k = 0; k < n; k++)
            {
                int old = sv.NameId[k], i = v.Base + k, p = sv.Parent[k];
                s.NameId[i] = old > 0 && old < map.Length ? map[old] : 0; s.IsDir[i] = sv.IsDir[k]; s.Parent[i] = p >= 0 && p < n ? v.Base + p : v.Root;
            }
            s.Count = v.Base + n;
        }

        // Guarda compactado (sin lo borrado, ordenado por clave). Se escribe a .parcial y se renombra: nunca queda a medias.
        readonly object saving = new object();
        public bool Save()
        {
            if (vols.Count == 0) return false;
            lock (saving) try
            {
                var posOf = new int[s.Count]; for (int i = 0; i < posOf.Length; i++) posOf[i] = -1;
                var outVols = new List<SavedVol>(); var ids = new Dictionary<string, int>(StringComparer.Ordinal); var names = new List<string> { "" };
                lock (gate)
                {
                    foreach (var v in vols)
                    {
                        if (!v.Journal) continue;
                        var keys = new List<long>(v.Keys.Length + v.Extra.Count); var items = new List<int>(keys.Capacity);
                        for (int k = 0; k < v.Keys.Length; k++) { int i = v.Base + k; if (s.NameId[i] != 0) { keys.Add(v.Keys[k]); items.Add(i); } }
                        foreach (var e in v.Extra) if (s.NameId[e.Value] != 0) { keys.Add(e.Key); items.Add(e.Value); }
                        var ka = keys.ToArray(); var ia = items.ToArray(); Array.Sort(ka, ia);
                        for (int k = 0; k < ia.Length; k++) posOf[ia[k]] = k;
                        var sv = new SavedVol { Letter = v.Letter, JournalId = v.JournalId, NextUsn = v.NextUsn, RootKey = v.RootKey, Keys = ka, NameId = new int[ia.Length], Parent = new int[ia.Length], IsDir = new bool[ia.Length] };
                        for (int k = 0; k < ia.Length; k++)
                        {
                            int i = ia[k]; string nm = s.Names[s.NameId[i]]; int id;
                            if (!ids.TryGetValue(nm, out id)) { id = names.Count; names.Add(nm); ids[nm] = id; }
                            int par = s.Parent[i]; sv.NameId[k] = id; sv.IsDir[k] = s.IsDir[i];
                            sv.Parent[k] = par >= 0 && par < posOf.Length ? posOf[par] : -1;
                        }
                        for (int k = 0; k < ia.Length; k++) posOf[ia[k]] = -1;
                        outVols.Add(sv);
                    }
                    Dirty = false;
                }
                if (outVols.Count == 0) return false;
                string path = FilePath, tmp = path + ".parcial";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (var w = new BinaryWriter(fs, System.Text.Encoding.UTF8))
                {
                    w.Write(Magic); w.Write(Version); w.Write(names.Count);
                    for (int i = 1; i < names.Count; i++) w.Write(names[i]);
                    w.Write(outVols.Count);
                    foreach (var sv in outVols)
                    {
                        int n = sv.Keys.Length;
                        w.Write(sv.Letter); w.Write(sv.JournalId); w.Write(sv.NextUsn); w.Write(sv.RootKey); w.Write(n);
                        var b = new byte[n * 8]; Buffer.BlockCopy(sv.Keys, 0, b, 0, b.Length); w.Write(b);
                        b = new byte[n * 4]; Buffer.BlockCopy(sv.NameId, 0, b, 0, b.Length); w.Write(b);
                        Buffer.BlockCopy(sv.Parent, 0, b, 0, b.Length); w.Write(b);
                        b = new byte[n]; for (int i = 0; i < n; i++) b[i] = sv.IsDir[i] ? (byte)1 : (byte)0; w.Write(b);
                    }
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch { return false; }
        }
    }
}
