using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>Sekme içinde gösterilen görünümlerin ortak sözleşmesi (kısayollar: F5 yenile, Ctrl+N yeni, Ctrl+S kaydet).</summary>
public interface IWorkspaceView
{
    string TabTitle { get; }
    void RefreshData();
    bool NewItem() => false;
    bool Save() => false;
    bool HasUnsavedChanges => false;
}

/// <summary>Tablo verisini yerelleştirilmiş başlık, durum etiketi, yerel saat ve TR/EN alan seçimiyle gösterir.</summary>
public static class GridBinder
{
    public static void Bind(DataGridView g, DataTable t, IEnumerable<string> hidden = null, DataView view = null)
    {
        // Sütunlar elle ve yalnızca metin sütunu olarak üretilir. Otomatik üretimde bool alanlar onay kutusu,
        // byte[] alanlar resim sütunu olur; biçimlendirmede metin döndürülünce Windows'ta
        // "Hücrenin biçimlendirilmiş değeri hatalı türde" (FormatException) oluşuyordu.
        g.DataSource = null;
        g.Columns.Clear();
        g.AutoGenerateColumns = false;
        var hide = new HashSet<string>(hidden ?? Array.Empty<string>()) { "Id", "RowVer", "TotalCount", "_Q", "_Ord", "_Attention", "_PageRank", "_PageWhen", "IsOverdue", "IsSample", "IsSynthetic" };
        var en = L.IsEn;
        foreach (DataColumn dc in t.Columns)
        {
            if (dc.DataType == typeof(byte[])) continue;
            var n = dc.ColumnName;
            var c = new DataGridViewTextBoxColumn { DataPropertyName = n, Name = n, ValueType = typeof(string) };
            c.Visible = !(hide.Contains(n) || (n.EndsWith("Id") && n.Length > 2));
            if (c.Visible && n.EndsWith("En") && t.Columns.Contains(n[..^2] + "Tr")) c.Visible = en;
            if (c.Visible && n.EndsWith("Tr") && t.Columns.Contains(n[..^2] + "En")) c.Visible = !en;
            c.HeaderText = L.Has("col." + n) ? L.T("col." + n) : n;
            c.SortMode = DataGridViewColumnSortMode.Automatic;
            c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            int baseWidth = n is "Description" or "Message" or "Findings" or "Justification" or "Items" or "Text" or "Detail" ? 280 : n.EndsWith("Name") || n.EndsWith("Tr") || n.EndsWith("En") || n is "Title" or "Subject" ? 200 : 120;
            c.Width = Math.Max(Theme.Px(baseWidth), Math.Min(Theme.Px(280), TextRenderer.MeasureText(c.HeaderText, Theme.Bold).Width + 24));
            c.HeaderCell.ToolTipText = c.HeaderText;
            if (IsNumeric(dc.DataType)) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            g.Columns.Add(c);
        }
        if (g.Columns.Count > 0 && g.Columns.Cast<DataGridViewColumn>().Count(c => c.Visible) > 0)
            g.Columns.Cast<DataGridViewColumn>().Last(c => c.Visible).AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        g.CellFormatting -= Format;
        g.CellFormatting += Format;
        g.CellPainting -= PaintStatus;
        g.CellPainting += PaintStatus;
        g.DataError -= OnDataError;
        g.DataError += OnDataError;
        g.RowPrePaint -= MarkOverdue;
        g.RowPrePaint += MarkOverdue;
        g.Paint -= EmptyState;
        g.Paint += EmptyState;
        g.DataSource = (object)view ?? t;
    }

    /// <summary>Süresi geçen bekleyen iş satırı: açık kırmızı zemin ve solda kırmızı şerit.</summary>
    private static void MarkOverdue(object sender, DataGridViewRowPrePaintEventArgs e)
    {
        var g = (DataGridView)sender;
        if (e.RowIndex < 0 || g.Rows[e.RowIndex].DataBoundItem is not DataRowView rv || !rv.Row.Table.Columns.Contains("_Q")) return;
        var row = g.Rows[e.RowIndex];
        var overdue = rv.Row["_Q"] is int q && q == 1;
        var want = overdue ? Color.FromArgb(Theme.Dark ? 0x3A : 0xFD, Theme.Dark ? 0x22 : 0xEE, Theme.Dark ? 0x26 : 0xEE) : Color.Empty;
        if (row.DefaultCellStyle.BackColor != want) row.DefaultCellStyle.BackColor = want;
    }

