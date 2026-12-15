using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed record PurchaseLine(int MaterialId, int Quantity, decimal EstimatedUnitPrice);
public sealed record ReceiptLine(int OrderLineId, int Quantity);

/// <summary>
/// Satın alma zinciri: talep → birim onayı → finans onayı → teklif toplama → teklif seçimi ve sipariş → (kısmi) mal kabul → stok girişi,
/// tedarikçi cari hesabı ve gider kaydı. Adım atlanamaz; talep sahibi kendi talebini onaylayamaz; aynı irsaliye iki kez kabul edilemez.
/// </summary>
public sealed class PurchasingService : ServiceBase
{
    public PurchasingService(Db db, AuditService audit) : base(db, audit) { }

    public DataTable Suppliers(UserContext ctx, string search = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "purchasing.view");
        return ListPaging.Read(Db, @"SELECT s.Id, s.Name, s.TaxNo, s.Category, s.ContactName, s.Phone, s.Email, s.City, s.Rating, s.IsActive, b.Balance
FROM dbo.Suppliers s JOIN dbo.vSupplierBalances b ON b.SupplierId=s.Id WHERE (@s IS NULL OR s.Name LIKE @s OR s.Category LIKE @s) ORDER BY s.Name",
            new { s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "Name", false);
    }

