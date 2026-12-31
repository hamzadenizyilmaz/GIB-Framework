# E-İmza, Mali Mühür ve otomatik faturalama kılavuzu

GIB Framework 7.5.7, faturaları iki yoldan imzalar. Hangi yolun kullanılacağını her firma **Ayarlar > E-İmza / Mali Mühür > İmzalama ayarları** bölümünden seçer.

| Yöntem | Ne zaman uygun | Bilgisayar kapalıyken |
|---|---|---|
| USB cihaz ile | Mali mühür veya e-imza kartı bir bilgisayara takılıysa | Faturalar kuyrukta bekler |
| Sunucu veya HSM ile | Firmanın sertifikası HSM'de ya da sunucunun sertifika deposundaysa | İmza ve gönderim sürer |

USB kartındaki özel anahtar dışarı alınamaz. Uygulama bu anahtarı kopyalamaya çalışmaz; kart çıkarıldığında o kartla imza durur.

## Desteklenen anahtarlar

| Anahtar | İmza yöntemi |
|---|---|
| EC P-256, P-384, P-521 | `ecdsa-sha256`, `ecdsa-sha384`, `ecdsa-sha512` |
| RSA 2048 bit ve üzeri | `rsa-sha256` |

Kamu SM, 14 Temmuz 2025'ten beri mali mühürleri EC 384 anahtarla üretir ([duyuru](https://kamusm.bilgem.tubitak.gov.tr/duyurular/)). Eski RSA mühürler süreleri dolana kadar kullanılabilir.

İmza kodu .NET'in kendi kriptografi kütüphanesini ve projedeki PKCS#11 sarmalayıcısını kullanır. MA3 API veya başka bir ücretli kütüphane gerekmez.

## Sertifika denetimi

Sunucu anahtarı atanırken ve sunucu imzasından önce şunların tamamı aranır:

1. Sertifikanın süresi geçerli ve imza için düzenlenmiş olmalı.
2. Zincir güvenilen bir köke bağlanmalı. Kamu SM'nin kurumsal ve nitelikli kökleri uygulamayla gelir. Başka bir kök için SHA-256 özetini `Signing:TrustedRootSha256` listesine ekleyin.
3. OCSP, ulaşılamazsa iptal listesi (CRL) sertifikanın iptal edilmediğini göstermeli.
4. Sertifikadaki VKN/TCKN firmayla aynı olmalı.

Sunucunun `ocsp`, `depo` ve `sertifikalar` ile başlayan Kamu SM adreslerine 80 numaralı bağlantı noktasından çıkabilmesi gerekir. İptal durumu öğrenilemezse sunucu imzası bekler. Aynı denetimi panelde **Genel bakış > Kamu SM'den denetle** ile yapabilirsiniz.

Süre bitimine 90, 60, 30, 15, 7 ve 1 gün kala imza yetkililerine e-posta veya SMS gider. Bunun için firmada e-posta ya da SMS ayarı yapılmış olmalıdır.

## USB cihazla imza

1. Kartın takılacağı bilgisayara GIB Framework Masaüstü 7.5.5'i ve kartın sürücüsünü (AKİS veya üreticinin yazılımı) kurun.
2. Masaüstü uygulamasını açın. Panelde **Cihazlar > Eşleştir** düğmesine basın ve bilgisayarda açılan pencerede panel adresini denetleyip onaylayın.
3. Sertifikanın yanındaki **PIN ile bağlan** düğmesine basın. PIN'i kart sürücüsü sorar.
4. **Bekleyen imzalar** bölümünden faturaları seçip imzalayın. Aynı işlem masaüstü uygulamasındaki **GİB Portal > E-İmza / Mali Mühür > Bekleyen İmzalar** sekmesinden de yapılır.

**Köprü ve Arka Plan** sekmesinde şunlar ayarlanır: sistem tepsisinde çalışma, Windows açılışında başlatma, imza oturumunun süresi ve eşleştirilmiş paneller.

### Köprünün güvenlik kuralları

- Köprü yalnız `127.0.0.1:18543` adresini dinler. HTTPS olmayan uzak panellerden gelen istekleri reddeder.
- Sertifika listesi ve imza, yalnız kullanıcının onaylayıp eşleştirdiği panele açıktır. Eşleşme anahtarı o panel adresine bağlıdır ve bilgisayarda DPAPI ile korunur.
- İlk imza isteğinde masaüstünde onay istenir. Onay, seçilen süre boyunca aynı panel ve aynı sertifika için geçerlidir.
- Yalnız XML imza bilgisi (`SignedInfo`) imzalanır; başka veri geri çevrilir.
- Kart çıkarıldığında, süre dolduğunda veya Windows kilitlendiğinde oturum kapanır.
- PIN, PUK ve özel anahtar uygulamaya, sunucuya, günlüğe veya veritabanına yazılmaz.

## Sunucu ve HSM ile imza

### Windows deposu veya üreticinin KSP sürücüsü

Sertifikayı `LocalMachine\My` deposuna kurun ve özel anahtar için uygulama havuzu kimliğine okuma izni verin.

### PKCS#11

HSM modülünü sunucudaki `appsettings.json` dosyasında tanımlayın. Panelden DLL yolu girilemez.

```json
"Signing": {
  "Modules": [
    {
      "Name": "hsm-1",
      "LibraryPath": "C:\\Program Files\\Uretici\\cryptoki.dll",
      "TokenSerial": "1234567890",
      "PinVariable": "GIB_HSM_PIN"
    }
  ]
}
```