    /// <summary>Boş listede tablo alanının ortasında açıklayıcı mesaj.</summary>
    private static void EmptyState(object sender, PaintEventArgs e)
    {
        var g = (DataGridView)sender;
        if (g.Rows.Count > 0 || g.Columns.Count == 0) return;
        var text = g.Tag as string ?? L.T("d.emptyList");
        var r = new Rectangle(0, g.ColumnHeadersHeight + 20, g.Width, 60);
        Icons.Draw(e.Graphics, "list", new RectangleF(g.Width / 2f - 14, r.Y, 28, 28), Theme.Muted, 1.6f);
        TextRenderer.DrawText(e.Graphics, text, Theme.Base, new Rectangle(0, r.Y + 36, g.Width, 24), Theme.Muted, TextFormatFlags.HorizontalCenter);
    }

    private static bool IsNumeric(Type x) => x == typeof(decimal) || x == typeof(int) || x == typeof(long) || x == typeof(double) || x == typeof(short) || x == typeof(byte) || x == typeof(float);

    /// <summary>Tablo içi bir dönüşüm hatası hiçbir zaman varsayılan WinForms hata kutusunu açmaz; günlüğe yazılır.</summary>
    private static void OnDataError(object sender, DataGridViewDataErrorEventArgs e)
    {
        e.ThrowException = false; e.Cancel = true;
        try { App.S?.Audit.Error("Desktop.Grid", e.Exception); } catch { }
    }

    /// <summary>Hücre değerini kültüre uygun metne çevirir (Data katmanındaki test edilen ortak biçimlendirici).</summary>
    public static string Text(string column, object value, System.Globalization.CultureInfo culture) => CellText.Format(column, value, culture);

    private static void Format(object sender, DataGridViewCellFormattingEventArgs e)
    {
        var g = (DataGridView)sender;
        if (e.ColumnIndex < 0 || e.RowIndex < 0) return;
        if (e.Value == null || e.Value == DBNull.Value) { e.Value = ""; e.FormattingApplied = true; return; }
        e.Value = Text(g.Columns[e.ColumnIndex].DataPropertyName, e.Value, L.Culture());
        e.FormattingApplied = true;
    }


    private static void PaintStatus(object sender, DataGridViewCellPaintingEventArgs e)
    {
        var g = (DataGridView)sender;
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || g.Columns[e.ColumnIndex].DataPropertyName is not ("Status" or "TriageCategory" or "Priority")) return;
        if (e.Value is not string code) return;
        e.PaintBackground(e.CellBounds, true);
        var text = App.ChoiceText(code);
        var color = code is "Normal" or "Routine" or "Low" ? Theme.Muted : Theme.StatusColor(code);
        var size = TextRenderer.MeasureText(text, Theme.Small);
        var r = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + (e.CellBounds.Height - 22) / 2, Math.Min(size.Width + 14, e.CellBounds.Width - 10), 22);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = Icons.Rounded(r, 10)) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 70 : 32, color))) e.Graphics.FillPath(b, path);
        TextRenderer.DrawText(e.Graphics, text, Theme.Small, r, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        e.Handled = true;
    }
}

