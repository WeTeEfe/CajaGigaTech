// «Abrir Caja (Windows 7).exe»: lanzador hecho para .NET 2.0/3.5 (viene de fábrica en Windows 7).
// La Caja necesita .NET Framework 4.8; si el equipo no lo tiene, Windows ni siquiera deja arrancarla.
// Este lanzador sí arranca: si falta .NET 4.8 lo instala desde KitCache (junto a la Caja, sin internet)
// con el certificado raíz de Microsoft que les falta a los Windows 7 sin actualizar, y luego abre la Caja.
// Se compila con el csc de .NET 3.5 (compilar.ps1): solo C# 3 y la biblioteca de .NET 2.0.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Lanzador7
{
    delegate int Escala(int v);

    static class Program
    {
        const string NetId = "Microsoft.DotNet.Framework.4.8";     // misma carpeta que usa la Caja (NetFx48.Id en Tools_Kit.cs)
        static string Dir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string caja = Path.Combine(Dir, "CajaGigaTech.exe");
            if (!File.Exists(caja))
            {
                Caja.Mostrar("No encontré la Caja de Herramientas", null,
                    "Este lanzador tiene que estar en la misma carpeta que CajaGigaTech.exe (y la carpeta KitCache).\n\nCarpeta actual:\n" + Dir,
                    new string[] { "Entendido" }, false);
                return;
            }
            if (NetInstalado()) { Abrir(caja, args); return; }

            Version v = Environment.OSVersion.Version;
            if (v.Major < 6 || (v.Major == 6 && v.Minor < 1))
            {
                Caja.Mostrar("Este Windows es demasiado antiguo", "Windows " + v.Major + "." + v.Minor,
                    "La Caja necesita .NET Framework 4.8, que solo se instala en Windows 7 SP1 o más nuevo. En Windows XP o Vista no se puede usar.",
                    new string[] { "Entendido" }, true);
                return;
            }
            if (v.Major == 6 && v.Minor == 1 && string.IsNullOrEmpty(Environment.OSVersion.ServicePack))
            {
                Caja.Mostrar("Falta el Service Pack 1 de Windows 7", "Windows 7 sin SP1",
                    "La Caja necesita .NET Framework 4.8, y este solo se instala en Windows 7 con Service Pack 1.\n\nInstala primero el SP1 (actualización KB976932), reinicia y vuelve a abrir este lanzador.",
                    new string[] { "Entendido" }, true);
                return;
            }
            string inst = BuscarInstalador();
            if (inst == null)
            {
                Caja.Mostrar("No está el instalador de .NET Framework 4.8", "KitCache",
                    "La Caja necesita .NET Framework 4.8 y este equipo no lo tiene. Su instalador debería estar en:\n" + Path.Combine(Path.Combine(Dir, "KitCache"), NetId) +
                    "\n\nEn un PC con Windows 10/11 abre la Caja → «Actualizar caché del Kit», descarga «.NET Framework 4.8» y copia la carpeta KitCache junto a este lanzador.",
                    new string[] { "Entendido" }, false);
                return;
            }
            int r = Caja.Mostrar("La Caja necesita .NET Framework 4.8", "Windows 7  ·  .NET 4.8",
                "Este equipo no lo tiene, por eso Windows no deja abrir la Caja. Lo instalo desde la carpeta KitCache, sin internet.\n\nTarda de 5 a 15 minutos y puede que al final haya que reiniciar.",
                new string[] { "Instalar", "Cancelar" }, false);
            if (r != 0) return;

            int rc = Progreso.Instalar(inst);
            if (rc == 0 && NetInstalado())
            {
                Abrir(caja, args);
                return;
            }
            if (rc == 0 || rc == 3010 || rc == 1641)
            {
                int q = Caja.Mostrar(".NET Framework 4.8 quedó instalado", "Falta reiniciar",
                    "Reinicia el equipo para terminar. Después abre otra vez «Abrir Caja (Windows 7)» y la Caja arrancará directo.",
                    new string[] { "Reiniciar ahora", "Más tarde" }, false);
                if (q == 0) try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
                return;
            }
            string porQue;
            switch (rc)
            {
                case 1602: porQue = "Se canceló la instalación."; break;
                case 5100: porQue = "Al equipo le faltan requisitos (por ejemplo, actualizaciones de Windows 7 o espacio en el disco C:)."; break;
                case 1603: porQue = "Error grave del instalador. Suele pasar si Windows Update está instalando algo a la vez o si al sistema le faltan actualizaciones."; break;
                case -1: porQue = "No se pudo ejecutar el instalador."; break;
                default: porQue = "El instalador terminó con un error."; break;
            }
            Caja.Mostrar("No se pudo instalar .NET Framework 4.8", "código " + rc,
                porQue + "\n\nPrueba reiniciar el equipo y volver a abrir este lanzador. El registro detallado está en la carpeta %TEMP% (archivos «Microsoft .NET Framework 4.8 Setup_….html»).",
                new string[] { "Entendido" }, true);
        }

        // .NET Framework 4.8 o más (4.8.1 también cuenta)
        public static bool NetInstalado()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                    return k != null && Convert.ToInt32(k.GetValue("Release", 0)) >= 528040;
            }
            catch { return false; }
        }

        static string BuscarInstalador()
        {
            try
            {
                string d = Path.Combine(Path.Combine(Dir, "KitCache"), NetId);
                if (!Directory.Exists(d)) return null;
                foreach (string f in Directory.GetFiles(d, "*.exe")) return f;
            }
            catch { }
            return null;
        }

        static void Abrir(string caja, string[] args)
        {
            try
            {
                string a = "";
                foreach (string s in args) a += (a.Length > 0 ? " " : "") + "\"" + s + "\"";
                Process.Start(new ProcessStartInfo(caja, a) { UseShellExecute = true, WorkingDirectory = Dir });
            }
            catch (Exception ex)
            {
                Caja.Mostrar("No se pudo abrir la Caja", null, ex.Message, new string[] { "Entendido" }, true);
            }
        }

        // Certificado raíz «Microsoft Root Certificate Authority 2011»: sin él el instalador de .NET 4.8 falla en Windows 7 sin actualizar
        public static void InstalarCertificado()
        {
            try
            {
                byte[] datos;
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MicRooCerAut2011.cer"))
                {
                    if (s == null) return;
                    datos = new byte[s.Length]; s.Read(datos, 0, datos.Length);
                }
                X509Certificate2 c = new X509Certificate2(datos);
                X509Store st = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
                st.Open(OpenFlags.ReadWrite);
                try { if (st.Certificates.Find(X509FindType.FindByThumbprint, c.Thumbprint, false).Count == 0) st.Add(c); }
                finally { st.Close(); }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- ventana de progreso
    static class Progreso
    {
        public static int Instalar(string instalador)
        {
            int rc = -1;
            Caja.CajaForm f = new Caja.CajaForm("Instalando .NET Framework 4.8…", "Windows 7  ·  .NET 4.8",
                "Puede tardar de 5 a 15 minutos. No apagues el equipo ni cierres esta ventana.", new string[0], false, true);
            f.Shown += delegate
            {
                Thread t = new Thread(delegate ()
                {
                    try
                    {
                        f.Estado("Preparando certificados de Microsoft…");
                        Program.InstalarCertificado();
                        f.Estado("Instalando… (el instalador trabaja en silencio)");
                        Process p = Process.Start(new ProcessStartInfo(instalador, "/q /norestart") { UseShellExecute = false, CreateNoWindow = true });
                        p.WaitForExit();
                        rc = p.ExitCode;
                    }
                    catch { rc = -1; }
                    try { f.BeginInvoke((MethodInvoker)delegate { f.Terminar(); }); } catch { }
                });
                t.IsBackground = true; t.Start();
            };
            f.ShowDialog();
            return rc;
        }
    }

    // ---------------------------------------------------------------- cuadro con el estilo GigaTech (copia de GigaBox de la Caja, para .NET 2.0)
    static class Caja
    {
        static readonly Color Fondo = Color.FromArgb(20, 24, 36);
        static readonly Color Barra = Color.FromArgb(14, 17, 26);
        static readonly Color Texto = Color.FromArgb(230, 232, 240);
        static readonly Color Gris = Color.FromArgb(138, 144, 166);
        static readonly Color Verde = Color.FromArgb(24, 160, 8);
        static readonly Color Lima = Color.FromArgb(122, 199, 10);
        static readonly Color Rojo = Color.FromArgb(217, 69, 95);
        const string Caption = "Caja de Herramientas · GigaTech";

        // Devuelve el índice del botón elegido; textos[0] es el principal (a la derecha). Esc / la X = el último.
        public static int Mostrar(string titulo, string chip, string detalle, string[] textos, bool rojo)
        {
            using (CajaForm f = new CajaForm(titulo, chip, detalle, textos, rojo, false))
            {
                f.ShowDialog();
                return f.Elegido;
            }
        }

        static Image logo;
        static Image Logo()
        {
            if (logo == null)
                try { using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo_icono.png")) if (s != null) logo = new Bitmap(s); }
                catch { }
            return logo;
        }

        static GraphicsPath Redondeado(RectangleF r, float radio)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radio * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Color Mezcla(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // Sin borde de Windows: en Windows 7 la barra de título no se puede oscurecer, así que se dibuja una propia.
        public sealed class CajaForm : Form
        {
            public int Elegido;
            readonly bool progreso; bool terminado;
            Label lblEstado; Panel barraAnim; System.Windows.Forms.Timer anim; int fase; DateTime inicio;
            Point arrastre;

            public CajaForm(string titulo, string chip, string detalle, string[] textos, bool rojo, bool progreso)
            {
                this.progreso = progreso;
                Elegido = textos.Length - 1;
                Text = Caption;
                FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen;
                ShowInTaskbar = true; TopMost = true; KeyPreview = true;
                BackColor = Fondo; ForeColor = Texto; AutoScaleMode = AutoScaleMode.None;
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
                Escala s = delegate (int v) { return (int)Math.Round(v * k); };

                // barra de título propia (se puede arrastrar)
                int alto = s(34);
                Panel tb = new Panel(); tb.BackColor = Barra; tb.Location = new Point(0, 0); tb.Height = alto;
                Label cap = new Label(); cap.Text = Caption; cap.ForeColor = Gris; cap.Font = new Font("Segoe UI", 9f); cap.AutoSize = true; cap.Location = new Point(s(12), s(9)); cap.BackColor = Barra;
                tb.Controls.Add(cap);
                MouseEventHandler down = delegate (object o, MouseEventArgs e) { arrastre = e.Location; if (o == cap) arrastre.Offset(cap.Left, cap.Top); };
                MouseEventHandler move = delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Point p = Cursor.Position; Location = new Point(p.X - arrastre.X, p.Y - arrastre.Y); } };
                tb.MouseDown += down; tb.MouseMove += move; cap.MouseDown += down; cap.MouseMove += move;
                Label x = null;
                if (!progreso)
                {
                    x = new Label(); x.Text = "×"; x.ForeColor = Gris; x.BackColor = Barra; x.Font = new Font("Segoe UI", 10f); x.TextAlign = ContentAlignment.MiddleCenter;
                    x.Size = new Size(s(44), alto); x.Cursor = Cursors.Hand;
                    x.MouseEnter += delegate { x.BackColor = Rojo; x.ForeColor = Color.White; };
                    x.MouseLeave += delegate { x.BackColor = Barra; x.ForeColor = Gris; };
                    x.Click += delegate { Close(); };
                    tb.Controls.Add(x);
                }
                Controls.Add(tb);

                Font fuenteBoton = new Font("Segoe UI", 10f);
                int pad = s(28), anchoBotones = 0;
                foreach (string t in textos) anchoBotones += Math.Max(s(96), TextRenderer.MeasureText(t, fuenteBoton).Width + s(44)) + s(10);
                int ancho = Math.Max(s(560), anchoBotones - s(10) + 2 * pad), xTexto = pad + s(64) + s(18), anchoTexto = ancho - xTexto - pad;
                tb.Width = ancho; if (x != null) x.Location = new Point(ancho - x.Width, 0);

                int top = alto + s(24);
                PictureBox pic = new PictureBox(); pic.Location = new Point(pad, top + s(2)); pic.Size = new Size(s(64), s(64)); pic.BackColor = Fondo;
                pic.Paint += delegate (object o, PaintEventArgs e)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using (GraphicsPath placa = Redondeado(new RectangleF(0, 0, pic.Width - 1, pic.Height - 1), s(14)))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(236, 240, 237))) e.Graphics.FillPath(b, placa);
                    Image img = Logo();
                    if (img != null) e.Graphics.DrawImage(img, new Rectangle(s(9), s(9), pic.Width - s(18), pic.Height - s(18)));
                };
                Controls.Add(pic);

                int y = top;
                Label lt = new Label(); lt.Text = titulo; lt.AutoSize = true; lt.MaximumSize = new Size(anchoTexto, 0); lt.ForeColor = Color.White;
                lt.Font = new Font("Segoe UI", 14f, FontStyle.Bold); lt.Location = new Point(xTexto - s(3), y);
                Controls.Add(lt);
                y = lt.Bottom + s(8);
                if (!string.IsNullOrEmpty(chip))
                {
                    Color color = rojo ? Rojo : Verde;
                    Font fc = new Font("Segoe UI", 9f, FontStyle.Bold);
                    Size tm = TextRenderer.MeasureText(chip, fc);
                    Panel pc = new Panel(); pc.Location = new Point(xTexto, y); pc.Size = new Size(tm.Width + s(22), s(24)); pc.BackColor = Fondo;
                    pc.Paint += delegate (object o, PaintEventArgs e)
                    {
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        using (GraphicsPath p = Redondeado(new RectangleF(0.5f, 0.5f, pc.Width - 2, pc.Height - 2), pc.Height / 2f - 1))
                        using (SolidBrush relleno = new SolidBrush(Mezcla(Fondo, color, .18f)))
                        using (Pen borde = new Pen(Mezcla(Fondo, color, .5f)))
                        { e.Graphics.FillPath(relleno, p); e.Graphics.DrawPath(borde, p); }
                        TextRenderer.DrawText(e.Graphics, chip, fc, new Rectangle(0, 0, pc.Width, pc.Height), Mezcla(color, Color.White, .55f),
                                              TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    };
                    Controls.Add(pc);
                    y = pc.Bottom + s(8);
                }
                if (!string.IsNullOrEmpty(detalle))
                {
                    Label ld = new Label(); ld.Text = detalle; ld.AutoSize = true; ld.MaximumSize = new Size(anchoTexto, 0); ld.ForeColor = Gris;
                    ld.Font = new Font("Segoe UI", 10f); ld.Location = new Point(xTexto - s(3), y);
                    Controls.Add(ld);
                    y = ld.Bottom;
                }
                if (progreso)
                {
                    lblEstado = new Label(); lblEstado.AutoSize = false; lblEstado.Size = new Size(anchoTexto, s(20)); lblEstado.ForeColor = Lima;
                    lblEstado.Font = new Font("Segoe UI", 9.5f); lblEstado.Location = new Point(xTexto - s(3), y + s(14));
                    Controls.Add(lblEstado);
                    barraAnim = new Panel(); barraAnim.Location = new Point(xTexto, lblEstado.Bottom + s(6)); barraAnim.Size = new Size(anchoTexto, s(8)); barraAnim.BackColor = Fondo;
                    typeof(Panel).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(barraAnim, true, null);
                    barraAnim.Paint += delegate (object o, PaintEventArgs e)
                    {
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        float h = barraAnim.Height - 1;
                        using (GraphicsPath p = Redondeado(new RectangleF(0, 0, barraAnim.Width - 1, h), h / 2))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(29, 33, 48))) e.Graphics.FillPath(b, p);
                        float w = barraAnim.Width * 0.28f, pos = (fase % 120) / 120f * (barraAnim.Width + w) - w;
                        RectangleF seg = RectangleF.Intersect(new RectangleF(pos, 0, w, h), new RectangleF(0, 0, barraAnim.Width - 1, h));
                        if (seg.Width > h)
                            using (GraphicsPath p = Redondeado(seg, h / 2))
                            using (SolidBrush b = new SolidBrush(Lima)) e.Graphics.FillPath(b, p);
                    };
                    Controls.Add(barraAnim);
                    y = barraAnim.Bottom;
                    inicio = DateTime.Now;
                    anim = new System.Windows.Forms.Timer(); anim.Interval = 30;
                    anim.Tick += delegate
                    {
                        fase++; barraAnim.Invalidate();
                        if (fase % 33 == 0 && lblEstado.Tag is string)
                        {
                            TimeSpan t = DateTime.Now - inicio;
                            lblEstado.Text = (string)lblEstado.Tag + "   " + (int)t.TotalMinutes + ":" + t.Seconds.ToString("00");
                        }
                    };
                    anim.Start();
                }
                y = Math.Max(y, top + s(66)) + s(22);

                int bx = ancho - pad;
                for (int n = 0; n < textos.Length; n++)
                {
                    int indice = n;
                    Boton b = new Boton(textos[n], n == 0, n == 0 && rojo, fuenteBoton, s);
                    b.Size = new Size(Math.Max(s(96), TextRenderer.MeasureText(textos[n], fuenteBoton).Width + s(44)), s(38));
                    bx -= b.Width; b.Location = new Point(bx, y); bx -= s(10);
                    b.Click += delegate { Elegido = indice; Close(); };
                    Controls.Add(b);
                }
                ClientSize = new Size(ancho, textos.Length > 0 ? y + s(38) + s(22) : y);
                if (!progreso && textos.Length > 0) Shown += delegate { Activate(); };
            }

            public void Estado(string texto)
            {
                try { BeginInvoke((MethodInvoker)delegate { lblEstado.Tag = texto; lblEstado.Text = texto; }); } catch { }
            }

            public void Terminar() { terminado = true; if (anim != null) anim.Stop(); Close(); }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                if (progreso && !terminado) { e.Cancel = true; return; }     // no se cierra a mitad de la instalación
                base.OnFormClosing(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                using (Pen p = new Pen(Color.FromArgb(44, 50, 73))) e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (progreso) return;
                if (e.KeyCode == Keys.Enter) { Elegido = 0; Close(); }
                else if (e.KeyCode == Keys.Escape) Close();
            }
        }

        sealed class Boton : Control
        {
            readonly bool principal, rojo; readonly Escala s; bool sobre;

            public Boton(string texto, bool principal, bool rojo, Font fuente, Escala s)
            {
                Text = texto; this.principal = principal; this.rojo = rojo; this.s = s; Font = fuente;
                Cursor = Cursors.Hand; BackColor = Fondo;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                MouseEnter += delegate { sobre = true; Invalidate(); };
                MouseLeave += delegate { sobre = false; Invalidate(); };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color color = rojo ? Rojo : Verde;
                Color relleno = principal ? color : (sobre ? Color.FromArgb(38, 43, 63) : Color.FromArgb(29, 33, 48));
                Color borde = principal ? (sobre ? Color.FromArgb(200, 255, 255, 255) : color) : (sobre ? Color.FromArgb(58, 65, 96) : Color.FromArgb(44, 50, 73));
                using (GraphicsPath p = Redondeado(new RectangleF(1, 1, Width - 3, Height - 3), s(10)))
                using (SolidBrush b = new SolidBrush(relleno))
                using (Pen l = new Pen(borde, principal ? 2f : 1f))
                { e.Graphics.FillPath(b, p); e.Graphics.DrawPath(l, p); }
                using (Font f = new Font(Font, principal ? FontStyle.Bold : FontStyle.Regular))
                    TextRenderer.DrawText(e.Graphics, Text, f, ClientRectangle, principal ? Color.White : Texto,
                                          TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
