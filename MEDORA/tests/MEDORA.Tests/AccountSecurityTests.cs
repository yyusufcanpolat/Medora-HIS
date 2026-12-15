using System.Data;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Tests;

/// <summary>Hesap kurtarma, süreli yetki, yetki talebi, hesap şablonu, logo ve web menü/görsel kuralları.</summary>
[Collection("db")]
public class AccountSecurityTests
{
    private readonly TestEnv E;
    public AccountSecurityTests(TestEnv env) { E = env; }

    [Fact]
    public void Recovery_code_is_single_use_and_requires_authorized_issuer()
    {
        var target = E.Staff("rec1", "NURSE", "Nurse", "SVC-SERV");
        var nurse = E.Nurse;
        Assert.Throws<ForbiddenException>(() => E.S.Auth.IssueRecoveryCode(nurse, target.UserId));
        var admin = E.Admin;
        Assert.Equal("err.selfElevation", Assert.Throws<MedoraException>(() => E.S.Auth.IssueRecoveryCode(admin, admin.UserId)).Key);

        var code = E.S.Auth.IssueRecoveryCode(admin, target.UserId);
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Detail LIKE @p", new { p = "%" + code + "%" }));
        Assert.Equal("err.recovery.invalid", Assert.Throws<MedoraException>(() => E.S.Auth.RecoverWithCode(target.Username, "AAAA-BBBB-CCCC", "Guclu!Parola2026x", "Test", "127.0.0.1")).Key);
        E.S.Auth.RecoverWithCode(target.Username, code, "Guclu!Parola2026x", "Test", "127.0.0.1");
        Assert.True(E.S.Auth.Login(target.Username, "Guclu!Parola2026x", "Staff", "Test", "test", "127.0.0.1").Success);
        // Aynı kod ikinci kez kullanılamaz
        Assert.Equal("err.recovery.invalid", Assert.Throws<MedoraException>(() => E.S.Auth.RecoverWithCode(target.Username, code, "Baska!Parola2026y", "Test", "127.0.0.1")).Key);
        E.SetPassword(target.UserId);
    }

    [Fact]
    public void Temporary_grant_expires_and_cannot_be_self_granted_or_exceed_ceiling()
    {
        var u = E.Staff("tg1", "NURSE", "Nurse", "SVC-SERV");
        Assert.False(u.Has("finance.view"));
        var admin = E.Admin;
        var id = E.S.Accounts.GrantTemporary(admin, u.UserId, "finance.view", DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddHours(1), "Ay sonu kapanış desteği");
        Assert.True(E.S.Auth.LoadContext(u.UserId, Guid.Empty, "Test", "test", "127.0.0.1").Has("finance.view"));
        // Süre bitince erişim otomatik düşer
        E.S.Db.Exec("UPDATE dbo.TemporaryGrants SET EndsAt=DATEADD(second,-1,SYSUTCDATETIME()) WHERE Id=@id", new { id });
        Assert.False(E.S.Auth.LoadContext(u.UserId, Guid.Empty, "Test", "test", "127.0.0.1").Has("finance.view"));
        Assert.Contains(E.S.Accounts.TemporaryGrants(admin, u.UserId).Rows.Cast<DataRow>(), r => (int)r["Id"] == id && (string)r["Status"] == "Expired");
        // İptal
        var id2 = E.S.Accounts.GrantTemporary(admin, u.UserId, "finance.view", DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddHours(1), "Tekrar");
        E.S.Accounts.RevokeTemporary(admin, id2);
        Assert.False(E.S.Auth.LoadContext(u.UserId, Guid.Empty, "Test", "test", "127.0.0.1").Has("finance.view"));
        // Kendine yetki veremez; yetkisi olmayan veremez; tavanı aşamaz
        Assert.Equal("err.selfElevation", Assert.Throws<MedoraException>(() => E.S.Accounts.GrantTemporary(admin, admin.UserId, "finance.view", DateTime.UtcNow, DateTime.UtcNow.AddHours(1), "x")).Key);
        Assert.Throws<ForbiddenException>(() => E.S.Accounts.GrantTemporary(E.Nurse, u.UserId, "finance.view", DateTime.UtcNow, DateTime.UtcNow.AddHours(1), "x"));
        var hn = E.HeadNurse;
        if (hn.Has("nursing.approve") && !hn.Has("finance.view"))
            Assert.Equal("err.ceiling", Assert.Throws<MedoraException>(() => E.S.Accounts.GrantTemporary(hn, u.UserId, "finance.view", DateTime.UtcNow, DateTime.UtcNow.AddHours(1), "x", delegation: true)).Key);
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action=N'RevokeTemporary' AND EntityId=@k", new { k = id2.ToString() }));
    }

