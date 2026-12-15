using System.Drawing.Drawing2D;
using MEDORA.Core.Localization;
using MEDORA.Data.Infrastructure;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Forms;

/// <summary>Personel girişi: kullanıcı adı (isim.soyad) veya kurumsal e-posta + parola. Hasta hesapları bu ekrandan giremez.</summary>
public sealed class LoginForm : Form
{
    private readonly TextBox _user = new() { Font = new Font("Segoe UI", 11f), MaxLength = 150 };
    private readonly TextBox _pass = new() { Font = new Font("Segoe UI", 11f), UseSystemPasswordChar = true, MaxLength = 128 };
    private readonly Label _error = new() { ForeColor = Theme.Danger, AutoSize = false, Height = 44, Tag = "keep" };
    private readonly Label _caps = new() { ForeColor = Theme.Warning, AutoSize = true, Tag = "keep", Visible = false };
    private readonly FlatButton _login = new() { Kind = ButtonKind.Primary, Height = 42 };
    private readonly LinkLabel _recover = new() { AutoSize = true };
    private readonly LangSwitch _lang = new();
    private readonly Label _title = new() { Font = Theme.Title, AutoSize = true };
    private readonly Label _lead = new() { AutoSize = true, Tag = "muted" };
    private readonly Label _lUser = new() { AutoSize = true, Font = Theme.Bold };
    private readonly Label _lPass = new() { AutoSize = true, Font = Theme.Bold };
    private readonly Panel _brand = new() { Dock = DockStyle.Left, Width = 380 };

    public UserContext Result { get; private set; }

