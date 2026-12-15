using MEDORA.Data.App;

namespace MEDORA.Web;

/// <summary>Web sunucusu çalıştığı sürece 5 dakikada bir yerel bakım işlerini (hatırlatma, eskalasyon) çalıştırır.</summary>
public sealed class MaintenanceWorker : BackgroundService
{
    private readonly MedoraServices _s;
    public MaintenanceWorker(MedoraServices s) { _s = s; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ContinueWith(_ => { });
        while (!stoppingToken.IsCancellationRequested)
        {
            MaintenanceJobs.RunOnce(_s, "Web.Maintenance", includeBackup: true);
            try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); } catch (TaskCanceledException) { }
        }
    }
}
