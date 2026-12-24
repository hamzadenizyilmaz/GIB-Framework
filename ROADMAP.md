# GIB Framework Yol Haritası (Roadmap)

Bu belge, **GIB Framework** platformunun **v7.5.0** sonrasında planlanan ürün, masaüstü uygulaması, mevzuat, entegrasyon ve altyapı gelişim aşamalarını hedef sürümler ve takvimlerle birlikte tanımlar.

> **Son güncelleme:** 24 Aralık 2026  
> **Güncel kararlı sürüm:** `v7.5.0` (Şema 8)  
> **Planlama dönemi:** Ocak 2027 – Mart 2028

---

## Genel Takvim Özeti

| Faz | Hedef Sürüm | Planlanan Dönem | Hedef Yayın Tarihi | Odak Alanı | Durum |
|---|---|---|---|---|---|
| Temel | **v7.5.0** | Aralık 2026 | **24 Aralık 2026** | e-Fatura/e-Arşiv ayrımı, canlı PK dizini, DB kargo kataloğu, Güvenlik Kalkanı & IP Erişimi | Tamamlandı |
| Faz 1 | **v7.6.0** | Ocak – Şubat 2027 | **15 Şubat 2027** | Canlı GİB kabul testleri, yerel PKCS#11 / Mali Mühür imzalama aracısı, otomatik PK eşitleme | Planlandı |
| Faz 2 | **v8.0.0** | Mart – Mayıs 2027 | **15 Mayıs 2027** | **GIB Framework Desktop** (Windows, macOS, Linux), USB akıllı kart imzalama, termal yazıcı & çevrimdışı çalışma | Planlandı |
| Faz 3 | **v8.1.0** | Haziran – Temmuz 2027 | **31 Temmuz 2027** | e-İrsaliye (UBL-TR 1.2), e-SMM, e-Müstahsil (e-MM) ve ticari fatura Kabul/Red yanıt iş akışı | Planlandı |
| Faz 4 | **v8.2.0** | Ağustos – Eylül 2027 | **30 Eylül 2027** | Dinamik kargo yönetim ekranı, yeni pazaryerleri, banka ekstresi eşleştirme ve muhasebe fiş aktarımı | Planlandı |
| Faz 5 | **v8.5.0** | Ekim – Aralık 2027 | **15 Aralık 2027** | Mobil uygulama (iOS/Android) ve PWA, çoklu şube/depo yönetimi, nakit akışı ve BI raporları | Planlandı |
| Faz 6 | **v9.0.0** | Ocak – Mart 2028 | **31 Mart 2028** | Docker/Kubernetes yüksek erişilebilirlik, OpenTelemetry gözlemlenebilirlik, SSO (OIDC/SAML) ve e-Defter hazırlığı | Planlandı |

---

## Tamamlanan Temel Sürüm

### v7.5.0 — 24 Aralık 2026 (Yayında)

- Bağımsız e-Fatura ve e-Arşiv portal oturum mimarisi, canlı GİB PK dizini eşitlemesi ve başarısızlıkta kapalı (fail-closed) belge türü yönlendirmesi.
- Birleşik **GİB Portal Belgeleri** ve **Gelen Faturalar** canlı sorgulama, 366 günlük e-Fatura taraması ve VUK m.230 sürekli doğrulamaları.
- Kargo taşıyıcı tanımlarının tamamen `dbo.CargoCarrierDefinitions` SQL Server tablosuna taşınması.
- `SecurityShield`, `IpAccess` ve salt yerel modda (`/f/...`) müşteri fatura bağlantısı istisnasının eksiksiz hale getirilmesi.
- `GIBFramework-Install-v7.5.0.sql` ve `GIBFramework-Update-v7.5.0.sql` (Şema 8) kurulum/yükseltme paketleri.

---

## Faz 1 — v7.6.0 (1 Ocak – 15 Şubat 2027)

### Canlı GİB Kabulü, Yerel Mali Mühür Köprüsü ve Otomatik PK Eşitleme

**Hedef tarih:** 15 Şubat 2027

