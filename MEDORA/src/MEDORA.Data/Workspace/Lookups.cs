using System.Data;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

/// <summary>
/// Form seçim listeleri (Id, Text). Yalnız oturum açmış personel kullanabilir; hasta seçimi hasta servisinin
/// kapsam/yetki kontrolünden geçer. Liste metinleri kişisel sağlık verisi içermez (ad, kod, birim).
/// </summary>
public static class Lookups
{
    /// <summary>
    /// Seçim listesi. Dönen tablonun sütunları boş değere izin verir: isteğe bağlı alanlarda listenin başına "—" (seçim yok)
    /// satırı eklenir. (Veritabanı şemasından gelen NOT NULL kısıtı bu satırı engelliyor ve "Beklenmeyen hata" veriyordu.)
    /// </summary>
    public static DataTable Load(MedoraServices s, UserContext ctx, LookupKind kind, string search = null, string lang = "tr", int? patientId = null)
    {
        var t = LoadRaw(s, ctx, kind, search, lang, patientId);
        t.Constraints.Clear();
        foreach (DataColumn c in t.Columns) { c.AllowDBNull = true; c.ReadOnly = false; c.AutoIncrement = false; }
        return t;
    }

    public static DataTable PatientById(MedoraServices s, UserContext ctx, int id)
    {
        var p = s.Patients.Get(ctx, id);
        var t = New(); t.Rows.Add(p.Id, $"{p.PatientNo} · {p.FullName} ({p.Age})"); return t;
    }

