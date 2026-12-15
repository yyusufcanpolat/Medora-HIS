using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Setup;

/// <summary>Yalnız eğitim veritabanında eksik hekim asistanlarını bir kez oluşturur.</summary>
public static class TrainingAssistants
{
    public static IReadOnlyList<SeedCredential> Ensure(MedoraConfig cfg, bool classroom = false)
    {
        var db = new Db(cfg);
        if (db.Scalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1") != "Training") return Array.Empty<SeedCredential>();
        var doctors = db.Query<(int Id, int OrgUnitId, int? SpecialtyId)>(@"SELECT d.Id,d.OrgUnitId,d.SpecialtyId FROM dbo.Staff d JOIN dbo.Users u ON u.StaffId=d.Id AND u.IsActive=1 WHERE d.StaffType=N'Doctor' AND d.Status=N'Active' AND NOT EXISTS (SELECT 1 FROM dbo.DoctorAssistants x WHERE x.DoctorId=d.Id) ORDER BY d.Id").ToArray();
        var first = new[] { "Elif", "Zeynep", "Ece", "Defne", "Selin", "Aslı", "Merve", "Deniz", "Eren", "Emre", "Buse", "Derya", "İrem", "Ayşe", "Can", "Ceren" };
        var last = new[] { "Aydın", "Kaya", "Demir", "Öztürk", "Yılmaz", "Aksoy", "Koç", "Ergin", "Çelik", "Güneş", "Arslan", "Kurt", "Özer", "Yıldız", "Kılıç", "Tekin", "Acar" };
        var passwords = doctors.Select(d => classroom ? ClassroomCredentials.Assistant(d.Id) : PasswordGenerator.Temporary(14)).ToArray();
        var hashes = new PasswordHasher.HashResult[doctors.Length];
        Parallel.For(0, doctors.Length, i => hashes[i] = PasswordHasher.Hash(passwords[i]));
        return db.Tx((c,tx) => {
            var result = new List<SeedCredential>();
            var admin = c.ExecuteScalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1", transaction:tx);
            var taken = c.Query<string>("SELECT Username FROM dbo.Users WHERE Username IS NOT NULL", transaction:tx).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (int i=0;i<doctors.Length;i++)
            {
                var d=doctors[i];
                if(c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.DoctorAssistants WITH (UPDLOCK,HOLDLOCK) WHERE DoctorId=@Id",new {d.Id},tx)>0) continue;
                var f=first[d.Id%first.Length]; var l=last[(d.Id/first.Length)%last.Length];
                var username=UsernamePolicy.MakeUnique(UsernamePolicy.Suggest(f,l),taken.Contains);taken.Add(username);
                var email=UsernamePolicy.EmailFor(username);
                var staffId=c.ExecuteScalar<int>(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,StaffType,OrgUnitId,SpecialtyId,ManagerStaffId,HireDate) OUTPUT INSERTED.Id VALUES(@no,@f,@l,N'Hekim Asistanı',N'Physician Assistant',N'Administrative',@OrgUnitId,@SpecialtyId,@Id,CAST(GETDATE() AS date))",new {no="AS-"+d.Id,f,l,d.OrgUnitId,d.SpecialtyId,d.Id},tx);
                var h=hashes[i];
                c.Execute(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,MustChangePassword,CreatedBy) VALUES(N'Staff',@username,@email,@Hash,@Salt,@Iterations,(SELECT Id FROM dbo.Roles WHERE Code=N'DOCTOR_ASSISTANT'),@staffId,@mustChange,@admin); INSERT dbo.DoctorAssistants(DoctorId,AssistantId) VALUES(@doctor,@staffId);",new {username,email,h.Hash,h.Salt,h.Iterations,staffId,admin,doctor=d.Id,mustChange=!classroom},tx);
                result.Add(new SeedCredential {Kind="Personel",FullName=f+" "+l,Username=username,Email=email,Role="DOCTOR_ASSISTANT",Unit=c.ExecuteScalar<string>("SELECT Code FROM dbo.OrgUnits WHERE Id=@OrgUnitId",new {d.OrgUnitId},tx),TempPassword=passwords[i]});
            }
            return (IReadOnlyList<SeedCredential>)result;
        });
    }

    public static IReadOnlyList<SeedCredential> EnsureDoctors(MedoraConfig cfg)
    {
        var db=new Db(cfg);
        if(db.Scalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1")!="Training")return Array.Empty<SeedCredential>();
        var missing=db.Query<(int SpecialtyId,int OrgUnitId,string Code,string NameTr,string NameEn,int SlotMinutes,int N)>(@"SELECT sp.Id,o.Id,sp.Code,sp.NameTr,sp.NameEn,sp.SlotMinutes,3-(SELECT COUNT(*) FROM dbo.Staff d JOIN dbo.Users u ON u.StaffId=d.Id AND u.IsActive=1 WHERE d.SpecialtyId=sp.Id AND d.OrgUnitId=o.Id AND d.StaffType=N'Doctor' AND d.Status IN(N'Active',N'OnLeave')) FROM dbo.Specialties sp JOIN dbo.OrgUnits o ON o.Code=N'CLN-'+sp.Code WHERE sp.IsActive=1 AND o.IsActive=1").Where(x=>x.N>0).ToList();
        if(missing.Count==0)return Array.Empty<SeedCredential>();
        var first=new[]{"Aylin","Barış","Selim","Ebru","Burcu","Murat","Seda","Erdem","Nihan","Ekin","Onur","Leyla"};
        var last=new[]{"Uçar","Yalçın","Koç","Duman","Aksoy","Aydın","Ergin","Kurt","Arslan","Özer","Kaya"};
        var surgical=new HashSet<string>{"GCER","ORT","BSC","KVC","GCR","PLS","CCER","URO","KBB","GOZ","KAD"};
        return db.Tx((c,tx)=>{
            var result=new List<SeedCredential>();
            var admin=c.ExecuteScalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1",transaction:tx);
            var taken=c.Query<string>("SELECT Username FROM dbo.Users WHERE Username IS NOT NULL",transaction:tx).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var m in missing)
            {
                for(int k=0;k<m.N;k++)
                {
                    var f=first[(m.SpecialtyId+k)%first.Length];var l=last[(m.OrgUnitId+k)%last.Length];
                    var username=UsernamePolicy.MakeUnique(UsernamePolicy.Suggest(f,l),taken.Contains);taken.Add(username);
                    var email=UsernamePolicy.EmailFor(username);var password=PasswordGenerator.Temporary(14);var h=PasswordHasher.Hash(password);var role=surgical.Contains(m.Code)?"SURGEON":"DOCTOR";
                    var staffId=c.ExecuteScalar<int>(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,AcademicTitle,StaffType,OrgUnitId,SpecialtyId,HireDate) OUTPUT INSERTED.Id VALUES(@no,@f,@l,@tr,@en,N'Uzm. Dr.',N'Doctor',@OrgUnitId,@SpecialtyId,CAST(GETDATE() AS date))",new {no="DR-"+m.SpecialtyId+"-"+Guid.NewGuid().ToString("N")[..8],f,l,tr=m.NameTr.Length>60?m.NameTr[..60]:m.NameTr,en=m.NameEn.Length>60?m.NameEn[..60]:m.NameEn,m.OrgUnitId,m.SpecialtyId},tx);
                    c.Execute(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,MustChangePassword,CreatedBy) VALUES(N'Staff',@username,@email,@Hash,@Salt,@Iterations,(SELECT Id FROM dbo.Roles WHERE Code=@role),@staffId,1,@admin)",new {username,email,h.Hash,h.Salt,h.Iterations,role,staffId,admin},tx);
                    foreach(var day in new[]{1,2,3,4,5})c.Execute("INSERT dbo.DoctorSchedules(DoctorId,DayOfWeek,StartTime,EndTime,SlotMinutes,Room) VALUES(@staffId,@day,'09:00','16:30',@SlotMinutes,@room)",new {staffId,day,m.SlotMinutes,room="P-"+(100+staffId%60)},tx);
                    result.Add(new SeedCredential {Kind="Personel",FullName="Uzm. Dr. "+f+" "+l,Username=username,Email=email,Role=role,Unit=m.Code,TempPassword=password});
                }
            }
            return (IReadOnlyList<SeedCredential>)result;
        });
    }

    public static void WeekendSchedules(MedoraConfig cfg)
    {
        var db=new Db(cfg);
        if(db.Scalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1")!="Training") return;
        // Branş başına dönüşümlü hafta sonu polikliniği; mevcut çalışma planı değişmez.
        db.Exec(@";WITH doctors AS (SELECT s.Id,s.SpecialtyId,ROW_NUMBER() OVER(PARTITION BY s.SpecialtyId ORDER BY s.Id) AS rn FROM dbo.Staff s JOIN dbo.Users u ON u.StaffId=s.Id JOIN dbo.Roles r ON r.Id=u.RoleId WHERE s.Status=N'Active' AND r.Code IN(N'DOCTOR',N'SURGEON') AND s.SpecialtyId IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.DoctorSchedules ds WHERE ds.DoctorId=s.Id))
INSERT dbo.DoctorSchedules(DoctorId,DayOfWeek,StartTime,EndTime,SlotMinutes,Room)
SELECT d.Id,v.DayNo,'09:00','16:30',sp.SlotMinutes,CONCAT(N'P-',100+d.Id%60) FROM doctors d JOIN dbo.Specialties sp ON sp.Id=d.SpecialtyId CROSS APPLY (VALUES(6,1),(0,2)) v(DayNo,PickNo) WHERE d.rn=v.PickNo AND NOT EXISTS(SELECT 1 FROM dbo.DoctorSchedules ds WHERE ds.DoctorId=d.Id AND ds.DayOfWeek=v.DayNo)");
    }
}
