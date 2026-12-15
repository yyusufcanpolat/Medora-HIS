# MEDORA | Kurulum ve Kullanım Rehberi

**Görsel Programlama II — Işık Üniversitesi — 15 Aralık 2026**

Bu rehber, teslimdeki MEDORA kaynak paketini ayrı bir Windows bilgisayarda kurmak, çalıştırmak ve incelemek içindir. MEDORA'nın mevcut kaynak kodları, SQL şeması ve sabit eğitim hesapları korunmuştur.

## 1. Gereksinimler

- Windows 10/11 64 bit, yerel ve yazılabilir disk konumu (tercihen NTFS).
- .NET SDK 8 veya uyumlu daha yeni SDK. .NET 8 Core, Windows Desktop ve ASP.NET Core çalışma zamanları gerekir. SDK kurulduysa önce kontrol edin; aynı bileşenleri gereksiz yere yeniden yüklemeyin.
- SQL Server 2022 veya 2025 Express **LocalDB** bileşeni. SSMS tek başına veritabanı motoru değildir. Tam SQL Server sunucusu, IIS ve Visual Studio uygulamayı BAT dosyalarıyla başlatmak için zorunlu değildir.
- İlk derlemede NuGet paketleri yerel önbellekte değilse internet gerekir. Kurulumdan sonra yerel uygulama ve web aynı veritabanıyla çalışır.
- 8 GB RAM ve 5 GB boş disk alanı önerilir; bunlar ölçülmüş asgari gereksinim değildir.

Microsoft indirme adresleri:
- .NET 8: https://dotnet.microsoft.com/download/dotnet/8.0
- LocalDB: https://learn.microsoft.com/sql/database-engine/configure-windows/sql-server-express-localdb
- SSMS: https://learn.microsoft.com/ssms/install/install

.NET 8 hedefi eğitim tesliminin mevcut kaynak koduna aittir; bu yapı üretim ortamı için güncel güvenlik desteği taahhüdü değildir.

PowerShell'de kontrol:

```powershell
dotnet --list-sdks
dotnet --list-runtimes
sqllocaldb versions
sqllocaldb info
```

Runtime listesinde `Microsoft.NETCore.App 8.0.x`, `Microsoft.WindowsDesktop.App 8.0.x`, `Microsoft.AspNetCore.App 8.0.x` bulunmalıdır. LocalDB listesinde 16.x (2022) veya 17.x (2025) olmalıdır. 12.x/15.x yeterli değildir. Var olan BarTender veya başka SQL kurulumlarına dokunmayın. Şirket bilgisayarlarında gerekli kurum izinlerini alın.

## 2. İlk kurulum

1. ZIP'i tümüyle yeni klasöre ayıklayın; ZIP içinden doğrudan çalıştırmayın. Eski kurulumun üzerine çıkarmayın.
2. Öğrenci numaralarıyla adlandırılmış ana klasörde `MEDORA` klasörünü açın.
3. `KURULUM.bat` dosyasına çift tıklayın. Alternatif: klasörün adres çubuğuna `powershell` yazıp Enter'a basın ve `.\KURULUM.bat` komutunu çalıştırın.
4. Ortam kontrolü, masaüstü/web/kurulum aracı derlemesi, SQL şemasının uygulanması ve başlangıç verilerinin oluşturulması tamamlanmalıdır. İlk kurulum CPU/disk hızına bağlı olarak sürebilir. Pencereyi kapatmayın.
5. Kurulum sonundaki SSMS salt okunur erişim sorusunda E (isteğe bağlı) veya H seçin. E seçerseniz SQL parolasını iki kez girin; karakterlerin görünmemesi normaldir. Bu SQL parolası `medora_reader` hesabına aittir, MEDORA uygulama hesabına değil.
6. Kurulum tamamlandıktan sonra `BASLAT.bat` ile yönetim panelini açın. Alternatif olarak temiz klasörde doğrudan BASLAT veya WEB_BASLAT çalıştırılırsa kurulum otomatik çağrılır; bu yöntemde isteğe bağlı SSMS parola oluşturma sorusu atlanır.
7. `Kullanici_Listesi/KULLANICILAR.txt` ve Excel listesindeki başlangıç eğitim hesabını kullanın. Yönetici kullanıcı adı `yusuf.polat`'tır. Kurulumdan sonra `data/private/` içindeki hesap listelerini de kontrol edin. Mevcut hesapların değiştirilmiş parolaları yeniden kurulumda korunur.

