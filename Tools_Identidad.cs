using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CajaGigaTech
{
    // ============================================================ IDENTIDAD DEL EQUIPO
    // Cambia SOLO la identidad que se ve en "Sistema" (nombre, descripcion, grupo de trabajo, fabricante, modelo, soporte y logo).
    // No toca las caracteristicas reales (procesador, RAM...): esas las lee Windows del hardware.
    class IdentityForm : ToolBase
    {
        const string OemKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation";
        const string SrvKey = @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters";
        const string PendNameKey = @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName";

        TextBox tName, tDesc, tGroup, tMaker, tModel, tPhone, tHours, tUrl;
        ListView lv; ImageList il; Label st;
        ComboBox cbUser; Avatar pbUser; Label lPicMsg;

        void PicMsg(bool ok, string t) { lPicMsg.ForeColor = ok ? Color.FromArgb(21, 122, 58) : Color.FromArgb(179, 38, 30); lPicMsg.Text = t; }
        bool partOfDomain;

        // El banco vive junto al .exe (portable: se lleva en el pendrive); si no se puede escribir ahi, en AppData
        static string BankDir
        {
            get
            {
                string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logos");
                try { Directory.CreateDirectory(d); string t = Path.Combine(d, ".w"); File.WriteAllText(t, ""); File.Delete(t); return d; }
                catch
                {
                    d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"GigaTech\Logos");
                    Directory.CreateDirectory(d); return d;
                }
            }
        }

        static RegistryKey Open(string sub, bool write)
        {
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                return write ? hk.CreateSubKey(sub) : hk.OpenSubKey(sub);
        }
        static string Get(string sub, string name)
        {
            try { using (var k = Open(sub, false)) { object v = k == null ? null : k.GetValue(name); return v == null ? "" : Convert.ToString(v); } }
            catch { return ""; }
        }
        static void SetOrDelete(RegistryKey k, string name, string val)
        {
            if (string.IsNullOrWhiteSpace(val)) { try { k.DeleteValue(name, false); } catch { } }
            else k.SetValue(name, val.Trim(), RegistryValueKind.String);
        }

        public IdentityForm() : base("Identidad del equipo", "Nombre del equipo, grupo de trabajo, nombre e imagen de usuario, fabricante y logo de «Sistema»", 1000, 760)
        {
            // ---- campos
            var tbl = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 4, RowCount = 5, Height = Sc(5 * 36 + 20), Padding = new Padding(Sc(12), Sc(10), Sc(12), Sc(4)) };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Sc(130))); tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Sc(130))); tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < 5; i++) tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(36)));
            tName = Fld(tbl, "Nombre del equipo", 0, 0); tDesc = Fld(tbl, "Descripción", 0, 1); tGroup = Fld(tbl, "Grupo de trabajo", 0, 2);
            tMaker = Fld(tbl, "Fabricante", 2, 0); tModel = Fld(tbl, "Modelo", 2, 1); tPhone = Fld(tbl, "Teléfono soporte", 2, 2);
            tHours = Fld(tbl, "Horario soporte", 2, 3); tUrl = Fld(tbl, "Web soporte", 2, 4);
            tName.MaxLength = 15; tGroup.MaxLength = 15;

            // ---- banco de imagenes
            il = new ImageList { ImageSize = new Size(Sc(96), Sc(96)), ColorDepth = ColorDepth.Depth32Bit };
            lv = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = il, MultiSelect = false, BorderStyle = BorderStyle.None, BackColor = Brand.Panel, HideSelection = false };
            var lvHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Sc(12), Sc(4), Sc(12), Sc(6)) }; lvHost.Controls.Add(lv);
            // las acciones del banco van sobre el propio banco (no en la barra lateral)
            var bankBar = new Panel { Dock = DockStyle.Top, Height = Sc(40) };
            var lblBank = new Label { Text = "Banco de logos", AutoSize = true, Location = new Point(0, Sc(10)), ForeColor = Brand.Green, Font = Brand.Sub(10f) };
            var lblBankHint = new Label { Text = "elige uno y pulsa «Aplicar fabricante y logo»", AutoSize = true, ForeColor = Gris, Font = Brand.Body(8.25f) };
            var bKnown = MiniBtn("Marcas conocidas", 0xE8B9, 150);
            var bAdd = MiniBtn("Agregar…", 0xE710, 102); var bDel = MiniBtn("Quitar", 0xE74D, 84); var bOpen = MiniBtn("Abrir carpeta", 0xE838, 126);
            bankBar.Controls.AddRange(new Control[] { lblBank, lblBankHint, bKnown, bAdd, bDel, bOpen });
            Action placeBank = delegate
            {
                int x = bankBar.ClientSize.Width;
                foreach (var b in new[] { bOpen, bDel, bAdd, bKnown }) { x -= b.Width; b.Location = new Point(x, Sc(5)); x -= Sc(6); }
                lblBankHint.Location = new Point(lblBank.Right + Sc(6), Sc(13)); lblBankHint.Visible = lblBankHint.Right < x;
            };
            bankBar.Resize += delegate { placeBank(); };
            lvHost.Controls.Add(bankBar);
            bankBar.BringToFront(); lv.BringToFront();

            st = new Label { Dock = DockStyle.Bottom, Height = Sc(22), ForeColor = Brand.Muted, Font = Brand.Body(8f), Padding = new Padding(Sc(12), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };

            // ---- barra lateral: una tarjeta por tema, con una accion principal y, debajo, la secundaria
            var bar = SidePanel();

            var cId = NewCard(bar, 0xE7F4, "Nombre y grupo", "Nombre del equipo, descripción y grupo de trabajo (campos de la izquierda).");
            var bIdent = CardMain(cId, "Aplicar nombre y grupo", 0xE73E);

            var cPic = NewCard(bar, 0xE77B, "Cuenta de usuario", null);
            pbUser = new Avatar { Location = new Point(Sc(12), cPic.Y + Sc(2)), Size = new Size(Sc(72), Sc(72)), BackColor = Brand.Panel, Cursor = Cursors.Hand };
            var lblUser = new Label { Text = "Cuenta", Location = new Point(Sc(96), cPic.Y + Sc(12)), AutoSize = true, ForeColor = Gris, Font = Brand.Body(8.25f), BackColor = Brand.Panel };
            cbUser = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(Sc(96), cPic.Y + Sc(32)), Width = Sc(142) };
            cPic.Controls.Add(pbUser); cPic.Controls.Add(lblUser); cPic.Controls.Add(cbUser);
            cPic.Y += Sc(84);
            var bPic = CardMain(cPic, "Cambiar imagen…", 0xE722);
            var bPicOff = CardQuiet(cPic, "Quitar imagen", 0xE74D);
            var bRen = CardQuiet(cPic, "Cambiar nombre de usuario…", 0xE8AC);
            // resultado del ultimo cambio, a la vista dentro de la tarjeta
            lPicMsg = new Label { Location = new Point(Sc(12), cPic.Y + Sc(2)), Size = new Size(Sc(228), Sc(34)), Font = Brand.Body(8.25f), ForeColor = Gris, BackColor = Brand.Panel, Text = "Se aplica al pulsar «Aplicar imagen» en el editor." };
            cPic.Controls.Add(lPicMsg); cPic.Y += Sc(38); cPic.Height = cPic.Y + Sc(6);
            cbUser.SelectedIndexChanged += delegate { ShowUserPic(); };
            pbUser.Click += delegate { SetUserPic(); };
            bPic.Click += delegate { SetUserPic(); };
            bPicOff.Click += delegate { RemoveUserPic(); };
            bRen.Click += delegate { RenameUser(); };

            var cOem = NewCard(bar, 0xE8EC, "Fabricante y logo", "Datos de la derecha y el logo que elijas en el banco.");
            var bOem = CardMain(cOem, "Aplicar fabricante y logo", 0xE73E);
            var bOemOff = CardQuiet(cOem, "Quitar fabricante y logo", 0xE74D);

            var bRe = Quiet("Recargar valores actuales", 0xE72C, Brand.Bg);
            bRe.Size = new Size(Sc(250), Sc(28)); bRe.Margin = new Padding(Sc(4), Sc(2), Sc(4), Sc(2));
            bar.Controls.Add(bRe);

            // el control que rellena se agrega primero; los anclados despues
            var center = new Panel { Dock = DockStyle.Fill };
            center.Controls.Add(lvHost); center.Controls.Add(tbl);
            Compose(center, bar, st); placeBank();

            bIdent.Click += delegate { ApplyIdentity(); };
            bOem.Click += delegate { ApplyOem(); };
            bOemOff.Click += delegate { RemoveOem(); };
            bKnown.Click += delegate { AddKnown(true); };
            bAdd.Click += delegate { AddImages(); };
            bDel.Click += delegate { DeleteImage(); };
            bOpen.Click += delegate { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + BankDir + "\""); } catch (Exception ex) { st.Text = ex.Message; } };
            bRe.Click += delegate { LoadCurrent(); };
            Shown += delegate { LoadCurrent(); AddKnown(false); LoadBank(); LoadUsers(); };
        }

        // ------------------------------------------------------------ piezas de la barra lateral
        static readonly Color Gris = Color.FromArgb(110, 110, 110);

        // Tarjeta con icono y titulo; los botones se apilan debajo con CardMain / CardQuiet
        Card NewCard(FlowLayoutPanel bar, int glyph, string title, string hint)
        {
            var c = new Card { Width = Sc(250), Margin = new Padding(Sc(4), Sc(2), Sc(4), Sc(8)), BackColor = Brand.Bg, Radius = Sc(8) };
            int x = Sc(12);
            var ico = Ui.Glyph(glyph, Brand.Green, Sc(20));
            if (ico != null) { c.Controls.Add(new PictureBox { Image = ico, Location = new Point(x, Sc(10)), Size = new Size(Sc(20), Sc(20)), BackColor = Brand.Panel }); x += Sc(27); }
            c.Controls.Add(new Label { Text = title, Location = new Point(x, Sc(10)), AutoSize = true, Font = Brand.Sub(10.5f), ForeColor = Brand.Dark, BackColor = Brand.Panel });
            c.Y = Sc(38);
            if (hint != null)
            {
                c.Controls.Add(new Label { Text = hint, Location = new Point(Sc(12), c.Y), Size = new Size(Sc(228), Sc(32)), Font = Brand.Body(8.25f), ForeColor = Gris, BackColor = Brand.Panel });
                c.Y += Sc(38);
            }
            c.Height = c.Y + Sc(10);
            bar.Controls.Add(c); return c;
        }
        Button CardMain(Card c, string text, int glyph)
        {
            var b = Btn(text, true, 226); b.Height = Sc(34); b.Location = new Point(Sc(12), c.Y);
            Ui.Icon(b, glyph, Color.White, Sc(16)); b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            c.Controls.Add(b); c.Y += Sc(38); c.Height = c.Y + Sc(8); return b;
        }
        Button CardQuiet(Card c, string text, int glyph)
        {
            var b = Quiet(text, glyph, Brand.Panel); b.Size = new Size(Sc(226), Sc(28)); b.Location = new Point(Sc(12), c.Y);
            c.Controls.Add(b); c.Y += Sc(30); c.Height = c.Y + Sc(8); return b;
        }
        // Accion secundaria: sin borde, solo icono y texto (se resalta al pasar el raton)
        Button Quiet(string text, int glyph, Color back)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseVisualStyleBackColor = false, BackColor = back, ForeColor = Color.FromArgb(70, 70, 70) };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(220, 227, 222); b.FlatAppearance.MouseDownBackColor = Color.FromArgb(206, 214, 209);
            Ui.Icon(b, glyph, Color.FromArgb(90, 90, 90), Sc(16)); b.Padding = new Padding(Sc(8), 0, Sc(4), 0);
            return b;
        }
        // Boton pequeño con icono (barra del banco de logos)
        Button MiniBtn(string text, int glyph, int w)
        {
            var b = Btn(text, false, w); Ui.Icon(b, glyph, Color.FromArgb(70, 70, 70), Sc(16)); b.Padding = new Padding(Sc(4), 0, 0, 0); return b;
        }

        TextBox Fld(TableLayoutPanel t, string label, int col, int row)
        {
            t.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Brand.Muted }, col, row);
            var b = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, Sc(5), Sc(14), Sc(5)), BorderStyle = BorderStyle.FixedSingle };
            t.Controls.Add(b, col + 1, row); return b;
        }

        // ------------------------------------------------------------ lectura
        void LoadCurrent()
        {
            tName.Text = Environment.MachineName;
            tDesc.Text = Get(SrvKey, "srvcomment");
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Domain, PartOfDomain FROM Win32_ComputerSystem"))
                    foreach (ManagementObject m in s.Get())
                    {
                        partOfDomain = Convert.ToBoolean(m["PartOfDomain"]); tGroup.Text = Convert.ToString(m["Domain"]);
                        tGroup.Enabled = !partOfDomain;
                    }
            }
            catch { }
            tMaker.Text = Get(OemKey, "Manufacturer"); tModel.Text = Get(OemKey, "Model");
            tPhone.Text = Get(OemKey, "SupportPhone"); tHours.Text = Get(OemKey, "SupportHours"); tUrl.Text = Get(OemKey, "SupportURL");
            string pend = Get(PendNameKey, "ComputerName");
            string logo = Get(OemKey, "Logo");
            st.Text = (pend != "" && !string.Equals(pend, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? "Nombre pendiente de reinicio: " + pend + ". " : "")
                + (partOfDomain ? "El equipo está en un dominio: el grupo de trabajo no se puede cambiar aquí. " : "")
                + (logo != "" ? "Logo actual: " + logo : "Sin logo de fabricante (Windows muestra el suyo).");
        }

        // ------------------------------------------------------------ nombre, descripcion y grupo
        void ApplyIdentity()
        {
            string nn = tName.Text.Trim().ToUpperInvariant(), grp = tGroup.Text.Trim().ToUpperInvariant(), desc = tDesc.Text.Trim();
            if (!Regex.IsMatch(nn, @"^[A-Z0-9\-]{1,15}$") || Regex.IsMatch(nn, @"^[0-9]+$") || nn.StartsWith("-") || nn.EndsWith("-"))
            { st.Text = "Nombre no válido: 1 a 15 caracteres, solo letras, números y guion (sin espacios ni ñ, y no solo números)."; return; }
            if (!partOfDomain && (grp.Length == 0 || grp.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0)) { st.Text = "Grupo de trabajo no válido (máximo 15 caracteres y sin \\ / : * ? \" < > |)."; return; }

            bool renamed = !string.Equals(nn, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            // descripcion: se ve al instante
            try { using (var k = Open(SrvKey, true)) SetOrDelete(k, "srvcomment", desc); sb.Append("Descripción guardada. "); }
            catch (Exception ex) { sb.Append("Descripción: " + ex.Message + ". "); }

            if (renamed)
            {
                string e; string o = Ps.Out("$ErrorActionPreference='Stop'; try { Rename-Computer -NewName '" + Ps.Q(nn) + "' -Force -WarningAction SilentlyContinue; 'OK' } catch { 'ERR|' + $_.Exception.Message }", 60000, out e);
                sb.Append(o.Contains("OK") ? "Nombre cambiado (se verá al reiniciar). " : "Nombre: " + (o.Trim().Length > 4 ? o.Trim().Replace("ERR|", "") : e) + " ");
            }
            if (!partOfDomain)
            {
                string cur = ""; try { using (var s = new ManagementObjectSearcher("SELECT Domain FROM Win32_ComputerSystem")) foreach (ManagementObject m in s.Get()) cur = Convert.ToString(m["Domain"]); } catch { }
                if (!string.Equals(cur, grp, StringComparison.OrdinalIgnoreCase))
                {
                    string e; string o = Ps.Out("$r=(Get-WmiObject Win32_ComputerSystem).JoinDomainOrWorkgroup('" + Ps.Q(grp) + "'); 'RC|' + $r.ReturnValue", 60000, out e);
                    sb.Append(o.Contains("RC|0") ? "Grupo de trabajo cambiado (se verá al reiniciar). " : "Grupo de trabajo: no se pudo (" + o.Trim() + e + "). ");
                }
            }
            st.Text = sb.ToString().Trim();
            if (renamed || !partOfDomain)
                GigaBox.Show(this, "El nombre del equipo y el grupo de trabajo se ven en «Sistema» después de reiniciar el equipo.\nLa descripción ya se aplicó.", "Identidad del equipo", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------ imagen de la cuenta de usuario
        class UserItem { public string Name, Sid; public override string ToString() { return Name; } }

        void LoadUsers() { LoadUsers(null); }
        void LoadUsers(string keepSid)
        {
            cbUser.Items.Clear();
            string me = "", inter = "";
            try { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) me = id.User.Value; } catch { }
            try
            {
                // usuario con la sesion abierta (puede no ser el que elevo la Caja)
                using (var s = new ManagementObjectSearcher("SELECT UserName FROM Win32_ComputerSystem"))
                    foreach (ManagementObject m in s.Get()) { string u = Convert.ToString(m["UserName"]); inter = u.Substring(u.LastIndexOf('\\') + 1); }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, SID FROM Win32_UserAccount WHERE LocalAccount=True AND Disabled=False"))
                    foreach (ManagementObject m in s.Get()) cbUser.Items.Add(new UserItem { Name = Convert.ToString(m["Name"]), Sid = Convert.ToString(m["SID"]) });
            }
            catch { }
            if (me != "" && !cbUser.Items.Cast<UserItem>().Any(x => x.Sid == me)) cbUser.Items.Add(new UserItem { Name = Environment.UserName, Sid = me });   // cuenta de dominio
            int sel = -1;
            if (keepSid != null) for (int i = 0; i < cbUser.Items.Count; i++) if (((UserItem)cbUser.Items[i]).Sid == keepSid) sel = i;
            if (sel < 0) for (int i = 0; i < cbUser.Items.Count; i++) if (string.Equals(((UserItem)cbUser.Items[i]).Name, inter, StringComparison.OrdinalIgnoreCase)) sel = i;
            if (sel < 0) for (int i = 0; i < cbUser.Items.Count; i++) if (((UserItem)cbUser.Items[i]).Sid == me) sel = i;
            if (sel < 0 && cbUser.Items.Count > 0) sel = 0;
            cbUser.SelectedIndex = sel;
        }

        // Mismo cambio de nombre que «Cuentas locales» (UserRename, en Tools_Seguridad.cs): conserva el SID y no toca C:\Users
        void RenameUser()
        {
            var u = cbUser.SelectedItem as UserItem; if (u == null) { st.Text = "Elige primero una cuenta."; return; }
            string nn; string msg = UserRename.Run(this, u.Sid, u.Name, out nn);
            if (msg == null) return;
            st.Text = msg;
            if (nn != null) { PicMsg(true, "✔ Ahora se llama «" + nn + "». Se verá al cerrar sesión."); LoadUsers(u.Sid); }
            else PicMsg(false, "✖ No se cambió el nombre (detalle abajo).");
        }

        void ShowUserPic()
        {
            var u = cbUser.SelectedItem as UserItem; if (u == null) return;
            var old = pbUser.Image; pbUser.Image = null; if (old != null) old.Dispose();
            try
            {
                string f = UserPic.Current(u.Sid) ?? UserPic.DefaultPicture;
                if (f != null && File.Exists(f)) pbUser.Image = LoadImg(f);
            }
            catch { }
        }

        void SetUserPic()
        {
            var u = cbUser.SelectedItem as UserItem; if (u == null) { st.Text = "Elige primero una cuenta."; return; }
            using (var d = new OpenFileDialog { Title = "Imagen para la cuenta «" + u.Name + "»", Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.gif|Todos|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Cursor = Cursors.WaitCursor;
                    using (var src = UserPic.Load(d.FileName))
                    using (var ed = new PicEditor(src, u.Name))
                    {
                        Cursor = Cursors.Default;
                        if (ed.ShowDialog(this) != DialogResult.OK || ed.Result == null) return;   // el encuadre se elige (o se acepta el automatico) en el editor
                        Cursor = Cursors.WaitCursor;
                        using (ed.Result) UserPic.Apply(u.Sid, ed.Result);
                    }
                    ShowUserPic();
                    string cur = UserPic.Current(u.Sid);                                         // se comprueba que Windows quedo apuntando a la imagen nueva
                    if (cur == null || File.GetLastWriteTime(cur) < DateTime.Now.AddMinutes(-2)) throw new Exception("Windows no registró la imagen nueva.");
                    Cursor = Cursors.Default;
                    st.Text = "Imagen puesta a «" + u.Name + "». Se ve en la pantalla de inicio de sesión y en Inicio al cerrar sesión o reiniciar.";
                    PicMsg(true, "✔ Imagen cambiada a las " + DateTime.Now.ToString("HH:mm") + ". Se verá al cerrar sesión o reiniciar.");
                    GigaBox.Show(this, "La imagen de la cuenta «" + u.Name + "» se cambió correctamente.\n\nWindows la muestra en la pantalla de inicio de sesión y en el menú Inicio después de cerrar sesión o reiniciar.",
                        "Imagen de usuario", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    Cursor = Cursors.Default;
                    st.Text = "No se pudo poner la imagen: " + ex.Message; PicMsg(false, "✖ No se cambió: " + ex.Message);
                    GigaBox.Show(this, "No se pudo cambiar la imagen de «" + u.Name + "»:\n\n" + ex.Message, "Imagen de usuario", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        void RemoveUserPic()
        {
            var u = cbUser.SelectedItem as UserItem; if (u == null) { st.Text = "Elige primero una cuenta."; return; }
            if (GigaBox.Show(this, "¿Quitar la imagen de la cuenta «" + u.Name + "»?\nWindows vuelve a mostrar la silueta por defecto.", "Quitar imagen del usuario",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                UserPic.Remove(u.Sid); ShowUserPic();
                st.Text = "Imagen de «" + u.Name + "» quitada. Se ve al cerrar sesión o reiniciar.";
                PicMsg(true, "✔ Imagen quitada a las " + DateTime.Now.ToString("HH:mm") + ". Se verá al cerrar sesión o reiniciar.");
            }
            catch (Exception ex) { st.Text = "No se pudo quitar la imagen: " + ex.Message; PicMsg(false, "✖ No se quitó: " + ex.Message); }
        }

        // ------------------------------------------------------------ fabricante y logo (solo texto e imagen: no toca el hardware)
        void ApplyOem()
        {
            string logoPath = null;
            if (lv.SelectedItems.Count == 1)
            {
                string src = (string)lv.SelectedItems[0].Tag;
                try
                {
                    logoPath = Path.Combine(Environment.SystemDirectory, "oemlogo.bmp");
                    File.Copy(src, logoPath, true);
                }
                catch (Exception ex) { st.Text = "No se pudo copiar el logo: " + ex.Message; return; }
            }
            try
            {
                using (var k = Open(OemKey, true))
                {
                    SetOrDelete(k, "Manufacturer", tMaker.Text); SetOrDelete(k, "Model", tModel.Text);
                    SetOrDelete(k, "SupportPhone", tPhone.Text); SetOrDelete(k, "SupportHours", tHours.Text); SetOrDelete(k, "SupportURL", tUrl.Text);
                    if (logoPath != null) k.SetValue("Logo", logoPath, RegistryValueKind.String);
                }
                st.Text = "Aplicado" + (logoPath != null ? " con el logo «" + lv.SelectedItems[0].Text + "»" : " (el logo no cambió: no elegiste ninguno)") + ". Abre de nuevo «Sistema» para verlo.";
            }
            catch (Exception ex) { st.Text = "No se pudo aplicar: " + ex.Message; }
        }

        void RemoveOem()
        {
            if (GigaBox.Show(this, "Se borran fabricante, modelo, datos de soporte y logo de «Sistema»: Windows vuelve a mostrar su logo.\n\n(Si el equipo traía datos del fabricante de fábrica, también se pierden.)\n\n¿Continuar?",
                "Quitar fabricante y logo", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                using (var k = Open(OemKey, true)) foreach (var n in new[] { "Manufacturer", "Model", "SupportPhone", "SupportHours", "SupportURL", "Logo" }) k.DeleteValue(n, false);
                try { string f = Path.Combine(Environment.SystemDirectory, "oemlogo.bmp"); if (File.Exists(f)) File.Delete(f); } catch { }
                LoadCurrent(); st.Text = "Datos de fabricante y logo quitados.";
            }
            catch (Exception ex) { st.Text = "No se pudo: " + ex.Message; }
        }

        // ------------------------------------------------------------ banco de imagenes
        static Bitmap LoadImg(string path)
        {
            using (var fs = File.OpenRead(path)) using (var im = Image.FromStream(fs)) return new Bitmap(im);
        }

        void LoadBank()
        {
            lv.Items.Clear(); il.Images.Clear();
            string dir; try { dir = BankDir; } catch (Exception ex) { st.Text = "No se pudo abrir el banco: " + ex.Message; return; }
            foreach (var f in Directory.GetFiles(dir, "*.bmp").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                try
                {
                    using (var b = LoadImg(f))
                    {
                        var th = new Bitmap(il.ImageSize.Width, il.ImageSize.Height);
                        using (var g = Graphics.FromImage(th)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(b, 0, 0, th.Width, th.Height); }
                        il.Images.Add(th);
                    }
                    lv.Items.Add(new ListViewItem(Path.GetFileNameWithoutExtension(f), il.Images.Count - 1) { Tag = f });
                }
                catch { }
            }
            if (lv.Items.Count == 0) st.Text = "El banco está vacío: usa «Agregar imagen al banco…» (PNG, JPG, BMP o ICO). Carpeta: " + dir;
        }

        // Guarda la imagen como BMP de 120x120 con fondo blanco (lo que muestra el Panel de control), centrada y con margen
        static void SaveLogo(Image src, string dest, int margin)
        {
            using (var bmp = new Bitmap(120, 120, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.SmoothingMode = SmoothingMode.HighQuality; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float box = 120 - 2 * margin, sc = Math.Min(box / src.Width, box / src.Height); float w = src.Width * sc, h = src.Height * sc;
                g.DrawImage(src, (120 - w) / 2, (120 - h) / 2, w, h);
                bmp.Save(dest, ImageFormat.Bmp);
            }
        }

        // Logos de marcas conocidas que van dentro del .exe (assets\logos, recursos «marca_<Nombre>.png»).
        // Se agregan solos la primera vez que se abre el banco; despues solo con el boton (asi no vuelven los que se quitaron a proposito).
        // Nunca pisan un archivo del banco con el mismo nombre.
        void AddKnown(bool manual)
        {
            string dir; try { dir = BankDir; } catch (Exception ex) { if (manual) st.Text = "No se pudo abrir el banco: " + ex.Message; return; }
            string mark = Path.Combine(dir, ".conocidas");
            if (!manual && File.Exists(mark)) return;
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            int added = 0, total = 0; string last = null;
            foreach (string res in asm.GetManifestResourceNames().Where(r => r.StartsWith("marca_") && r.EndsWith(".png")).OrderBy(r => r))
            {
                total++;
                string dest = Path.Combine(dir, res.Substring(6, res.Length - 10) + ".bmp");
                if (File.Exists(dest)) continue;
                try
                {
                    using (var s = asm.GetManifestResourceStream(res)) using (var im = Image.FromStream(s)) SaveLogo(im, dest, 10);
                    added++; last = dest;
                }
                catch { }
            }
            try { File.WriteAllText(mark, ""); File.SetAttributes(mark, FileAttributes.Hidden); } catch { }
            if (!manual) return;
            LoadBank();
            if (last != null) foreach (ListViewItem it in lv.Items) if ((string)it.Tag == last) { it.Selected = true; it.EnsureVisible(); }
            st.Text = added > 0 ? added + " logo(s) de marcas conocidas agregado(s) al banco." : "Ya están en el banco los " + total + " logos de marcas conocidas.";
        }

        void AddImages()
        {
            using (var d = new OpenFileDialog { Title = "Imágenes para el banco", Multiselect = true, Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.gif|Todos|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int ok = 0; string last = null;
                foreach (var f in d.FileNames)
                {
                    try
                    {
                        string name = Regex.Replace(Path.GetFileNameWithoutExtension(f), "[^\\w\\- ]", "_");
                        string dest = Path.Combine(BankDir, name + ".bmp"); int n = 2;
                        while (File.Exists(dest)) dest = Path.Combine(BankDir, name + "_" + (n++) + ".bmp");
                        using (var src = f.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? new Icon(f, 256, 256).ToBitmap() : LoadImg(f)) SaveLogo(src, dest, 0);
                        ok++; last = dest;
                    }
                    catch (Exception ex) { st.Text = "No se pudo agregar «" + Path.GetFileName(f) + "»: " + ex.Message; }
                }
                LoadBank();
                if (last != null) foreach (ListViewItem it in lv.Items) if ((string)it.Tag == last) { it.Selected = true; it.EnsureVisible(); }
                if (ok > 0) st.Text = ok + " imagen(es) agregada(s) al banco (se ajustan a 120×120 con fondo blanco).";
            }
        }

        void DeleteImage()
        {
            if (lv.SelectedItems.Count != 1) { st.Text = "Elige primero una imagen del banco."; return; }
            var it = lv.SelectedItems[0];
            if (GigaBox.Show(this, "¿Quitar «" + it.Text + "» del banco?", "Quitar del banco", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { File.Delete((string)it.Tag); LoadBank(); st.Text = "Imagen quitada del banco."; } catch (Exception ex) { st.Text = "No se pudo: " + ex.Message; }
        }
    }

    // ============================================================ PIEZAS DE INTERFAZ
    static class Ui
    {
        static int mdl = -1;
        // Iconos de Windows 10/11 (fuente Segoe MDL2 Assets). En Windows anteriores no hay: los botones quedan solo con texto.
        static bool HasMdl
        {
            get
            {
                if (mdl < 0) { try { using (var f = new Font("Segoe MDL2 Assets", 10f)) mdl = f.Name == "Segoe MDL2 Assets" ? 1 : 0; } catch { mdl = 0; } }
                return mdl == 1;
            }
        }

        public static Bitmap Glyph(int code, Color c, int px)
        {
            if (!HasMdl) return null;
            var b = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var f = new Font("Segoe MDL2 Assets", px * 0.8f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var br = new SolidBrush(c))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString(((char)code).ToString(), f, br, new RectangleF(0, 0, px, px), sf);
            }
            return b;
        }

        public static void Icon(Button b, int code, Color c, int px)
        {
            b.TextAlign = ContentAlignment.MiddleLeft;
            var gl = Glyph(code, c, px); if (gl == null) return;
            var im = new Bitmap(px + px / 3, px, PixelFormat.Format32bppArgb);            // un poco de aire entre el icono y el texto
            using (var g = Graphics.FromImage(im)) g.DrawImageUnscaled(gl, 0, 0);
            gl.Dispose();
            b.Image = im; b.ImageAlign = ContentAlignment.MiddleLeft; b.TextImageRelation = TextImageRelation.ImageBeforeText;
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            int d = rad * 2; var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        // Dibuja la imagen dentro de un circulo, como Windows muestra las cuentas (lo de fuera se tapa con el color de fondo)
        public static void Circle(Graphics g, Image im, Rectangle r, Color outside)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (im != null) g.DrawImage(im, r);
            using (var p = new GraphicsPath())
            using (var b = new SolidBrush(outside))
            {
                p.AddRectangle(Rectangle.Inflate(r, 2, 2)); p.AddEllipse(r);
                g.FillPath(b, p);
            }
            g.Restore(st);
        }

        // Copia reescalada (sin borde oscuro en las orillas)
        public static Bitmap Scaled(Image im, int w, int h, Color back)
        {
            var b = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new ImageAttributes())
            {
                g.Clear(back); ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(im, new Rectangle(0, 0, b.Width, b.Height), 0, 0, im.Width, im.Height, GraphicsUnit.Pixel, ia);
            }
            return b;
        }
    }

    // Tarjeta de la barra lateral: fondo claro con esquinas redondeadas
    class Card : Panel
    {
        public int Y, Radius = 8;
        public Card() { DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Ui.Round(new Rectangle(0, 0, Width - 1, Height - 1), Radius))
            using (var b = new SolidBrush(Brand.Panel))
            using (var pen = new Pen(Color.FromArgb(194, 203, 197)))
            { g.FillPath(b, p); g.DrawPath(pen, p); }
        }
    }

    // Imagen de la cuenta en circulo
    class Avatar : Control
    {
        Image img;
        public Image Image { get { return img; } set { img = value; Invalidate(); } }
        public Avatar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, r);
            Ui.Circle(g, img, r, BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(170, 180, 174), 1.4f)) g.DrawEllipse(pen, r);
        }
    }

    class Canvas : Control
    {
        public Canvas() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    }

    // ============================================================ EDITOR DE ENCUADRE
    // Windows muestra la imagen de la cuenta dentro de un circulo: aqui se ve ese circulo antes de aplicar y se elige que queda dentro
    // (arrastrar = mover, rueda = acercar). Al abrir se encuadra solo: centra la cara si la hay; si es un logo sobre fondo liso lo mete
    // completo dentro del circulo; si no, rellena al centro.
    class PicEditor : ToolBase
    {
        readonly Bitmap src; Bitmap work; int W, H; readonly string user;
        double s, cx = 0.5, cy = 0.5, sMin, sMax, contentR, contentX, contentY;
        Color bg = Color.White, autoBg = Color.White;
        bool hasFace, hasContent, touched, dragging, tbSync, closed; RectangleF face; Point last; int gen;
        Canvas cv, pv; TrackBar tb; Label info; Font fName, fSmall;
        public Bitmap Result;

        const string Ayuda = "Arrastra la imagen para moverla y usa la rueda (o la barra) para acercar.";

        public PicEditor(Bitmap source, string userName)
            : base("Encuadrar imagen", "Cuenta «" + userName + "» · lo que queda dentro del círculo es lo que mostrará Windows", 720, 522)
        {
            src = source; user = userName;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            fName = Brand.Body(10f); fSmall = Brand.Body(8f);
            int lado = Math.Max(src.Width, src.Height);
            double f = lado > 1400 ? 1400.0 / lado : 1.0;                                   // copia ligera para que arrastrar sea fluido
            work = Ui.Scaled(src, (int)Math.Round(src.Width * f), (int)Math.Round(src.Height * f), Color.Transparent);

            var body = new Panel { Dock = DockStyle.Fill };
            cv = new Canvas { Location = new Point(Sc(16), Sc(14)), Size = new Size(Sc(400), Sc(400)), Cursor = Cursors.SizeAll };
            var lMenos = new Label { Text = "−", Location = new Point(Sc(16), Sc(420)), Size = new Size(Sc(22), Sc(28)), Font = Brand.Body(13f), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Brand.Dark };
            var lMas = new Label { Text = "+", Location = new Point(Sc(394), Sc(420)), Size = new Size(Sc(22), Sc(28)), Font = Brand.Body(13f), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Brand.Dark };
            tb = new TrackBar { AutoSize = false, Location = new Point(Sc(38), Sc(422)), Size = new Size(Sc(356), Sc(28)), Minimum = 0, Maximum = 200, TickStyle = TickStyle.None, TabStop = false };

            int rx = Sc(432), half = Sc(132), gap = Sc(8);
            var t1 = Titulo("Encuadre", rx, 10);
            var bAuto = Btn("Automático", true, 132); var bFill = Btn("Rellenar", false, 132);
            var bWhole = Btn("Imagen completa", false, 132); var bCirc = Btn("Dentro del círculo", false, 132);
            bAuto.Location = new Point(rx, Sc(36)); bFill.Location = new Point(rx + half + gap, Sc(36));
            bWhole.Location = new Point(rx, Sc(72)); bCirc.Location = new Point(rx + half + gap, Sc(72));

            var t2 = Titulo("Fondo y giro", rx, 112);
            var bBgAuto = Btn("Auto", false, 50); var bBgW = Btn("", false, 32); var bBgK = Btn("", false, 32); var bBgPick = Btn("Otro…", false, 54); var bRot = Btn("Girar", false, 76);
            int x = rx; foreach (var b in new[] { bBgAuto, bBgW, bBgK, bBgPick }) { b.Location = new Point(x, Sc(138)); x += b.Width + Sc(6); }
            bRot.Location = new Point(rx + Sc(272) - bRot.Width, Sc(138)); Ui.Icon(bRot, 0xE7AD, Color.FromArgb(70, 70, 70), Sc(16));
            bBgW.BackColor = Color.White; bBgK.BackColor = Color.Black;
            bBgW.FlatAppearance.MouseOverBackColor = Color.White; bBgK.FlatAppearance.MouseOverBackColor = Color.Black;
            bBgW.FlatAppearance.MouseDownBackColor = Color.White; bBgK.FlatAppearance.MouseDownBackColor = Color.Black;

            var t3 = Titulo("Así se verá", rx, 180);
            pv = new Canvas { Location = new Point(rx, Sc(206)), Size = new Size(Sc(272), Sc(150)) };
            info = new Label { Location = new Point(rx, Sc(362)), Size = new Size(Sc(272), Sc(50)), ForeColor = Color.FromArgb(90, 90, 90), Font = Brand.Body(8.25f) };

            var bOk = Btn("Aplicar imagen", true, 156); var bCancel = Btn("Cancelar", false, 106);
            bOk.Height = bCancel.Height = Sc(34);
            bOk.Location = new Point(rx + Sc(272) - bOk.Width, Sc(416)); bCancel.Location = new Point(bOk.Left - Sc(8) - bCancel.Width, Sc(416));
            bOk.TextAlign = bCancel.TextAlign = ContentAlignment.MiddleCenter;
            AcceptButton = bOk; CancelButton = bCancel;

            body.Controls.AddRange(new Control[] { cv, lMenos, tb, lMas, t1, bAuto, bFill, bWhole, bCirc, t2, bBgAuto, bBgW, bBgK, bBgPick, bRot, t3, pv, info, bOk, bCancel });
            Compose(body);

            cv.Paint += delegate (object o, PaintEventArgs e) { PaintCanvas(e.Graphics); };
            pv.Paint += delegate (object o, PaintEventArgs e) { PaintPreview(e.Graphics); };
            cv.MouseDown += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { dragging = true; touched = true; last = e.Location; } };
            cv.MouseMove += delegate (object o, MouseEventArgs e)
            {
                if (!dragging) return;
                cx += (e.X - last.X) / (double)cv.Width; cy += (e.Y - last.Y) / (double)cv.Height; last = e.Location;
                Clamp(); Redraw();
            };
            cv.MouseUp += delegate { if (dragging) { dragging = false; info.Text = Ayuda; Redraw(); } };
            MouseWheel += delegate (object o, MouseEventArgs e)
            {
                Point p = cv.PointToClient(Cursor.Position); bool dentro = cv.ClientRectangle.Contains(p);
                touched = true; info.Text = Ayuda;
                ZoomTo(s * Math.Pow(1.0015, e.Delta), dentro ? p.X / (double)cv.Width : 0.5, dentro ? p.Y / (double)cv.Height : 0.5);
            };
            tb.ValueChanged += delegate { if (tbSync) return; touched = true; info.Text = Ayuda; ZoomTo(sMin * Math.Pow(sMax / sMin, tb.Value / 200.0), 0.5, 0.5); };

            bAuto.Click += delegate { touched = false; Auto(); };
            bFill.Click += delegate { Preset(1.0 / Math.Min(W, H)); };
            bWhole.Click += delegate { Preset(1.0 / Math.Max(W, H)); };
            bCirc.Click += delegate { Preset(1.0 / Math.Sqrt((double)W * W + (double)H * H)); };
            bBgAuto.Click += delegate { bg = autoBg; Redraw(); };
            bBgW.Click += delegate { bg = Color.White; Redraw(); };
            bBgK.Click += delegate { bg = Color.Black; Redraw(); };
            bBgPick.Click += delegate { using (var d = new ColorDialog { Color = bg, FullOpen = true }) if (d.ShowDialog(this) == DialogResult.OK) { bg = d.Color; Redraw(); } };
            bRot.Click += delegate
            {
                src.RotateFlip(RotateFlipType.Rotate90FlipNone); work.RotateFlip(RotateFlipType.Rotate90FlipNone);
                touched = false; Setup(); BuscarCara();
            };
            bOk.Click += delegate
            {
                try
                {
                    Cursor = Cursors.WaitCursor;
                    var r = new Bitmap(1080, 1080, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(r)) Render(g, src, 1080, true);      // la definitiva sale de la imagen original, no de la copia ligera
                    Result = r; DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { info.Text = "No se pudo preparar la imagen: " + ex.Message; }
                finally { Cursor = Cursors.Default; }
            };
            bCancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            FormClosed += delegate { closed = true; gen++; };
            Disposed += delegate { if (work != null) work.Dispose(); fName.Dispose(); fSmall.Dispose(); };

            Setup();
            Shown += delegate { BuscarCara(); };
        }

        Label Titulo(string t, int x, int y)
        {
            return new Label { Text = t, Location = new Point(x, Sc(y)), AutoSize = true, Font = Brand.Sub(10f), ForeColor = Brand.Green };
        }

        // ------------------------------------------------------------ encuadre
        // s = lado del recuadro final por cada pixel de la imagen; (cx, cy) = donde cae el centro de la imagen (0..1 del recuadro)
        void Setup()
        {
            W = src.Width; H = src.Height;
            sMin = 0.5 / Math.Sqrt((double)W * W + (double)H * H); sMax = 8.0 / Math.Min(W, H);
            hasFace = false; Analizar(); Auto();
        }

        void Preset(double ns)
        {
            touched = true; s = ns; cx = 0.5; cy = 0.5; bg = autoBg; info.Text = Ayuda; Redraw();
        }

        void Auto()
        {
            bg = autoBg;
            if (hasFace)
            {
                s = Math.Min(sMax, Math.Max(0.34 / (face.Width * W), 1.0 / Math.Min(W, H)));      // la cara ocupa ~1/3 del ancho, sin dejar huecos
                cx = 0.5 + (W / 2.0 - (face.X + face.Width / 2) * W) * s; cy = 0.46 + (H / 2.0 - (face.Y + face.Height / 2) * H) * s;
                Clamp(); info.Text = "Encuadre automático: centrado en la cara. " + Ayuda;
            }
            else if (hasContent)
            {
                s = Math.Max(sMin, Math.Min(sMax, 0.47 / contentR));                            // el dibujo entero cabe en el circulo
                cx = 0.5 + (W / 2.0 - contentX) * s; cy = 0.5 + (H / 2.0 - contentY) * s;
                info.Text = "Encuadre automático: parece un logo, se metió completo dentro del círculo para no cortar las esquinas.";
            }
            else
            {
                s = 1.0 / Math.Min(W, H); cx = 0.5; cy = 0.5;
                info.Text = "Encuadre automático: relleno al centro. " + Ayuda;
            }
            Redraw();
        }

        void ZoomTo(double ns, double px, double py)
        {
            ns = Math.Max(sMin, Math.Min(sMax, ns));
            cx = px - (px - cx) * ns / s; cy = py - (py - cy) * ns / s; s = ns;
            Clamp(); Redraw();
        }

        // Si la imagen es mas grande que el recuadro no se deja hueco; si es mas chica, al menos tapa el centro
        void Clamp() { cx = Cl(cx, W * s); cy = Cl(cy, H * s); }
        static double Cl(double c, double e)
        {
            double lo = e >= 1 ? 1 - e / 2 : 0.5 - e / 2, hi = e >= 1 ? e / 2 : 0.5 + e / 2;
            return Math.Max(lo, Math.Min(hi, c));
        }

        void Redraw()
        {
            if (tb != null)
            {
                tbSync = true;
                tb.Value = Math.Max(0, Math.Min(200, (int)Math.Round(200 * Math.Log(s / sMin) / Math.Log(sMax / sMin))));
                tbSync = false;
            }
            if (cv != null) cv.Invalidate(); if (pv != null) pv.Invalidate();
        }

        // Mira si la imagen es un dibujo sobre fondo liso (logo) y donde esta ese dibujo; de paso elige el color de fondo
        void Analizar()
        {
            hasContent = false;
            double k = 128.0 / Math.Max(work.Width, work.Height);
            int tw = Math.Max(2, (int)Math.Round(work.Width * k)), th = Math.Max(2, (int)Math.Round(work.Height * k));
            var px = new Color[tw, th]; var dib = new bool[tw, th];                             // dib = el pixel es parte del dibujo (no del fondo)
            long lum = 0; int opacos = 0;
            using (var t = Ui.Scaled(work, tw, th, Color.Transparent))
                for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
                {
                    Color c = t.GetPixel(x, y); dib[x, y] = c.A >= 128; px[x, y] = dib[x, y] ? c : Color.White;
                    if (dib[x, y]) { opacos++; lum += (c.R * 3 + c.G * 6 + c.B) / 10; }
                }

            Color[] esq = { px[0, 0], px[tw - 1, 0], px[0, th - 1], px[tw - 1, th - 1] };
            Color fondo = Color.FromArgb((int)esq.Average(c => c.R), (int)esq.Average(c => c.G), (int)esq.Average(c => c.B));
            int borde = 0, lisos = 0, huecos = 0; long r = 0, g = 0, b = 0;
            for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
            {
                if (x > 0 && x < tw - 1 && y > 0 && y < th - 1) continue;
                Color c = px[x, y]; borde++; r += c.R; g += c.G; b += c.B; if (Dif(c, fondo) <= 36) lisos++; if (!dib[x, y]) huecos++;
            }
            autoBg = Color.FromArgb((int)(r / borde), (int)(g / borde), (int)(b / borde));
            if (huecos >= borde * 0.25 && opacos > 0)
                fondo = lum / opacos > 200 ? Brand.Dark : Color.White;                          // PNG con fondo transparente: es un logo (si es claro, sobre fondo oscuro)
            else
            {
                if (lisos < borde * 0.96) return;                                               // foto: el borde no es de un solo color
                for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) dib[x, y] = Dif(px[x, y], fondo) > 36;
            }

            int x0 = tw, y0 = th, x1 = -1, y1 = -1;
            for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
                if (dib[x, y]) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            if (x1 < 0) return;                                                                 // imagen vacia
            double mx = (x0 + x1 + 1) / 2.0, my = (y0 + y1 + 1) / 2.0, rad = 0;
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                if (dib[x, y]) rad = Math.Max(rad, Math.Sqrt((x + 0.5 - mx) * (x + 0.5 - mx) + (y + 0.5 - my) * (y + 0.5 - my)));
            double esc = (double)W / tw;
            hasContent = true; autoBg = fondo; contentX = mx * esc; contentY = my * (double)H / th; contentR = Math.Max(1, (rad + 0.7) * esc);
        }
        static int Dif(Color a, Color b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B); }

        // El detector de caras de Windows corre aparte (tarda ~0,5 s); si encuentra una y aun no se toco nada, se reencuadra
        void BuscarCara()
        {
            int mia = ++gen;
            string tmp = Path.Combine(Path.GetTempPath(), "caja_cara_" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                double k = Math.Min(1.0, 1024.0 / Math.Max(work.Width, work.Height));
                using (var t = Ui.Scaled(work, (int)Math.Round(work.Width * k), (int)Math.Round(work.Height * k), Color.White)) t.Save(tmp, ImageFormat.Jpeg);
            }
            catch { return; }
            var hilo = new System.Threading.Thread(delegate ()
            {
                RectangleF f = RectangleF.Empty; bool ok = false;
                try { ok = UserPic.FindFace(tmp, out f); } catch { }
                try { File.Delete(tmp); } catch { }
                if (closed || !ok || !IsHandleCreated) return;
                try { BeginInvoke(new Action(delegate { if (closed || mia != gen) return; hasFace = true; face = f; if (!touched) Auto(); })); } catch { }
            });
            hilo.IsBackground = true; hilo.Start();
        }

        // ------------------------------------------------------------ dibujo
        void Render(Graphics g, Image img, int n, bool fino)
        {
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, 0, n, n);
            double ew = W * s * n, eh = H * s * n;
            var dest = Rectangle.FromLTRB((int)Math.Round(cx * n - ew / 2), (int)Math.Round(cy * n - eh / 2), (int)Math.Round(cx * n + ew / 2), (int)Math.Round(cy * n + eh / 2));
            if (dest.Width < 1 || dest.Height < 1) return;
            g.InterpolationMode = fino ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(img, dest, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }
        }

        void PaintCanvas(Graphics g)
        {
            int n = cv.ClientSize.Width;
            Render(g, work, n, !dragging);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var c = new Rectangle(1, 1, n - 3, n - 3);
            using (var p = new GraphicsPath())
            using (var b = new SolidBrush(Color.FromArgb(150, 25, 25, 25)))
            {
                p.AddRectangle(new Rectangle(0, 0, n, n)); p.AddEllipse(c);
                g.FillPath(b, p);                                                               // lo que Windows no muestra, oscurecido
            }
            using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 1.6f)) g.DrawEllipse(pen, c);
        }

        void PaintPreview(Graphics g)
        {
            int w = pv.Width, h = pv.Height;
            g.Clear(Brand.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
            const TextFormatFlags centro = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            using (var th = new Bitmap(Sc(192), Sc(192), PixelFormat.Format24bppRgb))
            {
                using (var tg = Graphics.FromImage(th)) Render(tg, work, th.Width, !dragging);

                var osc = new Rectangle(0, 0, Sc(150), h - 1);                                  // pantalla de inicio de sesion
                using (var p = Ui.Round(osc, Sc(8))) using (var b = new SolidBrush(Brand.Dark)) g.FillPath(b, p);
                Ui.Circle(g, th, new Rectangle(osc.X + (osc.Width - Sc(84)) / 2, Sc(12), Sc(84), Sc(84)), Brand.Dark);
                TextRenderer.DrawText(g, user, fName, new Rectangle(osc.X + Sc(6), Sc(101), osc.Width - Sc(12), Sc(22)), Color.White, Brand.Dark, centro);
                TextRenderer.DrawText(g, "Inicio de sesión", fSmall, new Rectangle(osc.X, Sc(125), osc.Width, Sc(18)), Color.FromArgb(150, 150, 150), Brand.Dark, centro);

                var cla = new Rectangle(Sc(160), 0, w - Sc(160) - 1, h - 1);                    // menu Inicio y Configuracion
                using (var p = Ui.Round(cla, Sc(8))) using (var b = new SolidBrush(Brand.Panel)) g.FillPath(b, p);
                Ui.Circle(g, th, new Rectangle(cla.X + (cla.Width - Sc(48)) / 2, Sc(14), Sc(48), Sc(48)), Brand.Panel);
                Ui.Circle(g, th, new Rectangle(cla.X + (cla.Width - Sc(32)) / 2, Sc(76), Sc(32), Sc(32)), Brand.Panel);
                TextRenderer.DrawText(g, "Menú Inicio", fSmall, new Rectangle(cla.X, Sc(125), cla.Width, Sc(18)), Color.FromArgb(110, 110, 110), Brand.Panel, centro);
            }
        }
    }

    // ============================================================ IMAGEN DE LA CUENTA DE USUARIO
    // Windows 10/11 lee la imagen de HKLM\...\AccountPicture\Users\<SID> (valores ImageNN -> ruta de un JPG de NN x NN)
    // y guarda los archivos en C:\Users\Public\AccountPictures\<SID>.
    static class UserPic
    {
        const string KeyBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\";
        static readonly int[] Sizes = { 32, 40, 48, 64, 96, 192, 200, 208, 240, 424, 448, 1080 };

        public static string DefaultPicture
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\User Account Pictures\user.png"); }
        }

        static string PicDir(string sid)
        {
            string pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (string.IsNullOrEmpty(pub)) pub = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), @"Users\Public");
            return Path.Combine(pub, "AccountPictures", sid);
        }

        // La imagen actual mas grande que exista, o null si la cuenta no tiene
        public static string Current(string sid)
        {
            try
            {
                using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hk.OpenSubKey(KeyBase + sid))
                {
                    if (k == null) return null;
                    string best = null; int bestN = 0;
                    foreach (var n in k.GetValueNames())
                    {
                        int v; if (!n.StartsWith("Image", StringComparison.OrdinalIgnoreCase) || !int.TryParse(n.Substring(5), out v)) continue;
                        string f = Convert.ToString(k.GetValue(n));
                        if (v > bestN && File.Exists(f)) { bestN = v; best = f; }
                    }
                    return best;
                }
            }
            catch { return null; }
        }

        // src: imagen ya encuadrada (cuadrada) que sale del editor
        public static void Apply(string sid, Bitmap src)
        {
            string dir = PicDir(sid); Directory.CreateDirectory(dir);
            string id = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
            var paths = new Dictionary<int, string>();
            ImageCodecInfo jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var ep = new EncoderParameters(1))
            using (var ia = new ImageAttributes())
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                ia.SetWrapMode(WrapMode.TileFlipXY);                                    // sin borde oscuro al reescalar
                int side = Math.Min(src.Width, src.Height), x = (src.Width - side) / 2, y = (src.Height - side) / 2;
                foreach (int n in Sizes)
                {
                    string dest = Path.Combine(dir, id + "-Image" + n + ".jpg");
                    using (var bmp = new Bitmap(n, n, PixelFormat.Format24bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SmoothingMode = SmoothingMode.HighQuality;
                        g.DrawImage(src, new Rectangle(0, 0, n, n), x, y, side, side, GraphicsUnit.Pixel, ia);
                        bmp.Save(dest, jpg, ep);
                    }
                    paths[n] = dest;
                }
            }
            using (var k = OpenKey(sid))
                foreach (var p in paths) k.SetValue("Image" + p.Key, p.Value, RegistryValueKind.String);
            // las imagenes anteriores ya no se usan
            foreach (var f in Directory.GetFiles(dir)) if (!Path.GetFileName(f).StartsWith(id, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(f); } catch { } }
        }

        public static void Remove(string sid)
        {
            bool exists;
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = hk.OpenSubKey(KeyBase + sid)) exists = k != null;
            if (exists)
            {
                using (var k = OpenKey(sid))
                    foreach (var n in k.GetValueNames()) if (n.StartsWith("Image", StringComparison.OrdinalIgnoreCase)) k.DeleteValue(n, false);
                try { using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) hk.DeleteSubKey(KeyBase + sid, false); } catch { }   // si no deja, queda vacia: mismo efecto
            }
            string dir = PicDir(sid);
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
        }

        // Carga la imagen ya derecha: las fotos de celular traen el giro en el dato EXIF de orientacion
        public static Bitmap Load(string path)
        {
            if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) using (var ic = new Icon(path, 256, 256)) return ic.ToBitmap();
            using (var fs = File.OpenRead(path))
            using (var im = Image.FromStream(fs))
            {
                int o = 1;
                try { if (Array.IndexOf(im.PropertyIdList, 0x0112) >= 0) o = im.GetPropertyItem(0x0112).Value[0]; } catch { }
                var b = new Bitmap(im);
                RotateFlipType[] giro = { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                                          RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
                if (o >= 2 && o <= 8) b.RotateFlip(giro[o]);
                return b;
            }
        }

        // Busca caras con el detector que trae Windows 10/11 (Windows.Media.FaceAnalysis, via PowerShell) y devuelve la mas grande,
        // en fracciones 0..1 de la imagen. En Windows anteriores, o si no hay cara, devuelve false.
        public static bool FindFace(string file, out RectangleF face)
        {
            face = RectangleF.Empty;
            const string script = @"
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Media.FaceAnalysis.FaceDetector,Windows.Media.FaceAnalysis,ContentType=WindowsRuntime]
$m=[System.WindowsRuntimeSystemExtensions].GetMethods()|?{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'}|select -First 1
function Aw($op,$t){ $k=$m.MakeGenericMethod($t).Invoke($null,@($op)); $k.Wait(15000)|Out-Null; $k.Result }
$f=Aw ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
$s=Aw ($f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$dec=Aw ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($s)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bmp=Aw ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$g=[Windows.Graphics.Imaging.SoftwareBitmap]::Convert($bmp,[Windows.Graphics.Imaging.BitmapPixelFormat]::Gray8)
$det=Aw ([Windows.Media.FaceAnalysis.FaceDetector]::CreateAsync()) ([Windows.Media.FaceAnalysis.FaceDetector])
$faces=Aw ($det.DetectFacesAsync($g)) ([System.Collections.Generic.IList[Windows.Media.FaceAnalysis.DetectedFace]])
'IMG|' + $bmp.PixelWidth + '|' + $bmp.PixelHeight
foreach($x in $faces){ $b=$x.FaceBox; 'FACE|' + $b.X + '|' + $b.Y + '|' + $b.Width + '|' + $b.Height }
";
            string err; string o = Ps.Out("$path='" + Ps.Q(file) + "';" + script, 25000, out err);
            double w = 0, h = 0, best = 0;
            foreach (string line in o.Split('\n'))
            {
                string[] p = line.Trim().Split('|'); double a, b, c, d;
                if (p.Length == 3 && p[0] == "IMG") { double.TryParse(p[1], out w); double.TryParse(p[2], out h); }
                else if (p.Length == 5 && p[0] == "FACE" && w > 0 && h > 0 && double.TryParse(p[1], out a) && double.TryParse(p[2], out b) && double.TryParse(p[3], out c) && double.TryParse(p[4], out d) && c * d > best)
                {
                    best = c * d; face = new RectangleF((float)(a / w), (float)(b / h), (float)(c / w), (float)(d / h));
                }
            }
            return best > 0;
        }

        // La clave de cada usuario suele ser escribible solo por SYSTEM: si el acceso normal falla,
        // se abre con el privilegio de restauracion (no cambia dueño ni permisos de la clave).
        static RegistryKey OpenKey(string sid)
        {
            try
            {
                using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    return hk.CreateSubKey(KeyBase + sid);
            }
            catch (Exception ex)
            {
                if (!(ex is UnauthorizedAccessException) && !(ex is System.Security.SecurityException)) throw;
            }
            Enable("SeBackupPrivilege"); Enable("SeRestorePrivilege");
            IntPtr h; int disp;
            int rc = RegCreateKeyEx(new UIntPtr(0x80000002u), KeyBase + sid, 0, null, 4 /*REG_OPTION_BACKUP_RESTORE*/, 0xF003F | 0x100 /*KEY_ALL_ACCESS | KEY_WOW64_64KEY*/, IntPtr.Zero, out h, out disp);
            if (rc != 0) throw new System.ComponentModel.Win32Exception(rc);
            return RegistryKey.FromHandle(new Microsoft.Win32.SafeHandles.SafeRegistryHandle(h, true), RegistryView.Registry64);
        }

        static void Enable(string priv)
        {
            IntPtr tok;
            if (!OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle, 0x28 /*ADJUST | QUERY*/, out tok)) throw new System.ComponentModel.Win32Exception();
            try
            {
                var tp = new TokPriv { Count = 1, Attr = 2 /*SE_PRIVILEGE_ENABLED*/ };
                if (!LookupPrivilegeValue(null, priv, out tp.Luid)) throw new System.ComponentModel.Win32Exception();
                if (!AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) || System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 0)
                    throw new UnauthorizedAccessException("No se pudo activar el privilegio " + priv + " (¿la Caja corre como administrador?).");
            }
            finally { CloseHandle(tok); }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
        struct TokPriv { public int Count; public long Luid; public int Attr; }

        [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int RegCreateKeyEx(UIntPtr hKey, string subKey, int reserved, string cls, int options, int sam, IntPtr sec, out IntPtr result, out int disposition);
        [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokPriv newState, int len, IntPtr prev, IntPtr retLen);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
    }
}
