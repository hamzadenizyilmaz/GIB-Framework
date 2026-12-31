# Güvenlik politikası

## Desteklenen sürümler

| Sürüm | Güvenlik güncellemesi |
|---|---|
| 7.5.7 | Güncel güvenlik düzeltmeleri |
| 7.5.5 ve 7.5.6 | 7.5.7'ye yükseltin, SQL betiği gerekmez |
| 7.5.1 ve öncesi | 7.5.7'ye yükseltin ve güncel `GIBFramework-Update-v7.5.5.sql` betiğini uygulayın |

## Açık bildirimi

Güvenlik açıklarını herkese açık issue olarak paylaşmayın. Bildirimleri GitHub üzerindeki
[özel güvenlik bildirimi](https://github.com/hamzadenizyilmaz/GIB-Framework/security/advisories/new) formu ile ya da depo
sahibine doğrudan iletin.

Bildirimde aşağıdaki bilgilere yer verin:

- Etkilenen sürüm ve bileşen
- Sorunun koşulları ve olası etkisi
- Gerekli günlük veya ekran görüntüsünün kişisel verileri ve sırları maskelenmiş kopyası

## Süreç

| Aşama | Hedef süre |
|---|---|
| Bildirimin alındığının teyidi | 3 iş günü |
| İlk değerlendirme | 7 iş günü |
| Düzeltme ve sürüm yayını | Önem derecesine göre |

## Kapsam

- Kimlik doğrulama, yetkilendirme ve rol yükseltme
- Firma (kiracı) veri izolasyonu
- Webhook uç noktaları ve imza doğrulaması
- Pazaryeri ve e-ticaret entegrasyonları
- Fatura paylaşım bağlantıları
- E-posta ve SMS şablonlarında içerik enjeksiyonu
- İmza, kanıt kasası ve denetim izi bütünlüğü

## Yayın ve sır yönetimi

- Yerel imza köprüsü yalnız kullanıcının masaüstünde eşleştirdiği panele yanıt verir. PIN, PUK ve özel anahtar sunucuya gönderilmez, veritabanına veya günlüğe yazılmaz. HSM PIN'i yalnız sunucunun ortam değişkeninden okunur.
- Güncelleme paketleri yalnız uygulamayla dağıtılan açık anahtarla doğrulanır. Özel yayın anahtarı depoda, uygulamada veya günlükte bulunmaz; mali mühür ve e-imza anahtarlarından ayrıdır.
- Bağlantı parolasını, JWT imzalama anahtarını (`Jwt__SigningKey`) ve fatura bağlantı imzalama anahtarını (`Security__InvoiceLinkSigningKey`) dağıtım ortamından (ortam değişkeni veya anahtar kasası) sağlayın; iki anahtar birbirinden bağımsız olmalıdır. Ortama özel ayar dosyalarını, Data Protection anahtarlarını, günlükleri ve kanıt dosyalarını paylaşılan arşivlere eklemeyin.
- Üretimde SQL bağlantısında `Encrypt=True;TrustServerCertificate=False` zorunludur; uygulama bu koşul sağlanmadığında başlamayı reddeder.
- Data Protection ve kanıt dizinlerine uygulama havuzu kimliğinin ve yetkili operatörlerin erişimini tanımlayın. Sürüm değişiminde mevcut anahtar dizinini koruyun. Bir sır ifşa olduysa ilgili sırları değiştirin ve eski erişimi iptal edin.
- SQL şema yükseltmesini gerekli RLS yetkisi olan yönetici hesabıyla çalıştırın. Üretimde HTTPS, doğrulanmış SQL sertifika zinciri, bilinen proxy adresleri ve izinli giden bağlantı hedefleri kullanın.
