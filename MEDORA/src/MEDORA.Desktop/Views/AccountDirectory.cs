using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

internal sealed class AccountDirectory : UserControl
{
    private readonly ViewDef _view;
    private readonly Func<int?> _org;
    private readonly Action<int,DataRow> _open;
    private readonly DataGridView _grid=new(){Dock=DockStyle.Fill};
    private readonly TextBox _search=new(){Width=220};
    private readonly ComboBox _role=new(){Width=220,Font=Theme.Base,DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=300,MaxDropDownItems=12};
    private readonly ComboBox _status=new(){Width=145,Font=Theme.Base,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly Label _count=new(){AutoSize=true,Tag="muted",Margin=new Padding(8,10,0,0)};
    private readonly FlatButton _prev=new(){Width=95};
    private readonly FlatButton _next=new(){Width=95};
    private readonly FlatButton _profile=new(){Kind=ButtonKind.Primary};
    private readonly System.Windows.Forms.Timer _debounce=new(){Interval=350};
    private int _page=1,_total;
    private int PageSize=25;
    private DataTable _data;
    private bool _ready;
    internal event Action AccountsChanged;
    private static string T(string tr,string en)=>L.Pick(tr,en);
    public AccountDirectory(ViewDef v,Func<int?> org,Action<int,DataRow> open)
    {
        _view=v;_org=org;_open=open;Dock=DockStyle.Fill;Tag="bg";
        var card=ViewKit.Card("d.acc.users","users");
        var tools=new FlowLayoutPanel{Dock=DockStyle.Top,Height=46,WrapContents=true,AutoScroll=false,Tag="surface",Padding=new Padding(0,2,0,0)};
        _search.PlaceholderText=T("Ad, kullanıcı adı, sicil, e-posta…","Name, username, ID, email…");
        _role.DataSource=new[]{new KeyValuePair<string,string>("",T("Tüm roller","All roles"))}.Concat(Catalog.Roles.Where(r=>!r.IsPatient).Select(r=>new KeyValuePair<string,string>(r.Code,L.Pick(r.NameTr,r.NameEn)))).ToList();_role.DisplayMember="Value";_role.ValueMember="Key";
        _status.DataSource=new[]{new KeyValuePair<string,string>("",T("Tüm durumlar","All statuses"))}.Concat(new[]{"Active","Inactive","Locked","Expired"}.Select(s=>new KeyValuePair<string,string>(s,App.ChoiceText(s)))).ToList();_status.DisplayMember="Value";_status.ValueMember="Key";
        foreach(Control c in new Control[]{_search,_role,_status}){c.Margin=new Padding(3,8,5,4);tools.Controls.Add(c);}
        tools.Controls.Add(Button(L.T("common.refresh"),RefreshData));
        var actions=new FlowLayoutPanel{Dock=DockStyle.Top,Height=46,WrapContents=true,AutoScroll=false,Tag="surface"};
        if(App.User.Has("accounts.create"))actions.Controls.Add(Button(T("Yeni personel hesabı","New staff account"),()=>NewItem(),ButtonKind.Primary));
        if(App.User.Has("accounts.create")) {
            actions.Controls.Add(Button(T("İK personeline hesap aç","Create account for HR staff"),()=>NewByCode("createExistingAccount")));
            actions.Controls.Add(Button(T("Hekim asistanı oluştur","Create physician assistant"),()=>NewByCode("createDoctorAssistant")));
        }
        _profile.Text=T("Profili aç","Open profile");_profile.FitWidth();_profile.Enabled=false;_profile.Click+=(_,_)=>Open();actions.Controls.Add(_profile);
        if(App.User.Has("accounts.export"))actions.Controls.Add(Button(T("Sayfayı Excel'e aktar","Export page to Excel"),Export));
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,WrapContents=false,Tag="surface"};
        _prev.Text=T("Önceki","Previous");_next.Text=T("Sonraki","Next");_prev.Click+=(_,_)=>{if(_page>1){_page--;RefreshData();}};_next.Click+=(_,_)=>{if(_page*PageSize<_total){_page++;RefreshData();}};footer.Controls.Add(_prev);footer.Controls.Add(_next);
        var size=new ComboBox{Width=75,Font=Theme.Base,DropDownStyle=ComboBoxStyle.DropDownList,Margin=new Padding(3,8,4,0)};size.Items.AddRange(new object[]{25,50});size.SelectedItem=25;
        footer.Controls.Add(new Label{Text=T("Sayfa başına","Rows per page"),AutoSize=true,Margin=new Padding(5,10,3,0)});footer.Controls.Add(size);footer.Controls.Add(_count);
        size.SelectedIndexChanged+=(_,_)=>{if(size.SelectedItem is int n){PageSize=n;ResetPage();}};
        Grid.Style(_grid);_grid.SelectionChanged+=(_,_)=>_profile.Enabled=Current!=null;_grid.CellDoubleClick+=(_,e)=>{if(e.RowIndex>=0)Open();};_grid.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){Open();e.Handled=true;}};
        card.Controls.Add(_grid);card.Controls.Add(footer);card.Controls.Add(actions);card.Controls.Add(tools);Controls.Add(card);
        _debounce.Tick+=(_,_)=>{_debounce.Stop();ResetPage();};_search.TextChanged+=(_,_)=>{if(_ready){_debounce.Stop();_debounce.Start();}};
        _search.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){_debounce.Stop();ResetPage();e.SuppressKeyPress=true;}};_role.SelectedIndexChanged+=(_,_)=>{if(_ready)ResetPage();};_status.SelectedIndexChanged+=(_,_)=>{if(_ready)ResetPage();};
        Load+=(_,_)=>{_ready=true;RefreshData();};Theme.ApplyTo(this);
    }
    private FlatButton Button(string text,Action click,ButtonKind kind=ButtonKind.Secondary){var b=new FlatButton{Text=text,Kind=kind,Margin=new Padding(3)};b.FitWidth();b.Click+=(_,_)=>click();return b;}
    private DataRow Current=>_grid.CurrentRow?.DataBoundItem is DataRowView rv?rv.Row:null;
    private void Open(){if(Current is DataRow r)_open((int)r["Id"],r);}
    public void ResetPage(){_page=1;RefreshData();}
    public void RefreshData()
    {
        if(!_ready)return;
        var selection=Current?["Id"];
        string Value(ComboBox cb)=>cb.SelectedValue as string is {Length:>0} s?s:null;
        var t=App.Run(FindForm(),()=>App.S.Accounts.ListUsers(App.User,_search.Text,_org(),Value(_role),Value(_status),"Staff",_page,PageSize),null);if(t==null)return;
        if(t.Rows.Count==0&&_page>1){_page=1;RefreshData();return;}
        _data=t;_total=t.Rows.Count==0?0:Convert.ToInt32(t.Rows[0]["TotalCount"]);
        GridBinder.Bind(_grid,t,new[]{"RoleCode","PatientNo","TitleTr","TitleEn","SicilNo","IsSuperAdmin","MustChangePassword","ExpiresAt","LastLoginAt"});
        ListPager.FixedOrder(_grid);
        foreach(DataGridViewColumn c in _grid.Columns){if(!c.Visible)continue;c.MinimumWidth=85;c.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;c.FillWeight=c.Name is "FullName" or "Email"?150:c.Name=="Status"?65:105;}
        if(selection!=null)foreach(DataGridViewRow r in _grid.Rows)if(r.DataBoundItem is DataRowView rv&&Equals(rv.Row["Id"],selection)){_grid.CurrentCell=r.Cells.Cast<DataGridViewCell>().First(c=>c.Visible);break;}
        _count.Text=T("Toplam ","Total ")+L.Num(_total)+"   ·   "+T("Sayfa ","Page ")+_page+" / "+Math.Max(1,(_total+PageSize-1)/PageSize);_prev.Enabled=_page>1;_next.Enabled=_page*PageSize<_total;_profile.Enabled=Current!=null;
    }
    public bool NewItem()=>NewByCode("createAccount");
    internal bool NewByCode(string code){var a=_view.Actions.FirstOrDefault(x=>x.Code==code&&App.User.Has(x.Permission));if(a==null)return false;if(ActionDialog.Execute(this,a,null)==null)return false;_search.Clear();_role.SelectedIndex=0;_status.SelectedIndex=0;ResetPage();AccountsChanged?.Invoke();return true;}
    private void Export(){if(_data==null||!App.User.Has("accounts.export"))return;var t=_data.Copy();foreach(DataGridViewColumn c in _grid.Columns)if(!c.Visible&&t.Columns.Contains(c.DataPropertyName))t.Columns.Remove(c.DataPropertyName);foreach(DataColumn c in t.Columns)if(L.Has("col."+c.ColumnName))c.Caption=L.T("col."+c.ColumnName);var b=App.Run(FindForm(),()=>ReportService.ToXlsx(t,L.T("d.acc.users"),App.User.DisplayName),null);if(b==null)return;App.S.Audit.Write(App.User,"ExportGrid","accounts",null,"Success",t.Rows.Count.ToString());FileOut.Offer(this,"MEDORA_Accounts.xlsx",b);}
    protected override void Dispose(bool disposing){if(disposing)_debounce.Dispose();base.Dispose(disposing);}
}
