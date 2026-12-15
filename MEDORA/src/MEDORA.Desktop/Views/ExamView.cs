using System.Data;
using System.Text.Json;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Muayene ekranı: şikâyet/öykü/bulgu/tanı/plan, branşa özel şablon alanları, taslak kaydı (Ctrl+S, eşzamanlılık denetimli),
/// parola ile klinik imza, imza sonrası yalnız ek kayıt; muayeneden vital, laboratuvar, radyoloji, reçete ve konsültasyon istemi.
/// </summary>
public sealed class ExamView : UserControl, IWorkspaceView
{
    private readonly int _examId;
    private readonly Action<int> _openPatient;
    private int _patientId;
    private byte[] _rowVer;
    private string _status;
    private bool _loading, _dirty;
    private List<TemplateField> _template = new();
    private readonly Dictionary<string, Control> _tplInputs = new();
    private readonly Dictionary<string, TextBox> _std = new();
    private readonly Label _title = new() { AutoSize = true, Font = Theme.Title };
    private readonly Label _meta = new() { AutoSize = true, Tag = "muted" };
    private readonly Badge _badge = new();
    private readonly FlowLayoutPanel _editor = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Tag = "surface" };
    private readonly FlatButton _save = new() { Kind = ButtonKind.Secondary, IconName = "check" };
    private readonly FlatButton _sign = new() { Kind = ButtonKind.Primary, IconName = "shield" };
    private readonly FlatButton _addendum = new() { Kind = ButtonKind.Secondary, IconName = "plus" };
    private readonly FlowLayoutPanel _orders = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    private readonly DataGridView _addenda = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _vitals = new() { Dock = DockStyle.Fill };

    public string TabTitle => L.T("d.exam") + " #" + _examId;
    public bool HasUnsavedChanges => _dirty;

    public ExamView(int examId, Action<int> openPatient)
    {
        _examId = examId; _openPatient = openPatient;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        Grid.Style(_addenda); Grid.Style(_vitals);

        var head = new Panel { Dock = DockStyle.Top, Height = 70, Tag = "bg" };
        _title.Location = new Point(0, 0); _meta.Location = new Point(2, 36); _badge.Location = new Point(0, 0);
        head.Controls.Add(_title); head.Controls.Add(_meta);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, Width = 640, Tag = "bg", Padding = new Padding(0, 8, 0, 0) };
        _save.Text = L.T("d.saveDraft"); _sign.Text = L.T("a.signExam"); _addendum.Text = L.T("a.addAddendum");
        var openP = new FlatButton { Kind = ButtonKind.Ghost, IconName = "user", Text = L.T("a.openPatient") };
        foreach (var b in new[] { _sign, _save, _addendum, openP }) { b.FitWidth(); b.Margin = new Padding(8, 0, 0, 0); bar.Controls.Add(b); }
        bar.Controls.Add(_badge);
        head.Controls.Add(bar);
        _save.Click += (_, _) => Save();
        _sign.Click += (_, _) => SignExam();
        _addendum.Click += (_, _) => AddAddendum();
        openP.Click += (_, _) => _openPatient(_patientId);

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Tag = "bg" };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62)); split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        split.Controls.Add(ViewKit.Card("d.examForm", "stethoscope", _editor), 0, 0);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Tag = "bg", Margin = new Padding(0) };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 34)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 33)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        right.Controls.Add(ViewKit.Card("d.examOrders", "list", _orders), 0, 0);
        right.Controls.Add(ViewKit.Card("d.p.vitals", "activity", _vitals), 0, 1);
        right.Controls.Add(ViewKit.Card("d.addenda", "file", _addenda), 0, 2);
        split.Controls.Add(right, 1, 0);

        var ctxRow = () => WorkspaceCatalog.ContextRow(_examId, _patientId, _examId);
        foreach (var a in WorkspaceCatalog.ExamOrderActions().Where(a => App.User.Has(a.Permission)))
        {
            var b = new FlatButton { Text = L.T(a.LabelKey), Width = 260, Margin = new Padding(0, 0, 0, 6) };
            var act = a;
            b.Click += (_, _) => { if (ActionDialog.Execute(this, act, ctxRow()) != null) LoadSide(); };
            _orders.Controls.Add(b);
        }

        Controls.Add(split); Controls.Add(head);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    public void RefreshData()
    {
        if (_dirty && !App.Confirm(FindForm(), L.T("common.unsaved"))) return;
        dynamic e = App.Run(FindForm(), () => App.S.Clinical.GetExam(App.User, _examId), null);
        if (e == null) return;
        var d = (IDictionary<string, object>)e;
        _patientId = (int)d["PatientId"]; _rowVer = d["RowVer"] as byte[]; _status = (string)d["Status"];
        var header = App.Run(FindForm(), () => App.S.Patients.Get(App.User, _patientId), null);
        _title.Text = (header?.FullName ?? "") + " · " + L.Pick(d["SpecTr"] as string, d["SpecEn"] as string);
        _meta.Text = $"{d["DoctorName"]} · {ViewKit.When(d["StartedAt"])}" + (d["SignedAt"] is DateTime s ? $" · {L.T("d.signedAt")} {L.DateTimeText(s)}" : "");
        _badge.Set(App.ChoiceText(_status), Theme.StatusColor(_status));
        _template = App.Run(FindForm(), () => App.S.Clinical.TemplateFor((int)d["SpecialtyId"]), new List<TemplateField>());
        var values = string.IsNullOrEmpty(d["TemplateData"] as string) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>((string)d["TemplateData"]);
        BuildEditor(d, values);
        var signed = _status == "Signed";
        var mine = App.User.StaffType == "Doctor" || App.User.IsSuperAdmin;
        _save.Visible = !signed && mine && App.User.Has("exams.edit");
        _sign.Visible = !signed && mine && App.User.Has("exams.approve");
        _addendum.Visible = signed && mine && App.User.Has("exams.edit");
        _orders.Enabled = true;
        LoadSide();
        _dirty = false;
    }

    private void LoadSide()
    {
        var v = App.Run(FindForm(), () => App.S.Clinical.Vitals(App.User, _patientId, 10), null);
        if (v != null) GridBinder.Bind(_vitals, v);
        var a = App.Run(FindForm(), () => App.S.Clinical.Addenda(App.User, _examId), null);
        if (a != null) GridBinder.Bind(_addenda, a);
    }

    private void BuildEditor(IDictionary<string, object> d, Dictionary<string, string> values)
    {
        _loading = true;
        _editor.SuspendLayout();
        foreach (Control c in _editor.Controls) c.Dispose();
        _editor.Controls.Clear(); _std.Clear(); _tplInputs.Clear();
        var ro = _status == "Signed";
        var width = Math.Max(420, _editor.ClientSize.Width - 30);
        void Std(string name, int lines, int max)
        {
            _editor.Controls.Add(new Label { Text = L.T("f." + name) + (name is "Complaint" or "DiagnosisText" ? " *" : ""), AutoSize = true, Font = Theme.Bold, Margin = new Padding(0, 8, 0, 2) });
            var tb = new TextBox { Multiline = lines > 1, Height = lines > 1 ? 22 * lines : 28, Width = width, MaxLength = max, ScrollBars = lines > 1 ? ScrollBars.Vertical : ScrollBars.None, ReadOnly = ro, Text = d[name] as string ?? "" };
            tb.TextChanged += (_, _) => { if (!_loading) _dirty = true; };
            _std[name] = tb; _editor.Controls.Add(tb);
        }
        Std("Complaint", 3, 1000); Std("History", 4, 2000); Std("Findings", 4, 2000);
        Std("DiagnosisCode", 1, 10); Std("DiagnosisText", 1, 300); Std("PlanText", 4, 2000); Std("PatientSummary", 3, 1000);

        if (_template.Count > 0)
            _editor.Controls.Add(new Label { Text = L.T("d.templateFields"), AutoSize = true, Font = Theme.H2, Margin = new Padding(0, 16, 0, 4) });
        foreach (var f in _template)
        {
            values.TryGetValue(f.key, out var v);
            var label = L.Pick(f.tr, f.en) + (f.required ? " *" : "") + (f.min.HasValue || f.max.HasValue ? $" ({f.min}–{f.max})" : "");
            _editor.Controls.Add(new Label { Text = label, AutoSize = true, Font = Theme.Bold, Margin = new Padding(0, 8, 0, 2) });
            Control input = f.type switch
            {
                "select" => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Enabled = !ro },
                "bool" => new CheckBox { Text = L.T("common.yes"), AutoSize = true, Checked = v == "true", Enabled = !ro },
                _ => new TextBox { Width = f.type == "number" ? 160 : width, Text = v ?? "", ReadOnly = ro, MaxLength = 500 },
            };
            if (input is ComboBox cb)
            {
                cb.Items.Add(""); foreach (var o in f.options ?? Array.Empty<string>()) cb.Items.Add(o);
                cb.SelectedItem = v ?? "";
                cb.SelectedIndexChanged += (_, _) => { if (!_loading) _dirty = true; };
            }
            if (input is CheckBox chk) chk.CheckedChanged += (_, _) => { if (!_loading) _dirty = true; };
            if (input is TextBox t) t.TextChanged += (_, _) => { if (!_loading) _dirty = true; };
            _tplInputs[f.key] = input; _editor.Controls.Add(input);
        }
        _editor.ResumeLayout();
        Theme.ApplyTo(_editor);
        _loading = false;
    }

    private Dictionary<string, string> TemplateValues()
    {
        var r = new Dictionary<string, string>();
        foreach (var (k, c) in _tplInputs)
        {
            var v = c switch { ComboBox cb => cb.SelectedItem as string, CheckBox ch => ch.Checked ? "true" : "false", _ => c.Text.Trim() };
            if (!string.IsNullOrWhiteSpace(v)) r[k] = v;
        }
        return r;
    }

    private string Std(string n) => string.IsNullOrWhiteSpace(_std[n].Text) ? null : _std[n].Text.Trim();

    public bool Save()
    {
        if (!_save.Visible) return false;
        var x = new ExamInput
        {
            Id = _examId, PatientId = _patientId, Complaint = Std("Complaint"), History = Std("History"), Findings = Std("Findings"), DiagnosisCode = Std("DiagnosisCode"),
            DiagnosisText = Std("DiagnosisText"), PlanText = Std("PlanText"), PatientSummary = Std("PatientSummary"), TemplateValues = TemplateValues(), RowVer = _rowVer,
        };
        // beklenen hasta: sekmenin açıldığı hasta; farklı hastaya yazma servis tarafından reddedilir
        if (!App.Run(FindForm(), () => App.S.Clinical.SaveDraft(App.User, x, _patientId))) return false;
        App.MarkChanged();
        _dirty = false;
        Toast.Show(FindForm(), L.T("msg.draftSaved"));
        RefreshData();
        return true;
    }

    private void SignExam()
    {
        if (_dirty && !Save()) return;
        if (_dirty) return; // kayıt başarısız
        var def = new ActionDef
        {
            Code = "signExam", LabelKey = "a.signExam", Permission = "exams.approve", Style = ActionStyle.Primary,
            Fields = new[] { new FieldDef { Name = "Password", LabelKey = "f.PasswordConfirm", Type = FieldType.Password, Required = true, MaxLength = 128 } },
            Run = c => { c.S.Clinical.Sign(c.User, _examId, c.Str("Password"), c.S.Auth); return ActionResult.Msg("msg.signed"); },
        };
        if (ActionDialog.Execute(this, def, WorkspaceCatalog.ContextRow(_examId, _patientId, _examId)) != null) RefreshData();
    }

    private void AddAddendum()
    {
        var def = new ActionDef
        {
            Code = "addAddendum", LabelKey = "a.addAddendum", Permission = "exams.edit", Style = ActionStyle.Primary,
            Fields = new[] { new FieldDef { Name = "Text", LabelKey = "f.Text", Type = FieldType.Multiline, Required = true, MaxLength = 2000 } },
            Run = c => { c.S.Clinical.AddAddendum(c.User, _examId, c.Str("Text")); return ActionResult.Msg("common.done"); },
        };
        if (ActionDialog.Execute(this, def, WorkspaceCatalog.ContextRow(_examId, _patientId, _examId)) != null) LoadSide();
    }
}