    public LoginForm()
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        Text = "MEDORA"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        ClientSize = new Size(900, 540); Font = Theme.Base; BackColor = Color.White; KeyPreview = true; Icon = MainForm.MakeIcon();
        _brand.Paint += PaintBrand;
        var right = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
        _lang.Location = new Point(520 - 118 - 24, 20); right.Controls.Add(_lang);
        int y = 96;
        void Add(Control c, int h = 0, int gap = 8) { c.Location = new Point(56, y); if (c is not Label { AutoSize: true } && c is not LinkLabel) c.Width = 408; right.Controls.Add(c); y += (h > 0 ? h : c.Height) + gap; }
        Add(_title, 36, 2); Add(_lead, 22, 30);
        Add(_lUser, 20, 6); Add(_user, 0, 16);
        Add(_lPass, 20, 6); Add(_pass, 0, 2); Add(_caps, 18, 10);
        Add(_login, 44, 6); Add(_error, 40, 2);
        Add(_recover, 20);
        _title.Font = new Font("Georgia", 20f); _title.ForeColor = Theme.Navy;
        _lead.ForeColor = Theme.Muted;
        _recover.LinkColor = Theme.GoldDark; _recover.ActiveLinkColor = Theme.Gold; _recover.LinkBehavior = LinkBehavior.HoverUnderline;
        Controls.Add(right); Controls.Add(_brand);
        AcceptButton = _login;
        _login.Click += (_, _) => DoLogin();
        _pass.KeyUp += (_, _) => _caps.Visible = IsKeyLocked(Keys.CapsLock);
        _recover.LinkClicked += (_, _) => { using var f = new RecoveryForm(_user.Text); f.ShowDialog(this); };
        _lang.Changed += _ => Localize();
        Localize();
    }

    private void Localize()
    {
        _title.Text = L.T("d.login.title"); _lead.Text = L.T("d.login.lead");
        _lUser.Text = L.T("d.login.user"); _lPass.Text = L.T("d.login.password");
        _login.Text = L.T("d.login.submit"); _recover.Text = L.T("d.login.recover"); _lang.Invalidate();
        _caps.Text = L.T("d.login.caps"); _brand.Invalidate();
    }

    private void PaintBrand(object sender, PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var r = _brand.ClientRectangle;
        using (var b = new LinearGradientBrush(r, Theme.Navy, Theme.Navy3, 70f)) g.FillRectangle(b, r);
        using (var ring = new Pen(Color.FromArgb(28, Theme.Gold), 1.2f))
            for (var i = 0; i < 4; i++) g.DrawEllipse(ring, r.Width - 150 + i * 18, r.Height - 170 + i * 18, 300 - i * 36, 300 - i * 36);
        // Ortalanmış marka: logo, MEDORA, ince altın çizgi, alt başlık
        var cx = r.Width / 2f;
        var logo = new RectangleF(cx - 32, 150, 64, 64);
        if (App.CustomLogo != null) g.DrawImage(App.CustomLogo, logo); else Icons.Logo(g, logo);
        using (var f = new Font("Georgia", 26f))
        {
            var text = "M E D O R A";
            var sz = g.MeasureString(text, f);
            using var br = new SolidBrush(Color.White);
            g.DrawString(text, f, br, cx - sz.Width / 2, 236);
        }
        using (var gold = new Pen(Theme.Gold, 1.4f)) g.DrawLine(gold, cx - 28, 292, cx + 28, 292);
        TextRenderer.DrawText(g, L.T("d.brand.subtitle"), Theme.Base, new Rectangle(40, 306, r.Width - 80, 44), Theme.GoldLight,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
    }

    private void DoLogin()
    {
        _error.Text = "";
        if (string.IsNullOrWhiteSpace(_user.Text) || _pass.TextLength == 0) { _error.Text = L.T("err.validation"); return; }
        _login.Enabled = false; Cursor = Cursors.WaitCursor;
        try
        {
            var r = App.S.Auth.Login(_user.Text.Trim(), _pass.Text, "Staff", "Desktop", Environment.MachineName, null, "MEDORA.Desktop");
            _pass.Clear();
            if (!r.Success) { _error.Text = L.Has(r.ErrorKey) ? L.T(r.ErrorKey, r.ErrorArgs) : L.T("err.login.invalid"); _pass.Focus(); return; }
            Result = r.Context;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) { _error.Text = App.Message(ex); }
        finally { _login.Enabled = true; Cursor = Cursors.Default; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

/// <summary>Zorunlu/isteğe bağlı parola değişikliği. Parola politikası sunucu tarafında uygulanır.</summary>
public sealed class ChangePasswordForm : Form
{
    private readonly TextBox _cur = new() { UseSystemPasswordChar = true, Width = 360, MaxLength = 128 };
    private readonly TextBox _new = new() { UseSystemPasswordChar = true, Width = 360, MaxLength = 128 };
    private readonly TextBox _new2 = new() { UseSystemPasswordChar = true, Width = 360, MaxLength = 128 };
    private readonly Label _err = new() { ForeColor = Theme.Danger, AutoSize = false, Width = 360, Height = 40, Tag = "keep" };

    public ChangePasswordForm(bool forced)
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        Text = L.T("web.pw.title"); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        ClientSize = new Size(420, forced ? 400 : 360); Font = Theme.Base; BackColor = Theme.Surface; ForeColor = Theme.Text;
        var y = 20;
        void Row(Control c, int h) { c.Location = new Point(30, y); Controls.Add(c); y += h; }
        if (forced) Row(new Label { Text = L.T("web.pw.must"), AutoSize = false, Width = 360, Height = 40, ForeColor = Theme.Warning, Tag = "keep" }, 44);
        Row(new Label { Text = L.T("web.pw.current"), AutoSize = true }, 22); Row(_cur, 34);
        Row(new Label { Text = L.T("web.pw.new"), AutoSize = true }, 22); Row(_new, 34);
        Row(new Label { Text = L.T("web.pw.confirm"), AutoSize = true }, 22); Row(_new2, 30);
        Row(new Label { Text = L.T("web.pw.rules"), AutoSize = false, Width = 360, Height = 36, Tag = "muted", ForeColor = Theme.Muted }, 38);
        Row(_err, 42);
        var ok = new FlatButton { Text = L.T("common.save"), Kind = ButtonKind.Primary, Width = 120, Location = new Point(270, y) };
        var cancel = new FlatButton { Text = forced ? L.T("d.logout") : L.T("common.cancel"), Width = 120, Location = new Point(140, y) };
        Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        ok.Click += (_, _) =>
        {
            _err.Text = "";
            if (_new.Text != _new2.Text) { _err.Text = L.T("err.pwMismatch"); return; }
            try { App.S.Auth.ChangePassword(App.User, _cur.Text, _new.Text); App.User.MustChangePassword = false; DialogResult = DialogResult.OK; Close(); }
            catch (Exception ex) { _err.Text = App.Message(ex); }
            finally { _cur.Clear(); _new.Clear(); _new2.Clear(); }
        };
        Theme.ApplyTo(this);
    }
}

/// <summary>Kurtarma kodu ile parola yenileme (kod BT yöneticisince yüz yüze verilir; e-posta/SMS yoktur).</summary>
public sealed class RecoveryForm : Form
{
    public RecoveryForm(string login)
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        Text = L.T("web.recover.title"); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        ClientSize = new Size(420, 380); Font = Theme.Base;
        var user = new TextBox { Width = 360, Text = login, MaxLength = 150 };
        var code = new TextBox { Width = 360, MaxLength = 40 };
        var p1 = new TextBox { Width = 360, UseSystemPasswordChar = true, MaxLength = 128 };
        var p2 = new TextBox { Width = 360, UseSystemPasswordChar = true, MaxLength = 128 };
        var err = new Label { ForeColor = Theme.Danger, Width = 360, Height = 40, Tag = "keep" };
        var y = 16;
        void Row(Control c, int h) { c.Location = new Point(30, y); Controls.Add(c); y += h; }
        Row(new Label { Text = L.T("d.recover.lead"), Width = 360, Height = 36, ForeColor = Theme.Muted }, 40);
        Row(new Label { Text = L.T("d.login.user"), AutoSize = true }, 22); Row(user, 32);
        Row(new Label { Text = L.T("web.recover.code"), AutoSize = true }, 22); Row(code, 32);
        Row(new Label { Text = L.T("web.pw.new"), AutoSize = true }, 22); Row(p1, 32);
        Row(new Label { Text = L.T("web.pw.confirm"), AutoSize = true }, 22); Row(p2, 30);
        Row(err, 40);
        var ok = new FlatButton { Text = L.T("common.save"), Kind = ButtonKind.Primary, Width = 120, Location = new Point(270, y) };
        Controls.Add(ok); AcceptButton = ok;
        ok.Click += (_, _) =>
        {
            if (p1.Text != p2.Text) { err.Text = L.T("err.pwMismatch"); return; }
            try { App.S.Auth.RecoverWithCode(user.Text.Trim(), code.Text.Trim(), p1.Text, "Desktop", null); MessageBox.Show(this, L.T("web.recover.done"), "MEDORA"); Close(); }
            catch (Exception ex) { err.Text = App.Message(ex); }
            finally { p1.Clear(); p2.Clear(); code.Clear(); }
        };
    }
}
