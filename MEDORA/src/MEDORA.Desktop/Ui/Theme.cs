namespace MEDORA.Desktop.Ui;

/// <summary>MEDORA renk sistemi (açık/koyu, lacivert–şampanya). Tüm kontroller renklerini buradan alır; tema değişince ApplyTo ile yeniden boyanır.</summary>
public static class Theme
{
    public static bool Dark { get; private set; }
    public static event Action Changed;

    // Marka renkleri (web sitesiyle aynı premium palet): gece laciverti, şampanya altını, soğuk beyaz
    public static readonly Color Navy = Color.FromArgb(0x0E, 0x1A, 0x2B);
    public static readonly Color Navy2 = Color.FromArgb(0x14, 0x24, 0x3A);
    public static readonly Color Navy3 = Color.FromArgb(0x1E, 0x33, 0x50);
    public static readonly Color Gold = Color.FromArgb(0xC9, 0xA2, 0x4E);
    public static readonly Color GoldDark = Color.FromArgb(0xA0, 0x7C, 0x2C);
    public static readonly Color GoldLight = Color.FromArgb(0xE2, 0xC7, 0x7F);
    public static readonly Color Ivory = Color.FromArgb(0xF5, 0xF6, 0xF8);
    public static readonly Color Success = Color.FromArgb(0x2E, 0x8B, 0x57);
    public static readonly Color Danger = Color.FromArgb(0xB2, 0x3A, 0x3A);
    public static readonly Color Warning = Color.FromArgb(0xB7, 0x83, 0x2F);
    public static readonly Color Info = Color.FromArgb(0x3A, 0x5F, 0x8F);

    public static Color Background => Dark ? Color.FromArgb(0x0F, 0x18, 0x26) : Ivory;
    public static Color Surface => Dark ? Color.FromArgb(0x16, 0x23, 0x3A) : Color.White;
    public static Color SurfaceAlt => Dark ? Color.FromArgb(0x1C, 0x2B, 0x45) : Color.FromArgb(0xFA, 0xFB, 0xFC);
    public static Color Border => Dark ? Color.FromArgb(0x2A, 0x3A, 0x55) : Color.FromArgb(0xE3, 0xE6, 0xEB);
    public static Color Text => Dark ? Color.FromArgb(0xEC, 0xE7, 0xDD) : Color.FromArgb(0x17, 0x21, 0x2E);
    public static Color Muted => Dark ? Color.FromArgb(0xA5, 0xAF, 0xBF) : Color.FromArgb(0x66, 0x70, 0x85);
    public static Color Accent => Dark ? GoldLight : Gold;
    public static Color AccentSoft => Dark ? Color.FromArgb(0x2E, 0x2B, 0x24) : Color.FromArgb(0xF3, 0xEC, 0xDF);
    public static Color Primary => Dark ? Gold : Navy;
    public static Color PrimaryHover => Dark ? GoldDark : Navy3;
    public static Color Sidebar => Navy;
    public static Color SidebarText => Color.FromArgb(0xC4, 0xCB, 0xD6);
    public static Color SidebarActive => Gold;
    public static Color GridSelection => Dark ? Color.FromArgb(0x33, 0x30, 0x26) : Color.FromArgb(0xF3, 0xEC, 0xDF);

    // Pixel-based reference fonts: one bounded cache for all screen/zoom combinations.
    public static int ZoomPercent { get; private set; } = 100;
    private static readonly Dictionary<(string Family, float Size, FontStyle Style, int Zoom), Font> Fonts = new();
    private static readonly Dictionary<Font, (string Family, float Size, FontStyle Style)> Origins = new(System.Collections.Generic.ReferenceEqualityComparer.Instance);
    public static void SetZoom(int percent) => ZoomPercent = Math.Clamp(percent, 90, 140);
    public static int Px(int value) => Math.Max(1, (int)Math.Round(value * ZoomPercent / 100.0));
    private static Font UiFont(string family, float size, FontStyle style, int? zoom = null)
    {
        int percent = zoom ?? ZoomPercent;
        var key = (family, size, style, percent);
        if (!Fonts.TryGetValue(key, out var font))
        {
            font = new Font(family, size * percent / 100f, style, GraphicsUnit.Pixel);
            Fonts[key] = font; Origins[font] = (family, size, style);
        }
        return font;
    }
    internal static Font AtCurrentZoom(Font original)
        => original != null && Origins.TryGetValue(original, out var spec) ? UiFont(spec.Family, spec.Size, spec.Style) : original;

    public static Font Base => UiFont("Segoe UI", 14f, FontStyle.Regular);
    internal static Font ChatBase => UiFont("Segoe UI", 13f, FontStyle.Regular, 100);
    internal static Font ChatBold => UiFont("Segoe UI Semibold", 13f, FontStyle.Regular, 100);
    public static Font Small => UiFont("Segoe UI", 12f, FontStyle.Regular);
    public static Font Bold => UiFont("Segoe UI Semibold", 14f, FontStyle.Regular);
    public static Font Title => UiFont("Georgia", 22f, FontStyle.Regular);
    public static Font H2 => UiFont("Segoe UI Semibold", 15.3333f, FontStyle.Regular);
    public static Font Kpi => UiFont("Georgia", 26.6667f, FontStyle.Regular);
    public static Font Brand => UiFont("Georgia", 20.0000f, FontStyle.Regular);
    public static Font Caps => UiFont("Segoe UI Semibold", 11f, FontStyle.Regular);

    public static void Set(bool dark)
    {
        if (Dark == dark) return;
        Dark = dark;
        Changed?.Invoke();
    }

    public static Color StatusColor(string status) => status switch
    {
        "Active" or "Approved" or "Completed" or "Done" or "Paid" or "Signed" or "Available" or "Published" or "Success" or "Resolved" or "Received" or "Dispensed" or "Verified" or "Released" or "InService" or "Delivered" or "Administered" or "Reported" or "Closed" or "Confirmed" or "Answered" => Success,
        "Cancelled" or "Rejected" or "Failed" or "Denied" or "Faulty" or "Locked" or "Red" or "Critical" or "Expired" or "Discarded" or "Recalled" or "NoShow" or "Terminated" or "Left" => Danger,
        "Pending" or "PendingApproval" or "Waiting" or "WaitingApproval" or "Yellow" or "OnHold" or "Draft" or "Submitted" or "Reserved" or "Cleaning" or "Maintenance" or "Urgent" or "High" or "PartiallyPaid" or "Overdue" or "Investigating" or "AwaitingCall" or "New" or "Open" or "Assigned" => Warning,
        _ => Info,
    };

    /// <summary>Kontrol ağacını temaya göre boyar (özel çizilen kontroller kendi Paint'lerinde Theme'i okur).</summary>
    public static void ApplyTo(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is NavigationFinder finder) { finder.ApplyPalette(); continue; }
            switch (c)
            {
                case DataGridView g: Grid.Style(g); break;
                case TextBoxBase or ComboBox or ListBox or NumericUpDown or DateTimePicker or CheckedListBox:
                    c.BackColor = Surface; c.ForeColor = Text; break;
                case Label l when l.Tag as string != "keep": l.ForeColor = l.Tag as string == "muted" ? Muted : Text; break;
                case TabPage tp: tp.BackColor = Surface; tp.ForeColor = Text; break;
                case CheckBox cb: cb.ForeColor = Text; break;
            }
            if (c.Tag as string == "surface") c.BackColor = Surface;
            if (c.Tag as string == "bg") c.BackColor = Background;
            ApplyTo(c);
        }
    }
}
