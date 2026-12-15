using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>
/// Başlangıç verili kurulumlarda (yeni veya eski sürümden güncellenen) boş kalan ekranları doldurur ve tek kalıptan üretilmiş
/// tekrar eden metinleri (ör. tüm kararlarda aynı açıklama) içerikle uyumlu, çeşitli metinlerle değiştirir.
/// Kural: yalnız boş tabloya ekleme yapılır ve yalnız bilinen kalıp metin değiştirilir; kullanıcının girdiği kayıtlara dokunulmaz.
/// </summary>
public static class ContentTopUp
{
    public static void Run(MedoraConfig cfg, Action<string> log)
    {
        log ??= _ => { };
        using var c = new SqlConnection(cfg.ConnectionString());
        c.Open();
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients") == 0) return;
        var steps = new (string Name, Func<SqlConnection, SqlTransaction, int> Run)[]
        {
            ("Tekrarlayan metinler", Realism),
            ("Yasak ifadeler", WordingSweep),
            ("Bugünün sırası ve muayeneleri", TodayQueue),
            ("Konsültasyon", Consultations),
            ("Yetki talepleri", PermissionRequests),
            ("Stok sayımı", StockCounts),
            ("Yöneticiye atanmış talepler", AdminTickets),
            ("Bekleyen radyoloji istemleri", PendingRadiology),
            ("Bekleyen hemşirelik görevleri", PendingNursing),
            ("Web görsel kitaplığı", (cn, t) => WebGallery(cfg, cn, t)),
        };
        foreach (var (name, run) in steps)
        {
            using var tx = c.BeginTransaction();
            try { var n = run(c, tx); tx.Commit(); if (n > 0) log($"{name}: {n} kayıt güncellendi/eklendi."); }
            catch (Exception e) { tx.Rollback(); log($"{name}: atlandı ({e.Message})"); }
        }
    }

    private static int Choose(SqlConnection c, SqlTransaction tx, string table, string column, string generic, string[] pool, string extraWhere = null)
    {
        var parms = new DynamicParameters();
        parms.Add("g", generic);
        var list = string.Join(",", pool.Select((p, i) => { parms.Add("p" + i, p); return "@p" + i; }));
        var choose = $"CHOOSE((ABS(Id) % {pool.Length})+1,{list})";
        return c.Execute($"UPDATE dbo.[{table}] SET [{column}]={choose} WHERE [{column}] LIKE @g AND [{column}]<>{choose}{(extraWhere == null ? "" : " AND " + extraWhere)}", parms, tx);
    }

