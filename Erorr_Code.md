# GIB Framework Merkezi Hata Kodu Kataloğu (`Erorr_Code.md`)

> - **Sürüm:** 7.5.0
> - **Güncelleme Tarihi:** 2026-12-25
> - **Kaynak Kodu Eşitleme:** `GIBFramework/Models/Common/ErrorCatalog.cs`

> **Not:** Bu dosya adı proje talimatı gereği `Erorr_Code.md` olarak korunmuştur. Tüm çalışma zamanı kodları lokalizasyondan bağımsızdır; mevcut istemci kodları kırılmadan kanonik `GIBF-ALAN-NNN` kodlarına eşlenir.

## İçindekiler

| Elinizde ne var? | Nereye bakmalı? |
|---|---|
| API yanıtındaki alanın anlamı | [1. ProblemDetails Yanıt Sözleşmesi](#bolum-1) |
| `GIBF-…` ile başlayan kanonik kod | [2. Kanonik Hata Kodları](#bolum-2) |
| GİB, İZİBİZ veya SQL Server hatası | [3. Dış Sistem Eşlemesi](#bolum-3) |
| Çalışma zamanı kodu (ör. `INVOICE_STATE`) ve kaynak konumu | [4. Çalışma Zamanı Kodları](#bolum-4) |

> **İpucu:** Kodu `Ctrl+F` ile aratın. Bölüm 2 çözümü, Bölüm 4 koddaki yerini gösterir.

---

<a id="bolum-1"></a>

## 1. ProblemDetails Yanıt Sözleşmesi

API hata yanıtları `application/problem+json` biçiminde şu alanları taşır:

| Alan | Açıklama |
|---|---|
| `status` | HTTP durum kodu (401, 403, 404, 409, 422, 429, 502, 503, 500) |
| `code` | Geriye uyumlu çalışma zamanı hata kodu (ör. `IDEMPOTENCY_CONFLICT`, `VUK-230-004`) |
| `catalogCode` | Kanonik katalog kodu (ör. `GIBF-INV-002`, `GIBF-VAL-001`) |
| `title` | Kullanıcıya gösterilebilir maskeli Türkçe açıklama |
| `correlationId` ve `operationId` | İstek/izleme korelasyon kimlikleri |
| `retryable` | Yalnızca salt okunur (`GET`) ve kanıtlanmış geçici ağ/limit hatalarında `true`; yan etkili mali komutlarda her zaman `false` |
| `details` | Alan/kural doğrulama ayrıntıları (gizli veri veya ham dış istisna içermez) |

---

<a id="bolum-2"></a>

## 2. Kanonik Hata Kodları (`GIBF-ALAN-NNN`)

### Hızlı Bakış

Ayrıntı ve çözüm için koda tıklayın.

| Kod | Başlık | HTTP | Önem |
|---|---|---:|---|
| [`GIBF-AUTH-001`](#gibf-auth-001) | Oturum geçersiz veya süresi dolmuş | 401 | Warning |
| [`GIBF-AUTHZ-001`](#gibf-authz-001) | İşlem için gerekli yetki yok | 403 | Warning |
| [`GIBF-TENANT-001`](#gibf-tenant-001) | Firma veya profil bağlamı uyuşmuyor | 403 | High |
| [`GIBF-CFG-001`](#gibf-cfg-001) | Zorunlu bağlantı veya hesap ayarı eksik | 422 | Medium |
| [`GIBF-CFG-002`](#gibf-cfg-002) | Endpoint güvenlik veya doğrulama koşullarını karşılamıyor | 422 | High |
| [`GIBF-CFG-003`](#gibf-cfg-003) | Test/canlı ortamı veya hesap kimliği uyuşmuyor | 403 | High |
| [`GIBF-PRV-001`](#gibf-prv-001) | Sağlayıcı bu operasyonu desteklemiyor | 422 | Medium |
| [`GIBF-PRV-002`](#gibf-prv-002) | Sağlayıcı yanıtı beklenen sözleşmeyle uyuşmuyor | 502 | High |
| [`GIBF-PRV-003`](#gibf-prv-003) | Gönderim sonucu henüz doğrulanamıyor (mutabakat gerekli) | 409 | High |
| [`GIBF-NET-001`](#gibf-net-001) | Dış servis bağlantısı kurulamadı veya zaman aşımına uğradı | 503 | Medium |
| [`GIBF-DIR-001`](#gibf-dir-001) | Mükellef bilgisi doğrulanamadı | 422 | High |
| [`GIBF-DIR-002`](#gibf-dir-002) | Mükellef listesi veya PK etiketi güncelliği yetersiz | 503 | High |
| [`GIBF-INV-001`](#gibf-inv-001) | Mükerrer belge veya işlem tespit edildi | 409 | High |
| [`GIBF-INV-002`](#gibf-inv-002) | Aynı idempotency anahtarı farklı içerikle kullanıldı | 409 | High |
| [`GIBF-INV-003`](#gibf-inv-003) | Belge için istenen durum geçişi geçersiz | 422 | Medium |
| [`GIBF-INV-004`](#gibf-inv-004) | Belge başka bir işlem tarafından güncellendi | 409 | Medium |
| [`GIBF-VAL-001`](#gibf-val-001) | Alan veya alanlar arası doğrulama başarısız | 422 | Low |
| [`GIBF-CALC-001`](#gibf-calc-001) | Parasal toplamlar veya vergi hesapları tutarsız | 422 | High |
| [`GIBF-CALC-002`](#gibf-calc-002) | İşlem tarihi için doğrulanmış mali kural yok | 422 | High |
| [`GIBF-UBL-001`](#gibf-ubl-001) | UBL-TR XSD şema doğrulaması başarısız | 422 | High |
| [`GIBF-UBL-002`](#gibf-ubl-002) | Schematron veya UBL iş kuralı doğrulaması başarısız | 422 | High |
| [`GIBF-SIGN-001`](#gibf-sign-001) | Gerekli imzalama aracı veya sertifika kullanılamıyor | 422 | High |
| [`GIBF-SIGN-002`](#gibf-sign-002) | İmzalama işlemi tamamlanamadı | 422 | High |
| [`GIBF-SIGN-003`](#gibf-sign-003) | Sertifika veya hesap düzenleyici firma ile uyuşmuyor | 403 | High |
| [`GIBF-EFAT-001`](#gibf-efat-001) | e-Fatura işlemi dış sistem tarafından reddedildi | 422 | High |
| [`GIBF-EARS-001`](#gibf-ears-001) | e-Arşiv işlemi, iptali veya raporu hatalı | 422 | High |
| [`GIBF-ARCH-001`](#gibf-arch-001) | Arşiv içeriği bulunamadı veya erişilemiyor | 404 | Medium |
| [`GIBF-ARCH-002`](#gibf-arch-002) | Arşiv veya yedek içeriğinin bütünlüğü doğrulanamadı | 409 | Critical |
| [`GIBF-DB-001`](#gibf-db-001) | Veri işlemi eşzamanlılık veya bütünlük nedeniyle tamamlanamadı | 409 | High |
| [`GIBF-JOB-001`](#gibf-job-001) | Arka plan işi müdahale gerektiren duruma düştü | 422 | High |
| [`GIBF-IMPORT-001`](#gibf-import-001) | İçe veya dışa aktarılan kayıt sözleşmeye uymuyor | 422 | Low |
| [`GIBF-NOTIFY-001`](#gibf-notify-001) | Bildirim (e-posta / SMS) teslimi başarısız | 422 | Medium |
| [`GIBF-UPD-001`](#gibf-upd-001) | Güncelleme paketi veya şema sürümü doğrulanamadı | 422 | High |
| [`GIBF-SYS-001`](#gibf-sys-001) | Beklenmeyen uygulama hatası | 500 | Critical |

### Erişim ve Firma

#### GIBF-AUTH-001

**Oturum geçersiz veya süresi dolmuş**

- **Çözüm:** Yeniden giriş yapın; MFA veya parola değişikliği gerekiyorsa ilgili adımı tamamlayın.
- **Kategori:** Kimlik Doğrulama
- **HTTP:** 401 · **Önem:** Warning · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `UNAUTHORIZED`, `INVALID_CREDENTIALS`, `ACCOUNT_LOCKED`, `AUTH_LOGIN_FAILED`, `AUTH_LOGIN_LOCKED`, `AUTH_NO_SUBJECT`, `TOTP_REQUIRED`, `PASSWORD_CHANGE_REQUIRED` (+1)
- **Test kimliği:** `TC-ERR-AUTH`

#### GIBF-AUTHZ-001

**İşlem için gerekli yetki yok**

- **Çözüm:** Yetkili rol/politika ve IP erişim kurallarını yönetici ile doğrulayın.
- **Kategori:** Yetkilendirme
- **HTTP:** 403 · **Önem:** Warning · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `ACCESS_DENIED`, `MAKER_CHECKER`, `IP_ACCESS_DENIED`, `TENANT_IP_ACCESS_DENIED`, `IP_ACCESS_ADMIN_REQUIRED`, `SELF_BAN_FORBIDDEN`, `ONLY_LOCAL_LOCKOUT`, `AUDIT_PLATFORM_SCOPE` (+2)
- **Test kimliği:** `TC-ERR-AUTHZ`

#### GIBF-TENANT-001

**Firma veya profil bağlamı uyuşmuyor**

- **Çözüm:** Aktif firma seçimini ve ilgili sağlayıcı profilinin firma VKN/TCKN eşleşmesini kontrol edin.
- **Kategori:** Firma İzolasyonu
- **HTTP:** 403 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `TENANT_REQUIRED`, `TENANT_INACTIVE`, `TENANT_OVERRIDE`, `GIB_PORTAL_TAXID_MISMATCH`, `PROFILE_SCOPE_MISMATCH`
- **Test kimliği:** `TC-ERR-TENANT`

[↑ Hızlı Bakış](#bolum-2)

### Yapılandırma

#### GIBF-CFG-001

**Zorunlu bağlantı veya hesap ayarı eksik**

- **Çözüm:** API Profili veya ilgili sistem ayarları ekranından zorunlu alanları tamamlayın.
- **Kategori:** Yapılandırma
- **HTTP:** 422 · **Önem:** Medium · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `SETTINGS_INVALID`, `SYSTEM_SETTINGS_INVALID`, `GIB_PORTAL_CREDENTIALS`, `EFATURA_PORTAL_CREDENTIALS`, `CARGO_CREDENTIALS_MISSING`, `KARGONOMI_NOT_CONFIGURED`, `KARGONOMI_TOKEN_MISSING`, `NETGSM_NOT_CONFIGURED` (+1)
- **Test kimliği:** `TC-ERR-CFG`

#### GIBF-CFG-002

**Endpoint güvenlik veya doğrulama koşullarını karşılamıyor**

- **Çözüm:** Yalnızca HTTPS üzerinden doğrulanmış resmî sağlayıcı adreslerini kullanın; adres değişikliğinde parolayı yeniden girin.
- **Kategori:** Yapılandırma Güvenliği
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVALID_URL`, `BACKUP_SSRF_BLOCKED`, `BACKUP_ENDPOINT`, `PROVIDER_ENDPOINT_DISALLOWED`, `PROFILE_HOST_SECRET_RESET_REQUIRED`
- **Test kimliği:** `TC-ERR-CFG`

#### GIBF-CFG-003

**Test/canlı ortamı veya hesap kimliği uyuşmuyor**

- **Çözüm:** Profil ortamı (Test/Canlı) ile belge/oturum ortamının birebir aynı olduğundan emin olun.
- **Kategori:** Ortam Ayrımı
- **HTTP:** 403 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `GIB_PORTAL_ENVIRONMENT`, `GIB_PORTAL_PRODUCTION_DISABLED`, `GIB_PORTAL_TEST_ISSUANCE_DISABLED`, `EFATURA_PORTAL_TEST_ISSUANCE_DISABLED`, `EFATURA_PROD_REQUIRES_CERT`, `PROFILE_ENVIRONMENT_MISMATCH`
- **Test kimliği:** `TC-ERR-CFG`

[↑ Hızlı Bakış](#bolum-2)

### Sağlayıcı ve Ağ

#### GIBF-PRV-001

**Sağlayıcı bu operasyonu desteklemiyor**

- **Çözüm:** Sağlayıcı yetenek matrisini inceleyin ve bu işlem için yetkili kanalı kullanın.
- **Kategori:** Sağlayıcı Yeteneği
- **HTTP:** 422 · **Önem:** Medium · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `PROVIDER_OPERATION_UNSUPPORTED`, `GIB_PORTAL_UNSUPPORTED`, `CARGO_CONFIRM_UNSUPPORTED`, `EFATURA_PORTAL_SIGN_EXTERNAL`, `CANCEL_VIA_GIB_PORTAL`, `SEND_CHANNEL`
- **Test kimliği:** `TC-ERR-PRV`

#### GIBF-PRV-002

**Sağlayıcı yanıtı beklenen sözleşmeyle uyuşmuyor**

- **Çözüm:** Oturumu yenileyin, sağlayıcı yanıt kaydını inceleyin ve belge durumunu sorgulamadan yeniden göndermeyin.
- **Kategori:** Sağlayıcı Sözleşmesi
- **HTTP:** 502 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `GIB_PORTAL_ERROR`, `GIB_PORTAL_SESSION_EXPIRED`, `GIB_PORTAL_NOT_CONNECTED`, `EFATURA_PORTAL_NOT_CONNECTED`, `GIB_PORTAL_EVIDENCE_INVALID`, `IZIBIZ_SOAP_FAULT`, `IZIBIZ_CONTRACT_ERROR`
- **Test kimliği:** `TC-ERR-PRV`

#### GIBF-PRV-003

**Gönderim sonucu henüz doğrulanamıyor (mutabakat gerekli)**

- **Çözüm:** Yeni belge veya ETTN üretmeyin; mevcut ETTN ile durum sorgulayıp mutabakatı tamamlayın.
- **Kategori:** Mutabakat
- **HTTP:** 409 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `GIB_PORTAL_DRAFT_RECONCILIATION`, `GIB_PORTAL_RECONCILIATION`, `EFATURA_PORTAL_DRAFT_RECONCILIATION`, `PROVIDER_RESULT_AMBIGUOUS`
- **Test kimliği:** `TC-ERR-PRV`

#### GIBF-NET-001

**Dış servis bağlantısı kurulamadı veya zaman aşımına uğradı**

- **Çözüm:** Ağ erişimini ve servis durumunu kontrol edin; salt okunur sorgular güvenle tekrarlanabilir.
- **Kategori:** Ağ ve Erişim
- **HTTP:** 503 · **Önem:** Medium · **Geçici:** Evet · **Güvenli otomatik tekrar:** Yalnız GET
- **Çalışma zamanı kodları:** `PROVIDER_UNAVAILABLE`, `NETWORK`, `TIMEOUT`, `CRAWL_RATE_LIMITED`
- **Test kimliği:** `TC-ERR-NET`

[↑ Hızlı Bakış](#bolum-2)

### Mükellef Dizini

#### GIBF-DIR-001

**Mükellef bilgisi doğrulanamadı**

- **Çözüm:** Alıcının e-Fatura mükellefiyetini güncel GİB PK dizininden yeniden sorgulayın.
- **Kategori:** Mükellef Dizini
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `EFATURA_BUYER_NOT_REGISTERED`, `EFATURA_ONLY`, `INVOICE_ROUTE_CHANGED`
- **Test kimliği:** `TC-ERR-DIR`

#### GIBF-DIR-002

**Mükellef listesi veya PK etiketi güncelliği yetersiz**

- **Çözüm:** GİB PK listesini eşitleyip güncel ve tekil alıcı posta kutusu etiketini seçin.
- **Kategori:** Mükellef Dizini
- **HTTP:** 503 · **Önem:** High · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `EFATURA_ALIAS`, `EFATURA_DIRECTORY_STALE`, `EFATURA_DIRECTORY_MISSING`
- **Test kimliği:** `TC-ERR-DIR`

[↑ Hızlı Bakış](#bolum-2)

### Belge ve Doğrulama

#### GIBF-INV-001

**Mükerrer belge veya işlem tespit edildi**

- **Çözüm:** Mevcut belgeyi kontrol edin; aynı işlem için ikinci bir belge oluşturmayın.
- **Kategori:** Belge Bütünlüğü
- **HTTP:** 409 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_DUPLICATE`, `INVOICE_NUMBER_DUPLICATE`, `INCOMING_DUPLICATE`, `ORDER_ALREADY_INVOICED`, `ORDER_DUPLICATE`, `ORDER_CARGO_EXISTS`
- **Test kimliği:** `TC-ERR-INV`

#### GIBF-INV-002

**Aynı idempotency anahtarı farklı içerikle kullanıldı**

- **Çözüm:** Yeni bir belge düzenliyorsanız yeni bir benzersiz Idempotency-Key üretin.
- **Kategori:** Idempotency
- **HTTP:** 409 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `IDEMPOTENCY_CONFLICT`, `IDEMPOTENCY_KEY_REQUIRED`
- **Test kimliği:** `TC-ERR-INV`

#### GIBF-INV-003

**Belge için istenen durum geçişi geçersiz**

- **Çözüm:** Belgenin güncel durumunu yenileyin ve bu duruma izin verilen iş akışını kullanın.
- **Kategori:** Durum Makinesi
- **HTTP:** 422 · **Önem:** Medium · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_STATE`, `INVOICE_EDIT_LOCKED`, `INVOICE_NOT_ISSUED`, `DOC_STATUS_TRANSITION`, `INCOMING_STATE`, `INCOMING_ALREADY_DECIDED`, `EFATURA_PORTAL_STATE`, `GIB_PORTAL_ALREADY_SIGNED` (+1)
- **Test kimliği:** `TC-ERR-INV`

#### GIBF-INV-004

**Belge başka bir işlem tarafından güncellendi**

- **Çözüm:** Belgeyi sunucudan yeniden yükleyip değişikliklerinizi güncel sürüm üzerinde tekrar uygulayın.
- **Kategori:** Eşzamanlılık
- **HTTP:** 409 · **Önem:** Medium · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_CONCURRENCY`, `OPERATION_IN_PROGRESS`
- **Test kimliği:** `TC-ERR-INV`

#### GIBF-VAL-001

**Alan veya alanlar arası doğrulama başarısız**

- **Çözüm:** İşaretli alan hatalarını düzeltip işlemi yeniden gönderin.
- **Kategori:** Doğrulama
- **HTTP:** 422 · **Önem:** Low · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_VALIDATION`, `CUSTOMER_TAX_ID`, `CUSTOMER_TAX_ID_CHANGE`, `VKN_CHECKSUM`, `TCKN_CHECKSUM`, `VUK-230-001`, `VUK-230-002`, `VUK-230-003` (+13)
- **Test kimliği:** `TC-ERR-VAL`

#### GIBF-CALC-001

**Parasal toplamlar veya vergi hesapları tutarsız**

- **Çözüm:** Satır miktar, birim fiyat, iskonto, KDV/tevkifat oranları ve döviz kuru bilgilerini kontrol edin.
- **Kategori:** Finansal Doğruluk
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_TAX`, `INVOICE_EXCHANGE_RATE`, `INTEGRATION_TOTAL_MISMATCH`, `LEDGER_AMOUNT`, `LEDGER_SCALE`, `ORDER_DISCOUNT`, `PRODUCT_EXEMPTION`
- **Test kimliği:** `TC-ERR-CALC`

#### GIBF-CALC-002

**İşlem tarihi için doğrulanmış mali kural yok**

- **Çözüm:** Mevzuat & Uyum ekranından yürürlük tarihli kuralların onaylandığını doğrulayın.
- **Kategori:** Mevzuat Kuralları
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `RULE_NOT_REVIEWED`, `RULE_RETIRED`, `EFFECTIVE_PERIOD_INVALID`, `INVOICE_PAPER`
- **Test kimliği:** `TC-ERR-CALC`

[↑ Hızlı Bakış](#bolum-2)

### UBL ve İmzalama

#### GIBF-UBL-001

**UBL-TR XSD şema doğrulaması başarısız**

- **Çözüm:** Üretilen UBL-TR XML belgesindeki şema ihlallerini ayrıntı listesinden giderin.
- **Kategori:** UBL Doğrulama
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `UBL_INVALID`, `XML_EMPTY`, `XML_INVALID`, `XML_EMPTY_ROOT`, `XML_INVOICE_INCOMPLETE`, `INCOMING_XML`
- **Test kimliği:** `TC-ERR-UBL`

#### GIBF-UBL-002

**Schematron veya UBL iş kuralı doğrulaması başarısız**

- **Çözüm:** GİB Schematron iş kuralı uyarılarını giderin ve şema paketinin güncel olduğundan emin olun.
- **Kategori:** UBL Doğrulama
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `UBL_SCHEMATRON_FAILED`, `QR_NO_NUMBER`
- **Test kimliği:** `TC-ERR-UBL`

#### GIBF-SIGN-001

**Gerekli imzalama aracı veya sertifika kullanılamıyor**

- **Çözüm:** Mali Mühür / e-İmza sertifikasının kurulu, erişilebilir ve geçerli olduğunu doğrulayın.
- **Kategori:** İmzalama
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `CERTIFICATE_NOT_CONFIGURED`, `SIGN_CERT_NOT_CONFIGURED`, `SIGN_CERT_NOT_FOUND`, `SIGN_NO_KEY`, `SIGN_NO_PRIVATE_KEY`, `SIGN_PKCS11_UNSUPPORTED`
- **Test kimliği:** `TC-ERR-SIGN`

#### GIBF-SIGN-002

**İmzalama işlemi tamamlanamadı**

- **Çözüm:** İmzalama veya SMS onay adımını hata açıklamasına göre yeniden deneyin.
- **Kategori:** İmzalama
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INVOICE_SIGN_FAILED`, `SIGN_ALREADY_SIGNED`, `SIGN_NO_EXTENSION`, `GIB_PORTAL_SMS_CODE`, `GIB_PORTAL_SMS_EXPIRED`, `GIB_PORTAL_SMS_INVALID`, `GIB_PORTAL_TEST_NO_SMS`
- **Test kimliği:** `TC-ERR-SIGN`

#### GIBF-SIGN-003

**Sertifika veya hesap düzenleyici firma ile uyuşmuyor**

- **Çözüm:** Yalnızca belgeyi düzenleyen firmanın kendi Mali Mühür / sertifikasını kullanın.
- **Kategori:** İmza Güvenliği
- **HTTP:** 403 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `SIGN_CERT_TAXID_MISMATCH`, `GIB_PORTAL_IDENTITY`
- **Test kimliği:** `TC-ERR-SIGN`

[↑ Hızlı Bakış](#bolum-2)

### e-Fatura ve e-Arşiv

#### GIBF-EFAT-001

**e-Fatura işlemi dış sistem tarafından reddedildi**

- **Çözüm:** GİB/sağlayıcı ret gerekçesini inceleyip gerekli düzeltme veya yeni fatura akışını yürütün.
- **Kategori:** e-Fatura
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `EFATURA_PORTAL_LOGIN_FAILED`, `EFATURA_REJECTED`
- **Test kimliği:** `TC-ERR-EFAT`

#### GIBF-EARS-001

**e-Arşiv işlemi, iptali veya raporu hatalı**

- **Çözüm:** e-Arşiv süre (8 gün) ve portal/rapor kurallarını kontrol edin.
- **Kategori:** e-Arşiv
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `GIB_PORTAL_LOGIN_FAILED`, `GIB_PORTAL_CANCEL_WINDOW`, `CANCEL_WINDOW_EXCEEDED`, `CANCEL_FAILED`, `CANCEL_REASON`
- **Test kimliği:** `TC-ERR-EARS`

[↑ Hızlı Bakış](#bolum-2)

### Arşiv, Veritabanı ve İşler

#### GIBF-ARCH-001

**Arşiv içeriği bulunamadı veya erişilemiyor**

- **Çözüm:** Belgenin imzalandığını/üretildiğini ve kanıt kasası erişimini kontrol edin.
- **Kategori:** Belge Arşivi
- **HTTP:** 404 · **Önem:** Medium · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `NOT_FOUND`, `GIB_DOCUMENT_NOT_AVAILABLE`, `GIB_PDF_UNAVAILABLE`, `CARGO_LABEL_UNAVAILABLE`, `CARGO_LABEL_DRAFT`
- **Test kimliği:** `TC-ERR-ARCH`

#### GIBF-ARCH-002

**Arşiv veya yedek içeriğinin bütünlüğü doğrulanamadı**

- **Çözüm:** Dosya/arşiv bütünlüğünü denetleyin; bozuk veya değiştirilmiş arşivi geri yüklemeyin.
- **Kategori:** Bütünlük
- **HTTP:** 409 · **Önem:** Critical · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `GIB_PORTAL_EVIDENCE`, `BACKUP_INTEGRITY_FAILED`, `BACKUP_DECRYPT_FAILED`, `BACKUP_MANIFEST_INVALID`, `BACKUP_MANIFEST_MISSING`, `BACKUP_PATH_TRAVERSAL`, `BACKUP_ZIP_BOMB_LIMIT`, `BACKUP_ARCHIVE_TOO_MANY_ENTRIES`
- **Test kimliği:** `TC-ERR-ARCH`

#### GIBF-DB-001

**Veri işlemi eşzamanlılık veya bütünlük nedeniyle tamamlanamadı**

- **Çözüm:** Veritabanı hazırlık durumunu (`/health/ready`) ve şema sürümünü doğrulayın.
- **Kategori:** Veritabanı
- **HTTP:** 409 · **Önem:** High · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `DATABASE_NOT_READY`, `DB_INTEGRITY_51000`, `DB_INTEGRITY_51050`, `SNAPSHOT_STALE`
- **Test kimliği:** `TC-ERR-DB`

#### GIBF-JOB-001

**Arka plan işi müdahale gerektiren duruma düştü**

- **Çözüm:** Kuyruk / İşler ekranından başarısız kaydın nedenini inceleyip güvenli yeniden işleme uygulayın.
- **Kategori:** Arka Plan İşleri
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `JOB_DEAD_LETTER`, `RESTORE_MERGE_CONFIRMATION`, `RESTORE_SCOPE`, `BACKUP_EMPTY`, `BACKUP_NO_TABLES`
- **Test kimliği:** `TC-ERR-JOB`

[↑ Hızlı Bakış](#bolum-2)

### Aktarım, Bildirim, Güncelleme ve Sistem

#### GIBF-IMPORT-001

**İçe veya dışa aktarılan kayıt sözleşmeye uymuyor**

- **Çözüm:** Filtreyi daraltın veya dosya biçimi ve satır sınırlarını kontrol edin.
- **Kategori:** Aktarım
- **HTTP:** 422 · **Önem:** Low · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `EXPORT_LIMIT`, `EXPORT_CHANGED`, `ZIP_LIMIT`, `INCOMING_SIZE`, `LOGO_EMPTY`, `LOGO_SIZE`, `LOGO_TYPE`
- **Test kimliği:** `TC-ERR-IMPORT`

#### GIBF-NOTIFY-001

**Bildirim (e-posta / SMS) teslimi başarısız**

- **Çözüm:** SMTP/Netgsm ayarlarını ve alıcı iletişim bilgisini doğrulayıp yalnızca bildirimi yeniden deneyin.
- **Kategori:** İletişim
- **HTTP:** 422 · **Önem:** Medium · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `MESSAGING_INVALID`, `MESSAGING_TEST`, `INVOICE_LINK_CODE_FAILED`, `INVOICE_LINK_CODE_LOCKED`
- **Test kimliği:** `TC-ERR-NOTIFY`

#### GIBF-UPD-001

**Güncelleme paketi veya şema sürümü doğrulanamadı**

- **Çözüm:** Paket SHA-256 özetini ve hedef şema uyumluluğunu doğrulayın.
- **Kategori:** Dağıtım ve Güncelleme
- **HTTP:** 422 · **Önem:** High · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `UPDATE_CHECKSUM_INVALID`, `SNAPSHOT_DIFF`, `SNAPSHOT_NOT_APPROVED`
- **Test kimliği:** `TC-ERR-UPD`

#### GIBF-SYS-001

**Beklenmeyen uygulama hatası**

- **Çözüm:** CorrelationId ile sunucu günlüklerini inceleyin; destek paketi oluştururken sırların maskelendiğini doğrulayın.
- **Kategori:** Sistem
- **HTTP:** 500 · **Önem:** Critical · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Çalışma zamanı kodları:** `INTERNAL_ERROR`, `PDF_ENCODING`, `PDF_GLYPH`
- **Test kimliği:** `TC-ERR-SYS`

[↑ Hızlı Bakış](#bolum-2)

---

<a id="bolum-3"></a>

## 3. Dış Sistem ve GİB / İZİBİZ Hata Kodu Eşlemesi

### GİB e-Fatura (Ek-2)

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `1163` (Mükerrer Fatura) | `INVOICE_DUPLICATE` | `GIBF-INV-001` | Aynı ETTN veya belge numarası GİB'de zaten kayıtlı; tekrar göndermeyin, durum sorgulayın. |
| `1110`–`1199` (Şema/Schematron/İmza Ret) | `UBL_INVALID` / `EFATURA_REJECTED` | `GIBF-UBL-001` / `GIBF-EFAT-001` | Zarf/UBL/XAdES doğrulaması GİB tarafından reddedildi; yeni taslakla düzeltin. |
| `1200`–`1220` (İşleniyor / Kuyrukta) | Durum: `Sent` (Hata değil) | - | Başarısızlık değildir; `getApplicationResponse` / durum sorgusuyla takip edilir. |
| `1300` (Başarıyla Tamamlandı) | Durum: `Delivered` | - | Zarf alıcı PK'ya teslim edildi; ticari kabul/ret ayrı izlenir. |

### GİB e-Arşiv Portal

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `Oturum zamanaşımına uğradı` (`type=4`) | `GIB_PORTAL_SESSION_EXPIRED` | `GIBF-PRV-002` | Portal oturumu sonlandı; kullanıcı yeniden giriş yapmalıdır. |
| `java.lang.NullPointerException` (`hourlySearchInterval` eksik) | `GIB_PORTAL_ERROR` | `GIBF-PRV-002` | İstemci `hourlySearchInterval=NONE` ile önler; devam ederse GİB portal kesintisi kontrol edilir. |

### GİB e-Fatura Portal (Canlı)

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| Şifre ile canlı giriş denemesi | `EFATURA_PROD_REQUIRES_CERT` | `GIBF-CFG-003` | Canlı `portal.efatura.gov.tr` Mali Mühür / e-İmza gerektirir. |

### İZİBİZ SOAP (`AuthenticationWS`/`EInvoiceWS`/`EFaturaArchive`)

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| SOAP Fault / `ERROR_SHORT_DES` | `IZIBIZ_SOAP_FAULT` | `GIBF-PRV-002` | Hata kodu ve maskeli açıklama gösterilir; zaman aşımında mutabakat yapılır. |

### SQL Server Tetikleyici

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `51002` (`TR_Invoices_Immutable`) | `DB_INTEGRITY_51002` | `GIBF-DB-001` | İmzalanmış mali belgenin içeriği, ETTN veya belge numarası değiştirilemez. |

### SQL Server RLS

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `51050` / `51053` / `51054` | `DB_INTEGRITY_51050` | `GIBF-DB-001` | Satır düzeyi güvenlik politikası (`TenantIsolation`) yetki veya şema doğrulama hatası. |

---

<a id="bolum-4"></a>

## 4. Kaynak Kodundan Çıkarılan Tüm Çalışma Zamanı Kodları (256 Benzersiz Kod)

Kodlar konuya göre gruplanmış, grup içinde alfabetik sıralanmıştır.

| Grup | Kod Sayısı | Kod Önekleri |
|---|---:|---|
| [Kimlik, Oturum ve Kullanıcı](#kod-kimlik) | 35 | ACCOUNT_…, API_…, AUTH_…, INVALID_…, PASSWORD_…, TOKEN_…, TOTP_…, USER_… |
| [Güvenlik ve Erişim](#kod-guvenlik) | 15 | ACCESS_…, AUDIT_…, CRAWL_…, IP_…, MAKER_…, METHOD_…, ONLY_…, SCANNER_…, SCRAPER_…, SECURITY_…, SELF_…, WEBCOPY_…, WEBHOOK_… |
| [Firma (Kiracı)](#kod-firma) | 10 | TENANT_… |
| [GİB e-Arşiv Portal ve GİB Belgeleri](#kod-gib) | 26 | GIB_… |
| [GİB e-Fatura](#kod-efatura) | 10 | EFATURA_… |
| [Fatura ve İptal](#kod-fatura) | 22 | CANCEL_…, IDEMPOTENCY_…, INVOICE_… |
| [Gelen Fatura](#kod-gelen) | 6 | INCOMING_… |
| [Belge No, UBL/XML, İmza ve PDF](#kod-belge) | 22 | CERTIFICATE_…, DOCNO_…, DOC_…, ETTN_…, PDF_…, QR_…, SIGN_…, UBL_…, XML_… |
| [Sipariş, Cari ve Ürün](#kod-siparis) | 19 | CATALOG_…, CUSTOMER_…, LEDGER_…, ORDER_…, PRODUCT_… |
| [Kargo](#kod-kargo) | 22 | CARGO_…, KARGONOMI_… |
| [Entegrasyon](#kod-entegrasyon) | 7 | INTEGRATION_… |
| [Mevzuat Kuralları ve Vergi Daireleri](#kod-mevzuat) | 20 | EFFECTIVE_…, RULE_…, SNAPSHOT_…, TAX_… |
| [Mesajlaşma, Şablon ve Duyuru](#kod-mesaj) | 8 | ANNOUNCEMENT_…, INVALID_…, MESSAGING_…, NETGSM_…, SEND_…, TEMPLATE_… |
| [Yedekleme ve Geri Yükleme](#kod-yedek) | 19 | BACKUP_…, RESTORE_… |
| [Sistem, Ayarlar ve Dışa Aktarım](#kod-sistem) | 15 | DATABASE_…, DATE_…, EXPORT_…, INTERNAL_…, INVALID_…, LOGO_…, NOT_…, OPERATION_…, PROVIDER_…, SETTINGS_…, SYSTEM_…, ZIP_… |

<a id="kod-kimlik"></a>

### Kimlik, Oturum ve Kullanıcı (35)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `ACCOUNT_LOCKED` | `GIBFramework/Controllers/AuthController.cs:L27` | 1 | `LoginOutcome.LockedOut => Problem(StatusCodes.Status423Locked, "ACCOUNT_LOCKED", "Hesap geçici olarak kilitlen` |
| `API_KEY_EXPIRY` | `GIBFramework/Services/Auth/ApiKeys.cs:L129` | 1 | `throw new ValidationFailedException("API_KEY_EXPIRY", $"Güvenlik politikası gereği API anahtarı en fazla {maxD` |
| `API_KEY_ROLES` | `GIBFramework/Services/Auth/ApiKeys.cs:L123` | 1 | `throw new ValidationFailedException("API_KEY_ROLES", "API anahtarına bu roller verilemez.", invalid);` |
| `AUTH_LOGIN_FAILED` | `GIBFramework/Services/Auth/AuthService.cs:L53` | 3 | `await AuditAsync(user, "AUTH_LOGIN_FAILED", userCode, "Failure", "Kullanıcı yok veya pasif", ct);` |
| `AUTH_LOGIN_IP_DENIED` | `GIBFramework/Services/Auth/AuthService.cs:L100` | 1 | `await AuditAsync(user, "AUTH_LOGIN_IP_DENIED", user.UserCode, "Failure", "Firma IP kuralı erişimi engelledi.",` |
| `AUTH_LOGIN_LOCKED` | `GIBFramework/Services/Auth/AuthService.cs:L71` | 1 | `await AuditAsync(user, "AUTH_LOGIN_LOCKED", user.UserCode, "Failure", "Hesap kilitli", ct);` |
| `AUTH_LOGIN_SUCCESS` | `GIBFramework/Services/Auth/AuthService.cs:L114` | 1 | `await AuditAsync(user, "AUTH_LOGIN_SUCCESS", user.UserCode, "Success", null, ct);` |
| `AUTH_LOGOUT` | `GIBFramework/Services/Auth/AuthService.cs:L143` | 1 | `await AuditAsync(user, "AUTH_LOGOUT", user.UserCode, "Success", null, ct);` |
| `AUTH_NO_SUBJECT` | `GIBFramework/Base/Extensions/ClaimsPrincipalExtensions.cs:L13` | 1 | `?? throw new ForbiddenOperationException("AUTH_NO_SUBJECT", "Kullanıcı kimliği (sub) bulunamadı.");` |
| `AUTH_PASSWORD_CHANGED` | `GIBFramework/Services/Auth/AuthService.cs:L134` | 1 | `await AuditAsync(user, "AUTH_PASSWORD_CHANGED", user.UserCode, "Success", null, ct);` |
| `AUTH_TOTP_ENABLED` | `GIBFramework/Services/Auth/AuthService.cs:L177` | 1 | `await AuditAsync(user, "AUTH_TOTP_ENABLED", user.UserCode, "Success", null, ct);` |
| `INVALID_CREDENTIALS` | `GIBFramework/Controllers/AuthController.cs:L28` | 1 | `_ => Problem(StatusCodes.Status401Unauthorized, "INVALID_CREDENTIALS", "Kullanıcı kodu veya şifre hatalı."),` |
| `PASSWORD_CHANGE_REQUIRED` | `GIBFramework/Middleware/PasswordChangeMiddleware.cs:L18` | 1 | `await RejectAsync(context, "PASSWORD_CHANGE_REQUIRED", "Devam etmeden önce şifrenizi değiştirmelisiniz.");` |
| `PASSWORD_POLICY` | `GIBFramework/Services/Auth/AuthService.cs:L188` | 1 | `throw new ValidationFailedException("PASSWORD_POLICY", "Şifre politikaya uymuyor.", errors);` |
| `PASSWORD_RESET_REQUESTED` | `GIBFramework/Services/Auth/PasswordResetRequests.cs:L99` | 1 | `new AuditEntry("PASSWORD_RESET_REQUESTED", "User", user.UserCode, "Success", new { ip = request.Ip }), null, c` |
| `PASSWORD_WRONG` | `GIBFramework/Services/Auth/AuthService.cs:L129` | 1 | `throw new ForbiddenOperationException("PASSWORD_WRONG", "Mevcut şifre hatalı.");` |
| `TOKEN_ROLE` | `GIBFramework/Services/Auth/TokenService.cs:L47` | 1 | `throw new ValidationFailedException("TOKEN_ROLE", "Tanımsız rol.", unknown);` |
| `TOTP_ALREADY_ENABLED` | `GIBFramework/Services/Auth/AuthService.cs:L151` | 1 | `throw new DomainException("TOTP_ALREADY_ENABLED", "İki adımlı doğrulama zaten etkin.");` |
| `TOTP_INVALID` | `GIBFramework/Services/Auth/AuthService.cs:L171` | 1 | `?? throw new ValidationFailedException("TOTP_INVALID", "Doğrulama kodu hatalı.", []);` |
| `TOTP_NOT_STARTED` | `GIBFramework/Services/Auth/AuthService.cs:L167` | 1 | `throw new DomainException("TOTP_NOT_STARTED", "Önce iki adımlı doğrulama kurulumunu başlatın.");` |
| `TOTP_REQUIRED` | `GIBFramework/Controllers/AuthController.cs:L26` | 1 | `LoginOutcome.TotpRequired => Problem(StatusCodes.Status401Unauthorized, "TOTP_REQUIRED", "İki adımlı doğrulama` |
| `USER_CODE` | `GIBFramework/Services/Auth/UserAdminService.cs:L39` | 1 | `throw new ValidationFailedException("USER_CODE", "Kullanıcı kodu 3-50 karakter; harf, rakam, nokta, tire veya ` |
| `USER_CONCURRENCY` | `GIBFramework/DAL/Identity/UserRepository.cs:L101` | 1 | `?? throw new ConflictException("USER_CONCURRENCY", "Kullanıcı bilgileri değişti. İşlemi yeniden deneyin.");` |
| `USER_CREATED` | `GIBFramework/Services/Auth/UserAdminService.cs:L306` | 1 | `await audit.AppendSystemAsync(tenant.Id, new AuditEntry("USER_CREATED", "User", owner.UserCode, Data: new { ow` |
| `USER_EMAIL` | `GIBFramework/Services/Auth/UserAdminService.cs:L134` | 1 | `: throw new ValidationFailedException("USER_EMAIL", "Geçerli bir e-posta adresi girin.", []);` |
| `USER_EXISTS` | `GIBFramework/DAL/Identity/UserRepository.cs:L84` | 1 | `throw new ConflictException("USER_EXISTS", $"'{user.UserCode}' kullanıcı kodu zaten kullanılıyor.");` |
| `USER_PHONE` | `GIBFramework/Services/Auth/UserAdminService.cs:L146` | 1 | `: throw new ValidationFailedException("USER_PHONE", "Geçerli bir cep telefonu girin (5XX XXX XX XX).", []);` |
| `USER_RANK` | `GIBFramework/Services/Auth/UserAdminService.cs:L213` | 1 | `throw new ForbiddenOperationException("USER_RANK", "Kendi yetki seviyenizdeki veya üstündeki bir kullanıcıyı d` |
| `USER_REQUIRED` | `GIBFramework/Contracts/ITenantContext.cs:L21` | 1 | `string RequireUser() => UserId ?? throw new ForbiddenOperationException("USER_REQUIRED", "Bu işlem için kullan` |
| `USER_ROLES` | `GIBFramework/Services/Auth/UserAdminService.cs:L174` | 1 | `throw new ValidationFailedException("USER_ROLES", "Tanımsız rol.", unknown);` |
| `USER_ROLE_ESCALATION` | `GIBFramework/Services/Auth/UserAdminService.cs:L190` | 2 | `throw new ForbiddenOperationException("USER_ROLE_ESCALATION", "Platform yöneticisi rolünü yalnızca platform yö` |
| `USER_ROLE_SCOPE` | `GIBFramework/Services/Auth/UserAdminService.cs:L180` | 1 | `throw new ValidationFailedException("USER_ROLE_SCOPE", "Platform yöneticisi tek başına ve firmasız atanır. Diğ` |
| `USER_SELF_DEACTIVATE` | `GIBFramework/Services/Auth/UserAdminService.cs:L93` | 1 | `throw new DomainException("USER_SELF_DEACTIVATE", "Kendi hesabınızı pasifleştiremezsiniz.");` |
| `USER_TENANT` | `GIBFramework/Services/Auth/UserAdminService.cs:L155` | 1 | `throw new ValidationFailedException("USER_TENANT", "Geçerli bir firma seçin.", []);` |
| `USER_TENANT_SCOPE` | `GIBFramework/Services/Auth/UserAdminService.cs:L166` | 1 | `: throw new ForbiddenOperationException("USER_TENANT_SCOPE", "Yalnızca kendi firmanızda kullanıcı yönetebilirs` |

[↑ Gruplar](#bolum-4)

<a id="kod-guvenlik"></a>

### Güvenlik ve Erişim (15)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `ACCESS_DENIED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L48` | 2 | `await RejectAsync(context, StatusCodes.Status403Forbidden, "ACCESS_DENIED", "Sisteme erişiminiz yok.");` |
| `AUDIT_PLATFORM_SCOPE` | `GIBFramework/Controllers/PlatformControllers.cs:L229` | 1 | `throw new ForbiddenOperationException("AUDIT_PLATFORM_SCOPE", "Platform kayıtlarını yalnızca platform yönetici` |
| `CRAWL_RATE_LIMITED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L106` | 1 | `await RejectAsync(context, StatusCodes.Status429TooManyRequests, "CRAWL_RATE_LIMITED", "Çok hızlı toplu istek ` |
| `IP_ACCESS_DENIED` | `GIBFramework/Program.cs:L154` | 2 | `await context.Response.WriteAsJsonAsync(new { code = "IP_ACCESS_DENIED", title, clientIp = checkedIp, reason =` |
| `IP_INVALID` | `GIBFramework/Services/Security/SecurityShieldService.cs:L178` | 1 | `throw new ValidationFailedException("IP_INVALID", "Geçersiz IP adresi.", []);` |
| `MAKER_CHECKER` | `GIBFramework/Services/Invoices/InvoiceService.cs:L317` | 1 | `throw new ForbiddenOperationException("MAKER_CHECKER", "Faturayı oluşturan kullanıcı aynı faturayı onaylayamaz` |
| `METHOD_NOT_ALLOWED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L41` | 1 | `await RejectAsync(context, StatusCodes.Status405MethodNotAllowed, "METHOD_NOT_ALLOWED", "Bu HTTP yöntemine izi` |
| `ONLY_LOCAL_LOCKOUT` | `GIBFramework/Services/Security/SecurityShieldService.cs:L89` | 1 | `throw new ValidationFailedException("ONLY_LOCAL_LOCKOUT",` |
| `SCANNER_BLOCKED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L74` | 1 | `await RejectAsync(context, StatusCodes.Status403Forbidden, "SCANNER_BLOCKED", "Güvenlik ihlali algılandı.");` |
| `SCRAPER_BLOCKED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L97` | 1 | `await RejectAsync(context, StatusCodes.Status403Forbidden, "SCRAPER_BLOCKED", "Otomatik içerik indirme araçlar` |
| `SECURITY_POLICY_INVALID` | `GIBFramework/Services/Auth/SecurityPolicyService.cs:L51` | 1 | `throw new ValidationFailedException("SECURITY_POLICY_INVALID", "Güvenlik politikası kaydedilemedi.", errors);` |
| `SECURITY_POLICY_MFA_FIRST` | `GIBFramework/Services/Auth/SecurityPolicyService.cs:L56` | 1 | `throw new ForbiddenOperationException("SECURITY_POLICY_MFA_FIRST",` |
| `SELF_BAN_FORBIDDEN` | `GIBFramework/Services/Security/SecurityShieldService.cs:L182` | 2 | `throw new ValidationFailedException("SELF_BAN_FORBIDDEN", "Yerel loopback (127.0.0.1 / ::1) adresi yasaklanama` |
| `WEBCOPY_BLOCKED` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs:L87` | 1 | `await RejectAsync(context, StatusCodes.Status403Forbidden, "WEBCOPY_BLOCKED", "Otomatik site kopyalama ve tara` |
| `WEBHOOK_INVALID_SECRET` | `GIBFramework/Controllers/CargoController.cs:L126` | 1 | `return ok ? Ok(new { accepted = true }) : Unauthorized(new { code = "WEBHOOK_INVALID_SECRET" });` |

[↑ Gruplar](#bolum-4)

<a id="kod-firma"></a>

### Firma (Kiracı) (10)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `TENANT_EXISTS` | `GIBFramework/DAL/Tenants/TenantRepository.cs:L54` | 2 | `throw new ConflictException("TENANT_EXISTS", $"{tenant.Profile.TaxId} VKN/TCKN'li kiracı zaten kayıtlı.");` |
| `TENANT_INACTIVE` | `GIBFramework/Controllers/EFaturaPortalController.cs:L33` | 5 | `if (!company.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");` |
| `TENANT_IP_ACCESS_DENIED` | `GIBFramework/Middleware/TenantContextMiddleware.cs:L24` | 2 | `await context.Response.WriteAsJsonAsync(new { code = "TENANT_IP_ACCESS_DENIED", title = "Bu IP adresinden firm` |
| `TENANT_KIND` | `GIBFramework/Controllers/PlatformControllers.cs:L69` | 2 | `throw new ValidationFailedException("TENANT_KIND", "Gerçek kişi için 11 haneli TCKN gereklidir.", []);` |
| `TENANT_OVERRIDE` | `GIBFramework/Middleware/TenantContextMiddleware.cs:L34` | 1 | `throw new ValidationFailedException("TENANT_OVERRIDE", "Firma kimliği geçersiz.", []);` |
| `TENANT_PERSON_NAME` | `GIBFramework/Controllers/PlatformControllers.cs:L75` | 1 | `throw new ValidationFailedException("TENANT_PERSON_NAME", "Gerçek kişi (şahıs) firmalarda ad ve soyad zorunlud` |
| `TENANT_PREFIX` | `GIBFramework/Controllers/PlatformControllers.cs:L32` | 2 | `throw new ValidationFailedException("TENANT_PREFIX", "e-Fatura ve e-Arşiv serileri farklı olmalı; TSL ve GİB P` |
| `TENANT_REQUIRED` | `GIBFramework/Contracts/ITenantContext.cs:L19` | 2 | `Guid RequireTenant() => TenantId ?? throw new ForbiddenOperationException("TENANT_REQUIRED", "Bu işlem için ki` |
| `TENANT_TAX_ID` | `GIBFramework/Controllers/PlatformControllers.cs:L29` | 1 | `throw new ValidationFailedException("TENANT_TAX_ID", "Kiracı VKN/TCKN geçersiz.", [error.Message]);` |
| `TENANT_TAX_ID_LOCKED` | `GIBFramework/Controllers/PlatformControllers.cs:L63` | 1 | `throw new ValidationFailedException("TENANT_TAX_ID_LOCKED", "Numara almış fatura bulunduğu için VKN/TCKN değiş` |

[↑ Gruplar](#bolum-4)

<a id="kod-gib"></a>

### GİB e-Arşiv Portal ve GİB Belgeleri (26)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `GIB_DOCUMENT_NOT_AVAILABLE` | `GIBFramework/Controllers/IntegrationControllers.cs:L88` | 1 | `code = "GIB_DOCUMENT_NOT_AVAILABLE",` |
| `GIB_PDF_UNAVAILABLE` | `GIBFramework/Controllers/EFaturaPortalController.cs:L103` | 2 | `?? throw new DomainException("GIB_PDF_UNAVAILABLE", "GİB e-Fatura belgesi PDF olarak dönüştürülemedi; HTML ind` |
| `GIB_PORTAL_ALREADY_SIGNED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L600` | 1 | `throw new DomainException("GIB_PORTAL_ALREADY_SIGNED", "Belge GİB'de imzalanmış; silinemez. 'İmzala' ile sürec` |
| `GIB_PORTAL_CANCEL_WINDOW` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L626` | 1 | `throw new ValidationFailedException("GIB_PORTAL_CANCEL_WINDOW",` |
| `GIB_PORTAL_CONNECTED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L118` | 1 | `await AuditAsync("GIB_PORTAL_CONNECTED", tenantId.ToString(), "Success", new { environment, user = Mask(userCo` |
| `GIB_PORTAL_CREDENTIALS` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L89` | 1 | `throw new ValidationFailedException("GIB_PORTAL_CREDENTIALS", "GİB kullanıcı kodu ve şifre zorunludur.", []);` |
| `GIB_PORTAL_DRAFT_RECONCILIATION` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L172` | 4 | `?? throw new ConflictException("GIB_PORTAL_DRAFT_RECONCILIATION", "Önceki GİB taslak isteğinin kanıtı okunamad` |
| `GIB_PORTAL_ENVIRONMENT` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L662` | 1 | `throw new DomainException("GIB_PORTAL_ENVIRONMENT", $"Taslak {invoice.PortalEnvironment} ortamında; şu anki ot` |
| `GIB_PORTAL_ERROR` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L17` | 2 | `GibPortalException g => (StatusCodes.Status502BadGateway, g.SessionExpired ? "GIB_PORTAL_SESSION_EXPIRED" : "G` |
| `GIB_PORTAL_ETTN` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L522` | 2 | `throw new ValidationFailedException("GIB_PORTAL_ETTN", "ETTN geçersiz.", []);` |
| `GIB_PORTAL_EVIDENCE` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L375` | 1 | `ublIssues.Add(new UblIssue("GIB_PORTAL_EVIDENCE", FindingSeverity.Error, "Portal arşivi veya imzalı XML doğrul` |
| `GIB_PORTAL_EVIDENCE_INVALID` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L410` | 1 | `throw new DomainException("GIB_PORTAL_EVIDENCE_INVALID", "GİB onayı alındı. İmzalı belge doğrulanamadı; mutaba` |
| `GIB_PORTAL_IDENTITY` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L369` | 1 | `ublIssues.Add(new UblIssue("GIB_PORTAL_IDENTITY", FindingSeverity.Error, "İmzalı belgenin kimliği veya tutarı ` |
| `GIB_PORTAL_LOGIN_FAILED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L103` | 2 | `await AuditAsync("GIB_PORTAL_LOGIN_FAILED", tenantId.ToString(), "Failure", new { environment, user = Mask(use` |
| `GIB_PORTAL_NOT_CONNECTED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L643` | 1 | `?? throw new ForbiddenOperationException("GIB_PORTAL_NOT_CONNECTED", "GİB e-Arşiv Portal oturumu yok veya süre` |
| `GIB_PORTAL_PRODUCTION_DISABLED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L80` | 1 | `throw new ForbiddenOperationException("GIB_PORTAL_PRODUCTION_DISABLED", "Canlı GİB portal bağlantısı kapalı (G` |
| `GIB_PORTAL_RANGE` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L569` | 1 | `throw new ValidationFailedException("GIB_PORTAL_RANGE", "Tarih aralığı en fazla 31 gün olabilir ve bitiş başla` |
| `GIB_PORTAL_RECONCILIATION` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L266` | 2 | `throw new ConflictException("GIB_PORTAL_RECONCILIATION", "Önceki imza işlemi için GİB durumunu doğrulayın.");` |
| `GIB_PORTAL_SESSION_EXPIRED` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L17` | 2 | `GibPortalException g => (StatusCodes.Status502BadGateway, g.SessionExpired ? "GIB_PORTAL_SESSION_EXPIRED" : "G` |
| `GIB_PORTAL_SMS_CODE` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L296` | 1 | `throw new ValidationFailedException("GIB_PORTAL_SMS_CODE", "6 haneli SMS onay kodu gereklidir.", []);` |
| `GIB_PORTAL_SMS_EXPIRED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L300` | 1 | `?? throw new DomainException("GIB_PORTAL_SMS_EXPIRED", "SMS kodu isteği bulunamadı veya süresi doldu; yeniden ` |
| `GIB_PORTAL_SMS_INVALID` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L306` | 1 | `throw new ValidationFailedException("GIB_PORTAL_SMS_INVALID", "SMS onay kodu GİB tarafından kabul edilmedi.", ` |
| `GIB_PORTAL_TAXID_MISMATCH` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L111` | 2 | `await AuditAsync("GIB_PORTAL_TAXID_MISMATCH", tenantId.ToString(), "Failure", new { environment, portal = info` |
| `GIB_PORTAL_TEST_ISSUANCE_DISABLED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L146` | 2 | `throw new ForbiddenOperationException("GIB_PORTAL_TEST_ISSUANCE_DISABLED", "Bu ortamda test portalı üzerinden ` |
| `GIB_PORTAL_TEST_NO_SMS` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L262` | 1 | `throw new DomainException("GIB_PORTAL_TEST_NO_SMS", "Test portalı SMS göndermez; imza için kod girmeden 'İmzal` |
| `GIB_PORTAL_UNSUPPORTED` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L159` | 1 | `throw new ValidationFailedException("GIB_PORTAL_UNSUPPORTED", "Bu fatura GİB e-Arşiv Portal üzerinden düzenlen` |

[↑ Gruplar](#bolum-4)

<a id="kod-efatura"></a>

### GİB e-Fatura (10)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `EFATURA_ALIAS` | `GIBFramework/Services/Compliance/EFaturaDirectory.cs:L44` | 1 | `throw new ValidationFailedException("EFATURA_ALIAS", "Alıcının birden fazla posta kutusu var. Etkin bir etiket` |
| `EFATURA_ONLY` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L215` | 1 | `throw new DomainException("EFATURA_ONLY", "Bu işlem yalnızca e-Fatura belgeleri içindir; e-Arşiv faturalar içi` |
| `EFATURA_PORTAL_CONNECTED` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L135` | 1 | `await AuditAsync("EFATURA_PORTAL_CONNECTED", tenantId.ToString(), "Success", new { environment, user = MaskCod` |
| `EFATURA_PORTAL_CREDENTIALS` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L115` | 1 | `throw new ValidationFailedException("EFATURA_PORTAL_CREDENTIALS", "GİB e-Fatura kullanıcı kodu ve şifre zorunl` |
| `EFATURA_PORTAL_DRAFT_RECONCILIATION` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L248` | 1 | `throw new ConflictException("EFATURA_PORTAL_DRAFT_RECONCILIATION", "GİB e-Fatura Portal henüz bu taslağı liste` |
| `EFATURA_PORTAL_LOGIN_FAILED` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L130` | 2 | `await AuditAsync("EFATURA_PORTAL_LOGIN_FAILED", tenantId.ToString(), "Failure", new { environment, user = Mask` |
| `EFATURA_PORTAL_NOT_CONNECTED` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L480` | 1 | `?? throw new ForbiddenOperationException("EFATURA_PORTAL_NOT_CONNECTED", "Bu işlem için önce GİB e-Fatura Port` |
| `EFATURA_PORTAL_STATE` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L296` | 1 | `throw new DomainException("EFATURA_PORTAL_STATE", "Yalnızca GİB e-Fatura Portal taslak aşamasındaki fatura sil` |
| `EFATURA_PORTAL_TEST_ISSUANCE_DISABLED` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L204` | 1 | `throw new ForbiddenOperationException("EFATURA_PORTAL_TEST_ISSUANCE_DISABLED", "Bu ortamda test portalı üzerin` |
| `EFATURA_UUID` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L191` | 1 | `throw new ValidationFailedException("EFATURA_UUID", "Geçerli bir fatura ETTN/UUID değeri gereklidir.", []);` |

[↑ Gruplar](#bolum-4)

<a id="kod-fatura"></a>

### Fatura ve İptal (22)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `CANCEL_FAILED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L857` | 1 | `: throw new ValidationFailedException("CANCEL_FAILED", "Sağlayıcı iptali kabul etmedi.", [result.Message ?? st` |
| `CANCEL_REASON` | `GIBFramework/Services/Invoices/InvoiceService.cs:L799` | 1 | `throw new ValidationFailedException("CANCEL_REASON", "İptal gerekçesi zorunludur.", []);` |
| `CANCEL_VIA_GIB_PORTAL` | `GIBFramework/Services/Invoices/InvoiceService.cs:L805` | 1 | `throw new ValidationFailedException("CANCEL_VIA_GIB_PORTAL", "Bu fatura GİB e-Arşiv Portal üzerinden düzenlend` |
| `IDEMPOTENCY_KEY_REQUIRED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L62` | 1 | `throw new ValidationFailedException("IDEMPOTENCY_KEY_REQUIRED", $"'{GibFrameworkHeaders.IdempotencyKey}' başlı` |
| `INVOICE_CHANNEL` | `GIBFramework/Services/GibPortal/GibPortalService.cs:L578` | 2 | `throw new DomainException("INVOICE_CHANNEL", "Bu fatura GİB portal kanalında değil.");` |
| `INVOICE_CONCURRENCY` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs:L121` | 1 | `?? throw new ConflictException("INVOICE_CONCURRENCY", "Fatura başka bir işlem tarafından değiştirildi; yeniden` |
| `INVOICE_DRAFT_UPDATED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L225` | 1 | `await AuditAsync(scope, tenantId, actor, "INVOICE_DRAFT_UPDATED", existing, new { existing.DocumentType, exist` |
| `INVOICE_DUPLICATE` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs:L97` | 2 | `throw new ConflictException("INVOICE_DUPLICATE", "Aynı ETTN veya idempotency anahtarına sahip fatura zaten var` |
| `INVOICE_EDIT_LOCKED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L182` | 1 | `throw new DomainException("INVOICE_EDIT_LOCKED", $"Yalnızca Taslak (Draft) durumundaki faturalar düzenlenebili` |
| `INVOICE_EXCHANGE_RATE` | `GIBFramework/Models/Invoices/Invoice.cs:L279` | 1 | `: decimal.Round(amount * (ExchangeRate ?? throw new DomainException("INVOICE_EXCHANGE_RATE", "Dövizli faturada` |
| `INVOICE_LINK_CODE_FAILED` | `GIBFramework/Controllers/IntegrationControllers.cs:L372` | 1 | `await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_CODE_FAILED", "Invoice", invoice.` |
| `INVOICE_LINK_CODE_LOCKED` | `GIBFramework/Controllers/IntegrationControllers.cs:L360` | 1 | `await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_CODE_LOCKED", "Invoice", invoice.` |
| `INVOICE_NOT_ISSUED` | `GIBFramework/Controllers/IntegrationControllers.cs:L231` | 1 | `throw new DomainException("INVOICE_NOT_ISSUED", "Fatura dış paylaşım için uygun değil.");` |
| `INVOICE_NUMBER_DUPLICATE` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs:L125` | 1 | `throw new ConflictException("INVOICE_NUMBER_DUPLICATE", "Belge numarası zaten kullanılmış.");` |
| `INVOICE_ROUTE_CHANGED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L1036` | 1 | `throw new ConflictException("INVOICE_ROUTE_CHANGED", "Firma, kayıt durumu, belge profili veya posta kutusu değ` |
| `INVOICE_SIGN_FAILED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L459` | 1 | `await AuditAsync(scope, tenantId, actor, "INVOICE_SIGN_FAILED", current, null, deadline.Token, "Failure", ex.M` |
| `INVOICE_STATE` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L210` | 6 | `throw new DomainException("INVOICE_STATE", $"GİB e-Fatura portalında taslak için fatura onaylı (Approved) olma` |
| `INVOICE_STATUS_INVALID` | `GIBFramework/Controllers/InvoicesController.cs:L163` | 1 | `throw new ValidationFailedException("INVOICE_STATUS_INVALID", $"Geçersiz fatura durum filtresi: '{trimmed}'.",` |
| `INVOICE_SUBMITTED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L300` | 1 | `await AuditAsync(scope, tenantId, actor, "INVOICE_SUBMITTED", invoice, new { decision.DocumentType, decision.V` |
| `INVOICE_TAX` | `GIBFramework/Services/Invoices/InvoiceService.cs:L109` | 2 | `throw new ValidationFailedException("INVOICE_TAX", "Vergi hesaplaması doğrulanamadı.", [.. taxIssues.Select(i ` |
| `INVOICE_VALIDATION` | `GIBFramework/Services/Invoices/InvoiceService.cs:L294` | 1 | `throw new ValidationFailedException("INVOICE_VALIDATION", "Fatura doğrulamadan geçemedi; taslağa geri alındı."` |
| `INVOICE_VALIDATION_FAILED` | `GIBFramework/Services/Invoices/InvoiceService.cs:L292` | 1 | `await AuditAsync(scope, tenantId, actor, "INVOICE_VALIDATION_FAILED", invoice, new { problems }, ct, "Failure"` |

[↑ Gruplar](#bolum-4)

<a id="kod-gelen"></a>

### Gelen Fatura (6)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `INCOMING_ALREADY_DECIDED` | `GIBFramework/DAL/Incoming/IncomingInvoiceRepository.cs:L72` | 1 | `throw new ConflictException("INCOMING_ALREADY_DECIDED", "Gelen fatura hakkında daha önce karar verildi.");` |
| `INCOMING_DUPLICATE` | `GIBFramework/DAL/Incoming/IncomingInvoiceRepository.cs:L41` | 1 | `throw new ConflictException("INCOMING_DUPLICATE", $"Bu ETTN ({invoice.Uuid}) ile gelen belge zaten alınmış.");` |
| `INCOMING_SIZE` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs:L31` | 1 | `throw new ValidationFailedException("INCOMING_SIZE", $"XML boyutu 1 bayt ile {MaxBytes / 1024 / 1024} MB arası` |
| `INCOMING_STATE` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs:L120` | 1 | `throw new DomainException("INCOMING_STATE", $"Yalnızca doğrulanmış gelen faturalar için karar verilebilir (mev` |
| `INCOMING_UUID` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs:L73` | 1 | `throw new ValidationFailedException("INCOMING_UUID", "Belgede geçerli ETTN yok; kayıt yapılamaz.", issues);` |
| `INCOMING_XML` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs:L42` | 1 | `throw new ValidationFailedException("INCOMING_XML", "XML ayrıştırılamadı.", [ex.Message]);` |

[↑ Gruplar](#bolum-4)

<a id="kod-belge"></a>

### Belge No, UBL/XML, İmza ve PDF (22)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `CERTIFICATE_NOT_CONFIGURED` | `GIBFramework/Controllers/PlatformControllers.cs:L324` | 1 | `return Ok(new { configured = false, mode = certificates.Mode, code = "CERTIFICATE_NOT_CONFIGURED", title = ex.` |
| `DOCNO_FORMAT` | `GIBFramework/Models/Documents/DocumentNumber.cs:L66` | 1 | `TryParse(value, out var number) ? number.Value : throw new DomainException("DOCNO_FORMAT", $"Geçersiz belge nu` |
| `DOCNO_PREFIX` | `GIBFramework/Models/Documents/DocumentNumber.cs:L30` | 1 | `throw new DomainException("DOCNO_PREFIX", "Birim kodu 3 karakter olmalı ve yalnızca A-Z / 0-9 içermelidir.");` |
| `DOCNO_SEQUENCE` | `GIBFramework/Models/Documents/DocumentNumber.cs:L40` | 1 | `throw new DomainException("DOCNO_SEQUENCE", $"Sıra numarası 1 ile {MaxSequence} arasında olmalıdır.");` |
| `DOCNO_YEAR` | `GIBFramework/Models/Documents/DocumentNumber.cs:L35` | 1 | `throw new DomainException("DOCNO_YEAR", "Belge yılı geçersiz.");` |
| `DOC_STATUS_TRANSITION` | `GIBFramework/Models/Documents/DocumentLifecycle.cs:L61` | 1 | `throw new DomainException("DOC_STATUS_TRANSITION", $"{from} durumundan {to} durumuna geçiş yapılamaz.");` |
| `ETTN_FORMAT` | `GIBFramework/Models/Documents/Ettn.cs:L16` | 1 | `: throw new DomainException("ETTN_FORMAT", $"Geçersiz ETTN: '{value}'.");` |
| `PDF_ENCODING` | `GIBFramework/Services/Documents/Pdf/PdfBuilder.cs:L311` | 1 | `: throw new ValidationFailedException("PDF_ENCODING", "Tek baytlı PDF kodlaması bu karakteri desteklemiyor.", ` |
| `PDF_GLYPH` | `GIBFramework/Services/Documents/Pdf/PdfFallback.cs:L36` | 1 | `: throw new ValidationFailedException("PDF_GLYPH",` |
| `QR_NO_NUMBER` | `GIBFramework/Services/Qr/QrCodeService.cs:L14` | 1 | `var number = invoice.DocumentNumber ?? throw new DomainException("QR_NO_NUMBER", "Karekod için belge numarası ` |
| `SIGN_ALREADY_SIGNED` | `GIBFramework/Services/Signing/XadesSigner.cs:L30` | 1 | `throw new DomainException("SIGN_ALREADY_SIGNED", "Belge zaten imzalanmış.");` |
| `SIGN_NO_EXTENSION` | `GIBFramework/Services/Signing/XadesSigner.cs:L27` | 1 | `?? throw new DomainException("SIGN_NO_EXTENSION", "UBL belgesinde imza için ext:ExtensionContent bulunamadı.")` |
| `SIGN_NO_KEY` | `GIBFramework/Services/Signing/XadesSigner.cs:L21` | 1 | `?? throw new DomainException("SIGN_NO_KEY", "İmza sertifikasının RSA özel anahtarına erişilemiyor.");` |
| `UBL_DECIMAL` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs:L132` | 1 | `throw new DomainException("UBL_DECIMAL", $"Geçersiz UBL ondalık değeri ({name}).");` |
| `UBL_EMPTY` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs:L74` | 1 | `var root = x.Root ?? throw new DomainException("UBL_EMPTY", "XML belgesi boş.");` |
| `UBL_INVALID` | `GIBFramework/Services/Invoices/InvoiceService.cs:L407` | 1 | `throw new ValidationFailedException("UBL_INVALID", "İmzalı UBL belgesi doğrulanamadı.", problems);` |
| `UBL_NOT_INVOICE` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs:L77` | 1 | `throw new DomainException("UBL_NOT_INVOICE", $"Kök eleman UBL Invoice değil: {root.Name}.");` |
| `UBL_NO_NUMBER` | `GIBFramework/Services/Ubl/UblInvoiceWriter.cs:L26` | 1 | `var number = invoice.DocumentNumber ?? throw new DomainException("UBL_NO_NUMBER", "UBL üretimi için belge numa` |
| `XML_EMPTY` | `GIBFramework/Controllers/DocumentsArchiveController.cs:L168` | 1 | `throw new ValidationFailedException("XML_EMPTY", "UBL-TR XML içeriği boş olamaz.", []);` |
| `XML_EMPTY_ROOT` | `GIBFramework/Controllers/DocumentsArchiveController.cs:L183` | 1 | `var root = doc.Root ?? throw new ValidationFailedException("XML_EMPTY_ROOT", "XML kök öğesi bulunamadı.", []);` |
| `XML_INVALID` | `GIBFramework/Controllers/DocumentsArchiveController.cs:L180` | 1 | `throw new ValidationFailedException("XML_INVALID", $"Geçersiz XML yapısı: {ex.Message}", []);` |
| `XML_INVOICE_INCOMPLETE` | `GIBFramework/Controllers/DocumentsArchiveController.cs:L218` | 1 | `throw new ValidationFailedException("XML_INVOICE_INCOMPLETE", "Fatura bilgileri eksik veya belge türü destekle` |

[↑ Gruplar](#bolum-4)

<a id="kod-siparis"></a>

### Sipariş, Cari ve Ürün (19)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `CATALOG_EXT_KIND` | `GIBFramework/Controllers/CatalogExtController.cs:L297` | 1 | `return match ?? throw new ValidationFailedException("CATALOG_EXT_KIND", $"Geçersiz tanım türü: {kind}", []);` |
| `CATALOG_EXT_NAME` | `GIBFramework/Controllers/CatalogExtController.cs:L211` | 1 | `throw new ValidationFailedException("CATALOG_EXT_NAME", "Ad alanı zorunludur.", []);` |
| `CUSTOMER_ANONYMOUS` | `GIBFramework/Controllers/CatalogControllers.cs:L73` | 1 | `throw new ValidationFailedException("CUSTOMER_ANONYMOUS", "11111111111 nihai tüketici numarasıdır; bu numarayl` |
| `CUSTOMER_TAX_ID` | `GIBFramework/Services/Invoices/InvoiceService.cs:L80` | 2 | `throw new ValidationFailedException("CUSTOMER_TAX_ID", "Alıcı VKN/TCKN geçersiz.", [idError.Message]);` |
| `CUSTOMER_TAX_ID_CHANGE` | `GIBFramework/Controllers/CatalogControllers.cs:L49` | 1 | `throw new ValidationFailedException("CUSTOMER_TAX_ID_CHANGE", "Cari kartın VKN/TCKN'si değiştirilemez; yeni ka` |
| `LEDGER_AMOUNT` | `GIBFramework/Controllers/CatalogExtController.cs:L110` | 1 | `throw new ValidationFailedException("LEDGER_AMOUNT", "Borç veya alacak tutarı sıfırdan büyük olmalıdır.", []);` |
| `LEDGER_FIELDS` | `GIBFramework/Controllers/CatalogExtController.cs:L106` | 1 | `throw new ValidationFailedException("LEDGER_FIELDS", "Cari unvan ve açıklama zorunludur.", []);` |
| `LEDGER_SCALE` | `GIBFramework/Controllers/CatalogExtController.cs:L108` | 1 | `throw new ValidationFailedException("LEDGER_SCALE", "Tutar en fazla iki ondalık basamak içerebilir.", []);` |
| `ORDER_ALREADY_INVOICED` | `GIBFramework/Controllers/InvoicesController.cs:L56` | 2 | `throw new ConflictException("ORDER_ALREADY_INVOICED", $"Seçilen sipariş zaten faturalanmış ({ord.InvoiceId})."` |
| `ORDER_CANCELLED_INVOICE` | `GIBFramework/Controllers/InvoicesController.cs:L54` | 3 | `throw new ConflictException("ORDER_CANCELLED_INVOICE", "İptal veya iade edilmiş sipariş için fatura oluşturula` |
| `ORDER_CARGO_EXISTS` | `GIBFramework/Services/Orders/OrderService.cs:L454` | 1 | `throw new ConflictException("ORDER_CARGO_EXISTS", $"Bu sipariş için zaten aktif kargo gönderisi oluşturulmuş (` |
| `ORDER_CUSTOMER` | `GIBFramework/Services/Orders/OrderService.cs:L195` | 1 | `throw new ValidationFailedException("ORDER_CUSTOMER", "Müşteri adı/unvanı zorunludur.", []);` |
| `ORDER_DISCOUNT` | `GIBFramework/Services/Orders/OrderService.cs:L112` | 1 | `throw new ValidationFailedException("ORDER_DISCOUNT", "Geçersiz iskonto.", []);` |
| `ORDER_DUPLICATE` | `GIBFramework/Services/Orders/OrderService.cs:L209` | 1 | `throw new ConflictException("ORDER_DUPLICATE", $"'{orderNo}' numaralı sipariş zaten mevcut.");` |
| `ORDER_ITEMS` | `GIBFramework/Services/Orders/OrderService.cs:L197` | 1 | `throw new ValidationFailedException("ORDER_ITEMS", "En az bir sipariş kalemi ekleyin.", []);` |
| `ORDER_LINE` | `GIBFramework/Services/Orders/OrderService.cs:L108` | 1 | `throw new ValidationFailedException("ORDER_LINE", "Miktar, oran veya fiyat geçersiz.", []);` |
| `ORDER_RANGE` | `GIBFramework/Services/Orders/OrderService.cs:L124` | 1 | `throw new ValidationFailedException("ORDER_RANGE", "Sipariş tutarı kayıt sınırını aşıyor.", []);` |
| `ORDER_REFUNDED` | `GIBFramework/Services/Orders/OrderService.cs:L333` | 1 | `throw new ConflictException("ORDER_REFUNDED", "İptal veya iade edilmiş sipariş yeniden açılamaz.");` |
| `PRODUCT_EXEMPTION` | `GIBFramework/Controllers/CatalogControllers.cs:L160` | 1 | `throw new ValidationFailedException("PRODUCT_EXEMPTION", "KDV oranı %0 olan ürün için istisna kodu seçilmelidi` |

[↑ Gruplar](#bolum-4)

<a id="kod-kargo"></a>

### Kargo (22)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `CARGO_ALREADY_CONFIRMED` | `GIBFramework/Services/Cargo/CargoService.cs:L537` | 1 | `throw new ConflictException("CARGO_ALREADY_CONFIRMED", $"Bu gönderi zaten '{current.Status}' durumunda.");` |
| `CARGO_CANCEL_FORBIDDEN` | `GIBFramework/Services/Cargo/CargoService.cs:L601` | 2 | `throw new ConflictException("CARGO_CANCEL_FORBIDDEN", $"'{current.Status}' durumundaki gönderi iptal edilemez.` |
| `CARGO_CARRIER_EXCLUDED` | `GIBFramework/Services/Cargo/CargoService.cs:L148` | 3 | `throw new ValidationFailedException("CARGO_CARRIER_EXCLUDED", $"'{code}' kargo firması sistemden kaldırılmıştı` |
| `CARGO_CARRIER_TESTED` | `GIBFramework/Controllers/CargoController.cs:L47` | 1 | `await audit.AppendAsync(new AuditEntry("CARGO_CARRIER_TESTED", "Cargo", code, Data: new { connected, httpStatu` |
| `CARGO_CARRIER_UPDATED` | `GIBFramework/Controllers/CargoController.cs:L38` | 1 | `await audit.AppendAsync(new AuditEntry("CARGO_CARRIER_UPDATED", "Cargo", code, Data: new { updated.BrandName, ` |
| `CARGO_CONFIRM_UNSUPPORTED` | `GIBFramework/Services/Cargo/CargoService.cs:L535` | 1 | `throw new ConflictException("CARGO_CONFIRM_UNSUPPORTED", "Yalnızca Kargonomi taslak gönderileri bu işlemle ona` |
| `CARGO_CREDENTIALS_MISSING` | `GIBFramework/Services/Cargo/CargoService.cs:L454` | 1 | `throw new ValidationFailedException("CARGO_CREDENTIALS_MISSING", direct.ErrorMessage ?? "Kargo API kimlik bilg` |
| `CARGO_DISABLED` | `GIBFramework/Services/Cargo/CargoService.cs:L368` | 2 | `throw new ValidationFailedException("CARGO_DISABLED", "Etkin bir taşıyıcı seçin.", []);` |
| `CARGO_EXTERNAL_ID_MISSING` | `GIBFramework/Services/Cargo/CargoService.cs:L297` | 1 | `throw new ConflictException("CARGO_EXTERNAL_ID_MISSING", "Bu Kargonomi gönderisinin uzak gönderi kimliği (Exte` |
| `CARGO_INVALID_EXT_ID` | `GIBFramework/Services/Cargo/CargoService.cs:L540` | 1 | `throw new ConflictException("CARGO_INVALID_EXT_ID", "Geçersiz Kargonomi gönderi ID.");` |
| `CARGO_LABEL_DRAFT` | `GIBFramework/Services/Cargo/CargoService.cs:L795` | 1 | `throw new ConflictException("CARGO_LABEL_DRAFT", "Taslak durumundaki gönderi için etiket üretilemez. Önce gönd` |
| `CARGO_LABEL_UNAVAILABLE` | `GIBFramework/Services/Cargo/CargoService.cs:L841` | 1 | `throw new ConflictException("CARGO_LABEL_UNAVAILABLE", "Bu gönderi için taşıyıcı tarafından üretilmiş resmi PD` |
| `CARGO_PACKAGES` | `GIBFramework/Services/Cargo/CargoService.cs:L371` | 1 | `throw new ValidationFailedException("CARGO_PACKAGES", "Paket sayısını ve fiziksel ağırlıkları kontrol edin.", ` |
| `CARGO_QUOTE_CHANGED` | `GIBFramework/Services/Cargo/CargoService.cs:L409` | 1 | `throw new ConflictException("CARGO_QUOTE_CHANGED", "Etkin taşıyıcı ve teklif eşleşmedi. Teklifleri yenileyin."` |
| `CARGO_RETURN_CODE_CREATED` | `GIBFramework/Controllers/CargoController.cs:L172` | 1 | `await audit.AppendAsync(new AuditEntry("CARGO_RETURN_CODE_CREATED", "CargoReturn", created.Id.ToString(), Data` |
| `CARGO_STATE_CHANGED` | `GIBFramework/Services/Cargo/CargoService.cs:L652` | 1 | `throw new ConflictException("CARGO_STATE_CHANGED", "Gönderinin durumu değişti. Yeniden yükleyin.");` |
| `KARGONOMI_BUYER_ADDRESS` | `GIBFramework/Services/Cargo/KargonomiClient.cs:L165` | 1 | `throw new ValidationFailedException("KARGONOMI_BUYER_ADDRESS", "Kargonomi için alıcı açık adresi en az 10 kara` |
| `KARGONOMI_BUYER_NAME` | `GIBFramework/Services/Cargo/KargonomiClient.cs:L155` | 1 | `throw new ValidationFailedException("KARGONOMI_BUYER_NAME", "Kargonomi için alıcı adı en az 5 karakter olmalıd` |
| `KARGONOMI_BUYER_PHONE` | `GIBFramework/Services/Cargo/KargonomiClient.cs:L159` | 1 | `throw new ValidationFailedException("KARGONOMI_BUYER_PHONE", "Kargonomi için alıcı telefonu geçerli 10 haneli ` |
| `KARGONOMI_INVALID_STATE` | `GIBFramework/Services/Cargo/KargonomiClient.cs:L120` | 1 | `throw new ValidationFailedException("KARGONOMI_INVALID_STATE", $"Kargonomi API üzerinde '{cityName}' ili eşleş` |
| `KARGONOMI_NOT_CONFIGURED` | `GIBFramework/Services/Cargo/CargoService.cs:L391` | 1 | `throw new ValidationFailedException("KARGONOMI_NOT_CONFIGURED",` |
| `KARGONOMI_TOKEN_MISSING` | `GIBFramework/Services/Cargo/KargonomiClient.cs:L151` | 1 | `?? throw new ValidationFailedException("KARGONOMI_TOKEN_MISSING", "Kargonomi API anahtarı yapılandırılmamış.",` |

[↑ Gruplar](#bolum-4)

<a id="kod-entegrasyon"></a>

### Entegrasyon (7)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `INTEGRATION_INVALID` | `GIBFramework/Services/Integrations/IntegrationService.cs:L1022` | 1 | `throw new ValidationFailedException("INTEGRATION_INVALID", "Entegrasyon kaydedilemedi.", errors);` |
| `INTEGRATION_KIND` | `GIBFramework/Services/Integrations/IntegrationService.cs:L110` | 1 | `throw new ValidationFailedException("INTEGRATION_KIND", "Entegrasyon türü değiştirilemez.", []);` |
| `INTEGRATION_LEGACY_ORDER` | `GIBFramework/Services/Integrations/IntegrationService.cs:L498` | 1 | `throw new ConflictException("INTEGRATION_LEGACY_ORDER", "Eski sipariş eşleştirmesi doğrulanamadı.");` |
| `INTEGRATION_NOT_MARKETPLACE` | `GIBFramework/Services/Integrations/IntegrationService.cs:L353` | 1 | `throw new ValidationFailedException("INTEGRATION_NOT_MARKETPLACE", "Bu entegrasyon sipariş çekmez; siparişler ` |
| `INTEGRATION_NO_WEBHOOK` | `GIBFramework/Services/Integrations/IntegrationService.cs:L181` | 1 | `throw new ValidationFailedException("INTEGRATION_NO_WEBHOOK", "Deneme için önce bildirim adresi (webhook URL) ` |
| `INTEGRATION_ORDER_LINK` | `GIBFramework/DAL/Messaging/MessagingRepositories.cs:L388` | 1 | `throw new ConflictException("INTEGRATION_ORDER_LINK", "Sipariş başka bir fatura ile eşleştirilmiş.");` |
| `INTEGRATION_TOTAL_MISMATCH` | `GIBFramework/Services/Invoices/InvoiceService.cs:L112` | 1 | `throw new ValidationFailedException("INTEGRATION_TOTAL_MISMATCH", "Kaynak toplamı ile hesaplanan fatura toplam` |

[↑ Gruplar](#bolum-4)

<a id="kod-mevzuat"></a>

### Mevzuat Kuralları ve Vergi Daireleri (20)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `EFFECTIVE_PERIOD_INVALID` | `GIBFramework/Base/EffectivePeriod.cs:L9` | 1 | `throw new DomainException("EFFECTIVE_PERIOD_INVALID", $"Bitiş tarihi ({end:yyyy-MM-dd}) başlangıçtan ({from:yy` |
| `RULE_ALREADY_APPROVED` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L106` | 2 | `throw new ValidationFailedException("RULE_ALREADY_APPROVED", "Kural zaten onaylı. Yeniden incelemek için önce ` |
| `RULE_APPROVED` | `GIBFramework/Controllers/ComplianceController.cs:L68` | 1 | `await audit.AppendActorAsync(Guid.Empty, new AuditEntry("RULE_APPROVED", "LegalRule", rule.VersionTag,` |
| `RULE_FOUR_EYES` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L124` | 1 | `throw new ValidationFailedException("RULE_FOUR_EYES", "Dört göz ilkesi: kuralı inceleyen kişi aynı kuralı onay` |
| `RULE_NOT_REVIEWED` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L120` | 1 | `throw new ValidationFailedException("RULE_NOT_REVIEWED", "Kural önce incelenmelidir (inceleme yoksa veya kural` |
| `RULE_NO_PANEL_REVIEW` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L137` | 1 | `throw new ValidationFailedException("RULE_NO_PANEL_REVIEW", "Bu kural için panelden verilmiş bir inceleme veya` |
| `RULE_PACKAGE_APPROVED` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L147` | 1 | `throw new ValidationFailedException("RULE_PACKAGE_APPROVED", "Kural, onaylı kural paketinde zaten onaylı.", []` |
| `RULE_RETIRED` | `GIBFramework/Services/Compliance/RuleReviewStore.cs:L145` | 1 | `throw new ValidationFailedException("RULE_RETIRED", "Geri çekilmiş kural onaylanamaz.", []);` |
| `RULE_REVIEWED` | `GIBFramework/Controllers/ComplianceController.cs:L58` | 1 | `await audit.AppendActorAsync(Guid.Empty, new AuditEntry("RULE_REVIEWED", "LegalRule", rule.VersionTag, Data: n` |
| `RULE_REVIEW_REVOKED` | `GIBFramework/Controllers/ComplianceController.cs:L79` | 1 | `await audit.AppendActorAsync(Guid.Empty, new AuditEntry("RULE_REVIEW_REVOKED", "LegalRule", rule.VersionTag), ` |
| `SNAPSHOT_DIFF` | `GIBFramework/Services/TaxOffices/TaxOfficeImportService.cs:L83` | 1 | `throw new ConflictException("SNAPSHOT_DIFF", "Yürürlük tarihindeki fark onaylanan liste ile eşleşmiyor.");` |
| `SNAPSHOT_FOUR_EYES` | `GIBFramework/Models/TaxOffices/TaxOfficeSourceSnapshot.cs:L108` | 1 | `throw new DomainException("SNAPSHOT_FOUR_EYES", "Snapshot'ı içe aktaran kullanıcı onaylayamaz.");` |
| `SNAPSHOT_NOT_APPROVED` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs:L49` | 1 | `throw new DomainException("SNAPSHOT_NOT_APPROVED", "Yalnızca onaylanmış snapshot uygulanabilir.");` |
| `SNAPSHOT_ORDER` | `GIBFramework/DAL/TaxOffices/TaxOfficeRepository.cs:L111` | 1 | `throw new ConflictException("SNAPSHOT_ORDER", "Son onaylı sürüm veya yürürlük tarihi değişti.");` |
| `SNAPSHOT_STALE` | `GIBFramework/Services/TaxOffices/TaxOfficeImportService.cs:L80` | 1 | `throw new ConflictException("SNAPSHOT_STALE", "Başlangıç listesi değişti. Verileri yeniden içe aktarın.");` |
| `SNAPSHOT_STATE` | `GIBFramework/DAL/TaxOffices/TaxOfficeRepository.cs:L123` | 1 | `throw new ConflictException("SNAPSHOT_STATE", "Snapshot onay için uygun durumda değil (başka bir işlem tarafın` |
| `SNAPSHOT_STATUS` | `GIBFramework/Models/TaxOffices/TaxOfficeSourceSnapshot.cs:L126` | 1 | `throw new DomainException("SNAPSHOT_STATUS", $"Snapshot durumu {ValidationStatus}; beklenen {expected}.");` |
| `TAX_OFFICE_BACKDATED` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs:L69` | 1 | `throw new DomainException("TAX_OFFICE_BACKDATED", $"{change.GibCode}: yeni versiyon mevcut versiyondan ({curre` |
| `TAX_OFFICE_DUPLICATE` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs:L78` | 1 | `throw new DomainException("TAX_OFFICE_DUPLICATE", $"{change.GibCode} zaten aktif.");` |
| `TAX_OFFICE_UNKNOWN` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs:L64` | 1 | `throw new DomainException("TAX_OFFICE_UNKNOWN", $"{change.GibCode} için açık versiyon yok; fark bu katalog dur` |

[↑ Gruplar](#bolum-4)

<a id="kod-mesaj"></a>

### Mesajlaşma, Şablon ve Duyuru (8)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `ANNOUNCEMENT_INVALID` | `GIBFramework/Controllers/AnnouncementsController.cs:L101` | 1 | `throw new ValidationFailedException("ANNOUNCEMENT_INVALID", "Duyuru geçersiz.", errors);` |
| `INVALID_URL` | `GIBFramework/Services/Messaging/NetgsmClient.cs:L235` | 1 | `throw new NetgsmException("INVALID_URL", "Netgsm adresi HTTPS kullanmalıdır.");` |
| `MESSAGING_INVALID` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs:L572` | 1 | `throw new ValidationFailedException("MESSAGING_INVALID", "Ayarlar kaydedilemedi.", errors);` |
| `MESSAGING_TEST` | `GIBFramework/Controllers/MessagingControllers.cs:L50` | 1 | `throw new ValidationFailedException("MESSAGING_TEST", "Deneme mesajı oluşturulamadı.", result.Skipped);` |
| `NETGSM_NOT_CONFIGURED` | `GIBFramework/Controllers/MessagingControllers.cs:L65` | 2 | `?? throw new ValidationFailedException("NETGSM_NOT_CONFIGURED", "Önce Netgsm abone numarası ve şifresini kayde` |
| `SEND_CHANNEL` | `GIBFramework/Controllers/IntegrationControllers.cs:L168` | 1 | `throw new ValidationFailedException("SEND_CHANNEL", "En az bir gönderim kanalı seçin.", []);` |
| `TEMPLATE_CHANNEL` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs:L334` | 1 | `throw new ValidationFailedException("TEMPLATE_CHANNEL", "Bu şablon bu kanalı desteklemiyor.", []);` |
| `TEMPLATE_LIMIT` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs:L425` | 1 | `throw new ValidationFailedException("TEMPLATE_LIMIT", "En fazla 100 özel şablon oluşturulabilir.", []);` |

[↑ Gruplar](#bolum-4)

<a id="kod-yedek"></a>

### Yedekleme ve Geri Yükleme (19)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `BACKUP_ARCHIVE_TOO_MANY_ENTRIES` | `GIBFramework/Services/Backup/BackupService.cs:L616` | 1 | `throw new ValidationFailedException("BACKUP_ARCHIVE_TOO_MANY_ENTRIES", $"Yedek arşivi izin verilen dosya sınır` |
| `BACKUP_CONFIG_INVALID` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs:L726` | 1 | `string.IsNullOrWhiteSpace(value) ? throw new ValidationFailedException("BACKUP_CONFIG_INVALID", message, []) :` |
| `BACKUP_CRLF_REJECTED` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs:L675` | 1 | `throw new ValidationFailedException("BACKUP_CRLF_REJECTED", "FTP komutunda geçersiz kontrol karakteri.", []);` |
| `BACKUP_DECRYPT_FAILED` | `GIBFramework/Services/Backup/BackupService.cs:L317` | 1 | `throw new ValidationFailedException("BACKUP_DECRYPT_FAILED", "Yedek şifresi çözülemedi; şifreleme parolasını k` |
| `BACKUP_EMPTY` | `GIBFramework/Services/Backup/BackupService.cs:L180` | 1 | `throw new ValidationFailedException("BACKUP_EMPTY", "Yedek içeriği boş.", []);` |
| `BACKUP_ENDPOINT` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs:L288` | 2 | `_ => throw new ValidationFailedException("BACKUP_ENDPOINT", $"{BackupProviderCatalog.LabelOf(p)} için Endpoint` |
| `BACKUP_INTEGRITY_FAILED` | `GIBFramework/Services/Backup/BackupService.cs:L251` | 1 | `throw new ValidationFailedException("BACKUP_INTEGRITY_FAILED", "Yedek arşivi bütünlük doğrulaması (SHA-256) ba` |
| `BACKUP_KEY_INVALID` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs:L108` | 1 | `throw new ValidationFailedException("BACKUP_KEY_INVALID", "Yedek dosya anahtarı güvensiz karakterler içeriyor.` |
| `BACKUP_MANIFEST_INVALID` | `GIBFramework/Services/Backup/BackupService.cs:L638` | 2 | `throw new ValidationFailedException("BACKUP_MANIFEST_INVALID", "Yedek arşivi manifest.json şeması geçersiz.", ` |
| `BACKUP_MANIFEST_MISSING` | `GIBFramework/Services/Backup/BackupService.cs:L620` | 1 | `throw new ValidationFailedException("BACKUP_MANIFEST_MISSING", "Geçersiz yedek arşivi: manifest.json bulunamad` |
| `BACKUP_NAME` | `GIBFramework/Services/Backup/BackupService.cs:L40` | 1 | `throw new ValidationFailedException("BACKUP_NAME", "Yedek profili adı zorunludur.", []);` |
| `BACKUP_NO_TABLES` | `GIBFramework/Services/Backup/BackupService.cs:L178` | 1 | `throw new ValidationFailedException("BACKUP_NO_TABLES", "Veritabanı yedeğinde tablo bulunamadı.", []);` |
| `BACKUP_PATH_TRAVERSAL` | `GIBFramework/Services/Backup/BackupService.cs:L626` | 2 | `throw new ValidationFailedException("BACKUP_PATH_TRAVERSAL", $"Güvenli olmayan arşiv yolu reddedildi: {entry.F` |
| `BACKUP_SCHEDULE` | `GIBFramework/Services/Backup/BackupService.cs:L44` | 1 | `throw new ValidationFailedException("BACKUP_SCHEDULE", "Desteklenmeyen yedekleme aralığı.", []);` |
| `BACKUP_SCOPE` | `GIBFramework/Services/Backup/BackupService.cs:L150` | 1 | `throw new ValidationFailedException("BACKUP_SCOPE", "Seçilen kapsamda yedeklenecek kaynak yok.", []);` |
| `BACKUP_SSRF_BLOCKED` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs:L686` | 1 | `throw new ValidationFailedException("BACKUP_SSRF_BLOCKED", "Bulut metadata adresine yedekleme hedefi tanımlana` |
| `BACKUP_ZIP_BOMB_LIMIT` | `GIBFramework/Services/Backup/BackupService.cs:L630` | 1 | `throw new ValidationFailedException("BACKUP_ZIP_BOMB_LIMIT", "Yedek arşivinin açılmış toplam boyutu güvenlik s` |
| `RESTORE_MERGE_CONFIRMATION` | `GIBFramework/Services/Backup/BackupService.cs:L292` | 1 | `throw new ValidationFailedException("RESTORE_MERGE_CONFIRMATION",` |
| `RESTORE_SCOPE` | `GIBFramework/Services/Backup/BackupService.cs:L290` | 1 | `throw new ValidationFailedException("RESTORE_SCOPE", "Geçersiz geri yükleme kapsamı.", []);` |

[↑ Gruplar](#bolum-4)

<a id="kod-sistem"></a>

### Sistem, Ayarlar ve Dışa Aktarım (15)

| Çalışma Zamanı Kodu | Birincil Konum | Kullanım Sayısı | Örnek Bağlam |
|---|---|---:|---|
| `DATABASE_NOT_READY` | `GIBFramework/Program.cs:L216` | 1 | `await context.Response.WriteAsJsonAsync(new { code = "DATABASE_NOT_READY", title = "Veritabanı başlangıç işlem` |
| `DATE_RANGE` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs:L485` | 2 | `throw new ValidationFailedException("DATE_RANGE", "Bitiş tarihi başlangıç tarihinden önce olamaz.", []);` |
| `EXPORT_CHANGED` | `GIBFramework/Controllers/InvoicesController.cs:L226` | 2 | `throw new ConflictException("EXPORT_CHANGED", "Liste değişti. Dışa aktarımı yineleyin.");` |
| `EXPORT_LIMIT` | `GIBFramework/Services/Documents/ExportService.cs:L15` | 1 | `throw new ValidationFailedException("EXPORT_LIMIT", $"Dışa aktarım {RowLimit} satırla sınırlı. Filtreyi daralt` |
| `INTERNAL_ERROR` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L20` | 1 | `_ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", []),` |
| `INVALID_HTTP_REQUEST` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L18` | 1 | `BadHttpRequestException b => (b.StatusCode, "INVALID_HTTP_REQUEST", []),` |
| `LOGO_EMPTY` | `GIBFramework/Controllers/MessagingControllers.cs:L223` | 1 | `throw new ValidationFailedException("LOGO_EMPTY", "Bir görsel dosyası seçin.", []);` |
| `LOGO_SIZE` | `GIBFramework/Controllers/MessagingControllers.cs:L228` | 1 | `throw new ValidationFailedException("LOGO_SIZE", "Logo en fazla 512 KB olabilir.", []);` |
| `LOGO_TYPE` | `GIBFramework/Controllers/MessagingControllers.cs:L234` | 1 | `var type = Sniff(data) ?? throw new ValidationFailedException("LOGO_TYPE", "Yalnızca PNG, JPEG veya WebP yükle` |
| `NOT_FOUND` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L13` | 1 | `NotFoundException => (StatusCodes.Status404NotFound, "NOT_FOUND", []),` |
| `OPERATION_IN_PROGRESS` | `GIBFramework/DAL/SqlConnectionFactory.cs:L41` | 1 | `throw new ConflictException("OPERATION_IN_PROGRESS", "Bu kayıt için başka bir işlem devam ediyor.");` |
| `PROVIDER_UNAVAILABLE` | `GIBFramework/Middleware/ExceptionHandlingMiddleware.cs:L16` | 1 | `ProviderUnavailableException => (StatusCodes.Status503ServiceUnavailable, "PROVIDER_UNAVAILABLE", []),` |
| `SETTINGS_INVALID` | `GIBFramework/Controllers/CatalogControllers.cs:L251` | 1 | `throw new ValidationFailedException("SETTINGS_INVALID", "Ayarlar kaydedilemedi.", errors);` |
| `SYSTEM_SETTINGS_INVALID` | `GIBFramework/Infrastructure/AppSettingsSync.cs:L361` | 1 | `throw new ValidationFailedException("SYSTEM_SETTINGS_INVALID", "Sistem ayarları kaydedilemedi.", errors);` |
| `ZIP_LIMIT` | `GIBFramework/Controllers/DocumentsArchiveController.cs:L104` | 1 | `throw new ValidationFailedException("ZIP_LIMIT", "ZIP en fazla 100 giden belge içerebilir. Filtreyi daraltın."` |

[↑ Gruplar](#bolum-4)
