using System.Data;
using System.Drawing.Printing;
using System.Globalization;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Forms;

/// <summary>
/// Katalogdaki eylem tanımından üretilen form. Alan tipleri: metin, sayı, tarih, seçim, arama listesi (hasta, hekim, malzeme…),
/// çoklu seçim, dosya ve boş randevu saati. Doğrulama hem burada (zorunlu/aralık) hem serviste yapılır.
/// </summary>
public sealed class ActionDialog : Form
{
    private readonly ActionDef _def;
    private readonly ActionContext _proto;
    private readonly List<(FieldDef F, Control C)> _inputs = new();
    private readonly Label _err = new() { ForeColor = Theme.Danger, AutoSize = false, Height = 40, Dock = DockStyle.Bottom, Tag = "keep" };
    public ActionResult Result { get; private set; }

    public ActionDialog(ActionDef def, ActionContext proto, FieldDef[] fields)
    {
        AutoScaleMode = AutoScaleMode.None;
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _def = def; _proto = proto;
        Text = L.T(def.LabelKey); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; Font = Theme.Base; KeyPreview = true; BackColor = Theme.Surface; ForeColor = Theme.Text;
        var wide = fields.Any(f => f.Type == FieldType.Multiline && f.MaxLength > 2000);
        var width = wide ? 780 : 620;
        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 16, 20, 8) };
        var fieldsPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        body.Controls.Add(fieldsPanel);
        var y = 16;
        foreach (var f in fields)
        {
            var caption = L.T(f.LabelKey) + (f.Choices != null && f.Type != FieldType.Choice && f.Choices.Length > 0 ? " — " + f.Choices[0] : "") + (f.Required ? " *" : "");
            if (f.Type != FieldType.Bool)
            {
                var fieldLabel = new Label { Text = caption, AutoSize = true, MaximumSize = new Size(width - 58, 0), Margin = new Padding(0, 4, 0, 4), Font = Theme.Bold };
                fieldsPanel.Controls.Add(fieldLabel);
                y += Math.Max(22, fieldLabel.PreferredHeight + 6);
            }
            var c = Create(f, width - 70);
            c.Margin = new Padding(0, 0, 0, 10);
            fieldsPanel.Controls.Add(c);
            _inputs.Add((f, c));
            y += c.Height + 12;
        }
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Math.Max(60, Theme.Px(60)), WrapContents = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10) };
        var ok = new FlatButton { Text = L.T(def.LabelKey), Kind = def.Style == ActionStyle.Danger ? ButtonKind.Danger : ButtonKind.Primary };
        ok.FitWidth();
        var cancel = new FlatButton { Text = L.T("common.cancel"), Width = 110 };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
        Controls.Add(body); Controls.Add(_err); Controls.Add(buttons);
        _err.Padding = new Padding(20, 0, 20, 0);
        _err.Height = Math.Max(62, Theme.Px(62));
        ClientSize = new Size(width, Math.Min(Math.Max(y + 160, 310), 780));
        ok.Click += (_, _) => Submit();
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        CancelButton = cancel;
        if (!fields.Any(f => f.Type == FieldType.Multiline)) AcceptButton = ok;
        WireSlots();
        WireStaffFields();
        WireAdmissionFields();
        if (def.Code == "createDoctorAssistant" && _inputs.FirstOrDefault(x => x.F.Name == "DoctorId").C is LookupBox doctor)
        {
            void UpdateDoctor()
            {
                ok.Enabled = doctor.SelectedId.HasValue && !doctor.HasAssistant;
                _err.Text = doctor.HasAssistant
                    ? L.Pick("Bu hekimin asistanı zaten var. Mevcut hesabı Hesap ve Yetki Yönetimi ekranından inceleyebilirsiniz.", "This physician already has an assistant. Open the existing account in Account Management.")
                    : doctor.ItemCount == 0 ? L.Pick("Aramaya uygun hekim bulunamadı.", "No matching physician found.") : "";
            }
            doctor.SelectionChanged += UpdateDoctor;
            Shown += (_, _) => UpdateDoctor();
        }
        Theme.ApplyTo(this);
    }

    private void WireAdmissionFields()
    {
        var admission = _inputs.FirstOrDefault(x => x.F.Lookup == LookupKind.ActiveAdmission).C as LookupBox;
        if (admission == null) return;
        var patient = _inputs.FirstOrDefault(x => x.F.Name == "PatientId").C as LookupBox;
        void Refresh()
        {
            int? id = patient?.SelectedId;
            if (patient == null && _proto.Row != null && _proto.Row.Table.Columns.Contains("PatientId") && _proto.Row["PatientId"] is int p) id = p;
            admission.SetPatientScope(id);
        }
        if (patient != null) patient.SelectionChanged += Refresh;
        Refresh();
    }

    private static string PermissionText(string code)
    { var a=code.Split('.'); var m=MEDORA.Core.Security.Catalog.Module(a[0]); return m==null || a.Length!=2 ? code : L.Pick(m.NameTr,m.NameEn)+" · "+(L.IsEn?MEDORA.Core.Security.Actions.En(a[1]):MEDORA.Core.Security.Actions.Tr(a[1])); }
    private void WireStaffFields()
    {
        var org = _inputs.FirstOrDefault(x => x.F.Name == "OrgUnitId").C as LookupBox;
        var type = _inputs.FirstOrDefault(x => x.F.Name == "StaffType").C as ComboBox;
        var role = _inputs.FirstOrDefault(x => x.F.Name == "RoleCode").C as ComboBox;
        var academic = _inputs.FirstOrDefault(x => x.F.Name == "AcademicTitle").C as ComboBox;
        var specialty = _inputs.FirstOrDefault(x => x.F.Name == "SpecialtyId").C as LookupBox;
        var staff = _inputs.FirstOrDefault(x => x.F.Name == "StaffId").C as LookupBox;
        var titleTr = _inputs.FirstOrDefault(x => x.F.Name == "TitleTr").C as TextBox;
        var titleEn = _inputs.FirstOrDefault(x => x.F.Name == "TitleEn").C as TextBox;
        if (type == null && !(_def.Code is "changeRole" or "moveOrg" or "createExistingAccount")) return;
        var guard = true;
        var fixedType = (string)null;
        int? fixedOrg = null;
        string fixedRole = null;
        var units = Array.Empty<(int Id, string Code)>();

        void FillRole(string[] codes, string prefer, bool optional = false)
        {
            if (role == null) return;
            var old = role.SelectedValue as string;
            var items = codes.Where(c => AccountService.CanAssignRole(App.User, c))
                .Select(c => new KeyValuePair<string,string>(c, App.ChoiceText(c))).ToList();
            if (optional && items.Count > 0) items.Insert(0, new("", L.Pick("Otomatik rol önerisi", "Automatic role recommendation")));
            role.DataSource = null;
            role.DisplayMember = "Value";
            role.ValueMember = "Key";
            role.DataSource = items;
            var chosen = items.Any(i => i.Key == old) ? old : items.Any(i => i.Key == prefer) ? prefer : items.FirstOrDefault().Key;
            if (chosen != null) role.SelectedValue = chosen; else role.SelectedIndex = -1;
            role.Enabled = items.Count > 0;
        }
        void FillTitle()
        {
            if (_def.Code != "createAccount") return;
            var definition = MEDORA.Core.Security.Catalog.Role(role?.SelectedValue as string);
            if (titleTr != null) { titleTr.ReadOnly = true; titleTr.Text = definition?.NameTr ?? ""; }
            if (titleEn != null) { titleEn.ReadOnly = true; titleEn.Text = definition?.NameEn ?? ""; }
        }
        void RefreshPlacement(bool typeChanged)
        {
            if (guard) return;
            guard = true;
            try
            {
                _err.Text = "";
                var st = type?.SelectedValue as string ?? fixedType;
                if (typeChanged && org != null)
                {
                    units = App.S.Accounts.PlacementUnits(App.User, st, _def.Code != "onboard");
                    org.SetAllowedIds(units.Select(x => x.Id), fixedOrg);
                }
                var unit = org != null ? org.SelectedId : fixedOrg;
                if (academic != null) { academic.Enabled = st == "Doctor"; if (!academic.Enabled) academic.SelectedIndex = 0; }
                if (specialty != null)
                {
                    var ids = st == "Doctor" && unit.HasValue ? App.S.Accounts.PlacementSpecialties(unit.Value) : Array.Empty<int>();
                    specialty.SetAllowedIds(ids, ids.Length == 1 ? ids[0] : null);
                    specialty.Enabled = ids.Length > 0;
                }
                if (role != null)
                {
                    var codes = unit.HasValue ? App.S.Accounts.RolesForUnit(unit.Value, st) : Array.Empty<string>();
                    var code = units.FirstOrDefault(u => u.Id == unit).Code;
                    var suggested = fixedRole ?? AccountService.DefaultRoleFor(code ?? "", st).Item1;
                    FillRole(codes, suggested, _def.Code == "createExistingAccount");
                }
                FillTitle();
            }
            catch (Exception ex)
            {
                // No modal error during form creation; clear dependent fields and fail closed.
                FillRole(Array.Empty<string>(), null);
                specialty?.ClearSelection();
                FillTitle();
                _err.Text = App.Message(ex);
                try { if (ex is not Data.Infrastructure.MedoraException) App.S.Audit.Error("Desktop.StaffPlacement", ex, App.User.UserId); } catch { }
            }
            finally { guard = false; }
        }
        if (role != null) { role.DataSource = null; role.Items.Clear(); role.Enabled = false; role.SelectedIndexChanged += (_,_) => { if (!guard) FillTitle(); }; }
        if (org != null) org.SelectionChanged += () => RefreshPlacement(false);
        if (type != null) type.SelectedIndexChanged += (_,_) => RefreshPlacement(true);
        void SelectExisting()
        {
            fixedOrg = null; fixedType = null;
            try
            {
                if (staff?.SelectedId is int staffId)
                {
                    var placement = App.S.Accounts.ExistingStaffPlacement(App.User, staffId);
                    fixedOrg = placement.OrgUnitId; fixedType = placement.StaffType;
                }
                RefreshPlacement(false);
            }
            catch (Exception ex) { FillRole(Array.Empty<string>(), null); _err.Text = App.Message(ex); }
        }
        if (_def.Code == "createExistingAccount" && staff != null) staff.SelectionChanged += SelectExisting;
        // BindingContext is available only once the dialog is shown.
        Shown += (_,_) =>
        {
            guard = false;
            if (_def.Code is "changeRole" or "moveOrg")
            {
                try
                {
                    var target = (IDictionary<string, object>)App.S.Accounts.GetUser(App.User, _proto.Id);
                    fixedType = target["StaffType"] as string;
                    fixedOrg = target["OrgUnitId"] as int?;
                    fixedRole = target["RoleCode"] as string;
                }
                catch (Exception ex) { _err.Text = App.Message(ex); return; }
            }
            if (_def.Code == "createExistingAccount") SelectExisting(); else RefreshPlacement(true);
        };
    }

    private Control Create(FieldDef f, int w)
    {
        var def = f.Default?.Invoke(_proto.Row);
        if (def == DBNull.Value) def = null;
        switch (f.Type)
        {
            case FieldType.Multiline:
                return new TextBox { Multiline = true, Width = w, Height = f.MaxLength > 2000 ? 160 : 80, ScrollBars = ScrollBars.Vertical, MaxLength = f.MaxLength, Text = def?.ToString() ?? "", AcceptsReturn = true };
            case FieldType.Int:
            case FieldType.Decimal:
            {
                var n = new NumericUpDown { Width = 180, DecimalPlaces = f.Type == FieldType.Decimal ? 2 : 0, Minimum = f.Min ?? (f.Type == FieldType.Decimal ? 0 : -1000000), Maximum = f.Max ?? 100000000, ThousandsSeparator = true };
                if (def != null && def != DBNull.Value) n.Value = Math.Clamp(Convert.ToDecimal(def, CultureInfo.InvariantCulture), n.Minimum, n.Maximum);
                else if (!f.Required) { n.Text = ""; }
                return n;
            }
            case FieldType.Date:
            case FieldType.DateTime:
            {
                var d = new DateTimePicker { Width = 220, Format = DateTimePickerFormat.Custom, CustomFormat = f.Type == FieldType.Date ? "dd.MM.yyyy" : "dd.MM.yyyy HH:mm", ShowCheckBox = !f.Required };
                if (def is DateTime dt) d.Value = dt; else if (!f.Required) d.Checked = false;
                return d;
            }
            case FieldType.Bool: return new CheckBox { Text = L.T(f.LabelKey), AutoSize = true, Checked = def is bool b && b };
            case FieldType.Choice:
            {
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Math.Min(w, 360) };
                var items = new List<KeyValuePair<string, string>>();
                if (!f.Required) items.Add(new("", "—"));
                items.AddRange(f.Choices.Select((c, i) => new KeyValuePair<string, string>(c, f.ChoiceTexts != null && i < f.ChoiceTexts.Length ? f.ChoiceTexts[i] : f.Name == "Permission" ? PermissionText(c) : App.ChoiceText(c))));
                cb.DisplayMember = "Value"; cb.ValueMember = "Key"; cb.DataSource = items;
                if (def != null) cb.SelectedValue = def.ToString();
                return cb;
            }
            case FieldType.Lookup: return new LookupBox(f, w, def,
                (_def.Code is "createAccount" or "onboard" or "moveOrg") && (f.Name is "OrgUnitId" or "SpecialtyId"));
            case FieldType.Password: return new TextBox { Width = 300, UseSystemPasswordChar = true, MaxLength = f.MaxLength };
            case FieldType.File: return new FileBox(f, w);
            case FieldType.Slot: return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            default: return new TextBox { Width = Math.Min(w, f.MaxLength > 80 ? w : 300), MaxLength = f.MaxLength, Text = def?.ToString() ?? "" };
        }
    }

    /// <summary>Boş saat listesi seçilen hekim ve güne göre sunucudan yüklenir (dolu saatler listelenmez).</summary>
    private void WireSlots()
    {
        var slot = _inputs.FirstOrDefault(i => i.F.Type == FieldType.Slot).C as ComboBox;
        if (slot == null) return;
        var doctor = _inputs.FirstOrDefault(i => i.F.Name == "DoctorId").C as LookupBox;
        var day = _inputs.FirstOrDefault(i => i.F.Name == "Day").C as DateTimePicker;
        void Reload()
        {
            slot.DataSource = null;
            if (doctor?.SelectedId is not int d || day == null) return;
            var now = AppointmentService.ToLocal(DateTime.UtcNow);
            var list = App.Run(this, () => App.S.Appointments.AvailableSlots(d, day.Value.Date).Where(s => s.Available && s.StartLocal > now).ToList(), new List<Slot>());
            slot.DataSource = list.Select(s => new KeyValuePair<DateTime, string>(s.StartLocal, s.StartLocal.ToString("HH:mm"))).ToList();
            slot.DisplayMember = "Value"; slot.ValueMember = "Key";
        }
        if (doctor != null) doctor.SelectionChanged += Reload;
        if (day != null) day.ValueChanged += (_, _) => Reload();
        Reload();
    }

    private void Submit()
    {
        if (_def.Code == "createDoctorAssistant" && _inputs.FirstOrDefault(x => x.F.Name == "DoctorId").C is LookupBox doctor && doctor.HasAssistant)
        { _err.Text = L.Pick("Bu hekimin asistanı zaten var.", "This physician already has an assistant."); return; }
        _err.Text = "";
        var values = new Dictionary<string, object>(_proto.Values);
        foreach (var (f, c) in _inputs)
        {
            object v = c switch
            {
                NumericUpDown n => string.IsNullOrEmpty(n.Text) ? null : f.Type == FieldType.Int ? (int)n.Value : n.Value,
                DateTimePicker d => d.ShowCheckBox && !d.Checked ? null : f.Type == FieldType.Date ? d.Value.Date : new DateTime(d.Value.Year, d.Value.Month, d.Value.Day, d.Value.Hour, d.Value.Minute, 0),
                CheckBox cb => cb.Checked,
                ComboBox cb when f.Type == FieldType.Slot => cb.SelectedValue is DateTime dt ? dt : null,
                ComboBox cb => cb.SelectedValue is string s && s.Length > 0 ? s : null,
                LookupBox lb => f.Multi ? lb.SelectedIds : lb.SelectedId,
                FileBox fb => fb.Value,
                TextBox t => string.IsNullOrWhiteSpace(t.Text) ? null : (t.UseSystemPasswordChar ? t.Text : t.Text.Trim()),
                _ => null,
            };
            if (f.Multi && v is int[] arr && arr.Length == 0) v = null;
            if (f.Required && v == null) { _err.Text = L.T("err.validation") + " — " + L.T(f.LabelKey); c.Focus(); return; }
            values[f.Name] = v;
        }
        if (_def.Confirm && !App.Confirm(this, _def.Code=="moveOrg"?L.Pick("Birim aktarımı, eski grup üyeliklerini, kalıcı özel yetkileri ve süreli yetkileri kaldırır; açık oturumları kapatır. Devam edilsin mi?","A unit transfer removes old group memberships, permanent overrides and temporary access, and closes sessions. Continue?"):L.T("common.confirm"))) return;
        var ctx = new ActionContext { S = App.S, User = App.User, Row = _proto.Row, Parent = _proto.Parent, Values = values, Lang = L.Lang };
        Cursor = Cursors.WaitCursor;
        try { Result = _def.Run(ctx); DialogResult = DialogResult.OK; Close(); }
        catch (Exception ex) { _err.Text = App.Message(ex); if (ex is not Data.Infrastructure.MedoraException) App.S.Audit.Error("Desktop.Action." + _def.Code, ex, App.User.UserId); }
        finally { Cursor = Cursors.Default; foreach (var (_, c) in _inputs) if (c is TextBox { UseSystemPasswordChar: true } t) t.Clear(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S)) { Submit(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Eylemi çalıştırır: alan yoksa ve onay gerekmiyorsa doğrudan, aksi hâlde form ile. Sonucu (mesaj, gizli değer, dosya) gösterir.</summary>
    public static ActionResult Execute(IWin32Window owner, ActionDef def, DataRow row, DataRow parent = null)
    {
        try { return ExecuteCore(owner, def, row, parent); }
        catch (Exception ex) { App.Report(owner, ex); return null; }
    }

    private static ActionResult ExecuteCore(IWin32Window owner, ActionDef def, DataRow row, DataRow parent)
    {
        var proto = new ActionContext { S = App.S, User = App.User, Row = row, Parent = parent, Lang = L.Lang };
        var fields = def.Fields;
        if (def.DynamicFields != null)
        {
            var extra = App.Run(owner, () => def.DynamicFields(proto), null);
            if (extra == null) return null;
            fields = fields.Concat(extra).ToArray();
        }
        ActionResult result;
        if (def.Code == "scheduleSurgery")
        {
            using var sp = new SurgeryPlanner(def, proto);
            if (sp.ShowDialog(owner) != DialogResult.OK) return null;
            result = sp.Result;
        }
        else if (fields.Length == 0)
        {
            if (def.Confirm && !App.Confirm(owner, L.T(def.LabelKey) + " — " + L.T("common.confirm"))) return null;
            result = App.Run(owner, () => def.Run(proto), null);
        }
        else
        {
            using var dlg = new ActionDialog(def, proto, fields);
            if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
            result = dlg.Result;
        }
        if (result == null) return null;
        if (result.File == null || def.Code != "export") App.MarkChanged();
        if (result.Secret != null) { using var s = new SecretDialog(L.T(result.MessageKey, result.Args), L.T(result.SecretLabelKey ?? "msg.tempPassword"), result.Secret); s.ShowDialog(owner); }
        else if (result.File is { } file) FileOut.Offer(owner, file.FileName, file.Data);
        else if (owner is Control c && c.FindForm() is Form f) Toast.Show(f, L.T(result.MessageKey, result.Args));
        return result;
    }
}

/// <summary>Arama yapılabilen seçim kutusu: yazdıkça sunucudan (yetki kapsamıyla) en fazla 300 kayıt getirir.</summary>
public sealed class LookupBox : Panel
{
    private readonly FieldDef _f;
    private int? _patientScope;
    private HashSet<int> _allowedIds;
    private bool _binding;
    private readonly TextBox _search = new() { Width = 200, Font = Theme.Base };
    private readonly ComboBox _combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Base, MaxDropDownItems = 12 };
    private readonly CheckedListBox _list = new() { CheckOnClick = true, Height = 140 };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 350 };
    public event Action SelectionChanged;

    public LookupBox(FieldDef f, int width, object initial, bool defer = false)
    {
        _f = f; Width = width; Height = f.Multi ? Math.Max(176, Theme.Px(176)) : Math.Max(34, Theme.Base.Height + 10);
        _search.PlaceholderText = L.T("common.search") + "…";
        _search.Location = new Point(0, 0); Controls.Add(_search);
        if (f.Multi) { _list.Location = new Point(0, 34); _list.Width = width; Controls.Add(_list); }
        else { _search.Width = Math.Min(150, width / 3); _combo.Location = new Point(_search.Width + 8, 0); _combo.Width = width - _search.Width - 8; Controls.Add(_combo); _combo.SelectedIndexChanged += (_, _) => { if (!_binding) SelectionChanged?.Invoke(); }; }
        _search.TextChanged += (_, _) => { if (!_binding) { _debounce.Stop(); _debounce.Start(); } };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Load(_search.Text); };
        if (defer) { _allowedIds = new HashSet<int>(); Bind(EmptyTable()); return; }
        if (f.Lookup == LookupKind.Patient && initial != null && initial != DBNull.Value && !f.Multi)
        {
            var id = Convert.ToInt32(initial, CultureInfo.InvariantCulture);
            Bind(App.Run(FindForm(), () => Lookups.PatientById(App.S, App.User, id), EmptyTable()));
            _combo.SelectedValue = id;
        }
        else
        {
            Load(null);
            if (initial != null && initial != DBNull.Value && !f.Multi)
            {
                var id = Convert.ToInt32(initial, CultureInfo.InvariantCulture);
                if (_combo.DataSource is DataTable t && t.Rows.Cast<DataRow>().Any(r => r["Id"] is int rid && rid == id)) _combo.SelectedValue = id;
                else _combo.SelectedIndex = -1;
            }
        }
    }

    private void Load(string q)
    {
        // Hasta araması için en az 2 karakter beklenir (gereksiz kişisel veri listelenmez)
        
        var checkedIds = SelectedIds;
        var t = _allowedIds != null && _allowedIds.Count == 0 ? EmptyTable() :
            App.Run(FindForm(), () => Lookups.Load(App.S, App.User, _f.Lookup, q, L.Lang, _patientScope), EmptyTable());
        if (_allowedIds != null)
            foreach (DataRow row in t.Rows.Cast<DataRow>().Where(r => r["Id"] is not int id || !_allowedIds.Contains(id)).ToArray()) t.Rows.Remove(row);
        Bind(t);
        if (_f.Multi) for (var i = 0; i < _list.Items.Count; i++) if (checkedIds.Contains(((Item)_list.Items[i]).Id)) _list.SetItemChecked(i, true);
    }

    private void Bind(DataTable t)
    {
        if (_f.Multi)
        {
            var keep = _list.CheckedItems.Cast<Item>().ToList();
            _list.Items.Clear();
            foreach (var k in keep) _list.Items.Add(k, true);
            foreach (DataRow r in t.Rows) if (keep.All(k => k.Id != (int)r["Id"])) _list.Items.Add(new Item((int)r["Id"], (string)r["Text"]));
        }
        else
        {
            var old = SelectedId;
            _binding = true;
            try
            {
                if (!_f.Required) { var blank = t.NewRow(); blank["Id"] = DBNull.Value; blank["Text"] = "—"; t.Rows.InsertAt(blank, 0); }
                _combo.DataSource = null;
                _combo.DisplayMember = "Text";
                _combo.ValueMember = "Id";
                _combo.DataSource = t;
                int measured = t.Rows.Cast<DataRow>().Select(r => TextRenderer.MeasureText(Convert.ToString(r["Text"]), _combo.Font).Width + 36).DefaultIfEmpty(_combo.Width).Max();
                _combo.DropDownWidth = Math.Min(Math.Max(_combo.Width, Screen.FromControl(this).WorkingArea.Width - 32), Math.Max(_combo.Width, measured));
                if (old.HasValue && t.Rows.Cast<DataRow>().Any(r => Equals(r["Id"], old.Value))) _combo.SelectedValue = old.Value;
                else if (_f.Lookup == LookupKind.Patient || (_allowedIds != null && t.Rows.Cast<DataRow>().Count(r => r["Id"] is int) != 1)) _combo.SelectedIndex = -1;
                else if (t.Rows.Count == 1 && _f.Required) _combo.SelectedIndex = 0;
            }
            finally { _binding = false; }
            SelectionChanged?.Invoke();
        }
    }

    public void SetAllowedIds(IEnumerable<int> ids, int? preferred = null)
    {
        _allowedIds = ids.ToHashSet();
        _binding = true;
        try { _debounce.Stop(); _search.Clear(); } finally { _binding = false; }
        Load(null);
        if (preferred.HasValue && _allowedIds.Contains(preferred.Value)) _combo.SelectedValue = preferred.Value;
        else if (_allowedIds.Count == 1) _combo.SelectedValue = _allowedIds.Single();
    }

    private static DataTable EmptyTable() { var t = new DataTable(); t.Columns.Add("Id", typeof(int)); t.Columns.Add("Text", typeof(string)); return t; }
    public void SetPatientScope(int? id) { _patientScope = id; Load(_search.Text); ClearSelection(); }
    public void ClearSelection() { _combo.SelectedIndex=-1; }
    public int? SelectedId => _combo.SelectedValue is int i ? i : null;
    public int ItemCount => _combo.Items.Count;
    public bool HasAssistant => _combo.SelectedItem is DataRowView r && r.Row.Table.Columns.Contains("HasAssistant") && r.Row["HasAssistant"] is bool has && has;
    public int[] SelectedIds => _list.CheckedItems.Cast<Item>().Select(x => x.Id).ToArray();
    private sealed record Item(int Id, string Text) { public override string ToString() => Text; }
    protected override void Dispose(bool disposing) { if (disposing) _debounce.Dispose(); base.Dispose(disposing); }
}

