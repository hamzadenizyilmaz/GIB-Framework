# Değişiklik günlüğü

Bu dosya [Keep a Changelog](https://keepachangelog.com/tr/1.1.0/) biçimini ve [Anlamsal Sürümleme](https://semver.org/lang/tr/)
kurallarını izler.

## **[7.1.0] - 2026-12-17**

Güvenlik güncellemeleri, paket iyileştirmeleri ve panel düzeltmeleri sürümü (`#3`, `#4`, `#7`).

### Güvenlik ve paket güncellemeleri

- Fatura paylaşım bağlantılarının imzalama anahtarı (`Security:InvoiceLinkSigningKey`), oturum anahtarından (`Jwt:SigningKey`) ayrıldı; üretim ortamında iki anahtarın farklı ve en az 32 bayt olması başlangıçta zorunlu hale getirildi (`#3`).
- `SSH.NET` paketi `2026.0.1` sürümüne sabitlendi; kilit dosyası (`packages.lock.json`, `--locked-mode`) ve NuGet paket güvenlik kontrolü (`NuGetAuditMode=all`) etkinleştirildi (`#4`).
- Sistem yedekleme ve geri yükleme uç noktaları (`/v3/api/backups`, `Policies.BackupManage`) yalnızca `PlatformSuperAdmin` rolüne sınırlandı; yedekleme isteklerinde firma değiştirme başlığı (`X-GibFramework-TenantId`) kapatıldı (`#7`).
- Üretim ortamında SQL Server bağlantısında şifreleme (`Encrypt=True`) ve geçerli sunucu sertifikası doğrulaması (`TrustServerCertificate=False`) zorunlu kılındı.
- Firma logosu uç noktası (`TenantLogoController`) yalnızca aktif firmanın logosunu döndürecek ve ortak önbelleklerde saklanmayacak (`Cache-Control: private`, `Vary`) şekilde güncellendi.
- `Microsoft.Bcl.Cryptography` `10.0.16` ve paneldeki `react-router` `7.18.8` sürümüne yükseltilerek bilinen paket güvenlik açıkları giderildi.
- Otomatik gizli bilgi ve paket taraması için `.github/workflows/security.yml` ile `.github/dependabot.yml` eklendi.

### Panel ve demo iyileştirmeleri

- Denetim izi ayrıntı penceresindeki ham JSON görünümü kaldırılarak tamamen Türkçe ve okunabilir tablo görünümüne geçirildi.
- Logo veya imza sertifikası henüz tanımlı değilken oluşan gereksiz `404` istekleri giderildi (`useTenantLogo.js`, `GET /v3/api/certificates/current`).
- Demo ortamına yalnızca `Demo` / `Development` modunda oluşan `platform` (`PlatformSuperAdmin`) hesabı eklendi.

## **[7.0.0] - 2026-11-28**

Bu ana sürüm, `6.0.0` ile `6.9.0` arasında geliştirilen fatura, **Kargonomi** ve taşıyıcı entegrasyonları, sipariş, raporlama, yedekleme, güvenlik ve Türkçe arayüz çalışmalarını tek bir kararlı üretim paketinde birleştirir.

### Öne çıkanlar, sürüm eşitleme ve kurulum

- Fatura, sipariş, **Kargonomi** tabanlı çoklu kargo yönetimi, cari/stok detay sayfaları, kâr-zarar raporlaması, denetim izi ve yedekleme akışları tek sürümde bir araya getirildi.
- `GIBFramework.csproj`, `ClientApp/package.json`, OpenAPI/Swagger başlığı, panel marka sürüm etiketi ve sürüm kılavuzları `7.0.0` / `7.0.0.0` olarak eşitlendi.
- Temiz kurulum için `database/GIBFramework-Install-v7.0.0.sql` ve mevcut kurulumları veri kaybı olmadan yükseltmek için `database/GIBFramework-Update-v7.0.0.sql` betikleri hazırlandı.
- `CargoCarriers` (`SettingsJson`) ve `CargoShipments` (`ReceiverEmail`, `NotificationSentAt`, `ConfirmedPrice`, `ActualCost`, `CancellationReason`, `ProviderError`, `LabelMimeType`, `LabelFetchedAt`, `RemoteStatus`, gönderici adres alanları) şema eklemeleri mevcut kayıtları koruyarak tekrar çalıştırılabilir hale getirildi.
- Bağımsız Windows x64 Release yayını (`publish/httpdocs`) ve 18 otomatik doğrulama testiyle üretim paketi doğrulandı.

## **[6.9.0] - 2026-11-26**

### Panel Türkçeleştirme, güvenlik ve yedekleme

- `ClientApp/src/format.js` içine merkezi Türkçe çeviri yardımcıları (`fmtAuditAction`, `fmtAuditResult`, `fmtEntityType`, `fmtActorType`, `fmtReturnStatus`) eklendi; `Audit`, `ShipmentDetail`, `InvoiceDetail`, `DocumentsHub`, `Cargo` ve `ReturnCodeDetail` ekranlarındaki teknik işlem kodları (`USER_VIEWED`, `CARGO_SHIPMENT_CANCELLED`, `CARGO_LABEL_DOWNLOADED` vb.) ve İngilizce durum ifadeleri (`Success`, `Failure`, `Active`) anlaşılır Türkçe karşılıklarla değiştirildi.
- Kargo takip ve hareket geçmişi satırlarında konum ve açıklama ayracı `|` biçimine geçirildi; taşıyıcı API'lerinden dönen ham JSON yanıtları (`{"data":[]}` gibi) yerine açıklayıcı Türkçe durum metinleri üretilir.
- `ClientApp/src/main.jsx` içinde uygulama içi normal kopyala-yapıştır (`Ctrl+C`) kullanımını engelleyen küresel `copy` dinleyicisi kaldırıldı.
- **Kargonomi** webhook uç noktasında (`/v3/api/hooks/kargonomi/{tenantId}`) gizli anahtar doğrulaması sabit zamanlı SHA-256 karşılaştırmasına geçirildi; aynı durumun tekrar gönderilmesi durumunda mükerrer hareket kaydı oluşturulması engellendi.
- `BackupService` içinde yedek paketlerinin `manifest.json` doğrulaması, 512 MB / 20.000 dosya arşiv sınırı, dizin dışına çıkma (path traversal) engeli ve indirilen yedeklerde SHA-256 bütünlük kontrolü eklendi.

## **[6.8.0] - 2026-11-25**

### Raporlama, muhasebe ve dışa aktarım

- Fatura, sipariş, kargo ve finans raporlarındaki parasal hesaplamalar `FinancialCalculator` altında toplandı; tüm satır ve genel toplam hesaplamaları `decimal` hassasiyetiyle tek kural üzerinden yürütülür.
- `ReportsController` kâr-zarar (`finance-pnl`) sorgusunda `KargoGideri` ve `Tahsilat` satırlarının hem cari defterden hem özet tablodan çift sayılması giderildi.
- `IADE` türündeki faturalar satış, KDV, ürün, bölge ve müşteri raporlarından düşülür; yabancı para birimli faturalar kendi kur (`exchangeRate`) değeriyle TL karşılığına çevrilir.
- `İptal Edildi` ve `Taslak` durumundaki kargo gönderileri maliyet toplamından hariç tutuldu; KDV yükümlülüğü net kârdan ayrı satırda gösterilir.
- `ExportService` ve `PdfBuilder` güncellendi: Excel çıktılarında `=`, `+`, `-`, `@` ile başlayan hücreler formül çalıştırmayacak şekilde güvenli hale getirildi, başlıklara otomatik filtre eklendi ve 7 veya daha fazla sütun içeren PDF raporları otomatik yatay A4 düzenine geçirildi.

## **[6.7.0] - 2026-11-24**

### Kargo bildirimleri, detay ekranları ve gezinme

- `CargoService` içine otomatik alıcı bildirimi ve `POST /v3/api/cargo/shipments/{id}/notify` yeniden gönderim uç noktası eklendi. Kargo takip numarası veya barkod oluştuğu anda alıcıya seçilen taşıyıcının resmi takip bağlantısını içeren **Netgsm SMS** ve **SMTP e-posta** gönderilir; alıcı e-postası ve bildirim zamanı (`ReceiverEmail`, `NotificationSentAt`) veritabanında saklanır.
- **Kargonomi** fiyat onayından hemen sonra taşıyıcı web servisinin takip kodu ve PDF etiketi birkaç saniye gecikmeyle üretmesi durumunda `ConfirmShippingPriceAsync` kısa bekleme ile tekrar sorgulama yapar; takip kodu sonradan `sync`, `label` veya webhook ile geldiğinde de bildirim otomatik tetiklenir.
- Gönderi detay ekranında SMS/e-posta ayarları kapalıysa veya alıcı iletişim bilgisi eksikse hareket geçmişine açık Türkçe bilgi düşülür ve üst çubuktaki **SMS / E-posta Gönder** düğmesiyle istendiğinde yeniden gönderim yapılabilir.
- Üst menüdeki **Kargo** bölümü (`Layout.jsx`) **Gönderi Yönetimi**, **Etiket ve Barkod**, **İade Yönetimi** ve **Yapılandırma** başlıklarıyla 4 sütunlu menüye taşındı.
- Bağımsız **Gönderi Detayı** (`/cargo/shipments/:id`, `/shipping/shipments/:id`), **İade Kodu Detayı** (`/cargo/returns/:id`), **Cari Detayı** (`/customers/:id`) ve **Ürün Detayı** (`/products/:id`) sayfaları eklendi. `DocumentsHub` işlem geçmişindeki `/v3/api/audit` 404 hatası `/v3/api/audit/events?take=150` olarak düzeltildi.

## **[6.6.0] - 2026-11-23**

### Kargonomi fiyat onayı, resmi PDF etiket ve koli yönetimi

- **Kargonomi** fiyat onayı (`POST /confirm-shipping-price`, `multipart/form-data`) sonrasında `GET /shipments/{id}` ile gerçek takip numarası, barkod ve onaylı tutar okunur; `GET /shipments/{id}/barcode?format=pdf` yanıtındaki ham PDF veya Base64 zarfı (`{ "data": "<base64>" }`) `%PDF-` başlığı doğrulanarak kaydedilir. Yerel sahte barkodlu PDF üretimi kaldırıldı.
- Kargo gönderi oluşturma ekranına çoklu **Koli / Paket** satır tablosu (`Packages`), paket içeriği alanı ve en × boy × yükseklik / 3000 hesabını yapan **Desi Hesaplayıcı** penceresi eklendi; alıcı il ve ilçe seçimleri sistem veritabanındaki TKGM kayıtlarından açılır liste olarak çekilir.
- Aktif taşıyıcı listesi 10 resmi firma ile sadeleştirildi: **Kargonomi**, **Navlungo**, **Aras Kargo**, **DHL eCommerce / MNG Kargo**, **Yurtiçi Kargo**, **UPS Kargo**, **Kolay Gelsin**, **PTT Kargo (PttAVM)**, **Sürat Kargo** ve **hepsiJET**. Kullanılmayan 14 taşıyıcı (`CargoCatalog` ve `CargoCarriers`) aktif listeden çıkarılırken geçmiş `CargoShipments` ve `CargoReturnCodes` kayıtları korundu; **Kargonomi** ve **Navlungo** adlarındaki `(Çoklu Kargo)` eki kaldırıldı.
- Her kargo firması için kendine özel API ayar ekranı (`CarrierEditorModal`), **KDV dahil / hariç** fiyat seçeneği (`SettingsJson`) ve `POST /v3/api/cargo/carriers/{code}/resources` üzerinden depo/şube sorgulama eklendi. **Kargonomi** hesaplarında `/warehouses` uç noktası kapalı olsa bile önce `/user/credit` ile bağlantı ve bakiye doğrulanır, Depo ID alanı isteğe bağlı olarak manuel girilebilir.

## **[6.5.0] - 2026-11-22**

### Kargonomi canlı API entegrasyonu

- `KargonomiClient` resmi **Kargonomi** REST v1 sözleşmesine göre yeniden yazıldı; Bearer token başındaki mükerrer `Bearer ` öneki temizlenir ve `GET /user/credit` yanıtındaki `data.credit` bakiye alanı doğru okunur.
- `GET /states` ve `GET /cities/{stateId}` uç noktalarıyla canlı il/ilçe eşleştirmesi ve 6 saatlik bellek içi önbellek eklendi (`buyer_state_id`, `buyer_city_id`, `sender_state_id`, `sender_city_id` veya `warehouse_id`).
- Fiyat karşılaştırmasında aynı gönderi için `POST /shipments` ve `PUT /shipments/{id}` taslak yeniden kullanımı eklendi; `GET /shipment-price-comparison/{id}` yanıtındaki gerçek teklifler KDV ayarlarına göre ayrıştırılır, hizmet dışı bölgeler `0 TL` yerine açık neden metniyle gösterilir.
- Gönderici kimlik ve vergi dairesi alanları **Kargonomi** doğrulama kurallarına uyarlandı: yalnızca geçerli 11 haneli TCKN gönderilir ve vergi dairesi adı 20 karakter sınırına kısaltılarak HTTP 422 doğrulama hataları önlendi.

## **[6.4.0] - 2026-11-21**

### Sipariş ve ön muhasebe uyumu

- `OrderService` içinde siparişten fatura oluştururken kargo satırının `VatIncluded = true` olarak aktarılması sağlandı; sipariş toplamı ile oluşan fatura toplamı arasındaki %20 KDV farkı giderildi.
- Onaylanan kargo gönderileri için `CustomerLedgerEntries` tablosuna `KargoGideri` kaydı işlenir; gönderi iptal edildiğinde (`CancelShipmentAsync`) ilgili tutar `KargoIptal` ters kaydıyla kapatılır ve bağlı siparişin kargo ilişkisi temizlenir.
- Taşıyıcı firmaların cari kartlarla eşleştirilmesi (`SyncCarriersToCustomersAsync`) yalnızca aktif 10 taşıyıcı üzerinden çalışacak şekilde güncellendi.

## **[6.3.0] - 2026-11-20**

### Fatura modülü iyileştirmeleri

- Üst menüdeki **Giden Faturalar** bağlantısı `outgoingOnly=true` sorgusuna geçirildi; `InvoicesController` içinde eski `status=Transmitted` istekleri geriye dönük uyumlu olarak `Sent`, `Acknowledged`, `Delivered` ve `Accepted` durumlarına eşlenerek HTTP 400 hatası giderildi.
- Taslak durumundaki faturalar için `PUT /v3/api/invoices/{id}` uç noktası ve `/invoices/:id/edit` düzenleme ekranı eklendi; `Draft` dışındaki belgelerde düzenleme `INVOICE_EDIT_LOCKED` (HTTP 409) ile engellenir.
- `TaxEngine` ve fatura formuna satır bazında **KDV dahil** (`VatIncluded`) birim fiyat desteği eklendi; matrah ve KDV ayrıştırması `decimal` hassasiyetiyle yapılır.
- `LocationPicker` bileşenine 81 il yerleşik yedek listesi eklendi; adres eşitlemesi kapalı olan ortamlarda il seçiminin kilitlenmesi giderildi.
- Fatura oluşturma ve düzenleme ekranına fatura tipi (`SATIS`, `IADE`, `TEVKIFAT`, `ISTISNA`, `OZELMATRAH`, `IHRACKAYITLI`) seçimi, fatura detayına PDF önizleme, XML önizleme/kopyalama, doğrudan yazdırma ve denetim geçmişi kartı, fatura listesine de `GET /v3/api/invoices/export?format=xlsx|pdf` dışa aktarımı eklendi.

## **[6.2.0] - 2026-11-18**

### REST API ve Mimarisi

- Tüm REST API uç noktaları, React paneli (`GIBFramework/ClientApp`), Swagger/OpenAPI tanımları, ara yazılımlar ve entegrasyon modülleri **`/v3/api/`** ön ekine taşındı; eski `/api/v1/` rotaları tamamen kaldırıldı.
- Gelen webhook adresi `POST /v3/api/hooks/{entegrasyonId}` olarak güncellendi; hız sınırı, ham gövde (`RawBodyAttribute`), kurulum sihirbazı ve IP erişimi yanıtları yeni yol ile hizalandı.

### Yeni WooCommerce Eklentisi ve Modül Eşitliği (2.3.3)

- **WordPress / WooCommerce eklentisi (`module/woocommerce/gibframework`, v2.3.3):** WordPress 6.0+, WooCommerce 7.0+ (HPOS `custom_order_tables` ve klasik `wp_posts` uyumlu) ve PHP 7.4–8.4+ desteğiyle eklendi.
  - Ödenen siparişleri (`woocommerce_payment_complete`, `processing`, `completed`) kuyruğa alır, **Ödeme anında hemen gönder** açıksa imzalı gönderir; hata durumunda `gibframework_5min` WP-Cron göreviyle artan bekleme (`5 dk → 6 sa`) uygular ve MySQL `GET_LOCK` ile eşzamanlı çalışmayı önler.
  - HPOS `wc_orders_meta`, klasik `wp_postmeta`, `wp_usermeta` ve WooCommerce Checkout alanlarından **TCKN**, **VKN** ve **Vergi Dairesi** alanlarını canlı keşfeder (`Hezarfen` ve yaygın TR alan adları dahil), `TR01..TR81` il/ilçe çözümlemesi, kısmi iade kesintisi, negatif ücret indirimi ve döviz → TL (`tryRates`) çevrimi uygular.
  - `?gibframework_callback=1` ve `/wp-json/gibframework/v1/callback` uç noktalarından imzalı durum/belge no bildirimlerini alır; **Hesabım › Siparişler**, **Sipariş Detayı / Teşekkür** (yetki ve `order_key` korumalı) ve WP Admin Sipariş kutusunda **Resmi Fatura** düğmesiyle **8 haneli erişim kodunu** gösterir.
- **WHMCS, WISECP ve WooCommerce 1-1 özellik eşitliği:** Üç eklenti de ortak fildişi yönetici arayüzüyle birleştirildi; ayrı canlı TCKN/VKN/Vergi Dairesi seçim listeleri, **Ödeme Yöntemlerini Yoksay** ve **Kabul Edilen Ödeme Yöntemleri** çoklu çip filtreleri, **e-Fatura Senaryosu** (`TEMELFATURA`, `TICARIFATURA`, `EARSIVFATURA`), **Faturaları Resmileştir** (`formalize`) ve kural tabanlı **Etiketleme Kuralları** (`country`, `language`, `currency`, `payment_method`) eklendi.

### Entegrasyonlar ve Akışı

- **Otomatik resmileştirme, senaryo ve etiketleme:** `InboundOrder` ve `InvoiceContent` modelleri `scenario`, `formalize` ve `tags` alanlarıyla genişletildi; etiketler fatura `ContentJson` içinde kalıcı olarak saklanır. `formalize: true` ile gelen siparişler `:resmilestirme` bağlamı ve `TenantOwner` yetkisiyle `ApproveAsync → SignAsync` hattından otomatik geçer; sağlayıcı erişilemediğinde oluşan `ProviderUnavailableException` faturayı düşürmeden uyarı olarak kaydedilir.
- **WooCommerce hibrit webhook desteği:** Paneldeki **WooCommerce** entegrasyonu hem eklentisiz `X-WC-Webhook-Signature` webhooklarını hem yeni WordPress eklentisinin `X-GibFramework-Signature` imzalı `/v3/api/hooks/{id}` yüklerini (`ping` dahil) kabul eder.
- **Giden bildirim yalıtımı ve not koruması:** WooCommerce REST API anahtarları (`ConsumerKey` / `ConsumerSecret`) girilmediyse gereksiz başarısız `woocommerce.order_note` teslimat kaydı oluşturulması engellendi (`ConsumerKey`/`Secret` giriliyse `woo-` öneki temizlenerek not gönderilir). Aynı firmadaki başka mağaza/hosting kanallarından gelen fatura bildirimlerinin WooCommerce callback adresine yönlendirilmesi engellendi.
- **Pazaryeri ve Shopify uyumu:** Shopify `financial_status` eşleştirmesinde büyük/küçük harf duyarlılığı giderildi (`OrdinalIgnoreCase`); Trendyol, Hepsiburada ve n11 istemcileri güncel API sözleşmeleriyle (`HTTPS` ve `.pdf` uzantılı kalıcı fatura bağlantısı dahil) gözden geçirildi.

## **[6.1.0] - 2026-11-15**

### Güvenlik ve HTTP

- Panel oturumu `HttpOnly`, `Secure` ve `SameSite=Strict` çereze taşındı. Panel isteği çerezli oturum için özel bir başlık gönderir. Dış API istemcileri Bearer ve API anahtarıyla çalışmaya devam eder.
- Geliştirme token’ı üreten DevAuth rotası Release derlemesinden çıkarıldı. Kilitli hesap yanıtında yeniden deneme saati kaldırıldı.
- Parola sıfırlama talepleri SQL kuyruğuna yazılır. Kullanıcı sorgusu, talebin işlenmesi ve yönetici bildirimi arka planda yürütülür.
- GİB’den alınan HTML belgeleri yalıtılmış önizlemede açılır. Panelin içerik güvenliği ilkesi, belge önizlemesinden ayrı uygulanır.
- Webhook gövdesi okunmadan önce entegrasyon ve imza başlığı kontrol edilir. Gövde boyutu ve eşzamanlı işlem sayısı sınırlandırıldı. WooCommerce etkinleştirme isteği için küçük boyutlu ping desteği korundu.
- GİB istemcisi tanımlı üretim ve test HTTPS adresleriyle sınırlandırıldı. İlgili dış servis istemcilerinde yanıt boyutu, zaman aşımı ve yönlendirme kontrolleri sıkılaştırıldı.
- Panel istekleri zaman aşımı ve iptali destekler. Geçici bağlantı veya sunucu hatalarında GET istekleri sınırlı sayıda yeniden denenir. Güncelleme ve silme işlemleri PUT, PATCH ve DELETE rotalarını kullanır.
- Firma logosu uç noktası oturum ve ilgili firma yetkisi gerektirir. Açık fatura bağlantıları doğrulamadan önce URL güvenli belirteç biçimi açısından kontrol edilir.
- WHMCS bağlantı testi, panelin IP kontrolünde kullandığı adresi, ret nedenini ve istek kimliğini gösterir.
- Güvenilen ters vekil zincirinin uzunluğu ve doğrudan Cloudflare bağlantısında istemci IP başlığı yapılandırılabilir.

### Faturalar ve mobil kullanım

- Fatura listesi sayfa başına en fazla 500 kayıt döndürür. Dar ekranlarda belge numarası, alıcı, tutar ve durum bilgileri satır içinde dikey gösterilir.
- Fatura filtreleri, gösterge kartları, grafik, fatura kalemleri ve alıcı arama listesi dar ekranlara uyarlandı.
- Geçerli VKN ve TCKN için otomatik alıcı sorgusu çalışır. Kimlik numarası değiştiğinde sürmekte olan sorgu iptal edilir ve geciken yanıtın formu güncellemesi engellenir.
- Hesap durumuna göre yönlendirme etkinse ve tarih için uygulanabilir kural bulunamazsa belge türü tarafların e-Fatura kayıt durumundan belirlenebilir. Kullanılan karar uyarı ve denetim iziyle kaydedilir.

### Entegrasyonlar

- Sipariş bağlantısı ve fatura taslağı aynı veritabanı işleminde yazılır. Böylece ilk durum bildirimi, ilgili entegrasyon bağlantısı oluştuktan sonra işlenir. Aynı sipariş tekrar gönderildiğinde mevcut fatura döndürülür.
- Kaynak toplamını ileten entegrasyonlarda bu tutar hesaplanan fatura toplamıyla karşılaştırılır. Tutar uyuşmazlığında aktarım hata olarak kaydedilir.
- **WHMCS 2.3.1**: Durum bildirimleri ilgili WHMCS entegrasyonuna gider. Bildirim sıra numarası sayesinde geciken veya tekrarlanan bildirimler güncel durumun üzerine yazamaz.
- **WISECP**: Güncel PHP webhook ödenen faturayı imzalı HTTPS isteğiyle gönderir. Başarı için panelin geçerli fatura kimliği döndürmesi gerekir.
- **WooCommerce ve Shopify**: Kaynak toplamı sağlandığında fatura tutarıyla karşılaştırılır. Shopify’da ödeme durumu, yapılandırılmış mağaza alan adı, ürün indirimleri ve indirimli kargo bedeli işlenir.
- **Trendyol**: Sipariş V2’nin indirimli birim fiyatından indirimin ikinci kez düşülmesi düzeltildi. Sağlayıcının paket toplamı varsa fatura toplamıyla karşılaştırılır.
- **Hepsiburada ve n11**: Sipariş eşitleme ile PDF bağlantısı gönderme sözleşmeleri doğrulandı. n11 fatura bağlantısı gönderiminde HTTP durum kodu ve SOAP işlem sonucu birlikte değerlendirilir.
- **Dış bildirimler**: Bildirim adresi tanımlandığında imza anahtarı oluşturulur. Anahtarsız teslimatlar hata olarak kaydedilir. Uygun teslimatlar panelden yeniden denenebilir.

### Kurulum ve doğrulama

- SQL şema 7 parola sıfırlama talep kuyruğunu ekler. Şema 6 kurulumları, uygulama dosyaları güncellenmeden önce [08-Upgrade-Schema.sql](database/08-Upgrade-Schema.sql) betiğini çalıştırmalıdır.
- IIS/Plesk paketi bağımsız Windows x64 Release yayını, SQL kurulum betikleri ve WHMCS 2.3.1 eklentisini içerir. Kurulum adımları [install.md](install.md) dosyasındadır.
- Release yayını geçici SQL Server veritabanıyla çalıştırıldı. Sağlık ve hazırlık denetimleri, panel, yalıtılmış önizleme ve 320, 375, 768, 1280 px ekran genişlikleri doğrulandı.
- Entegrasyon aktarımı, fatura tutarı, yinelenen istekler ve bildirimler yerel testlerle doğrulandı. Pazaryeri uç noktaları örnek sağlayıcı yanıtlarıyla sınandı.

## **[6.0.0] - 2026-11-14**

Bu ana sürüm, fatura kesen kullanıcıların günlük çalışma ekranlarını ve uygulamanın yönetim tarafını birlikte güncelliyor. Üst menü ve belge ayrıntısı yeniden düzenlendi. Fatura önizlemesiyle PDF çıktısı daha ayrıntılı hale geldi. Firma yöneticileri kendi IP kurallarını ayarlayabiliyor ve onay bekleyen kendi faturalarını sonuçlandırabiliyor. GİB taslak mutabakatı, belge arşivi ve pazaryeri siparişlerinde operatörün takip edebileceği daha ayrıntılı durumlar bulunuyor.

### Panel tasarımı ve gezinme

- Masaüstü üst çubuğunda marka, ana menü ve işlem alanı yeniden hizalandı. **Panel**, **Faturalar**, **Kayıtlar**, **GİB**, **Mevzuat** ve **Ayarlar** marka alanına yaklaştırıldı. Arama, test kullanıcı işlemi ve hesap menüsü sağda kendi alanında kalıyor. Dar ekranlarda menü tek düğmeyle açılıyor.
- Üst çubuktan girilen arama, sorguyu **Faturalar** listesine taşıyor. Liste üzerinden belge türü, durum ve tarih aralığı daraltılabiliyor.
- **Genel bakış** ekranındaki aylık belge sayısı, ciro, onay bekleyenler ve gönderilen faturalar aynı özet alanında izlenebiliyor. Fatura hacmi para birimine göre inceleniyor. **Aksiyon merkezi** kullanıcının yetkisine göre onay, imza, gönderim ve taslak işlerini gösteriyor.
- Ayarlar merkezinde firma, iletişim, ekip, entegrasyon, veri, güvenlik, kişisel görünüm ve sistem sayfaları kendi başlıkları altında düzenlendi. **IP Erişimi**, **Güvenlik politikası** üzerinden de ulaşılabilen ayrı bir ayar sayfası oldu.
- Fatura ayrıntısında belge numarası, e-belge türü, alıcı, durum ve ödenecek tutar üst bölümde yer alıyor. **İş akışı** altında onay, imza ve gönderim işlemleri bulunuyor. **Belge ve doğrulama** alanından önizleme, PDF, UBL, karekod ve kanıt doğrulama işlemlerine erişiliyor. İşlemler belge durumuna ve yetkiye göre gösteriliyor.
- Arayüz açık, koyu ve sistem temalarıyla kullanılabiliyor. **Görünüm** ayarlarında vurgu rengi, tablo yoğunluğu ve sayfa genişliği seçilebiliyor.
- Masaüstünde hesap menüsü tema, güvenlik ve oturum işlemlerini bir araya getiriyor. Platform yöneticisi firma seçicisini kullanarak ilgili firmanın çalışma alanına geçebiliyor.
- Ana menü açılır listeleri dışarı tıklayınca veya klavyede **Esc** tuşuna basılınca kapanıyor. Dar ekranda menü kapatıldığında odak açma düğmesine dönüyor.
- Giriş ekranındaki fotoğraflı arka plan korunurken ana panelin marka, gezinme ve içerik bölgeleri farklı ekran genişliklerinde test edildi. 1366 px kontrolde menü ile arama kutusu birbirine taşmadı.

### Fatura paneli, PDF ve paylaşım

- Geçerli bir VKN girildiğinde cari kayıt sorgusu otomatik başlar. Cari kaydı e-Fatura mükellefi olarak işaretlenmiş alıcı için e-Fatura seçilir ve kullanıcıya bildirilir. Taslak kaydı, devam eden VKN sorgusunun sonucunu bekler. Nihai tüketici ve e-Arşiv akışları desteklenir.
- Firma profilinden web sitesi, faks, ticaret sicil ve MERSİS numarası düzenlenebilir. Fatura satırına ürün kodu girilebilir veya ürün kartından alınabilir. Ürün kodu UBL-TR içinde satıcı ürün kimliği olarak yazılır. Firma bilgileri fatura kaydına kopyalanır.
- A4 PDF ve panel önizlemesinde satıcı ve alıcı blokları, belge künyesi, ürün kodu, KDV oranı ve tutarı, KDV matrahı, tutarın yazıyla karşılığı, banka hesapları ve internet satışları için iade alanı gösterilir. PDF metin eşlemesi Türkçe karakter arama ve çıkarımını iyileştirir.
- A4 çıktıda satıcı ve alıcı bilgileri sol tarafta, belge türü ortada, karekod ve belge künyesi sağda konumlanır. Kalemler çizgili tabloda gösterilir. Tutar özeti, notlar, banka ve iade alanları tablonun altında yer alır.
- İnternet satışı için fatura referansı, mağaza adı, satış adresi, ödeme şekli, ödeme aracısı ve gönderim bilgileri fatura formunda girilebilir. Seçilen firma hesapları banka adı, şube, IBAN ve para birimi sütunlarıyla belgeye alınır.
- Firmanın tanımladığı not şablonları ve banka hesaplarından otomatik eklenecek olanlar taslak açılırken seçilir. Faturayı hazırlayan kişi seçimleri belge bazında değiştirebilir ve serbest metin ekleyebilir.
- Kayıtlı bir ürün seçildiğinde ürün kodu, ad, açıklama, birim, fiyat ve vergi bilgileri fatura satırına gelir. Ürün kodu formda ayrıca düzenlenebilir ve belge ayrıntısında ayrı sütunda görülür.
- PDF künyesinde senaryo, fatura tipi, belge numarası ve düzenleme saati ayrı alanlardadır. Taslak çıktısında taslak numarası ve düzenlenme durumunu belirten ibare kullanılır. Çok kalemli belgelerde kalem tablosu yeni sayfada başlıkla devam eder.
- Türk lirası tutarlar yazıyla gösterilir. Banka hesabı satırları belge notlarından tabloya alınır. İnternet üzerinden satışa ait e-Arşiv satış belgelerinde ad, soyad, ürün, miktar, fiyat, tutar, adres ve imza alanları olan iade tablosu bulunur.
- **Faturayı görüntüle** belgeyi panelde açar. Doğrulanmış bir GİB HTML belgesi arşivde varsa bütünlüğü kontrol edilerek kısıtlı bir önizleme içinde gösterilir.
- **URL Kopyala** fatura detayında kullanılabilir. Dış paylaşıma uygun belgelerde tam belge yetkisi olan kullanıcı, o faturanın süreli PDF bağlantısını kopyalar. Diğer belgelerde bağlantı oturum açmayı ve fatura okuma yetkisini gerektirir. Dış bağlantı istekleri belge durumu ve imzalı XML kanıtı üzerinden yeniden doğrulanır.
- Panelin oluşturduğu müşteri paylaşım bağlantısının varsayılan ömrü 400 gündür. Kopyalama izni olmadığında bağlantı seçilebilir bir alan içinde gösterilir. İç bağlantı üzerinden gelen kullanıcı girişten sonra ilgili fatura sayfasına yönlendirilir.
- Tam belge yetkisiyle bağlantı kopyalama ve **Müşteriye gönder** farklı işlemlerdir. E-posta veya SMS gönderimini başlatmak için fatura oluşturma ya da iletim yetkisi aranır.

### Onay, kullanıcılar ve IP erişimi

- Platform yöneticisi seçtiği firmada onay bekleyen faturaları onaylayabilir. Genel Müdür kendi oluşturduğu faturayı da onaylayabilir. `Workflow:RequireMakerChecker` açıkken istisna rolleri `Workflow:SelfApprovalRoles` ile belirlenir. Onay kuyruğu ile onay uç noktası aynı kuralı kullanır.
- Kullanıcı kaldırma işlemi hesabı pasifleştirir, oturumları geçersiz kılar ve `USER_REMOVED` olayı oluşturur. Hesap geçmişi ve belge ilişkileri korunur.
- **Ayarlar → Güvenlik → IP Erişimi** sayfasında izin ve engel kuralları satır bazında eklenebilir ve kaldırılabilir. IP adresi ve CIDR desteklenir. Genel Müdür kendi firmasının giriş ve kimlik doğrulamalı API kurallarını yönetir. Platform yöneticisi bütün siteyi ve dış belge bağlantılarını kapsayan kuralları yönetir. Yetkisiz site ziyaretleri HTTP 403 yanıtı alır.
- IP Erişimi sayfası mevcut istemci IP'sini, denetimin etkinlik durumunu ve her adresin izin ya da engel durumunu gösterir. Engel kuralları önceliklidir. İzin listesi doluysa erişim listedeki adreslerle sınırlanır. Kullanıcının kendi bağlantısını engelleyecek kayıt reddedilir.
- Site genelindeki IP kuralına takılan tarayıcı isteği resimli 403 sayfası alır. Firma kuralına takılan giriş ve kimlik doğrulamalı API çağrılarında firma erişim hatası gösterilir. Firma kuralları başka firmaların erişimini değiştirmez.
- **Kullanıcılar** sayfasında yetkili kişinin yönetebildiği hesaplarda **Sil** işlemi görünür. Kaldırılan hesabın güvenlik damgası yenilenir ve daha önce aldığı JWT ile işlem yapması engellenir.
- Giriş formu, oturum açılana kadar duyurular tarafından engellenmez. Oturum gerektiren bir fatura veya ayar bağlantısı üzerinden giriş tamamlandığında ilgili sayfaya dönülür. Demo firma hesapları üretimde giriş ve JWT doğrulamasında engellenir.

### Denetim izi ve belge bütünlüğü

- Denetim izi kullanıcı kodu, işlem anındaki rol, işlem kodu, kayıt kimliği, tarih aralığı ve sonuçla süzülebilir. Kayıt ayrıntısında IP ve iz kimliği görülebilir.
- Kimlik doğrulamalı API istekleri, denetim ekranına erişim, IP kuralı değişiklikleri ve dış belge erişimleri izlenir. Fatura onay olayında işlemin kişinin kendi faturası için yapılıp yapılmadığı kaydedilir.
- Denetim ekranında bir kaydın ayrıntısından işlem verileri, kayıt kimliği, IP adresi ve iz kimliği incelenebilir. Liste geçmişe doğru sayfalanır. **Hash zincirini doğrula** işlemi kayıtların birbirine bağlı özetlerini denetler.
- Fatura onayı, PDF indirme, belge önizleme ve bağlantı oluşturma ayrı işlem kodlarıyla izlenebilir. Denetim araması, örneğin belirli bir yöneticinin yalnızca başarılı onaylarını tarih aralığı içinde bulmak için birden fazla filtreyi birlikte kullanabilir.
- Kanıt kasası dosya okunurken manifestonun belge ve firma kimliğini, dosya boyutunu ve SHA-256 özetini kontrol eder. Belge ayrıntısındaki **Kanıt doğrula** işlemi manifestoların birbirine bağlı zincirini de denetler.
- Fatura listeleme ve sayfalama, ayrıntı görünümündeki kişisel verileri maskeleme yaklaşımıyla uyumlu hale getirildi. PDF, UBL ve karekod uç noktaları tam belge yetkisiyle korunur.

### GİB Portal ve üretim hazırlığı

- Portal taslağı oluşturma yanıtındaki ETTN saklanır. Mutabakatta ETTN, alıcı ve tarih dikkate alınır. Önceki gönderim belirsizse yeniden kontrol aynı taslağı arar.
- Portal listesinde kullanılan ETTN, alıcı kimliği ve belge tarihi alanlarının alternatif adları da okunur. Tarih, desteklenen biçimlerden birine uyduğunda belge günüyle karşılaştırılır. Birden fazla aday varsa operatöre bir eşleşme uyarısı gösterilir.
- Daha önce gönderilmiş taslak için **Taslağı tekrar kontrol et** adımı sunulur. Aynı GİB hesabı ve ortamı kullanılır. Belge hâlâ doğrulanamıyorsa **Portal belgeleri** ekranına geçilebilir.
- Portal ZIP indirmesi akış üzerinden 32 MiB ile sınırlanır. Arşivden okunan XML ve HTML dosyalarının her biri için 20 MiB sınırı uygulanır. Arşiv indirilemezse GİB onay bilgisi korunur ve imzalı kanıtın alınması mutabakat aşamasında kalır.
- Üretim hazırlığı yürürlükteki onaylı e-Fatura ve e-Arşiv yönlendirme kurallarını, GİB portal izinlerini, sertifika güvenini ve UBL doğrulama paketini denetler. Bir koşul eksikse `/health/ready` HTTP 503 döner ve sistem sayfası nedenini gösterir.
- **Sistem durumu** ekranındaki hazırlık sonucu SQL erişimi, veritabanı başlangıcı ve canlı e-belge koşullarının nerede takıldığını gösterir. Operatör kontrolü uygulamanın HTTP isteklerine yanıt verip vermediğini gösteren `/health` ucundan ayrıdır.

### Entegrasyonlar ve performans

- Trendyol fatura bağlantısı gönderiminde `409` yalnızca ilgili paket üzerindeki URL aynıysa başarılı sayılır.
- Trendyol gönderimi çakıştığında sipariş paketi sağlayıcıdan yeniden sorgulanır. Paket ya da URL eşleşmezse sonuç başarısız olarak kaydedilir ve teslimat geçmişinde incelenebilir.
- Pazaryeri siparişlerinde `Retry-After` bekleme zamanı saklanır. Başarısız siparişler şifreli aktarım verisiyle tekrar denenebilir. Uzun harici kimlikler kısaltılmadan önce tam kimlikten anahtar türetilir. Mikro ihracat manuel incelemede kalır.
- Sağlayıcı yanıtları sınırlı okunur. Teslimat ekranı ham istek ve yanıt gövdeleri yerine durum, HTTP kodu, deneme sayısı ve ilgili kayıt bilgilerini gösterir. Aktarım yüklerinin korunması için Data Protection anahtarları kullanılır.
- **Entegrasyonlar → Kayıtlar** ekranındaki yeniden işleme düğmesi, mevcut sipariş kaydı üzerinden çalışır. Sonraki deneme zamanı kayıtta görülebilir. Mikro ihracat kayıtları inceleme durumunda kalır.
- WHMCS modülü ödenmiş faturaların satır ve müşteri bilgilerini mevcut aktarım kuyruğu üzerinden işler. Müşteri belgesinde kaynak etiketi yerine fatura referansı kullanılır.
- Entegrasyon, geliştirici dokümanı ve mesajlaşma ekranlarının JavaScript paketleri ilk panel yüküne eklenmek yerine sayfa açıldığında indirilir. Üretim varlıkları sıkıştırılır ve dosya adına bağlı önbellekle sunulur. Giriş ekranının arka plan görseli yaklaşık 2,46 MB'tan 228 KB'a indirildi.
- Uygulama kökü ve `/app/` aynı paneli sunar. Panelin giriş HTML'i yeniden istenir. Adı içeriğe göre üretilen JS ve CSS dosyaları uzun süre önbellekte tutulabilir.

### Kurulum ve yükseltme

- Uygulama sürümü 6.0.0, REST yolu `/api/v1`, SQL şema sürümü 5'tir. Şema 5 zaten kuruluysa şema değişikliği gerekmez. Şema 4 için `06_Sema5.sql` kullanılır.
- Temiz Windows/SQL Server kurulumu ve Plesk için ayrı birleşik SQL betikleri bulunur. Bunlar `Build-Kurulum.ps1` ile üretilebilir ve karşılaştırılabilir.
- SQL bağlantı bilgileri, JWT imza anahtarı ve ilk yönetici parolası yerel kullanıcı sırlarından veya sunucu ortamından sağlanır. Kurulum ve manuel yayın komutları [install.md](install.md) dosyasındadır.
- Sürüm geçişinde SQL yedeğiyle birlikte kanıt kasası, Data Protection anahtarları ve `App_Data` içindeki IP erişim kuralları korunur. Anahtarlar mevcut fatura bağlantıları ve şifreli aktarım yüklerinin okunması için gereklidir.
- Temiz kaynakta Release derlemesi, yerel ve Plesk SQL kurulumları, şema 4 → 5 yükseltmesi ve 41 oturumlu panel rotası kontrol edildi. Canlı GİB imza, WHMCS ve pazaryeri kabul testleri ilgili üretim ortamlarında yapılır.

#### Yükseltme sonrası ilk kontroller

1. `/health/ready` sonucunu ve **Ayarlar → Sistem durumu** ekranını kontrol edin. Üretimde yürürlükteki onaylı kurallar ve UBL doğrulama paketi gerekir.
2. Platform yöneticisi ve firma yöneticisi oturumlarıyla **IP Erişimi** sayfasındaki kapsamı ve eski kuralların korunduğunu doğrulayın.
3. Firma yetkili bir hesabıyla onay kuyruğunu açın. Örnek bir faturada önizlemeyi, PDF çıktısını, belgeye uygun **URL Kopyala** davranışını ve denetim kayıtlarını kontrol edin.
4. Üretime bağlı entegrasyonlarda bekleyen siparişleri ve giden teslimatları gözden geçirin. GİB ve müşteri teslimatının kabulünü ilgili ortamlarda tamamlayın.

## [5.5.1] - 2026-11-13

### Derleme ve yayın

- ASP.NET Core 10 LTS, SDK 10.0.404 ve Node.js 24 ile bağımsız Windows x64 yayın. JWT ve PKCS paketleri güncellendi. Panel React 19.3.1, Vite 8.3.8 ve React eklentisi 6.3.0 kullanır. QR üretimi QRCoder 1.8.1'e taşındı.
- Npm kurulumu paket manifesti veya kilit dosyası değiştiğinde ve gerekli modüller eksildiğinde yenilenir. IIS ortamı dağıtımdan alınır. Ortama özel JSON dosyaları yayın çıktısına kopyalanmaz.
- `/health` canlılık, `/health/ready` SQL şeması ve üretim yetenekleri için hazırlık sunar. Sistem ekranı hazırlık nedenini ve süreyi gösterir. OpenAPI sürümü `/api/v1` olarak sürer.

### Kimlik ve firma sınırları

- Hesap, kullanıcı yönetimi, fatura onayı, yerel imza ve GİB portal işlemleri Bearer oturumu gerektirir. Swagger işlem bazında geçerli kimlik şemalarını gösterir. API anahtarı doğrulaması etkin firmayı ve güncel azami anahtar ömrünü denetler.
- Yerel JWT oturumları kullanıcı ve güvenlik damgasıyla doğrulanır. Geliştirme tokenı açık yapılandırma gerektirir. Kullanıcı `rowversion` denetimi eşzamanlı TOTP kullanımını ve hesap güncellemelerinin birbirini ezmesini önler.
- Platform yöneticisi rolü firmasız ve tek başına atanır. Firma bağlamı etkin firmayla doğrulanır. Kullanıcı listesinde platform geneli ve firma filtresi sunulur. Yönlendirilmiş HTTP başlıkları tanımlı proxy adreslerinden kabul edilir.

### Fatura ve GİB

- Dış bağlantı oluşturma ve müşteriye gönderim için fatura oluşturma veya iletim yetkisi gerekir. Dış HTML, PDF ve XML erişiminde düzenleme durumu ve imzalı XML kanıtı yeniden denetlenir. Eski portal bağlantıları da yeni kanıt koşullarına tabidir.
- Portal taslak ve imza istekleri için kalıcı işlem işaretleri ve firma bazında SQL kilitleri eklendi. SMS isteği oturum, kullanıcı, firma, ortam ve ETTN ile ilişkilendirilir. GİB onayından sonra imzalı XML, sertifika zinciri, belge kimliği ve tutar doğrulanır. Eksik veya uyuşmayan kanıt mutabakat bekler.
- Kanıt kasası belge bazında kilit, geçici dizine yazma ve atomik taşıma kullanır. Yerel imza kesildiğinde aynı belge üzerinden işlem toparlanabilir. Gelen belge hakkında eşzamanlı kararlar arasından tek karar kaydedilir.
- UBL XSD ve şematron özetleri yapılandırmada sabitlenebilir. Resmî UBL-TR imza şemasının iç DTD'si özeti doğrulanan yerel paketten yüklenir.

### SQL, kuyruk ve entegrasyonlar

- Şema 5, firma satır güvenliğini 17 tabloya genişletir. Yükseltme eksik politikayı işlem içinde kurar. Temiz kurulum tekrar çalıştırıldığında etkin politikayı korur. Birleşik SQL dosyaları numaralı kaynaklardan üretilir.
- Olay, mesaj ve webhook kuyruğunda atomik sahiplenme, kira kimliği ve eski işçinin sonucu ezmesini engelleyen koşullar kullanılır. Olayın ürettiği alt kayıtlar benzersiz anahtarla korunur. Belirsiz teslimatlar incelemeye düşer. Olay ve giden webhook işçileri için filtreli indeksler eklendi.
- Doğrulanmamış gelen webhook gövdesi teslimat günlüğüne alınmaz. WooCommerce ping'i sipariş ilerlemesini değiştirmez. Firma webhook ve SMTP hedefleri izin listesi ve bağlantı anındaki adres denetiminden geçer. SMTP kimlik doğrulaması TLS gerektirir. DATA kabulünden sonraki QUIT zaman aşımı kabul sonucunu bozmaz.
- Netgsm bakiyesi JSON ve XML yanıtlarını işler. Giden webhook ve SMS denemelerinde `Retry-After` dikkate alınır. Trendyol yoğun zaman pencereleri bölünür. Sipariş ilerlemesi bütün sayfalar işlendiğinde kaydedilir. Mikro ihracat kayıtları otomatik fatura yerine incelemeye alınır.

### Panel

- Eski 401 yanıtı yeni oturumu silmez. Geçici ağ hatalarında oturum korunur ve yeniden deneme sunulur. Firma geçişlerinde eski istekler ekrana uygulanmaz. Yetkisiz rota 403 ekranında gösterilir.
- Filtreli boş sayfada fatura toplamı doğru hesaplanır. Özet tutarlar SQL'den gelir. Görev listeleri ayrı sayfalanır. Vergi ve firma ayarları yüklenemezse taslak oluşturma ekranı yeniden deneme sunar.
- Modal klavye dolaşımı, iç içe dialog odağı ve kapanınca odağın geri dönmesi düzeltildi. İşlem düğmeleri React Strict Mode'da tekrar kullanılabilir. İndirme adı `filename*` alanını önceliklendirir.

### Yükseltme

- Mevcut şema 4 veritabanına `database/06_Sema5.sql` uygulanır. `ALTER ANY SECURITY POLICY` yetkisi gerekir. Yerel kabulde temiz kurulum, yükseltme ve tekrar çalıştırma doğrulanmıştır.
- Canlı GİB için sunucu sertifika zinciri, onaylı UBL ve uyumlu şematron çıktısı gerekir. Gerçek sağlayıcı ve barındırma kabulü ilgili ortamlarda yapılır. Trendyol `409` yanıtının uzak kayıtla otomatik mutabakatı bu sürümün açık işidir.

## [5.2.1] - 2026-10-08

### Eklenenler

- Trendyol, Hepsiburada ve n11 için sipariş alma, otomatik faturalama ve fatura bağlantısı iletimi.
- Firma logosu ve karekod içeren PDF fatura; e-posta eki, panelden indirme ve `/f/{token}/fatura.pdf` adresi.
- Kimlik numarası bulunmayan alıcılar için `11111111111` ile düzenleme ve fatura formunda "TCKN yok" seçeneği.
- Plesk (Windows Server 2019) yayın paketi, `Demo` ortamı, tek dosyalı `appsettings.json` yapılandırması ve `GIBFramework_Plesk.sql`.
- STARTTLS, SSL ve SMTP AUTH destekli e-posta altyapısı; firma markalı HTML şablonlar, PDF ve UBL-TR XML ekleri.
- Netgsm REST v2 ile SMS gönderimi, gönderici başlığı listesi ve bakiye sorgusu.
- Müşteri ve kullanıcı bildirim şablonları; değişkenler, canlı önizleme ve varsayılana dönme.
- Gönderim kayıtları: kuyruk durumu, hata ayrıntısı, yeniden gönderme ve iptal.
- WooCommerce, Shopify, WHMCS, WISECP ve özel uygulama entegrasyonları; imzalı gelen siparişlerden otomatik fatura, imzalı giden webhook bildirimleri.
- Faturanın müşteriye gönderimi ve süre sınırlı, imzalı görüntüleme bağlantısı.
- Firma logosu yönetimi.
- Kullanıcı telefon numarası, profil düzenleme ve giriş bilgilerinin e-posta veya SMS ile iletimi.
- Güvenlik politikası, görünüm, imza sertifikası ve sistem durumu sayfaları.
- Olay kuyruğu (transactional outbox) ve arka plan mesaj işçisi.
- Veritabanı şeması sürüm 4.

### Değişenler

- Fatura durum geçmişi zaman çizelgesi olarak yeniden tasarlandı.
- Vergi daireleri listesine anlık arama, il ve tür süzgeçleri eklendi.
- Roller ve yetkiler sayfası sadeleştirildi.

## [5.2.0]

### Eklenenler

- Yeni giriş ekranı, ana sayfa, üst menü ve alt bilgi şeridi.
- Seviyeli rol hiyerarşisi ve politika tabanlı yetki listesi; API anahtarlarının yalnızca CEO tarafından oluşturulması.
- Ayrı ayarlar sayfaları, geliştirici dokümanı ve TKGM adres verisi sayfası.
- Kapsamlı HTTP güvenlik başlıkları.