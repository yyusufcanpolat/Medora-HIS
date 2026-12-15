using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>Sistem ayarları: kurum bilgileri, güvenlik politikası, yedekleme/SLA ayarları (sunucuda doğrulanır), kurum logosu ve servis sağlığı.</summary>
public sealed class SystemView : UserControl, IWorkspaceView
{
    private readonly DataGridView _settings = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _health = new() { Dock = DockStyle.Fill };
    private readonly PictureBox _logo = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private DataTable _data;
    private bool _dirty;

    public string TabTitle => L.T("v.settings");
    public bool HasUnsavedChanges => _dirty;

    public SystemView()
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        Grid.Style(_settings); Grid.Style(_health);
        var canEdit = App.User.Has("system.edit");
        _settings.CellBeginEdit += (_, e) => { if (!canEdit || _settings.Columns[e.ColumnIndex].DataPropertyName != "Value") e.Cancel = true; };
        _settings.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) _dirty = true; };

        var sBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Tag = "surface" };
        if (canEdit)
        {
            var save = new FlatButton { Text = L.T("common.save"), Kind = ButtonKind.Primary, IconName = "check" }; save.FitWidth();
            save.Click += (_, _) => Save();
            sBar.Controls.Add(save);
        }
        sBar.Controls.Add(new Label { Text = L.T("d.sys.settingsHint"), AutoSize = true, Tag = "muted", Margin = new Padding(10, 10, 0, 0) });
        var sCard = ViewKit.Card("v.settings", "gear"); sCard.Controls.Add(_settings); sCard.Controls.Add(sBar);

        var lBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Tag = "surface" };
        if (canEdit)
        {
            var up = new FlatButton { Text = L.T("d.sys.uploadLogo"), IconName = "plus" }; up.FitWidth();
            up.Click += (_, _) => UploadLogo();
            lBar.Controls.Add(up);
        }
        var lCard = ViewKit.Card("d.sys.logo", "image"); lCard.Controls.Add(_logo); lCard.Controls.Add(lBar);

        var hBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Tag = "surface" };
        var check = new FlatButton { Text = L.T("d.sys.checkHealth"), IconName = "refresh" }; check.FitWidth();
        check.Click += (_, _) => LoadHealth(true);
        hBar.Controls.Add(check);
        var hCard = ViewKit.Card("d.systemHealth", "shield"); hCard.Controls.Add(_health); hCard.Controls.Add(hBar);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, Tag = "bg", Margin = new Padding(0) };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 40)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        right.Controls.Add(lCard, 0, 0); right.Controls.Add(hCard, 0, 1);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Tag = "bg" };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        layout.Controls.Add(sCard, 0, 0); layout.Controls.Add(right, 1, 0);
        Controls.Add(layout);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    public void RefreshData()
    {
        var s = App.Run(FindForm(), () => App.S.System.Settings(App.User), null);
        if (s == null) return;
        _data = new DataTable();
        _data.Columns.Add("Key"); _data.Columns.Add("Setting"); _data.Columns.Add("Value"); _data.Columns.Add("Original");
        foreach (var k in SystemService.EditableSettings)
        {
            s.TryGetValue(k, out var v);
            _data.Rows.Add(k, L.Has("set." + k) ? L.T("set." + k) : k, v ?? "", v ?? "");
        }
        GridBinder.Bind(_settings, _data, new[] { "Key", "Original" });
        _settings.ReadOnly = !App.User.Has("system.edit");
        if (_settings.Columns.Contains("Value")) { _settings.Columns["Value"].Width = 380; _settings.Columns["Value"].DefaultCellStyle.BackColor = App.User.Has("system.edit") ? Theme.AccentSoft : Theme.Surface; }
        if (_settings.Columns.Contains("Setting")) _settings.Columns["Setting"].Width = 300;
        _dirty = false;
        var logo = App.Run(FindForm(), () => App.S.System.Logo(), null);
        var old = _logo.Image; _logo.Image = logo == null ? Icons.Bitmap("heart", 96, Theme.Gold) : ViewKit.FromBytes(logo); old?.Dispose();
        LoadHealth(false);
    }

    private void LoadHealth(bool record)
    {
        var items = App.Run(FindForm(), () => App.S.System.Health(App.User, record), new List<HealthItem>());
        var t = new DataTable(); t.Columns.Add("Component"); t.Columns.Add("Status"); t.Columns.Add("LatencyMs", typeof(int)); t.Columns.Add("Detail");
        foreach (var i in items) t.Rows.Add(L.Has("health." + i.Component) ? L.T("health." + i.Component) : i.Component, i.Ok ? "Active" : "Failed", (object)i.LatencyMs ?? DBNull.Value, i.Detail);
        GridBinder.Bind(_health, t);
    }

    public bool Save()
    {
        if (!App.User.Has("system.edit") || _data == null) return false;
        _settings.EndEdit();
        var changed = _data.Rows.Cast<DataRow>().Where(r => (string)r["Value"] != (string)r["Original"]).ToList();
        if (!App.Run(FindForm(), () => App.S.System.SaveSettings(App.User, changed.ToDictionary(r => (string)r["Key"], r => (string)r["Value"])))) return false;
        _dirty = false;
        Toast.Show(FindForm(), L.T("msg.saved") + $" ({changed.Count})");
        RefreshData();
        return true;
    }

    private void UploadLogo()
    {
        using var d = new OpenFileDialog { Filter = "PNG/JPEG|*.png;*.jpg;*.jpeg" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (new FileInfo(d.FileName).Length > 2 * 1024 * 1024) { MessageBox.Show(FindForm(), L.T("err.file.size", 2), "MEDORA"); return; }
        var bytes = File.ReadAllBytes(d.FileName);
        if (App.Run(FindForm(), () => App.S.System.UploadLogo(App.User, Path.GetFileName(d.FileName), bytes))) { App.ReloadLogo(); Toast.Show(FindForm(), L.T("msg.saved")); RefreshData(); }
    }
}
