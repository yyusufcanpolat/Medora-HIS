using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Setup;

// MEDORA kurulum ve bakım aracı (komut satırı). BAT dosyaları bu aracı çağırır.
// Çıkış kodları: 0 başarı, 1 kullanım/genel hata, 2 bağlantı hatası, 3 yetki eksik, 4 güvenlik reddi.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
string Opt(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();


string ReadSecret(string prompt, bool allowBackupEnvironment = true)
{
    var env = allowBackupEnvironment ? Environment.GetEnvironmentVariable("MEDORA_BACKUP_PASSPHRASE") : null;
    if (!string.IsNullOrEmpty(env)) return env;
    Console.Write(prompt);
    if (Console.IsInputRedirected) return Console.ReadLine();
    var sb = new System.Text.StringBuilder();
    while (true)
    {
        var k = Console.ReadKey(true);
        if (k.Key == ConsoleKey.Enter) break;
        if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
        sb.Append(k.KeyChar);
    }
    Console.WriteLine();
    return sb.ToString();
}

MEDORA.Data.Infrastructure.UserContext SystemContext(MedoraServices s)
{
    var id = s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1");
    return s.Auth.LoadContext(id, Guid.Empty, "Desktop", Environment.MachineName, "127.0.0.1");
}

try
{
    var cfg = MedoraConfig.Load(Opt("--config"));
    var installer = new DatabaseInstaller(cfg);
    if (cmd is "check" or "install") ProjectDatabaseFiles.InitializeFreshIdentity(cfg);
    if (cmd != "help") ProjectDatabaseFiles.Start(cfg);
    if (cfg.ProjectDatabase && cmd is not ("check" or "install" or "detach" or "help"))
    {
        ProjectDatabaseFiles.Prepare(cfg, false);
        ProjectDatabaseFiles.VerifyKey(cfg);
    }
    switch (cmd)
    {
        case "sql-access":
        {
            // Kullanıcının istediği parolayı yalnız konsoldan al; ayarlara, kaynak koda veya günlüğe yazma.
            if (!cfg.ProjectDatabase) throw new InvalidOperationException("Bu araç sadece projeye ait LocalDB için kullanılabilir.");
            var password = ReadSecret("SSMS için SQL parolası (en az 8 karakter): ", false);
            var confirm = ReadSecret("Parolayı tekrar girin: ", false);
            if (password != confirm) throw new InvalidOperationException("Parolalar eşleşmedi.");
            ProjectSqlAccess.Configure(cfg, password);
            Console.WriteLine("SQL Authentication erişimi doğrulandı (salt okunur). Sunucu: " + cfg.EffectiveServer);
            Console.WriteLine("Veritabanı: medoraDB | Kullanıcı: medora_reader");
            return 0;
        }
        case "detach":
        {
            ProjectDatabaseFiles.Detach(cfg);
            Console.WriteLine("medoraDB güvenle ayrıldı. MDF/LDF ve data klasörünü birlikte taşıyabilirsiniz.");
            return 0;
        }
        case "check":
        {
            var info = installer.Probe();
            Console.WriteLine($"Sunucu     : {cfg.EffectiveServer}");
            if (cfg.ProjectDatabase) Console.WriteLine($"MDF        : {cfg.ProjectMdf}");
            Console.WriteLine($"Veritabanı : {cfg.Database}");
            if (!info.Ok) { Console.WriteLine("BAĞLANTI HATASI: " + info.Error); return 2; }
            Console.WriteLine($"Sürüm      : {info.Version} ({info.Edition})");
            if (cfg.ProjectDatabase && File.Exists(cfg.ProjectMdf) != File.Exists(cfg.ProjectLdf))
                throw new InvalidOperationException("MDF/LDF çiftinden biri eksik; kurulum durduruldu.");
            Console.WriteLine($"MEDORA DB  : {(info.DatabaseExists ? "bağlı (korunacak)" : cfg.ProjectDatabase && File.Exists(cfg.ProjectMdf) ? "dosyalar mevcut (bağlanacak)" : "yok (kurulumda oluşturulacak)")}");
            Console.WriteLine($"DB oluşturma yetkisi: {(info.CanCreateDatabase ? "var" : "YOK")}");
            if (info.OtherDatabases.Length > 0) Console.WriteLine("Dokunulmayacak diğer veritabanları: " + string.Join(", ", info.OtherDatabases));
            return info.DatabaseExists || info.CanCreateDatabase ? 0 : 3;
        }
        case "install":
        {
            var training = args.Contains("--training");
            var classroomRequested = training && cfg.ProjectDatabase && args.Contains("--classroom-accounts");
            var r = installer.Install("Empty", Console.WriteLine, classroomRequested);
            // Var olan veritabanının hesapları asla sabit parola ile değiştirilmez.
            var classroom = classroomRequested && r.CreatedDatabase && r.SuperAdminCreated;
            SeedResult seeded = null;
            // Yeni hesap oluşturulduysa önceki kurulumlardan kalan listeler artık geçersizdir: silinmez, private\eski\ altına taşınır.
            if (r.SuperAdminCreated) PasswordReset.ArchiveOldLists(cfg);
            if (r.SuperAdminCreated)
            {
                Console.WriteLine();
                Console.WriteLine("==================================================================");
                Console.WriteLine(" TEK TAM YETKİLİ HESAP: yusuf.polat  (yusuf.polat@medora.com.tr)");
                Console.WriteLine(classroom ? " SABİT EĞİTİM PAROLASI:" : " GEÇİCİ PAROLA (yalnızca bu ekranda bir kez gösterilir):");
                Console.WriteLine("   " + r.SuperAdminTempPassword);
                Console.WriteLine(classroom ? " Eğitim hesabı: ilk girişte parola değiştirmek zorunlu değildir." : " İlk girişte parola değişimi zorunludur. Parola günlüğe yazılmaz; yalnız bu bilgisayardaki");
                Console.WriteLine(" gizli data\\private\\KULLANICILAR.txt dosyasına da yazılır (Git'e/ZIP'e girmez).");
                Console.WriteLine("==================================================================");
                Console.WriteLine();
            }
            if (training && new MedoraServices(cfg).Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Patients") > 0)
                Console.WriteLine("Başlangıç verisi bu veritabanında zaten yüklü; tekrar yüklenmedi (mevcut kayıtlar korunur).");
            else if (training)
            {
                var seeder = new TrainingDataSeeder(cfg, classroom);
                var res = seeder.Run(Console.WriteLine);
                seeded = res;
                foreach (var kv in res.Counts) Console.WriteLine($"  {kv.Key,-18}: {kv.Value}");
                Console.WriteLine("Gizli kullanıcı listesi (Git'e yüklenmez): " + res.CredentialFile);
                Console.WriteLine("Görsel kaynak listesi: " + res.ImageSourcesFile);
            }
            var newDoctors=TrainingAssistants.EnsureDoctors(cfg);
            if(newDoctors.Count>0){seeded ??= new SeedResult(); seeded.Credentials=seeded.Credentials.Concat(newDoctors).ToArray();}
            PostInstall.Run(cfg, Console.WriteLine, training); // anahtar/dosya sürekliliği, gerçek radyoloji görüntüleri, takvim ve boş ekran tamamlaması
            var newAssistants = TrainingAssistants.Ensure(cfg, classroom);
            if (newAssistants.Count > 0) { seeded ??= new SeedResult(); seeded.Credentials = seeded.Credentials.Concat(newAssistants).ToArray(); }
            var txt = CredentialList.Write(cfg, r, seeded, classroom ? "Sabit eğitim hesapları: ilk girişte parola değişimi zorunlu değildir." : null, classroom);
            if (txt != null) Console.WriteLine("Hesap listesi (Not Defteri, gizli): " + txt);
            if (r.SuperAdminCreated || newAssistants.Count > 0) CredentialList.WriteWorkbook(cfg, seeded?.Credentials ?? Array.Empty<SeedCredential>(), r.SuperAdminUsername, r.SuperAdminCreated ? r.SuperAdminTempPassword : null, classroom);
            if (classroom)
            {
                var manifest = Path.Combine(Path.GetDirectoryName(cfg.SourcePath)!, "..", "Kullanici_Listesi", "KULLANICILAR.txt");
                if (File.Exists(manifest))
                {
                    var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    const string prefix = "Kullanıcı adı: ";
                    const string separator = " | Parola: ";
                    foreach (var line in File.ReadLines(manifest))
                    {
                        var trimmed = line.Trim();
                        if (!trimmed.StartsWith(prefix, StringComparison.Ordinal)) continue;
                        var pos = trimmed.IndexOf(separator, StringComparison.Ordinal);
                        if (pos < prefix.Length) continue;
                        expected[trimmed[prefix.Length..pos]] = trimmed[(pos + separator.Length)..];
                    }
                    var actual = (seeded?.Credentials ?? Array.Empty<SeedCredential>()).ToDictionary(x => x.Username, x => x.TempPassword, StringComparer.OrdinalIgnoreCase);
                    actual[r.SuperAdminUsername] = r.SuperAdminTempPassword;
                    var same = expected.Count == actual.Count && expected.All(x => actual.TryGetValue(x.Key, out var password) && password == x.Value);
                    Console.WriteLine(same ? $"Teslim hesap listesi doğrulandı ({actual.Count} hesap)." : "UYARI: Hazır hesap listesiyle kurulum listesi farklı; bu bilgisayardaki data/private listelerini kullanın.");
                }
            }
            if (!r.SuperAdminCreated && seeded == null)
            {
                // Mevcut kurulum: hiçbir parola değişmedi. Eski listeler o kurulumla eşleşmeyebilir; bunu açıkça söyle.
                Console.WriteLine();
                Console.WriteLine("MEVCUT KURULUM: Veritabanı ve hesaplar korundu, hiçbir parola değiştirilmedi.");
                Console.WriteLine("Parolayı bilmiyorsanız veya giriş kabul edilmiyorsa Araclar\\PAROLA_SIFIRLA.bat çalıştırın:");
                Console.WriteLine("yeni geçici parolalar üretilir ve data\\private\\KULLANICILAR.txt veritabanıyla eşleşecek şekilde yenilenir.");
                return 10;
            }
            return 0;
        }
        case "reset-passwords":
        {
            // Yerel kurtarma: --admin-only verilmezse tüm etkin personel hesapları yeni geçici parola alır.
            var res = PasswordReset.Run(cfg, !args.Contains("--admin-only"), Console.WriteLine);
            Console.WriteLine();
            Console.WriteLine("==================================================================");
            Console.WriteLine($" SÜPER YÖNETİCİ: {res.AdminUsername}  (yusuf.polat@medora.com.tr)");
            Console.WriteLine(" YENİ GEÇİCİ PAROLA:");
            Console.WriteLine("   " + res.AdminPassword);
            Console.WriteLine(" Kilit açıldı. İlk girişte parola değişimi zorunludur.");
            Console.WriteLine("==================================================================");
            Console.WriteLine($"Personel hesabı sıfırlanan: {res.StaffReset}");
            Console.WriteLine("Hesap listesi (Not Defteri, gizli): " + res.TextFile);
            Console.WriteLine("Excel kopyası (gizli): " + res.Workbook);
            return 0;
        }
        case "seed":
        {
            var res = new TrainingDataSeeder(cfg).Run(Console.WriteLine);
            foreach (var kv in res.Counts) Console.WriteLine($"  {kv.Key,-18}: {kv.Value}");
            Console.WriteLine("Gizli kullanıcı listesi (Git'e yüklenmez): " + res.CredentialFile);
            return 0;
        }
        case "backup":
        {
            var s = new MedoraServices(cfg);
            var pass = ReadSecret("Yedek parolası (en az 12 karakter): ");
            var path = s.System.Backup(SystemContext(s), pass, args.Contains("--scheduled") ? "Scheduled" : "Manual");
            Console.WriteLine("Şifreli yedek oluşturuldu: " + path);
            return 0;
        }
        case "autobackup":
        {
            // Windows Görev Zamanlayıcı'dan çağrılır: süresi gelmişse, kurulumda saklanan otomatik yedek parolasıyla yedek alır.
            var s = new MedoraServices(cfg);
            var path = s.System.RunAutoBackupIfDue();
            Console.WriteLine(path == null ? "Otomatik yedek: zamanı gelmedi veya kapalı." : "Otomatik yedek oluşturuldu: " + path);
            return 0;
        }
        case "verify":
        {
            var archive = Opt("--file") ?? throw new ArgumentException("--file gerekli");
            var s = new MedoraServices(cfg);
            var pass = ReadSecret("Yedek parolası: ");
            Console.WriteLine(s.System.VerifyBackup(SystemContext(s), archive, pass));
            return 0;
        }
        case "restore":
        {
            var archive = Opt("--file") ?? throw new ArgumentException("--file gerekli");
            var target = Opt("--target") ?? throw new ArgumentException("--target YeniVeritabaniAdi gerekli (mevcut bir veritabanının üzerine yazılmaz)");
            var s = new MedoraServices(cfg);
            var pass = ReadSecret("Yedek parolası: ");
            Console.WriteLine(s.System.VerifyBackup(SystemContext(s), archive, pass, false, target));
            Console.WriteLine($"Uygulamayı geri yüklenen veritabanıyla açmak için ayar dosyasında Database={target} ve veri klasörü olarak 'restored\\{target}' kullanılabilir.");
            return 0;
        }
        default:
            Console.WriteLine("Kullanım: MEDORA.Setup check | install [--training] | sql-access | reset-passwords [--admin-only] | seed | backup | autobackup | verify --file yedek.mdrbak | restore --file yedek.mdrbak --target YeniDB [--config yol]");
            return 1;
    }
}
catch (MedoraException ex)
{
    Console.Error.WriteLine("HATA: " + ex.Key);
    return 4;
}
catch (Exception ex)
{
    Console.Error.WriteLine("HATA: " + ex.Message);
    return 1;
}
