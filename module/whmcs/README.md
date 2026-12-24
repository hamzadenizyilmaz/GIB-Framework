# GIB Framework · WHMCS Eklenti Modülü (v3.0.0)

Ödenen WHMCS faturalarını **GIB Framework v7.5.0+** paneline **imzalı webhook** (`/v3/api/hooks/{id}`) ile aktarır; belge durumlarını (taslak, onay, imza, belge numarası, iptal), **Resmi Fatura** görüntüleme bağlantısını ve **müşteriye özel 8 haneli erişim kodunu** (ör. `A8R6-H9B0`) panelden geri alır.

Panelin hazır `includes/hooks/gibframework.php` kanca dosyasının yerini alır; ek olarak kuyruk, artan beklemeli yeniden deneme, döviz çevirme, durum takibi ve tam sayfa yönetim ekranı sunar. **WISECP v3.0.0** ve **WooCommerce v3.0.0** eklentileriyle birebir özellik ve arayüz uyumluluğuna sahiptir.

## Akış

```
WHMCS fatura "Ödendi"
  └─ InvoicePaid kancası → kuyruk (mod_gibframework_queue) → hemen gönderim
       POST https://PANEL/v3/api/hooks/{entegrasyon-id}
       X-GibFramework-Signature: sha256=HMAC_SHA256(imza anahtarı, gövde)
  └─ başarısızsa WHMCS cron'u (AfterCronJob) artan bekleme (5 dk → 6 saat) ile yeniden dener

GIB Framework panel → fatura olayı (invoice.created … invoice.issued)
  └─ müşteriye SMS ve/veya e-posta ile /f/{token} fatura bağlantısı + 8 haneli erişim kodu gider
  └─ POST https://WHMCS/modules/addons/gibframework/callback.php
       X-GibFramework-Timestamp + X-GibFramework-Signature: sha256=HMAC(anahtar, timestamp + "." + gövde)
  └─ modül ekranındaki durum, belge no, Resmi Fatura bağlantısı ve erişim kodu güncellenir
```

Her fatura `externalId = whmcs-{WHMCS fatura ID}` kimliğiyle gönderilir. Panel bu kimlikle tekrarlanabilir (idempotent) çalışır: aynı fatura birden fazla kez gönderilse de tek taslak oluşturulur. Panel, kaynak tutarını hesaplanan fatura toplamıyla karşılaştırır; modül ise panelin olay sıra numarasını kullanarak geç gelen veya tekrarlanan bildirimlerin güncel durumun üzerine yazmasını önler.

## v3.0.0 Yenilikleri

- **GIB Framework v7.5.0 tam uyumluluğu:** Belge türü (e-Fatura / e-Arşiv) panel tarafında yalnızca doğrulanmış GİB posta kutusu (PK) dizini üzerinden başarısızlıkta kapalı (fail-closed) olarak belirlenir; 11 haneli TCKN'ye sahip şahıs şirketleri e-Fatura mükellefiyse otomatik olarak e-Fatura kanalından işlenir.
- **Salt yerel mod (`/f/...`) istisnası uyumu:** Panelde `Only-Local` veya IP erişim kısıtlaması etkin olsa dahi müşterilere sunulan **Resmi Fatura** (`/f/{token}`) bağlantıları ve 8 haneli erişim kodu doğrulama akışı kesintisiz çalışır.
- **Sayısal ve kur ayrıştırma iyileştirmeleri:** Virgüllü/noktalı döviz kuru ve tutar biçimleri, Türkçe karakter içeren ürün/müşteri alanları ve 250+ geçmiş fatura sayfalama kontrolleri hizalandı.
- **Modül ekosistemi sürüm eşitliği:** WHMCS, WISECP ve WooCommerce eklentileri `v3.0.0` sürümünde tek sözleşme ve ortak arayüz sürümünde birleştirildi.

## Gereksinimler

