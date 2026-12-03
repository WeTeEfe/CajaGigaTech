using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ QUIEN TIENE ABIERTO UN ARCHIVO
    // Restart Manager de Windows (el mismo al que preguntan los instaladores): los programas que tienen abiertos estos
    // archivos, tambien los de las carpetas indicadas (hasta 2000 archivos).
    static class Lockers
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RM_PROCESS_INFO
        {
            public int Pid; public System.Runtime.InteropServices.ComTypes.FILETIME Start;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
            public int Type; public uint Status, Session; [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
        }
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint h, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint h);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint h, uint nFiles, string[] files, uint nApps, IntPtr apps, uint nSvc, string[] svc);
        [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint h, out uint needed, ref uint n, [In, Out] RM_PROCESS_INFO[] info, out uint reasons);

        public static List<string> Who(string path)
        {
            var res = new List<string>();
            var files = new List<string>();
            try
            {
                if (Directory.Exists(path)) { foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)) { files.Add(f); if (files.Count >= 2000) break; } }
                else if (File.Exists(path)) files.Add(path);
            }
            catch { }
            if (files.Count == 0) return res;
            uint h; if (RmStartSession(out h, 0, new StringBuilder(64)) != 0) return res;
            try
            {
                if (RmRegisterResources(h, (uint)files.Count, files.ToArray(), 0, IntPtr.Zero, 0, null) != 0) return res;
                uint needed, n = 0, why; RM_PROCESS_INFO[] info = null;
                for (int k = 0; k < 3; k++)
                {
                    info = new RM_PROCESS_INFO[Math.Max(1, n)];
                    int e = RmGetList(h, out needed, ref n, info, out why);
                    if (e == 0) break;
                    if (e != 234) return res;
                    n = needed; info = null;
                }
                if (info == null) return res;
                for (int i = 0; i < n; i++)
                {
                    string name = (info[i].AppName ?? "").Trim();
                    if (name.Length == 0) { try { name = Process.GetProcessById(info[i].Pid).ProcessName + ".exe"; } catch { name = "un proceso"; } }
                    res.Add(name + " (PID " + info[i].Pid + ")");
                }
            }
            finally { RmEndSession(h); }
            return res;
        }
    }

    // ============================================================ CONSULTA
    class SearchQuery
    {
        public List<string> Terms = new List<string>();
        public List<Regex> Rx = new List<Regex>();
        public Regex Whole;                                 // modo regex
        public List<string> Exts = new List<string>();
        public bool OnlyDirs, OnlyFiles, FullPath;
        public long MinSize = -1, MaxSize = -1;
        public bool Empty { get { return Terms.Count == 0 && Rx.Count == 0 && Whole == null && Exts.Count == 0 && !OnlyDirs && !OnlyFiles && MinSize < 0 && MaxSize < 0; } }

        static long ParseSize(string s)
        {
            var m = Regex.Match(s.Trim().ToLowerInvariant(), @"^(\d+(?:[.,]\d+)?)\s*(b|kb|mb|gb|tb)?$");
            if (!m.Success) return -1;
            double v = double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            switch (m.Groups[2].Value) { case "kb": v *= 1024; break; case "mb": v *= 1048576; break; case "gb": v *= 1073741824; break; case "tb": v *= 1099511627776; break; }
            return (long)v;
        }

        public static SearchQuery Parse(string text, bool regex, bool fullPath)
        {
            var q = new SearchQuery { FullPath = fullPath };
            text = (text ?? "").Trim();
            if (regex) { try { q.Whole = new Regex(text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); } catch { q.Whole = null; } return q; }
            foreach (string raw in Regex.Matches(text, "\"[^\"]*\"|\\S+").Cast<Match>().Select(m => m.Value))
            {
                string t = raw.Trim('"'); string low = t.ToLowerInvariant();
                if (low.StartsWith("ext:")) { foreach (string e in low.Substring(4).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) q.Exts.Add(e.TrimStart('.')); }
                else if (low.StartsWith("size:>")) q.MinSize = ParseSize(low.Substring(6));
                else if (low.StartsWith("size:<")) q.MaxSize = ParseSize(low.Substring(6));
                else if (low == "folder:" || low == "dir:") q.OnlyDirs = true;
                else if (low == "file:") q.OnlyFiles = true;
                else if (low == "path:") q.FullPath = true;
                else if (low.IndexOf('*') >= 0 || low.IndexOf('?') >= 0)
                    q.Rx.Add(new Regex("^" + Regex.Escape(low).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.CultureInvariant));
                else q.Terms.Add(low);
            }
            return q;
        }
    }

    // ============================================================ VISTA PREVIA (visores de Windows)
    class ShellPreview : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

        [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPreviewHandler
        {
            void SetWindow(IntPtr hwnd, ref RECT rect); void SetRect(ref RECT rect); void DoPreview(); void Unload(); void SetFocus();
            void QueryFocus(out IntPtr phwnd); [PreserveSig] uint TranslateAccelerator(ref MSG pmsg);
        }
        [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithFile { void Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode); }
        [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream { void Initialize(IStream stream, uint mode); }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateStreamOnFileEx(string path, uint mode, uint attrs, bool create, IntPtr templ, out IStream stream);

        object handler; Control host;
        public ShellPreview(Control host) { this.host = host; host.Resize += delegate { Rect(); }; }

        static string HandlerClsid(string ext)
        {
            const string key = @"ShellEx\{8895b1c6-b41f-4c1c-a562-0d564250836f}";
            try
            {
                using (var k = Registry.ClassesRoot.OpenSubKey(ext + "\\" + key)) if (k != null) return Convert.ToString(k.GetValue(""));
                using (var e = Registry.ClassesRoot.OpenSubKey(ext))
                {
                    string prog = e == null ? null : Convert.ToString(e.GetValue(""));
                    if (!string.IsNullOrEmpty(prog)) using (var k = Registry.ClassesRoot.OpenSubKey(prog + "\\" + key)) if (k != null) return Convert.ToString(k.GetValue(""));
                }
            }
            catch { }
            return null;
        }

        public static bool Supports(string ext) { return HandlerClsid(ext) != null; }

        void Rect()
        {
            var h = handler as IPreviewHandler; if (h == null) return;
            var r = new RECT { left = 0, top = 0, right = host.ClientSize.Width, bottom = host.ClientSize.Height };
            try { h.SetRect(ref r); } catch { }
        }

        public bool Show(string path)
        {
            Unload();
            string ext = Path.GetExtension(path).ToLowerInvariant(); string clsid = HandlerClsid(ext);
            if (clsid == null) return false;
            try
            {
                var t = Type.GetTypeFromCLSID(new Guid(clsid)); object o = Activator.CreateInstance(t);
                var f = o as IInitializeWithFile; var s = o as IInitializeWithStream;
                if (f != null) f.Initialize(path, 0);
                else if (s != null) { IStream st; SHCreateStreamOnFileEx(path, 0x40, 0, false, IntPtr.Zero, out st); s.Initialize(st, 0); }
                var h = (IPreviewHandler)o; handler = o;
                var r = new RECT { left = 0, top = 0, right = host.ClientSize.Width, bottom = host.ClientSize.Height };
                h.SetWindow(host.Handle, ref r); h.DoPreview();
                return true;
            }
            catch { Unload(); return false; }
        }

        public void Unload()
        {
            if (handler == null) return;
            try { ((IPreviewHandler)handler).Unload(); } catch { }
            try { Marshal.ReleaseComObject(handler); } catch { }
            handler = null;
        }
        public void Dispose() { Unload(); }
    }

    // ============================================================ MINIATURAS (las mismas que ve el Explorador)
    static class ShellThumb
    {
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage([In, MarshalAs(UnmanagedType.Struct)] SIZE size, [In] int flags, out IntPtr phbm); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        static Guid iid = new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B");

        static Bitmap ToArgb(IntPtr hbm)
        {
            using (var b = Image.FromHbitmap(hbm))
            {
                if (Image.GetPixelFormatSize(b.PixelFormat) < 32) return new Bitmap(b);
                var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
                try
                {
                    bool alpha = false; int step = Math.Max(1, (d.Height * d.Stride / 4) / 4000);
                    for (int i = 0; i < d.Height * d.Stride / 4; i += step) if (Marshal.ReadByte(d.Scan0, i * 4 + 3) != 0) { alpha = true; break; }
                    if (!alpha) return null;
                    using (var res = new Bitmap(d.Width, d.Height, d.Stride, System.Drawing.Imaging.PixelFormat.Format32bppArgb, d.Scan0)) return new Bitmap(res);
                }
                finally { b.UnlockBits(d); }
            }
        }

        static bool IsBlack(Bitmap b)
        {
            try
            {
                int stepX = Math.Max(1, b.Width / 16), stepY = Math.Max(1, b.Height / 16);
                for (int y = 0; y < b.Height; y += stepY)
                    for (int x = 0; x < b.Width; x += stepX)
                    {
                        Color c = b.GetPixel(x, y);
                        if (c.A > 10 && (c.R > 12 || c.G > 12 || c.B > 12)) return false;
                    }
                return true;
            }
            catch { return false; }
        }

        // Devuelve una miniatura cuadrada s x s (centrada sobre blanco), o null si no se pudo.
        // cacheOnly: solo la toma de la caché de miniaturas de Windows (instantáneo); si no está, devuelve null sin decodificar el archivo.
        public static Bitmap Get(string path, int s, bool isDir, bool cacheOnly = false)
        {
            IShellItemImageFactory f = null; IntPtr hbm = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f);
                Bitmap src = null;
                // 1) miniatura real (foto, video, PDF, Office...). Si llega vacia (negra), se reintenta una vez.
                for (int attempt = 0; attempt < (cacheOnly ? 1 : 2) && src == null; attempt++)
                {
                    if (attempt > 0) Thread.Sleep(250);
                    if (f.GetImage(new SIZE { cx = s, cy = s }, cacheOnly ? 0x18 : 8, out hbm) == 0 && hbm != IntPtr.Zero)      // 0x08 solo miniatura, 0x10 solo de la caché
                    {
                        Bitmap t = ToArgb(hbm); if (t == null) using (var raw = Image.FromHbitmap(hbm)) t = new Bitmap(raw);
                        if (IsBlack(t)) t.Dispose(); else src = t;
                    }
                    if (hbm != IntPtr.Zero) { DeleteObject(hbm); hbm = IntPtr.Zero; }
                }
                // 1b) diseño (CorelDRAW, Illustrator, EPS) sin el programa instalado: la imagen que guarda el propio archivo
                if (src == null && !isDir && !cacheOnly && DesignThumb.Is(Path.GetExtension(path))) src = DesignThumb.Read(path);
                if (src == null && cacheOnly) return null;
                // 2) sin miniatura: icono del tipo de archivo
                if (src == null && !isDir) { try { using (var ic = Icon.ExtractAssociatedIcon(path)) src = ic.ToBitmap(); } catch { } }
                if (src == null)
                {
                    if (f.GetImage(new SIZE { cx = s, cy = s }, 4, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                    using (var raw = Image.FromHbitmap(hbm)) src = new Bitmap(raw);
                    try { src.MakeTransparent(Color.Black); } catch { }
                }
                var canvas = Compose(src, s, false);
                src.Dispose(); return canvas;
            }
            catch { return null; }
            finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); if (f != null) try { Marshal.ReleaseComObject(f); } catch { } }
        }

        // Centra la imagen en un cuadro blanco s x s con borde gris. upscale: agranda imágenes chicas (la miniatura EXIF de 160 px)
        public static Bitmap Compose(Bitmap src, int s, bool upscale)
        {
            var canvas = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.White); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                double sc = Math.Min((s - 6.0) / src.Width, (s - 6.0) / src.Height); if (sc > 1 && !upscale) sc = 1.0;
                int w = Math.Max(1, (int)(src.Width * sc)), h = Math.Max(1, (int)(src.Height * sc));
                g.DrawImage(src, new Rectangle((s - w) / 2, (s - h) / 2, w, h));
                using (var pen = new Pen(Color.FromArgb(215, 215, 215))) g.DrawRectangle(pen, 0, 0, s - 1, s - 1);
            }
            return canvas;
        }
    }

    // ============================================================ MINIATURA EXIF (la que guarda la cámara o el celular dentro del JPG)
    // Está en el bloque EXIF, dentro de los primeros 64 KB: se lee sin abrir la foto entera (en un disco mecánico, la diferencia
    // entre leer 64 KB y leer 5 MB). Es chica (normalmente 160 x 120), así que se muestra mientras se genera la buena.
    static class ExifThumb
    {
        public static Bitmap Get(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".jfif") return null;
            byte[] b = new byte[72 * 1024]; int n = 0;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
                { int r; while (n < b.Length && (r = fs.Read(b, n, b.Length - n)) > 0) n += r; }
            }
            catch { return null; }
            if (n < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
            int p = 2;
            while (p + 4 <= n && b[p] == 0xFF)
            {
                int m = b[p + 1], len = (b[p + 2] << 8) | b[p + 3];
                if (m == 0xDA || m == 0xD9 || len < 2) break;                       // empieza la imagen en sí: no hay EXIF
                if (m == 0xE1 && p + 10 <= n && b[p + 4] == 'E' && b[p + 5] == 'x' && b[p + 6] == 'i' && b[p + 7] == 'f')
                    return Parse(b, p + 10, Math.Min(n, p + 2 + len));
                p += 2 + len;
            }
            return null;
        }

        static Bitmap Parse(byte[] b, int t, int end)
        {
            try
            {
                if (t + 8 > end) return null;
                bool le = b[t] == 'I';
                Func<int, int> u16 = delegate (int o) { return le ? b[o] | (b[o + 1] << 8) : (b[o] << 8) | b[o + 1]; };
                Func<int, long> u32 = delegate (int o) { return le ? (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)) : (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]); };
                long o0 = u32(t + 4); if (o0 <= 0 || t + o0 + 2 > end) return null;
                int ifd0 = t + (int)o0, cnt = u16(ifd0), orient = 1;
                for (int k = 0; k < cnt; k++) { int e = ifd0 + 2 + k * 12; if (e + 12 > end) return null; if (u16(e) == 0x0112) orient = u16(e + 8); }
                int nx = ifd0 + 2 + cnt * 12; if (nx + 4 > end) return null;
                long o1 = u32(nx); if (o1 <= 0 || t + o1 + 2 > end) return null;
                int ifd1 = t + (int)o1, c1 = u16(ifd1); long jo = -1, jl = 0;
                for (int k = 0; k < c1; k++)
                {
                    int e = ifd1 + 2 + k * 12; if (e + 12 > end) break;
                    int tag = u16(e); if (tag == 0x0201) jo = u32(e + 8); else if (tag == 0x0202) jl = u32(e + 8);
                }
                if (jo <= 0 || jl <= 0 || t + jo + jl > end) return null;
                using (var ms = new MemoryStream(b, t + (int)jo, (int)jl))
                using (var img = Image.FromStream(ms, false, true))
                {
                    if (img.Width < 96 && img.Height < 96) return null;                // demasiado chica para servir
                    var bmp = new Bitmap(img);
                    RotateFlipType rf = orient == 3 ? RotateFlipType.Rotate180FlipNone : orient == 6 ? RotateFlipType.Rotate90FlipNone : orient == 8 ? RotateFlipType.Rotate270FlipNone
                        : orient == 2 ? RotateFlipType.RotateNoneFlipX : orient == 4 ? RotateFlipType.Rotate180FlipX : orient == 5 ? RotateFlipType.Rotate90FlipX
                        : orient == 7 ? RotateFlipType.Rotate270FlipX : RotateFlipType.RotateNoneFlipNone;
                    if (rf != RotateFlipType.RotateNoneFlipNone) bmp.RotateFlip(rf);  // la foto girada (celular de lado) sale derecha
                    return bmp;
                }
            }
            catch { return null; }
        }
    }

    // ============================================================ DISCOS MECÁNICOS: leer de a una foto completa
    // En un disco mecánico, leer varias fotos a la vez hace saltar el cabezal de una a otra y todo va más lento que de a una.
    // Se pregunta a Windows si la unidad "tiene penalización por búsqueda" (= disco con cabezal); en SSD no se limita.
    static class DiskGate
    {
        [StructLayout(LayoutKind.Sequential)] struct STORAGE_PROPERTY_QUERY { public int PropertyId, QueryType; public byte Extra; }
        [StructLayout(LayoutKind.Sequential)] struct DEVICE_SEEK_PENALTY_DESCRIPTOR { public int Version, Size; [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty; }
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, ref STORAGE_PROPERTY_QUERY q, int inSize, out DEVICE_SEEK_PENALTY_DESCRIPTOR d, int outSize, out int ret, IntPtr ov);

        static readonly Dictionary<char, SemaphoreSlim> gates = new Dictionary<char, SemaphoreSlim>();
        static readonly SemaphoreSlim net = new SemaphoreSlim(2);

        // Semáforo de la unidad del archivo: 1 a la vez en disco mecánico, 2 en red o si no se sabe, null (sin límite) en SSD
        public static SemaphoreSlim For(string path)
        {
            if (path == null || path.Length < 2 || path[1] != ':') return net;
            char d = char.ToUpperInvariant(path[0]);
            lock (gates)
            {
                SemaphoreSlim g;
                if (gates.TryGetValue(d, out g)) return g;
                int kind = Kind(d);
                g = kind == 0 ? null : new SemaphoreSlim(kind == 1 ? 1 : 2);
                gates[d] = g; return g;
            }
        }

        // 0 = SSD, 1 = mecánico, 2 = no se sabe (USB, red...)
        static int Kind(char d)
        {
            try
            {
                using (var h = CreateFile(@"\\.\" + d + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 2;
                    var q = new STORAGE_PROPERTY_QUERY { PropertyId = 7, QueryType = 0 };      // StorageDeviceSeekPenaltyProperty
                    DEVICE_SEEK_PENALTY_DESCRIPTOR r; int got;
                    if (!DeviceIoControl(h, 0x2D1400, ref q, Marshal.SizeOf(q), out r, Marshal.SizeOf(typeof(DEVICE_SEEK_PENALTY_DESCRIPTOR)), out got, IntPtr.Zero)) return 2;
                    return r.IncursSeekPenalty ? 1 : 0;
                }
            }
            catch { return 2; }
        }
    }

    // ============================================================ PESO DE ARCHIVOS: formato, color por rango, barra y etiqueta
    static class SizeUi
    {
        public static string Fmt(long b)
        {
            if (b < 1024) return b + " B";
            double g = b / 1073741824.0; if (g >= 1) return g.ToString(g >= 100 ? "0" : "0.0") + " GB";
            double m = b / 1048576.0; if (m >= 1) return m.ToString(m >= 100 ? "0" : "0.0") + " MB";
            return Math.Max(1, (long)Math.Round(b / 1024.0)) + " KB";
        }
        // 0 = menos de 1 MB, 1 = hasta 100 MB, 2 = hasta 1 GB, 3 = 1 GB o más
        public static int Tier(long b) { return b >= 1073741824L ? 3 : b >= 104857600L ? 2 : b >= 1048576L ? 1 : 0; }
        public static readonly Color[] Text = { Color.FromArgb(118, 126, 120), Color.FromArgb(35, 35, 35), Color.FromArgb(172, 98, 0), Color.FromArgb(190, 38, 28) };
        public static readonly Color[] Bar = { Color.FromArgb(150, 160, 152), Brand.Lima, Color.FromArgb(240, 165, 40), Color.FromArgb(226, 84, 70) };
        static readonly Color[] Pill = { Color.FromArgb(220, 70, 78, 72), Color.FromArgb(230, 31, 122, 65), Color.FromArgb(235, 196, 112, 0), Color.FromArgb(240, 192, 40, 30) };
        // Largo de la barra en escala logarítmica: 1 KB casi vacío, ~30 GB lleno (un archivo de 5 GB no aplasta a uno de 50 MB)
        public static double Frac(long b) { if (b <= 0) return 0; return Math.Max(0.03, Math.Min(1.0, (Math.Log10(b) - 3.0) / 7.5)); }

        static System.Drawing.Drawing2D.GraphicsPath Round(float x, float y, float w, float h, float r)
        {
            var p = new System.Drawing.Drawing2D.GraphicsPath(); float d = Math.Min(r * 2, Math.Min(w, h));
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        // Etiqueta con el peso en la esquina inferior derecha de una miniatura
        public static void Badge(Bitmap bmp, long bytes)
        {
            try
            {
                int s = bmp.Width; string t = Fmt(bytes); int tier = Tier(bytes);
                float fpx = Math.Max(10f, s * 0.085f);
                using (var g = Graphics.FromImage(bmp))
                using (var f = new Font("Segoe UI Semibold", fpx, FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    var sz = g.MeasureString(t, f, 1000, StringFormat.GenericTypographic);
                    float padX = fpx * 0.6f, h = fpx * 1.6f, w = sz.Width + 2 * padX, x = s - w - 5, y = s - h - 5;
                    using (var p = Round(x, y, w, h, h / 2)) using (var br = new SolidBrush(Pill[tier])) g.FillPath(br, p);
                    using (var br = new SolidBrush(Color.White)) g.DrawString(t, f, br, x + padX, y + (h - sz.Height) / 2, StringFormat.GenericTypographic);
                }
            }
            catch { }
        }
    }

    // ListView con doble búfer (LVS_EX_DOUBLEBUFFER): sin él, cada repintado (scroll, miniaturas que van llegando) borra y
    // redibuja todo a la vista y la pantalla parpadea. También se evita el borrado de fondo, que es lo que más se nota.
    class BufListView : ListView
    {
        const int WM_ERASEBKGND = 0x14;
        public BufListView() { DoubleBuffered = true; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SendMessage(Handle, 0x1036, (IntPtr)0x10000, (IntPtr)0x10000);       // LVM_SETEXTENDEDLISTVIEWSTYLE, LVS_EX_DOUBLEBUFFER
        }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        const int WM_LBUTTONDOWN = 0x201;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND && View == View.LargeIcon) { m.Result = (IntPtr)1; return; }   // en miniaturas el fondo ya lo pinta el control
            if (m.Msg == WM_LBUTTONDOWN && MarqueeHits != null)
            {
                int lp = m.LParam.ToInt32();
                if (StartMarquee(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)))) return;
            }
            base.WndProc(ref m);
        }

        // ---- seleccion con recuadro: arrastrar con el boton izquierdo desde un espacio vacio (Ctrl = sumar a lo ya seleccionado)
        public Func<Rectangle, List<int>> MarqueeHits;          // la ventana dice que elementos toca un recuadro
        public Func<int, bool> IsEmptyCell;                      // la ventana dice si una celda es solo relleno (hueco)
        bool marquee; Point mStart; HashSet<int> mBase = new HashSet<int>(), mCur = new HashSet<int>(); Panel[] edge;

        // Indice del elemento bajo un punto, directo con LVM_HITTEST (HitTest de .NET no da el indice en listas virtuales); -1 = nada
        [StructLayout(LayoutKind.Sequential)] struct LVHITTESTINFO { public int x, y, flags, iItem, iSubItem, iGroup; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref LVHITTESTINFO l);
        int ItemAt(Point p)
        {
            var hi = new LVHITTESTINFO { x = p.X, y = p.Y, iItem = -1 };
            SendMessage(Handle, 0x1012, IntPtr.Zero, ref hi);                // LVM_HITTEST
            return hi.iItem;
        }

        bool StartMarquee(Point p)
        {
            // clic sobre un elemento real: comportamiento normal. Los huecos de relleno del modo agrupado son "elementos" vacios: cuentan como espacio libre
            int idx = ItemAt(p);
            if (idx >= 0 && !(IsEmptyCell != null && IsEmptyCell(idx))) return false;
            Focus(); marquee = true; mStart = p; mBase.Clear(); mCur.Clear();
            if ((ModifierKeys & Keys.Control) != 0) { foreach (int i in SelectedIndices) mBase.Add(i); } else SelectedIndices.Clear();
            if (edge == null)
            {
                edge = new Panel[4];
                for (int i = 0; i < 4; i++) { edge[i] = new Panel { BackColor = Color.FromArgb(40, 150, 40), Visible = false }; Controls.Add(edge[i]); }
            }
            Capture = true;
            // Windows puede quitar la captura del raton (p. ej. al soltar sobre un control hijo) y entonces no llega el aviso de "soltado":
            // por eso un temporizador pregunta directamente si el boton sigue pulsado y sigue el puntero.
            if (mTimer == null) { mTimer = new System.Windows.Forms.Timer { Interval = 25 }; mTimer.Tick += delegate { MarqueeTick(); }; }
            mLast = Rectangle.Empty; mTimer.Start();
            return true;
        }

        System.Windows.Forms.Timer mTimer; Rectangle mLast;
        void MarqueeTick()
        {
            if (!marquee) { mTimer.Stop(); return; }
            if ((MouseButtons & MouseButtons.Left) == 0) { EndMarquee(); Capture = false; return; }
            try { UpdateMarquee(PointToClient(Cursor.Position)); } catch { }
        }

        void EndMarquee()
        {
            if (mTimer != null) mTimer.Stop();
            if (!marquee) return;
            marquee = false; if (edge != null) foreach (var e in edge) e.Visible = false;
            if (!mLast.IsEmpty) { Invalidate(Rectangle.Inflate(mLast, 4, 4), false); Update(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (marquee) { try { UpdateMarquee(e.Location); } catch { } }
        }
        // (Windows retira la captura del raton justo tras pulsar: solo se cancela el recuadro si el boton ya se solto)
        protected override void OnMouseUp(MouseEventArgs e) { if (marquee) { EndMarquee(); Capture = false; } base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (marquee && !Capture && (MouseButtons & MouseButtons.Left) == 0) EndMarquee(); }

        void UpdateMarquee(Point p)
        {
            Rectangle cr = ClientRectangle;
            int x1 = Math.Max(cr.Left, Math.Min(mStart.X, p.X)), y1 = Math.Max(cr.Top, Math.Min(mStart.Y, p.Y));
            int x2 = Math.Min(cr.Right - 1, Math.Max(mStart.X, p.X)), y2 = Math.Min(cr.Bottom - 1, Math.Max(mStart.Y, p.Y));
            var r = Rectangle.FromLTRB(x1, y1, Math.Max(x1 + 1, x2), Math.Max(y1 + 1, y2));
            if (r == mLast) return;
            var old = mLast; mLast = r;
            const int t = 2;
            edge[0].SetBounds(r.Left, r.Top, r.Width, t); edge[1].SetBounds(r.Left, r.Bottom - t, r.Width, t);
            edge[2].SetBounds(r.Left, r.Top, t, r.Height); edge[3].SetBounds(r.Right - t, r.Top, t, r.Height);
            foreach (var e in edge) { e.Visible = true; e.BringToFront(); }
            // al moverse rapido, la lista no repinta a tiempo lo que dejaron las lineas: se obliga a repintar la zona anterior (sin esto queda "sombra" verde)
            if (!old.IsEmpty) { Invalidate(Rectangle.Inflate(old, 4, 4), false); Update(); }
            var now = new HashSet<int>(MarqueeHits(r));            foreach (int i in new List<int>(mCur)) if (!now.Contains(i) && !mBase.Contains(i)) SelectedIndices.Remove(i);
            foreach (int i in now) if (!mCur.Contains(i) && !mBase.Contains(i)) SelectedIndices.Add(i);
            mCur = now;
        }
    }

    // ============================================================ VENTANA
    class FileSearchForm : Form
    {
        // ---- miniaturas
        ImageList ilBig; Dictionary<int, int> thumbMap = new Dictionary<int, int>();
        // pending: por pedir (primero se mira la caché de Windows, instantáneo); slowQ: no estaban en caché, hay que decodificar el archivo.
        // Así las que Windows ya tiene salen enseguida y no esperan detrás de las lentas.
        Stack<int> pending = new Stack<int>(), slowQ = new Stack<int>(); HashSet<int> queued = new HashSet<int>(); readonly object tlock = new object();
        // Huecos de la lista de imágenes: al llenarse se reutiliza el más antiguo (antes se borraba todo, incluso lo que estaba a la vista, y se volvía a generar)
        Dictionary<int, int> slotOwner = new Dictionary<int, int>(); int nextSlot;
        HashSet<int> provisional = new HashSet<int>();           // muestran la miniatura EXIF (chica) y les falta la de calidad
        AutoResetEvent tsignal = new AutoResetEvent(false); bool thumbs, dirty, tclosing; System.Windows.Forms.Timer redraw = new System.Windows.Forms.Timer { Interval = 220 };
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        void StartThumbWorkers()
        {
            int workers = Math.Max(3, Math.Min(6, Environment.ProcessorCount));         // decodificar fotos usa CPU: un hilo por núcleo (de 3 a 6)
            for (int w = 0; w < workers; w++)
            {
                var th = new Thread(delegate ()
                {
                    while (!tclosing)
                    {
                        int i = -1; bool slow = false;
                        lock (tlock) { if (pending.Count > 0) i = pending.Pop(); else if (slowQ.Count > 0) { i = slowQ.Pop(); slow = true; } }
                        if (i < 0) { tsignal.WaitOne(500); continue; }
                        var index = ix; if (index == null || i >= index.Count) continue;
                        string path = index.PathOf(i); int s = ilBig.ImageSize.Width; bool isDir = index.IsDir[i];
                        Bitmap bmp; bool final = true;
                        if (!slow)
                        {
                            bmp = ShellThumb.Get(path, s, isDir, true);                                  // 1) caché de Windows: instantáneo
                            if (bmp == null)
                            {
                                // 2) miniatura EXIF del JPG (solo los primeros 64 KB): se muestra ya y la buena se genera después
                                //    Si ya es tan grande como la casilla (los celulares guardan 512 x 384), es la definitiva: la foto no se lee nunca.
                                using (var ex = isDir ? null : ExifThumb.Get(path))
                                    if (ex != null) { bmp = ShellThumb.Compose(ex, s, true); final = Math.Max(ex.Width, ex.Height) >= s - 6; }
                                if (!final || bmp == null)
                                {
                                    lock (tlock) { if (queued.Contains(i)) slowQ.Push(i); }              // la de calidad, a la cola lenta
                                    tsignal.Set();
                                }
                                if (bmp == null) continue;
                            }
                        }
                        else
                        {
                            // 3) leer el archivo entero. En disco mecánico, de a uno; si mientras se espera llegan miniaturas rápidas, se atienden primero
                            var gate = DiskGate.For(path); bool got = gate == null, back = false;
                            while (!got && !tclosing)
                            {
                                got = gate.Wait(60); if (got) break;
                                lock (tlock) { if (pending.Count > 0) { slowQ.Push(i); back = true; } }
                                if (back) break;
                            }
                            if (!got) continue;
                            try { bmp = ShellThumb.Get(path, s, isDir); } finally { if (gate != null) gate.Release(); }
                        }
                        if (bmp != null && !isDir)
                        {
                            long fl; if (!sizes.TryGetValue(i, out fl)) { try { fl = new FileInfo(path).Length; } catch { fl = -1; } }
                            if (fl >= 0) SizeUi.Badge(bmp, fl);
                        }
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                if (final) { lock (tlock) { queued.Remove(i); } provisional.Remove(i); }
                                else lock (tlock) { if (!queued.Contains(i)) { if (bmp != null) bmp.Dispose(); return; } }      // la búsqueda cambió
                                int slot;
                                if (bmp == null) { if (!thumbMap.ContainsKey(i)) thumbMap[i] = 0; return; }             // (si ya tenía la EXIF, se queda con ella)
                                if (bmp.Width != ilBig.ImageSize.Width) { bmp.Dispose(); return; }        // se cambió el tamaño mientras se generaba
                                if (thumbMap.TryGetValue(i, out slot) && slot >= 2 && slotOwner.ContainsKey(slot) && slotOwner[slot] == i) ilBig.Images[slot] = bmp;   // reemplaza la EXIF en su mismo hueco
                                else if (ilBig.Images.Count < ThumbCap() + 2) { ilBig.Images.Add(bmp); slot = ilBig.Images.Count - 1; }
                                else
                                {   // lleno: se reutiliza el hueco más antiguo (0 y 1 son la miniatura pendiente y el encabezado)
                                    slot = 2 + nextSlot; nextSlot = (nextSlot + 1) % ThumbCap();
                                    int old, at; if (slotOwner.TryGetValue(slot, out old) && thumbMap.TryGetValue(old, out at) && at == slot) { thumbMap.Remove(old); provisional.Remove(old); }
                                    ilBig.Images[slot] = bmp;
                                }
                                if (!final) provisional.Add(i);
                                slotOwner[slot] = i; thumbMap[i] = slot; bmp.Dispose(); dirty = true;
                            }));
                        }
                        catch { return; }
                    }
                });
                th.IsBackground = true; th.SetApartmentState(ApartmentState.STA); th.Start();
            }
        }

        Bitmap Blank()
        {
            int s = ilBig.ImageSize.Width; var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(246, 246, 246)); using (var pen = new Pen(Color.FromArgb(225, 225, 225))) g.DrawRectangle(pen, 0, 0, s - 1, s - 1); }
            return b;
        }

        void Enqueue(int i)
        {
            lock (tlock) { if (queued.Add(i)) pending.Push(i); }
            tsignal.Set();
        }

        Button bList, bThumbs, bClear, bReindex; bool suspendSearch;

        // el boton activo de la vista (lista / miniaturas) va en verde
        void StyleView()
        {
            bList.BackColor = thumbs ? Brand.Panel : Brand.Primary; bList.ForeColor = thumbs ? Brand.Dark : Color.White;
            bThumbs.BackColor = thumbs ? Brand.Primary : Brand.Panel; bThumbs.ForeColor = thumbs ? Color.White : Brand.Dark;
        }

        // Tamaños de miniatura (px): medianas, grandes y muy grandes. Cuanto mayores, menos se guardan en memoria a la vez.
        static readonly int[] ThumbSizes = { 112, 176, 256 };
        ComboBox cThumb; Button bPrev; SplitContainer sc;

        // Muestra u oculta el panel de vista previa (oculto, la lista ocupa todo el ancho y no se genera la vista previa)
        void TogglePreview()
        {
            sc.Panel2Collapsed = !sc.Panel2Collapsed;
            bool on = !sc.Panel2Collapsed;
            bPrev.BackColor = on ? Brand.Primary : Brand.Panel; bPrev.ForeColor = on ? Color.White : Brand.Dark;
            if (on) ShowPreview(); else { pvTimer.Stop(); ClearPreview(); }
        }
        int ThumbCap() { int s = ilBig.ImageSize.Width; return s >= Sc(220) ? 300 : s >= Sc(150) ? 600 : 1200; }

        void ApplyIconSpacing()
        {
            int s = ilBig.ImageSize.Width; SendMessage(lv.Handle, 0x1035, IntPtr.Zero, (IntPtr)(((s + Sc(26)) & 0xFFFF) | (((s + Sc(40)) & 0xFFFF) << 16)));
        }

        void SetThumbSize()
        {
            int s = Sc(ThumbSizes[Math.Max(0, cThumb.SelectedIndex)]);
            if (ilBig.ImageSize.Width != s)
            {
                lock (tlock) { pending.Clear(); slowQ.Clear(); queued.Clear(); }
                ilBig.Images.Clear(); ilBig.ImageSize = new Size(s, s);
                ilBig.Images.Add(Blank()); ilBig.Images.Add(HeaderImg()); thumbMap.Clear(); slotOwner.Clear(); nextSlot = 0; provisional.Clear();
            }
            if (!thumbs) { ToggleThumbs(); return; }       // si estaba en lista, pasa a miniaturas con el tamaño elegido
            ApplyIconSpacing();
            if (groupedShown) RebuildRows(); else lv.Invalidate();
        }

        void ToggleThumbs()
        {
            thumbs = !thumbs; lv.View = thumbs ? View.LargeIcon : View.Details;
            lv.OwnerDraw = !thumbs;                         // la barra de peso se dibuja solo en la lista; en miniaturas la pinta el propio sistema
            StyleView();
            if (thumbs) ApplyIconSpacing();
            lock (tlock) { pending.Clear(); slowQ.Clear(); queued.Clear(); }
            if (groupedShown) RebuildRows(); else lv.Invalidate();
        }

        public static string TestRoot;                       // solo para pruebas: indexar una carpeta
        FileIndex ix; volatile int gen;
        TextBox q; CheckBox cRegex, cPath, cHideSys; ComboBox cType, cLoc, cDate, cSort, cSize; TextBox sizeMin, sizeMax; Label sizeLbl; DateTimePicker dFrom, dTo; Label st; ListView lv; ImageList il = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
        List<int> hits = new List<int>(); bool more;
        System.Windows.Forms.Timer deb = new System.Windows.Forms.Timer { Interval = 140 }, pvTimer = new System.Windows.Forms.Timer { Interval = 160 };
        Dictionary<int, string[]> stat = new Dictionary<int, string[]>();
        Panel pvHost, pvInfoHost; PictureBox pic; TextBox txt; Label info, pvMsg; ShellPreview shell;
        float k; int Sc(int v) { return (int)Math.Round(v * k); }
        const int Limit = 30000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO fi, uint cb, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint attrs; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string disp; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type; }

        public FileSearchForm()
        {
            k = DeviceDpi / 96f;
            Text = "Buscador de archivos · GigaTech";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Sc(1040), Sc(640)); MinimumSize = new Size(Sc(900), Sc(460));
            BackColor = Brand.Bg; Font = Brand.Body(9f);
            var head = Brand.Header("Buscador de archivos", "Búsqueda instantánea en todos los discos, con vista previa", Sc);

            var top = new Panel { Dock = DockStyle.Top, Height = Sc(132) };
            q = new TextBox { Font = Brand.Body(11f) };
            bList = new Button { Text = "☰  Lista", Size = new Size(Sc(92), Sc(30)) }; Brand.StyleButton(bList, false);
            bThumbs = new Button { Text = "▦  Miniaturas", Size = new Size(Sc(112), Sc(30)) }; Brand.StyleButton(bThumbs, false);
            bPrev = new Button { Text = "◧  Vista previa", Size = new Size(Sc(124), Sc(30)) }; Brand.StyleButton(bPrev, false);
            // la vista previa arranca oculta (el boton se enciende al mostrarla)
            cThumb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Sc(120) };
            cThumb.Items.AddRange(new object[] { "Medianas", "Grandes", "Muy grandes" }); cThumb.SelectedIndex = 1;      // por defecto: grandes
            Func<string, Label> lab = delegate (string t) { return new Label { Text = t, AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f) }; };
            var labs = new[] { lab("Categoría"), lab("Ubicación"), lab("Modificado"), lab("Tamaño"), lab("Orden") };
            cType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cType.Items.AddRange(Categories.Select(c => (object)c.Name).ToArray()); cType.SelectedIndex = 0;
            cLoc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; FillLocations();
            cDate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cDate.Items.AddRange(new object[] { "Cualquier fecha", "Hoy", "Ayer", "Últimos 7 días", "Últimos 30 días", "Últimos 90 días", "Este año", "Año pasado", "Rango…" }); cDate.SelectedIndex = 0;
            cSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cSize.Items.AddRange(new object[] { "Cualquier tamaño", "Vacío (0 bytes)", "Diminuto (< 10 KB)", "Pequeño (10 KB – 1 MB)", "Mediano (1 – 100 MB)", "Grande (100 MB – 1 GB)", "Enorme (> 1 GB)", "Rango (MB)…" }); cSize.SelectedIndex = 0;
            cSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cSort.Items.AddRange(new object[] { "Nombre (A → Z)", "Fecha: más reciente primero", "Fecha: más antiguo primero", "Tamaño: mayor primero", "Agrupar por carpeta", "Agrupar por carpeta · más archivos primero" }); cSort.SelectedIndex = 4;      // por defecto: agrupado por carpeta
            var combos = new Control[] { cType, cLoc, cDate, cSize, cSort };
            dFrom = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yy", Visible = false, Value = DateTime.Today.AddMonths(-1) };
            dTo = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yy", Visible = false, Value = DateTime.Today };
            var dateLbl = new Label { Text = "–", AutoSize = true, ForeColor = Brand.Muted, Visible = false };
            sizeMin = new TextBox { Visible = false }; sizeMax = new TextBox { Visible = false };
            sizeLbl = new Label { Text = "–", AutoSize = true, ForeColor = Brand.Muted, Visible = false };
            cRegex = new CheckBox { Text = "Regex", AutoSize = true };
            cPath = new CheckBox { Text = "Buscar en la ruta", AutoSize = true };
            cCollapse = new CheckBox { Text = "Contraer", AutoSize = true };
            cCollMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Sc(88), Enabled = false };
            cCollMode.Items.AddRange(new object[] { "en lista", "en árbol" }); cCollMode.SelectedIndex = 1;      // por defecto: árbol
            cHideSys = new CheckBox { Text = "Ocultar carpetas del sistema", AutoSize = true };
            bClear = new Button { Text = "Limpiar filtros", Size = new Size(Sc(112), Sc(28)) }; Brand.StyleButton(bClear, false);
            bReindex = new Button { Text = "↻  Reindexar", Size = new Size(Sc(104), Sc(28)) }; Brand.StyleButton(bReindex, false);
            var tt = new ToolTip(); tt.SetToolTip(q, "Ejemplos:  informe pdf  ·  *.docx  ·  ext:jpg;png  ·  size:>5mb  ·  folder: gigatech  ·  path: proyectos");
            tt.SetToolTip(sizeMin, "Mínimo en MB (vacío = sin mínimo)"); tt.SetToolTip(sizeMax, "Máximo en MB (vacío = sin máximo)");
            tt.SetToolTip(dFrom, "Desde"); tt.SetToolTip(dTo, "Hasta (incluido)");
            tt.SetToolTip(bClear, "Quita categoría, ubicación, fecha, tamaño, orden y «Ocultar carpetas del sistema»"); tt.SetToolTip(bReindex, "Vuelve a leer los discos (para ver archivos creados después de abrir)");
            tt.SetToolTip(bList, "Lista con detalles"); tt.SetToolTip(bThumbs, "Cuadrícula de miniaturas");
            tt.SetToolTip(cThumb, "Tamaño de las miniaturas"); tt.SetToolTip(bPrev, "Mostrar u ocultar el panel de vista previa");
            tt.SetToolTip(cCollapse, "Muestra solo las carpetas que tienen lo que buscas, sin sus archivos.\nClic en una carpeta para abrirla o cerrarla (también ← y →).");
            tt.SetToolTip(cCollMode, "En lista: todas las carpetas una debajo de otra, con su ruta completa.\nEn árbol: por niveles (discos, luego sus carpetas…), con el total de lo que hay dentro de cada una.");
            tt.SetToolTip(cHideSys, "No muestra lo que está dentro de Windows, Program Files, ProgramData, AppData,\nnode_modules, .git, la Papelera y otras carpetas del sistema o de programas.");
            top.Controls.AddRange(new Control[] { q, bList, bThumbs, cThumb, bPrev, dFrom, dateLbl, dTo, sizeMin, sizeLbl, sizeMax, cRegex, cPath, cHideSys, cCollapse, cCollMode });
            top.Controls.AddRange(labs); top.Controls.AddRange(combos);

            // ---- rejilla: 5 columnas proporcionales (etiqueta arriba, lista abajo); fila inferior con opciones y rangos
            double[] wts = { 1.0, 1.7, 1.0, 1.15, 1.35 };
            Action layout = delegate
            {
                int W = top.ClientSize.Width, pad = Sc(12), gap = Sc(10);
                // orden de derecha a izquierda: [tamaño de miniaturas] pegado a [Miniaturas], luego [Lista] y [Vista previa]
                cThumb.Location = new Point(W - pad - cThumb.Width, Sc(10));
                bThumbs.Location = new Point(cThumb.Left - Sc(2) - bThumbs.Width, Sc(9)); bList.Location = new Point(bThumbs.Left - bList.Width, Sc(9));
                bPrev.Location = new Point(bList.Left - gap - bPrev.Width, Sc(9));
                q.Location = new Point(pad, Sc(10)); q.Width = Math.Max(Sc(120), bPrev.Left - gap - pad);
                double avail = W - 2 * pad - 4 * gap, sum = wts.Sum(); int x = pad; var cx = new int[5]; var cw = new int[5];
                for (int i = 0; i < 5; i++)
                {
                    cw[i] = (int)(avail * wts[i] / sum); cx[i] = x;
                    labs[i].Location = new Point(x, Sc(48)); combos[i].Location = new Point(x, Sc(64)); combos[i].Width = cw[i];
                    x += cw[i] + gap;
                }
                int ry = Sc(98);
                cRegex.Location = new Point(pad, ry + 2); cPath.Location = new Point(cRegex.Right + Sc(14), ry + 2); cHideSys.Location = new Point(cPath.Right + Sc(14), ry + 2);
                int hw = (cw[2] - Sc(14)) / 2;
                dFrom.Location = new Point(cx[2], ry); dFrom.Width = hw; dateLbl.Location = new Point(dFrom.Right + Sc(2), ry + 3); dTo.Location = new Point(dFrom.Right + Sc(14), ry); dTo.Width = hw;
                int sw2 = (cw[3] - Sc(14)) / 2;
                sizeMin.Location = new Point(cx[3], ry); sizeMin.Width = sw2; sizeLbl.Location = new Point(sizeMin.Right + Sc(2), ry + 3); sizeMax.Location = new Point(sizeMin.Right + Sc(14), ry); sizeMax.Width = sw2;
                cCollapse.Location = new Point(cx[4], ry + 2); cCollMode.Location = new Point(cCollapse.Right + Sc(2), ry);
            };
            top.Resize += delegate { layout(); };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(38) };
            st = new Label { AutoSize = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(12), Sc(12)) }; bar.Controls.Add(st);
            bClear.Size = new Size(Sc(112), Sc(26)); bReindex.Size = new Size(Sc(108), Sc(26));
            bar.Controls.Add(bClear); bar.Controls.Add(bReindex);
            // chip «📁 Solo en: carpeta  ✕» cuando se busca solo en una ubicación (clic = volver a todas)
            bScope = new Button { Visible = false, Height = Sc(26) }; Brand.StyleButton(bScope, false); bScope.BackColor = Color.FromArgb(226, 240, 226);
            bScope.Click += delegate { cLoc.SelectedIndex = 0; }; bar.Controls.Add(bScope); scopeTip = tt;
            // acciones sobre lo seleccionado: aparecen solo cuando hay algo seleccionado
            // (fila propia encima de la barra inferior, visible solo con algo seleccionado)
            // Flota sobre la lista (abajo a la izquierda) y NO cambia su tamaño: si la lista cambiara de tamaño al seleccionar, se recalcularia y perderia la seleccion
            selBar = new Panel { Height = Sc(40), Visible = false, BackColor = Color.FromArgb(226, 240, 226), BorderStyle = BorderStyle.FixedSingle };
            selLbl = new Label { AutoSize = true, ForeColor = Brand.Dark, Font = new Font(Brand.Body(9.5f), FontStyle.Bold), Location = new Point(Sc(12), Sc(11)) };
            bDel = new Button { Text = "🗑  Eliminar", Size = new Size(Sc(120), Sc(28)) }; Brand.StyleButton(bDel, true);
            bCopyP = new Button { Text = "Copiar rutas", Size = new Size(Sc(104), Sc(28)) }; Brand.StyleButton(bCopyP, false);
            bNoSel = new Button { Text = "Deseleccionar", Size = new Size(Sc(110), Sc(28)) }; Brand.StyleButton(bNoSel, false);
            selBar.Controls.AddRange(new Control[] { selLbl, bDel, bCopyP, bNoSel });
            Action barLayout = delegate { bReindex.Location = new Point(bar.ClientSize.Width - Sc(12) - bReindex.Width, Sc(6)); bClear.Location = new Point(bReindex.Left - Sc(8) - bClear.Width, Sc(6)); bScope.Location = new Point(bClear.Left - Sc(8) - bScope.Width, Sc(6)); };
            bar.Resize += delegate { barLayout(); }; barLayout();

            lv = new BufListView { BackColor = Brand.Panel, View = View.Details, VirtualMode = true, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, SmallImageList = il, HideSelection = false };
            lv.Columns.Add("Nombre", Sc(250)); lv.Columns.Add("Ruta", Sc(300)); lv.Columns.Add("Tamaño", Sc(160)); lv.Columns.Add("Modificado", Sc(125));
            lv.OwnerDraw = true;
            lv.DrawColumnHeader += delegate (object s, DrawListViewColumnHeaderEventArgs e) { e.DrawDefault = true; };
            lv.DrawItem += delegate (object s, DrawListViewItemEventArgs e) { };
            lv.DrawSubItem += DrawSub;
            ilBig = new ImageList { ImageSize = new Size(Sc(ThumbSizes[cThumb.SelectedIndex]), Sc(ThumbSizes[cThumb.SelectedIndex])), ColorDepth = ColorDepth.Depth32Bit };
            ilBig.Images.Add(Blank()); ilBig.Images.Add(HeaderImg()); lv.LargeImageList = ilBig;       // 0 = miniatura pendiente, 1 = encabezado de carpeta
            // al cambiar el ancho de la ventana cambian las miniaturas por fila: se recalcula el relleno de los encabezados
            padTimer = new System.Windows.Forms.Timer { Interval = 250 };
            padTimer.Tick += delegate { padTimer.Stop(); if (groupedShown && thumbs) RebuildRows(); };
            // solo cuando cambia el ANCHO cambian las miniaturas por fila (recalcular borra la seleccion). Los cambios que provoca
            // el propio RebuildRows (aparece/desaparece la barra al cambiar el numero de filas) no cuentan: si contaran, con pocos
            // resultados se recalcularia sin fin cada 250 ms y la lista volveria arriba sola (no se podia bajar la barra)
            lv.Resize += delegate { if (rebuilding) return; if (lv.ClientSize.Width != lastW) { lastW = lv.ClientSize.Width; if (groupedShown && thumbs) { padTimer.Stop(); padTimer.Start(); } } };
            // (los botones de vista se crean arriba, junto a los filtros)
            redraw.Tick += delegate { if (dirty) { dirty = false; lv.Invalidate(); } };
            redraw.Start(); StartThumbWorkers();
            sc = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = Sc(5) };
            sc.Panel1.Controls.Add(lv);

            // ---- panel de vista previa
            pvInfoHost = new Panel { Dock = DockStyle.Top, Height = Sc(92), Padding = new Padding(Sc(8)) };
            info = new Label { Dock = DockStyle.Fill, Font = Brand.Body(8f), ForeColor = Brand.Dark };
            pvInfoHost.Controls.Add(info);
            pvHost = new Panel { Dock = DockStyle.Fill, BackColor = Brand.Panel };
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Visible = false, BackColor = Brand.Panel };
            txt = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 8.5f), Visible = false, BackColor = Brand.Panel, BorderStyle = BorderStyle.None };
            pvMsg = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Brand.Muted, Text = "Selecciona un archivo para ver su vista previa" };
            pvHost.Controls.Add(pic); pvHost.Controls.Add(txt); pvHost.Controls.Add(pvMsg);
            sc.Panel2.Controls.Add(pvHost); sc.Panel2.Controls.Add(pvInfoHost);
            shell = new ShellPreview(pvHost);

            Controls.Add(sc); Controls.Add(bar); Controls.Add(top); Controls.Add(head);
            layout(); StyleView();
            bList.Click += delegate { if (thumbs) ToggleThumbs(); };
            bThumbs.Click += delegate { if (!thumbs) ToggleThumbs(); };
            cThumb.SelectedIndexChanged += delegate { SetThumbSize(); };
            bClear.Click += delegate
            {
                suspendSearch = true;
                cType.SelectedIndex = 0; cLoc.SelectedIndex = 0; cDate.SelectedIndex = 0; cSize.SelectedIndex = 0; cSort.SelectedIndex = 4;
                cRegex.Checked = false; cPath.Checked = false; cHideSys.Checked = false; sizeMin.Text = ""; sizeMax.Text = "";
                suspendSearch = false; RunSearch();
            };
            bReindex.Click += delegate { locKey = null; locMask = null; thumbMap.Clear(); provisional.Clear(); StartIndex(true); };
            sc.Panel2Collapsed = true;                  // vista previa apagada por defecto
            Shown += delegate { try { sc.SplitterDistance = sc.Width - Sc(360); } catch { } if (!thumbs) ToggleThumbs(); StartIndex(false); };       // arranca en miniaturas
            FormClosed += delegate
            {
                gen++; tclosing = true; tsignal.Set(); redraw.Stop(); shell.Dispose();
                var t = tracker; tracker = null;
                if (t != null) { var sv = new Thread(delegate () { t.Dispose(); if (t.Dirty) t.Save(); }); sv.IsBackground = false; sv.Start(); }      // guarda lo cambiado (el proceso espera a que termine)
            };

            deb.Tick += delegate { deb.Stop(); RunSearch(); };
            q.TextChanged += delegate { deb.Stop(); deb.Start(); };
            cType.SelectedIndexChanged += delegate { RunSearch(); };
            cLoc.SelectedIndexChanged += delegate { LocationChanged(); };
            cSort.SelectedIndexChanged += delegate { cCollapse.Enabled = cSort.SelectedIndex >= 4; cCollMode.Enabled = cCollapse.Enabled && cCollapse.Checked; RunSearch(); };
            EventHandler regroup = delegate { cCollMode.Enabled = cCollapse.Enabled && cCollapse.Checked; flipped.Clear(); if (groupedShown) { RebuildRows(); if (lv.VirtualListSize > 0) lv.EnsureVisible(0); } };
            cCollapse.CheckedChanged += regroup; cCollMode.SelectedIndexChanged += regroup;
            cHideSys.CheckedChanged += delegate { RunSearch(); };
            cSize.SelectedIndexChanged += delegate { bool r = cSize.SelectedIndex == 7; sizeMin.Visible = r; sizeMax.Visible = r; sizeLbl.Visible = r; RunSearch(); };
            sizeMin.TextChanged += delegate { deb.Stop(); deb.Start(); };
            sizeMax.TextChanged += delegate { deb.Stop(); deb.Start(); };
            cDate.SelectedIndexChanged += delegate { bool r = cDate.SelectedIndex == 8; dFrom.Visible = r; dTo.Visible = r; dateLbl.Visible = r; RunSearch(); };
            dFrom.ValueChanged += delegate { if (cDate.SelectedIndex == 8) RunSearch(); };
            dTo.ValueChanged += delegate { if (cDate.SelectedIndex == 8) RunSearch(); };
            cRegex.CheckedChanged += delegate { RunSearch(); };
            cPath.CheckedChanged += delegate { RunSearch(); };
            q.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Down && lv.Items.Count > 0) { lv.Focus(); if (lv.SelectedIndices.Count == 0) lv.SelectedIndices.Add(0); e.Handled = true; } };

            lv.RetrieveVirtualItem += Retrieve;
            lv.SelectedIndexChanged += delegate { pvTimer.Stop(); pvTimer.Start(); UpdateSelBar(); };
            lv.VirtualItemsSelectionRangeChanged += delegate { UpdateSelBar(); };
            lv.MouseUp += delegate { UpdateSelBar(); };
            bDel.Click += delegate { DeleteSel(false); UpdateSelBar(); };
            bNoSel.Click += delegate { lv.SelectedIndices.Clear(); UpdateSelBar(); };
            bCopyP.Click += delegate
            {
                var ps = SelItems().Select(i => ix.PathOf(i)).ToArray();
                if (ps.Length > 0) { Clipboard.SetText(string.Join("\r\n", ps)); st.Text = ps.Length + " ruta" + (ps.Length == 1 ? "" : "s") + " copiada" + (ps.Length == 1 ? "" : "s") + " al portapapeles"; }
            };
            pvTimer.Tick += delegate { pvTimer.Stop(); if (!sc.Panel2Collapsed) ShowPreview(); };
            bPrev.Click += delegate { TogglePreview(); };
            // clic en el encabezado de una carpeta: la abre o la cierra (sin Ctrl/Mayús, que son para seleccionar)
            lv.MouseClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || !groupedShown || ModifierKeys != Keys.None) return;
                var it = lv.GetItemAt(e.X, e.Y); if (it == null || it.Index >= hits.Count) return;
                int h = hits[it.Index]; if (h < 0 && h != Pad) ToggleGroup(-h - 2);
            };
            // el doble clic justo después de abrir/cerrar una carpeta no abre nada (la fila bajo el ratón ya cambió)
            lv.DoubleClick += delegate { if ((DateTime.Now - lastFlip).TotalMilliseconds < SystemInformation.DoubleClickTime + 100) return; OpenSel(false); };
            // Arrastrar los seleccionados hacia el Explorador (o el escritorio): copia por defecto; Mayús = mover, como en Windows
            lv.ItemDrag += delegate
            {
                var items = SelItems(); if (items.Count == 0) return;
                var paths = items.Select(i => ix.PathOf(i)).Where(p => File.Exists(p) || Directory.Exists(p)).ToArray(); if (paths.Length == 0) return;
                var data = new DataObject(); data.SetData(DataFormats.FileDrop, paths);
                DragDropEffects fx; try { fx = lv.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move); } catch { return; }
                if (fx == DragDropEffects.Move) PruneMissing(items);                          // si se movieron, dejan de salir en la lista
            };
            lv.Controls.Add(selBar); lv.Resize += delegate { if (selBar.Visible) PlaceSelBar(); };
            ((BufListView)lv).MarqueeHits = MarqueeHits;
            ((BufListView)lv).IsEmptyCell = delegate (int i) { return i >= 0 && i < hits.Count && hits[i] == Pad; };
            lv.MultiSelect = true;                     // Ctrl / Mayús + clic; en miniaturas también se puede arrastrar un recuadro con el ratón
            lv.KeyDown += delegate (object s, KeyEventArgs e)
            {
                int fh = groupedShown && !thumbs && lv.SelectedIndices.Count == 1 && lv.SelectedIndices[0] < hits.Count ? hits[lv.SelectedIndices[0]] : Pad;
                if ((e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) && fh < 0 && fh != Pad)
                {   // en la lista: ← cierra y → abre la carpeta seleccionada
                    int p = -fh - 2; if (IsCollapsed(p) == (e.KeyCode == Keys.Right)) ToggleGroup(p); e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter) OpenSel(false);
                else if (e.KeyCode == Keys.Delete) { DeleteSel(e.Shift); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.C) { CopyCut(false); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.X) { CopyCut(true); e.Handled = true; e.SuppressKeyPress = true; }
            };
            var m = new ContextMenuStrip();
            m.Items.Add("Abrir", null, delegate { OpenSel(false); });
            m.Items.Add("Mostrar en el Explorador", null, delegate { OpenSel(true); });
            m.Items.Add("Buscar solo en esta carpeta", null, delegate { ScopeToSel(); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Copiar", null, delegate { CopyCut(false); }) { ShortcutKeyDisplayString = "Ctrl+C" });
            m.Items.Add(new ToolStripMenuItem("Cortar", null, delegate { CopyCut(true); }) { ShortcutKeyDisplayString = "Ctrl+X" });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Copiar ruta completa", null, delegate { var p = SelPath(); if (p != null) Clipboard.SetText(p); });
            m.Items.Add("Copiar nombre", null, delegate { var i = SelIdx(); if (i >= 0) Clipboard.SetText(ix.Name[i]); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Eliminar (a la Papelera)", null, delegate { DeleteSel(false); }) { ShortcutKeyDisplayString = "Supr" });
            m.Items.Add(new ToolStripMenuItem("Eliminar permanentemente", null, delegate { DeleteSel(true); }) { ShortcutKeyDisplayString = "Mayús+Supr" });
            lv.ContextMenuStrip = m;
        }

        // ---------------------------------------------------- indice
        // Abre el indice guardado y lo pone al dia con el diario NTFS (1–2 s); fresh = leer todo de cero (boton Reindexar).
        // Despues lo mantiene al dia en vivo y lo guarda al cerrar.
        IndexTracker tracker; DateTime lastLive = DateTime.MinValue; bool livePending;
        void StartIndex(bool fresh)
        {
            st.Text = fresh ? "Indexando discos…" : "Abriendo el índice…"; q.Enabled = false;
            var old = tracker; tracker = null;
            var th = Brand.Work(this, delegate ()
            {
                if (old != null) old.Dispose();
                var t = new IndexTracker();
                FileIndex f = t.Open(TestRoot, !fresh && TestRoot == null, delegate (string s) { try { BeginInvoke(new Action(delegate { st.Text = s.StartsWith("Poniendo") ? s : "Indexando… " + s; })); } catch { } }, delegate { return IsDisposed; });
                bool taken = false;
                try
                {
                    Invoke(new Action(delegate
                    {
                        if (IsDisposed) return;
                        taken = true; tracker = t; ix = f; removed.Clear(); locKey = null; locMask = null; q.Enabled = true; q.Focus();
                        st.Text = ix.Info + (ix.UsedMft ? "" : "   (sin acceso directo a la MFT: ejecuta como administrador para indexar al instante)");
                        RunSearch();
                        t.StartLive(OnLive);
                    }));
                }
                catch { }
                if (!taken) { t.Dispose(); return; }
                if (TestRoot == null) t.Save();               // la proxima vez abre al instante aunque la Caja se cierre de golpe
            });
            th.IsBackground = true; th.Start();
        }

        // Cambios en vivo (hilo del diario): se cambia al indice nuevo; la lista se rehace sola solo si lo que cambio le
        // toca (se borro algo que se muestra, o lo nuevo coincide con lo buscado) y no se esta trabajando con una seleccion
        void OnLive(FileIndex f, int[] changed)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (IsDisposed || tracker == null) return;
                    if (tracker.NeedRebuild) { st.Text = "El diario de cambios de Windows se reinició: se vuelve a leer todo…"; StartIndex(true); return; }
                    ix = f; locKey = null; locMask = null;
                    if (changed.Length == 0) return;
                    var shown = new HashSet<int>(baseRes); bool affects = false;
                    var qq = SearchQuery.Parse(q.Text, cRegex.Checked, cPath.Checked);
                    foreach (int i in changed)
                    {
                        if (shown.Contains(i)) { affects = true; break; }
                        string nm = f.Lower[i]; if (nm.Length == 0) continue;
                        bool ok = qq.Terms.Count > 0 || qq.Rx.Count > 0 || qq.Whole != null || qq.Exts.Count > 0;
                        foreach (string t in qq.Terms) if (nm.IndexOf(t, StringComparison.Ordinal) < 0) { ok = false; break; }
                        if (ok) { affects = true; break; }
                    }
                    if (!affects) return;
                    if (lv.SelectedIndices.Count > 0 || cDate.SelectedIndex > 0 || cSize.SelectedIndex > 0 || (cSort.SelectedIndex > 0 && cSort.SelectedIndex < 4))
                    {
                        // ocupado con la lista (o la busqueda lee fechas del disco): solo se quita lo que ya no existe
                        var gone = baseRes.Where(i => f.Name[i].Length == 0).ToList();
                        if (gone.Count == 0) return;
                        foreach (int i in gone) removed.Add(i);
                        var sel = new HashSet<int>(SelItems());
                        baseRes = baseRes.Where(i => !removed.Contains(i)).ToList(); stat.Clear();
                        if (sel.Overlaps(gone)) { lv.SelectedIndices.Clear(); ClearPreview(); }
                        if (groupedShown) RebuildRows(); else { hits = baseRes; lv.VirtualListSize = hits.Count; lv.Invalidate(); }
                        return;
                    }
                    if ((DateTime.Now - lastLive).TotalSeconds < 4) { if (!livePending) { livePending = true; var tm = new System.Windows.Forms.Timer { Interval = 4000 }; tm.Tick += delegate { tm.Stop(); tm.Dispose(); livePending = false; lastLive = DateTime.Now; if (!IsDisposed && lv.SelectedIndices.Count == 0) RunSearch(); }; tm.Start(); } return; }
                    lastLive = DateTime.Now; RunSearch();
                }));
            }
            catch { }
        }
        // ---------------------------------------------------- categorias y ubicaciones
        class Category { public string Name; public string[] Exts; public bool Dirs, Files; public Category(string n, string exts, bool dirs = false, bool files = false) { Name = n; Exts = exts == null ? null : exts.Split(' '); Dirs = dirs; Files = files; } }
        static readonly Category[] Categories = {
            new Category("Todo", null),
            new Category("Documentos", "doc docx xls xlsx ppt pptx pdf txt rtf odt ods odp csv md"),
            new Category("Imágenes", "jpg jpeg png gif bmp webp tif tiff ico psd heic svg raw"),
            new Category("Video", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg"),
            new Category("Audio", "mp3 wav flac aac ogg m4a wma"),
            new Category("Comprimidos", "zip rar 7z gz tar iso cab"),
            new Category("Programas", "exe msi bat cmd ps1 lnk"),
            new Category("Código", "cs js ts py cpp c h java json xml html css php sql vb go rs"),
            new Category("Solo archivos", null, false, true),
            new Category("Solo carpetas", null, true, false) };

        List<string> locPaths = new List<string>();          // paralelo a cLoc.Items ("" = todas)
        int locPrev = 0;
        string locKey; bool[] locMask;                        // cache de "esta dentro de la ubicacion"

        void FillLocations()
        {
            cLoc.Items.Add("Todas las ubicaciones"); locPaths.Add("");
            if (TestRoot == null)
                foreach (var d in DriveInfo.GetDrives())
                    if (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) { cLoc.Items.Add("Disco " + d.Name.Substring(0, 2)); locPaths.Add(d.Name); }
            Action<string, string> add = delegate (string label, string p) { if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) { cLoc.Items.Add(label); locPaths.Add(p); } };
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            add("Escritorio", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            add("Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            add("Descargas", Path.Combine(up, "Downloads"));
            add("Imágenes", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            add("Música", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            add("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            add("Carpeta personal", up);
            cLoc.Items.Add("Elegir carpeta…"); locPaths.Add(null);
            cLoc.SelectedIndex = 0;
        }

        void LocationChanged()
        {
            int i = cLoc.SelectedIndex; if (i < 0) return;
            if (locPaths[i] == null)       // Elegir carpeta…
            {
                using (var fb = new FolderBrowserDialog { Description = "Buscar solo dentro de esta carpeta" })
                {
                    if (fb.ShowDialog(this) == DialogResult.OK)
                    {
                        string p = fb.SelectedPath; int exist = locPaths.IndexOf(p);
                        if (exist < 0) { int at = cLoc.Items.Count - 1; cLoc.Items.Insert(at, Path.GetFileName(p.TrimEnd('\\')) == "" ? p : "📁 " + Path.GetFileName(p.TrimEnd('\\'))); locPaths.Insert(at, p); exist = at; }
                        locPrev = exist; cLoc.SelectedIndex = exist; return;       // vuelve a disparar el evento
                    }
                    cLoc.SelectedIndex = locPrev; return;
                }
            }
            locPrev = i; UpdateScopeChip(); RunSearch();
        }

        // «Buscar solo en esta carpeta» (clic derecho): la carpeta del encabezado, la carpeta elegida o la que contiene el archivo
        void ScopeToSel()
        {
            if (lv.SelectedIndices.Count == 0) return;
            int h = hits[lv.SelectedIndices[0]]; if (h == Pad) return;
            int folder = h < 0 ? -h - 2 : ix.IsDir[h] ? h : ix.Parent[h];
            if (folder < 0) return;
            string p = ix.PathOf(folder), key = p.TrimEnd('\\');
            int at = locPaths.FindIndex(x => !string.IsNullOrEmpty(x) && string.Equals(x.TrimEnd('\\'), key, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = cLoc.Items.Count - 1; string nm = Path.GetFileName(key);
                cLoc.Items.Insert(at, nm == "" ? p : "📁 " + nm); locPaths.Insert(at, p);
            }
            if (cLoc.SelectedIndex != at) cLoc.SelectedIndex = at;                       // dispara LocationChanged: busca de nuevo
        }

        Button bScope; ToolTip scopeTip;
        void UpdateScopeChip()
        {
            int i = cLoc.SelectedIndex; string p = i > 0 && i < locPaths.Count ? locPaths[i] : null;
            if (string.IsNullOrEmpty(p)) { bScope.Visible = false; return; }
            string nm = Path.GetFileName(p.TrimEnd('\\')); if (nm == "") nm = p;
            bScope.Text = "📁  Solo en: " + nm + "   ✕";
            bScope.Width = TextRenderer.MeasureText(bScope.Text, bScope.Font).Width + Sc(28);
            scopeTip.SetToolTip(bScope, "Se busca solo en " + p + "\nClic para buscar en todas las ubicaciones");
            bScope.Location = new Point(bClear.Left - Sc(8) - bScope.Width, Sc(6)); bScope.Visible = true;
        }

        // ---- carpetas del sistema y de programas («Ocultar carpetas del sistema»)
        static readonly HashSet<string> SysAny = new HashSet<string> { "appdata", "node_modules", ".git", ".svn", ".vs", "__pycache__", ".nuget", ".gradle",
            "$recycle.bin", "system volume information", "$windows.~bt", "$windows.~ws", "$winreagent", "$sysreset", "$getcurrent", "windows.old", "config.msi" };
        static readonly HashSet<string> SysRoot = new HashSet<string> { "windows", "program files", "program files (x86)", "programdata", "recovery", "perflogs", "msocache" };   // solo justo debajo de un disco
        bool[] sysMask; FileIndex sysMaskIx;

        static bool[] BuildSysMask(FileIndex index)
        {
            int n = index.Count; var state = new sbyte[n]; var chain = new List<int>();      // 0 desconocido, 1 dentro, 2 fuera
            for (int i = 0; i < n; i++)
            {
                if (state[i] != 0) continue;
                chain.Clear(); int c = i, guard = 0; sbyte res = 2;
                while (c >= 0 && guard++ < 600)
                {
                    if (state[c] != 0) { res = state[c]; break; }
                    chain.Add(c);
                    if (index.IsDir[c])
                    {
                        string l = index.Lower[c]; int par = index.Parent[c];
                        if (SysAny.Contains(l) || (par >= 0 && index.Parent[par] < 0 && SysRoot.Contains(l))) { res = 1; break; }
                    }
                    c = index.Parent[c];
                }
                foreach (int x in chain) state[x] = res;
            }
            var r = new bool[n]; for (int i = 0; i < n; i++) r[i] = state[i] == 1;
            return r;
        }

        // Marca los elementos que cuelgan de la carpeta dada (recorriendo la cadena de padres con memoria)
        static bool[] BuildMask(FileIndex index, string folder)
        {
            string target = folder.TrimEnd('\\').ToLowerInvariant();
            string last = target.Substring(target.LastIndexOf('\\') + 1);
            int node = -1;
            for (int i = 0; i < index.Count && node < 0; i++)
            {
                if (!index.IsDir[i]) continue;
                string lw = index.Lower[i];
                if (lw == last || (index.Parent[i] < 0 && (lw == target || target.StartsWith(lw + "\\") || lw.EndsWith("\\" + last))))
                    if (index.PathOf(i).TrimEnd('\\').ToLowerInvariant() == target) node = i;
            }
            var inside = new bool[index.Count]; if (node < 0) return inside;
            var state = new sbyte[index.Count];               // 0 desconocido, 1 dentro, 2 fuera
            var chain = new List<int>();
            for (int i = 0; i < index.Count; i++)
            {
                if (state[i] != 0) continue;
                chain.Clear(); int c = i; sbyte res = 2; int guard = 0;
                while (c >= 0 && guard++ < 600)
                {
                    if (state[c] != 0) { res = state[c]; break; }
                    chain.Add(c);
                    int par = index.Parent[c];
                    if (par == node) { res = 1; break; }
                    c = par;
                }
                foreach (int x in chain) state[x] = res;
            }
            for (int i = 0; i < index.Count; i++) inside[i] = state[i] == 1;
            return inside;
        }

        static bool ExtMatches(SearchQuery query, string[] catExts, string nm)
        {
            if (catExts != null)
            {
                bool okc = false;
                foreach (string e in catExts) if (nm.EndsWith("." + e, StringComparison.Ordinal)) { okc = true; break; }
                if (!okc) return false;
            }
            if (query.Exts.Count > 0)
            {
                bool ok = false;
                foreach (string e in query.Exts) if (nm.EndsWith("." + e, StringComparison.Ordinal)) { ok = true; break; }
                if (!ok) return false;
            }
            return true;
        }

        static bool NameMatches(SearchQuery query, string[] catExts, string nm, string name)
        {
            if (nm.Length == 0 || !ExtMatches(query, catExts, nm)) return false;
            if (query.Whole != null) return query.Whole.IsMatch(name);
            foreach (string t in query.Terms) if (nm.IndexOf(t, StringComparison.Ordinal) < 0) return false;
            foreach (var r in query.Rx) if (!r.IsMatch(nm)) return false;
            return true;
        }

        // ---------------------------------------------------- busqueda
        void RunSearch()
        {
            if (ix == null || suspendSearch) return;
            var query = SearchQuery.Parse(q.Text, cRegex.Checked, cPath.Checked);
            var cat = Categories[Math.Max(0, cType.SelectedIndex)];
            if (cat.Files) query.OnlyFiles = true; if (cat.Dirs) query.OnlyDirs = true;
            string[] catExts = cat.Exts; string locFolder = cLoc.SelectedIndex > 0 ? locPaths[cLoc.SelectedIndex] : null; bool hideSys = cHideSys.Checked;
            if (catExts != null) query.OnlyFiles = true;
            // ---- rango de fechas de modificacion [dFromT, dToT)
            DateTime dFromT = DateTime.MinValue, dToT = DateTime.MaxValue; DateTime today = DateTime.Today;
            switch (cDate.SelectedIndex)
            {
                case 1: dFromT = today; break;
                case 2: dFromT = today.AddDays(-1); dToT = today; break;
                case 3: dFromT = today.AddDays(-7); break;
                case 4: dFromT = today.AddDays(-30); break;
                case 5: dFromT = today.AddDays(-90); break;
                case 6: dFromT = new DateTime(today.Year, 1, 1); break;
                case 7: dFromT = new DateTime(today.Year - 1, 1, 1); dToT = new DateTime(today.Year, 1, 1); break;
                case 8: dFromT = dFrom.Value.Date; dToT = dTo.Value.Date.AddDays(1); break;
            }
            bool hasDate = cDate.SelectedIndex > 0;
            // ---- rango de tamaño [sMin, sMax) en bytes (-1 = sin limite)
            long sMin = -1, sMax = -1; const long KB = 1024, MB = 1048576, GB = 1073741824;
            switch (cSize.SelectedIndex)
            {
                case 1: sMin = 0; sMax = 1; break;
                case 2: sMin = 1; sMax = 10 * KB; break;
                case 3: sMin = 10 * KB; sMax = MB; break;
                case 4: sMin = MB; sMax = 100 * MB; break;
                case 5: sMin = 100 * MB; sMax = GB; break;
                case 6: sMin = GB; break;
                case 7:
                    double a, b;
                    string ts1 = sizeMin.Text.Trim().Replace(',', '.'), ts2 = sizeMax.Text.Trim().Replace(',', '.');
                    if (ts1 != "" && double.TryParse(ts1, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a)) sMin = (long)(a * MB);
                    if (ts2 != "" && double.TryParse(ts2, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out b)) sMax = (long)(b * MB) + 1;
                    break;
            }
            if (query.MinSize >= 0) sMin = Math.Max(sMin, query.MinSize + 1);                 // size:>  dentro del texto
            if (query.MaxSize >= 0) sMax = sMax < 0 ? query.MaxSize : Math.Min(sMax, query.MaxSize);
            bool hasSize = sMin >= 0 || sMax >= 0;
            if (hasSize) query.OnlyFiles = true;
            int sortMode = cSort.SelectedIndex < 0 ? 0 : cSort.SelectedIndex;      // 0 nombre, 1 mas reciente, 2 mas antiguo, 3 mayor tamaño, 4 agrupar por carpeta, 5 igual con las de mas archivos primero
            bool needTimes = hasDate || hasSize || (sortMode > 0 && sortMode < 4);
            int my = ++gen; var sw = Stopwatch.StartNew(); var index = ix;
            if (query.Empty && catExts == null && locFolder == null && !hasDate && !hasSize) { groupedShown = false; baseRes = new List<int>(); hits = new List<int>(); lv.VirtualListSize = 0; lv.Invalidate(); st.Text = index.Info; ClearPreview(); return; }
            var th = Brand.Work(this, delegate ()
            {
                var res = new List<int>(); bool over = false;
                bool[] mask = null;
                if (locFolder != null)
                {
                    string key = locFolder.ToLowerInvariant();
                    if (locKey == key && locMask != null && locMask.Length == index.Count) mask = locMask;
                    else { mask = BuildMask(index, locFolder); locMask = mask; locKey = key; }
                }
                bool[] smask = null;
                if (hideSys)
                {
                    if (sysMaskIx == index && sysMask != null) smask = sysMask;
                    else { smask = BuildSysMask(index); sysMask = smask; sysMaskIx = index; }
                }
                int n = index.Count;
                var nameOk = new sbyte[index.NameCount];                                   // 0 sin ver, 1 coincide, 2 no
                var rem = removed.Count > 0 ? new HashSet<int>(removed) : null;            // lo eliminado desde aqui no vuelve a salir (el indice no se entera)
                for (int i = 0; i < n; i++)
                {
                    if ((i & 0xFFFF) == 0 && my != gen) return;
                    if (index.Name[i].Length == 0) continue;
                    if (rem != null && rem.Contains(i)) continue;
                    if (mask != null && !mask[i]) continue;
                    if (smask != null && smask[i]) continue;
                    if (query.OnlyDirs && !index.IsDir[i]) continue;
                    if (query.OnlyFiles && index.IsDir[i]) continue;
                    if (query.Exts.Count > 0 && index.IsDir[i]) continue;
                    if (!query.FullPath)
                    {
                        // Lo que depende solo del nombre se evalua una vez por nombre distinto («index.js» se repite miles de veces)
                        int nid = index.NameIdOf(i);
                        if (nid < nameOk.Length)
                        {
                            if (nameOk[nid] == 0) nameOk[nid] = NameMatches(query, catExts, index.LowerOfId(nid), index.NameOfId(nid)) ? (sbyte)1 : (sbyte)2;
                            if (nameOk[nid] != 1) continue;
                        }
                        else if (!NameMatches(query, catExts, index.Lower[i], index.Name[i])) continue;
                    }
                    else
                    {
                        string nm = index.Lower[i];
                        if (!ExtMatches(query, catExts, nm)) continue;
                        string text = index.PathOf(i).ToLowerInvariant();
                        if (query.Whole != null) { if (!query.Whole.IsMatch(text)) continue; }
                        else
                        {
                            bool ok = true;
                            foreach (string t in query.Terms) if (text.IndexOf(t, StringComparison.Ordinal) < 0) { ok = false; break; }
                            if (!ok) continue;
                            foreach (var r in query.Rx) if (!r.IsMatch(nm)) { ok = false; break; }
                            if (!ok) continue;
                        }
                    }
                    res.Add(i);
                    if (!needTimes && res.Count >= Limit) { over = true; break; }
                    if (needTimes && res.Count >= (hasDate ? 3000000 : 400000)) break;
                }
                if (needTimes)
                {
                    // Fechas y tamaños se leen por carpeta (una enumeracion por carpeta, en paralelo): mucho mas rapido que archivo por archivo
                    int cand = res.Count;
                    try { BeginInvoke(new Action(delegate { if (my == gen) st.Text = "Leyendo fechas de " + cand.ToString("N0") + " elementos…"; })); } catch { }
                    var mt = new System.Collections.Concurrent.ConcurrentDictionary<int, long>();
                    var sz = new System.Collections.Concurrent.ConcurrentDictionary<int, long>();
                    var groups = res.GroupBy(i => index.Parent[i]).ToList();
                    System.Threading.Tasks.Parallel.ForEach(groups, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, delegate (IGrouping<int, int> g)
                    {
                        if (my != gen || g.Key < 0) return;
                        var times = new Dictionary<string, KeyValuePair<long, long>>(StringComparer.OrdinalIgnoreCase);
                        try
                        {
                            foreach (var fsi in new DirectoryInfo(index.PathOf(g.Key)).EnumerateFileSystemInfos())
                            { var fi2 = fsi as FileInfo; times[fsi.Name] = new KeyValuePair<long, long>(fsi.LastWriteTime.Ticks, fi2 == null ? 0 : fi2.Length); }
                        }
                        catch { return; }
                        foreach (int i in g) { KeyValuePair<long, long> v; if (times.TryGetValue(index.Name[i], out v)) { mt[i] = v.Key; sz[i] = v.Value; } }
                    });
                    if (my != gen) return;
                    if (hasDate) res = res.Where(i => { long m; return mt.TryGetValue(i, out m) && m >= dFromT.Ticks && m < dToT.Ticks; }).ToList();
                    if (hasSize) res = res.Where(i => { long z; return sz.TryGetValue(i, out z) && (sMin < 0 || z >= sMin) && (sMax < 0 || z < sMax); }).ToList();
                    Func<int, long> gt = delegate (int i) { long m; return mt.TryGetValue(i, out m) ? m : 0; };
                    Func<int, long> gs = delegate (int i) { long m; return sz.TryGetValue(i, out m) ? m : 0; };
                    if (sortMode == 1) res.Sort(delegate (int a, int b) { return gt(b).CompareTo(gt(a)); });
                    else if (sortMode == 2) res.Sort(delegate (int a, int b) { return gt(a).CompareTo(gt(b)); });
                    else if (sortMode == 3) res.Sort(delegate (int a, int b) { return gs(b).CompareTo(gs(a)); });
                    else if (sortMode >= 4) SortByFolder(res, index);
                    else res.Sort(delegate (int a, int b) { return string.Compare(index.Name[a], index.Name[b], StringComparison.OrdinalIgnoreCase); });
                    if (res.Count > Limit) { res = res.Take(Limit).ToList(); over = true; }
                }
                else if (sortMode >= 4) SortByFolder(res, index);
                else res.Sort(delegate (int a, int b) { return string.Compare(index.Name[a], index.Name[b], StringComparison.OrdinalIgnoreCase); });
                if (my != gen) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (my != gen) return;
                        baseRes = res; groupedShown = sortMode >= 4; more = over; flipped.Clear(); stat.Clear(); sizes = new System.Collections.Concurrent.ConcurrentDictionary<int, long>(); lock (tlock) { pending.Clear(); slowQ.Clear(); queued.Clear(); }
                        lv.SelectedIndices.Clear();
                        if (groupedShown) RebuildRows(); else { hits = res; lv.VirtualListSize = res.Count; lv.Invalidate(); }
                        resHead = res.Count.ToString("N0") + (over ? "+" : "") + " resultados" + (groupedShown ? " en " + grpCount.Count.ToString("N0") + " carpetas" : "");
                        resTail = "  ·  " + sw.ElapsedMilliseconds + " ms  ·  " + index.Info;
                        st.Text = resHead + resTail; resOver = over;
                        StartTotals(res, my);
                        ClearPreview();
                    }));
                }
                catch { }
            });
            th.IsBackground = true; th.Start();
        }

        // ---------------------------------------------------- peso total de los resultados
        // Pesos de los archivos de los resultados (se llena en segundo plano, una enumeración por carpeta)
        System.Collections.Concurrent.ConcurrentDictionary<int, long> sizes = new System.Collections.Concurrent.ConcurrentDictionary<int, long>();
        string resHead = "", resTail = ""; bool resOver;

        void StartTotals(List<int> res, int my)
        {
            var index = ix; var map = sizes;
            var th = new Thread(delegate ()
            {
                try
                {
                    var files = res.Where(i => !index.IsDir[i]).ToList();
                    if (files.Count == 0) return;
                    var groups = files.GroupBy(i => index.Parent[i]).ToList();
                    System.Threading.Tasks.Parallel.ForEach(groups, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate (IGrouping<int, int> g)
                    {
                        if (my != gen || g.Key < 0) return;
                        var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        try { foreach (var f in new DirectoryInfo(index.PathOf(g.Key)).EnumerateFiles()) d[f.Name] = f.Length; } catch { return; }
                        foreach (int i in g) { long v; if (d.TryGetValue(index.Name[i], out v)) map[i] = v; }
                    });
                    if (my != gen) return;
                    long total = 0; foreach (int i in files) { long v; if (map.TryGetValue(i, out v)) total += v; }
                    BeginInvoke(new Action(delegate
                    {
                        if (my != gen || map != sizes) return;
                        st.Text = resHead + "  ·  " + SizeUi.Fmt(total) + (resOver ? "+" : "") + resTail;
                    }));
                }
                catch { }
            });
            th.IsBackground = true; th.Start();
        }

        // ---------------------------------------------------- agrupado por carpeta
        // Con "Agrupar por carpeta" la lista lleva filas especiales: encabezado de carpeta = -(carpeta+2); relleno (para que
        // el encabezado ocupe una fila entera en miniaturas) = int.MinValue. Los archivos son su indice normal (>= 0).
        List<int> baseRes = new List<int>(); Dictionary<int, int> grpCount = new Dictionary<int, int>(); bool groupedShown;
        Font hdrFont; System.Windows.Forms.Timer padTimer;
        const int Pad = int.MinValue;

        static void SortByFolder(List<int> res, FileIndex index)
        {
            // Se compara carpeta por carpeta (no la ruta como un solo texto): así las subcarpetas van justo despues de su carpeta
            // madre. Comparando el texto completo, una carpeta como "Proyectos-viejo" se colaba entre "Proyectos" y "Proyectos\Sub".
            var paths = new Dictionary<int, string[]>();
            Func<int, string[]> pp = delegate (int i)
            {
                int p = index.Parent[i]; string[] s;
                if (!paths.TryGetValue(p, out s)) { s = p < 0 ? new string[0] : index.PathOf(p).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries); paths[p] = s; }
                return s;
            };
            res.Sort(delegate (int a, int b)
            {
                string[] x = pp(a), y = pp(b);
                for (int n = 0; n < Math.Min(x.Length, y.Length); n++)
                {
                    int c = string.Compare(x[n], y[n], StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                }
                if (x.Length != y.Length) return x.Length < y.Length ? -1 : 1;          // la carpeta madre antes que las de dentro
                return string.Compare(index.Name[a], index.Name[b], StringComparison.OrdinalIgnoreCase);
            });
        }

        // Carpetas contraidas: con «Contraer carpetas» marcado van todas contraidas; clic en un encabezado invierte solo esa
        // (las excepciones se guardan en «flipped» y se borran al buscar de nuevo o al cambiar la casilla).
        // En el arbol, las carpetas que se abren solas (la unica rama de arriba) estan en «autoOpen»: para ellas «flipped» las cierra.
        CheckBox cCollapse; ComboBox cCollMode; HashSet<int> flipped = new HashSet<int>(); DateTime lastFlip;
        HashSet<int> autoOpen = new HashSet<int>();
        bool IsCollapsed(int p) { return (cCollapse != null && cCollapse.Checked && !autoOpen.Contains(p)) != flipped.Contains(p); }
        bool TreeMode { get { return cCollapse != null && cCollapse.Checked && cCollMode.SelectedIndex == 1; } }
        bool ByCount { get { return cSort.SelectedIndex == 5; } }

        // Encabezados: cuantos resultados muestran (en el arbol, todo lo de dentro), su texto (en el arbol, la ruta desde la carpeta
        // de arriba) y su nivel (sangria en la lista). Sin texto propio se usa la ruta completa.
        Dictionary<int, int> hdrCount = new Dictionary<int, int>(), hdrDepth = new Dictionary<int, int>();
        Dictionary<int, string> hdrLabel = new Dictionary<int, string>();

        List<int> BuildRows(List<int> res, int cols)
        {
            var rows = new List<int>(res.Count + 64); grpCount.Clear(); hdrCount.Clear(); hdrDepth.Clear(); hdrLabel.Clear(); autoOpen.Clear();
            // resultados de cada carpeta, en el orden en que vienen
            var groups = new Dictionary<int, List<int>>(); var order = new List<int>();
            foreach (int i in res) { int p = ix.Parent[i]; List<int> g; if (!groups.TryGetValue(p, out g)) { g = new List<int>(); groups[p] = g; order.Add(p); } g.Add(i); }
            foreach (var kv in groups) grpCount[kv.Key] = kv.Value.Count;

            int pos = 0, lastDepth = -1; bool lastColl = false;
            Action<int, int> header = delegate (int p, int depth)
            {
                bool coll = IsCollapsed(p);
                // completa la fila anterior; varias carpetas contraidas seguidas del mismo nivel comparten fila (en miniaturas)
                if (cols > 1 && pos != 0 && !(coll && lastColl && depth == lastDepth)) { for (int k = pos; k < cols; k++) rows.Add(Pad); pos = 0; }
                rows.Add(-(p + 2));                                                                       // la carpeta sola en la primera columna; su contenido va a la derecha
                pos = cols > 1 ? (pos + 1) % cols : 0; lastColl = coll; lastDepth = depth;
            };
            Action<List<int>> files = delegate (List<int> g)
            {
                foreach (int i in g)
                {
                    if (cols > 1 && pos == 0) { rows.Add(Pad); pos = 1; }                                // filas siguientes: la primera columna queda vacia
                    rows.Add(i); if (cols > 1) pos = (pos + 1) % cols;
                }
                lastColl = false;
            };

            if (!TreeMode)
            {
                IEnumerable<int> ord = order;
                if (ByCount) ord = order.OrderByDescending(p => groups[p].Count);                         // estable: a igual cantidad, por ruta
                foreach (int p in ord) { hdrCount[p] = groups[p].Count; header(p, 0); if (!IsCollapsed(p)) files(groups[p]); }
                return rows;
            }

            // ---- arbol: las carpetas con resultados y todas sus carpetas madre, con el total de lo que hay dentro
            var kids = new Dictionary<int, List<int>>(); var total = new Dictionary<int, int>();
            foreach (int p in order)
            {
                int c = p, n = groups[p].Count, guard = 0;
                while (c >= 0 && guard++ < 600)
                {
                    int t; bool seen = total.TryGetValue(c, out t); total[c] = t + n;
                    int par = ix.Parent[c];
                    if (!seen) { List<int> l; if (!kids.TryGetValue(par, out l)) kids[par] = l = new List<int>(); l.Add(c); }
                    c = par;
                }
            }
            // una carpeta sin resultados propios y con una sola subcarpeta se junta con ella en una fila (C:\Users\Win10\Pictures)
            Func<int, int> chainEnd = delegate (int c)
            {
                List<int> l; int guard = 0;
                while (!groups.ContainsKey(c) && kids.TryGetValue(c, out l) && l.Count == 1 && guard++ < 600) c = l[0];
                return c;
            };
            Func<int, int, string> rel = delegate (int from, int e)
            {
                if (from < 0) return ix.PathOf(e);
                var parts = new List<string>(); int c = e, guard = 0;
                while (c >= 0 && c != from && guard++ < 600) { parts.Add(ix.Name[c]); c = ix.Parent[c]; }
                parts.Reverse(); return string.Join("\\", parts.ToArray());
            };
            Comparison<int> cmp = delegate (int a, int b)
            {
                if (ByCount) { int d = total[b].CompareTo(total[a]); if (d != 0) return d; }
                return string.Compare(ix.Name[a], ix.Name[b], StringComparison.OrdinalIgnoreCase);
            };
            Action<int, int, bool> emit = null;
            emit = delegate (int from, int depth, bool auto)
            {
                List<int> l; if (!kids.TryGetValue(from, out l)) return;
                var ch = new List<int>(l); ch.Sort(cmp);
                bool single = auto && ch.Count == 1 && !groups.ContainsKey(from);
                foreach (int c in ch)
                {
                    int e = chainEnd(c);
                    hdrCount[e] = total[c]; hdrDepth[e] = depth; hdrLabel[e] = rel(from, e);
                    if (single) autoOpen.Add(e);                                                          // unica rama de arriba: se abre sola
                    header(e, depth);
                    if (IsCollapsed(e)) continue;
                    List<int> g; if (groups.TryGetValue(e, out g)) files(g);
                    emit(e, depth + 1, single);
                }
            };
            List<int> top;
            if (groups.TryGetValue(-1, out top)) { hdrCount[-1] = top.Count; hdrDepth[-1] = 0; header(-1, 0); if (!IsCollapsed(-1)) files(top); }
            emit(-1, 0, true);
            return rows;
        }

        // Abre o cierra la carpeta de un encabezado y la deja seleccionada y a la vista
        void ToggleGroup(int p)
        {
            if (!flipped.Remove(p)) flipped.Add(p);
            lastFlip = DateTime.Now;
            int top = lv.VirtualListSize > 0 && !thumbs ? lv.TopItem.Index : -1;
            RebuildRows();
            int at = hits.IndexOf(-(p + 2)); if (at < 0) return;
            if (top >= 0 && top < hits.Count) try { lv.TopItem = lv.Items[top]; } catch { }
            lv.SelectedIndices.Add(at); lv.FocusedItem = lv.Items[at]; lv.EnsureVisible(at);
        }

        // Cuantas miniaturas caben por fila en este momento (se mide con la posicion real de las celdas)
        int ColsInRow()
        {
            int n = lv.VirtualListSize; if (n < 2) return 1;
            try
            {
                int top0 = lv.GetItemRect(0).Top;
                for (int i = 1; i < Math.Min(n, 120); i++) if (lv.GetItemRect(i).Top != top0) return i;
            }
            catch { }
            int s = ilBig.ImageSize.Width; return Math.Max(1, lv.ClientSize.Width / (s + Sc(26)));
        }

        int lastW; bool rebuilding;

        void RebuildRows()
        {
            if (!groupedShown) return;
            rebuilding = true;
            try
            {
                hits = BuildRows(baseRes, 0); lv.VirtualListSize = hits.Count;
                if (thumbs)
                {
                    // con el relleno puede aparecer (o irse) la barra y caber una miniatura menos (o más) por fila: se vuelve a medir
                    int cols = ColsInRow();
                    for (int k = 0; k < 3 && cols > 1; k++)
                    {
                        hits = BuildRows(baseRes, cols); lv.VirtualListSize = hits.Count;
                        int now = ColsInRow(); if (now == cols) break; cols = now;
                    }
                }
            }
            finally { rebuilding = false; lastW = lv.ClientSize.Width; }
            lv.SelectedIndices.Clear(); lv.Invalidate();
        }

        Bitmap HeaderImg()
        {
            int s = ilBig.ImageSize.Width; var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Color.FromArgb(232, 242, 232));
                float w = s * 0.62f, h = s * 0.42f, x = (s - w) / 2, y = (s - h) / 2 + 6;
                using (var br = new SolidBrush(Brand.Lima)) g.FillRectangle(br, x, y - s * 0.08f, w * 0.4f, s * 0.1f);
                using (var br = new SolidBrush(Brand.Primary)) g.FillRectangle(br, x, y, w, h);
            }
            return b;
        }

        // ---------------------------------------------------- lista virtual
        string IconKey(int i) { return IconKeyFor(ix.IsDir[i] ? "<dir>" : Path.GetExtension(ix.Name[i]).ToLowerInvariant(), ix.IsDir[i]); }

        string IconKeyFor(string ext, bool isDir)
        {
            if (ext == "" && !isDir) ext = "<none>";
            if (ext == ".exe" || ext == ".lnk" || ext == ".ico") ext = ".exe";     // iconos propios: se resuelve generico para no cargar miles
            if (il.Images.ContainsKey(ext)) return ext;
            try
            {
                var fi = new SHFILEINFO();
                uint attr = isDir ? 0x10u : 0x80u;
                string name = isDir ? "folder" : (ext == "<none>" ? "file" : "file" + ext);
                SHGetFileInfo(name, attr, ref fi, (uint)Marshal.SizeOf(fi), 0x10 | 0x100 | 0x1);
                if (fi.hIcon != IntPtr.Zero) { using (var ic = Icon.FromHandle(fi.hIcon)) il.Images.Add(ext, (Icon)ic.Clone()); DestroyIcon(fi.hIcon); return ext; }
            }
            catch { }
            return null;
        }

        string[] Stat(int i)
        {
            string[] s; if (stat.TryGetValue(i, out s)) return s;
            string size = "", date = "", bytes = "";
            try
            {
                string p = ix.PathOf(i);
                if (ix.IsDir[i]) date = Directory.GetLastWriteTime(p).ToString("dd/MM/yyyy HH:mm");
                else { var f = new FileInfo(p); size = Fmt(f.Length); bytes = f.Length.ToString(); sizes[i] = f.Length; date = f.LastWriteTime.ToString("dd/MM/yyyy HH:mm"); }
            }
            catch { }
            if (stat.Count > 6000) stat.Clear();
            return stat[i] = new[] { size, date, bytes };
        }

        static string Fmt(long b) { return SizeUi.Fmt(b); }

        // Columna Tamaño en la lista: peso a la derecha, con el color de su rango y una barra detrás (escala logarítmica)
        void DrawSub(object s, DrawListViewSubItemEventArgs e)
        {
            long bytes; var tag = e.Item.Tag as string;
            if (e.ColumnIndex != 2 || string.IsNullOrEmpty(e.SubItem.Text) || tag == null || !long.TryParse(tag, out bytes)) { e.DrawDefault = true; return; }
            bool sel = e.Item.Selected; int tier = SizeUi.Tier(bytes); Rectangle b = e.Bounds;
            Color hi = lv.Focused ? SystemColors.Highlight : Color.FromArgb(240, 240, 240);      // igual que las demás columnas (con y sin foco)
            using (var br = new SolidBrush(sel ? hi : lv.BackColor)) e.Graphics.FillRectangle(br, b);
            // el texto ocupa la derecha; la barra, el espacio que queda a su izquierda (así nunca se pisan)
            int textW = Sc(64), bw = (int)((b.Width - textW - Sc(14)) * SizeUi.Frac(bytes));
            if (bw > 0)
            {
                var r = new Rectangle(b.X + Sc(6), b.Y + Sc(5), bw, b.Height - Sc(10));
                using (var br = new SolidBrush(Color.FromArgb(sel && lv.Focused ? 170 : 190, SizeUi.Bar[tier]))) e.Graphics.FillRectangle(br, r);
            }
            Color tc = sel && lv.Focused ? Color.White : SizeUi.Text[tier];
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, new Rectangle(b.X, b.Y, b.Width - Sc(8), b.Height), tc, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        void Retrieve(object s, RetrieveVirtualItemEventArgs e)
        {
            int i = hits[e.ItemIndex];
            if (i == Pad)
            {   // relleno invisible: solo sirve para que el encabezado ocupe una fila entera
                var pad = new ListViewItem("") { ImageIndex = -1 }; pad.SubItems.Add(""); pad.SubItems.Add(""); pad.SubItems.Add(""); e.Item = pad; return;
            }
            if (i < 0)
            {   // encabezado de carpeta
                int p = -i - 2, cnt, dep; if (!hdrCount.TryGetValue(p, out cnt)) grpCount.TryGetValue(p, out cnt); hdrDepth.TryGetValue(p, out dep);
                string full; if (!hdrLabel.TryGetValue(p, out full)) full = p >= 0 ? ix.PathOf(p) : "(raíz)";       // en el árbol: la ruta desde la carpeta de arriba
                if (hdrFont == null) hdrFont = new Font(Font, FontStyle.Bold);
                string shortName = full;                                                      // en miniaturas: las dos últimas carpetas de la ruta
                if (p >= 0) { string[] parts = full.TrimEnd('\\').Split('\\'); shortName = parts.Length >= 2 ? parts[parts.Length - 2] + "\\" + parts[parts.Length - 1] : full; }
                var hi = new ListViewItem((thumbs ? "" : new string(' ', dep * 5)) + (IsCollapsed(p) ? "▸ " : "▾ ") + (thumbs ? shortName : full) + "  (" + cnt.ToString("N0") + ")")
                { Font = hdrFont, BackColor = Color.FromArgb(232, 242, 232) };
                if (thumbs) hi.ImageIndex = 1; else { string dk = IconKeyFor("<dir>", true); if (dk != null) hi.ImageKey = dk; }
                hi.SubItems.Add(""); hi.SubItems.Add(""); hi.SubItems.Add(""); e.Item = hi; return;
            }
            if (thumbs)
            {
                int img; if (!thumbMap.TryGetValue(i, out img)) { Enqueue(i); img = 0; }
                else if (provisional.Contains(i)) Enqueue(i);        // tiene la EXIF pero la de calidad se canceló (otra búsqueda): se vuelve a pedir
                var ti = new ListViewItem(ix.Name[i]) { ImageIndex = img };
                ti.SubItems.Add(""); ti.SubItems.Add(""); ti.SubItems.Add(""); e.Item = ti; return;
            }
            var sv = Stat(i); string key = IconKey(i);
            var it = new ListViewItem(ix.Name[i]); if (key != null) it.ImageKey = key;
            it.SubItems.Add(ix.DirOf(i)); it.SubItems.Add(sv[0]); it.SubItems.Add(sv[1]);
            it.Tag = sv[2];                                  // bytes (la columna Tamaño los usa para colorear y dibujar la barra)
            e.Item = it;
        }

        // ---------------------------------------------------- seleccion multiple y eliminar
        HashSet<int> removed = new HashSet<int>();
        Label selLbl; Button bDel, bCopyP, bNoSel; Panel selBar;

        // Fila "N seleccionados  [Eliminar] [Copiar rutas] [Deseleccionar]", solo si hay algo seleccionado
        void UpdateSelBar()
        {
            var sel = SelItems(); int n = sel.Count;
            selBar.Visible = n > 0; if (n == 0) return;
            long tot = 0; int dirs = 0;
            foreach (int i in sel)
            {
                if (ix.IsDir[i]) { dirs++; continue; }
                long v;
                if (!sizes.TryGetValue(i, out v)) { if (n > 2000) continue; try { v = new FileInfo(ix.PathOf(i)).Length; sizes[i] = v; } catch { v = 0; } }
                tot += v;
            }
            string peso = n == dirs ? "" : "  ·  " + SizeUi.Fmt(tot) + (dirs > 0 ? " (sin contar " + dirs + (dirs == 1 ? " carpeta)" : " carpetas)") : "");
            selLbl.Text = n + (n == 1 ? " seleccionado" : " seleccionados") + peso;
            bDel.Text = "🗑  Eliminar" + (n > 1 ? " (" + n + ")" : "");
            bDel.Left = selLbl.Right + Sc(18); bCopyP.Left = bDel.Right + Sc(8); bNoSel.Left = bCopyP.Right + Sc(8);
            bDel.Top = bCopyP.Top = bNoSel.Top = Sc(5);
            selBar.Width = bNoSel.Right + Sc(12); PlaceSelBar();
        }
        void PlaceSelBar() { selBar.Location = new Point(Sc(12), Math.Max(0, lv.ClientSize.Height - selBar.Height - Sc(12))); selBar.BringToFront(); }

        // Elementos (archivos y carpetas, no encabezados ni relleno) que toca un recuadro de seleccion, en coordenadas del control.
        // Solo se miran las filas que cubre el recuadro (las filas de miniaturas miden lo mismo), no toda la lista.
        List<int> MarqueeHits(Rectangle rect)
        {
            var r = new List<int>(); int n = lv.VirtualListSize; if (n == 0) return r;
            int cols = thumbs ? Math.Max(1, ColsInRow()) : 1;
            int t0 = lv.GetItemRect(0).Top; int rowH = n > cols ? lv.GetItemRect(cols).Top - t0 : lv.GetItemRect(0).Height;
            if (rowH <= 0) return r;
            int first = Math.Max(0, (rect.Top - t0) / rowH), last = Math.Min((n - 1) / cols, Math.Max(0, (rect.Bottom - t0) / rowH));
            for (int row = first; row <= last; row++)
                for (int c = 0; c < cols; c++)
                {
                    int i = row * cols + c; if (i >= n) break;
                    if (i >= hits.Count || hits[i] < 0) continue;
                    if (lv.GetItemRect(i).IntersectsWith(rect)) r.Add(i);
                }
            return r;
        }

        // Archivos y carpetas seleccionados (los encabezados de grupo y el relleno no cuentan)
        List<int> SelItems()
        {
            var r = new List<int>();
            foreach (int s in lv.SelectedIndices) { int h = s < hits.Count ? hits[s] : Pad; if (h >= 0) r.Add(h); }
            return r;
        }

        // Papelera de reciclaje por defecto (se puede recuperar); permanente solo con Shift + Supr o el menu
        void DeleteSel(bool permanent)
        {
            var items = SelItems(); if (items.Count == 0) { st.Text = "Selecciona uno o más archivos o carpetas para eliminar."; return; }
            int nd = items.Count(i => ix.IsDir[i]);
            string what = items.Count == 1 ? "«" + ix.Name[items[0]] + "»" : items.Count + " elementos" + (nd > 0 ? " (" + nd + " carpeta" + (nd == 1 ? "" : "s") + " con todo su contenido)" : "");
            string msg = permanent ? "Se eliminará PERMANENTEMENTE " + what + ".\nNo se podrá recuperar. ¿Continuar?" : "Se enviará " + what + " a la Papelera de reciclaje. ¿Continuar?";
            if (GigaBox.Show(this, msg, "Eliminar", MessageBoxButtons.YesNo, permanent ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var opt = permanent ? Microsoft.VisualBasic.FileIO.RecycleOption.DeletePermanently : Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin;
            int ok = 0, fail = 0; string firstErr = null;
            foreach (int i in items)
            {
                string p = ix.PathOf(i);
                try
                {
                    if (ix.IsDir[i] && Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, opt);
                    else if (!ix.IsDir[i] && File.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, opt);
                    removed.Add(i); ok++;                                  // (si ya no existia, tambien deja de salir en la lista)
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    fail++;
                    if (firstErr == null)
                    {
                        firstErr = ex.Message;
                        var who = Lockers.Who(p);                       // dice quien lo tiene abierto
                        if (who.Count > 0) firstErr += " Lo tiene abierto: " + string.Join(", ", who.Take(3).ToArray()) + ".";
                    }
                }
            }
            baseRes = baseRes.Where(i => !removed.Contains(i)).ToList(); stat.Clear();
            lv.SelectedIndices.Clear();
            if (groupedShown) RebuildRows(); else { hits = baseRes; lv.VirtualListSize = hits.Count; lv.Invalidate(); }
            ClearPreview();
            st.Text = ok + " eliminado" + (ok == 1 ? "" : "s") + (permanent ? " para siempre" : " (a la Papelera)") + (fail > 0 ? "  ·  " + fail + " no se pudieron eliminar: " + firstErr : "");
        }

        // Quita de la lista los elementos que ya no existen en su sitio (por ejemplo, tras moverlos arrastrándolos al Explorador)
        void PruneMissing(List<int> items)
        {
            int n = 0;
            foreach (int i in items) { string p = ix.PathOf(i); if (!File.Exists(p) && !Directory.Exists(p)) { removed.Add(i); n++; } }
            if (n == 0) return;
            baseRes = baseRes.Where(i => !removed.Contains(i)).ToList(); stat.Clear();
            lv.SelectedIndices.Clear();
            if (groupedShown) RebuildRows(); else { hits = baseRes; lv.VirtualListSize = hits.Count; lv.Invalidate(); }
            ClearPreview(); st.Text = n + " elemento" + (n == 1 ? "" : "s") + " movido" + (n == 1 ? "" : "s") + " (ya no salen en la lista).";
        }

        // Copiar / Cortar los archivos y carpetas seleccionados AL PORTAPAPELES DE WINDOWS (como en el Explorador): luego se pega con
        // Ctrl+V en cualquier carpeta. «Cortar» solo marca el efecto «mover»: Windows mueve los archivos al pegar, no antes.
        void CopyCut(bool cut)
        {
            var paths = SelItems().Select(i => ix.PathOf(i)).Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (paths.Count == 0) { st.Text = "Selecciona uno o más archivos o carpetas para " + (cut ? "cortar." : "copiar."); return; }
            try
            {
                var files = new System.Collections.Specialized.StringCollection(); files.AddRange(paths.ToArray());
                var data = new DataObject(); data.SetFileDropList(files);
                data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));      // 1 = copiar, 2 = mover
                Clipboard.SetDataObject(data, true);
                string pl = paths.Count == 1 ? "" : "s";
                st.Text = paths.Count + " elemento" + pl + " " + (cut ? "cortado" : "copiado") + pl + ": pégalo en el Explorador con Ctrl+V.";
            }
            catch (Exception ex) { st.Text = "No se pudo usar el portapapeles: " + ex.Message; }
        }

        int SelIdx() { if (lv.SelectedIndices.Count == 0) return -1; int h = hits[lv.SelectedIndices[0]]; return h < 0 ? -1 : h; }      // -1 también en encabezados y relleno
        string SelPath()
        {
            if (lv.SelectedIndices.Count == 0) return null;
            int h = hits[lv.SelectedIndices[0]];
            if (h == Pad) return null;
            if (h < 0) { int p = -h - 2; return p >= 0 ? ix.PathOf(p) : null; }        // encabezado: abre / muestra la carpeta
            return ix.PathOf(h);
        }
        void OpenSel(bool inExplorer)
        {
            string p = SelPath(); if (p == null) return;
            try
            {
                if (inExplorer) Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
            }
            catch (Exception ex) { st.Text = "No se pudo abrir: " + ex.Message; }
        }

        // ---------------------------------------------------- vista previa
        static readonly string[] ImgExt = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".ico", ".tif", ".tiff" };
        static readonly string[] TxtExt = { ".txt", ".log", ".ini", ".cfg", ".conf", ".json", ".xml", ".csv", ".md", ".bat", ".cmd", ".ps1", ".py", ".js", ".cs", ".html", ".htm", ".css", ".sql", ".yml", ".yaml", ".reg", ".inf", ".vbs", ".c", ".h", ".cpp", ".java", ".php", ".tsv", ".lnk.txt" };

        void ClearPreview()
        {
            shell.Unload(); pic.Visible = false; txt.Visible = false; pvMsg.Visible = true; pvMsg.Text = "Selecciona un archivo para ver su vista previa"; info.Text = "";
            if (pic.Image != null) { var o = pic.Image; pic.Image = null; o.Dispose(); }
        }

        void ShowPreview()
        {
            int i = SelIdx(); if (i < 0) { ClearPreview(); return; }
            string p = ix.PathOf(i); ClearPreview();
            try
            {
                if (ix.IsDir[i])
                {
                    info.Text = ix.Name[i] + "\n" + p; pvMsg.Text = "Carpeta"; return;
                }
                var fi = new FileInfo(p);
                info.Text = fi.Name + "\n" + p + "\n" + Fmt(fi.Length) + "  ·  modificado " + fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm");
                string ext = fi.Extension.ToLowerInvariant();
                if (Array.IndexOf(ImgExt, ext) >= 0 && fi.Length < 80L * 1048576)
                {
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var im = Image.FromStream(fs, false, false)) pic.Image = new Bitmap(im);
                    info.Text += "\n" + pic.Image.Width + " × " + pic.Image.Height + " px";
                    pvMsg.Visible = false; pic.Visible = true; return;
                }
                if (Array.IndexOf(TxtExt, ext) >= 0 && fi.Length < 8L * 1048576)
                {
                    byte[] buf = new byte[Math.Min(fi.Length, 160 * 1024)];
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { int n = fs.Read(buf, 0, buf.Length); Array.Resize(ref buf, n); }
                    if (Array.IndexOf(buf, (byte)0) < 0)
                    {
                        txt.Text = Encoding.UTF8.GetString(buf).Replace("\r\n", "\n").Replace("\n", "\r\n"); pvMsg.Visible = false; txt.Visible = true;
                        if (fi.Length > buf.Length) info.Text += "\n(se muestran los primeros " + buf.Length / 1024 + " KB)"; return;
                    }
                }
                if (ShellPreview.Supports(ext))
                {
                    pvMsg.Text = "Cargando vista previa…"; pvMsg.Refresh();
                    if (shell.Show(p)) { pvMsg.Visible = false; return; }
                }
                if (DesignThumb.Is(ext))
                {
                    var d = DesignThumb.Read(p);
                    if (d != null)
                    {
                        pic.Image = d; info.Text += "\nimagen de muestra guardada en el archivo · " + d.Width + " × " + d.Height + " px";
                        pvMsg.Visible = false; pic.Visible = true; return;
                    }
                }
                pvMsg.Text = "Sin vista previa para este tipo de archivo";
            }
            catch (Exception ex) { pvMsg.Text = "No se pudo mostrar: " + ex.Message; }
        }
    }
}
