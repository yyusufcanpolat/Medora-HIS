using Dapper;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

[Collection("db")]
public class OperationsTests
{
    private readonly TestEnv E;
    public OperationsTests(TestEnv env) { E = env; }

    private int FreeBed(string wardType = "General") => E.S.Db.Scalar<int>("SELECT TOP 1 b.Id FROM dbo.Beds b JOIN dbo.Wards w ON w.Id=b.WardId WHERE b.Status=N'Available' AND w.WardType=@wardType ORDER BY NEWID()", new { wardType });

    [Fact]
    public void Medication_and_nursing_task_reject_another_patients_admission()
    {
        var admin = E.Admin;
        var p1 = E.NewPatient(); var p2 = E.NewPatient();
        var admission = E.S.Operations.Admit(E.HeadNurse, p1, FreeBed(), E.Doctor.StaffId.Value, "Outpatient", "Test");
        var medication = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.Medications ORDER BY Id");
        var nurse = E.Nurse.StaffId.Value;
        Assert.Throws<ValidationException>(() => E.S.Clinical.RecordMedicationAdministration(admin, p2, admission, medication, "Test", "PO", null));
        Assert.Throws<ValidationException>(() => E.S.Clinical.AddNurseTask(admin, p2, admission, nurse, "Medication", "Test", DateTime.UtcNow));
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.MedicationAdministrations WHERE PatientId=@p2 AND AdmissionId=@admission", new { p2, admission }));
    }

    [Fact]
    public void Same_bed_cannot_be_assigned_twice_concurrently()
    {
        var doc = E.Doctor; var hn = E.HeadNurse;
        var bed = FreeBed();
        var patients = Enumerable.Range(0, 4).Select(_ => E.NewPatient()).ToArray();
        int ok = 0, taken = 0;
        Parallel.ForEach(patients, p =>
        {
            try { E.S.Operations.Admit(hn, p, bed, doc.StaffId.Value, "Outpatient", "Gözlem"); Interlocked.Increment(ref ok); }
            catch (MedoraException ex) when (ex.Key == "err.bedTaken") { Interlocked.Increment(ref taken); }
        });
        Assert.Equal(1, ok); Assert.Equal(3, taken);
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Admissions WHERE BedId=@bed AND Status=N'Active'", new { bed }));
    }