    [Fact]
    public void Permission_request_flow_requires_other_approver()
    {
        var u = E.Staff("pr1", "NURSE", "Nurse", "SVC-SERV");
        var rid = E.S.Accounts.RequestPermission(u, "stock.view", "Servis malzeme kontrolü", 3);
        Assert.Throws<ForbiddenException>(() => E.S.Accounts.DecidePermissionRequest(u, rid, true, "kendim"));
        E.S.Accounts.DecidePermissionRequest(E.Admin, rid, true, "Uygun");
        Assert.True(E.S.Auth.LoadContext(u.UserId, Guid.Empty, "Test", "test", "127.0.0.1").Has("stock.view"));
        Assert.Equal("err.state", Assert.Throws<MedoraException>(() => E.S.Accounts.DecidePermissionRequest(E.Admin, rid, false, "tekrar")).Key);
        // Red edilen talep yetki vermez
        var rid2 = E.S.Accounts.RequestPermission(u, "finance.view", "Merak", 1);
        E.S.Accounts.DecidePermissionRequest(E.Admin, rid2, false, "Gerekçe yetersiz");
        Assert.False(E.S.Auth.LoadContext(u.UserId, Guid.Empty, "Test", "test", "127.0.0.1").Has("finance.view"));
        Assert.Equal("Rejected", E.S.Db.Scalar<string>("SELECT Status FROM dbo.PermissionRequests WHERE Id=@rid2", new { rid2 }));
        // Hastalar talep oluşturamaz
        Assert.Throws<ForbiddenException>(() => E.S.Accounts.RequestPermission(new UserContext { UserId = 0, IsPatient = true }, "stock.view", "x", 1));
    }

    [Fact]
    public void Permanent_permissions_can_be_changed_in_bulk_and_inherited_again()
    {
        var u=E.Staff("matrix1","NURSE","Nurse","SVC-SERV"); var admin=E.Admin;
        E.S.Accounts.SetPermanentPermissions(admin,u.UserId,new Dictionary<string,string>{{"finance.view","Allow"},{"dashboard.view","Deny"}});
        var fresh=E.S.Auth.LoadContext(u.UserId,Guid.Empty,"Test","test",null);
        Assert.True(fresh.Has("finance.view")); Assert.False(fresh.Has("dashboard.view"));
        E.S.Accounts.SetPermanentPermissions(admin,u.UserId,new Dictionary<string,string>{{"finance.view","Inherit"},{"dashboard.view","Inherit"}});
        fresh=E.S.Auth.LoadContext(u.UserId,Guid.Empty,"Test","test",null);
        Assert.False(fresh.Has("finance.view")); Assert.True(fresh.Has("dashboard.view"));
        Assert.Equal("err.superAdmin.protect",Assert.Throws<MedoraException>(()=>E.S.Accounts.SetPermanentPermission(admin,admin.UserId,"dashboard.view","Deny")).Key);
    }

    [Fact]
    public void Account_template_recommends_role_by_department()
    {
        Assert.Equal("RADIOLOGIST", E.S.Accounts.Recommend(E.Org("SVC-RAD"), "Doctor").RoleCode);
        Assert.Equal("NURSE", E.S.Accounts.Recommend(E.Org("SVC-SERV"), "Nurse").RoleCode);
        Assert.Equal("IT_SUPPORT", E.S.Accounts.Recommend(E.Org("ADM-BT"), "IT").RoleCode);
        Assert.NotNull(E.S.Accounts.Templates(E.Admin));
    }

    [Fact]
    public void Logo_upload_validates_content_and_permission()
    {
        var admin = E.Admin;
        Assert.Throws<ForbiddenException>(() => E.S.System.UploadLogo(E.Doctor, "logo.png", MakePng()));
        Assert.Equal("err.file.type", Assert.Throws<MedoraException>(() => E.S.System.UploadLogo(admin, "logo.png", System.Text.Encoding.ASCII.GetBytes("bu bir resim degil"))).Key);
        var broken = MakePng(); Array.Resize(ref broken, 40);
        Assert.Equal("err.file.corrupt", Assert.Throws<MedoraException>(() => E.S.System.UploadLogo(admin, "logo.png", broken)).Key);
        var before = E.S.System.Setting("hospital.logoFileId");
        try
        {
            var png = MakePng();
            E.S.System.UploadLogo(admin, "logo.png", png);
            Assert.Equal(png, E.S.System.Logo());
        }
        finally
        {
            E.S.Db.Exec("UPDATE dbo.Settings SET [Value]=@before WHERE [Key]=N'hospital.logoFileId'", new { before });
        }
    }