## 3. Web uygulaması

`WEB_BASLAT.bat` çalıştırın. Tarayıcıda `http://127.0.0.1:5080/` açın. Randevu, iletişim ve sohbet ekranlarını deneyin; masaüstündeki ilgili iş listelerinde kayıtları kontrol edin. Web konsolu açık kalmalıdır. Ctrl+C ile durdurabilirsiniz. Web, varsayılan olarak yalnız yerel bilgisayara açıktır.

## 4. Yönetim paneli

- Üst arama ve modül araması farklı amaçlara sahiptir. Sol menüde ekran/işlem adını aramak için Ctrl+Shift+K kullanın.
- Liste sayfasında 25/50 kayıt seçin, önceki/sonraki düğmeleriyle ilerleyin. Sayfa Excel aktarımı açık sayfayı kapsar.
- Ctrl+fare tekerleği veya Ctrl+artı/eksi ile görünümü ayarlayın, Ctrl+0 ile otomatik ölçeğe dönün.
- Hesap ve Yetki Yönetimi bölümünde personeli, bağlı birimi, rolü ve grupları inceleyin. Eğitim hekimi ile asistanını listeden seçerek ayrı girişlerle kapsamı deneyin.
- Canlı Sohbet ve Web Mesajları bölümünde yetkili kullanıcıyla görüşme alın. Yeni mesaj bildirimi dört saniyelik kontrol aralığına bağlıdır.

## 5. SSMS bağlantısı ve sorgular

Kurulum günlüğünde gerçek sunucu örneği ve motor sürümü bulunur:

```powershell
Get-Content .\logs\KURULUM_KONTROL.log
sqllocaldb info
```

SSMS bağlantısında Server Name alanına günlüğün gösterdiği tam `(localdb)\MEDORA2022_...` örnek adını yazın. Database Name `medoraDB`, Authentication Windows Authentication olabilir. İsteğe bağlı SQL hesabı oluşturulduysa SQL Server Authentication, Login `medora_reader`, Password kurulumda belirlediğiniz SQL parolasıdır. Yerel eğitim bağlantısında Trust Server Certificate seçeneği kullanılabilir. LocalDB örneği sahibinin Windows hesabıyla başlatılmalıdır.

Windows Authentication için bağlantı dizesi örneği (örnek adını değiştirmek gerekir):

```text
Server=(localdb)\MEDORA2022_ORNEK;Database=medoraDB;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;
```

SQL Authentication için:

```text
Server=(localdb)\MEDORA2022_ORNEK;Database=medoraDB;User ID=medora_reader;Password=SQL_PAROLANIZ;Encrypt=True;TrustServerCertificate=True;
```

Object Explorer > Databases > medoraDB > Tables. Tabloya sağ tıklayarak Select Top 1000 Rows ile verileri inceleyebilirsiniz. New Query üzerinden:

```sql
SELECT @@VERSION;
SELECT DB_NAME() AS Veritabani;
SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES
WHERE TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME;
SELECT COUNT(*) AS HastaSayisi FROM dbo.Patients;
SELECT COUNT(*) AS KullaniciSayisi FROM dbo.Users;
SELECT Status, COUNT(*) AS Adet FROM dbo.Appointments GROUP BY Status;
SELECT TOP (25) * FROM dbo.LabOrders;
```

