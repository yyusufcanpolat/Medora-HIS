using MEDORA.Core.Localization;
using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace MEDORA.Desktop.Ui;

public enum ButtonKind { Primary, Secondary, Ghost, Danger }

/// <summary>Yuvarlatılmış, temaya duyarlı düğme (isteğe bağlı vektör ikonlu).</summary>
public class FlatButton : Button
{
    private bool _hover;
    [DefaultValue(ButtonKind.Secondary)] public ButtonKind Kind { get; set; } = ButtonKind.Secondary;
    public string IconName { get; set; }

    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Font = Theme.Bold; Cursor = Cursors.Hand;
        Height = 34; Padding = new Padding(12, 0, 12, 0); AutoSize = false;
        Theme.Changed += Invalidate;
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    public void FitWidth()
    {
        using var g = CreateGraphics();
        var w = (int)g.MeasureString(Text ?? "", Font).Width + Padding.Horizontal + (IconName != null ? 24 : 0) + 4;
        Width = Math.Max(w, 40);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        var (bg, fg, border) = Kind switch
        {
            ButtonKind.Primary => (Enabled ? (_hover ? Theme.PrimaryHover : Theme.Primary) : Theme.Border, Color.White, Color.Transparent),
            ButtonKind.Danger => (Enabled ? (_hover ? Color.FromArgb(0xA3, 0x32, 0x2D) : Theme.Danger) : Theme.Border, Color.White, Color.Transparent),
            ButtonKind.Ghost => (_hover ? Theme.AccentSoft : Color.Transparent, Enabled ? Theme.Accent : Theme.Muted, Color.Transparent),
            _ => (_hover ? Theme.AccentSoft : Theme.Surface, Enabled ? Theme.Text : Theme.Muted, Theme.Border),
        };
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Icons.Rounded(r, 7))
        {
            using (var b = new SolidBrush(bg)) g.FillPath(b, path);
            if (border != Color.Transparent) using (var p = new Pen(border)) g.DrawPath(p, path);
        }
        var textLeft = Padding.Left;
        var textSize = g.MeasureString(Text ?? "", Font);
        var contentW = textSize.Width + (IconName != null ? 22 : 0);
        var start = Math.Max(6, (Width - contentW) / 2);
        if (IconName != null)
        {
            Icons.Draw(g, IconName, new RectangleF(start, (Height - 16) / 2f, 16, 16), fg, 1.7f);
            start += 22;
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)start, 0, Width - (int)start - 4, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) using (var fp = new Pen(Theme.Accent, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawRectangle(fp, 3, 3, Width - 7, Height - 7);
    }
}