- **GIB Framework:** `v7.5.0` veya üzeri (`/v3/api/hooks/{id}`)
- **WHMCS:** `8.0+`
- **PHP:** `8.1+`, `cURL` ve `json` eklentileri
- WHMCS sunucusunun panel adresine HTTPS (`443`) ile erişebilmesi
- Durum bildirimleri için panelin WHMCS adresine HTTPS ile erişebilmesi

## Kurulum

1. `module/whmcs/gibframework` klasörünü WHMCS kurulumunuzda `modules/addons/gibframework` konumuna yükleyin.
2. **WHMCS › Sistem Ayarları › Eklenti Modülleri › GIB Framework › Etkinleştir** adımını uygulayın.
3. GIB Framework panelinde **Ayarlar › Entegrasyonlar › WHMCS** sayfasında **Etkin** seçeneğini açıp kaydedin ve şu iki değeri kopyalayın:
   - **Gelen adres (webhook URL)** → `https://…/v3/api/hooks/xxxxxxxx-xxxx-…`
   - **İmza anahtarı · X-GibFramework-Signature** → `gfs_…`
4. WHMCS'te modülün **Yapılandır** ekranına bu iki değeri girin, **Otomatik aktarım** seçeneğini açın, yönetici rolünüze erişim izni verin ve kaydedin.
5. **Eklentiler › GIB Framework › Kurulum ve bağlantı › Bağlantıyı test et** düğmesine tıklayın. İmzalı `ping` isteği doğrulanır ve fatura oluşturulmaz.
6. *(Önerilir)* Aynı sayfadaki **Bildirim adresi**ni (`…/modules/addons/gibframework/callback.php`) paneldeki WHMCS entegrasyonunun **Bildirim adresi (webhook URL)** alanına yazın, fatura olaylarını seçip kaydedin ve **Giden bildirimi dene** düğmesine basın. Modül ekranındaki "Son panel bildirimi" zamanı güncellenmelidir.
7. Önceden kurulmuş `includes/hooks/gibframework.php` dosyası varsa silin (modül onun yerini alır).

## Modül Ayarları

| Ayar | Açıklama |
| --- | --- |
| Otomatik aktarım | Kapalıyken hiçbir fatura gönderilmez, mevcut kuyruk korunur. |
| Gelen adres (webhook URL) | Paneldeki WHMCS entegrasyonunun gelen adresi (`https://HOST/v3/api/hooks/{uuid}`). |
| İmza anahtarı | Paneldeki `gfs_` ile başlayan gizli anahtar. Panelde yenilenirse modülde de güncellenmelidir. |
| TCKN / VKN müşteri özel alanları | Ayrı TCKN (11 hane) ve VKN (10 hane) müşteri özel alanı eşlemesi. Boşsa WHMCS Tax ID, o da boşsa `11111111111` (Nihai Tüketici) kullanılır. |
| Vergi dairesi özel alanı | İsteğe bağlı; kurumsal alıcının vergi dairesi adı. |
| Belge türü seçimi | Panel tarafında doğrulanmış GİB PK dizinine göre otomatik belirlenir: alıcı e-Fatura mükellefi ise e-Fatura (şahıs işletmeleri dahil), değilse e-Arşiv. |
| Ödeme anında gönder | Açıkken fatura ödendiği anda gönderilir; kapalıyken yalnızca WHMCS cron görevinde aktarılır. |
| Geçmiş faturalar başlangıç tarihi | `YYYY-AA-GG`. Doluysa bu tarihten sonra ödenmiş geçmiş faturalar cron ile kuyruğa alınır (çalışma başına 250). |
| Satış sitesi adı / adresi | Fatura notuna eklenir. Boşsa WHMCS firma adı ve sistem adresi kullanılır. |
| Döviz → TL kurları | `USD=41.25 EUR=48.10` (nokta veya virgül desteklenir). Döviz faturaları bu kurla TL'ye çevrilir, kaynak tutar ve kur nota yazılır. |

