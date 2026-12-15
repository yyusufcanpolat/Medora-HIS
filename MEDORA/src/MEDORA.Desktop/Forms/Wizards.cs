using MEDORA.Core.Localization;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Data.Setup;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Forms;

/// <summary>
/// Adım adım sihirbaz kabuğu: üstte adım göstergesi, ortada adım paneli, altta Geri / İleri / İptal.
/// Her adımın "İleri" denetimi iş mantığı sınıfına (SetupWizardModel, SystemService) devredilir; arayüz yalnız alan toplar.
/// </summary>
public abstract class WizardForm : Form
{
    protected sealed record Step(string TitleKey, Control Body, Func<bool> Leave);
    private readonly List<Step> _steps = new();
    private readonly Panel _host = new() { Dock = DockStyle.Fill, Padding = new Padding(24, 12, 24, 8) };
    private readonly Label _title = new() { Dock = DockStyle.Top, Height = 34, Font = Theme.H2, Padding = new Padding(24, 10, 24, 0), Tag = "keep" };
    private readonly Label _crumbs = new() { Dock = DockStyle.Top, Height = 26, Font = Theme.Small, Padding = new Padding(24, 4, 24, 0) };
    protected readonly Label Error = new() { Dock = DockStyle.Bottom, Height = 44, ForeColor = Theme.Danger, Padding = new Padding(24, 0, 24, 0), Tag = "keep" };
    protected readonly FlatButton Back = new() { Width = 110 }, Next = new() { Kind = ButtonKind.Primary, Width = 150 }, Cancel = new() { Width = 110 };
    private int _index;

    protected WizardForm(string titleKey)
    {
        Text = "MEDORA · " + L.T(titleKey); StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; Font = Theme.Base; ClientSize = new Size(680, 520); BackColor = Theme.Surface; ForeColor = Theme.Text;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10) };
        Back.Text = L.T("wiz.back"); Cancel.Text = L.T("common.cancel");
        buttons.Controls.Add(Next); buttons.Controls.Add(Back); buttons.Controls.Add(Cancel);
        var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Theme.Sidebar };
        header.Controls.Add(new Label { Text = "MEDORA", ForeColor = Color.White, Font = Theme.Brand, AutoSize = true, Location = new Point(22, 8), Tag = "keep" });
        header.Controls.Add(new Label { Text = L.T(titleKey), ForeColor = Theme.SidebarText, Font = Theme.Small, AutoSize = true, Location = new Point(25, 38), Tag = "keep" });
        Controls.Add(_host); Controls.Add(Error); Controls.Add(_title); Controls.Add(_crumbs); Controls.Add(header); Controls.Add(buttons);
        Back.Click += (_, _) => Go(_index - 1);
        Next.Click += (_, _) => Forward();
        Cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        CancelButton = Cancel;
    }

    protected void AddStep(string titleKey, Control body, Func<bool> leave) => _steps.Add(new Step(titleKey, body, leave));

    protected void Start() { Theme.ApplyTo(this); Go(0); }

    private void Forward()
    {
        Error.Text = "";
        var s = _steps[_index];
        bool ok;
        Cursor = Cursors.WaitCursor;
        try { ok = s.Leave?.Invoke() ?? true; }
        catch (Exception ex) { ok = false; Error.Text = App.Message(ex); }
        finally { Cursor = Cursors.Default; }
        if (!ok) return;
        if (_index == _steps.Count - 1) { DialogResult = DialogResult.OK; Close(); return; }
        Go(_index + 1);
    }

    protected void Go(int i)
    {
        if (i < 0 || i >= _steps.Count) return;
        _index = i;
        _host.Controls.Clear();
        var s = _steps[i];
        s.Body.Dock = DockStyle.Fill;
        _host.Controls.Add(s.Body);
        _title.Text = L.T(s.TitleKey);
        _crumbs.Text = string.Join("   ›   ", _steps.Select((x, n) => (n == i ? "● " : "○ ") + L.T(x.TitleKey)));
        Back.Enabled = i > 0 && !Locked;
        Next.Text = i == _steps.Count - 1 ? L.T("wiz.finish") : L.T("wiz.next");
        Error.Text = "";
        OnStepShown(i);
    }

    /// <summary>İşlem yapıldıktan sonra geri dönülmesin (ör. kurulum tamamlandı).</summary>
    protected bool Locked { get; set; }
    protected virtual void OnStepShown(int index) { }

    protected static Panel Page(params Control[] rows)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        foreach (var r in rows) { r.Margin = new Padding(0, 4, 0, 6); p.Controls.Add(r); }
        return p;
    }
    protected static Label Caption(string key) => new() { Text = L.T(key), AutoSize = true, Font = Theme.Bold };
    protected static Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(600, 0), ForeColor = Theme.Muted };
    protected static string Errors(IEnumerable<string> keys) => string.Join(Environment.NewLine, keys.Select(k => L.T(k)));
}

