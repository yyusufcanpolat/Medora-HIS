namespace MEDORA.Data.Setup;

/// <summary>Kurumun temel tanımları (boş kurulum ve başlangıç verili kurulumda ortak).</summary>
public static class ReferenceData
{
    public sealed record Spec(string Code, string Tr, string En, string Group, decimal Fee, int Slot, string Icon, string DescTr, string DescEn);

    public static readonly Spec[] Specialties =
    {
        new("KARD","Kardiyoloji","Cardiology","IN",1450,15,"heart","Kalp ritim bozuklukları, hipertansiyon ve koroner arter hastalıklarında tanı ve izlem.","Diagnosis and follow-up of arrhythmia, hypertension and coronary artery disease."),
        new("DAH","İç Hastalıkları (Dahiliye)","Internal Medicine","IN",1150,15,"stethoscope","Erişkin hastalıklarında kapsamlı değerlendirme ve koordinasyon.","Comprehensive evaluation and care coordination for adults."),
        new("NOR","Nöroloji","Neurology","IN",1400,20,"brain","Baş ağrısı, epilepsi, inme ve nöromüsküler hastalıklar.","Headache, epilepsy, stroke and neuromuscular disorders."),
        new("GCER","Genel Cerrahi","General Surgery","SU",1350,15,"scalpel","Karın içi organlar, fıtık ve yumuşak doku cerrahisi.","Abdominal, hernia and soft-tissue surgery."),
        new("ORT","Ortopedi ve Travmatoloji","Orthopaedics & Traumatology","SU",1400,15,"bone","Kas-iskelet sistemi travma ve hastalıkları.","Musculoskeletal trauma and disorders."),
        new("BSC","Beyin ve Sinir Cerrahisi","Neurosurgery","SU",1700,20,"brain","Beyin, omurilik ve periferik sinir cerrahisi.","Brain, spine and peripheral nerve surgery."),
        new("KAD","Kadın Hastalıkları ve Doğum","Obstetrics & Gynaecology","WC",1350,15,"female","Gebelik takibi, doğum ve jinekolojik hastalıklar.","Pregnancy follow-up, delivery and gynaecology."),
        new("COC","Çocuk Sağlığı ve Hastalıkları","Paediatrics","WC",1200,15,"child","0-18 yaş büyüme, gelişim ve hastalık takibi.","Growth, development and illness care for ages 0-18."),
        new("GOZ","Göz Hastalıkları","Ophthalmology","SU",1250,15,"eye","Görme kusurları, katarakt, glokom ve retina hastalıkları.","Refractive errors, cataract, glaucoma and retina."),
        new("KBB","Kulak Burun Boğaz","Otorhinolaryngology (ENT)","SU",1250,15,"ear","Kulak, burun, boğaz ve baş-boyun hastalıkları.","Ear, nose, throat and head-neck disorders."),
        new("DER","Dermatoloji","Dermatology","IN",1200,15,"skin","Cilt, saç ve tırnak hastalıkları.","Skin, hair and nail disorders."),
        new("URO","Üroloji","Urology","SU",1300,15,"kidney","Böbrek, mesane ve üreme sistemi hastalıkları.","Kidney, bladder and reproductive tract disorders."),
        new("PSI","Psikiyatri","Psychiatry","IN",1500,30,"mind","Ruh sağlığı değerlendirmesi ve tedavi planlaması.","Mental health assessment and treatment planning."),
        new("GOG","Göğüs Hastalıkları","Pulmonology","IN",1250,15,"lungs","Astım, KOAH, uyku apnesi ve akciğer enfeksiyonları.","Asthma, COPD, sleep apnoea and lung infections."),
        new("KVC","Kalp ve Damar Cerrahisi","Cardiovascular Surgery","SU",1800,20,"heart","Koroner bypass, kapak ve damar cerrahisi.","Coronary bypass, valve and vascular surgery."),
        new("GCR","Göğüs Cerrahisi","Thoracic Surgery","SU",1650,20,"lungs","Akciğer, göğüs duvarı ve mediasten cerrahisi.","Lung, chest wall and mediastinal surgery."),
        new("GAS","Gastroenteroloji","Gastroenterology","IN",1500,20,"stomach","Sindirim sistemi hastalıkları ve endoskopi.","Digestive diseases and endoscopy."),
        new("END","Endokrinoloji","Endocrinology","IN",1450,20,"drop","Diyabet, tiroid ve hormon hastalıkları.","Diabetes, thyroid and hormonal disorders."),
        new("NEF","Nefroloji","Nephrology","IN",1450,20,"kidney","Böbrek hastalıkları ve diyaliz izlemi.","Kidney disease and dialysis follow-up."),
        new("HEM","Hematoloji","Haematology","IN",1500,20,"drop","Kan hastalıkları ve pıhtılaşma bozuklukları.","Blood and clotting disorders."),
        new("ROM","Romatoloji","Rheumatology","IN",1450,20,"joint","Eklem iltihapları ve bağ dokusu hastalıkları.","Inflammatory arthritis and connective tissue disease."),
        new("ONK","Tıbbi Onkoloji","Medical Oncology","IN",1700,30,"ribbon","Kanser tanılı hastaların sistemik tedavi planlaması.","Systemic treatment planning for cancer patients."),
        new("RONK","Radyasyon Onkolojisi","Radiation Oncology","IN",1700,30,"radiation","Radyoterapi planlaması ve izlemi.","Radiotherapy planning and follow-up."),
        new("ENF","Enfeksiyon Hastalıkları","Infectious Diseases","IN",1300,15,"virus","Enfeksiyon tanı, tedavi ve aşılama danışmanlığı.","Infection diagnosis, treatment and vaccination advice."),
        new("PLS","Plastik, Rekonstrüktif ve Estetik Cerrahi","Plastic, Reconstructive & Aesthetic Surgery","SU",1600,20,"hand","Rekonstrüksiyon, yanık ve el cerrahisi.","Reconstruction, burns and hand surgery."),
        new("FTR","Fizik Tedavi ve Rehabilitasyon","Physical Medicine & Rehabilitation","OT",1200,20,"activity","Hareket kısıtlılığı ve ağrıda rehabilitasyon.","Rehabilitation for mobility limitation and pain."),
        new("DIS","Ağız ve Diş Sağlığı","Oral & Dental Health","OT",1000,20,"tooth","Diş, dişeti ve ağız sağlığı hizmetleri.","Dental, gum and oral health services."),
        new("CCER","Çocuk Cerrahisi","Paediatric Surgery","WC",1500,20,"child","Yenidoğan ve çocuklarda cerrahi tedavi.","Surgery for newborns and children."),
        new("ANE","Anesteziyoloji ve Reanimasyon","Anaesthesiology & Reanimation","OT",1300,20,"mask","Anestezi öncesi değerlendirme ve yoğun bakım.","Pre-anaesthesia assessment and intensive care."),
        new("GER","Geriatri","Geriatrics","IN",1350,30,"elder","65 yaş üstü bireylerde kapsamlı geriatrik değerlendirme.","Comprehensive geriatric assessment for ages 65+."),
        new("ALI","Alerji ve İmmünoloji","Allergy & Immunology","IN",1400,20,"leaf","Alerjik hastalıklar ve bağışıklık sistemi bozuklukları.","Allergic diseases and immune disorders."),
        new("BES","Beslenme ve Diyetetik","Nutrition & Dietetics","OT",900,30,"apple","Kişiye özel beslenme planı ve diyet takibi.","Personalised nutrition plans and diet follow-up."),
        new("SPOR","Spor Hekimliği","Sports Medicine","OT",1200,20,"run","Sporcu sağlığı, performans ve sakatlık yönetimi.","Athlete health, performance and injury care."),
        new("ALG","Algoloji","Algology (Pain Medicine)","OT",1500,20,"bolt","Kronik ağrı değerlendirmesi ve girişimsel tedavi.","Chronic pain assessment and interventional care."),
    };

