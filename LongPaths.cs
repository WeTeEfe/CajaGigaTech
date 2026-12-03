using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CajaGigaTech
{
    // ============================================================ COPIAR / MOVER / RENOMBRAR / BORRAR CON RUTAS LARGAS
    // El Explorador y sus cuadros de copia no pasan de 260 caracteres («el nombre es demasiado largo»). Aquí todo se hace con
    // rutas «\\?\», que Windows acepta hasta ~32 000 caracteres sin depender del ajuste LongPathsEnabled: sirve en cualquier PC.
    static class LongOps
    {
        public const int Limit = 259;
        public static string X(string p) { p = p.TrimEnd('\\'); if (p.Length == 2 && p[1] == ':') p += "\\"; return p.StartsWith(@"\\?\") ? p : p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p; }
        public static string D(string p) { return p.StartsWith(@"\\?\UNC\") ? @"\\" + p.Substring(8) : p.StartsWith(@"\\?\") ? p.Substring(4) : p; }
        static bool IsDir(string p) { return Directory.Exists(X(p)); }
        public static bool Exists(string p) { return File.Exists(X(p)) || Directory.Exists(X(p)); }

        // ¿Alguna ruta (de origen o de destino) pasa del límite? Se corta en cuanto encuentra una.
        public static bool NeedsLong(IEnumerable<string> sources, string destDir)
        {
            foreach (var s in sources)
            {
                string src = D(s).TrimEnd('\\'), parent = Path.GetDirectoryName(src) ?? src;
                int grow = destDir == null ? 0 : Math.Max(0, destDir.TrimEnd('\\').Length - parent.TrimEnd('\\').Length);
                if (src.Length + grow > Limit) return true;
                if (!IsDir(src)) continue;
                var st = new Stack<string>(); st.Push(X(src));
                while (st.Count > 0)
                {
                    string[] items; try { items = Directory.GetFileSystemEntries(st.Pop()); } catch { continue; }
                    foreach (var it in items)
                    {
                        if (D(it).Length + grow > Limit) return true;
                        if (Directory.Exists(it) && (SafeAttr(it) & FileAttributes.ReparsePoint) == 0) st.Push(it);
                    }
                }
            }
            return false;
        }
        static FileAttributes SafeAttr(string p) { try { return File.GetAttributes(p); } catch { return 0; } }

        // Tamaño total y cantidad de archivos (para la barra de progreso)
        public static void Measure(string p, ref long bytes, ref int files)
        {
            string x = X(p);
            if (File.Exists(x)) { try { bytes += new FileInfo(x).Length; } catch { } files++; return; }
            var st = new Stack<string>(); st.Push(x);
            while (st.Count > 0)
            {
                string d = st.Pop();
                try { foreach (var f in Directory.GetFiles(d)) { try { bytes += new FileInfo(f).Length; } catch { } files++; } } catch { }
                try { foreach (var sd in Directory.GetDirectories(d)) if ((SafeAttr(sd) & FileAttributes.ReparsePoint) == 0) st.Push(sd); } catch { }
            }
        }

        public class Job
        {
            public long Total, Done; public int Files, FilesDone; public string Current = ""; public volatile bool Cancel;
            public List<string> Errors = new List<string>();
            public void Err(string path, Exception ex) { lock (Errors) Errors.Add(D(path) + ": " + ex.Message); }
        }

        static void CopyFile(string src, string dst, Job j)
        {
            if (j.Cancel) return;
            j.Current = D(src);
            try
            {
                if (File.Exists(dst)) File.SetAttributes(dst, FileAttributes.Normal);
                File.Copy(src, dst, true);
                File.SetAttributes(dst, File.GetAttributes(src));
            }
            catch (Exception ex) { j.Err(src, ex); }
            try { j.Done += new FileInfo(src).Length; } catch { }
            j.FilesDone++;
        }
        static void CopyTree(string src, string dst, Job j)
        {
            if (j.Cancel) return;
            if (File.Exists(src)) { CopyFile(src, dst, j); return; }
            try { Directory.CreateDirectory(dst); } catch (Exception ex) { j.Err(dst, ex); return; }
            string[] files = new string[0], dirs = new string[0];
            try { files = Directory.GetFiles(src); dirs = Directory.GetDirectories(src); } catch (Exception ex) { j.Err(src, ex); }
            foreach (var f in files) { if (j.Cancel) return; CopyFile(f, Path.Combine(dst, Path.GetFileName(f)), j); }
            foreach (var d in dirs) { if (j.Cancel) return; if ((SafeAttr(d) & FileAttributes.ReparsePoint) == 0) CopyTree(d, Path.Combine(dst, Path.GetFileName(d)), j); }
        }
        public static void DeleteTree(string p, Job j)
        {
            string x = X(p);
            if (File.Exists(x))
            {
                j.Current = D(x);
                try { File.SetAttributes(x, FileAttributes.Normal); File.Delete(x); } catch (Exception ex) { j.Err(x, ex); }
                j.FilesDone++; return;
            }
            if (!Directory.Exists(x)) return;
            try
            {
                foreach (var f in Directory.GetFiles(x)) { if (j.Cancel) return; DeleteTree(f, j); }
                foreach (var d in Directory.GetDirectories(x))
                {
                    if (j.Cancel) return;
                    if ((SafeAttr(d) & FileAttributes.ReparsePoint) != 0) { try { Directory.Delete(d); } catch (Exception ex) { j.Err(d, ex); } }     // enlace: se quita el enlace, no lo que apunta
                    else DeleteTree(d, j);
                }
                File.SetAttributes(x, FileAttributes.Directory); Directory.Delete(x);
            }
            catch (Exception ex) { j.Err(x, ex); }
        }

        // Copia o mueve un elemento a la carpeta destino. «target» ya resuelto (con el nombre final).
        public static void CopyMove(string src, string target, bool move, Job j)
        {
            string xs = X(src), xt = X(target);
            if (move && string.Equals(Path.GetPathRoot(D(xs)), Path.GetPathRoot(D(xt)), StringComparison.OrdinalIgnoreCase))
            {
                // mismo disco: se mueve de una vez (instantáneo, sin copiar)
                j.Current = D(xs);
                try { if (Directory.Exists(xs)) Directory.Move(xs, xt); else File.Move(xs, xt); long b = 0; int f = 0; Measure(xt, ref b, ref f); j.Done += b; j.FilesDone += f; return; }
                catch (Exception ex) { j.Err(xs, ex); return; }
            }
            CopyTree(xs, xt, j);
            if (move && !j.Cancel && j.Errors.Count == 0) DeleteTree(xs, j);       // solo se borra el origen si todo se copió bien
        }

        // Nombre libre en el destino: «nombre (2).ext»
        public static string FreeName(string dir, string name, bool isDir)
        {
            string t = Path.Combine(dir, name);
            for (int i = 2; Exists(t); i++)
                t = Path.Combine(dir, isDir ? name + " (" + i + ")" : Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
            return t;
        }

        // ---------------------------------------------------------------- acciones del clic derecho
        public static void CopyMoveUI(string[] paths, string dest, bool move)
        {
            var items = new List<KeyValuePair<string, string>>();
            foreach (var p in paths)
            {
                string src = D(p).TrimEnd('\\'), name = Path.GetFileName(src), target = Path.Combine(dest, name);
                if (string.Equals(src, target, StringComparison.OrdinalIgnoreCase)) { if (move) continue; target = FreeName(dest, name, IsDir(src)); }
                else if (Exists(target))
                {
                    var r = GigaBox.Show("Ya existe «" + name + "» en la carpeta de destino.\n\nSí = reemplazarlo\nNo = guardar con otro nombre\nCancelar = no " + (move ? "mover" : "copiar") + " este elemento",
                                            (move ? "Mover" : "Copiar") + " · GigaTech", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) continue;
                    if (r == DialogResult.No) target = FreeName(dest, name, IsDir(src));
                    else { var jd = new Job(); DeleteTree(target, jd); if (jd.Errors.Count > 0) { GigaBox.Show("No se pudo reemplazar:\n" + jd.Errors[0], "GigaTech"); continue; } }
                }
                items.Add(new KeyValuePair<string, string>(src, target));
            }
            if (items.Count == 0) return;
            Run((move ? "Moviendo" : "Copiando") + " a " + dest, true, delegate (Job j)
            {
                foreach (var it in items) { long b = 0; int f = 0; Measure(it.Key, ref b, ref f); j.Total += b; j.Files += f; }
                foreach (var it in items) { if (j.Cancel) break; CopyMove(it.Key, it.Value, move, j); }
            }, (move ? "Movidos " : "Copiados ") + items.Count + (items.Count == 1 ? " elemento" : " elementos") + " a " + dest);
        }

        public static void DeleteUI(string[] paths)
        {
            var list = paths.Select(p => D(p).TrimEnd('\\')).Where(Exists).ToList();
            if (list.Count == 0) return;
            if (GigaBox.Show("Se borrará DEFINITIVAMENTE (sin pasar por la Papelera, que tampoco admite rutas largas):\n\n" +
                                string.Join("\n", list.Take(8).Select(p => "  • " + Path.GetFileName(p)).ToArray()) + (list.Count > 8 ? "\n  … y " + (list.Count - 8) + " más" : "") +
                                "\n\n¿Continuar?", "Borrar · GigaTech", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Run("Borrando", false, delegate (Job j)
            {
                foreach (var p in list) { long b = 0; int f = 0; Measure(p, ref b, ref f); j.Files += f; }
                foreach (var p in list) { if (j.Cancel) break; DeleteTree(p, j); }
            }, "Borrados " + list.Count + (list.Count == 1 ? " elemento" : " elementos"));
        }

        public static void RenameUI(string path)
        {
            string src = D(path).TrimEnd('\\'), dir = Path.GetDirectoryName(src), old = Path.GetFileName(src);
            if (!Exists(src)) return;
            string name = Microsoft.VisualBasic.Interaction.InputBox("Nuevo nombre para:\n" + old + "\n\n(Acortar el nombre de una carpeta arregla las rutas largas de todo lo que tiene dentro.)", "Renombrar · GigaTech", old);
            name = (name ?? "").Trim();
            if (name.Length == 0 || name == old) return;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { GigaBox.Show("El nombre tiene caracteres no permitidos:  \\ / : * ? \" < > |", "GigaTech"); return; }
            string target = Path.Combine(dir, name);
            if (Exists(target) && !string.Equals(target, src, StringComparison.OrdinalIgnoreCase)) { GigaBox.Show("Ya existe «" + name + "» en esa carpeta.", "GigaTech"); return; }
            try
            {
                if (IsDir(src))
                {
                    if (string.Equals(name, old, StringComparison.OrdinalIgnoreCase)) { string tmp = X(src) + ".gt_tmp"; Directory.Move(X(src), tmp); Directory.Move(tmp, X(target)); }   // solo cambian mayúsculas
                    else Directory.Move(X(src), X(target));
                }
                else File.Move(X(src), X(target));
            }
            catch (Exception ex) { GigaBox.Show("No se pudo renombrar:\n" + ex.Message, "GigaTech"); }
        }

        // Ventana de progreso con Cancelar; al terminar muestra el resumen y los errores
        static void Run(string title, bool bytes, Action<Job> work, string doneText)
        {
            var j = new Job(); var f = new LongOpForm(title, j, bytes);
            var th = new Thread(delegate () { try { work(j); } catch (Exception ex) { j.Err("", ex); } f.Finish(); }) { IsBackground = true };
            f.Shown += delegate { th.Start(); };
            Application.Run(f);
            string msg = j.Cancel ? "Cancelado." : doneText + ".";
            if (j.Errors.Count > 0) msg += "\n\nCon " + j.Errors.Count + " problemas:\n" + string.Join("\n", j.Errors.Take(6).ToArray()) + (j.Errors.Count > 6 ? "\n…" : "");
            GigaBox.Show(msg, "GigaTech", MessageBoxButtons.OK, j.Errors.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
    }

    class LongOpForm : Form
    {
        LongOps.Job j; bool bytes; PBar bar; Label cur; System.Windows.Forms.Timer t; volatile bool finished;
        float k; int Sc(int v) { return (int)Math.Round(v * k); }

        public LongOpForm(string title, LongOps.Job job, bool showBytes)
        {
            j = job; bytes = showBytes; k = DeviceDpi / 96f;
            Text = title + " · GigaTech"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = true;
            ClientSize = new Size(Sc(620), Sc(200)); BackColor = Brand.Bg; Font = Brand.Body(9f); ShowInTaskbar = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var head = new Label { Text = title, Font = Brand.Sub(11f), ForeColor = Brand.Dark, AutoSize = false, AutoEllipsis = true, Location = new Point(Sc(16), Sc(12)), Size = new Size(Sc(588), Sc(24)) };
            bar = new PBar(Sc) { Dock = DockStyle.None, Location = new Point(Sc(4), Sc(40)), Size = new Size(Sc(612), Sc(64)) }; bar.Active = true;
            cur = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Brand.Muted, Font = Brand.Body(8f), Location = new Point(Sc(16), Sc(112)), Size = new Size(Sc(588), Sc(34)) };
            var bCancel = new Button { Text = "Cancelar", Size = new Size(Sc(110), Sc(30)), Location = new Point(Sc(494), Sc(158)) }; Brand.StyleButton(bCancel, false);
            bCancel.Click += delegate { j.Cancel = true; bCancel.Enabled = false; bCancel.Text = "Cancelando…"; };
            Controls.AddRange(new Control[] { head, bar, cur, bCancel });
            FormClosing += delegate (object s, FormClosingEventArgs e) { if (!finished) { j.Cancel = true; e.Cancel = true; } };
            t = new System.Windows.Forms.Timer { Interval = 150 };
            t.Tick += delegate
            {
                int pct = bytes ? (j.Total > 0 ? (int)Math.Min(100, j.Done * 100 / j.Total) : -1) : (j.Files > 0 ? Math.Min(100, j.FilesDone * 100 / j.Files) : -1);
                bar.Set(pct, j.FilesDone + " de " + j.Files + " archivos", bytes ? Sys.Fmt(j.Done) + " de " + Sys.Fmt(j.Total) : "");
                cur.Text = j.Current;
            };
            t.Start();
        }
        public void Finish() { finished = true; try { BeginInvoke((MethodInvoker)delegate { t.Stop(); Close(); }); } catch { } }
    }
}