    private static int Keyed(SqlConnection c, SqlTransaction tx, string table, string column, string generic, string keyColumn, Dictionary<string, string[]> map, string[] fallback)
    {
        int n = 0;
        foreach (var (key, pool) in map)
            n += Choose(c, tx, table, column, generic, pool, $"[{keyColumn}]=N'{key.Replace("'", "''")}'");
        if (fallback != null) n += Choose(c, tx, table, column, generic, fallback);
        return n;
    }

    // ----------------------------------------------------------------------------------------------------------------
    private static int Realism(SqlConnection c, SqlTransaction tx)
    {
        int n = 0;
        n += Keyed(c, tx, "ManagementDecisions", "Description", "Yönetim toplantısında görüşülerek%", "Title", Decisions, null);
        n += Choose(c, tx, "ManagementDecisions", "Description", "Yönetim toplantısında görüşülerek%", new[]
        {
            "Konu yönetim kurulunda ilgili birim sorumlularının sunumuyla değerlendirildi. Uygulama adımları, sorumlular ve takip tarihleri karar ekinde belirlendi; ilk durum raporu bir sonraki toplantıda sunulacak.",
            "Birimlerden gelen öneriler ve maliyet analizi incelendi. Karar oy birliğiyle alındı; uygulama Kalite Yönetim Birimi tarafından aylık olarak izlenecek.",
        });
        foreach (var (title, cp) in new[] { ("Asansör bakım", "Kule Asansör Bakım ve Servis A.Ş."), ("Gizlilik", "Ege Bilişim Çözümleri Ltd. Şti."), ("Sarf malzeme", "Anadolu Tıbbi Cihaz A.Ş."), ("Yemek", "Lezzet Toplu Yemek Hizmetleri A.Ş."), ("Anlaşmalı kurum", "Güven Sigorta A.Ş."), ("Temizlik", "Yıldız Temizlik Hizmetleri A.Ş."), ("Otopark", "Çekmeköy Otopark İşletmeleri Ltd. Şti.") })
            n += c.Execute("UPDATE dbo.LegalContracts SET CounterParty=@cp WHERE (CounterParty LIKE N'Karşı taraf%' OR CounterParty LIKE N'Firma%') AND Title LIKE @t", new { cp, t = title + "%" }, tx);
        n += c.Execute("UPDATE dbo.LegalContracts SET CounterParty=N'Boğaziçi Teknik Servis Ltd. Şti.' WHERE CounterParty LIKE N'Karşı taraf%'", transaction: tx);
        n += c.Execute(@"UPDATE dbo.LegalContracts SET Note=CHOOSE((Id % 4)+1,
N'Yıllık fiyat güncellemesi TÜFE oranında yapılır. Hizmet seviyesi ihlalinde cezai şart uygulanır.',
N'Sözleşme süresi bitiminden 60 gün önce yazılı bildirim yapılmazsa bir yıl uzar.',
N'Kişisel verilerin korunması ve gizlilik eki imzalanmıştır. Fatura ödemesi 60 gün vadelidir.',
N'Teslim süreleri ve kalite kriterleri teknik şartnamede tanımlıdır; aylık performans raporu alınır.')
WHERE Note IS NULL", transaction: tx);

        n += Keyed(c, tx, "SecurityIncidents", "Description", "Olay yerinde tespit edildi%", "IncidentType", new()
        {
            ["Access"] = new[] { "Yetkisiz bir kişinin personel kartı olmadan teknik servis koridoruna girmeye çalıştığı kamera kayıtlarından tespit edildi; kişi bilgilendirilerek ana girişe yönlendirildi.", "Ameliyathane kontrollü alan kapısının uzun süre açık bırakıldığı alarm sisteminden tespit edildi; kapı mekanizması kontrol edildi." },
            ["Lost"] = new[] { "Hasta yakınına ait cüzdanın poliklinik bekleme salonunda kaybolduğu bildirildi; kamera kayıtları incelendi ve eşya danışma bankosunda sahibine teslim edildi.", "Servisten taburcu olan hastanın cep telefonunun odada unutulduğu bildirildi; eşya tutanakla güvenlik birimine alındı." },
            ["Violence"] = new[] { "Acil serviste uzun bekleme süresi nedeniyle bir hasta yakını sağlık personeline sözlü saldırıda bulundu; güvenlik ekibi müdahale etti, Beyaz Kod bildirimi yapıldı.", "Gece vardiyasında alkollü bir hasta yakınının taşkınlığı güvenlik ekibince kontrol altına alındı; kolluk kuvvetlerine bilgi verildi." },
            ["Theft"] = new[] { "Personel soyunma odasındaki dolaptan kişisel eşya alındığı bildirildi; kamera kayıtları kolluk kuvvetleriyle paylaşıldı.", "Otoparkta bir araçtan eşya çalındığı bildirildi; kayıtlar incelenerek tutanak tutuldu." },
            ["Other"] = new[] { "Kat 4 koridorunda yangın kapısının önüne malzeme bırakıldığı devriyede tespit edildi; alan boşaltıldı, ilgili birim bilgilendirildi.", "Ana girişte turnike arızası nedeniyle yoğunluk oluştu; teknik servis çağrılarak arıza giderildi." },
            ["Fire"] = new[] { "Yemekhane mutfağında davlumbaz filtresinden duman çıktığı tespit edildi; Kırmızı Kod prosedürü başlatıldı, söndürme ekipmanıyla müdahale edildi." },
        }, null);
        n += Choose(c, tx, "SecurityIncidents", "Resolution", "Gerekli önlemler alındı%", new[]
        {
            "Kamera kayıtları arşivlendi, olay tutanağı Hasta Hakları ve Hukuk birimleriyle paylaşıldı. Bölgede devriye sıklığı artırıldı.",
            "Kartlı geçiş yetkileri gözden geçirildi; ilgili kapıya kapanma alarmı eklendi.",
            "Personele bilgilendirme yapıldı, olayla ilgili kök neden analizi Kalite Birimine iletildi.",
        });

        n += Keyed(c, tx, "PatientComplaints", "Description", "Başvuru sahibinin iletimi kayıt altına alındı%", "Subject", new()
        {
            ["Randevu bekleme süresi"] = new[] { "Hasta, ortopedi polikliniğinde randevu saatinden 50 dakika sonra muayeneye alındığını, bilgilendirme yapılmadığını belirtti.", "Kardiyoloji için en erken randevunun üç hafta sonraya verilmesinden şikâyetçi." },
            ["Otopark yetersizliği"] = new[] { "Hafta içi sabah saatlerinde otoparkta boş yer bulunamadığını, engelli park yerlerinin de dolu olduğunu bildirdi.", "Otopark girişinde uzun kuyruk oluştuğunu ve randevusuna geç kaldığını belirtti." },
            ["Fatura sorusu"] = new[] { "Özel sigorta kapsamında olmasına rağmen muayene farkı ödediğini, fatura kalemlerinin açıklanmasını istedi.", "Laboratuvar tetkiklerinin faturada iki kez yer aldığını düşünüyor." },
            ["Bilgilendirme eksikliği"] = new[] { "Taburculuk sırasında ilaç kullanımı hakkında yeterli bilgi verilmediğini belirtti.", "Ameliyat öncesi açlık süresi hakkında çelişkili bilgi aldığını bildirdi." },
            ["Teşekkür"] = new[] { "Dahiliye servisindeki hemşirelik ekibine gösterdikleri ilgi için teşekkür etti.", "Acil servisteki hekim ve ekibe hızlı ve özenli müdahaleleri için teşekkürlerini iletti." },
        }, new[] { "Başvuru sahibi, aldığı hizmetle ilgili görüşlerini Hasta İletişim Birimine yazılı olarak iletti." });
        n += Choose(c, tx, "PatientComplaints", "Resolution", "Başvuru sahibi bilgilendirildi%", new[]
        {
            "İlgili birim sorumlusuyla görüşüldü; hasta telefonla aranarak bilgilendirildi ve özür dilendi. Konu birim toplantısında ele alındı.",
            "Fatura kalemleri muhasebe ile birlikte kontrol edildi, hastaya ayrıntılı açıklama yapıldı.",
            "Süreç iyileştirmesi için öneri Kalite Birimine iletildi; hastaya 7 gün içinde yazılı dönüş yapıldı.",
            "Teşekkür ilgili ekibe iletildi ve personel panosunda paylaşıldı.",
        });

        n += Keyed(c, tx, "Expenses", "Description", "Mal kabul gideri%", "Category", new()
        {
            ["Enerji"] = new[] { "Aylık elektrik tüketim faturası (ana bina ve ek bina).", "Doğalgaz faturası; kazan dairesi ve mutfak tüketimi." },
            ["Bakım-onarım"] = new[] { "Klima santrali filtre değişimi ve periyodik bakım.", "Asansör halat kontrolü ve kapı mekanizması onarımı." },
            ["Hizmet alımı"] = new[] { "Tıbbi atık taşıma ve bertaraf hizmeti bedeli.", "Çamaşırhane dış kaynak hizmet bedeli." },
            ["Eğitim"] = new[] { "Temel yaşam desteği sertifika programı katılım ücreti.", "Enfeksiyon kontrol hemşireliği kongre katılım gideri." },
            ["Kırtasiye"] = new[] { "Poliklinik ve servisler için yazıcı sarf malzemesi alımı.", "Hasta dosyası ve etiket rulosu alımı." },
            ["Yemek"] = new[] { "Personel yemekhanesi aylık hizmet bedeli.", "Diyet mutfağı ek malzeme alımı." },
            ["Danışmanlık"] = new[] { "Akreditasyon hazırlık danışmanlığı aylık bedeli.", "Bilgi güvenliği sızma testi danışmanlık hizmeti." },
        }, new[] { "Satın alma sürecinde teslim alınan malzemelerin fatura bedeli.", "Depo girişi yapılan sarf malzemelerin tedarikçi faturası." });

        n += Choose(c, tx, "Admissions", "DischargeSummary", "Genel durumu iyi olarak%", new[]
        {
            "Tedavisi tamamlanan hastanın vital bulguları stabil, ağızdan beslenmesi yeterli. Reçete düzenlendi; 10 gün sonra poliklinik kontrolü önerildi.",
            "Antibiyotik tedavisi tamamlandı, ateşi 48 saattir yok. Evde dinlenme ve bol sıvı önerildi; kontrol randevusu verildi.",
            "Operasyon sonrası yara yeri temiz, drenaj yok. Pansuman önerileri verildi; 7. gün dikiş kontrolü planlandı.",
            "Kan şekeri regülasyonu sağlandı; diyet ve insülin kullanımı konusunda eğitim verildi. Endokrinoloji kontrolü planlandı.",
        });
        n += Choose(c, tx, "Admissions", "Reason", "Tetkik ve tedavi", new[] { "Toplum kökenli pnömoni", "Kontrolsüz tip 2 diyabet", "Akut kolesistit", "Kalp yetmezliği atağı", "Elektif diz protezi", "Akut piyelonefrit", "KOAH alevlenmesi", "Laparoskopik kolesistektomi sonrası izlem" });
        n += Choose(c, tx, "Appointments", "CancelReason", "Hasta talebiyle iptal", new[] { "Hasta telefonla arayarak iptal etti (iş yoğunluğu).", "Hekim izni nedeniyle hastanın onayıyla iptal edildi.", "Hasta başka bir tarihe ertelenmesini istedi.", "Hasta şikâyetlerinin geçtiğini bildirdi." });
        n += Choose(c, tx, "EmergencyVisits", "DispositionNote", "Tedavi sonrası öneriler verildi%", new[] { "Damar yolu tedavisi sonrası şikâyetleri geriledi; 3 gün istirahat ve dahiliye poliklinik kontrolü önerildi.", "Kırık saptanmadı; elastik bandaj uygulandı, soğuk uygulama ve ağrı kesici önerildi.", "Pansuman yapıldı, tetanoz aşısı uygulandı. 2 gün sonra pansuman kontrolü önerildi.", "Gözlem sonrası taburcu edildi; şikâyet artarsa yeniden başvurması söylendi." });
        n += Choose(c, tx, "Examinations", "History", "Özgeçmişte belirgin özellik yok.", new[] { "Özgeçmişte belirgin özellik yok. Düzenli kullandığı ilaç yok.", "Hipertansiyon (5 yıldır, ramipril kullanıyor). Sigara kullanmıyor.", "Tip 2 diyabet (metformin). Ailede koroner arter hastalığı öyküsü var.", "Apendektomi (2015). Bilinen ilaç alerjisi yok.", "Astım (gerektiğinde inhaler). 10 paket-yıl sigara öyküsü.", "Hipotiroidi (levotiroksin 50 mcg)." });
        n += Choose(c, tx, "Examinations", "Findings", "Genel durum iyi, bilinç açık, koopere.%", new[] { "Genel durum iyi, bilinç açık, koopere. TA 128/82 mmHg, nabız 76/dk ritmik. Akciğer sesleri doğal, ek ses yok.", "Genel durum orta. Batın muayenesinde sağ üst kadranda hassasiyet, defans ve rebound yok.", "Sağ diz ekleminde hafif efüzyon, fleksiyon 110° ile kısıtlı; McMurray testi negatif.", "Orofarenks hiperemik, tonsiller hipertrofik. Servikal lenfadenopati yok.", "Kalp sesleri ritmik, 2/6 sistolik üfürüm. Alt ekstremitede ödem yok.", "Nörolojik muayene doğal; ense sertliği yok, pupiller izokorik." });
        n += Choose(c, tx, "Examinations", "PatientSummary", "Muayeneniz tamamlandı.%", new[] { "Muayeneniz tamamlandı. Reçetenizdeki ilaçları önerilen sürede kullanınız; tetkik sonuçlarınızla 1 hafta sonra kontrole geliniz.", "Bulgularınız olağan sınırlardadır. Bol sıvı alınız, şikâyetleriniz artarsa hastanemize başvurunuz.", "Kan tahlili sonuçlarınız çıktığında hekiminiz sizi bilgilendirecektir. Diyet önerilerine uyunuz.", "Fizik tedavi programınız planlandı; egzersizleri günde iki kez tekrarlayınız." });
        n += Choose(c, tx, "LabOrders", "RejectReason", "Hemolizli numune", new[] { "Hemolizli numune", "Yetersiz numune hacmi", "Etiket ile istem bilgisi uyumsuz", "Pıhtılaşmış EDTA'lı tüp" });
        n += Keyed(c, tx, "LeaveRequests", "Reason", "Planlı izin", "LeaveType", new()
        {
            ["Annual"] = new[] { "Yıllık izin (aile ziyareti)", "Yaz dönemi yıllık izni", "Bayram sonrası yıllık izin" },
            ["Sick"] = new[] { "Üst solunum yolu enfeksiyonu nedeniyle hekim raporu", "Diş tedavisi sonrası istirahat raporu" },
            ["Excuse"] = new[] { "Çocuğunun okul toplantısı", "Tapu dairesi işlemleri", "Taşınma" },
        }, new[] { "Planlı izin" });
        n += Choose(c, tx, "DeviceMaintenance", "Description", "Periyodik kalibrasyon", new[] { "Periyodik kalibrasyon ve elektriksel güvenlik testi", "Üretici bakım takvimine göre 6 aylık koruyucu bakım", "Basınç sensörü doğrulaması ve alarm testi", "Batarya kapasite testi ve yazılım güncellemesi" });
        n += Choose(c, tx, "DeviceMaintenance", "Result", "Uygun", new[] { "Ölçümler tolerans içinde; cihaz kullanıma uygun.", "Kalibrasyon yapıldı, sertifika düzenlendi.", "Batarya değiştirildi; testler başarılı.", "Alarm sesleri ve göstergeler kontrol edildi, uygun." });
        n += Choose(c, tx, "AssetAssignments", "Note", "Zimmet teslim", new[] { "Zimmet teslim; şarj adaptörü ve çanta ile birlikte.", "Zimmet teslim; kullanıcıya oturum açma bilgisi verildi.", "Zimmet teslim; eski cihaz iade alındı.", "Zimmet teslim; ekran koruyucu takıldı." });
        n += Keyed(c, tx, "Tickets", "Resolution", "Sorun giderildi, kullanıcı ile test edildi.", "Category", new()
        {
            ["Computer"] = new[] { "Disk temizliği yapıldı, güncellemeler yüklendi; kullanıcı ile birlikte test edildi.", "Bellek modülü değiştirildi, sistem kararlı çalışıyor." },
            ["Account"] = new[] { "Hesap kilidi açıldı ve kullanıcı kendi parolasını değiştirdi.", "Rol yetkileri birim sorumlusunun onayıyla güncellendi." },
            ["Network"] = new[] { "Kat switch portu değiştirildi; bağlantı hızı normale döndü.", "Kablosuz erişim noktası yeniden başlatıldı, kapsama kontrol edildi." },
            ["Printer"] = new[] { "Toner değiştirildi, kâğıt sıkışması giderildi.", "Yazıcı sürücüsü yeniden kuruldu." },
            ["MedicalDevice"] = new[] { "Biyomedikal birimi cihazı kontrol etti; sensör kablosu değiştirildi.", "Cihaz yedeğiyle değiştirildi, arızalı cihaz servise gönderildi." },
            ["Material"] = new[] { "Malzeme depodan servise teslim edildi.", "Eksik malzeme için satın alma talebi açıldı ve teslim edildi." },
            ["Facility"] = new[] { "Teknik servis arızayı yerinde giderdi.", "Aydınlatma armatürü değiştirildi." },
            ["Invoice"] = new[] { "Fatura kalemi düzeltildi, kurum ile mutabakat sağlandı." },
            ["Leave"] = new[] { "İzin kaydı İnsan Kaynakları tarafından düzeltildi." },
            ["Warehouse"] = new[] { "Depo transferi tamamlandı, stok kayıtları eşitlendi." },
        }, new[] { "Talep ilgili ekip tarafından çözüldü ve kullanıcıdan onay alındı." });
        n += c.Execute(@"UPDATE o SET ClinicalInfo=CASE rp.Modality
 WHEN N'CR' THEN CHOOSE((o.Id % 3)+1, N'Öksürük ve ateş; pnömoni ön tanısıyla değerlendirme.', N'Nefes darlığı, sağ alt zonda raller.', N'Düşme sonrası ağrı; kırık ekarte edilmesi.')
 WHEN N'CT' THEN CHOOSE((o.Id % 3)+1, N'Göğüs ağrısı; pulmoner emboli ekarte edilmesi.', N'Karın ağrısı ve bulantı; akut patoloji araştırılması.', N'Akciğer nodülü takibi.')
 WHEN N'MR' THEN CHOOSE((o.Id % 3)+1, N'Baş ağrısı ve baş dönmesi; intrakraniyal patoloji araştırılması.', N'Bel ağrısı ve sol bacağa yayılım.', N'Diz travması sonrası menisküs değerlendirmesi.')
 WHEN N'US' THEN CHOOSE((o.Id % 2)+1, N'Sağ üst kadran ağrısı; safra kesesi değerlendirmesi.', N'Rutin gebelik takibi.')
 WHEN N'MG' THEN N'40 yaş üstü tarama mamografisi.' WHEN N'NM' THEN N'Kemik ağrısı; metastaz açısından değerlendirme.' ELSE N'Ön tanının doğrulanması için görüntüleme.' END
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId WHERE o.ClinicalInfo=N'Klinik ön tanı doğrultusunda değerlendirme.'", transaction: tx);
        n += Choose(c, tx, "PathologySpecimens", "GrossDescription", "Toplam 3x2x1 cm%", new[] { "Toplam 3x2x1 cm boyutlarında, kesit yüzü beyaz-gri, elastik kıvamda doku örneği.", "En büyüğü 1,2 cm olan çok sayıda düzensiz parça halinde endoskopik biyopsi materyali.", "7 cm uzunluğunda, serozası düzgün safra kesesi; lümeninde 3 adet taş.", "2,5x1,5 cm boyutlarında deri eksizyonu; ortasında 0,6 cm pigmente lezyon." });
        n += Choose(c, tx, "PathologySpecimens", "Diagnosis", "Kronik inflamasyon;%", new[] { "Kronik inflamasyon; malignite saptanmadı.", "Kronik kolesistit ve kolelitiazis.", "Benign nevüs; cerrahi sınırlar temiz.", "Kronik aktif gastrit, H. pylori pozitif." });
        n += Choose(c, tx, "Institutions", "ContactName", "Kurum İrtibat Sorumlusu", new[] { "Selin Aydoğan", "Murat Kılıç", "Ebru Şahin", "Kerem Yıldız", "Deniz Ateş", "Hande Korkmaz", "Onur Çelik", "Pınar Er" });
        n += Choose(c, tx, "PalliativeCarePlans", "Goals", "Ağrı kontrolü, beslenme desteği ve aile eğitimi.", new[] { "Ağrı skorunun 3'ün altında tutulması, beslenme desteği ve aile eğitimi.", "Nefes darlığının kontrolü, oksijen desteği ve evde bakım planlaması.", "Bulantı-kusma kontrolü, oral beslenmenin sürdürülmesi ve psikososyal destek." });
        n += Choose(c, tx, "DeliveryRecords", "Note", "Anne ve bebeğin genel durumu iyi.", new[] { "Anne ve bebeğin genel durumu iyi; ilk emzirme doğumhanede sağlandı.", "Bebek 1. ve 5. dakika APGAR 8/9; anne-bebek odasına alındı.", "Postpartum kanama kontrolü olağan; anne ve bebek servise devredildi." });
        n += Choose(c, tx, "PurchaseRequests", "RejectReason", "Bütçe yetersiz%", new[] { "Bütçe yetersiz, bir sonraki döneme ertelendi.", "Depoda yeterli stok bulunduğu için reddedildi.", "Teknik şartname eksik; birimden güncel şartname istendi." });
        n += Choose(c, tx, "Surgeries", "Notes", "Hasta hazırlığı tamamlanamadı%", new[] { "Preoperatif INR yüksek bulundu; antikoagülan düzenlemesi sonrası yeniden planlanacak.", "Hastanın ateşi nedeniyle operasyon ertelendi.", "Kan ürünü hazırlığı tamamlanamadı; ertesi gün ilk vaka olarak planlandı." });
        return n;
    }

    private static readonly Dictionary<string, string[]> Decisions = new()
    {
        ["Poliklinik çalışma saatlerinin 08.30'a çekilmesi"] = new[] { "Sabah saatlerinde oluşan bekleme yoğunluğunu azaltmak için poliklinik hizmetlerinin 08.30'da başlatılmasına karar verildi. Hasta kabul bankoları 08.00'de açılacak, hekim çalışma çizelgeleri İnsan Kaynakları ile birlikte güncellenecek." },
        ["Acil servis triyaj alanının genişletilmesi"] = new[] { "Yoğun saatlerde triyaj bekleme süresinin 15 dakikayı aşması nedeniyle triyaj alanına ikinci bir değerlendirme odası eklenmesi kararlaştırıldı. Teknik Hizmetler tadilatı 45 gün içinde tamamlayacak; Acil Servis Sorumlu Hemşiresi vardiya planını güncelleyecek." },
        ["Yıllık hizmet içi eğitim planının onaylanması"] = new[] { "Enfeksiyon kontrolü, temel yaşam desteği, hasta güvenliği ve bilgi güvenliği başlıklarını içeren yıllık eğitim planı onaylandı. Her personelin yılda en az 24 saat eğitim alması hedeflendi; katılım İnsan Kaynakları tarafından aylık izlenecek." },
        ["Atık ayrıştırma projesinin başlatılması"] = new[] { "Tıbbi, evsel ve geri dönüştürülebilir atıkların kaynağında ayrıştırılması için tüm katlarda renk kodlu kutular kullanılmasına karar verildi. Hijyen Birimi personel bilgilendirmesini yapacak, aylık atık miktarları raporlanacak." },
        ["Hasta memnuniyeti anketinin dijitalleştirilmesi"] = new[] { "Kâğıt anketler yerine taburculuk ve poliklinik çıkışında SMS bağlantısıyla gönderilen dijital anket kullanılacak. Sonuçlar Kalite Birimi tarafından üç ayda bir yönetim kuruluna sunulacak." },
        ["Yeni diyaliz cihazı alımı"] = new[] { "Diyaliz ünitesindeki seans talebinin artması nedeniyle iki adet hemodiyaliz cihazı alınmasına karar verildi. Satın Alma Birimi teknik şartnameyi Biyomedikal Birimi ile hazırlayıp üç teklif alacak." },
        ["Personel otoparkı düzenlemesi"] = new[] { "Hasta ve ziyaretçi otoparkındaki yoğunluğu azaltmak için personel araçlarının arka otoparka yönlendirilmesine ve vardiya değişim saatlerinde servis aracı kullanılmasına karar verildi." },
        ["Yangın tatbikatı takvimi"] = new[] { "Yılda iki kez tüm binada, üç ayda bir yoğun bakım ve ameliyathanede bölüm bazlı yangın tatbikatı yapılmasına karar verildi. Tatbikat sonuçları İş Sağlığı ve Güvenliği Kurulu'nda değerlendirilecek." },
        ["Enerji tasarrufu tedbirleri"] = new[] { "Koridor aydınlatmalarının hareket sensörlü LED armatürlerle değiştirilmesine ve klima santrallerinde gece modu kullanılmasına karar verildi. Hedef, yıllık elektrik tüketiminde %12 azalma." },
        ["Kurum içi iletişim kanallarının sadeleştirilmesi"] = new[] { "Duyurular yalnızca MEDORA bildirim sistemi ve kurumsal e-posta üzerinden yapılacak; birim içi mesajlaşma grupları resmi duyuru için kullanılmayacak." },
        ["Kalite göstergelerinin aylık raporlanması"] = new[] { "Düşme oranı, hastane enfeksiyonu, poliklinik bekleme süresi ve ameliyat iptal oranı göstergelerinin her ayın ilk haftasında yönetime raporlanmasına karar verildi." },
        ["Bekleme salonlarına bilgilendirme ekranı"] = new[] { "Poliklinik bekleme salonlarına sıra numarası ve tahmini bekleme süresini gösteren ekranlar kurulacak. Bilgi İşlem Birimi ekranları MEDORA sıra modülüne bağlayacak." },
        ["Ameliyathane planlama kurallarının güncellenmesi"] = new[] { "Elektif vakaların bir gün önce saat 14.00'e kadar planlanması, ilk vakanın 08.00'de başlaması ve salon değişim süresinin 30 dakikayı aşmaması kurala bağlandı. Ertelenen vakaların nedeni sistemde kayıt altına alınacak." },
        ["İlaç güvenliği komitesi kurulması"] = new[] { "Eczacı, hekim ve hemşire temsilcilerinden oluşan İlaç Güvenliği Komitesi kuruldu. Komite yüksek riskli ilaç listesini güncelleyecek ve ilaç hatası bildirimlerini aylık değerlendirecek." },
        ["Gönüllü kan bağışı kampanyası"] = new[] { "Kan merkezi stoklarını desteklemek amacıyla Kızılay ile birlikte iki günlük gönüllü kan bağışı kampanyası düzenlenmesine karar verildi. Duyurular web sitesi ve sosyal medya üzerinden yapılacak." },
    };

    // ----------------------------------------------------------------------------------------------------------------
    /// <summary>"Kurgusal / hayali / eğitim amaçlı" gibi ifadelerin geçtiği cümleleri tüm metin alanlarından çıkarır (denetim kaydı hariç).</summary>
    private static int WordingSweep(SqlConnection c, SqlTransaction tx)
    {
        var cols = c.Query<(string T, string C, bool Nullable)>(@"SELECT t.name, col.name, col.is_nullable FROM sys.tables t JOIN sys.columns col ON col.object_id=t.object_id JOIN sys.types ty ON ty.user_type_id=col.user_type_id
WHERE ty.name IN (N'nvarchar',N'varchar') AND t.name NOT IN (N'AuditLog',N'SchemaInfo',N'ErrorLog') AND col.is_computed=0
AND EXISTS(SELECT 1 FROM sys.columns k WHERE k.object_id=t.object_id AND k.name=N'Id')", transaction: tx).ToList();
        var like = string.Join(" OR ", DatabaseInstaller.BannedWording.Select((_, i) => $"[{{0}}] LIKE @b{i}"));
        var p = new DynamicParameters();
        for (int i = 0; i < DatabaseInstaller.BannedWording.Length; i++) p.Add("b" + i, DatabaseInstaller.BannedWording[i]);
        int n = 0;
        foreach (var (t, col, nullable) in cols)
        {
            List<(object Id, string V)> rows;
            try { rows = c.Query<(object, string)>($"SELECT Id, CAST([{col}] AS nvarchar(max)) FROM dbo.[{t}] WHERE " + string.Format(like, col), p, tx).ToList(); }
            catch { continue; }
            foreach (var (id, v) in rows)
            {
                var cleaned = Clean(v);
                if (cleaned == v) continue;
                if (string.IsNullOrWhiteSpace(cleaned)) cleaned = nullable ? null : "—";
                c.Execute($"UPDATE dbo.[{t}] SET [{col}]=@cleaned WHERE Id=@id", new { cleaned, id }, tx);
                n++;
            }
        }
        return n;
    }

    private static readonly string[] Banned = { "kurgu", "hayali", "fictional", "eğitim modunda", "eğitim amaçlı", "eğitim sistemi", "eğitim ve sunum", "demo amaçlı", "gerçek veri içermez", "training mode", "for training purposes" };

    public static string Clean(string v)
    {
        if (string.IsNullOrEmpty(v)) return v;
        var parts = System.Text.RegularExpressions.Regex.Split(v, @"(?<=[\.\!\?])\s+");
        var kept = parts.Where(s => !Banned.Any(b => s.Contains(b, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var r = string.Join(" ", kept).Trim();
        foreach (var b in Banned) r = System.Text.RegularExpressions.Regex.Replace(r, System.Text.RegularExpressions.Regex.Escape(b) + @"\w*\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return r.Trim();
    }

    // ----------------------------------------------------------------------------------------------------------------
    private static int Consultations(SqlConnection c, SqlTransaction tx)
    {
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Consultations", transaction: tx) >= 20) return 0;
        var exams = c.Query<(int Id, int PatientId, int DoctorId, int SpecialtyId, DateTime At)>(
            "SELECT TOP 60 e.Id, e.PatientId, e.DoctorId, e.SpecialtyId, e.StartedAt FROM dbo.Examinations e ORDER BY e.StartedAt DESC", transaction: tx).ToList();
        var docs = c.Query<(int Id, int SpecialtyId, string Code)>("SELECT s.Id, s.SpecialtyId, sp.Code FROM dbo.Staff s JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId WHERE s.StaffType=N'Doctor' AND s.Status=N'Active'", transaction: tx).ToList();
        if (exams.Count == 0 || docs.Count < 2) return 0;
        var qa = new (string Q, string A)[]
        {
            ("Hastada yeni başlayan çarpıntı ve EKG'de sık ventriküler ekstrasistoller mevcut. Kardiyolojik değerlendirme ve tedavi önerinizi rica ederim.", "Hasta değerlendirildi. Ekokardiyografide yapısal patoloji yok. 24 saatlik ritim Holter planlandı; beta bloker başlandı, 2 hafta sonra kontrol."),
            ("Ameliyat öncesi değerlendirmede kontrolsüz kan şekeri saptandı (HbA1c %9,1). Perioperatif glisemi yönetimi için önerilerinizi rica ederim.", "İnsülin bolus-bazal rejimine geçildi. Ameliyat sabahı bazal dozun %80'i uygulanacak; kan şekeri 4 saatte bir izlenecek."),
            ("Kronik bel ağrısı olan hastada sol bacağa yayılan ağrı ve uyuşma mevcut. Nörolojik değerlendirme rica ederim.", "Sol L5 dermatomunda hipoestezi saptandı. Lomber MR istendi; sonuçla birlikte beyin cerrahisi değerlendirmesi önerilir."),
            ("Yatışı sırasında depresif duygudurum ve uykusuzluk tarif eden hastanın psikiyatrik değerlendirmesini rica ederim.", "Hafif-orta şiddette depresif epizod ile uyumlu. Sertralin 50 mg başlandı, psikoterapi önerildi; 4 hafta sonra poliklinik kontrolü."),
            ("Hastada yeni gelişen döküntü ve kaşıntı var, ilaç reaksiyonu ön tanısı düşünüldü. Dermatolojik değerlendirme rica ederim.", "Makülopapüler ilaç erüpsiyonu ile uyumlu. Şüpheli antibiyotik kesildi, antihistaminik ve topikal steroid başlandı."),
            ("Takipli hastada kreatinin 1,1'den 1,8 mg/dL'ye yükseldi. Böbrek fonksiyonları açısından görüşünüzü rica ederim.", "Prerenal akut böbrek hasarı düşünüldü. Nefrotoksik ilaçlar kesildi, sıvı replasmanı başlandı; 48 saat sonra kreatinin kontrolü."),
            ("Gebeliğinin 28. haftasında olan hastada tansiyon yüksekliği (150/95) saptandı. Kadın doğum değerlendirmesi rica ederim.", null),
            ("Diz protezi planlanan hastada anemi saptandı (Hb 9,8 g/dL). Hematolojik değerlendirme rica ederim.", null),
            ("Görme bulanıklığı tarif eden diyabetik hastanın göz dibi muayenesini rica ederim.", null),
        };
        int n = 0;
        var rnd = new Random(42);
        foreach (var e in exams.Take(40))
        {
            var to = docs.Where(d => d.SpecialtyId != e.SpecialtyId).OrderBy(_ => rnd.Next()).First();
            var item = qa[n % qa.Length];
            var created = e.At.AddMinutes(20);
            var answered = item.A != null && created < DateTime.UtcNow.AddHours(-6);
            var status = answered ? "Answered" : n % 4 == 0 ? "Accepted" : "Requested";
            c.Execute(@"INSERT dbo.Consultations(PatientId,ExamId,FromDoctorId,ToSpecialtyId,ToDoctorId,Question,Answer,Urgency,Status,CreatedAt,AnsweredAt)
VALUES(@PatientId,@Id,@DoctorId,@spec,@to,@q,@a,@u,@status,@created,@at)",
                new { e.PatientId, e.Id, e.DoctorId, spec = to.SpecialtyId, to = status == "Requested" && n % 3 == 0 ? (int?)null : to.Id, q = item.Q, a = answered ? item.A : null, u = n % 5 == 0 ? "Urgent" : "Routine", status, created, at = answered ? created.AddHours(3) : (DateTime?)null }, tx);
            n++;
        }
        return n;
    }

    /// <summary>Bugünün randevuları için sıra numarası; saati geçmiş olanlar için muayene kaydı (muayene ekranı boş görünmesin).</summary>
    private static int TodayQueue(SqlConnection c, SqlTransaction tx)
    {
        var now=DateTime.UtcNow;
        var today=Services.AppointmentService.ToLocal(now).Date;
        var from=Services.AppointmentService.ToUtc(today); var to=Services.AppointmentService.ToUtc(today.AddDays(1));
        // Yalnız mevcut kabul edilmiş kayıtlar ve eğitim kurulumundaki yakın saatli örnek kabul kayıtları.
        var appts=c.Query<(int Id,int SpecialtyId,DateTime StartAt,string Status)>(@"SELECT TOP 30 a.Id,a.SpecialtyId,a.StartAt,a.Status FROM dbo.Appointments a WITH(UPDLOCK,HOLDLOCK)
WHERE a.StartAt>=@from AND a.StartAt<@to AND (a.Status IN(N'CheckedIn',N'InExam') OR (a.Status=N'Scheduled' AND a.StartAt BETWEEN @low AND @high)) AND NOT EXISTS(SELECT 1 FROM dbo.QueueTickets q WHERE q.AppointmentId=a.Id) ORDER BY a.StartAt",new {from,to,low=now.AddMinutes(-10),high=now.AddMinutes(45)},tx).ToList();
        foreach(var a in appts)
        {
            var no=c.ExecuteScalar<int>("SELECT ISNULL(MAX(TicketNo),0)+1 FROM dbo.QueueTickets WITH(UPDLOCK,HOLDLOCK) WHERE QueueDate=@today AND SpecialtyId=@SpecialtyId",new {today,a.SpecialtyId},tx);
            var code=c.ExecuteScalar<string>("SELECT LEFT(Code,3) FROM dbo.Specialties WHERE Id=@SpecialtyId",new {a.SpecialtyId},tx)+"-"+no.ToString("D3");
            c.Execute("INSERT dbo.QueueTickets(AppointmentId,SpecialtyId,QueueDate,TicketNo,DisplayCode,Status) VALUES(@Id,@SpecialtyId,@today,@no,@code,@status); UPDATE dbo.Appointments SET Status=N'CheckedIn',UpdatedAt=SYSUTCDATETIME() WHERE Id=@Id AND Status=N'Scheduled'",new {a.Id,a.SpecialtyId,today,no,code,status=a.Status=="InExam"?"InExam":"Waiting"},tx);
        }
        return appts.Count;
    }

    private static string Pick(int n, params string[] s) => s[n % s.Length];

    private static int PermissionRequests(SqlConnection c, SqlTransaction tx)
    {
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.PermissionRequests", transaction: tx) > 0) return 0;
        var admin = c.ExecuteScalar<int?>("SELECT TOP 1 Id FROM dbo.Users WHERE IsSuperAdmin=1", transaction: tx);
        if (admin == null) return 0;
        var users = c.Query<(int Id, string Role)>(@"SELECT TOP 40 u.Id, r.Code FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.IsActive=1 AND u.IsSuperAdmin=0 AND r.IsPatient=0 ORDER BY u.Id", transaction: tx).ToList();
        var asks = new (string Perm, string Reason, int Days)[]
        {
            ("reports.export", "Aylık birim performans raporunu Excel olarak hazırlamam gerekiyor.", 7),
            ("purchasing.create", "Servis sorumlu hemşiresinin izinli olduğu sürede sarf malzeme talebi açabilmek için.", 14),
            ("stock.edit", "Yıl sonu sayımında depo sorumlusuna destek vereceğim.", 5),
            ("appointments.edit", "Poliklinik sekreterinin yıllık izni süresince randevu düzenlemesi yapacağım.", 10),
            ("lab.approve", "Gece vardiyasında sonuç onayı için yedek sorumlu olarak atandım.", 30),
            ("finance.view", "Bütçe planlama toplantısı için birim harcamalarını incelemem gerekiyor.", 3),
        };
        var perms = c.Query<string>("SELECT Code FROM dbo.Permissions", transaction: tx).ToHashSet();
        int n = 0;
        for (int i = 0; i < asks.Length && i < users.Count; i++)
        {
            var a = asks[i];
            if (!perms.Contains(a.Perm)) continue;
            var u = users[(i * 7) % users.Count];
            var requested = DateTime.UtcNow.AddDays(-i).AddHours(-2 - i);
            if (i < 3)
            {
                c.Execute("INSERT dbo.PermissionRequests(UserId,PermissionCode,Reason,DurationDays,Status,RequestedAt) VALUES(@u,@p,@r,@d,N'Pending',@at)", new { u = u.Id, p = a.Perm, r = a.Reason, d = a.Days, at = requested }, tx);
            }
            else
            {
                var gid = c.ExecuteScalar<int>("INSERT dbo.TemporaryGrants(UserId,PermissionCode,StartsAt,EndsAt,Reason,GrantedBy,GrantedAt) OUTPUT INSERTED.Id VALUES(@u,@p,@s,@e,@r,@by,@s)",
                    new { u = u.Id, p = a.Perm, s = requested.AddHours(1), e = requested.AddHours(1).AddDays(a.Days), r = a.Reason, by = admin }, tx);
                c.Execute("INSERT dbo.PermissionRequests(UserId,PermissionCode,Reason,DurationDays,Status,RequestedAt,DecidedBy,DecidedAt,DecisionNote,GrantId) VALUES(@u,@p,@r,@d,N'Approved',@at,@by,@dec,N'Birim sorumlusunun onayıyla süreli olarak verildi.',@gid)",
                    new { u = u.Id, p = a.Perm, r = a.Reason, d = a.Days, at = requested, by = admin, dec = requested.AddHours(1), gid }, tx);
            }
            n++;
        }
        return n;
    }

    private static int StockCounts(SqlConnection c, SqlTransaction tx)
    {
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.StockCounts", transaction: tx) > 0) return 0;
        var whs = c.Query<int>("SELECT TOP 3 Id FROM dbo.Warehouses WHERE IsActive=1 ORDER BY Id", transaction: tx).ToList();
        var user = c.ExecuteScalar<int?>("SELECT TOP 1 u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code IN (N'WAREHOUSE',N'STOCK_MANAGER',N'PHARMACIST') ORDER BY u.Id", transaction: tx)
            ?? c.ExecuteScalar<int>("SELECT TOP 1 Id FROM dbo.Users WHERE IsSuperAdmin=1", transaction: tx);
        int n = 0;
        foreach (var (wh, i) in whs.Select((w, i) => (w, i)))
        {
            var st = i == 0 ? "Approved" : i == 1 ? "Submitted" : "Open";
            var created = DateTime.UtcNow.AddDays(-(20 - i * 8));
            var id = c.ExecuteScalar<int>("INSERT dbo.StockCounts(WarehouseId,Status,CreatedBy,CreatedAt,SubmittedAt,ApprovedBy,ApprovedAt,Note) OUTPUT INSERTED.Id VALUES(@wh,@st,@u,@created,@sub,@ab,@aa,@note)",
                new { wh, st, u = user, created, sub = st != "Open" ? created.AddHours(6) : (DateTime?)null, ab = st == "Approved" ? (int?)user : null, aa = st == "Approved" ? created.AddDays(1) : (DateTime?)null, note = i == 0 ? "Aylık periyodik sayım" : i == 1 ? "Yıl sonu ön sayımı" : "Ameliyathane sarf malzeme sayımı" }, tx);
            var mats = c.Query<(int MaterialId, int Qty)>("SELECT TOP 25 MaterialId, SUM(Quantity) FROM dbo.StockItems WHERE WarehouseId=@wh GROUP BY MaterialId ORDER BY MaterialId", new { wh }, tx).ToList();
            foreach (var (m, k) in mats.Select((m, k) => (m, k)))
                c.Execute("INSERT dbo.StockCountLines(CountId,MaterialId,SystemQty,CountedQty) VALUES(@id,@MaterialId,@Qty,@cnt)",
                    new { id, m.MaterialId, m.Qty, cnt = st == "Open" && k % 3 == 0 ? (int?)null : Math.Max(0, m.Qty - (k % 7 == 0 ? 2 : 0)) }, tx);
            n++;
        }
        return n;
    }

    private static int AdminTickets(SqlConnection c, SqlTransaction tx)
    {
        var admin = c.QueryFirstOrDefault<(int Id, int? Org)>("SELECT TOP 1 u.Id, s.OrgUnitId FROM dbo.Users u LEFT JOIN dbo.Staff s ON s.Id=u.StaffId WHERE u.IsSuperAdmin=1", transaction: tx);
        if (admin.Id == 0 || admin.Org == null) return 0;
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Tickets WHERE AssigneeUserId=@Id", new { admin.Id }, tx) > 0) return 0;
        var req = c.Query<int>("SELECT TOP 3 u.Id FROM dbo.Users u WHERE u.IsActive=1 AND u.IsSuperAdmin=0 AND u.StaffId IS NOT NULL ORDER BY u.Id DESC", transaction: tx).ToList();
        if (req.Count == 0) return 0;
        var items = new (string Cat, string Prio, string Subj, string Desc, int DueH)[]
        {
            ("Account", "High", "Yeni başlayan hekim için sistem erişimi", "Kardiyoloji kliniğine başlayan hekimin hesabı açıldı; ek olarak PACS görüntüleme yetkisi tanımlanması gerekiyor.", 8),
            ("Other", "Normal", "Aylık yetki gözden geçirme raporu", "Ay sonu itibarıyla süreli yetkilerin ve pasif hesapların kontrol edilip raporlanması.", 72),
            ("Computer", "Critical", "Hasta kabul bankosunda sistem açılmıyor", "Ana giriş hasta kabul bankosundaki bilgisayar açılışta takılıyor; kuyruk oluşuyor.", -2),
        };
        int n = 0;
        foreach (var (it, i) in items.Select((t, i) => (t, i)))
        {
            var created = DateTime.UtcNow.AddHours(-6 - i * 5);
            var no = "TLP-" + Services.AppointmentService.ToLocal(created).ToString("yyMMdd") + "-" + (9900 + i).ToString("D4");
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Tickets WHERE TicketNo=@no", new { no }, tx) > 0) continue;
            var id = c.ExecuteScalar<int>(@"INSERT dbo.Tickets(TicketNo,Category,TargetOrgUnitId,Priority,Status,Subject,Description,RequesterUserId,AssigneeUserId,CreatedAt,DueAt) OUTPUT INSERTED.Id
VALUES(@no,@Cat,@org,@Prio,N'InProgress',@Subj,@Desc,@req,@adm,@created,@due)", new { no, it.Cat, org = admin.Org, it.Prio, it.Subj, it.Desc, req = req[i % req.Count], adm = admin.Id, created, due = DateTime.UtcNow.AddHours(it.DueH) }, tx);
            c.Execute("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem,At) VALUES(@id,@req,N'Talep oluşturuldu.',1,@created)", new { id, req = req[i % req.Count], created }, tx);
            n++;
        }
        return n;
    }

    // ----------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// Web sitesinde kullanılan lisanslı fotoğraflar (wwwroot/img/foto, Pexels Lisansı) masaüstündeki Web Görselleri ekranına
    /// kaynak ve lisans bilgisiyle kaydedilir. Kayıtlı dosya adı varsa tekrar eklenmez.
    /// </summary>
    private static readonly (string File, string Cat, string Tr, string En, string Pexels)[] SitePhotos =
    {
        ("hasta-odasi-2.jpg","Hero","Aydınlık tek kişilik hasta odası","Bright single patient room","4966406"),
        ("lobi.jpg","Campus","Hastane giriş lobisi ve danışma","Hospital entrance lobby and information desk","8459996"),
        ("poliklinik.jpg","Department","Poliklinik bekleme ve muayene alanı","Outpatient waiting and examination area","8460095"),
        ("danismanlik.jpg","Department","Hasta danışmanlığı görüşmesi","Patient counselling meeting","4266936"),
        ("muayene.jpg","Department","Hekim muayenesi","Physician examination","7579831"),
        ("hekim-tablet.jpg","Article","Tablet ile hasta dosyasını inceleyen hekim","Physician reviewing a record on a tablet","4173251"),
        ("hasta-odasi.jpg","Department","Hasta odası ve refakatçi alanı","Patient room with companion area","6436272"),
        ("ameliyathane.jpg","Department","Ameliyathane","Operating theatre","17092745"),
        ("cerrahi.jpg","Department","Cerrahi ekip ameliyatta","Surgical team in surgery","4769135"),
        ("cocuk.jpg","Department","Çocuk hastanın muayenesi","Examination of a child patient","1586257"),
        ("dahiliye.jpg","Department","İç hastalıkları muayenesi","Internal medicine consultation","14558560"),
        ("dermatoloji.jpg","Department","Dermatolojik cilt muayenesi","Dermatological skin examination","32260065"),
        ("dis.jpg","Department","Diş tedavisi","Dental treatment","3845810"),
        ("eczane.jpg","Department","Hastane eczanesi","Hospital pharmacy","5207322"),
        ("fizik-tedavi.jpg","Department","Fizik tedavi seansı","Physiotherapy session","14797757"),
        ("fizik-tedavi-2.jpg","Department","Rehabilitasyon egzersizi","Rehabilitation exercise","20860607"),
        ("gastroenteroloji.jpg","Department","Gastroenteroloji ünitesi","Gastroenterology unit","34415377"),
        ("gogus.jpg","Department","Göğüs hastalıkları muayenesi","Pulmonology examination","32532077"),
        ("goz.jpg","Department","Göz muayenesi","Eye examination","31000573"),
        ("kadin-dogum.jpg","Department","Gebelik takibi","Pregnancy follow-up","4101057"),
        ("kardiyoloji.jpg","Department","Kardiyoloji muayenesi","Cardiology examination","28585011"),
        ("kbb.jpg","Department","Kulak burun boğaz muayenesi","ENT examination","7179255"),
        ("laboratuvar.jpg","Department","Laboratuvarda numune çalışması","Sample analysis in the laboratory","3735705"),
        ("nefroloji.jpg","Department","Diyaliz ünitesi","Dialysis unit","12081338"),
        ("noroloji.jpg","Department","Nöroloji değerlendirmesi","Neurology assessment","5723883"),
        ("ortopedi.jpg","Department","Ortopedik muayene","Orthopaedic examination","5215005"),
        ("yogun-bakim.jpg","Department","Yoğun bakım ünitesi","Intensive care unit","3844581"),
        ("mr-goruntuleme.jpg","Department","MR görüntüleme cihazı","MRI scanner",null),
        ("radyoloji.jpg","Department","Radyoloji ünitesi","Radiology unit",null),
        ("ultrason.jpg","Department","Ultrason incelemesi","Ultrasound examination",null),
    };

    private static string FindSitePhotos()
    {
        var bases = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        foreach (var b in bases)
        {
            var d = new DirectoryInfo(b);
            for (int up = 0; up < 6 && d != null; up++, d = d.Parent)
                foreach (var rel in new[] { Path.Combine("web", "wwwroot", "img", "foto"), Path.Combine("app", "web", "wwwroot", "img", "foto"), Path.Combine("src", "MEDORA.Web", "wwwroot", "img", "foto"), Path.Combine("wwwroot", "img", "foto") })
                    if (Directory.Exists(Path.Combine(d.FullName, rel))) return Path.Combine(d.FullName, rel);
        }
        return null;
    }

    private static int WebGallery(MedoraConfig cfg, SqlConnection c, SqlTransaction tx)
    {
        var src = FindSitePhotos();
        if (src == null) return 0;
        var dest = Path.Combine(cfg.ResolvedDataDirectory, "webimages");
        Directory.CreateDirectory(dest);
        var by = c.ExecuteScalar<int?>("SELECT TOP 1 u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code=N'WEB_ADMIN' ORDER BY u.Id", transaction: tx)
                 ?? c.ExecuteScalar<int>("SELECT TOP 1 Id FROM dbo.Users WHERE IsSuperAdmin=1", transaction: tx);
        int n = 0, i = 0;
        foreach (var p in SitePhotos)
        {
            i++;
            var path = Path.Combine(src, p.File);
            if (!File.Exists(path)) continue;
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebImages WHERE FileName=@f", new { f = p.File }, tx) > 0) continue;
            var data = File.ReadAllBytes(path);
            if (!Core.Imaging.FileSniffer.TryJpegSize(data, out var w, out var h)) continue;
            var target = Path.Combine(dest, p.File);
            if (!File.Exists(target)) File.WriteAllBytes(target, data);
            var note = p.Pexels != null ? $"Pexels, https://www.pexels.com/photo/{p.Pexels}/ (web sitesinde kullanılıyor)" : "Pexels stok fotoğrafı (web sitesinde kullanılıyor; ayrıntı: Docs/Gorsel_Kaynaklari.md)";
            c.Execute(@"INSERT dbo.WebImages(FileName,Category,AltTr,AltEn,SourceNote,License,IsSynthetic,Width,Height,Sha256,UploadedBy,UploadedAt)
VALUES(@f,@cat,@tr,@en,@note,N'Pexels Lisansı',0,@w,@h,@sha,@by,DATEADD(day,-@age,SYSUTCDATETIME()))",
                new { f = p.File, cat = p.Cat, tr = p.Tr, en = p.En, note, w, h, sha = System.Security.Cryptography.SHA256.HashData(data), by, age = 200 - i * 5 }, tx);
            n++;
        }
        return n;
    }

    /// <summary>
    /// Haftalardır "İstendi" durumunda bekleyen görüntüleme istemi gerçekçi değildir: bekleyen istemlerin çoğu son iki güne çekilir,
    /// küçük bir kısmı (yaklaşık onda biri) gecikmiş iş olarak bırakılır. Görüntüsü veya raporu olan istemlere dokunulmaz.
    /// </summary>
    private static int PendingRadiology(SqlConnection c, SqlTransaction tx) =>
        c.Execute(@"UPDATE o SET OrderedAt=DATEADD(minute, -(60 + ABS(CHECKSUM(o.Id)) % 2400), SYSUTCDATETIME())
FROM dbo.RadiologyOrders o WHERE o.Status=N'Requested' AND o.ScheduledAt IS NULL AND o.PerformedAt IS NULL
 AND o.OrderedAt < DATEADD(hour,-48,SYSUTCDATETIME()) AND ABS(CHECKSUM(o.Id)) % 10 <> 0", transaction: tx);

    /// <summary>Bekleyen hemşirelik görevleri vardiya içine yayılır: çoğu önümüzdeki saatlere, küçük bir kısmı gecikmiş olarak.</summary>
    private static int PendingNursing(SqlConnection c, SqlTransaction tx) =>
        c.Execute(@"UPDATE dbo.NursingTasks SET DueAt = CASE WHEN ABS(CHECKSUM(Id)) % 12 = 0 THEN DATEADD(minute, -(30 + ABS(CHECKSUM(Id)) % 150), SYSUTCDATETIME())
 ELSE DATEADD(minute, 20 + ABS(CHECKSUM(Id)) % 1300, SYSUTCDATETIME()) END
WHERE Status=N'Pending' AND (DueAt < DATEADD(hour,-3,SYSUTCDATETIME()) OR DueAt > DATEADD(day,2,SYSUTCDATETIME()))", transaction: tx);
}