    public static readonly (string Code, string Tr, string En)[] ClinicalGroups =
    {
        ("IN","Dahili Bilimler","Internal Medicine Sciences"), ("SU","Cerrahi Bilimler","Surgical Sciences"),
        ("WC","Kadın Doğum ve Çocuk","Women & Children"), ("OT","Diğer Klinik Birimler","Other Clinical Units"),
    };

    public static readonly (string Code, string Tr, string En, string Email)[] ServiceUnits =
    {
        ("SVC-ACIL","Acil Servis","Emergency Department","acil"),
        ("SVC-AMEL","Ameliyathane","Operating Theatres","ameliyathane"),
        ("SVC-YB","Yoğun Bakım","Intensive Care Unit","yogunbakim"),
        ("SVC-YYB","Yenidoğan Yoğun Bakım","Neonatal ICU","yenidogan"),
        ("SVC-SERV","Yataklı Servisler","Inpatient Wards","servis"),
        ("SVC-DOGH","Doğumhane","Delivery Unit","dogumhane"),
        ("SVC-DIY","Diyaliz Ünitesi","Dialysis Unit","diyaliz"),
        ("SVC-RAD","Radyoloji ve PACS","Radiology & PACS","radyoloji"),
        ("SVC-LAB","Laboratuvar (Biyokimya, Mikrobiyoloji)","Laboratory (Biochemistry, Microbiology)","laboratuvar"),
        ("SVC-PAT","Patoloji","Pathology","patoloji"),
        ("SVC-NUK","Nükleer Tıp","Nuclear Medicine","nukleertip"),
        ("SVC-KAN","Kan Bankası","Blood Bank","kanbankasi"),
        ("SVC-ECZ","Hastane Eczanesi","Hospital Pharmacy","eczane"),
        ("SVC-STER","Merkezi Sterilizasyon","Central Sterilisation","sterilizasyon"),
        ("SVC-KEM","Kemoterapi Ünitesi","Chemotherapy Unit","kemoterapi"),
        ("SVC-PAL","Palyatif Bakım","Palliative Care","palyatif"),
    };

