using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>Rapor merkezi: yetkiye göre listelenen hazır raporlar, tarih aralığı, önizleme ve gerçek .xlsx / .pdf çıktısı (işlem geçmişine yazılır).</summary>
public sealed class ReportsView : UserControl, IWorkspaceView
{
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, ItemHeight = 28, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 120 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 120 };
    private readonly Label _title = new() { AutoSize = true, Font = Theme.H2, Margin = new Padding(0, 6, 16, 0) };
    private readonly Label _count = new() { AutoSize = true, Tag = "muted", Margin = new Padding(12, 8, 0, 0) };
    private List<ReportDef> _reports = new();

    public string TabTitle => L.T("mod.reports");

    public ReportsView()
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        Grid.Style(_grid);
        _from.Value = DateTime.Today.AddDays(-30); _to.Value = DateTime.Today;
        _list.DrawItem += DrawItem;
        _list.SelectedIndexChanged += (_, _) => RunReport();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, WrapContents = false, Tag = "surface" };
        bar.Controls.Add(_title);
        bar.Controls.Add(new Label { Text = L.T("common.from"), AutoSize = true, Margin = new Padding(8, 8, 2, 0) }); bar.Controls.Add(_from);
        bar.Controls.Add(new Label { Text = L.T("common.to"), AutoSize = true, Margin = new Padding(8, 8, 2, 0) }); bar.Controls.Add(_to);
        var run = new FlatButton { Text = L.T("d.rep.run"), Kind = ButtonKind.Primary, IconName = "refresh", Margin = new Padding(8, 0, 0, 0) }; run.FitWidth();
        run.Click += (_, _) => RunReport();
        bar.Controls.Add(run);
        if (App.User.Has("reports.export"))
        {
            var x = new FlatButton { Text = "Excel (.xlsx)", IconName = "excel", Margin = new Padding(8, 0, 0, 0) }; x.FitWidth();
            var p = new FlatButton { Text = "PDF", IconName = "file", Margin = new Padding(8, 0, 0, 0) }; p.FitWidth();
            x.Click += (_, _) => Export(false); p.Click += (_, _) => Export(true);
            bar.Controls.Add(x); bar.Controls.Add(p);
        }
        bar.Controls.Add(_count);

        var right = ViewKit.Card(null, null);
        right.Controls.Add(_grid); right.Controls.Add(bar);
        var left = ViewKit.Card("d.rep.list", "chart", _list);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Tag = "bg" };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(left, 0, 0); layout.Controls.Add(right, 1, 0);
        Controls.Add(layout);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private ReportDef Current => _list.SelectedIndex >= 0 && _list.SelectedIndex < _reports.Count ? _reports[_list.SelectedIndex] : null;
    private DateTime FromUtc => AppointmentService.ToUtc(_from.Value.Date);
    private DateTime ToUtc => AppointmentService.ToUtc(_to.Value.Date.AddDays(1));

    private void DrawItem(object s, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var r = _reports[e.Index]; var sel = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(sel ? Theme.GridSelection : Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
        TextRenderer.DrawText(e.Graphics, L.Pick(r.NameTr, r.NameEn), sel ? Theme.Bold : Theme.Base, new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public void RefreshData()
    {
        var keep = Current?.Code;
        _reports = App.Run(FindForm(), () => App.S.Reports.Available(App.User).OrderBy(r => r.Group).ToList(), new List<ReportDef>());
        _list.Items.Clear();
        foreach (var r in _reports) _list.Items.Add(r.Code);
        if (_reports.Count == 0) return;
        var idx = Math.Max(0, _reports.FindIndex(r => r.Code == keep));
        _list.SelectedIndex = idx;
    }

    private void RunReport()
    {
        var r = Current; if (r == null) return;
        _title.Text = L.Pick(r.NameTr, r.NameEn);
        Cursor = Cursors.WaitCursor;
        var t = App.Run(FindForm(), () => App.S.Reports.Run(App.User, r.Code, FromUtc, ToUtc), null);
        Cursor = Cursors.Default;
        if (t == null) return;
        ListPager.BindSnapshot(_grid, t);
        _count.Text = L.T("d.rows", t.Rows.Count);
    }

    private void Export(bool pdf)
    {
        var r = Current; if (r == null) return;
        Cursor = Cursors.WaitCursor;
        var bytes = App.Run(FindForm(), () => pdf ? App.S.Reports.ExportPdf(App.User, r.Code, FromUtc, ToUtc) : App.S.Reports.ExportXlsx(App.User, r.Code, FromUtc, ToUtc), null);
        Cursor = Cursors.Default;
        if (bytes == null) return;
        FileOut.Offer(this, $"MEDORA_{r.Code}_{_from.Value:yyyyMMdd}-{_to.Value:yyyyMMdd}.{(pdf ? "pdf" : "xlsx")}", bytes);
    }
}