public sealed class FileBox : Panel
{
    private readonly FieldDef _f;
    private readonly Label _name = new() { AutoSize = false, Width = 300, Height = 24, TextAlign = ContentAlignment.MiddleLeft };
    public (string Name, byte[] Data)? File { get; private set; }
    public List<(string Name, byte[] Data)> Files { get; } = new();
    /// <summary>Tek dosya alanında (ad, içerik), çoklu alanda liste; seçim yoksa null.</summary>
    public object Value => _f.Multi ? (Files.Count > 0 ? Files : null) : File;

    public FileBox(FieldDef f, int width)
    {
        _f = f; Width = width; Height = 34;
        var b = new FlatButton { Text = L.T("common.upload") + "…", Width = 120, Location = new Point(0, 0) };
        _name.Location = new Point(130, 5); _name.Text = "—";
        Controls.Add(b); Controls.Add(_name);
        b.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = (f.FileFilter ?? "PDF/PNG/JPEG|*.pdf;*.png;*.jpg;*.jpeg|*.*|*.*"), Multiselect = f.Multi };
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            if (d.FileNames.Any(n => new FileInfo(n).Length > 25 * 1024 * 1024)) { MessageBox.Show(FindForm(), L.T("err.file.size", 25), "MEDORA"); return; }
            Files.Clear();
            foreach (var n in d.FileNames) Files.Add((Path.GetFileName(n), System.IO.File.ReadAllBytes(n)));
            File = Files[0];
            _name.Text = Files.Count == 1 ? Files[0].Name : L.T("d.filesSelected", Files.Count);
        };
    }
}