    public static readonly (string Code, string Tr, string En, string Email)[] AdminDepartments =
    {
        ("ADM-BT","Bilgi Teknolojileri","Information Technology","it"),
        ("ADM-IK","İnsan Kaynakları","Human Resources","ik"),
        ("ADM-MUH","Muhasebe","Accounting","muhasebe"),
        ("ADM-FIN","Finans","Finance","finans"),
        ("ADM-SAT","Satın Alma","Purchasing","satinalma"),
        ("ADM-DEPO","Depo ve Lojistik","Warehouse & Logistics","depo"),
        ("ADM-BAS","Başhekimlik","Chief Physician's Office","bashekimlik"),
        ("ADM-GM","Genel Müdürlük","General Management","yonetim"),
        ("ADM-BIO","Biyomedikal","Biomedical Engineering","biyomedikal"),
        ("ADM-TEK","Teknik Hizmetler","Technical Services","teknik"),
        ("ADM-HK","Hasta Kabul","Patient Registration","hastakabul"),
        ("ADM-HH","Hasta Hakları","Patient Rights","hastahaklari"),
        ("ADM-KI","Kurumsal İletişim","Corporate Communications","iletisim"),
        ("ADM-KAL","Kalite Yönetimi","Quality Management","kalite"),
        ("ADM-HUK","Hukuk","Legal","hukuk"),
        ("ADM-GUV","Güvenlik","Security","guvenlik"),
        ("ADM-TEM","Temizlik Hizmetleri","Housekeeping","temizlik"),
        ("ADM-YEM","Yemekhane","Cafeteria","yemekhane"),
    };

