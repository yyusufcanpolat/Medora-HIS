using MEDORA.Core.Imaging;
using System.Data;
using System.Drawing.Drawing2D;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

public enum ViewerTool { Pan, WindowLevel, Measure, Angle, Zoom }

/// <summary>Görüntüleyici: yakınlaştırma (tekerlek), kaydırma, pencere seviyesi (sürükle), mesafe ölçümü (mm, satır/sütun piksel aralığına göre) ve üç noktalı açı ölçümü.</summary>
public sealed class ImageViewer : Control
{
    private Bitmap _img;
    private float _zoom = 1; private PointF _offset;
    private Point _down; private bool _dragging;
    private PointF? _m1, _m2;
    private readonly List<PointF> _ang = new();
    public ViewerTool Tool { get; set; } = ViewerTool.Pan;
    /// <summary>DICOM PixelSpacing: satır aralığı (dikey) ve sütun aralığı (yatay), mm. Bilinmiyorsa ölçüm piksel olarak gösterilir.</summary>
    public decimal? SpacingRow { get; set; }
    public decimal? SpacingCol { get; set; }
    public string OverlayLeft { get; set; } = "";
    public string OverlayRight { get; set; } = "";
    public bool Simulation { get; set; }
    public decimal Center { get; set; } = 40; public decimal Width2 { get; set; } = 400;
    public bool SupportsWindowing { get; set; }
    /// <summary>Pencere seviyesi sürüklemesi bittiğinde sunucuda yeniden çizim için çağrılır.</summary>
    public event Action<decimal, decimal> WindowChanged;

