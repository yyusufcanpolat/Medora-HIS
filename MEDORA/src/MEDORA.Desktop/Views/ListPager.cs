using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Infrastructure;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

internal sealed class ListPager : FlowLayoutPanel
{
    private readonly FlatButton _prev = new() { Width = 100 };
    private readonly FlatButton _next = new() { Width = 100 };
    private readonly ComboBox _size = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 66 };
    private readonly Label _info = new() { AutoSize = true, Tag = "muted", Margin = new Padding(12, 10, 4, 0) };
    private int _page = 1, _total, _pageSize = 25;
    private bool _setting;
    private DataGridView _boundGrid;
    private DataGridViewCellMouseEventHandler _sortHandler;
    public event Action<int, int> Changed;
    public ListPager()
    {
        Dock = DockStyle.Bottom; Height = 45; WrapContents = false; AutoScroll = true; Tag = "surface";
        _prev.Text = L.Pick("Önceki", "Previous"); _next.Text = L.Pick("Sonraki", "Next");
        _size.Items.AddRange(new object[] { 25, 50 }); _size.SelectedItem = 25;
        Controls.Add(_prev); Controls.Add(_next);
        Controls.Add(new Label { Text = L.Pick("Sayfa başına", "Rows per page"), AutoSize = true, Margin = new Padding(10, 10, 4, 0) });
        _size.Margin = new Padding(2, 6, 2, 0); Controls.Add(_size); Controls.Add(_info);
        _prev.Click += (_, _) => { if (_page > 1) Changed?.Invoke(_page - 1, _pageSize); };
        _next.Click += (_, _) => { if (_page < ListPaging.LastPage(_total, _pageSize)) Changed?.Invoke(_page + 1, _pageSize); };
        _size.SelectedIndexChanged += (_, _) => { if (!_setting && _size.SelectedItem is int n) Changed?.Invoke(1, n); };
        Set(1, 25, 0, 0);
    }
    public void Set(int page, int size, int total, int shown)
    {
        _page = page; _pageSize = size; _total = total;
        _setting = true; try { _size.SelectedItem = size; } finally { _setting = false; }
        _prev.Enabled = page > 1; _next.Enabled = page < ListPaging.LastPage(total, size);
        int first = shown == 0 ? 0 : (page - 1) * size + 1, last = shown == 0 ? 0 : first + shown - 1;
        _info.Text = L.Pick("Sayfa", "Page") + $" {page}/{ListPaging.LastPage(total, size)}  ·  {first:N0}–{last:N0} / {total:N0}";
    }
    public static DataTable Slice(DataView view, int page, int size)
    {
        var table = view.Table.Clone();
        for (int i = (page - 1) * size; i < view.Count && i < page * size; i++) table.ImportRow(view[i].Row);
        return table;
    }
    public static void FixedOrder(DataGridView grid)
    {
        // Sorting an isolated page would be misleading; preserve the source's stable global order.
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && _boundGrid != null && _sortHandler != null) _boundGrid.ColumnHeaderMouseClick -= _sortHandler;
        base.Dispose(disposing);
    }
    // For bounded detail/report lists whose loaders return a complete snapshot, paginate rendering only.
    public static void BindSnapshot(DataGridView grid, DataTable source, IEnumerable<string> hidden = null)
    {
        var parent = grid.Parent;
        if (parent == null) { GridBinder.Bind(grid, source, hidden); return; }
        var old = parent.Controls.OfType<ListPager>().FirstOrDefault(p => ReferenceEquals(p._boundGrid, grid));
        if (old != null) old.Dispose();
        var pager = new ListPager { _boundGrid = grid };
        if (grid.Dock == DockStyle.None) { pager.Dock = DockStyle.None; pager.Width = grid.Width; }
        parent.Controls.Add(pager);
        Theme.ApplyTo(pager);
        string sort = null; bool descending = false;
        void Render(int page, int size)
        {
            var view = new DataView(source);
            if (sort != null) view.Sort = "[" + sort.Replace("]", "\\]") + "]" + (descending ? " DESC" : " ASC");
            page = Math.Clamp(page, 1, ListPaging.LastPage(view.Count, size));
            var data = Slice(view, page, size);
            GridBinder.Bind(grid, data, hidden); FixedOrder(grid);
            foreach (DataGridViewColumn column in grid.Columns) if (column.Visible) column.SortMode = DataGridViewColumnSortMode.Programmatic;
            if (sort != null && grid.Columns.Contains(sort)) grid.Columns[sort].HeaderCell.SortGlyphDirection = descending ? SortOrder.Descending : SortOrder.Ascending;
            pager.Set(page, size, view.Count, data.Rows.Count);
        }
        pager.Changed += Render;
        pager._sortHandler = (_, e) =>
        {
            if (e.ColumnIndex < 0) return;
            var col = grid.Columns[e.ColumnIndex].DataPropertyName;
            if (!source.Columns.Contains(col) || source.Columns[col].DataType == typeof(byte[])) return;
            descending = sort == col && !descending; sort = col; Render(1, pager._pageSize);
        };
        grid.ColumnHeaderMouseClick += pager._sortHandler;
        Render(1, 25);
    }
}