Paneldeki **Gelen siparişi otomatik onaya gönder** ve **Alıcıyı cari kartlara kaydet** seçenekleri panel tarafında uygulanır. Modül her satırın vergi oranını açıkça gönderdiği için paneldeki varsayılan KDV oranı yalnızca vergisiz harici kaynaklarda kullanılır.

## Gönderilen JSON

```json
{
  "event": "invoice.paid",
  "externalId": "whmcs-1042",
  "orderNumber": "TR-SNDC-1-13",
  "currency": "TRY",
  "pricesIncludeTax": false,
  "customer": {
    "taxId": "11111111111", "name": "Ayşe Yılmaz", "company": "", "taxOffice": "",
    "email": "ayse@example.com", "phone": "+90.5321234567",
    "address": "Atatürk Cad. No:1", "district": "Kadıköy", "city": "İstanbul", "postalCode": "34710", "country": "TR"
  },
  "lines": [
    { "name": "Web hosting (1 yıl)", "quantity": 1, "unitPrice": 1000, "discount": 0, "vatRate": 20 }
  ],
  "notes": ["Satış sitesi: …", "Site adresi: …", "Ödeme tarihi: 2026-12-24", "Ödeme yöntemi: …"]
}
```

- KDV dahil WHMCS kurulumlarında `pricesIncludeTax: true` gönderilir; matrah ve KDV ayrıştırmasını panel `decimal` hassasiyetiyle hesaplar.
- Negatif (indirim / kredi) satırları aynı KDV oranındaki hizmet satırlarına `discount` olarak dağıtılır.
- Desteklenen KDV oranları: `0`, `1`, `8`, `10`, `18`, `20`. İkinci vergi (`tax2`) içeren faturalar manuel incelemeye alınır.

## Resmi Fatura Bağlantısı ve Erişim Kodu

Panel faturayı düzenleyip (`invoice.issued`) bildirim adresine ilettiğinde modül imzalı görüntüleme bağlantısını (`/f/{token}`) ve müşteriye özel 8 haneli erişim kodunu saklayarak **Resmi Fatura** düğmesi olarak gösterir:

- Müşteri paneli › Faturalarım listesinde her faturanın yanında,
- Müşterinin fatura görüntüleme sayfasında (`viewinvoice.php`) üst bölümde,
- Yönetici › fatura düzenleme sayfasında (belge durumu ve belge numarasıyla birlikte),
- Modül ekranındaki belge kayıtları tablosunda.

Bunun için panelde **Bildirim adresi** alanının `callback.php` olarak girilmiş, **Fatura düzenlendi (`invoice.issued`)** olayının seçilmiş ve WHMCS alan adının platform yöneticisi tarafından **Ayarlar › Güvenlik › Dış bağlantı izinleri** listesine eklenmiş olması gerekir. İptal veya ret durumunda bağlantı otomatik kaldırılır.

## Yönetim Ekranı

**Eklentiler › GIB Framework** ekranı WHMCS arayüzünün üzerinde tam sayfa açılır ve GIB Framework panelinin açık temasını kullanır. Sağ üstteki **WHMCS** düğmesi yönetim paneline döner.

Bağlantı testi HTTP `403` ile başarısız olursa modül, WHMCS sunucusunun çıkış IP adresini `/cdn-cgi/trace` üzerinden okuyup uyarıda gösterir; bu IP adresini panelin izin listesine eklemeniz yeterlidir.

- **Faturalar:** Kuyrukta, aktarılan, taslak-onay, imza bekleyen, iletimde, kesinleşen ve inceleme sekmeleri; arama ve panelde belge açma (`/app/#/invoices/{id}`) bağlantısı.
  - **Şimdi gönder:** Cron'u beklemeden kuyruğu çalıştırır.
  - **Kuyruğa ekle:** Ödenmiş bir faturayı ID ile elle kuyruğa ekler.
  - **Şimdi dene:** Hata almış faturayı hemen yeniden dener.
  - **Yeniden gönder:** Panelde reddedilen veya iptal edilen faturanın eşleşmesini sıfırlar.
