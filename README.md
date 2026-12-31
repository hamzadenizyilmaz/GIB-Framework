<p align="center">
  <img src="assets/branding/gib-framework-logo.svg" alt="GIB Framework" width="45%">
</p>

<a href="https://www.bilhost.com/panel/aff.php?aff=37">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/readme/bilhost-koyu.svg">
    <img src="assets/readme/bilhost-acik.svg" alt="Bilhost, GIB Framework projesinin sponsorudur. İndirim kodu: HDY20" width="100%">
  </picture>
</a>

<div align="center">

# GIB Framework

Gelir İdaresi Başkanlığı e-Fatura ve e-Arşiv süreçleri için çok amaçlı faturalama platformu.

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![React](https://img.shields.io/badge/React-19-149ECA?logo=react&logoColor=white)
![SQL Server](https://img.shields.io/badge/SQL%20Server-2019%2B-CC2927?logo=microsoftsqlserver&logoColor=white)
![Sürüm](https://img.shields.io/badge/s%C3%BCr%C3%BCm-7.5.7-0778E6)
[![Architecture diagram](https://gitdiagram.com/diagram-badge.svg)](https://gitdiagram.com/hamzadenizyilmaz/gib-framework)

[Proje sitesi](https://framework.hamzadenizyilmaz.com.tr) &nbsp;|&nbsp;
[API dokümantasyonu](#rest-api) &nbsp;|&nbsp;
[Kurulum kılavuzu](install.md) &nbsp;|&nbsp;
[Değişiklik günlüğü](CHANGELOG.md) &nbsp;|&nbsp;
[Yol haritası](ROADMAP.md) &nbsp;|&nbsp;
[Güvenlik](SECURITY.md)

</div>

> [!CAUTION]
> ### ⚠️ ÖNEMLİ: PROJE DURUMU, RESMÎ BAĞLANTI VE CANLI KULLANIM
>
> **GIB Framework, Gelir İdaresi Başkanlığı (GİB) tarafından geliştirilen, yayımlanan, onaylanan veya resmî olarak desteklenen bir yazılım değildir.** GİB adı ve ilgili teknik terimler, yalnızca projenin hedeflediği e-belge süreçlerini tanımlamak için kullanılmaktadır.
>
> **Bu depoda kod, özellik açıklaması, örnek yapılandırma veya kurulum talimatı bulunması; sistemin güvenli, hatasız, mevzuata uygun ya da canlı ortamda kullanıma hazır olduğunun kanıtı değildir.**
>
> **Gerekli bağımsız kontroller tamamlanmadan gerçek mükellef/müşteri verileriyle işlem yapmayın; gerçek e-Fatura veya e-Arşiv belgesi düzenlemeyin, imzalamayın ya da göndermeyin.** İlk denemeleri izole bir geliştirme/test ortamında ve sentetik verilerle yapın.
>
> Bu uyarının tamamını okuyun.

## İçindekiler

1. [Genel bakış](#genel-bakış)
2. [Özellikler](#özellikler)
   - [E-imza ve mali mühür](#e-imza-ve-mali-mühür)
   - [Otomatik faturalama](#otomatik-faturalama)
   - [Ekran görüntüleri](#ekran-görüntüleri)
3. [Mimari](#mimari)
4. [Teknoloji yığını](#teknoloji-yığını)
5. [Kurulum](#kurulum)
6. [Demo hesapları](#demo-hesapları)
7. [Roller ve yetkiler](#roller-ve-yetkiler)
8. [Fatura mimarisi](#fatura-mimarisi)
9. [E-posta ve SMS bildirimleri](#e-posta-ve-sms-bildirimleri)
10. [Pazaryeri ve e-ticaret entegrasyonları](#pazaryeri-ve-e-ticaret-entegrasyonları)
11. [REST API](#rest-api)
12. [Güvenlik](#güvenlik)
13. [Canlı ortama alma](#canlı-ortama-alma)
14. [Veritabanı](#veritabanı)
15. [Sponsorlar](#sponsorlar)
16. [Lisans ve iletişim](#lisans-ve-iletişim)

## Genel bakış

GIB Framework; fatura hazırlama, kural doğrulama, onay, mali mühürle imzalama, GİB'e iletim ve arşivleme adımlarını tek bir
uygulamada toplar. Her firma kendi verisine SQL Server Row-Level Security ile izole edilmiş olarak erişir. Pazaryerleri,
e-ticaret altyapıları ve hosting faturalama sistemlerinden gelen siparişler otomatik olarak faturaya dönüştürülür; düzenlenen
fatura müşteriye e-posta ve SMS ile, kaynak platforma ise PDF bağlantısı olarak geri bildirilir.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/baslik-koyu.gif">
  <img src="assets/readme/baslik-acik.gif" alt="Faturanın taslaktan doğrulama, onay, imza, GİB, arşiv ve müşteriye uzanan yolu" width="100%">
</picture>

<img src="assets/readme/tanitim.gif" alt="Panelde fatura işlemleri" width="100%">

## Özellikler

### Belge yönetimi

| Alan | Kapsam |
|---|---|
| e-Fatura ve e-Arşiv | Doğrulanmış GİB PK dizinine göre başarısızlıkta kapalı (fail-closed) belge seçimi, taslak, VUK m.230 doğrulama, onay, imza ve gönderim |
| UBL-TR | UBL-TR 1.2 belge üretimi, XAdES-BES imza, GİB karekodu |
| Kanıt kasası | Hash zincirli belge arşivi ve okuma sırasında boyut ve SHA-256 doğrulaması |
| PDF fatura | A4 görünüm, firma logosu, karekod, ürün kodu, KDV, banka ve iade alanı |
| Paylaşım bağlantısı | Dış paylaşıma uygun faturalar için süreli müşteri PDF adresi. Diğer faturalar için yetki gerektiren panel adresi. |
| Nihai tüketici | Kimlik numarası bulunmayan alıcılar için `11111111111` ile düzenleme |

### GİB ve mevzuat

| Alan | Kapsam |
|---|---|
| GİB doğrudan entegrasyon | GİB'in yayımladığı SOAP servisleri: e-Fatura zarf gönderimi ve durum sorgusu; e-Arşiv için zaman damgalı günlük rapor üretimi, gönderimi ve durum sorgusu. GİB onayı, tanımlı IP ve mali mühür gerekir; bu depoda gerçek GİB kabulü yapılmadı. |
| Resmî GİB portalları | Portalda düzenlenen belgenin imzalı XML'i içe aktarılıp arşivlenir. Portal ekranları otomatik kullanılmaz, çünkü GİB bunun için bir servis sözleşmesi yayımlamıyor. |
| Kargo kataloğu | `dbo.CargoCarrierDefinitions` SQL Server tablosundan yönetilen 10 etkin taşıyıcı, Kargonomi fiyat karşılaştırması ve resmi PDF barkod etiketi |
| Kural motoru | Sürümlenen ve yürürlük tarihli KDV, tevkifat ve istisna kuralları; mevzuat kaynağı değişiklik takibi |
| Referans veriler | 81 il, TKGM ilçe ve mahalle verisi, 860 birimlik GİB vergi dairesi listesi |

### İletişim ve entegrasyon

| Alan | Kapsam |
|---|---|
| E-posta | STARTTLS, SSL ve SMTP AUTH destekli yerleşik istemci; firma markalı HTML şablonlar; PDF ve UBL-TR XML ekleri |
| SMS | Netgsm REST v2 ile gönderim, gönderici başlığı listesi ve bakiye sorgusu |
| Pazaryerleri | Trendyol, Hepsiburada ve n11 sipariş aktarımı, başarısız kayıtları yeniden işleme ve fatura bağlantısı iletme |
| E-ticaret ve hosting | WooCommerce, Shopify, WHMCS ve WISECP için HMAC imzalı webhook kabulü |
| Özel uygulamalar | Genel sipariş şeması ile gelen istekler ve imzalı giden webhook bildirimleri |

### Yönetim

| Alan | Kapsam |
|---|---|
| Yetkilendirme | 14 rollü seviye hiyerarşisi ve politika tabanlı yetki modeli |
| Kimlik doğrulama | JWT, TOTP iki adımlı doğrulama, hesap kilitleme, firma bazlı oturum ve hareketsizlik politikası |
| IP Erişimi ve Kalkan | Firma ve platform kapsamlarında normalleştirilmiş IP/CIDR izin-engel listeleri, kendi IP'sini kilitleme koruması, Güvenlik Kalkanı ve salt yerel modda `/f/...` müşteri fatura istisnası |
| Panel | React 19 ve Bootstrap 5; açık ve koyu tema, vurgu rengi ve yoğunluk seçenekleri, mobil uyumlu arayüz |
| Denetim | Kullanıcı, rol, işlem, tarih ve sonuç filtreli hash zincirli kayıtlar ve belge bütünlük denetimi |

### E-imza ve mali mühür

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/imza-koyu.gif">
  <img src="assets/readme/imza-acik.gif" alt="Onaylanan fatura USB kartla veya sunucudaki anahtarla imzalanır, sonra GİB'e gönderilir" width="100%">
</picture>

| Alan | Kapsam |
|---|---|
| USB mali mühür ve e-imza | Kart takılı bilgisayardan, PIN onayıyla tekli veya toplu imza. Kart yokken faturalar kuyrukta bekler. |
| Sunucu ve HSM | Windows sertifika deposu, KSP veya PKCS#11 ile bilgisayar kapalıyken imza. Platform yöneticisinin ve firmanın ayrı onayı gerekir. |
| Anahtarlar | RSA 2048 bit ve üzeri; EC P-256, P-384, P-521 |
| Sertifika denetimi | Süre, güven zinciri, OCSP/CRL ve VKN/TCKN eşleşmesi. Süre bitmeden e-posta veya SMS uyarısı. |

Gerçek mali mühür, HSM ve canlı GİB ortamında henüz denenmedi. Kurulum, güvenlik kuralları ve bilinen sınırlar: [docs/e-imza.md](docs/e-imza.md)

### Otomatik faturalama

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/otomatik-koyu.gif">
  <img src="assets/readme/otomatik-acik.gif" alt="Ödemesi alınan sipariş denetim, onay ve imzadan geçip GİB'e ve müşteriye iletilir" width="100%">
</picture>

Bu özellik kapalı gelir. Açıldığında yalnız ödemesi alınan, vergi hesabı uyuşan, mükellef sorgusu geçen ve firmanın üst sınırını aşmayan siparişler kendiliğinden onaylanır. Olası mükerrer siparişler elle onay bekler. Ayrıntılar: [e-imza kılavuzu](docs/e-imza.md#otomatik-faturalama)

### Ekran görüntüleri

Görüntülerdeki firmalar, kişiler ve tutarlar örnektir.

<table>
  <tr>
    <td width="50%"><img src="assets/readme/panel.png" alt="Genel bakış"><br><b>Genel bakış</b></td>
    <td width="50%"><img src="assets/readme/panel-koyu.png" alt="Koyu tema"><br><b>Koyu tema</b></td>
  </tr>
  <tr>
    <td><img src="assets/readme/faturalar.png" alt="Fatura listesi"><br><b>Fatura listesi</b></td>
    <td><img src="assets/readme/fatura.png" alt="Fatura ayrıntısı"><br><b>Fatura ayrıntısı</b></td>
  </tr>
  <tr>
    <td><img src="assets/readme/siparisler.png" alt="Sipariş yönetimi"><br><b>Sipariş yönetimi</b></td>
    <td><img src="assets/readme/entegrasyonlar.png" alt="Entegrasyonlar"><br><b>Entegrasyonlar</b></td>
  </tr>
  <tr>
    <td><img src="assets/readme/imza-merkezi.png" alt="E-İmza ve Mali Mühür Merkezi"><br><b>E-İmza ve Mali Mühür Merkezi</b></td>
    <td><img src="assets/readme/imza-cihazlar.png" alt="İmza cihazları"><br><b>İmza cihazları</b></td>
  </tr>
  <tr>
    <td><img src="assets/readme/imza-kuyrugu.png" alt="Bekleyen imzalar ve toplu imza"><br><b>Bekleyen imzalar ve toplu imza</b></td>
    <td><img src="assets/readme/imza-gecmisi.png" alt="İmzalama geçmişi"><br><b>İmzalama geçmişi</b></td>
  </tr>
  <tr>
    <td><img src="assets/readme/imza-ayarlari.png" alt="İmzalama ve otomatik faturalama ayarları"><br><b>İmzalama ve otomatik faturalama ayarları</b></td>
    <td><img src="assets/readme/raporlar.png" alt="Raporlar"><br><b>Raporlar</b></td>
  </tr>
</table>

## Mimari

```mermaid
flowchart LR
    subgraph Kaynaklar["Sipariş kaynakları"]
        MP[Trendyol / Hepsiburada / n11]
        EC[WooCommerce / Shopify]
        HB[WHMCS / WISECP]
        CA[Özel uygulama]
    end
    subgraph Uygulama["ASP.NET Core 10"]
        API[REST API]
        HK[Webhook uç noktası]
        INV[Fatura servisi]
        OB[(Olay kuyruğu)]
        WK[Arka plan işçileri]
    end
    UI[Panel] --> API --> INV
    EC & HB & CA --> HK --> INV
    WK -- periyodik sorgu --> MP
    INV --> DB[(SQL Server, RLS)]
    INV --> EV[(Kanıt kasası)]
    INV -- aynı işlem --> OB --> WK
    WK --> SMTP[SMTP]
    WK --> SMS[Netgsm]
    WK -- fatura bağlantısı, webhook --> Kaynaklar
    INV <--> GIB[GİB doğrudan entegrasyon]
```

Fatura durum değişiklikleri, durum güncellemesiyle aynı veritabanı işlemi içinde olay kuyruğuna yazılır (transactional outbox).
Bildirim, webhook ve pazaryeri çağrıları arka plan işçileri tarafından artan bekleme süreleriyle yeniden denenir; böylece dış
sistemlerdeki kesintiler fatura işlemini etkilemez.

## Teknoloji yığını

| Katman | Teknoloji |
|---|---|
| Uygulama | ASP.NET Core 10 LTS, ADO.NET (Microsoft.Data.SqlClient) |
| Veritabanı | SQL Server 2019 ve üzeri, Row-Level Security, tetikleyici tabanlı değişmezlik |
| İmza | XAdES-BES, Windows sertifika deposu |
| Panel | React 19, Vite 8, Bootstrap 5, Bootstrap Icons |
| API dokümantasyonu | Swashbuckle (OpenAPI 3), ReDoc |
| Barındırma | IIS (ASP.NET Core Module V2), Plesk, bağımsız win-x64 yayın |

## Kurulum

Kurulum için .NET 10 SDK 10.0.302 veya üzeri, Node.js 24 ve SQL Server 2019 veya üzeri kullanın. [Kurulum kılavuzundaki](install.md) SQL kurulumunu ve yerel gizli ayarları tamamladıktan sonra uygulamayı başlatın.

```bash
dotnet run --project GIBFramework/GIBFramework.csproj --launch-profile http
```

[Panel](http://localhost:5097/app/#/login) ve [hazırlık denetimi](http://localhost:5097/health/ready) aynı sunucudadır. Panel derlemesi otomatik çalışır. Sunucu genelindeki ve firma bazındaki kurallar **Ayarlar → Güvenlik → IP Erişimi** sayfasından yönetilir. Başlangıçtaki platform kuralları sunucuda `IpAccess:Allow` ve `IpAccess:Deny` ile verilebilir.
## Demo hesapları

[Demo giriş ekranı](https://framework.hamzadenizyilmaz.com.tr/app/#/login)

| Kullanıcı kodu | Yayımlanan demo parolası | Rol |
|---|---|---|
| `yonetici` | `GibDemo2026` | Genel Müdür / CEO |
| `firmaadmin` | `GibDemo2026` | Firma yöneticisi |
| `onay` | `GibDemo2026` | Muhasebe müdürü |
| `muhasebe` | `GibDemo2026` | Muhasebeci, fatura hazırlayan |
| `imza` | `GibDemo2026` | İmza yetkilisi, entegrasyon yöneticisi |
| `denetci` | `GibDemo2026` | Arşiv denetçisi |

**Canlı demo durumu:** Son kontrolde site `yonetici` için bu parolayla girişi reddetti. Tablo, v6.0.0 sürümünde yayımlanan demo bilgilerini gösterir.

Kendi demo kurulumunuzda `Development` veya `Demo` ortamını kullanın. `Demo:Enabled` ayarını etkinleştirip `Demo:Password` değerini belirlediğinizde uygulama eksik demo hesaplarını oluşturur. Var olan hesapların parolaları korunur. Herkese açık bir tanıtım sitesinde `Demo:PublicLogin` ayarını da açın: giriş ekranına **Demoyu aç** düğmesi gelir ve ziyaretçi parolasız olarak, yalnız örnek veri içeren ayrı bir firmaya girer. Ziyaretçi fatura akışını dener; kullanıcı, ayar ve bağlantı ekranlarına erişemez. [Demo kurulum adımları](install.md#isteğe-bağlı-demo-ve-panel-geliştirme)

Boş veritabanında ilk platform yöneticisi `Bootstrap:AdminUserCode` ve `Bootstrap:AdminPassword` ayarlarıyla oluşturulur. Yerel yapılandırmada kullanıcı kodu `admin` ve ilk girişte şifre değişikliği etkindir.

## Roller ve yetkiler

Her rolün bir seviyesi vardır. Kullanıcılar yalnızca kendi seviyelerinin altındaki rolleri atayabilir ve yalnızca daha düşük
seviyedeki kullanıcıları yönetebilir. Firma sahibi (CEO) ataması platform yöneticisi tarafından yapılır.

| Seviye | Rol | Sorumluluk |
|---:|---|---|
| 100 | Platform yöneticisi | Firmalar, firma sahipleri ve duyurular |
| 90 | Genel Müdür / CEO | Firmadaki tüm işlemler, rol atama, API anahtarları |
| 80 | Firma yöneticisi | Kullanıcılar, firma profili, ayarlar, iletişim ve entegrasyonlar |
| 70 | Muhasebe müdürü | Fatura oluşturma, onay, iptal, portal belgesini içe aktarma |
| 60 | Güvenlik sorumlusu | Denetim izi, güvenlik politikası, sistem durumu |
| 60 | Uyum sorumlusu | Mevzuat kuralları, vergi daireleri, denetim izi |
| 50 | Onay yetkilisi | Başkasının hazırladığı faturanın onayı veya reddi |
| 50 | İmza yetkilisi | Mali mühür veya GİB imzası ve gönderim |
| 50 | Entegrasyon yöneticisi | Gönderim, durum sorgulama, entegrasyon ayarları |
| 40 | Muhasebeci | Fatura, cari ve ürün kayıtları, gelen faturalar |
| 30 | Fatura hazırlayan | Taslak fatura, cari ve ürün kayıtları |
| 20 | Arşiv denetçisi | Fatura ve denetim izi görüntüleme |
| 10 | Salt okunur denetçi | Yalnızca görüntüleme |
| 10 | API istemcisi | Üçüncü taraf uygulamalar için fatura okuma ve oluşturma |

Seçili yetki politikaları:

| Politika | Roller |
|---|---|
| API anahtarı yönetimi | CEO |
| E-posta, SMS ve şablonlar | CEO, firma yöneticisi |
| Entegrasyonlar | CEO, firma yöneticisi, entegrasyon yöneticisi |
| Güvenlik politikası | Platform yöneticisi, CEO, firma yöneticisi, güvenlik sorumlusu |
| IP erişim kuralları | Platform yöneticisi site genelinde, CEO kendi firmasında |
| Fatura onayı | Platform yöneticisi seçili firmada, CEO, muhasebe müdürü ve onay yetkilisi |
| Kullanıcı ve rol yönetimi | Platform yöneticisi, CEO, firma yöneticisi |
| Fatura imzalama | CEO, imza yetkilisi |

Tam liste panelde **Ayarlar > Roller ve yetkiler** sayfasında yer alır.

## Fatura mimarisi

```mermaid
stateDiagram-v2
    state "Taslak" as Draft
    state "Doğrulanıyor" as Validating
    state "Onay bekliyor" as Awaiting
    state "Onaylandı" as Approved
    state "İmzalandı" as Signed
    state "Gönderildi" as Sent
    state "İptal edildi" as Cancelled
    [*] --> Draft
    Draft --> Validating: Doğrulamaya gönder
    Validating --> Awaiting: Kurallar sağlandı
    Validating --> Draft: Kural hatası
    Awaiting --> Approved: Onay
    Awaiting --> Draft: Ret
    Approved --> Signed: XAdES imza
    Signed --> Sent: GİB iletimi
    Sent --> Cancelled: İptal
```

| Konu | Davranış |
|---|---|
| Belge türü | Alıcı e-Fatura mükellefi ise e-Fatura, değilse e-Arşiv |
| Numaralandırma | Taslak oluşturulurken geçici numara, imza anında seri ve yıl bazlı belge numarası |
| Saat dilimi | Tüm belge tarihleri Europe/Istanbul |
| Dört göz ilkesi | Faturayı hazırlayan onaylayamaz; `Workflow:SelfApprovalRoles` listesindeki roller hariç |
| Nihai tüketici | Kimlik numarası girilmezse `11111111111` kullanılır ve bu numara için cari kart açılmaz |
| Değişmezlik | İmzalanmış belge ve denetim kayıtları veritabanı tetikleyicileriyle değişikliğe ve silmeye kapalıdır |

## E-posta ve SMS bildirimleri

İletişim ayarları panelde **Ayarlar > İletişim** bölümünden yapılır. Tüm gönderimler kuyruk üzerinden, artan bekleme süreleriyle
yeniden denenerek yapılır ve **Gönderim kayıtları** sayfasından izlenir, yeniden gönderilir veya iptal edilir.

| Şablon | Alıcı | Kanal |
|---|---|---|
| Fatura düzenlendi | Müşteri | E-posta (PDF ve XML ekli), SMS |
| Fatura iptal edildi | Müşteri | E-posta, SMS |
| Onay bekleyen fatura | Onay yetkilileri | E-posta, SMS |
| Fatura reddedildi veya gönderilemedi | Hazırlayan kullanıcı | E-posta, SMS |
| Hesap oluşturuldu, şifre sıfırlandı | Kullanıcı | E-posta, SMS |
| Şifre sıfırlama talebi | Firma yöneticileri | E-posta |
| Hesap kilitlendi | Kullanıcı | E-posta, SMS |
| API anahtarı oluşturuldu | CEO | E-posta |

- Şablonlar `{{fatura.no}}`, `{{musteri.unvan}}`, `{{fatura.link}}` gibi değişkenlerle düzenlenir ve canlı önizlenir.
- Geçici şifreler veritabanında açık metin olarak tutulmaz; gönderim anında çözülerek içeriğe eklenir.
- SMTP için STARTTLS (587), SSL (465) ve şifrelemesiz bağlantı desteklenir; Gmail, Microsoft 365 ve Yandex için hazır ayarlar bulunur.
- Netgsm için abone numarası ve API alt kullanıcısı kullanılır; gönderici başlıkları ve bakiye panelden sorgulanır.

## Pazaryeri ve e-ticaret entegrasyonları

Entegrasyonlar panelde **Ayarlar > Entegrasyonlar** sayfasından kod yazmadan yapılandırılır. Tüm kimlik bilgileri ve imza
anahtarları ASP.NET Core Data Protection ile şifrelenerek saklanır.

| Platform | Sipariş alımı | Geri bildirim |
|---|---|---|
| Trendyol | Sipariş paketleri (Order V2) belirlenen aralıkla sorgulanır | Fatura bağlantısı `seller-invoice-links` servisine iletilir |
| Hepsiburada | Faturası yüklenmemiş paketler sorgulanır | Fatura bağlantısı ilgili pakete eklenir |
| n11 | Sipariş paketleri REST servisi üzerinden sorgulanır | Fatura bağlantısı `SaveLinkSellerInvoice` ile kaydedilir |
| WooCommerce | [WooCommerce WordPress eklentisi (v3.0.0)](module/woocommerce/README.md) (`X-GibFramework-Signature`) veya eklentisiz `order.updated` webhook (`X-WC-Webhook-Signature`) | İmzalı callback (`?gibframework_callback=1` ile durum ve 8 haneli erişim kodu bildirimi) veya sipariş notu |
| Shopify | `orders/paid` webhook, `X-Shopify-Hmac-Sha256` doğrulaması | İmzalı webhook |
| WHMCS | [WHMCS eklentisi (v3.0.0)](module/whmcs/README.md) veya bağımsız `InvoicePaid` kancası | İmzalı webhook (eklentide kuyruk + cron yeniden deneme ve `callback.php` ile durum bildirimi) |
| WISECP | [WISECP eklentisi (v3.0.0)](module/wisecp/README.md) veya bağımsız `hooks.php` kancası | İmzalı webhook (`?gibframework_callback=1` ile durum ve 8 haneli erişim kodu bildirimi) |
| Özel uygulama | Genel sipariş şeması, `X-GibFramework-Signature` doğrulaması | İmzalı webhook |

Pazaryerlerine iletilen bağlantı HTTPS üzerinden sunulan ve `.pdf` uzantısıyla biten kalıcı PDF adresidir. Aynı sipariş ikinci kez
faturalanmaz.

Özel uygulama isteği:

```http
POST /v3/api/hooks/{entegrasyonId}
Content-Type: application/json
X-GibFramework-Signature: sha256=<HMAC-SHA256(imza anahtarı, istek gövdesi)>

{
  "externalId": "SIPARIS-1001",
  "currency": "TRY",
  "customer": { "taxId": "11111111111", "name": "Ayşe Yılmaz", "email": "ayse@example.com", "city": "İstanbul" },
  "lines": [ { "name": "Web hosting", "quantity": 1, "unitPrice": 1000, "vatRate": 20 } ]
}
```

Giden webhook gövdesi ve PHP, Node.js ve C# imza doğrulama örnekleri panelde **Ayarlar > Geliştirici dokümanı** sayfasında yer alır.

## REST API

| Konu | Ayrıntı |
|---|---|
| Dokümantasyon | `Swagger:Enabled` etkin olduğunda `/swagger`, `/redoc`, `/swagger/v1/swagger.json` |
| Kimlik doğrulama | `X-Api-Key` başlığı ile firma API anahtarı veya `Authorization: Bearer` ile JWT |
| Kullanıcı işlemleri | Hesap, fatura onayı ve imza Bearer oturumu gerektirir |
| Tekrarlanabilirlik | Fatura oluşturma isteklerinde `Idempotency-Key` başlığı zorunludur |
| Hata biçimi | RFC 7807 (`application/problem+json`), her yanıtta `X-Correlation-Id` |
| Sayfalama | `GET /v3/api/invoices/page?take=50&skip=0` |
| Özet ve görevler | `GET /v3/api/invoices/overview` ve `GET /v3/api/invoices/tasks/{task}` |
| Sağlık | `/health` süreç canlılığını, `/health/ready` hazırlığı bildirir |

```bash
curl -H "X-Api-Key: gfk_..." "https://framework.hamzadenizyilmaz.com.tr/v3/api/invoices/page?take=50"
```

## Güvenlik

| Alan | Uygulama |
|---|---|
| HTTP başlıkları | Content-Security-Policy, Strict-Transport-Security, X-Frame-Options, X-Content-Type-Options, Referrer-Policy, Permissions-Policy, Cross-Origin-Opener/Resource/Embedder-Policy |
| Kimlik | JWT ve güvenlik damgası, TOTP iki adımlı doğrulama, hesap kilitleme, zorunlu şifre değişikliği |
| Yönetici hesapları | Platform yöneticisi ve firma sahibi için zorunlu 2FA, tek kullanımlık kurtarma kodları, kritik işlemlerde yeniden şifre |
| Firma politikası | 2FA zorunluluğu, oturum süresi, hareketsizlik süresi, API anahtarı ömrü |
| Veri izolasyonu | SQL Server Row-Level Security ile firma bazlı satır filtresi |
| Denetim | Hash zincirli denetim izi ve kanıt kasası |
| Sırların korunması | SMTP, Netgsm ve entegrasyon sırları Data Protection ile şifreli; anahtarlar sunucuda makine kapsamında korunur |
| Webhook | HMAC-SHA256 imza, zaman damgası, istek boyutu ve hız sınırı; canlı ortamda iç ağ adreslerine gönderim engellenir |

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/firma-koyu.gif">
  <img src="assets/readme/firma-acik.gif" alt="Her firma yalnızca kendi kayıtlarını görür" width="100%">
</picture>

Güvenlik açığı bildirimi için [SECURITY.md](SECURITY.md) dosyasına bakın.

## Canlı ortama alma

### Plesk (Windows Server 2019-2022-2025)

Yayın bağımsız `win-x64` olarak derlenir. IIS için .NET 10 Hosting Bundle ile gelen ASP.NET Core Module V2 gerekir.

```bash
dotnet publish GIBFramework/GIBFramework.csproj -c Release -r win-x64 --self-contained true -o publish/httpdocs
```

`publish/httpdocs/` uygulama dosyalarını içerir. Plesk site köküne bu dizinin içeriğini kopyalayın. SQL betiklerini [database](database/) dizininden hedef veritabanına uygulayın. Üretim bağlantı dizesini ve JWT anahtarını dağıtım ortamından verin. Adımlar [install.md](install.md) dosyasındadır.

### Ortamlar

| Ortam | Kullanım |
|---|---|
| `Development` | Yerel geliştirme |
| `Demo` | Demo sitesi: demo hesaplar, test imza sertifikası, yerel test ortamı |
| `Production` | Sertifika, UBL ve hazırlık koşulları ile GİB doğrudan entegrasyon izni tamamlandığında belge gönderimi. İzin yoksa belge resmî portalda düzenlenir ve içe aktarılır. |

IIS/Plesk uygulama havuzuna .NET 10 Hosting Bundle ile gelen ASP.NET Core Module V2 gerekir. Uygulama havuzunda `ASPNETCORE_ENVIRONMENT=Production` tanımlayın ve gizli değerleri dağıtım ortamından verin. Üretim ayarlarını tamamladıktan sonra HTTPS üzerinden `/health` ve `/health/ready` uçlarını doğrulayın. Sistem ekranı hazırlık nedenini ve denetim süresini gösterir.

Bu güncelleme SQL şema 12 ile sınandı. Uygulama sürüm 12 arar; eski şemada açılmaz ve yükseltme betiğini gösterir. Mevcut kurulumlarda mesaj şablonları için güncel yükseltme betiğini de uygulayın. Panel HTTPS üzerinden HttpOnly oturum çerezi kullanır. API anahtarıyla çalışan istemciler `/v3/api/auth/permissions` ve atanmış makine işlemlerini kullanabilir. Hesap, fatura onayı, imza ve portal işlemleri için kullanıcı oturumu gerekir. Portal kayıtlarının dış bağlantıları doğrulanmış düzenleme kanıtı gerektirir. IIS ve ters proxy erişim günlüklerinde `/f/` yollarındaki bağlantı belirteçlerini ve hassas sorgu dizelerini kaydetmeyin.

Mevcut kurulumun yedeğini alıp ayrı bir kopyada `database/GIBFramework-Update-v7.5.5.sql` betiğini sınayın. Son şema sürümü 12 ve `dbo.TenantIsolation` politikası etkin olmalıdır. Temiz kurulumda `/install`, ilk firmayı, platform yöneticisini ve firma sahibini oluşturur. Kurulum adresi işlem tamamlanınca kapanır. [Kurulum adımları](install.md#tarayıcıdan-ilk-yönetici-kurulumu)

### Yapılandırma

Varsayılanlar `appsettings.json` dosyasındadır. Ortama özel değişkenlerde bölüm ayırıcı olarak çift alt çizgi kullanın. SQL için güvenilir TLS sertifikası, uygulama havuzu kimliği ve güncel şema 12 gerekir. Kanıt ve Data Protection dizinlerine yalnızca uygulama havuzu kimliği ve yetkili operatörler erişebilmelidir.

| Anahtar | Açıklama |
|---|---|
| `ConnectionStrings:GibFramework` | SQL Server bağlantı dizesi |
| `Jwt:Issuer`, `Jwt:SigningKey` | Yerel JWT issuer ve en az 32 baytlık gizli anahtar |
| `Security:InvoiceLinkSigningKey`, `Security:AllowPublicInvoiceLinksInOnlyLocal` | Fatura paylaşım bağlantıları için bağımsız 32+ bayt imzalama anahtarı ve salt yerel modda `/f/...` müşteri bağlantısı istisnası |
| `EFatura:DirectoryPath` | GİB kayıtlı kullanıcı dizininin (`pk.xml` / `pk.json`) yolu |
| `Bootstrap:AdminPassword` | İlk platform yöneticisi şifresi |
| `Compliance:SeedPath` | Mevzuat kaynağı, yürürlükteki onaylı belge yönlendirme kuralları ve vergi kataloğu dizini |
| `App:PublicUrl` | E-posta, paylaşım ve pazaryeri bağlantılarında kullanılan genel adres |
| `Signing:Mode`, `Signing:Modules` | `WindowsStore`; HSM modülleri `Signing:Modules` altında tanımlanır ve firmaya panelden atanır. Kamu SM kökleri uygulamayla gelir. Ayrıntı: [e-imza kılavuzu](docs/e-imza.md) |
| `Providers:Active`, `Providers:GibDirectEnabled`, `Providers:GibDirectEnvironment` | GİB doğrudan entegrasyon için `GibDirect`, `true` ve `Production`. GİB onayı alınmadan açmayın. |
| `Providers:PortalOnly` | `true` ise belge gönderimi kapalıdır; yalnız portalda düzenlenen belgeler içe aktarılır. |
| `Ubl:RequireSchemaValidation`, `Ubl:SchemaVersion`, `Ubl:SchemaDirectory`, `Ubl:SchemaSha256` | Onaylı UBL-TR XSD paketi. Dizin özetinde her satır `göreli/yol.xsd:SHA256` biçimindedir. Yollar ordinal sıralanır, özetler büyük harftir, satırlar LF ile birleştirilir ve UTF-8 metne SHA-256 uygulanır. |
| `Ubl:SchematronPath`, `Ubl:SchematronSha256` | SVRL üreten bağımsız XSLT 1.0 şematron çıktısı ve dosyanın SHA-256 özeti |
| `ReverseProxy:KnownProxies` | Güvenilen ters vekillerin IP adresleri. IP listeleri boşsa uygulamanın forwarded headers işlemesi kapalıdır. Site ters vekil arkasındaysa zorunludur; eksikse salt yerel mod dış ziyaretçileri reddeder. |
| `PdfRenderer:BrowserPath`, `PdfRenderer:DisableSandbox` | PDF dönüşümünde kullanılacak Chrome veya Edge yolu. `DisableSandbox` varsayılan olarak `false` değerindedir; yalnızca uygulama havuzu hesabı Chrome sandbox ile çalışamıyorsa açın. |
| `ReverseProxy:KnownNetworks` | Uygulamaya doğrudan bağlanan güvenilir ters vekillerin CIDR ağları. Vekilin ilettiği istemci IP adresi, IP erişim denetiminden önce işlenir. |
| `OutboundNetwork:WebhookHosts`, `OutboundNetwork:SmtpHosts` | Firma tarafından seçilebilecek tam hedef adlarının başlangıç değerleri. Platform yöneticisi listeleri **Ayarlar › Güvenlik › Dış bağlantı izinleri** sayfasından düzenler; kaydedilen liste `App_Data/outbound-network.json` dosyasında tutulur ve yapılandırmanın yerine geçer. |
| `Messaging:Smtp`, `Messaging:Sms` | Platform geneli varsayılan SMTP ve Netgsm ayarları |
| `Swagger:Enabled` | API dokümantasyonunun canlı ortamda yayınlanması |
| `Updates:Enabled`, `Updates:WorkRoot`, `Updates:TrustedKeys` | GitHub sürüm denetimi, yardımcı uygulamayla ortak dizin (web kökünün dışında) ve ek açık yayın anahtarları. Ayrıntılar [güncelleme kılavuzunda](docs/guncelleme.md). |

## Güncelleme

Sunucu yeni sürümleri [GitHub Releases](https://github.com/hamzadenizyilmaz/GIB-Framework/releases) üzerinden denetler. Platform yöneticisi **Ayarlar › Sistem durumu** ekranında paketi indirip doğrular ve hemen ya da bakım saatinde kurar. Program dosyaları ve veritabanı aynı işlemde güncellenir; önce veritabanı yedeği alınır, yeni sürüm hazır olmazsa önceki sürüm geri yüklenir. Kurulumu, uygulamanın web kökü dışındaki kopyasında çalışan `GIBFramework.exe updater` komutu yapar. Yalnız yayın anahtarıyla imzalanmış paketler kabul edilir. Kurulum, Plesk ve kurtarma adımları: [docs/guncelleme.md](docs/guncelleme.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/guncelleme-koyu.gif">
  <img src="assets/readme/guncelleme-acik.gif" alt="Güncelleme GitHub'dan bulunur, doğrulanır, yedek alınır, kurulur ve denetlenir" width="100%">
</picture>

<img src="assets/readme/guncelleme.png" alt="Sistem durumu ekranındaki sürüm ve güncelleme kartı" width="100%">

## Masaüstü uygulaması

Windows Forms istemcisi aynı `/v3/api` sunucusuna bağlanır. `GIBFramework-Desktop-v7.5.5-win-x64.zip` (veya kurulum sihirbazı) yönetici yetkisi ve ayrıca .NET kurulumu istemez. Sunucu güncellemesi masaüstü uygulamasını güncellemez.

- Kaynak kodu bu depoda değildir; `GIBFramework.sln` sunucuyu, paneli ve güncelleyiciyi masaüstü kaynağı olmadan derler.
- Hata kodları: [Erorr_Code.md](Erorr_Code.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/kopru-koyu.gif">
  <img src="assets/readme/kopru-acik.gif" alt="Web paneli imzayı masaüstü köprüsü üzerinden USB karttan alır" width="100%">
</picture>

USB kartla imza için panelde **Cihazlar > Eşleştir** ile masaüstü uygulamasını bağlayın.

<img src="assets/readme/masaustu.png" alt="Masaüstü uygulamasının genel bakış ekranı" width="100%">

## Veritabanı

| Dosya | İçerik |
|---|---|
| `GIBFramework-Install-v7.5.5.sql` | Boş hedef veritabanı için tam kurulum (tüm tablolar, trigger'lar, RLS, 860 vergi dairesi, seed verileri ve ERP modülleri) |
| `GIBFramework-Update-v7.5.5.sql` | Mevcut eski sürüm veritabanlarını tek seferde şema 12’ye yükselten idempotent güncelleme betiği |

Boş veritabanında doğrudan `database/GIBFramework-Install-v7.5.5.sql` betiğini çalıştırın. Mevcut bir kurulumu güncelliyorsanız `database/GIBFramework-Update-v7.5.5.sql` betiğini çalıştırın (`sqlcmd` ile `-b -f 65001` kullanın). Uygulama başlangıcında şema sürümü doğrulanır.

## Sponsorlar

<a href="https://www.bilhost.com/panel/aff.php?aff=37">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/readme/bilhost-koyu.svg">
    <img src="assets/readme/bilhost-acik.svg" alt="Bilhost, GIB Framework projesinin sponsorudur. İndirim kodu: HDY20" width="100%">
  </picture>
</a>

**Bilhost indirim kodu:** TR lokasyon hosting ve sunucularda, aylık ve 3 aylık ödemelerde geçerlidir.

```text
HDY20
```

Sponsor olmak için: info@hamzadenizyilmaz.com.tr

## Lisans ve iletişim

Telif hakkı 2019-2026 Hamza Deniz Yılmaz. Tüm hakları saklıdır.
İletişim: info@hamzadenizyilmaz.com.tr
Depo: [github.com/hamzadenizyilmaz/GIB-Framework](https://github.com/hamzadenizyilmaz/GIB-Framework)
