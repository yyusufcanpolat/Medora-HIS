using MEDORA.Core.Localization;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Desktop.Forms;
using MEDORA.Desktop.Ui;

namespace MEDORA.Desktop;

static class Program
{
    /// <summary>
    /// Başlatma: yapılandırma (config\medora.settings.json) → veritabanı bağlantı kontrolü → giriş → (gerekirse) zorunlu parola değişikliği
    /// → kullanıcının dil/tema tercihi → ana pencere. Oturum kapatılınca giriş ekranına dönülür.
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => App.Report(null, e.Exception);

        // Grafik kurulum sihirbazı: "--kurulum" ile ya da veritabanına bağlanılamadığında (kullanıcı onayıyla) açılır
        var settingsPath = args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault() ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "config", "medora.settings.json"));
        if (args.Contains("--kurulum"))
        {
            if (System.IO.File.Exists(settingsPath) && MedoraConfig.Load(settingsPath).ProjectDatabase)
            {
                MessageBox.Show("Bu paket proje klasöründeki medoraDB için hazırlanmıştır. KURULUM.bat çalıştırın.", "MEDORA");
                return 1;
            }
            Theme.Set(false);
            using var wiz = new SetupWizardForm(settingsPath);
            wiz.ShowDialog();
            return wiz.Installed ? 0 : 1;
        }

        MedoraConfig cfg = null;
        try
        {
            cfg = MedoraConfig.Load(args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault());
            MedoraConfig.Current = cfg;
            if (cfg.ProjectDatabase)
            {
                MEDORA.Data.Setup.ProjectDatabaseFiles.Prepare(cfg, false);
                MEDORA.Data.Setup.ProjectDatabaseFiles.VerifyKey(cfg);
            }
            else MEDORA.Data.Setup.LocalDb.EnsureStarted(cfg.Server);
            App.S = new MedoraServices(cfg);
            App.S.Db.Scalar<int>("SELECT 1");
            App.ReloadLogo();
        }
        catch (Exception ex)
        {
            // Neden sınıflandırılır (veritabanı yok, sunucu adı yanlış, LocalDB yok, oturum reddi…); parola/bağlantı dizesi yazılmaz
            var report = MEDORA.Data.Setup.ConnectionDiagnostics.Diagnose(cfg, ex);
            var logDir = cfg?.SourcePath != null ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cfg.SourcePath)!, "..", "logs")) : Path.Combine(AppContext.BaseDirectory, "logs");
            var logFile = Path.Combine(logDir, "desktop-start.log");
            try
            {
                Directory.CreateDirectory(logDir);
                File.AppendAllLines(logFile, new[] { $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} | ayar dosyası: {cfg?.SourcePath ?? "bulunamadı (varsayılanlar)"}" }.Concat(report.LogLines()));
            }
            catch { logFile = "-"; }
            var text = L.T("d.startError") + Environment.NewLine + Environment.NewLine + L.T(report.MessageKey, cfg?.Server ?? "-", cfg?.Database ?? "-")
                + (report.DetectedServers.Length > 0 ? Environment.NewLine + Environment.NewLine + L.T("d.conn.detected", string.Join(", ", report.DetectedServers)) : "")
                + Environment.NewLine + Environment.NewLine + L.T("d.conn.log", logFile) + Environment.NewLine + Environment.NewLine + L.T("d.setupOffer");
            if (cfg?.ProjectDatabase == true)
            {
                MessageBox.Show(report.Detail + Environment.NewLine + Environment.NewLine + "Günlük: " + logFile + Environment.NewLine + "İlk kurulum için KURULUM.bat çalıştırın.", "MEDORA", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
            if (MessageBox.Show(text, "MEDORA", MessageBoxButtons.YesNo, MessageBoxIcon.Error) == DialogResult.Yes)
            {
                Theme.Set(false);
                using var wiz = new SetupWizardForm(cfg?.SourcePath ?? settingsPath);
                wiz.ShowDialog();
            }
            return 2;
        }

        while (true)
        {
            Theme.Set(false);
            Theme.SetZoom(100);
            using (var login = new LoginForm())
            {
                if (login.ShowDialog() != DialogResult.OK || login.Result == null) return 0;
                App.User = login.Result;
            }
            if (!string.IsNullOrEmpty(App.User.Language)) L.SetLanguage(App.User.Language);
            Theme.Set(App.User.Theme == "dark");
            if (App.User.MustChangePassword)
            {
                using var cp = new ChangePasswordForm(true);
                if (cp.ShowDialog() != DialogResult.OK) { App.Run(null, () => App.S.Auth.Logout(App.User)); App.User = null; continue; }
            }
            bool loggedOut;
            using (var main = new MainForm())
            {
                Application.Run(main);
                loggedOut = main.LoggedOut;
            }
            App.User = null;
            if (!loggedOut) return 0;
        }
    }
}
