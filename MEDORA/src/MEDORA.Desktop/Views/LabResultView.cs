using System.Data;
using MEDORA.Core.Imaging;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Laboratuvar sonuç girişi: numune iş akışı (alındı → kabul → sonuç → onay), Code128 barkod etiketi, sonuç tablosu.
/// Bayrak (H/L/N) servis tarafında cinsiyete göre referans aralığıyla hesaplanır; ekran yalnız gösterir.
/// </summary>
public sealed class LabResultView : UserControl, IWorkspaceView
{
    private readonly int _orderId;
    private string _status, _sampleNo;
    private bool _dirty;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private readonly Label _title = new() { AutoSize = true, Font = Theme.Title };
    private readonly Label _meta = new() { AutoSize = true, Tag = "muted" };
    private readonly Badge _badge = new();
    private readonly FlowLayoutPanel _bar = new() { Dock = DockStyle.Top, Height = 46, WrapContents = false, Padding = new Padding(0, 6, 0, 0), Tag = "bg" };
    private DataTable _data;

    public string TabTitle => L.T("a.enterResults") + " · " + _sampleNo;
    public bool HasUnsavedChanges => _dirty;

    public LabResultView(int orderId)
    {
        _orderId = orderId;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        var head = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, FlowDirection = FlowDirection.TopDown, Tag = "bg" };
        var line = new FlowLayoutPanel { AutoSize = true, Tag = "bg", Margin = new Padding(0) };
        _badge.Margin = new Padding(12, 8, 0, 0);
        line.Controls.Add(_title); line.Controls.Add(_badge);
        head.Controls.Add(line); head.Controls.Add(_meta);
        Grid.Style(_grid);
        _grid.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) _dirty = true; };
        _grid.CellBeginEdit += (_, e) => { if (_grid.Columns[e.ColumnIndex].Name != "Entry") e.Cancel = true; };
        var card = ViewKit.Card("v.labResults", "flask", _grid);
        Controls.Add(card); Controls.Add(_bar); Controls.Add(head);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private void Btn(string key, ButtonKind kind, Action run)
    {
        var b = new FlatButton { Text = L.T(key), Kind = kind, Margin = new Padding(0, 0, 8, 0) }; b.FitWidth();
        b.Click += (_, _) => run();
        _bar.Controls.Add(b);
    }

    public void RefreshData()
    {
        dynamic o = App.Run(FindForm(), () => App.S.Lab.Order(App.User, _orderId), null);
        if (o == null) return;
        var d = (IDictionary<string, object>)o;
        _status = (string)d["Status"]; _sampleNo = (string)d["SampleNo"];
        _title.Text = $"{d["PatientName"]} · {_sampleNo}";
        _meta.Text = $"{d["PatientNo"]} · {App.ChoiceText((string)d["Gender"])} · {L.T("col.SampleType")}: {d["SampleType"]} · {L.T("d.pacs.orderedBy")}: {d["OrderedByName"]} · {ViewKit.When(d["OrderedAt"])}";
        _badge.Set(App.ChoiceText(_status), Theme.StatusColor(_status));

        _bar.Controls.Clear();
        var u = App.User;
        var canEnter = u.Has("lab.edit") && _status is "Accepted" or "Resulted";
        if (canEnter) Btn("d.saveResults", ButtonKind.Primary, () => SaveResults());
        if (_status == "Ordered" && (u.Has("lab.edit") || u.Has("nursing.edit"))) Btn("a.collect", ButtonKind.Secondary, () => Do(() => App.S.Lab.Collect(App.User, _orderId)));
        if (_status == "Collected" && u.Has("lab.edit")) Btn("a.accept", ButtonKind.Primary, () => Do(() => App.S.Lab.Accept(App.User, _orderId)));
        if (_status is "Ordered" or "Collected" or "Accepted" && u.Has("lab.edit")) Btn("a.rejectSample", ButtonKind.Danger, Reject);
        if (_status == "Resulted" && u.Has("lab.approve")) Btn("a.approveLab", ButtonKind.Primary, () => { if (_dirty) { MessageBox.Show(FindForm(), L.T("common.unsaved"), "MEDORA"); return; } Do(() => App.S.Lab.Approve(App.User, _orderId)); });
        if (_status is "Resulted" or "Approved")
            Btn("a.labReport", ButtonKind.Ghost, () =>
            {
                var pdf = App.Run(FindForm(), () => App.S.Lab.ResultPdf(App.User, _orderId, App.S.System.Logo(), L.IsEn ? App.S.System.Setting("hospital.nameEn") : App.S.System.Setting("hospital.name")), null);
                if (pdf != null) FileOut.Offer(this, $"MEDORA_Lab_{_sampleNo}.pdf", pdf);
            });
        Btn("a.barcode", ButtonKind.Ghost, () =>
        {
            var png = BarcodeLabel.Render(_sampleNo, $"{d["SampleType"]} {AppointmentService.ToLocal((DateTime)d["OrderedAt"]):dd.MM.yyyy HH:mm}");
            using var f = new ImagePreview(_sampleNo + ".png", png); f.ShowDialog(this);
        });

        var t = App.Run(FindForm(), () => App.S.Lab.Results(App.User, _orderId), null);
        if (t == null) return;
        t.Columns.Add("Entry", typeof(string));
        t.Columns.Add("Reference", typeof(string));
        foreach (DataRow r in t.Rows)
        {
            r["Entry"] = r["ValueNumeric"] is decimal v ? v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : r["ValueText"] as string ?? "";
            r["Reference"] = r["RefLow"] is decimal lo && r["RefHigh"] is decimal hi ? $"{lo:0.##} – {hi:0.##}" : "";
        }
        _data = t;
        GridBinder.Bind(_grid, t, new[] { "ValueNumeric", "ValueText", "RefLow", "RefHigh", "Version" });
        _grid.ReadOnly = !canEnter;
        foreach(DataGridViewColumn column in _grid.Columns) column.ReadOnly=true;
        _grid.EditMode=DataGridViewEditMode.EditOnEnter;
        if (_grid.Columns.Contains("Entry"))
        {
            var c = _grid.Columns["Entry"];
            c.ReadOnly = !canEnter; c.DisplayIndex = Math.Min(4, _grid.Columns.Count - 1);
            c.DefaultCellStyle.BackColor = canEnter ? Theme.AccentSoft : Theme.Surface;
            c.HeaderText = L.T("col.Value");
        }
        if (_grid.Columns.Contains("Reference")) _grid.Columns["Reference"].HeaderText = L.T("col.Reference");
        _grid.CellFormatting -= FlagColor; _grid.CellFormatting += FlagColor;
        _dirty = false;
        Theme.ApplyTo(_bar);
    }

    private void FlagColor(object s, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || _grid.Columns[e.ColumnIndex].DataPropertyName != "Flag") return;
        var f = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value as string;
        e.CellStyle.ForeColor = f is "H" or "L" ? Theme.Danger : Theme.Text;
        e.CellStyle.Font = f is "H" or "L" ? Theme.Bold : Theme.Base;
    }

    private void Do(Action a) { if (App.Run(FindForm(), a)) { Toast.Show(FindForm(), L.T("common.done")); App.MarkChanged(); RefreshData(); } }

    private void Reject()
    {
        var def = new Data.Workspace.ActionDef
        {
            Code = "rejectSample", LabelKey = "a.rejectSample", Permission = "lab.edit", Style = Data.Workspace.ActionStyle.Danger,
            Fields = new[] { new Data.Workspace.FieldDef { Name = "Reason", LabelKey = "f.Reason", Type = Data.Workspace.FieldType.Multiline, Required = true, MaxLength = 300 } },
            Run = c => { c.S.Lab.Reject(c.User, _orderId, c.Str("Reason")); return Data.Workspace.ActionResult.Msg("common.done"); },
        };
        if (ActionDialog.Execute(this, def, Data.Workspace.WorkspaceCatalog.ContextRow(_orderId, 0)) != null) RefreshData();
    }

    private bool SaveResults()
    {
        if (_data == null || !_grid.EndEdit()) return false;
        var values = _data.Rows.Cast<DataRow>().Where(r => !string.IsNullOrWhiteSpace(r["Entry"] as string)).Select(r => new LabValue(Convert.ToInt32(r["LabTestId"]), ((string)r["Entry"]).Trim(), Convert.ToInt32(r["Version"]))).ToList();
        if (values.Count == 0) { MessageBox.Show(FindForm(), L.T("err.validation"), "MEDORA"); return false; }
        if (!App.Run(FindForm(), () => App.S.Lab.EnterResults(App.User, _orderId, values))) return false;
        _dirty = false;
        Toast.Show(FindForm(), L.T("msg.saved"));
        App.MarkChanged(); RefreshData();
        return true;
    }

    public bool Save() { if (_status is "Accepted" or "Resulted" && App.User.Has("lab.edit")) { return SaveResults(); } return false; }
}
