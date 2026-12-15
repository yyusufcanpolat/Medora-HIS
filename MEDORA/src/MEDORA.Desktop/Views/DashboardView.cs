using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Genel bakış (tasarım referansı 01): yetkiye göre KPI kutucukları, haftalık aktivite grafiği, randevu sırası, son görüntüler,
/// son işlemler, hızlı erişim, kullanıcı dağılımı ve sistem sağlığı. Tüm değerler veritabanından hesaplanır.
/// </summary>
public sealed class DashboardView : UserControl, IWorkspaceView
{
    private readonly Action<string> _openModule;
    private readonly Action<string, DataRow> _openSpecial;
    private readonly Label _hello = new() { AutoSize = true, Font = Theme.Title };
    private readonly Label _sub = new() { AutoSize = true, Tag = "muted" };
    private readonly Label _now = new() { AutoSize = true, Tag = "muted", Anchor = AnchorStyles.Right | AnchorStyles.Top };
    private readonly FlowLayoutPanel _kpis = new() { Dock = DockStyle.Fill, WrapContents = true, AutoSize = true, Margin = new Padding(0) };
    private readonly WeeklyChart _chart = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _queue = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _ops = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel _studies = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
    private readonly FlowLayoutPanel _quick = new() { Dock = DockStyle.Fill, WrapContents = true };
    private readonly DonutChart _users = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _health = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _layout;

    public string TabTitle => L.T("mod.dashboard");

    public DashboardView(Action<string> openModule, Action<string, DataRow> openSpecial)
    {
        _openModule = openModule; _openSpecial = openSpecial;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Tag = "bg"; AutoScroll = true;
        Grid.Style(_queue); Grid.Style(_ops); Grid.Style(_health);

        _layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, AutoSize = true, Padding = new Padding(14, 10, 14, 14), Tag = "bg" };
        for (int i = 0; i < 3; i++) _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

