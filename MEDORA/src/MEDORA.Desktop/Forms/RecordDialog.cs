using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Ui;
using MEDORA.Desktop.Views;

namespace MEDORA.Desktop.Forms;

/// <summary>
/// Kayıt ayrıntısı (listede çift tıklama / Enter): satırın tüm bilgileri okunaklı kartta, bağlı ayrıntılar (kalemler, yorumlar,
/// geçmiş) altında ve o kayıtta yapılabilecek işlemler alt çubukta. Hasta bağlantılı kayıtlarda hasta dosyası da buradan açılır.
/// </summary>
public sealed class RecordDialog : Form
{
    private static readonly string[] TitleColumns = { "Subject", "Title", "ProcedureName", "Name", "FullName", "PatientName", "StaffName", "Material", "TestName", "Area", "Complaint", "ProcTr", "AltTr", "DoctorName" };
    private static readonly HashSet<string> LongColumns = new() { "Description", "Message", "Findings", "Justification", "Items", "Text", "Detail", "Question", "Answer", "Resolution", "Note", "Notes", "Reason", "StaffNote", "HandlingNote", "DecisionNote", "Goals", "Diagnosis", "BodyTr", "BodyEn", "Complaint", "CrossmatchNote" };
    private readonly ViewDef _v;
    private readonly DataRow _row;
    public bool Changed { get; private set; }

