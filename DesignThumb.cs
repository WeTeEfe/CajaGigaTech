using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CajaGigaTech
{
    // ============================================================ IMAGEN GUARDADA DENTRO DE ARCHIVOS DE DISEÑO
    // CorelDRAW, Illustrator y EPS guardan una imagen de muestra dentro del archivo para que un explorador pueda mostrarla sin
    // el programa. Windows no la ve si Corel / Adobe no están instalados: aquí se lee solo esa imagen, nunca el dibujo.
    // Idea y ubicaciones comprobadas por rustyfiles (design.rs, MIT):
    //   .cdr / .cdrt (X4 en adelante, ZIP): previews/thumbnail.png (todo el dibujo); X5–X7: metadata/thumbnails/thumbnail.bmp;
    //       previews/page1.png es solo la hoja y sale en blanco la mitad de las veces (se salta si está en blanco)
    //   .ai: JPEG en base64 dentro de los metadatos XMP (<xmpGImg:image>), en los primeros KB
    //   .eps: cabecera binaria «DOS EPS» con una imagen TIFF; si no, la misma miniatura XMP
    static class DesignThumb
    {
        public static readonly string[] Exts = { ".cdr", ".cdrt", ".ai", ".eps", ".epsf" };
        const long EntryMax = 48L << 20;                   // lo más que se lee para una imagen
        const int XmpScan = 1 << 20;                       // hasta dónde se busca la miniatura XMP

        public static bool Is(string ext) { return Array.IndexOf(Exts, (ext ?? "").ToLowerInvariant()) >= 0; }

        // La imagen, o null si el archivo no trae una (o no se pudo leer)
        public static Bitmap Read(string path)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = new byte[4]; if (fs.Read(head, 0, 4) < 4) return null; fs.Position = 0;
                    if (ext == ".cdr" || ext == ".cdrt") return head[0] == 'P' && head[1] == 'K' ? FromZip(fs) : null;   // hasta X3 era RIFF: sin imagen que leer
                    if ((ext == ".eps" || ext == ".epsf") && head[0] == 0xC5 && head[1] == 0xD0 && head[2] == 0xD3 && head[3] == 0xC6) return DosEps(fs);
                    if (head[0] == '%' && (head[1] == '!' || (ext == ".ai" && head[1] == 'P'))) return Xmp(ReadUpTo(fs, XmpScan));   // los .ai modernos son PDF y traen la misma miniatura
                    return null;
                }
            }
            catch { return null; }
        }

        static Bitmap FromZip(Stream fs)
        {
            string[] wanted = { "previews/thumbnail.png", "metadata/thumbnails/thumbnail.bmp", "previews/page1.png", "metadata/thumbnails/page1.bmp" };
            using (var z = new ZipArchive(fs, ZipArchiveMode.Read, true))   // solo el directorio del ZIP: el dibujo puede ocupar gigas
                foreach (string w in wanted)
                {
                    ZipArchiveEntry e = null;
                    foreach (var x in z.Entries) if (string.Equals(x.FullName.Replace('\\', '/'), w, StringComparison.OrdinalIgnoreCase)) { e = x; break; }
                    if (e == null || e.Length > EntryMax) continue;
                    var ms = new MemoryStream();
                    using (var s = e.Open()) s.CopyTo(ms);
                    var b = Decode(ms.ToArray()); if (b == null) continue;
                    if (w.Contains("page") && Blank(b)) { b.Dispose(); continue; }
                    return b;
                }
            return null;
        }

        static Bitmap DosEps(Stream fs)
        {
            var h = new byte[30]; if (fs.Read(h, 0, 30) < 30) return null;
            long psAt = BitConverter.ToUInt32(h, 4), psLen = BitConverter.ToUInt32(h, 8), tiffAt = BitConverter.ToUInt32(h, 20), tiffLen = BitConverter.ToUInt32(h, 24);
            if (tiffLen > 0 && tiffLen <= EntryMax && tiffAt + tiffLen <= fs.Length)
            {
                fs.Position = tiffAt; var t = ReadUpTo(fs, (int)tiffLen);
                var b = Decode(t); if (b != null) return b;
            }
            if (psLen > 0 && psAt < fs.Length) { fs.Position = psAt; return Xmp(ReadUpTo(fs, (int)Math.Min(psLen, XmpScan))); }
            return null;
        }

        // La miniatura JPEG que los programas de Adobe ponen en sus metadatos XMP (base64)
        static Bitmap Xmp(byte[] b)
        {
            string s = Encoding.ASCII.GetString(b);
            int a = s.IndexOf("<xmpGImg:image>", StringComparison.Ordinal); if (a < 0) return null;
            a += "<xmpGImg:image>".Length;
            int z = s.IndexOf("</xmpGImg:image>", a, StringComparison.Ordinal); if (z < 0) return null;
            string text = s.Substring(a, z - a).Replace("&#xA;", "").Replace("&#xD;", "");
            var clean = new StringBuilder(text.Length);
            foreach (char c in text) if (char.IsLetterOrDigit(c) || c == '+' || c == '/' || c == '=') clean.Append(c);
            try { return Decode(Convert.FromBase64String(clean.ToString())); } catch { return null; }
        }

        static byte[] ReadUpTo(Stream s, int max)
        {
            var buf = new byte[max]; int n = 0, r;
            while (n < max && (r = s.Read(buf, n, max - n)) > 0) n += r;
            if (n < max) Array.Resize(ref buf, n);
            return buf;
        }

        static Bitmap Decode(byte[] bytes)
        {
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var im = Image.FromStream(ms, false, false))
                {
                    if ((long)im.Width * im.Height > 64L << 20) return null;
                    return new Bitmap(im);
                }
            }
            catch { return null; }
        }

        // Todo blanco o transparente (la hoja vacía): se busca otra imagen
        static bool Blank(Bitmap b)
        {
            int sx = Math.Max(1, b.Width / 32), sy = Math.Max(1, b.Height / 32);
            for (int y = 0; y < b.Height; y += sy)
                for (int x = 0; x < b.Width; x += sx)
                {
                    var c = b.GetPixel(x, y);
                    if (c.A >= 8 && (c.R < 250 || c.G < 250 || c.B < 250)) return false;
                }
            return true;
        }
    }
}