/// <summary>Kart: yuvarlatılmış köşeli, kenarlıklı yüzey; isteğe bağlı başlık ve ikon.</summary>
public class Card : Panel
{
    public string Title { get; set; }
    public string IconName { get; set; }
    public int HeaderHeight => string.IsNullOrEmpty(Title) ? 0 : 40;

    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(12);
        Theme.Changed += OnTheme;
        OnTheme();
    }

    private void OnTheme() { BackColor = Theme.Surface; ForeColor = Theme.Text; Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= OnTheme; base.Dispose(disposing); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        var top = string.IsNullOrEmpty(Title) ? 12 : 44;
        if (Padding.Top != top) Padding = new Padding(Padding.Left, top, Padding.Right, Padding.Bottom);
        base.OnLayout(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 3 || Height < 3) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);
        using (var path = Icons.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
        {
            using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
            using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
        }
        if (!string.IsNullOrEmpty(Title))
        {
            var x = 14f;
            if (IconName != null) { Icons.Draw(g, IconName, new RectangleF(14, 12, 18, 18), Theme.Accent, 1.7f); x = 40; }
            TextRenderer.DrawText(g, Title, Theme.H2, new Rectangle((int)x, 6, Math.Max(1, Width - (int)x - 10), 34), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>Gösterge kutucuğu: ikon, başlık, değer ve önceki döneme göre değişim (veritabanından hesaplanır).</summary>
public class KpiTile : Control
{
    public string IconName { get; set; } = "chart";
    public string Caption { get; set; }
    public string Value { get; set; }
    public string Delta { get; set; }
    public bool? DeltaUp { get; set; }

    public KpiTile()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 96; Cursor = Cursors.Hand; TabStop = true;
        Theme.Changed += Invalidate;
    }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 3 || Height < 3) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);
        using (var path = Icons.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
        {
            using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
            using (var p = new Pen(Focused ? Theme.Accent : Theme.Border)) g.DrawPath(p, path);
        }
        using (var cb = new SolidBrush(Theme.AccentSoft)) g.FillEllipse(cb, 14, (Height - 50) / 2, 50, 50);
        Icons.Draw(g, IconName, new RectangleF(27, (Height - 50) / 2 + 13, 24, 24), Theme.Accent, 1.9f);
        TextRenderer.DrawText(g, Caption, Theme.Base, new Rectangle(76, 8, Math.Max(1, Width - 82), 25), Theme.Muted, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        var valueRect=new Rectangle(74,30,Math.Max(1,Width-80),36);
        float size=Theme.Kpi.Size;
        using var fit=new Font(Theme.Kpi.FontFamily,Math.Max(10,size),Theme.Kpi.Style, Theme.Kpi.Unit);
        if(TextRenderer.MeasureText(Value??"",fit).Width>valueRect.Width)
        {
            while(size>10){size-=1;using var probe=new Font(Theme.Kpi.FontFamily,size,Theme.Kpi.Style, Theme.Kpi.Unit);if(TextRenderer.MeasureText(Value??"",probe).Width<=valueRect.Width)break;}
        }
        using var valueFont=new Font(Theme.Kpi.FontFamily,Math.Max(10,size),Theme.Kpi.Style, Theme.Kpi.Unit);
        TextRenderer.DrawText(g, Value, valueFont, valueRect, Theme.Text, TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter);
        if (!string.IsNullOrEmpty(Delta))
            TextRenderer.DrawText(g, Delta, Theme.Small, new Rectangle(76, 68, Math.Max(1, Width - 82), 22), DeltaUp == true ? Theme.Accent : DeltaUp == false ? Theme.Danger : Theme.Muted, TextFormatFlags.EndEllipsis);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
}

/// <summary>Durum rozeti (renk + yerelleştirilmiş metin).</summary>
public class Badge : Label
{
    public Badge() { AutoSize = true; Padding = new Padding(8, 3, 8, 3); Font = Theme.Small; Tag = "keep"; }
    public void Set(string text, Color c) { Text = text; ForeColor = c; BackColor = Color.FromArgb(Theme.Dark ? 60 : 30, c); }
}

public static class Grid
{
    /// <summary>Tablo görünümü: düz, satır aralıklı, seçimde nane rengi; yalnız okuma.</summary>
    public static void Style(DataGridView g)
    {
        g.BorderStyle = BorderStyle.None;
        g.BackgroundColor = Theme.Surface;
        g.GridColor = Theme.Border;
        g.EnableHeadersVisualStyles = false;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        g.ColumnHeadersDefaultCellStyle.BackColor = Theme.SurfaceAlt;
        g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        g.ColumnHeadersDefaultCellStyle.Font = Theme.Bold;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.SurfaceAlt;
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        g.ColumnHeadersHeight = Math.Max(36, Theme.Px(36));
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.DefaultCellStyle.BackColor = Theme.Surface;
        g.DefaultCellStyle.ForeColor = Theme.Text;
        g.DefaultCellStyle.Font = Theme.Base;
        g.DefaultCellStyle.SelectionBackColor = Theme.GridSelection;
        g.DefaultCellStyle.SelectionForeColor = Theme.Text;
        g.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        g.AlternatingRowsDefaultCellStyle.BackColor = Theme.SurfaceAlt;
        g.RowTemplate.Height = Math.Max(26, Theme.Px(32));
        g.RowHeadersVisible = false;
        g.AllowUserToAddRows = false; g.AllowUserToDeleteRows = false; g.AllowUserToResizeRows = false;
        g.ReadOnly = true; g.MultiSelect = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        g.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
        g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
    }
}

/// <summary>Kısa süreli bilgilendirme (ekranın sağ altında, modal değil).</summary>
public sealed class Toast : Form
{
    private readonly System.Windows.Forms.Timer _t = new() { Interval = 3500 };
    private Toast(string text, bool error)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        BackColor = error ? Theme.Danger : Theme.Navy; Padding = new Padding(16, 12, 16, 12);
        var l = new Label { Text = text, ForeColor = Color.White, Font = Theme.Bold, AutoSize = true, MaximumSize = new Size(420, 0), Tag = "keep" };
        Controls.Add(l);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _t.Tick += (_, _) => { _t.Stop(); Close(); };
        Click += (_, _) => Close(); l.Click += (_, _) => Close();
    }
    protected override bool ShowWithoutActivation => true;
    public static void Show(Form owner, string text, bool error = false)
    {
        if (owner == null || owner.IsDisposed) return;
        var t = new Toast(text, error);
        t.Show(owner);
        var wa = Screen.FromControl(owner).WorkingArea;
        t.Location = new Point(Math.Min(owner.Right, wa.Right) - t.Width - 24, Math.Min(owner.Bottom, wa.Bottom) - t.Height - 24);
        t._t.Start();
    }
    protected override void Dispose(bool disposing) { if (disposing) _t.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// Sade sekme çubuğu: Windows'un kabartmalı sekme görünümü yerine yuvarlatılmış "hap" düğmeler çizilir,
/// sayfa çerçevesi gizlenir. Davranış standart TabControl ile aynıdır (klavye, erişilebilirlik).
/// </summary>
public class PillTabs : TabControl
{
    private const int TCM_ADJUSTRECT = 0x1328;
    private int _hover = -1;

    public PillTabs()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SizeMode = TabSizeMode.Normal; Padding = new Point(16, 7); Font = Theme.Bold; Multiline = false;
        Theme.Changed += Invalidate;
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Sayfa alanını kenarlıkları örtecek biçimde genişlet (yalnız pencere → içerik dönüşümü, wParam = 0)
        if (m.Msg == TCM_ADJUSTRECT && m.WParam == IntPtr.Zero && !DesignMode)
        {
            var rc = System.Runtime.InteropServices.Marshal.PtrToStructure<Rect>(m.LParam);
            rc.Left -= 4; rc.Right += 4; rc.Bottom += 4; rc.Top += 4;
            System.Runtime.InteropServices.Marshal.StructureToPtr(rc, m.LParam, false);
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = -1;
        for (var i = 0; i < TabCount; i++) if (GetTabRect(i).Contains(e.Location)) h = i;
        if (h != _hover) { _hover = h; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var bg = Parent?.BackColor ?? Theme.Background;
        g.Clear(bg);
        if (TabCount == 0) return;
        var strip = GetTabRect(0);
        using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, strip.Bottom + 2, Width, strip.Bottom + 2);
        for (var i = 0; i < TabCount; i++)
        {
            var r = GetTabRect(i);
            var pill = new RectangleF(r.X + 2, r.Y + 3, r.Width - 4, r.Height - 5);
            var sel = i == SelectedIndex;
            if (sel || i == _hover)
                using (var path = Icons.Rounded(pill, pill.Height / 2))
                using (var b = new SolidBrush(sel ? Theme.Primary : Theme.AccentSoft)) g.FillPath(b, path);
            TextRenderer.DrawText(g, TabPages[i].Text, sel ? Theme.Bold : Theme.Base, Rectangle.Round(pill), sel ? Color.White : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        if (Focused && ShowFocusCues && SelectedIndex >= 0)
        {
            var r = GetTabRect(SelectedIndex);
            using var fp = new Pen(Theme.Accent, 1.5f) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(fp, r.X + 3, r.Y + 4, r.Width - 7, r.Height - 8);
        }
    }
}

/// <summary>Modern dil seçici: küre simgesi ve iki bölmeli hap (TR | EN); etkin dil dolu gösterilir.</summary>
public sealed class LangSwitch : Control
{
    private static readonly string[] Langs = { "tr", "en" };
    private Rectangle[] _seg = Array.Empty<Rectangle>();
    private int _hover = -1;
    public event Action<string> Changed;

    public LangSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Size = new Size(118, 34); Cursor = Cursors.Hand; TabStop = true; Theme.Changed += Invalidate;
        AccessibleName = "Dil / Language"; AccessibleRole = AccessibleRole.PageTabList;
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var bg = Parent?.BackColor ?? BackColor;
        g.Clear(bg);
        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Icons.Rounded(outer, Height / 2)) using (var pen = new Pen(Theme.Border)) { using var fill = new SolidBrush(Theme.Surface); g.FillPath(fill, path); g.DrawPath(pen, path); }
        Icons.Draw(g, "globe", new RectangleF(10, (Height - 16) / 2f, 16, 16), Theme.Accent, 1.5f);
        var segW = (Width - 34 - 4) / 2;
        _seg = new[] { new Rectangle(32, 3, segW, Height - 7), new Rectangle(32 + segW + 2, 3, segW, Height - 7) };
        for (var i = 0; i < 2; i++)
        {
            var on = L.Lang == Langs[i];
            if (on || i == _hover)
                using (var path = Icons.Rounded(_seg[i], _seg[i].Height / 2)) using (var b = new SolidBrush(on ? Theme.Navy : Theme.AccentSoft)) g.FillPath(b, path);
            TextRenderer.DrawText(g, Langs[i].ToUpperInvariant(), on ? Theme.Bold : Theme.Base, _seg[i], on ? Theme.GoldLight : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        if (Focused) using (var p = new Pen(Theme.Accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);
    }

    private void Pick(int i)
    {
        if (i < 0 || L.Lang == Langs[i]) return;
        L.SetLanguage(Langs[i]); Invalidate(); Changed?.Invoke(Langs[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e) { var h = Array.FindIndex(_seg, r => r.Contains(e.Location)); if (h != _hover) { _hover = h; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e) { Pick(Array.FindIndex(_seg, r => r.Contains(e.Location))); Focus(); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left) Pick(0); else if (e.KeyCode == Keys.Right) Pick(1);
        else if (e.KeyCode is Keys.Space or Keys.Enter) Pick(L.IsEn ? 0 : 1);
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}
