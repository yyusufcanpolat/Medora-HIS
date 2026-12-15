using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>BT envanteri (zimmet geçmişiyle), yazılım lisansları ve biyomedikal cihaz/kalibrasyon/bakım yönetimi.</summary>
public sealed class AssetService : ServiceBase
{
    public AssetService(Db db, AuditService audit) : base(db, audit) { }

    // ---------------- BT varlıkları ----------------
    public DataTable ItAssets(UserContext ctx, string search = null, string category = null, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "it.view");
        return ListPaging.Read(Db, @"SELECT a.Id, a.AssetTag, a.Category, a.Brand, a.Model, a.SerialNo, a.IpAddress, a.MacAddress, a.Location, a.PurchaseDate, a.WarrantyEnd, a.Status,
 s.FirstName+N' '+s.LastName AssignedTo, a.RowVer FROM dbo.ItAssets a LEFT JOIN dbo.Staff s ON s.Id=a.AssignedStaffId
WHERE (@category IS NULL OR a.Category=@category) AND (@status IS NULL OR a.Status=@status) AND (@s IS NULL OR a.AssetTag LIKE @s OR a.SerialNo LIKE @s OR a.Model LIKE @s OR a.IpAddress LIKE @s OR a.Location LIKE @s OR s.LastName LIKE @s)
ORDER BY a.AssetTag", new { category, status, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "AssetTag", false);
    }