/// <summary>Bir kez gösterilen gizli değer (geçici parola, kurtarma kodu). Ekran kapanınca bellekte tutulmaz; günlüğe yazılmaz.</summary>
public sealed class SecretDialog : Form
{
    public SecretDialog(string message, string label, string secret)
    {
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        Text = "MEDORA"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        ClientSize = new Size(460, 240); Font = Theme.Base; BackColor = Theme.Surface; ForeColor = Theme.Text;
        Controls.Add(new Label { Text = message, Location = new Point(20, 16), Size = new Size(420, 40) });
        Controls.Add(new Label { Text = label, Location = new Point(20, 62), AutoSize = true, Font = Theme.Bold });
        var box = new TextBox { Text = secret, ReadOnly = true, Location = new Point(20, 86), Width = 420, Font = new Font("Consolas", 14f) };
        Controls.Add(box);
        Controls.Add(new Label { Text = L.T("d.secret.once"), Location = new Point(20, 124), Size = new Size(420, 44), ForeColor = Theme.Warning, Tag = "keep" });
        var copy = new FlatButton { Text = L.T("d.copy"), Width = 120, Location = new Point(190, 180) };
        var ok = new FlatButton { Text = L.T("common.ok"), Kind = ButtonKind.Primary, Width = 120, Location = new Point(320, 180) };
        Controls.Add(copy); Controls.Add(ok);
        copy.Click += (_, _) => App.Run(this, () => Clipboard.SetDataObject(secret, true, 5, 100));
        ok.Click += (_, _) => Close();
        FormClosed += (_, _) => box.Clear();
    }
}

