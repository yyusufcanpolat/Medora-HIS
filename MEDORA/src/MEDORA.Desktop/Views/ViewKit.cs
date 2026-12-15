using System.Data;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MEDORA.Core.Imaging;
using MEDORA.Core.Localization;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>Özel ekranların ortak yapı taşları: başlıklı kart, etiket/değer tablosu, PNG→Bitmap dönüşümü.</summary>
public static class ViewKit
{
    public static Card Card(string titleKey, string icon, Control content = null, Padding? pad = null)
    {
        var c = new Card { Title = titleKey == null ? null : L.T(titleKey), IconName = icon, Dock = DockStyle.Fill, Margin = new Padding(6) };
        c.Padding = pad ?? new Padding(12, c.HeaderHeight + 4, 12, 10);
        if (content != null) { content.Dock = DockStyle.Fill; c.Controls.Add(content); }
        return c;
    }

    /// <summary>İki sütunlu bilgi tablosu (etiket: değer).</summary>
    public static TableLayoutPanel InfoTable(IEnumerable<(string LabelKey, string Value)> rows)
    {
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 2, 0, 2) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (k, v) in rows)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = L.T(k), AutoSize = true, Tag = "muted", Margin = new Padding(0, 4, 6, 4) });
            t.Controls.Add(new Label { Text = string.IsNullOrWhiteSpace(v) ? "—" : v, AutoSize = true, Font = Theme.Bold, Margin = new Padding(0, 4, 0, 4), MaximumSize = new Size(420, 0) });
        }
        return t;
    }

    public static DataGridView Table(DataTable t, IEnumerable<string> hidden = null)
    {
        var g = new DataGridView { Dock = DockStyle.Fill };
        Grid.Style(g);
        if (t != null) g.HandleCreated += (_, _) => GridBinder.Bind(g, t, hidden);
        return g;
    }

    public static string S(object v) => v == null || v == DBNull.Value ? "" : Convert.ToString(v, L.Culture());
    public static string When(object v) => v is DateTime d ? L.DateTimeText(d) : "";
    public static string Day(object v) => v is DateTime d ? d.ToString("dd.MM.yyyy", L.Culture()) : "";

    /// <summary>Sunucuda çözülmüş 8 bit PNG görüntüsünü GDI+ Bitmap'e çevirir (gri, RGB, RGBA).</summary>
    public static Bitmap ToBitmap(Png.Image img)
    {
        var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, img.Width, img.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[img.Width * 4];
            for (int y = 0; y < img.Height; y++)
            {
                for (int x = 0; x < img.Width; x++)
                {
                    int s = (y * img.Width + x) * img.Channels, d = x * 4;
                    byte r, g, b, a = 255;
                    if (img.Channels == 1) r = g = b = img.Pixels[s];
                    else if (img.Channels == 2) { r = g = b = img.Pixels[s]; a = img.Pixels[s + 1]; }
                    else { r = img.Pixels[s]; g = img.Pixels[s + 1]; b = img.Pixels[s + 2]; if (img.Channels == 4) a = img.Pixels[s + 3]; }
                    row[d] = b; row[d + 1] = g; row[d + 2] = r; row[d + 3] = a;
                }
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    /// <summary>PNG/JPEG baytlarını Bitmap olarak açar (akış kopyalanır, dosya kilidi oluşmaz).</summary>
    public static Bitmap FromBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            if (Png.IsPng(bytes)) return ToBitmap(Png.Decode(bytes));
            using var ms = new MemoryStream(bytes);
            using var tmp = Image.FromStream(ms);
            return new Bitmap(tmp);
        }
        catch { return null; }
    }

    public static Label Empty(string key = "common.empty") => new() { Text = L.T(key), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "muted" };
}

