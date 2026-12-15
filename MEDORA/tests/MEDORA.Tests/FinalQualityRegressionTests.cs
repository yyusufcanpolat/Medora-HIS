using System.Data;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;

namespace MEDORA.Tests;

[Collection("db")]
public sealed class FinalQualityRegressionTests
{
    private readonly TestEnv E;
    public FinalQualityRegressionTests(TestEnv env) { E = env; }

    [Fact]
    public void Physician_lookup_shows_assignment_before_and_after_creation()
    {
        var doctor = E.Staff("qualitylookup", "DOCTOR", "Doctor", "CLN-KARD", "KARD");
        var id = doctor.StaffId.Value;
        DataRow Find() => Lookups.Load(E.S, E.Admin, LookupKind.DoctorWithoutAssistant, "qualitylookup")
            .Rows.Cast<DataRow>().Single(r => (int)r["Id"] == id);
        Assert.False((bool)Find()["HasAssistant"]);
        E.S.Accounts.CreateDoctorAssistant(E.Admin, id, "Kalite", "Asistani");
        Assert.True((bool)Find()["HasAssistant"]);
        Assert.ThrowsAny<MedoraException>(() => E.S.Accounts.CreateDoctorAssistant(E.Admin, id, "Ikinci", "Asistan"));
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.DoctorAssistants WHERE DoctorId=@id", new { id }));
    }

    [Fact]
    public void Vital_record_cannot_reference_another_patients_exam()
    {
        var doctor = E.Staff("qualityvitals", "DOCTOR", "Doctor", "CLN-KARD", "KARD");
        var p1 = E.NewPatient(); var p2 = E.NewPatient();
        var a1 = E.Appointment(doctor, p1, 3, 9, 0);
        E.Appointment(doctor, p2, 3, 9, 15);
        var exam = E.S.Clinical.StartExam(doctor, p1, a1);
        Assert.Throws<ValidationException>(() => E.S.Clinical.RecordVitals(doctor, new VitalsInput { PatientId=p2, ExamId=exam, Pulse=80 }));
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Vitals WHERE PatientId=@p2 AND ExamId=@exam",new {p2,exam}));
    }

    [Fact]
    public void Payment_retry_key_cannot_be_reused_with_changed_amount()
    {
        var patient = E.NewPatient(); var acc = E.Accountant;
        var invoice = E.S.Finance.AddManualCharge(acc, patient, "MUA-KARD", 1, null);
        var key = Guid.NewGuid();
        var id = E.S.Finance.Pay(acc, invoice, 10m, "Cash", key);
        Assert.Equal(id, E.S.Finance.Pay(acc, invoice, 10m, "Cash", key));
        Assert.Throws<ValidationException>(() => E.S.Finance.Pay(acc, invoice, 11m, "Cash", key));
        Assert.Equal(10m, E.S.Db.Scalar<decimal>("SELECT PaidAmount FROM dbo.Invoices WHERE Id=@invoice",new {invoice}));
    }

    [Fact]
    public void Unknown_sort_column_falls_back_to_valid_query_order()
    {
        var table = ListPaging.Read(E.S.Db, "SELECT Id,NameTr FROM dbo.Specialties ORDER BY Id", null,
            new ListPageRequest("qualitySort",1,25,SortColumn:"DoesNotExist"), "Id NameTr", "Id ASC",false);
        Assert.NotEmpty(table.Rows.Cast<DataRow>());
        Assert.Equal(25,table.Rows.Count);
    }
}
