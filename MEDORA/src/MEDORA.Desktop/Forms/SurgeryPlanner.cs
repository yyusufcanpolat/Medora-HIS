using System.Data;
using System.Drawing.Drawing2D;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Forms;

/// <summary>
/// Ameliyat planlama: 1) salon seçilir, 2) gün seçilir, 3) günün zaman çizelgesinde boş saate tıklanır, 4) hasta, cerrah ve işlem girilir.
/// Dolu saatler çizelgede işlem adı ve cerrahla görünür; seçilen aralık doluysa veya cerrahın aynı saatte başka ameliyatı varsa
/// "Planla" düğmesi kapanır ve nedeni yazılır. Kayıt yine katalogdaki eylemle (sunucu tarafı çakışma denetimiyle) yapılır.
/// </summary>
public sealed class SurgeryPlanner : Form
{
    private readonly ActionDef _def;
    private readonly ActionContext _proto;
    private readonly List<(int Id, string Name)> _rooms;
    private int _room;
    private DateTime _day { get; set; } = DateTime.Today.AddDays(1);
    private DateTime? _start;
    private DataTable _dayTable = new();
    private readonly RoomStrip _roomStrip;
    private readonly DayStrip _dayStrip;
    private readonly DateTimePicker _datePicker;
    private readonly Timeline _timeline;
    private readonly LookupBox _patient, _surgeon, _anesth;
    private readonly TextBox _proc = new() { MaxLength = 150 };
    private readonly ComboBox _dur = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _notes = new() { Multiline = true, Height = 64, MaxLength = 1000, ScrollBars = ScrollBars.Vertical };
    private readonly Label _summary = new() { AutoSize = false, Height = 64, Font = Theme.H2, Tag = "keep" };
    private readonly Label _warn = new() { AutoSize = false, Height = 40, Tag = "keep" };
    private readonly FlatButton _ok = new() { Kind = ButtonKind.Primary, Height = 40 };
    public ActionResult Result { get; private set; }