/// <summary>Son 7 günün randevu (çubuk) ve imzalı muayene (çizgi) grafiği; veriler DashboardService'ten gelir.</summary>
public sealed class WeeklyChart : Control
{
    private DataTable _t;
    public WeeklyChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Theme.Changed += Invalidate;
    }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }
    public void SetData(DataTable t) { _t = t; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Surface);
        if (_t == null || _t.Rows.Count == 0) { TextRenderer.DrawText(g, L.T("common.empty"), Theme.Base, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
        // açıklama
        int lx = Width - 330;
        using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, lx, 6, 12, 12);
        TextRenderer.DrawText(g, L.T("d.chart.appointments"), Theme.Small, new Point(lx + 16, 4), Theme.Text);
        using (var p = new Pen(Theme.Accent, 2)) g.DrawLine(p, lx + 160, 12, lx + 180, 12);
        TextRenderer.DrawText(g, L.T("d.chart.exams"), Theme.Small, new Point(lx + 184, 4), Theme.Text);

        var area = new Rectangle(44, 30, Width - 60, Height - 62);
        var max = Math.Max(1, _t.Rows.Cast<DataRow>().Max(r => Math.Max(Convert.ToInt32(r["Appointments"]), Convert.ToInt32(r["Exams"]))));
        var step = NiceStep(max); var top = (int)Math.Ceiling(max / (double)step) * step;
        using var grid = new Pen(Theme.Border);
        for (int v = 0; v <= top; v += step)
        {
            var y = area.Bottom - (int)(area.Height * v / (double)top);
            g.DrawLine(grid, area.Left, y, area.Right, y);
            TextRenderer.DrawText(g, L.Num(v), Theme.Small, new Rectangle(0, y - 8, 40, 16), Theme.Muted, TextFormatFlags.Right);
        }
        var n = _t.Rows.Count; var slot = area.Width / (float)n; var bw = Math.Min(48, slot * 0.55f);
        var pts = new List<PointF>();
        using var bar = new SolidBrush(Theme.Gold);
        for (int i = 0; i < n; i++)
        {
            var r = _t.Rows[i]; var a = Convert.ToInt32(r["Appointments"]); var ex = Convert.ToInt32(r["Exams"]);
            var cx = area.Left + slot * i + slot / 2;
            var h = area.Height * a / (float)top;
            var rect = new RectangleF(cx - bw / 2, area.Bottom - h, bw, h);
            if (h > 0) { using var path = Icons.Rounded(rect, 4); g.FillPath(bar, path); }
            if (h > 18) TextRenderer.DrawText(g, L.Num(a), Theme.Small, Rectangle.Round(new RectangleF(rect.X - 6, rect.Bottom - 18, rect.Width + 12, 16)), Color.White, TextFormatFlags.HorizontalCenter);
            pts.Add(new PointF(cx, area.Bottom - area.Height * ex / (float)top));
            var day = (DateTime)r["Day"];
            TextRenderer.DrawText(g, day.ToString("ddd", L.Culture()) + Environment.NewLine + day.ToString("dd MMM", L.Culture()), Theme.Small, Rectangle.Round(new RectangleF(cx - slot / 2, area.Bottom + 2, slot, 30)), Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
        using (var line = new Pen(Theme.Accent, 2.2f)) if (pts.Count > 1) g.DrawLines(line, pts.ToArray());
        using (var dot = new SolidBrush(Theme.Surface)) using (var ring = new Pen(Theme.Accent, 2))
            foreach (var p in pts) { g.FillEllipse(dot, p.X - 4, p.Y - 4, 8, 8); g.DrawEllipse(ring, p.X - 4, p.Y - 4, 8, 8); }
    }

    private static int NiceStep(int max)
    {
        var raw = max / 5.0; var mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, raw))));
        var n = raw / mag; var s = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
        return Math.Max(1, (int)(s * mag));
    }
}