    [Fact]
    public void Admit_transfer_discharge_flow_bills_and_creates_cleaning()
    {
        _ = E.Cleaner; var cleanerStaff = E.Staff("cleanstaff", "STAFF", "Support", "ADM-TEM");
        var doc = E.Doctor; var hn = E.HeadNurse;
        var pid = E.NewPatient();
        var b1 = FreeBed(); var adm = E.S.Operations.Admit(hn, pid, b1, doc.StaffId.Value, "Outpatient", "Takip");
        Assert.Equal("err.patientAdmitted", Assert.Throws<MedoraException>(() => E.S.Operations.Admit(hn, pid, FreeBed(), doc.StaffId.Value, "Outpatient", "x")).Key);
        var b2 = FreeBed();
        E.S.Operations.TransferBed(hn, adm, b2, "Oda değişimi");
        Assert.Equal("Cleaning", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Beds WHERE Id=@b1", new { b1 }));
        Assert.Throws<ForbiddenException>(() => E.S.Operations.Discharge(hn, adm, "özet")); // hemşire taburcu edemez
        E.S.Operations.Discharge(doc, adm, "Şifa ile taburcu");
        Assert.Equal("Cleaning", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Beds WHERE Id=@b2", new { b2 }));
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.InvoiceLines WHERE RefType=N'Admission' AND RefId=@adm", new { adm }));
        var task = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.CleaningTasks WHERE BedId=@b2 ORDER BY Id DESC", new { b2 });
        var cleaner = E.Cleaner;
        E.S.Admin.CompleteCleaning(cleaner, task);
        E.S.Admin.VerifyCleaning(cleaner, task);
        Assert.Equal("Available", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Beds WHERE Id=@b2", new { b2 }));
    }

    [Fact]
    public void Emergency_triage_and_admit_from_er()
    {
        var er = E.ErDoctor;
        var pid = E.NewPatient();
        var v = E.S.Operations.RegisterEmergency(er, pid, "Ambulance", "Red", "Göğüs ağrısı");
        Assert.Equal("err.duplicate", Assert.Throws<MedoraException>(() => E.S.Operations.RegisterEmergency(er, pid, "WalkIn", "Green", "x")).Key);
        var board = E.S.Operations.EmergencyBoard(er);
        Assert.Equal("Red", board.Rows[0]["TriageCategory"]);
        E.S.Operations.TakeEmergency(er, v);
        // acil hekimi yatış yetkisine (inpatient.create) DoctorCore ile sahip
        E.S.Operations.Disposition(er, v, "Admitted", "Koroner takip", FreeBed("CCU"));
        Assert.Equal("Admitted", E.S.Db.Scalar<string>("SELECT Status FROM dbo.EmergencyVisits WHERE Id=@v", new { v }));
        Assert.NotNull(E.S.Db.Scalar<int?>("SELECT AdmissionId FROM dbo.EmergencyVisits WHERE Id=@v", new { v }));
    }

    [Fact]
    public void Operating_room_overlap_and_checklist_enforced()
    {
        var s = E.Surgeon;
        var room = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.OperatingRooms ORDER BY Id DESC");
        var start = DateTime.UtcNow.Date.AddDays(10).AddHours(8);
        var p1 = E.NewPatient(); var p2 = E.NewPatient();
        var id = E.S.Operations.ScheduleSurgery(s, p1, room, s.StaffId.Value, null, "Laparoskopik kolesistektomi", start, start.AddHours(2));
        Assert.Equal("err.orConflict", Assert.Throws<MedoraException>(() => E.S.Operations.ScheduleSurgery(s, p2, room, s.StaffId.Value, null, "Herni onarımı", start.AddHours(1), start.AddHours(3))).Key);
        E.S.Operations.SetSurgeryStatus(s, id, "Preparing");
        Assert.Throws<MedoraException>(() => E.S.Operations.SetSurgeryStatus(s, id, "InProgress")); // kontrol listesi yok
        E.S.Operations.CompleteChecklist(s, id);
        E.S.Operations.SetSurgeryStatus(s, id, "InProgress");
        E.S.Operations.SetSurgeryStatus(s, id, "Completed");
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.InvoiceLines WHERE RefType=N'Surgery' AND RefId=@id", new { id }));
    }

    [Fact]
    public void Pharmacy_dispenses_fefo_and_never_goes_negative()
    {
        var ph = E.Pharmacist; var doc = E.Doctor;
        var med = E.S.Db.Scalar<int>("INSERT dbo.Medications(Code,Name,Form,Unit,UnitPrice,CriticalLevel) OUTPUT INSERTED.Id VALUES(LEFT(N'T'+REPLACE(CAST(NEWID() AS nvarchar(36)),'-',''),20),N'Test İlacı 500 mg',N'Tablet',N'kutu',10,1)");
        var lateLot = E.S.Supply.ReceiveLot(ph, med, "LATE", DateTime.UtcNow.AddDays(400), 5);
        var earlyLot = E.S.Supply.ReceiveLot(ph, med, "EARLY", DateTime.UtcNow.AddDays(30), 3);
        var pid = E.NewPatient(); E.Appointment(doc, pid, 4, 9, 30);
        var rx = E.S.Clinical.CreatePrescription(doc, pid, null, new[] { new RxItem(med, "1x1", "Günde 1", 10, 6) }, null);
        var item = E.S.Db.Scalar<int>("SELECT Id FROM dbo.PrescriptionItems WHERE PrescriptionId=@rx", new { rx });
        E.S.Supply.Dispense(ph, item, 4);
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT Quantity FROM dbo.MedicationLots WHERE Id=@earlyLot", new { earlyLot }));
        Assert.Equal(4, E.S.Db.Scalar<int>("SELECT Quantity FROM dbo.MedicationLots WHERE Id=@lateLot", new { lateLot }));
        Assert.Equal("PartiallyDispensed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Prescriptions WHERE Id=@rx", new { rx }));
        Assert.Equal("err.overReceive", Assert.Throws<MedoraException>(() => E.S.Supply.Dispense(ph, item, 5)).Key);
        E.S.Supply.Dispense(ph, item, 2);
        Assert.Equal("Dispensed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Prescriptions WHERE Id=@rx", new { rx }));
        var rx2 = E.S.Clinical.CreatePrescription(doc, pid, null, new[] { new RxItem(med, "1x1", "Günde 1", 10, 9) }, null);
        var item2 = E.S.Db.Scalar<int>("SELECT Id FROM dbo.PrescriptionItems WHERE PrescriptionId=@rx2", new { rx2 });
        Assert.Equal("err.stock", Assert.Throws<MedoraException>(() => E.S.Supply.Dispense(ph, item2, 9)).Key);
        Assert.Equal(2, E.S.Db.Scalar<int>("SELECT SUM(Quantity) FROM dbo.MedicationLots WHERE MedicationId=@med", new { med })); // değişmedi
    }

    [Fact]
    public void Purchasing_chain_cannot_skip_steps_and_partial_receipt_is_idempotent()
    {
        var pur = E.Purchaser; var fin = E.FinanceManager; var chief = E.ChiefPhysician; var wh = E.Warehouse;
        var mat = E.S.Db.Scalar<int>("INSERT dbo.Materials(Code,Name,Category,Unit) OUTPUT INSERTED.Id VALUES(LEFT(N'M'+REPLACE(CAST(NEWID() AS nvarchar(36)),'-',''),20),N'Steril eldiven',N'Sarf',N'kutu')");
        var sup = E.S.Purchasing.AddSupplier(pur, "Test Medikal " + Guid.NewGuid().ToString("N")[..6], "1234567890", "Sarf", null, null, null, "İstanbul");
        var req = E.S.Purchasing.CreateRequest(pur, E.Org("ADM-SAT"), "Normal", "Aylık ihtiyaç", new[] { new PurchaseLine(mat, 100, 50m) });
        Assert.Throws<ForbiddenException>(() => E.S.Purchasing.DeptApprove(pur, req)); // satın alma kendi talebini onaylayamaz
        Assert.Equal("err.approvalChain", Assert.Throws<MedoraException>(() => E.S.Purchasing.FinanceApprove(fin, req)).Key);
        Assert.Equal("err.approvalChain", Assert.Throws<MedoraException>(() => E.S.Purchasing.AddQuote(pur, req, sup, 5, DateTime.UtcNow.AddDays(10), new Dictionary<int, decimal>())).Key);
        E.S.Purchasing.DeptApprove(chief, req);
        E.S.Purchasing.FinanceApprove(fin, req);
        var line = E.S.Db.Scalar<int>("SELECT Id FROM dbo.PurchaseRequestLines WHERE RequestId=@req", new { req });
        var q = E.S.Purchasing.AddQuote(pur, req, sup, 5, DateTime.UtcNow.AddDays(10), new Dictionary<int, decimal> { [line] = 45m });
        var whId = E.S.Db.Scalar<int>("SELECT Id FROM dbo.Warehouses WHERE Code=N'MRK'");
        var po = E.S.Purchasing.CreateOrderFromQuote(pur, q, whId);
        Assert.Equal("err.state", Assert.Throws<MedoraException>(() => E.S.Purchasing.CreateOrderFromQuote(pur, q, whId)).Key);
        var pol = E.S.Db.Scalar<int>("SELECT Id FROM dbo.PurchaseOrderLines WHERE OrderId=@po", new { po });
        var key = Guid.NewGuid();
        var r1 = E.S.Purchasing.ReceiveGoods(wh, po, "IRS-1", new[] { new ReceiptLine(pol, 60) }, key);
        Assert.Equal(r1, E.S.Purchasing.ReceiveGoods(wh, po, "IRS-1", new[] { new ReceiptLine(pol, 60) }, key)); // aynı anahtar: tekrar işlenmez
        Assert.Equal("err.duplicateReceipt", Assert.Throws<MedoraException>(() => E.S.Purchasing.ReceiveGoods(wh, po, "IRS-1", new[] { new ReceiptLine(pol, 10) }, Guid.NewGuid())).Key);
        Assert.Equal("err.overReceive", Assert.Throws<MedoraException>(() => E.S.Purchasing.ReceiveGoods(wh, po, "IRS-2", new[] { new ReceiptLine(pol, 41) }, Guid.NewGuid())).Key);
        Assert.Equal("PartiallyReceived", E.S.Db.Scalar<string>("SELECT Status FROM dbo.PurchaseOrders WHERE Id=@po", new { po }));
        E.S.Purchasing.ReceiveGoods(wh, po, "IRS-2", new[] { new ReceiptLine(pol, 40) }, Guid.NewGuid());
        Assert.Equal("Received", E.S.Db.Scalar<string>("SELECT Status FROM dbo.PurchaseOrders WHERE Id=@po", new { po }));
        Assert.Equal(100, E.S.Db.Scalar<int>("SELECT Quantity FROM dbo.StockItems WHERE MaterialId=@mat AND WarehouseId=@whId", new { mat, whId }));
        Assert.Equal(4500m, E.S.Db.Scalar<decimal>("SELECT Balance FROM dbo.vSupplierBalances WHERE SupplierId=@sup", new { sup }));
        Assert.Equal("Closed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.PurchaseRequests WHERE Id=@req", new { req }));
        Assert.Equal("err.overpay", Assert.Throws<MedoraException>(() => E.S.Purchasing.PaySupplier(fin, sup, 5000m, null)).Key);
        E.S.Purchasing.PaySupplier(fin, sup, 4500m, "Havale");
        Assert.Equal(0m, E.S.Db.Scalar<decimal>("SELECT Balance FROM dbo.vSupplierBalances WHERE SupplierId=@sup", new { sup }));
    }

