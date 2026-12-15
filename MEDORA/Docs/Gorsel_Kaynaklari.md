# Görsel Kaynakları

Web sitesindeki fotoğraflar `src/MEDORA.Web/wwwroot/img/foto/` klasöründedir ve yerelden sunulur (dış bağlantı yoktur). Hepsi **Pexels Lisansı** ile yayımlanmış stok fotoğraflardır: ticari ve ticari olmayan kullanım serbesttir, kaynak gösterme zorunlu değildir, düzenleme serbesttir (https://www.pexels.com/license/). Fotoğraflar yalnız yeniden boyutlandırıldı ve JPEG olarak kaydedildi.

Özgün fotoğraf: `https://www.pexels.com/photo/<kimlik>/`

| Dosya | Kullanıldığı yer | Pexels kimliği |
|---|---|---|
| hasta-odasi-2.jpg | Ana sayfa giriş görseli, hasta odası | 4966406 |
| lobi.jpg | Ana sayfa "Hakkımızda" bölümü | 8459996 |
| poliklinik.jpg | Poliklinik, Enfeksiyon Hastalıkları | 8460095 |
| danismanlik.jpg | İletişim, Beslenme ve Diyet | 4266936 |
| muayene.jpg | Online randevu, Plastik Cerrahi, Alerji | 7579831 |
| hekim-tablet.jpg | Hekimler | 4173251 |
| hasta-odasi.jpg | Onkoloji, Geriatri | 6436272 |
| ameliyathane.jpg | Çocuk Cerrahisi, Anesteziyoloji | 17092745 |
| cerrahi.jpg | Genel Cerrahi | 4769135 |
| cocuk.jpg | Çocuk Sağlığı ve Hastalıkları | 1586257 |
| dahiliye.jpg | İç Hastalıkları | 14558560 |
| dermatoloji.jpg | Dermatoloji | 32260065 |
| dis.jpg | Ağız ve Diş Sağlığı | 3845810 |
| eczane.jpg | Eczane | 5207322 |
| fizik-tedavi.jpg | Fizik Tedavi ve Rehabilitasyon, Algoloji | 14797757 |
| fizik-tedavi-2.jpg | Romatoloji, Spor Hekimliği | 20860607 |
| gastroenteroloji.jpg | Gastroenteroloji | 34415377 |
| gogus.jpg | Göğüs Hastalıkları | 32532077 |
| goz.jpg | Göz Hastalıkları | 31000573 |
| kadin-dogum.jpg | Kadın Hastalıkları ve Doğum | 4101057 |
| kardiyoloji.jpg | Kardiyoloji | 28585011 |
| kbb.jpg | Kulak Burun Boğaz | 7179255 |
| laboratuvar.jpg | Laboratuvar | 3735705 |
| nefroloji.jpg | Nefroloji, diyaliz | 12081338 |
| noroloji.jpg | Nöroloji | 5723883 |
| ortopedi.jpg | Ortopedi ve Travmatoloji | 5215005 |
| yogun-bakim.jpg | Yoğun Bakım, Anesteziyoloji | 3844581 |
| mr-goruntuleme.jpg | Radyoloji (MR) | Pexels, kimlik kaydı yok * |
| radyoloji.jpg | Radyoloji, Radyasyon Onkolojisi | Pexels, kimlik kaydı yok * |
| ultrason.jpg | Radyoloji (ultrason) | Pexels, kimlik kaydı yok * |

\* Bu üç fotoğraf, açık kaynak bir web sitesi şablonunda Pexels fotoğrafları olarak listelenmiştir (fotoğrafçılar: Anna Shvets, MART PRODUCTION, Tima Miroshnichenko, Kampus Production ve diğerleri); tek tek kimlikleri kaydedilmemiştir. Kesin kaynak gerekiyorsa Pexels'te aynı fotoğraf aranarak kimlik eklenmeli ya da değiştirilmelidir.

Yönetim panelinden bir bölüme görsel yüklenirse web sitesi o görseli kullanır.

## Masaüstü Web Görselleri ekranı

Web sitesinde kullanılan yukarıdaki Pexels fotoğrafları kurulumda masaüstündeki **Web Sitesi → Web görselleri** ekranına kaynak (Pexels kimliği) ve lisans bilgisiyle kaydedilir; görsele çift tıklanınca önizleme açılır.

## Logo ve simgeler

`medora-logo.svg`, `favicon.svg`, `favicon.ico` ve masaüstü `medora.ico` proje kapsamında çizilmiştir.

## Tıbbi görüntüler (PACS)

Kurulumla gelen radyoloji arşivindeki görüntüler, açık lisansla yayımlanmış **gerçek, anonimleştirilmiş tıbbi görüntülerdir**. Dosyalar `src/MEDORA.Data/Assets/Radiology/` klasöründe gömülü kaynak olarak bulunur; kaynak ve lisans bilgisi `manifest.json` dosyasındadır ve her çalışmanın görüntü bilgisine (PACS ekranında "Kaynak") yazılır. Kurulum sırasında görüntüler DICOM'a dönüştürülür, hastanın adı/numarası ve çalışma kimlikleri MEDORA kaydına göre yazılır; görüntü üzerinde başka hiçbir kişisel veri yoktur. Raporlardaki bulgular görüntünün kaynağındaki etikete uygun seçilir (ör. pnömoni etiketli akciğer grafisinde konsolidasyon tarif edilir).

Kesitler yalnız yeniden boyutlandırıldı ve 12 bit gri düzeye çevrildi. BT/MR hacimlerinden kesit aralıkları seçildi (toraks ve üst abdomen aynı BT hacminin iki bölümüdür).

| Dosyalar | Tür | Kaynak | Lisans | Adres |
|---|---|---|---|---|
| ct_toraks.mrv, ct_abdomen.mrv | CT Toraks / Abdomen | Slicer3D CTA-cardio örnek verisi (Steve Pieper), NiiVue örnek görüntüleri aracılığıyla | 3D Slicer örnek verisi (açık paylaşım) | https://github.com/neurolabusc/niivue-images |
| mr_beyin_t1.mrv, mr_beyin_t2.mrv | MR Beyin | McCausland Center for Brain Imaging (Chris Rorden), NiiVue örnek görüntüleri | CC BY-NC 4.0 | https://github.com/neurolabusc/niivue-images |
| mr_beyin_gd.mrv | MR Beyin | Skull-stripped Contrast-Enhanced MRI Datasets (figshare 7472168), NiiVue örnek görüntüleri | CC BY 4.0 | https://figshare.com/articles/dataset/Skull-stripped_Contrast-Enhanced_MRI_Datasets/7472168 |
| cr_akciger_01.png, cr_akciger_02.png, cr_akciger_05.png, cr_akciger_06.png, cr_akciger_07.png, cr_akciger_08.png, cr_akciger_09.png, cr_akciger_10.png, cr_akciger_11.png | CR Akciğer | COVID-19 Image Data Collection (Cohen ve ark.), kaynak: https://github.com/ml-workgroup/covid-19-image-repository DOI 10.6084/m9.figshare.12275009 | CC BY 3.0 | https://github.com/ieee8023/covid-chestxray-dataset |
| cr_akciger_03.png | CR Akciğer | COVID-19 Image Data Collection (Cohen ve ark.), kaynak: https://radiopaedia.org/cases/pneumocystis-pneumonia-1 | CC BY | https://github.com/ieee8023/covid-chestxray-dataset |
| cr_akciger_04.png | CR Akciğer | COVID-19 Image Data Collection (Cohen ve ark.), kaynak: https://en.wikipedia.org/wiki/File:ARDSSevere.png | CC BY-SA | https://github.com/ieee8023/covid-chestxray-dataset |

CC BY-NC 4.0 lisanslı beyin MR görüntüleri yalnız ticari olmayan kullanım içindir (bu proje bir öğrenci projesidir); MEDORA ticari olarak kullanılacaksa bu iki dosya değiştirilmelidir. Beyin BT için uygun açık lisanslı kesit bulunamadığından "BT Beyin" istemlerine görüntü bağlanmaz.

Test için kullanılan sıkıştırılmış DICOM dosyalarının kaynakları ve lisansları `tests/MEDORA.Tests/TestData/dicom/KAYNAK.txt` dosyasındadır.