    public SurgeryPlanner(ActionDef def, ActionContext proto)
    {
        AutoScaleMode = AutoScaleMode.None;
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _def = def; _proto = proto;
        Text = L.T("a.scheduleSurgery"); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false; Font = Theme.Base; BackColor = Theme.Background; ForeColor = Theme.Text; KeyPreview = true;
        ClientSize = new Size(1180, 760); MinimumSize = new Size(1000, 680);

        _rooms = App.Run(this, () => App.S.Operations.OperatingRooms().AsEnumerable().Where(r => (bool)r["IsActive"]).Select(r => ((int)r["Id"], (string)r["Name"])).ToList(), new());
        _room = _rooms.FirstOrDefault().Id;

        var head = new Panel { Dock = DockStyle.Top, Height = 64, Tag = "surface", Padding = new Padding(24, 12, 24, 8) };
        head.Controls.Add(new Label { Text = L.T("sp.steps"), AutoSize = true, Location = new Point(24, 38), Tag = "muted" });
        head.Controls.Add(new Label { Text = L.T("a.scheduleSurgery"), AutoSize = true, Location = new Point(22, 8), Font = Theme.Title });

        _roomStrip = new RoomStrip(this) { Dock = DockStyle.Top, Height = 84 };
        _dayStrip = new DayStrip(this) { Dock = DockStyle.Top, Height = 74 };
        _timeline = new Timeline(this) { Dock = DockStyle.Fill };

        // sağ: form
        var form = new Panel { Dock = DockStyle.Right, Width = 380, Tag = "surface", Padding = new Padding(20, 16, 20, 16), AutoScroll = true };
        var fields = def.Fields.ToDictionary(f => f.Name);
        var w = 336; var y = 12;
        Control Add(string labelKey, Control c, bool required = false)
        {
            form.Controls.Add(new Label { Text = L.T(labelKey) + (required ? " *" : ""), AutoSize = true, Location = new Point(20, y), Font = Theme.Bold }); y += 22;
            c.Location = new Point(20, y); c.Width = w; form.Controls.Add(c); y += c.Height + 12; return c;
        }
        _summary.Location = new Point(20, y); _summary.Width = w; form.Controls.Add(_summary); y += _summary.Height + 4;
        _patient = (LookupBox)Add("f.PatientId", new LookupBox(fields["PatientId"], w, proto.Row?.Table.Columns.Contains("PatientId") == true ? proto.Row["PatientId"] : null), true);
        _proc.Height = 28; Add("f.ProcedureName", _proc, true);
        _surgeon = (LookupBox)Add("f.SurgeonId", new LookupBox(fields["SurgeonId"], w, null), true);
        _anesth = (LookupBox)Add("f.AnesthetistId", new LookupBox(fields["AnesthetistId"], w, null));
        foreach (var m in new[] { 30, 45, 60, 90, 120, 150, 180, 240, 300, 360, 480 }) _dur.Items.Add(new KeyValuePair<int, string>(m, m < 60 ? $"{m} {L.T("sp.min")}" : m % 60 == 0 ? $"{m / 60} {L.T("sp.hour")}" : $"{m / 60} {L.T("sp.hour")} {m % 60} {L.T("sp.min")}"));
        _dur.DisplayMember = "Value"; _dur.SelectedIndex = 3; _dur.Height = 28;
        Add("f.DurationMin", _dur, true);
        Add("f.Notes", _notes);
        _warn.Location = new Point(20, y); _warn.Width = w; _warn.ForeColor = Theme.Danger; form.Controls.Add(_warn); y += _warn.Height + 4;
        _ok.Text = L.T("sp.plan"); _ok.Location = new Point(20, y); _ok.Width = w; form.Controls.Add(_ok); y += 52;
        var cancel = new FlatButton { Text = L.T("common.cancel"), Location = new Point(20, y), Width = w, Kind = ButtonKind.Ghost, Height = 36 };
        form.Controls.Add(cancel);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        CancelButton = cancel;
        _ok.Click += (_, _) => Submit();
        _dur.SelectedIndexChanged += (_, _) => Validate2();
        _surgeon.SelectionChanged += Validate2;
        _patient.SelectionChanged += Validate2;
        _proc.TextChanged += (_, _) => Validate2();

        _datePicker = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = _day, Dock = DockStyle.Top, Height = 30 };
        _datePicker.ValueChanged += (_, _) => { if (_day == _datePicker.Value.Date) return; _day = _datePicker.Value.Date; _start = null; LoadDay(); };
        var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 8, 16, 16), Tag = "bg" };
        center.Controls.Add(_timeline);
        Controls.Add(center); Controls.Add(form); Controls.Add(_dayStrip); Controls.Add(_datePicker); Controls.Add(_roomStrip); Controls.Add(head);
        Theme.ApplyTo(this);
        _summary.ForeColor = Theme.Text; _warn.ForeColor = Theme.Danger;
        LoadDay();
    }

    private int Duration => _dur.SelectedItem is KeyValuePair<int, string> kv ? kv.Key : 90;
    private string RoomName(int id) => _rooms.FirstOrDefault(r => r.Id == id).Name ?? "";

    private void LoadDay()
    {
        if (_datePicker.Value.Date != _day.Date) _datePicker.Value = _day.Date;
        _dayTable = App.Run(this, () => App.S.Operations.RoomDay(App.User, _day), new DataTable());
        if (_start is { } s && s.Date != _day.Date) _start = null;
        _roomStrip.Invalidate(); _dayStrip.Invalidate(); _timeline.Invalidate();
        Validate2();
    }

    private IEnumerable<(DateTime S, DateTime E, string Proc, string Surgeon, int SurgeonId, int Room, string Patient)> Blocks(int? room = null) =>
        _dayTable.Columns.Count == 0 ? Enumerable.Empty<(DateTime, DateTime, string, string, int, int, string)>() :
        _dayTable.AsEnumerable().Select(r => (AppointmentService.ToLocal((DateTime)r["ScheduledStart"]), AppointmentService.ToLocal((DateTime)r["ScheduledEnd"]),
            (string)r["ProcedureName"], r["SurgeonName"] as string ?? "", (int)r["SurgeonId"], (int)r["RoomId"], r["PatientShort"] as string ?? ""))
        .Where(b => room == null || b.Item6 == room);

    private void Validate2()
    {
        string warn = null;
        if (_start is { } s)
        {
            var e = s.AddMinutes(Duration);
            _summary.Text = $"{RoomName(_room)}  ·  {s.ToString("d MMMM dddd", L.Culture())}\n{s:HH:mm} – {e:HH:mm}  ({_dur.Text})";
            if (s <= AppointmentService.ToLocal(DateTime.UtcNow)) warn = L.T("sp.past");
            else if (Blocks(_room).Any(b => b.S < e && b.E > s)) warn = L.T("sp.roomBusy");
            else if (_surgeon.SelectedId is int sid && Blocks().FirstOrDefault(b => b.SurgeonId == sid && b.S < e && b.E > s) is { Proc: not null } hit)
                warn = L.T("sp.surgeonBusy", RoomName(hit.Room), hit.S.ToString("HH:mm"), hit.E.ToString("HH:mm"));
        }
        else _summary.Text = L.T("sp.pickSlot");
        if (_dayTable.Columns.Count == 0 || _room == 0) warn = L.T("err.db");
        _warn.Text = warn ?? "";
        _ok.Enabled = _start != null && warn == null && _patient.SelectedId != null && _surgeon.SelectedId != null && !string.IsNullOrWhiteSpace(_proc.Text);
        _timeline.Invalidate();
    }

    private void Submit()
    {
        if (!_ok.Enabled || _start == null) return;
        var values = new Dictionary<string, object>
        {
            ["PatientId"] = _patient.SelectedId, ["RoomId"] = _room, ["SurgeonId"] = _surgeon.SelectedId, ["AnesthetistId"] = _anesth.SelectedId,
            ["ProcedureName"] = _proc.Text.Trim(), ["Start"] = _start.Value, ["DurationMin"] = Duration, ["Notes"] = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim(),
        };
        var ctx = new ActionContext { S = App.S, User = App.User, Row = _proto.Row, Parent = _proto.Parent, Values = values, Lang = L.Lang };
        Cursor = Cursors.WaitCursor;
        try { Result = _def.Run(ctx); DialogResult = DialogResult.OK; Close(); }
        catch (Exception ex)
        {
            _warn.Text = App.Message(ex);
            if (ex is not Data.Infrastructure.MedoraException) App.S.Audit.Error("Desktop.SurgeryPlanner", ex, App.User.UserId);
            LoadDay();
            _warn.Text = App.Message(ex);
        }
        finally { Cursor = Cursors.Default; }
    }

    private static GraphicsPath Round(RectangleF r, float rad) => Icons.Rounded(r, rad);

    // ---------------- Salon şeridi ----------------
    private sealed class RoomStrip : Control
    {
        private readonly SurgeryPlanner _p; private readonly List<(Rectangle R, int Id)> _hits = new(); private int _hover = -1;
        public RoomStrip(SurgeryPlanner p) { _p = p; DoubleBuffered = true; Cursor = Cursors.Hand; Padding = new Padding(24, 10, 24, 6); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Background); _hits.Clear();
            var n = Math.Max(1, _p._rooms.Count); var gap = 10; var w = (Width - 48 - gap * (n - 1)) / n;
            for (var i = 0; i < _p._rooms.Count; i++)
            {
                var (id, name) = _p._rooms[i];
                var r = new Rectangle(24 + i * (w + gap), 10, w, Height - 18); _hits.Add((r, id));
                var sel = id == _p._room;
                var mins = _p.Blocks(id).Sum(b => (Math.Min(b.E.Ticks, _p._day.Date.AddHours(20).Ticks) - Math.Max(b.S.Ticks, _p._day.Date.AddHours(8).Ticks)) / TimeSpan.TicksPerMinute);
                var pct = Math.Clamp(mins / 720.0, 0, 1); var count = _p.Blocks(id).Count();
                using (var path = Round(r, 10))
                {
                    using (var b = new SolidBrush(sel ? Theme.Primary : _hover == i ? Theme.SurfaceAlt : Theme.Surface)) g.FillPath(b, path);
                    using (var pen = new Pen(sel ? Theme.Accent : Theme.Border, sel ? 2 : 1)) g.DrawPath(pen, path);
                }
                var fg = sel ? Color.White : Theme.Text; var mut = sel ? Color.FromArgb(200, 255, 255, 255) : Theme.Muted;
                TextRenderer.DrawText(g, name, Theme.Bold, new Point(r.X + 12, r.Y + 8), fg);
                TextRenderer.DrawText(g, count == 0 ? L.T("sp.empty") : L.T("sp.count", count), Theme.Small, new Point(r.X + 12, r.Y + 28), mut);
                var bar = new RectangleF(r.X + 12, r.Bottom - 16, r.Width - 24, 6);
                using (var bp = Round(bar, 3)) using (var bb = new SolidBrush(sel ? Color.FromArgb(70, 255, 255, 255) : Theme.Border)) g.FillPath(bb, bp);
                if (pct > 0) using (var fp = Round(new RectangleF(bar.X, bar.Y, Math.Max(6, bar.Width * (float)pct), bar.Height), 3)) using (var fb = new SolidBrush(pct > .75 ? Theme.Danger : pct > .4 ? Theme.Warning : Theme.Success)) g.FillPath(fb, fp);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) { var h = _hits.FindIndex(x => x.R.Contains(e.Location)); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            var h = _hits.FirstOrDefault(x => x.R.Contains(e.Location)); if (h.Id == 0) return;
            _p._room = h.Id; Invalidate(); _p._timeline.Invalidate(); _p.Validate2();
        }
    }

    // ---------------- Gün şeridi ----------------
    private sealed class DayStrip : Control
    {
        private readonly SurgeryPlanner _p; private readonly List<(Rectangle R, DateTime D)> _hits = new(); private int _hover = -1;
        public DayStrip(SurgeryPlanner p) { _p = p; DoubleBuffered = true; Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Background); _hits.Clear();
            const int days = 14; var gap = 6; var w = (Width - 48 - gap * (days - 1)) / days;
            for (var i = 0; i < days; i++)
            {
                var d = DateTime.Today.AddDays(i);
                var r = new Rectangle(24 + i * (w + gap), 6, w, Height - 14); _hits.Add((r, d));
                var sel = d == _p._day.Date; var weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                using (var path = Round(r, 8))
                {
                    using (var b = new SolidBrush(sel ? Theme.Accent : _hover == i ? Theme.SurfaceAlt : Theme.Surface)) g.FillPath(b, path);
                    using (var pen = new Pen(sel ? Theme.Accent : Theme.Border)) g.DrawPath(pen, path);
                }
                var fg = sel ? Theme.Navy : weekend ? Theme.Muted : Theme.Text;
                var top = i == 0 ? L.T("sp.today") : i == 1 ? L.T("sp.tomorrow") : d.ToString("ddd", L.Culture());
                TextRenderer.DrawText(g, top, Theme.Small, new Rectangle(r.X, r.Y + 6, r.Width, 16), sel ? Theme.Navy : Theme.Muted, TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, d.ToString("dd MMM", L.Culture()), Theme.Bold, new Rectangle(r.X, r.Y + 26, r.Width, 22), fg, TextFormatFlags.HorizontalCenter);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) { var h = _hits.FindIndex(x => x.R.Contains(e.Location)); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            var h = _hits.FirstOrDefault(x => x.R.Contains(e.Location)); if (h.D == default) return;
            _p._day = h.D; _p._start = null; _p.LoadDay();
        }
    }

    // ---------------- Zaman çizelgesi (08:00–20:00, 30 dk) ----------------
    private sealed class Timeline : Control
    {
        private readonly SurgeryPlanner _p; private int _hoverRow = -1;
        private const int Rows = 24; private const int Lx = 64;
        public Timeline(SurgeryPlanner p) { _p = p; DoubleBuffered = true; Cursor = Cursors.Hand; ResizeRedraw = true; }
        private float RowH => Math.Max(18f, (Height - 40f) / Rows);
        private DateTime RowTime(int i) => _p._day.Date.AddHours(8).AddMinutes(30 * i);
        private float Y(DateTime t) => 30 + (float)((t - _p._day.Date.AddHours(8)).TotalMinutes / 30.0) * RowH;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Background);
            var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var cp = Round(card, 12)) { using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, cp); using (var p = new Pen(Theme.Border)) g.DrawPath(p, cp); }
            TextRenderer.DrawText(g, $"{_p.RoomName(_p._room)} · {_p._day.ToString("d MMMM yyyy, dddd", L.Culture())}", Theme.Bold, new Point(16, 7), Theme.Text);
            Legend(g);
            var now = AppointmentService.ToLocal(DateTime.UtcNow);
            var right = Width - 16f;
            for (var i = 0; i <= Rows; i++)
            {
                var y = 30 + i * RowH;
                using var pen = new Pen(i % 2 == 0 ? Theme.Border : Color.FromArgb(Theme.Dark ? 40 : 90, Theme.Border)) { DashStyle = i % 2 == 0 ? DashStyle.Solid : DashStyle.Dot };
                g.DrawLine(pen, Lx, y, right, y);
                if (i < Rows && i % 2 == 0) TextRenderer.DrawText(g, RowTime(i).ToString("HH:mm"), Theme.Small, new Point(14, (int)y - 7), Theme.Muted);
                if (i < Rows)
                {
                    var t = RowTime(i); var rr = new RectangleF(Lx + 2, y + 1, right - Lx - 4, RowH - 2);
                    if (t < now) { using var pb = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(40, Theme.Muted), Color.Transparent); g.FillRectangle(pb, rr); }
                    else if (i == _hoverRow) { using var hb = new SolidBrush(Color.FromArgb(60, Theme.Accent)); g.FillRectangle(hb, rr); }
                }
            }
            // dolu bloklar
            foreach (var b in _p.Blocks(_p._room))
            {
                var y1 = Math.Max(30, Y(b.S)); var y2 = Math.Min(30 + Rows * RowH, Y(b.E));
                if (y2 <= y1) continue;
                var r = new RectangleF(Lx + 6, y1 + 2, right - Lx - 12, y2 - y1 - 4);
                using var path = Round(r, 8);
                using (var fb = new SolidBrush(Theme.Dark ? Theme.Navy3 : Color.FromArgb(0xE8, 0xEC, 0xF2))) g.FillPath(fb, path);
                using (var lb = new SolidBrush(Theme.Info)) g.FillRectangle(lb, r.X, r.Y + 4, 4, r.Height - 8);
                var text = $"{b.S:HH:mm}–{b.E:HH:mm}  {b.Proc}";
                TextRenderer.DrawText(g, text, Theme.Bold, new Rectangle((int)r.X + 14, (int)r.Y + 4, (int)r.Width - 20, 20), Theme.Text, TextFormatFlags.EndEllipsis);
                if (r.Height > 36) TextRenderer.DrawText(g, $"{b.Surgeon} · {b.Patient}", Theme.Small, new Rectangle((int)r.X + 14, (int)r.Y + 24, (int)r.Width - 20, 18), Theme.Muted, TextFormatFlags.EndEllipsis);
            }
            // seçilen aralık
            if (_p._start is { } s)
            {
                var e2 = s.AddMinutes(_p.Duration);
                var r = new RectangleF(Lx + 6, Y(s) + 2, right - Lx - 12, Math.Max(RowH - 4, Y(e2) - Y(s) - 4));
                var bad = _p._warn.Text.Length > 0;
                using var path = Round(r, 8);
                using (var fb = new SolidBrush(Color.FromArgb(bad ? 70 : 90, bad ? Theme.Danger : Theme.Accent))) g.FillPath(fb, path);
                using (var pen = new Pen(bad ? Theme.Danger : Theme.Accent, 2)) g.DrawPath(pen, path);
                TextRenderer.DrawText(g, $"{s:HH:mm}–{e2:HH:mm}  {L.T("sp.new")}", Theme.Bold, new Point((int)r.X + 14, (int)r.Y + 4), Theme.Text);
            }
        }

        private void Legend(Graphics g)
        {
            var x = Width - 16;
            foreach (var (key, c) in new[] { ("sp.lgNew", Theme.Accent), ("sp.lgBusy", Theme.Info), ("sp.lgPast", Theme.Muted) })
            {
                var t = L.T(key); var sz = TextRenderer.MeasureText(t, Theme.Small);
                x -= sz.Width; TextRenderer.DrawText(g, t, Theme.Small, new Point(x, 9), Theme.Muted);
                x -= 14; using (var b = new SolidBrush(c)) g.FillEllipse(b, x, 12, 9, 9); x -= 14;
            }
        }

        private int RowAt(Point p) { if (p.X < Lx || p.Y < 30) return -1; var i = (int)((p.Y - 30) / RowH); return i >= 0 && i < Rows ? i : -1; }
        protected override void OnMouseMove(MouseEventArgs e) { var r = RowAt(e.Location); if (r != _hoverRow) { _hoverRow = r; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { _hoverRow = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            var r = RowAt(e.Location); if (r < 0) return;
            var t = RowTime(r);
            var hit = _p.Blocks(_p._room).FirstOrDefault(b => b.S <= t && b.E > t);
            if (hit.Proc != null) { _p._warn.Text = L.T("sp.roomBusy"); return; }
            _p._start = t; _p.Validate2();
        }
    }
}
