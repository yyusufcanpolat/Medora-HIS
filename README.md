# MEDORA | Hastane Yönetim Sistemi

**Işık Üniversitesi · Meslek Yüksekokulu · Bilgisayar Programcılığı**  
Görsel Programlama II | Öğretim görevlisi: Öner Aytaş | Teslim: 15 Aralık 2026

MEDORA, bir hastanenin klinik ve idari süreçlerini aynı veritabanında bir araya getiren C# tabanlı bir otomasyon projesidir. Windows Forms yönetim paneli ile personel işlemleri, ASP.NET Core web sitesi ile ziyaretçi randevu ve iletişim talepleri yürütülür. Proje, eğitim amaçlı sentetik kayıtlarla yerel ortamda çalışacak şekilde hazırlanmıştır.

![MEDORA yönetim paneli](MEDORA/Docs/Ekran_Goruntuleri/01_genel_bakis.jpg)

## Projenin amacı

Hasta kabulden muayene ve tetkike, yatıştan finans ve personel yönetimine kadar birbirine bağlı süreçleri tek bir sistemde izlemek; tekrar veri girişini azaltmak, görev bazlı erişimi sağlamak ve web üzerinden gelen taleplerin ilgili hastane birimlerine ulaşmasını desteklemek. Proje, C#, görsel form tasarımı, ilişkisel veritabanı ve modüler yazılım geliştirme konularının uygulamalı bir örneğidir.

## Projenin özellikleri

- Hasta dosyası, hekim çalışma planı, randevu, hasta kabulü ve sıra takibi.
- Muayene, reçete, konsültasyon, hemşirelik, laboratuvar ve radyoloji iş akışları.
- Yatış, yatak yönetimi, ameliyat planlaması, özel üniteler ve acil servis.
- İlaç, malzeme, satın alma, stok, finans, insan kaynakları, BT ve teknik hizmetler.
- Rol, birim, kullanıcı ve grup bazlı yetkilendirme; hekim ve asistan ilişkisi; denetim kayıtları.
- Kurumsal web sitesi, online randevu talebi, iletişim, geri arama ve canlı sohbet.
- Liste araması, filtreleme, 25/50 kayıt sayfalama ve sayfa bazlı Excel aktarımı; PDF raporlar.
- Türkçe ve İngilizce dil seçimi, tema ve görünüm ölçeklendirme kontrolleri.
- SQL şeması ve başlangıç verilerinin otomatik hazırlanması; yerel yedekleme araçları.

## Proje grubu

| Ad soyad | Öğrenci numarası |
|---|---|
| Yusuf Can Polat | 25BILP0030 |
| Dilara Çukurtaş | 25BILP0070 |
| Mehmet Buğra Durdu | 25BILP0024 |
| Zehra Karakuş | 25BILP0037 |

## Teknolojiler

- C# / .NET 8, Windows Forms
- Microsoft SQL Server 2022 (16.x) veya 2025 (17.x) Express LocalDB; T-SQL
- ASP.NET Core Razor Pages, HTML, CSS, JavaScript
- Dapper 2.1.35, Microsoft.Data.SqlClient 5.2.2, ClosedXML 0.104.2, QuestPDF 2024.12.3, fo-dicom 5.2.4, xUnit
- Visual Studio çözümü ve MSBuild; SSMS isteğe bağlı veritabanı inceleme aracı

## Uygulamanın modülleri