`PinVariable`, PIN'in kendisi değil, PIN'i tutan ortam değişkeninin adıdır. HSM PIN'i reddederse kart kilitlenmesin diye değer değişene kadar yeniden denenmez. DLL 64 bit olmalıdır.

### Yetkilendirme

1. Platform yöneticisi firmayı seçer ve **İmzalama ayarları > Sunucuda bulunan anahtarlar** listesinden firmanın sertifikasını atar. Deneme imzası ve sertifika denetimi geçmezse atama yapılmaz.
2. Firma yetkilisi yöntemi **Sunucu veya HSM ile** olarak değiştirir.

İki onay da verilmeden otomatik imza başlamaz. Her atama, yöntem değişikliği ve imza denetim izine yazılır.

## İmza kuyruğu

Onaylanan fatura, onayla aynı veritabanı işleminde kuyruğa girer. Bir faturanın aynı anda tek açık kaydı olabilir.

| Durum | Anlamı |
|---|---|
| Bekliyor | Kart veya sunucu anahtarı bekleniyor. Geçici hatalarda 1, 5, 15 ve 60 dakika arayla yeniden denenir. |
| İmzalanıyor | Bir süreç işi aldı. Süreç yarıda kalırsa 5 dakika sonra iş yeniden alınır. |
| Başarısız | Düzeltme gerekiyor. Nedeni giderip **Sunucuda yeniden dene** düğmesine basın veya USB cihazla imzalayın. |

İmzalanan fatura gönderim kuyruğuna geçer. GİB'den yanıt gelmezse önce durum sorgulanır, belge kendiliğinden ikinci kez gönderilmez.

## Otomatik faturalama

**Ödemesi alınan siparişlerin faturasını kendiliğinden onayla** seçeneği kapalı gelir. Açıldığında sipariş şu koşulların tamamında kendiliğinden onaylanır:

- Kaynak ödemenin alındığını bildirdi.
- Vergi hesabı kaynak toplamıyla uyuştu, mükellef sorgusu ve belge doğrulaması geçti.
- Tutar üst sınırın altında ve para birimi TL (sınır tanımlıysa).
- Son 90 günde aynı sipariş numarası, alıcı ve tutarla başka fatura yok.

Entegrasyondaki **Resmileştirme isteğini kabul et** ayarı, eklentilerin "Faturaları Resmileştir" isteğine izin verir. Bu ayarı yalnızca Genel Müdür / CEO açabilir. İstek yukarıdaki koşulları atlamaz; koşullar sağlanırsa fatura onaylanır ve sunucu anahtarı varsa hemen imzalanır.

Koşullardan biri sağlanmazsa fatura elle onay bekler ve nedeni denetim izine yazılır. Aynı siparişin tekrar bildirilmesi yeni fatura oluşturmaz.

| Kaynak | Ödeme bilgisi |
|---|---|
| WooCommerce | `date_paid` alanı veya eklentinin `order.paid` olayı |
| Shopify | `financial_status: paid` |
| WHMCS, WISECP | `invoice.paid` olayı |
| REST / webhook | `event: order.paid`, `invoice.paid` veya `paymentStatus: paid` |
| Trendyol | Paket durumu `Awaiting` dışında |
| Hepsiburada, n11 | Pazaryeri paketi satıcıya açtığında |

## Bilinen sınırlar

- **e-Arşiv günlük raporu:** Rapor zaman damgası ve uzun dönemli imza ister, bu yüzden sunucuda erişilen bir sertifika gerekir. Yalnız USB kart kullanan firma raporu otomatik gönderemez.
- **EC mühürle GİB SOAP servisi:** GİB'in e-Arşiv kılavuzu (v1.19) SOAP imzası için `rsa-sha256` yazar. EC anahtarla `ecdsa-sha384` kullanılır; GİB'in bunu kabul ettiği gerçek hesapla sınanmadı.
- **Kamu SM zaman damgası:** Kamu SM, müşteri numarasıyla giriş biçimini yayımlamıyor. Kullanmadan önce **Dene** düğmesiyle doğrulayın.
- **GİB erişimi:** Doğrudan entegrasyon GİB onayı, tanımlı IP adresi ve canlı ortam izni ister. Bunlar olmadan `Providers:GibDirectEnabled` kapalı kalmalıdır.

## API

Uçların tamamı `/v3/api/esign` altındadır.

| Uç | Yetki |
|---|---|
| `GET policy`, `PUT policy` | `InvoiceRead`, `SettingsManage` |
| `GET server-keys`, `PUT server-key`, `DELETE server-key` | `PlatformAdmin` |
| `POST server-key/test` | `SettingsManage` |
| `GET certificate-check` | `InvoiceSign` |
| `GET queue`, `GET queue/summary`, `POST queue/sign`, `POST queue/retry` | `InvoiceSign` |
| `GET devices`, `POST devices/heartbeat`, `DELETE devices/{id}`, `POST devices/{id}/restore` | `InvoiceSign` |

## Test sertifikaları

Kamu SM'nin yayımladığı [test sertifikaları](https://kamusm.bilgem.tubitak.gov.tr/hizmetler/test_sistemi/test_sistemi_kullanici_sertifikalari.jsp) PFX olarak yüklenebilir. Gerçek fatura için kullanmayın.