    /// <summary>Alan tanımı: key|tipi|TR|EN|[min|max veya seçenekler(;)]|zorunlu(1/0)</summary>
    public static readonly Dictionary<string, string[]> TemplateFields = new()
    {
        ["GENERAL"] = new[] { "generalState|select|Genel durum|General state|İyi;Orta;Kötü|1" },
        ["KARD"] = new[] { "rhythm|select|Ritim|Rhythm|Sinüs ritmi;Atriyal fibrilasyon;Diğer|1", "ecgNote|text|EKG notu|ECG note||0", "chestPain|select|Göğüs ağrısı|Chest pain|Yok;Efor ile;İstirahatte|1", "edema|bool|Periferik ödem|Peripheral oedema||0" },
        ["DAH"] = new[] { "systemReview|text|Sistem sorgusu|Systems review||1", "abdomen|select|Batın muayenesi|Abdominal exam|Normal;Hassasiyet var;Distansiyon|1" },
        ["NOR"] = new[] { "gcs|number|GKS|GCS|3|15|1", "motor|select|Motor muayene|Motor exam|Normal;Sağ hemiparezi;Sol hemiparezi;Diğer|1", "reflexes|text|Refleksler|Reflexes||0", "headacheScore|number|Baş ağrısı şiddeti (0-10)|Headache severity (0-10)|0|10|0" },
        ["GCER"] = new[] { "abdomen|select|Batın|Abdomen|Yumuşak;Defans;Rebound|1", "hernia|bool|Fıtık bulgusu|Hernia finding||0", "woundNote|text|Yara/insizyon notu|Wound note||0" },
        ["ORT"] = new[] { "side|select|Taraf|Side|Sağ;Sol;Bilateral|1", "joint|select|Eklem|Joint|Diz;Kalça;Omuz;Ayak bileği;El bileği;Omurga|1", "rom|number|Eklem hareket açıklığı (derece)|Range of motion (deg)|0|180|0", "trauma|bool|Travma öyküsü|Trauma history||0" },
        ["BSC"] = new[] { "gcs|number|GKS|GCS|3|15|1", "neuroDeficit|text|Nörolojik defisit|Neurological deficit||0", "spineLevel|text|Omurga seviyesi|Spinal level||0" },
        ["KAD"] = new[] { "gravida|number|Gravida|Gravida|0|20|1", "parity|number|Parite|Parity|0|20|1", "gestWeek|number|Gebelik haftası|Gestational week|0|44|0", "lastPeriod|text|Son adet tarihi|Last menstrual period||0" },
        ["COC"] = new[] { "ageMonths|number|Yaş (ay)|Age (months)|0|216|1", "heightCm|number|Boy (cm)|Height (cm)|30|210|1", "weightKg|number|Kilo (kg)|Weight (kg)|1|150|1", "vaccination|select|Aşı takvimi|Vaccination schedule|Tam;Eksik;Bilinmiyor|1" },
        ["GOZ"] = new[] { "vaRight|text|Sağ göz görme keskinliği|Visual acuity right||1", "vaLeft|text|Sol göz görme keskinliği|Visual acuity left||1", "iopRight|number|Sağ GİB (mmHg)|IOP right (mmHg)|5|60|0", "iopLeft|number|Sol GİB (mmHg)|IOP left (mmHg)|5|60|0", "fundus|text|Fundus|Fundus||0" },
        ["KBB"] = new[] { "otoscopy|select|Otoskopi|Otoscopy|Normal;Otitis;Perforasyon|1", "nasal|text|Burun muayenesi|Nasal exam||0", "hearing|select|İşitme|Hearing|Normal;Azalmış|0" },
        ["DER"] = new[] { "lesionType|select|Lezyon tipi|Lesion type|Makül;Papül;Plak;Vezikül;Nodül|1", "location|text|Yerleşim|Location||1", "sizeMm|number|Boyut (mm)|Size (mm)|0|500|0" },
        ["URO"] = new[] { "ipss|number|IPSS skoru|IPSS score|0|35|0", "stone|bool|Taş öyküsü|Stone history||0", "urinalysis|text|İdrar tahlili notu|Urinalysis note||0" },
        ["PSI"] = new[] { "mood|select|Duygudurum|Mood|Ötimik;Depresif;Anksiyöz;Eleve|1", "riskAssessment|select|Risk değerlendirmesi|Risk assessment|Düşük;Orta;Yüksek|1", "sleep|text|Uyku düzeni|Sleep pattern||0" },
        ["GOG"] = new[] { "auscultation|select|Oskültasyon|Auscultation|Normal;Ral;Ronküs;Wheezing|1", "spo2Room|number|Oda havasında SpO2|SpO2 room air|50|100|1", "smoking|number|Sigara (paket-yıl)|Smoking (pack-years)|0|200|0" },
        ["KVC"] = new[] { "pulses|select|Periferik nabızlar|Peripheral pulses|Alınıyor;Zayıf;Alınmıyor|1", "ef|number|EF (%)|EF (%)|5|80|0", "varicose|bool|Varis|Varicose veins||0" },
        ["GCR"] = new[] { "chestTube|bool|Göğüs tüpü|Chest tube||0", "lesionSide|select|Lezyon tarafı|Lesion side|Sağ;Sol;Bilateral|1", "fev1|number|FEV1 (%)|FEV1 (%)|10|150|0" },
        ["GAS"] = new[] { "bowel|select|Bağırsak alışkanlığı|Bowel habit|Normal;Diyare;Konstipasyon|1", "endoscopyPlan|bool|Endoskopi planı|Endoscopy planned||0", "giBleeding|bool|GİS kanama öyküsü|GI bleeding history||0" },
        ["END"] = new[] { "hba1c|number|HbA1c (%)|HbA1c (%)|3|20|0", "thyroid|select|Tiroid muayenesi|Thyroid exam|Normal;Nodül;Guatr|1", "bmi|number|VKİ|BMI|10|80|0" },
        ["NEF"] = new[] { "egfr|number|eGFR|eGFR|1|150|0", "dialysis|select|Diyaliz durumu|Dialysis status|Yok;Hemodiyaliz;Periton|1", "edema|bool|Ödem|Oedema||0" },
        ["HEM"] = new[] { "bleeding|bool|Kanama bulgusu|Bleeding signs||0", "lymphNodes|select|Lenf nodu|Lymph nodes|Yok;Lokal;Yaygın|1", "transfusion|bool|Transfüzyon öyküsü|Transfusion history||0" },
        ["ROM"] = new[] { "jointCount|number|Şiş eklem sayısı|Swollen joint count|0|66|1", "morningStiffness|number|Sabah tutukluğu (dk)|Morning stiffness (min)|0|600|0", "das28|number|DAS28|DAS28|0|10|0" },
        ["ONK"] = new[] { "ecog|number|ECOG|ECOG|0|5|1", "stage|text|Evre|Stage||0", "protocol|text|Tedavi protokolü|Treatment protocol||0" },
        ["RONK"] = new[] { "targetArea|text|Hedef bölge|Target area||1", "fractions|number|Planlanan fraksiyon|Planned fractions|1|60|0", "skinReaction|select|Cilt reaksiyonu|Skin reaction|Yok;Hafif;Orta;Ağır|0" },
        ["ENF"] = new[] { "fever|number|Ateş (°C)|Fever (°C)|34|43|0", "focus|text|Enfeksiyon odağı|Infection focus||0", "isolation|select|İzolasyon|Isolation|Yok;Temas;Damlacık;Solunum|1" },
        ["PLS"] = new[] { "area|text|İşlem bölgesi|Area||1", "burnPercent|number|Yanık yüzdesi (%)|Burn percentage (%)|0|100|0", "flapStatus|select|Flep durumu|Flap status|Uygulanmadı;Canlı;Riskli|0" },
        ["FTR"] = new[] { "painVas|number|Ağrı VAS (0-10)|Pain VAS (0-10)|0|10|1", "functional|select|Fonksiyonel durum|Functional status|Bağımsız;Yardımlı;Bağımlı|1", "sessions|number|Planlanan seans|Planned sessions|0|60|0" },
        ["DIS"] = new[] { "tooth|text|Diş numarası|Tooth number||1", "procedure|select|İşlem|Procedure|Muayene;Dolgu;Kanal;Çekim;Temizlik|1", "gingiva|select|Dişeti|Gingiva|Sağlıklı;İltihaplı|0" },
        ["CCER"] = new[] { "weightKg|number|Kilo (kg)|Weight (kg)|0.5|120|1", "ageMonths|number|Yaş (ay)|Age (months)|0|216|1", "surgicalSite|text|Cerrahi bölge|Surgical site||0" },
        ["ANE"] = new[] { "asa|select|ASA sınıfı|ASA class|I;II;III;IV;V|1", "airway|select|Mallampati|Mallampati|1;2;3;4|1", "fasting|bool|Açlık uygun|Fasting adequate||1" },
        ["GER"] = new[] { "fallRisk|select|Düşme riski|Fall risk|Düşük;Orta;Yüksek|1", "mmse|number|MMSE|MMSE|0|30|0", "polypharmacy|number|Kullanılan ilaç sayısı|Number of medications|0|40|0" },
        ["ALI"] = new[] { "allergen|text|Şüpheli alerjen|Suspected allergen||1", "skinTest|select|Deri testi|Skin test|Yapılmadı;Negatif;Pozitif|0", "anaphylaxis|bool|Anafilaksi öyküsü|Anaphylaxis history||0" },
        ["BES"] = new[] { "bmi|number|VKİ|BMI|10|80|1", "targetKg|number|Hedef kilo (kg)|Target weight (kg)|10|300|0", "dietType|select|Diyet tipi|Diet type|Dengeli;Düşük karbonhidrat;Diyabetik;Düşük tuz|1" },
        ["SPOR"] = new[] { "sport|text|Spor dalı|Sport||1", "injury|select|Sakatlık|Injury|Yok;Kas;Bağ;Kemik|1", "returnToPlay|text|Spora dönüş planı|Return-to-play plan||0" },
        ["ALG"] = new[] { "painVas|number|Ağrı VAS (0-10)|Pain VAS (0-10)|0|10|1", "painType|select|Ağrı tipi|Pain type|Nöropatik;Nosiseptif;Karma|1", "intervention|text|Girişim planı|Intervention plan||0" },
    };

