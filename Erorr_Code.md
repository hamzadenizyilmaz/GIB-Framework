# GIB Framework hata kodu kataloğu

Uygulamanın hata kodları için tek yetkili kaynak bu dosyadır. 2. ve 3. bölümler `GIBFramework/Models/Common/ErrorCatalog.cs` ile kaynak kodundan üretilir; elle değiştirmeyin. Yenilemek için `GIBF_UPDATE_ERROR_CATALOG=1` ortam değişkeniyle `TC_ERR_SYNC` testini çalıştırın. Test, eşlenmemiş veya belgelenmemiş kod bulursa başarısız olur.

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
| `errors` | Yalnız alan doğrulamasında: alan adı ve iletileri |
| `details` | Alan/kural doğrulama ayrıntıları (gizli veri veya ham dış istisna içermez) |

Katalogda bulunmayan bir kod, HTTP durumuna uygun genel kayda bağlanır; ham dış yanıt kullanıcıya gösterilmez, istek kimliğiyle sunucu günlüğünden izlenir.

<!-- katalog:basla -->
## 2. Kanonik kodlar

| Kod | Başlık | HTTP | Önem |
|---|---|---:|---|
| [`GIBF-AUTH-001`](#gibf-auth-001) | Oturum geçersiz veya süresi dolmuş | 401 | Warning |
| [`GIBF-AUTHZ-001`](#gibf-authz-001) | İşlem için gerekli yetki yok | 403 | Warning |
| [`GIBF-TENANT-001`](#gibf-tenant-001) | Firma veya profil bağlamı uyuşmuyor | 403 | High |
| [`GIBF-CFG-001`](#gibf-cfg-001) | Zorunlu bağlantı veya hesap ayarı eksik | 422 | Medium |
| [`GIBF-CFG-002`](#gibf-cfg-002) | Endpoint güvenlik veya doğrulama koşullarını karşılamıyor | 422 | High |
| [`GIBF-CFG-003`](#gibf-cfg-003) | Test/canlı ortamı veya hesap kimliği uyuşmuyor | 403 | High |
| [`GIBF-PRV-001`](#gibf-prv-001) | Seçilen GİB bağlantı yöntemi bu operasyonu desteklemiyor | 422 | Medium |
| [`GIBF-PRV-002`](#gibf-prv-002) | GİB yanıtı beklenen sözleşmeyle uyuşmuyor veya oturum geçersiz | 502 | High |
| [`GIBF-PRV-003`](#gibf-prv-003) | Gönderim sonucu henüz doğrulanamıyor (mutabakat gerekli) | 409 | High |
| [`GIBF-NET-001`](#gibf-net-001) | Dış servis bağlantısı kurulamadı veya zaman aşımına uğradı | 503 | Medium |
| [`GIBF-NET-002`](#gibf-net-002) | Kısa sürede çok fazla istek gönderildi | 429 | Medium |
| [`GIBF-DIR-001`](#gibf-dir-001) | Mükellef bilgisi doğrulanamadı | 422 | High |
| [`GIBF-DIR-002`](#gibf-dir-002) | Mükellef listesi veya PK etiketi güncelliği yetersiz | 422 | Medium |
| [`GIBF-INV-001`](#gibf-inv-001) | Mükerrer belge, işlem veya kayıt tespit edildi | 409 | High |
| [`GIBF-INV-002`](#gibf-inv-002) | Aynı idempotency anahtarı farklı içerikle kullanıldı | 409 | High |
| [`GIBF-INV-003`](#gibf-inv-003) | Kayıt için istenen durum geçişi geçersiz | 422 | Medium |
| [`GIBF-INV-004`](#gibf-inv-004) | Kayıt başka bir işlem tarafından güncellendi veya kullanılıyor | 409 | Medium |
| [`GIBF-VAL-001`](#gibf-val-001) | Alan veya alanlar arası doğrulama başarısız | 422 | Low |
| [`GIBF-CALC-001`](#gibf-calc-001) | Parasal toplamlar veya vergi hesapları tutarsız | 422 | High |
| [`GIBF-CALC-002`](#gibf-calc-002) | İşlem tarihi için doğrulanmış mali kural yok | 422 | High |
| [`GIBF-UBL-001`](#gibf-ubl-001) | UBL-TR XSD şema doğrulaması başarısız | 422 | High |
| [`GIBF-UBL-002`](#gibf-ubl-002) | Schematron veya UBL iş kuralı doğrulaması başarısız | 422 | High |
| [`GIBF-SIGN-001`](#gibf-sign-001) | Gerekli imzalama aracı veya sertifika kullanılamıyor | 422 | High |
| [`GIBF-SIGN-002`](#gibf-sign-002) | İmzalama işlemi tamamlanamadı | 422 | High |
| [`GIBF-SIGN-003`](#gibf-sign-003) | Sertifika veya hesap düzenleyici firma ile uyuşmuyor | 403 | High |
| [`GIBF-SIGN-004`](#gibf-sign-004) | e-Arşiv raporunun uzun dönemli imzası oluşturulamadı | 422 | High |
| [`GIBF-SIGN-005`](#gibf-sign-005) | İmza sertifikası veya cihazı kullanılamıyor | 403 | High |
| [`GIBF-EFAT-001`](#gibf-efat-001) | e-Fatura işlemi GİB tarafından reddedildi | 422 | High |
| [`GIBF-EARS-001`](#gibf-ears-001) | e-Arşiv işlemi, iptali veya raporu hatalı | 422 | High |
| [`GIBF-EARS-002`](#gibf-ears-002) | e-Arşiv raporu veya raporun istediği bilgi hazır değil | 422 | High |
| [`GIBF-ARCH-001`](#gibf-arch-001) | Kayıt veya arşiv içeriği bulunamadı | 404 | Medium |
| [`GIBF-ARCH-002`](#gibf-arch-002) | Arşiv, yedek veya yüklenen belgenin bütünlüğü doğrulanamadı | 409 | Critical |
| [`GIBF-DB-001`](#gibf-db-001) | Veri işlemi eşzamanlılık veya bütünlük nedeniyle tamamlanamadı | 409 | High |
| [`GIBF-JOB-001`](#gibf-job-001) | Yedekleme veya geri yükleme işi başlatılamadı | 422 | High |
| [`GIBF-IMPORT-001`](#gibf-import-001) | İçe veya dışa aktarılan kayıt sözleşmeye uymuyor | 422 | Low |
| [`GIBF-NOTIFY-001`](#gibf-notify-001) | Bildirim (e-posta / SMS) teslimi başarısız | 422 | Medium |
| [`GIBF-CARGO-001`](#gibf-cargo-001) | Kargo işlemi tamamlanamadı | 422 | Medium |
| [`GIBF-UPD-001`](#gibf-upd-001) | Veri paketi doğrulanamadı | 422 | High |
| [`GIBF-UPD-002`](#gibf-upd-002) | Yeni sürüm bilgisi alınamadı | 503 | Low |
| [`GIBF-UPD-003`](#gibf-upd-003) | Güncelleme paketi doğrulanamadı | 422 | High |
| [`GIBF-UPD-004`](#gibf-upd-004) | Güncelleme başlatılamadı veya tamamlanamadı | 422 | High |
| [`GIBF-UPD-005`](#gibf-upd-005) | Sistem güncelleme için bakımda | 503 | Low |
| [`GIBF-SETUP-001`](#gibf-setup-001) | Bu bilgisayar kurulum için uygun değil | - | Medium |
| [`GIBF-SETUP-002`](#gibf-setup-002) | Bilgisayarda daha yeni bir sürüm kurulu | - | Medium |
| [`GIBF-SETUP-003`](#gibf-setup-003) | Uygulama açık olduğu için kurulum sürdürülemedi | - | Medium |
| [`GIBF-SETUP-004`](#gibf-setup-004) | Dosyalar kopyalanamadı | - | High |
| [`GIBF-SYS-001`](#gibf-sys-001) | Beklenmeyen uygulama hatası | 500 | Critical |

### GIBF-AUTH-001

**Oturum geçersiz veya süresi dolmuş**

- **Kategori:** Kimlik Doğrulama
- **Teknik anlam:** İstek geçerli bir kullanıcı oturumu veya API anahtarı taşımıyor ya da oturum ek adım bekliyor.
- **Tetikleyen koşul:** Belirteç eksik, süresi dolmuş veya geçersiz kılınmış; parola ya da doğrulama kodu hatalı; hesap kilitli; parola değişikliği veya iki adımlı doğrulama zorunlu.
- **HTTP:** 401 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yeniden giriş yapın; MFA veya parola değişikliği gerekiyorsa ilgili adımı tamamlayın.
- **Yönetici/geliştirici çözümü:** Denetim izinde AUTH_LOGIN_* kayıtlarını, hesabın etkinliğini, kilit süresini ve firma güvenlik politikasını inceleyin.
- **Önem ve günlük düzeyi:** Warning / Information
- **Bileşen:** AuthService, PasswordChangeMiddleware, DesktopApiClient
- **Test kimliği:** `QA01_LoginLogoutAndRevokedToken`, `UI_06_ExpiredSessionIsRenewedWithoutLosingTheForm`
- **Çalışma zamanı kodları:** `UNAUTHORIZED`, `INVALID_CREDENTIALS`, `ACCOUNT_LOCKED`, `AUTH_LOGIN_FAILED`, `AUTH_LOGIN_LOCKED`, `AUTH_NO_SUBJECT`, `TOTP_REQUIRED`, `PASSWORD_CHANGE_REQUIRED`, `MFA_REQUIRED`, `REAUTH_REQUIRED`, `PASSWORD_WRONG`, `PASSWORD_POLICY`, `PASSWORD_MISMATCH`, `TOTP_INVALID`, `TOTP_NOT_STARTED`, `TOTP_ALREADY_ENABLED`, `SESSION_CLOSED`, `SESSION_USER_MISMATCH`, `USER_REQUIRED`, `WEBHOOK_INVALID_SECRET`

### GIBF-AUTHZ-001

**İşlem için gerekli yetki yok**

- **Kategori:** Yetkilendirme
- **Teknik anlam:** Kimlik doğrulandı, ancak kullanıcının rolü, ağ adresi veya görev ayrılığı kuralı işleme izin vermiyor.
- **Tetikleyen koşul:** Uç noktanın politikası rol tarafından karşılanmıyor; IP kuralı engelliyor; belgeyi hazırlayan kişi onaylamaya çalışıyor.
- **HTTP:** 403 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yetkili rol/politika ve IP erişim kurallarını yönetici ile doğrulayın.
- **Yönetici/geliştirici çözümü:** Kullanıcının rollerini Ekip ve yetki ekranından, IP kurallarını Güvenlik ekranından denetleyin; politikayı gevşetmeden doğru rolü verin.
- **Önem ve günlük düzeyi:** Warning / Information
- **Bileşen:** Yetki politikaları, SecurityShieldMiddleware, IpAccessPolicy
- **Test kimliği:** `QA02_PlatformEndpointsRejectEveryTenantRole`
- **Çalışma zamanı kodları:** `ACCESS_DENIED`, `MAKER_CHECKER`, `IP_ACCESS_DENIED`, `TENANT_IP_ACCESS_DENIED`, `IP_ACCESS_ADMIN_REQUIRED`, `SELF_BAN_FORBIDDEN`, `ONLY_LOCAL_LOCKOUT`, `AUDIT_PLATFORM_SCOPE`, `RULE_FOUR_EYES`, `SNAPSHOT_FOUR_EYES`, `FORBIDDEN`, `METHOD_NOT_ALLOWED`, `SCANNER_BLOCKED`, `SCRAPER_BLOCKED`, `WEBCOPY_BLOCKED`, `USER_RANK`, `USER_ROLE_ESCALATION`, `USER_TENANT_SCOPE`, `USER_SELF_DEACTIVATE`, `USER_SELF_TOTP_RESET`, `TOKEN_ROLE`, `API_KEY_ROLES`, `SECURITY_POLICY_MFA_FIRST`, `SNAPSHOT_STATUS`, `ESIGN_DEV_FORBIDDEN`, `ESIGN_SERVER_DEFAULT_FORBIDDEN`, `INTEGRATION_FORMALIZE_OWNER`, `TENANT_TAX_ID_PLATFORM_ONLY`

### GIBF-TENANT-001

**Firma veya profil bağlamı uyuşmuyor**

- **Kategori:** Firma İzolasyonu
- **Teknik anlam:** İstekteki firma bağlamı eksik, pasif veya kaydın ait olduğu firmadan farklı.
- **Tetikleyen koşul:** Firma seçilmeden firma işlemi istendi; X-Tenant-Id yetkisiz kullanıldı; profil başka firmaya ait.
- **HTTP:** 403 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Etkin firma seçimini ve ilgili GİB bağlantısının firma VKN/TCKN bilgisini kontrol edin.
- **Yönetici/geliştirici çözümü:** Kullanıcının firma atamasını ve profilin VKN/TCKN bilgisini karşılaştırın; satır düzeyi güvenlik politikasını devre dışı bırakmayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** TenantContextMiddleware, ProviderProfileService, SQL TenantIsolation
- **Test kimliği:** `QA03_TenantsCannotReachEachOthersRecords`, `UI_05_TenantSwitchClearsEveryScreen`
- **Çalışma zamanı kodları:** `TENANT_REQUIRED`, `TENANT_INACTIVE`, `TENANT_OVERRIDE`, `GIB_PORTAL_TAXID_MISMATCH`, `PROFILE_SCOPE_MISMATCH`

### GIBF-CFG-001

**Zorunlu bağlantı veya hesap ayarı eksik**

- **Kategori:** Yapılandırma
- **Teknik anlam:** İşlemin gerektirdiği bağlantı, hesap veya sistem ayarı kaydedilmemiş ya da geçersiz.
- **Tetikleyen koşul:** GİB bağlantısı, kargo, SMS, e-posta veya sistem ayarının zorunlu alanı boş.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** GİB Bağlantıları veya ilgili ayar ekranındaki zorunlu alanları tamamlayın.
- **Yönetici/geliştirici çözümü:** İlgili ayar ekranındaki alanları tamamlayın; sunucu ayarları appsettings/ortam değişkenlerinden geliyorsa sistem durumunu denetleyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** Ayar servisleri, DesktopApiClient
- **Test kimliği:** `QA05_ProfileCrud_MaskedSecret_Concurrency_And_PortalTypesRejected`
- **Çalışma zamanı kodları:** `SETTINGS_INVALID`, `SYSTEM_SETTINGS_INVALID`, `GIB_PORTAL_CREDENTIALS`, `EFATURA_PORTAL_CREDENTIALS`, `GIB_DIRECT_ENDPOINT_REQUIRED`, `CARGO_CREDENTIALS_MISSING`, `KARGONOMI_NOT_CONFIGURED`, `KARGONOMI_TOKEN_MISSING`, `NETGSM_NOT_CONFIGURED`, `PROFILE_SECRET_REQUIRED`, `CARGO_DISABLED`, `SECURITY_POLICY_INVALID`, `BACKUP_CONFIG_INVALID`, `BACKUP_SCHEDULE`, `INTEGRATION_NO_WEBHOOK`, `BACKUP_PASSPHRASE_REQUIRED`, `BACKUP_PASSPHRASE_WEAK`, `BACKUP_SECRET_UNREADABLE`

### GIBF-CFG-002

**Endpoint güvenlik veya doğrulama koşullarını karşılamıyor**

- **Kategori:** Yapılandırma Güvenliği
- **Teknik anlam:** Yapılandırılan adres izin listesinde değil, HTTPS kullanmıyor veya beklenmeyen bir hedefe yönlendiriyor.
- **Tetikleyen koşul:** GİB alan adı dışındaki uç nokta; iç ağ veya bulut metadata adresi; masaüstünde geçersiz sunucu adresi; HTTP yönlendirmesi.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yalnızca HTTPS üzerinden doğrulanmış resmî GİB veya sunucu adresini kullanın; adres değiştiyse parolayı yeniden girin.
- **Yönetici/geliştirici çözümü:** Adresi resmî GİB belgesindeki uç noktayla karşılaştırın; izin listesini genişletmeden önce adresin sahibini doğrulayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** GibDirectSoapClient, BackupStorageAdapters, DesktopApiClient
- **Test kimliği:** `TC_GIB_CONN_02_OfficialGibEndpointAllowlistEnforcesEnvironmentAndBlocksSsrf`, `TC_DESK_02_SwitchingHostClearsTokenAndBlocksRedirectTokenLeak`
- **Çalışma zamanı kodları:** `BACKUP_SSRF_BLOCKED`, `BACKUP_ENDPOINT`, `BACKUP_INSECURE_TRANSPORT`, `PROVIDER_ENDPOINT_DISALLOWED`, `PROFILE_HOST_SECRET_RESET_REQUIRED`, `INVALID_URL`, `SERVER_ADDRESS_INVALID`

### GIBF-CFG-003

**Test/canlı ortamı veya hesap kimliği uyuşmuyor**

- **Kategori:** Ortam Ayrımı
- **Teknik anlam:** Bağlantının Test/Canlı ortamı, sunucunun çalışma ortamı veya gereken GİB izni birbiriyle uyuşmuyor.
- **Tetikleyen koşul:** Test profiliyle canlı işlem; canlı kanal kapalı; doğrudan entegrasyon etkinleştirilmemiş.
- **HTTP:** 403 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Profil ortamı (Test/Canlı) ile belge/oturum ortamının birebir aynı olduğundan ve gerekli GİB izinlerinin etkinleştirildiğinden emin olun.
- **Yönetici/geliştirici çözümü:** Sunucu ortamını, profil ortamını ve GİB başvuru durumunu eşleştirin; canlı anahtarını yalnız GİB kabulünden sonra açın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** ProviderProfileService, SandboxEDocumentProvider, PortalAutomationPolicy
- **Test kimliği:** `TC_GIB_DIRECT_09_Provider_FailsClosed_And_UsesProfileConnection`
- **Çalışma zamanı kodları:** `GIB_PORTAL_ENVIRONMENT`, `GIB_PORTAL_PRODUCTION_DISABLED`, `GIB_PORTAL_TEST_ISSUANCE_DISABLED`, `EFATURA_PORTAL_TEST_ISSUANCE_DISABLED`, `EFATURA_PROD_REQUIRES_CERT`, `GIB_DIRECT_NOT_ENABLED`, `PROFILE_ENVIRONMENT_MISMATCH`

### GIBF-PRV-001

**Seçilen GİB bağlantı yöntemi bu operasyonu desteklemiyor**

- **Kategori:** GİB Bağlantı Yeteneği
- **Teknik anlam:** Seçilen kanalın yayımlanmış resmî sözleşmesi bu işlemi kapsamıyor.
- **Tetikleyen koşul:** Yayımlanmamış portal otomasyonu; bağlantı türünün yetenek matrisinde olmayan işlem; e-Fatura için sistem üzerinden iptal.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** GİB Bağlantıları yetenek matrisini inceleyin ve bu işlem için yetkili resmî GİB kanalını kullanın.
- **Yönetici/geliştirici çözümü:** docs/GIB_OFFICIAL_API_INVENTORY.md içindeki servis matrisini inceleyin; portal işlemlerini kullanıcı resmî ekranda yapar.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** ProviderProfileService, PortalAutomationPolicy, InvoiceService
- **Test kimliği:** `TC_PORTAL_GATE_01_PortalAutomation_IsBlockedOutsideExplicitDevelopmentLab`, `QA05_PortalAutomationIsBlocked_ButStatusAndOfficialLinksWork`
- **Çalışma zamanı kodları:** `PROVIDER_OPERATION_UNSUPPORTED`, `GIB_PORTAL_UNSUPPORTED`, `CARGO_CONFIRM_UNSUPPORTED`, `EFATURA_PORTAL_SIGN_EXTERNAL`, `CANCEL_VIA_GIB_PORTAL`, `CANCEL_NOT_SUPPORTED`, `GIB_PORTAL_AUTOMATION_UNSUPPORTED`, `INVOICE_CHANNEL`, `GIB_PORTAL_TEST_SIGN_RESTRICTED`

### GIBF-PRV-002

**GİB yanıtı beklenen sözleşmeyle uyuşmuyor veya oturum geçersiz**

- **Kategori:** GİB Sözleşmesi
- **Teknik anlam:** GİB veya başka bir uzak servis beklenen biçimde yanıt vermedi ya da oturumu geçersiz saydı.
- **Tetikleyen koşul:** SOAP Fault, şemaya uymayan yanıt, süresi dolmuş portal oturumu, okunamayan sunucu yanıtı.
- **HTTP:** 502 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** GİB oturumunu yenileyin, yanıt kaydını inceleyin ve belge durumunu sorgulamadan yeniden göndermeyin.
- **Yönetici/geliştirici çözümü:** Kanıt kasasındaki istek/yanıt kaydını ve GİB duyurularını inceleyin; ham yanıtı kullanıcıya iletmeyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** GibDirectSoapClient, GibPortalService, DesktopApiClient
- **Test kimliği:** `TC_GIB_DIRECT_02_SendFaults_NeverTurnAnUncertainResultIntoRejection`
- **Çalışma zamanı kodları:** `GIB_PORTAL_ERROR`, `GIB_PORTAL_SESSION_EXPIRED`, `GIB_PORTAL_NOT_CONNECTED`, `EFATURA_PORTAL_NOT_CONNECTED`, `GIB_PORTAL_EVIDENCE_INVALID`, `GIB_DIRECT_SOAP_FAULT`, `GIB_DIRECT_CONTRACT_ERROR`, `INVALID_RESPONSE`, `GIB_USERLIST_FORMAT`, `EFATURA_PORTAL_SESSION_EXPIRED`

### GIBF-PRV-003

**Gönderim sonucu henüz doğrulanamıyor (mutabakat gerekli)**

- **Kategori:** Mutabakat
- **Teknik anlam:** Uzak sistem isteği almış olabilir, ancak sonucu doğrulanamadı.
- **Tetikleyen koşul:** Gönderimden sonra yanıt kayboldu veya zaman aşımı oluştu; portalda taslak var; masaüstü yazma işleminin yanıtını alamadı.
- **HTTP:** 409 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yeni belge üretmeyin. Listeyi yenileyip kaydın durumunu kontrol edin; belge GİB'e gönderildiyse mutabakatın tamamlanmasını bekleyin.
- **Yönetici/geliştirici çözümü:** Kaydı elle yeniden göndermeyin. Mutabakat işçisinin durum sorgusunu bekleyin veya resmî ekrandan ETTN ile doğrulayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** GibDirectSoapClient, ReconciliationWorker, DesktopApiClient
- **Test kimliği:** `TC_GIB_DIRECT_07_Timeout_And_LostResponse_AreAmbiguous_But_ConnectFailureIsNot`, `UI_07_NetworkOutageShowsRetryAndLostResponseNeverCreatesASecondDraft`
- **Çalışma zamanı kodları:** `GIB_PORTAL_DRAFT_RECONCILIATION`, `GIB_PORTAL_RECONCILIATION`, `EFATURA_PORTAL_DRAFT_RECONCILIATION`, `PROVIDER_RESULT_AMBIGUOUS`, `RESULT_UNKNOWN`

### GIBF-NET-001

**Dış servis bağlantısı kurulamadı veya zaman aşımına uğradı**

- **Kategori:** Ağ ve Erişim
- **Teknik anlam:** Sunucuya veya uzak servise bağlantı kurulamadı ya da salt okunur istek zamanında yanıtlanmadı.
- **Tetikleyen koşul:** Ağ kesintisi, DNS/TLS hatası, uzak servis bakımı, zaman aşımı.
- **HTTP:** 503 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Evet
- **Kullanıcı çözümü:** Ağ erişimini ve servis durumunu kontrol edin; salt okunur sorgular güvenle tekrarlanabilir.
- **Yönetici/geliştirici çözümü:** Sunucunun /health/ready yanıtını, ağ kurallarını ve uzak servis duyurularını denetleyin. TLS doğrulamasını kapatmayın.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** DesktopApiClient, sağlayıcı istemcileri
- **Test kimliği:** `UI_07_NetworkOutageShowsRetryAndLostResponseNeverCreatesASecondDraft`
- **Çalışma zamanı kodları:** `PROVIDER_UNAVAILABLE`, `NETWORK`, `TIMEOUT`, `SERVICE_UNAVAILABLE`

### GIBF-NET-002

**Kısa sürede çok fazla istek gönderildi**

- **Kategori:** Ağ ve Erişim
- **Teknik anlam:** İstemci, uç nokta için tanımlı istek sınırını aştı.
- **Tetikleyen koşul:** Art arda hatalı giriş, yoğun otomasyon veya tarama davranışı.
- **HTTP:** 429 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Evet
- **Kullanıcı çözümü:** Kısa bir süre bekleyip yeniden deneyin.
- **Yönetici/geliştirici çözümü:** Sınırı yükseltmeden önce isteği gönderen adresi ve amacı günlükten belirleyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** Hız sınırlayıcı, SecurityShieldMiddleware
- **Test kimliği:** `ERR_UniformBodyForFrameworkResponses`
- **Çalışma zamanı kodları:** `RATE_LIMITED`, `CRAWL_RATE_LIMITED`

### GIBF-DIR-001

**Mükellef bilgisi doğrulanamadı**

- **Kategori:** Mükellef Dizini
- **Teknik anlam:** Alıcının kayıt durumu ile seçilen belge türü birbiriyle uyuşmuyor veya kayıt durumu doğrulanamadı.
- **Tetikleyen koşul:** Alıcı e-Fatura mükellefi değilken e-Fatura istendi; kayıt durumu onaydan sonra değişti.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Alıcının e-Fatura mükellefiyetini güncel GİB PK dizininden yeniden sorgulayın.
- **Yönetici/geliştirici çözümü:** GİB kullanıcı listesinin tarihini denetleyin; belirsiz sonuçta belge türünü elle e-Arşiv'e çevirmeyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** EFaturaDirectory, InvoiceService
- **Test kimliği:** `ProductionRoutingUsesCurrentInvoiceMailboxes`
- **Çalışma zamanı kodları:** `EFATURA_BUYER_NOT_REGISTERED`, `EFATURA_ONLY`, `INVOICE_ROUTE_CHANGED`

### GIBF-DIR-002

**Mükellef listesi veya PK etiketi güncelliği yetersiz**

- **Kategori:** Mükellef Dizini
- **Teknik anlam:** Alıcı için kullanılabilecek tek ve güncel posta kutusu etiketi belirlenemedi.
- **Tetikleyen koşul:** Alıcının birden fazla etiketi var veya seçilen etiket artık listede değil.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** GİB PK listesini eşitleyip güncel ve tekil alıcı posta kutusu etiketini seçin.
- **Yönetici/geliştirici çözümü:** Sistem ayarlarındaki GİB kullanıcı listesinin yolunu ve güncellenme zamanını denetleyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** EFaturaDirectory
- **Test kimliği:** `ProductionRoutingUsesCurrentInvoiceMailboxes`
- **Çalışma zamanı kodları:** `EFATURA_ALIAS`, `EFATURA_ALIAS_MISSING`

### GIBF-INV-001

**Mükerrer belge, işlem veya kayıt tespit edildi**

- **Kategori:** Belge Bütünlüğü
- **Teknik anlam:** Aynı belge, sipariş veya kayıt daha önce oluşturulmuş.
- **Tetikleyen koşul:** Aynı ETTN, belge numarası, sipariş veya kullanıcı kodu ikinci kez kaydedilmek istendi.
- **HTTP:** 409 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Mevcut kaydı kontrol edin; aynı işlem için ikincisini oluşturmayın.
- **Yönetici/geliştirici çözümü:** Benzersizlik kısıtını kaldırmayın; mevcut kaydı bulup işlemi onun üzerinden sürdürün.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** InvoiceRepository, OrderService, TenantRepository
- **Test kimliği:** `QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend`
- **Çalışma zamanı kodları:** `INVOICE_DUPLICATE`, `INVOICE_NUMBER_DUPLICATE`, `INCOMING_DUPLICATE`, `ORDER_ALREADY_INVOICED`, `ORDER_POSSIBLY_INVOICED`, `ORDER_DUPLICATE`, `ORDER_CARGO_EXISTS`, `USER_EXISTS`, `TENANT_EXISTS`, `CARGO_ALREADY_CONFIRMED`, `INTEGRATION_ORDER_LINK`, `INTEGRATION_LEGACY_ORDER`, `TAX_OFFICE_DUPLICATE`

### GIBF-INV-002

**Aynı idempotency anahtarı farklı içerikle kullanıldı**

- **Kategori:** Idempotency
- **Teknik anlam:** Tekilleştirme anahtarı eksik veya daha önce başka içerikle kullanılmış.
- **Tetikleyen koşul:** Aynı Idempotency-Key farklı fatura içeriğiyle gönderildi ya da anahtar hiç gönderilmedi.
- **HTTP:** 409 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yeni bir belge düzenliyorsanız yeni bir benzersiz Idempotency-Key üretin.
- **Yönetici/geliştirici çözümü:** Entegrasyonun her yeni belge için yeni, her tekrar için aynı anahtarı kullandığını doğrulayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** InvoiceService
- **Test kimliği:** `TC_IDEM_01_IdempotentPayloadComparisonDetectsDifferences`, `QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend`
- **Çalışma zamanı kodları:** `IDEMPOTENCY_CONFLICT`, `IDEMPOTENCY_KEY_REQUIRED`

### GIBF-INV-003

**Kayıt için istenen durum geçişi geçersiz**

- **Kategori:** Durum Makinesi
- **Teknik anlam:** İstenen işlem kaydın bulunduğu durumda yapılamaz.
- **Tetikleyen koşul:** Gönderilmiş belge düzenlenmek istendi; onaylanmamış belge imzalanmak istendi; iptal edilmiş sipariş faturalanmak istendi.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Belgenin güncel durumunu yenileyin ve bu duruma izin verilen iş akışını kullanın.
- **Yönetici/geliştirici çözümü:** Durum geçmişini inceleyin; durumu veritabanından elle değiştirmeyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** DocumentLifecycle, InvoiceService, CargoService
- **Test kimliği:** `QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend`
- **Çalışma zamanı kodları:** `INVOICE_STATE`, `INVOICE_EDIT_LOCKED`, `INVOICE_NOT_ISSUED`, `DOC_STATUS_TRANSITION`, `INCOMING_STATE`, `INCOMING_ALREADY_DECIDED`, `EFATURA_PORTAL_STATE`, `GIB_PORTAL_ALREADY_SIGNED`, `CARGO_STATE_CHANGED`, `ORDER_CANCELLED_INVOICE`, `ORDER_REFUNDED`, `CARGO_CANCEL_FORBIDDEN`, `CARGO_QUOTE_CHANGED`, `KARGONOMI_INVALID_STATE`, `SNAPSHOT_STATE`, `SNAPSHOT_ORDER`, `RULE_ALREADY_APPROVED`, `RULE_NO_PANEL_REVIEW`, `RULE_PACKAGE_APPROVED`, `TENANT_TAX_ID_LOCKED`, `TAX_OFFICE_BACKDATED`

### GIBF-INV-004

**Kayıt başka bir işlem tarafından güncellendi veya kullanılıyor**

- **Kategori:** Eşzamanlılık
- **Teknik anlam:** Kayıt, siz açtıktan sonra başka bir işlem tarafından değiştirildi veya şu anda kullanılıyor.
- **Tetikleyen koşul:** İki kullanıcı aynı kaydı düzenledi; kayıt kilitliyken ikinci işlem geldi; kullanımda olan bağlantı değiştirilmek istendi.
- **HTTP:** 409 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Kaydı yeniden yükleyip değişikliklerinizi güncel sürüm üzerinde tekrar uygulayın.
- **Yönetici/geliştirici çözümü:** Eşzamanlı düzenleyen kullanıcıları ve açık işleri denetim izinden belirleyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** InvoiceRepository, CatalogRepositories, ProviderProfileService
- **Test kimliği:** `QA07_StaleInvoiceEditIsRejected`, `QA07_CustomerAndProductConcurrency_And_Validation`, `UI_03_CustomerIsCreatedValidatedAndProtectedFromLostUpdates`
- **Çalışma zamanı kodları:** `INVOICE_CONCURRENCY`, `OPERATION_IN_PROGRESS`, `CATALOG_CONCURRENCY`, `PROFILE_CONCURRENCY`, `PROFILE_IN_USE`, `USER_CONCURRENCY`

### GIBF-VAL-001

**Alan veya alanlar arası doğrulama başarısız**

- **Kategori:** Doğrulama
- **Teknik anlam:** Gönderilen alanlardan biri eksik, biçimsiz veya başka bir alanla tutarsız.
- **Tetikleyen koşul:** Zorunlu alan boş; VKN/TCKN denetim hanesi hatalı; tarih aralığı ters; JSON gövdesi okunamadı.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İşaretli alan hatalarını düzeltip işlemi yeniden gönderin.
- **Yönetici/geliştirici çözümü:** Yanıttaki details ve errors alanları kusurlu alanı gösterir; entegrasyonun gönderdiği gövdeyi API belgesiyle karşılaştırın.
- **Önem ve günlük düzeyi:** Low / Information
- **Bileşen:** Denetleyiciler, InvoiceService, ComplianceEngine
- **Test kimliği:** `QA07_CustomerAndProductConcurrency_And_Validation`, `QA20_ErrorsCarryCatalogCodeAndCorrelation_WithoutInternals`
- **Çalışma zamanı kodları:** `INVOICE_VALIDATION`, `CUSTOMER_TAX_ID`, `CUSTOMER_TAX_ID_CHANGE`, `VKN_CHECKSUM`, `TCKN_CHECKSUM`, `VUK-230-001`, `VUK-230-002`, `VUK-230-003`, `VUK-230-004`, `VUK-231-001`, `DATE_RANGE`, `GIB_PORTAL_RANGE`, `DOCNO_FORMAT`, `DOCNO_PREFIX`, `INVOICE_PREFIX_RESERVED`, `GIB_PORTAL_ETTN`, `EFATURA_UUID`, `INVOICE_STATUS_INVALID`, `INVALID_HTTP_REQUEST`, `IP_INVALID`, `REQUEST_INVALID`, `UNSUPPORTED_MEDIA_TYPE`, `ANNOUNCEMENT_INVALID`, `API_KEY_EXPIRY`, `CATALOG_EXT_KIND`, `CATALOG_EXT_NAME`, `CUSTOMER_ANONYMOUS`, `DOCNO_SEQUENCE`, `DOCNO_YEAR`, `INCOMING_UUID`, `INTEGRATION_INVALID`, `INTEGRATION_KIND`, `INTEGRATION_NOT_MARKETPLACE`, `LEDGER_FIELDS`, `ORDER_CUSTOMER`, `ORDER_ITEMS`, `ORDER_LINE`, `ORDER_RANGE`, `TAXID_EMPTY`, `TAXID_LENGTH`, `TAXID_NOT_NUMERIC`, `TCKN_LEADING_ZERO`, `TEMPLATE_CHANNEL`, `TEMPLATE_LIMIT`, `TENANT_KIND`, `TENANT_PERSON_NAME`, `TENANT_PREFIX`, `TENANT_TAX_ID`, `OBJECTION_METHOD`, `OBJECTION_REFERENCE`, `OBJECTION_DATE`, `USER_CODE`, `USER_EMAIL`, `USER_PHONE`, `USER_ROLES`, `USER_ROLE_SCOPE`, `USER_TENANT`, `SEND_CHANNEL`, `TAX_OFFICE_UNKNOWN`, `BACKUP_NAME`, `BACKUP_SCOPE`

### GIBF-CALC-001

**Parasal toplamlar veya vergi hesapları tutarsız**

- **Kategori:** Finansal Doğruluk
- **Teknik anlam:** Satır, matrah, vergi, iskonto veya kur değerleri kurallara uymuyor ya da toplamlar birbirini tutmuyor.
- **Tetikleyen koşul:** Negatif miktar, matrahı aşan iskonto, tanımsız vergi oranı, eksik istisna kodu, geçersiz kur.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Satır miktar, birim fiyat, iskonto, KDV/tevkifat oranları ve döviz kuru bilgilerini kontrol edin.
- **Yönetici/geliştirici çözümü:** TaxEngine bulgusundaki kodu ve satır numarasını inceleyin; hesabı istemcide düzeltmeyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** TaxEngine, InvoiceService
- **Test kimliği:** `OrdersRoundHalfCentsPerLine`, `QA08_PreviewTotalsMatchTheStoredInvoiceAndWriteNothing`, `OversizedAmountIsRejectedBeforeStorage`
- **Çalışma zamanı kodları:** `INVOICE_TAX`, `INVOICE_EXCHANGE_RATE`, `INTEGRATION_TOTAL_MISMATCH`, `LEDGER_AMOUNT`, `LEDGER_SCALE`, `ORDER_DISCOUNT`, `PRODUCT_EXEMPTION`, `TAX-AMOUNT-RANGE`, `TAX-DISCOUNT`, `TAX-EXCHANGE-RATE`, `TAX-EXEMPTION-REQUIRED`, `TAX-EXEMPTION-UNEXPECTED`, `TAX-EXEMPTION-UNKNOWN`, `TAX-LINE-RANGE`, `TAX-NO-LINES`, `TAX-QUANTITY`, `TAX-UNIT-PRICE`, `TAX-VAT-RATE`, `TAX-WITHHOLDING-NO-VAT`, `TAX-WITHHOLDING-UNKNOWN`

### GIBF-CALC-002

**İşlem tarihi için doğrulanmış mali kural yok**

- **Kategori:** Mevzuat Kuralları
- **Teknik anlam:** Belge tarihi için onaylanmış yürürlük kuralı bulunmuyor.
- **Tetikleyen koşul:** Mevzuat kuralı incelenmemiş, süresi dolmuş veya tarih aralığı çakışıyor.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Mevzuat & Uyum ekranından yürürlük tarihli kuralların onaylandığını doğrulayın.
- **Yönetici/geliştirici çözümü:** Mevzuat ekranında kuralı resmî kaynağıyla karşılaştırıp iki farklı yetkiliye onaylatın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** ComplianceEngine, RuleReviewStore
- **Test kimliği:** `RegisteredBuyerRequiresRegisteredSellerWithOrWithoutRuleApproval`
- **Çalışma zamanı kodları:** `RULE_NOT_REVIEWED`, `RULE_RETIRED`, `EFFECTIVE_PERIOD_INVALID`, `INVOICE_PAPER`, `ACCOUNT-TYPE-ROUTING`, `COMPLIANCE-ACCOUNT-ROUTING`, `COMPLIANCE-NO-ROUTING-RULE`

### GIBF-UBL-001

**UBL-TR XSD şema doğrulaması başarısız**

- **Kategori:** UBL Doğrulama
- **Teknik anlam:** Belge UBL-TR 1.2.1 XSD şemasına uymuyor ya da XML okunamıyor.
- **Tetikleyen koşul:** Eksik zorunlu eleman, yanlış sıra, bozuk XML, sunucuda eksik veya bozuk şema paketi.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Üretilen UBL-TR XML belgesindeki şema ihlallerini ayrıntı listesinden giderin.
- **Yönetici/geliştirici çözümü:** Şema dosyaları eksikse Scripts/Install-GibOfficialSchemas.ps1 betiğini çalıştırın; doğrulamayı kapatmayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** UblValidator, UblInvoiceReader
- **Test kimliği:** `TC_UBL_XSD_01_OfficialGibUblTr121SchemasValidateSignedInvoiceAndRejectTamperedXml`
- **Çalışma zamanı kodları:** `UBL_INVALID`, `UBL-XSD`, `UBL-XSD-NOT-CONFIGURED`, `UBL-XSD-LOAD-FAILED`, `XML_EMPTY`, `XML_INVALID`, `XML_EMPTY_ROOT`, `XML_INVOICE_INCOMPLETE`, `INCOMING_XML`, `UBL_DECIMAL`, `UBL_EMPTY`, `UBL_NOT_INVOICE`, `UBL_NO_NUMBER`, `GIB_EARSIV_PACKAGE_INVALID`

### GIBF-UBL-002

**Schematron veya UBL iş kuralı doğrulaması başarısız**

- **Kategori:** UBL Doğrulama
- **Teknik anlam:** Belge şemaya uyuyor, ancak GİB Schematron iş kurallarından en az birini ihlal ediyor.
- **Tetikleyen koşul:** GİB kuralı ihlali; Schematron paketinin eksik olması; dönüşümün çalıştırılamaması.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** GİB Schematron iş kuralı uyarılarını giderin ve şema paketinin güncel olduğundan emin olun.
- **Yönetici/geliştirici çözümü:** details alanındaki GİB kural metnini izleyin; paket eksikse Scripts/Compile-GibSchematron.ps1 ile yeniden üretin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** UblValidator
- **Test kimliği:** `TC_UBL_SCHEMATRON_02_XsdValid_BusinessRuleViolations_Rejected_With_RuleId_And_CatalogCode`, `TC_SCHEMATRON_EQ_01_CompiledRulesMatchIndependentXPath2Engine`
- **Çalışma zamanı kodları:** `UBL_SCHEMATRON_FAILED`, `UBL-SCHEMATRON`, `UBL-SCHEMATRON-NOT-CONFIGURED`, `UBL-SCHEMATRON-LOAD-FAILED`, `QR_NO_NUMBER`, `UBL-SCHEMATRON-ERROR`

### GIBF-SIGN-001

**Gerekli imzalama aracı veya sertifika kullanılamıyor**

- **Kategori:** İmzalama
- **Teknik anlam:** İmza sertifikasına veya özel anahtarına erişilemiyor.
- **Tetikleyen koşul:** Parmak izi tanımlı değil; sertifika depoda yok; mali mühür takılı değil; hizmet hesabının anahtar izni yok.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Mali Mühür / e-İmza sertifikasının kurulu, erişilebilir ve geçerli olduğunu doğrulayın.
- **Yönetici/geliştirici çözümü:** Sertifikayı hizmet hesabının deposunda ve sürücüsüyle birlikte doğrulayın; özel anahtarı dışa aktarmayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** WindowsSigningProvider, Pkcs11SigningProvider, XadesSigner
- **Test kimliği:** `DynamicSigningProviderReturnsDomainErrorAndRecoversOnModeChange`
- **Çalışma zamanı kodları:** `CERTIFICATE_NOT_CONFIGURED`, `SIGN_CERT_NOT_CONFIGURED`, `SIGN_CERT_NOT_FOUND`, `SIGN_NO_KEY`, `SIGN_NO_PRIVATE_KEY`, `SIGN_PKCS11_LIBRARY`, `SIGN_PKCS11_MODULE`, `SIGN_PKCS11_PIN`, `SIGN_KEY_UNSUPPORTED`, `SIGN_STORE_INVALID`, `SIGN_SERVER_KEY_REQUIRED`, `SIGN_POLICY_INVALID`, `ESIGN_NOT_CONNECTED`, `ESIGN_BRIDGE_URL`, `SIGN_NO_PUBLIC_KEY`, `SIGN_USE_LOCAL_BRIDGE`, `ESIGN_THUMBPRINT`

### GIBF-SIGN-002

**İmzalama işlemi tamamlanamadı**

- **Kategori:** İmzalama
- **Teknik anlam:** İmza işlemi başladı, ancak tamamlanamadı veya onay kodu geçersiz.
- **Tetikleyen koşul:** Belge zaten imzalı; UBL imza alanı yok; SMS kodu hatalı ya da süresi geçmiş.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İmzalama veya SMS onay adımını hata açıklamasına göre yeniden deneyin.
- **Yönetici/geliştirici çözümü:** Denetim izindeki INVOICE_SIGN_FAILED kaydını inceleyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** XadesSigner, GibPortalService
- **Test kimliği:** `TC_OTP_LIFECYCLE_01_PendingSms_Scoped_SingleUse_And_TenantIsolated`
- **Çalışma zamanı kodları:** `INVOICE_SIGN_FAILED`, `SIGN_ALREADY_SIGNED`, `SIGN_NO_EXTENSION`, `GIB_PORTAL_SMS_CODE`, `GIB_PORTAL_SMS_EXPIRED`, `GIB_PORTAL_SMS_INVALID`, `GIB_PORTAL_TEST_NO_SMS`, `ESIGN_BRIDGE_CERT`, `ESIGN_CERT_INVALID`, `ESIGN_PAYLOAD_INVALID`, `ESIGN_PAYLOAD_REQUIRED`, `ESIGN_PFX_INVALID`, `ESIGN_PFX_SIZE`, `ESIGN_PREPARE_MISSING`, `SIGN_BUILD_ERROR`, `SIGN_TOKEN_ERROR`, `SIGN_VERIFY_FAILED`, `SIGN_BULK_SIZE`, `SIGN_QUEUE_VIEW`, `SIGN_DEVICE_INVALID`, `EFATURA_DRAFT_NOT_APPROVED`

### GIBF-SIGN-003

**Sertifika veya hesap düzenleyici firma ile uyuşmuyor**

- **Kategori:** İmza Güvenliği
- **Teknik anlam:** İmza sertifikasındaki VKN/TCKN belgeyi düzenleyen firmanınkiyle aynı değil.
- **Tetikleyen koşul:** Sunucuda tanımlı mali mühür başka bir firmaya ait veya sertifikada kimlik numarası yok.
- **HTTP:** 403 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Yalnızca belgeyi düzenleyen firmanın kendi Mali Mühür / sertifikasını kullanın.
- **Yönetici/geliştirici çözümü:** Her firmanın belgesini kendi mali mührüyle imzalayan kurulum kullanın; denetimi devre dışı bırakmayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** XadesSigner, InvoiceService
- **Test kimliği:** `SIGN_CertificateOwnerMustBeTheSupplier`
- **Çalışma zamanı kodları:** `SIGN_CERT_TAXID_MISMATCH`, `GIB_PORTAL_IDENTITY`, `ESIGN_DOCUMENT_MISMATCH`

### GIBF-SIGN-004

**e-Arşiv raporunun uzun dönemli imzası oluşturulamadı**

- **Kategori:** İmzalama
- **Teknik anlam:** Raporun GİB'in istediği XAdES-A imzası için gereken zaman damgası, sertifika zinciri veya iptal listesi alınamadı ya da doğrulanamadı.
- **Tetikleyen koşul:** Zaman damgası hizmeti tanımlı değil veya kontörü bitmiş; kök sertifika güvenilenler arasında değil; iptal listesine ulaşılamıyor; sertifika iptal edilmiş.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Platform yöneticinizden zaman damgası ayarını ve mali mührün geçerliliğini denetlemesini isteyin; rapor gönderilmedi ve yeniden denenebilir.
- **Yönetici/geliştirici çözümü:** Sistem ayarlarında zaman damgasını “Dene” ile sınayın, Signing:TrustedRootSha256 değerini Kamu SM kök sertifikasıyla karşılaştırın, sunucudan iptal listesi adresine erişimi denetleyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** TimestampService, CertificateEvidenceSource, ArchiveSigner
- **Test kimliği:** `TC_EARSIV_03`, `TC_EARSIV_04`
- **Çalışma zamanı kodları:** `EARSIV_TIMESTAMP_REQUIRED`, `EARSIV_TIMESTAMP_FAILED`, `EARSIV_CERTIFICATE_CHAIN`, `EARSIV_REVOCATION_UNAVAILABLE`, `EARSIV_CERTIFICATE_REVOKED`, `EARSIV_SIGNATURE_INVALID`

### GIBF-SIGN-005

**İmza sertifikası veya cihazı kullanılamıyor**

- **Kategori:** İmza Güvenliği
- **Teknik anlam:** Sertifikanın süresi, zinciri veya iptal durumu imzaya uygun değil ya da imza cihazının kaydı kaldırılmış.
- **Tetikleyen koşul:** Sertifikanın süresi doldu, iptal edildi veya askıya alındı; kökü güvenilenler arasında değil; masaüstü cihazı kaldırıldı.
- **HTTP:** 403 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** E-İmza Merkezi'nde sertifika geçerlilik durumunu denetleyin; kaldırılmış cihazı yeniden eşleştirin.
- **Yönetici/geliştirici çözümü:** Sunucunun Kamu SM OCSP ve iptal listesi adreslerine çıkışını doğrulayın. İptal edilmiş sertifika için Kamu SM'den yenisini alın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** CertificateValidationService, SigningDeviceService
- **Test kimliği:** `CERT_ValidationChecksChainOwnerPeriodAndRevocation`, `ESIGN_01_QueueBulkSigningDevicesAndTenantIsolation`
- **Çalışma zamanı kodları:** `SIGN_CERT_INVALID`, `SIGN_DEVICE_REVOKED`

### GIBF-EFAT-001

**e-Fatura işlemi GİB tarafından reddedildi**

- **Kategori:** e-Fatura
- **Teknik anlam:** GİB e-Fatura oturumu veya işlemi reddetti.
- **Tetikleyen koşul:** Portal girişi reddedildi veya hesap yetkili değil.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Ret gerekçesini inceleyip gerekli düzeltmeyi yapın veya yeni fatura düzenleyin.
- **Yönetici/geliştirici çözümü:** GİB hesabının e-Fatura yetkisini ve ortamını resmî portalda doğrulayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** EFaturaPortalService
- **Test kimliği:** `TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract`
- **Çalışma zamanı kodları:** `EFATURA_PORTAL_LOGIN_FAILED`

### GIBF-EARS-001

**e-Arşiv işlemi, iptali veya raporu hatalı**

- **Kategori:** e-Arşiv
- **Teknik anlam:** e-Arşiv iptali veya portal girişi GİB kurallarına takıldı.
- **Tetikleyen koşul:** İptal gerekçesi yok; iptal süresi geçmiş; GİB girişi reddetti.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İptal gerekçesini ve belge tarihini kontrol edin; süre geçtiyse GİB kılavuzundaki itiraz yolunu izleyin.
- **Yönetici/geliştirici çözümü:** Süre ve yöntem için güncel GİB e-Arşiv İptal/İtiraz kılavuzunu esas alın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** InvoiceService, GibPortalService
- **Test kimliği:** `QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend`
- **Çalışma zamanı kodları:** `GIB_PORTAL_LOGIN_FAILED`, `GIB_PORTAL_CANCEL_WINDOW`, `CANCEL_WINDOW_EXCEEDED`, `CANCEL_FAILED`, `CANCEL_REASON`

### GIBF-EARS-002

**e-Arşiv raporu veya raporun istediği bilgi hazır değil**

- **Kategori:** e-Arşiv
- **Teknik anlam:** e-Arşiv belgesi veya günlük rapor, GİB'in rapor kurallarının istediği bir bilgi ya da ayar olmadan hazırlanamaz.
- **Tetikleyen koşul:** GİB doğrudan e-Arşiv bağlantısı yok; internet satışı bilgileri veya ayrı seri eksik; gün henüz bitmedi; rapor GİB'in şema/Schematron kurallarına uymuyor.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Hata açıklamasındaki eksik bilgiyi tamamlayın; rapor ekranını yenileyip günün durumunu denetleyin.
- **Yönetici/geliştirici çözümü:** Varsayılan e-Arşiv bağlantısını, genel HTTPS adresini (App:PublicUrl) ve DAL/Gib/earsiv paketini denetleyin; paket eksikse Scripts/Install-GibOfficialSchemas.ps1 betiğini çalıştırın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** EArchiveReportService, EArchiveReportValidator, InvoiceService
- **Test kimliği:** `TC_EARSIV_01`, `EARSIV_10_FromInvoiceToAcceptedReport_WithLostResponse_Rejection_And_LateRecords`
- **Çalışma zamanı kodları:** `EARSIV_CONNECTION_REQUIRED`, `EARSIV_PUBLIC_URL_REQUIRED`, `EARSIV_INTERNET_PREFIX_REQUIRED`, `EARSIV_INTERNET_SALE_INCOMPLETE`, `EARSIV_REPORT_DAY_OPEN`, `EARSIV_REPORT_EMPTY`, `EARSIV_REPORT_STATE`, `EARSIV_REPORT_INVALID`, `EARSIV_PACKAGE_MISSING`

### GIBF-ARCH-001

**Kayıt veya arşiv içeriği bulunamadı**

- **Kategori:** Kayıt ve Belge Arşivi
- **Teknik anlam:** İstenen kayıt, belge veya dosya bulunamadı ya da bu kullanıcıya görünmüyor.
- **Tetikleyen koşul:** Kayıt silinmiş veya başka firmaya ait; belge henüz imzalanmamış; resmî belge alınmamış.
- **HTTP:** 404 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Listeyi yenileyin ve doğru firmayı seçtiğinizden emin olun; belge ise imzalandığını kontrol edin.
- **Yönetici/geliştirici çözümü:** Kaydın firmasını ve kanıt kasası klasörünün erişimini denetleyin.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** Denetleyiciler, EvidenceVault
- **Test kimliği:** `QA03_TenantsCannotReachEachOthersRecords`
- **Çalışma zamanı kodları:** `NOT_FOUND`, `GIB_DOCUMENT_NOT_AVAILABLE`, `GIB_PDF_UNAVAILABLE`, `CARGO_LABEL_UNAVAILABLE`, `CARGO_LABEL_DRAFT`, `CARGO_EXTERNAL_ID_MISSING`

### GIBF-ARCH-002

**Arşiv, yedek veya yüklenen belgenin bütünlüğü doğrulanamadı**

- **Kategori:** Bütünlük
- **Teknik anlam:** Saklanan veya yüklenen dosyanın içeriği beklenen özetle ya da biçimle uyuşmuyor.
- **Tetikleyen koşul:** Yedek arşivi bozuk, değiştirilmiş veya güvenli sınırları aşıyor; parola yanlış; portal belgesi faturayla uyuşmuyor.
- **HTTP:** 409 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Dosya/arşiv bütünlüğünü denetleyin; bozuk veya değiştirilmiş arşivi geri yüklemeyin.
- **Yönetici/geliştirici çözümü:** Dosyayı kaynağından yeniden alın. Bütünlük hatası veren kaydı düzeltmeye çalışmayın, olay olarak inceleyin.
- **Önem ve günlük düzeyi:** Critical / Error
- **Bileşen:** BackupService, PortalDocumentImportService, EvidenceVault
- **Test kimliği:** `QA25_FailedRestoreLeavesDatabaseUnchanged`, `QA18_ManualPortalDocumentIsLinkedOnlyWhenItMatches`
- **Çalışma zamanı kodları:** `GIB_PORTAL_EVIDENCE`, `BACKUP_INTEGRITY_FAILED`, `BACKUP_DECRYPT_FAILED`, `BACKUP_MANIFEST_INVALID`, `BACKUP_MANIFEST_MISSING`, `BACKUP_PATH_TRAVERSAL`, `BACKUP_ZIP_BOMB_LIMIT`, `BACKUP_ARCHIVE_TOO_MANY_ENTRIES`, `PORTAL_DOCUMENT_MISMATCH`, `BACKUP_CRLF_REJECTED`, `BACKUP_KEY_INVALID`, `EARSIV_PACKAGE_CORRUPT`

### GIBF-DB-001

**Veri işlemi eşzamanlılık veya bütünlük nedeniyle tamamlanamadı**

- **Kategori:** Veritabanı
- **Teknik anlam:** Veritabanı hazır değil veya veri bütünlüğü kuralı işlemi durdurdu.
- **Tetikleyen koşul:** Şema güncellenmemiş; değişmez belge güncellenmek istendi; geri yükleme mevcut kayıtlarla çakıştı.
- **HTTP:** 409 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İşlemi yinelemeyin; istek kimliğini yöneticinize iletin.
- **Yönetici/geliştirici çözümü:** database/ altındaki güncelleme betiğini yedek aldıktan sonra uygulayın; tetikleyici ve kısıtları kapatmayın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** SQL Server tetikleyicileri, BackupService, Program
- **Test kimliği:** `QA25_InstallScriptIsRepeatable`, `QA25_FailedRestoreLeavesDatabaseUnchanged`
- **Çalışma zamanı kodları:** `DATABASE_NOT_READY`, `SNAPSHOT_STALE`, `BACKUP_RESTORE_CONFLICT`

### GIBF-JOB-001

**Yedekleme veya geri yükleme işi başlatılamadı**

- **Kategori:** Arka Plan İşleri
- **Teknik anlam:** Yedekleme veya geri yükleme işi güvenli biçimde sürdürülemiyor.
- **Tetikleyen koşul:** Birleştirme onayı verilmedi; kapsam geçersiz; yedekte tablo yok.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Kapsamı ve onay kutusunu kontrol edip işlemi yeniden başlatın.
- **Yönetici/geliştirici çözümü:** İş kaydındaki son hatayı inceleyin; geri yüklemeyi önce ayrı bir kopyada deneyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** BackupService
- **Test kimliği:** `QA25_BackupRestoresDeletedRecordsExactly_And_KeepsArchiveFiles`
- **Çalışma zamanı kodları:** `RESTORE_MERGE_CONFIRMATION`, `RESTORE_SCOPE`, `BACKUP_EMPTY`, `BACKUP_NO_TABLES`, `BACKUP_RESTORE_PERMISSION`

### GIBF-IMPORT-001

**İçe veya dışa aktarılan kayıt sözleşmeye uymuyor**

- **Kategori:** Aktarım
- **Teknik anlam:** İçe veya dışa aktarılan dosya sınırları aşıyor ya da desteklenmeyen türde.
- **Tetikleyen koşul:** Satır veya dosya boyutu sınırı aşıldı; görsel türü desteklenmiyor; liste aktarım sırasında değişti.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Filtreyi daraltın veya dosya biçimi ve satır sınırlarını kontrol edin.
- **Yönetici/geliştirici çözümü:** Sınırları yükseltmeden önce sunucu belleğini ve istek boyutu ayarını değerlendirin.
- **Önem ve günlük düzeyi:** Low / Information
- **Bileşen:** ExportService, DocumentsArchiveController
- **Test kimliği:** `ExportKeepsSupplementaryCharactersAndReportsOversize`
- **Çalışma zamanı kodları:** `EXPORT_LIMIT`, `EXPORT_CHANGED`, `ZIP_LIMIT`, `INCOMING_SIZE`, `LOGO_EMPTY`, `LOGO_SIZE`, `LOGO_TYPE`

### GIBF-NOTIFY-001

**Bildirim (e-posta / SMS) teslimi başarısız**

- **Kategori:** İletişim
- **Teknik anlam:** E-posta veya SMS gönderilemedi ya da müşteri bağlantı kodu doğrulanamadı.
- **Tetikleyen koşul:** SMTP/Netgsm hatası; ayarlar eksik; müşteri kodu art arda yanlış girdi.
- **HTTP:** 422 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** SMTP/Netgsm ayarlarını ve alıcı iletişim bilgisini doğrulayıp yalnızca bildirimi yeniden deneyin.
- **Yönetici/geliştirici çözümü:** Gönderim kayıtlarındaki son hatayı ve sağlayıcı bakiyesini inceleyin. Faturanın durumu bildirimden etkilenmez.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** MessagingWorker, PublicInvoiceController
- **Test kimliği:** `TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract`
- **Çalışma zamanı kodları:** `MESSAGING_INVALID`, `MESSAGING_TEST`, `INVOICE_LINK_CODE_FAILED`, `INVOICE_LINK_CODE_LOCKED`

### GIBF-CARGO-001

**Kargo işlemi tamamlanamadı**

- **Kategori:** Kargo
- **Teknik anlam:** Kargo taşıyıcısı veya gönderi verisi işlemi engelledi.
- **Tetikleyen koşul:** Taşıyıcı hariç tutulmuş; paket bilgisi eksik; alıcı adı, adresi veya telefonu taşıyıcının kuralına uymuyor.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Gönderi, paket ve alıcı bilgilerini kontrol edip yeniden deneyin.
- **Yönetici/geliştirici çözümü:** Taşıyıcı hesabını ve yanıt kaydını inceleyin; belge gönderiminden bağımsız bir işlemdir.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** CargoService, KargonomiClient
- **Test kimliği:** `TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract`
- **Çalışma zamanı kodları:** `CARGO_CARRIER_EXCLUDED`, `CARGO_PACKAGES`, `CARGO_INVALID_EXT_ID`, `KARGONOMI_BUYER_ADDRESS`, `KARGONOMI_BUYER_NAME`, `KARGONOMI_BUYER_PHONE`

### GIBF-UPD-001

**Veri paketi doğrulanamadı**

- **Kategori:** Veri Güncelleme
- **Teknik anlam:** Vergi dairesi veya mevzuat veri paketi onaylanmış sürümle eşleşmiyor.
- **Tetikleyen koşul:** Veri paketi incelenmeden uygulanmak istendi veya içerik karşılaştırması değişti.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Paketi yeniden içe aktarıp farkları inceleyin.
- **Yönetici/geliştirici çözümü:** Paketi resmî kaynaktan yeniden alıp fark ekranında inceleyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** TaxOfficeImportService
- **Test kimliği:** `TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract`
- **Çalışma zamanı kodları:** `SNAPSHOT_DIFF`, `SNAPSHOT_NOT_APPROVED`

### GIBF-UPD-002

**Yeni sürüm bilgisi alınamadı**

- **Kategori:** Sistem Güncellemesi
- **Teknik anlam:** GitHub yayın bilgisi veya paket dosyası okunamadı. Son başarılı denetim korunur.
- **Tetikleyen koşul:** Ağ, DNS veya TLS hatası; GitHub istek sınırı; beklenmeyen yanıt.
- **HTTP:** 503 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Daha sonra yeniden denetleyin; mevcut sürüm çalışmayı sürdürür.
- **Yönetici/geliştirici çözümü:** Sunucunun api.github.com ve github.com adreslerine HTTPS çıkışını denetleyin. İstek sınırında panelde yazan zamana kadar bekleyin.
- **Önem ve günlük düzeyi:** Low / Information
- **Bileşen:** GitHubReleaseClient, UpdateService
- **Test kimliği:** `UPD_SourceErrorsAreDistinctAndKeepTheLastSuccess`
- **Çalışma zamanı kodları:** `UPDATE_SOURCE_NOT_FOUND`, `UPDATE_SOURCE_FORBIDDEN`, `UPDATE_SOURCE_RATE_LIMITED`, `UPDATE_SOURCE_UNAVAILABLE`, `UPDATE_SOURCE_INVALID`, `UPDATE_SOURCE_DNS`, `UPDATE_SOURCE_TLS`, `UPDATE_SOURCE_NETWORK`, `UPDATE_SOURCE_TIMEOUT`, `UPDATE_DOWNLOAD_INTERRUPTED`

### GIBF-UPD-003

**Güncelleme paketi doğrulanamadı**

- **Kategori:** Sistem Güncellemesi
- **Teknik anlam:** İmza, yayın kimliği, dosya özeti, içerik veya veritabanı şeması beklenen değerle uyuşmuyor.
- **Tetikleyen koşul:** Eksik ya da değiştirilmiş dosya, güvenilmeyen anahtar, yanlış platform, uyumsuz şema veya tehlikeli ZIP yolu.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Paketi kurmayın. Yayın düzeltildiğinde yeniden indirin.
- **Yönetici/geliştirici çözümü:** Yayın sahibine bildirin. Doğrulamayı atlamak için ayar yoktur; gerekiyorsa docs/guncelleme.md içindeki elle dağıtımı kullanın.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** UpdateVerifier, PackageArchive
- **Test kimliği:** `UPD_VerifierRejectsEveryMismatch`, `UPD_PackageRejectsUnsafeContent`
- **Çalışma zamanı kodları:** `UPDATE_MANIFEST_INVALID`, `UPDATE_MANIFEST_MISMATCH`, `UPDATE_SIGNATURE_INVALID`, `UPDATE_KEY_UNKNOWN`, `UPDATE_TRUST_INVALID`, `UPDATE_TRUST_MISSING`, `UPDATE_PACKAGE_SIZE`, `UPDATE_PACKAGE_HASH`, `UPDATE_PACKAGE_INVALID`, `UPDATE_PACKAGE_PATH`, `UPDATE_PACKAGE_CONTENT`, `UPDATE_PACKAGE_VERSION`, `UPDATE_PACKAGE_TOO_LARGE`, `UPDATE_PACKAGE_MISSING`, `UPDATE_REDIRECT_REJECTED`, `UPDATE_PLATFORM`, `UPDATE_NO_PACKAGE`, `UPDATE_TAG_INVALID`, `UPDATE_NOT_NEWER`, `UPDATE_SCHEMA_INCOMPATIBLE`, `UPDATE_MIGRATION_REQUIRED`

### GIBF-UPD-004

**Güncelleme başlatılamadı veya tamamlanamadı**

- **Kategori:** Sistem Güncellemesi
- **Teknik anlam:** Kurulum ön koşulu sağlanmadı ya da yeni sürüm açılmadığı için önceki sürüme dönüldü.
- **Tetikleyen koşul:** Yardımcı uygulama çalışmıyor; işler zamanında bitmedi; disk veya yetki yetersiz; veritabanı yedeklenemedi veya güncellenemedi; sağlık denetimi başarısız.
- **HTTP:** 422 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İşlem kaydındaki açıklamayı izleyin. Önceki sürüm geri yüklendiyse sistemi kullanmayı sürdürebilirsiniz.
- **Yönetici/geliştirici çözümü:** Yardımcı uygulama günlüğünü ve docs/guncelleme.md içindeki kurtarma adımlarını inceleyin.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** UpdateService, UpdateEngine
- **Test kimliği:** `UPD_FailedStartRestoresThePreviousVersion`, `UPD_FailedRollbackKeepsMaintenance`
- **Çalışma zamanı kodları:** `UPDATE_DISABLED`, `UPDATE_CONFIG_INVALID`, `UPDATE_POLICY_INVALID`, `UPDATE_NOTIFY_ONLY`, `UPDATE_IN_PROGRESS`, `UPDATE_HELPER_UNAVAILABLE`, `UPDATE_REQUEST_INVALID`, `UPDATE_DISK_SPACE`, `UPDATE_FILE_ACCESS`, `UPDATE_TARGET_NOT_EMPTY`, `UPDATE_SITE_INVALID`, `UPDATE_SITE_CHANGED`, `UPDATE_SITE_UNHEALTHY`, `UPDATE_FOREIGN_MAINTENANCE`, `UPDATE_PREVIOUSLY_FAILED`, `UPDATE_WINDOW_MISSED`, `UPDATE_DRAIN_TIMEOUT`, `UPDATE_STOP_TIMEOUT`, `UPDATE_INTERRUPTED`, `UPDATE_HEALTH_FAILED`, `UPDATE_NOT_READY`, `UPDATE_WRONG_VERSION`, `UPDATE_NO_PREVIOUS`, `UPDATE_ROLLBACK_INCOMPATIBLE`, `UPDATE_ROLLED_BACK`, `UPDATE_RESTORE_INCOMPLETE`, `UPDATE_ROLLBACK_FAILED`, `UPDATE_UNEXPECTED`, `UPDATE_DATABASE_ACCESS`, `UPDATE_DATABASE_BACKUP`, `UPDATE_DATABASE_FAILED`

### GIBF-UPD-005

**Sistem güncelleme için bakımda**

- **Kategori:** Sistem Güncellemesi
- **Teknik anlam:** Kurulumdan önce yeni yazma işlemleri durduruldu; başlamış işlemler tamamlanıyor.
- **Tetikleyen koşul:** Yönetici onaylı veya zamanlanmış bir güncelleme başladı.
- **HTTP:** 503 · **Geçici:** Evet · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Birkaç dakika bekleyip işlemi yeniden deneyin. Okuma ekranları çalışmayı sürdürür.
- **Yönetici/geliştirici çözümü:** Bakım uzun sürerse Sistem durumu ekranındaki işlem kaydını inceleyin.
- **Önem ve günlük düzeyi:** Low / Information
- **Bileşen:** MaintenanceGate
- **Test kimliği:** `UPD_MaintenanceBlocksNewWorkAndLetsStartedWorkFinish`
- **Çalışma zamanı kodları:** `MAINTENANCE_MODE`

### GIBF-SETUP-001

**Bu bilgisayar kurulum için uygun değil**

- **Kategori:** Masaüstü Kurulumu
- **Teknik anlam:** Windows sürümü veya işlemci mimarisi uygulamanın çalışma zamanı tarafından desteklenmiyor.
- **Tetikleyen koşul:** Kurulum sihirbazının başlangıç denetimi.
- **HTTP:** - · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** 64 bit Windows 10 22H2, Windows 11 veya Windows Server 2016 ve üzeri bir bilgisayar kullanın.
- **Yönetici/geliştirici çözümü:** Desteklenen sürümler docs/DESKTOP_SETUP_GUIDE.md içindedir. Sessiz kurulum çıkış kodu 1 döner.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** installer/GIBFrameworkDeskop.iss
- **Test kimliği:** `SET-19`
- **Çalışma zamanı kodları:** `SETUP_UNSUPPORTED_WINDOWS`

### GIBF-SETUP-002

**Bilgisayarda daha yeni bir sürüm kurulu**

- **Kategori:** Masaüstü Kurulumu
- **Teknik anlam:** Eski sürüm yeni sürümün ayar dosyalarını okuyamayabileceği için üzerine kurulmaz.
- **Tetikleyen koşul:** Kurulu sürüm, kurulum paketinin sürümünden büyük.
- **HTTP:** - · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Kurulu sürümü kullanın. Eski sürüm gerçekten gerekiyorsa önce uygulamayı kaldırın.
- **Yönetici/geliştirici çözümü:** Kaldırma kullanıcı verilerini korur. Sessiz kurulum çıkış kodu 1 döner.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** installer/GIBFrameworkDeskop.iss
- **Test kimliği:** `SET-09`
- **Çalışma zamanı kodları:** `SETUP_DOWNGRADE_BLOCKED`

### GIBF-SETUP-003

**Uygulama açık olduğu için kurulum sürdürülemedi**

- **Kategori:** Masaüstü Kurulumu
- **Teknik anlam:** Çalışan uygulamanın dosyaları değiştirilemez; kurulum uygulamayı zorla kapatmaz.
- **Tetikleyen koşul:** Uygulamanın kilidi kurulum veya kaldırma sırasında bulunuyor.
- **HTTP:** - · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Kaydedilmemiş işinizi kaydedip GIB Framework Desktop uygulamasını kapatın ve kurulumu yeniden başlatın.
- **Yönetici/geliştirici çözümü:** Sessiz kurulum bu durumda çıkış kodu 1 döner; uygulamayı süreç sonlandırarak kapatmayın.
- **Önem ve günlük düzeyi:** Medium / Information
- **Bileşen:** installer/GIBFrameworkDeskop.iss, Program
- **Test kimliği:** `SET-10`
- **Çalışma zamanı kodları:** `SETUP_APP_RUNNING`

### GIBF-SETUP-004

**Dosyalar kopyalanamadı**

- **Kategori:** Masaüstü Kurulumu
- **Teknik anlam:** Disk alanı yetersiz, hedef klasöre yazılamıyor veya kurulum yarıda kesildi.
- **Tetikleyen koşul:** Kurulum motorunun hazırlık ya da kopyalama aşaması hata verdi (çıkış kodu 4, 5 veya 8).
- **HTTP:** - · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** Boş disk alanını ve seçtiğiniz klasöre yazma izninizi kontrol edip kurulumu yeniden başlatın.
- **Yönetici/geliştirici çözümü:** /LOG ile üretilen günlükte ilk hata satırını bulun. Aynı kurulum yeniden çalıştırılarak onarılır.
- **Önem ve günlük düzeyi:** High / Warning
- **Bileşen:** installer/GIBFrameworkDeskop.iss
- **Test kimliği:** `SET-11`
- **Çalışma zamanı kodları:** `SETUP_COPY_FAILED`

### GIBF-SYS-001

**Beklenmeyen uygulama hatası**

- **Kategori:** Sistem
- **Teknik anlam:** Uygulama öngörülmeyen bir durumla karşılaştı; ayrıntı kullanıcıya gösterilmez.
- **Tetikleyen koşul:** İşlenmemiş istisna; PDF üretiminde yazı tipi hatası.
- **HTTP:** 500 · **Geçici:** Hayır · **Güvenli otomatik tekrar:** Hayır
- **Kullanıcı çözümü:** İşlemi bir kez daha deneyin; sürerse istek kimliğini yöneticinize iletin.
- **Yönetici/geliştirici çözümü:** İstek kimliğiyle sunucu günlüğündeki tam istisnayı bulun; destek paketinde sırların maskelendiğini doğrulayın.
- **Önem ve günlük düzeyi:** Critical / Error
- **Bileşen:** ExceptionHandlingMiddleware, UiHelpers
- **Test kimliği:** `QA20_ErrorsCarryCatalogCodeAndCorrelation_WithoutInternals`
- **Çalışma zamanı kodları:** `INTERNAL_ERROR`, `PDF_ENCODING`, `PDF_GLYPH`, `CERTIFICATE_READ_FAILED`

## 3. Çalışma zamanı kodları (391)

| Kod | Kanonik kod | Kaynak |
|---|---|---|
| `ACCESS_DENIED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `ACCOUNT_LOCKED` | `GIBF-AUTH-001` | `GIBFramework/Controllers/AuthController.cs` |
| `ANNOUNCEMENT_INVALID` | `GIBF-VAL-001` | `GIBFramework/Controllers/AnnouncementsController.cs` |
| `API_KEY_EXPIRY` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/ApiKeys.cs` |
| `API_KEY_ROLES` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/ApiKeys.cs` |
| `AUDIT_PLATFORM_SCOPE` | `GIBF-AUTHZ-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `AUTH_NO_SUBJECT` | `GIBF-AUTH-001` | `GIBFramework/Base/Extensions/ClaimsPrincipalExtensions.cs` |
| `BACKUP_ARCHIVE_TOO_MANY_ENTRIES` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_CONFIG_INVALID` | `GIBF-CFG-001` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_CRLF_REJECTED` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_DECRYPT_FAILED` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_EMPTY` | `GIBF-JOB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_ENDPOINT` | `GIBF-CFG-002` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_INSECURE_TRANSPORT` | `GIBF-CFG-002` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_INTEGRITY_FAILED` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_KEY_INVALID` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_MANIFEST_INVALID` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_MANIFEST_MISSING` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_NAME` | `GIBF-VAL-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_NO_TABLES` | `GIBF-JOB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_PASSPHRASE_WEAK` | `GIBF-CFG-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_PATH_TRAVERSAL` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_RESTORE_CONFLICT` | `GIBF-DB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_RESTORE_PERMISSION` | `GIBF-JOB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_SCHEDULE` | `GIBF-CFG-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_SCOPE` | `GIBF-VAL-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `BACKUP_SSRF_BLOCKED` | `GIBF-CFG-002` | `GIBFramework/Services/Backup/BackupStorageAdapters.cs` |
| `BACKUP_ZIP_BOMB_LIMIT` | `GIBF-ARCH-002` | `GIBFramework/Services/Backup/BackupService.cs` |
| `CANCEL_FAILED` | `GIBF-EARS-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CANCEL_NOT_SUPPORTED` | `GIBF-PRV-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CANCEL_REASON` | `GIBF-EARS-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CANCEL_VIA_GIB_PORTAL` | `GIBF-PRV-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CANCEL_WINDOW_EXCEEDED` | `GIBF-EARS-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CARGO_ALREADY_CONFIRMED` | `GIBF-INV-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_CANCEL_FORBIDDEN` | `GIBF-INV-003` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_CARRIER_EXCLUDED` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_CONFIRM_UNSUPPORTED` | `GIBF-PRV-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_CREDENTIALS_MISSING` | `GIBF-CFG-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_DISABLED` | `GIBF-CFG-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_EXTERNAL_ID_MISSING` | `GIBF-ARCH-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_INVALID_EXT_ID` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_LABEL_DRAFT` | `GIBF-ARCH-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_LABEL_UNAVAILABLE` | `GIBF-ARCH-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_PACKAGES` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_QUOTE_CHANGED` | `GIBF-INV-003` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CARGO_STATE_CHANGED` | `GIBF-INV-003` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `CATALOG_CONCURRENCY` | `GIBF-INV-004` | `GIBFramework/DAL/Catalog/CatalogRepositories.cs` |
| `CATALOG_EXT_KIND` | `GIBF-VAL-001` | `GIBFramework/Controllers/CatalogExtController.cs` |
| `CATALOG_EXT_NAME` | `GIBF-VAL-001` | `GIBFramework/Controllers/CatalogExtController.cs` |
| `CERTIFICATE_NOT_CONFIGURED` | `GIBF-SIGN-001` | `GIBFramework/Controllers/ESignController.cs` |
| `CRAWL_RATE_LIMITED` | `GIBF-NET-002` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `CUSTOMER_ANONYMOUS` | `GIBF-VAL-001` | `GIBFramework/Controllers/CatalogControllers.cs` |
| `CUSTOMER_TAX_ID` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `CUSTOMER_TAX_ID_CHANGE` | `GIBF-VAL-001` | `GIBFramework/Controllers/CatalogControllers.cs` |
| `DATABASE_NOT_READY` | `GIBF-DB-001` | `GIBFramework/Program.cs` |
| `DATE_RANGE` | `GIBF-VAL-001` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `DOCNO_FORMAT` | `GIBF-VAL-001` | `GIBFramework/Models/Documents/DocumentNumber.cs` |
| `DOCNO_PREFIX` | `GIBF-VAL-001` | `GIBFramework/Models/Documents/DocumentNumber.cs` |
| `DOCNO_SEQUENCE` | `GIBF-VAL-001` | `GIBFramework/Models/Documents/DocumentNumber.cs` |
| `DOCNO_YEAR` | `GIBF-VAL-001` | `GIBFramework/Models/Documents/DocumentNumber.cs` |
| `DOC_STATUS_TRANSITION` | `GIBF-INV-003` | `GIBFramework/Models/Documents/DocumentLifecycle.cs` |
| `EARSIV_CERTIFICATE_CHAIN` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/CertificateEvidence.cs` |
| `EARSIV_CERTIFICATE_REVOKED` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/CertificateEvidence.cs` |
| `EARSIV_CONNECTION_REQUIRED` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_INTERNET_PREFIX_REQUIRED` | `GIBF-EARS-002` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `EARSIV_INTERNET_SALE_INCOMPLETE` | `GIBF-EARS-002` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `EARSIV_PACKAGE_CORRUPT` | `GIBF-ARCH-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_PACKAGE_MISSING` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportValidator.cs` |
| `EARSIV_PUBLIC_URL_REQUIRED` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveLinkPolicy.cs` |
| `EARSIV_REPORT_DAY_OPEN` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_REPORT_EMPTY` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_REPORT_INVALID` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_REPORT_STATE` | `GIBF-EARS-002` | `GIBFramework/Services/EArchive/EArchiveReportService.cs` |
| `EARSIV_REVOCATION_UNAVAILABLE` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/CertificateEvidence.cs` |
| `EARSIV_SIGNATURE_INVALID` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/ArchiveSigner.cs` |
| `EARSIV_TIMESTAMP_FAILED` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/ArchiveSigner.cs` |
| `EARSIV_TIMESTAMP_REQUIRED` | `GIBF-SIGN-004` | `GIBFramework/Services/Signing/TimestampService.cs` |
| `EFATURA_ALIAS` | `GIBF-DIR-002` | `GIBFramework/Services/Compliance/EFaturaDirectory.cs` |
| `EFATURA_ALIAS_MISSING` | `GIBF-DIR-002` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_BUYER_NOT_REGISTERED` | `GIBF-DIR-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `EFATURA_DRAFT_NOT_APPROVED` | `GIBF-SIGN-002` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_ONLY` | `GIBF-DIR-001` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_CREDENTIALS` | `GIBF-CFG-001` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_DRAFT_RECONCILIATION` | `GIBF-PRV-003` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_LOGIN_FAILED` | `GIBF-EFAT-001` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_NOT_CONNECTED` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_SESSION_EXPIRED` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PORTAL_SIGN_EXTERNAL` | `GIBF-PRV-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `EFATURA_PORTAL_STATE` | `GIBF-INV-003` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_PROD_REQUIRES_CERT` | `GIBF-CFG-003` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFATURA_UUID` | `GIBF-VAL-001` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `EFFECTIVE_PERIOD_INVALID` | `GIBF-CALC-002` | `GIBFramework/Base/EffectivePeriod.cs` |
| `ESIGN_BRIDGE_CERT` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `ESIGN_BRIDGE_URL` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `ESIGN_CERT_INVALID` | `GIBF-SIGN-002` | `GIBFramework/Controllers/ESignController.cs` |
| `ESIGN_DEV_FORBIDDEN` | `GIBF-AUTHZ-001` | `GIBFramework/Controllers/ESignController.cs` |
| `ESIGN_DOCUMENT_MISMATCH` | `GIBF-SIGN-003` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `ESIGN_NOT_CONNECTED` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `ESIGN_PAYLOAD_INVALID` | `GIBF-SIGN-002` | `GIBFramework/Controllers/ESignController.cs` |
| `ESIGN_PAYLOAD_REQUIRED` | `GIBF-SIGN-002` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `ESIGN_PFX_INVALID` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `ESIGN_PFX_SIZE` | `GIBF-SIGN-002` | `GIBFramework/Controllers/ESignController.cs` |
| `ESIGN_PREPARE_MISSING` | `GIBF-SIGN-002` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `ESIGN_SERVER_DEFAULT_FORBIDDEN` | `GIBF-AUTHZ-001` | `GIBFramework/Controllers/ESignController.cs` |
| `ESIGN_THUMBPRINT` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `EXPORT_CHANGED` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/InvoicesController.cs` |
| `EXPORT_LIMIT` | `GIBF-IMPORT-001` | `GIBFramework/Services/Documents/ExportService.cs` |
| `GIB_DIRECT_CONTRACT_ERROR` | `GIBF-PRV-002` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `GIB_DIRECT_ENDPOINT_REQUIRED` | `GIBF-CFG-001` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `GIB_DIRECT_NOT_ENABLED` | `GIBF-CFG-003` | `GIBFramework/Infrastructure/Providers/SandboxEDocumentProvider.cs` |
| `GIB_DOCUMENT_NOT_AVAILABLE` | `GIBF-ARCH-001` | `GIBFramework/Controllers/IntegrationControllers.cs` |
| `GIB_EARSIV_PACKAGE_INVALID` | `GIBF-UBL-001` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `GIB_PDF_UNAVAILABLE` | `GIBF-ARCH-001` | `GIBFramework/Controllers/EFaturaPortalController.cs` |
| `GIB_PORTAL_ALREADY_SIGNED` | `GIBF-INV-003` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_AUTOMATION_UNSUPPORTED` | `GIBF-PRV-001` | `GIBFramework/Infrastructure/GibPortal/PortalAutomationPolicy.cs` |
| `GIB_PORTAL_CANCEL_WINDOW` | `GIBF-EARS-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_CREDENTIALS` | `GIBF-CFG-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_DRAFT_RECONCILIATION` | `GIBF-PRV-003` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_ENVIRONMENT` | `GIBF-CFG-003` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_ERROR` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_ETTN` | `GIBF-VAL-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_EVIDENCE_INVALID` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_LOGIN_FAILED` | `GIBF-EARS-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_NOT_CONNECTED` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_PRODUCTION_DISABLED` | `GIBF-CFG-003` | `GIBFramework/Infrastructure/GibPortal/PortalAutomationPolicy.cs` |
| `GIB_PORTAL_RANGE` | `GIBF-VAL-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_RECONCILIATION` | `GIBF-PRV-003` | `GIBFramework/Controllers/InvoicesController.cs` |
| `GIB_PORTAL_SESSION_EXPIRED` | `GIBF-PRV-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_SMS_CODE` | `GIBF-SIGN-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_SMS_EXPIRED` | `GIBF-SIGN-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_SMS_INVALID` | `GIBF-SIGN-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_TAXID_MISMATCH` | `GIBF-TENANT-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_TEST_NO_SMS` | `GIBF-SIGN-002` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_TEST_SIGN_RESTRICTED` | `GIBF-PRV-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_PORTAL_UNSUPPORTED` | `GIBF-PRV-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `GIB_USERLIST_FORMAT` | `GIBF-PRV-002` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `IDEMPOTENCY_CONFLICT` | `GIBF-INV-002` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `IDEMPOTENCY_KEY_REQUIRED` | `GIBF-INV-002` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INCOMING_ALREADY_DECIDED` | `GIBF-INV-003` | `GIBFramework/DAL/Incoming/IncomingInvoiceRepository.cs` |
| `INCOMING_DUPLICATE` | `GIBF-INV-001` | `GIBFramework/DAL/Incoming/IncomingInvoiceRepository.cs` |
| `INCOMING_SIZE` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/InvoicesController.cs` |
| `INCOMING_STATE` | `GIBF-INV-003` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs` |
| `INCOMING_UUID` | `GIBF-VAL-001` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs` |
| `INCOMING_XML` | `GIBF-UBL-001` | `GIBFramework/Services/Incoming/IncomingInvoiceService.cs` |
| `INTEGRATION_FORMALIZE_OWNER` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_INVALID` | `GIBF-VAL-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_KIND` | `GIBF-VAL-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_LEGACY_ORDER` | `GIBF-INV-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_NOT_MARKETPLACE` | `GIBF-VAL-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_NO_WEBHOOK` | `GIBF-CFG-001` | `GIBFramework/Services/Integrations/IntegrationService.cs` |
| `INTEGRATION_ORDER_LINK` | `GIBF-INV-001` | `GIBFramework/DAL/Messaging/MessagingRepositories.cs` |
| `INTEGRATION_TOTAL_MISMATCH` | `GIBF-CALC-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INVALID_CREDENTIALS` | `GIBF-AUTH-001` | `GIBFramework/Controllers/AuthController.cs` |
| `INVALID_URL` | `GIBF-CFG-002` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `INVOICE_CHANNEL` | `GIBF-PRV-001` | `GIBFramework/Services/GibPortal/GibPortalService.cs` |
| `INVOICE_CONCURRENCY` | `GIBF-INV-004` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs` |
| `INVOICE_DUPLICATE` | `GIBF-INV-001` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs` |
| `INVOICE_EDIT_LOCKED` | `GIBF-INV-003` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INVOICE_EXCHANGE_RATE` | `GIBF-CALC-001` | `GIBFramework/Models/Invoices/Invoice.cs` |
| `INVOICE_NOT_ISSUED` | `GIBF-INV-003` | `GIBFramework/Controllers/IntegrationControllers.cs` |
| `INVOICE_NUMBER_DUPLICATE` | `GIBF-INV-001` | `GIBFramework/DAL/Invoices/InvoiceRepository.cs` |
| `INVOICE_PAPER` | `GIBF-CALC-002` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INVOICE_PREFIX_RESERVED` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `INVOICE_ROUTE_CHANGED` | `GIBF-DIR-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INVOICE_STATE` | `GIBF-INV-003` | `GIBFramework/Services/GibPortal/EFaturaPortalService.cs` |
| `INVOICE_STATUS_INVALID` | `GIBF-VAL-001` | `GIBFramework/Controllers/InvoicesController.cs` |
| `INVOICE_TAX` | `GIBF-CALC-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `INVOICE_VALIDATION` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `IP_ACCESS_DENIED` | `GIBF-AUTHZ-001` | `GIBFramework/Program.cs` |
| `IP_INVALID` | `GIBF-VAL-001` | `GIBFramework/Services/Security/SecurityShieldService.cs` |
| `KARGONOMI_BUYER_ADDRESS` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/KargonomiClient.cs` |
| `KARGONOMI_BUYER_NAME` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/KargonomiClient.cs` |
| `KARGONOMI_BUYER_PHONE` | `GIBF-CARGO-001` | `GIBFramework/Services/Cargo/KargonomiClient.cs` |
| `KARGONOMI_INVALID_STATE` | `GIBF-INV-003` | `GIBFramework/Services/Cargo/KargonomiClient.cs` |
| `KARGONOMI_NOT_CONFIGURED` | `GIBF-CFG-001` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `KARGONOMI_TOKEN_MISSING` | `GIBF-CFG-001` | `GIBFramework/Services/Cargo/KargonomiClient.cs` |
| `LEDGER_AMOUNT` | `GIBF-CALC-001` | `GIBFramework/Controllers/CatalogExtController.cs` |
| `LEDGER_FIELDS` | `GIBF-VAL-001` | `GIBFramework/Controllers/CatalogExtController.cs` |
| `LEDGER_SCALE` | `GIBF-CALC-001` | `GIBFramework/Controllers/CatalogExtController.cs` |
| `LOGO_EMPTY` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/MessagingControllers.cs` |
| `LOGO_SIZE` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/MessagingControllers.cs` |
| `LOGO_TYPE` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/MessagingControllers.cs` |
| `MAINTENANCE_MODE` | `GIBF-UPD-005` | `GIBFramework/Program.cs` |
| `MAKER_CHECKER` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `MESSAGING_INVALID` | `GIBF-NOTIFY-001` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs` |
| `MESSAGING_TEST` | `GIBF-NOTIFY-001` | `GIBFramework/Controllers/MessagingControllers.cs` |
| `METHOD_NOT_ALLOWED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `MFA_REQUIRED` | `GIBF-AUTH-001` | `GIBFramework/Middleware/PasswordChangeMiddleware.cs` |
| `NETGSM_NOT_CONFIGURED` | `GIBF-CFG-001` | `GIBFramework/Controllers/MessagingControllers.cs` |
| `OBJECTION_DATE` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `OBJECTION_METHOD` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `OBJECTION_REFERENCE` | `GIBF-VAL-001` | `GIBFramework/Services/Invoices/InvoiceService.cs` |
| `ONLY_LOCAL_LOCKOUT` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Security/SecurityShieldService.cs` |
| `OPERATION_IN_PROGRESS` | `GIBF-INV-004` | `GIBFramework/DAL/SqlConnectionFactory.cs` |
| `ORDER_ALREADY_INVOICED` | `GIBF-INV-001` | `GIBFramework/Controllers/InvoicesController.cs` |
| `ORDER_CANCELLED_INVOICE` | `GIBF-INV-003` | `GIBFramework/Controllers/InvoicesController.cs` |
| `ORDER_CARGO_EXISTS` | `GIBF-INV-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_CUSTOMER` | `GIBF-VAL-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_DISCOUNT` | `GIBF-CALC-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_DUPLICATE` | `GIBF-INV-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_ITEMS` | `GIBF-VAL-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_LINE` | `GIBF-VAL-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_POSSIBLY_INVOICED` | `GIBF-INV-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_RANGE` | `GIBF-VAL-001` | `GIBFramework/Services/Orders/OrderService.cs` |
| `ORDER_REFUNDED` | `GIBF-INV-003` | `GIBFramework/Services/Orders/OrderService.cs` |
| `PASSWORD_CHANGE_REQUIRED` | `GIBF-AUTH-001` | `GIBFramework/Middleware/PasswordChangeMiddleware.cs` |
| `PASSWORD_POLICY` | `GIBF-AUTH-001` | `GIBFramework/Services/Auth/AuthService.cs` |
| `PASSWORD_WRONG` | `GIBF-AUTH-001` | `GIBFramework/Services/Auth/AuthService.cs` |
| `PDF_ENCODING` | `GIBF-SYS-001` | `GIBFramework/Services/Documents/Pdf/PdfBuilder.cs` |
| `PDF_GLYPH` | `GIBF-SYS-001` | `GIBFramework/Services/Documents/Pdf/PdfFallback.cs` |
| `PORTAL_DOCUMENT_MISMATCH` | `GIBF-ARCH-002` | `GIBFramework/Services/Invoices/PortalDocumentImportService.cs` |
| `PRODUCT_EXEMPTION` | `GIBF-CALC-001` | `GIBFramework/Controllers/CatalogControllers.cs` |
| `PROFILE_CONCURRENCY` | `GIBF-INV-004` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `PROFILE_ENVIRONMENT_MISMATCH` | `GIBF-CFG-003` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `PROFILE_HOST_SECRET_RESET_REQUIRED` | `GIBF-CFG-002` | `GIBFramework/Services/Cargo/CargoService.cs` |
| `PROFILE_IN_USE` | `GIBF-INV-004` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `PROFILE_SCOPE_MISMATCH` | `GIBF-TENANT-001` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `PROFILE_SECRET_REQUIRED` | `GIBF-CFG-001` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `PROVIDER_ENDPOINT_DISALLOWED` | `GIBF-CFG-002` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `PROVIDER_OPERATION_UNSUPPORTED` | `GIBF-PRV-001` | `GIBFramework/Infrastructure/Providers/SandboxEDocumentProvider.cs` |
| `PROVIDER_RESULT_AMBIGUOUS` | `GIBF-PRV-003` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `PROVIDER_UNAVAILABLE` | `GIBF-NET-001` | `GIBFramework/Services/Providers/ProviderProfileService.cs` |
| `QR_NO_NUMBER` | `GIBF-UBL-002` | `GIBFramework/Services/Qr/QrCodeService.cs` |
| `REAUTH_REQUIRED` | `GIBF-AUTH-001` | `GIBFramework/Middleware/RequireRecentAuthAttribute.cs` |
| `RESTORE_MERGE_CONFIRMATION` | `GIBF-JOB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `RESTORE_SCOPE` | `GIBF-JOB-001` | `GIBFramework/Services/Backup/BackupService.cs` |
| `RULE_ALREADY_APPROVED` | `GIBF-INV-003` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `RULE_FOUR_EYES` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `RULE_NOT_REVIEWED` | `GIBF-CALC-002` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `RULE_NO_PANEL_REVIEW` | `GIBF-INV-003` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `RULE_PACKAGE_APPROVED` | `GIBF-INV-003` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `RULE_RETIRED` | `GIBF-CALC-002` | `GIBFramework/Services/Compliance/RuleReviewStore.cs` |
| `SCANNER_BLOCKED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `SCRAPER_BLOCKED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `SECURITY_POLICY_INVALID` | `GIBF-CFG-001` | `GIBFramework/Services/Auth/SecurityPolicyService.cs` |
| `SECURITY_POLICY_MFA_FIRST` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/SecurityPolicyService.cs` |
| `SELF_BAN_FORBIDDEN` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Security/SecurityShieldService.cs` |
| `SEND_CHANNEL` | `GIBF-VAL-001` | `GIBFramework/Controllers/IntegrationControllers.cs` |
| `SETTINGS_INVALID` | `GIBF-CFG-001` | `GIBFramework/Controllers/CatalogControllers.cs` |
| `SIGN_ALREADY_SIGNED` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/XadesSigner.cs` |
| `SIGN_BUILD_ERROR` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/XadesSigner.cs` |
| `SIGN_BULK_SIZE` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/SigningQueueService.cs` |
| `SIGN_CERT_NOT_CONFIGURED` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Providers/GibDirectSoapClient.cs` |
| `SIGN_CERT_NOT_FOUND` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/CertificateProviders.cs` |
| `SIGN_CERT_TAXID_MISMATCH` | `GIBF-SIGN-003` | `GIBFramework/Controllers/ESignController.cs` |
| `SIGN_DEVICE_INVALID` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/SigningDeviceService.cs` |
| `SIGN_DEVICE_REVOKED` | `GIBF-SIGN-005` | `GIBFramework/Services/Signing/SigningDeviceService.cs` |
| `SIGN_KEY_UNSUPPORTED` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/SigningAlgorithms.cs` |
| `SIGN_NO_EXTENSION` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/XadesSigner.cs` |
| `SIGN_NO_KEY` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/SigningCredential.cs` |
| `SIGN_NO_PRIVATE_KEY` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/CertificateProviders.cs` |
| `SIGN_NO_PUBLIC_KEY` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/SigningAlgorithms.cs` |
| `SIGN_PKCS11_LIBRARY` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/Pkcs11Module.cs` |
| `SIGN_PKCS11_MODULE` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/Pkcs11SigningProvider.cs` |
| `SIGN_PKCS11_PIN` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/Pkcs11SigningProvider.cs` |
| `SIGN_POLICY_INVALID` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/SigningPolicyService.cs` |
| `SIGN_QUEUE_VIEW` | `GIBF-SIGN-002` | `GIBFramework/DAL/Signing/SigningRepository.cs` |
| `SIGN_SERVER_KEY_REQUIRED` | `GIBF-SIGN-001` | `GIBFramework/Controllers/SigningCenterController.cs` |
| `SIGN_STORE_INVALID` | `GIBF-SIGN-001` | `GIBFramework/Infrastructure/Signing/CertificateProviders.cs` |
| `SIGN_TOKEN_ERROR` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/SigningAlgorithms.cs` |
| `SIGN_USE_LOCAL_BRIDGE` | `GIBF-SIGN-001` | `GIBFramework/Services/Signing/WebSigningSessionStore.cs` |
| `SIGN_VERIFY_FAILED` | `GIBF-SIGN-002` | `GIBFramework/Services/Signing/SigningAlgorithms.cs` |
| `SNAPSHOT_DIFF` | `GIBF-UPD-001` | `GIBFramework/Services/TaxOffices/TaxOfficeImportService.cs` |
| `SNAPSHOT_FOUR_EYES` | `GIBF-AUTHZ-001` | `GIBFramework/Models/TaxOffices/TaxOfficeSourceSnapshot.cs` |
| `SNAPSHOT_NOT_APPROVED` | `GIBF-UPD-001` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs` |
| `SNAPSHOT_ORDER` | `GIBF-INV-003` | `GIBFramework/DAL/TaxOffices/TaxOfficeRepository.cs` |
| `SNAPSHOT_STALE` | `GIBF-DB-001` | `GIBFramework/Services/TaxOffices/TaxOfficeImportService.cs` |
| `SNAPSHOT_STATE` | `GIBF-INV-003` | `GIBFramework/DAL/TaxOffices/TaxOfficeRepository.cs` |
| `SNAPSHOT_STATUS` | `GIBF-AUTHZ-001` | `GIBFramework/Models/TaxOffices/TaxOfficeSourceSnapshot.cs` |
| `SYSTEM_SETTINGS_INVALID` | `GIBF-CFG-001` | `GIBFramework/Infrastructure/AppSettingsSync.cs` |
| `TAX-AMOUNT-RANGE` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-DISCOUNT` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-EXCHANGE-RATE` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-EXEMPTION-REQUIRED` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-EXEMPTION-UNEXPECTED` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-EXEMPTION-UNKNOWN` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-LINE-RANGE` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-NO-LINES` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-QUANTITY` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-UNIT-PRICE` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-VAT-RATE` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-WITHHOLDING-NO-VAT` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAX-WITHHOLDING-UNKNOWN` | `GIBF-CALC-001` | `GIBFramework/Services/Tax/TaxEngine.cs` |
| `TAXID_EMPTY` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `TAXID_LENGTH` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `TAXID_NOT_NUMERIC` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `TAX_OFFICE_BACKDATED` | `GIBF-INV-003` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs` |
| `TAX_OFFICE_DUPLICATE` | `GIBF-INV-001` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs` |
| `TAX_OFFICE_UNKNOWN` | `GIBF-VAL-001` | `GIBFramework/Models/TaxOffices/TaxOfficeCatalog.cs` |
| `TCKN_CHECKSUM` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `TCKN_LEADING_ZERO` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `TEMPLATE_CHANNEL` | `GIBF-VAL-001` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs` |
| `TEMPLATE_LIMIT` | `GIBF-VAL-001` | `GIBFramework/Services/Messaging/MessagingSettingsService.cs` |
| `TENANT_EXISTS` | `GIBF-INV-001` | `GIBFramework/DAL/Tenants/TenantRepository.cs` |
| `TENANT_INACTIVE` | `GIBF-TENANT-001` | `GIBFramework/Controllers/EFaturaPortalController.cs` |
| `TENANT_IP_ACCESS_DENIED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/TenantContextMiddleware.cs` |
| `TENANT_KIND` | `GIBF-VAL-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TENANT_OVERRIDE` | `GIBF-TENANT-001` | `GIBFramework/Middleware/TenantContextMiddleware.cs` |
| `TENANT_PERSON_NAME` | `GIBF-VAL-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TENANT_PREFIX` | `GIBF-VAL-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TENANT_REQUIRED` | `GIBF-TENANT-001` | `GIBFramework/Contracts/ITenantContext.cs` |
| `TENANT_TAX_ID` | `GIBF-VAL-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TENANT_TAX_ID_LOCKED` | `GIBF-INV-003` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TENANT_TAX_ID_PLATFORM_ONLY` | `GIBF-AUTHZ-001` | `GIBFramework/Controllers/PlatformControllers.cs` |
| `TOKEN_ROLE` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/TokenService.cs` |
| `TOTP_ALREADY_ENABLED` | `GIBF-AUTH-001` | `GIBFramework/Services/Auth/AuthService.cs` |
| `TOTP_INVALID` | `GIBF-AUTH-001` | `GIBFramework/Services/Auth/AuthService.cs` |
| `TOTP_NOT_STARTED` | `GIBF-AUTH-001` | `GIBFramework/Services/Auth/AuthService.cs` |
| `TOTP_REQUIRED` | `GIBF-AUTH-001` | `GIBFramework/Controllers/AuthController.cs` |
| `UBL-SCHEMATRON` | `GIBF-UBL-002` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `UBL-SCHEMATRON-ERROR` | `GIBF-UBL-002` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL-SCHEMATRON-LOAD-FAILED` | `GIBF-UBL-002` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL-SCHEMATRON-NOT-CONFIGURED` | `GIBF-UBL-002` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL-XSD` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL-XSD-LOAD-FAILED` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL-XSD-NOT-CONFIGURED` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblValidator.cs` |
| `UBL_DECIMAL` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs` |
| `UBL_EMPTY` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs` |
| `UBL_NOT_INVOICE` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblInvoiceReader.cs` |
| `UBL_NO_NUMBER` | `GIBF-UBL-001` | `GIBFramework/Services/Ubl/UblInvoiceWriter.cs` |
| `UBL_SCHEMATRON_FAILED` | `GIBF-UBL-002` | `GIBFramework/Services/Invoices/InvoiceService.ClientSign.cs` |
| `UPDATE_CONFIG_INVALID` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_DATABASE_ACCESS` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/DatabaseUpgrade.cs` |
| `UPDATE_DATABASE_BACKUP` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/DatabaseUpgrade.cs` |
| `UPDATE_DATABASE_FAILED` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/DatabaseUpgrade.cs` |
| `UPDATE_DISABLED` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/UpdateEnvironment.cs` |
| `UPDATE_DISK_SPACE` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_DOWNLOAD_INTERRUPTED` | `GIBF-UPD-002` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_DRAIN_TIMEOUT` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_FOREIGN_MAINTENANCE` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/ApplicationControl.cs` |
| `UPDATE_HELPER_UNAVAILABLE` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/UpdateService.cs` |
| `UPDATE_IN_PROGRESS` | `GIBF-UPD-004` | `GIBFramework/Controllers/UpdatesController.cs` |
| `UPDATE_KEY_UNKNOWN` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateTrust.cs` |
| `UPDATE_MANIFEST_INVALID` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateManifest.cs` |
| `UPDATE_MANIFEST_MISMATCH` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_MIGRATION_REQUIRED` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_NOTIFY_ONLY` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/UpdateService.cs` |
| `UPDATE_NOT_NEWER` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateVerifier.cs` |
| `UPDATE_NO_PACKAGE` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateService.cs` |
| `UPDATE_NO_PREVIOUS` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_PACKAGE_CONTENT` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/PackageArchive.cs` |
| `UPDATE_PACKAGE_HASH` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/PackageArchive.cs` |
| `UPDATE_PACKAGE_INVALID` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/PackageArchive.cs` |
| `UPDATE_PACKAGE_MISSING` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_PACKAGE_PATH` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/Installer/SiteFiles.cs` |
| `UPDATE_PACKAGE_SIZE` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_PACKAGE_VERSION` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/PackageArchive.cs` |
| `UPDATE_PLATFORM` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateVerifier.cs` |
| `UPDATE_POLICY_INVALID` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/UpdatePolicy.cs` |
| `UPDATE_PREVIOUSLY_FAILED` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_REDIRECT_REJECTED` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_REQUEST_INVALID` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_RESTORE_INCOMPLETE` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/SiteFiles.cs` |
| `UPDATE_ROLLBACK_INCOMPATIBLE` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_SCHEMA_INCOMPATIBLE` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/DatabaseIdentity.cs` |
| `UPDATE_SIGNATURE_INVALID` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateTrust.cs` |
| `UPDATE_SITE_CHANGED` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_SITE_INVALID` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_SITE_UNHEALTHY` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `UPDATE_SOURCE_DNS` | `GIBF-UPD-002` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_SOURCE_NETWORK` | `GIBF-UPD-002` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_SOURCE_TIMEOUT` | `GIBF-UPD-002` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_SOURCE_TLS` | `GIBF-UPD-002` | `GIBFramework/Services/Updates/GitHubReleaseClient.cs` |
| `UPDATE_STOP_TIMEOUT` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/ApplicationControl.cs` |
| `UPDATE_TAG_INVALID` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateWorkspace.cs` |
| `UPDATE_TARGET_NOT_EMPTY` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/PackageArchive.cs` |
| `UPDATE_TRUST_INVALID` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateTrust.cs` |
| `UPDATE_TRUST_MISSING` | `GIBF-UPD-003` | `GIBFramework/Services/Updates/UpdateService.cs` |
| `UPDATE_WINDOW_MISSED` | `GIBF-UPD-004` | `GIBFramework/Services/Updates/Installer/UpdateEngine.cs` |
| `USER_CODE` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_CONCURRENCY` | `GIBF-INV-004` | `GIBFramework/DAL/Identity/UserRepository.cs` |
| `USER_EMAIL` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_EXISTS` | `GIBF-INV-001` | `GIBFramework/DAL/Identity/UserRepository.cs` |
| `USER_PHONE` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_RANK` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_REQUIRED` | `GIBF-AUTH-001` | `GIBFramework/Contracts/ITenantContext.cs` |
| `USER_ROLES` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_ROLE_ESCALATION` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_ROLE_SCOPE` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_SELF_DEACTIVATE` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_SELF_TOTP_RESET` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_TENANT` | `GIBF-VAL-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `USER_TENANT_SCOPE` | `GIBF-AUTHZ-001` | `GIBFramework/Services/Auth/UserAdminService.cs` |
| `VKN_CHECKSUM` | `GIBF-VAL-001` | `GIBFramework/Models/Taxpayers/TaxIdentifier.cs` |
| `WEBCOPY_BLOCKED` | `GIBF-AUTHZ-001` | `GIBFramework/Middleware/SecurityShieldMiddleware.cs` |
| `WEBHOOK_INVALID_SECRET` | `GIBF-AUTH-001` | `GIBFramework/Controllers/CargoController.cs` |
| `XML_EMPTY` | `GIBF-UBL-001` | `GIBFramework/Controllers/DocumentsArchiveController.cs` |
| `XML_EMPTY_ROOT` | `GIBF-UBL-001` | `GIBFramework/Controllers/DocumentsArchiveController.cs` |
| `XML_INVALID` | `GIBF-UBL-001` | `GIBFramework/Controllers/DocumentsArchiveController.cs` |
| `XML_INVOICE_INCOMPLETE` | `GIBF-UBL-001` | `GIBFramework/Controllers/DocumentsArchiveController.cs` |
| `ZIP_LIMIT` | `GIBF-IMPORT-001` | `GIBFramework/Controllers/DocumentsArchiveController.cs` |
<!-- katalog:bitti -->

## 4. Dış sistem kodları

GİB ve SQL Server kodları uygulama kodundan ayrı saklanır.

### GİB e-Fatura (Ek-2)

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `1163` (Mükerrer Fatura) | Durum: `Unknown` (mutabakat) | `GIBF-PRV-003` | Aynı ETTN veya belge numarası GİB'de zaten kayıtlı; tekrar göndermeyin, durum sorgulayın. |
| `1110`–`1199` (Şema/Schematron/İmza Ret) | Durum: `Rejected` | `GIBF-EFAT-001` | Zarf/UBL/XAdES doğrulaması GİB tarafından reddedildi; yeni taslakla düzeltin. |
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

### SQL Server Tetikleyici

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `51002` (`TR_Invoices_Immutable`) | `DB_INTEGRITY_51002` | `GIBF-DB-001` | İmzalanmış mali belgenin içeriği, ETTN veya belge numarası değiştirilemez. |

### SQL Server RLS

| Dış Kod / Durum | Proje Kodu | Kanonik Kod | Açıklama ve Aksiyon |
|---|---|---|---|
| `51050` / `51053` / `51054` | `DB_INTEGRITY_51050` | `GIBF-DB-001` | Satır düzeyi güvenlik politikası (`TenantIsolation`) yetki veya şema doğrulama hatası. |