Daha kapsamlı tablo, sütun, ilişki ve sorgu bilgileri ana teslim klasöründeki `MEDORA_Veritabani_Rehberi.xlsx` dosyasındadır. `medora_reader` yalnız okuma içindir; SQL yönetimi veya yedekleme için uygun yetkili Windows hesabı kullanılır.

## 6. Hazır veritabanı yedeği (gerekiyorsa ayrı teslim)

Kaynak ZIP boyutunu düşük tutmak için hazır MDF/LDF/BAK içermez. Şema ve başlangıç verisi C# kurulumuyla yeniden üretilir. Yönergede veritabanı teslimi istendiğinden, öğretmen hazır veritabanı yedeği de bekliyorsa aşağıdaki adımlarla gerçek eğitim yedeğini alın:

1. Masaüstü ve web uygulamalarını kapatın. SSMS'de doğru MEDORA LocalDB örneğine **Windows Authentication** ile bağlanın.
2. `medoraDB` üzerinde sağ tıklayın, Tasks > Back Up seçin. Backup type Full ve destination Disk olsun; mümkünse Copy-only backup seçin.
3. Var olmayan yeni bir hedef dosyayı seçin (ör. `C:\MEDORA_Yedek\medoraDB_20261215.bak`); hedef klasör önceden var olmalı ve LocalDB sahibinin yazma yetkisi bulunmalıdır. Başka uygulamaların veritabanlarını seçmeyin.
4. OK ile yedeği oluşturun; başarı mesajı ve dosya boyutunu kontrol edin. SSMS New Query ile `RESTORE VERIFYONLY FROM DISK = N'C:\MEDORA_Yedek\medoraDB_20261215.bak';` çalıştırarak yedek okunabilirliğini kontrol edebilirsiniz. Bu işlem gerçek geri yükleme testi yerine geçmez.
5. Yedek dosyasını ayrı ZIP olarak sıkıştırıp öğretmene özel kanaldan iletebilirsiniz. Express/LocalDB'de SQL yerleşik yedek sıkıştırması kullanılabilir varsayılmamalıdır; dosya sıkıştırması sonradan yapılabilir.
6. Yedek SQL Server 2025 ile alındıysa 2022'ye doğrudan geri yüklenemez. Mevcut ek belgeler ve şifreleme anahtarları `.bak` içinde değildir; MEDORA'nın `data` klasörü ve kendi yedekleme/kurtarma sistemi ayrıca önemlidir. Geri yükleme ayrı eğitim ortamında test edilmelidir.

Sabit başlangıç hesap listeleri temiz kurulumu destekler. Farklı bir güncel veritabanı yedeği teslim edilirse parolaları değişmiş hesapların bilgileri başlangıç listesiyle aynı olmayabilir. Gerçek hasta verisi ve özel anahtarları paylaşmayın.

## 7. Dosyalar ve taşıma

Kurulumdan sonra `app/` çalıştırılabilir dosyaları, `Database/medoraDB.mdf` ve `medoraDB_log.ldf` veritabanını, `data/` belgeleri/anahtarları, `logs/` günlükleri içerir. `medoraDB.engine` ve `medoraDB.instance` dosyalarını veri dosyalarıyla birlikte koruyun. Yeni kaynak ZIP'i oluştururken çalışma çıktıları kaynak paketine eklenmek zorunda değildir; çalışan kopyadan rastgele silmeyin.

Aynı bilgisayarda taşıma için yedek alın, masaüstü/web/SSMS bağlantılarını kapatın, `Araclar\TASIMAYA_HAZIRLA.bat` çalıştırın ve ayırma başarılı olursa tüm klasörü taşıyın. Yeni konumdan BASLAT ile açın. Gerekirse `Araclar\VERITABANI_ERISIM.bat` ile salt okunur SQL hesabını yeniden oluşturun. Başka bilgisayarda temiz kaynak ZIP kurulumu önerilir; mevcut şifreli belgelerin taşınması ek anahtar/kurtarma işlemleri gerektirebilir.