1. **GİB Resmî Test Planı ve Canlı Geçiş Doğrulaması (1–20 Ocak 2027)**
   - e-Fatura Uygulaması Test Planı senaryolarının (Temel/Ticari fatura, iade, tevkifat, istisna, ihracat, zarf durum kodları `1000`–`1300`) uçtan uca kanıt arşiviyle doğrulanması.
   - GİB UBL-TR 1.2 XSD ve Schematron paketlerinin sürüm/özet doğrulamalı otomatik güncellenmesi.
2. **Yerel Akıllı Kart / Mali Mühür İmzalama Aracısı (`GIB Signer Agent`) (15 Ocak – 5 Şubat 2027)**
   - Tarayıcı tabanlı web panelinden yerel USB token (TÜBİTAK KamuSM Mali Mühür, AKİS, e-İmza / PKCS#11) ile güvenli XAdES-BES imzalama yapabilen hafif yerel köprü servisi.
   - Sadece `127.0.0.1` üzerinde, tek kullanımlık eşleştirme anahtarı ve imzalanacak özet onayıyla çalışan güvenli protokol.
   - İmza sertifikası geçerlilik süresi, CRL/OCSP iptal kontrolü ve zaman damgası (TSA) entegrasyonu.
3. **Zamanlanmış GİB PK Dizini İşçisi (1–15 Şubat 2027)**
   - Belirlenen aralıklarla (ör. saatlik) GİB PK listesini güncelleyen, eklenen/silinen mükellefleri fark kaydı olarak tutan ve kaynak erişim hatasında yöneticileri uyaran arka plan işçisi (`EFaturaDirectorySyncWorker`).
   - Özel Entegratör (SOAP/REST) bağdaştırıcıları için standart eklenti arayüzünün (`IEBelgeProvider`) yayınlanması.

---

## Faz 2 — v8.0.0 (16 Şubat – 15 Mayıs 2027)

### GIB Framework Desktop (Masaüstü Uygulaması)

**Hedef tarih:** 15 Mayıs 2027

Web paneli ve sunucu altyapısını tamamlayan, doğrudan donanım erişimi (Mali Mühür, termal yazıcı, barkod okuyucu) ve çevrimdışı çalışma kabiliyeti sunan resmî masaüstü istemcisi.

1. **Çekirdek Masaüstü Mimarisi ve Çoklu Platform Paketleme (16 Şubat – 15 Mart 2027)**
   - **Desteklenen platformlar:** Windows 10/11 (`win-x64`, `win-arm64` — MSIX ve NSIS kurulum paketi), macOS 13+ (Universal `.dmg`), Linux (`AppImage` ve `.deb`).
   - **Güvenli oturum ve çoklu sunucu profili:** Tek masaüstü uygulamasından birden fazla GIB Framework sunucusuna (ör. Canlı, Sandbox, farklı şirket kurulumları) geçiş; oturum anahtarlarının işletim sistemi kasasında (Windows Credential Manager, macOS Keychain, Linux Secret Service) saklanması.
   - **İmzalı otomatik güncelleme:** Sürüm denetimi, SHA-256 ve kod imzası doğrulamalı arka plan güncellemesi.
2. **Yerleşik Mali Mühür / e-İmza ve Donanım Köprüsü (16 Mart – 5 Nisan 2027)**
   - Harici eklenti kurulumuna gerek kalmadan masaüstü uygulaması içinden doğrudan USB Mali Mühür ve e-İmza (PKCS#11) sürücü tespiti, PIN doğrulaması ve toplu XAdES-BES fatura imzalama.
   - Donanım takılıp çıkarıldığında anlık durum bildirimi ve imza kuyruğu yönetimi.
3. **Doğrudan Yazıcı, Termal Kargo Etiketi ve Barkod Okuyucu Desteği (6–25 Nisan 2027)**
   - A4 faturalar ve 100×150 mm / 100×100 mm termal kargo barkod etiketleri (ZPL, TSPL, RAW ve sistem yazıcıları) için tarayıcı yazdırma penceresi açmadan tek tıkla sessiz yazdırma.
   - USB/Bluetooth barkod okuyucu ile sipariş doğrulama, kargo etiketi basma ve paketleme modu.
4. **Çevrimdışı (Offline-First) Taslak ve Sistem Tepsisi (26 Nisan – 15 Mayıs 2027)**
   - İnternet bağlantısı kesildiğinde şifreli yerel SQLite veritabanında fatura taslağı, cari ve ürün kaydı hazırlama; bağlantı geri geldiğinde çakışma denetimli otomatik eşitleme.
   - Sistem tepsisi (System Tray) modu: gelen yeni e-Fatura, yeni pazaryeri siparişi, kargo istisnası ve sertifika süre uyarıları için anlık masaüstü bildirimleri.
   - Tek tıkla yerel veritabanı yedekleme kısayolu ve yerel kanıt kasası (Evidence Vault) doğrulayıcı aracı.

---

## Faz 3 — v8.1.0 (16 Mayıs – 31 Temmuz 2027)

### Yeni GİB e-Belge Türleri ve Ticari Fatura Yanıtları

**Hedef tarih:** 31 Temmuz 2027

1. **e-İrsaliye (`DespatchAdvice` — UBL-TR 1.2) (16 Mayıs – 20 Haziran 2027)**
   - GİB `DESPATCH_ADVICE` posta kutusu dizini desteği ve sevkiyat/şoför/plaka/taşıyıcı VKN alanları (doğrudan `dbo.CargoCarrierDefinitions` ile bağlı).
   - Kargo gönderilerinden otomatik e-İrsaliye taslağı üretimi ve onaylı e-İrsaliyeden tek tıkla e-Fatura dönüştürme.
   - Gelen e-İrsaliyeler için **İrsaliye Yanıtı (`ReceiptAdvice`)** oluşturma (tam kabul, kısmi kabul, eksik/fazla/hasarlı miktar bildirimi).
2. **e-Serbest Meslek Makbuzu (e-SMM) ve e-Müstahsil Makbuzu (e-MM) (21 Haziran – 15 Temmuz 2027)**
   - e-SMM için gelir vergisi stopajı, KDV ve brüt/net hesaplama motoru, UBL-TR çıktısı ve özel PDF şablonu.
   - e-MM için zirai stopaj, borsa tescil ücreti, SGK ve mera fonu kesinti kalemleri.
3. **Ticari e-Fatura Kabul / Red İş Akışı (16–31 Temmuz 2027)**
   - Gelen **TİCARİ** senaryolu e-Faturalar için 8 günlük yasal süre geri sayımı, `ApplicationResponse` (KABUL / RED) zarfı üretimi ve son 48 saat kala otomatik uyarı bildirimleri.

---

## Faz 4 — v8.2.0 (1 Ağustos – 30 Eylül 2027)

### Dinamik Kargo Yönetimi, Yeni Pazaryerleri ve Muhasebe Ekosistemi

**Hedef tarih:** 30 Eylül 2027

1. **Panelden Dinamik Kargo Kataloğu Yönetimi (1–15 Ağustos 2027)**
   - `dbo.CargoCarrierDefinitions` tablosu için Platform Yöneticisi CRUD ekranı: kod değişikliği yapmadan yeni taşıyıcı ekleme, VKN/vergi dairesi/takip URL şablonu güncelleme, yetenek bayraklarını ve etkin/pasif durumunu yönetme.
   - Kargo maliyet mutabakat raporu: taşıyıcı fatura tutarı ile `ConfirmedPrice` / `ActualCost` fark analizi.
2. **Pazaryeri ve E-Ticaret Genişlemesi (16 Ağustos – 10 Eylül 2027)**
   - Trendyol, Hepsiburada ve n11 için iki yönlü iade/iptal senkronizasyonu ve otomatik iade faturası taslağı oluşturma.
   - Yeni entegrasyon modülleri: **Amazon Türkiye (SP-API)**, **Pazarama**, **İkas**, **Ticimax** ve **OpenCart**.
   - Entegrasyon sağlık panosu: geciken webhook, başarısız eşitleme ve yeniden deneme kuyruğu takibi.
3. **Banka Ekstresi Eşleştirme ve Muhasebe Fiş Aktarımı (11–30 Eylül 2027)**
   - Banka hesap hareketlerinin (MT940 / Excel / Açık Bankacılık API) içe aktarılması ve cari faturalarla otomatik tahsilat eşleştirme önerileri.
   - Vadesi yaklaşan ve geciken alacaklar için kurallı SMS / e-posta hatırlatma planlayıcısı.
   - **Logo, Mikro, Luca, Zirve ve Paraşüt** uyumlu muhasebe fiş ve mizan dışa aktarım şablonları.

---

## Faz 5 — v8.5.0 (1 Ekim – 15 Aralık 2027)

### Mobil Uygulama, Çoklu Şube/Depo ve Gelişmiş Analitik

**Hedef tarih:** 15 Aralık 2027

1. **Mobil Uygulama (iOS / Android) ve İleri Düzey PWA (1 Ekim – 10 Kasım 2027)**
   - Saha satış ve yöneticiler için mobil arayüz: hızlı fatura oluşturma, anlık PDF paylaşımı (WhatsApp/e-posta/SMS) ve karekod ile belge/kargo doğrulama.
   - Maker-Checker onay akışı için mobil anlık bildirim (push) ile fatura onaylama/reddetme.
2. **Çoklu Şube, Depo ve Seri/Önek Yönetimi (11–30 Kasım 2027)**
   - Firma içinde birden fazla şube/mağaza tanımı, şubeye özel fatura seri/önek havuzu ve kullanıcı-şube erişim kapsamı.
   - Depo bazlı stok takibi, depolar arası transfer ve kritik stok uyarıları.
3. **Gelişmiş Analitik ve Zamanlanmış Raporlar (1–15 Aralık 2027)**
   - Alacak/borç vade yaşlandırma raporu, dönemsel KDV ve gelir tahmini, ürün/kategori/kanal bazlı kârlılık analizi.
   - Yöneticilere haftalık veya aylık otomatik özet rapor (PDF + Excel) gönderimi.

---

## Faz 6 — v9.0.0 (1 Ocak – 31 Mart 2028)

### Bulut Ölçekleme, Gözlemlenebilirlik ve Kurumsal Uyum

**Hedef tarih:** 31 Mart 2028

1. **Konteyner ve Yüksek Erişilebilirlik (HA) (1–31 Ocak 2028)**
   - Resmî Linux/Windows Docker imajları ve Kubernetes Helm chart dağıtımları.
   - Çok düğümlü (multi-node) dağıtımlar için dağıtık önbellek/oturum desteği (Redis) ve dağıtık olay kuyruğu kilitleme (SQL `UPDLOCK`/`READPAST` + lider seçimi).
2. **Gözlemlenebilirlik ve Güvenlik İzleme (1–28 Şubat 2028)**
   - **OpenTelemetry** (izleme, metrikler, yapılandırılmış günlükler) ve Prometheus `/metrics` uç noktası.
   - Denetim izi ve Güvenlik Kalkanı olaylarının harici SIEM sistemlerine (Syslog / Webhook / OpenTelemetry) aktarımı.
3. **Kurumsal Kimlik, KVKK ve e-Defter Hazırlığı (1–31 Mart 2028)**
   - **OIDC ve SAML 2.0** ile kurumsal tek oturum açma (SSO — Microsoft Entra ID, Google Workspace, Keycloak).
   - KVKK uyumlu veri saklama politikaları, yasal saklama süresi (VUK 5 yıl / TTK 10 yıl) korumalı otomatik arşivleme ve kişisel veri anonimleştirme araçları.
   - Yevmiye ve kebir kayıtları için **e-Defter** ön hazırlık ve doğrulama dışa aktarımı.

---

## Sürümleme ve Planlama İlkeleri

- **Anlamsal Sürümleme (SemVer):** Geriye dönük uyumsuz şema veya API değişiklikleri yalnızca ana sürümlerde (`v8.0.0`, `v9.0.0`) yapılır; ara sürümler (`v7.6.0`, `v8.1.0`) geriye dönük uyumlu SQL yükseltme betikleriyle sunulur.
- **Mevzuat Önceliği:** Gelir İdaresi Başkanlığı (GİB) tarafından yayımlanan zorunlu kılavuz, XSD/Schematron veya vergi oranı değişiklikleri planlanan fazların önüne alınarak ara güvenlik/mevzuat yaması olarak yayınlanır.
- **Güvenlik ve Test Kapısı:** Her sürüm; sıfır derleme uyarısı, otomatik birim ve entegrasyon testleri, temiz kurulum + yükseltme SQL doğrulaması ve paket bütünlük (SHA-256) denetiminden geçmeden yayınlanmaz.
