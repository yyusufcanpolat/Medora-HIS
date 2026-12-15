using MEDORA.Data.App;
using System.Data;
using System.Drawing.Drawing2D;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Ui;
using MEDORA.Desktop.Views;

namespace MEDORA.Desktop.Forms;

/// <summary>
/// Ana kabuk: solda lacivert, gruplu ve sade menü; üstte sayfa başlığı, geri, arama (Ctrl+K), yeni kayıt, bildirimler,
/// dil/tema ve kullanıcı menüsü. Her modül kendi sayfasında açılır (kapatılabilir sekme kalabalığı yoktur);
/// modülün birden çok ekranı varsa sayfanın üstünde sade bir seçim çubuğu gösterilir. Açılan sayfalar bellekte tutulur,
/// geri düğmesiyle önceki sayfaya dönülür.
/// Kısayollar: Ctrl+K arama, Ctrl+N yeni kayıt, Ctrl+S kaydet, Alt+Sol / Ctrl+W geri, F5 yenile, Esc aramayı kapat.
/// </summary>
public sealed class MainForm : Form
{
    private const int MaxCachedPages = 10;
    private readonly Sidebar _side;
    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 76 };
    private readonly Panel _host = new() { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 16) };
    private readonly TextBox _search = new() { Width = 340, Font = new Font("Segoe UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel) };
    private readonly FlatButton _back = new() { Kind = ButtonKind.Ghost, IconName = "chevronLeft", Width = 40, Visible = false };
    private readonly FlatButton _quick = new() { Kind = ButtonKind.Primary, IconName = "plus" };
    private readonly FlatButton _bell = new() { Kind = ButtonKind.Ghost, IconName = "bell", Width = 64 };
    private readonly LangSwitch _langBtn = new();
    private readonly FlatButton _themeBtn = new() { Kind = ButtonKind.Ghost, Width = 44 };
    private readonly FlatButton _userBtn = new() { Kind = ButtonKind.Ghost, IconName = "user" };
    private readonly Label _crumb = new() { Font = Theme.Caps, AutoSize = true, Location = new Point(24, 14), Tag = "keep" };
    private readonly Label _title = new() { Font = Theme.Title, AutoSize = true, Location = new Point(22, 32), Tag = "keep" };
    private readonly ToolTip _headerTip = new();
    private readonly StatusStrip _status = new() { SizingGrip = false };
    private readonly ToolStripStatusLabel _statusUser = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _statusDb = new();
    private readonly System.Windows.Forms.Timer _chatNotice = new() { Interval = MEDORA.Data.Services.SupportService.PollIntervalSeconds * 1000 };
    private long? _lastVisitorMessage;
    private bool _chatNoticeBusy;
    private ChatToast _chatToast;
    private int _zoomOffset;
    private bool _applyingScale;
    private readonly System.Windows.Forms.Timer _resizeLayout = new() { Interval = 180 };
    private readonly System.Windows.Forms.Timer _heartbeat = new() { Interval = 60_000 };
    private readonly List<PageInfo> _pages = new();
    private readonly List<string> _history = new();
    private PageInfo _current;
    private DateTime _lastInput = DateTime.UtcNow;
    private readonly ActivityFilter _activityFilter;
    public bool LoggedOut { get; private set; }

    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None; Text = "MEDORA"; WindowState = FormWindowState.Maximized; MinimumSize = new Size(700, 460); Font = Theme.Base; KeyPreview = true;
        Icon = MakeIcon();
        _side = new Sidebar(OpenModule, OpenNavigation, OpenAttentionModule);
        BuildHeader();
        _status.Items.Add(_statusUser); _status.Items.Add(_statusDb);
        var content = new Panel { Dock = DockStyle.Fill, Tag = "bg" };
        content.Controls.Add(_host); content.Controls.Add(_header);
        Controls.Add(content); Controls.Add(_side); Controls.Add(_status);
        Theme.Changed += ApplyTheme; L.LanguageChanged += Relocalize;
        _heartbeat.Tick += (_, _) => Heartbeat(); _heartbeat.Start();
        App.ReloadLogo(); App.LogoChanged += _side.Invalidate;
        _activityFilter = new ActivityFilter(this, () => _lastInput = DateTime.UtcNow);
        Application.AddMessageFilter(_activityFilter);
        Load += (_, _) => { ApplyScreenScale(); ApplyTheme(); Relocalize(); OpenStart(); RefreshBell(); RefreshAlerts(); if (CanReceiveChat(App.User)) { _ = CheckChatNotice(); _chatNotice.Start(); } };
        _chatNotice.Tick += async (_, _) => await CheckChatNotice();
        _resizeLayout.Tick += (_, _) => { _resizeLayout.Stop(); ApplyScreenScale(); };
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) _chatToast?.Close(); if (!_applyingScale && WindowState != FormWindowState.Minimized) { _resizeLayout.Stop(); _resizeLayout.Start(); } };
        LocationChanged += (_, _) => _chatToast?.Close();
        DpiChanged += (_, _) => { _chatToast?.Close(); _resizeLayout.Stop(); _resizeLayout.Start(); };
        Shown += (_, _) => ApplyScreenScale();
        App.DataChanged += OnDataChanged;
        FormClosing += OnClosingForm;
    }

    /// <summary>Açık sayfa: anahtar, ait olduğu modül (menü vurgusu), başlık ve görünüm.</summary>
    private sealed class PageInfo
    {
        public string Key, Module, Title;
        public Control View;
        public int SeenVersion = -1;
        public IWorkspaceView Workspace => View switch { ModulePage m => m.Current, IWorkspaceView v => v, _ => null };
        public bool Dirty => View is IWorkspaceView { HasUnsavedChanges: true };
    }

    private void BuildHeader()
    {
        _header.Controls.Add(_crumb); _header.Controls.Add(_title);
        _headerTip.SetToolTip(_search, L.T("d.searchHint"));
        _search.PlaceholderText = "";
        _search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenSearch(_search.Text); e.SuppressKeyPress = true; } };
        _back.Click += (_, _) => GoBack();
        _quick.Click += (_, _) => ShowQuickMenu();
        _bell.Click += (_, _) => ShowNotifications();
        _langBtn.Changed += lang => { App.User.Language = lang; App.Run(this, () => App.S.Auth.SavePreferences(App.User, language: lang)); };
        _themeBtn.Click += (_, _) => { Theme.Set(!Theme.Dark); App.User.Theme = Theme.Dark ? "dark" : "light"; App.Run(this, () => App.S.Auth.SavePreferences(App.User, theme: App.User.Theme)); };
        _userBtn.Click += (_, _) => ShowUserMenu();
        foreach (var c in new Control[] { _back, _search, _quick, _bell, _langBtn, _themeBtn, _userBtn }) _header.Controls.Add(c);
        _header.Resize += (_, _) => LayoutHeader();
        _header.Paint += (_, e) => { using var p = new Pen(Theme.Border); e.Graphics.DrawLine(p, 0, _header.Height - 1, _header.Width, _header.Height - 1); };
    }

    private void LayoutHeader()
    {
        if (_header.Width < 100) return;
        var left = _back.Visible ? 62 : 22;
        if (_back.Visible) _back.Location = new Point(12, 16);
        _crumb.AutoSize = false; _title.AutoSize = false;
        _crumb.AutoEllipsis = _title.AutoEllipsis = true;
        _crumb.SetBounds(left, 9, Math.Max(1, _header.Width - left - 16), Theme.Px(18));
        _title.SetBounds(left, _crumb.Bottom + 1, Math.Max(1, _header.Width - left - 16), Theme.Px(30));
        var actions = new Control[] { _userBtn, _themeBtn, _langBtn, _bell, _quick };
        _userBtn.FitWidth(); _userBtn.Width = Math.Min(_userBtn.Width, Math.Max(92, _header.Width / 4));
        _quick.FitWidth();
        foreach (var c in actions) c.Height = Math.Max(34, Theme.Px(34));
        var required = actions.Sum(c => c.Width + 8) + 20;
        var titleNeed = Math.Min(300, TextRenderer.MeasureText(_title.Text, _title.Font).Width + left + 14);
        bool compact = _header.Width < required + titleNeed + 140;
        int rowHeight = actions.Max(c => c.Height) + 8;
        int top = compact ? _title.Bottom + 6 : 19;
        int right = _header.Width - 12;
        foreach (var c in actions)
        {
            if (right - c.Width < 12) { top += rowHeight; right = _header.Width - 12; }
            right -= c.Width; c.Location = new Point(right, top); right -= 8;
        }
        if (!compact)
        {
            int titleWidth = Math.Max(1, Math.Min(titleNeed - left, right - left - 140));
            _title.Width = _crumb.Width = titleWidth;
            _search.Width = Math.Max(100, Math.Min(360, right - _title.Right - 12));
            _search.Location = new Point(right - _search.Width, top + 5);
        }
        else
        {
            if (right < 155) { top += rowHeight; right = _header.Width - 12; }
            _search.Width = Math.Max(100, Math.Min(360, right - 12));
            _search.Location = new Point(12, top + 5);
        }
        int desired = Math.Max(76, Math.Max(_title.Bottom, top + rowHeight) + 8);
        if (_header.Height != desired) _header.Height = desired;
    }

    private void ApplyScreenScale()
    {
        if (_applyingScale || IsDisposed || WindowState == FormWindowState.Minimized) return;
        _applyingScale = true;
        try
        {
            var area = Screen.FromControl(this).WorkingArea;
            var available = ClientSize.Width > 0 && ClientSize.Height > 0 ? ClientSize : area.Size;
            int automatic = ResponsiveLayout.AutomaticZoom(available, DeviceDpi);
            Theme.SetZoom(automatic + _zoomOffset);
            Font = Theme.Base; _search.Font = Theme.Base; _crumb.Font = Theme.Caps; _title.Font = Theme.Title;
            _side.AdaptWidth(available.Width);
            ResponsiveLayout.Apply(this);
            LayoutHeader();
            _host.Padding = new Padding(Theme.Px(24), Theme.Px(16), Theme.Px(24), Theme.Px(16));
        }
        finally { _applyingScale = false; }
    }

    private void ChangeZoom(int delta, bool reset = false)
    {
        var automatic = ResponsiveLayout.AutomaticZoom(ClientSize, DeviceDpi);
        _zoomOffset = reset ? 0 : Math.Clamp(Theme.ZoomPercent + delta, 90, 140) - automatic;
        ApplyScreenScale();
        Toast.Show(this, L.Pick("Görünüm", "View") + $" · %{Theme.ZoomPercent}");
    }

    private void Relocalize()
    {
        _search.PlaceholderText = L.T("d.searchHint");
        _quick.Text = L.T("d.quick"); _quick.FitWidth();
        _langBtn.Invalidate();
        _userBtn.Text = App.User.DisplayName; _userBtn.FitWidth();
        _statusUser.Text = $"{App.User.DisplayName} · {L.T("role." + App.User.RoleCode)} · {App.User.Username}";
        _statusDb.Text = L.T("d.connected", App.S.Config.Database);
        _side.Rebuild();
        // Açık modül sayfaları yeni dilde yeniden kurulur; hasta/PACS gibi kayıt sayfalarının verisi yenilenir.
        foreach (var pg in _pages.ToList())
        {
            if (pg.View is ModulePage mp) { mp.Relocalize(); pg.Title = mp.TabTitle; }
            else if (pg.View is IWorkspaceView v) { App.Run(this, v.RefreshData); pg.Title = v.TabTitle ?? pg.Title; }
        }
        UpdateHeader();
    }

    private void ApplyTheme()
    {
        BackColor = Theme.Background; _header.BackColor = Theme.Surface; _host.BackColor = Theme.Background;
        _title.ForeColor = Theme.Text; _crumb.ForeColor = Theme.Accent;
        _status.BackColor = Theme.Surface; _status.ForeColor = Theme.Muted;
        _themeBtn.IconName = Theme.Dark ? "sun" : "moon"; _themeBtn.Text = "";
        Theme.ApplyTo(this); _title.ForeColor = Theme.Text; _crumb.ForeColor = Theme.Accent;
        _side.Invalidate(); _header.Invalidate();
    }

    private void OpenStart()
    {
        var start = Catalog.Role(App.User.RoleCode)?.StartModule ?? "dashboard";
        if (start != "dashboard" && Sidebar.CanOpen(start)) OpenModule(start);
        else if (Sidebar.CanOpen("dashboard")) OpenModule("dashboard");
        else { var first = Sidebar.VisibleModules().FirstOrDefault(); if (first != null) OpenModule(first.Code); }
    }

    // ---------------- Sayfalar ----------------
    public void OpenModule(string module) => OpenModuleCore(module, false);
    private void OpenAttentionModule(string module) => OpenModuleCore(module, true);

    private void OpenModuleCore(string module, bool attention)
    {
        var views = WorkspaceCatalog.ForModule(module).Where(v => v.IsVisibleTo(App.User)).ToList();
        if (views.Count == 0) { MessageBox.Show(this, L.T("err.forbidden"), "MEDORA"); return; }
        if (App.User.DisabledModules.Contains(module)) { MessageBox.Show(this, L.T("err.moduleDisabled"), "MEDORA"); return; }
        OpenPage("mod:" + module, module, () => new ModulePage(module, views, CreateView, OpenNavigation), L.T("mod." + module), root: true);
        if (attention && _current?.Key == "mod:" + module && _current.View is ModulePage mp && _alertViews.TryGetValue(module, out var target) && mp.TrySelectView(target) && mp.Current is GridView grid) grid.ShowAttention();
    }

    private void OpenNavigation(NavigationSearch.Hit hit)
    {
        var view = hit.View == null ? WorkspaceCatalog.ForModule(hit.Module).FirstOrDefault(v => NavigationSearch.CanSee(App.User, v)) : WorkspaceCatalog.View(hit.View);
        if (!NavigationSearch.CanSee(App.User, view) || view.Module != hit.Module) return;
        var action = hit.Action == null ? null : view.Actions.FirstOrDefault(a => a.Code == hit.Action);
        if (hit.Action != null && !NavigationSearch.CanUse(App.User, view, action)) return;
        OpenModule(hit.Module);
        if (_current?.Key != "mod:" + hit.Module || _current.View is not ModulePage page || !page.TrySelectView(view.Code)) return;
        if (page.Current is AccountsView accounts)
        {
            if (hit.Section != null) accounts.OpenSection(hit.Section);
            if (action != null)
            {
                accounts.OpenSection("users");
                if (NavigationSearch.CanOpenForm(action)) accounts.OpenNewAction(action.Code);
                else MessageBox.Show(this, L.T("d.nav.selectProfile", L.T(action.LabelKey)), "MEDORA", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        else if (action != null && page.Current is GridView grid)
        {
            if (NavigationSearch.CanOpenForm(action)) grid.OpenNewAction(action.Code);
            else MessageBox.Show(this, L.T("d.nav.selectRecord", L.T(action.LabelKey)), "MEDORA", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    public void OpenPatient(int patientId)
    {
        if (!App.User.Has("patients.view")) { MessageBox.Show(this, L.T("err.forbidden"), "MEDORA"); return; }
        var header = App.Run(this, () => App.S.Patients.Get(App.User, patientId), null);
        if (header == null) return;
        OpenPage("patient:" + patientId, "patients", () => new PatientView(header, OpenSpecial), $"{header.FirstName} {header.LastName}");
    }

    public void OpenSpecial(string kind, DataRow row)
    {
        switch (kind)
        {
            case "pacs": { var id = Convert.ToInt32(row["Id"]); OpenPage("pacs:" + id, "radiology", () => new PacsView(id, OpenPatient), "PACS · " + row["AccessionNo"]); break; }
            case "restoreWizard":
            {
                if (!App.User.Has("system.approve")) { MessageBox.Show(this, L.T("err.forbidden"), "MEDORA"); return; }
                using var w = new RestoreWizardForm((string)row["ArchivePath"]);
                w.ShowDialog(this);
                break;
            }
            case "labResults": { var id = Convert.ToInt32(row["Id"]); OpenPage("lab:" + id, "lab", () => new LabResultView(id), L.T("a.enterResults") + " · " + row["SampleNo"]); break; }
            case "exam":
            {
                var pid = Convert.ToInt32(row["PatientId"]);
                int? appt = row.Table.Columns.Contains("AppointmentId") && row["AppointmentId"] is int a ? a : null;
                int? examId = row.Table.Columns.Contains("ExamId") && row["ExamId"] is int e ? e : null;
                if (examId == null)
                {
                    examId = App.Run(this, () => (int?)App.S.Clinical.StartExam(App.User, pid, appt), null);
                    if (examId == null) return;
                    App.MarkChanged();
                }
                var key = "exam:" + examId;
                OpenPage(key, "exams", () => new ExamView(examId.Value, OpenPatient), L.T("d.exam") + " · " + (row.Table.Columns.Contains("PatientName") ? row["PatientName"] : pid));
                break;
            }
        }
    }

    private Control CreateView(ViewDef v) => v.Custom switch
    {
        "dashboard" => new DashboardView(OpenModule, OpenSpecial),
        "accounts" => new AccountsView(v),
        "hr" => new HrHomeView(),
        "reports" => new ReportsView(),
        "support" => new SupportView(),
        "system" => new SystemView(),
        _ => new GridView(v, OpenPatient, OpenSpecial),
    };

    private void OpenPage(string key, string module, Func<Control> factory, string title, bool root = false)
    {
        var existing = _pages.FirstOrDefault(p => p.Key == key);
        if (existing == null)
        {
            Control view;
            Cursor = Cursors.WaitCursor;
            try { view = factory(); }
            catch (Exception ex) { App.Report(this, ex); return; }
            finally { Cursor = Cursors.Default; }
            view.Dock = DockStyle.Fill; view.Visible = false;
            existing = new PageInfo { Key = key, Module = module, Title = title, View = view };
            _pages.Add(existing);
            _host.Controls.Add(view);
            Theme.ApplyTo(view);
            ResponsiveLayout.Apply(view);
            TrimPages();
        }
        if (_current != null && _current != existing)
        {
            if (root) _history.Clear(); else _history.Add(_current.Key);
        }
        Show(existing);
    }

    private void Show(PageInfo page)
    {
        if (_current != null && _current != page) { _current.View.Visible = false; }
        _current = page;
        page.View.Visible = true; page.View.BringToFront();
        // Başka bir ekranda yapılan değişiklik (ör. randevu iptali) bu sayfaya dönüldüğünde hemen görünsün
        if (page.SeenVersion >= 0 && page.SeenVersion < App.DataVersion && page.Workspace is { } ws && !page.Dirty)
        {
            if (App.Run(this, ws.RefreshData)) page.SeenVersion = App.DataVersion;
        }
        else if (page.SeenVersion < 0) page.SeenVersion = App.DataVersion;
        _pages.Remove(page); _pages.Add(page); // en son kullanılan sona
        _side.SetActive(page.Module);
        UpdateHeader();
        ResponsiveLayout.Apply(page.View);
    }

    private void UpdateHeader()
    {
        if (_current == null) return;
        _title.Text = _current.Title;
        _headerTip.SetToolTip(_title, _title.Text);
        var mod = Catalog.Module(_current.Module);
        var grp = mod == null ? null : Catalog.Groups.FirstOrDefault(g => g.Code == mod.Group);
        _crumb.Text = (grp != null ? L.T("grp." + grp.Code) : "MEDORA").ToUpper(L.Culture());
        _back.Visible = _history.Count > 0;
        LayoutHeader();
    }

    private void GoBack()
    {
        while (_history.Count > 0)
        {
            var key = _history[^1]; _history.RemoveAt(_history.Count - 1);
            var page = _pages.FirstOrDefault(p => p.Key == key);
            if (page != null) { Show(page); return; }
        }
        UpdateHeader();
    }

    /// <summary>En fazla 10 sayfa bellekte tutulur; en eski ve kaydedilmemiş değişikliği olmayan sayfa kapatılır.</summary>
    private void TrimPages()
    {
        while (_pages.Count > MaxCachedPages)
        {
            var victim = _pages.FirstOrDefault(p => p != _current && !p.Dirty);
            if (victim == null) break;
            _pages.Remove(victim); _history.RemoveAll(k => k == victim.Key);
            _host.Controls.Remove(victim.View); victim.View.Dispose();
        }
    }

    private IWorkspaceView CurrentView => _current?.Workspace;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.Add: case Keys.Control | Keys.Oemplus: ChangeZoom(5); return true;
            case Keys.Control | Keys.Subtract: case Keys.Control | Keys.OemMinus: ChangeZoom(-5); return true;
            case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: ChangeZoom(0, true); return true;
            case Keys.Control | Keys.Shift | Keys.K: _side.FocusSearch(); return true;
            case Keys.Control | Keys.K: _search.Focus(); _search.SelectAll(); return true;
            case Keys.Control | Keys.W: case Keys.Alt | Keys.Left: GoBack(); return true;
            case Keys.F5:
                if (CurrentView is not IWorkspaceView { HasUnsavedChanges: true } || App.Confirm(this, L.T("common.unsaved")))
                    App.Run(this, () => CurrentView?.RefreshData());
                return true;
            case Keys.Control | Keys.N: if (CurrentView?.NewItem() != true) ShowQuickMenu(); return true;
            case Keys.Control | Keys.S: if (CurrentView?.Save() == true) Toast.Show(this, L.T("common.saved")); return true;
            case Keys.Escape when _search.Focused: _search.Clear(); _current?.View.Focus(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------------- Arama, hızlı işlem, bildirim ----------------
    private void OpenSearch(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2) return;
        var hits = App.Run(this, () => App.S.Search.Search(App.User, text.Trim(), 30), null);
        if (hits == null) return;
        var menu = new ContextMenuStrip { Font = Theme.Base, ShowImageMargin = false };
        if (hits.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("web.search.none")) { Enabled = false });
        foreach (var h in hits)
        {
            var item = new ToolStripMenuItem($"{(L.Has("d.hit." + h.Kind) ? L.T("d.hit." + h.Kind) : h.Kind)} · {h.Title}   {h.Subtitle}");
            item.Click += (_, _) =>
            {
                if (h.Kind == "patient") OpenPatient(h.Id);
                else if (h.Kind == "module") OpenModule(h.Title2());
                else if (h.Module != null && App.User.Has(h.Module + ".view")) OpenModule(h.Module);
            };
            menu.Items.Add(item);
        }
        menu.Show(_search, new Point(0, _search.Height + 2));
    }

    private void ShowQuickMenu()
    {
        var menu = new ContextMenuStrip { Font = Theme.Base };
        void Add(string view, string action)
        {
            var v = WorkspaceCatalog.View(view); var a = v?.Actions.FirstOrDefault(x => x.Code == action);
            if (a == null || !App.User.Has(a.Permission) || !App.User.Has(v.Permission)) return;
            menu.Items.Add(L.T(a.LabelKey), Icons.Bitmap("plus", 16, Theme.Gold), (_, _) =>
            {
                var r = ActionDialog.Execute(this, a, null);
                if (r?.OpenPatientId is int pid) OpenPatient(pid);
                App.Run(this, () => CurrentView?.RefreshData());
            });
        }
        Add("patients", "registerPatient"); Add("appointments", "book"); Add("emergency", "registerEr"); Add("lab", "newLabOrder");
        Add("radiology", "newRadOrder"); Add("ticketsMine", "newTicket"); Add("accounts", "createAccount"); Add("purchaseRequests", "newPurchase");
        if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("common.empty")) { Enabled = false });
        menu.Show(_quick, new Point(0, _quick.Height + 2));
    }

    private void RefreshBell()
    {
        var n = App.Run(this, () => App.S.Notifications.UnreadCount(App.User), 0);
        _bell.Text = n > 0 ? n.ToString() : "";
    }

    private void ShowNotifications()
    {
        var t = App.Run(this, () => App.S.Notifications.List(App.User, 20), null);
        if (t == null) return;
        var menu = new ContextMenuStrip { Font = Theme.Base, ShowImageMargin = false, MaximumSize = new Size(520, 600) };
        if (t.Rows.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("common.empty")) { Enabled = false });
        foreach (DataRow r in t.Rows)
        {
            var title = L.Pick(r["TitleTr"] as string, r["TitleEn"] as string);
            var body = L.Pick(r["BodyTr"] as string, r["BodyEn"] as string);
            var item = new ToolStripMenuItem($"{(r["ReadAt"] == DBNull.Value ? "● " : "")}{title} — {body} ({L.DateTimeText((DateTime)r["CreatedAt"])})");
            var id = Convert.ToInt64(r["Id"]);
            var kind=r["RefType"] as string;
            int? refId=r["RefId"] is DBNull ? null : Convert.ToInt32(r["RefId"]);
            item.Click += (_, _) => { App.Run(this, () => App.S.Notifications.MarkRead(App.User, id)); RefreshBell();
                var module=kind switch {"Ticket"=>"tickets","LabOrder"=>"lab","RadiologyOrder"=>"radiology","PatientRemoval"=>"accounts","PermissionRequest"=>"accounts","Leave"=>"hr",_=>null};
                if(module!=null && Sidebar.CanOpen(module))
                {
                    OpenModule(module);
                    if(_current?.View is ModulePage mp && refId.HasValue)
                    {
                        var views = kind switch { "Ticket"=>new[]{"ticketsAssigned","ticketsUnit","ticketsMine"}, "PatientRemoval"=>new[]{"patientRemoval"}, "PermissionRequest"=>new[]{"permissionRequests"}, "Leave"=>new[]{"leaves"}, "LabOrder"=>new[]{"lab"}, "RadiologyOrder"=>new[]{"radiology"}, _=>Array.Empty<string>() };
                        var found=false;
                        foreach(var view in views) if(mp.TrySelectView(view) && mp.Current is GridView grid && grid.ShowRecord(refId.Value)) {found=true;break;}
                        if(!found && views.Length>0) MessageBox.Show(this,L.T("d.alert.recordMissing"),"MEDORA",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    }
                }
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("d.markAllRead"), null, (_, _) => { App.Run(this, () => App.S.Notifications.MarkRead(App.User)); RefreshBell(); });
        menu.Show(_bell, new Point(_bell.Width - 520, _bell.Height + 2));
    }

    private void ShowUserMenu()
    {
        var menu = new ContextMenuStrip { Font = Theme.Base };
        menu.Items.Add(new ToolStripMenuItem($"{App.User.DisplayName} · {L.T("role." + App.User.RoleCode)}") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("web.pw.title"), Icons.Bitmap("key", 16, Theme.Gold), (_, _) => { using var f = new ChangePasswordForm(false); f.ShowDialog(this); });
        menu.Items.Add(L.Pick("Yakınlaştır (+)", "Zoom in (+)"), null, (_, _) => ChangeZoom(5));
        menu.Items.Add(L.Pick("Uzaklaştır (−)", "Zoom out (−)"), null, (_, _) => ChangeZoom(-5));
        menu.Items.Add(L.Pick("Otomatik görünüm (Ctrl+0)", "Automatic view (Ctrl+0)"), null, (_, _) => ChangeZoom(0, true));
        menu.Items.Add(L.T("d.shortcuts"), null, (_, _) => MessageBox.Show(this, L.T("d.shortcutsText"), "MEDORA"));
        menu.Items.Add(L.T("d.logout"), Icons.Bitmap("logout", 16, Theme.Danger), (_, _) => Logout());
        menu.Show(_userBtn, new Point(_userBtn.Width - 240, _userBtn.Height + 2));
    }

    // ---------------- Oturum ----------------
    private void Heartbeat()
    {
        // Etkin kullanıcıda oturum uzatılır; zaman aşımı veya hesap pasifleştirme durumunda çıkış yapılır.
        if (DateTime.UtcNow - _lastInput > TimeSpan.FromMinutes(App.S.Auth.SessionTimeoutMinutes) || !App.Run(this, () => App.S.Auth.Touch(App.User), false))
        {
            _heartbeat.Stop();
            MessageBox.Show(this, L.T("err.session"), "MEDORA", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoggedOut = true; Close(); return;
        }
        var fresh = App.Run(this, () => App.S.Auth.LoadContext(App.User.UserId, App.User.SessionId, App.User.Client, App.User.Machine, App.User.Ip), null);
        if (fresh == null || fresh.RoleCode != App.User.RoleCode || fresh.OrgUnitId != App.User.OrgUnitId || fresh.AssistantDoctorId != App.User.AssistantDoctorId || fresh.MustChangePassword ||
            !fresh.Permissions.SetEquals(App.User.Permissions) || !fresh.DisabledModules.SetEquals(App.User.DisabledModules))
        {
            _heartbeat.Stop(); App.Run(this, () => App.S.Auth.Logout(App.User));
            MessageBox.Show(this, L.Pick("Hesap erişim durumunuz değişti. Güncel yetkilerle devam etmek için tekrar giriş yapın.", "Your access policy has changed. Sign in again to continue with current permissions."), "MEDORA", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoggedOut = true; Close(); return;
        }
        if (++_beats % 5 == 1) MaintenanceJobs.RunOnce(App.S, "Desktop.Maintenance");
        RefreshBell();
        RefreshAlerts();
        if(_current?.View is ModulePage && _current.Dirty==false && CurrentView is GridView or DashboardView) App.Run(this,()=>CurrentView.RefreshData());
    }
    private static bool CanReceiveChat(MEDORA.Data.Infrastructure.UserContext user) =>
        user != null && !user.IsPatient && user.Has("support.view") && user.Has("support.edit");

    // Incoming visitor messages only. A fresh session/permission check precedes displaying any details.
    // A baseline avoids replaying historical conversations every time the application starts.
    private async Task CheckChatNotice()
    {
        var user = App.User;
        if (_chatNoticeBusy || IsDisposed || Disposing || !CanReceiveChat(user)) return;
        _chatNoticeBusy = true;
        try
        {
            var services = App.S;
            var previous = _lastVisitorMessage;
            var result = await Task.Run(() =>
            {
                long latest = services.Support.LatestVisitorMessageId(user);
                if (!previous.HasValue || latest <= previous.Value) return (Latest: latest, Notices: (DataTable)null, Allowed: true);
                if (!services.Auth.SessionActive(user)) return (Latest: latest, Notices: (DataTable)null, Allowed: false);
                var fresh = services.Auth.LoadContext(user.UserId, user.SessionId, user.Client, user.Machine, user.Ip);
                if (!CanReceiveChat(fresh)) return (Latest: latest, Notices: (DataTable)null, Allowed: false);
                return (Latest: latest, Notices: services.Support.IncomingNotices(fresh, previous.Value, latest), Allowed: true);
            });
            if (IsDisposed || Disposing || !ReferenceEquals(user, App.User) || LoggedOut) return;
            _lastVisitorMessage = Math.Max(_lastVisitorMessage ?? 0L, result.Latest);
            if (!result.Allowed) { _chatToast?.Close(); return; }
            if (result.Notices == null || result.Notices.Rows.Count == 0 || !CanReceiveChat(App.User)) return;
            var first = result.Notices.Rows[0];
            int chatId = Convert.ToInt32(first["ChatId"]);
            string subject = Convert.ToString(first["Subject"]) ?? "";
            subject = string.Join(" ", subject.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (subject.Length > 100) subject = subject[..100] + "…";
            int count = result.Notices.Rows.Cast<DataRow>().Sum(r => Convert.ToInt32(r["MessageCount"]));
            ChatNoticeSound.Play();
            _chatToast?.Close();
            if (WindowState != FormWindowState.Minimized)
            {
                var toast = ChatToast.ShowNotice(this, subject, chatId, count, () => OpenChatNotice(chatId));
                _chatToast = toast;
                toast.FormClosed += (_, _) => { if (ReferenceEquals(_chatToast, toast)) _chatToast = null; };
            }
            RefreshBell(); RefreshAlerts();
            if (_current?.View is ModulePage page && page.Current is SupportView support && !support.HasDraft) support.RefreshData();
        }
        catch (Exception) { /* A temporary SQL outage must not interrupt work; retry at the next poll. */ }
        finally { _chatNoticeBusy = false; }
    }

    private void OpenChatNotice(int chatId)
    {
        var u = App.User;
        if (!CanReceiveChat(u) || LoggedOut) return;
        bool allowed = App.Run(this, () => App.S.Auth.SessionActive(u) && CanReceiveChat(App.S.Auth.LoadContext(u.UserId,u.SessionId,u.Client,u.Machine,u.Ip)), false);
        if (!allowed || !Sidebar.CanOpen("support")) return;
        OpenModule("support");
        if (_current?.View is ModulePage page && page.TrySelectView("support") && page.Current is SupportView view)
            view.OpenConversation(chatId);
    }

    private int _beats;
    private bool _alertsRunning;
    private Dictionary<string,string> _alertViews = new();
    private void OnDataChanged() { RefreshBell(); RefreshAlerts(); if (_current?.View is ModulePage && !_current.Dirty && CurrentView is DashboardView) App.Run(this,()=>CurrentView.RefreshData()); }

    /// <summary>Menüdeki bildirim ışıkları arka planda hesaplanır (arayüz donmaz); her dakika ve her kayıt değişikliğinden sonra yenilenir.</summary>
    private void RefreshAlerts()
    {
        if (_alertsRunning || App.User == null) return;
        _alertsRunning = true;
        var s = App.S; var u = App.User; var version = App.DataVersion;
        Task.Run(() => { var destinations=new Dictionary<string,string>(); try { return (Counts:MEDORA.Data.Workspace.WorkQueue.ModuleAlerts(s,u,destinations), Destinations:destinations); } catch { return (Counts:(Dictionary<string,MEDORA.Data.Workspace.WorkQueue.Counts>)null,Destinations:destinations); } })
            .ContinueWith(t =>
            {
                if (IsDisposed) return;
                try { BeginInvoke(() => {
                    _alertsRunning = false;
                    if (version != App.DataVersion || !ReferenceEquals(u, App.User)) { RefreshAlerts(); return; }
                    if (t.Status != TaskStatus.RanToCompletion || t.Result.Counts == null) return;
                    _side.Alerts = t.Result.Counts; _alertViews=t.Result.Destinations; _side.Invalidate();
                }); } catch (InvalidOperationException) { }
            });
    }

    private void Logout()
    {
        if (_pages.Any(p => p.Dirty) && !App.Confirm(this, L.T("common.unsaved"))) return;
        App.Run(this, () => App.S.Auth.Logout(App.User));
        LoggedOut = true; Close();
    }

    private void OnClosingForm(object sender, FormClosingEventArgs e)
    {
        if (!LoggedOut && _pages.Any(p => p.Dirty) && !App.Confirm(this, L.T("common.unsaved"))) { e.Cancel = true; return; }
        if (!LoggedOut) try { App.S.Auth.Logout(App.User); } catch { }
        _chatToast?.Close(); _headerTip.Dispose(); _resizeLayout.Stop(); _resizeLayout.Dispose(); _chatNotice.Stop(); _chatNotice.Dispose(); _heartbeat.Stop(); Application.RemoveMessageFilter(_activityFilter); App.DataChanged -= OnDataChanged; Theme.Changed -= ApplyTheme; L.LanguageChanged -= Relocalize; App.LogoChanged -= _side.Invalidate;
    }

    /// <summary>Uygulama simgesi (Assets\medora.ico, exe'ye de gömülü).</summary>
    public static Icon MakeIcon()
    {
        using var st = typeof(MainForm).Assembly.GetManifestResourceStream("medora.ico");
        return st == null ? SystemIcons.Application : new Icon(st);
    }

    private sealed class ActivityFilter : IMessageFilter
    {
        private readonly Action _touch;
        private readonly MainForm _owner;
        public ActivityFilter(MainForm owner, Action touch) { _owner = owner; _touch = touch; }
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg is 0x0100 or 0x0201 or 0x0204 or 0x020A) _touch();
            if (m.Msg == 0x020A && (Control.ModifierKeys & Keys.Control) != 0 && Form.ActiveForm == _owner)
            {
                int delta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xffff));
                if (delta != 0) _owner.ChangeZoom(Math.Sign(delta) * 5);
                return true;
            }
            return false;
        }
    }
}

internal static class HitExt { public static string Title2(this MEDORA.Data.Services.SearchService.Hit h) => h.Module ?? h.Title; }

/// <summary>
/// Modül sayfası. Tek ekranlı modüllerde ekran doğrudan gösterilir; birden çok ekranı olan modüllerde
/// (ör. Randevu: takvim ve web randevu talepleri) üstte sade bir seçim çubuğu bulunur. Ekranlar ilk açılışta oluşturulur.
/// </summary>
public sealed class ModulePage : UserControl, IWorkspaceView
{
    private readonly string _module;
    private readonly List<ViewDef> _views;
    private readonly Func<ViewDef, Control> _factory;
    private readonly Dictionary<string, Control> _made = new();
    private readonly Dictionary<string, int> _seen = new();
    private readonly SegmentBar _bar = new() { Dock = DockStyle.Top };
    private readonly NavigationFinder _finder;
    private readonly Panel _body = new() { Dock = DockStyle.Fill, Tag = "bg" };
    private int _index;
    public string TabTitle => L.T("mod." + _module);

    public ModulePage(string module, List<ViewDef> views, Func<ViewDef, Control> factory, Action<NavigationSearch.Hit> openNavigation)
    {
        _module = module; _views = views; _factory = factory; Dock = DockStyle.Fill; BackColor = Theme.Background; Tag = "bg";
        _bar.Selected += i => Select(i);
        Controls.Add(_body);
        if (views.Count > 1 || views.Any(v => v.Actions.Length > 0 || v.Custom == "accounts"))
        {
            _finder = new NavigationFinder(module, false, openNavigation) { Dock = DockStyle.Top };
            Controls.Add(_finder);
        }
        if (views.Count > 1) Controls.Add(_bar);
        Relocalize();
        Load += (_, _) => Select(0);
    }

    public void Relocalize()
    {
        _finder?.Relocalize();
        _bar.Items = _views.Select(v => L.T(v.TitleKey)).ToList();
        _bar.Index = _index; _bar.Reflow(); _bar.Invalidate();
        foreach (var c in _made.Values.OfType<IWorkspaceView>()) App.Run(FindForm(), c.RefreshData);
    }

    private bool Select(int i)
    {
        if (i < 0 || i >= _views.Count) return false;
        var v = _views[i];
        if (!NavigationSearch.CanSee(App.User, v)) return false;
        if (!_made.TryGetValue(v.Code, out var c))
        {
            c = App.Run(FindForm(), () => _factory(v), null);
            if (c == null) return false;
            c.Dock = DockStyle.Fill; _made[v.Code] = c; _body.Controls.Add(c); Theme.ApplyTo(c);
        }
        else if (c is IWorkspaceView { HasUnsavedChanges: false } wv && (!_seen.TryGetValue(v.Code, out var seen) || seen != App.DataVersion)) App.Run(FindForm(), wv.RefreshData);
        _index = i; _bar.Index = i; _bar.Invalidate();
        _seen[v.Code] = App.DataVersion;
        foreach (Control x in _body.Controls) x.Visible = x == c;
        c.BringToFront();
        ResponsiveLayout.Apply(c);
        return true;
    }

    public void SelectView(string code) => TrySelectView(code);
    public bool TrySelectView(string code) { var i = _views.FindIndex(v => v.Code == code); return i >= 0 && Select(i); }
    public IWorkspaceView Current => _index < _views.Count && _made.TryGetValue(_views[_index].Code, out var c) ? c as IWorkspaceView : null;
    public void RefreshData() => Current?.RefreshData();
    public bool NewItem() => Current?.NewItem() ?? false;
    public bool Save() => Current?.Save() ?? false;
    public bool HasUnsavedChanges => _made.Values.Any(c => c is IWorkspaceView { HasUnsavedChanges: true });
}

/// <summary>Sayfa içi ekran seçimi: yatay, sade "hap" düğmeler (iç içe sekme kalabalığı yerine).</summary>
public sealed class SegmentBar : Control
{
    public List<string> Items { get; set; } = new();
    public int Index { get; set; }
    public event Action<int> Selected;
    private readonly List<Rectangle> _rects = new();
    private int _hover = -1;

    public void Reflow()
    {
        if (Width < 40) return;
        int x = 0, rows = 1;
        foreach (var item in Items)
        {
            int w = Math.Min(Width, TextRenderer.MeasureText(item, Theme.Bold).Width + 32);
            if (x > 0 && x + w > Width) { rows++; x = 0; }
            x += w + 6;
        }
        int h = rows * Math.Max(40, Theme.Px(40)) + 12;
        if (Height != h) Height = h;
        Invalidate();
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Reflow(); }

    public SegmentBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 52; TabStop = true; Theme.Changed += Invalidate;
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Background);
        _rects.Clear();
        var x = 0; var y = 6; var rowHeight = Math.Max(40, Theme.Px(40));
        for (var i = 0; i < Items.Count; i++)
        {
            var font = i == Index ? Theme.Bold : Theme.Base;
            var w = Math.Min(Math.Max(1, Width), TextRenderer.MeasureText(Items[i], Theme.Bold).Width + 32);
            if (x > 0 && x + w > Width) { x = 0; y += rowHeight; }
            var r = new Rectangle(x, y, w, rowHeight - 6);
            _rects.Add(r);
            if (i == Index || i == _hover)
                using (var path = Icons.Rounded(r, 17)) using (var b = new SolidBrush(i == Index ? Theme.Primary : Theme.AccentSoft)) g.FillPath(b, path);
            TextRenderer.DrawText(g, Items[i], font, r, i == Index ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (Focused && i == Index) using (var p = new Pen(Theme.Accent) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, r.X + 3, r.Y + 3, r.Width - 7, r.Height - 7);
            x += w + 6;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = _rects.FindIndex(r => r.Contains(e.Location));
        if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e) { var i = _rects.FindIndex(r => r.Contains(e.Location)); if (i >= 0) Selected?.Invoke(i); Focus(); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Right && Index < Items.Count - 1) Selected?.Invoke(Index + 1);
        else if (e.KeyCode == Keys.Left && Index > 0) Selected?.Invoke(Index - 1);
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>
/// Sol menü (lacivert): grup başlıkları küçük büyük harfli etiketlerdir; altında yalnız kullanıcının açabildiği modüller listelenir.
/// Gruplar tıklanarak daraltılabilir; menü tamamen simge görünümüne küçültülebilir. Fare tekerleği ile kaydırılır.
/// </summary>
public sealed class Sidebar : Control
{
    private const int Expanded = 264, CollapsedWidth = 68;
    private int _expandedWidth = Expanded;
    private bool _autoCollapsed;
    private bool _manualCollapsed;
    private readonly Action<string> _open;
    private readonly Action<string> _openAttention;
    private readonly Dictionary<string, Rectangle> _badges = new();
    private readonly NavigationFinder _finder;
    private int MenuTop => _collapsed ? 92 : 84 + _finder.Height + 8;
    private readonly List<(Rectangle R, string Module, string Group, bool IsGroup)> _hits = new();
    private readonly HashSet<string> _collapsedGroups = new();
    private bool _collapsed;
    private string _active, _hover;
    private int _scroll, _contentHeight;
    private readonly ToolTip _badgeTip = new();

    public Sidebar(Action<string> open, Action<NavigationSearch.Hit> openNavigation, Action<string> openAttention)
    {
        _open = open; _openAttention = openAttention; Dock = DockStyle.Left; Width = Expanded;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        _finder = new NavigationFinder(null, true, openNavigation) { Location = new Point(0, 84), Width = Width, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        _finder.SizeChanged += (_, _) => { _scroll = 0; Invalidate(); };
        Controls.Add(_finder);
    }

    public void AdaptWidth(int available)
    {
        _expandedWidth = Math.Clamp(Theme.Px(Expanded), 246, Math.Max(246, Math.Min(390, available / 3)));
        _autoCollapsed = available < 1050;
        ApplyCollapsed(_manualCollapsed || _autoCollapsed);
    }
    private void ApplyCollapsed(bool collapsed)
    {
        if (_collapsed != collapsed) { _collapsed = collapsed; _finder.ClearSearch(); _scroll = 0; }
        _finder.Visible = !_collapsed;
        Width = _collapsed ? CollapsedWidth : _expandedWidth;
        Invalidate();
    }
    public void Rebuild() { _finder.Relocalize(); Invalidate(); }
    public void FocusSearch()
    {
        if (_collapsed) Toggle();
        _finder.FocusInput();
    }
    private void Toggle()
    {
        _manualCollapsed = !_collapsed;
        ApplyCollapsed(_manualCollapsed);
    }
    /// <summary>Modül başına süresi geçen iş sayısı (menüdeki kırmızı bildirim ışığı).</summary>
    public Dictionary<string, MEDORA.Data.Workspace.WorkQueue.Counts> Alerts { get; set; } = new();
    public void SetActive(string module)
    {
        _active = module;
        var grp = Catalog.Module(module)?.Group;
        if (grp != null) _collapsedGroups.Remove(grp);
        Invalidate();
    }

    /// <summary>Kullanıcının en az bir ekranını görebildiği ve kapatılmamış modül.</summary>
    public static bool CanOpen(string module) => !App.User.DisabledModules.Contains(module) && WorkspaceCatalog.ForModule(module).Any(v => v.IsVisibleTo(App.User));
    public static IEnumerable<ModuleDef> VisibleModules() => Catalog.Modules.Where(m => CanOpen(m.Code));

    private IEnumerable<(MenuGroup G, List<ModuleDef> M)> Items() =>
        Catalog.Groups.Select(g => (g, VisibleModules().Where(m => m.Group == g.Code).ToList())).Where(x => x.Item2.Count > 0);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new LinearGradientBrush(ClientRectangle, Theme.Navy, Theme.Navy2, 90f)) g.FillRectangle(bg, ClientRectangle);
        _hits.Clear(); _badges.Clear();
        var top = MenuTop;
        var saved = g.Save();
        g.SetClip(new Rectangle(0, Math.Min(top, Height), Width, Math.Max(0, Height - top)), CombineMode.Intersect);
        var y = top - _scroll;
        foreach (var (grp, mods) in Items())
        {
            var open = !_collapsedGroups.Contains(grp.Code) || _collapsed;
            if (!_collapsed)
            {
                var gr = new Rectangle(14, y, Width - 28, 28);
                var hover = _hover == "grp:" + grp.Code;
                TextRenderer.DrawText(g, L.T("grp." + grp.Code).ToUpper(L.Culture()), Theme.Caps, new Rectangle(gr.X + 8, gr.Y, gr.Width - 30, gr.Height),
                    hover ? Theme.GoldLight : Color.FromArgb(0x8D, 0x98, 0xA8), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                Icons.Draw(g, open ? "chevronDown" : "chevron", new RectangleF(gr.Right - 16, gr.Y + 9, 10, 10), Color.FromArgb(0x6E, 0x7A, 0x8C), 1.4f);
                _hits.Add((gr, null, grp.Code, true)); y += 30;
            }
            else y += 6;
            if (!open)
            {
                if (!_collapsed && mods.Any(m => Alerts.TryGetValue(m.Code, out var a) && a.Pending > 0))
                    using (var dot = new SolidBrush(Color.FromArgb(0xFF, 0x5A, 0x5F))) g.FillEllipse(dot, Width - 50, y - 20, 8, 8);
                y += 4; continue;
            }
            foreach (var m in mods)
            {
                var r = new Rectangle(10, y, Width - 20, Math.Max(38, Theme.Px(38)));
                DrawItem(g, r, m.Code, m.Icon, L.T("mod." + m.Code));
                _hits.Add((r, m.Code, grp.Code, false)); y += r.Height + 2;
            }
            y += 10;
        }
        _contentHeight = y + _scroll + 20;
        g.Restore(saved);
        _hits.RemoveAll(h => h.R.Bottom <= top || h.R.Top >= Height);
        int maxScroll = Math.Max(0, _contentHeight - Height);
        if (_scroll > maxScroll) { _scroll = maxScroll; Invalidate(); }
        // Üst marka alanı (kaydırılan menünün üstünde sabit)
        var head = new Rectangle(0, 0, Width, 78);
        using (var hb = new SolidBrush(Theme.Navy)) g.FillRectangle(hb, head);
        using (var sep = new Pen(Color.FromArgb(40, Theme.Gold))) g.DrawLine(sep, 18, head.Bottom - 1, Width - 18, head.Bottom - 1);
        if (App.CustomLogo != null) g.DrawImage(App.CustomLogo, new RectangleF(18, 20, 36, 36));
        else Icons.Logo(g, new RectangleF(18, 20, 36, 36));
        if (!_collapsed)
        {
            TextRenderer.DrawText(g, "M E D O R A", Theme.Brand, new Rectangle(62, 16, Math.Max(1, Width - 104), 29), Color.White, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, L.T("d.panelTag").ToUpper(L.Culture()), Theme.Caps, new Rectangle(65, 43, Math.Max(1, Width - 105), 20), Theme.Gold, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        var toggle = _collapsed ? new Rectangle((Width - 24) / 2, 60, 24, 16) : new Rectangle(Width - 36, 28, 24, 24);
        if (!_collapsed) Icons.Draw(g, "menu", new RectangleF(toggle.X + 4, toggle.Y + 4, 16, 16), Theme.SidebarText, 1.6f);
        else Icons.Draw(g, "chevron", new RectangleF(toggle.X + 7, toggle.Y + 2, 11, 11), Theme.SidebarText, 1.6f);
        _hits.Add((toggle, "__toggle", null, false));
        if (Focused) using (var p = new Pen(Theme.Accent)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    private void DrawItem(Graphics g, Rectangle r, string module, string icon, string text)
    {
        var active = module == _active;
        var hover = module == _hover;
        if (active || hover)
            using (var path = Icons.Rounded(r, 10)) using (var b = new SolidBrush(active ? Color.FromArgb(46, Theme.Gold) : Color.FromArgb(22, 255, 255, 255))) g.FillPath(b, path);
        if (active) using (var bar = new SolidBrush(Theme.Gold)) g.FillRectangle(bar, r.X, r.Y + 9, 3, r.Height - 18);
        var color = active ? Theme.GoldLight : hover ? Color.White : Theme.SidebarText;
        Icons.Draw(g, icon ?? "file", new RectangleF(_collapsed ? r.X + (r.Width - 18) / 2f : r.X + 14, r.Y + (r.Height - 18) / 2f, 18, 18), color, 1.6f);
        var pending = Alerts.TryGetValue(module, out var al) ? al.Pending : 0;
        var overdue = al?.Overdue ?? 0;
        if (_collapsed)
        {
            if (pending > 0) using (var dot = new SolidBrush(overdue > 0 ? Color.FromArgb(0xE5, 0x86, 0x83) : Theme.Gold)) g.FillEllipse(dot, r.X + r.Width / 2f + 5, r.Y + 7, 9, 9);
            return;
        }
        var textRight = r.Width - 50;
        if (pending > 0)
        {
            // Tek, küçük rozet: toplam bekleyen iş, gecikme varsa sıcak renk.
            var num = pending > 99 ? "99+" : pending.ToString();
            var w = TextRenderer.MeasureText(num, Theme.Small).Width + 12;
            var pill = new Rectangle(r.Right - w - 10, r.Y + (r.Height - 20) / 2, w, 20);
            // Sade kontur; tüm satırı kırmızıya boyamadan müdahale gereken kaydı ayırır.
            var badgeColor = overdue > 0 ? Color.FromArgb(255, 188, 183) : Theme.GoldLight;
            using (var path = Icons.Rounded(pill, 6))
            using (var pen = new Pen(Color.FromArgb(110, badgeColor))) g.DrawPath(pen, path);
            TextRenderer.DrawText(g, num, Theme.Small, pill, badgeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            _badges[module] = pill;
            textRight = Math.Max(8, pill.Left - (r.X + 44) - 6);
        }
        TextRenderer.DrawText(g, text, active ? Theme.Bold : Theme.Base, new Rectangle(r.X + 44, r.Y, textRight, r.Height), active ? Color.White : color, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = _hits.LastOrDefault(x => (e.Y >= MenuTop || x.Module == "__toggle") && x.R.Contains(e.Location));
        var key = h.Module ?? (h.IsGroup ? "grp:" + h.Group : null);
        if (key != _hover) { _hover = key; Cursor = key != null ? Cursors.Hand : Cursors.Default;
            _badgeTip.SetToolTip(this, key!=null && Catalog.Module(key) != null ? L.T("mod." + key) + (Alerts.TryGetValue(key,out var counts) && counts.Pending>0 ? " · " + L.T("d.alert.tip",counts.Pending,counts.Overdue) : "") : ""); Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var max = Math.Max(0, _contentHeight - Height);
        _scroll = Math.Max(0, Math.Min(max, _scroll - e.Delta / 2)); Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var h = _hits.LastOrDefault(x => (e.Y >= MenuTop || x.Module == "__toggle") && x.R.Contains(e.Location));
        if (h.Module == "__toggle") { Toggle(); return; }
        if (h.IsGroup) { if (!_collapsedGroups.Remove(h.Group)) _collapsedGroups.Add(h.Group); Invalidate(); return; }
        if (h.Module != null)
        {
            var attention = _badges.TryGetValue(h.Module, out var badge) && badge.Contains(e.Location);
            _finder.ClearSearch(); _active = h.Module; Invalidate();
            if (attention) _openAttention(h.Module); else _open(h.Module);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var modules = _hits.Where(h => h.Module != null && h.Module != "__toggle").Select(h => h.Module).ToList();
        var i = modules.IndexOf(_active);
        if (e.KeyCode == Keys.Down && modules.Count > 0) { _active = modules[Math.Min(modules.Count - 1, i + 1)]; Invalidate(); }
        else if (e.KeyCode == Keys.Up && modules.Count > 0) { _active = modules[Math.Max(0, i - 1)]; Invalidate(); }
        else if (e.KeyCode == Keys.Enter && _active != null) _open(_active);
        base.OnKeyDown(e);
    }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}