    public RecordDialog(ViewDef v, DataRow row, Action<int> openPatient)
    {
        AutoScaleMode = AutoScaleMode.None;
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _v = v; _row = row;
        Text = L.T(v.TitleKey); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.Sizable; MinimizeBox = false;
        Font = Theme.Base; BackColor = Theme.Background; ForeColor = Theme.Text; KeyPreview = true;
        ClientSize = new Size(820, 640); MinimumSize = new Size(640, 420);
        var t = row.Table;
        var hidden = new HashSet<string>(v.Hidden ?? Array.Empty<string>()) { "Id", "RowVer", "TotalCount", "_Q", "_Ord", "IsOverdue", "IsSample" };
        bool Visible(DataColumn c)
        {
            var n = c.ColumnName;
            if (hidden.Contains(n) || c.DataType == typeof(byte[]) || (n.EndsWith("Id") && n.Length > 2)) return false;
            if (n.EndsWith("En") && t.Columns.Contains(n[..^2] + "Tr")) return L.IsEn;
            if (n.EndsWith("Tr") && t.Columns.Contains(n[..^2] + "En")) return !L.IsEn;
            return true;
        }
        string Label(string n) => L.Has("col." + n) ? L.T("col." + n) : n;
        string Value(DataColumn c) => row[c] is DBNull or null ? "—" : GridBinder.Text(c.ColumnName, row[c], L.Culture()) is { Length: > 0 } s ? s : "—";

        // ---- başlık kartı
        var titleCol = TitleColumns.FirstOrDefault(c => t.Columns.Contains(c) && Visible(t.Columns[c]) && row[c] is string { Length: > 0 });
        var noCol = t.Columns.Cast<DataColumn>().FirstOrDefault(c => c.ColumnName.EndsWith("No") && c.ColumnName != "PatientNo" && row[c] is string { Length: > 0 });
        var head = new Panel { Dock = DockStyle.Top, Height = 92, Tag = "surface", Padding = new Padding(24, 14, 24, 10) };
        head.Paint += (_, e) =>
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            TextRenderer.DrawText(g, L.T(v.TitleKey).ToUpper(L.Culture()) + (noCol != null ? "  ·  " + row[noCol] : ""), Theme.Caps, new Point(24, 16), Theme.Accent);
            var title = titleCol != null ? (string)row[titleCol] : noCol != null ? (string)row[noCol] : L.T(v.TitleKey);
            TextRenderer.DrawText(g, title, Theme.Title, new Rectangle(22, 34, head.Width - 260, 34), Theme.Text, TextFormatFlags.EndEllipsis);
            var x = head.Width - 24;
            void Pill(string text, Color c)
            {
                var w = TextRenderer.MeasureText(text, Theme.Bold).Width + 22; x -= w;
                var r = new Rectangle(x, 38, w, 26);
                using (var p = Icons.Rounded(r, 13)) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 70 : 32, c))) g.FillPath(b, p);
                TextRenderer.DrawText(g, text, Theme.Bold, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); x -= 8;
            }
            if (t.Columns.Contains("Status") && row["Status"] is string st) Pill(App.ChoiceText(st), Theme.StatusColor(st));
            if (t.Columns.Contains("_Q") && row["_Q"] is int q && q == 1) Pill(L.T("q.overdueOne"), Theme.Danger);
            foreach (var pc in new[] { "Priority", "TriageCategory", "Urgency" })
                if (t.Columns.Contains(pc) && row[pc] is string pr && pr is not ("Normal" or "Routine")) { Pill(App.ChoiceText(pr), Theme.StatusColor(pr)); break; }
            using var line = new Pen(Theme.Border); g.DrawLine(line, 0, head.Height - 1, head.Width, head.Height - 1);
        };

        // ---- alanlar
        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24, 16, 24, 16), Tag = "bg" };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Location = new Point(24, 16), Tag = "bg" };
        body.Controls.Add(flow);
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Tag = "surface", Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0, 0, 0, 12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var longs = new List<DataColumn>();
        foreach (DataColumn c in t.Columns)
        {
            if (!Visible(c) || c.ColumnName == titleCol || c.ColumnName == "Status") continue;
            if (LongColumns.Contains(c.ColumnName) || (row[c] is string s && s.Length > 90)) { longs.Add(c); continue; }
            grid.Controls.Add(Field(Label(c.ColumnName), Value(c), 340));
        }
        flow.Controls.Add(grid);
        foreach (var c in longs)
        {
            if (row[c] is DBNull) continue;
            flow.Controls.Add(Field(Label(c.ColumnName), Value(c), 720, true));
        }

        // web görseli önizlemesi
        if (v.Code == "webImages" && t.Columns.Contains("FileName") && row["FileName"] is string fn)
        {
            var path = Path.Combine(App.S.Web.ImageDirectory, fn);
            if (File.Exists(path))
                try
                {
                    using var src = Image.FromFile(path);
                    var bmp = new Bitmap(src, new Size(720, Math.Max(1, src.Height * 720 / Math.Max(1, src.Width))));
                    flow.Controls.Add(new PictureBox { Image = bmp, SizeMode = PictureBoxSizeMode.Zoom, Width = 720, Height = Math.Min(420, bmp.Height), Margin = new Padding(0, 0, 0, 12) });
                }
                catch { /* önizleme gösterilemezse alanlar yine görünür */ }
        }

        // bağlı ayrıntılar
        foreach (var d in v.Details)
        {
            var dt = App.Run(this, () => d.Load(new ActionContext { S = App.S, User = App.User, Row = row, Lang = L.Lang }), null);
            if (dt == null) continue;
            flow.Controls.Add(new Label { Text = L.T(d.TitleKey) + $"  ({dt.Rows.Count})", Font = Theme.H2, AutoSize = true, Margin = new Padding(0, 8, 0, 6) });
            if (dt.Rows.Count == 0) { flow.Controls.Add(new Label { Text = L.T("d.emptyList"), AutoSize = true, Tag = "muted", Margin = new Padding(0, 0, 0, 8) }); continue; }
            var g = new DataGridView { Width = 720, Height = Math.Min(240, 40 + dt.Rows.Count * 32), Margin = new Padding(0, 0, 0, 12) }; Grid.Style(g);
            flow.Controls.Add(g);
            ListPager.BindSnapshot(g, dt, d.Hidden);
            var subActions = d.Actions.Where(a => App.User.Has(a.Permission)).ToArray();
            if (subActions.Length > 0)
            {
                var subBar = new FlowLayoutPanel { Width = 720, Height = 46, AutoScroll = true, WrapContents = false };
                foreach (var action in subActions)
                {
                    var button = new FlatButton { Text = L.T(action.LabelKey), Kind = ButtonKind.Secondary }; button.FitWidth();
                    button.Click += (_, _) =>
                    {
                        var selected = g.CurrentRow?.DataBoundItem as DataRowView;
                        if (action.Selection != Selection.None && selected == null) return;
                        if (action.EnabledFor != null && (selected == null || !action.EnabledFor(selected.Row))) return;
                        if (ActionDialog.Execute(this, action, selected?.Row, row) != null) { Changed = true; Close(); }
                    };
                    subBar.Controls.Add(button);
                }
                flow.Controls.Add(subBar);
            }
            g.CellDoubleClick += (_, e) =>
            {
                if (e.RowIndex < 0 || g.Rows[e.RowIndex].DataBoundItem is not DataRowView rv) return;
                using var detail = new RecordDialog(new ViewDef { Code = v.Code + ".detail", Module = v.Module, Permission = v.Permission, TitleKey = d.TitleKey, Hidden = d.Hidden }, rv.Row, openPatient);
                detail.ShowDialog(this);
            };
        }

        // ---- alt çubuk: işlemler
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 60, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(20, 12, 20, 10), Tag = "surface", WrapContents = false, AutoScroll = true };
        if (v.PatientColumn != null && t.Columns.Contains(v.PatientColumn) && row[v.PatientColumn] is int pid && App.User.Has("patients.view"))
        {
            var pb = new FlatButton { Text = L.T("d.openPatient"), Kind = ButtonKind.Primary, IconName = "user", Margin = new Padding(0, 0, 8, 0) }; pb.FitWidth();
            pb.Click += (_, _) => { Close(); openPatient(pid); };
            bar.Controls.Add(pb);
        }
        foreach (var a in v.Actions.Where(a => a.Selection == Selection.Single && a.OpensView == null && App.User.Has(a.Permission) && (a.EnabledFor == null || a.EnabledFor(row))))
        {
            var b = new FlatButton { Text = L.T(a.LabelKey), Kind = a.Style == ActionStyle.Danger ? ButtonKind.Danger : ButtonKind.Secondary, Margin = new Padding(0, 0, 8, 0) }; b.FitWidth();
            var act = a;
            b.Click += (_, _) => { if (ActionDialog.Execute(this, act, row) != null) { Changed = true; Close(); } };
            bar.Controls.Add(b);
        }
        var close = new FlatButton { Text = L.T("common.close"), Kind = ButtonKind.Ghost, Margin = new Padding(0, 0, 8, 0) }; close.FitWidth();
        close.Click += (_, _) => Close();
        bar.Controls.Add(close);
        CancelButton = close;

        Controls.Add(body); Controls.Add(bar); Controls.Add(head);
        Theme.ApplyTo(this);
        body.Resize += (_, _) => grid.Width = Math.Max(400, body.ClientSize.Width - 48);
    }

    private static Control Field(string label, string value, int width, bool multiline = false)
    {
        var p = new Panel { Width = width, Height = 52, Margin = new Padding(0, 0, 16, 8), Tag = multiline ? "surface" : null, Padding = multiline ? new Padding(12, 8, 12, 8) : Padding.Empty };
        var l = new Label { Text = label.ToUpper(L.Culture()), Font = Theme.Caps, AutoSize = true, Location = new Point(multiline ? 12 : 0, multiline ? 8 : 2), Tag = "muted" };
        var v = new Label { Text = value, AutoSize = false, Location = new Point(multiline ? 12 : 0, multiline ? 28 : 20), Width = width - (multiline ? 24 : 4), Font = Theme.Base };
        var size = TextRenderer.MeasureText(value, Theme.Base, new Size(v.Width, 0), TextFormatFlags.WordBreak);
        v.Height = Math.Max(22, size.Height + 4);
        p.Height = v.Bottom + (multiline ? 10 : 4);
        p.Controls.Add(l); p.Controls.Add(v);
        return p;
    }
}
