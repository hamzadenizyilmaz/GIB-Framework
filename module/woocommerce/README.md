# GIB Framework · WordPress / WooCommerce Eklentisi (2.3.3)

Ödenen WooCommerce siparişlerini GIB Framework paneline **imzalı webhook** (`/v3/api/hooks/{id}`) ile aktarır, belge durumlarını
(taslak, onay, imza, belge no, iptal), **Resmi Fatura** görüntüleme bağlantısını ve **müşteriye özel 8 haneli erişim kodunu** (ör. `A8R6-H9B0`) panelden geri alarak WooCommerce siparişine, **Hesabım › Siparişler** tablosuna ve **Sipariş Alındı / Teşekkür** sayfasına ekler.

WHMCS ve WISECP eklentileriyle **1-1 özellik ve arayüz uyumluluğuna** sahiptir.

## Akış

```
WooCommerce siparişi ödendiğinde (processing / completed / payment_complete)
  └─ Kuyruk ({prefix}gibframework_woo_queue) → ödeme filtresi kontrolü → hemen gönderim
       POST https://PANEL/v3/api/hooks/{entegrasyon-id}
       X-GibFramework-Signature: sha256=HMAC_SHA256(imza anahtarı, gövde)
  └─ Başarısızsa WP-Cron (`gibframework_5min` / artan bekleme 5 dk → 6 sa) yeniden dener

GIB Framework panel → fatura olayı (invoice.created … invoice.issued)
  └─ Müşteriye SMS / e-posta ile fatura linki + 8 haneli özel erişim kodu gider
  └─ POST https://MAGAZA/?gibframework_callback=1  (veya /wp-json/gibframework/v1/callback)
       X-GibFramework-Timestamp + X-GibFramework-Signature: sha256=HMAC(anahtar, timestamp + "." + gövde)
  └─ Durum, belge no, Resmi Fatura bağlantısı ve 8 haneli müşteri erişim kodu kaydedilir
```

## Gereksinimler

- WordPress 6.0+
- WooCommerce 7.0+ (HPOS — Yüksek Performanslı Sipariş Depolama / Özel Sipariş Tabloları ve klasik `wp_posts` tam uyumlu)
- PHP 7.4 – 8.4+ (`curl`, `json` ve MySQL `mysqli`/`wpdb`)
- WordPress sunucusunun GIB Framework panel adresine HTTPS (443) ile erişebilmesi
- Durum ve 8 haneli erişim kodu bildirimleri için GIB Framework sunucusunun mağaza adresine HTTPS ile erişebilmesi

## Özellikler

- **TCKN / VKN / Vergi Dairesi Meta Eşlemesi:** HPOS `wc_orders_meta`, klasik `wp_postmeta`, `wp_usermeta` ve WooCommerce Checkout alanlarını canlı tarayıp TCKN (11 hane), VKN (10 hane) ve Vergi Dairesi alanlarını ayrı seçim listelerinde sunar. Tanımsızsa `11111111111` (Nihai Tüketici) uygulanır.
- **Türkiye İl / İlçe Çözümlemesi:** WooCommerce `billing_state` (`TR34`) → `İstanbul` il ve `billing_city` → ilçe alanına otomatik dönüştürülür.
- **Ödeme Yöntemi Filtreleri:** Mağazadaki etkin tüm WooCommerce ödeme ağ geçitlerini ve geçmiş siparişlerdeki ödeme yöntemlerini listeler; *Yoksay* ve *Yalnızca Kabul Et* çip listeleriyle filtrelenir.
- **e-Fatura Senaryosu & Resmileştirme:** `TEMELFATURA`, `TICARIFATURA`, `EARSIVFATURA` senaryo seçimi ve **Faturaları Resmileştir** (`formalize`) seçeneği.
- **Etiketleme Kuralları:** Ülke (`country`), dil (`language`), para birimi (`currency`) ve ödeme yöntemine (`payment_method`) göre panele otomatik etiket ekler.
- **Kısmi İade ve Negatif Ücret Desteği:** Sipariş kalemlerindeki kısmi iadeleri düşer, eksi tutarlı eklenti indirimlerini satırlara yansıtır ve dövizli siparişlerde tanımlı kurdan TL'ye çevirir.
- **Admin ve Müşteri Görünümleri:** `WooCommerce › GIB Framework` fildişi kontrol paneli, WP Admin Sipariş ekranında (HPOS & klasik) bilgi kutusu, müşterinin **Hesabım › Siparişler** ve **Sipariş Detayı / Teşekkür** sayfasında **8 haneli erişim kodu** ve **Resmi Fatura** düğmesi.

## Kurulum

1. `module/woocommerce/gibframework` klasörünü WordPress sitenizde `wp-content/plugins/gibframework` altına yükleyin.
2. **WordPress Yönetici › Eklentiler** sayfasından **GIB Framework e-Fatura & e-Arşiv** eklentisini etkinleştirin.
3. GIB Framework panelinde **Ayarlar › Entegrasyonlar › WooCommerce** (veya **Özel uygulama / API**) sayfasında **Etkin**'i açıp kaydedin ve şu iki değeri kopyalayın:
   - **Gelen adres (webhook URL)** → `https://…/v3/api/hooks/xxxxxxxx-xxxx-…`
   - **İmza anahtarı / Webhook gizli anahtarı** → `gfs_…`
4. WordPress yönetiminde **WooCommerce › GIB Framework › Ayarlar** sekmesine bu değerleri girip **Otomatik aktarım**'ı açın ve kaydedin.
5. **Kurulum** sekmesindeki **Bildirim adresi**ni (`https://MAGAZANIZ/?gibframework_callback=1`) GIB Framework panelindeki entegrasyonun **Bildirim adresi** alanına yapıştırın ve fatura olaylarını seçin.
6. **Bağlantıyı test et** düğmesiyle imzalı ping doğrulaması yapın.