| Modül | Kullanım amacı |
|---|---|
| Genel Bakış | Günlük göstergeler, grafikler, son işlemler ve hızlı erişim. |
| Hasta Listesi ve Kabul | Hasta kaydı, arama, kabul ve hasta dosyası. |
| Klinik Dosya Erişimi | Yetki kapsamındaki klinik geçmişin görüntülenmesi. |
| Hasta Belgeleri | Hasta dosyasına bağlı belgelerin yönetimi. |
| Randevu ve Takvim | Randevu, erteleme, web talepleri ve hekim çalışma planları. |
| Sıramatik | Kabul edilmiş hastaların çağrılması ve sıra takibi. |
| Muayene | Muayene kayıtları, taslak ve imza işlemleri. |
| Reçete | Muayeneye bağlı ilaç reçeteleri. |
| Konsültasyon | Klinikler arası görüş talepleri ve yanıtlar. |
| Hemşirelik | Bakım görevleri ve nöbet devirleri. |
| Radyoloji ve PACS | Görüntüleme istemleri, DICOM dosyaları ve raporlar. |
| Laboratuvar (LIS) | Tetkik istemleri, numune, sonuç ve onay. |
| Acil Servis | Başvuru, triyaj ve sorumlu hekim takibi. |
| Yatış ve Yatak | Yatış, yatak doluluğu, transfer ve taburculuk. |
| Ameliyathane | Ameliyat planı, salon ve ekip bilgileri. |
| Özel Üniteler | Doğum, diyaliz, kemoterapi, nükleer tıp, palyatif bakım, patoloji, kan bankası ve sterilizasyon. |
| Eczane | İlaç, lot ve eczane işlemleri. |
| Depo ve Stok | Malzeme hareketleri, stok seviyeleri ve sayım. |
| Finans ve Muhasebe | Faturalar, tahsilatlar, iadeler ve mali özetler. |
| Satın Alma | Talepler, siparişler, tedarikçiler ve mal kabulü. |
| İnsan Kaynakları | Personel, işe giriş/ayrılış, vardiya ve izin kayıtları. |
| BT Envanter ve Zimmet | Cihazlar, zimmet, iade ve lisans takibi. |
| Talep Yönetimi | Destek talepleri, atamalar, yorum ve durum değişikliği. |
| Biyomedikal ve Teknik | Tıbbi cihaz, arıza, bakım ve kalibrasyon. |
| Hukuk | Sözleşmeler, belgeler ve süre takibi. |
| Güvenlik | Güvenlik olayları ve kayıtları. |
| Temizlik Hizmetleri | Temizlik görevlerinin takibi. |
| Yemekhane | Yemekhane hizmetlerine ilişkin kayıtlar. |
| Kalite Yönetimi | Kalite kayıtları ve düzeltici faaliyetler. |
| Hasta Hakları | Geri bildirim ve şikâyet işlemleri. |
| Başhekimlik ve Genel Müdürlük | Yönetim kararları ve iş takibi. |
| Web Sitesi Yönetimi | Duyuru, makale, hekim profili ve görseller. |
| Canlı Sohbet ve Web Mesajları | Ziyaretçi mesajları, görüşmeler ve geri aramalar. |
| Rapor Merkezi | Yetki kapsamındaki raporların görüntülenmesi ve aktarımı. |
| Hesap ve Yetki Yönetimi | Hesaplar, roller, gruplar, talepler ve hekim asistanları. |
| İşlem Geçmişi | Kullanıcı işlem ve denetim kayıtları. |
| Sistem ve Yedekleme | Sistem ayarları, servis durumu ve yedekleme. |

Klinik dosya erişimi, belgeler ve reçete gibi işlemler ilgili ana ekranların içinde de kullanılabilir. Görünen menüler oturumdaki rol ve erişim kapsamına göre değişir.

## Yazılım mimarisi

```text
Windows Forms yönetim paneli ─┐
                             ├─ MEDORA.Data / MEDORA.Core ─ SQL Server (medoraDB)
ASP.NET Core Razor Pages ─────┘
```

Masaüstü ve yerel web uygulaması ortak servisler ve SQL veritabanını kullanır. `MEDORA.Setup` şemayı ve başlangıç kayıtlarını hazırlar. `MEDORA.Tests` regresyon test kaynaklarını içerir. Bu yapı tek bilgisayarlı eğitim ortamı için tasarlanmıştır; merkezi bir üretim API'si değildir.

## Kurulum ve çalıştırma

### 1. Sistem gereksinimleri

| Bileşen | Gereksinim |
|---|---|
| İşletim sistemi | Windows 10/11, 64 bit |
| SDK | .NET 8 SDK veya uyumlu daha yeni SDK |
| Çalışma zamanları | .NET 8 Core, Windows Desktop ve ASP.NET Core Runtime |
| Veritabanı | SQL Server 2022 (16.x) veya 2025 (17.x) Express LocalDB |
| Geliştirme araçları | Visual Studio ve SSMS isteğe bağlı |
| Kaynaklar | 8 GB RAM ve 5 GB boş alan önerilir; ilk NuGet yüklemesi için internet gerekebilir. |