    public int AddSupplier(UserContext ctx, string name, string taxNo, string category, string contact, string phone, string email, string city)
    {
        Require(ctx, "purchasing.create");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(taxNo) || string.IsNullOrWhiteSpace(category)) throw new ValidationException("err.validation", "Name", "TaxNo", "Category");
        try
        {
            var id = Db.Scalar<int>("INSERT dbo.Suppliers(Name,TaxNo,Category,ContactName,Phone,Email,City) OUTPUT INSERTED.Id VALUES(@name,@taxNo,@category,@contact,@phone,@email,@city)", new { name = name.Trim(), taxNo, category, contact, phone, email, city });
            Audit.Write(ctx, "AddSupplier", "Supplier", id);
            return id;
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    public DataTable SupplierLedger(UserContext ctx, int supplierId)
    {
        Require(ctx, "purchasing.view");
        return Db.Table("SELECT At, EntryType, Amount, RefType, RefId, Note FROM dbo.SupplierLedger WHERE SupplierId=@supplierId ORDER BY At, Id", new { supplierId });
    }

    public DataTable Requests(UserContext ctx, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "purchasing.view");
        return ListPaging.Read(Db, @"SELECT TOP 500 r.Id, r.RequestNo, r.CreatedAt, o.NameTr Unit, r.Priority, r.Status, r.EstimatedTotal, u.Username RequestedBy, d.Username DeptApprovedByName, r.DeptApprovedAt, f.Username FinanceApprovedByName, r.FinanceApprovedAt, r.Justification
FROM dbo.PurchaseRequests r JOIN dbo.OrgUnits o ON o.Id=r.OrgUnitId JOIN dbo.Users u ON u.Id=r.RequestedBy LEFT JOIN dbo.Users d ON d.Id=r.DeptApprovedBy LEFT JOIN dbo.Users f ON f.Id=r.FinanceApprovedBy WHERE (@status IS NULL OR r.Status=@status) ORDER BY r.Id DESC", new { status }, pageRequest, "CreatedAt Priority", "Id DESC", true);
    }

    public DataTable RequestLines(UserContext ctx, int requestId)
    {
        Require(ctx, "purchasing.view");
        return Db.Table("SELECT l.Id, m.Code, m.Name, m.Unit, l.Quantity, l.EstimatedUnitPrice, l.Quantity*l.EstimatedUnitPrice Total FROM dbo.PurchaseRequestLines l JOIN dbo.Materials m ON m.Id=l.MaterialId WHERE l.RequestId=@requestId", new { requestId });
    }

    /// <summary>Herhangi bir personel kendi birimi adına talep açabilir (tickets/dashboard tabanı); satın alma birimi tüm birimler adına açabilir.</summary>
    public int CreateRequest(UserContext ctx, int orgUnitId, string priority, string justification, IReadOnlyCollection<PurchaseLine> lines)
    {
        if (!ctx.Has("purchasing.create") && ctx.OrgUnitId != orgUnitId) Require(ctx, "purchasing.create");
        if (ctx.IsPatient) throw new ForbiddenException("purchasing.create");
        if (priority is not ("Low" or "Normal" or "High" or "Urgent") || string.IsNullOrWhiteSpace(justification) || justification.Length > 500) throw new ValidationException("err.validation", "Priority", "Justification");
        if (lines == null || lines.Count == 0 || lines.Any(l => l.Quantity <= 0 || l.EstimatedUnitPrice < 0) || lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count) throw new ValidationException("err.validation", "Lines");
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "PurchaseRequests", "RequestNo", "STA");
            var id = c.ExecuteScalar<int>(@"INSERT dbo.PurchaseRequests(RequestNo,OrgUnitId,RequestedBy,Priority,Justification,Status,EstimatedTotal) OUTPUT INSERTED.Id
VALUES(@no,@orgUnitId,@UserId,@priority,@justification,N'Submitted',@total)", new { no, orgUnitId, ctx.UserId, priority, justification, total = lines.Sum(l => l.Quantity * l.EstimatedUnitPrice) }, tx);
            foreach (var l in lines)
                c.Execute("INSERT dbo.PurchaseRequestLines(RequestId,MaterialId,Quantity,EstimatedUnitPrice) VALUES(@id,@MaterialId,@Quantity,@EstimatedUnitPrice)", new { id, l.MaterialId, l.Quantity, l.EstimatedUnitPrice }, tx);
            Audit.Write(ctx, "CreatePurchaseRequest", "PurchaseRequest", id, "Success", null, c, tx);
            return id;
        });
    }

    /// <summary>Birim onayı: purchasing.approve ve talep sahibi olmayan kişi.</summary>
    public void DeptApprove(UserContext ctx, int requestId)
    {
        Require(ctx, "purchasing.approve", "PurchaseRequest", requestId);
        Db.Tx((c, tx) =>
        {
            var r = c.QueryFirstOrDefault<(string Status, int RequestedBy)>("SELECT Status, RequestedBy FROM dbo.PurchaseRequests WITH (UPDLOCK) WHERE Id=@requestId", new { requestId }, tx);
            if (r.Status == null) throw new NotFoundException();
            if (r.Status != "Submitted") throw new MedoraException(r.Status == "Draft" ? "err.approvalChain" : "err.state", r.Status);
            if (r.RequestedBy == ctx.UserId) throw new MedoraException("err.sameApprover");
            c.Execute("UPDATE dbo.PurchaseRequests SET Status=N'DeptApproved', DeptApprovedBy=@UserId, DeptApprovedAt=SYSUTCDATETIME() WHERE Id=@requestId", new { ctx.UserId, requestId }, tx);
            Audit.Write(ctx, "DeptApprovePR", "PurchaseRequest", requestId, "Success", null, c, tx);
        });
    }

    /// <summary>Finans onayı: birim onayı olmadan yapılamaz; talep sahibi veya birim onaylayıcısı yapamaz.</summary>
    public void FinanceApprove(UserContext ctx, int requestId)
    {
        Require(ctx, "finance.approve", "PurchaseRequest", requestId);
        Db.Tx((c, tx) =>
        {
            var r = c.QueryFirstOrDefault<(string Status, int RequestedBy, int? DeptApprovedBy)>("SELECT Status, RequestedBy, DeptApprovedBy FROM dbo.PurchaseRequests WITH (UPDLOCK) WHERE Id=@requestId", new { requestId }, tx);
            if (r.Status == null) throw new NotFoundException();
            if (r.Status == "Submitted") throw new MedoraException("err.approvalChain");
            if (r.Status != "DeptApproved") throw new MedoraException("err.state", r.Status);
            if (r.RequestedBy == ctx.UserId || r.DeptApprovedBy == ctx.UserId) throw new MedoraException("err.sameApprover");
            c.Execute("UPDATE dbo.PurchaseRequests SET Status=N'FinanceApproved', FinanceApprovedBy=@UserId, FinanceApprovedAt=SYSUTCDATETIME() WHERE Id=@requestId", new { ctx.UserId, requestId }, tx);
            Audit.Write(ctx, "FinanceApprovePR", "PurchaseRequest", requestId, "Success", null, c, tx);
        });
    }

    public void Reject(UserContext ctx, int requestId, string reason)
    {
        if (!ctx.Has("purchasing.approve")) Require(ctx, "finance.approve", "PurchaseRequest", requestId);
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("err.validation", "Reason");
        if (Db.Exec("UPDATE dbo.PurchaseRequests SET Status=N'Rejected', RejectedBy=@UserId, RejectedAt=SYSUTCDATETIME(), RejectReason=@reason WHERE Id=@requestId AND Status IN (N'Submitted',N'DeptApproved') AND RequestedBy<>@UserId",
            new { ctx.UserId, requestId, reason }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "RejectPR", "PurchaseRequest", requestId);
    }

    /// <summary>Teklif yalnız finans onaylı talebe girilebilir. Satır fiyatları talepteki her kalem için zorunludur.</summary>
    public int AddQuote(UserContext ctx, int requestId, int supplierId, int deliveryDays, DateTime validUntil, IReadOnlyDictionary<int, decimal> unitPrices)
    {
        Require(ctx, "purchasing.edit", "PurchaseRequest", requestId);
        return Db.Tx((c, tx) =>
        {
            var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.PurchaseRequests WITH (UPDLOCK) WHERE Id=@requestId", new { requestId }, tx) ?? throw new NotFoundException();
            if (st is "Submitted" or "DeptApproved") throw new MedoraException("err.approvalChain");
            if (st != "FinanceApproved") throw new MedoraException("err.state", st);
            var lines = c.Query<(int Id, int Quantity)>("SELECT Id, Quantity FROM dbo.PurchaseRequestLines WHERE RequestId=@requestId", new { requestId }, tx).ToList();
            if (unitPrices == null || lines.Any(l => !unitPrices.ContainsKey(l.Id)) || unitPrices.Values.Any(p => p < 0)) throw new ValidationException("err.validation", "UnitPrice");
            var total = lines.Sum(l => l.Quantity * unitPrices[l.Id]);
            int id;
            try
            {
                id = c.ExecuteScalar<int>("INSERT dbo.SupplierQuotes(RequestId,SupplierId,TotalAmount,DeliveryDays,ValidUntil) OUTPUT INSERTED.Id VALUES(@requestId,@supplierId,@total,@deliveryDays,@v)",
                    new { requestId, supplierId, total, deliveryDays, v = validUntil.Date }, tx);
            }
            catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
            foreach (var l in lines) c.Execute("INSERT dbo.SupplierQuoteLines(QuoteId,RequestLineId,UnitPrice) VALUES(@id,@l,@p)", new { id, l = l.Id, p = unitPrices[l.Id] }, tx);
            Audit.Write(ctx, "AddQuote", "PurchaseRequest", requestId, "Success", "supplier=" + supplierId, c, tx);
            return id;
        });
    }

    public DataTable Quotes(UserContext ctx, int requestId)
    {
        Require(ctx, "purchasing.view");
        return Db.Table("SELECT q.Id, s.Name Supplier, q.TotalAmount, q.DeliveryDays, q.ValidUntil, q.IsSelected FROM dbo.SupplierQuotes q JOIN dbo.Suppliers s ON s.Id=q.SupplierId WHERE q.RequestId=@requestId ORDER BY q.TotalAmount", new { requestId });
    }

    /// <summary>Teklif seçimi ve sipariş: talep başına tek sipariş (benzersiz indeks).</summary>
    public int CreateOrderFromQuote(UserContext ctx, int quoteId, int warehouseId)
    {
        Require(ctx, "purchasing.create");
        try
        {
            return Db.Tx((c, tx) =>
            {
                var q = c.QueryFirstOrDefault<(int RequestId, int SupplierId, decimal TotalAmount, DateTime ValidUntil)>("SELECT RequestId, SupplierId, TotalAmount, ValidUntil FROM dbo.SupplierQuotes WHERE Id=@quoteId", new { quoteId }, tx);
                if (q.RequestId == 0) throw new NotFoundException();
                var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.PurchaseRequests WITH (UPDLOCK) WHERE Id=@r", new { r = q.RequestId }, tx);
                if (st != "FinanceApproved") throw new MedoraException(st is "Submitted" or "DeptApproved" ? "err.approvalChain" : "err.state", st);
                if (q.ValidUntil.Date < DateTime.UtcNow.Date) throw new MedoraException("err.state", "Expired");
                var no = NextNumber(c, tx, "PurchaseOrders", "OrderNo", "SIP");
                var id = c.ExecuteScalar<int>("INSERT dbo.PurchaseOrders(OrderNo,RequestId,SupplierId,WarehouseId,OrderedBy,Total) OUTPUT INSERTED.Id VALUES(@no,@r,@s,@warehouseId,@UserId,@t)",
                    new { no, r = q.RequestId, s = q.SupplierId, warehouseId, ctx.UserId, t = q.TotalAmount }, tx);
                c.Execute(@"INSERT dbo.PurchaseOrderLines(OrderId,MaterialId,Quantity,UnitPrice) SELECT @id, l.MaterialId, l.Quantity, ql.UnitPrice
FROM dbo.SupplierQuoteLines ql JOIN dbo.PurchaseRequestLines l ON l.Id=ql.RequestLineId WHERE ql.QuoteId=@quoteId", new { id, quoteId }, tx);
                c.Execute("UPDATE dbo.SupplierQuotes SET IsSelected=CASE WHEN Id=@quoteId THEN 1 ELSE 0 END WHERE RequestId=@r", new { quoteId, r = q.RequestId }, tx);
                c.Execute("UPDATE dbo.PurchaseRequests SET Status=N'Ordered' WHERE Id=@r", new { r = q.RequestId }, tx);
                Audit.Write(ctx, "CreatePO", "PurchaseOrder", id, "Success", null, c, tx);
                return id;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    public DataTable Orders(UserContext ctx, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "purchasing.view");
        return ListPaging.Read(Db, @"SELECT TOP 500 o.Id, o.OrderNo, o.OrderedAt, s.Name Supplier, w.Name Warehouse, o.Total, o.Status,
 (SELECT SUM(ReceivedQty) FROM dbo.PurchaseOrderLines WHERE OrderId=o.Id) ReceivedQty, (SELECT SUM(Quantity) FROM dbo.PurchaseOrderLines WHERE OrderId=o.Id) OrderedQty
FROM dbo.PurchaseOrders o JOIN dbo.Suppliers s ON s.Id=o.SupplierId JOIN dbo.Warehouses w ON w.Id=o.WarehouseId WHERE (@status IS NULL OR o.Status=@status) ORDER BY o.Id DESC", new { status }, pageRequest, "OrderedAt", "Id DESC", true);
    }

    public DataTable OrderLines(UserContext ctx, int orderId)
    {
        Require(ctx, "purchasing.view");
        return Db.Table("SELECT l.Id, m.Code, m.Name, m.Unit, l.Quantity, l.ReceivedQty, l.Quantity-l.ReceivedQty Remaining, l.UnitPrice FROM dbo.PurchaseOrderLines l JOIN dbo.Materials m ON m.Id=l.MaterialId WHERE l.OrderId=@orderId", new { orderId });
    }

    /// <summary>
    /// Mal kabul: kısmi teslim desteklenir. Kalan miktar aşılamaz; aynı irsaliye no ve aynı idempotency anahtarı ikinci kez işlenmez.
    /// Stok girişi, son birim fiyat, tedarikçi borcu ve gider kaydı aynı transaction'dadır.
    /// </summary>
    public int ReceiveGoods(UserContext ctx, int orderId, string deliveryNoteNo, IReadOnlyCollection<ReceiptLine> lines, Guid idempotencyKey)
    {
        if (!ctx.Has("stock.edit")) Require(ctx, "purchasing.edit", "PurchaseOrder", orderId);
        if (string.IsNullOrWhiteSpace(deliveryNoteNo) || deliveryNoteNo.Length > 30 || lines == null || lines.Count == 0 || lines.Any(l => l.Quantity <= 0) || idempotencyKey == Guid.Empty)
            throw new ValidationException("err.validation", "DeliveryNoteNo", "Lines");
        try
        {
            return Db.Tx((c, tx) =>
            {
                var dup = c.ExecuteScalar<int?>("SELECT Id FROM dbo.GoodsReceipts WHERE IdempotencyKey=@idempotencyKey", new { idempotencyKey }, tx);
                if (dup.HasValue) return dup.Value;
                var o = c.QueryFirstOrDefault<(string Status, int SupplierId, int WarehouseId, int? RequestId)>("SELECT Status, SupplierId, WarehouseId, RequestId FROM dbo.PurchaseOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx);
                if (o.Status == null) throw new NotFoundException();
                if (o.Status is not ("Open" or "PartiallyReceived")) throw new MedoraException("err.state", o.Status);
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.GoodsReceipts WHERE OrderId=@orderId AND DeliveryNoteNo=@deliveryNoteNo", new { orderId, deliveryNoteNo }, tx) > 0) throw new MedoraException("err.duplicateReceipt");
                var no = NextNumber(c, tx, "GoodsReceipts", "ReceiptNo", "MK");
                var rid = c.ExecuteScalar<int>("INSERT dbo.GoodsReceipts(ReceiptNo,OrderId,DeliveryNoteNo,ReceivedBy,Total,IdempotencyKey) OUTPUT INSERTED.Id VALUES(@no,@orderId,@deliveryNoteNo,@UserId,0,@idempotencyKey)",
                    new { no, orderId, deliveryNoteNo, ctx.UserId, idempotencyKey }, tx);
                decimal total = 0;
                foreach (var l in lines)
                {
                    var ol = c.QueryFirstOrDefault<(int MaterialId, int Quantity, int ReceivedQty, decimal UnitPrice)>("SELECT MaterialId, Quantity, ReceivedQty, UnitPrice FROM dbo.PurchaseOrderLines WITH (UPDLOCK) WHERE Id=@OrderLineId AND OrderId=@orderId", new { l.OrderLineId, orderId }, tx);
                    if (ol.MaterialId == 0) throw new ValidationException("err.validation", "OrderLineId");
                    if (l.Quantity > ol.Quantity - ol.ReceivedQty) throw new MedoraException("err.overReceive");
                    c.Execute("UPDATE dbo.PurchaseOrderLines SET ReceivedQty=ReceivedQty+@Quantity WHERE Id=@OrderLineId", new { l.Quantity, l.OrderLineId }, tx);
                    c.Execute("INSERT dbo.GoodsReceiptLines(ReceiptId,OrderLineId,Quantity) VALUES(@rid,@OrderLineId,@Quantity)", new { rid, l.OrderLineId, l.Quantity }, tx);
                    SupplyService.ChangeMaterial(c, tx, o.WarehouseId, ol.MaterialId, l.Quantity, "Receipt", "GoodsReceipt", rid, ctx.UserId, deliveryNoteNo);
                    c.Execute("UPDATE dbo.Materials SET LastUnitPrice=@UnitPrice WHERE Id=@MaterialId", new { ol.UnitPrice, ol.MaterialId }, tx);
                    total += l.Quantity * ol.UnitPrice;
                }
                c.Execute("UPDATE dbo.GoodsReceipts SET Total=@total WHERE Id=@rid", new { total, rid }, tx);
                var remaining = c.ExecuteScalar<int>("SELECT SUM(Quantity-ReceivedQty) FROM dbo.PurchaseOrderLines WHERE OrderId=@orderId", new { orderId }, tx);
                c.Execute("UPDATE dbo.PurchaseOrders SET Status=@s WHERE Id=@orderId", new { s = remaining == 0 ? "Received" : "PartiallyReceived", orderId }, tx);
                if (remaining == 0 && o.RequestId.HasValue) c.Execute("UPDATE dbo.PurchaseRequests SET Status=N'Closed' WHERE Id=@r", new { r = o.RequestId }, tx);
                if (total > 0)
                {
                    c.Execute("INSERT dbo.SupplierLedger(SupplierId,EntryType,Amount,RefType,RefId,Note) VALUES(@s,N'Receipt',@total,N'GoodsReceipt',@rid,@deliveryNoteNo)", new { s = o.SupplierId, total, rid, deliveryNoteNo }, tx);
                    var org = c.ExecuteScalar<int>("SELECT ISNULL((SELECT OrgUnitId FROM dbo.PurchaseRequests WHERE Id=@r),(SELECT Id FROM dbo.OrgUnits WHERE Code=N'ADM-SAT'))", new { r = o.RequestId }, tx);
                    c.Execute("INSERT dbo.Expenses(OrgUnitId,Category,Amount,At,Description,RefType,RefId,Status,CreatedBy) VALUES(@org,N'Satın alma',@total,SYSUTCDATETIME(),@d,N'GoodsReceipt',@rid,N'Approved',@UserId)",
                        new { org, total, d = "Mal kabul " + no, rid, ctx.UserId }, tx);
                }
                Audit.Write(ctx, "GoodsReceipt", "PurchaseOrder", orderId, "Success", no, c, tx);
                return rid;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex))
        {
            var existing = Db.Scalar<int?>("SELECT Id FROM dbo.GoodsReceipts WHERE IdempotencyKey=@idempotencyKey", new { idempotencyKey });
            if (existing.HasValue) return existing.Value;
            throw new MedoraException("err.duplicateReceipt");
        }
    }

    /// <summary>Tedarikçi ödemesi: bakiyeyi aşamaz; cari hesaba alacak kaydı düşülür.</summary>
    public void PaySupplier(UserContext ctx, int supplierId, decimal amount, string note)
    {
        Require(ctx, "finance.approve", "Supplier", supplierId);
        if (amount <= 0) throw new ValidationException("err.validation", "Amount");
        Db.Tx((c, tx) =>
        {
            c.ExecuteScalar<int>("SELECT Id FROM dbo.Suppliers WITH (UPDLOCK) WHERE Id=@supplierId", new { supplierId }, tx);
            var bal = c.ExecuteScalar<decimal>("SELECT Balance FROM dbo.vSupplierBalances WHERE SupplierId=@supplierId", new { supplierId }, tx);
            if (amount > bal) throw new MedoraException("err.overpay", bal.ToString("N2"));
            c.Execute("INSERT dbo.SupplierLedger(SupplierId,EntryType,Amount,Note) VALUES(@supplierId,N'Payment',@amount,@note)", new { supplierId, amount, note }, tx);
            Audit.Write(ctx, "PaySupplier", "Supplier", supplierId, "Success", amount.ToString("0.00"), c, tx);
        });
    }
}