/// <summary>Katalog görünümünü çizen genel modül ekranı: filtreler, eylem düğmeleri, tablo, ayrıntı sekmeleri ve Excel çıktısı.</summary>
public sealed class GridView : UserControl, IWorkspaceView
{
    private readonly ViewDef _v;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private readonly TextBox _search = new() { Width = 240 };
    private readonly ComboBox _status = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 120 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 120 };
    private readonly Label _count = new() { AutoSize = true, Tag = "muted" };
    private readonly FlowLayoutPanel _actions = new() { Dock = DockStyle.Top, Height = 46, Padding = new Padding(0, 6, 0, 0), WrapContents = false, AutoScroll = true };
    private readonly PillTabs _details = new() { Dock = DockStyle.Fill };
    private readonly List<(ActionDef A, FlatButton B)> _buttons = new();
    private readonly Action<int> _openPatient;
    private readonly Action<string, DataRow> _openView;
    private DataTable _data;
    private readonly ListPager _pager = new();
    private int _page = 1, _pageSize = 25;
    private ListPageInfo _serverPage;
    private DataView _filtered;
    private int? _findRecord;
    private bool _binding;
    private string _sortColumn;
    private bool _sortDescending;
    private bool _resettingFilters;
    private readonly QueueBar _queue = new() { Dock = DockStyle.Top, Visible = false };
    /// <summary>Oturum boyunca her ekranın son seçilen iş sekmesi (Bekleyen / Süresi geçen / Tamamlanan / Tümü).</summary>
    private static readonly Dictionary<string, QueueTab> LastTab = new();
    /// <summary>Seçili satır değiştiğinde (hesap yönetimi profil paneli gibi yan paneller için).</summary>
    public event Action<DataRow> RowSelected;

    public string TabTitle => L.T(_v.TitleKey);

    public GridView(ViewDef v, Action<int> openPatient, Action<string, DataRow> openView)
    {
        _v = v; _openPatient = openPatient; _openView = openView;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(12) };
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        var title = new Label { Text = TabTitle, Font = Theme.H2, AutoSize = true, Margin = new Padding(0, 6, 18, 0) };
        filters.Controls.Add(title);
        if (v.HasSearch) { _search.PlaceholderText = L.T("common.search") + "…"; filters.Controls.Add(_search); _search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { _page = 1; RefreshData(); e.SuppressKeyPress = true; } }; }
        if (v.Statuses != null)
        {
            var items = new List<KeyValuePair<string, string>> { new("", L.T("common.all")) };
            items.AddRange(v.Statuses.Select(s => new KeyValuePair<string, string>(s, App.ChoiceText(s))));
            _status.DataSource = items; _status.DisplayMember = "Value"; _status.ValueMember = "Key";
            if(v.Code=="patients") _status.SelectedValue="Active";
            _status.SelectedIndexChanged += (_, _) => { if (IsHandleCreated && !_resettingFilters) { _page = 1; RefreshData(); } };
            filters.Controls.Add(_status);
        }
        if (v.Dates != DateFilter.None)
        {
            _from.Value = DateTime.Today.AddDays(-v.DaysBack); _to.Value = DateTime.Today.AddDays(v.Dates == DateFilter.Past ? 0 : v.DaysForward);
            filters.Controls.Add(new Label { Text = L.T("common.from"), AutoSize = true, Margin = new Padding(8, 8, 2, 0) }); filters.Controls.Add(_from);
            filters.Controls.Add(new Label { Text = L.T("common.to"), AutoSize = true, Margin = new Padding(8, 8, 2, 0) }); filters.Controls.Add(_to);
            _from.ValueChanged += (_, _) => { if(!_resettingFilters) { _page = 1; RefreshData(); } }; _to.ValueChanged += (_, _) => { if(!_resettingFilters) { _page = 1; RefreshData(); } };
        }
        var refresh = new FlatButton { Kind = ButtonKind.Ghost, IconName = "refresh", Text = L.T("common.refresh"), Margin = new Padding(8, 0, 0, 0) }; refresh.FitWidth();
        refresh.Click += (_, _) => RefreshData();
        filters.Controls.Add(refresh);
        if (App.User.Has(v.Module + ".export") || App.User.Has("reports.export"))
        {
            var export = new FlatButton { Kind = ButtonKind.Ghost, IconName = "excel", Text = L.Pick("Sayfayı Excel'e aktar", "Export page to Excel") }; export.FitWidth();
            export.Click += (_, _) => Export();
            filters.Controls.Add(export);
        }
        _count.Margin = new Padding(12, 8, 0, 0);
        filters.Controls.Add(_count);

        // Düğmeler: "yeni" işlemleri ve en fazla üç kayıt işlemi görünür; kalanlar "Diğer işlemler" menüsünde ve sağ tık menüsünde.
        // (Çok sayıda düğme dar ekranda yarım görünüyordu.)
        var allowed = v.Actions.Where(a => App.User.Has(a.Permission) && (!App.User.IsDoctorAssistant || a.Code is not ("qStart" or "qDone"))).ToList();
        var visible = allowed.Where(a => a.Selection == Selection.None).Take(2).Concat(allowed.Where(a => a.Selection != Selection.None).Take(1)).ToList();
        foreach (var a in visible)
        {
            var b = new FlatButton { Text = L.T(a.LabelKey), Kind = a.Style == ActionStyle.Primary ? ButtonKind.Primary : a.Style == ActionStyle.Danger ? ButtonKind.Danger : ButtonKind.Secondary, IconName = a.Selection == Selection.None ? "plus" : null, Margin = new Padding(0, 0, 8, 0) };
            b.FitWidth(); b.Width = Math.Max(136, b.Width);
            b.Click += (_, _) => RunAction(a, Current);
            _actions.Controls.Add(b); _buttons.Add((a, b));
        }
        var rest = allowed.Except(visible).ToList();
        if (rest.Count > 0)
        {
            var more = new FlatButton { Text = L.T("d.moreActions") + "  ▾", Kind = ButtonKind.Ghost, Margin = new Padding(0, 0, 8, 0) }; more.FitWidth();
            more.Click += (_, _) => ActionMenu(rest).Show(more, new Point(0, more.Height));
            _actions.Controls.Add(more);
        }
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells.Cast<DataGridViewCell>().FirstOrDefault(c => c.Visible) ?? _grid.CurrentCell;
            var m = ActionMenu(allowed.Where(a => a.Selection != Selection.None).ToList());
            m.Items.Insert(0, new ToolStripMenuItem(L.T("d.details"), null, (_, _) => OpenRow()) { Font = Theme.Bold });
            if (m.Items.Count > 1) m.Items.Insert(1, new ToolStripSeparator());
            m.Show(Cursor.Position);
        };

        Grid.Style(_grid);
        _grid.SelectionChanged += (_, _) => { if (!_binding) { UpdateButtons(); LoadDetails(); RowSelected?.Invoke(Current); } };
        _grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.ColumnIndex < 0) return;
            var col = _grid.Columns[e.ColumnIndex].DataPropertyName;
            if (_data == null || string.IsNullOrEmpty(col) || !_data.Columns.Contains(col) || _data.Columns[col].DataType == typeof(byte[])) return;
            _sortDescending = _sortColumn == col && !_sortDescending; _sortColumn = col; _page = 1;
            if (_serverPage != null) RefreshData(); else ApplyQueue();
        };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenRow(); };
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenRow(); e.Handled = true; } };

        // Details are loaded only on request in RecordDialog, not during grid binding.
        card.Controls.Add(_grid);
        card.Controls.Add(_pager);
        _pager.Changed += (page, size) => { _page = page; _pageSize = size; if (_serverPage != null) RefreshData(); else ApplyQueue(); };
        _queue.Changed += tab => { LastTab[_v.Code] = tab; _page = 1; if (_serverPage != null) RefreshData(); else ApplyQueue(); };
        card.Controls.Add(_queue); // tablonun üstünde, eylem düğmelerinin altında
        card.Controls.Add(_actions); card.Controls.Add(filters);
        Controls.Add(card);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private ContextMenuStrip ActionMenu(List<ActionDef> actions)
    {
        var m = new ContextMenuStrip { Font = Theme.Base, ShowImageMargin = false };
        var row = Current;
        foreach (var a in actions)
        {
            var enabled = a.Selection == Selection.None || (row != null && (a.EnabledFor == null || a.EnabledFor(row)));
            var it = new ToolStripMenuItem(L.T(a.LabelKey)) { Enabled = enabled, ForeColor = a.Style == ActionStyle.Danger ? Theme.Danger : Color.Empty };
            var act = a;
            it.Click += (_, _) => RunAction(act, Current);
            m.Items.Add(it);
        }
        return m;
    }

    private DataRow Current => _grid.CurrentRow?.DataBoundItem is DataRowView rv ? rv.Row : null;

    public void RefreshData()
    {
        var sel = Current != null && Current.Table.Columns.Contains("Id") ? Current["Id"] : null;
        var ctx = new LoadContext { S = App.S, User = App.User, Search = string.IsNullOrWhiteSpace(_search.Text) ? null : _search.Text.Trim(), Status = _status.SelectedValue as string is { Length: > 0 } s ? s : null, From = _from.Value.Date, To = _to.Value.Date, Lang = L.Lang, PageRequest = new ListPageRequest(_v.Code, _page, _pageSize, LastTab.TryGetValue(_v.Code, out var requestedTab) ? requestedTab.ToString() : null, _findRecord, SortColumn: _sortColumn, SortDescending: _sortDescending) };
        Cursor = Cursors.WaitCursor;
        var t = App.Run(FindForm(), () => _v.Load(ctx), null);
        Cursor = Cursors.Default;
        if (t == null) return;
        _data = t;
        _serverPage = ListPaging.Info(t);
        if (_serverPage != null)
        {
            _page = _serverPage.Page;
            _queue.Visible = _serverPage.IsQueue;
            if (_serverPage.IsQueue)
            {
                _queue.Set(_serverPage.Pending, _serverPage.Overdue, _serverPage.Done, _serverPage.Total, _serverPage.Attention);
                _queue.Tab = Enum.TryParse<QueueTab>(_serverPage.Tab, out var actualTab) ? actualTab : QueueTab.All;
                LastTab[_v.Code] = _queue.Tab;
            }
        }
        else if (WorkQueue.Applies(_v, t))
        {
            // iş listesi: her satır bekleyen (0), süresi geçen (1) veya tamamlanan (2); bekleyenler önce süresi geçen, sonra öncelik, sonra en eski
            var now = DateTime.UtcNow;
            t.Columns.Add("_Q", typeof(int)); t.Columns.Add("_Ord", typeof(int)); t.Columns.Add("_Attention",typeof(bool));
            foreach (DataRow r in t.Rows) {r["_Q"] = WorkQueue.IsDone(_v, r) ? 2 : WorkQueue.IsOverdue(_v, r, now) ? 1 : 0;r["_Attention"]=WorkQueue.NeedsAttention(_v,r,now);}
            var order = t.Rows.Cast<DataRow>().OrderBy(r => (int)r["_Q"] == 1 ? 0 : (int)r["_Q"] == 0 ? 1 : 2).ThenBy(WorkQueue.Rank).ThenBy(WorkQueue.When).ToList();
            for (var i = 0; i < order.Count; i++) order[i]["_Ord"] = i;
            t.AcceptChanges();
            int pend = 0, over = 0, done = 0;
            foreach (DataRow r in t.Rows) { var q = (int)r["_Q"]; if (q == 2) done++; else { pend++; if (q == 1) over++; } }
            _queue.Set(pend, over, done, t.Rows.Count, t.Rows.Cast<DataRow>().Count(r => (bool)r["_Attention"]));
            if (!LastTab.TryGetValue(_v.Code, out var tab)) tab = pend > 0 ? QueueTab.Pending : QueueTab.All;
            _queue.Tab = tab; _queue.Visible = true;
        }
        else _queue.Visible = false;
        ApplyQueue();
        if (sel != null && _findRecord == null)
            foreach (DataGridViewRow r in _grid.Rows)
                if (r.DataBoundItem is DataRowView rv && rv.Row.Table.Columns.Contains("Id") && Equals(rv.Row["Id"], sel)) { _grid.CurrentCell = r.Cells.Cast<DataGridViewCell>().First(c => c.Visible); break; }
        UpdateButtons(); LoadDetails();
    }

    public void ShowAttention() => ShowQueue(QueueTab.Attention, true);
    public void ShowPending() => ShowQueue(QueueTab.Pending, true);
    public void ShowOverdue() => ShowQueue(QueueTab.Overdue, false);

    private void ResetFilters()
    {
        _resettingFilters = true;
        try { _search.Clear(); if (_v.Statuses != null) _status.SelectedIndex = 0; if (_v.Dates != DateFilter.None) { _from.Value = DateTime.Today.AddDays(-_v.DaysBack); _to.Value = DateTime.Today.AddDays(_v.Dates == DateFilter.Past ? 0 : _v.DaysForward); } }
        finally { _resettingFilters = false; }
    }
    private void ShowQueue(QueueTab tab, bool reset)
    {
        if (reset) ResetFilters();
        _page = 1; LastTab[_v.Code] = tab; RefreshData();
    }
    public bool ShowRecord(int id)
    {
        ResetFilters(); LastTab[_v.Code] = QueueTab.All; _page = 1; _findRecord = id;
        try { RefreshData(); }
        finally { _findRecord = null; }
        if (_serverPage == null && _filtered != null)
        {
            for (int i = 0; i < _filtered.Count; i++)
                if (_filtered[i].Row.Table.Columns.Contains("Id") && Convert.ToInt32(_filtered[i]["Id"]) == id)
                { _page = i / _pageSize + 1; ApplyQueue(); break; }
        }
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.DataBoundItem is DataRowView rv && rv.Row.Table.Columns.Contains("Id") && Convert.ToInt32(rv.Row["Id"]) == id)
            { _grid.CurrentCell = row.Cells.Cast<DataGridViewCell>().First(c => c.Visible); return true; }
        return false;
    }

    private void ApplyQueue()
    {
        if (_data == null) return;
        var tab = _queue.Tab;
        _grid.Tag = !_queue.Visible ? null : tab switch { QueueTab.Attention => L.T("q.emptyAttention"), QueueTab.Pending => L.T("q.emptyPending"), QueueTab.Overdue => L.T("q.emptyOverdue"), _ => L.T("d.emptyList") };
        DataTable page;
        int total;
        if (_serverPage != null)
        {
            _filtered = null;
            total = _serverPage.Filtered;
            page = _data;
        }
        else
        {
            var view = new DataView(_data);
            if (_queue.Visible && _data.Columns.Contains("_Q"))
            {
                view.RowFilter = tab switch { QueueTab.Attention => "_Attention = true", QueueTab.Pending => "_Q < 2", QueueTab.Overdue => "_Q = 1", QueueTab.Done => "_Q = 2", _ => "" };
                view.Sort = "_Ord ASC";
            }
            if (_sortColumn != null && _data.Columns.Contains(_sortColumn)) view.Sort = "[" + _sortColumn.Replace("]", "\\]") + "]" + (_sortDescending ? " DESC" : " ASC");
            _filtered = view;
            total = view.Count;
            _page = Math.Clamp(_page, 1, ListPaging.LastPage(total, _pageSize));
            page = ListPager.Slice(view, _page, _pageSize);
        }
        _binding = true;
        try { GridBinder.Bind(_grid, page, _v.Hidden); ListPager.FixedOrder(_grid);
            foreach (DataGridViewColumn col in _grid.Columns) if (col.Visible) col.SortMode = DataGridViewColumnSortMode.Programmatic;
            if (_sortColumn != null && _grid.Columns.Contains(_sortColumn)) _grid.Columns[_sortColumn].HeaderCell.SortGlyphDirection = _sortDescending ? SortOrder.Descending : SortOrder.Ascending; }
        finally { _binding = false; }
        _count.Text = L.T("d.rows", total);
        _pager.Set(_page, _pageSize, total, page.Rows.Count);
        UpdateButtons(); LoadDetails(); RowSelected?.Invoke(Current);
        _grid.Invalidate();
    }

    private void UpdateButtons()
    {
        var row = Current;
        foreach (var (a, b) in _buttons)
            b.Enabled = a.Selection == Selection.None || (row != null && (a.EnabledFor == null || a.EnabledFor(row)));
    }

    private void LoadDetails()
    {
        if (_v.Details.Length == 0 || _details.SelectedTab == null) return;
        var page = _details.SelectedTab; var d = (DetailDef)page.Tag;
        page.Controls.Clear();
        var row = Current;
        if (row == null) return;
        var g = new DataGridView { Dock = DockStyle.Fill }; Grid.Style(g);
        var t = App.Run(FindForm(), () => d.Load(new ActionContext { S = App.S, User = App.User, Row = row, Lang = L.Lang }), null);
        if (t == null) return;
        page.Controls.Add(g);
        if (d.Actions.Length > 0)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 4, 0, 0) };
            foreach (var a in d.Actions.Where(a => App.User.Has(a.Permission)))
            {
                var b = new FlatButton { Text = L.T(a.LabelKey), Kind = a.Style == ActionStyle.Primary ? ButtonKind.Primary : ButtonKind.Secondary }; b.FitWidth();
                b.Click += (_, _) => { if (g.CurrentRow?.DataBoundItem is DataRowView rv && (a.EnabledFor == null || a.EnabledFor(rv.Row)) && ActionDialog.Execute(this, a, rv.Row, row) != null) RefreshData(); };
                bar.Controls.Add(b);
            }
            page.Controls.Add(bar);
        }
        ListPager.BindSnapshot(g, t, d.Hidden);
    }

    private void RunAction(ActionDef a, DataRow row)
    {
        if (a.OpensView != null) { if (row != null) _openView(a.OpensView, row); return; }
        var r = ActionDialog.Execute(this, a, a.Selection == Selection.None ? null : row);
        if (r == null) return;
        if (r.OpenPatientId is int pid && a.Code != "deactivatePatient") _openPatient(pid);
        RefreshData();
    }

    /// <summary>Çift tıklamada genel kayıt penceresi yerine özel ekran (ör. hesap profili).</summary>
    public Action<DataRow> OpenOverride { get; set; }

    private void OpenRow()
    {
        var row = Current; if (row == null) return;
        if (OpenOverride != null) { OpenOverride(row); return; }
        if (_v.Code == "patients" && App.User.Has("patients.view")) { _openPatient(Convert.ToInt32(row["Id"])); return; }
        var open = _v.Actions.FirstOrDefault(a => a.OpensView != null && (a.Code != "startExam" || row.Table.Columns.Contains("ExamId") && row["ExamId"] is int) && App.User.Has(a.Permission) && (a.EnabledFor == null || a.EnabledFor(row)));
        if (open != null) { _openView(open.OpensView, row); return; }
        // diğer tüm listelerde: kaydın bütün bilgileri, ayrıntıları ve yapılabilecek işlemler tek pencerede
        using var dlg = new RecordDialog(_v, row, _openPatient);
        dlg.ShowDialog(FindForm());
        if (dlg.Changed) RefreshData();
    }

    public bool OpenNewAction(string code)
    {
        var action = _v.Actions.FirstOrDefault(a => a.Code == code);
        if (!NavigationSearch.CanUse(App.User, _v, action) || !NavigationSearch.CanOpenForm(action)) return false;
        RunAction(action, null); return true;
    }

    public bool NewItem()
    {
        var a = _v.Actions.FirstOrDefault(x => x.Selection == Selection.None && App.User.Has(x.Permission));
        if (a == null) return false;
        RunAction(a, null); return true;
    }

    private void Export()
    {
        if (_data == null) return;
        if (!App.User.Has(_v.Module + ".export") && !App.User.Has("reports.export")) return;
        var visible = _grid.DataSource is DataView dv ? dv.ToTable() : (_grid.DataSource as DataTable)?.Copy();
        if (visible == null) return;
        foreach (DataGridViewColumn c in _grid.Columns) if (!c.Visible && visible.Columns.Contains(c.DataPropertyName)) visible.Columns.Remove(c.DataPropertyName);
        foreach (DataColumn c in visible.Columns) if (L.Has("col." + c.ColumnName)) c.Caption = L.T("col." + c.ColumnName);
        var bytes = App.Run(FindForm(), () => ReportService.ToXlsx(visible, TabTitle, $"{App.User.DisplayName} · {DateTime.Now:dd.MM.yyyy HH:mm}"), null);
        if (bytes == null) return;
        App.S.Audit.Write(App.User, "ExportGrid", _v.Code, null, "Success", visible.Rows.Count.ToString());
        FileOut.Offer(this, $"MEDORA_{_v.Code}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx", bytes);
    }
}

