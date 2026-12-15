using Dapper;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>Kurumsal web sitesinin çekirdek menüsü ve sayfaları (TR/EN). İçerik CMS'den düzenlenebilir.</summary>
public static class WebReference
{
    public sealed record Page(string Slug, string Section, string TitleTr, string TitleEn, string BodyTr, string BodyEn, bool Core, int Sort);

    public static readonly Page[] Pages =
    {
        new("hakkimizda","Corporate","Hakkımızda","About Us",

@"MEDORA Hastanesi, İstanbul'un Anadolu yakasında, Çekmeköy'ün sakin ve yeşil dokusu içinde, çağdaş tıbbın tüm olanaklarını sıcak ve kişisel bir hizmet anlayışıyla buluşturmak üzere kuruldu. 34 tıbbi branşta uzmanlaşmış hekim kadromuz, 16 tanı ve tedavi birimimiz ve deneyimli sağlık profesyonellerimizle; poliklinikten ameliyathaneye, yoğun bakımdan check-up programlarına kadar her aşamada aynı özeni gösteriyoruz.

Bizim için iyi sağlık hizmeti, yalnızca doğru tanı ve etkili tedaviden ibaret değildir. Hastanemize adım attığınız andan itibaren sizi dinleyen, sorularınıza zaman ayıran ve tedavi sürecinizi sizinle birlikte planlayan bir ekip bulmanızı istiyoruz. Bu nedenle her hastamızı kendi hekiminin, hemşiresinin ve hasta danışmanının birlikte izlediği bir bakım planıyla karşılıyoruz.

## Bütünleşik bir hastane
Hastanemizde tüm klinik ve idari birimler tek bir dijital altyapı üzerinde çalışır. Tahlil sonuçlarınız, görüntüleme raporlarınız, reçeteleriniz ve hekim notlarınız tek bir dosyada, yalnızca yetkili sağlık profesyonellerinin erişebileceği şekilde güvenle saklanır. Böylece farklı bölümlerden hekimleriniz aynı bilgiye anında ulaşır, tetkik tekrarları azalır ve kararlar daha hızlı alınır.

## Değerlerimiz
- **Hasta güvenliği ve mahremiyet:** Doğru hasta kimliklendirmesinden güvenli ilaç uygulamasına kadar her adımı ölçülebilir kurallarla yönetiyoruz.
- **Kanıta dayalı tıp:** Tanı ve tedavi kararlarımızı güncel bilimsel kılavuzlara ve multidisipliner konseylere dayandırıyoruz.
- **Şeffaf iletişim:** Tedavi seçeneklerini, olası riskleri ve maliyetleri anlaşılır bir dille, önceden paylaşıyoruz.
- **Sürekli gelişim:** Ekibimizin eğitimine ve kalite göstergelerimizin düzenli izlenmesine yatırım yapıyoruz.
- **Topluma ve çevreye duyarlılık:** Enerji verimliliği, atık yönetimi ve toplum sağlığı çalışmalarını kurum kültürümüzün parçası olarak görüyoruz.

## Rakamlarla MEDORA
Hastanemizde 34 tıbbi branş, 16 tanı ve tedavi birimi ile 18 idari departman tek çatı altında, uyum içinde çalışır. Acil servisimiz yılın her günü 24 saat hizmet verir; yoğun bakım ünitelerimiz, ameliyathanelerimiz ve görüntüleme merkezimiz en güncel teknolojiyle donatılmıştır.

Sağlığınızı emanet ettiğiniz her an, size ayrıcalıklı hissettirecek bir deneyim sunmak için buradayız.",
@"MEDORA Hospital was founded in the calm, green setting of Çekmeköy on Istanbul's Asian side to bring every possibility of modern medicine together with a warm, personal approach to care. With physicians specialised in 34 medical fields, 16 diagnostic and treatment units and experienced healthcare professionals, we offer the same attention at every stage, from outpatient clinics to operating theatres, intensive care and check-up programmes.

For us, good healthcare is more than an accurate diagnosis and effective treatment. From the moment you enter the hospital we want you to find a team that listens to you, makes time for your questions and plans your treatment together with you. That is why every patient is welcomed with a care plan followed jointly by their physician, nurse and patient adviser.

## An integrated hospital
All clinical and administrative units work on a single digital platform. Your test results, imaging reports, prescriptions and physician notes are kept securely in one record that only authorised healthcare professionals can access. Your physicians in different departments see the same information instantly, repeated tests are reduced and decisions are made faster.

## Our values
- **Patient safety and privacy:** From correct patient identification to safe medication, every step is managed by measurable rules.
- **Evidence-based medicine:** Our diagnostic and treatment decisions rest on current clinical guidelines and multidisciplinary boards.
- **Transparent communication:** We explain treatment options, possible risks and costs clearly and in advance.
- **Continuous improvement:** We invest in the training of our team and in regular monitoring of our quality indicators.
- **Responsibility to society and the environment:** Energy efficiency, waste management and public health work are part of our culture.

## MEDORA in numbers
34 medical specialties, 16 diagnostic and treatment units and 18 administrative departments work in harmony under one roof. Our emergency department is open 24 hours a day, every day of the year; our intensive care units, operating theatres and imaging centre are equipped with the latest technology.

We are here to make every moment you entrust your health to us an exceptional experience.", true, 1),
        new("yonetim","Corporate","Yönetim","Management",

@"MEDORA Hastanesi, tıbbi mükemmeliyet ile kurumsal yönetim ilkelerini bir arada yürüten, hesap verebilir ve şeffaf bir yönetim yapısına sahiptir. Stratejik kararlar Yönetim Kurulu tarafından belirlenir; günlük işleyiş Genel Müdürlük ve Başhekimlik koordinasyonunda yürütülür.

## Yönetim yapısı
- **Yönetim Kurulu:** Kurumun uzun vadeli stratejisini, yatırım önceliklerini ve kalite hedeflerini belirler.
- **Genel Müdürlük:** Bütçe, insan kaynakları, satın alma, bilgi teknolojileri ve destek hizmetlerinin planlanmasından sorumludur.
- **Başhekimlik:** Tıbbi hizmetlerin planlanmasını, hekim kadrosunun koordinasyonunu ve klinik kalitenin izlenmesini yürütür.
- **Hemşirelik Hizmetleri Müdürlüğü:** Bakım standartlarını, hemşire eğitimlerini ve servis organizasyonunu yönetir.
- **Kalite Yönetim Direktörlüğü:** İç denetimleri, iyileştirme projelerini ve hasta güvenliği göstergelerini takip eder.

## Komitelerimiz
Enfeksiyon kontrol, hasta güvenliği, ilaç ve tedavi, transfüzyon, etik ve bilgi güvenliği komitelerimiz düzenli aralıklarla toplanır. Komite kararları ilgili birimlere yazılı olarak iletilir ve uygulama sonuçları bir sonraki toplantıda değerlendirilir.

## Hesap verebilirlik
Tüm klinik ve idari işlemler elektronik olarak kayıt altına alınır; kim, ne zaman, hangi işlemi yaptı sorusunun yanıtı her zaman bellidir. Hasta görüş ve önerileri aylık olarak raporlanır ve yönetim gündemine taşınır.",
@"MEDORA Hospital has an accountable and transparent management structure that combines medical excellence with sound corporate governance. Strategic decisions are set by the Board of Directors; daily operations are run jointly by General Management and the Chief Physician's Office.

## Management structure
- **Board of Directors:** Sets the long-term strategy, investment priorities and quality targets.
- **General Management:** Responsible for budget, human resources, procurement, information technology and support services.
- **Chief Physician's Office:** Plans medical services, coordinates physicians and monitors clinical quality.
- **Directorate of Nursing:** Manages care standards, nurse training and ward organisation.
- **Quality Management Directorate:** Tracks internal audits, improvement projects and patient safety indicators.

## Our committees
Infection control, patient safety, drugs and therapeutics, transfusion, ethics and information security committees meet regularly. Decisions are communicated to units in writing and their results are reviewed at the next meeting.

## Accountability
All clinical and administrative actions are recorded electronically, so who did what and when is always known. Patient feedback is reported monthly and brought to the management agenda.", false, 2),
        new("kalite","Corporate","Kalite ve Güvenlik","Quality & Safety",

@"Kalite, MEDORA Hastanesi'nde bir birimin değil, her çalışanımızın sorumluluğudur. Kalite yönetim sistemimiz; düzenli iç denetimlere, ölçülebilir göstergelere, düzeltici ve önleyici faaliyetlere ve en önemlisi hastalarımızdan aldığımız geri bildirimlere dayanır.

## Hasta güvenliği
- **Doğru hasta kimliklendirme:** Her işlem öncesinde iki ayrı bilgiyle kimlik doğrulaması yapılır; barkodlu bileklikler ve numune etiketleri kullanılır.
- **Güvenli ilaç uygulaması:** Reçeteden uygulamaya kadar her adım elektronik olarak izlenir, yüksek riskli ilaçlar çift kontrolle verilir.
- **Güvenli cerrahi:** Ameliyat öncesi, sırası ve sonrasında uluslararası güvenli cerrahi kontrol listesi uygulanır.
- **Düşme ve bası yarası önleme:** Risk değerlendirmesi her yatışta yapılır ve bakım planına yansıtılır.

## Enfeksiyon kontrolü
El hijyeni uyumu düzenli olarak gözlemlenir ve birimlere geri bildirilir. Sterilizasyon ünitemizde her set izlenebilir şekilde işlenir; yoğun bakım ve ameliyathanelerde hava kalitesi sürekli takip edilir.

## Bilgi güvenliği
Sağlık bilgileriniz rol tabanlı yetkilendirme ile korunur; her erişim kayıt altına alınır. Belgeler ve tıbbi görüntüler şifrelenmiş olarak saklanır, yedekler şifreli ve düzenli olarak alınır.

## Sürekli iyileştirme
Kalite göstergelerimiz aylık olarak değerlendirilir; hedefin altında kalan her gösterge için sorumlusu ve süresi belli bir iyileştirme planı hazırlanır.",
@"At MEDORA Hospital quality is not the responsibility of a single department but of every member of staff. Our quality management system is based on regular internal audits, measurable indicators, corrective and preventive actions and, above all, the feedback we receive from our patients.

## Patient safety
- **Correct patient identification:** Identity is verified with two identifiers before every procedure; barcoded wristbands and specimen labels are used.
- **Safe medication:** Every step from prescription to administration is tracked electronically; high-risk medicines are double-checked.
- **Safe surgery:** The international safe surgery checklist is applied before, during and after every operation.
- **Fall and pressure ulcer prevention:** Risk is assessed at every admission and reflected in the care plan.

## Infection control
Hand hygiene compliance is observed regularly and fed back to units. Every set processed in our sterilisation unit is traceable; air quality in intensive care and operating theatres is monitored continuously.

## Information security
Your health information is protected with role-based access and every access is logged. Documents and medical images are stored encrypted and backups are taken regularly in encrypted form.

## Continuous improvement
Our quality indicators are reviewed monthly; any indicator below target receives an improvement plan with a named owner and deadline.", false, 3),
        new("misyon-vizyon","Corporate","Misyon ve Vizyon","Mission & Vision",

@"## Misyonumuz
Her hastamıza; güncel bilimsel bilgiye dayanan, güvenli, erişilebilir ve kişiye özel sağlık hizmetini, insan onuruna yakışan bir özen ve nezaketle sunmak. Hastalarımızın ve yakınlarının tedavi sürecinin her aşamasında bilgilendirildiği, dinlendiği ve kendini güvende hissettiği bir hastane olmak.

## Vizyonumuz
Tıbbi mükemmeliyeti, dijital dönüşümü ve sıcak hasta deneyimini bir araya getirerek İstanbul'da ve Türkiye'de referans gösterilen, hastalarının gönül rahatlığıyla tavsiye ettiği bir sağlık kurumu olmak.

## İlkelerimiz
- Her kararımızın merkezinde hastamızın sağlığı ve güvenliği vardır.
- Bilgiyi paylaşır, ekip olarak düşünür, birlikte karar veririz.
- Yaptığımız işin kalitesini ölçer, sonuçlarımızla yüzleşir ve sürekli geliştiririz.
- Hastalarımızın mahremiyetine ve kişisel verilerine en üst düzeyde saygı gösteririz.
- Çalışanlarımızın gelişimini, mutluluğunu ve güvenliğini hasta memnuniyetinin temeli olarak görürüz.",
@"## Our mission
To provide every patient with safe, accessible and personalised care based on current scientific knowledge, delivered with the respect and courtesy that human dignity deserves; to be a hospital where patients and their families are informed, listened to and feel safe at every stage of their treatment.

## Our vision
To be a healthcare institution recognised as a reference in Istanbul and Türkiye, recommended by its patients with confidence, by bringing together medical excellence, digital transformation and a warm patient experience.

## Our principles
- The health and safety of our patients is at the heart of every decision.
- We share knowledge, think as a team and decide together.
- We measure the quality of our work, face our results and keep improving.
- We respect the privacy and personal data of our patients at the highest level.
- We see the development, wellbeing and safety of our staff as the foundation of patient satisfaction.", false, 4),
        new("insan-kaynaklari","Corporate","İnsan Kaynakları","Careers",

@"MEDORA Hastanesi'nde başarının, birbirine güvenen ve birbirinden öğrenen insanların eseri olduğuna inanıyoruz. Hekimlerden hemşirelere, teknisyenlerden idari ekiplere kadar her çalışanımızın gelişimini destekleyen, adil ve şeffaf bir çalışma ortamı sunuyoruz.

## Neden MEDORA?
- **Sürekli eğitim:** Hizmet içi eğitim programları, kongre ve kurs destekleri, yeni başlayanlar için mentorluk.
- **Modern çalışma ortamı:** Kâğıtsız, bütünleşik bir dijital altyapı ve güncel tıbbi cihazlarla çalışma imkânı.
- **Adil değerlendirme:** Açık yetkinlik ölçütleri ve düzenli geri bildirim görüşmeleri.
- **Çalışan sağlığı ve güvenliği:** Periyodik sağlık taramaları, aşılama programları ve iş güvenliği eğitimleri.

## Başvuru süreci
Açık pozisyonlarımız için özgeçmişinizi, başvurmak istediğiniz birimi belirterek **ik@medora.com.tr** adresine iletebilirsiniz. Başvurular İnsan Kaynakları birimimiz tarafından ön değerlendirmeden geçirilir; uygun adaylarla ilgili birim yöneticisinin katılımıyla yüz yüze görüşme yapılır. Tüm başvurular gizlilik içinde değerlendirilir ve kişisel veriler yalnızca işe alım süreci için kullanılır.",
@"At MEDORA Hospital we believe success is the work of people who trust and learn from one another. We offer a fair and transparent workplace that supports the development of every member of staff, from physicians and nurses to technicians and administrative teams.

## Why MEDORA?
- **Continuous learning:** In-service training, congress and course support, and mentoring for new starters.
- **A modern workplace:** A paperless, integrated digital platform and up-to-date medical equipment.
- **Fair evaluation:** Clear competency criteria and regular feedback meetings.
- **Staff health and safety:** Periodic health screening, vaccination programmes and occupational safety training.

## How to apply
Send your CV, stating the department you are interested in, to **ik@medora.com.tr**. Applications are pre-screened by Human Resources and suitable candidates are invited to a face-to-face interview with the relevant unit manager. All applications are handled confidentially and personal data is used only for recruitment.", false, 5),
        new("ziyaret-kurallari","Visitor","Ziyaret Kuralları","Visiting Rules",

@"Hastalarımızın dinlenmesi, iyileşme süreçlerinin desteklenmesi ve enfeksiyonlardan korunması için ziyaretlerin belirli kurallar çerçevesinde yapılmasını rica ediyoruz. Anlayışınız ve iş birliğiniz için teşekkür ederiz.

## Ziyaret saatleri
- **Servisler:** Her gün 13:00–15:00 ve 18:00–20:00
- **Yoğun bakım:** Her gün 14:00–14:30, hekim bilgilendirmesiyle birlikte ve tek ziyaretçi olarak
- **Doğumhane ve yenidoğan:** Anne ve bebeğin sağlığı için yalnızca belirlenen yakınlar

## Lütfen dikkat edin
- Aynı anda hasta başında en fazla iki ziyaretçi bulunabilir.
- Ateş, öksürük, ishal gibi bulaşıcı hastalık belirtileriniz varsa ziyaretinizi erteleyin.
- 12 yaş altı çocukların servis ve yoğun bakım ziyareti önerilmez.
- Odaya girerken ve çıkarken el antiseptiği kullanın.
- Enfeksiyon riski nedeniyle canlı çiçek ve saksı bitkisi getirmeyin; dışarıdan yiyecek getirmeden önce hemşirenize danışın.
- Diğer hastaların mahremiyetine saygı gösterin; fotoğraf ve video çekmeyin.

## Refakatçiler
Hekiminin uygun gördüğü hastalarımızın yanında bir refakatçi kalabilir. Refakatçi kartınızı Hasta Kabul biriminden alabilir, yemek ve dinlenme olanakları için servis sorumlu hemşiresine başvurabilirsiniz.",
@"To help our patients rest, recover and stay protected from infection, we kindly ask that visits follow the rules below. Thank you for your understanding.

## Visiting hours
- **Wards:** Daily 13:00–15:00 and 18:00–20:00
- **Intensive care:** Daily 14:00–14:30, together with a physician update and one visitor only
- **Delivery suite and neonatal unit:** Designated relatives only, for the health of mother and baby

## Please note
- No more than two visitors may be at the bedside at the same time.
- If you have signs of an infectious illness such as fever, cough or diarrhoea, please postpone your visit.
- Ward and ICU visits by children under 12 are not recommended.
- Use hand sanitiser when entering and leaving the room.
- Do not bring live flowers or potted plants because of infection risk; check with the nurse before bringing outside food.
- Respect other patients' privacy; do not take photos or videos.

## Companions
Patients whose physician approves may have one companion. Companion cards are issued at Patient Registration; ask the ward's charge nurse about meals and rest facilities.", true, 10),
        new("yatis-bilgileri","Visitor","Yatış İşlemleri","Admission Information",

@"Yatışınızın planlandığı andan taburculuğunuza kadar her adımı sizin için kolaylaştırmak istiyoruz. Hasta danışmanlarımız yatış öncesinde sizinle iletişime geçerek gerekli hazırlıkları birlikte planlar.

## Yatış günü
Hasta Kabul biriminde kimlik doğrulamanız yapılır, varsa sigorta veya kurum bilgileriniz kontrol edilir ve barkodlu hasta bilekliğiniz takılır. Ardından servis hemşireniz sizi odanıza eşlik eder, oda olanaklarını ve hemşire çağrı sistemini tanıtır.

## Yanınızda bulundurmanız gerekenler
- Kimlik belgesi ve varsa sigorta/kurum bilgileri
- Düzenli kullandığınız ilaçların listesi (ilaç kutularıyla birlikte)
- Önceki tetkik sonuçlarınız, görüntüleme raporlarınız ve epikrizleriniz
- Kişisel bakım malzemeleriniz ve rahat kıyafetler

## Taburculuk
Taburcu olurken hekiminiz size tedavi özetinizi, kullanacağınız ilaçları ve kontrol tarihinizi açıklar. Kontrol randevunuz hasta danışmanlarımız tarafından sizin için ayarlanır; sorularınız için 0535 054 4205 numaralı telefondan bize her zaman ulaşabilirsiniz.",
@"We want to make every step from the planning of your admission to your discharge as easy as possible. Our patient advisers contact you before admission to plan the necessary preparations together.

## Admission day
At Patient Registration your identity is verified, any insurance details are checked and your barcoded wristband is fitted. Your ward nurse then accompanies you to your room and introduces the room facilities and nurse-call system.

## Please bring
- An identity document and any insurance details
- A list of the medicines you take regularly (with their boxes)
- Previous test results, imaging reports and discharge summaries
- Personal care items and comfortable clothing

## Discharge
On discharge your physician explains your treatment summary, your medicines and your follow-up date. Our patient advisers arrange your follow-up appointment; you can always reach us on 0535 054 4205.", false, 11),
        new("sss","Visitor","Sıkça Sorulan Sorular","Frequently Asked Questions",
@"## Online randevumu nasıl alırım?
Online Randevu sayfasında bölümü ve hekimi seçin; yeşil görünen boş saatlerden birini işaretleyip adınızı ve telefonunuzu bırakın. Hasta Kabul ekibimiz kısa süre içinde sizi arayarak bilgilerinizi alır ve randevunuzu kesinleştirir.

## Tahlil sonuçlarımı nasıl alırım?
Uzman onayı tamamlanan sonuçlarınızı Hasta Kabul bankolarından kimlik ibrazıyla teslim alabilir veya hekiminizle paylaşılmasını isteyebilirsiniz.

## Hastaneye nasıl ulaşırım?
MEDORA Hastanesi, Papatya Sokak, Çekmeköy / İstanbul adresindedir. Bize 0535 054 4205 numaralı telefondan veya sitedeki Canlı Sohbet düğmesinden ulaşabilirsiniz.",
@"## How do I book an appointment online?
On the Online Appointment page choose a department and physician, pick one of the free (green) times and leave your name and phone number. Our Patient Registration team will call you shortly to take your details and confirm the appointment.

## How do I get my test results?
Results approved by a specialist can be collected at the Patient Registration desks with an ID, or shared with your physician on request.

## How do I reach the hospital?
MEDORA Hospital is located at Papatya Sokak, Çekmeköy / Istanbul. Call us on 0535 054 4205 or use the Live Chat button on the website.", true, 12),
        new("hasta-haklari","Visitor","Hasta Hakları","Patient Rights",

@"MEDORA Hastanesi'nde her hastamızın haklarını bilerek ve bu haklara saygı gösterilerek tedavi görmesini önemsiyoruz. Hasta haklarına ilişkin tüm başvurularınız Hasta Hakları birimimiz tarafından tarafsızlıkla değerlendirilir.

## Haklarınız
- **Bilgilendirilme:** Sağlık durumunuz, tanınız, tedavi seçenekleri, olası riskler ve beklenen sonuçlar hakkında anlayabileceğiniz bir dille bilgi alma.
- **Onam:** Uygulanacak tıbbi işlemlere bilgilendirilmiş onam vererek katılma veya bunları reddetme.
- **Mahremiyet:** Muayene ve tedavi sırasında mahremiyetinize, kişisel ve tıbbi bilgilerinizin gizliliğine saygı gösterilmesi.
- **Saygınlık:** Her koşulda nazik, saygılı ve ayrım gözetmeyen bir tutumla karşılanma.
- **Hekim seçimi ve ikinci görüş:** Olanaklar ölçüsünde hekiminizi seçme ve başka bir hekimin görüşünü alma.
- **Başvuru:** Hak ihlali olduğunu düşündüğünüz durumlarda başvuru ve şikâyette bulunma.

## Sorumluluklarınız
Sağlık geçmişiniz hakkında doğru bilgi vermeniz, tedavi planına uymanız, randevularınıza zamanında gelmeniz ve hastane kurallarına uymanız tedavinizin başarısı için önemlidir.

## Bize ulaşın
Görüş, öneri ve şikâyetlerinizi Hasta Hakları birimimize **hastahaklari@medora.com.tr** adresinden, 0535 054 4205 numaralı telefondan veya web sitemizdeki İletişim formundan iletebilirsiniz.",
@"At MEDORA Hospital we want every patient to be treated knowing their rights and with those rights respected. All applications concerning patient rights are reviewed impartially by our Patient Rights office.

## Your rights
- **Information:** To be told about your condition, diagnosis, treatment options, possible risks and expected outcomes in language you understand.
- **Consent:** To accept or refuse medical procedures through informed consent.
- **Privacy:** To have your privacy and the confidentiality of your personal and medical information respected during examination and treatment.
- **Dignity:** To be treated courteously, respectfully and without discrimination at all times.
- **Choice and second opinion:** To choose your physician where possible and to seek another physician's opinion.
- **Complaints:** To apply and complain when you believe your rights have been breached.

## Your responsibilities
Giving accurate information about your health history, following the treatment plan, attending appointments on time and following hospital rules all matter for the success of your treatment.

## Contact us
Share your feedback with our Patient Rights office at **hastahaklari@medora.com.tr**, on 0535 054 4205 or through the Contact form on our website.", true, 13),
        new("kvkk","Legal","Kişisel Verilerin Korunması","Personal Data Protection",
@"MEDORA Hastanesi olarak kişisel verilerinizin gizliliğine önem veriyoruz. Web sitemizdeki randevu, iletişim, geri arama ve canlı sohbet formlarıyla paylaştığınız ad, telefon ve mesaj bilgileri yalnızca talebinizi yanıtlamak amacıyla, hastanemizin kendi sunucularında saklanır ve üçüncü taraflarla paylaşılmaz.

## Haklarınız
Verilerinize erişme, düzeltilmesini veya silinmesini isteme haklarınız için Hasta Hakları birimimize (hastahaklari@medora.com.tr) ya da 0535 054 4205 numaralı telefona başvurabilirsiniz.",
@"At MEDORA Hospital we value the privacy of your personal data. The name, phone and message details you share through the appointment, contact, call-back and live chat forms on this website are used only to answer your request, are stored on the hospital's own servers and are not shared with third parties.

## Your rights
To access, correct or delete your data, contact our Patient Rights office (hastahaklari@medora.com.tr) or call 0535 054 4205.", true, 20),
        new("check-up","Services","Check-up Programları","Check-up Programmes",

@"Pek çok hastalık, belirti vermeden yıllarca sessizce ilerleyebilir. Düzenli check-up, bu hastalıkların erken ve tedavisi en kolay döneminde fark edilmesini sağlar. MEDORA check-up programları yaşınıza, cinsiyetinize, aile öykünüze ve yaşam tarzınıza göre kişiselleştirilir; tüm tetkikler aynı gün, tek bir hasta danışmanının eşliğinde tamamlanır.

## Programlarımız
- **Temel Check-up:** Hemogram, kapsamlı biyokimya, tiroid fonksiyonları, tam idrar tahlili, akciğer grafisi, EKG ve iç hastalıkları muayenesi.
- **Kardiyak Check-up:** Lipid profili, EKG, ekokardiyografi, efor testi ve kardiyoloji muayenesi.
- **Kadın Sağlığı Check-up:** Jinekolojik muayene, pelvik ve meme ultrasonografisi, smear testi, 40 yaş üzerinde mamografi.
- **Erkek Sağlığı Check-up:** PSA, üriner sistem ultrasonografisi ve üroloji muayenesi.
- **Yönetici Check-up:** Temel ve kardiyak programa ek olarak abdominal ultrasonografi, göz ve kulak burun boğaz muayeneleri, beslenme danışmanlığı.

## Sonuçlar ve takip
Tüm sonuçlarınız aynı gün içinde check-up hekiminiz tarafından sizinle birlikte değerlendirilir. İleri inceleme gerektiren bir bulgu olduğunda ilgili uzmanlık alanındaki hekimimizden randevunuz hemen planlanır.",
@"Many illnesses can progress silently for years without symptoms. Regular check-ups detect them early, when they are easiest to treat. MEDORA check-up programmes are personalised to your age, sex, family history and lifestyle, and all tests are completed on the same day with a single patient adviser.

## Our programmes
- **Basic Check-up:** Blood count, comprehensive biochemistry, thyroid function, urinalysis, chest X-ray, ECG and internal medicine visit.
- **Cardiac Check-up:** Lipid profile, ECG, echocardiography, exercise test and cardiology visit.
- **Women's Health Check-up:** Gynaecological examination, pelvic and breast ultrasound, smear test, mammography over 40.
- **Men's Health Check-up:** PSA, urinary tract ultrasound and urology visit.
- **Executive Check-up:** Basic and cardiac programmes plus abdominal ultrasound, eye and ENT examinations and nutrition counselling.

## Results and follow-up
Your check-up physician reviews all results with you on the same day. If a finding needs further investigation, an appointment with the relevant specialist is arranged immediately.", false, 30),
    };

    public static readonly (string Key, string Parent, string Tr, string En, string Url, int Sort, bool Core)[] Menu =
    {
        ("home", null, "Ana Sayfa", "Home", "/", 1, true),
        ("about", null, "Kurumsal", "Corporate", "/sayfa/hakkimizda", 2, false),
        ("about.1", "about", "Hakkımızda", "About Us", "/sayfa/hakkimizda", 1, false),
        ("about.2", "about", "Yönetim", "Management", "/sayfa/yonetim", 2, false),
        ("about.3", "about", "Kalite ve Güvenlik", "Quality & Safety", "/sayfa/kalite", 3, false),
        ("about.4", "about", "Misyon ve Vizyon", "Mission & Vision", "/sayfa/misyon-vizyon", 4, false),
        ("about.5", "about", "Hasta ve Ziyaretçi Rehberi", "Patient & Visitor Guide", "/sayfa/ziyaret-kurallari", 5, false),
        ("about.6", "about", "Anlaşmalı Kurumlar", "Contracted Institutions", "/anlasmali-kurumlar", 6, false),
        ("about.7", "about", "İnsan Kaynakları", "Careers", "/sayfa/insan-kaynaklari", 7, false),
        ("units", null, "Bölümlerimiz", "Departments", "/birimler", 3, false),
        ("doctors", null, "Hekimlerimiz", "Our Physicians", "/doktorlar", 4, false),
        ("guide", null, "Sağlık Rehberi", "Health Guide", "/saglik-rehberi", 5, false),
        ("contact", null, "İletişim", "Contact", "/iletisim", 6, true),
    };

    /// <summary>Kaldırılan eski web adresleri (hasta girişi, arama ve hizmetler sayfaları); mevcut veritabanlarında menüden çıkarılır.</summary>
    private static readonly string[] RetiredUrls = { "/hizmetler", "/ara", "/hasta-girisi", "/hesabim", "/duyurular" };

    public static void Seed(SqlConnection c, SqlTransaction tx)
    {
        foreach (var p in Pages)
        {
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebPages WHERE Slug=@Slug", new { p.Slug }, tx) > 0) continue;
            var id = c.ExecuteScalar<int>(@"INSERT dbo.WebPages(Slug,Section,TitleTr,TitleEn,BodyTr,BodyEn,Status,IsCore,SortOrder)
OUTPUT INSERTED.Id VALUES(@Slug,@Section,@TitleTr,@TitleEn,@BodyTr,@BodyEn,N'Published',@Core,@Sort)", p, tx);
            c.Execute("INSERT dbo.WebPageRevisions(PageId,Version,TitleTr,TitleEn,BodyTr,BodyEn,Status) VALUES(@id,1,@TitleTr,@TitleEn,@BodyTr,@BodyEn,N'Published')",
                new { id, p.TitleTr, p.TitleEn, p.BodyTr, p.BodyEn }, tx);
        }
        // Eski metinler değiştirilmemişse yeni sürümle güncellenir (yöneticinin düzenlediği içerik korunur)
        // Yöneticinin CMS'den hiç düzenlemediği (UpdatedBy boş) sayfalar güncel kurumsal metinle yenilenir; düzenlenmiş içerik korunur.
        foreach (var p in Pages)
            c.Execute(@"UPDATE dbo.WebPages SET BodyTr=@BodyTr, BodyEn=@BodyEn, UpdatedAt=SYSUTCDATETIME()
WHERE Slug=@Slug AND (UpdatedBy IS NULL OR BodyTr LIKE N'%kurgusal%' OR BodyTr LIKE N'%eğitim sistemi%' OR BodyTr LIKE N'%eğitim ve sunum%' OR BodyTr LIKE N'%Hasta Girişi%')
  AND (BodyTr <> @BodyTr OR BodyEn <> @BodyEn)", p, tx);
        // Eski menü yapısı (hizmetler, hasta girişi vb.) yeni sade menüyle değiştirilir
        var retired = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebMenuItems WHERE Url IN @RetiredUrls OR LabelTr IN (N'Hasta ve Ziyaretçi', N'Tıbbi Birimler', N'Doktorlarımız')", new { RetiredUrls }, tx);
        if (retired > 0)
        {
            c.Execute("DELETE dbo.WebMenuItems WHERE ParentId IS NOT NULL", transaction: tx);
            c.Execute("DELETE dbo.WebMenuItems", transaction: tx);
        }
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebMenuItems", transaction: tx) == 0)
        {
            var ids = new Dictionary<string, int>();
            foreach (var m in Menu)
                ids[m.Key] = c.ExecuteScalar<int>("INSERT dbo.WebMenuItems(ParentId,LabelTr,LabelEn,Url,SortOrder,IsCore) OUTPUT INSERTED.Id VALUES(@parent,@Tr,@En,@Url,@Sort,@Core)",
                    new { parent = m.Parent == null ? (int?)null : ids[m.Parent], m.Tr, m.En, m.Url, m.Sort, m.Core }, tx);
        }
    }
}