    public sealed record LabTestDef(string Code, string Tr, string En, string Cat, string Sample, string Unit, decimal? Lo, decimal? Hi, decimal? LoF, decimal? HiF, decimal Price);
    public static readonly LabTestDef[] LabTests =
    {
        new("HGB","Hemoglobin","Haemoglobin","Hematoloji","Kan","g/dL",13.5m,17.5m,12.0m,15.5m,90),
        new("WBC","Lökosit","White blood cells","Hematoloji","Kan","10³/µL",4.0m,10.5m,null,null,90),
        new("PLT","Trombosit","Platelets","Hematoloji","Kan","10³/µL",150m,400m,null,null,90),
        new("HCT","Hematokrit","Haematocrit","Hematoloji","Kan","%",40m,52m,36m,46m,90),
        new("GLU","Açlık kan şekeri","Fasting glucose","Biyokimya","Serum","mg/dL",70m,100m,null,null,60),
        new("HBA1C","HbA1c","HbA1c","Biyokimya","Kan","%",4.0m,5.6m,null,null,180),
        new("UREA","Üre","Urea","Biyokimya","Serum","mg/dL",17m,43m,null,null,60),
        new("CREA","Kreatinin","Creatinine","Biyokimya","Serum","mg/dL",0.7m,1.3m,0.5m,1.1m,60),
        new("ALT","ALT","ALT","Biyokimya","Serum","U/L",0m,41m,0m,33m,60),
        new("AST","AST","AST","Biyokimya","Serum","U/L",0m,40m,0m,32m,60),
        new("NA","Sodyum","Sodium","Biyokimya","Serum","mmol/L",136m,145m,null,null,60),
        new("K","Potasyum","Potassium","Biyokimya","Serum","mmol/L",3.5m,5.1m,null,null,60),
        new("CHOL","Total kolesterol","Total cholesterol","Biyokimya","Serum","mg/dL",0m,200m,null,null,70),
        new("LDL","LDL kolesterol","LDL cholesterol","Biyokimya","Serum","mg/dL",0m,130m,null,null,70),
        new("HDL","HDL kolesterol","HDL cholesterol","Biyokimya","Serum","mg/dL",40m,90m,50m,90m,70),
        new("TRIG","Trigliserid","Triglycerides","Biyokimya","Serum","mg/dL",0m,150m,null,null,70),
        new("TSH","TSH","TSH","Hormon","Serum","mIU/L",0.27m,4.2m,null,null,150),
        new("FT4","Serbest T4","Free T4","Hormon","Serum","ng/dL",0.93m,1.7m,null,null,150),
        new("CRP","C-reaktif protein","C-reactive protein","Biyokimya","Serum","mg/L",0m,5m,null,null,110),
        new("FERR","Ferritin","Ferritin","Biyokimya","Serum","ng/mL",30m,400m,13m,150m,160),
        new("B12","Vitamin B12","Vitamin B12","Biyokimya","Serum","pg/mL",197m,771m,null,null,170),
        new("VITD","25-OH Vitamin D","25-OH Vitamin D","Biyokimya","Serum","ng/mL",30m,100m,null,null,250),
        new("TROP","Troponin I","Troponin I","Biyokimya","Serum","ng/L",0m,34m,0m,16m,280),
        new("INR","INR","INR","Koagülasyon","Plazma","",0.8m,1.2m,null,null,90),
        new("PT","Protrombin zamanı","Prothrombin time","Koagülasyon","Plazma","sn",11m,13.5m,null,null,90),
        new("URIC","Ürik asit","Uric acid","Biyokimya","Serum","mg/dL",3.4m,7.0m,2.4m,5.7m,60),
        new("ALB","Albümin","Albumin","Biyokimya","Serum","g/dL",3.5m,5.2m,null,null,60),
        new("CA","Kalsiyum","Calcium","Biyokimya","Serum","mg/dL",8.6m,10.2m,null,null,60),
        new("PSA","PSA","PSA","Hormon","Serum","ng/mL",0m,4m,null,null,190),
        new("UCUL","İdrar kültürü (koloni)","Urine culture (CFU)","Mikrobiyoloji","İdrar","CFU/mL",0m,100000m,null,null,220),
    };

