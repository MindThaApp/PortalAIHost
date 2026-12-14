# Portal AI Host: kullanıcı kılavuzu

Portal AI Host, yapay zeka modelini bilgisayarınızda çalıştırır ve Portal uygulamalarınızla paylaşır. Sorularınız ve dosyalarınız kendi
makinenizde kalır. Bu kılavuz, uygulamanın her bölümünü, ayarlarının ne işe yaradığını ve bir sorunla karşılaştığınızda ne yapmanız gerektiğini açıklıyor.

Resim konması gereken yerler `[screenshot: ...]` şeklinde işaretlenir.

## Store sürümü neler içeriyor

- Sohbet ve metin modellerini PC'nizde indirin ve çalıştırın; bellek bütçesi ve yerleşim (ekran kartı, bellek veya işlemci) seçenekleriyle.
- Bu PC'deki Portal uygulamalarıyla paylaşın; her uygulama için bir izin isteği çıkar.
- Ev sunucularınızın ve cihazlarınızın yanıt verip vermediğini kontrol eden bir HomeLab sekmesi ve Portal eşlikçi uygulamaları için bir Uygulamalar sayfası.
- Ev ağınızdaki diğer cihazları eşleştirin ve bir dizüstü bilgisayardan bu PC'nin modellerini kullanın.
- Cihazlar sayfası: bir cihazı duraklatma, günlük sınırlar, sessiz saatler, her cihazın hangi modelleri kullanabileceği, oyun modu.
- Güvenilen bir cihaz için aynı anda iki model.
- Bildirimler, çökme raporları (varsayılan olarak açık, kapatılabilir) ve verilerinizin kendi makinelerinizde saklanması.

- Intel ve AMD (x64) PC'lerde görüntü ve video oluşturma, MP4 çıktı ve klipleri birleştirme, video çözünürlük artırma.
- Sesler: konuşmadan metne, sesli yanıtlar ve kısa bir kayıttan üretilen yeni bir ses; yalnızca konuşan kişi onay verdiğinde.
  Sesler için Intel veya AMD (x64) bir PC gerekir.
- Aktarma erişim anahtarı (bölüm 13); aktarma hizmeti güncellendiği için artık kullanılabilir.

**Arm PC'lerde henüz yok:** görüntü ve video oluşturma, video araçları ve sesler. Sohbet ve model paylaşımı diğer PC'lerdeki gibi çalışır.
MP4 videolarındaki ses, Windows'la birlikte gelen ses kodlayıcısını kullanır; PC'nizde bu yoksa Ayarlar > Sistem >
İsteğe bağlı özellikler altında Windows Media Feature Pack'i ekleyin.

**Fotoğraf kitaplıklarını anlamıyla arama:** Host'u kullanan uygulamalar, ondan resimleri ve kelimeleri tek bir ortak alanda tanımlamasını isteyebilir. Böylece bir fotoğraf kitaplığı, fotoğraflarda ne olduğu üzerinden, birçok dilde aranabilir. Bu işlem yalnızca bu PC'de gerçekleşir ve Intel veya AMD (x64) bir PC gerektirir.

## İçindekiler

