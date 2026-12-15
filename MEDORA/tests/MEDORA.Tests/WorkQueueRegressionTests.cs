using System.Data;
using MEDORA.Data.Workspace;

namespace MEDORA.Tests;
public class WorkQueueRegressionTests
{
    [Theory]
    [InlineData("appointments","Completed",true)]
    [InlineData("appointments","InExam",false)]
    [InlineData("apptRequests","Confirmed",true)]
    [InlineData("apptRequests","AwaitingCall",false)]
    [InlineData("nurseTasks","Skipped",true)]
    [InlineData("unit.pathology","Received",false)]
    [InlineData("decisions","Approved",false)]
    [InlineData("cleaning","Done",false)]
    [InlineData("invoices","Refunded",true)]
    public void State_is_classified_in_module_context(string code,string status,bool done)
    {
        var t=new DataTable(); t.Columns.Add("Status",typeof(string)); var r=t.Rows.Add(status);
        var v=new ViewDef {Code=code}; Assert.Equal(done,WorkQueue.IsDone(v,r));
        var counts=WorkQueue.Count(v,t,DateTime.UtcNow); Assert.Equal(done?0:1,counts.Pending);
    }
    [Fact]
    public void Appointment_completion_removes_pending_and_overdue()
    {
        var t=new DataTable();t.Columns.Add("Status",typeof(string));t.Columns.Add("StartAt",typeof(DateTime));
        var now=DateTime.UtcNow;var r=t.Rows.Add("Scheduled",now.AddHours(-2)); var v=new ViewDef {Code="appointments"};
        Assert.Equal(new WorkQueue.Counts(1,1,0),WorkQueue.Count(v,t,now));
        r["Status"]="Completed";Assert.Equal(new WorkQueue.Counts(0,0,1),WorkQueue.Count(v,t,now));
    }
    [Fact]
    public void Future_regular_appointment_is_not_an_alert()
    {
        var t=new DataTable();t.Columns.Add("Status",typeof(string));t.Columns.Add("StartAt",typeof(DateTime));
        var now=DateTime.UtcNow;var r=t.Rows.Add("Scheduled",now.AddDays(1));var v=new ViewDef {Code="appointments"};
        Assert.False(WorkQueue.NeedsAttention(v,r,now));
        r["StartAt"]=now.AddHours(-2);Assert.True(WorkQueue.NeedsAttention(v,r,now));
        r["Status"]="Completed";Assert.False(WorkQueue.NeedsAttention(v,r,now));
    }
    [Fact]
    public void Assistant_scope_defaults_to_no_doctor_and_has_no_clinical_write()
    {
        var role=MEDORA.Core.Security.Catalog.Role("DOCTOR_ASSISTANT");
        Assert.Contains("queue.edit",role.Permissions);Assert.DoesNotContain("lab.approve",role.Permissions);Assert.DoesNotContain("exams.edit",role.Permissions);
        var u=new MEDORA.Data.Infrastructure.UserContext {RoleCode=role.Code,StaffId=9};
        Assert.Equal(-1,u.RestrictedDoctorId);Assert.Contains("@scStaff",MEDORA.Data.Services.Scope.ClinicalPredicate(u,"p"));
    }
}
