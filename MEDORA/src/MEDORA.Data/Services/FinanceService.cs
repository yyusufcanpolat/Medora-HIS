using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Hizmet tarifesi, hasta faturası, kurum/hasta payı, tahsilat (idempotent), iade, iptal, bütçe ve gider.
/// Klinik işlemler (muayene imzası, tahlil, görüntüleme, yatış) faturaya AddCharge ile bağlanır; aynı referans iki kez faturalanamaz.
/// </summary>
public sealed class FinanceService : ServiceBase
{
    public FinanceService(Db db, AuditService audit) : base(db, audit) { }

    /// <summary>
    /// Hastanın açık (tahsilatı başlamamış) faturasına satır ekler; yoksa yeni fatura açar. Kurum katkı payını yeniden hesaplar.
    /// Aynı (RefType, RefId) için ikinci satır benzersiz indeks ile engellenir ve sessizce yok sayılır.
    /// </summary>
    public static int AddCharge(SqlConnection c, SqlTransaction tx, int patientId, string tariffCode, decimal? price, int qty, string refType, int? refId, int? userId, string description = null)
    {
        var t = c.QueryFirstOrDefault<(int Id, string NameTr, decimal Price)>("SELECT Id, NameTr, Price FROM dbo.ServiceTariffs WHERE Code=@tariffCode AND IsActive=1", new { tariffCode }, tx);
        if (t.Id == 0) throw new MedoraException("err.validation");
        if (refType != null && refId != null)
        {
            var existing = c.ExecuteScalar<int?>("SELECT InvoiceId FROM dbo.InvoiceLines WHERE RefType=@refType AND RefId=@refId", new { refType, refId }, tx);
            if (existing.HasValue) return existing.Value;
        }
        var invoiceId = c.ExecuteScalar<int?>(@"SELECT TOP 1 Id FROM dbo.Invoices WITH (UPDLOCK, HOLDLOCK)
WHERE PatientId=@patientId AND Status=N'Open' AND PaidAmount=0 AND IssuedAt >= DATEADD(day,-1,SYSUTCDATETIME()) ORDER BY Id DESC", new { patientId }, tx);
        if (invoiceId == null)
        {
            var inst = c.ExecuteScalar<int?>("SELECT InstitutionId FROM dbo.Patients WHERE Id=@patientId", new { patientId }, tx);
            var no = NextNumber(c, tx, "Invoices", "InvoiceNo", "FT");
            invoiceId = c.ExecuteScalar<int>(@"INSERT dbo.Invoices(InvoiceNo,PatientId,InstitutionId,Total,InstitutionShare,PatientShare,CreatedBy)
OUTPUT INSERTED.Id VALUES(@no,@patientId,@inst,0,0,0,@userId)", new { no, patientId, inst, userId }, tx);
        }
        c.Execute(@"INSERT dbo.InvoiceLines(InvoiceId,TariffId,Description,Quantity,UnitPrice,RefType,RefId) VALUES(@invoiceId,@tid,@desc,@qty,@price,@refType,@refId)",
            new { invoiceId, tid = t.Id, desc = description ?? t.NameTr, qty, price = price ?? t.Price, refType, refId }, tx);
        Recalculate(c, tx, invoiceId.Value);
        return invoiceId.Value;
    }

    /// <summary>Toplam = satırlar; kurum payı = toplam × anlaşma oranı (kuruşa yuvarlanır); hasta payı = kalan.</summary>
    public static void Recalculate(SqlConnection c, SqlTransaction tx, int invoiceId)
    {
        c.Execute(@"
DECLARE @total decimal(18,2) = (SELECT ISNULL(SUM(LineTotal),0) FROM dbo.InvoiceLines WHERE InvoiceId=@invoiceId);
DECLARE @cov decimal(5,2) = ISNULL((SELECT i.CoveragePercent FROM dbo.Invoices v JOIN dbo.Institutions i ON i.Id=v.InstitutionId WHERE v.Id=@invoiceId AND i.IsActive=1),0);
DECLARE @inst decimal(18,2) = ROUND(@total * @cov / 100.0, 2);
UPDATE dbo.Invoices SET Total=@total, InstitutionShare=@inst, PatientShare=@total-@inst WHERE Id=@invoiceId;", new { invoiceId }, tx);
    }

    public static decimal Share(decimal total, decimal coveragePercent) => Math.Round(total * coveragePercent / 100m, 2, MidpointRounding.AwayFromZero);

    public DataTable Tariffs(UserContext ctx, string search = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "finance.view");
        return ListPaging.Read(Db, "SELECT Id, Code, NameTr, NameEn, Category, Price, IsActive FROM dbo.ServiceTariffs WHERE (@s IS NULL OR Code LIKE @s OR NameTr LIKE @s OR NameEn LIKE @s) ORDER BY Category, Code",
            new { s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "Category, Code", false);
    }

    public void UpdateTariffPrice(UserContext ctx, int tariffId, decimal price, bool active)
    {
        Require(ctx, "finance.edit");
        if (price < 0 || price > 10_000_000) throw new ValidationException("err.validation", "Price");
        if (Db.Exec("UPDATE dbo.ServiceTariffs SET Price=@price, IsActive=@active WHERE Id=@tariffId", new { tariffId, price, active }) == 0) throw new NotFoundException();
        Audit.Write(ctx, "UpdateTariff", "Tariff", tariffId, "Success", $"price={price}");
    }

    public DataTable Invoices(UserContext ctx, DateTime? fromUtc, DateTime? toUtc, string status = null, string search = null, int top = 500, ListPageRequest pageRequest = null)
    {
        Require(ctx, "finance.view");
        return ListPaging.Read(Db, @"SELECT TOP (@top) v.Id, v.InvoiceNo, v.IssuedAt, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, i.Name Institution,
v.Total, v.InstitutionShare, v.PatientShare, v.PaidAmount, v.Total - v.PaidAmount Remaining, v.Status
FROM dbo.Invoices v JOIN dbo.Patients p ON p.Id=v.PatientId LEFT JOIN dbo.Institutions i ON i.Id=v.InstitutionId
WHERE (@fromUtc IS NULL OR v.IssuedAt>=@fromUtc) AND (@toUtc IS NULL OR v.IssuedAt<@toUtc) AND (@status IS NULL OR v.Status=@status)
  AND (@s IS NULL OR v.InvoiceNo LIKE @s OR p.PatientNo LIKE @s OR p.LastName LIKE @s OR p.FirstName LIKE @s)
ORDER BY v.IssuedAt DESC, v.Id DESC", new { top, fromUtc, toUtc, status, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "IssuedAt", "IssuedAt DESC", true);
    }

    public dynamic Invoice(UserContext ctx, int invoiceId)
    {
        var v = Db.One<dynamic>(@"SELECT v.*, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, i.Name Institution, i.CoveragePercent
FROM dbo.Invoices v JOIN dbo.Patients p ON p.Id=v.PatientId LEFT JOIN dbo.Institutions i ON i.Id=v.InstitutionId WHERE v.Id=@invoiceId", new { invoiceId }) ?? throw new NotFoundException();
        if (ctx.IsPatient) { if (ctx.PatientId != (int)v.PatientId) Deny(ctx, "invoice", "Invoice", invoiceId); }
        else Require(ctx, "finance.view", "Invoice", invoiceId);
        return v;
    }

    public DataTable InvoiceLines(UserContext ctx, int invoiceId)
    {
        Invoice(ctx, invoiceId);
        return Db.Table("SELECT Id, Description, Quantity, UnitPrice, LineTotal, RefType, RefId FROM dbo.InvoiceLines WHERE InvoiceId=@invoiceId ORDER BY Id", new { invoiceId });
    }

    public DataTable Payments(UserContext ctx, int invoiceId)
    {
        Invoice(ctx, invoiceId);
        return Db.Table("SELECT p.Id, p.At, p.Amount, p.Method, p.IsRefund, p.Note, u.Username FROM dbo.Payments p LEFT JOIN dbo.Users u ON u.Id=p.ByUserId WHERE p.InvoiceId=@invoiceId ORDER BY p.At", new { invoiceId });
    }

    public DataTable PatientInvoices(UserContext ctx, int patientId)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != patientId) Deny(ctx, "invoices", "Patient", patientId); }
        else Require(ctx, "finance.view", "Patient", patientId);
        return Db.Table("SELECT Id, InvoiceNo, IssuedAt, Total, InstitutionShare, PatientShare, PaidAmount, Total-PaidAmount Remaining, Status FROM dbo.Invoices WHERE PatientId=@patientId AND Status<>N'Cancelled' ORDER BY IssuedAt DESC", new { patientId });
    }

    /// <summary>Elle hizmet satırı ekleme (vezne). Kapalı/ödenmiş faturaya satır eklenmez.</summary>
    public int AddManualCharge(UserContext ctx, int patientId, string tariffCode, int qty, string note)
    {
        Require(ctx, "finance.create", "Patient", patientId);
        if (qty is < 1 or > 1000) throw new ValidationException("err.validation", "Quantity");
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@patientId AND IsActive=1", new { patientId }) == 0) throw new NotFoundException();
        return Db.Tx((c, tx) =>
        {
            var id = AddCharge(c, tx, patientId, tariffCode, null, qty, null, null, ctx.UserId, string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(200, note.Trim().Length)]);
            Audit.Write(ctx, "AddCharge", "Invoice", id, "Success", tariffCode, c, tx);
            return id;
        });
    }

    /// <summary>
    /// Tahsilat. Aynı idempotency anahtarıyla tekrar gönderilirse ikinci kez kaydedilmez (çift tıklama / yeniden deneme).
    /// Kalan tutarı aşan tahsilat reddedilir. Kurum payı "Institution" yöntemiyle tahsil edilir.
    /// </summary>
    public int Pay(UserContext ctx, int invoiceId, decimal amount, string method, Guid idempotencyKey, string note = null)
    {
        Require(ctx, "finance.create", "Invoice", invoiceId);
        if (amount <= 0 || decimal.Round(amount, 2) != amount) throw new ValidationException("err.validation", "Amount");
        if (method is not ("Cash" or "Card" or "Transfer" or "Institution")) throw new ValidationException("err.validation", "Method");
        if (idempotencyKey == Guid.Empty) throw new ValidationException("err.validation", "IdempotencyKey");
        try
        {
            return Db.Tx((c, tx) =>
            {
                var dup = ExistingPayment(c,tx,idempotencyKey,invoiceId,amount,method,false);
                if (dup.HasValue) return dup.Value;
                var v = c.QueryFirstOrDefault<(decimal Total, decimal Paid, string Status, decimal Inst)>("SELECT Total, PaidAmount, Status, InstitutionShare FROM dbo.Invoices WITH (UPDLOCK) WHERE Id=@invoiceId", new { invoiceId }, tx);
                if (v.Status == null) throw new NotFoundException();
                if (v.Status is "Cancelled" or "Refunded" or "Paid") throw new MedoraException("err.state", v.Status);
                var remaining = v.Total - v.Paid;
                if (amount > remaining) throw new MedoraException("err.overpay", remaining.ToString("N2"));
                var id = c.ExecuteScalar<int>(@"INSERT dbo.Payments(InvoiceId,Amount,Method,ByUserId,Note,IdempotencyKey) OUTPUT INSERTED.Id VALUES(@invoiceId,@amount,@method,@UserId,@note,@idempotencyKey)",
                    new { invoiceId, amount, method, ctx.UserId, note, idempotencyKey }, tx);
                c.Execute(@"UPDATE dbo.Invoices SET PaidAmount=PaidAmount+@amount, Status=CASE WHEN PaidAmount+@amount>=Total THEN N'Paid' ELSE N'PartiallyPaid' END WHERE Id=@invoiceId", new { invoiceId, amount }, tx);
                Audit.Write(ctx, "Payment", "Invoice", invoiceId, "Success", $"{amount:0.00} {method}", c, tx);
                return id;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex))
        {
            using var c = Db.Open();
            var dup = ExistingPayment(c,null,idempotencyKey,invoiceId,amount,method,false);
            if (dup.HasValue) return dup.Value;
            throw;
        }
    }

    /// <summary>İade: yalnız onay yetkisi; ödenen tutarı aşamaz; gerekçe zorunlu.</summary>
    public int Refund(UserContext ctx, int invoiceId, decimal amount, string reason, Guid idempotencyKey)
    {
        Require(ctx, "finance.approve", "Invoice", invoiceId);
        if (amount <= 0 || decimal.Round(amount,2)!=amount || idempotencyKey==Guid.Empty || string.IsNullOrWhiteSpace(reason)) throw new ValidationException("err.validation", "Amount", "Reason");
        return Db.Tx((c, tx) =>
        {
            var dup = ExistingPayment(c,tx,idempotencyKey,invoiceId,-amount,"Transfer",true);
            if (dup.HasValue) return dup.Value;
            var paid = c.ExecuteScalar<decimal?>("SELECT PaidAmount FROM dbo.Invoices WITH (UPDLOCK) WHERE Id=@invoiceId", new { invoiceId }, tx) ?? throw new NotFoundException();
            if (amount > paid) throw new MedoraException("err.overpay", paid.ToString("N2"));
            var id = c.ExecuteScalar<int>(@"INSERT dbo.Payments(InvoiceId,Amount,Method,IsRefund,ByUserId,Note,IdempotencyKey) OUTPUT INSERTED.Id VALUES(@invoiceId,-@amount,N'Transfer',1,@UserId,@reason,@idempotencyKey)",
                new { invoiceId, amount, ctx.UserId, reason, idempotencyKey }, tx);
            c.Execute(@"UPDATE dbo.Invoices SET PaidAmount=PaidAmount-@amount, Status=CASE WHEN PaidAmount-@amount=0 THEN N'Refunded' ELSE N'PartiallyPaid' END WHERE Id=@invoiceId", new { invoiceId, amount }, tx);
            Audit.Write(ctx, "Refund", "Invoice", invoiceId, "Success", $"{amount:0.00}", c, tx);
            return id;
        });
    }

    private static int? ExistingPayment(SqlConnection c, SqlTransaction tx, Guid key, int invoiceId, decimal amount, string method, bool refund)
    {
        var prior = c.QueryFirstOrDefault<(int Id,int InvoiceId,decimal Amount,string Method,bool IsRefund)>("SELECT Id,InvoiceId,Amount,Method,IsRefund FROM dbo.Payments WITH(UPDLOCK,HOLDLOCK) WHERE IdempotencyKey=@key",new {key},tx);
        if (prior.Id==0) return null;
        if (prior.InvoiceId!=invoiceId || prior.Amount!=amount || prior.Method!=method || prior.IsRefund!=refund) throw new ValidationException("err.validation","IdempotencyKey");
        return prior.Id;
    }

    public void Cancel(UserContext ctx, int invoiceId, string reason)
    {
        Require(ctx, "finance.delete", "Invoice", invoiceId);
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("err.validation", "Reason");
        Db.Tx((c, tx) =>
        {
            var v = c.QueryFirstOrDefault<(string Status, decimal Paid)>("SELECT Status, PaidAmount FROM dbo.Invoices WITH (UPDLOCK) WHERE Id=@invoiceId", new { invoiceId }, tx);
            if (v.Status == null) throw new NotFoundException();
            if (v.Paid != 0 || v.Status is "Cancelled") throw new MedoraException("err.state", v.Status);
            c.Execute("UPDATE dbo.Invoices SET Status=N'Cancelled', CancelReason=@reason WHERE Id=@invoiceId", new { invoiceId, reason }, tx);
            Audit.Write(ctx, "CancelInvoice", "Invoice", invoiceId, "Success", null, c, tx);
        });
    }

    public dynamic Summary(UserContext ctx, DateTime fromUtc, DateTime toUtc)
    {
        Require(ctx, "finance.view");
        return Db.One<dynamic>(@"SELECT
 (SELECT ISNULL(SUM(Total),0) FROM dbo.Invoices WHERE Status<>N'Cancelled' AND IssuedAt>=@fromUtc AND IssuedAt<@toUtc) Billed,
 (SELECT ISNULL(SUM(Amount),0) FROM dbo.Payments WHERE At>=@fromUtc AND At<@toUtc) Collected,
 (SELECT ISNULL(SUM(Total-PaidAmount),0) FROM dbo.Invoices WHERE Status IN (N'Open',N'PartiallyPaid')) Receivable,
 (SELECT ISNULL(SUM(Amount),0) FROM dbo.Expenses WHERE Status=N'Approved' AND At>=@fromUtc AND At<@toUtc) Expenses,
 (SELECT COUNT(*) FROM dbo.Invoices WHERE IssuedAt>=@fromUtc AND IssuedAt<@toUtc) InvoiceCount", new { fromUtc, toUtc });
    }

    public DataTable DailyRevenue(UserContext ctx, int days)
    {
        Require(ctx, "finance.view");
        return Db.Table(@"SELECT CAST(At AS date) Day, SUM(Amount) Amount FROM dbo.Payments WHERE At >= DATEADD(day,-@days,CAST(SYSUTCDATETIME() AS date)) GROUP BY CAST(At AS date) ORDER BY Day", new { days });
    }

    public DataTable BudgetStatus(UserContext ctx, int year, ListPageRequest pageRequest = null)
    {
        Require(ctx, "finance.view");
        return ListPaging.Read(Db, @"SELECT o.Code, o.NameTr, o.NameEn, b.Amount Budget,
 ISNULL((SELECT SUM(e.Amount) FROM dbo.Expenses e WHERE e.OrgUnitId=o.Id AND e.Status=N'Approved' AND YEAR(e.At)=@year),0) Spent
FROM dbo.Budgets b JOIN dbo.OrgUnits o ON o.Id=b.OrgUnitId WHERE b.FiscalYear=@year ORDER BY o.SortOrder, o.Code", new { year }, pageRequest, "", "Code", false, key: "Code");
    }

    public void SetBudget(UserContext ctx, int orgUnitId, int year, decimal amount)
    {
        Require(ctx, "finance.approve", "Budget", orgUnitId);
        if (amount < 0 || year < 2000 || year > 2100) throw new ValidationException();
        Db.Exec(@"MERGE dbo.Budgets t USING (SELECT @orgUnitId o, @year y) s ON t.OrgUnitId=s.o AND t.FiscalYear=s.y
WHEN MATCHED THEN UPDATE SET Amount=@amount WHEN NOT MATCHED THEN INSERT(OrgUnitId,FiscalYear,Amount) VALUES(@orgUnitId,@year,@amount);", new { orgUnitId, year, amount });
        Audit.Write(ctx, "SetBudget", "Budget", orgUnitId, "Success", $"{year}:{amount:0.00}");
    }

    public int AddExpense(UserContext ctx, int orgUnitId, string category, decimal amount, DateTime atUtc, string description, string refType = null, int? refId = null)
    {
        Require(ctx, "finance.create");
        if (amount <= 0 || string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        var id = Db.Scalar<int>(@"INSERT dbo.Expenses(OrgUnitId,Category,Amount,At,Description,RefType,RefId,Status,CreatedBy) OUTPUT INSERTED.Id
VALUES(@orgUnitId,@category,@amount,@atUtc,@description,@refType,@refId,N'Pending',@UserId)", new { orgUnitId, category, amount, atUtc, description, refType, refId, ctx.UserId });
        Audit.Write(ctx, "AddExpense", "Expense", id);
        return id;
    }

    public void DecideExpense(UserContext ctx, int expenseId, bool approve)
    {
        Require(ctx, "finance.approve", "Expense", expenseId);
        var by = Db.Scalar<int?>("SELECT CreatedBy FROM dbo.Expenses WHERE Id=@expenseId AND Status=N'Pending'", new { expenseId });
        if (by == null) throw new NotFoundException();
        if (by == ctx.UserId) throw new MedoraException("err.sameApprover");
        Db.Tx((c,tx) => {
            if (c.Execute("UPDATE dbo.Expenses SET Status=@st, DecidedBy=@UserId, DecidedAt=SYSUTCDATETIME() WHERE Id=@expenseId AND Status=N'Pending'", new { expenseId, st = approve ? "Approved" : "Rejected", ctx.UserId },tx)!=1) throw new ConcurrencyException();
            Audit.Write(ctx, approve ? "ApproveExpense" : "RejectExpense", "Expense", expenseId,"Success",null,c,tx);
        });
    }

    public DataTable Expenses(UserContext ctx, DateTime fromUtc, DateTime toUtc, ListPageRequest pageRequest = null)
    {
        Require(ctx, "finance.view");
        return ListPaging.Read(Db, @"SELECT e.Id, e.At, o.NameTr Unit, e.Category, e.Amount, e.Description, e.Status, u.Username DecidedBy, e.DecidedAt FROM dbo.Expenses e JOIN dbo.OrgUnits o ON o.Id=e.OrgUnitId LEFT JOIN dbo.Users u ON u.Id=e.DecidedBy
WHERE e.At>=@fromUtc AND e.At<@toUtc ORDER BY e.At DESC", new { fromUtc, toUtc }, pageRequest, "At", "At DESC", true);
    }

    public DataTable InstitutionReceivables(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "finance.view");
        return ListPaging.Read(Db, @"SELECT i.Name, i.CoveragePercent, COUNT(v.Id) Invoices, ISNULL(SUM(v.InstitutionShare),0) InstitutionShare
FROM dbo.Institutions i LEFT JOIN dbo.Invoices v ON v.InstitutionId=i.Id AND v.Status<>N'Cancelled' GROUP BY i.Name, i.CoveragePercent ORDER BY i.Name", null, pageRequest, "", "Name, CoveragePercent", false, key: "Name");
    }
}