1. [Hızlı başlangıç](#1-hızlı-başlangıç)
2. [Sistem gereksinimleri, yükleme, güncelleme, kaldırma](#2-sistem-gereksinimleri-yükleme-güncelleme-kaldırma)
3. [Arayüzde gezinme](#3-arayüzde-gezinme)
4. [Modeller](#4-modeller)
5. [Uygulamalar ve izinler](#5-uygulamalar-ve-izinler)
6. [Deneyin](#6-deneyin)
7. [Performans ayarları](#7-performans-ayarları)
8. [Bildirimler](#8-bildirimler)
9. [Diğer cihazların bu PC'yi kullanmasına izin vermek](#9-diğer-cihazların-bu-pcyi-kullanmasına-izin-vermek)
10. [Bu PC'deki cihazlar](#10-bu-pcdeki-cihazlar)
11. [Model denetimi ve aynı anda iki model](#11-model-denetimi-ve-aynı-anda-iki-model)
12. [Dizüstü bilgisayarınızdan ev PC'nizi kullanma (istemci modu)](#12-dizüstü-bilgisayarınızdan-ev-pcnizi-kullanma-istemci-modu)
13. [Evin dışından: röle ve röle erişim anahtarı](#13-evin-dışından-röle-ve-röle-erişim-anahtarı)
14. [Gizlilik ve çökme raporları](#14-gizlilik-ve-çökme-raporları)
15. [Verileriniz nerede saklanıyor, yedekleme ve kaldırma](#15-verileriniz-nerede-saklanıyor-yedekleme-ve-kaldırma)
16. [Klavye kısayolları](#16-klavye-kısayolları)
17. [Sorun giderme ve SSS](#17-sorun-giderme-ve-sss)
18. [Sonradan eklenecekler](#18-sonradan-eklenecekler)
19. [Destek](#19-destek)

---

## 1. Hızlı başlangıç

1. Portal AI Host'u Microsoft Store'dan yükleyin ve açın.
2. Karşılama penceresi PC'nizi (bellek, ekran kartı, boş disk alanı) kontrol eder ve bir model önerir. **Önerilen ayarlarla başlat**'ı seçin ya da modeli kendiniz seçmek için **İndir**'e tıklayın. **Daha sonra seç** bunu atlar.
3. Saat'in yanındaki Sistem tepsisindeki simgeyi arayın. Portal AI Host orada sessizce bekler. Hızlı bir durum bilgisi için simgeye tıklayın.
4. **Deneyin**'i açın ve modelin çalıştığını kontrol etmek için kısa bir soru sorun.
5. İlk kez bir Portal uygulaması AI kullanmak istediğinde, bir istem size izin vermenizi ya da engellemenizi sorar.

[screenshot: önerilen modelin göründüğü karşılama penceresi]

Ev PC'nizin AI'ını kullanması gereken bir dizüstü bilgisayarda, karşılama penceresinde **Ev PC'mi kullan**'ı seçin. [bölüm 12](#12-dizüstü-bilgisayarınızdan-ev-pcnizi-kullanma-istemci-modu) bölümüne bakın.

**Ücretsiz veya ücretli:** Portal AI Host ücretsiz. Bu kılavuzdaki hiçbir özellik için hesap, oturum açma veya satın alma gerekmiyor.

---

## 2. Sistem gereksinimleri, yükleme, güncelleme, kaldırma

### Gereksinimler

| | Asgari | Önerilen |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) veya üzeri, x64 veya Arm64 | Aynı |
| Bellek | 8 GB | 16 GB veya daha fazla (büyük modeller için 32 GB veya daha fazla) |
| Grafik | Hiçbiri (model bu durumda işlemcide çalışır, bu da daha yavaştır) | 8 GB veya daha fazla video belleğine sahip bir Vulkan ekran kartı (AMD, NVIDIA veya Intel) |
| Boş disk alanı | 5 GB | 25 GB |

Modellerin her biri 2-20 GB. Arm64 bilgisayarlar modeli işlemcide çalıştırır. İnternet bağlantısı yalnızca modelleri indirmek
ve röle için gerekir; bir model bilgisayarınızda olduktan sonra çevrimdışı çalışır.

### Yükleme

Microsoft Store'dan yükleyin. Başka bir şeye gerek yok: Python yok, komut satırı yok, başka yazılım yok. Yapay zekâ motoru
uygulamanın bir parçası.

### Windows ile başlat

**Ayarlar > Genel > Windows ile başlat** (varsayılan: kapalı; karşılama penceresindeki "Önerilen ayarlarla başlat"
seçeneği hariç, o bunu açar). Açıkken Portal AI Host, oturum açtıktan sonra tepside bekler, böylece uygulamalar onu hemen
kullanabilir.
- Anahtar yalnızca yüklü uygulamada mevcut diyorsa, bir geliştirme kopyasını çalıştırıyorsunuz.
- Görev Yöneticisi'nde (Başlangıç uygulamaları) kapattıysanız, orada tekrar açın.
- Kurumunuz ayarladıysa anahtar kilitlidir.

### Güncelleme

Store uygulamayı günceller. Bir güncellemeden sonra **Yenilikler** bir kez açılır. Uygulama menüsünden tekrar açabilirsiniz.
Modeller güncellemeler sırasında yerinde kalır.

### Kaldırma

Uygulamayı **Windows Ayarları > Uygulamalar** içinde kaldırın. Varsayılan klasördeki modeller uygulamanın kendi verilerinin
içinde saklanır ve onunla birlikte kaldırılır. Seçtiğiniz özel bir model klasörüne dokunulmaz. Korumak istediğiniz bir şey
varsa kaldırmadan önce [bölüm 15](#15-verileriniz-nerede-saklanıyor-yedekleme-ve-kaldırma) sayfasına bakın.

---

## 3. Arayüzde gezinme

Sol tarafta bu sayfalar listelenir. Pencere dar olduğunda liste menü düğmesinin arkasına gizlenir.

| Sayfa | Ne işe yarar | Kısayol |
|---|---|---|
| Ana sayfa | Durum, etkin model, bellek kullanımı, şu anda yapay zekayı kullanan uygulama | Ctrl+1 |
| Modeller | Modelleri indirin, kullanın ve kaldırın. İki sekme: **Modeller** ve **İndirmeler** | Ctrl+2 |
| Cihazlar ve uygulamalar | Portal uygulamalarına izin verin veya kaldırın, duraklatın, öncelik belirleyin | Ctrl+3 |
| Bu PC'nin cihazları | Bu PC ile eşleştirilen dizüstü bilgisayarlar ve telefonlar (bkz. [bölüm 10](#10-bu-pcdeki-cihazlar)) | Ctrl+4 |
| Deneyin | Modelden tek bir kısa soru sorun | Ctrl+5 |
| HomeLab | Ev sunucularım çalışıyor mu? (bkz. [HomeLab](#homelab-evdeki-hizmetlerim-çalışıyor-mu)) | |
| Uygulamalar | Host ile çalışan Portal eşlik uygulamalarını bulun ve açın | |
| Ayarlar | Yapılandırılabilen her şey | Ctrl+, |
| Hakkında | Sürüm, lisanslar ve geri bildirim | F1 |

Uygulama menüsünde Ayarlar, Klavye kısayolları, Yenilikler ve Hakkında yer alır.

**İndirmeler sekmesi.** İndirmekte olduğunuz modeller ile tamamlanan veya başarısız olan indirmeler, Modeller sayfasının **İndirmeler** sekmesinde bulunur; böylece Ana sayfa çalışan şeylere odaklanmaya devam eder. Sekmedeki küçük bir rozet, bir işlem sürdüğünü gösterir.

**Uygulamalar sayfası.** Bu PC'de yüklü olan Portal eşlik uygulamalarını listeler, her biri için açma düğmesi sunar ve henüz sahip olmadıklarınızı önerir. **Yenile** yeniden kontrol eder, **Kapatılan önerileri geri yükle** ise kapattığınız önerileri geri getirir.

**Ayarlar**, canlı durum kartları ve bir arama kutusu olan bir ana sayfayla açılır; ardından kısa bir konu listesi gelir: Bu bilgisayarın yapay zekası, Hız ve bellek, Modeller ve depolama, Diğer cihazlar, Görünüm ve his, Gizlilik, Şunlarla çalışır ve Araç erişimi. Daha az kullanılan seçenekler **İnce ayar** altında durur ve her konunun **Varsayılanları geri yükle** düğmesi vardır. Bu kılavuzda kullanılan eski adlar bu konulara karşılık gelir: Performans, Hız ve bellek altında; Görünüm, Görünüm ve his altında; Genel, Bildirimler ve Sistem ayarları ise arama kutusuyla bulunur.

**Güncelleme çubuğu.** Store sürümünde üstteki bir çubuk, Microsoft Store'da daha yeni bir sürüm olduğunda size bunu bildirir ve Store sayfasını açan bir düğme içerir. Gizlemek için kapatın. Uygulamanın kendisi hiçbir şey indirmez veya yüklemez.

**Ana sayfa**, yapay zekanın Hazır, Yanıt yazıyor, Model hazırlanıyor, Dinleniyor (bir uygulama istediğinde model uyanır) mı, yoksa henüz modeli olmadığını gösterir. **ŞU AN**, hangi uygulamanın yanıt aldığını ve saniyede yaklaşık kaç kelime üretildiğini gösterir. Ayrıca modelin ne kadar bellek ve grafik belleği kullandığını ve bir **Şimdi yükle** / **Şimdi boşalt** düğmesini de görürsün. **BUGÜN** her uygulamanın isteklerini sayar. Bir sağlık kartı "Her şey yolunda" der ya da dikkat gerekenleri listeler; her biri Modeli yükle, Motoru yeniden başlat, Dosyaları denetle veya Performans ayarlarını aç gibi tek tıkla çözülebilir.

[screenshot: Bir uygulamanın modeli kullandığı sıradaki Ana sayfa]

Sistem tepsisi simgesi küçük bir açılır pencere açar: model, bellek, son istek ve kuyruk; ayrıca **Uygulamayı aç** ve **Modeli boşalt**.

[screenshot: tepsi açılır penceresi]

Portal AI Host çalışmıyorsa Ana sayfa **Portal AI Host'u başlat** seçeneğini sunar. Birden fazla kez beklenmedik şekilde kapandıysa bir **Güvenli mod** çubuğu dikkatli ayarlarla başlatıldığını söyler. Uygulamalarınız yine de çalışır; bu sürekli olursa bilgisayarı yeniden başlat.

---

## 4. Modeller

İşi yapan yapay zekâ modeldir. **Modeller** (Ctrl+2), sahip olduklarınızı ve ekleyebileceklerinizi listeler.

### Önerilen model

İlk çalıştırma ve Ana sayfa, belleğinize, ekran belleğinize ve boş disk alanınıza göre "bu PC için en iyi model"i, sade bir gerekçeyle önerir. Daha iyi bir model kullanılabilir olduğunda bir çubuk **Daha iyi bir model var** yazar. Mevcut modeliniz yenisi hazır olana kadar kalır ve eskiyi ne zaman kaldıracağınıza siz karar verirsiniz.

### Bir model indirin

1. **Modeller**'i açın. **Ekleyebileceğiniz modeller** altında bir model seçin.
2. **İndir**'e basın. Bir çubuk ilerlemeyi ve kalan süreyi gösterir.
3. İstediğiniz zaman **Duraklat** ve **Devam et** diyebilirsiniz. **Durdur**, indirilmiş kısmı (bir onaydan sonra) atar.
4. Host, indirilen dosyaları kullanmadan önce denetler.
5. Bittiğinde **Bu modeli kullan**'a basın.

Her indirmenin ilerlemesi, Modeller sayfasının **İndirmeler** sekmesinde gösterilir. İndirmeler yeniden başlatıldıktan sonra devam ettirilebilir ve dosya dosya denetlenir. Bir indirmenin yeterli boş disk alanı gerekir; yoksa sayfa ne kadar eksik olduğunu söyler ve **Ayarlar'da klasörü değiştir** seçeneğini sunar. Bir indirmelerken PC uyanık tutulur (Ayarlar > Performans, varsayılan olarak açık).

[screenshot: İndirmesi süren bir modelin bulunduğu Modeller sayfası]

"Bu PC için fazla büyük olabilir" olarak işaretlenen bir model yine de indirilebilir, ancak yavaş çalışabilir veya sığmayabilir.

### Ayrıntılar, dosyaları denetle, yeniden indir, kaldır

- **Ayrıntılar**, modelin ne için iyi olduğunu, nelere dikkat edilmesi gerektiğini, ihtiyaç duyduğu belleği, lisansını, en son ne zaman kullanıldığını ve ne kadar yer kapladığını gösterir.
- **Dosyaları denetle**, diskteki bir modeli yeniden denetler. Hiçbir şeyi silmez. Bozuk bir model **Bozuk** olarak işaretlenir.
- **Yeniden indir** (bozuk bir model için) bozuk kopyayı kaldırır ve modeli yeniden indirir. Başka hiçbir şey silinmez.
- **Kaldır**, ne kadar yer açacağını söyleyen bir onaydan sonra modeli bu PC'den kaldırır. Model kullanılıyorsa Host önce onu boşaltır ve sıradaki olarak ne kullanılacağını sorar. Yalnızca Host'un indirdiği dosyalar silinir.

### Kendi modelinizi ekleyin

**Model ekle** ile bir `.gguf` dosyası seçebilirsiniz. Host, modeller klasöründe kendi kopyasını oluşturur. Orijinal dosyanız hiç değiştirilmez veya taşınmaz. Satır **Sizin eklediğiniz** olarak işaretlenir ve Host'un ne kadar bellek gerektiğini tahmin edemeyeceği için deneyip görürsünüz. Böyle bir modelde **Kaldır** yalnızca Host'un kopyasını siler.

### Bu PC'de mevcut olan modelleri kullanma (yerinde, salt okunur)

Portal AI Host, başka uygulamalarda zaten bulunan `.gguf` modelleri kopyalamadan da bulabilir:

- **Açılışta otomatik kontrol:** Kısa bir arka plan kontrolü (en fazla 3 saniye) Ollama'yı, LM Studio'yu, Hugging Face önbelleğini, Jan'ı, GPT4All'ı, ComfyUI'yı ve eklediğiniz klasörleri bilinen konumlarda arar. Bulunan modellerde bir kaynak rozeti görünür (örneğin **Ollama'dan** veya **LM Studio'dan**).
- **Model ara:** **Modeller** sayfasında sürücülerinizi en az 100 MB boyutundaki `.gguf` ve `.safetensors` dosyaları için tarar (en fazla 60 saniye sürer; ilerleme çubuğu ve **İptal** düğmesiyle birlikte). Windows, Program Files, `$Recycle.Bin`, sistem klasörleri ve OneDrive bulut yer tutucuları atlanır.
- **Klasör seç** ve **Ayarlar > Modeller > Diğer model klasörleri:** Model aramak için izlenecek bir klasör seçin ya da Ayarlar'da izlenen klasörleri görüntüleyin ve kaldırın.
- **Salt okunur ve olduğu yerde:** Bulunan dosyalar hiçbir zaman kopyalanmaz, taşınmaz, yeniden adlandırılmaz, değiştirilmez veya silinmez. Desteklenmeyen biçimler (örneğin `.safetensors` veya yalnızca diffusion için olan `.gguf` dosyaları) soluk görünür ve gerekçe ipucunda yazılır. Bir dosya diskten kaybolursa **Eksik** olarak işaretlenir; **Listeden Kaldır** seçeneği yalnızca yolu listeden unutmak içindir.
### LoRA'lar ve Hızlı (Lightning) ön ayarları

- **LoRA'lar filtresi:** **Modeller** bölümünde LoRA adaptörlerini görmek için **LoRA'lar** filtresi rozetini seçin. `loras` klasörlerinizde (Host `<models>\loras` ve ComfyUI `models\loras`) bulunan yerel LoRA dosyaları (`.safetensors`, `.ckpt`, `.pt`), orijinal dosyaları kopyalamadan, taşımadan veya değiştirmeden salt okunur ve olduğu yerde gösterilir.
- **Temel model eşleştirmesi:** Her LoRA, hedeflediği temel model ailesini kaydeder (örneğin `SDXL`, `Wan 2.1`, `Wan 2.2` veya `Qwen-Image`). Görsel ve video oluşturma işleri `0.0`–`2.0` aralığında güç değerine sahip en fazla 8 LoRA'yı destekler ve temel model eşleşmeyen çiftleri çalıştırmadan önce bir hatayla engeller.
- **Hızlı (Lightning) ön ayarı:** Desteklenen görsel ve video modellerinde **Modeller** bölümünde bir **Hızlı (Lightning)** anahtarı görünür ve görsel/video işleri `speed_preset: "fast_lightning"` değerini kabul eder. `speed_preset: "fast_lightning"` kullanıldığında adım sayısı ve CFG, LoRA'nın belgelenen değerlerine (4 adım, CFG 1.0, SDXL, Wan 2.1 ve Wan 2.2 için `euler` örnekleme; ayrıca Personal sürümlerde Qwen-Image) ayarlanır ve `loras` klasörlerinizde bulunan eşleşen Lightning LoRA'sı işe eklenir.
- **Store ile Personal lisansları:** Ticari olmayan ya da lisansı belirsiz katalog girdileri ve ön ayarlar (Qwen Research License kapsamındaki Qwen-Image Lightning gibi) yalnızca Personal sürümlerde kullanılabilir; Store sürümünün katalogundan ve Lightning ön ayarlarından çıkarılmıştır. Yerel olarak bulunan LoRA dosyaları salt okunur görünür kalmaya devam eder.

### Yer aç

**Yer aç**, uygulamanın kendisinin oluşturduğu artık dosyaları listeler: hiçbir şey devam ettirilmeyen yarım kalan indirmeler,
modellerini taşıdıktan sonra geride kalan eski kopyalar ve bir kontrolün bozuk bulduğu modeller. Bir şey silinmeden önce
sen onaylarsın. Kullandığın modeller ve kendin eklediğin dosyalar hiç listelenmez. Hâlâ devam ettirebileceğin yarım kalan
indirmeler bir hafta saklanır.

### Modeller klasörü ve modellerini taşıma

**Ayarlar > Modeller klasörü** yeni indirmelerin nereye gideceğini belirler. Varsayılan klasörü kullanmak için boş bırak;
tam bir yol yaz, örneğin `D:\Models` ve Enter'a bas. İndirilmiş modeller taşınmaz veya silinmez. Oldukları yerde kalır ve
listelenmeye devam eder. Onları taşımak için **Modellerimi oraya taşı** seçeneğini onayla. Kopyalanır, kontrol edilir ve
ancak o zaman eski kopyalar kaldırılır. Bu işlem sürerken kullanılan model yükten boşaltılır ve **Taşımayı iptal et** her
şeyi olduğu yerde bırakır.

### Bellek bütçesi ve çubuklar

Modeller sayfasındaki **Bellek bütçesi** çubukları RAM'i ve ekran belleğini gösterir: yüklenen modellerin ne kadar
kullandığını, bir model yüklenirken ne kadarının ayrıldığını ve sınırlarına göre ne kadarının boşta olduğunu (şu bölüme
bak: [bölüm 7](#7-performans-ayarları)). Bellek sınırını aşacak bir yükleme, hiçbir şey durdurulmadan önce net bir
gerekçeyle reddedilir.

[screenshot: İki model yüklenmiş haldeyken Bellek bütçesi çubukları]

### Yerleşim: ekran kartı, bellek veya yalnızca işlemci

Bir modelin nerede çalışacağı, **Ayarlar > Performans > Çalıştırma yeri** ile belirlenir (Otomatik, Ekran kartı,
İşlemci). Ekran karta sığmayan bir model kısmen işlemcide çalışır (daha yavaş). Ayrıca **Yalnızca işlemci** seçeneğini de
içeren model bazlı yerleşim için [bölüm 11](#11-model-denetimi-ve-aynı-anda-iki-model) bölümüne bak.

### Sınırlar ile ücretsiz ve ücretli arasındaki fark

- Listedeki tüm modeller ticari kullanım için ücretsizdir (Apache 2.0 veya MIT lisansları); her model kendi lisansını gösterir.
- Modeller, yayımcılarının Hugging Face'teki sayfalarından indirilir. Uygulama yalnızca güvenilen, imzalı bir model listesini kabul eder.
  Bu listeyi yükleyemezse bir çubuk **Model listesi kullanılamıyor** yazar; bu PC'de zaten olan modeller yine çalışır.

### Sorun giderme

- *İndirilecek model listelenmiyor:* internet bağlantını kontrol et ve Ana sayfa'da **Yeniden dene**'ye bas.
- *İndirme duruyor:* **Devam et**'e bas; boş alan yetersizse biraz yer aç ya da klasörü değiştir.
- *Model "çok büyük olabilir":* daha küçük birini seç veya Ayarlar > Performans'ta yükü azalt.

---

## 5. Uygulamalar ve izinler

**Cihazlar ve uygulamalar** öğesini açın (Ctrl+3).

- **Yanıtınız bekleniyor:** yapay zekâyı kullanmak isteyen bir uygulama burada ve bir istem olarak görünür ("Sesli Portal bu
  bilgisayarda yapay zekâyı kullanabilir mi?"). **İzin ver**, **İzin verme** veya **Daha sonra karar ver** seçeneklerinden birini
  seçin. İstem, uygulamanın Doğrulanmış Portal uygulaması mı, Portal uygulaması olmayan yüklü bir uygulama mı yoksa
  doğrulanmamış mı olduğunu gösterir (doğrulanmamışsa nereden çalıştırıldığı yazılıdır; yalnızca siz başlattıysanız izin verin).
- **Yapay zekâ ana bilgisayarınızı kullanabilen uygulamalar:** izin verilen her uygulama bugünkü istekleri ve en son ne zaman
  kullanıldığını gösterir.
  - **Duraklat** siz devam edene kadar yeni istekleri reddeder; uygulamanın erişimi korunur.
  - **Öncelik** (Yüksek, Normal, Düşük) birden fazla uygulama aynı anda istek gönderdiğinde kimin önce işleneceğini belirler.
    Etkileşimli istekler toplu işlemlerden önce gider, uzun süre bekleyen bir istek ise öne alınır; böylece düşük öncelikli bir
    uygulama hiç geri planda kalmaz.
  - **Erişimi kaldır** uygulamayı siz yeniden izin verene kadar durdurur. **Geri al** bir an için görünür.

Uygulamalar ana bilgisayarı kullanmadan önce izin istemeli. Başka cihazlarla paylaşımı açmadıkça ana bilgisayar yalnızca bu
bilgisayarda dinler (bölüm 9).

[screenshot: Bir bekleyen ve bir izin verilen uygulamayı gösteren Cihazlar ve uygulamalar sayfası]

Geliştiriciler: ana bilgisayar `http://127.0.0.1:41870` adresinde OpenAI uyumlu yerel bir API sunar (akışlı sohbet
tamamlamaları, gömme, model listesi). Ayrıntılar için `api-v1.md` dosyasına bakın.

**Nerede saklanır:** izin verilen uygulamalar ve belirteçleri ana bilgisayarın veri klasöründe, Windows kullanıcınıza özel
olarak korunmuş şekilde tutulur. Bir uygulamanın erişimini kaldırmak onun belirtecini de kaldırır.

### Araç erişimi

Araç erişimi, bu bilgisayardaki bir betiğin, bir editörün veya bir komut satırı programının uygulama aracı olmadan buradaki
yapay zekâyı kullanmasını sağlar. Varsayılan olarak kapalıdır. **Ayarlar > Araç erişimi**'ni açın, özelliği etkinleştirin ve
**Belirteç oluştur**'u seçin. Adı ve sınırları (belirtecin ne yapabileceğini ve isterseniz ne zaman çalışmayı bırakacağını)
kontrol edin, sonra oluşturun. Belirteç yalnızca bir kez gösterilir, bu yüzden onu kopyalayıp araca yapıştırın. Belirteçler
yalnızca bu bilgisayarda çalışır, diğer cihazlardan asla. **İptal et** aracı hemen durdurur; belirteç listede soluklaşmış
şekilde kalır.

### Şunlarla çalışır

Works with, bu uygulamanın Ollama, LM Studio veya Jan gibi bu bilgisayarda zaten çalışan diğer uygulamaların modellerini kullanmasını sağlar. Varsayılan olarak kapalıdır. **Ayarlar > Şunlarla çalışır** bölümünü açın, **Zaten sahip olduğum uygulamaları kullan** seçeneğini açın ve bu uygulamalardan hangilerinin çalıştığını görmek için **Yeniden ara** seçeneğini seçin. İstediğiniz uygulamaların yanındaki **Ekle** seçeneğini seçin ya da 127.0.0.1:8080 gibi bir adres yazmak için **El ile ekle** seçeneğini kullanın. Bu uygulamalar, bu bilgisayarda yayınladıkları adres üzerinden çalışır ve yalnızca bu bilgisayardaki adresler kabul edilir. Bir uygulama API anahtarı istiyorsa bir kez yapıştırın: bu bilgisayarda kalır, Windows hesabınız için korunur ve bir daha asla gösterilmez. Her uygulama çalışıp çalışmadığını ve kaç modeli olduğunu gösterir; her modelin ne yapabildiği ise sözcüklerle yazılır. Bir uygulama bunu belirtmiyorsa “Bu uygulama bildirmiyor” yazar ve modelin bu özelliği olduğunu siz biliyorsanız işareti kendiniz koyabilirsiniz. Ardından **Cihazlar ve uygulamalar** bölümünü açın ve izin verdiğiniz her uygulama için **Ollama gibi çalıştırdığınız uygulamaların modellerini kullanın** seçeneğini açın; bu seçenek varsayılan olarak kapalıdır. **Kaldır** yalnızca bağlantıyı kaldırır, diğer uygulamadan hiçbir şey silinmez. Bu uygulama bu uygulamalarla bağlantılı değildir; adları, hangi uygulamaları kullanabildiğini belirtmek için kullanılır.

### Editörler ve sohbet uygulamaları (MCP), yalnızca kişisel sürüm

Kişisel sürüm, MCP destekleyen editörlerin ve sohbet uygulamalarının bu bilgisayardaki modelleri kullanmasını sağlayan `portal-ai-host-mcp.exe` adlı küçük bir program içerir. **Ayarlar > Araç erişimi** bölümünü açın. **Editörler ve sohbet uygulamaları (MCP)** kartında **MCP için belirteç oluştur** seçeneğini seçin (sohbet ve gömme işaretli gelir, belirteç oluşturulmadan önce siz kontrol edersiniz), ardından **Yapılandırmayı kopyala** seçeneğini seçip metni uygulamanın MCP ayarlarına yapıştırın. Belirtecinizi metnin “araç belirtecinizi buraya yapıştırın” dediği yere yazın: kopyalanan metin hiçbir zaman bir belirteç içermez. Kart, programın nerede olduğunu gösterir; uygulamanın yanında değilse kişisel sürümle birlikte gelir. Program yalnızca bu bilgisayara erişir ve Araç erişimi altındaki **İptal et** seçeneği onu hemen durdurur.

---

## 6. Deneyin

**Deneyin** (Ctrl+4) modelin çalışıp çalışmadığını kontrol eder. Kısa bir soru yazın ve **Sor**'a basın (veya Ctrl+Enter). **Durdur** cevabı
sonlandırır, **Temizle** sayfayı boşaltır. Önerilen sorular da listelenir. İlk kelimelerin ne kadar sürede geldiğini ve saniyede
kaç token üretildiğini gösterir. Buraya yazdığınız hiçbir şey kaydedilmez.

[screenshot: Bir cevap ve zamanlama satırıyla Deneyin]

---

## 7. Performans ayarları

**Ayarlar > Performans**, yapay zekânın bilgisayarınızı yavaşlatmasını engeller. Değişiklikler hemen uygulanır; artık sığmayan bir model
yeni sınırlarla yeniden yüklenir ya da boşaltılır (diskte kalır). **Varsayılana sıfırla** bölümü eski hâline getirir.

| Ayar | Ne yapar | Varsayılan |
|---|---|---|
| Performans | Bir ön ayar: **Sessiz** (hız yaklaşık yarısı, bilgisayar akıcı kalır), **Dengeli** (iyi hız, programlarınız önce gelir), **Hızlı** (en hızlı yanıtlar, diğer programlar yavaşlayabilir), **Özel** | Dengeli |
| Yapay zekâ için en fazla bellek | Yapay zekâ bu miktardan fazla bellek kullanmaz | Bilgisayar belleğinin %80'i |
| Her zaman boş bırak | Diğer programlarınız için boş bırakılan bellek | Ön ayara göre belirlenir |
| Çalıştırma yeri | **Otomatik** (işe yaradığında ekran kartı), **Ekran kartı** (en hızlısı, model sığıyorsa), **İşlemci** (daha yavaş, ekran kartını oyunlar için boş bırakır) | Otomatik |
| Yapay zekâ için grafik belleği | Yapay zekânın kullanabileceği grafik belleği sınırı | Ön ayara göre belirlenir |
| İşlemci çekirdekleri | Daha az çekirdek, bilgisayarınızın akıcı kalmasını sağlar | Ön ayara göre belirlenir |
| Öncelik | **Düşük** (önce sizin işiniz) veya **Normal** | Düşük |
| En fazla işlemci kullanımı | İşlemci kullanımının üst sınırı | Sınır yok (%100) |
| Şu durumda hafiflet | Yapay zekâ en düşük öncelikle çalışır ve işlemcinizin en fazla yarısını kullanır; iş bittiğinde normale döner. Şunlardan herhangi birini seçin: bir oyun veya tam ekran program çalışıyor, bilgisayar pilde, Portal uygulaması dikte gibi canlı bir işle meşgul | Tam ekran program, pil ve meşgul uygulama açık |

**Arka plan toplu iş zamanlaması** (Hız ve bellek konusu) kuyruğa alınmış arka plan işlerini yönetir: bilgisayar pilde
iken duraklatın, bir oyun veya ağır bir grafik işi çalışırken duraklatın ve isterseniz yalnızca seçtiğiniz saatler arasında
gece boyunca çalıştırın. Etkileşimli sohbet, dikte ve kullandığınız uygulamalar asla bunlar için beklemez. Host yeniden
başlatıldığında çalışan görsel ve video işleri sonra devam eder.

**Ayarlar > Genel** altında, **Boştayken belleği boşalt** bölümünde **Modeli yüklü tut**, **5 dakika sonra** ya da
**10 dakika sonra** seçeneklerinden birini seçersiniz (varsayılan 10 dakika, pilde 5 dakika). Model, bir uygulama onu yeniden
istediğinde tekrar yüklenir. Yüklü tutmak yanıtları hızlandırır ama sürekli bellek kullanır.

Kaydırıcı ipuçları, seçtiğiniz belleğin bir modeli tamamen ekran kartında mı, kısmen işlemcide mi, yoksa yalnızca işlemcide
mı çalıştırdığını söyler ve mevcut model artık sığmıyorsa daha küçük bir model önerir.

[screenshot: Ayarlar > Performans]

**Sorun giderme:** Ekran kartı olan bir bilgisayarda yanıtların yavaş gelmesi genellikle modelin ekran kartına ancak kısmen sığdığı anlamına gelir. Daha küçük bir model seç ya da Yapay zekâ için grafik belleği değerini artır. Kullanırken bilgisayarında takılmalar olursa Sessiz'i seç veya En fazla işlemci kullanımı değerini düşür.

---

## 8. Bildirimler

**Ayarlar > Bildirimler**, bir şeye ihtiyacın olduğunda ve pencere kapalıyken gösterilen kısa Windows iletilerini denetler. Tam ekran bir program öndeyken sessiz kalırlar ve aynı bildirim dakikada en fazla bir kez gösterilir, daha sık hiç gösterilmez.

| Anahtar | Anlamı |
|---|---|
| Bir model indirmesi biter veya başarısız olur |Varsayılan olarak açık |
| Bir uygulama onay istiyor | Varsayılan olarak açık |
| Yapay zekâ motoru durur veya bir denetim başarısız olur | Varsayılan olarak açık |
| Bir cihaz evin dışından eşleşir veya bağlanır | Varsayılan olarak açık ([bölüm 10](#10-bu-pcdeki-cihazlar) uyarıları) |

Her birini ayrı ayrı kapatabilirsin. Aynı sayfadaki **Varsayılana sıfırla** hepsini geri getirir.

---

## 9. Diğer cihazların bu PC'yi kullanmasına izin vermek

**Ayarlar > Diğer cihazlar.** Varsayılan olarak kapalı. Açıkken, ev ağındaki kendi dizüstü bilgisayarın veya başka bir PC bu PC'nin
yapay zekâsını kullanmak için izin isteyebilir. Bir cihaz önce bir kodla eşleştirilmeli ve üzerindeki her uygulamanın ayrıca senin onayını alması gerekir.

### Bir cihaz eşleştir

1. **Diğer cihazların bu PC'nin yapay zekâsını kullanmasına izin ver** seçeneğini aç. Windows bir ağ kuralına izin verilmesini isteyebilir.
2. **Bir cihaz eşleştir** düğmesine bas. Bir kod ve QR kodu belirir, **Bağlantıyı kopyala** da bir eşleştirme bağlantısını kopyalar.
3. Diğer cihazda Portal uygulamasını aç (veya istemci kipinde Portal AI Host'u aç, [bölüm 12](#12-dizüstü-bilgisayarınızdan-ev-pcnizi-kullanma-istemci-modu)), bir PC'ye bağlanmayı seç, sonra kodu tara, elle yaz ya da bağlantıyı yapıştır.
4. Herhangi bir şey göndermeden önce bu PC'yle konuştuğunu doğrular, ardından onay için PC'nin adını ve bir parmak izini gösterir.

Kod tek seferlik, 5 dakika geçerli ve tek bir cihaz içindir. Yanlış denemeler onu tüketir; **Bir cihaz eşleştir** ile yenisini oluştur.
**Eşleştirmeyi iptal et** bitirir.

[screenshot: eşleştirme kodu ve QR kodu]

### Eşleştirilmiş cihazlar

Her eşleştirilmiş cihaz, son kullanım saati ve bir **Kaldır** düğmesiyle listelenir. Bir cihazı kaldırmak erişimini hemen durdurur
ve o sırada süren istekleri sonlandırır. Geri dönmesi için yeniden eşleştirme yapması gerekir. En fazla **16** cihaz eşleştirilebilir.

### Bu karttaki diğer ayarlar

- **Bu PC'ye evin dışından da ulaşılsın** (röle), bkz. [bölüm 13](#13-evin-dışından-röle-ve-röle-erişim-anahtarı). Varsayılan: diğer cihazlar etkinleştirildiğinde açık.
- **Röle erişim anahtarı**, bkz. bölüm 13. Varsayılan: kapalı.
- **Cihazlar modelleri değiştirebilir**, bkz. [bölüm 11](#11-model-denetimi-ve-aynı-anda-iki-model). Varsayılan: kapalı.

**Ağdan geçenler:** istekler ve yanıtlar kendi cihazların arasında şifreli olarak iletilir. Ev ağı bağlantısı, cihazın eşleşme sırasında
sabitlediği bir sertifikayı kullanır. İsteğe bağlı olarak kör röle (bölüm 13) dışında hiçbir şey bizim bir sunucumuza gitmez.

**Sorun giderme:** *Bir cihaz bu PC'yi bulamıyor:* ikisinin de aynı ağda olduğunu, bu PC'nin uyanık olduğunu ve ana makinenin çalıştığını kontrol et. *Kod "doğru değil" ya da "süresi doldu" diyorsa:* yenisini oluştur. *"Evin ağında değil":* önce evde bir kez eşleştir.

---

## 10. Bu PC'deki cihazlar

**Bu PC'nin cihazları** sayfası, eşleştirilmiş her dizüstü bilgisayar için bir kart gösterir. Her dizüstü bilgisayarın ne yaptığını
görmek ve onu sınırlamak için burasıdır.

[screenshot: İki cihaz kartıyla Bu PC'deki cihazlar]

### Bir kartta neler var

- Durum (Çevrimiçi, Boşta, Çevrimdışı), erişim yolu (Ev ağı veya Röle (dışarıda)) ve son görülme.
- Şu anda ne çalıştırdığını ve neyin beklediğini.
- Uygulama bazında bugünkü istekleri ve tokenları, 7 günlük bir çubuk grafikle.
- Kullanımdaki Model, onu kimin yüklediği, saniyede token cinsinden hızı ve ilk bayta kadar geçen süreyi.

### Denetimler

| Denetim | Ne yapar |
|---|---|
| Duraklat / Devam et | Tüm cihazı veya uygulamalarından birini duraklatır. Dizüstü bilgisayar net bir "duraklatıldı" yanıtı alır ve belirlediysen kendi yedek çözümünü kullanır. |
| Yeniden adlandır | Cihaz için gösterilen adı değiştirir |
| Sınırlar | Öncelik, günlük sınırlar, sessiz saatler ve izin verilen Modeller (aşağıda) |
| Model denetimi (anahtar) | Bu cihazın model yüklemesine ve boşaltmasına izin verir. [Bölüm 11](#11-model-denetimi-ve-aynı-anda-iki-model) |
| Geri al | Bu cihazın yüklediği Model'i boşaltır. Bu PC'nin kendi tercihi geri gelir. Hiçbir model dosyasına dokunulmaz. |
| Unut | Cihazı kaldırır. Erişimi hemen durur ve kullanım geçmişi silinir. Modeller etkilenmez. |

**Sınırlar** (kartın altındaki **Sınırlar** düğmesi, ardından **Kaydet**):

- **Bu PC'nin uygulamalarıyla aynı öncelik.** Kapalı (varsayılan): Bu PC'nin kendi uygulamaları önce gider. Açık: cihaz aynı sırada bekler.
- **Günlük istek sayısı** ve **Günlük token sayısı.** Varsayılan: sınırsız. Dolduğunda cihaza bu PC'de gece yarısından sonra
  geri gelmesi söylenir.
- **Sessiz saatler**, **Başlangıç** ve **Bitiş** ile (bu PC'nin saati). Cihaz bu saatler arasında yanıt almaz. Varsayılan: kapalı.
- **Bu cihazın kullanabileceği modeller.** Varsayılan: tüm Modeller.

### Oyun modu

Sayfanın en üstünde. **Varsayılan: kapalı.** Açıkken, sen oynarken diğer cihazlardan gelen çağrılara bu PC'nin meşgul olduğu
söylenir; böylece oyunlar ekran kartını kullanmaya devam eder. Windows tam ekran bir oyun bildirdiğinde ya da başka bir program
ekran kartının 3D motorunu yaklaşık 10 saniye boyunca %40 veya daha fazla meşgul tuttuğunda bu PC "oyun" sayılır; böylece pencere
içindeki veya çerçevesiz penceredeki oyunlar da sayılır. Yük bittikten yaklaşık 30 saniye sonra sayma durur. PC'de grafik
sayaçları kullanılamıyorsa yalnızca tam ekran kontrolü kullanılır. Dizüstü bilgisayar o zaman kendi ayarlarında belirtildiği gibi
yedek çözüme döner.

### Uyarılar

Yeni bir cihaz eşleştiğinde ve bir cihaz röle üzerinden evin dışından bağlandığında bir Windows bildirimi görünür. Bunları
**Ayarlar > Bildirimler > Bir cihaz evin dışından eşleşir veya bağlanır** ile kapatabilirsin.

### Veri

Kullanım sayıları yalnızca sayımdan ibarettir (uygulama başına günlük istek ve token sayıları, 7 gün saklanır). Hiçbir istem veya yanıt metni saklanmaz.
**Unut** o cihazın kullanım dosyasını siler, başka hiçbir şeyi değil.

---

## 11. Model denetimi ve aynı anda iki model

Varsayılan olarak eşleştirilmiş bir dizüstü bilgisayar, Bu PC'nin yüklü olan modelini kullanır. Bir cihaza daha fazlasını verebilirsin.

### Model denetimi

**Ayarlar > Diğer cihazlar**, cihazın satırında: **Model denetimi** (varsayılan: Kapalı). Bunu açtığında dizüstü bilgisayar şunları yapabilir:
- Bu PC'de yüklü modelleri yükleyip kaldırabilir,
- bir modelin nerede çalışacağını seçebilir (Otomatik, Ekran kartı, Sistem belleği veya Yalnızca işlemci),
- kendi uygulamalarından her birinin Bu PC'nin hangi modelini kullanacağını seçebilir.

Bu izni vermiş olsan da vermemiş olsan da model indiremez, kaldıramaz, denetleyemez veya içe aktaramaz, ayarları değiştiremez ya da dosyalarına dokunamaz.
Bunu kapatırsan cihazın bir sonraki çağrısı reddedilir. Cihazı kaldırmak izni de kaldırır; yeniden eşleştirmek izni geri
getirmez.

PC, neyi kimin yüklediğini gösterir: "<cihaz> tarafından yüklendi: <model> (ekran kartı)". **Geri al** (kartta ve Ayarlar'da)
bir cihazın yüklediği modeli kaldırır. Bu PC'nin kendi tercihi geri gelir ve bir sonraki istekte yüklenir.

### Aynı anda iki model

Model denetimi ile bir dizüstü bilgisayar Bu PC'de ikinci bir modeli daha yüklü tutabilir; örneğin biri ekran kartında, diğeri
sistem belleğinde olsun.
- Senin modelin birinci yuvada kalır. Cihazın modeli ikinci yuvaya gider; böylece cihaz kendi modeli için senin
  modelini asla dışarı atmaz.
- Her yuvanın kendi kuyruğu vardır, böylece iki model aynı anda yanıt verebilir. İkinci modeli adlandıran bir istek ona gider;
  başka her şey senin modeline gider.
- Yüklemeden önce host, diğer yuvanın halihazırda kullandığı miktarı senin sınırlarına göre sayar. Sığmayan ikinci model
  reddedilir ("yeterli bellek yok"). Hiçbir şey sessizce durdurulmaz.
- Senin tercihlerin her zaman kazanır. Başka bir model seçersen, bir modeli kaldırırsan veya kendi modelin belleğe ihtiyaç
  duyarsa cihazın modeli durdurulur ve bu cihaz bilgilendirilir.
- Bir cihazın ikinci modeli sonsuza dek yüklü tutulmaz; boşta kaldığında diğer modeller gibi yüklenmesi boşaltılır.
- **Yalnızca işlemci**, grafik katmanları olmadan bir modeli çalıştırır ve işlemcinin yaklaşık yarısını kullanır; örneğin
  diğeri ekran kartını kullanırken yardımcı bir model işlemcide çalışır.

[screenshot: Farklı sahipler tarafından yüklenen iki modelin bulunduğu Modeller sayfası]

### Cihazlar modelleri değiştirebilir

**Ayarlar > Diğer cihazlar > Cihazlar modelleri değiştirebilir** (varsayılan: Kapalı). Kapalı: bir cihaz, kendi uygulamalarının
kullandığı bir modeli kaldıramaz. Açık: kaldırabilir ve uygulamaların bir sonraki istekte modelini yeniden yükler. İki cihaz
varsa, yükleyen ilk cihaz modelini korur.

---

## 12. Dizüstü bilgisayarınızdan ev PC'nizi kullanma (istemci modu)

İstemci modu, dizüstü bilgisayardaki Portal AI Host'un kendi başına bir model çalıştırmak yerine senin
başka bir PC'nin yapay zekâsını kullanmasını sağlar. Dizüstü bilgisayardaki uygulamalar daha önceki gibi çalışır.

### Kurulum

1. Ev PC'sinde **Diğer cihazların bu PC'nin yapay zekâsını kullanmasına izin ver** seçeneğini aç ve **Bir cihaz eşleştir** düğmesine bas ([bölüm 9](#9-diğer-cihazların-bu-pcyi-kullanmasına-izin-vermek)). **Bağlantıyı kopyala**'ya bas ve bağlantıyı dizüstü bilgisayara gönder.
2. Dizüstü bilgisayarda **Ayarlar > Ev PC'si**'ni aç (veya karşılama penceresinde **Ev PC'mi kullan** seçeneğini seç).
3. **Yapay zekâ nerede çalışır** bölümünde **Ev PC'mi kullan** seçeneğini seç. Bir **Ev PC'mi kullan** penceresi açılır. Bağlantıyı **Bağlantıyı yapıştır** ile yapıştır, **İleri**'ye bas, PC adını ve parmak izini kontrol et, sonra **Eşleştir**. Dizüstü bilgisayara bir ad ver.
4. Ana sayfa artık PC'nin adını ve bir durumu gösterir: **Bağlı - ev ağı**, **Bağlı - röle üzerinden**, **Bağlanılıyor...** veya **Ulaşılamıyor**.

[screenshot: dizüstü bilgisayardaki eşleştirme penceresi]

### Ayarlar (Ayarlar > Ev PC'si)

| Ayar | Seçenekler | Varsayılan |
|---|---|---|
| Yapay zekâ nerede çalışır | Bu PC / Ev PC'mi kullan | Bu PC |
| Ev PC'sine ulaşılamazsa | **Hiçbiri** (uygulamalar kendi yerleşik yapay zekâsını kullanır) / **Bu dizüstü bilgisayarın modelini kullan** (isteğe göre yüklenir) | Hiçbiri |
| Evin dışındaki bağlantı | **Otomatik** / **Elle** (bu durumda **Röleyi kullan** anahtarı yalnızca bu oturum için geçerlidir ve uygulama kapandığında sıfırlanır) | Otomatik |

- Ev PC'sine ilk ulaşılamadığında ne yapılacağı sana bir kez sorulur; bunu buradan istediğin zaman değiştirebilirsin.
- **PC eşleştir** yeniden eşleştirir; **Eşleştirmeyi kaldır** PC'yi hafızasından siler (modeller ve indirmeler olduğu gibi kalır); **PC'yi değiştir** (Ana sayfa'da) bu ayarları açar; **Yapay zekâyı burada çalıştır** (Ana sayfa'da) istemci modundan çıkar ve eşleştirmeyi kayıtlı tutar.
- Ev PC'si Model denetimine izin verdiğinde, Yükle, Boşalt ve yerleştirme düğmeleriyle birlikte **<PC adı> üzerindeki Modeller** görünür; ayrıca **Her uygulama için bilgisayar modeli** seçeneği gelir. İzin verilmezse sayfada "<PC adı> sahibinden bu dizüstü bilgisayar için Model denetimi'ni açmasını isteyin" yazar.
- İstemci modundaki bir dizüstü bilgisayar diğer cihazlardan gelen bağlantıları kabul etmez ve ev PC'ne giden bir ara durak olamaz.

### Bu dizüstü bilgisayarın kendi modellerine ne oluyor

İstemci moduna girildiğinde bellek boşalmak için dizüstü bilgisayarda yüklü olan model boşaltılır. Model dosyalarına, indirmelere ve modeller klasörüne
dokunulmaz. Modundan çıkınca model yeniden istendiğinde yüklenir.

### Sorun giderme

- **Ulaşılamıyor:** ev PC'sinin açık olduğunu ve aynı ağda olduğunu kontrol et ya da aktarıcıyı aç.
- **"Bu dizüstü bilgisayar PC'den kaldırıldı":** ev PC'si onu kaldırdı. **Yeniden eşleş** seçeneğini kullan.
- **"<PC> kimliği değişti":** PC'nin sertifikası artık dizüstü bilgisayarın kaydettiğiyle eşleşmiyor. Bunu beklemiyorsan
  yeniden eşleştirme yapma. Aksi halde eşleştirmeyi kaldır, sonra yeniden eşleş.
- **Uzaktan eşleştirme başarısız oluyor:** önce bir kez evde eşleş; eşleştirme bağlantısı ev ağındaki bir adresi göstermeli.
- **Duraklatıldı, sessiz saatler, çalışan bir oyun veya günlük sınırın dolmuş olması:** PC, dizüstü bilgisayara nedenini söyler; dizüstü bilgisayar da kendi yedek yöntemini kullanır.

**Nerede saklanır:** dizüstü bilgisayar eşleştirme bilgisini ana makinenin veri klasöründeki `client\` altında tutar. Cihaz anahtarı ve jetonlar
Windows kullanıcın için korunur. **Eşleştirmeyi kaldır** bunları siler. Klasörün yedekleri başka bir Windows kullanıcısında geri yüklenemez.

---

## 13. Evin dışından: röle ve röle erişim anahtarı

Röle, eşleştirilmiş bir cihazın PC'nize her yerden ulaşmasını sağlar. **Ayarlar > Diğer cihazlar > Bu bilgisayara ev
dışından da ulaşılabilir.**

- PC'niz küçük bir röle servisine bağlanır. Röle yalnızca okuyamadığı şifrelenmiş verileri iletir ve hiçbir içeriği
  saklamaz. Her cihazın yine de eşleştirilmiş olması gerekir ve her isteği imzalar.
- Durum satırı **Evin dışından ulaşılabilir**, **Yalnızca ev ağı**, **Röleye bağlanılıyor...** veya **Röleye
  ulaşılamıyor** yazar.
- Herkesin kullandığı web bağlantı noktası üzerinden çalışır, bu yüzden çoğu iş ağı buna izin verir.
- **Şirket cihazları:** iş içeriğiniz kişisel PC'nize gider. Önce işvereninizin kurallarını kontrol edin.

### Röle erişim anahtarı

**Ayarlar > Diğer cihazlar > Röle erişim anahtarı** (varsayılan: kapalı). Açıkken, yalnızca eşleştirme kodundaki bu
anahtarla eşleştirilmiş cihazlar bu bilgisayara röle üzerinden ulaşabilir. Böylece yabancıların PC'niz için ayrılan röle
haklarını tüketmesi engellenir.

- Bunu **eşleştirmeden önce aç**. Daha önce eşleştirilmiş cihazlar röleyi kullanmak için yeniden eşleşmelidir (ev ağı
  çalışmaya devam eder).
- **Yeni anahtar**, bir onaydan sonra taze bir anahtar oluşturur. Röleyi kullanmak için eşleştirilmiş her cihaz yeniden
  eşleşmelidir; evde hiçbir şey değişmez. Bir cihazı kaldırmak anahtarı değiştirmez, bu yüzden güvenmediğiniz bir cihazı
  kaldırdıktan sonra **Yeni anahtar** seçeneğini kullanın.
- Anahtar dosyası kullanılamıyorsa röle açık kalmak yerine kapalı kalır ve ev ağı çalışmaya devam eder. Hasarlı bir
  anahtar dosyası `.bad` adıyla bir yere ayrılır ve üzerine asla yeniden yazılmaz.
- Düğme açık kalmıyorsa, röle servisinin tarafında güncelleme gerekiyor olabilir. Düğmeyi yeniden kapatın.

**Sınırlar:** Röle, bir cihazın ne kadar hızlı ve ne kadar çok veri gönderebileceğini sınırlar; böylece tek bir cihaz
servisi boğamaz. Normal kullanım bu sınırların çok altında kalır.

---

## 14. Gizlilik ve çökme raporları

- **Analitik veya kullanım takibi yok.** Bilgisayarınızdan çıkabilen tek şey bir çökme raporudur ve o da siz açık
  bırakırsanız.
- **Yazdıklarınız makinelerinizde kalır.** İstemler ve yanıtlar sunucu tarafından asla kaydedilmez veya günlüğe yazılmaz. Günlüklerde
  yalnızca sayılar, zamanlamalar ve durumlar tutulur.
- **Çökme raporları varsayılan olarak açıktır ve kapatabilirsiniz.** Pencere ya da arka plan sunucusu çökerse, kısa bir rapor
  bunu düzeltmemize yardımcı olur. İstediğiniz zaman **Ayarlar > Gizlilik > Çökme raporları gönder** bölümünden kapatabilirsiniz;
  hemen durur. Karşılama penceresinde de, bir şey gönderilmeden önce, varsayılan olarak işaretli olan aynı seçenek var.
  - **Gönderilenler:** hata türü ve nerede olduğu (işlev ve modül adları), uygulama ve Windows sürümleri, Store derlemesi olup
    olmadığı ve pencereden mi yoksa sunucudan mı geldiği.
  - **Hiç gönderilmez:** istemler veya yanıtlar, yazdığınız her şey, dosya adları veya klasör yolları, bilgisayarınızın veya
    kullanıcı adınızın ne olduğu, hangi uygulamaların sunucuyu kullandığı ya da IP adresiniz. Hata metni atılır.
  - **90 gün boyunca saklanır**, sonra silinir.
  - **Ne gönderiliyor?** (Ayarlar > Gizlilik) gizlilik sayfasını açar.
- Bu bilgisayardan sizin diğer cihazlarınıza giderken **her şey şifrelenir.**
- **Gizlilik politikası:** Hakkında > **Gizlilik politikası**.
- Sorularınız veya bir raporu silme talebiniz için: mindthaapp@gmail.com.

[screenshot: Çökme raporu anahtarının bulunduğu Ayarlar > Gizlilik sayfası]

---

## 15. Verileriniz nerede saklanıyor, yedekleme ve kaldırma

Her şey uygulamanın kendi veri klasöründe durur. **Hakkında > Veri klasörünü aç** ile açabilirsiniz.

| Ne | Nerede (veri klasörünün içinde) | Yedeklenir mi? |
|---|---|---|
| İndirilen modeller | `models\` veya Ayarlar'da seçtiğiniz klasörün içindeki `Portal AI Host Models\` | İsteğe bağlı. Tekrar indirilebilirler. Yer kaplarlar. |
| Ayarlar | `settings.json` | Evet |
| İzin verilen uygulamalar ve jetonları | Host'un uygulama deposu | Taşınabilir değil (Windows kullanıcınıza özel korunur) |
| Eşleştirilmiş cihazlar, sınırlar, kullanım istatistikleri | Host'un cihaz deposu ve cihaz başına bir istatistik dosyası | Taşınabilir değil |
| Dizüstü bilgisayar eşleştirmesi (istemci modu) | `client\` | Taşınabilir değil. Yeni bir PC'de yeniden eşleşin. |
| Günlükler | `logs\` (dönerimli, 10 MB ile sınırlı) | Hayır |
| Uygulamalar için keşif dosyası | `discovery\host.json` | Hayır |

**Yedekleme:** Portal AI Host'u kapatın, sonra veri klasörünü kopyalayın. Ayarlar ve modeller geri kopyalanarak geri yüklenebilir. Uygulama
izinleri, cihaz eşleştirmeleri ve jetonlar Windows kullanıcınıza ve PC'nize özel olarak korunur; bu yüzden yeni bir PC'de uygulamalara yeniden izin
verip cihazları yeniden eşleştirmeniz gerekir.

**Kaldırma:**
- *Bir model:* **Modeller > Kaldır**. Yalnızca Host'un indirdiği dosyalar silinir.
- *Artıklar:* **Modeller > Yer aç**.
- *Bir cihaz:* **Unut** (Bu PC'deki cihazlar) veya **Kaldır** (Ayarlar).
- *Bir uygulamanın erişimi:* **Erişimi kaldır** (Cihazlar ve uygulamalar).
- *Her şey:* uygulamayı kaldırın. Seçtiğiniz özel bir model klasörü olduğu yerde kalır; tamamen gitmesini istiyorsanız `Portal AI Host Models`
  klasörünü kendiniz silin.

Uygulama oluşturmadığı hiçbir şeyi silmez, dosyalarınızın üzerine asla yazmaz ve kendinizin eklediği bir model yalnızca Host'un kendi kopyası olarak
kaldırılır (özgün dosyanıza dokunulmaz).

---

## HomeLab: evdeki hizmetlerim çalışıyor mu?

HomeLab sekmesi, evde çalıştırdığın sunucular ve cihazlar (bir medya sunucusu veya bir NAS gibi) için salt okunur bir durum panosudur. Yalnızca her birinin yanıt verip vermediğini denetler. Onlarda hiçbir şeyi başlatmaz, durdurmaz veya değiştirmez.

- **Hizmet ekle** bir ad, isteğe bağlı bir grup, denetim türü ve adres ister. Web sayfası denetimi için http:// veya https:// adresi gerekir. Port denetimi için bir port gerekir. Ping denetimi, ping engellenirse portu kullanır.
- Her kart bir nokta ve bir yazı gösterir (Çalışıyor, Yavaş, Yanıt vermiyor, Duraklatıldı, Henüz denetlenmedi). Yanıt süresini ve en son ne zaman çalıştığını görmek için kartın üzerine gel. Kartı düzenlemek için Enter, kaldırmak için Delete (önce senden onay ister), taşımak için Alt+Up ve Alt+Down tuşlarına bas.
- Hizmetler yaklaşık olarak dakikada bir, birkaç tanesi birden, 5 saniyelik zaman aşımıyla denetlenir. Bir hizmet art arda iki denetimde başarısız olursa "Yanıt vermiyor" olur. Her kesintide bir bildirim alırsın ve bir oyun ya da tam ekran uygulama çalışırken denetimler duraklar.
- Varsayılan olarak yalnızca ev ağındaki adresler kabul edilir. Herkese açık bir adres için "Bu adres evimin dışında" kutusunu işaretle.
- Liste, ana makinenin veri klasöründeki homelab.json dosyasında saklanır. Bu dosya asla parola veya jeton tutmaz; böyle bir şey içeren bir dosya okunmaz ve sekme bunu belirtir.

## 16. Klavye kısayolları

| Tuşlar | Eylem |
|---|---|
| Ctrl+1 | Ana sayfa |
| Ctrl+2 | Modeller |
| Ctrl+3 | Cihazlar ve uygulamalar |
| Ctrl+4 | Bu PC'nin cihazları |
| Ctrl+5 | Deneyin |
| Ctrl+, | Ayarlar |
| F1 | Hakkında |
| Ctrl+Enter | Deneyin'de Sor |
| Esc | Yenilikler'i veya bir iletişim penceresini kapat |

Bu liste uygulama menüsünde de var: uygulama menüsü > **Klavye kısayolları**.

Görünüm: **Ayarlar > Görünüm**; Tema (varsayılan: Windows ayarınız), Pencere malzemesi (Mica), Köşeler
(Yuvarlak), Yoğunluk (Standart), Metin boyutu (Normal) ve Hareket (Windows'u takip et) seçeneklerini sunar. Windows yüksek kontrast her zaman düz
sistem renklerini kullanır.

---

## 17. Sorun giderme ve SSS

**Portal AI Host çalışmıyor diyor.** Ana sayfa'da **Portal AI Host'u başlat**'a tıkla. Başlatamazsa bilgisayarı yeniden
başlat; o da olmazsa Microsoft Store'dan yeniden kur.

**"Bu bilgisayarda başka bir Windows kullanıcısı Portal AI Host'u zaten çalıştırıyor."** O kullanıcıdan kapatmasını iste
ya da onun hesabıyla oturum aç.

**Yanıtlar yavaş.** Bölüm 7'ye bak. Grafik belleği için fazla büyük olan bir model kısmen işlemcide çalışır.

**Bir uygulama kullanılamabilir yapay zeka yok diyor.** Uygulamanın izinli olduğunu (Cihazlar ve uygulamalar),
duraklatılmadığını, bir modelin yüklendiğini ve bilgisayar için fazla büyük olmadığını kontrol et.

**İlk yanıt yavaş, sonraki yanıt hızlı.** Model dinleniyordu. İlk istekte yüklenir. Bu durumu önlemek için Ayarlar >
Genel'de **Modelin yüklü kalması** seçeneğini işaretle.

**Verilerim bir yere gönderiliyor mu?** Hayır. İstemler ve yanıtlar cihazlarında kalır. Yalnızca çökme raporları dışarı
çıka bilir (bölüm 14), onları da kapatabilirsin.

**İnternet olmadan kullanabilir miyim?** Evet, bir model indirildikten sonra.

**Bir ücreti var mı?** Hayır.

**Hangi modeli seçmeliyim?** Önerileni. Bilgisayarın yavaş geliyorsa daha küçüğü, daha iyi yanıtlar istiyorsan ve
belleğin yetiyorsa daha büyüğü.

**İndirme "İndirme kontrol ediliyor" aşamasında takıldı mı?** Bekle. Büyük dosyaların kontrol edilmesi bir dakika
sürer.

**Eşleştirme "çok fazla cihaz" diyor.** Sınır 16 cihazdır. Birini kaldır.

**Sistem tepsisi simgesi nerede?** Gizli simgeleri göstermek için saat yakındaki oka tıkla.

Hâlâ takıldıysan **Hakkında > Sürümü kopyala**'yı kullan, sonra mindthaapp@gmail.com adresine yaz ve sürümü mesajına
yapıştır.

---

## 18. Sonradan eklenecekler

Bunlar planlanıyor, ancak şu anda uygulamada yok.

- **Modeller sayfasında model kategorileri:** göreve göre gruplama (sohbet ve yazma, kodlama, akıl yürütme, görüntü, gömme, ses)
  ve filtreler ile arama.
- **Yanıt verecek modeli seçme** ve AI Portal'da birbirinden yardım isteyen modeller.
- **macOS sürümü.**

---

## 19. Destek

- **Geri bildirim ve fikirler:** Hakkında > **Geri bildirim gönderin veya bir fikir önerin**.
- **Destek ve gizlilikle ilgili sorular:** mindthaapp@gmail.com.
- **Sürüm:** Hakkında bölümünde görebilir, **Sürümü kopyala** ile mesajınızda kullanmak üzere panoya alabilirsiniz.
- **Lisanslar:** Portal AI Host, modellerinizi bilgisayarınızda çalıştıran llama.cpp'yi (MIT lisansı) içerir. Modeller
  kendi lisanslarıyla indirilir (Apache 2.0 veya MIT). Hakkında bölümüne bakın.