- **Kurulum ve bağlantı:** Adım adım kurulum kontrolü, ayar durumu, bağlantı testi, bildirim adresi ve istek geçmişi (son 1.000 kayıt).

## Hata Kodları

| Kod | Anlamı | Çözüm |
| --- | --- | --- |
| `CONFIG_WEBHOOK_URL_MISSING` / `CONFIG_WEBHOOK_URL` | Gelen adres boş veya hatalı | Paneldeki `/v3/api/hooks/{uuid}` adresini modül ayarlarına girin |
| `CONFIG_SIGNING_SECRET_MISSING` / `CONFIG_SIGNING_SECRET` | İmza anahtarı boş veya hatalı | `gfs_…` anahtarını girin |
| `SIGNATURE_REJECTED` (HTTP 401) | Anahtar paneldekiyle eşleşmiyor | Panelde anahtar yenilendiyse modülde de güncelleyin |
| `PANEL_IP_DENIED` (HTTP 403) | Panelin platform geneli IP kuralları WHMCS sunucusunu engelliyor | Platform yöneticisi ile **Ayarlar › Güvenlik › IP Erişimi** izin listesine WHMCS çıkış IP'sini ekleyin |
| `CLOUDFLARE_BLOCKED` (HTTP 403) | Cloudflare Bot Fight Mode / WAF isteği engelledi | `/v3/api/hooks/` yolu veya WHMCS IP'si için Cloudflare WAF istisnası tanımlayın |
| `HTTP_403` | Sunucu güvenlik duvarı veya ters vekil reddetti | Güvenlik duvarı ve ters vekil kurallarını denetleyin |
| `INTEGRATION_DISABLED` (HTTP 404) | Panel entegrasyonu kapalı veya silinmiş | Panelde entegrasyonu **Etkin** yapıp kaydedin |
| `FRAMEWORK_CONNECTION` | Panele bağlanılamadı | DNS, SSL sertifikası ve giden HTTPS (`443`) erişimini kontrol edin |
| `FRAMEWORK_REJECTED` (HTTP 400/422) | Panel faturayı doğrulama hatasıyla reddetti | Satırdaki hata ayrıntısını düzeltip **Şimdi dene** düğmesine basın |
| `RATE_LIMITED` (HTTP 429) | İstek hız sınırı aşıldı | Kuyruk otomatik olarak yeniden dener |
| `INVOICE_EXCHANGE_RATE` | Döviz kuru tanımlı değil | **Döviz → TL kurları** ayarını doldurun |
| `INVOICE_VAT_RATE`, `INVOICE_SECOND_TAX`, `INVOICE_TOTAL_MISMATCH`, `INVOICE_TAX_RECONCILIATION`, `INVOICE_DISCOUNT_ALLOCATION` | Fatura tutarları otomatik eşlenemedi | Faturayı panelde elle inceleyip düzenleyin |
| `CUSTOMER_TAX_ID`, `CUSTOMER_BILLING_DETAILS` | Müşteri bilgisi eksik veya geçersiz | WHMCS müşteri kartındaki kimlik/adres bilgisini düzeltin |

Kuyruğu etkileyen hatalar (adres, imza, bağlantı) tüm aktarımı duraklatır; faturaya özgü hatalar yalnızca ilgili faturayı 5 dakika ile 6 saat arasında artan beklemeyle yeniden dener.

## 2.x ve 1.x Sürümlerinden Yükseltme

- **2.x → 3.0.0:** `modules/addons/gibframework` klasöründeki dosyaları üzerine yazın. Mevcut kuyruk tablosu, ayarlar ve fatura eşleşmeleri korunur.
- **1.x → 3.0.0:** Dosyaları üzerine yazın ve eski `modules/addons/gibframework/lib/FrameworkClient.php` dosyasını silin. Eski REST API ayarları ve sunucudaki kimlik bilgisi JSON dosyası artık gerekmez; yeni imzalı webhook akışı kullanılır.