Resmî kurulum kaynakları: [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0), [SQL Server LocalDB](https://learn.microsoft.com/sql/database-engine/configure-windows/sql-server-express-localdb), [SSMS](https://learn.microsoft.com/ssms/install/install).

PowerShell ile bileşenleri kontrol edin:

```powershell
dotnet --list-sdks
dotnet --list-runtimes
sqllocaldb versions
```

### 2. İlk kurulum

1. ZIP'i yerel diskte yeni bir klasöre tamamen çıkarın veya GitHub reposunu indirin. `MEDORA.sln` ve `KURULUM.bat` dosyalarının bulunduğu klasörü açın.
2. `KURULUM.bat` dosyasını çalıştırın. Ortam kontrolü, uygulamaların derlenmesi, SQL şemasının uygulanması ve örnek verilerin hazırlanması otomatik gerçekleşir.
3. Kurulum sonunda SSMS için isteğe bağlı parolalı salt okunur erişim sorusunda **E** (evet) veya **H** (hayır) seçin. E seçildiğinde `medora_reader` hesabının SQL parolasını belirleyin.
4. `BASLAT.bat` ile yönetim panelini açın. Yönetici kullanıcı adı `yusuf.polat`'tır. Teslimdeki başlangıç hesabı listesi veya kurulumda oluşturulan `data/private/KULLANICILAR.txt` dosyasıyla giriş yapın.
5. Web sitesi için `WEB_BASLAT.bat` dosyasını çalıştırın; tarayıcıdan `http://127.0.0.1:5080/` adresini açın. Web hizmetini kapatmak için konsolda Ctrl+C kullanın.

İlk açılışta `BASLAT.bat` veya `WEB_BASLAT.bat`, gerekli dosyalar yoksa kurulumu otomatik çağırır. Bu yöntemde isteğe bağlı SSMS parola sorusu atlanır. Manuel kurulum hata durumunda `logs/KURULUM.log` ve `logs/KURULUM_KONTROL.log` üzerinden incelenebilir. Kurulum ve kullanım aynı Windows hesabıyla yapılmalıdır.

### 3. Veritabanı ve SSMS

Veritabanı adı `medoraDB`'dir. SQL şeması `Database/01_Schema.sql`, başlangıç verisi üretimi `src/MEDORA.Data/Setup/` altındadır. İlk kurulumda proje klasöründe MDF/LDF, motor sürümü ve örnek kimliği oluşturulur. SQL Server 2022 mevcutsa temiz kurulumda önceliklidir; yalnız 2025 mevcutsa 2025 seçilir. 2014/2019 kullanılmaz. LocalDB örneğinin adı kurulum günlüğünde yer alır; MEDORA2022_ öneki gerçek motor sürümünü belirtmez.

Kaynak tesliminde hazır MDF/LDF/BAK ve derlenmiş EXE bulunmaz. Şema ve başlangıç verileri kurulumla yeniden oluşturulur. Hazır veritabanı yedeği gerekiyorsa kurulu örnekten alınmalıdır. 2025 yedeği doğrudan 2022 üzerinde geri yüklenemez. Taşımadan önce uygulamaları ve SSMS bağlantılarını kapatın, yedek alın, `Araclar/TASIMAYA_HAZIRLA.bat` ile güvenli ayırmayı tamamlayın; bütün proje klasörünü taşıyın. Başka bilgisayara mevcut şifreli belgelerin taşınması, Windows'a bağlı anahtarlar nedeniyle ayrıca doğrulama gerektirir.

SSMS için Windows Authentication veya isteğe bağlı `medora_reader` SQL hesabı kullanılabilir. Salt okunur SQL hesabının parolası kurulumda kullanıcı tarafından belirlenir; uygulama parolasından ayrıdır. Bu parola MDF dosyasını şifrelemez. `Araclar/VERITABANI_ERISIM.bat` ile sonradan da oluşturulabilir.

Temiz eğitim kurulumu için başlangıç hesapları `Kullanici_Listesi/` altında TXT ve Excel olarak yer alır. Kurulumun oluşturduğu listeler `data/private/` altındadır. Sonradan değiştirilmiş parolalar yeniden kurulumda korunur; başlangıç listesi bu değişiklikleri yansıtmaz. Parola sıfırlama aracı normal kurulum adımı değildir. Hekim asistanı, bağlı hekimin izinli kayıtlarına erişir; tıbbi imza ve uzman onayları hekimin/uzmanın yetkisindedir.

Başlangıç veri planı 1.200 hasta ve 481 personel hesabını (113 hekim, 113 hekim asistanı dahil) içerir. Randevular, tetkikler ve diğer örnek kayıtlar kurulumda oluşturulur; kayıt sayıları kullanım ve tarih değişiklikleriyle artabilir. SQL şemasında 125 tablo tanımı vardır.

SSMS bağlantısında sunucu örneğinin tam adını `logs/KURULUM_KONTROL.log` dosyasından alın. Windows Authentication veya isteğe bağlı `medora_reader` SQL hesabıyla `medoraDB` veritabanına bağlanın. `Databases > medoraDB > Tables` üzerinden tablo içeriklerini inceleyebilirsiniz.

```sql
SELECT COUNT(*) AS HastaSayisi FROM dbo.Patients;
SELECT Status, COUNT(*) AS Adet FROM dbo.Appointments GROUP BY Status;
```

## Kullanım

Sol menüdeki arama, ekran ve işlem adlarını bulur; Ctrl+Shift+K ile açılır. Modül içi arama o modülün alt ekranlarını ve işlemlerini süzer. Üst arama kayıt aramak içindir. Liste ekranlarında 25/50 kayıt seçimi vardır; sayfa bazlı Excel aktarımı açık sayfayı kapsar. Ctrl+fare tekerleği veya Ctrl+artı/eksi yakınlaştırır; Ctrl+0 otomatik ölçeğe döner. Yetkili danışma personeli için yeni ziyaretçi mesajlarında çift bip ve sağ alt bildirim amaçlanmıştır; sohbet dört saniyelik kontrol aralığını kullanır.

## Klasör yapısı

| Yol | İçerik |
|---|---|
| `MEDORA.sln` | Visual Studio çözümü |
| `src/MEDORA.Core` | Ortak bileşenler, güvenlik ve dil desteği |
| `src/MEDORA.Data` | İş kuralları, SQL erişimi, servisler |
| `src/MEDORA.Desktop` | Windows Forms ekranları |
| `src/MEDORA.Web` | Kurumsal web uygulaması |
| `src/MEDORA.Setup` | Kurulum aracı |
| `Database/` | SQL şeması ve kurulum sonrası veritabanı dosyaları |
| `config/` | Yerel uygulama ayarları |
| `tests/` | Otomatik test kaynakları |
| `Araclar/` | Kurulum, bakım, test ve kurtarma betikleri |
| `Docs/` | Görsel kaynak ve lisans bilgileri |
| `Kullanici_Listesi/` | Sınıf içi başlangıç hesap listesi |
| `app/`, `data/`, `logs/` | Kurulum ve kullanım sırasında üretilen çalışma dosyaları |

## Uygulamaya ait ekran görüntüleri

Görseller, 14 Aralık 2026 tarihli gerçek eğitim uygulaması ekranlarından alınmıştır. Son kalite revizyonundan önceki çalışma görüntüleridir; veriler örnektir.

### Genel Bakış

Günlük hastane göstergeleri, randevu grafiği, hızlı erişim ve son işlemler.

[Ekran görüntüsünü aç](MEDORA/Docs/Ekran_Goruntuleri/01_genel_bakis.jpg)

### Hasta Listesi ve Kabul

Hasta kayıtları, arama ve hasta dosyasına erişim.

![Hasta Listesi ve Kabul](MEDORA/Docs/Ekran_Goruntuleri/02_hasta_listesi.jpg)

### Randevu ve Takvim

Hekim, tarih, durum ve randevu iş listesi.

![Randevu ve Takvim](MEDORA/Docs/Ekran_Goruntuleri/03_randevu_takvim.jpg)

### Acil Servis

Triyaj, başvuru ve hasta durumlarının izlenmesi.

![Acil Servis](MEDORA/Docs/Ekran_Goruntuleri/04_acil_servis.jpg)

### Hesap ve Yetki Yönetimi

Organizasyon ağacı, personel hesapları, roller ve yetki yönetimi.

![Hesap ve Yetki Yönetimi](MEDORA/Docs/Ekran_Goruntuleri/05_hesap_yonetimi.jpg)

### Web sitesi – Ana sayfa

Kurumsal hastane sitesi ve hasta danışma hizmetleri.

![Web sitesi – Ana sayfa](MEDORA/Docs/Ekran_Goruntuleri/06_web_ana_sayfa.jpg)

### Web sitesi – Online randevu

Bölüm, hekim, tarih/saat ve iletişim bilgileriyle talep oluşturma.

![Web sitesi – Online randevu](MEDORA/Docs/Ekran_Goruntuleri/07_online_randevu.jpg)

### Web sitesi – İletişim

Mesaj gönderme ve geri arama talebi.

![Web sitesi – İletişim](MEDORA/Docs/Ekran_Goruntuleri/08_iletisim.jpg)

## Sunum ve teslim belgeleri

Teslim paketi, dört öğrenci numarasıyla adlandırılmış ana klasör içerisinde uygulama kaynaklarını, veritabanı kurulum şemasını, başlangıç verisi üretim kodunu, proje raporunu, sunumu ve kullanıcı rehberlerini içerir. Rapor, tasarım eskizleri, randevu algoritması akış şeması, veritabanı ilişkileri, Gantt planı ve modül açıklamalarını kapsar.

- [Proje raporu (PDF)](MEDORA_Proje_Raporu.pdf) · [Word](MEDORA_Proje_Raporu.docx)
- [PowerPoint sunumu](MEDORA_Sunum.pptx)
- [Veritabanı rehberi (Excel)](MEDORA_Veritabani_Rehberi.xlsx)
- [Ayrıntılı kurulum ve kullanım rehberi](MEDORA_Kurulum_ve_Kullanim_Rehberi.md)
- [SQL şeması](MEDORA/Database/01_Schema.sql) · [Visual Studio çözümü](MEDORA/MEDORA.sln)
- [Görsel kaynak ve lisans bilgileri](MEDORA/Docs/Gorsel_Kaynaklari.md)

Canlı sunum için önerilen akış: genel bakış → hasta/randevu → klinik iş listesi → yetki yönetimi → web üzerinden randevu ve sohbet talebi → SSMS tablo görüntüleme. Sunum süresi 10–15 dakikadır.

## Test ve kullanım sınırı

`Araclar/TEST.bat` ayrı test veritabanını hedefler; canlı hasta verisiyle veya asıl kurulum üzerinde test yapılmamalıdır. Test kaynaklarının varlığı test başarısı anlamına gelmez. Son kalite düzeltmelerinin Windows Forms/LocalDB üzerinde canlı regresyon sonuçları bu pakette doğrulanmış olarak sunulmamaktadır.

Bu sürüm yerel eğitim ve sentetik örnek veri içindir. Sabit eğitim parolaları, doğrudan SQL erişimi ve yerel web çalışma biçimi gerçek hastane üretim ortamı için uygun değildir. GitHub'a açık parola listelerini, veritabanı/yedekleri, özel belgeleri ve şifreleme anahtarlarını yüklemeyin; sabit eğitim hesabı üretim kimliği olarak kullanılmamalıdır. Sabit eğitim parolaları kaynak koddan da türetilebilir; bu nedenle depo erişimini proje grubu ve öğretim görevlisiyle sınırlamak uygun olur. GitHub erişimi, güncel kaynakların yüklenmesi ve dersin grup kayıt işlemi ekip tarafından kontrol edilmelidir.

## Proje deposu

[MEDORA-HIS](https://github.com/yyusufcanpolat/Medora-HIS)
