using MEDORA.Core.Localization;

namespace MEDORA.Desktop.Ui;

/// <summary>Non-modal, owned right-hand notification. No patient/contact details or chat message content.</summary>
internal sealed class ChatToast : Form
{
    private readonly System.Windows.Forms.Timer _life = new() { Interval = 8000 };
    private ChatToast(string subject, int chatId, int count, Action open, int width)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Navy; ForeColor = Color.White;
        ClientSize = new Size(width, 154); Padding = new Padding(14, 10, 14, 10);
        var title = new Label { Dock = DockStyle.Top, Height = 30, Font = Theme.Bold, ForeColor = Theme.GoldLight,
            Text = L.Pick("CANLI SOHBET · Yeni mesaj", "LIVE CHAT · New message"), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        var detail = new Label { Dock = DockStyle.Fill, Font = Theme.Base, ForeColor = Color.White, AutoEllipsis = true,
            Text = L.Pick("Görüşme", "Conversation") + $" #{chatId} · " + subject + Environment.NewLine + L.Pick($"{count} yeni ziyaretçi mesajı", $"{count} new visitor message(s)") };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var show = new Button { Text = L.Pick("Görüşmeyi aç", "Open conversation"), AutoSize = true, Height = 32, Font = Theme.Bold, FlatStyle = FlatStyle.Flat, BackColor = Theme.Gold, ForeColor = Theme.Navy };
        var dismiss = new Button { Text = L.Pick("Kapat", "Dismiss"), AutoSize = true, Height = 32, Font = Theme.Small, FlatStyle = FlatStyle.Flat, BackColor = Theme.Navy2, ForeColor = Color.White };
        show.Click += (_, _) => { Close(); open(); }; dismiss.Click += (_, _) => Close();
        footer.Controls.Add(show); footer.Controls.Add(dismiss);
        Controls.Add(detail); Controls.Add(footer); Controls.Add(title);
        _life.Tick += (_, _) => Close();
    }
    protected override bool ShowWithoutActivation => true;
    public static ChatToast ShowNotice(Form owner, string subject, int chatId, int count, Action open)
    {
        var area = Screen.FromControl(owner).WorkingArea;
        var bounds = Rectangle.Intersect(area, owner.Bounds);
        if (bounds.Width < 220 || bounds.Height < 180) bounds = area;
        var toast = new ChatToast(subject, chatId, count, open, Math.Min(380, Math.Max(220, bounds.Width - 32)));
        toast.Location = new Point(Math.Max(area.Left, bounds.Right - toast.Width - 16), Math.Max(area.Top, bounds.Bottom - toast.Height - 24));
        toast.Show(owner); toast._life.Start(); return toast;
    }
    protected override void Dispose(bool disposing) { if (disposing) { _life.Stop(); _life.Dispose(); } base.Dispose(disposing); }
}