    public ImageViewer()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.Black; TabStop = true;
    }

    public Bitmap Image => _img;
    public void SetImage(Bitmap b, bool keepView = false)
    {
        var old = _img; _img = b; old?.Dispose();
        if (!keepView) Fit();
        Invalidate();
    }

    public void Fit()
    {
        _m1 = _m2 = null; _ang.Clear();
        if (_img == null || Width == 0 || Height == 0) return;
        _zoom = Math.Min((Width - 20f) / _img.Width, (Height - 20f) / _img.Height);
        _offset = new PointF((Width - _img.Width * _zoom) / 2, (Height - _img.Height * _zoom) / 2);
        Invalidate();
    }

    private PointF ToImage(Point p) => new((p.X - _offset.X) / _zoom, (p.Y - _offset.Y) / _zoom);
    private PointF ToScreen(PointF p) => new(p.X * _zoom + _offset.X, p.Y * _zoom + _offset.Y);

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_img == null) return;
        var before = ToImage(e.Location);
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f), 0.05f, 20f);
        _offset = new PointF(e.X - before.X * _zoom, e.Y - before.Y * _zoom);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus(); _down = e.Location; _dragging = true;
        if (Tool == ViewerTool.Measure && _img != null) { _m1 = ToImage(e.Location); _m2 = _m1; }
        if (Tool == ViewerTool.Angle && _img != null)
        {
            if (_ang.Count >= 3) _ang.Clear();
            _ang.Add(ToImage(e.Location)); _dragging = false; Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging || _img == null) return;
        var dx = e.X - _down.X; var dy = e.Y - _down.Y;
        switch (Tool)
        {
            case ViewerTool.Pan: _offset = new PointF(_offset.X + dx, _offset.Y + dy); _down = e.Location; break;
            case ViewerTool.Zoom:
                var c = ToImage(new Point(Width / 2, Height / 2));
                _zoom = Math.Clamp(_zoom * (1 - dy / 200f), 0.05f, 20f); _down = e.Location;
                _offset = new PointF(Width / 2f - c.X * _zoom, Height / 2f - c.Y * _zoom); break;
            case ViewerTool.WindowLevel when SupportsWindowing:
                Width2 = Math.Max(1, Width2 + dx * 4); Center += dy * 2; _down = e.Location; break;
            case ViewerTool.Measure: _m2 = ToImage(e.Location); break;
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragging = false;
        if (Tool == ViewerTool.WindowLevel && SupportsWindowing) WindowChanged?.Invoke(Center, Width2);
        base.OnMouseUp(e);
    }

    public string MeasureText()
    {
        if (_m1 is not PointF a || _m2 is not PointF b) return null;
        return Measurement.Distance(a.X, a.Y, b.X, b.Y, (double?)SpacingRow, (double?)SpacingCol).Format();
    }

    /// <summary>Üç nokta (kol – tepe – kol) seçildiğinde açı, derece.</summary>
    public string AngleText()
    {
        if (_ang.Count < 3) return null;
        var d = Measurement.AngleDegrees(_ang[0].X, _ang[0].Y, _ang[1].X, _ang[1].Y, _ang[2].X, _ang[2].Y, (double?)SpacingRow, (double?)SpacingCol);
        return d is double v ? $"{v:0.0}°" : null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Color.Black);
        if (_img == null) { TextRenderer.DrawText(g, L.T("d.pacs.noImage"), Theme.Base, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
        g.InterpolationMode = _zoom > 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_img, _offset.X, _offset.Y, _img.Width * _zoom, _img.Height * _zoom);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_m1 is PointF a && _m2 is PointF b)
        {
            var sa = ToScreen(a); var sb = ToScreen(b);
            using var p = new Pen(Color.FromArgb(0x3F, 0xE0, 0x9B), 2);
            g.DrawLine(p, sa, sb); g.FillEllipse(Brushes.White, sa.X - 3, sa.Y - 3, 6, 6); g.FillEllipse(Brushes.White, sb.X - 3, sb.Y - 3, 6, 6);
            var txt = MeasureText();
            var tr = new RectangleF(sb.X + 8, sb.Y - 10, 90, 20);
            using (var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(bg, tr);
            TextRenderer.DrawText(g, txt, Theme.Bold, Rectangle.Round(tr), Color.FromArgb(0xFF, 0xD3, 0x4D), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        if (_ang.Count > 0)
        {
            using var p = new Pen(Color.FromArgb(0x5B, 0xC0, 0xEB), 2);
            var pts = _ang.Select(ToScreen).ToArray();
            if (pts.Length >= 2) g.DrawLine(p, pts[0], pts[1]);
            if (pts.Length >= 3) g.DrawLine(p, pts[1], pts[2]);
            foreach (var q in pts) g.FillEllipse(Brushes.White, q.X - 3, q.Y - 3, 6, 6);
            if (AngleText() is string at)
            {
                var tr = new RectangleF(pts[1].X + 8, pts[1].Y + 6, 70, 20);
                using (var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(bg, tr);
                TextRenderer.DrawText(g, at, Theme.Bold, Rectangle.Round(tr), Color.FromArgb(0xFF, 0xD3, 0x4D), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        var info = OverlayLeft + Environment.NewLine + (SupportsWindowing ? $"W: {Width2:0}  L: {Center:0}" + Environment.NewLine : "") + $"Zoom: %{_zoom * 100:0}" + Environment.NewLine + $"{_img.Width} × {_img.Height}";
        TextRenderer.DrawText(g, info, Theme.Small, new Rectangle(8, Height - 80, 360, 76), Color.Gainsboro, TextFormatFlags.Bottom | TextFormatFlags.Left);
        TextRenderer.DrawText(g, OverlayRight, Theme.Small, new Rectangle(Width - 368, 8, 360, 40), Color.Gainsboro, TextFormatFlags.Right);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (_img != null && !_dragging) Fit(); }
    protected override void Dispose(bool disposing) { if (disposing) _img?.Dispose(); base.Dispose(disposing); }
}

/// <summary>İş akışı adımları: görüntü hazır → raporlama → onay → arşiv (veritabanındaki tetkik durumundan çizilir).</summary>
public sealed class WorkflowSteps : Control
{
    private string _status; private bool _archived;
    private static readonly string[] Steps = { "ImagesReady", "Reporting", "Approved", "Archived" };
    public WorkflowSteps() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); Height = 40; }
    public void Set(string status, bool archived) { _status = status; _archived = archived; Invalidate(); }

    private int Reached() => _archived ? 4 : _status switch { "Approved" => 3, "PendingApproval" => 2, "Reporting" => 2, "ImagesReady" => 1, _ => 0 };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent?.BackColor ?? Theme.Background);
        var n = Reached(); var w = Width / (float)Steps.Length;
        for (int i = 0; i < Steps.Length; i++)
        {
            var done = i < n; var x = i * w + 10;
            var c = done ? Theme.Gold : Theme.Border;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x, 10, 18, 18);
            if (done) Icons.Draw(g, "check", new RectangleF(x + 3, 13, 12, 12), Color.White, 2f);
            var label = L.T("d.wf." + Steps[i]);
            TextRenderer.DrawText(g, label, done ? Theme.Bold : Theme.Base, new Point((int)x + 24, 10), done ? Theme.Text : Theme.Muted);
            if (i < Steps.Length - 1) using (var p = new Pen(i < n - 1 ? Theme.Gold : Theme.Border, 2)) g.DrawLine(p, x + 24 + TextRenderer.MeasureText(label, Theme.Bold).Width + 6, 19, (i + 1) * w + 4, 19);
        }
    }
}