    private static DataTable LoadRaw(MedoraServices s, UserContext ctx, LookupKind kind, string search, string lang, int? patientId)
    {
        if (ctx == null || ctx.IsPatient) throw new ForbiddenException("lookup");
        var like = "%" + (search ?? "").Trim() + "%";
        var en = lang == "en";
        string staffName = "ISNULL(s.AcademicTitle+N' ',N'')+s.FirstName+N' '+s.LastName";
        switch (kind)
        {
            case LookupKind.Patient:
            {
                var t = s.Patients.Search(ctx, search, 1, 500);
                var r = New();
                foreach (DataRow p in t.Rows) r.Rows.Add(p["Id"], $"{p["PatientNo"]} · {p["FirstName"]} {p["LastName"]} ({p["Age"]})");
                return r;
            }
            case LookupKind.StaffWithoutAccount:
            {
                var t=s.Accounts.StaffWithoutAccount(ctx);var result=New();
                foreach(DataRow r in t.Rows) {var label=$"{r["FirstName"]} {r["LastName"]} · {r["OrgName"]}";if(string.IsNullOrWhiteSpace(search)||label.Contains(search,StringComparison.CurrentCultureIgnoreCase))result.Rows.Add(r["Id"],label);}
                return result;
            }
            case LookupKind.DoctorWithoutAssistant:
                if(!ctx.Has("accounts.create")) throw new ForbiddenException("accounts.create");
                return s.Db.Table($@"SELECT s.Id, {staffName}+N' · '+o.{(en?"NameEn":"NameTr")}+
 CASE WHEN da.DoctorId IS NULL THEN @unassigned ELSE @assigned+ISNULL(a.FirstName+N' '+a.LastName,N'') END Text,
 CAST(CASE WHEN da.DoctorId IS NULL THEN 0 ELSE 1 END AS bit) HasAssistant
 FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId
 LEFT JOIN dbo.DoctorAssistants da ON da.DoctorId=s.Id LEFT JOIN dbo.Staff a ON a.Id=da.AssistantId
 WHERE s.StaffType=N'Doctor' AND s.Status IN(N'Active',N'OnLeave')
 AND ({staffName} LIKE @like OR o.NameTr LIKE @like OR o.NameEn LIKE @like OR a.FirstName+N' '+a.LastName LIKE @like)
 ORDER BY CASE WHEN da.DoctorId IS NULL THEN 0 ELSE 1 END,s.LastName,s.FirstName",
 new {like, unassigned=en?" · No assistant":" · Asistanı yok", assigned=en?" · Assistant: ":" · Asistan: "});
            case LookupKind.Doctor:
                return s.Db.Table($"SELECT TOP 300 s.Id, {staffName}+N' · '+ISNULL(sp.{(en ? "NameEn" : "NameTr")},N'') Text FROM dbo.Staff s LEFT JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId WHERE s.StaffType=N'Doctor' AND s.Status=N'Active' AND ({staffName} LIKE @like OR sp.NameTr LIKE @like) ORDER BY s.LastName, s.FirstName", new { like });
            case LookupKind.Nurse:
                return s.Db.Table($"SELECT TOP 300 s.Id, {staffName} Text FROM dbo.Staff s WHERE s.StaffType=N'Nurse' AND s.Status=N'Active' AND {staffName} LIKE @like ORDER BY s.LastName, s.FirstName", new { like });
            case LookupKind.Staff:
                return s.Db.Table($"SELECT TOP 300 s.Id, {staffName}+N' · '+ISNULL(o.{(en ? "NameEn" : "NameTr")},N'') Text FROM dbo.Staff s LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId WHERE s.Status IN (N'Active',N'OnLeave',N'Pending') AND ({staffName} LIKE @like OR s.SicilNo LIKE @like) ORDER BY s.LastName, s.FirstName", new { like });
            case LookupKind.Specialty:
                return s.Db.Table($"SELECT Id, {(en ? "NameEn" : "NameTr")} Text FROM dbo.Specialties WHERE IsActive=1 AND (NameTr LIKE @like OR NameEn LIKE @like) ORDER BY SortOrder", new { like });
            case LookupKind.OrgUnit:
                return s.Db.Table($"SELECT Id, Code+N' · '+{(en ? "NameEn" : "NameTr")} Text FROM dbo.OrgUnits WHERE IsActive=1 AND UnitType<>N'Folder' AND (NameTr LIKE @like OR NameEn LIKE @like OR Code LIKE @like) ORDER BY SortOrder, Code", new { like });
            case LookupKind.Ward:
                return s.Db.Table("SELECT Id, Code+N' · '+Name Text FROM dbo.Wards WHERE IsActive=1 ORDER BY Floor, Code");
            case LookupKind.AvailableBed:
                return s.Db.Table("SELECT b.Id, w.Code+N' · '+w.Name+N' · '+b.RoomNo+N'/'+b.BedNo Text FROM dbo.Beds b JOIN dbo.Wards w ON w.Id=b.WardId WHERE b.Status=N'Available' AND (w.Name LIKE @like OR w.Code LIKE @like) ORDER BY w.Code, b.RoomNo, b.BedNo", new { like });
            case LookupKind.Warehouse:
                return s.Db.Table("SELECT Id, Code+N' · '+Name Text FROM dbo.Warehouses WHERE IsActive=1 ORDER BY Code");
            case LookupKind.Material:
                return s.Db.Table("SELECT TOP 300 Id, Code+N' · '+Name+N' ('+Unit+N')' Text FROM dbo.Materials WHERE IsActive=1 AND (Name LIKE @like OR Code LIKE @like) ORDER BY Name", new { like });
            case LookupKind.Medication:
                return s.Db.Table("SELECT TOP 300 Id, Name+N' '+ISNULL(Strength,N'')+N' · '+ISNULL(Form,N'') Text FROM dbo.Medications WHERE IsActive=1 AND (Name LIKE @like OR ActiveIngredient LIKE @like OR Code LIKE @like) ORDER BY Name", new { like });
            case LookupKind.Supplier:
                return s.Db.Table("SELECT TOP 300 Id, Name+N' · '+ISNULL(City,N'') Text FROM dbo.Suppliers WHERE IsActive=1 AND Name LIKE @like ORDER BY Name", new { like });
            case LookupKind.OperatingRoom:
                return s.Db.Table("SELECT Id, Name Text FROM dbo.OperatingRooms WHERE IsActive=1 ORDER BY Name");
            case LookupKind.RadProcedure:
                return s.Db.Table($"SELECT Id, Modality+N' · '+{(en ? "NameEn" : "NameTr")} Text FROM dbo.RadiologyProcedures WHERE NameTr LIKE @like OR NameEn LIKE @like OR Code LIKE @like ORDER BY Modality, NameTr", new { like });
            case LookupKind.LabTest:
                return s.Db.Table($"SELECT Id, Code+N' · '+{(en ? "NameEn" : "NameTr")} Text FROM dbo.LabTests WHERE IsActive=1 AND (NameTr LIKE @like OR NameEn LIKE @like OR Code LIKE @like) ORDER BY Category, Code", new { like });
            case LookupKind.Role:
                return s.Db.Table($"SELECT Id, Code+N' · '+{(en ? "NameEn" : "NameTr")} Text, Code FROM dbo.Roles WHERE IsPatient=0 AND IsSuperAdmin=0 ORDER BY CeilingLevel DESC, Code");
            case LookupKind.User:
                return s.Db.Table("SELECT TOP 300 u.Id, u.Username+N' · '+s.FirstName+N' '+s.LastName Text FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId WHERE u.IsActive=1 AND (u.Username LIKE @like OR s.FirstName+N' '+s.LastName LIKE @like) ORDER BY u.Username", new { like });
            case LookupKind.Device:
                return s.Db.Table("SELECT TOP 300 Id, AssetTag+N' · '+Name Text FROM dbo.MedicalDevices WHERE Status<>N'Retired' AND (Name LIKE @like OR AssetTag LIKE @like) ORDER BY AssetTag", new { like });
            case LookupKind.ItAsset:
                return s.Db.Table("SELECT TOP 300 Id, AssetTag+N' · '+Category+N' '+ISNULL(Brand,N'')+N' '+ISNULL(Model,N'') Text FROM dbo.ItAssets WHERE Status<>N'Retired' AND (AssetTag LIKE @like OR Model LIKE @like) ORDER BY AssetTag", new { like });
            case LookupKind.Institution:
                return s.Db.Table("SELECT Id, Name Text FROM dbo.Institutions WHERE IsActive=1 ORDER BY Name");
            case LookupKind.Tariff:
                return s.Db.Table($"SELECT TOP 300 Id, Code+N' · '+{(en ? "NameEn" : "NameTr")} Text, Code FROM dbo.ServiceTariffs WHERE IsActive=1 AND (NameTr LIKE @like OR Code LIKE @like) ORDER BY Code", new { like });
            case LookupKind.ActiveAdmission:
                if (!patientId.HasValue || !Scope.CanAccessClinical(s.Db, ctx, patientId.Value)) return New();
                return s.Db.Table("SELECT a.Id, p.PatientNo+N' · '+p.FirstName+N' '+p.LastName+N' · '+w.Code+N' '+b.RoomNo+N'/'+b.BedNo Text FROM dbo.Admissions a JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.Status=N'Active' AND a.PatientId=@patientId AND (@full=1 OR @nurse=0 OR w.OrgUnitId=@OrgUnitId) AND (p.PatientNo LIKE @like OR p.FirstName+N' '+p.LastName LIKE @like) ORDER BY w.Code, b.RoomNo", new { patientId, full = Scope.FullClinical(ctx), nurse = ctx.StaffType == "Nurse", ctx.OrgUnitId, like });
            case LookupKind.License:
                return s.Db.Table("SELECT Id, Name+N' ('+CAST(SeatsUsed AS nvarchar(10))+N'/'+CAST(Seats AS nvarchar(10))+N')' Text FROM dbo.SoftwareLicenses ORDER BY Name");
            default: return New();
        }
    }

    private static DataTable New()
    {
        var t = new DataTable();
        t.Columns.Add("Id", typeof(int));
        t.Columns.Add("Text", typeof(string));
        return t;
    }
}
