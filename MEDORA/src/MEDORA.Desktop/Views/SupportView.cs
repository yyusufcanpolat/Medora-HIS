using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Infrastructure;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

/// <summary>
/// Canlı destek (personel tarafı): hasta görüşmeleri, üstlenme, yanıt, kapatma. Gerçek zamanlı soket yoktur;
/// yeni mesajlar SupportService.PollIntervalSeconds aralığıyla yoklanır ve ekranda bu açıkça belirtilir.
/// </summary>
public sealed class SupportView : UserControl, IWorkspaceView
{
    private readonly DataGridView _conv = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _status = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly RichTextBox _chat = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = Theme.ChatBase, Tag = "chatZoom" };
    private readonly TextBox _input = new() { Dock = DockStyle.Fill, Multiline = true, MaxLength = 2000, Font = Theme.Base };
    private readonly FlatButton _send = new() { Kind = ButtonKind.Primary, Dock = DockStyle.Right, Width = 110 };
    private readonly FlatButton _assign = new() { Kind = ButtonKind.Secondary };
    private readonly FlatButton _close = new() { Kind = ButtonKind.Danger };
    private readonly Label _head = new() { AutoSize = true, Font = Theme.H2 };
    private readonly Label _poll = new() { AutoSize = true, Tag = "muted" };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = SupportService.PollIntervalSeconds * 1000 };
    private readonly ListPager _pager = new();
    private int _page = 1, _pageSize = 25; private bool _binding;
    private int? _findChat;
    public bool HasDraft => !string.IsNullOrWhiteSpace(_input.Text);
    public bool HasUnsavedChanges => HasDraft;
    private int? _current; private long _last; private string _curStatus;

    public string TabTitle => L.T("mod.support");

    public SupportView()
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; Padding = new Padding(16); Tag = "bg";
        Grid.Style(_conv);
        _status.DataSource = new List<KeyValuePair<string, string>> { new("", L.T("common.all")), new("Open", App.ChoiceText("Open")), new("Assigned", App.ChoiceText("Assigned")), new("Closed", App.ChoiceText("Closed")) };
        _status.DisplayMember = "Value"; _status.ValueMember = "Key";
        _status.SelectedIndexChanged += (_, _) => { if (IsHandleCreated && !_binding) { _page = 1; LoadConversations(); } };
        _conv.SelectionChanged += (_, _) => { if (!_binding) Select(); };

        var left = ViewKit.Card("d.sup.conversations", "chat");
        left.Controls.Add(_conv); left.Controls.Add(_pager); left.Controls.Add(_status);
        _pager.Changed += (page, size) => { _page = page; _pageSize = size; LoadConversations(); };

        _send.Text = L.T("d.sup.send"); _assign.Text = L.T("d.sup.assign"); _close.Text = L.T("d.sup.close");
        _assign.FitWidth(); _close.FitWidth();
        _send.Click += (_, _) => Send();
        _assign.Click += (_, _) => { if (_current is int id && App.Run(FindForm(), () => App.S.Support.Assign(App.User, id))) LoadConversations(); };
        _close.Click += (_, _) => { if (_current is int id && App.Confirm(FindForm(), L.T("d.sup.close") + "?") && App.Run(FindForm(), () => App.S.Support.Close(App.User, id))) LoadConversations(); };
        _input.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Send(); } };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, Tag = "surface" };
        _head.Margin = new Padding(0, 8, 16, 0); _head.MaximumSize = new Size(360, 0); _assign.Margin = new Padding(0, 4, 8, 0); _close.Margin = new Padding(0, 4, 8, 0); _poll.Margin = new Padding(8, 12, 0, 0);
        top.Controls.Add(_head); top.Controls.Add(_assign); top.Controls.Add(_close); top.Controls.Add(_poll);
        var compose = new Panel { Dock = DockStyle.Bottom, Height = 70, Padding = new Padding(0, 8, 0, 0), Tag = "surface" };
        compose.Controls.Add(_input); compose.Controls.Add(_send);
        var right = ViewKit.Card(null, null);
        right.Controls.Add(_chat); right.Controls.Add(compose); right.Controls.Add(top);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Tag = "bg" };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        layout.Controls.Add(left, 0, 0); layout.Controls.Add(right, 1, 0);
        Controls.Add(layout);

        _poll.Text = L.T("d.sup.polling", SupportService.PollIntervalSeconds);
        _poll.MaximumSize = new Size(240, 0);
        _timer.Tick += (_, _) => Poll();
        Load += (_, _) => { LoadConversations(); _timer.Start(); };
        Theme.ApplyTo(this);
        UpdateButtons();
    }

    protected override void Dispose(bool disposing) { if (disposing) { _timer.Stop(); _timer.Dispose(); } base.Dispose(disposing); }

    public void RefreshData() => LoadConversations();

    public void OpenConversation(int chatId)
    {
        if (_current != chatId && HasDraft && !App.Confirm(FindForm(), L.T("common.unsaved"))) return;
        _findChat = chatId;
        _binding = true;
        try { _status.SelectedValue = ""; } finally { _binding = false; }
        _page = 1;
        LoadConversations();
        if (_current != chatId) MessageBox.Show(FindForm(), L.T("d.alert.recordMissing"), "MEDORA");
    }

    private void LoadConversations()
    {
        var target = _findChat; _findChat = null;
        var keep = target ?? _current;
        var t = App.Run(FindForm(), () => App.S.Support.Conversations(App.User, _status.SelectedValue as string is { Length: > 0 } s ? s : null, new ListPageRequest("support", _page, _pageSize, RecordId: target)), null);
        if (t == null) return;
        var info = ListPaging.Info(t); if (info != null) { _page = info.Page; _pager.Set(_page, _pageSize, info.Total, t.Rows.Count); }
        _binding = true;
        try { GridBinder.Bind(_conv, t); ListPager.FixedOrder(_conv);
        if (keep != null)
            foreach (DataGridViewRow r in _conv.Rows)
                if (r.DataBoundItem is DataRowView rv && (int)rv.Row["Id"] == keep) { _conv.CurrentCell = r.Cells.Cast<DataGridViewCell>().First(c => c.Visible); break; }
        } finally { _binding = false; }
        Select();
    }

    private new void Select()
    {
        var row = _conv.CurrentRow?.DataBoundItem is DataRowView rv ? rv.Row : null;
        var id = row == null ? (int?)null : (int)row["Id"];
        _curStatus = row?["Status"] as string;
        _head.Text = row == null ? L.T("d.sup.none") : $"{row["Subject"]} · {row["VisitorName"]}" + (row["VisitorPhone"] is string ph && ph.Length > 0 ? $" · {ph}" : "");
        if (id != _current) { _input.Clear(); _current = id; _last = 0; _chat.Clear(); Poll(); }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var can = App.User.Has("support.edit") && _current != null && _curStatus != "Closed";
        _send.Enabled = _input.Enabled = can; _assign.Visible = can && _curStatus == "Open"; _close.Visible = can;
    }

    private void Poll()
    {
        if (_current is not int id || !Visible) return;
        DataTable t;
        try { t = App.S.Support.Messages(App.User, id, _last); }
        catch (Exception ex) { _timer.Stop(); App.Report(FindForm(), ex); return; }
        foreach (DataRow m in t.Rows)
        {
            var staff = (string)m["SenderKind"] == "Staff";
            _chat.SelectionStart = _chat.TextLength;
            _chat.SelectionColor = staff ? Theme.Accent : Theme.Info;
            _chat.SelectionFont = Theme.ChatBold;
            _chat.AppendText($"{(m["SenderName"] is string sn && sn.Length > 0 ? sn : L.T(staff ? "d.sup.staff" : "d.sup.visitor"))}  ·  {ViewKit.When(m["At"])}{Environment.NewLine}");
            _chat.SelectionColor = Theme.Text; _chat.SelectionFont = Theme.ChatBase;
            _chat.AppendText((string)m["Text"] + Environment.NewLine + Environment.NewLine);
            _last = Math.Max(_last, Convert.ToInt64(m["Id"]));
        }
        if (t.Rows.Count > 0) _chat.ScrollToCaret();
    }

    private void Send()
    {
        if (_current is not int id || string.IsNullOrWhiteSpace(_input.Text)) return;
        var text = _input.Text;
        if (!App.Run(FindForm(), () => App.S.Support.Send(App.User, id, text) > 0)) return;
        _input.Clear();
        Poll();
        if (_curStatus == "Open") LoadConversations();
    }
}
