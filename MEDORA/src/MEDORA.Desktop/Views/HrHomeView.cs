using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// İnsan Kaynakları genel bakış: işe yeni başlayan birinin de anlayacağı sade bir başlangıç ekranı.
/// Üstte dört sayı (aktif personel, bugün izinde, onay bekleyen izin, işe başlayacak), ortada "Ne yapmak istiyorsunuz?"
/// kartları (her biri tek tıkla ilgili formu veya listeyi açar), altta onay bekleyen izinler (yerinde Onayla / Reddet) ve bugün izinde olanlar.
/// </summary>
public sealed class HrHomeView : UserControl, IWorkspaceView
{
    private readonly FlowLayoutPanel _kpis = new() { Dock = DockStyle.Top, Height = 108, WrapContents = false, AutoScroll = true, Tag = "bg" };
    private readonly TableLayoutPanel _tasks = new() { Dock = DockStyle.Top, Height = 220, ColumnCount = 3, RowCount = 2, Tag = "bg" };
    private readonly FlowLayoutPanel _pending = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Tag = "surface" };
    private readonly DataGridView _onLeave = new() { Dock = DockStyle.Fill };
    public string TabTitle => L.T("mod.hr");

    public HrHomeView()
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16, 8, 16, 16); Tag = "bg"; AutoScroll = true;
        var intro = new Panel { Dock = DockStyle.Top, Height = 58, Tag = "bg" };
        intro.Controls.Add(new Label { Text = L.T("hr.introText"), AutoSize = true, Location = new Point(6, 32), Tag = "muted" });
        intro.Controls.Add(new Label { Text = L.T("hr.introTitle"), AutoSize = true, Location = new Point(4, 2), Font = Theme.Title });

        var whatTitle = new Label { Text = L.T("hr.what"), Dock = DockStyle.Top, Height = 34, Font = Theme.H2, Padding = new Padding(6, 10, 0, 0) };
        for (var i = 0; i < 3; i++) _tasks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        _tasks.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); _tasks.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        var u = App.User;
        Task("plus", "hr.t.onboard", "hr.t.onboardText", () => RunNew("staff", "onboard"), u.Has("hr.create"));
        Task("calendar", "hr.t.leave", "hr.t.leaveText", () => RunNew("leaves", "newLeave"), u.Has("hr.create"));
        Task("check", "hr.t.approve", "hr.t.approveText", () => Go("leaves"), u.Has("hr.view"));
        Task("history", "hr.t.shift", "hr.t.shiftText", () => RunNew("shifts", "newShift"), u.Has("hr.edit"));
        Task("users", "hr.t.directory", "hr.t.directoryText", () => Go("staff"), u.Has("hr.view"));
        Task("list", "hr.t.roster", "hr.t.rosterText", () => Go("shifts"), u.Has("hr.view"));

        Grid.Style(_onLeave);
        _onLeave.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || _onLeave.Rows[e.RowIndex].DataBoundItem is not DataRowView r) return;
            using var detail = new RecordDialog(WorkspaceCatalog.All.First(v => v.Code == "leaves"), r.Row, _ => { });
            detail.ShowDialog(FindForm()); if (detail.Changed) RefreshData();
        };
        var bottom = new TableLayoutPanel { Dock = DockStyle.Top, Height = 330, ColumnCount = 2, Tag = "bg" };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        bottom.Controls.Add(ViewKit.Card("hr.pendingLeaves", "flag", _pending), 0, 0);
        bottom.Controls.Add(ViewKit.Card("hr.onLeaveToday", "calendar", _onLeave), 1, 0);

        Controls.Add(bottom); Controls.Add(_tasks); Controls.Add(whatTitle); Controls.Add(_kpis); Controls.Add(intro);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private void Task(string icon, string titleKey, string textKey, Action run, bool allowed)
    {
        var card = new TaskCard { IconName = icon, Title = L.T(titleKey), Body = L.T(textKey), Dock = DockStyle.Fill, Margin = new Padding(6), Enabled = allowed };
        card.Click += (_, _) => run();
        _tasks.Controls.Add(card);
    }

    public void RefreshData()
    {
        dynamic s = App.Run(FindForm(), () => App.S.Hr.Summary(App.User), null);
        if (s != null)
        {
            var d = (IDictionary<string, object>)s;
            _kpis.Controls.Clear();
            void Tile(string key, string icon, object v, string note = null) => _kpis.Controls.Add(new KpiTile { Caption = L.T(key), IconName = icon, Value = L.Num(Convert.ToInt64(v)), Delta = note, Width = 250, Margin = new Padding(6) });
            Tile("hr.k.active", "users", d["Active"], L.T("hr.k.activeNote", d["Doctors"], d["Nurses"]));
            Tile("hr.k.onLeave", "calendar", d["OnLeaveToday"]);
            Tile("hr.k.pending", "flag", d["PendingLeaves"], Convert.ToInt32(d["PendingLeaves"]) > 0 ? L.T("hr.k.pendingNote") : null);
            Tile("hr.k.onboarding", "plus", d["PendingOnboarding"]);
        }
        var leaves = App.Run(FindForm(), () => App.S.Hr.Leaves(App.User), null);
        if (leaves == null) return;
        // bugün izinde olanlar
        var today = DateTime.Today;
        var on = leaves.Clone();
        foreach (DataRow r in leaves.Rows)
            if ((string)r["Status"] == "Approved" && (DateTime)r["StartDate"] <= today && (DateTime)r["EndDate"] >= today) on.ImportRow(r);
        _onLeave.Tag = L.T("hr.nobodyOnLeave");
        GridBinder.Bind(_onLeave, on, new[] { "SicilNo", "Status", "Reason", "RequestedAt", "DecisionNote", "Days", "StartDate" });
        // onay bekleyenler: satır içi karar
        _pending.SuspendLayout(); foreach (Control c in _pending.Controls.Cast<Control>().ToArray()) c.Dispose();
        var pending = leaves.AsEnumerable().Where(r => (string)r["Status"] == "Pending").OrderBy(r => (DateTime)r["StartDate"]).ToList();
        if (pending.Count == 0) _pending.Controls.Add(new Label { Text = L.T("hr.noPending"), AutoSize = true, Tag = "muted", Margin = new Padding(8) });
        var approve = WorkspaceCatalog.All.First(v => v.Code == "leaves").Actions.First(a => a.Code == "approveLeave");
        var reject = WorkspaceCatalog.All.First(v => v.Code == "leaves").Actions.First(a => a.Code == "rejectLeave");
        foreach (var r in pending)
        {
            var row = new Panel { Width = Math.Max(420, _pending.ClientSize.Width - 24), Height = 62, Margin = new Padding(4, 4, 4, 4), Tag = "surface" };
            row.Paint += (_, e) => { using var p = new Pen(Theme.Border); e.Graphics.DrawLine(p, 0, row.Height - 1, row.Width, row.Height - 1); };
            row.Controls.Add(new Label { Text = $"{r["StaffName"]}  ·  {r["Unit"]}", Font = Theme.Bold, AutoSize = true, Location = new Point(6, 8) });
            row.Controls.Add(new Label { Text = $"{App.ChoiceText((string)r["LeaveType"])}  ·  {(DateTime)r["StartDate"]:dd.MM} – {(DateTime)r["EndDate"]:dd.MM.yyyy}  ·  {L.T("hr.days", r["Days"])}", AutoSize = true, Location = new Point(6, 32), Tag = "muted" });
            if (App.User.Has("hr.approve"))
            {
                var ok = new FlatButton { Text = L.T("a.approveLeave"), Kind = ButtonKind.Primary, Width = 110, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
                var no = new FlatButton { Text = L.T("a.rejectLeave"), Kind = ButtonKind.Ghost, Width = 110, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
                ok.Location = new Point(row.Width - 232, 14); no.Location = new Point(row.Width - 116, 14);
                var data = r;
                ok.Click += (_, _) => { if (ActionDialog.Execute(this, approve, data) != null) RefreshData(); };
                no.Click += (_, _) => { if (ActionDialog.Execute(this, reject, data) != null) RefreshData(); };
                row.Controls.Add(ok); row.Controls.Add(no);
            }
            _pending.Controls.Add(row);
        }
        _pending.ResumeLayout();
        Theme.ApplyTo(this);
    }

    private void RunNew(string viewCode, string actionCode)
    {
        var a = WorkspaceCatalog.All.First(v => v.Code == viewCode).Actions.First(x => x.Code == actionCode);
        if (!App.User.Has(a.Permission)) return;
        if (ActionDialog.Execute(this, a, null) != null) RefreshData();
    }

    private void Go(string viewCode)
    {
        for (Control c = Parent; c != null; c = c.Parent)
            if (c is ModulePage mp) { mp.SelectView(viewCode); return; }
    }
}

/// <summary>Büyük, tıklanabilir görev kartı: simge, başlık ve tek cümlelik açıklama.</summary>
public sealed class TaskCard : Control
{
    public string IconName { get; set; }
    public string Title { get; set; }
    public string Body { get; set; }
    private bool _hover;
    public TaskCard() { DoubleBuffered = true; Cursor = Cursors.Hand; Theme.Changed += Invalidate; }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Theme.Background);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var p = Icons.Rounded(r, 12))
        {
            using (var b = new SolidBrush(_hover && Enabled ? Theme.AccentSoft : Theme.Surface)) g.FillPath(b, p);
            using (var pen = new Pen(_hover && Enabled ? Theme.Accent : Theme.Border, _hover ? 1.5f : 1f)) g.DrawPath(pen, p);
        }
        using (var b = new SolidBrush(Enabled ? Theme.AccentSoft : Theme.Border)) g.FillEllipse(b, 16, 18, 44, 44);
        Icons.Draw(g, IconName ?? "file", new RectangleF(28, 30, 20, 20), Enabled ? Theme.Accent : Theme.Muted, 1.8f);
        TextRenderer.DrawText(g, Title, Theme.H2, new Rectangle(74, 18, Width - 90, 24), Enabled ? Theme.Text : Theme.Muted, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Body, Theme.Base, new Rectangle(74, 44, Width - 90, Height - 50), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
}