/// <summary>Personel tipine göre aktif kullanıcı dağılımı (halka grafik).</summary>
public sealed class DonutChart : Control
{
    private List<(string Label, int Value)> _items = new();
    private static readonly Color[] Palette = { Color.FromArgb(0x00, 0x5B, 0x52), Color.FromArgb(0x08, 0x7F, 0x73), Color.FromArgb(0x3F, 0xA9, 0x9B), Color.FromArgb(0x84, 0xCF, 0xC2), Color.FromArgb(0x2F, 0x6F, 0xB3), Color.FromArgb(0xC9, 0x8A, 0x12), Color.FromArgb(0x6B, 0x7C, 0x86), Color.FromArgb(0xB8, 0xC6, 0xCC) };
    public string CenterCaption { get; set; }
    public DonutChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Theme.Changed += Invalidate;
    }
    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }
    public void SetData(IEnumerable<(string, int)> items) { _items = items.ToList(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Surface);
        var total = _items.Sum(x => x.Value);
        if (total == 0) { TextRenderer.DrawText(g, L.T("common.empty"), Theme.Base, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
        var d = Math.Min(Height - 10, Width / 2 - 10);
        var rect = new RectangleF(6, (Height - d) / 2f, d, d);
        float start = -90;
        for (int i = 0; i < _items.Count; i++)
        {
            var sweep = 360f * _items[i].Value / total;
            using var p = new Pen(Palette[i % Palette.Length], d * 0.17f);
            g.DrawArc(p, RectangleF.Inflate(rect, -d * 0.09f, -d * 0.09f), start, Math.Max(0.5f, sweep - 1));
            start += sweep;
        }
        TextRenderer.DrawText(g, L.Num(total), Theme.Kpi, Rectangle.Round(new RectangleF(rect.X, rect.Y + d / 2 - 26, d, 34)), Theme.Text, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, CenterCaption ?? "", Theme.Small, Rectangle.Round(new RectangleF(rect.X, rect.Y + d / 2 + 6, d, 18)), Theme.Muted, TextFormatFlags.HorizontalCenter);
        var x = (int)rect.Right + 18; var y = Math.Max(4, (Height - _items.Count * 22) / 2);
        for (int i = 0; i < _items.Count; i++, y += 22)
        {
            using (var b = new SolidBrush(Palette[i % Palette.Length])) g.FillRectangle(b, x, y + 4, 10, 10);
            TextRenderer.DrawText(g, _items[i].Label, Theme.Base, new Rectangle(x + 16, y, Width - x - 120, 20), Theme.Text, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, $"{L.Num(_items[i].Value)}   %{100.0 * _items[i].Value / total:0.0}", Theme.Small, new Rectangle(Width - 110, y + 2, 104, 18), Theme.Muted, TextFormatFlags.Right);
        }
    }
}

/// <summary>Aynı hasta ve testin onaylı sayısal sonuçlarının zamana göre çizgi grafiği; referans aralığı yeşil bant olarak gösterilir.</summary>
public sealed class TrendChart : Control
{
    private DataTable _t; private string _unit;
    public TrendChart() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    public void SetData(DataTable t, string unit) { _t = t; _unit = unit; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Surface);
        if (_t == null || _t.Rows.Count == 0) { TextRenderer.DrawText(g, L.T("d.trend.none"), Theme.Base, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
        var rows = _t.Rows.Cast<DataRow>().ToList();
        var vals = rows.Select(r => (double)(decimal)r["ValueNumeric"]).ToList();
        var lo = rows.Select(r => r["RefLow"] as decimal?).LastOrDefault(x => x != null); var hi = rows.Select(r => r["RefHigh"] as decimal?).LastOrDefault(x => x != null);
        var min = Math.Min(vals.Min(), (double?)lo ?? vals.Min()); var max = Math.Max(vals.Max(), (double?)hi ?? vals.Max());
        var pad = (max - min) * 0.15 + 0.5; min -= pad; max += pad;
        var area = new Rectangle(60, 20, Width - 90, Height - 70);
        float Y(double v) => (float)(area.Bottom - (v - min) / (max - min) * area.Height);
        if (lo is decimal l && hi is decimal h)
        {
            using var band = new SolidBrush(Color.FromArgb(Theme.Dark ? 50 : 40, Theme.Gold));
            g.FillRectangle(band, area.Left, Y((double)h), area.Width, Y((double)l) - Y((double)h));
            TextRenderer.DrawText(g, $"{L.T("d.trend.ref")}: {l:0.##} – {h:0.##} {_unit}", Theme.Small, new Point(area.Left + 6, area.Top), Theme.Accent);
        }
        using var axis = new Pen(Theme.Border);
        g.DrawLine(axis, area.Left, area.Bottom, area.Right, area.Bottom); g.DrawLine(axis, area.Left, area.Top, area.Left, area.Bottom);
        for (int i = 0; i <= 4; i++)
        {
            var v = min + (max - min) * i / 4; var y = Y(v);
            TextRenderer.DrawText(g, v.ToString("0.##", L.Culture()), Theme.Small, new Rectangle(0, (int)y - 8, 56, 16), Theme.Muted, TextFormatFlags.Right);
        }
        var n = rows.Count; var step = n == 1 ? 0 : area.Width / (float)(n - 1);
        var pts = rows.Select((r, i) => new PointF(area.Left + (n == 1 ? area.Width / 2f : step * i), Y(vals[i]))).ToArray();
        using (var line = new Pen(Theme.Accent, 2.2f)) if (pts.Length > 1) g.DrawLines(line, pts);
        for (int i = 0; i < n; i++)
        {
            var flag = rows[i]["Flag"] as string; var c = flag is "H" or "L" ? Theme.Danger : Theme.Accent;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, pts[i].X - 5, pts[i].Y - 5, 10, 10);
            TextRenderer.DrawText(g, vals[i].ToString("0.##", L.Culture()), Theme.Small, new Point((int)pts[i].X - 14, (int)pts[i].Y - 22), Theme.Text);
            if (rows[i]["At"] is DateTime at)
                TextRenderer.DrawText(g, L.Date(at), Theme.Small, new Rectangle((int)pts[i].X - 40, area.Bottom + 6, 80, 16), Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
    }
}