/// <summary>
/// Radyoloji ve PACS (tasarım referansı 03): tetkik başlığı ve iş akışı, görüntüleyici (W/L, yakınlaştırma, kaydırma, ölçüm, çok kareli DICOM),
/// seri küçük resimleri, DICOM/PNG/JPEG yükleme, sürümlü rapor editörü (taslak/onaya gönder), parola ile uzman onayı, önceki çekimler.
/// Görüntü yoksa rapor yazılamaz; onaylı rapor olmadan tetkik onaylanamaz (servis ve veritabanı kuralı).
/// </summary>
public sealed class PacsView : UserControl, IWorkspaceView
{
    private readonly int _orderId;
    private readonly Action<int> _openPatient;
    private int _patientId; private string _status; private bool _archived; private string _accession;
    private List<RadImage> _images = new();
    private RadImage _current; private int _frame;
    // MPR / MIP durumu: null = özgün kesitler
    private MprPlane? _plane; private bool _mip; private int _mprSeries = -1;
    private (bool Available, string Reason, int Axial, int Coronal, int Sagittal) _mpr;
    private readonly List<FlatButton> _mprButtons = new();
    private readonly ToolTip _tips = new();
    private readonly ImageViewer _viewer = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel _thumbs = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, BackColor = Color.FromArgb(0x12, 0x1A, 0x20) };
    private readonly TrackBar _frames = new() { Dock = DockStyle.Bottom, Height = 30, Minimum = 0, Visible = false, TickStyle = TickStyle.None };
    private readonly Panel _head = new() { Dock = DockStyle.Top, Height = 84, Tag = "surface" };
    private readonly WorkflowSteps _wf = new() { Dock = DockStyle.Top };
    private readonly TextBox _findings = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, MaxLength = 4000 };
    private readonly TextBox _impression = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, MaxLength = 2000 };
    private readonly Label _words = new() { AutoSize = true, Tag = "muted" };
    private readonly DataGridView _versions = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _prior = new() { Dock = DockStyle.Fill };
    private readonly Panel _info = new() { Dock = DockStyle.Fill, AutoScroll = true, Tag = "surface" };
    private readonly FlatButton _saveDraft = new() { Kind = ButtonKind.Secondary };
    private readonly FlatButton _submit = new() { Kind = ButtonKind.Primary };
    private readonly FlatButton _approve = new() { Kind = ButtonKind.Primary, IconName = "shield" };
    private readonly FlatButton _upload = new() { Kind = ButtonKind.Secondary, IconName = "plus" };
    private readonly FlatButton _archive = new() { Kind = ButtonKind.Ghost };
    private readonly Label _measure = new() { AutoSize = true, ForeColor = Color.Gainsboro, Tag = "keep" };
    private dynamic _order;
    private bool _dirty, _loading;

    public string TabTitle => "PACS · " + _accession;
    public bool HasUnsavedChanges => _dirty;

    public PacsView(int orderId, Action<int> openPatient)
    {
        _orderId = orderId; _openPatient = openPatient;
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(12); Tag = "bg";
        Grid.Style(_versions); Grid.Style(_prior);
        _head.Paint += PaintHead;

        // ---- görüntüleyici araç çubuğu ----
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, BackColor = Color.FromArgb(0x18, 0x25, 0x2E), Padding = new Padding(4, 3, 0, 0), WrapContents = false, Tag = "keep" };
        void ToolBtn(string key, string icon, ViewerTool? tool, Action act = null)
        {
            var b = new FlatButton { Text = L.T(key), IconName = icon, Kind = ButtonKind.Ghost, Margin = new Padding(0, 0, 4, 0), Height = 32 }; b.FitWidth();
            b.Click += (_, _) => { if (tool is ViewerTool t) { _viewer.Tool = t; foreach (Control c in tools.Controls) if (c is FlatButton fb && fb.Tag is ViewerTool) fb.Kind = ButtonKind.Ghost; b.Kind = ButtonKind.Primary; tools.Invalidate(true); } act?.Invoke(); };
            if (tool != null) b.Tag = tool;
            if (tool == ViewerTool.Pan) b.Kind = ButtonKind.Primary;
            tools.Controls.Add(b);
        }
        ToolBtn("d.pacs.pan", "arrow", ViewerTool.Pan);
        ToolBtn("d.pacs.wl", "sun", ViewerTool.WindowLevel);
        ToolBtn("d.pacs.zoom", "search", ViewerTool.Zoom);
        ToolBtn("d.pacs.measure", "scale", ViewerTool.Measure);
        ToolBtn("d.pacs.angle", "scale", ViewerTool.Angle);
        void MprBtn(string key, MprPlane? plane, bool mip)
        {
            var b = new FlatButton { Text = L.T(key), IconName = "image", Kind = ButtonKind.Ghost, Margin = new Padding(0, 0, 4, 0), Height = 32, Enabled = false, Tag = "mpr" }; b.FitWidth();
            b.Click += (_, _) =>
            {
                _plane = plane; _mip = mip; _frame = 0;
                foreach (var x in _mprButtons) x.Kind = ButtonKind.Ghost;
                if (plane != null || mip) b.Kind = ButtonKind.Primary;
                ShowImage(_current, 0, false, _viewer.Center, _viewer.Width2);
            };
            _mprButtons.Add(b); tools.Controls.Add(b);
        }
        MprBtn("d.pacs.native", null, false);
        MprBtn("d.pacs.coronal", MprPlane.Coronal, false);
        MprBtn("d.pacs.sagittal", MprPlane.Sagittal, false);
        MprBtn("d.pacs.mip", MprPlane.Axial, true);
        ToolBtn("d.pacs.fit", "refresh", null, () => { if (_current != null) { _viewer.Center = _current.WindowCenter ?? 40; _viewer.Width2 = _current.WindowWidth ?? 400; } ShowImage(_current, _frame, false); });
        ToolBtn("d.pacs.save", "file", null, SaveSnapshot);
        _upload.Text = L.T("a.uploadImages"); _upload.FitWidth(); _upload.Margin = new Padding(12, 0, 4, 0);
        _upload.Click += (_, _) => Upload();
        tools.Controls.Add(_upload);
        _measure.Margin = new Padding(12, 9, 0, 0); tools.Controls.Add(_measure);
        _viewer.MouseUp += (_, _) => _measure.Text = _viewer.Tool == ViewerTool.Angle
            ? (_viewer.AngleText() is string a ? L.T("d.pacs.angleValue") + ": " + a : L.T("d.pacs.angleHint"))
            : (_viewer.MeasureText() is string m ? L.T("d.pacs.distance") + ": " + m : "");
        _viewer.WindowChanged += (c, w) => ShowImage(_current, _frame, true, c, w);
        _frames.Scroll += (_, _) => { _frame = _frames.Value; ShowImage(_current, _frame, true, _viewer.Center, _viewer.Width2); };

        var viewerPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black, Tag = "keep" };
        viewerPanel.Controls.Add(_viewer); viewerPanel.Controls.Add(_frames); viewerPanel.Controls.Add(tools);
        var thumbCard = new Panel { Dock = DockStyle.Bottom, Height = 150, Tag = "keep", BackColor = Color.FromArgb(0x12, 0x1A, 0x20) };
        thumbCard.Controls.Add(_thumbs);
        var leftCol = new Panel { Dock = DockStyle.Fill, Tag = "keep", BackColor = Color.Black };
        leftCol.Controls.Add(viewerPanel); leftCol.Controls.Add(thumbCard);

        // ---- sağ panel: rapor, onay, önceki çekimler, hasta bilgileri ----
        var right = new PillTabs { Dock = DockStyle.Fill };
        var report = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, Tag = "surface", Padding = new Padding(6) };
        report.RowStyles.Add(new RowStyle(SizeType.AutoSize)); report.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        report.RowStyles.Add(new RowStyle(SizeType.AutoSize)); report.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        report.RowStyles.Add(new RowStyle(SizeType.AutoSize)); report.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        report.Controls.Add(new Label { Text = L.T("f.Findings"), Font = Theme.Bold, AutoSize = true }, 0, 0);
        report.Controls.Add(_findings, 0, 1);
        report.Controls.Add(new Label { Text = L.T("f.Impression"), Font = Theme.Bold, AutoSize = true }, 0, 2);
        report.Controls.Add(_impression, 0, 3);
        var rbar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Tag = "surface" };
        _saveDraft.Text = L.T("d.saveDraft"); _submit.Text = L.T("a.submitReport"); _approve.Text = L.T("a.approveReport"); _archive.Text = L.T("a.archiveRad");
        foreach (var b in new[] { _saveDraft, _submit, _approve, _archive }) { b.FitWidth(); b.Margin = new Padding(0, 4, 8, 4); rbar.Controls.Add(b); }
        _words.Margin = new Padding(6, 12, 0, 0); rbar.Controls.Add(_words);
        report.Controls.Add(rbar, 0, 4);
        report.Controls.Add(_versions, 0, 5);
        _saveDraft.Click += (_, _) => SaveReport(false);
        _submit.Click += (_, _) => SaveReport(true);
        _approve.Click += (_, _) => Approve();
        _archive.Click += (_, _) => { if (App.Confirm(FindForm(), L.T("a.archiveRad") + "?") && App.Run(FindForm(), () => App.S.Radiology.Archive(App.User, _orderId))) { App.MarkChanged(); RefreshData(); } };
        _findings.TextChanged += (_, _) => { if (!_loading) _dirty = true; UpdateWords(); };
        _impression.TextChanged += (_, _) => { if (!_loading) _dirty = true; UpdateWords(); };
        _versions.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && _versions.Rows[e.RowIndex].DataBoundItem is DataRowView rv) LoadVersion(rv.Row); };
        right.TabPages.Add(new TabPage(L.T("d.pacs.report")) { Controls = { report } });
        right.TabPages.Add(new TabPage(L.T("d.pacs.prior")) { Controls = { _prior } });
        right.TabPages.Add(new TabPage(L.T("d.pacs.patient")) { Controls = { _info } });
        _prior.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || _prior.Rows[e.RowIndex].DataBoundItem is not DataRowView rv) return;
            if (FindForm() is MainForm mf) mf.OpenSpecial("pacs", rv.Row);
        };

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 8, BackColor = Theme.Background };
        split.Panel1.Controls.Add(leftCol);
        split.Panel2.Controls.Add(right);
        Load += (_, _) => { try { split.SplitterDistance = Math.Max(400, split.Width * 62 / 100); } catch { } };

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), Tag = "bg" };
        body.Controls.Add(split);
        Controls.Add(body); Controls.Add(_wf); Controls.Add(_head);
        Load += (_, _) => RefreshData();
        Theme.ApplyTo(this);
    }

    private void PaintHead(object sender, PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Background);
        using (var path = Icons.Rounded(new RectangleF(0.5f, 0.5f, _head.Width - 1.5f, _head.Height - 1.5f), 10))
        { using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path); using (var p = new Pen(Theme.Border)) g.DrawPath(p, path); }
        if (_order == null) return;
        var o = (IDictionary<string, object>)_order;
        using (var b = new SolidBrush(Theme.AccentSoft)) g.FillEllipse(b, 14, 14, 54, 54);
        Icons.Draw(g, "user", new RectangleF(27, 27, 28, 28), Theme.Accent, 2f);
        TextRenderer.DrawText(g, $"{((string)o["LastName"]).ToUpper(L.Culture())}, {o["FirstName"]}", Theme.Title, new Point(80, 12), Theme.Text);
        var bd = (DateTime)o["BirthDate"]; var age = (int)((DateTime.Today - bd).TotalDays / 365.2425);
        TextRenderer.DrawText(g, $"{o["PatientNo"]} · {bd:dd.MM.yyyy} ({L.T("d.p.age", age)}) · {App.ChoiceText((string)o["Gender"])}", Theme.Base, new Point(82, 46), Theme.Muted);
        var cols = new (string K, string V)[]
        {
            ("col.AccessionNo", (string)o["AccessionNo"]),
            ("d.pacs.procedure", L.Pick((string)o["ProcTr"], (string)o["ProcEn"]) + $" ({o["Modality"]})"),
            ("d.pacs.date", ViewKit.When(o["PerformedAt"] is DateTime ? o["PerformedAt"] : o["OrderedAt"])),
            ("d.pacs.orderedBy", (string)o["OrderedByName"]),
            ("col.Priority", App.ChoiceText((string)o["Priority"])),
        };
        var x = Math.Max(420, _head.Width - cols.Length * 190 - 10);
        foreach (var (k, v) in cols)
        {
            TextRenderer.DrawText(g, L.T(k), Theme.Small, new Rectangle(x, 18, 180, 18), Theme.Muted, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, v, Theme.Bold, new Rectangle(x, 40, 185, 22), Theme.Text, TextFormatFlags.EndEllipsis);
            x += 190;
        }
    }

    public void RefreshData()
    {
        _order = App.Run(FindForm(), () => App.S.Radiology.Order(App.User, _orderId), null);
        if (_order == null) return;
        var o = (IDictionary<string, object>)_order;
        _patientId = (int)o["PatientId"]; _status = (string)o["Status"]; _archived = o["ArchivedAt"] is DateTime; _accession = (string)o["AccessionNo"];
        _wf.Set(_status, _archived);
        _head.Invalidate();
        _images = App.Run(FindForm(), () => App.S.Radiology.Images(App.User, _orderId), new List<RadImage>());
        BuildThumbs();
        ShowImage(_images.FirstOrDefault(), 0, false);
        LoadReports();
        var prior = App.Run(FindForm(), () => App.S.Radiology.PriorStudies(App.User, _patientId, _orderId), null);
        if (prior != null) GridBinder.Bind(_prior, prior);
        BuildInfo(o);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var u = App.User; var isRad = u.RoleCode == "RADIOLOGIST" || u.IsSuperAdmin;
        var hasImg = _images.Count > 0;
        _upload.Visible = u.Has("radiology.edit") && _status is not ("Approved" or "Cancelled");
        var canReport = isRad && u.Has("radiology.edit") && hasImg && _status != "Cancelled";
        _saveDraft.Visible = _submit.Visible = canReport;
        _findings.ReadOnly = _impression.ReadOnly = !canReport;
        _approve.Visible = isRad && u.Has("radiology.approve") && _reviewedStatus == "Submitted";
        _archive.Visible = u.Has("radiology.approve") && _status == "Approved" && !_archived;
    }

    private void BuildThumbs()
    {
        foreach (Control c in _thumbs.Controls) c.Dispose();
        _thumbs.Controls.Clear();
        if (_images.Count == 0) { _thumbs.Controls.Add(new Label { Text = L.T("d.pacs.noImage"), AutoSize = true, ForeColor = Color.Gray, Tag = "keep", Margin = new Padding(12) }); return; }
        foreach (var img in _images)
        {
            var p = new Panel { Width = 128, Height = 132, Margin = new Padding(4), BackColor = Color.FromArgb(0x22, 0x31, 0x3B), Cursor = Cursors.Hand, Tag = "keep" };
            var pic = new PictureBox { Dock = DockStyle.Top, Height = 96, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            var id = img.Id;
            pic.Image = App.Run(FindForm(), () => ViewKit.FromBytes(App.S.Radiology.Preview(App.User, id)), null);
            var cap = new Label { Dock = DockStyle.Fill, ForeColor = Color.Gainsboro, Font = Theme.Small, Tag = "keep", Text = $"{img.SeriesNo}. {img.SeriesDescription}\n{img.Format} · #{img.InstanceNo}" + (img.FrameCount > 1 ? $" · {img.FrameCount} {L.T("d.pacs.frames")}" : "") };
            p.Controls.Add(cap); p.Controls.Add(pic);
            var captured = img;
            void Pick(object s, EventArgs e) { _viewer.Center = captured.WindowCenter ?? 40; _viewer.Width2 = captured.WindowWidth ?? 400; ShowImage(captured, 0, false); }
            p.Click += Pick; pic.Click += Pick; cap.Click += Pick;
            _thumbs.Controls.Add(p);
        }
    }

    private void ShowImage(RadImage img, int frame, bool keepView, decimal? wc = null, decimal? ww = null)
    {
        _current = img; _frame = frame;
        if (img == null) { _viewer.SetImage(null); _frames.Visible = false; return; }
        if (img.SeriesId != _mprSeries)
        {
            _mprSeries = img.SeriesId; _plane = null; _mip = false;
            _mpr = App.Run(FindForm(), () => App.S.Radiology.MprInfo(App.User, img.SeriesId), default);
            foreach (var b in _mprButtons)
            {
                b.Enabled = _mpr.Available; b.Kind = ButtonKind.Ghost;
                _tips.SetToolTip(b, _mpr.Available ? "" : L.T("d.pacs.mprUnavailable") + " (" + _mpr.Reason + ")");
            }
        }
        if (_plane != null && (_plane != MprPlane.Axial || _mip) && _mpr.Available)
        {
            var count = _plane == MprPlane.Coronal ? _mpr.Coronal : _mpr.Sagittal;
            var mpng = App.Run(FindForm(), () => App.S.Radiology.RenderMpr(App.User, img.SeriesId, _plane.Value, frame, _mip, wc ?? img.WindowCenter, ww ?? img.WindowWidth), null);
            if (mpng == null) return;
            _viewer.SupportsWindowing = true;
            // Yeniden örnekleme düzlem içi aralığa göre yapıldığından gösterimde aralık izotropiktir
            var sp = _plane == MprPlane.Sagittal ? img.PixelSpacingRow : img.PixelSpacingCol;
            _viewer.SpacingRow = sp; _viewer.SpacingCol = sp;
            _viewer.Simulation = img.IsSimulation;
            _viewer.OverlayLeft = (_mip ? "MIP" : L.T(_plane == MprPlane.Coronal ? "d.pacs.coronal" : "d.pacs.sagittal") + $" · {frame + 1}/{count}") + " · " + img.SeriesDescription;
            _viewer.OverlayRight = _accession + Environment.NewLine + L.T("d.pacs.mprNote");
            _viewer.SetImage(ViewKit.ToBitmap(mpng), keepView);
            _frames.Visible = !_mip && count > 1;
            if (_frames.Visible) { _frames.Maximum = count - 1; _frames.Value = Math.Min(frame, count - 1); }
            return;
        }
        Cursor = Cursors.WaitCursor;
        Bitmap bmp;
        if (img.Format == "JPEG") bmp = App.Run(FindForm(), () => ViewKit.FromBytes(App.S.Radiology.RawFile(App.User, img.Id).Data), null);
        else
        {
            var png = App.Run(FindForm(), () => App.S.Radiology.Render(App.User, img.Id, frame, wc ?? img.WindowCenter, ww ?? img.WindowWidth), null);
            bmp = png == null ? null : ViewKit.ToBitmap(png);
        }
        Cursor = Cursors.Default;
        _viewer.SupportsWindowing = img.Format == "DICOM";
        if (wc == null && img.Format == "DICOM") { _viewer.Center = img.WindowCenter ?? 40; _viewer.Width2 = img.WindowWidth ?? 400; }
        _viewer.SpacingRow = img.PixelSpacingRow; _viewer.SpacingCol = img.PixelSpacingCol;
        _viewer.Simulation = img.IsSimulation;
        _viewer.OverlayLeft = $"{img.SeriesNo}. {img.SeriesDescription} · #{img.InstanceNo}" + (img.FrameCount > 1 ? $" · {frame + 1}/{img.FrameCount}" : "");
        _viewer.OverlayRight = _accession + Environment.NewLine + (img.SourceNote ?? "");
        _viewer.SetImage(bmp, keepView);
        _frames.Visible = img.FrameCount > 1;
        if (img.FrameCount > 1) { _frames.Maximum = img.FrameCount - 1; _frames.Value = Math.Min(frame, img.FrameCount - 1); }
    }

    private void SaveSnapshot()
    {
        if (_viewer.Image == null) return;
        using var ms = new MemoryStream();
        _viewer.Image.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        App.S.Audit.Write(App.User, "ExportImage", "RadiologyImage", _current?.Id.ToString(), "Success");
        FileOut.Offer(this, $"{_accession}_{_current?.SeriesNo}_{_current?.InstanceNo}.png", ms.ToArray());
    }

    private int _reviewedReportId, _reviewedVersion;
    private string _reviewedStatus;

    private void LoadReports()
    {
        var t = App.Run(FindForm(), () => App.S.Radiology.Reports(App.User, _orderId), null);
        if (t == null) return;
        _loading = true;
        GridBinder.Bind(_versions, t, new[] { "Findings", "Impression" });
        var latest = t.Rows.Count > 0 ? t.Rows[0] : null;
        _reviewedReportId = latest == null ? 0 : Convert.ToInt32(latest["Id"]);
        _reviewedVersion = latest == null ? 0 : Convert.ToInt32(latest["Version"]);
        _reviewedStatus = latest?["Status"] as string;
        _approve.Visible = (App.User.RoleCode == "RADIOLOGIST" || App.User.IsSuperAdmin) && App.User.Has("radiology.approve") && _reviewedStatus == "Submitted";
        _findings.Text = latest?["Findings"] as string ?? "";
        _impression.Text = latest?["Impression"] as string ?? "";
        _loading = false; _dirty = false;
        UpdateWords();
    }

    private void LoadVersion(DataRow r)
    {
        if (_dirty && !App.Confirm(FindForm(), L.T("common.unsaved"))) return;
        _reviewedReportId = Convert.ToInt32(r["Id"]); _reviewedVersion = Convert.ToInt32(r["Version"]); _reviewedStatus = r["Status"] as string;
        _approve.Visible = (App.User.RoleCode == "RADIOLOGIST" || App.User.IsSuperAdmin) && App.User.Has("radiology.approve") && _reviewedStatus == "Submitted";
        _loading = true; _findings.Text = r["Findings"] as string ?? ""; _impression.Text = r["Impression"] as string ?? ""; _loading = false; _dirty = false;
    }

    private void UpdateWords() => _words.Text = L.T("d.pacs.words", (_findings.Text + " " + _impression.Text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length);

    private bool SaveReport(bool submit)
    {
        if (submit && !App.Confirm(FindForm(), L.T("d.pacs.submitConfirm"))) return false;
        if (!App.Run(FindForm(), () => { App.S.Radiology.SaveReport(App.User, _orderId, _findings.Text.Trim(), _impression.Text.Trim(), submit); })) return false;
        _dirty = false;
        App.MarkChanged();
        Toast.Show(FindForm(), L.T(submit ? "msg.reportSubmitted" : "msg.draftSaved"));
        RefreshData();
        return true;
    }

    public bool Save() { if (!_saveDraft.Visible) return false; return SaveReport(false); }

    private void Approve()
    {
        if (_dirty || _reviewedReportId == 0 || _reviewedStatus != "Submitted") { MessageBox.Show(FindForm(), L.T("err.concurrency"), "MEDORA"); return; }
        var reportId = _reviewedReportId; var version = _reviewedVersion;
        var def = new ActionDef
        {
            Code = "approveReport", LabelKey = "a.approveReport", Permission = "radiology.approve", Style = ActionStyle.Primary,
            Fields = new[] { new FieldDef { Name = "Password", LabelKey = "f.PasswordConfirm", Type = FieldType.Password, Required = true, MaxLength = 128 } },
            Run = c => { c.S.Radiology.Approve(c.User, _orderId, reportId, version, c.Str("Password")); return ActionResult.Msg("msg.reportApproved"); },
        };
        if (ActionDialog.Execute(this, def, WorkspaceCatalog.ContextRow(_orderId, _patientId)) != null) RefreshData();
    }

    private void Upload()
    {
        var def = new ActionDef
        {
            Code = "uploadImages", LabelKey = "a.uploadImages", Permission = "radiology.edit", Style = ActionStyle.Primary,
            Fields = new[]
            {
                new FieldDef { Name = "Description", LabelKey = "f.SeriesDescription", Type = FieldType.Text, Required = true, MaxLength = 120 },
                new FieldDef { Name = "Files", LabelKey = "f.Files", Type = FieldType.File, Required = true, Multi = true, FileFilter = "DICOM/PNG/JPEG|*.dcm;*.dicom;*.png;*.jpg;*.jpeg|*.*|*.*" },
                new FieldDef { Name = "SourceNote", LabelKey = "f.SourceNote", Type = FieldType.Text, Required = false, MaxLength = 200 },
            },
            Run = c =>
            {
                var files = c.Values.TryGetValue("Files", out var v) && v is List<(string Name, byte[] Data)> list ? list.Select(f => new UploadFile(f.Name, f.Data)).ToList()
                    : c.File("Files") is { } one ? new List<UploadFile> { new(one.Name, one.Data) } : new List<UploadFile>();
                var n = c.S.Radiology.UploadSeries(c.User, _orderId, c.Str("Description"), files, false, string.IsNullOrWhiteSpace(c.Str("SourceNote")) ? null : c.Str("SourceNote"));
                return ActionResult.Msg("msg.imagesUploaded", files.Count);
            },
        };
        if (ActionDialog.Execute(this, def, WorkspaceCatalog.ContextRow(_orderId, _patientId)) != null) RefreshData();
    }

    private void BuildInfo(IDictionary<string, object> o)
    {
        _info.Controls.Clear();
        var t = ViewKit.InfoTable(new[]
        {
            ("col.PatientName", $"{o["FirstName"]} {o["LastName"]}"), ("col.PatientNo", (string)o["PatientNo"]), ("col.BirthDate", ViewKit.Day(o["BirthDate"])),
            ("col.Gender", App.ChoiceText((string)o["Gender"])), ("d.pacs.procedure", L.Pick((string)o["ProcTr"], (string)o["ProcEn"])), ("col.Modality", (string)o["Modality"]),
            ("d.pacs.bodyPart", o["BodyPart"] as string), ("f.ClinicalInfo", o["ClinicalInfo"] as string), ("d.pacs.orderedBy", (string)o["OrderedByName"]),
            ("d.pacs.technician", o["TechnicianName"] as string), ("d.pacs.approvedBy", o["ApprovedByName"] as string), ("col.Status", App.ChoiceText(_status)),
            ("d.pacs.images", _images.Count.ToString()),
        });
        var open = new FlatButton { Text = L.T("a.openPatient"), Kind = ButtonKind.Ghost, IconName = "user", Dock = DockStyle.Top }; open.FitWidth();
        open.Click += (_, _) => _openPatient(_patientId);
        _info.Controls.Add(t); _info.Controls.Add(open);
        Theme.ApplyTo(_info);
    }
}