    [Fact]
    public void Stock_count_adjusts_and_requires_second_person()
    {
        var wh = E.Warehouse; var adm = E.Admin;
        var mat = E.S.Db.Scalar<int>("INSERT dbo.Materials(Code,Name,Category,Unit) OUTPUT INSERTED.Id VALUES(LEFT(N'C'+REPLACE(CAST(NEWID() AS nvarchar(36)),'-',''),20),N'Gazlı bez',N'Sarf',N'paket')");
        var lab = E.S.Db.Scalar<int>("SELECT Id FROM dbo.Warehouses WHERE Code=N'LABD'");
        E.S.Supply.ManualIn(wh, lab, mat, 20, "Açılış");
        Assert.Equal("err.stock", Assert.Throws<MedoraException>(() => E.S.Supply.Issue(wh, lab, mat, 21, null)).Key);
        var cnt = E.S.Supply.OpenCount(wh, lab, "Yıl sonu");
        foreach (System.Data.DataRow r in E.S.Supply.CountLines(wh, cnt).Rows)
            E.S.Supply.EnterCount(wh, cnt, (int)r["Id"], (string)r["Name"] == "Gazlı bez" ? 17 : Convert.ToInt32(r["SystemQty"]));
        E.S.Supply.SubmitCount(wh, cnt);
        Assert.Equal("err.sameApprover", Assert.Throws<MedoraException>(() => E.S.Supply.ApproveCount(wh, cnt)).Key);
        E.S.Supply.ApproveCount(adm, cnt);
        Assert.Equal(17, E.S.Db.Scalar<int>("SELECT Quantity FROM dbo.StockItems WHERE MaterialId=@mat AND WarehouseId=@lab", new { mat, lab }));
    }

