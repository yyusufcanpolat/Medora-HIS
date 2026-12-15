using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Hasta sekmesi: kimlik başlığı, klinik özet (alerji, öykü, vital), zaman çizelgesi ve modül sekmeleri.
/// Her sekme ayrı servis çağrısıyla, kullanıcının yetkisi ve hasta kapsamı denetlenerek yüklenir.
/// </summary>
public sealed class PatientView : UserControl, IWorkspaceView
{
    private PatientHeader _p;
    private readonly Action<string, DataRow> _openSpecial;
    private readonly PillTabs _tabs = new() { Dock = DockStyle.Fill };
    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 112, Tag = "surface" };
    private readonly FlowLayoutPanel _actions = new() { Dock = DockStyle.Top, Height = 46, WrapContents = false, AutoScroll = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Dictionary<string, Func<DataTable>> _loaders = new();
    private readonly Dictionary<TabPage, int> _tabVersion = new();

    public string TabTitle => _p.FullName;

    public PatientView(PatientHeader header, Action<string, DataRow> openSpecial)
    {
        _p = header; _openSpecial = openSpecial;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        _header.Paint += PaintHeader;

        var u = App.User;
        var ctxRow = WorkspaceCatalog.ContextRow(_p.Id, _p.Id);
        if (u.StaffType == "Doctor" && u.Has("exams.create"))
        {
            var exam = new FlatButton { Text = L.T("a.startExam"), Kind = ButtonKind.Primary, IconName = "stethoscope", Margin = new Padding(0, 0, 8, 0) }; exam.FitWidth();
            exam.Click += (_, _) => _openSpecial("exam", ctxRow);
            _actions.Controls.Add(exam);
        }
        foreach (var a in WorkspaceCatalog.PatientRecordActions().Where(a => u.Has(a.Permission)))
        {
            var b = new FlatButton { Text = L.T(a.LabelKey), Kind = a.Code == "editPatient" ? ButtonKind.Ghost : ButtonKind.Secondary, Margin = new Padding(0, 0, 8, 0) }; b.FitWidth();
            var act = a;
            b.Click += (_, _) =>
            {
                if (ActionDialog.Execute(this, act, ctxRow) == null) return;
                if (act.Code == "editPatient") { _p = App.Run(FindForm(), () => App.S.Patients.Get(App.User, _p.Id), _p); _header.Invalidate(); }
                RefreshData();
            };
            _actions.Controls.Add(b);
        }

        AddTab("summary", "d.p.summary", null);
        AddTab("timeline", "d.p.timeline", () => App.S.Patients.Timeline(App.User, _p.Id));
        if (u.Has("appointments.view")) AddTab("appointments", "mod.appointments", () => App.S.Appointments.PatientAppointments(App.User, _p.Id));
        if (u.Has("exams.view")) AddTab("exams", "mod.exams", () => App.S.Clinical.PatientExams(App.User, _p.Id));
        if (u.Has("lab.view")) AddTab("lab", "mod.lab", () => App.S.Lab.PatientOrders(App.User, _p.Id));
        if (u.Has("radiology.view")) AddTab("radiology", "mod.radiology", () => App.S.Radiology.PriorStudies(App.User, _p.Id));
        if (u.Has("prescriptions.view")) AddTab("rx", "mod.prescriptions", () => App.S.Clinical.PatientPrescriptions(App.User, _p.Id));
        if (u.Has("finance.view")) AddTab("invoices", "d.p.invoices", () => App.S.Finance.PatientInvoices(App.User, _p.Id));
        if (u.Has("documents.view")) AddTab("documents", "mod.documents", () => App.S.Patients.Documents(App.User, _p.Id));
        _tabs.SelectedIndexChanged += (_, _) => LoadTab(_tabs.SelectedTab);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), Tag = "bg" };
        body.Controls.Add(_tabs);
        Controls.Add(body); Controls.Add(_actions); Controls.Add(_header);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private void AddTab(string code, string titleKey, Func<DataTable> loader)
    {
        _tabs.TabPages.Add(new TabPage(L.T(titleKey)) { Tag = code, Padding = new Padding(8) });
        if (loader != null) _loaders[code] = loader;
    }

    private void PaintHeader(object sender, PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Background);
        using (var path = Icons.Rounded(new RectangleF(0.5f, 0.5f, _header.Width - 1.5f, _header.Height - 1.5f), 10))
        {
            using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
            using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
        }
        using (var b = new SolidBrush(Theme.AccentSoft)) g.FillEllipse(b, 18, 22, 66, 66);
        Icons.Draw(g, "user", new RectangleF(33, 36, 36, 36), Theme.Accent, 2f);
        TextRenderer.DrawText(g, $"{_p.LastName.ToUpper(L.Culture())}, {_p.FirstName}", Theme.Title, new Point(100, 18), Theme.Text);
        var line = $"{L.T("col.PatientNo")}: {_p.PatientNo}    {L.T("col.BirthDate")}: {_p.BirthDate:dd.MM.yyyy} ({L.T("d.p.age", _p.Age)})    {L.T("col.Gender")}: {App.ChoiceText(_p.Gender)}";
        TextRenderer.DrawText(g, line, Theme.Base, new Point(102, 52), Theme.Muted);
        var line2 = $"{L.T("col.BloodType")}: {(_p.BloodType ?? "—")}    {L.T("col.InstitutionName")}: {(_p.InstitutionName ?? "—")}    {L.T("col.Phone")}: {_p.Phone}    {L.T("common.city")}: {_p.City}";
        TextRenderer.DrawText(g, line2, Theme.Base, new Point(102, 76), Theme.Muted);
        if (!_p.IsActive) TextRenderer.DrawText(g, App.ChoiceText("Inactive"), Theme.Bold, new Point(_header.Width - 140, 20), Theme.Danger);
    }

    public void RefreshData()
    {
        _p = App.Run(FindForm(), () => App.S.Patients.Get(App.User, _p.Id), _p);
        _header.Invalidate();
        foreach (TabPage p in _tabs.TabPages) { foreach (Control c in p.Controls.Cast<Control>().ToArray()) c.Dispose(); }
        _tabVersion.Clear();
        LoadTab(_tabs.SelectedTab);
    }

    private void LoadTab(TabPage page)
    {
        if (page == null) return;
        // sekme daha önce yüklendiyse ve o zamandan beri herhangi bir ekranda kayıt değiştiyse yeniden yüklenir
        if (page.Controls.Count > 0)
        {
            if (_tabVersion.TryGetValue(page, out var ver) && ver == App.DataVersion) return;
            foreach (Control c in page.Controls.Cast<Control>().ToArray()) c.Dispose();
        }
        _tabVersion[page] = App.DataVersion;
        var code = (string)page.Tag;
        if (code == "summary") { LoadSummary(page); return; }
        var t = App.Run(FindForm(), _loaders[code], null);
        if (t == null) return;
        var g = new DataGridView { Dock = DockStyle.Fill }; Grid.Style(g);
        page.Controls.Add(g);
        if (code == "documents") AddDocumentBar(page, g);
        if (code == "rx" && App.User.Has("prescriptions.delete"))
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Tag = "surface" };
            var cancel = new FlatButton { Text = L.T("a.cancelPrescription"), Kind = ButtonKind.Danger, Enabled = false }; cancel.FitWidth();
            g.SelectionChanged += (_, _) => cancel.Enabled = g.CurrentRow?.DataBoundItem is DataRowView selected && (string)selected.Row["Status"] == "Active";
            cancel.Click += (_, _) =>
            {
                if (g.CurrentRow?.DataBoundItem is not DataRowView rv || (string)rv.Row["Status"] != "Active") return;
                var def = new ActionDef { Code = "cancelPrescription", LabelKey = "a.cancelPrescription", Permission = "prescriptions.delete", Style = ActionStyle.Danger, Confirm = true,
                    Fields = new[] { new FieldDef { Name = "Reason", LabelKey = "f.Reason", Type = FieldType.Multiline, Required = true, MaxLength = 300 } },
                    Run = c => { c.S.Clinical.CancelPrescription(c.User, c.Id, c.Str("Reason")); return ActionResult.Done; } };
                if (ActionDialog.Execute(this, def, rv.Row) != null) RefreshData();
            };
            bar.Controls.Add(cancel); page.Controls.Add(bar);
        }
        if (code == "lab") AddLabBar(page, g);
        if (code == "invoices") g.CellDoubleClick += (_, e) => ShowInvoiceLines(g);
        g.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && g.Rows[e.RowIndex].DataBoundItem is DataRowView rv) OpenRow(code, rv.Row); };
        ListPager.BindSnapshot(g, t);
        Theme.ApplyTo(page);
    }

    private void LoadSummary(TabPage page)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Tag = "surface" };
        for (int i = 0; i < 3; i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        var allergies = App.Run(FindForm(), () => App.S.Patients.Allergies(App.User, _p.Id), null);
        var history = App.Run(FindForm(), () => App.S.Patients.History(App.User, _p.Id), null);
        var vitals = App.Run(FindForm(), () => App.S.Clinical.Vitals(App.User, _p.Id, 20), null);
        layout.Controls.Add(ViewKit.Card("d.p.allergies", "alert", ViewKit.Table(allergies)), 0, 0);
        layout.Controls.Add(ViewKit.Card("d.p.history", "history", ViewKit.Table(history)), 1, 0);
        layout.Controls.Add(ViewKit.Card("d.p.vitals", "activity", ViewKit.Table(vitals)), 2, 0);
        page.Controls.Add(layout);
        Theme.ApplyTo(page);
    }

    private void OpenRow(string code, DataRow r)
    {
        switch (code)
        {
            case "exams":
            {
                var row = WorkspaceCatalog.ContextRow(_p.Id, _p.Id, Convert.ToInt32(r["Id"]));
                row.Table.Columns.Add("PatientName"); row["PatientName"] = _p.FullName;
                _openSpecial("exam", row); break;
            }
            case "radiology": _openSpecial("pacs", r); break;
            case "lab":
                if (App.User.Has("lab.edit") && r.Table.Columns.Contains("SampleNo")) _openSpecial("labResults", r);
                else ShowLabResults(Convert.ToInt32(r["Id"]));
                break;
            case "timeline":
                var kind = r["Kind"] as string; var id = Convert.ToInt32(r["Id"]);
                if (kind == "Radiology") { var t = App.Run(FindForm(), () => App.S.Radiology.PriorStudies(App.User, _p.Id), null); var rr = t?.Select("Id=" + id).FirstOrDefault(); if (rr != null) _openSpecial("pacs", rr); }
                else if (kind == "Lab") ShowLabResults(id);
                else if (kind == "Exam") { var row = WorkspaceCatalog.ContextRow(_p.Id, _p.Id, id); row.Table.Columns.Add("PatientName"); row["PatientName"] = _p.FullName; _openSpecial("exam", row); }
                else ShowRowDetails(r);
                break;
            case "appointments":
                using (var detail = new RecordDialog(WorkspaceCatalog.All.First(v => v.Code == "appointments"), r, _ => { }))
                { detail.ShowDialog(FindForm()); if (detail.Changed) RefreshData(); }
                break;
            case "invoices": break; // separate invoice-lines handler
            case "documents":
                var action = WorkspaceCatalog.DocumentActions().First(a => a.Code == "downloadDocument");
                ActionDialog.Execute(this, action, r); break;
            default: ShowRowDetails(r); break;
        }
    }

    private void ShowRowDetails(DataRow r)
    {
        var v = new ViewDef { Code = "patientDetail", TitleKey = "d.details", Module = "patients", Permission = "patients.view" };
        using var dlg = new RecordDialog(v, r, _ => { });
        dlg.ShowDialog(FindForm());
    }

    private void ShowLabResults(int orderId)
    {
        var t = App.Run(FindForm(), () => App.S.Lab.Results(App.User, orderId), null);
        if (t == null) return;
        using var f = new Form { Text = L.T("v.labResults"), Size = new Size(820, 480), StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Surface, Font = Theme.Base };
        var g = new DataGridView { Dock = DockStyle.Fill }; Grid.Style(g); f.Controls.Add(g);
        f.Shown += (_, _) => ListPager.BindSnapshot(g, t);
        f.ShowDialog(this);
    }

    private void ShowInvoiceLines(DataGridView g)
    {
        if (g.CurrentRow?.DataBoundItem is not DataRowView rv) return;
        var id = Convert.ToInt32(rv.Row["Id"]);
        var t = App.Run(FindForm(), () => App.S.Finance.InvoiceLines(App.User, id), null);
        if (t == null) return;
        using var f = new Form { Text = L.T("d.p.invoiceLines") + " · " + rv.Row["InvoiceNo"], Size = new Size(820, 420), StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Surface, Font = Theme.Base };
        var lg = new DataGridView { Dock = DockStyle.Fill }; Grid.Style(lg); f.Controls.Add(lg);
        f.Shown += (_, _) => ListPager.BindSnapshot(lg, t);
        f.ShowDialog(this);
    }

    private void AddLabBar(TabPage page, DataGridView g)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 2, 0, 0), Tag = "surface" };
        var report = WorkspaceCatalog.View("lab")?.Actions.FirstOrDefault(a => a.Code == "labReport");
        if (report != null && App.User.Has(report.Permission))
        {
            var b = new FlatButton { Text = L.T(report.LabelKey), IconName = "file", Margin = new Padding(0, 0, 8, 0) }; b.FitWidth();
            b.Click += (_, _) => { if (g.CurrentRow?.DataBoundItem is DataRowView rv && report.EnabledFor(rv.Row)) ActionDialog.Execute(this, report, rv.Row); };
            bar.Controls.Add(b);
        }
        var trend = new FlatButton { Text = L.T("a.labTrend"), IconName = "activity", Margin = new Padding(0, 0, 8, 0) }; trend.FitWidth();
        trend.Click += (_, _) => { if (g.CurrentRow?.DataBoundItem is DataRowView rv) ShowTrend(Convert.ToInt32(rv.Row["Id"])); };
        bar.Controls.Add(trend);
        page.Controls.Add(bar);
    }

    /// <summary>Seçili istemdeki bir testin bu hastadaki onaylı sonuç geçmişi.</summary>
    private void ShowTrend(int orderId)
    {
        var results = App.Run(FindForm(), () => App.S.Lab.Results(App.User, orderId), null);
        if (results == null || results.Rows.Count == 0) return;
        using var f = new Form { Text = L.T("a.labTrend") + " · " + _p.FullName, Size = new Size(900, 520), StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = Theme.Base };
        var pick = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        var chart = new TrendChart { Dock = DockStyle.Fill };
        var tests = results.Rows.Cast<DataRow>().Select(r => (Id: Convert.ToInt32(r["LabTestId"]), Name: $"{r["Code"]} · {L.Pick(r["NameTr"] as string, r["NameEn"] as string)}", Unit: r["Unit"] as string)).ToList();
        foreach (var t in tests) pick.Items.Add(t.Name);
        pick.SelectedIndexChanged += (_, _) =>
        {
            var t = tests[pick.SelectedIndex];
            chart.SetData(App.Run(f, () => App.S.Lab.Trend(App.User, _p.Id, t.Id), null), t.Unit);
        };
        f.Controls.Add(chart); f.Controls.Add(pick);
        f.Shown += (_, _) => pick.SelectedIndex = 0;
        f.ShowDialog(this);
    }

    private void AddDocumentBar(TabPage page, DataGridView g)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 2, 0, 0), Tag = "surface" };
        foreach (var a in WorkspaceCatalog.DocumentActions().Where(a => App.User.Has(a.Permission)))
        {
            var b = new FlatButton { Text = L.T(a.LabelKey), Kind = a.Style == ActionStyle.Danger ? ButtonKind.Danger : ButtonKind.Secondary, Margin = new Padding(0, 0, 8, 0) }; b.FitWidth();
            var act = a;
            b.Click += (_, _) =>
            {
                if (g.CurrentRow?.DataBoundItem is not DataRowView rv) return;
                if (ActionDialog.Execute(this, act, rv.Row) != null && act.Code == "deleteDocument") RefreshData();
            };
            bar.Controls.Add(b);
        }
        page.Controls.Add(bar);
    }
}
