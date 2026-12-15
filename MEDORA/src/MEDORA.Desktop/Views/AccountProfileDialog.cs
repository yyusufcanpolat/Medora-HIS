using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Data.Workspace;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop.Views;

// User details are fetched by ID, not by the selected directory row.
public sealed class AccountProfileDialog : Form
{
    private readonly int _id;
    private readonly bool _protected;
    private readonly DataRow _row;
    private readonly IDictionary<string, object> _d;
    private readonly TabControl _tabs = new PillTabs { Dock = DockStyle.Fill };
    private readonly Dictionary<TabPage, Action> _loaders = new();
    private readonly HashSet<TabPage> _loaded = new();
    private bool _groupsDirty;
    private TabPage _accessPage;
    public bool Changed { get; private set; }
    private static string T(string tr,string en) => L.Pick(tr,en);

    public AccountProfileDialog(int userId, DataRow ignored)
    {
        AutoScaleMode = AutoScaleMode.None;
        Shown += (_, _) => MEDORA.Desktop.Ui.ResponsiveLayout.FitDialog(this);
        _id=userId; Text=L.T("d.acc.profile"); StartPosition=FormStartPosition.CenterParent;
        MinimizeBox=false; MaximizeBox=true; ClientSize=new Size(1060,690); MinimumSize=new Size(820,540);
        Font=Theme.Base; BackColor=Theme.Background; ForeColor=Theme.Text; Padding=new Padding(14);
        var u=App.Run<object>(this,()=>App.S.Accounts.GetUser(App.User,userId),null);
        if(u==null){Shown+=(_,_)=>Close();return;}
        _d=(IDictionary<string,object>)u;
        _protected=(bool)_d["IsSuperAdmin"] || userId==App.User.UserId;
        var table=new DataTable(); foreach(var field in _d) table.Columns.Add(field.Key,field.Value?.GetType()??typeof(object));
        _row=table.NewRow(); foreach(var field in _d) _row[field.Key]=field.Value??DBNull.Value; table.Rows.Add(_row);
        var name=$"{_d["AcademicTitle"]} {_d["FirstName"]} {_d["LastName"]}".Trim();
        var header=new Panel{Dock=DockStyle.Top,Height=112,Tag="surface",Padding=new Padding(20,12,20,8)};
        var status=!(bool)_d["IsActive"]?"Inactive":_d["LockoutUntil"] is DateTime lu&&lu>DateTime.UtcNow?"Locked":_d["ExpiresAt"] is DateTime ex&&ex<DateTime.UtcNow?"Expired":"Active";
        var statusText=App.ChoiceText(status)+((bool)_d["IsSuperAdmin"]?"   •   "+L.T("d.acc.superAdmin"):"")+((bool)_d["MustChangePassword"]?"   •   "+L.T("d.acc.mustChange"):"");
        header.Controls.Add(new Label{Text=statusText,Dock=DockStyle.Top,Height=25,Font=Theme.Bold,ForeColor=Theme.StatusColor(status),Tag="keep"});
        header.Controls.Add(new Label{Text=$"{_d["Username"]}   ·   {L.Pick(_d["RoleTr"] as string,_d["RoleEn"] as string)}   ·   {L.Pick(_d["OrgTr"] as string,_d["OrgEn"] as string)}",Dock=DockStyle.Top,Height=28,Tag="muted",AutoEllipsis=true});
        header.Controls.Add(new Label{Text=name,Dock=DockStyle.Top,Height=34,Font=Theme.Title,AutoEllipsis=true});
        AddPage(T("Genel bilgiler","Overview"),Overview);
        AddPage(T("Erişim ve yetkiler","Access & permissions"),Access);_accessPage=_tabs.TabPages[1];
        AddPage(T("Grup üyelikleri","Group membership"),Groups);
        AddPage(T("Süreli yetkiler","Temporary access"),Temporary);
        AddPage(T("Oturumlar","Sessions"),Sessions);
        AddPage(T("Hesap geçmişi","Account history"),History);
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(5),Tag="bg"};
        var close=Button(L.T("common.close"),()=>Close(),ButtonKind.Secondary); footer.Controls.Add(close); CancelButton=close;
        Controls.Add(_tabs);Controls.Add(footer);Controls.Add(header);
        _tabs.SelectedIndexChanged+=(_,_)=>LoadPage(); Shown+=(_,_)=>LoadPage(); FormClosing+=(_,e)=>{if(_groupsDirty&&!App.Confirm(this,T("Kaydedilmemiş grup üyelikleri atılsın mı?","Discard unsaved group membership changes?")))e.Cancel=true;}; Theme.ApplyTo(this);
    }
    private FlatButton Button(string text,Action click,ButtonKind kind=ButtonKind.Secondary)
    {
        var b=new FlatButton{Text=text,Kind=kind,Margin=new Padding(4)};b.FitWidth();b.Click+=(_,_)=>click();return b;
    }
    private void AddPage(string title,Action<TabPage> load)
    {
        var p=new TabPage(title){Padding=new Padding(12),Tag="bg"};_tabs.TabPages.Add(p);_loaders[p]=()=>load(p);
    }
    private void LoadPage()
    {
        var p=_tabs.SelectedTab;if(p==null||_loaded.Contains(p))return;
        _loaded.Add(p);_loaders[p]();Theme.ApplyTo(p);
    }
    private static FlowLayoutPanel Bar()=>new(){Dock=DockStyle.Top,Height=50,WrapContents=false,AutoScroll=true,Tag="bg"};
    private static Label Hint(string text)=>new(){Text=text,Dock=DockStyle.Top,Height=38,Tag="muted",Padding=new Padding(4,4,4,0)};
    private void Copy(string key)
    {
        var text=ViewKit.S(_d[key]);if(text.Length==0)return;
        if(App.Run(this,()=>Clipboard.SetText(text)))Toast.Show(this,T("Panoya kopyalandı.","Copied to clipboard."));
    }
    private void Overview(TabPage p)
    {
        var split=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Tag="bg"};
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,56));split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,44));
        var card=ViewKit.Card("d.acc.identity","user"); var inner=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Tag="surface"};
        inner.Controls.Add(ViewKit.InfoTable(new[]{("col.Username",ViewKit.S(_d["Username"])),("col.Email",ViewKit.S(_d["Email"])),("col.SicilNo",ViewKit.S(_d["SicilNo"])),("col.Phone",ViewKit.S(_d["Phone"])),("col.CreatedAt",ViewKit.When(_d["CreatedAt"])),("col.LastLoginAt",ViewKit.When(_d["LastLoginAt"])),("col.ExpiresAt",ViewKit.Day(_d["ExpiresAt"]))}));
        var copy=Bar();copy.Controls.Add(Button(T("Kullanıcı adını kopyala","Copy username"),()=>Copy("Username")));copy.Controls.Add(Button(T("E-postayı kopyala","Copy email"),()=>Copy("Email")));card.Controls.Add(inner);card.Controls.Add(copy);
        var ops=ViewKit.Card(null,null);var list=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Tag="surface"};
        list.Controls.Add(new Label{Text=T("Hesap işlemleri","Account actions"),AutoSize=true,Font=Theme.H2,Margin=new Padding(4,6,4,10)});
        if(_protected)list.Controls.Add(new Label{Text=T("Korumalı hesap · yönetim işlemleri sınırlı.","Protected account · management actions limited."),AutoSize=true,Tag="muted"});
        foreach(var a in WorkspaceCatalog.All.First(v=>v.Code=="accounts").Actions.Where(a=>a.Selection==Selection.Single && a.Code is not ("permanentGrant" or "tempGrant") && App.User.Has(a.Permission)))
        {
            if(a.Code=="activate" && (bool)_d["IsActive"] || a.Code=="deactivate" && !(bool)_d["IsActive"] || a.Code=="unlock" && !(_d["LockoutUntil"] is DateTime until && until>DateTime.UtcNow))continue;
            if(_protected && a.Code!="unlock")continue;
            if((bool)_d["IsSuperAdmin"]&&!App.User.IsSuperAdmin)continue;
            var act=a;var b=Button(L.T(a.LabelKey),()=>RunAction(act),a.Style==ActionStyle.Danger?ButtonKind.Danger:ButtonKind.Secondary);b.Width=270;list.Controls.Add(b);
        }
        ops.Controls.Add(list);split.Controls.Add(card,0,0);split.Controls.Add(ops,1,0);p.Controls.Add(split);
    }
    private void RunAction(ActionDef action)
    {
        if(ActionDialog.Execute(this,action,_row)!=null){Changed=true;Close();}
    }
    private void Access(TabPage p)
    {
        var bar=Bar();bar.Controls.Add(Button(L.T("d.acc.permissionMatrix"),()=>{using var dlg=new PermissionMatrixDialog(_id,(bool)_d["IsSuperAdmin"]);if(dlg.ShowDialog(this)==DialogResult.OK){Changed=true;Reload(p,Access);}},ButtonKind.Primary));
        var t=App.Run(this,()=>App.S.Accounts.EffectivePermissions(App.User,_id),null);
        if(t!=null){t.Columns.Add("ModuleName",typeof(string));t.Columns.Add("ActionName",typeof(string));foreach(DataRow r in t.Rows){r["ModuleName"]=L.T("mod."+r["ModuleCode"]);r["ActionName"]=L.Pick(MEDORA.Core.Security.Actions.Tr((string)r["ActionCode"]),MEDORA.Core.Security.Actions.En((string)r["ActionCode"]));r["Source"]=((string)r["Source"]) switch{"Rol"=>T("Rol","Role"),"Grup"=>T("Grup","Group"),"Geçici"=>T("Geçici","Temporary"),"Kalıcı"=>T("Kalıcı","Permanent"),"Birim"=>T("Birim","Unit"),_=>(string)r["Source"]};}t.Columns["ModuleName"].SetOrdinal(0);t.Columns["ActionName"].SetOrdinal(1);AddGrid(p,t,new[]{"ModuleCode","ActionCode","Code"});}
        p.Controls.Add(Hint(T("Etkin erişimler ve kaynakları. Kalıcı kararlar için yetki matrisini açın.","Effective access and its sources. Open the matrix to manage permanent decisions.")));p.Controls.Add(bar);
    }
    private void Groups(TabPage p)
    {
        var all=App.Run(this,()=>App.S.Accounts.Groups(App.User),null);var mine=App.Run(this,()=>App.S.Accounts.UserGroups(App.User,_id),null);if(all==null||mine==null)return;
        var initial=mine.AsEnumerable().Select(r=>(int)r["Id"]).ToHashSet();
        var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false,BorderStyle=BorderStyle.None,Font=Theme.Base};
        foreach(DataRow g in all.Rows)if((bool)g["IsActive"]||initial.Contains((int)g["Id"]))list.Items.Add(new GroupItem((int)g["Id"],(string)g["Name"],(string)g["MailAddress"],(bool)g["IsActive"]),initial.Contains((int)g["Id"]));
        var canEdit=App.User.Has("accounts.edit")&&!_protected;var bar=Bar();
        var save=Button(T("Üyelikleri kaydet","Save membership"),()=>{
            var selected=list.CheckedItems.Cast<GroupItem>().Select(g=>g.Id).ToHashSet();
            var changes=selected.Except(initial).ToDictionary(x=>x,x=>true);foreach(var x in initial.Except(selected))changes[x]=false;
            if(changes.Count==0){_groupsDirty=false;return;}if(!App.Confirm(this,T("Grup üyelikleri güncellensin ve mevcut oturumlar kapatılsın mı?","Update memberships and close existing sessions?")))return;
            if(App.Run(this,()=>App.S.Accounts.SetGroupMemberships(App.User,_id,changes))){Changed=true;_groupsDirty=false;App.MarkChanged();if(_accessPage!=null&&_loaded.Contains(_accessPage)){foreach(Control c in _accessPage.Controls.Cast<Control>().ToArray())c.Dispose();_loaded.Remove(_accessPage);}Reload(p,Groups);}
        },ButtonKind.Primary);save.Enabled=false;bar.Controls.Add(save);
        list.ItemCheck+=(_,e)=>{if(!canEdit||(!((GroupItem)list.Items[e.Index]).Active&&e.NewValue==CheckState.Checked)){e.NewValue=e.CurrentValue;return;}save.Enabled=true;_groupsDirty=true;};
        p.Controls.Add(list);p.Controls.Add(Hint(T("Güvenlik grupları yereldir. E-posta adresleri rehber bilgisidir; gerçek posta dağıtımı yapılmaz. Değişiklikler kaydedilene kadar uygulanmaz.","Groups are local. Mail addresses are directory labels, not real distribution lists. Changes apply only after saving.")));p.Controls.Add(bar);
    }
    private void Temporary(TabPage p)
    {
        var t=App.Run(this,()=>App.S.Accounts.TemporaryGrants(App.User,_id),null);var g=t==null?null:AddGrid(p,t,new[]{"Username","UserId"});
        var bar=Bar();var act=WorkspaceCatalog.All.First(v=>v.Code=="accounts").Actions.First(a=>a.Code=="tempGrant");if(!_protected&&App.User.Has(act.Permission)){
            bar.Controls.Add(Button(T("Süreli yetki ver","Grant temporary access"),()=>RunAction(act),ButtonKind.Primary));
            if(g!=null){var revoke=Button(T("Seçili yetkiyi kaldır","Revoke selected access"),()=>{if(g.CurrentRow?.DataBoundItem is DataRowView rv&&App.Confirm(this,T("Seçili süreli yetki kaldırılsın mı?","Revoke selected temporary access?"))&&App.Run(this,()=>App.S.Accounts.RevokeTemporary(App.User,(int)rv.Row["Id"]))){Changed=true;App.MarkChanged();if(_accessPage!=null&&_loaded.Contains(_accessPage)){foreach(Control c in _accessPage.Controls.Cast<Control>().ToArray())c.Dispose();_loaded.Remove(_accessPage);}Reload(p,Temporary);}},ButtonKind.Danger);
            void Selection(){revoke.Enabled=g.CurrentRow?.DataBoundItem is DataRowView r&&r.Row["Status"] is string st&&(st is "Active" or "Pending");}g.SelectionChanged+=(_,_)=>Selection();Selection();bar.Controls.Add(revoke);}
        }p.Controls.Add(bar);
    }
    private void Sessions(TabPage p)
    {
        var t=App.Run(this,()=>App.S.Accounts.Sessions(App.User,_id,100),null);if(t!=null)AddGrid(p,t,new[]{"UserAgent"});
        var bar=Bar();if(!_protected&&App.User.Has("accounts.approve"))bar.Controls.Add(Button(T("Tüm oturumları sonlandır","End all sessions"),()=>{if(App.Confirm(this,T("Bu kullanıcının açık oturumları kapatılsın mı?","Close this user's active sessions?"))&&App.Run(this,()=>App.S.Accounts.EndUserSessions(App.User,_id))){Changed=true;App.MarkChanged();Reload(p,Sessions);}},ButtonKind.Danger));p.Controls.Add(bar);
    }
    private void History(TabPage p)
    {
        var t=App.Run(this,()=>App.S.Accounts.AccountHistory(App.User,_id),null);if(t!=null)AddGrid(p,t,Array.Empty<string>());
        p.Controls.Add(Hint(T("Bu hesap üzerinde yapılan son 200 yönetim işlemi.","Last 200 administrative actions on this account.")));
    }
    private void Reload(TabPage p,Action<TabPage> load){foreach(Control c in p.Controls.Cast<Control>().ToArray())c.Dispose();load(p);Theme.ApplyTo(p);}
    private static DataGridView AddGrid(TabPage p,DataTable t,string[] hide){var g=new DataGridView{Dock=DockStyle.Fill};Grid.Style(g);p.Controls.Add(g);ListPager.BindSnapshot(g,t,hide);foreach(DataGridViewColumn c in g.Columns)if(c.Visible)c.MinimumWidth=90;return g;}
    private sealed record GroupItem(int Id,string Name,string Mail,bool Active){public override string ToString()=>$"{Name}   ·   {Mail}"+(Active?"":"   ·   "+L.Pick("Pasif","Inactive"));}
}