    [Fact]
    public void Special_units_enforce_their_rules()
    {
        var hn = E.Staff("chemonurse","HEAD_NURSE","Nurse","SVC-KEM"); var ph = E.Pharmacist; var doc = E.Doctor;
        var pid = E.NewPatient();
        var chemo = E.S.Units.PlanChemo(hn, pid, doc.StaffId.Value, "FOLFOX", 1, DateTime.UtcNow.AddDays(1), "K-3");
        Assert.Throws<MedoraException>(() => E.S.Units.AdministerChemo(hn, chemo, null)); // eczane doğrulaması yok
        Assert.Throws<ForbiddenException>(() => E.S.Units.VerifyChemo(hn, chemo));
        E.S.Units.VerifyChemo(ph, chemo);
        E.S.Units.AdministerChemo(hn, chemo, "Sorunsuz");
        var sterile=E.Staff("sterilenurse","HEAD_NURSE","Nurse","SVC-STER");
        var batch = E.S.Units.StartSterilization(sterile, "Laparotomi seti", "Steam", "OTK-1");
        E.S.Units.AdvanceSterilization(sterile, batch); E.S.Units.AdvanceSterilization(sterile, batch);
        E.S.Units.AdvanceSterilization(sterile, batch, "Fail");
        Assert.Equal("Recalled", E.S.Db.Scalar<string>("SELECT Status FROM dbo.SterilizationBatches WHERE Id=@batch", new { batch }));
        Assert.ThrowsAny<Microsoft.Data.SqlClient.SqlException>(() => E.S.Db.Exec("UPDATE dbo.SterilizationBatches SET Status=N'Released' WHERE Id=@batch", new { batch }));
        var bloodStaff=E.Staff("bloodtech","LAB_TECH","Technician","SVC-KAN");
        var blood = E.S.Units.AddBloodUnit(bloodStaff, "RBC", "0-", 300, DateTime.UtcNow.AddDays(-50), DateTime.UtcNow.AddDays(-1));
        E.S.Units.SetBloodStatus(bloodStaff, blood, "Available");
        Assert.Throws<MedoraException>(() => E.S.Units.SetBloodStatus(bloodStaff, blood, "Reserved", pid, "Uyumlu"));
        Assert.True(E.S.Units.ExpireBloodUnits() >= 1);
    }
}