/// <summary>Dosya çıktısı: PNG önizlenip yazdırılabilir; diğerleri kaydedilip varsayılan uygulamayla açılabilir.</summary>
public static class FileOut
{
    public static void Offer(IWin32Window owner, string fileName, byte[] data)
    {
        if (fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { using var p = new ImagePreview(fileName, data); p.ShowDialog(owner); return; }
        using var d = new SaveFileDialog { FileName = fileName, Filter = "*" + Path.GetExtension(fileName) + "|*" + Path.GetExtension(fileName) };
        if (d.ShowDialog(owner) != DialogResult.OK) return;
        System.IO.File.WriteAllBytes(d.FileName, data);
        if (App.Confirm(owner, L.T("d.openFile"))) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(d.FileName) { UseShellExecute = true });
    }
}

public sealed class ImagePreview : Form
{
    private readonly Image _img;
    public ImagePreview(string name, byte[] png)
    {
        Text = name; StartPosition = FormStartPosition.CenterParent; Font = Theme.Base; BackColor = Color.White;
        _img = Image.FromStream(new MemoryStream(png));
        ClientSize = new Size(Math.Min(900, _img.Width + 40), Math.Min(700, _img.Height + 100));
        var pic = new PictureBox { Dock = DockStyle.Fill, Image = _img, SizeMode = PictureBoxSizeMode.Zoom };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10) };
        var print = new FlatButton { Text = L.T("common.print"), Kind = ButtonKind.Primary, Width = 120 };
        var save = new FlatButton { Text = L.T("common.download"), Width = 120 };
        bar.Controls.Add(print); bar.Controls.Add(save);
        Controls.Add(pic); Controls.Add(bar);
        save.Click += (_, _) =>
        {
            using var d = new SaveFileDialog { FileName = name, Filter = "PNG|*.png" };
            if (d.ShowDialog(this) == DialogResult.OK) System.IO.File.WriteAllBytes(d.FileName, png);
        };
        print.Click += (_, _) =>
        {
            using var doc = new PrintDocument { DocumentName = name };
            doc.PrintPage += (_, e) => { var b = e.MarginBounds; var s = Math.Min((float)b.Width / _img.Width, (float)b.Height / _img.Height); e.Graphics.DrawImage(_img, b.X, b.Y, _img.Width * s, _img.Height * s); };
            using var pd = new PrintDialog { Document = doc, UseEXDialog = true };
            if (pd.ShowDialog(this) == DialogResult.OK) doc.Print();
        };
    }
    protected override void Dispose(bool disposing) { if (disposing) _img.Dispose(); base.Dispose(disposing); }
}
