using MEDORA.Data.App;

namespace MEDORA.Data.App;

/// <summary>
/// Zamanlanmış yerel bakım işleri: hekimlere randevu hatırlatma bildirimleri, uzun süre mesajsız kalan canlı sohbetlerin kapatılması, SLA aşımında talep eskalasyonu ve (web sunucusunda) şifreli otomatik yedek.
/// Web sunucusu (5 dakikada bir) ve masaüstü uygulaması (5 dakikada bir) çağırır; işlemler tekrar çalıştırmaya dayanıklıdır (çift kayıt üretmez).
/// Dış e-posta/SMS gönderimi yoktur.
/// </summary>
public static class MaintenanceJobs
{
    public static (int Reminders, int Escalated) RunOnce(MedoraServices s, string source, bool includeBackup = false)
    {
        int r = 0, e = 0;
        // Otomatik yedek yalnız tek bir süreçten (web sunucusu veya Görev Zamanlayıcı) çalıştırılır
        if (includeBackup) try { s.System.RunAutoBackupIfDue(); } catch (Exception ex) { s.Audit.Error(source + ".AutoBackup", ex, null); }
        try { r = s.Appointments.GenerateReminders(); } catch (Exception ex) { s.Audit.Error(source + ".Reminders", ex, null); }
        try { e = s.Tickets.EscalateOverdue(); } catch (Exception ex) { s.Audit.Error(source + ".Escalation", ex, null); }
        try { s.Support.CloseIdle(); } catch (Exception ex) { s.Audit.Error(source + ".ChatIdle", ex, null); }
        try { s.Units.ExpireBloodUnits(); } catch (Exception ex) { s.Audit.Error(source + ".BloodExpiry", ex, null); }
        return (r, e);
    }
}
