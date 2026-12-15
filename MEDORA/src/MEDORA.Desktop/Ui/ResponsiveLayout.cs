using System.Runtime.CompilerServices;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Views;

namespace MEDORA.Desktop.Ui;

internal static class ResponsiveLayout
{
    private sealed class FlowState { public int Height; public bool Busy; }
    private static readonly ConditionalWeakTable<FlowLayoutPanel, FlowState> Flows = new();
    private sealed class ButtonState { public int Width; }
    private static readonly ConditionalWeakTable<FlatButton, ButtonState> Buttons = new();

    public static int AutomaticZoom(Size available, int dpi)
    {
        // Physical pixels alone do not describe a display; respect DPI and usable workspace.
        var fit = Math.Min(available.Width / 1536.0, available.Height / 864.0);
        // Never shrink text automatically on a small screen: wrap/scroll instead.
        var target = Math.Max(1.0, Math.Min(dpi / 96.0, fit));
        return Math.Clamp((int)Math.Round(target * 20) * 5, 100, 140);
    }

    // Called on the UI thread; keeps the controls and their unsaved contents alive.
    public static void Apply(Control root)
    {
        root.SuspendLayout();
        try
        {
            // Rich text runs retain their colours and formatting; ZoomFactor changes their view only.
            if (root is RichTextBox rich && rich.ReadOnly && rich.Tag as string == "chatZoom") rich.ZoomFactor = Theme.ZoomPercent / 100f;
            else if (root is not RichTextBox)
            {
                // Native WinForms controls sometimes inherit a DPI-adjusted clone of the
                // parent font. Use explicit semantic fonts, never rescale a clone.
                var next = root switch
                {
                    ComboBox or TextBoxBase or TreeView or ListBox or NumericUpDown or DateTimePicker or CheckBox or RadioButton => Theme.Base,
                    FlatButton => Theme.Bold,
                    _ => Theme.AtCurrentZoom(root.Font)
                };
                if (!ReferenceEquals(next, root.Font)) root.Font = next;
            }
            if (root is ComboBox combo)
            {
                combo.MaxDropDownItems = 12;
                int available = Math.Max(combo.Width, Screen.FromControl(combo).WorkingArea.Width - 32);
                int measured = combo.Items.Cast<object>().Select(i => TextRenderer.MeasureText(combo.GetItemText(i), combo.Font).Width + 36).DefaultIfEmpty(combo.Width).Max();
                combo.DropDownWidth = Math.Min(available, Math.Max(combo.Width, measured));
            }
            if (root is TreeView tree) tree.ItemHeight = Math.Max(26, tree.Font.Height + 10);
            if (root is DataGridView grid)
            {
                grid.DefaultCellStyle.Font = Theme.Base;
                grid.ColumnHeadersDefaultCellStyle.Font = Theme.Bold;
                grid.ShowCellToolTips = true;
                if (grid.ColumnHeadersHeightSizeMode != DataGridViewColumnHeadersHeightSizeMode.AutoSize)
                    grid.ColumnHeadersHeight = Math.Max(36, Theme.Px(36));
                if (grid.AutoSizeRowsMode == DataGridViewAutoSizeRowsMode.None)
                {
                    int oldHeight = grid.RowTemplate.Height;
                    grid.RowTemplate.Height = Math.Max(26, Theme.Px(32));
                    if (!grid.VirtualMode)
                        foreach (DataGridViewRow row in grid.Rows)
                            if (!row.IsNewRow && (row.Height <= oldHeight || row.Height < grid.RowTemplate.Height))
                                row.Height = Math.Max(row.MinimumHeight, grid.RowTemplate.Height);
                }
            }
            if (root is FlatButton button)
            {
                button.MinimumSize = new Size(0, Math.Max(28, Theme.Px(32)));
                if (button.Dock == DockStyle.None && button.Parent is FlowLayoutPanel)
                {
                    var width = TextRenderer.MeasureText(button.Text ?? "", button.Font).Width + button.Padding.Horizontal + (button.IconName == null ? 8 : 30);
                    var state = Buttons.GetValue(button, b => new ButtonState { Width = Math.Max(40, (int)Math.Round(b.Width * 100.0 / Theme.ZoomPercent)) });
                    button.Width = Math.Max(Theme.Px(state.Width), width);
                    button.Height = Math.Max(34, Theme.Px(34));
                }
            }
            if (root is SegmentBar segment) segment.Reflow();
            if (root is QueueBar queue) queue.Reflow();
            if (root is NavigationFinder finder) finder.UpdateScale();
            if (root is AccountsView accounts) accounts.ReflowSummary();
            foreach (Control child in root.Controls.Cast<Control>().ToArray()) Apply(child);
            if (root is FlowLayoutPanel flow && (flow.Dock is DockStyle.Top or DockStyle.Bottom) && !flow.AutoSize && !Equals(flow.Tag, "accountSummary") && (flow.FlowDirection is FlowDirection.LeftToRight or FlowDirection.RightToLeft))
                FitToolbar(flow);
        }
        finally { root.ResumeLayout(true); root.Invalidate(); }
    }