    [Fact]
    public void Web_menu_protects_core_items_and_rejects_external_urls()
    {
        var web = E.WebAdmin;
        var core = E.S.Web.MenuItems(web).Rows.Cast<DataRow>().First(r => (bool)r["IsCore"]);
        var coreId = (int)core["Id"];
        Assert.Equal("err.coreContent", Assert.Throws<MedoraException>(() => E.S.Web.DeleteMenuItem(web, coreId)).Key);
        Assert.Equal("err.coreContent", Assert.Throws<MedoraException>(() =>
            E.S.Web.SaveMenuItem(web, coreId, null, (string)core["LabelTr"], (string)core["LabelEn"], (string)core["Url"], (int)core["SortOrder"], false)).Key);
        Assert.Throws<ValidationException>(() => E.S.Web.SaveMenuItem(web, null, null, "Dış", "External", "https://ornek.test", 99, true));
        Assert.Throws<ValidationException>(() => E.S.Web.SaveMenuItem(web, null, null, "Dış", "External", "//ornek.test", 99, true));
        var id = E.S.Web.SaveMenuItem(web, null, null, "Test Menü", "Test Menu", "/sayfa/test", 99, true);
        E.S.Web.SaveMenuItem(web, id, null, "Test Menü 2", "Test Menu 2", "/sayfa/test", 98, false);
        Assert.False(E.S.Db.Scalar<bool>("SELECT IsActive FROM dbo.WebMenuItems WHERE Id=@id", new { id }));
        Assert.Throws<ForbiddenException>(() => E.S.Web.DeleteMenuItem(E.Doctor, id));
        E.S.Web.DeleteMenuItem(web, id);
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebMenuItems WHERE Id=@id", new { id }));
    }

    [Fact]
    public void Web_image_upload_requires_license_and_valid_image()
    {
        var web = E.WebAdmin;
        Assert.Throws<ValidationException>(() => E.S.Web.UploadImage(web, "a.png", MakePng(), "Other", "Alt", "Alt", "", "", true));
        Assert.Equal("err.file.type", Assert.Throws<MedoraException>(() => E.S.Web.UploadImage(web, "a.png", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, "Other", "Alt", "Alt", "Test", "MEDORA iç kullanım", true)).Key);
        Assert.Throws<ForbiddenException>(() => E.S.Web.UploadImage(E.Doctor, "a.png", MakePng(), "Other", "Alt", "Alt", "Test", "MEDORA iç kullanım", true));
        var id = E.S.Web.UploadImage(web, "../../test gorsel.png", MakePng(), "Other", "Test görseli", "Test image", "Yazılımla üretildi", "MEDORA iç kullanım", true);
        var name = E.S.Db.Scalar<string>("SELECT FileName FROM dbo.WebImages WHERE Id=@id", new { id });
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain("..", name);
        Assert.NotNull(E.S.Web.PublicImage(name));
    }

    [Fact]
    public void Staff_documents_are_hr_only_and_audited()
    {
        var hr = E.HrSpecialist; var nurse = E.Nurse; var doc = E.Doctor;
        var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");
        Assert.Throws<ForbiddenException>(() => E.S.Hr.UploadDocument(doc, nurse.StaffId!.Value, "Certificate", "Sertifika", "s.pdf", pdf, null));
        Assert.Equal("err.file.type", Assert.Throws<MedoraException>(() => E.S.Hr.UploadDocument(hr, nurse.StaffId!.Value, "Certificate", "Sertifika", "s.exe", new byte[] { 0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0 }, null)).Key);
        var id = E.S.Hr.UploadDocument(hr, nurse.StaffId!.Value, "Certificate", "Test sertifika", "sertifika.pdf", pdf, DateTime.Today.AddYears(1));
        Assert.Equal(pdf, E.S.Hr.DownloadDocument(hr, id).Data);
        Assert.Equal(pdf, E.S.Hr.DownloadDocument(nurse, id).Data);           // kendi belgesi
        Assert.Throws<ForbiddenException>(() => E.S.Hr.DownloadDocument(doc, id)); // başka personelin belgesi
        Assert.Contains(E.S.Hr.Documents(hr, nurse.StaffId!.Value).Rows.Cast<DataRow>(), r => (int)r["Id"] == id);
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action=N'DownloadStaffDoc' AND EntityId=@k", new { k = id.ToString() }) >= 2);
        // Dosya diskte şifreli: düz PDF imzası görünmez
        var fid = E.S.Db.Scalar<Guid>("SELECT FileId FROM dbo.StaffDocuments WHERE Id=@id", new { id });
        Assert.True(E.S.Db.Scalar<bool>("SELECT IsEncrypted FROM dbo.StoredFiles WHERE Id=@fid", new { fid }));
    }

    private static byte[] MakePng()
    {
        var img = new Png.Image { Width = 8, Height = 8, Channels = 3, Pixels = new byte[8 * 8 * 3] };
        for (int i = 0; i < img.Pixels.Length; i += 3) { img.Pixels[i] = 8; img.Pixels[i + 1] = 127; img.Pixels[i + 2] = 115; }
        return Png.Encode(img);
    }
}
