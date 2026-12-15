using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Eczane (ilaç lotları, FEFO ile reçete karşılama, son kullanma) ve depo/stok (giriş-çıkış, transfer, sayım ve onaylı düzeltme).
/// Her stok değişimi StockMovements tablosuna iz bırakır; eksi stok CHECK kısıtı ile imkânsızdır.
/// </summary>
public sealed class SupplyService : ServiceBase
{
    public SupplyService(Db db, AuditService audit) : base(db, audit) { }

    private int PharmacyWarehouse(SqlConnection c, SqlTransaction tx) =>
        c.ExecuteScalar<int?>("SELECT TOP 1 Id FROM dbo.Warehouses WHERE WarehouseType=N'Pharmacy' AND IsActive=1 ORDER BY Id", transaction: tx) ?? throw new MedoraException("err.validation");

    // ---------------- Eczane ----------------
    public DataTable MedicationStock(UserContext ctx, string search = null, bool criticalOnly = false, ListPageRequest pageRequest = null)
    {
        if (!ctx.Has("pharmacy.view") && !ctx.Has("prescriptions.view")) Require(ctx, "pharmacy.view");
        return ListPaging.Read(Db, @"SELECT MedicationId Id, Code, Name, Form, Strength, Unit, CriticalLevel, UsableQty, ExpiredQty, NearestExpiry,
 CASE WHEN UsableQty <= CriticalLevel THEN 1 ELSE 0 END IsCritical
FROM dbo.vMedicationStock WHERE (@s IS NULL OR Code LIKE @s OR Name LIKE @s) AND (@criticalOnly=0 OR UsableQty <= CriticalLevel) ORDER BY Name",
            new { s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%", criticalOnly }, pageRequest, "", "Name", false);
    }

    public DataTable Lots(UserContext ctx, int medicationId)
    {
        Require(ctx, "pharmacy.view");
        return Db.Table(@"SELECT l.Id, w.Name Warehouse, l.LotNo, l.ExpiryDate, l.Quantity, CASE WHEN l.ExpiryDate < CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END IsExpired
FROM dbo.MedicationLots l JOIN dbo.Warehouses w ON w.Id=l.WarehouseId WHERE l.MedicationId=@medicationId ORDER BY l.ExpiryDate", new { medicationId });
    }

    public DataTable ExpiringLots(UserContext ctx, int days = 60, ListPageRequest pageRequest = null)
    {
        Require(ctx, "pharmacy.view");
        return ListPaging.Read(Db, @"SELECT l.Id, m.Code, m.Name, l.LotNo, l.ExpiryDate, l.Quantity FROM dbo.MedicationLots l JOIN dbo.Medications m ON m.Id=l.MedicationId
WHERE l.Quantity>0 AND l.ExpiryDate <= DATEADD(day,@days,CAST(SYSUTCDATETIME() AS date)) ORDER BY l.ExpiryDate", new { days }, pageRequest, "", "ExpiryDate", false);
    }

    public int ReceiveLot(UserContext ctx, int medicationId, string lotNo, DateTime expiry, int qty)
    {
        Require(ctx, "pharmacy.create", "Medication", medicationId);
        if (string.IsNullOrWhiteSpace(lotNo) || lotNo.Length > 30 || qty <= 0 || expiry.Date <= DateTime.UtcNow.Date) throw new ValidationException("err.validation", "LotNo", "ExpiryDate", "Quantity");
        return Db.Tx((c, tx) =>
        {
            var wh = PharmacyWarehouse(c, tx);
            var id = c.ExecuteScalar<int?>("SELECT Id FROM dbo.MedicationLots WITH (UPDLOCK) WHERE MedicationId=@medicationId AND WarehouseId=@wh AND LotNo=@lotNo", new { medicationId, wh, lotNo }, tx);
            if (id.HasValue) c.Execute("UPDATE dbo.MedicationLots SET Quantity=Quantity+@qty WHERE Id=@id", new { qty, id }, tx);
            else id = c.ExecuteScalar<int>("INSERT dbo.MedicationLots(MedicationId,WarehouseId,LotNo,ExpiryDate,Quantity) OUTPUT INSERTED.Id VALUES(@medicationId,@wh,@lotNo,@e,@qty)", new { medicationId, wh, lotNo, e = expiry.Date, qty }, tx);
            c.Execute("INSERT dbo.StockMovements(ItemKind,ItemId,LotId,WarehouseId,MovementType,Quantity,ByUserId) VALUES(N'Medication',@medicationId,@id,@wh,N'In',@qty,@UserId)", new { medicationId, id, wh, qty, ctx.UserId }, tx);
            Audit.Write(ctx, "ReceiveLot", "Medication", medicationId, "Success", lotNo, c, tx);
            return id.Value;
        });
    }

    public DataTable PendingPrescriptions(UserContext ctx, string search = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "pharmacy.view");
        return ListPaging.Read(Db, @"SELECT TOP 300 r.Id, r.PrescriptionNo, r.CreatedAt, r.Status, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.FirstName+N' '+d.LastName DoctorName,
 (SELECT COUNT(*) FROM dbo.PrescriptionItems i WHERE i.PrescriptionId=r.Id) Items
FROM dbo.Prescriptions r JOIN dbo.Patients p ON p.Id=r.PatientId JOIN dbo.Staff d ON d.Id=r.DoctorId
WHERE r.Status IN (N'Active',N'PartiallyDispensed') AND (@s IS NULL OR r.PrescriptionNo LIKE @s OR p.PatientNo LIKE @s OR p.LastName LIKE @s) ORDER BY r.CreatedAt",
            new { s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "CreatedAt", "CreatedAt", true);
    }

    public DataTable PrescriptionItems(UserContext ctx, int prescriptionId)
    {
        Require(ctx, "pharmacy.view");
        return Db.Table(@"SELECT i.Id, m.Code, m.Name, m.Strength, m.Form, i.Dosage, i.Frequency, i.Days, i.Quantity, i.DispensedQty, i.Quantity-i.DispensedQty Remaining,
 (SELECT UsableQty FROM dbo.vMedicationStock v WHERE v.MedicationId=m.Id) Stock FROM dbo.PrescriptionItems i JOIN dbo.Medications m ON m.Id=i.MedicationId WHERE i.PrescriptionId=@prescriptionId", new { prescriptionId });
    }

    /// <summary>
    /// Reçete kalemi karşılama: en yakın son kullanma tarihli, süresi geçmemiş lotlardan (FEFO) düşer. Stok yetmezse hiçbir şey düşülmez.
    /// Tüm işlem tek transaction; lot satırları kilitlenir. Kritik seviyenin altına inerse eczacılara bildirim gider.
    /// </summary>
    public void Dispense(UserContext ctx, int prescriptionItemId, int qty)
    {
        Require(ctx, "pharmacy.edit", "PrescriptionItem", prescriptionItemId);
        if (qty <= 0) throw new ValidationException("err.validation", "Quantity");
        Db.Tx((c, tx) =>
        {
            var it = c.QueryFirstOrDefault<(int RxId, int MedicationId, int Quantity, int Dispensed, string RxStatus, int PatientId)>(@"SELECT i.PrescriptionId, i.MedicationId, i.Quantity, i.DispensedQty, r.Status, r.PatientId
FROM dbo.PrescriptionItems i WITH (UPDLOCK) JOIN dbo.Prescriptions r WITH (UPDLOCK) ON r.Id=i.PrescriptionId WHERE i.Id=@prescriptionItemId", new { prescriptionItemId }, tx);
            if (it.RxStatus == null) throw new NotFoundException();
            if (it.RxStatus is "Cancelled" or "Dispensed") throw new MedoraException("err.state", it.RxStatus);
            if (qty > it.Quantity - it.Dispensed) throw new MedoraException("err.overReceive");
            var tariff = c.ExecuteScalar<string>("SELECT Code FROM dbo.ServiceTariffs WHERE Code=N'ECZ-ILAC' AND IsActive=1",transaction:tx) ?? throw new ValidationException("err.validation","Tariff");
            var wh = PharmacyWarehouse(c, tx);
            var lots = c.Query<(int Id, int Quantity)>(@"SELECT Id, Quantity FROM dbo.MedicationLots WITH (UPDLOCK, HOLDLOCK)
WHERE MedicationId=@m AND WarehouseId=@wh AND Quantity>0 AND ExpiryDate >= CAST(SYSUTCDATETIME() AS date) ORDER BY ExpiryDate, Id", new { m = it.MedicationId, wh }, tx).ToList();
            var available = lots.Sum(l => l.Quantity);
            if (available < qty) throw new MedoraException("err.stock", available);
            var left = qty;
            long dispenseMovementId = 0;
            foreach (var l in lots)
            {
                if (left == 0) break;
                var take = Math.Min(left, l.Quantity);
                c.Execute("UPDATE dbo.MedicationLots SET Quantity=Quantity-@take WHERE Id=@Id", new { take, l.Id }, tx);
                dispenseMovementId = c.ExecuteScalar<long>("INSERT dbo.StockMovements(ItemKind,ItemId,LotId,WarehouseId,MovementType,Quantity,RefType,RefId,ByUserId) OUTPUT INSERTED.Id VALUES(N'Medication',@m,@Id,@wh,N'Dispense',@neg,N'PrescriptionItem',@prescriptionItemId,@UserId)",
                    new { m = it.MedicationId, l.Id, wh, neg = -take, prescriptionItemId, ctx.UserId }, tx);
                left -= take;
            }
            c.Execute("UPDATE dbo.PrescriptionItems SET DispensedQty=DispensedQty+@qty WHERE Id=@prescriptionItemId", new { qty, prescriptionItemId }, tx);
            c.Execute(@"UPDATE dbo.Prescriptions SET Status=CASE WHEN NOT EXISTS (SELECT 1 FROM dbo.PrescriptionItems WHERE PrescriptionId=@rx AND DispensedQty<Quantity) THEN N'Dispensed' ELSE N'PartiallyDispensed' END WHERE Id=@rx", new { rx = it.RxId }, tx);
            var price = c.ExecuteScalar<decimal>("SELECT UnitPrice FROM dbo.Medications WHERE Id=@m", new { m = it.MedicationId }, tx);
            FinanceService.AddCharge(c, tx, it.PatientId, tariff, price, qty, "Dispense", checked((int)dispenseMovementId), ctx.UserId, "İlaç: " + c.ExecuteScalar<string>("SELECT Name FROM dbo.Medications WHERE Id=@m", new { m = it.MedicationId }, tx));
            var after = c.ExecuteScalar<int>("SELECT UsableQty - CriticalLevel FROM dbo.vMedicationStock WHERE MedicationId=@m", new { m = it.MedicationId }, tx);
            if (after < 0)
                foreach (var u in c.Query<int>("SELECT u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code=N'PHARMACIST' AND u.IsActive=1", transaction: tx))
                    c.Execute(@"IF NOT EXISTS (SELECT 1 FROM dbo.Notifications WHERE UserId=@u AND DedupKey=@k)
INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) VALUES(@u,N'CriticalStock',N'Kritik ilaç stoğu',N'Critical medication stock',N'Medication',@m,@k)",
                        new { u, m = it.MedicationId, k = $"crit-med-{it.MedicationId}-{DateTime.UtcNow:yyyyMMdd}" }, tx);
            Audit.Write(ctx, "Dispense", "PrescriptionItem", prescriptionItemId, "Success", "qty=" + qty, c, tx);
        });
    }

    public int DiscardExpired(UserContext ctx)
    {
        Require(ctx, "pharmacy.approve");
        return Db.Tx((c, tx) =>
        {
            var lots = c.Query<(int Id, int MedicationId, int WarehouseId, int Quantity)>("SELECT Id, MedicationId, WarehouseId, Quantity FROM dbo.MedicationLots WITH (UPDLOCK) WHERE Quantity>0 AND ExpiryDate < CAST(SYSUTCDATETIME() AS date)", transaction: tx).ToList();
            foreach (var l in lots)
            {
                c.Execute("UPDATE dbo.MedicationLots SET Quantity=0 WHERE Id=@Id", new { l.Id }, tx);
                c.Execute("INSERT dbo.StockMovements(ItemKind,ItemId,LotId,WarehouseId,MovementType,Quantity,Note,ByUserId) VALUES(N'Medication',@MedicationId,@Id,@WarehouseId,N'Out',@neg,N'Süresi geçen lot imha',@UserId)",
                    new { l.MedicationId, l.Id, l.WarehouseId, neg = -l.Quantity, ctx.UserId }, tx);
            }
            Audit.Write(ctx, "DiscardExpired", "MedicationLot", null, "Success", "lots=" + lots.Count, c, tx);
            return lots.Count;
        });
    }

    // ---------------- Depo / stok ----------------
    public DataTable Warehouses() => Db.Table("SELECT Id, Code, Name, WarehouseType FROM dbo.Warehouses WHERE IsActive=1 ORDER BY Id");

    public DataTable MaterialStock(UserContext ctx, int? warehouseId = null, string search = null, bool criticalOnly = false, ListPageRequest pageRequest = null)
    {
        Require(ctx, "stock.view");
        return ListPaging.Read(Db, @"SELECT m.Id, m.Code, m.Name, m.Category, m.Unit, m.CriticalLevel, m.LastUnitPrice,
 ISNULL(SUM(CASE WHEN @warehouseId IS NULL OR si.WarehouseId=@warehouseId THEN si.Quantity END),0) Quantity,
 CASE WHEN ISNULL(SUM(si.Quantity),0) <= m.CriticalLevel THEN 1 ELSE 0 END IsCritical
FROM dbo.Materials m LEFT JOIN dbo.StockItems si ON si.MaterialId=m.Id
WHERE m.IsActive=1 AND (@s IS NULL OR m.Code LIKE @s OR m.Name LIKE @s OR m.Category LIKE @s)
GROUP BY m.Id, m.Code, m.Name, m.Category, m.Unit, m.CriticalLevel, m.LastUnitPrice
HAVING (@criticalOnly=0 OR ISNULL(SUM(si.Quantity),0) <= m.CriticalLevel) ORDER BY m.Name", new { warehouseId, criticalOnly, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "Name", false);
    }

    public DataTable Movements(UserContext ctx, int? materialId = null, int top = 300)
    {
        Require(ctx, "stock.view");
        return Db.Table(@"SELECT TOP (@top) sm.Id, sm.At, sm.ItemKind, sm.ItemId, COALESCE(m.Name, md.Name) ItemName, w.Name Warehouse, sm.MovementType, sm.Quantity, sm.RefType, sm.RefId, sm.Note, u.Username
FROM dbo.StockMovements sm JOIN dbo.Warehouses w ON w.Id=sm.WarehouseId LEFT JOIN dbo.Materials m ON sm.ItemKind=N'Material' AND m.Id=sm.ItemId
LEFT JOIN dbo.Medications md ON sm.ItemKind=N'Medication' AND md.Id=sm.ItemId LEFT JOIN dbo.Users u ON u.Id=sm.ByUserId
WHERE (@materialId IS NULL OR (sm.ItemKind=N'Material' AND sm.ItemId=@materialId)) ORDER BY sm.Id DESC", new { materialId, top });
    }

    /// <summary>Malzeme stok değişimi (transaction içinde). Negatif sonuç CHECK kısıtı nedeniyle mümkün değildir; önceden anlaşılır hata verilir.</summary>
    internal static void ChangeMaterial(SqlConnection c, SqlTransaction tx, int warehouseId, int materialId, int delta, string type, string refType, int? refId, int? userId, string note = null)
    {
        var cur = c.ExecuteScalar<int?>("SELECT Quantity FROM dbo.StockItems WITH (UPDLOCK, HOLDLOCK) WHERE WarehouseId=@warehouseId AND MaterialId=@materialId", new { warehouseId, materialId }, tx);
        if ((cur ?? 0) + delta < 0) throw new MedoraException("err.stock", cur ?? 0);
        if (cur == null) c.Execute("INSERT dbo.StockItems(WarehouseId,MaterialId,Quantity) VALUES(@warehouseId,@materialId,@delta)", new { warehouseId, materialId, delta }, tx);
        else c.Execute("UPDATE dbo.StockItems SET Quantity=Quantity+@delta WHERE WarehouseId=@warehouseId AND MaterialId=@materialId", new { warehouseId, materialId, delta }, tx);
        c.Execute("INSERT dbo.StockMovements(ItemKind,ItemId,WarehouseId,MovementType,Quantity,RefType,RefId,Note,ByUserId) VALUES(N'Material',@materialId,@warehouseId,@type,@delta,@refType,@refId,@note,@userId)",
            new { materialId, warehouseId, type, delta, refType, refId, note, userId }, tx);
    }

    public void Issue(UserContext ctx, int warehouseId, int materialId, int qty, string note)
    {
        Require(ctx, "stock.edit", "Material", materialId);
        if (qty <= 0) throw new ValidationException("err.validation", "Quantity");
        Db.Tx((c, tx) => { ChangeMaterial(c, tx, warehouseId, materialId, -qty, "Issue", null, null, ctx.UserId, note); Audit.Write(ctx, "StockIssue", "Material", materialId, "Success", "qty=" + qty, c, tx); });
    }

    public void ManualIn(UserContext ctx, int warehouseId, int materialId, int qty, string note)
    {
        Require(ctx, "stock.create", "Material", materialId);
        if (qty <= 0 || string.IsNullOrWhiteSpace(note)) throw new ValidationException("err.validation", "Quantity", "Note");
        Db.Tx((c, tx) => { ChangeMaterial(c, tx, warehouseId, materialId, qty, "In", null, null, ctx.UserId, note); Audit.Write(ctx, "StockIn", "Material", materialId, "Success", "qty=" + qty, c, tx); });
    }

    public int RequestTransfer(UserContext ctx, int fromWh, int toWh, int materialId, int qty)
    {
        Require(ctx, "stock.create");
        if (fromWh == toWh || qty <= 0) throw new ValidationException("err.validation", "FromWarehouseId", "ToWarehouseId", "Quantity");
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "StockTransfers", "TransferNo", "TRF");
            var id = c.ExecuteScalar<int>("INSERT dbo.StockTransfers(TransferNo,FromWarehouseId,ToWarehouseId,MaterialId,Quantity,RequestedBy) OUTPUT INSERTED.Id VALUES(@no,@fromWh,@toWh,@materialId,@qty,@UserId)",
                new { no, fromWh, toWh, materialId, qty, ctx.UserId }, tx);
            Audit.Write(ctx, "RequestTransfer", "StockTransfer", id, "Success", null, c, tx);
            return id;
        });
    }

    /// <summary>Transfer: gönderimde kaynak depodan düşer, teslim almada hedef depoya girer. Durum dışı tekrar çağrı stok değiştirmez.</summary>
    public void AdvanceTransfer(UserContext ctx, int transferId)
    {
        Require(ctx, "stock.edit", "StockTransfer", transferId);
        Db.Tx((c, tx) =>
        {
            var t = c.QueryFirstOrDefault<(string Status, int FromWarehouseId, int ToWarehouseId, int MaterialId, int Quantity)>("SELECT Status, FromWarehouseId, ToWarehouseId, MaterialId, Quantity FROM dbo.StockTransfers WITH (UPDLOCK) WHERE Id=@transferId", new { transferId }, tx);
            if (t.Status == null) throw new NotFoundException();
            if (t.Status == "Requested")
            {
                ChangeMaterial(c, tx, t.FromWarehouseId, t.MaterialId, -t.Quantity, "TransferOut", "StockTransfer", transferId, ctx.UserId);
                c.Execute("UPDATE dbo.StockTransfers SET Status=N'Shipped', ShippedAt=SYSUTCDATETIME() WHERE Id=@transferId", new { transferId }, tx);
            }
            else if (t.Status == "Shipped")
            {
                ChangeMaterial(c, tx, t.ToWarehouseId, t.MaterialId, t.Quantity, "TransferIn", "StockTransfer", transferId, ctx.UserId);
                c.Execute("UPDATE dbo.StockTransfers SET Status=N'Received', ReceivedAt=SYSUTCDATETIME(), ReceivedBy=@UserId WHERE Id=@transferId", new { transferId, ctx.UserId }, tx);
            }
            else throw new MedoraException("err.state", t.Status);
            Audit.Write(ctx, "AdvanceTransfer", "StockTransfer", transferId, "Success", t.Status, c, tx);
        });
    }

    public DataTable Transfers(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "stock.view");
        return ListPaging.Read(Db, @"SELECT TOP 300 t.Id, t.TransferNo, f.Name FromWh, w.Name ToWh, m.Name Material, t.Quantity, t.Status, t.RequestedAt FROM dbo.StockTransfers t
JOIN dbo.Warehouses f ON f.Id=t.FromWarehouseId JOIN dbo.Warehouses w ON w.Id=t.ToWarehouseId JOIN dbo.Materials m ON m.Id=t.MaterialId ORDER BY t.Id DESC", null, pageRequest, "RequestedAt", "Id DESC", true);
    }

    /// <summary>Sayım: açılışta sistem miktarı dondurulur; sayılan miktarlar girilir; onayda fark kadar CountAdjust hareketi oluşur. Sayımı açan onaylayamaz.</summary>
    public int OpenCount(UserContext ctx, int warehouseId, string note)
    {
        Require(ctx, "stock.create");
        return Db.Tx((c, tx) =>
        {
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.StockCounts WITH (UPDLOCK, HOLDLOCK) WHERE WarehouseId=@warehouseId AND Status IN (N'Open',N'Submitted')", new { warehouseId }, tx) > 0) throw new MedoraException("err.duplicate");
            var id = c.ExecuteScalar<int>("INSERT dbo.StockCounts(WarehouseId,CreatedBy,Note) OUTPUT INSERTED.Id VALUES(@warehouseId,@UserId,@note)", new { warehouseId, ctx.UserId, note }, tx);
            c.Execute("INSERT dbo.StockCountLines(CountId,MaterialId,SystemQty) SELECT @id, MaterialId, Quantity FROM dbo.StockItems WHERE WarehouseId=@warehouseId", new { id, warehouseId }, tx);
            Audit.Write(ctx, "OpenCount", "StockCount", id, "Success", null, c, tx);
            return id;
        });
    }

    public DataTable CountLines(UserContext ctx, int countId)
    {
        Require(ctx, "stock.view");
        return Db.Table("SELECT l.Id, m.Code, m.Name, m.Unit, l.SystemQty, l.CountedQty, l.CountedQty-l.SystemQty Diff FROM dbo.StockCountLines l JOIN dbo.Materials m ON m.Id=l.MaterialId WHERE l.CountId=@countId ORDER BY m.Name", new { countId });
    }

    public void EnterCount(UserContext ctx, int countId, int lineId, int counted)
    {
        Require(ctx, "stock.edit");
        if (counted < 0) throw new ValidationException();
        if (Db.Exec("UPDATE l SET CountedQty=@counted FROM dbo.StockCountLines l JOIN dbo.StockCounts c ON c.Id=l.CountId WHERE l.Id=@lineId AND l.CountId=@countId AND c.Status=N'Open'", new { counted, lineId, countId }) == 0) throw new MedoraException("err.state", "-");
    }

    public void SubmitCount(UserContext ctx, int countId)
    {
        Require(ctx, "stock.edit", "StockCount", countId);
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.StockCountLines WHERE CountId=@countId AND CountedQty IS NULL", new { countId }) > 0) throw new ValidationException("err.validation", "CountedQty");
        if (Db.Exec("UPDATE dbo.StockCounts SET Status=N'Submitted', SubmittedAt=SYSUTCDATETIME() WHERE Id=@countId AND Status=N'Open'", new { countId }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "SubmitCount", "StockCount", countId);
    }

    public void ApproveCount(UserContext ctx, int countId)
    {
        Require(ctx, "stock.approve", "StockCount", countId);
        Db.Tx((c, tx) =>
        {
            var sc = c.QueryFirstOrDefault<(string Status, int CreatedBy, int WarehouseId)>("SELECT Status, CreatedBy, WarehouseId FROM dbo.StockCounts WITH (UPDLOCK) WHERE Id=@countId", new { countId }, tx);
            if (sc.Status == null) throw new NotFoundException();
            if (sc.Status != "Submitted") throw new MedoraException("err.state", sc.Status);
            if (sc.CreatedBy == ctx.UserId) throw new MedoraException("err.sameApprover");
            foreach (var l in c.Query<(int MaterialId, int SystemQty, int CountedQty)>("SELECT MaterialId, SystemQty, CountedQty FROM dbo.StockCountLines WHERE CountId=@countId AND CountedQty<>SystemQty", new { countId }, tx))
            {
                // Sayım sırasında gerçekleşen hareketler korunur: fark (sayılan - dondurulan sistem) uygulanır
                var cur = c.ExecuteScalar<int>("SELECT Quantity FROM dbo.StockItems WITH (UPDLOCK) WHERE WarehouseId=@w AND MaterialId=@m", new { w = sc.WarehouseId, m = l.MaterialId }, tx);
                var delta = Math.Max(-cur, l.CountedQty - l.SystemQty);
                if (delta != 0) ChangeMaterial(c, tx, sc.WarehouseId, l.MaterialId, delta, "CountAdjust", "StockCount", countId, ctx.UserId);
            }
            c.Execute("UPDATE dbo.StockCounts SET Status=N'Approved', ApprovedBy=@UserId, ApprovedAt=SYSUTCDATETIME() WHERE Id=@countId", new { ctx.UserId, countId }, tx);
            Audit.Write(ctx, "ApproveCount", "StockCount", countId, "Success", null, c, tx);
        });
    }

    public DataTable Counts(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "stock.view");
        return ListPaging.Read(Db, "SELECT c.Id, w.Name Warehouse, c.Status, c.CreatedAt, c.SubmittedAt, c.ApprovedAt, u.Username ApprovedByName, (SELECT COUNT(*) FROM dbo.StockCountLines l WHERE l.CountId=c.Id AND l.CountedQty<>l.SystemQty) Differences FROM dbo.StockCounts c JOIN dbo.Warehouses w ON w.Id=c.WarehouseId LEFT JOIN dbo.Users u ON u.Id=c.ApprovedBy ORDER BY c.Id DESC", null, pageRequest, "CreatedAt", "Id DESC", true);
    }
}
