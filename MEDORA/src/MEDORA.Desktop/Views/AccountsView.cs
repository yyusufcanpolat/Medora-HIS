using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Hesap ve Yetki: sade üç parça. (1) Üstte dört özet kutusu, (2) "Hesaplar" sekmesi: solda birim ağacı, ortada yalnız gerekli sütunlarla
/// kullanıcı listesi (ayrıntı çift tıklayınca açılan profil penceresinde), (3) "Güvenlik ve e-posta grupları" sekmesi: grup listesi,
/// seçilen grubun üyeleri ve yetkileri. Gereksiz bilgi istenmedikçe gösterilmez. İşlem denetimleri uygulamanın servis katmanındadır; doğrudan SQL erişimi ayrı bir güvenlik sınırıdır.
/// </summary>
public sealed class AccountsView : UserControl, IWorkspaceView
{
    private readonly FlowLayoutPanel _kpis = new() { Dock = DockStyle.Top, Height = 112, WrapContents = true, AutoScroll = false, Tag = "accountSummary" };
    private readonly SegmentBar _seg = new() { Dock = DockStyle.Top };
    private readonly Panel _body = new() { Dock = DockStyle.Fill, Tag = "bg" };
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false, ShowLines = false, FullRowSelect = true, ItemHeight = 26, Font = Theme.Base };
    private readonly TextBox _treeSearch = new() { Dock = DockStyle.Top, Font = Theme.Base };
    private readonly AccountDirectory _users;
    private readonly Control _accountsPage, _groupsPage;
    private readonly DataGridView _groupList = new() { Dock = DockStyle.Fill };
    private readonly Label _groupTitle = new() { Dock = DockStyle.Top, Height = 34, Font = Theme.H2 };
    private readonly Label _groupInfo = new() { Dock = DockStyle.Top, Height = 46, Tag = "muted" };
    private readonly PillTabs _groupTabs = new() { Dock = DockStyle.Fill };
    private DataTable _org;
    private int? _orgId;

    public string TabTitle => L.T("mod.accounts");

    public AccountsView(ViewDef v)
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(12); Tag = "bg";
        _users = new AccountDirectory(v, () => _orgId, OpenProfile) { Padding = new Padding(6, 0, 0, 0) };

        // ---- Hesaplar
        _treeSearch.PlaceholderText = L.T("d.acc.orgSearch");
        _treeSearch.TextChanged += (_, _) => BuildTree();
        _tree.AfterSelect += (_, e) => { _orgId = e.Node?.Tag as int?; _users.ResetPage(); };
        var treeCard = ViewKit.Card("d.acc.org", "building");
        var all = new FlatButton { Text = L.T("d.acc.allUnits"), Kind = ButtonKind.Ghost, Dock = DockStyle.Bottom, Height = 36 };
        all.Click += (_, _) => { _tree.SelectedNode = null; _orgId = null; _users.ResetPage(); };
        treeCard.Controls.Add(_tree); treeCard.Controls.Add(_treeSearch); treeCard.Controls.Add(all);
        treeCard.Dock = DockStyle.Left; treeCard.Width = 270;
        accountsTreeWidth();
        void accountsTreeWidth() => treeCard.Width = Math.Clamp(Width / 4, 210, 300);
        SizeChanged += (_, _) => { accountsTreeWidth(); ReflowSummary(); };
        var hint = new Label { Text = L.T("d.acc.hint"), Dock = DockStyle.Bottom, Height = 26, Tag = "muted", Padding = new Padding(8, 4, 0, 0) };
        var accounts = new Panel { Dock = DockStyle.Fill, Tag = "bg" };
        accounts.Controls.Add(_users); accounts.Controls.Add(hint); accounts.Controls.Add(treeCard);
        _accountsPage = accounts;

        // ---- Gruplar
        Grid.Style(_groupList);
        _groupList.SelectionChanged += (_, _) => LoadGroupDetail();
        var left = ViewKit.Card("d.acc.groups", "shield", _groupList);
        left.Dock = DockStyle.Left; left.Width = 350;
        var right = ViewKit.Card(null, null);
        right.Controls.Add(_groupTabs); right.Controls.Add(_groupInfo); right.Controls.Add(_groupTitle);
        _groupTabs.TabPages.Add(new TabPage(L.T("d.acc.members")) { Tag = "members" });
        _groupTabs.TabPages.Add(new TabPage(L.T("d.acc.groupPerms")) { Tag = "perms" });
        _groupTabs.SelectedIndexChanged += (_, _) => LoadGroupDetail();
        var groups = new Panel { Dock = DockStyle.Fill, Tag = "bg" };
        groups.Controls.Add(right); groups.Controls.Add(left);
        _groupsPage = groups;

        _seg.Items = new List<string> { L.T("d.acc.tabAccounts"), L.T("d.acc.tabGroups") };
        _seg.Selected += i => ShowPage(i);
        _body.Controls.Add(_accountsPage); _body.Controls.Add(_groupsPage);
        Controls.Add(_body); Controls.Add(_seg); Controls.Add(_kpis);
        _kpis.SizeChanged += (_, _) => ReflowSummary();
        _users.AccountsChanged += () => { LoadSummary(); LoadOrg(); };
        Load += (_, _) => { LoadSummary(); LoadOrg(); ShowPage(0); };
        Theme.ApplyTo(this);
    }

    private void ShowPage(int i)
    {
        _seg.Index = i; _seg.Invalidate();
        _accountsPage.Visible = i == 0; _groupsPage.Visible = i == 1;
        if (i == 1 && _groupList.DataSource == null) LoadGroups();
    }

    public void RefreshData() { LoadSummary(); LoadOrg(); _users.RefreshData(); if (_groupsPage.Visible) LoadGroups(); }
    public bool NewItem() => _users.NewItem();
    public void OpenSection(string section) => ShowPage(section == "groups" ? 1 : 0);
    public bool OpenNewAction(string code) { ShowPage(0); return _users.NewByCode(code); }

    private void LoadSummary()
    {
        dynamic s = App.Run(FindForm(), () => App.S.Accounts.Summary(App.User), null);
        if (s == null) return;
        var d = (IDictionary<string, object>)s;
        foreach (Control c in _kpis.Controls.Cast<Control>().ToArray()) c.Dispose();
        void Tile(string key, string icon, object value, string note = null) =>
            _kpis.Controls.Add(new KpiTile { Caption = L.T(key), IconName = icon, Value = L.Num(Convert.ToInt64(value)), Delta = note, Width = 195, Margin = new Padding(6) });
        Tile("d.acc.total", "users", d["TotalStaff"]);
        Tile("d.acc.active", "user", d["ActiveStaff"], L.T("d.acc.inactiveNote", d["InactiveStaff"]));
        Tile("d.acc.groupsKpi", "shield", d["Groups"], L.Pick("Yerel güvenlik grupları", "Local security groups"));
        Tile("d.acc.pending", "flag", d["PendingRequests"]);
        ReflowSummary();
    }

    private bool _reflowing;
    internal void ReflowSummary()
    {
        if (_reflowing || _kpis.ClientSize.Width < 160 || _kpis.Controls.Count == 0) return;
        _reflowing = true;
        _kpis.SuspendLayout();
        try
        {
            int available = _kpis.ClientSize.Width - 4;
            int columns = available >= 4 * Math.Max(200, Theme.Px(200)) ? 4 : available >= 2 * Math.Max(185, Theme.Px(185)) ? 2 : 1;
            int width = Math.Max(100, available / columns - 12);
            int height = Math.Max(100, Theme.Px(106));
            foreach (Control tile in _kpis.Controls) tile.Size = new Size(width, height);
            _kpis.Height = ((4 + columns - 1) / columns) * (height + 12) + 4;
            _kpis.BackColor = Theme.Background;
        }
        finally { _kpis.ResumeLayout(true); _reflowing = false; }
    }

    private void LoadOrg() { _org = App.Run(FindForm(), () => App.S.Accounts.OrgTree(App.User,true), null); BuildTree(); }

    private void BuildTree()
    {
        if (_org == null) return;
        var selected = _orgId;
        _tree.BeginUpdate(); _tree.Nodes.Clear();
        var q = _treeSearch.Text.Trim();
        var byParent = _org.Rows.Cast<DataRow>().ToLookup(r => r["ParentId"] as int?);
        string OrgLabel(DataRow r) => L.Pick(r["NameTr"] as string, r["NameEn"] as string) + (Convert.ToInt32(r["StaffCount"]) > 0 ? $"  ({r["StaffCount"]})" : "");
        TreeNode Make(DataRow r)
        {
            var n = new TreeNode(OrgLabel(r)) { Tag = (int)r["Id"] };
            if (!(bool)r["IsActive"]) n.ForeColor = Theme.Muted;
            foreach (var c in byParent[(int)r["Id"]]) n.Nodes.Add(Make(c));
            return n;
        }
        if (q.Length == 0)
        {
            foreach (var r in byParent[null]) _tree.Nodes.Add(Make(r));
            foreach (TreeNode n in _tree.Nodes) n.Expand(); // yalnız ilk düzey açık: kalabalık önlenir
        }
        else
            foreach (DataRow r in _org.Rows)
                if ((L.Pick(r["NameTr"] as string, r["NameEn"] as string) ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase))
                    _tree.Nodes.Add(new TreeNode(OrgLabel(r)) { Tag = (int)r["Id"] });
        if (selected.HasValue)
        {
            TreeNode Find(TreeNodeCollection nodes) { foreach (TreeNode n in nodes) { if (Equals(n.Tag, selected.Value)) return n; var child = Find(n.Nodes); if (child != null) return child; } return null; }
            var restore = Find(_tree.Nodes); if (restore != null) { _tree.SelectedNode = restore; restore.EnsureVisible(); }
        }
        _tree.EndUpdate();
    }

    private void LoadGroups()
    {
        var g = App.Run(FindForm(), () => App.S.Accounts.Groups(App.User), null);
        if (g == null) return;
        GridBinder.Bind(_groupList, g, new[] { "DescriptionTr", "DescriptionEn", "IsActive", "MailAddress", "Permissions" });
        LoadGroupDetail();
    }

    private void LoadGroupDetail()
    {
        if (_groupList.CurrentRow?.DataBoundItem is not DataRowView rv) { _groupTitle.Text = L.T("d.acc.pickGroup"); _groupInfo.Text = ""; foreach(TabPage tp in _groupTabs.TabPages)foreach(Control c in tp.Controls.Cast<Control>().ToArray())c.Dispose();return; }
        var r = rv.Row; var id = (int)r["Id"];
        _groupTitle.Text = (string)r["Name"];
        _groupInfo.Text = $"{L.Pick(r["DescriptionTr"] as string, r["DescriptionEn"] as string)}\n{L.T("col.MailAddress")}: {r["MailAddress"]}   ·   {L.T("d.acc.memberCount", r["Members"])}";
        var page = _groupTabs.SelectedTab; if (page == null) return;
        foreach (Control c in page.Controls.Cast<Control>().ToArray()) c.Dispose();
        var members = (string)page.Tag == "members";
        var t = App.Run(FindForm(), () => members ? App.S.Accounts.GroupMembers(App.User, id) : App.S.Accounts.GroupPermissions(App.User, id), null);
        if (t == null) return;
        var g = new DataGridView { Dock = DockStyle.Fill }; Grid.Style(g);
        g.Tag = members ? L.T("d.acc.noMembers") : L.T("d.emptyList");
        page.Controls.Add(g);
        ListPager.BindSnapshot(g, t, new[] { "Code" });
        if (members) g.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && g.Rows[e.RowIndex].DataBoundItem is DataRowView m) OpenProfile((int)m.Row["Id"], null); };
        Theme.ApplyTo(page);
    }

    private void OpenProfile(int userId, DataRow listRow)
    {
        // The profile service loads by the selected ID, independently of list filters/pagination.
        using var dlg = new AccountProfileDialog(userId, listRow);
        dlg.ShowDialog(FindForm());
        if (dlg.Changed) RefreshData();
    }
}