/// <summary>Grafik kurulum sihirbazı: SQL bağlantısı → hedef → onay → kurulum ve tek seferlik yönetici parolası.</summary>
public sealed class SetupWizardForm : WizardForm
{
    private readonly SetupWizardModel _m = new();
    private readonly string _settingsPath;
    private readonly ComboBox _server = new() { Width = 420, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly TextBox _user = new() { Width = 260 }, _pass = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly RadioButton _win = new() { AutoSize = true, Checked = true }, _sql = new() { AutoSize = true };
    private readonly TextBox _db = new() { Width = 260 }, _dir = new() { Width = 420 };
    private readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535, Width = 120 };
    private readonly CheckBox _training = new() { AutoSize = true };
    private readonly Label _probe = Note(""), _summary = Note(""), _result = Note("");
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 600, Height = 160 };
    private readonly TextBox _secret = new() { ReadOnly = true, Width = 300, Font = new Font("Consolas", 12f), Visible = false };
    public bool Installed { get; private set; }

    public SetupWizardForm(string settingsPath) : base("wiz.setup.title")
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _settingsPath = settingsPath;
        // Bu bilgisayarda bulunan SQL Server örnekleri önerilir (kayıt defteri); kullanıcı başka bir ad da yazabilir
        var found = ConnectionDiagnostics.DetectServers();
        _server.Items.AddRange(ConnectionDiagnostics.SuggestedServers());
        _server.Text = found.Length > 0 ? found[0] : _m.Server;
        _db.Text = _m.Database; _port.Value = _m.WebPort;
        _win.Text = L.T("wiz.setup.windowsAuth"); _sql.Text = L.T("wiz.setup.sqlAuth"); _training.Text = L.T("wiz.setup.training");
        void Auth() { _user.Enabled = _pass.Enabled = _sql.Checked; }
        _win.CheckedChanged += (_, _) => Auth(); Auth();

        AddStep("wiz.setup.s1", Page(Note(L.T("wiz.setup.s1.note")), Caption("wiz.setup.server"), _server, _win, _sql, Caption("wiz.setup.user"), _user, Caption("wiz.setup.password"), _pass, _probe), () =>
        {
            Collect();
            var e = _m.ValidateConnection();
            if (e.Count > 0) { Error.Text = Errors(e); return false; }
            var info = _m.TestConnection();
            if (!info.Ok)
            {
                Error.Text = L.T("wiz.setup.connectFail") + Environment.NewLine + info.Error;
                return false;
            }
            _probe.Text = L.T("wiz.setup.connected", info.Version, info.Edition);
            return true;
        });
        AddStep("wiz.setup.s2", Page(Caption("wiz.setup.database"), _db, Note(L.T("wiz.setup.dbNote")), Caption("wiz.setup.dataDir"), _dir, Note(L.T("wiz.setup.dataDirNote")), Caption("wiz.setup.port"), _port, _training, Note(L.T("wiz.setup.trainingNote"))), () =>
        {
            Collect();
            var e = _m.ValidateTarget();
            if (e.Count > 0) { Error.Text = Errors(e); return false; }
            _summary.Text = L.T("wiz.setup.summary", _m.Server, _m.Database, string.IsNullOrWhiteSpace(_m.DataDirectory) ? L.T("wiz.setup.defaultDir") : _m.DataDirectory, _m.WebPort, _m.TrainingData ? L.T("common.yes") : L.T("common.no"), _settingsPath);
            return true;
        });
        AddStep("wiz.setup.s3", Page(_summary, Note(L.T("wiz.setup.safety"))), () =>
        {
            Locked = true; Back.Enabled = false; Next.Enabled = false; Cancel.Enabled = false; Application.DoEvents();
            try
            {
                var lines = new List<string>();
                var r = _m.Run(_settingsPath, line => { lines.Add(line); _log.Text = string.Join(Environment.NewLine, lines.TakeLast(200)); _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); Application.DoEvents(); });
                Installed = true;
                _result.Text = r.Install.SuperAdminCreated ? L.T("wiz.setup.adminOnce") : L.T("wiz.setup.adminExists");
                _secret.Text = r.Install.SuperAdminCreated ? r.Install.SuperAdminTempPassword : ""; _secret.Visible = r.Install.SuperAdminCreated;
                return true;
            }
            finally { Next.Enabled = true; Cancel.Enabled = !Installed; if (!Installed) { Locked = false; Back.Enabled = true; } }
        });
        AddStep("wiz.setup.s4", Page(Note(L.T("wiz.setup.done")), _result, _secret, Caption("wiz.setup.log"), _log), () => true);
        Start();
    }

    private void Collect()
    {
        _m.Server = _server.Text; _m.IntegratedSecurity = _win.Checked; _m.SqlUser = _user.Text; _m.SqlPassword = _pass.Text;
        _m.Database = _db.Text; _m.DataDirectory = _dir.Text; _m.WebPort = (int)_port.Value; _m.TrainingData = _training.Checked;
    }

    protected override void OnStepShown(int index) { if (index == 3) Cancel.Enabled = false; }
}

