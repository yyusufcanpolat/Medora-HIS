using MEDORA.Core.Localization;
using MEDORA.Data.Workspace;

namespace MEDORA.Desktop.Ui;

/// <summary>Menü/işlem araması. Yazarken işlem çalıştırmaz; yalnız tıklama veya Enter hedefi açar.</summary>
public sealed class NavigationFinder : Panel
{
    private readonly FinderTextBox _text = new() { BorderStyle = BorderStyle.FixedSingle, Font = Theme.Base };
    private readonly ListBox _results = new() { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 44, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _empty = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Small, Tag = "keep" };
    private readonly string _module;
    private readonly bool _sidebar;
    private readonly Action<NavigationSearch.Hit> _open;
    private readonly ToolTip _tip = new();
    private int BaseHeight => Math.Max(42, Theme.Px(42));
    private bool _clearing;

    public NavigationFinder(string module, bool sidebar, Action<NavigationSearch.Hit> open)
    {
        _module = module; _sidebar = sidebar; _open = open;
        Height = BaseHeight;
        Controls.Add(_text); Controls.Add(_results); Controls.Add(_empty);
        _results.Visible = _empty.Visible = false;
        _text.TextChanged += (_, _) => { if (!_clearing) UpdateResults(); };
        _text.KeyDown += HandleKeys; _results.KeyDown += HandleKeys;
        _results.DrawItem += DrawResult;
        _results.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left && _results.IndexFromPoint(e.Location) is int index && index >= 0) { _results.SelectedIndex = index; OpenSelected(); } };
        _results.MouseMove += (_, e) => { var i = _results.IndexFromPoint(e.Location); if (i >= 0 && _results.Items[i] is NavigationSearch.Hit h) { var s = h.Title + " — " + h.Path; if (_tip.GetToolTip(_results) != s) _tip.SetToolTip(_results, s); } };
        Resize += (_, _) => LayoutParts();
        Relocalize(); ApplyPalette(); LayoutParts();
    }

    public void Relocalize()
    {
        _text.PlaceholderText = L.T(_sidebar ? "d.nav.search" : "d.nav.localSearch");
        _text.AccessibleName = _text.PlaceholderText;
        _results.AccessibleName = L.T("d.nav.results");
        _empty.Text = L.T("d.nav.noResults");
        UpdateResults();
    }

    public void ApplyPalette()
    {
        BackColor = _sidebar ? Theme.Navy : Theme.Background;
        _text.BackColor = _results.BackColor = _sidebar ? Theme.Navy3 : Theme.Surface;
        _text.ForeColor = _results.ForeColor = _sidebar ? Color.White : Theme.Text;
        _empty.ForeColor = _sidebar ? Theme.SidebarText : Theme.Muted;
        _results.Invalidate();
    }

    public void UpdateScale()
    {
        _text.Font = Theme.Base; _empty.Font = Theme.Small;
        _results.ItemHeight = Math.Max(44, Theme.Px(44));
        Height = BaseHeight + (_results.Visible ? Math.Min(5, _results.Items.Count) * _results.ItemHeight + 8 : _empty.Visible ? 34 : 0);
        LayoutParts(); _results.Invalidate();
    }

    private void LayoutParts()
    {
        int inset = _sidebar ? 15 : 0;
        int width = Math.Max(1, Width - 2 * inset);
        _text.SetBounds(inset, 6, _sidebar ? width : Math.Min(width, 500), _text.PreferredHeight);
        _results.SetBounds(inset, BaseHeight, _sidebar ? width : Math.Min(width, 650), Math.Max(1, Height - BaseHeight - 4));
        _empty.SetBounds(inset, BaseHeight, width, 30);
    }

    public void FocusInput() { _text.Focus(); _text.SelectAll(); }
    public void ClearSearch()
    {
        _clearing = true; _text.Clear(); _clearing = false;
        _results.Items.Clear(); _results.Visible = _empty.Visible = false; Height = BaseHeight;
    }

    private void UpdateResults()
    {
        if (string.IsNullOrWhiteSpace(_text.Text)) { ClearSearch(); return; }
        var hits = NavigationSearch.Find(App.User, _text.Text, L.Lang, _module);
        _results.BeginUpdate();
        try { _results.Items.Clear(); foreach (var h in hits) _results.Items.Add(h); if (hits.Count > 0) _results.SelectedIndex = 0; }
        finally { _results.EndUpdate(); }
        _empty.Visible = hits.Count == 0; _results.Visible = hits.Count > 0;
        Height = BaseHeight + (hits.Count == 0 ? 34 : Math.Min(5, hits.Count) * _results.ItemHeight + 8);
        LayoutParts();
    }

    private void DrawResult(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _results.Items[e.Index] is not NavigationSearch.Hit h) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        using var bg = new SolidBrush(selected ? (_sidebar ? Theme.Navy2 : Theme.AccentSoft) : _results.BackColor);
        e.Graphics.FillRectangle(bg, e.Bounds);
        var title = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 3, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height / 2 - 2);
        var sub = new Rectangle(title.X, e.Bounds.Y + e.Bounds.Height / 2, title.Width, e.Bounds.Height / 2 - 3);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(e.Graphics, h.Title, Theme.Bold, title, _sidebar ? Color.White : Theme.Text, flags);
        TextRenderer.DrawText(e.Graphics, h.Action == null ? h.Path : h.OpensForm ? L.T("d.nav.form") + " · " + h.Path : L.T("d.nav.record") + " · " + h.Path,
            Theme.Small, sub, _sidebar ? Theme.SidebarText : Theme.Muted, flags);
        if (selected) { using var p = new Pen(Theme.Accent, 2); e.Graphics.DrawLine(p, e.Bounds.X + 1, e.Bounds.Top + 5, e.Bounds.X + 1, e.Bounds.Bottom - 5); }
        e.DrawFocusRectangle();
    }

    private void HandleKeys(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { ClearSearch(); _text.Focus(); }
        else if (e.KeyCode == Keys.Enter) OpenSelected();
        else if ((e.KeyCode is Keys.Up or Keys.Down) && sender == _text && _results.Items.Count > 0)
            _results.SelectedIndex = Math.Clamp(_results.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, _results.Items.Count - 1);
        else return;
        e.Handled = e.SuppressKeyPress = true;
    }

    private void OpenSelected()
    {
        if (_results.SelectedItem is not NavigationSearch.Hit hit) return;
        ClearSearch(); _open(hit);
    }

    private sealed class FinderTextBox : TextBox
    {
        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Enter or Keys.Escape || base.IsInputKey(keyData);
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}