    public static readonly (string Code, string Tr, string En, string Mod, string Body, decimal Price)[] RadiologyProcedures =
    {
        ("CR-AKC","Akciğer grafisi (PA)","Chest X-ray (PA)","CR","Akciğer",350),
        ("CR-EL","El grafisi","Hand X-ray","CR","El",300),
        ("CR-KAL","Kalça grafisi","Hip X-ray","CR","Kalça",320),
        ("CR-DIZ","Diz grafisi","Knee X-ray","CR","Diz",320),
        ("CR-OMR","Lomber omurga grafisi","Lumbar spine X-ray","CR","Omurga",340),
        ("CR-AYK","Ayak grafisi","Foot X-ray","CR","Ayak",300),
        ("CT-TOR","Toraks BT","Chest CT","CT","Toraks",1900),
        ("CT-BEY","Beyin BT","Brain CT","CT","Beyin",1700),
        ("CT-ABD","Abdomen BT","Abdomen CT","CT","Abdomen",2100),
        ("MR-BEY","Beyin MR","Brain MRI","MR","Beyin",3200),
        ("MR-DIZ","Diz MR","Knee MRI","MR","Diz",2800),
        ("MR-LOM","Lomber MR","Lumbar MRI","MR","Omurga",3000),
        ("US-ABD","Abdomen ultrasonografi","Abdominal ultrasound","US","Abdomen",900),
        ("US-TIR","Tiroid ultrasonografi","Thyroid ultrasound","US","Tiroid",750),
        ("US-OBS","Obstetrik ultrasonografi","Obstetric ultrasound","US","Pelvis",950),
        ("MG-BIL","Bilateral mamografi","Bilateral mammography","MG","Meme",1100),
        ("NM-KEM","Kemik sintigrafisi","Bone scintigraphy","NM","Tüm vücut",2600),
    };