        var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Tag = "bg" };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Tag = "bg", Margin = new Padding(6, 0, 0, 6) };
        left.Controls.Add(_hello); left.Controls.Add(_sub);
        head.Controls.Add(left, 0, 0); head.Controls.Add(_now, 1, 0);
        _layout.Controls.Add(head, 0, 0); _layout.SetColumnSpan(head, 3);
        _layout.Controls.Add(_kpis, 0, 1); _layout.SetColumnSpan(_kpis, 3);

        var u = App.User;
        int row = 2;
        void AddRow(int height, params (Control C, int Span)[] cards)
        {
            _layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            var col = 0;
            foreach (var (c, span) in cards) { _layout.Controls.Add(c, col, row); _layout.SetColumnSpan(c, span); col += span; }
            row++;
        }
        _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var r1 = new List<(Control, int)>();
        if (u.Has("appointments.view")) { r1.Add((ViewKit.Card("d.weekly", "chart", _chart), 2)); r1.Add((ViewKit.Card("d.queue", "calendar", _queue), 1)); }
        else r1.Add((ViewKit.Card("d.recentOps", "history", _ops), 3));
        AddRow(320, r1.ToArray());

        var r2 = new List<(Control, int)>();
        if (u.Has("radiology.view")) r2.Add((ViewKit.Card("d.recentStudies", "image", _studies), 1));
        if (u.Has("appointments.view")) r2.Add((ViewKit.Card("d.recentOps", "history", _ops), 1));
        r2.Add((ViewKit.Card("d.quickAccess", "sparkle", _quick), 3 - r2.Sum(x => x.Item2)));
        AddRow(260, r2.ToArray());

        var r3 = new List<(Control, int)>();
        if (u.Has("accounts.view")) r3.Add((ViewKit.Card("d.userAccounts", "users", _users), 1));
        if (u.Has("system.view")) r3.Add((ViewKit.Card("d.systemHealth", "shield", _health), 3 - r3.Sum(x => x.Item2)));
        if (r3.Count > 0)
        {
            if (r3.Sum(x => x.Item2) < 3) { var last = r3[^1]; r3[^1] = (last.Item1, last.Item2 + 3 - r3.Sum(x => x.Item2)); }
            AddRow(240, r3.ToArray());
        }

        _queue.CellDoubleClick += (_, _) => _openModule("appointments");
        Controls.Add(_layout);
        _kpis.SizeChanged += (_, _) => FitKpis();
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private bool _fittingKpis;
    private void FitKpis()
    {
        if (_fittingKpis || _kpis.ClientSize.Width < 100 || _kpis.Controls.Count == 0) return;
        _fittingKpis = true;
        try
        {
            int available = _kpis.ClientSize.Width;
            int columns = Math.Clamp(available / Math.Max(200, Theme.Px(220)), 1, 5);
            int width = Math.Max(100, available / columns - 14);
            foreach (KpiTile tile in _kpis.Controls.OfType<KpiTile>()) if (tile.Width != width) tile.Width = width;
        }
        finally { _fittingKpis = false; }
    }

    private static string IconFor(string module) => Catalog.Modules.FirstOrDefault(m => m.Code == module)?.Icon ?? "chart";

    public void RefreshData()
    {
        var u = App.User;
        var h = DateTime.Now.Hour;
        _hello.Text = L.T(h < 12 ? "d.goodMorning" : h < 18 ? "d.goodAfternoon" : "d.goodEvening", u.DisplayName);
        _sub.Text = L.T("d.dashboardLead");
        _now.Text = DateTime.Now.ToString("dd MMMM yyyy, dddd  HH:mm", L.Culture());

        var kpis = App.Run(FindForm(), () => App.S.Dashboard.Kpis(u), new List<DashboardService.Kpi>());
        // Web sitesinden gelen işler: arama bekleyen randevu talepleri, birime düşen yeni mesajlar, açık canlı sohbetler.
        App.Run(FindForm(), () =>
        {
            if (u.Has("appointments.view") && !u.IsDoctorAssistant && (u.StaffType != "Doctor" || Scope.FullClinical(u))) kpis.Add(new DashboardService.Kpi { Key = "kpi.apptRequests", Module = "appointments", Value = App.S.WebRequests.PendingAppointmentRequests(u) });
            if ((u.StaffType != "Doctor" || u.Has("support.view")) && WebRequestService.DepartmentsOf(u).Length > 0) kpis.Add(new DashboardService.Kpi { Key = "kpi.webInbox", Module = "support", Value = App.S.WebRequests.InboxNewCount(u) });
            if (u.Has("support.view")) kpis.Add(new DashboardService.Kpi { Key = "kpi.openChats", Module = "support", Value = App.S.Support.OpenCount(u) });
            return true;
        }, false);
        _kpis.SuspendLayout();
        _kpis.Controls.Clear();
        var w = Math.Max(220, (_layout.ClientSize.Width - 40) / Math.Clamp(kpis.Count, 1, 5) - 12);
        foreach (var k in kpis)
        {
            var money = k.Key == "kpi.revenueToday"; var pct = k.Key == "kpi.occupancy";
            string Fmt(decimal v) => money ? L.Money(v) : pct ? "%" + v.ToString("0.#", L.Culture()) : L.Num((long)v);
            var tile = new KpiTile { Caption = L.T(k.Key), Value = Fmt(k.Value), IconName = IconFor(k.Module), Width = w, Margin = new Padding(6) };
            if (k.Previous is decimal p)
            {
                var diff = p == 0 ? (k.Value == 0 ? 0 : 100) : (k.Value - p) / p * 100;
                tile.Delta = L.T("d.vsYesterday", (diff >= 0 ? "▲ %" : "▼ %") + Math.Abs(diff).ToString("0.0", L.Culture()), Fmt(p));
                tile.DeltaUp = diff > 0 ? true : diff < 0 ? false : null;
            }
            var mod = k.Module;
            tile.Click += (_, _) => { if (mod != null && u.Has(mod + ".view")) _openModule(mod); };
            _kpis.Controls.Add(tile);
        }
        _kpis.ResumeLayout(); FitKpis();

        if (u.Has("appointments.view"))
        {
            _chart.SetData(App.Run(FindForm(), () => App.S.Dashboard.WeeklyActivity(u), null));
            var q = App.Run(FindForm(), () => App.S.Dashboard.UpcomingQueue(u, 8), null);
            if (q != null) GridBinder.Bind(_queue, q);
        }
        var ops = App.Run(FindForm(), () => App.S.Dashboard.RecentOperations(u, 10), null);
        if (ops != null) GridBinder.Bind(_ops, ops);

        if (u.Has("radiology.view")) LoadStudies();
        LoadQuick();
        if (u.Has("accounts.view"))
        {
            var d = App.Run(FindForm(), () => App.S.Dashboard.UserDistribution(u), null);
            if (d != null) { _users.CenterCaption = L.T("d.users"); _users.SetData(d.Rows.Cast<DataRow>().Select(r => (App.ChoiceText((string)r["StaffType"]), Convert.ToInt32(r["Users"])))); }
        }
        if (u.Has("system.view"))
        {
            var items = App.Run(FindForm(), () => App.S.System.Health(u, record: false), new List<HealthItem>());
            var t = new DataTable(); t.Columns.Add("Component"); t.Columns.Add("Status"); t.Columns.Add("LatencyMs", typeof(int)); t.Columns.Add("Detail");
            foreach (var i in items) t.Rows.Add(L.Has("health." + i.Component) ? L.T("health." + i.Component) : i.Component, i.Ok ? "Active" : "Failed", (object)i.LatencyMs ?? DBNull.Value, i.Detail);
            GridBinder.Bind(_health, t);
        }
    }

    private void LoadStudies()
    {
        foreach (Control c in _studies.Controls) c.Dispose();
        _studies.Controls.Clear();
        var t = App.Run(FindForm(), () => App.S.Dashboard.RecentStudies(App.User, 4), null);
        if (t == null || t.Rows.Count == 0) { _studies.Controls.Add(new Label { Text = L.T("common.empty"), AutoSize = true, Tag = "muted" }); return; }
        foreach (DataRow r in t.Rows)
        {
            var tile = new Panel { Width = 150, Height = 190, Margin = new Padding(4), Cursor = Cursors.Hand, Tag = "surface" };
            var pic = new PictureBox { Dock = DockStyle.Top, Height = 130, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            if (r["FirstImageId"] is int imgId) pic.Image = App.Run(FindForm(), () => ViewKit.FromBytes(App.S.Radiology.Preview(App.User, imgId)), null);
            var cap = new Label { Dock = DockStyle.Fill, Text = $"{L.Pick(r["ProcTr"] as string, r["ProcEn"] as string)}\n{r["Modality"]} · {ViewKit.When(r["PerformedAt"])}", Font = Theme.Small };
            tile.Controls.Add(cap); tile.Controls.Add(pic);
            var row = r;
            void Open(object s, EventArgs e) => _openSpecial("pacs", row);
            tile.Click += Open; pic.Click += Open; cap.Click += Open;
            _studies.Controls.Add(tile);
        }
        Theme.ApplyTo(_studies);
    }

    private static readonly string[] DefaultQuick = { "patients", "appointments", "inpatient", "radiology", "lab", "pharmacy", "finance", "tickets", "reports" };

    /// <summary>Kullanıcının kayıtlı hızlı erişim listesi (yoksa varsayılan); yetkisiz veya kapalı modüller gösterilmez.</summary>
    private static List<string> QuickModules()
    {
        var saved = (App.User.QuickAccess ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (saved.Length > 0 ? saved : DefaultQuick).Where(Allowed).Distinct().ToList();
    }

    private static bool Allowed(string mod) => App.User.Has(mod + ".view") && !App.User.DisabledModules.Contains(mod) && WorkspaceCatalog.ForModule(mod).Any(v => App.User.Has(v.Permission));

    private void LoadQuick()
    {
        _quick.Controls.Clear();
        foreach (var mod in QuickModules())
        {
            var b = new FlatButton { Text = L.T("mod." + mod), IconName = IconFor(mod), Width = 170, Height = 40, Margin = new Padding(4) };
            var m = mod; b.Click += (_, _) => _openModule(m);
            _quick.Controls.Add(b);
        }
        var edit = new FlatButton { Text = L.T("d.quickEdit"), Kind = ButtonKind.Ghost, IconName = "gear", Width = 170, Height = 40, Margin = new Padding(4) };
        edit.Click += (_, _) => EditQuick();
        _quick.Controls.Add(edit);
    }

    private void EditQuick()
    {
        var current = QuickModules();
        using var f = new Form { Text = L.T("d.quickEdit"), Size = new Size(420, 560), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, Font = Theme.Base, BackColor = Theme.Surface, ForeColor = Theme.Text };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text };
        var mods = Catalog.Modules.Where(m => m.Code != "dashboard" && Allowed(m.Code)).ToList();
        foreach (var m in mods) list.Items.Add(L.T("mod." + m.Code), current.Contains(m.Code));
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new FlatButton { Text = L.T("common.save"), Kind = ButtonKind.Primary, Width = 110 };
        var cancel = new FlatButton { Text = L.T("common.cancel"), Width = 110 };
        var reset = new FlatButton { Text = L.T("d.quickReset"), Kind = ButtonKind.Ghost, Width = 150 };
        bar.Controls.Add(ok); bar.Controls.Add(cancel); bar.Controls.Add(reset);
        f.Controls.Add(list); f.Controls.Add(bar);
        cancel.Click += (_, _) => f.Close();
        reset.Click += (_, _) => { for (int i = 0; i < mods.Count; i++) list.SetItemChecked(i, DefaultQuick.Contains(mods[i].Code)); };
        ok.Click += (_, _) =>
        {
            var chosen = string.Join(",", mods.Where((m, i) => list.GetItemChecked(i)).Select(m => m.Code).Take(12));
            if (App.Run(f, () => App.S.Auth.SavePreferences(App.User, quickAccess: chosen))) { f.Close(); LoadQuick(); }
        };
        f.ShowDialog(this);
    }
}
