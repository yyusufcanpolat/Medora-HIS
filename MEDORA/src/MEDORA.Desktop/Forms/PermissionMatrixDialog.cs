using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Forms;

/// <summary>Searchable, staged access decisions. Filtering never discards hidden edits.</summary>
public sealed class PermissionMatrixDialog : Form
{
    private readonly DataGridView _grid=new(){Dock=DockStyle.Fill,AutoGenerateColumns=false};
    private readonly Dictionary<string,string> _original=new();
    private readonly ComboBox _modules=new(){Width=230,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly ComboBox _filter=new(){Width=150,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly TextBox _search=new(){Width=220};
    private readonly Label _count=new(){Dock=DockStyle.Bottom,Height=30,Tag="muted",Padding=new Padding(8,4,0,0)};
    private readonly int _userId;
    private readonly bool _editable;
    private readonly FlatButton _save;
    private bool _updating;
    private static string T(string tr,string en)=>L.Pick(tr,en);
    public PermissionMatrixDialog(int userId,bool isSuperAdmin)
    {
        AutoScaleMode = AutoScaleMode.None;
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _userId=userId;_editable=App.User.IsSuperAdmin&&App.User.Has("accounts.approve")&&!isSuperAdmin&&userId!=App.User.UserId;
        Text=L.T("d.acc.permissionMatrix");StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(1060,690);MinimumSize=new Size(780,510);Font=Theme.Base;BackColor=Theme.Background;Padding=new Padding(14);
        var hint=new Label{Dock=DockStyle.Top,Height=58,Padding=new Padding(8,6,8,0),Text=L.T(isSuperAdmin?"d.acc.matrixSuper":_editable?"d.acc.matrixHint":"d.acc.matrixReadOnly"),Tag="muted"};
        var header=new Label{Text=T("Kullanıcıya özel erişim politikası","User-specific access policy"),Dock=DockStyle.Top,Height=38,Font=Theme.Title};
        var tools=new FlowLayoutPanel{Dock=DockStyle.Top,Height=76,WrapContents=true,AutoScroll=true,Tag="bg"};
        _search.PlaceholderText=T("Modül veya işlem ara…","Search module or action…");
        _modules.DataSource=new[]{new KeyValuePair<string,string>("",T("Tüm modüller","All modules"))}.Concat(Catalog.Modules.Select(m=>new KeyValuePair<string,string>(m.Code,L.Pick(m.NameTr,m.NameEn)))).ToList();_modules.DisplayMember="Value";_modules.ValueMember="Key";
        _filter.DataSource=new[]{T("Tüm yetkiler","All permissions"),T("Etkin olanlar","Effective"),T("Özel kararlar","Overrides"),T("Değiştirilenler","Modified")};
        foreach(Control c in new Control[]{_search,_modules,_filter}){c.Margin=new Padding(4,8,4,4);tools.Controls.Add(c);}
        var reset=new FlatButton{Text=T("Görünenleri devral","Inherit visible"),Kind=ButtonKind.Secondary,Enabled=_editable};reset.FitWidth();reset.Click+=(_,_)=>{
            if(!App.Confirm(this,T("Yalnız görünen satırların özel kararları devralmaya döndürülsün mü?","Reset only visible decisions to inherited access?")))return;
            _grid.EndEdit();_updating=true;try{foreach(DataGridViewRow row in _grid.Rows)if(row.Visible)SetMode(row,"Inherit");}finally{_updating=false;}ApplyFilter();
        };tools.Controls.Add(reset);
        Grid.Style(_grid);
        void TextColumn(string name,string text,int width,bool fill=false)=>_grid.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=text,Width=width,MinimumWidth=70,ReadOnly=true,AutoSizeMode=fill?DataGridViewAutoSizeColumnMode.Fill:DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});
        TextColumn("module",L.T("d.acc.matrixModule"),210,true);TextColumn("action",L.T("d.acc.matrixAction"),170,true);TextColumn("effective",L.T("d.acc.matrixEffective"),90);
        foreach(var mode in new[]{"Inherit","Allow","Deny"})_grid.Columns.Add(new DataGridViewCheckBoxColumn{Name=mode,HeaderText=L.T("d.acc.matrix"+mode),Width=90,ReadOnly=!_editable,SortMode=DataGridViewColumnSortMode.NotSortable,AutoSizeMode=DataGridViewAutoSizeColumnMode.None});
        var effective=App.Run(this,()=>App.S.Accounts.EffectivePermissions(App.User,userId),null);var overrides=App.Run(this,()=>App.S.Accounts.PermissionOverrides(App.User,userId),null);var loaded=effective!=null&&overrides!=null;
        if(loaded)
        {
            var codes=effective.AsEnumerable().Select(r=>(string)r["Code"]).ToHashSet();var modes=overrides.AsEnumerable().ToDictionary(r=>(string)r["PermissionCode"],r=>(bool)r["Allowed"]?"Allow":"Deny");
            foreach(var m in Catalog.Modules)foreach(var action in m.Actions){var code=m.Code+"."+action;var mode=modes.GetValueOrDefault(code,"Inherit");_original[code]=mode;var i=_grid.Rows.Add(L.Pick(m.NameTr,m.NameEn),L.Pick(Actions.Tr(action),Actions.En(action)),L.T(isSuperAdmin||codes.Contains(code)?"d.acc.matrixYes":"d.acc.matrixNo"),mode=="Inherit",mode=="Allow",mode=="Deny");_grid.Rows[i].Tag=code;_grid.Rows[i].Cells["effective"].Style.ForeColor=isSuperAdmin||codes.Contains(code)?Theme.Success:Theme.Muted;}
        }
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(4),Tag="bg"};
        _save=new FlatButton{Text=L.T("d.acc.matrixSave"),Kind=ButtonKind.Primary,Width=168,Enabled=false};var close=new FlatButton{Text=L.T("common.close"),Width=110};close.Click+=(_,_)=>Close();CancelButton=close;_save.Click+=(_,_)=>SaveChanges();footer.Controls.Add(_save);footer.Controls.Add(close);
        Controls.Add(_grid);Controls.Add(_count);Controls.Add(footer);Controls.Add(tools);Controls.Add(hint);Controls.Add(header);Theme.ApplyTo(this);
        _grid.ReadOnly=!_editable||!loaded;_grid.SelectionMode=DataGridViewSelectionMode.CellSelect;
        _grid.CurrentCellDirtyStateChanged+=(_,_)=>{if(_grid.IsCurrentCellDirty)_grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        _grid.CellValueChanged+=(_,e)=>{
            if(_updating||!_editable||e.RowIndex<0||e.ColumnIndex<3)return;
            _updating=true;try{SetMode(_grid.Rows[e.RowIndex],_grid.Columns[e.ColumnIndex].Name);}finally{_updating=false;}UpdateCount();
        };
        _search.TextChanged+=(_,_)=>ApplyFilter();_modules.SelectedIndexChanged+=(_,_)=>ApplyFilter();_filter.SelectedIndexChanged+=(_,_)=>ApplyFilter();
        FormClosing+=(_,e)=>{if(DialogResult!=DialogResult.OK&&_editable&&Changes().Count>0&&!App.Confirm(this,T("Kaydedilmemiş yetki kararları atılsın mı?","Discard unsaved access decisions?")))e.Cancel=true;};
        UpdateCount();
    }
    private static string Mode(DataGridViewRow r)=>Equals(r.Cells["Allow"].Value,true)?"Allow":Equals(r.Cells["Deny"].Value,true)?"Deny":"Inherit";
    private static void SetMode(DataGridViewRow row,string mode){foreach(var k in new[]{"Inherit","Allow","Deny"})row.Cells[k].Value=k==mode;}
    private Dictionary<string,string> Changes(){var changes=new Dictionary<string,string>();foreach(DataGridViewRow r in _grid.Rows)if(r.Tag is string code&&_original[code]!=Mode(r))changes[code]=Mode(r);return changes;}
    private void UpdateCount(){var n=Changes().Count;_count.Text=T("Görünen yetki: ","Visible permissions: ")+_grid.Rows.Cast<DataGridViewRow>().Count(r=>r.Visible)+"   ·   "+T("Kaydedilmemiş değişiklik: ","Unsaved changes: ")+n;_save.Enabled=_editable&&n>0;foreach(DataGridViewRow r in _grid.Rows)if(r.Tag is string code)r.DefaultCellStyle.BackColor=_original[code]!=Mode(r)?Theme.AccentSoft:Color.Empty;}
    private void ApplyFilter(){_grid.EndEdit();_grid.CurrentCell=null;var query=_search.Text.Trim();var module=_modules.SelectedValue as string;foreach(DataGridViewRow r in _grid.Rows){if(r.Tag is not string code)continue;var name=$"{r.Cells[0].Value} {r.Cells[1].Value}";r.Visible=(string.IsNullOrEmpty(module)||code.StartsWith(module+"."))&&(query.Length==0||name.Contains(query,StringComparison.CurrentCultureIgnoreCase)||code.Contains(query,StringComparison.OrdinalIgnoreCase))&&(_filter.SelectedIndex switch{1=>Equals(r.Cells["effective"].Value,L.T("d.acc.matrixYes")),2=>Mode(r)!="Inherit",3=>_original[code]!=Mode(r),_=>true});}UpdateCount();}
    private void SaveChanges(){_grid.EndEdit();var changes=Changes();if(changes.Count==0)return;if(!App.Confirm(this,L.T("d.acc.matrixConfirm",changes.Count)))return;if(App.Run(this,()=>App.S.Accounts.SetPermanentPermissions(App.User,_userId,changes))){App.MarkChanged();DialogResult=DialogResult.OK;Close();}}
}
