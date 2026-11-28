# GIB Framework · WISECP Eklenti Modülü (2.3.2)

Ödenen WISECP faturalarını GIB Framework paneline **imzalı webhook** ile aktarır, belge durumlarını
(taslak, onay, imza, belge no, iptal), resmi görüntüleme bağlantısını ve **müşteriye özel 8 haneli erişim kodunu** (ör. `A8R6-H9B0`) panelden geri alır. Ana panel ve WHMCS modülü ile **1-1 uyumludur**.

## Akış

```
WISECP fatura "paid"
  └─ action:invoice.status_changed → kuyruk (mod_gibframework_wisecp_queue) → hemen gönderim
       POST https://PANEL/v3/api/hooks/{entegrasyon-id}
       X-GibFramework-Signature: sha256=HMAC_SHA256(imza anahtarı, gövde)
  └─ başarısızsa WISECP cron kuyruğu (`register:cronjobs` / `CronJobs`) artan bekleme (5 dk → 6 sa) ile yeniden dener

GIB Framework panel → fatura olayı (invoice.created … invoice.issued)
  └─ müşteriye SMS ve/veya e-posta ile fatura linki + 8 haneli özel erişim kodu gider
  └─ POST https://WISECP_ADRESINIZ/?gibframework_callback=1
       X-GibFramework-Timestamp + X-GibFramework-Signature: sha256=HMAC(anahtar, timestamp + "." + gövde)
  └─ durum, belge no, Resmi Fatura bağlantısı ve müşteri erişim kodu kaydedilir
```

## Gereksinimler

- WISECP 3.x+, PHP 8.1+, cURL ve PDO MySQL eklentisi
- WISECP sunucusunun panel adresine HTTPS (443) ile erişebilmesi
- Durum bildirimleri için panelin WISECP adresine HTTPS ile erişebilmesi

## Kurulum

1. `module/wisecp/GIBFramework` klasörünü WISECP kurulumunuzda `coremio/modules/Addons/GIBFramework` olarak yükleyin.
2. **WISECP Yönetici Paneli › Araçlar › Eklentiler › GIB Framework** modülünü etkinleştirin (`activate`).
3. GIB Framework panelinde **Ayarlar › Entegrasyonlar › WISECP** sayfasında **Etkin**'i açıp kaydedin ve şu iki değeri kopyalayın:
   - **Gelen adres (webhook URL)** → `https://…/v3/api/hooks/xxxxxxxx-xxxx-…`
   - **İmza anahtarı · X-GibFramework-Signature** → `gfs_…`
4. WISECP modülü içindeki **Ayarlar** sekmesine bu değerleri girip **Otomatik aktarım**'ı açın ve kaydedin.
5. **Kurulum** sekmesindeki **Bildirim adresi**ni (`https://WISECP_ADRESINIZ/?gibframework_callback=1`) GIB Framework panelindeki WISECP entegrasyonunun **Bildirim adresi** alanına yapıştırın ve fatura olaylarını seçin (not: `/coremio/` altındaki `.php` dosyaları çoğu WISECP kurulumunda `.htaccess` ile 403 engellidir).
6. **Bağlantıyı test et** ile imzalı ping testini doğrulayın.

## Güvenlik ve Müşteri Erişimi

- Düzenlenen tüm faturalar yalnızca o faturanın müşterisine iletilen **8 haneli erişim kodu** (ör. `A8R6-H9B0`) ile korunur.
- `/f/{token}` bağlantısına giren müşteri kodu doğrulamadan faturayı, PDF'i veya UBL-TR XML'i görüntüleyemez.
- Doğru kod girildiğinde tarayıcıda 24 saatlik korumalı (`HttpOnly`) oturum açılır; yanlış kod denemeleri hız sınırına (rate limit) tabidir ve Denetim İzi'ne kaydedilir.
- WISECP müşteri panelinde oturum açmış kullanıcı, yalnızca kendisine ait faturada **Resmi Fatura** düğmesiyle birlikte kendisine ait **8 haneli erişim kodunu** görür.