    public static readonly (string Name, int Floor, string Type, string Org, int Rooms, int BedsPerRoom)[] Wards =
    {
        ("Dahiliye Servisi", 3, "General", "SVC-SERV", 14, 2),
        ("Cerrahi Servisi", 4, "Surgical", "SVC-SERV", 14, 2),
        ("Kardiyoloji Servisi", 5, "General", "SVC-SERV", 10, 2),
        ("Ortopedi Servisi", 4, "Surgical", "SVC-SERV", 10, 2),
        ("Kadın Doğum Servisi", 2, "Maternity", "SVC-DOGH", 10, 2),
        ("Çocuk Servisi", 2, "General", "SVC-SERV", 10, 2),
        ("Onkoloji Servisi", 6, "Oncology", "SVC-KEM", 8, 2),
        ("Palyatif Bakım Servisi", 6, "Palliative", "SVC-PAL", 7, 2),
        ("Erişkin Yoğun Bakım", 1, "ICU", "SVC-YB", 16, 1),
        ("Koroner Yoğun Bakım", 1, "CCU", "SVC-YB", 8, 1),
        ("Çocuk Yoğun Bakım", 1, "PICU", "SVC-YB", 6, 1),
        ("Yenidoğan Yoğun Bakım", 2, "NICU", "SVC-YYB", 14, 1),
        ("Nöroloji Servisi", 5, "General", "SVC-SERV", 10, 2),
        ("Göğüs Hastalıkları Servisi", 3, "General", "SVC-SERV", 10, 2),
    };
}
