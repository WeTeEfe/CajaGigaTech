using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // Copia de D:\Proyectos\Compartido\GigaBox-WinForms.cs: se edita allí y se reparte con «python sincronizar.py --aplicar».
    // Cuadro de mensaje con el estilo GigaTech (el de GigaWalls), nunca el MessageBox gris de Windows: fondo oscuro,
    // logo a la izquierda, título grande, chip de versión, explicación en gris y botones redondeados con el principal
    // a la derecha en el color de la app (rojo si es destructivo) y barra de título oscura.
    // GigaBox.Show(...) tiene la misma firma y el mismo resultado que MessageBox.Show(...): se cambia uno por otro.
    static class GigaBox
    {
        // >>> Propio de esta app: colores, marca y logo (sincronizar.py no toca lo que va entre estas dos marcas)
        internal static readonly Color Fondo = Color.FromArgb(20, 24, 36);
        internal static readonly Color Verde = Brand.Green;                    // acento: los de Brand.cs
        internal static readonly Color Lima = Brand.Lima;                      // acento claro (versiones en Novedades)
        internal static readonly Color Placa = Color.FromArgb(236, 240, 237);   // fondo del logo
        internal static readonly Color FondoLista = Color.FromArgb(27, 32, 47); // fondo de la lista de Novedades
        internal const string Marca = "GigaTech";                              // «Programa · GigaTech» y Software\GigaTech en el registro

        // El logo: el de Brand.cs
        static Image Logo() { return Brand.Logo("logo_icono.png"); }
        // <<< Fin de lo propio

        static readonly Color Texto = Color.FromArgb(230, 232, 240);
        static readonly Color Gris = Color.FromArgb(138, 144, 166);
        static readonly Color Rojo = Color.FromArgb(217, 69, 95);

        // ---------- misma firma que MessageBox.Show ----------
        public static DialogResult Show(string text) { return Show(null, text, "", MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(string text, string caption) { return Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons b) { return Show(null, text, caption, b, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons b, MessageBoxIcon i) { return Show(null, text, caption, b, i, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons b, MessageBoxIcon i, MessageBoxDefaultButton d) { return Show(null, text, caption, b, i, d); }
        public static DialogResult Show(IWin32Window owner, string text) { return Show(owner, text, "", MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(IWin32Window owner, string text, string caption) { return Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons b) { return Show(owner, text, caption, b, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }
        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons b, MessageBoxIcon i) { return Show(owner, text, caption, b, i, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons b, MessageBoxIcon i, MessageBoxDefaultButton d)
        {
            string[] textos; DialogResult[] resultados;
            switch (b)
            {
                case MessageBoxButtons.OKCancel: textos = new[] { "Aceptar", "Cancelar" }; resultados = new[] { DialogResult.OK, DialogResult.Cancel }; break;
                case MessageBoxButtons.YesNo: textos = new[] { "Sí", "No" }; resultados = new[] { DialogResult.Yes, DialogResult.No }; break;
                case MessageBoxButtons.YesNoCancel: textos = new[] { "Sí", "No", "Cancelar" }; resultados = new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel }; break;
                case MessageBoxButtons.RetryCancel: textos = new[] { "Reintentar", "Cancelar" }; resultados = new[] { DialogResult.Retry, DialogResult.Cancel }; break;
                case MessageBoxButtons.AbortRetryIgnore: textos = new[] { "Anular", "Reintentar", "Omitir" }; resultados = new[] { DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore }; break;
                default: textos = new[] { "Aceptar" }; resultados = new[] { DialogResult.OK }; break;
            }
            // El título grande es la primera frase del texto; el resto va en gris debajo.
            string titulo, detalle;
            text = (text ?? "").Replace("\r\n", "\n").Trim();
            int corte = text.IndexOf("\n\n");
            if (corte > 0 && corte <= 140) { titulo = text.Substring(0, corte).Trim(); detalle = text.Substring(corte + 2).Trim(); }
            else if (text.Length <= 90 && text.IndexOf('\n') < 0) { titulo = text; detalle = ""; }
            else { titulo = string.IsNullOrEmpty(caption) ? Cambios.Nombre : caption; detalle = text; }

            bool destructivo = (i == MessageBoxIcon.Warning && b != MessageBoxButtons.OK) || i == MessageBoxIcon.Error;
            int porDefecto = d == MessageBoxDefaultButton.Button2 ? 1 : d == MessageBoxDefaultButton.Button3 ? 2 : 0;
            if (porDefecto >= textos.Length) porDefecto = 0;
            // Esc / la X: «No» o «Cancelar» si los hay; si solo está «Aceptar», Aceptar.
            int cancelar = Array.IndexOf(resultados, DialogResult.Cancel);
            if (cancelar < 0) cancelar = Array.IndexOf(resultados, DialogResult.No);
            if (cancelar < 0) cancelar = textos.Length - 1;

            int elegido = Caja(owner, string.IsNullOrEmpty(caption) ? Cambios.Nombre + " · " + Marca : caption,
                               titulo, detalle, null, textos, porDefecto, cancelar, destructivo, null);
            return resultados[elegido];
        }

        // ---------- el cuadro ----------
        // Devuelve el índice del botón elegido. textos[0] es el principal (va a la derecha, relleno).
        public static int Caja(IWin32Window owner, string caption, string titulo, string detalle, string chip,
                               string[] textos, int porDefecto, int cancelar, bool destructivo, Control extra)
        {
            using (var f = new CajaForm(caption, titulo, detalle, chip, textos, porDefecto, cancelar, destructivo, extra))
            {
                if (owner == null) { f.StartPosition = FormStartPosition.CenterScreen; f.ShowInTaskbar = true; f.ShowDialog(); }
                else f.ShowDialog(owner);
                return f.Elegido;
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int atributo, ref int valor, int tamano);

        public static void BarraOscura(IntPtr hwnd)
        {
            try
            {
                int si = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref si, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref si, 4);
            }
            catch { }
        }

        static GraphicsPath Redondeado(RectangleF r, float radio)
        {
            var p = new GraphicsPath();
            float d = radio * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        sealed class CajaForm : Form
        {
            public int Elegido;
            readonly int cancelar, porDefecto;
            readonly List<Boton> botones = new List<Boton>();

            public CajaForm(string caption, string titulo, string detalle, string chip, string[] textos, int porDefecto,
                            int cancelar, bool destructivo, Control extra)
            {
                this.cancelar = cancelar; this.porDefecto = porDefecto; Elegido = cancelar;
                Text = caption;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; TopMost = true;
                StartPosition = FormStartPosition.CenterParent;
                BackColor = Fondo; ForeColor = Texto; KeyPreview = true;
                AutoScaleMode = AutoScaleMode.None;
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                float k; using (var g = CreateGraphics()) k = g.DpiX / 96f;
                Func<int, int> s = delegate (int v) { return (int)Math.Round(v * k); };

                // Si los botones no caben en el ancho normal, el cuadro se ensancha.
                var fuenteBoton = new Font("Segoe UI", 10f);
                int pad = s(28), anchoBotones = 0;
                foreach (string t in textos) anchoBotones += Math.Max(s(96), TextRenderer.MeasureText(t, fuenteBoton).Width + s(44)) + s(10);
                int ancho = Math.Max(s(560), anchoBotones - s(10) + 2 * pad), xTexto = pad + s(64) + s(18), anchoTexto = ancho - xTexto - pad;
                var logo = new PictureBox { Location = new Point(pad, s(26)), Size = new Size(s(64), s(64)), BackColor = Color.Transparent };
                Image img = Logo();
                logo.Paint += delegate (object o, PaintEventArgs e)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using (var placa = Redondeado(new RectangleF(0, 0, logo.Width - 1, logo.Height - 1), s(14)))
                    using (var b = new SolidBrush(Placa)) e.Graphics.FillPath(b, placa);
                    if (img != null) e.Graphics.DrawImage(img, new Rectangle(s(9), s(9), logo.Width - s(18), logo.Height - s(18)));
                };
                Controls.Add(logo);

                int y = s(24);
                var lblTitulo = new Label { Text = titulo, AutoSize = true, MaximumSize = new Size(anchoTexto, 0), ForeColor = Color.White,
                                            Font = new Font("Segoe UI", 14f, FontStyle.Bold), Location = new Point(xTexto - s(3), y) };
                Controls.Add(lblTitulo);
                y = lblTitulo.Bottom + s(8);
                if (!string.IsNullOrEmpty(chip))
                {
                    var color = destructivo ? Rojo : Verde;
                    var fuenteChip = new Font("Segoe UI", 9f, FontStyle.Bold);
                    Size t = TextRenderer.MeasureText(chip, fuenteChip);
                    var lblChip = new Panel { Location = new Point(xTexto, y), Size = new Size(t.Width + s(22), s(24)), BackColor = Fondo };
                    lblChip.Paint += delegate (object o, PaintEventArgs e)
                    {
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var p = Redondeado(new RectangleF(0.5f, 0.5f, lblChip.Width - 2, lblChip.Height - 2), lblChip.Height / 2f - 1))
                        using (var relleno = new SolidBrush(Mezcla(Fondo, color, .18f)))
                        using (var borde = new Pen(Mezcla(Fondo, color, .5f)))
                        { e.Graphics.FillPath(relleno, p); e.Graphics.DrawPath(borde, p); }
                        TextRenderer.DrawText(e.Graphics, chip, fuenteChip, new Rectangle(0, 0, lblChip.Width, lblChip.Height),
                                              Mezcla(color, Color.White, .55f), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    };
                    Controls.Add(lblChip);
                    y = lblChip.Bottom + s(8);
                }
                if (!string.IsNullOrEmpty(detalle))
                {
                    var lblDetalle = new Label { Text = detalle, AutoSize = true, MaximumSize = new Size(anchoTexto, 0), ForeColor = Gris,
                                                 Font = new Font("Segoe UI", 10f), Location = new Point(xTexto - s(3), y) };
                    Controls.Add(lblDetalle);
                    y = lblDetalle.Bottom;
                }
                if (extra != null)
                {
                    extra.Location = new Point(xTexto, y + s(12));
                    extra.Width = anchoTexto;
                    Controls.Add(extra);
                    y = extra.Bottom;
                }
                y = Math.Max(y, s(26) + s(64)) + s(22);

                // Botones: el principal (textos[0]) a la derecha; los demás a su izquierda.
                int x = ancho - pad;
                for (int n = 0; n < textos.Length; n++)
                {
                    int indice = n;
                    var b = new Boton(textos[n], n == 0, n == 0 && destructivo, fuenteBoton, s);
                    b.Size = new Size(Math.Max(s(96), TextRenderer.MeasureText(textos[n], fuenteBoton).Width + s(44)), s(38));
                    x -= b.Width;
                    b.Location = new Point(x, y);
                    x -= s(10);
                    b.Click += delegate { Elegido = indice; DialogResult = DialogResult.OK; Close(); };
                    b.Resaltado = n == porDefecto;
                    botones.Add(b);
                    Controls.Add(b);
                }
                ClientSize = new Size(ancho, y + s(38) + s(22));
            }

            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); BarraOscura(Handle); }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Enter) { Elegido = porDefecto; DialogResult = DialogResult.OK; Close(); }
                else if (e.KeyCode == Keys.Escape) { Elegido = cancelar; DialogResult = DialogResult.Cancel; Close(); }
            }
        }

        static Color Mezcla(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // Botón redondeado dibujado (los de WinForms no redondean). Las ventanas de la app también pueden usarlo
        // (GigaBox.Boton); desactivado (Enabled = false) se ve gris.
        internal sealed class Boton : Control
        {
            readonly bool principal, rojo; readonly Func<int, int> s; bool sobre;
            public bool Resaltado;

            public Boton(string texto, bool principal, bool rojo, Font fuente, Func<int, int> s)
            {
                Text = texto; this.principal = principal; this.rojo = rojo; this.s = s; Font = fuente;
                Cursor = Cursors.Hand; BackColor = Fondo;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                MouseEnter += delegate { sobre = true; Invalidate(); };
                MouseLeave += delegate { sobre = false; Invalidate(); };
            }

            protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color color = rojo ? Rojo : Verde;
                Color relleno = !Enabled ? Color.FromArgb(52, 56, 70) : principal ? color : (sobre ? Color.FromArgb(38, 43, 63) : Color.FromArgb(29, 33, 48));
                Color borde = !Enabled ? relleno : principal ? (sobre ? Color.FromArgb(200, 255, 255, 255) : color)
                                        : (sobre || Resaltado ? Color.FromArgb(58, 65, 96) : Color.FromArgb(44, 50, 73));
                using (var p = Redondeado(new RectangleF(1, 1, Width - 3, Height - 3), s(10)))
                using (var b = new SolidBrush(relleno))
                using (var l = new Pen(borde, principal ? 2f : 1f))
                { e.Graphics.FillPath(b, p); e.Graphics.DrawPath(l, p); }
                using (var f = principal ? new Font(Font, FontStyle.Bold) : new Font(Font, FontStyle.Regular))
                    TextRenderer.DrawText(e.Graphics, Text, f, ClientRectangle, principal ? Color.White : Texto,
                                          TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // Novedades: CHANGELOG.md va dentro del .exe (/resource en compilar.ps1). «Novedades…» en el menú y aviso una vez
    // cuando cambia la versión. Llamar a Cambios.Configurar(nombre, versión, clave) al arrancar.
    static class Cambios
    {
        public static string Nombre = "GigaTech", Version = "1.0.0", Recurso = "CHANGELOG.md", Clave = @"Software\GigaTech";

        public static void Configurar(string nombre, string version, string claveRegistro)
        {
            Nombre = nombre; Version = version; Clave = @"Software\" + GigaBox.Marca + @"\" + claveRegistro;
        }

        sealed class Entrada { public System.Version Numero; public string Fecha = ""; public List<string> Lineas = new List<string>(); }

        static List<Entrada> Leer()
        {
            var lista = new List<Entrada>();
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(Recurso))
                using (var r = new StreamReader(st))
                {
                    Entrada actual = null; string linea;
                    while ((linea = r.ReadLine()) != null)
                    {
                        Match m = Regex.Match(linea.Trim(), @"^##\s+(\d+\.\d+\.\d+)\s*(?:[—–-]\s*(.*))?$");
                        if (m.Success) { actual = new Entrada { Numero = new System.Version(m.Groups[1].Value), Fecha = m.Groups[2].Value.Trim() }; lista.Add(actual); }
                        else if (actual != null && linea.TrimStart().StartsWith("- "))
                            actual.Lineas.Add((linea.Length - linea.TrimStart().Length >= 2 ? "      ◦  " : "•  ") +
                                              linea.TrimStart().Substring(2).Replace("**", "").Replace("`", ""));
                    }
                }
            }
            catch { }
            return lista;
        }

        static RichTextBox Lista(List<Entrada> entradas, int alto)
        {
            var rt = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = GigaBox.FondoLista,
                                       ForeColor = Color.FromArgb(201, 205, 218), Font = new Font("Segoe UI", 9.5f), Height = alto,
                                       ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = false, TabStop = false };
            rt.HandleCreated += delegate
            {
                foreach (var e in entradas)
                {
                    rt.SelectionColor = GigaBox.Lima;
                    rt.SelectionFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);
                    rt.AppendText((rt.TextLength > 0 ? "\n" : "") + e.Numero + (e.Fecha.Length > 0 ? "  ·  " + e.Fecha : "") + "\n");
                    rt.SelectionColor = Color.FromArgb(201, 205, 218);
                    rt.SelectionFont = new Font("Segoe UI", 9.5f);
                    foreach (var l in e.Lineas) rt.AppendText(l + "\n");
                }
                rt.SelectionStart = 0; rt.ScrollToCaret();
            };
            return rt;
        }

        public static void Mostrar(IWin32Window owner)
        {
            var todas = Leer();
            GigaBox.Caja(owner, "Novedades · " + Nombre, "Novedades de " + Nombre,
                         "Lo que cambió en cada versión, la más nueva arriba.", "Versión " + Version,
                         new[] { "Entendido" }, 0, 0, false, Lista(todas, 340));
        }

        // Al abrir el programa: si cambió de versión desde la última vez en esta cuenta, muestra una vez lo nuevo.
        public static void AvisarSiCambio(IWin32Window owner)
        {
            string vista = null;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Clave))
                {
                    vista = k.GetValue("VersionVista") as string;
                    k.SetValue("VersionVista", Version);
                }
            }
            catch { return; }
            System.Version antes;
            if (string.IsNullOrEmpty(vista) || !System.Version.TryParse(vista, out antes)) return;   // primera vez: solo se anota
            var actual = new System.Version(Version);
            if (antes >= actual) return;
            var nuevas = Leer().FindAll(delegate (Entrada e) { return e.Numero > antes && e.Numero <= actual; });
            if (nuevas.Count == 0) return;
            GigaBox.Caja(owner, Nombre + " actualizado", Nombre + " se actualizó",
                         "Esto es lo nuevo:", vista + "  →  " + Version, new[] { "Entendido" }, 0, 0, false,
                         Lista(nuevas, Math.Min(340, 60 + 22 * nuevas.ConvertAll(delegate (Entrada e) { return e.Lineas.Count + 2; }).Sum())));
        }

        static int Sum(this List<int> l) { int t = 0; foreach (int v in l) t += v; return t; }
    }
}