public enum QueueTab { Pending, Overdue, Done, All, Attention }

/// <summary>İş listesi sekmeleri: Bekleyen · Süresi geçen · Tamamlanan · Tümü (sayılarla).</summary>
public sealed class QueueBar : Control
{
    private readonly List<(Rectangle R, QueueTab T)> _hits = new();
    private int _p, _o, _d, _a, _attention; private QueueTab? _hover;
    public QueueTab Tab { get; set; }
    public event Action<QueueTab> Changed;
    public QueueBar() { DoubleBuffered = true; Height = 46; Cursor = Cursors.Hand; Theme.Changed += Invalidate; }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }
    public void Set(int pending, int overdue, int done, int all, int attention) { _p = pending; _o = overdue; _d = done; _a = all; _attention = attention; Reflow(); }
    private int PillWidth(string key, int n) => TextRenderer.MeasureText(L.T(key), Theme.Bold).Width + TextRenderer.MeasureText(n.ToString("N0", L.Culture()), Theme.Small).Width + 48;
    public void Reflow()
    {
        if (Width < 40) return;
        int x = 0, rows = 1;
        foreach (var (key, n) in new[] { ("q.attention", _attention), ("q.pending", _p), ("q.overdue", _o), ("q.done", _d), ("q.all", _a) })
        {
            int w = Math.Min(Width, PillWidth(key,n));
            if (x > 0 && x + w > Width) { x = 0; rows++; }
            x += w + 8;
        }
        int h = rows * Math.Max(40, Theme.Px(40)) + 6;
        if (Height != h) Height = h;
        Invalidate();
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Reflow(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Parent?.BackColor ?? Theme.Surface); _hits.Clear();
        var x = 0; var y = 6; var rowHeight = Math.Max(40, Theme.Px(40));
        foreach (var (tab, key, n, color) in new[] { (QueueTab.Attention, "q.attention", _attention, Theme.Warning), (QueueTab.Pending, "q.pending", _p, Theme.Warning), (QueueTab.Overdue, "q.overdue", _o, Theme.Danger), (QueueTab.Done, "q.done", _d, Theme.Success), (QueueTab.All, "q.all", _a, Theme.Info) })
        {
            var sel = tab == Tab; var text = L.T(key); var num = n.ToString("N0", L.Culture());
            var tw = TextRenderer.MeasureText(text, sel ? Theme.Bold : Theme.Base).Width; var nw = TextRenderer.MeasureText(num, Theme.Small).Width + 14;
            var w = Math.Min(Math.Max(1, Width), PillWidth(key, n));
            if (x > 0 && x + w > Width) { x = 0; y += rowHeight; }
            var r = new Rectangle(x, y, w, rowHeight - 8); _hits.Add((r, tab));
            using (var path = Icons.Rounded(r, 16))
            {
                using (var b = new SolidBrush(sel ? Theme.Primary : _hover == tab ? Theme.AccentSoft : Theme.SurfaceAlt)) g.FillPath(b, path);
                using (var pen = new Pen(sel ? Theme.Primary : Theme.Border)) g.DrawPath(pen, path);
            }
            var chip = new Rectangle(Math.Max(r.X, r.Right - nw - 10), r.Y + (r.Height - Math.Max(18, Theme.Px(18))) / 2, nw, Math.Max(18, Theme.Px(18)));
            TextRenderer.DrawText(g, text, sel ? Theme.Bold : Theme.Base, new Rectangle(r.X + 10, r.Y, Math.Max(1, chip.Left - r.X - 13), r.Height), sel ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            using (var cp = Icons.Rounded(chip, 9)) using (var cb = new SolidBrush(n > 0 && tab == QueueTab.Overdue ? Theme.Danger : Color.FromArgb(sel ? 90 : 40, color))) g.FillPath(cb, cp);
            TextRenderer.DrawText(g, num, Theme.Small, chip, n > 0 && tab == QueueTab.Overdue ? Color.White : sel ? Color.White : color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            x = r.Right + 8;
        }
        if (Width - x > 180) TextRenderer.DrawText(g, L.T("q.hint"), Theme.Small, new Rectangle(x + 4, y, Width - x - 4, rowHeight - 8), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
    protected override void OnMouseMove(MouseEventArgs e) { var h = _hits.FirstOrDefault(x => x.R.Contains(e.Location)); QueueTab? t = h.R.IsEmpty ? null : h.T; if (t != _hover) { _hover = t; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e) { var h = _hits.FirstOrDefault(x => x.R.Contains(e.Location)); if (h.R.IsEmpty) return; Tab = h.T; Invalidate(); Changed?.Invoke(h.T); }
}