    private static void FitToolbar(FlowLayoutPanel flow)
    {
        if (!Flows.TryGetValue(flow, out var state))
        {
            state = new FlowState { Height = flow.Height }; Flows.Add(flow, state);
            flow.SizeChanged += (_, _) => ReflowToolbar(flow, state);
            flow.ControlAdded += (_, _) => ReflowToolbar(flow, state);
            flow.ControlRemoved += (_, _) => ReflowToolbar(flow, state);
            flow.Layout += (_, _) => ReflowToolbar(flow, state);
        }
        ReflowToolbar(flow, state);
    }
    private static void ReflowToolbar(FlowLayoutPanel flow, FlowState state)
    {
        if (state.Busy || flow.IsDisposed || flow.Width < 80) return;
        state.Busy = true;
        try
        {
            int available = Math.Max(1, flow.ClientSize.Width - flow.Padding.Horizontal - 4);
            int used = 0, row = 0, total = flow.Padding.Vertical;
            foreach (Control c in flow.Controls)
            {
                if (!c.Visible) continue;
                int w = c.Width + c.Margin.Horizontal, h = c.Height + c.Margin.Vertical;
                if (used > 0 && used + w > available) { total += row; row = used = 0; }
                used += w; row = Math.Max(row, h);
            }
            total += row;
            // A long toolbar can wrap, but its height is bounded to preserve the main list.
            int cap = Math.Max(state.Height, Math.Min(180, (flow.Parent?.ClientSize.Height ?? 720) / 3));
            int height = Math.Min(cap, Math.Max(state.Height, total + 6));
            if (!flow.WrapContents) flow.WrapContents = true;
            if (flow.AutoScroll != (total + 6 > cap)) flow.AutoScroll = total + 6 > cap;
            if (flow.Height != height) flow.Height = height;
        }
        finally { state.Busy = false; }
    }

    public static void FitDialog(Form form)
    {
        var area = Screen.FromControl(form.Owner ?? form).WorkingArea;
        var max = new Size(Math.Max(300, area.Width - 24), Math.Max(260, area.Height - 24));
        if (form.MinimumSize.Width > max.Width || form.MinimumSize.Height > max.Height)
            form.MinimumSize = new Size(Math.Min(form.MinimumSize.Width, max.Width), Math.Min(form.MinimumSize.Height, max.Height));
        if (form.Width > max.Width || form.Height > max.Height)
            form.Size = new Size(Math.Min(form.Width, max.Width), Math.Min(form.Height, max.Height));
        form.Location = new Point(Math.Clamp(form.Left, area.Left, Math.Max(area.Left, area.Right - form.Width)),
            Math.Clamp(form.Top, area.Top, Math.Max(area.Top, area.Bottom - form.Height)));
        // Ensure fixed-position dialog content can still be reached on a short monitor.
        if (form.Controls.Cast<Control>().Any(c => c.Dock == DockStyle.None && c.Bottom > form.ClientSize.Height)) form.AutoScroll = true;
        Apply(form);
    }
}
