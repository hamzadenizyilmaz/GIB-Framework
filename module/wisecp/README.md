# GIB Framework · WISECP Eklenti Modülü (v3.0.0)

Ödenen WISECP faturalarını **GIB Framework v7.5.0+** paneline **imzalı webhook** (`/v3/api/hooks/{id}`) ile aktarır; belge durumlarını (taslak, onay, imza, belge numarası, iptal), **Resmi Fatura** görüntüleme bağlantısını ve **müşteriye özel 8 haneli erişim kodunu** (ör. `A8R6-H9B0`) panelden geri alır.

**WHMCS v3.0.0** ve **WooCommerce v3.0.0** modülleriyle birebir özellik ve arayüz uyumluluğuna sahiptir.

## Akış

```
WISECP fatura "paid"
  └─ action:invoice.status_changed → kuyruk (mod_gibframework_wisecp_queue) → hemen gönderim
       POST https://PANEL/v3/api/hooks/{entegrasyon-id}
       X-GibFramework-Signature: sha256=HMAC_SHA256(imza anahtarı, gövde)
  └─ başarısızsa WISECP cron kuyruğu (`register:cronjobs` / `CronJobs`) artan bekleme (5 dk → 6 saat) ile yeniden dener

GIB Framework panel → fatura olayı (invoice.created … invoice.issued)
  └─ müşteriye SMS ve/veya e-posta ile /f/{token} fatura bağlantısı + 8 haneli özel erişim kodu gider
  └─ POST https://WISECP_ADRESINIZ/?gibframework_callback=1
       X-GibFramework-Timestamp + X-GibFramework-Signature: sha256=HMAC(anahtar, timestamp + "." + gövde)
  └─ durum, belge no, Resmi Fatura bağlantısı ve 8 haneli müşteri erişim kodu kaydedilir
```

Her fatura benzersiz `externalId` anahtarıyla gönderilir ve panel tarafında tekrarlanabilir (idempotent) işlenir.

## v3.0.0 Yenilikleri

- **GIB Framework v7.5.0 tam uyumluluğu:** Belge türü seçimi (e-Fatura / e-Arşiv) panel tarafında yalnızca doğrulanmış GİB posta kutusu (PK) dizini üzerinden başarısızlıkta kapalı (fail-closed) olarak yürütülür; e-Fatura mükellefi şahıs işletmeleri (TCKN) otomatik olarak e-Fatura kapsamında işlenir.
- **Salt yerel mod (`/f/...`) istisnası uyumu:** Panelde `Only-Local` veya IP erişim kısıtlaması açıkken dahi WISECP müşteri panelindeki **Resmi Fatura** (`/f/{token}`) bağlantıları ve 8 haneli erişim kodu doğrulama akışı kesintisiz çalışır.
- **Sayısal tutar ve kur eşleme iyileştirmeleri:** Virgüllü/noktalı döviz kuru dönüşümü, Türkçe karakterli alanlar ve geçmiş fatura kuyruğu aktarım kararlılığı güçlendirildi.
- **Modül ekosistemi sürüm eşitliği:** WHMCS, WISECP ve WooCommerce eklentileri `v3.0.0` sürümünde eşitlendi.

## Gereksinimler

- **GIB Framework:** `v7.5.0` veya üzeri (`/v3/api/hooks/{id}`)
- **WISECP:** `3.x+`
- **PHP:** `8.1+`, `cURL` ve `PDO MySQL` eklentileri
- WISECP sunucusunun panel adresine HTTPS (`443`) ile erişebilmesi
- Durum ve erişim kodu bildirimleri için panelin WISECP adresine HTTPS ile erişebilmesi

## Kurulum

1. `module/wisecp/GIBFramework` klasörünü WISECP kurulumunuzda `coremio/modules/Addons/GIBFramework` konumuna yükleyin.
2. **WISECP Yönetici Paneli › Araçlar › Eklentiler › GIB Framework** modülünü etkinleştirin (`activate`).
3. GIB Framework panelinde **Ayarlar › Entegrasyonlar › WISECP** sayfasında **Etkin** seçeneğini açıp kaydedin ve şu iki değeri kopyalayın:
   - **Gelen adres (webhook URL)** → `https://…/v3/api/hooks/xxxxxxxx-xxxx-…`
   - **İmza anahtarı · X-GibFramework-Signature** → `gfs_…`
4. WISECP modülü içindeki **Ayarlar** sekmesine bu değerleri girip **Otomatik aktarım** seçeneğini açın ve kaydedin.
5. **Kurulum** sekmesindeki **Bildirim adresi**ni (`https://WISECP_ADRESINIZ/?gibframework_callback=1`) GIB Framework panelindeki WISECP entegrasyonunun **Bildirim adresi** alanına yapıştırın ve fatura olaylarını seçin.
   > **Not:** `/coremio/` altındaki `.php` dosyaları çoğu WISECP kurulumunda `.htaccess` ile HTTP 403 engelli olduğundan geri bildirim adresi olarak kök adres üzerindeki `?gibframework_callback=1` yolu kullanılır.
6. WISECP alan adının panelde **Ayarlar › Güvenlik › Dış bağlantı izinleri** listesinde tanımlı olduğundan emin olun.
7. **Bağlantıyı test et** düğmesiyle imzalı `ping` testini doğrulayın.

## Özellikler

- **TCKN / VKN / Vergi Dairesi Eşlemesi:** WISECP müşteri kimlik ve kurumsal alanlarını otomatik okur; kimlik numarası bulunmayan nihai tüketiciler için `11111111111` uygulanır.
- **Kuyruk ve Otomatik Yeniden Deneme:** Geçici ağ veya panel kesintilerinde faturalar `mod_gibframework_wisecp_queue` tablosunda tutulur ve WISECP cron göreviyle 5 dakika – 6 saat aralığında artan beklemeyle yeniden gönderilir.
- **Döviz ve İndirim Desteği:** Tanımlı kur tablosuyla dövizli faturalar TL'ye çevrilir, kaynak para birimi ve kur bilgisi fatura notuna eklenir.
- **Tam Sayfa Yönetim Ekranı:** Kuyruk yönetimi, geçmiş faturaları kuyruğa alma, tek tık yeniden gönderim, istek günlüğü ve panel belge bağlantısı (`/app/#/invoices/{id}`).

## Güvenlik ve Müşteri Erişimi

- Düzenlenen tüm faturalar yalnızca ilgili müşteriye iletilen **8 haneli erişim kodu** (ör. `A8R6-H9B0`) ile korunur.
- `/f/{token}` bağlantısına giren müşteri erişim kodunu doğrulamadan faturayı, PDF'i veya UBL-TR XML'i görüntüleyemez.
- Doğru kod girildiğinde tarayıcıda 24 saatlik korumalı (`HttpOnly`) oturum açılır; hatalı kod denemeleri hız sınırına (rate limit) tabidir ve Denetim İzi'ne kaydedilir.
- WISECP müşteri panelinde oturum açmış kullanıcı, yalnızca kendisine ait faturada **Resmi Fatura** düğmesiyle birlikte 8 haneli erişim kodunu görür. İptal veya ret durumunda bağlantı otomatik olarak kaldırılır.

## 2.x Sürümünden Yükseltme

- `coremio/modules/Addons/GIBFramework` klasöründeki dosyaları üzerine yazın.
- Mevcut `mod_gibframework_wisecp_queue` kuyruk verileri, ayarlar ve eşleşmiş fatura kayıtları korunur.