/// <summary>Geri yükleme sihirbazı (Sistem › Yedekler): yedek → parola ve içerik denetimi → YENİ veritabanı adı → onay → sonuç.
/// Canlı veritabanının veya var olan bir veritabanının üzerine asla yazılmaz.</summary>
public sealed class RestoreWizardForm : WizardForm
{
    private readonly string _archive;
    private readonly TextBox _pass = new() { Width = 300, UseSystemPasswordChar = true }, _target = new() { Width = 300 };
    private readonly Label _content = Note(""), _confirm = Note(""), _result = Note("");
    private BackupInspection _info;

    public RestoreWizardForm(string archivePath) : base("wiz.restore.title")
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _archive = archivePath;
        _target.Text = "MEDORA_GeriYukleme_" + DateTime.Now.ToString("yyyyMMdd_HHmm");
        AddStep("wiz.restore.s1", Page(Note(L.T("wiz.restore.s1.note", Path.GetFileName(archivePath))), Caption("f.Passphrase"), _pass), () =>
        {
            _info = App.S.System.InspectBackup(App.User, _archive, _pass.Text);
            _content.Text = L.T("wiz.restore.content", (_info.DatabaseBytes / 1024d / 1024d).ToString("0.0"), _info.FileCount) + Environment.NewLine + (_info.Manifest ?? "");
            return true;
        });
        AddStep("wiz.restore.s2", Page(_content, Caption("wiz.restore.target"), _target, Note(L.T("wiz.restore.targetNote"))), () =>
        {
            App.S.System.ValidateRestoreTarget(App.User, _target.Text.Trim());
            _confirm.Text = L.T("wiz.restore.confirm", Path.GetFileName(_archive), _target.Text.Trim());
            return true;
        });
        AddStep("wiz.restore.s3", Page(_confirm), () =>
        {
            Locked = true; Back.Enabled = false; Cancel.Enabled = false; Next.Enabled = false; Application.DoEvents();
            try { _result.Text = App.S.System.VerifyBackup(App.User, _archive, _pass.Text, false, _target.Text.Trim()) + Environment.NewLine + Environment.NewLine + L.T("wiz.restore.after", _target.Text.Trim()); _pass.Text = ""; return true; }
            catch { Locked = false; Back.Enabled = true; Cancel.Enabled = true; throw; }
            finally { Next.Enabled = true; }
        });
        AddStep("wiz.restore.s4", Page(_result), () => true);
        Start();
    }
}