## 8. Sorun giderme

| Durum | Kontrol |
|---|---|
| dotnet bulunamıyor | SDK kurulumu ve PATH; yeni terminal açın. |
| LocalDB sürümü/örneği yok | `sqllocaldb versions`, `sqllocaldb info`, ön kontrol günlüğü. |
| Derleme hatası | `logs/KURULUM.log`; ilk hata kodunu inceleyin. |
| 4060 | SSMS'de doğru örneğe Windows Authentication ile önce master veritabanı üzerinden bağlanın; medoraDB varlığını kontrol edin. |
| 18456 | Kimlik doğrulama türü, kullanıcı adı ve SQL parolasını kontrol edin. |
| MDF/LDF dosyaları eksik | Dosyaları veya yedeğini bulun. Veritabanını zorla silmeyin veya log dosyasını yeniden yaratmayın. |
| 5080 portu kullanımda | Önceki ilgili MEDORA web konsolunu kapatın. |
| Kullanıcı parolası yanlış | Temiz kurulum listesi ile sonradan değiştirilen parola ayrımını kontrol edin. |
| Arayüz taşması | Ctrl+0 ile otomatik ölçeğe dönün; farklı DPI/çözünürlüklerde deneyin. |

Kurulum ekranı kapanıyorsa MEDORA klasöründe `cmd /k KURULUM.bat` çalıştırın. Günlükler:

```powershell
Get-Content .\logs\KURULUM_KONTROL.log
Get-Content .\logs\KURULUM.log
```

`PAROLA_SIFIRLA.bat` normal kurulum adımı değildir; mevcut parolaları değiştirir. Test aracı ayrı test veritabanını hedeflese de testleri yalnız ayrı eğitim ortamında, yedek alarak çalıştırın. Atlanan testler başarı kabul edilmez.

## 9. Teslim öncesi uygulamalı kontrol

Aşağıdaki kontrol listesi uygulanacak senaryolardır; otomatik olarak başarılı kabul edilmez.

- [ ] Yeni klasörde KURULUM tamamlanıyor ve yönetici girişi açılıyor.
- [ ] Sabit listeden hekim ve bağlı asistan girişi; yalnız uygun kayıtlar ve işlemler görünüyor.
- [ ] Hasta kabul → randevu → sıra → muayene akışı, profil ve sayaçlar tutarlı.
- [ ] Laboratuvar/radyoloji işlemleri doğru hasta ve yetkili hesapla yürütülüyor.
- [ ] 25/50 kayıt seçimi, filtreleme, arama ve Excel aktarımı çalışıyor.
- [ ] Yetkili kullanıcıya web randevusu ve canlı sohbet ulaşıyor; bildirime tıklanınca görüşme açılıyor.
- [ ] Ekran ölçeklendirmesi ve yakınlaştırma okunabilir; taşma yaşanmıyor.
- [ ] SSMS tabloları ve örnek sorgular açılıyor; gerekiyorsa gerçek yedek alınıyor.
- [ ] GitHub deposu güncel, öğretmene erişilebilir ve tanıtım metni mevcut. Açık parola listeleri/özel dosyalar yüklenmemiş.
- [ ] Dersin konu/grup Excel kaydı ve 10–15 dakikalık canlı sunum provası tamam.

Sunum için önerilen sıra: kısa proje tanıtımı (1 dk), teknolojiler (1 dk), mimari ve veritabanı (2 dk), yönetim paneli (3 dk), klinik akış (3 dk), yetkiler (1 dk), web entegrasyonu (2 dk), kapanış (1 dk).

**Not:** Bu teslim eğitim amaçlıdır. Kaynak kodlar korunmuştur; son kalite düzeltme sürümünün Windows/SQL üzerinde tüm canlı testleri bu paket hazırlanırken gerçekleştirilememiştir. Kullanıcı listeleri ve başlangıç verileri üretimde kullanılmamalıdır.