    public dynamic ItSummary(UserContext ctx)
    {
        Require(ctx, "it.view");
        return Db.One<dynamic>(@"SELECT COUNT(*) Total, SUM(CASE WHEN Status=N'Assigned' THEN 1 ELSE 0 END) Assigned, SUM(CASE WHEN Status=N'InStock' THEN 1 ELSE 0 END) InStock,
 SUM(CASE WHEN Status=N'InRepair' THEN 1 ELSE 0 END) InRepair, SUM(CASE WHEN WarrantyEnd < DATEADD(day,60,CAST(SYSUTCDATETIME() AS date)) AND Status<>N'Retired' THEN 1 ELSE 0 END) WarrantyEnding FROM dbo.ItAssets");
    }

    public int AddItAsset(UserContext ctx, string tag, string category, string brand, string model, string serial, string ip, string mac, string location, DateTime purchase, DateTime? warrantyEnd)
    {
        Require(ctx, "it.create");
        if (new[] { tag, category, brand, model, serial, location }.Any(string.IsNullOrWhiteSpace)) throw new ValidationException();
        if (ip != null && ip.Length > 0 && !System.Net.IPAddress.TryParse(ip, out _)) throw new ValidationException("err.validation", "IpAddress");
        try
        {
            var id = Db.Scalar<int>(@"INSERT dbo.ItAssets(AssetTag,Category,Brand,Model,SerialNo,IpAddress,MacAddress,Location,PurchaseDate,WarrantyEnd,Status) OUTPUT INSERTED.Id
VALUES(@tag,@category,@brand,@model,@serial,@ip,@mac,@location,@p,@w,N'InStock')", new { tag, category, brand, model, serial, ip = string.IsNullOrWhiteSpace(ip) ? null : ip, mac, location, p = purchase.Date, w = warrantyEnd?.Date });
            Audit.Write(ctx, "AddItAsset", "ItAsset", id);
            return id;
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    /// <summary>Zimmet: varlık depoda olmalı; geçmiş tablosuna yazılır. İade ile depoya döner.</summary>
    public void AssignAsset(UserContext ctx, int assetId, int staffId, string note)
    {
        Require(ctx, "it.edit", "ItAsset", assetId);
        Db.Tx((c, tx) =>
        {
            var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.ItAssets WITH (UPDLOCK) WHERE Id=@assetId", new { assetId }, tx) ?? throw new NotFoundException();
            if (st != "InStock") throw new MedoraException("err.state", st);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Staff WHERE Id=@staffId AND Status IN (N'Active',N'Pending',N'OnLeave')", new { staffId }, tx) == 0) throw new ValidationException("err.validation", "StaffId");
            c.Execute("UPDATE dbo.ItAssets SET Status=N'Assigned', AssignedStaffId=@staffId WHERE Id=@assetId", new { staffId, assetId }, tx);
            c.Execute("INSERT dbo.AssetAssignments(AssetId,StaffId,AssignedAt,AssignedBy,Note) VALUES(@assetId,@staffId,SYSUTCDATETIME(),@UserId,@note)", new { assetId, staffId, ctx.UserId, note }, tx);
            Audit.Write(ctx, "AssignAsset", "ItAsset", assetId, "Success", "staff=" + staffId, c, tx);
        });
    }

    public void ReturnAsset(UserContext ctx, int assetId, bool toRepair = false)
    {
        Require(ctx, "it.edit", "ItAsset", assetId);
        Db.Tx((c, tx) =>
        {
            var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.ItAssets WITH (UPDLOCK) WHERE Id=@assetId", new { assetId }, tx) ?? throw new NotFoundException();
            if (st != "Assigned") throw new MedoraException("err.state", st);
            c.Execute("UPDATE dbo.ItAssets SET Status=@s, AssignedStaffId=NULL WHERE Id=@assetId", new { s = toRepair ? "InRepair" : "InStock", assetId }, tx);
            c.Execute("UPDATE dbo.AssetAssignments SET ReturnedAt=SYSUTCDATETIME() WHERE AssetId=@assetId AND ReturnedAt IS NULL", new { assetId }, tx);
            Audit.Write(ctx, "ReturnAsset", "ItAsset", assetId, "Success", null, c, tx);
        });
    }

    public void SetAssetStatus(UserContext ctx, int assetId, string status)
    {
        Require(ctx, status == "Retired" ? "it.delete" : "it.edit", "ItAsset", assetId);
        if (status is not ("InStock" or "InRepair" or "Retired")) throw new ValidationException();
        if (Db.Exec("UPDATE dbo.ItAssets SET Status=@status WHERE Id=@assetId AND Status<>N'Assigned'", new { status, assetId }) == 0) throw new MedoraException("err.state", "Assigned");
        Audit.Write(ctx, "AssetStatus", "ItAsset", assetId, "Success", status);
    }

    public DataTable AssetHistory(UserContext ctx, int assetId)
    {
        Require(ctx, "it.view");
        return Db.Table("SELECT a.AssignedAt, a.ReturnedAt, s.FirstName+N' '+s.LastName StaffName, a.Note FROM dbo.AssetAssignments a JOIN dbo.Staff s ON s.Id=a.StaffId WHERE a.AssetId=@assetId ORDER BY a.AssignedAt DESC", new { assetId });
    }

    public DataTable Licenses(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "it.view");
        return ListPaging.Read(Db, "SELECT Id, Name, Vendor, Seats, SeatsUsed, Seats-SeatsUsed Free, ExpiresAt FROM dbo.SoftwareLicenses ORDER BY Name", null, pageRequest, "", "Name", false);
    }

    public void UseLicenseSeat(UserContext ctx, int licenseId, int delta)
    {
        Require(ctx, "it.edit", "License", licenseId);
        if (Db.Exec("UPDATE dbo.SoftwareLicenses SET SeatsUsed=SeatsUsed+@delta WHERE Id=@licenseId AND SeatsUsed+@delta BETWEEN 0 AND Seats", new { licenseId, delta }) == 0) throw new MedoraException("err.stock", "-");
        Audit.Write(ctx, "LicenseSeat", "License", licenseId, "Success", delta.ToString());
    }

    // ---------------- Biyomedikal ----------------
    public DataTable Devices(UserContext ctx, string search = null, string status = null, bool dueOnly = false, ListPageRequest pageRequest = null)
    {
        Require(ctx, "biomed.view");
        return ListPaging.Read(Db, @"SELECT d.Id, d.AssetTag, d.Name, d.Brand, d.Model, d.SerialNo, o.NameTr Unit, d.RiskClass, d.LastCalibration, d.NextCalibration, d.Status, d.WarrantyEnd,
 CASE WHEN d.NextCalibration < CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END CalibrationOverdue
FROM dbo.MedicalDevices d JOIN dbo.OrgUnits o ON o.Id=d.OrgUnitId
WHERE (@status IS NULL OR d.Status=@status) AND (@dueOnly=0 OR d.NextCalibration <= DATEADD(day,30,CAST(SYSUTCDATETIME() AS date)))
 AND (@s IS NULL OR d.AssetTag LIKE @s OR d.Name LIKE @s OR d.SerialNo LIKE @s OR o.NameTr LIKE @s) ORDER BY d.NextCalibration", new { status, dueOnly, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "NextCalibration", false);
    }

    public dynamic BiomedSummary(UserContext ctx)
    {
        Require(ctx, "biomed.view");
        return Db.One<dynamic>(@"SELECT COUNT(*) Total, SUM(CASE WHEN Status=N'InService' THEN 1 ELSE 0 END) InService, SUM(CASE WHEN Status=N'Faulty' THEN 1 ELSE 0 END) Faulty,
 SUM(CASE WHEN NextCalibration < CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END) CalibrationOverdue,
 (SELECT COUNT(*) FROM dbo.DeviceMaintenance WHERE Status IN (N'Planned',N'InProgress')) OpenMaintenance FROM dbo.MedicalDevices");
    }

    public DataTable Maintenance(UserContext ctx, int? deviceId = null)
    {
        Require(ctx, "biomed.view");
        return Db.Table(@"SELECT TOP 500 m.Id, d.AssetTag, d.Name Device, m.MaintenanceType, m.PlannedAt, m.CompletedAt, m.Status, m.Description, m.Result, m.Cost, s.FirstName+N' '+s.LastName Technician
FROM dbo.DeviceMaintenance m JOIN dbo.MedicalDevices d ON d.Id=m.DeviceId LEFT JOIN dbo.Staff s ON s.Id=m.TechnicianId WHERE (@deviceId IS NULL OR m.DeviceId=@deviceId) ORDER BY m.PlannedAt DESC", new { deviceId });
    }

    public int PlanMaintenance(UserContext ctx, int deviceId, string type, DateTime planned, string description)
    {
        Require(ctx, "biomed.create", "Device", deviceId);
        if (type is not ("Preventive" or "Repair" or "Calibration") || string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.DeviceMaintenance(DeviceId,MaintenanceType,PlannedAt,Description,Status,TechnicianId) OUTPUT INSERTED.Id VALUES(@deviceId,@type,@p,@description,N'Planned',@StaffId)",
            new { deviceId, type, p = planned.Date, description, ctx.StaffId });
        Audit.Write(ctx, "PlanMaintenance", "Device", deviceId);
        return id;
    }

    /// <summary>Arıza bildirimi: cihaz Faulty olur, onarım kaydı ve biyomedikal birimine talep açılır.</summary>
    public int ReportFault(UserContext ctx, int deviceId, string description)
    {
        Require(ctx, "tickets.create", "Device", deviceId);
        if (string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            var d = c.QueryFirstOrDefault<(string AssetTag, string Name, string Status)>("SELECT AssetTag, Name, Status FROM dbo.MedicalDevices WITH (UPDLOCK) WHERE Id=@deviceId", new { deviceId }, tx);
            if (d.AssetTag == null) throw new NotFoundException();
            if (d.Status == "Retired") throw new MedoraException("err.state", d.Status);
            var ticket = TicketService.CreateCore(c, tx, ctx.UserId, "MedicalDevice", "High", $"Cihaz arızası: {d.Name} ({d.AssetTag})", description, ctx.StaffId, null);
            c.Execute("UPDATE dbo.MedicalDevices SET Status=N'Faulty' WHERE Id=@deviceId", new { deviceId }, tx);
            c.Execute("INSERT dbo.DeviceMaintenance(DeviceId,MaintenanceType,PlannedAt,Description,Status,TicketId) VALUES(@deviceId,N'Repair',CAST(SYSUTCDATETIME() AS date),@description,N'Planned',@ticket)", new { deviceId, description, ticket }, tx);
            Audit.Write(ctx, "DeviceFault", "Device", deviceId, "Success", "ticket=" + ticket, c, tx);
            return ticket;
        });
    }

    /// <summary>Bakım tamamlama: kalibrasyonsa son kalibrasyon tarihi güncellenir (bir sonraki tarih hesaplanan sütundur); cihaz hizmete döner.</summary>
    public void CompleteMaintenance(UserContext ctx, int maintenanceId, string result, decimal? cost, bool deviceOk)
    {
        Require(ctx, "biomed.edit", "Maintenance", maintenanceId);
        if (string.IsNullOrWhiteSpace(result) || cost < 0) throw new ValidationException("err.validation", "Result", "Cost");
        Db.Tx((c, tx) =>
        {
            var m = c.QueryFirstOrDefault<(int DeviceId, string Type, string Status, int? TicketId)>("SELECT DeviceId, MaintenanceType, Status, TicketId FROM dbo.DeviceMaintenance WITH (UPDLOCK) WHERE Id=@maintenanceId", new { maintenanceId }, tx);
            if (m.Status == null) throw new NotFoundException();
            if (m.Status is "Completed" or "Cancelled") throw new MedoraException("err.state", m.Status);
            c.Execute("UPDATE dbo.DeviceMaintenance SET Status=N'Completed', CompletedAt=SYSUTCDATETIME(), Result=@result, Cost=@cost, TechnicianId=ISNULL(TechnicianId,@StaffId) WHERE Id=@maintenanceId", new { result, cost, ctx.StaffId, maintenanceId }, tx);
            c.Execute(@"UPDATE dbo.MedicalDevices SET Status=@st, LastCalibration=CASE WHEN @type=N'Calibration' THEN CAST(SYSUTCDATETIME() AS date) ELSE LastCalibration END WHERE Id=@d",
                new { st = deviceOk ? "InService" : "Faulty", type = m.Type, d = m.DeviceId }, tx);
            if (m.TicketId.HasValue && deviceOk)
                c.Execute("UPDATE dbo.Tickets SET Status=N'Resolved', ResolvedAt=SYSUTCDATETIME(), Resolution=@result WHERE Id=@t AND Status IN (N'Open',N'InProgress',N'WaitingApproval')", new { result, t = m.TicketId }, tx);
            Audit.Write(ctx, "CompleteMaintenance", "Device", m.DeviceId, "Success", m.Type, c, tx);
        });
    }
}
