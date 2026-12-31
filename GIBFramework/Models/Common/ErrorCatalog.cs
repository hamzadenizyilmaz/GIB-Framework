namespace GIBFramework.Models.Common;

public sealed record ErrorCatalogEntry(
    string Code,
    string Title,
    string Category,
    int HttpStatus,
    string Severity,
    bool Transient,
    bool SafeAutoRetry,
    string[] LegacyCodes,
    string NextStep,
    string Meaning,
    string Trigger,
    string AdminStep,
    string Component,
    string[] Tests)
{
    public string LogLevel => Severity switch
    {
        "Critical" => "Error",
        "High" => "Warning",
        _ => "Information",
    };
}

public static class ErrorCatalog
{
    public static IReadOnlyList<ErrorCatalogEntry> All { get; } =
    [
        new("GIBF-AUTH-001", "Oturum geçersiz veya süresi dolmuş", "Kimlik Doğrulama", 401, "Warning", false, false,
            [
            "UNAUTHORIZED", "INVALID_CREDENTIALS", "ACCOUNT_LOCKED", "AUTH_LOGIN_FAILED", "AUTH_LOGIN_LOCKED", "AUTH_NO_SUBJECT", "TOTP_REQUIRED",
            "PASSWORD_CHANGE_REQUIRED", "MFA_REQUIRED", "REAUTH_REQUIRED", "PASSWORD_WRONG", "PASSWORD_POLICY", "PASSWORD_MISMATCH", "TOTP_INVALID", "TOTP_NOT_STARTED",
            "TOTP_ALREADY_ENABLED", "SESSION_CLOSED", "SESSION_USER_MISMATCH", "USER_REQUIRED", "WEBHOOK_INVALID_SECRET"
            ],
            NextStep: "Yeniden giriş yapın; MFA veya parola değişikliği gerekiyorsa ilgili adımı tamamlayın.",
            Meaning: "İstek geçerli bir kullanıcı oturumu veya API anahtarı taşımıyor ya da oturum ek adım bekliyor.",
            Trigger: "Belirteç eksik, süresi dolmuş veya geçersiz kılınmış; parola ya da doğrulama kodu hatalı; hesap kilitli; parola değişikliği veya iki adımlı doğrulama zorunlu.",
            AdminStep: "Denetim izinde AUTH_LOGIN_* kayıtlarını, hesabın etkinliğini, kilit süresini ve firma güvenlik politikasını inceleyin.",
            Component: "AuthService, PasswordChangeMiddleware, DesktopApiClient",
            Tests: ["QA01_LoginLogoutAndRevokedToken", "UI_06_ExpiredSessionIsRenewedWithoutLosingTheForm"]),
        new("GIBF-AUTHZ-001", "İşlem için gerekli yetki yok", "Yetkilendirme", 403, "Warning", false, false,
            [
            "ACCESS_DENIED", "MAKER_CHECKER", "IP_ACCESS_DENIED", "TENANT_IP_ACCESS_DENIED", "IP_ACCESS_ADMIN_REQUIRED", "SELF_BAN_FORBIDDEN", "ONLY_LOCAL_LOCKOUT",
            "AUDIT_PLATFORM_SCOPE", "RULE_FOUR_EYES", "SNAPSHOT_FOUR_EYES", "FORBIDDEN", "METHOD_NOT_ALLOWED", "SCANNER_BLOCKED", "SCRAPER_BLOCKED", "WEBCOPY_BLOCKED",
            "USER_RANK", "USER_ROLE_ESCALATION", "USER_TENANT_SCOPE", "USER_SELF_DEACTIVATE", "USER_SELF_TOTP_RESET", "TOKEN_ROLE", "API_KEY_ROLES", "SECURITY_POLICY_MFA_FIRST",
            "SNAPSHOT_STATUS",
            "ESIGN_DEV_FORBIDDEN", "ESIGN_SERVER_DEFAULT_FORBIDDEN", "INTEGRATION_FORMALIZE_OWNER", "TENANT_TAX_ID_PLATFORM_ONLY"
            ],
            NextStep: "Yetkili rol/politika ve IP erişim kurallarını yönetici ile doğrulayın.",
            Meaning: "Kimlik doğrulandı, ancak kullanıcının rolü, ağ adresi veya görev ayrılığı kuralı işleme izin vermiyor.",
            Trigger: "Uç noktanın politikası rol tarafından karşılanmıyor; IP kuralı engelliyor; belgeyi hazırlayan kişi onaylamaya çalışıyor.",
            AdminStep: "Kullanıcının rollerini Ekip ve yetki ekranından, IP kurallarını Güvenlik ekranından denetleyin; politikayı gevşetmeden doğru rolü verin.",
            Component: "Yetki politikaları, SecurityShieldMiddleware, IpAccessPolicy",
            Tests: ["QA02_PlatformEndpointsRejectEveryTenantRole"]),
        new("GIBF-TENANT-001", "Firma veya profil bağlamı uyuşmuyor", "Firma İzolasyonu", 403, "High", false, false,
            [
            "TENANT_REQUIRED", "TENANT_INACTIVE", "TENANT_OVERRIDE", "GIB_PORTAL_TAXID_MISMATCH", "PROFILE_SCOPE_MISMATCH"
            ],
            NextStep: "Etkin firma seçimini ve ilgili GİB bağlantısının firma VKN/TCKN bilgisini kontrol edin.",
            Meaning: "İstekteki firma bağlamı eksik, pasif veya kaydın ait olduğu firmadan farklı.",
            Trigger: "Firma seçilmeden firma işlemi istendi; X-Tenant-Id yetkisiz kullanıldı; profil başka firmaya ait.",
            AdminStep: "Kullanıcının firma atamasını ve profilin VKN/TCKN bilgisini karşılaştırın; satır düzeyi güvenlik politikasını devre dışı bırakmayın.",
            Component: "TenantContextMiddleware, ProviderProfileService, SQL TenantIsolation",
            Tests: ["QA03_TenantsCannotReachEachOthersRecords", "UI_05_TenantSwitchClearsEveryScreen"]),
        new("GIBF-CFG-001", "Zorunlu bağlantı veya hesap ayarı eksik", "Yapılandırma", 422, "Medium", false, false,
            [
            "SETTINGS_INVALID", "SYSTEM_SETTINGS_INVALID", "GIB_PORTAL_CREDENTIALS", "EFATURA_PORTAL_CREDENTIALS", "GIB_DIRECT_ENDPOINT_REQUIRED",
            "CARGO_CREDENTIALS_MISSING", "KARGONOMI_NOT_CONFIGURED", "KARGONOMI_TOKEN_MISSING", "NETGSM_NOT_CONFIGURED", "PROFILE_SECRET_REQUIRED", "CARGO_DISABLED",
            "SECURITY_POLICY_INVALID", "BACKUP_CONFIG_INVALID", "BACKUP_SCHEDULE", "INTEGRATION_NO_WEBHOOK", "BACKUP_PASSPHRASE_REQUIRED", "BACKUP_PASSPHRASE_WEAK", "BACKUP_SECRET_UNREADABLE"
            ],
            NextStep: "GİB Bağlantıları veya ilgili ayar ekranındaki zorunlu alanları tamamlayın.",
            Meaning: "İşlemin gerektirdiği bağlantı, hesap veya sistem ayarı kaydedilmemiş ya da geçersiz.",
            Trigger: "GİB bağlantısı, kargo, SMS, e-posta veya sistem ayarının zorunlu alanı boş.",
            AdminStep: "İlgili ayar ekranındaki alanları tamamlayın; sunucu ayarları appsettings/ortam değişkenlerinden geliyorsa sistem durumunu denetleyin.",
            Component: "Ayar servisleri, DesktopApiClient",
            Tests: ["QA05_ProfileCrud_MaskedSecret_Concurrency_And_PortalTypesRejected"]),
        new("GIBF-CFG-002", "Endpoint güvenlik veya doğrulama koşullarını karşılamıyor", "Yapılandırma Güvenliği", 422, "High", false, false,
            [
            "BACKUP_SSRF_BLOCKED", "BACKUP_ENDPOINT", "BACKUP_INSECURE_TRANSPORT", "PROVIDER_ENDPOINT_DISALLOWED", "PROFILE_HOST_SECRET_RESET_REQUIRED", "INVALID_URL", "SERVER_ADDRESS_INVALID"
            ],
            NextStep: "Yalnızca HTTPS üzerinden doğrulanmış resmî GİB veya sunucu adresini kullanın; adres değiştiyse parolayı yeniden girin.",
            Meaning: "Yapılandırılan adres izin listesinde değil, HTTPS kullanmıyor veya beklenmeyen bir hedefe yönlendiriyor.",
            Trigger: "GİB alan adı dışındaki uç nokta; iç ağ veya bulut metadata adresi; masaüstünde geçersiz sunucu adresi; HTTP yönlendirmesi.",
            AdminStep: "Adresi resmî GİB belgesindeki uç noktayla karşılaştırın; izin listesini genişletmeden önce adresin sahibini doğrulayın.",
            Component: "GibDirectSoapClient, BackupStorageAdapters, DesktopApiClient",
            Tests: ["TC_GIB_CONN_02_OfficialGibEndpointAllowlistEnforcesEnvironmentAndBlocksSsrf", "TC_DESK_02_SwitchingHostClearsTokenAndBlocksRedirectTokenLeak"]),
        new("GIBF-CFG-003", "Test/canlı ortamı veya hesap kimliği uyuşmuyor", "Ortam Ayrımı", 403, "High", false, false,
            [
            "GIB_PORTAL_ENVIRONMENT", "GIB_PORTAL_PRODUCTION_DISABLED", "GIB_PORTAL_TEST_ISSUANCE_DISABLED", "EFATURA_PORTAL_TEST_ISSUANCE_DISABLED",
            "EFATURA_PROD_REQUIRES_CERT", "GIB_DIRECT_NOT_ENABLED", "PROFILE_ENVIRONMENT_MISMATCH"
            ],
            NextStep: "Profil ortamı (Test/Canlı) ile belge/oturum ortamının birebir aynı olduğundan ve gerekli GİB izinlerinin etkinleştirildiğinden emin olun.",
            Meaning: "Bağlantının Test/Canlı ortamı, sunucunun çalışma ortamı veya gereken GİB izni birbiriyle uyuşmuyor.",
            Trigger: "Test profiliyle canlı işlem; canlı kanal kapalı; doğrudan entegrasyon etkinleştirilmemiş.",
            AdminStep: "Sunucu ortamını, profil ortamını ve GİB başvuru durumunu eşleştirin; canlı anahtarını yalnız GİB kabulünden sonra açın.",
            Component: "ProviderProfileService, SandboxEDocumentProvider, PortalAutomationPolicy",
            Tests: ["TC_GIB_DIRECT_09_Provider_FailsClosed_And_UsesProfileConnection"]),
        new("GIBF-PRV-001", "Seçilen GİB bağlantı yöntemi bu operasyonu desteklemiyor", "GİB Bağlantı Yeteneği", 422, "Medium", false, false,
            [
            "PROVIDER_OPERATION_UNSUPPORTED", "GIB_PORTAL_UNSUPPORTED", "CARGO_CONFIRM_UNSUPPORTED", "EFATURA_PORTAL_SIGN_EXTERNAL", "CANCEL_VIA_GIB_PORTAL",
            "CANCEL_NOT_SUPPORTED", "GIB_PORTAL_AUTOMATION_UNSUPPORTED", "INVOICE_CHANNEL",
            "GIB_PORTAL_TEST_SIGN_RESTRICTED"
            ],
            NextStep: "GİB Bağlantıları yetenek matrisini inceleyin ve bu işlem için yetkili resmî GİB kanalını kullanın.",
            Meaning: "Seçilen kanalın yayımlanmış resmî sözleşmesi bu işlemi kapsamıyor.",
            Trigger: "Yayımlanmamış portal otomasyonu; bağlantı türünün yetenek matrisinde olmayan işlem; e-Fatura için sistem üzerinden iptal.",
            AdminStep: "docs/GIB_OFFICIAL_API_INVENTORY.md içindeki servis matrisini inceleyin; portal işlemlerini kullanıcı resmî ekranda yapar.",
            Component: "ProviderProfileService, PortalAutomationPolicy, InvoiceService",
            Tests: ["TC_PORTAL_GATE_01_PortalAutomation_IsBlockedOutsideExplicitDevelopmentLab", "QA05_PortalAutomationIsBlocked_ButStatusAndOfficialLinksWork"]),
        new("GIBF-PRV-002", "GİB yanıtı beklenen sözleşmeyle uyuşmuyor veya oturum geçersiz", "GİB Sözleşmesi", 502, "High", false, false,
            [
            "GIB_PORTAL_ERROR", "GIB_PORTAL_SESSION_EXPIRED", "GIB_PORTAL_NOT_CONNECTED", "EFATURA_PORTAL_NOT_CONNECTED", "GIB_PORTAL_EVIDENCE_INVALID",
            "GIB_DIRECT_SOAP_FAULT", "GIB_DIRECT_CONTRACT_ERROR", "INVALID_RESPONSE", "GIB_USERLIST_FORMAT",
            "EFATURA_PORTAL_SESSION_EXPIRED"
            ],
            NextStep: "GİB oturumunu yenileyin, yanıt kaydını inceleyin ve belge durumunu sorgulamadan yeniden göndermeyin.",
            Meaning: "GİB veya başka bir uzak servis beklenen biçimde yanıt vermedi ya da oturumu geçersiz saydı.",
            Trigger: "SOAP Fault, şemaya uymayan yanıt, süresi dolmuş portal oturumu, okunamayan sunucu yanıtı.",
            AdminStep: "Kanıt kasasındaki istek/yanıt kaydını ve GİB duyurularını inceleyin; ham yanıtı kullanıcıya iletmeyin.",
            Component: "GibDirectSoapClient, GibPortalService, DesktopApiClient",
            Tests: ["TC_GIB_DIRECT_02_SendFaults_NeverTurnAnUncertainResultIntoRejection"]),
        new("GIBF-PRV-003", "Gönderim sonucu henüz doğrulanamıyor (mutabakat gerekli)", "Mutabakat", 409, "High", false, false,
            [
            "GIB_PORTAL_DRAFT_RECONCILIATION", "GIB_PORTAL_RECONCILIATION", "EFATURA_PORTAL_DRAFT_RECONCILIATION", "PROVIDER_RESULT_AMBIGUOUS", "RESULT_UNKNOWN"
            ],
            NextStep: "Yeni belge üretmeyin. Listeyi yenileyip kaydın durumunu kontrol edin; belge GİB'e gönderildiyse mutabakatın tamamlanmasını bekleyin.",
            Meaning: "Uzak sistem isteği almış olabilir, ancak sonucu doğrulanamadı.",
            Trigger: "Gönderimden sonra yanıt kayboldu veya zaman aşımı oluştu; portalda taslak var; masaüstü yazma işleminin yanıtını alamadı.",
            AdminStep: "Kaydı elle yeniden göndermeyin. Mutabakat işçisinin durum sorgusunu bekleyin veya resmî ekrandan ETTN ile doğrulayın.",
            Component: "GibDirectSoapClient, ReconciliationWorker, DesktopApiClient",
            Tests: ["TC_GIB_DIRECT_07_Timeout_And_LostResponse_AreAmbiguous_But_ConnectFailureIsNot", "UI_07_NetworkOutageShowsRetryAndLostResponseNeverCreatesASecondDraft"]),
        new("GIBF-NET-001", "Dış servis bağlantısı kurulamadı veya zaman aşımına uğradı", "Ağ ve Erişim", 503, "Medium", true, true,
            [
            "PROVIDER_UNAVAILABLE", "NETWORK", "TIMEOUT", "SERVICE_UNAVAILABLE"
            ],
            NextStep: "Ağ erişimini ve servis durumunu kontrol edin; salt okunur sorgular güvenle tekrarlanabilir.",
            Meaning: "Sunucuya veya uzak servise bağlantı kurulamadı ya da salt okunur istek zamanında yanıtlanmadı.",
            Trigger: "Ağ kesintisi, DNS/TLS hatası, uzak servis bakımı, zaman aşımı.",
            AdminStep: "Sunucunun /health/ready yanıtını, ağ kurallarını ve uzak servis duyurularını denetleyin. TLS doğrulamasını kapatmayın.",
            Component: "DesktopApiClient, sağlayıcı istemcileri",
            Tests: ["UI_07_NetworkOutageShowsRetryAndLostResponseNeverCreatesASecondDraft"]),
        new("GIBF-NET-002", "Kısa sürede çok fazla istek gönderildi", "Ağ ve Erişim", 429, "Medium", true, true,
            [
            "RATE_LIMITED", "CRAWL_RATE_LIMITED"
            ],
            NextStep: "Kısa bir süre bekleyip yeniden deneyin.",
            Meaning: "İstemci, uç nokta için tanımlı istek sınırını aştı.",
            Trigger: "Art arda hatalı giriş, yoğun otomasyon veya tarama davranışı.",
            AdminStep: "Sınırı yükseltmeden önce isteği gönderen adresi ve amacı günlükten belirleyin.",
            Component: "Hız sınırlayıcı, SecurityShieldMiddleware",
            Tests: ["ERR_UniformBodyForFrameworkResponses"]),
        new("GIBF-DIR-001", "Mükellef bilgisi doğrulanamadı", "Mükellef Dizini", 422, "High", false, false,
            [
            "EFATURA_BUYER_NOT_REGISTERED", "EFATURA_ONLY", "INVOICE_ROUTE_CHANGED"
            ],
            NextStep: "Alıcının e-Fatura mükellefiyetini güncel GİB PK dizininden yeniden sorgulayın.",
            Meaning: "Alıcının kayıt durumu ile seçilen belge türü birbiriyle uyuşmuyor veya kayıt durumu doğrulanamadı.",
            Trigger: "Alıcı e-Fatura mükellefi değilken e-Fatura istendi; kayıt durumu onaydan sonra değişti.",
            AdminStep: "GİB kullanıcı listesinin tarihini denetleyin; belirsiz sonuçta belge türünü elle e-Arşiv'e çevirmeyin.",
            Component: "EFaturaDirectory, InvoiceService",
            Tests: ["ProductionRoutingUsesCurrentInvoiceMailboxes"]),
        new("GIBF-DIR-002", "Mükellef listesi veya PK etiketi güncelliği yetersiz", "Mükellef Dizini", 422, "Medium", false, false,
            [
            "EFATURA_ALIAS",
            "EFATURA_ALIAS_MISSING"
            ],
            NextStep: "GİB PK listesini eşitleyip güncel ve tekil alıcı posta kutusu etiketini seçin.",
            Meaning: "Alıcı için kullanılabilecek tek ve güncel posta kutusu etiketi belirlenemedi.",
            Trigger: "Alıcının birden fazla etiketi var veya seçilen etiket artık listede değil.",
            AdminStep: "Sistem ayarlarındaki GİB kullanıcı listesinin yolunu ve güncellenme zamanını denetleyin.",
            Component: "EFaturaDirectory",
            Tests: ["ProductionRoutingUsesCurrentInvoiceMailboxes"]),
        new("GIBF-INV-001", "Mükerrer belge, işlem veya kayıt tespit edildi", "Belge Bütünlüğü", 409, "High", false, false,
            [
            "INVOICE_DUPLICATE", "INVOICE_NUMBER_DUPLICATE", "INCOMING_DUPLICATE", "ORDER_ALREADY_INVOICED", "ORDER_POSSIBLY_INVOICED", "ORDER_DUPLICATE", "ORDER_CARGO_EXISTS", "USER_EXISTS",
            "TENANT_EXISTS", "CARGO_ALREADY_CONFIRMED", "INTEGRATION_ORDER_LINK", "INTEGRATION_LEGACY_ORDER", "TAX_OFFICE_DUPLICATE"
            ],
            NextStep: "Mevcut kaydı kontrol edin; aynı işlem için ikincisini oluşturmayın.",
            Meaning: "Aynı belge, sipariş veya kayıt daha önce oluşturulmuş.",
            Trigger: "Aynı ETTN, belge numarası, sipariş veya kullanıcı kodu ikinci kez kaydedilmek istendi.",
            AdminStep: "Benzersizlik kısıtını kaldırmayın; mevcut kaydı bulup işlemi onun üzerinden sürdürün.",
            Component: "InvoiceRepository, OrderService, TenantRepository",
            Tests: ["QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend"]),
        new("GIBF-INV-002", "Aynı idempotency anahtarı farklı içerikle kullanıldı", "Idempotency", 409, "High", false, false,
            [
            "IDEMPOTENCY_CONFLICT", "IDEMPOTENCY_KEY_REQUIRED"
            ],
            NextStep: "Yeni bir belge düzenliyorsanız yeni bir benzersiz Idempotency-Key üretin.",
            Meaning: "Tekilleştirme anahtarı eksik veya daha önce başka içerikle kullanılmış.",
            Trigger: "Aynı Idempotency-Key farklı fatura içeriğiyle gönderildi ya da anahtar hiç gönderilmedi.",
            AdminStep: "Entegrasyonun her yeni belge için yeni, her tekrar için aynı anahtarı kullandığını doğrulayın.",
            Component: "InvoiceService",
            Tests: ["TC_IDEM_01_IdempotentPayloadComparisonDetectsDifferences", "QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend"]),
        new("GIBF-INV-003", "Kayıt için istenen durum geçişi geçersiz", "Durum Makinesi", 422, "Medium", false, false,
            [
            "INVOICE_STATE", "INVOICE_EDIT_LOCKED", "INVOICE_NOT_ISSUED", "DOC_STATUS_TRANSITION", "INCOMING_STATE", "INCOMING_ALREADY_DECIDED", "EFATURA_PORTAL_STATE",
            "GIB_PORTAL_ALREADY_SIGNED", "CARGO_STATE_CHANGED", "ORDER_CANCELLED_INVOICE", "ORDER_REFUNDED", "CARGO_CANCEL_FORBIDDEN", "CARGO_QUOTE_CHANGED",
            "KARGONOMI_INVALID_STATE", "SNAPSHOT_STATE", "SNAPSHOT_ORDER", "RULE_ALREADY_APPROVED", "RULE_NO_PANEL_REVIEW", "RULE_PACKAGE_APPROVED",
            "TENANT_TAX_ID_LOCKED", "TAX_OFFICE_BACKDATED"
            ],
            NextStep: "Belgenin güncel durumunu yenileyin ve bu duruma izin verilen iş akışını kullanın.",
            Meaning: "İstenen işlem kaydın bulunduğu durumda yapılamaz.",
            Trigger: "Gönderilmiş belge düzenlenmek istendi; onaylanmamış belge imzalanmak istendi; iptal edilmiş sipariş faturalanmak istendi.",
            AdminStep: "Durum geçmişini inceleyin; durumu veritabanından elle değiştirmeyin.",
            Component: "DocumentLifecycle, InvoiceService, CargoService",
            Tests: ["QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend"]),
        new("GIBF-INV-004", "Kayıt başka bir işlem tarafından güncellendi veya kullanılıyor", "Eşzamanlılık", 409, "Medium", true, false,
            [
            "INVOICE_CONCURRENCY", "OPERATION_IN_PROGRESS", "CATALOG_CONCURRENCY", "PROFILE_CONCURRENCY", "PROFILE_IN_USE", "USER_CONCURRENCY"
            ],
            NextStep: "Kaydı yeniden yükleyip değişikliklerinizi güncel sürüm üzerinde tekrar uygulayın.",
            Meaning: "Kayıt, siz açtıktan sonra başka bir işlem tarafından değiştirildi veya şu anda kullanılıyor.",
            Trigger: "İki kullanıcı aynı kaydı düzenledi; kayıt kilitliyken ikinci işlem geldi; kullanımda olan bağlantı değiştirilmek istendi.",
            AdminStep: "Eşzamanlı düzenleyen kullanıcıları ve açık işleri denetim izinden belirleyin.",
            Component: "InvoiceRepository, CatalogRepositories, ProviderProfileService",
            Tests: ["QA07_StaleInvoiceEditIsRejected", "QA07_CustomerAndProductConcurrency_And_Validation", "UI_03_CustomerIsCreatedValidatedAndProtectedFromLostUpdates"]),
        new("GIBF-VAL-001", "Alan veya alanlar arası doğrulama başarısız", "Doğrulama", 422, "Low", false, false,
            [
            "INVOICE_VALIDATION", "CUSTOMER_TAX_ID", "CUSTOMER_TAX_ID_CHANGE", "VKN_CHECKSUM", "TCKN_CHECKSUM", "VUK-230-001", "VUK-230-002", "VUK-230-003",
            "VUK-230-004", "VUK-231-001", "DATE_RANGE", "GIB_PORTAL_RANGE", "DOCNO_FORMAT", "DOCNO_PREFIX", "INVOICE_PREFIX_RESERVED", "GIB_PORTAL_ETTN",
            "EFATURA_UUID", "INVOICE_STATUS_INVALID", "INVALID_HTTP_REQUEST", "IP_INVALID", "REQUEST_INVALID", "UNSUPPORTED_MEDIA_TYPE", "ANNOUNCEMENT_INVALID",
            "API_KEY_EXPIRY", "CATALOG_EXT_KIND", "CATALOG_EXT_NAME", "CUSTOMER_ANONYMOUS", "DOCNO_SEQUENCE", "DOCNO_YEAR", "INCOMING_UUID", "INTEGRATION_INVALID",
            "INTEGRATION_KIND", "INTEGRATION_NOT_MARKETPLACE", "LEDGER_FIELDS", "ORDER_CUSTOMER", "ORDER_ITEMS", "ORDER_LINE", "ORDER_RANGE", "TAXID_EMPTY",
            "TAXID_LENGTH", "TAXID_NOT_NUMERIC", "TCKN_LEADING_ZERO", "TEMPLATE_CHANNEL", "TEMPLATE_LIMIT", "TENANT_KIND", "TENANT_PERSON_NAME", "TENANT_PREFIX",
            "TENANT_TAX_ID", "OBJECTION_METHOD", "OBJECTION_REFERENCE", "OBJECTION_DATE", "USER_CODE", "USER_EMAIL", "USER_PHONE", "USER_ROLES", "USER_ROLE_SCOPE", "USER_TENANT", "SEND_CHANNEL", "TAX_OFFICE_UNKNOWN",
            "BACKUP_NAME", "BACKUP_SCOPE"
            ],
            NextStep: "İşaretli alan hatalarını düzeltip işlemi yeniden gönderin.",
            Meaning: "Gönderilen alanlardan biri eksik, biçimsiz veya başka bir alanla tutarsız.",
            Trigger: "Zorunlu alan boş; VKN/TCKN denetim hanesi hatalı; tarih aralığı ters; JSON gövdesi okunamadı.",
            AdminStep: "Yanıttaki details ve errors alanları kusurlu alanı gösterir; entegrasyonun gönderdiği gövdeyi API belgesiyle karşılaştırın.",
            Component: "Denetleyiciler, InvoiceService, ComplianceEngine",
            Tests: ["QA07_CustomerAndProductConcurrency_And_Validation", "QA20_ErrorsCarryCatalogCodeAndCorrelation_WithoutInternals"]),
        new("GIBF-CALC-001", "Parasal toplamlar veya vergi hesapları tutarsız", "Finansal Doğruluk", 422, "High", false, false,
            [
            "INVOICE_TAX", "INVOICE_EXCHANGE_RATE", "INTEGRATION_TOTAL_MISMATCH", "LEDGER_AMOUNT", "LEDGER_SCALE", "ORDER_DISCOUNT", "PRODUCT_EXEMPTION",
            "TAX-AMOUNT-RANGE", "TAX-DISCOUNT", "TAX-EXCHANGE-RATE", "TAX-EXEMPTION-REQUIRED", "TAX-EXEMPTION-UNEXPECTED", "TAX-EXEMPTION-UNKNOWN", "TAX-LINE-RANGE",
            "TAX-NO-LINES", "TAX-QUANTITY", "TAX-UNIT-PRICE", "TAX-VAT-RATE", "TAX-WITHHOLDING-NO-VAT", "TAX-WITHHOLDING-UNKNOWN"
            ],
            NextStep: "Satır miktar, birim fiyat, iskonto, KDV/tevkifat oranları ve döviz kuru bilgilerini kontrol edin.",
            Meaning: "Satır, matrah, vergi, iskonto veya kur değerleri kurallara uymuyor ya da toplamlar birbirini tutmuyor.",
            Trigger: "Negatif miktar, matrahı aşan iskonto, tanımsız vergi oranı, eksik istisna kodu, geçersiz kur.",
            AdminStep: "TaxEngine bulgusundaki kodu ve satır numarasını inceleyin; hesabı istemcide düzeltmeyin.",
            Component: "TaxEngine, InvoiceService",
            Tests: ["OrdersRoundHalfCentsPerLine", "QA08_PreviewTotalsMatchTheStoredInvoiceAndWriteNothing", "OversizedAmountIsRejectedBeforeStorage"]),
        new("GIBF-CALC-002", "İşlem tarihi için doğrulanmış mali kural yok", "Mevzuat Kuralları", 422, "High", false, false,
            [
            "RULE_NOT_REVIEWED", "RULE_RETIRED", "EFFECTIVE_PERIOD_INVALID", "INVOICE_PAPER", "ACCOUNT-TYPE-ROUTING", "COMPLIANCE-ACCOUNT-ROUTING",
            "COMPLIANCE-NO-ROUTING-RULE"
            ],
            NextStep: "Mevzuat & Uyum ekranından yürürlük tarihli kuralların onaylandığını doğrulayın.",
            Meaning: "Belge tarihi için onaylanmış yürürlük kuralı bulunmuyor.",
            Trigger: "Mevzuat kuralı incelenmemiş, süresi dolmuş veya tarih aralığı çakışıyor.",
            AdminStep: "Mevzuat ekranında kuralı resmî kaynağıyla karşılaştırıp iki farklı yetkiliye onaylatın.",
            Component: "ComplianceEngine, RuleReviewStore",
            Tests: ["RegisteredBuyerRequiresRegisteredSellerWithOrWithoutRuleApproval"]),
        new("GIBF-UBL-001", "UBL-TR XSD şema doğrulaması başarısız", "UBL Doğrulama", 422, "High", false, false,
            [
            "UBL_INVALID", "UBL-XSD", "UBL-XSD-NOT-CONFIGURED", "UBL-XSD-LOAD-FAILED", "XML_EMPTY", "XML_INVALID", "XML_EMPTY_ROOT", "XML_INVOICE_INCOMPLETE",
            "INCOMING_XML", "UBL_DECIMAL", "UBL_EMPTY", "UBL_NOT_INVOICE", "UBL_NO_NUMBER", "GIB_EARSIV_PACKAGE_INVALID"
            ],
            NextStep: "Üretilen UBL-TR XML belgesindeki şema ihlallerini ayrıntı listesinden giderin.",
            Meaning: "Belge UBL-TR 1.2.1 XSD şemasına uymuyor ya da XML okunamıyor.",
            Trigger: "Eksik zorunlu eleman, yanlış sıra, bozuk XML, sunucuda eksik veya bozuk şema paketi.",
            AdminStep: "Şema dosyaları eksikse Scripts/Install-GibOfficialSchemas.ps1 betiğini çalıştırın; doğrulamayı kapatmayın.",
            Component: "UblValidator, UblInvoiceReader",
            Tests: ["TC_UBL_XSD_01_OfficialGibUblTr121SchemasValidateSignedInvoiceAndRejectTamperedXml"]),
        new("GIBF-UBL-002", "Schematron veya UBL iş kuralı doğrulaması başarısız", "UBL Doğrulama", 422, "High", false, false,
            [
            "UBL_SCHEMATRON_FAILED", "UBL-SCHEMATRON", "UBL-SCHEMATRON-NOT-CONFIGURED", "UBL-SCHEMATRON-LOAD-FAILED", "QR_NO_NUMBER", "UBL-SCHEMATRON-ERROR"
            ],
            NextStep: "GİB Schematron iş kuralı uyarılarını giderin ve şema paketinin güncel olduğundan emin olun.",
            Meaning: "Belge şemaya uyuyor, ancak GİB Schematron iş kurallarından en az birini ihlal ediyor.",
            Trigger: "GİB kuralı ihlali; Schematron paketinin eksik olması; dönüşümün çalıştırılamaması.",
            AdminStep: "details alanındaki GİB kural metnini izleyin; paket eksikse Scripts/Compile-GibSchematron.ps1 ile yeniden üretin.",
            Component: "UblValidator",
            Tests: ["TC_UBL_SCHEMATRON_02_XsdValid_BusinessRuleViolations_Rejected_With_RuleId_And_CatalogCode", "TC_SCHEMATRON_EQ_01_CompiledRulesMatchIndependentXPath2Engine"]),
        new("GIBF-SIGN-001", "Gerekli imzalama aracı veya sertifika kullanılamıyor", "İmzalama", 422, "High", false, false,
            [
            "CERTIFICATE_NOT_CONFIGURED", "SIGN_CERT_NOT_CONFIGURED", "SIGN_CERT_NOT_FOUND", "SIGN_NO_KEY", "SIGN_NO_PRIVATE_KEY", "SIGN_PKCS11_LIBRARY", "SIGN_PKCS11_MODULE",
            "SIGN_PKCS11_PIN", "SIGN_KEY_UNSUPPORTED", "SIGN_STORE_INVALID", "SIGN_SERVER_KEY_REQUIRED", "SIGN_POLICY_INVALID",
            "ESIGN_NOT_CONNECTED", "ESIGN_BRIDGE_URL", "SIGN_NO_PUBLIC_KEY", "SIGN_USE_LOCAL_BRIDGE", "ESIGN_THUMBPRINT"
            ],
            NextStep: "Mali Mühür / e-İmza sertifikasının kurulu, erişilebilir ve geçerli olduğunu doğrulayın.",
            Meaning: "İmza sertifikasına veya özel anahtarına erişilemiyor.",
            Trigger: "Parmak izi tanımlı değil; sertifika depoda yok; mali mühür takılı değil; hizmet hesabının anahtar izni yok.",
            AdminStep: "Sertifikayı hizmet hesabının deposunda ve sürücüsüyle birlikte doğrulayın; özel anahtarı dışa aktarmayın.",
            Component: "WindowsSigningProvider, Pkcs11SigningProvider, XadesSigner",
            Tests: ["DynamicSigningProviderReturnsDomainErrorAndRecoversOnModeChange"]),
        new("GIBF-SIGN-002", "İmzalama işlemi tamamlanamadı", "İmzalama", 422, "High", false, false,
            [
            "INVOICE_SIGN_FAILED", "SIGN_ALREADY_SIGNED", "SIGN_NO_EXTENSION", "GIB_PORTAL_SMS_CODE", "GIB_PORTAL_SMS_EXPIRED", "GIB_PORTAL_SMS_INVALID",
            "GIB_PORTAL_TEST_NO_SMS",
            "ESIGN_BRIDGE_CERT", "ESIGN_CERT_INVALID", "ESIGN_PAYLOAD_INVALID", "ESIGN_PAYLOAD_REQUIRED", "ESIGN_PFX_INVALID",
            "ESIGN_PFX_SIZE", "ESIGN_PREPARE_MISSING", "SIGN_BUILD_ERROR", "SIGN_TOKEN_ERROR", "SIGN_VERIFY_FAILED", "SIGN_BULK_SIZE", "SIGN_QUEUE_VIEW", "SIGN_DEVICE_INVALID",
            "EFATURA_DRAFT_NOT_APPROVED"
            ],
            NextStep: "İmzalama veya SMS onay adımını hata açıklamasına göre yeniden deneyin.",
            Meaning: "İmza işlemi başladı, ancak tamamlanamadı veya onay kodu geçersiz.",
            Trigger: "Belge zaten imzalı; UBL imza alanı yok; SMS kodu hatalı ya da süresi geçmiş.",
            AdminStep: "Denetim izindeki INVOICE_SIGN_FAILED kaydını inceleyin.",
            Component: "XadesSigner, GibPortalService",
            Tests: ["TC_OTP_LIFECYCLE_01_PendingSms_Scoped_SingleUse_And_TenantIsolated"]),
        new("GIBF-SIGN-003", "Sertifika veya hesap düzenleyici firma ile uyuşmuyor", "İmza Güvenliği", 403, "High", false, false,
            [
            "SIGN_CERT_TAXID_MISMATCH", "GIB_PORTAL_IDENTITY",
            "ESIGN_DOCUMENT_MISMATCH"
            ],
            NextStep: "Yalnızca belgeyi düzenleyen firmanın kendi Mali Mühür / sertifikasını kullanın.",
            Meaning: "İmza sertifikasındaki VKN/TCKN belgeyi düzenleyen firmanınkiyle aynı değil.",
            Trigger: "Sunucuda tanımlı mali mühür başka bir firmaya ait veya sertifikada kimlik numarası yok.",
            AdminStep: "Her firmanın belgesini kendi mali mührüyle imzalayan kurulum kullanın; denetimi devre dışı bırakmayın.",
            Component: "XadesSigner, InvoiceService",
            Tests: ["SIGN_CertificateOwnerMustBeTheSupplier"]),
        new("GIBF-SIGN-004", "e-Arşiv raporunun uzun dönemli imzası oluşturulamadı", "İmzalama", 422, "High", false, false,
            [
            "EARSIV_TIMESTAMP_REQUIRED", "EARSIV_TIMESTAMP_FAILED", "EARSIV_CERTIFICATE_CHAIN", "EARSIV_REVOCATION_UNAVAILABLE", "EARSIV_CERTIFICATE_REVOKED",
            "EARSIV_SIGNATURE_INVALID"
            ],
            NextStep: "Platform yöneticinizden zaman damgası ayarını ve mali mührün geçerliliğini denetlemesini isteyin; rapor gönderilmedi ve yeniden denenebilir.",
            Meaning: "Raporun GİB'in istediği XAdES-A imzası için gereken zaman damgası, sertifika zinciri veya iptal listesi alınamadı ya da doğrulanamadı.",
            Trigger: "Zaman damgası hizmeti tanımlı değil veya kontörü bitmiş; kök sertifika güvenilenler arasında değil; iptal listesine ulaşılamıyor; sertifika iptal edilmiş.",
            AdminStep: "Sistem ayarlarında zaman damgasını “Dene” ile sınayın, Signing:TrustedRootSha256 değerini Kamu SM kök sertifikasıyla karşılaştırın, sunucudan iptal listesi adresine erişimi denetleyin.",
            Component: "TimestampService, CertificateEvidenceSource, ArchiveSigner",
            Tests: ["TC_EARSIV_03", "TC_EARSIV_04"]),
        new("GIBF-SIGN-005", "İmza sertifikası veya cihazı kullanılamıyor", "İmza Güvenliği", 403, "High", false, false,
            [
            "SIGN_CERT_INVALID", "SIGN_DEVICE_REVOKED"
            ],
            NextStep: "E-İmza Merkezi'nde sertifika geçerlilik durumunu denetleyin; kaldırılmış cihazı yeniden eşleştirin.",
            Meaning: "Sertifikanın süresi, zinciri veya iptal durumu imzaya uygun değil ya da imza cihazının kaydı kaldırılmış.",
            Trigger: "Sertifikanın süresi doldu, iptal edildi veya askıya alındı; kökü güvenilenler arasında değil; masaüstü cihazı kaldırıldı.",
            AdminStep: "Sunucunun Kamu SM OCSP ve iptal listesi adreslerine çıkışını doğrulayın. İptal edilmiş sertifika için Kamu SM'den yenisini alın.",
            Component: "CertificateValidationService, SigningDeviceService",
            Tests: ["CERT_ValidationChecksChainOwnerPeriodAndRevocation", "ESIGN_01_QueueBulkSigningDevicesAndTenantIsolation"]),
        new("GIBF-EFAT-001", "e-Fatura işlemi GİB tarafından reddedildi", "e-Fatura", 422, "High", false, false,
            [
            "EFATURA_PORTAL_LOGIN_FAILED"
            ],
            NextStep: "Ret gerekçesini inceleyip gerekli düzeltmeyi yapın veya yeni fatura düzenleyin.",
            Meaning: "GİB e-Fatura oturumu veya işlemi reddetti.",
            Trigger: "Portal girişi reddedildi veya hesap yetkili değil.",
            AdminStep: "GİB hesabının e-Fatura yetkisini ve ortamını resmî portalda doğrulayın.",
            Component: "EFaturaPortalService",
            Tests: ["TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract"]),
        new("GIBF-EARS-001", "e-Arşiv işlemi, iptali veya raporu hatalı", "e-Arşiv", 422, "High", false, false,
            [
            "GIB_PORTAL_LOGIN_FAILED", "GIB_PORTAL_CANCEL_WINDOW", "CANCEL_WINDOW_EXCEEDED", "CANCEL_FAILED", "CANCEL_REASON"
            ],
            NextStep: "İptal gerekçesini ve belge tarihini kontrol edin; süre geçtiyse GİB kılavuzundaki itiraz yolunu izleyin.",
            Meaning: "e-Arşiv iptali veya portal girişi GİB kurallarına takıldı.",
            Trigger: "İptal gerekçesi yok; iptal süresi geçmiş; GİB girişi reddetti.",
            AdminStep: "Süre ve yöntem için güncel GİB e-Arşiv İptal/İtiraz kılavuzunu esas alın.",
            Component: "InvoiceService, GibPortalService",
            Tests: ["QA08_QA14_InvoiceLifecycle_Idempotency_And_DoubleSend"]),
        new("GIBF-EARS-002", "e-Arşiv raporu veya raporun istediği bilgi hazır değil", "e-Arşiv", 422, "High", false, false,
            [
            "EARSIV_CONNECTION_REQUIRED", "EARSIV_PUBLIC_URL_REQUIRED", "EARSIV_INTERNET_PREFIX_REQUIRED", "EARSIV_INTERNET_SALE_INCOMPLETE", "EARSIV_REPORT_DAY_OPEN",
            "EARSIV_REPORT_EMPTY", "EARSIV_REPORT_STATE", "EARSIV_REPORT_INVALID", "EARSIV_PACKAGE_MISSING"
            ],
            NextStep: "Hata açıklamasındaki eksik bilgiyi tamamlayın; rapor ekranını yenileyip günün durumunu denetleyin.",
            Meaning: "e-Arşiv belgesi veya günlük rapor, GİB'in rapor kurallarının istediği bir bilgi ya da ayar olmadan hazırlanamaz.",
            Trigger: "GİB doğrudan e-Arşiv bağlantısı yok; internet satışı bilgileri veya ayrı seri eksik; gün henüz bitmedi; rapor GİB'in şema/Schematron kurallarına uymuyor.",
            AdminStep: "Varsayılan e-Arşiv bağlantısını, genel HTTPS adresini (App:PublicUrl) ve DAL/Gib/earsiv paketini denetleyin; paket eksikse Scripts/Install-GibOfficialSchemas.ps1 betiğini çalıştırın.",
            Component: "EArchiveReportService, EArchiveReportValidator, InvoiceService",
            Tests: ["TC_EARSIV_01", "EARSIV_10_FromInvoiceToAcceptedReport_WithLostResponse_Rejection_And_LateRecords"]),
        new("GIBF-ARCH-001", "Kayıt veya arşiv içeriği bulunamadı", "Kayıt ve Belge Arşivi", 404, "Medium", false, false,
            [
            "NOT_FOUND", "GIB_DOCUMENT_NOT_AVAILABLE", "GIB_PDF_UNAVAILABLE", "CARGO_LABEL_UNAVAILABLE", "CARGO_LABEL_DRAFT", "CARGO_EXTERNAL_ID_MISSING"
            ],
            NextStep: "Listeyi yenileyin ve doğru firmayı seçtiğinizden emin olun; belge ise imzalandığını kontrol edin.",
            Meaning: "İstenen kayıt, belge veya dosya bulunamadı ya da bu kullanıcıya görünmüyor.",
            Trigger: "Kayıt silinmiş veya başka firmaya ait; belge henüz imzalanmamış; resmî belge alınmamış.",
            AdminStep: "Kaydın firmasını ve kanıt kasası klasörünün erişimini denetleyin.",
            Component: "Denetleyiciler, EvidenceVault",
            Tests: ["QA03_TenantsCannotReachEachOthersRecords"]),
        new("GIBF-ARCH-002", "Arşiv, yedek veya yüklenen belgenin bütünlüğü doğrulanamadı", "Bütünlük", 409, "Critical", false, false,
            [
            "GIB_PORTAL_EVIDENCE", "BACKUP_INTEGRITY_FAILED", "BACKUP_DECRYPT_FAILED", "BACKUP_MANIFEST_INVALID", "BACKUP_MANIFEST_MISSING", "BACKUP_PATH_TRAVERSAL",
            "BACKUP_ZIP_BOMB_LIMIT", "BACKUP_ARCHIVE_TOO_MANY_ENTRIES", "PORTAL_DOCUMENT_MISMATCH", "BACKUP_CRLF_REJECTED", "BACKUP_KEY_INVALID",
            "EARSIV_PACKAGE_CORRUPT"
            ],
            NextStep: "Dosya/arşiv bütünlüğünü denetleyin; bozuk veya değiştirilmiş arşivi geri yüklemeyin.",
            Meaning: "Saklanan veya yüklenen dosyanın içeriği beklenen özetle ya da biçimle uyuşmuyor.",
            Trigger: "Yedek arşivi bozuk, değiştirilmiş veya güvenli sınırları aşıyor; parola yanlış; portal belgesi faturayla uyuşmuyor.",
            AdminStep: "Dosyayı kaynağından yeniden alın. Bütünlük hatası veren kaydı düzeltmeye çalışmayın, olay olarak inceleyin.",
            Component: "BackupService, PortalDocumentImportService, EvidenceVault",
            Tests: ["QA25_FailedRestoreLeavesDatabaseUnchanged", "QA18_ManualPortalDocumentIsLinkedOnlyWhenItMatches"]),
        new("GIBF-DB-001", "Veri işlemi eşzamanlılık veya bütünlük nedeniyle tamamlanamadı", "Veritabanı", 409, "High", true, false,
            [
            "DATABASE_NOT_READY", "SNAPSHOT_STALE", "BACKUP_RESTORE_CONFLICT"
            ],
            NextStep: "İşlemi yinelemeyin; istek kimliğini yöneticinize iletin.",
            Meaning: "Veritabanı hazır değil veya veri bütünlüğü kuralı işlemi durdurdu.",
            Trigger: "Şema güncellenmemiş; değişmez belge güncellenmek istendi; geri yükleme mevcut kayıtlarla çakıştı.",
            AdminStep: "database/ altındaki güncelleme betiğini yedek aldıktan sonra uygulayın; tetikleyici ve kısıtları kapatmayın.",
            Component: "SQL Server tetikleyicileri, BackupService, Program",
            Tests: ["QA25_InstallScriptIsRepeatable", "QA25_FailedRestoreLeavesDatabaseUnchanged"]),
        new("GIBF-JOB-001", "Yedekleme veya geri yükleme işi başlatılamadı", "Arka Plan İşleri", 422, "High", false, false,
            [
            "RESTORE_MERGE_CONFIRMATION", "RESTORE_SCOPE", "BACKUP_EMPTY", "BACKUP_NO_TABLES", "BACKUP_RESTORE_PERMISSION"
            ],
            NextStep: "Kapsamı ve onay kutusunu kontrol edip işlemi yeniden başlatın.",
            Meaning: "Yedekleme veya geri yükleme işi güvenli biçimde sürdürülemiyor.",
            Trigger: "Birleştirme onayı verilmedi; kapsam geçersiz; yedekte tablo yok.",
            AdminStep: "İş kaydındaki son hatayı inceleyin; geri yüklemeyi önce ayrı bir kopyada deneyin.",
            Component: "BackupService",
            Tests: ["QA25_BackupRestoresDeletedRecordsExactly_And_KeepsArchiveFiles"]),
        new("GIBF-IMPORT-001", "İçe veya dışa aktarılan kayıt sözleşmeye uymuyor", "Aktarım", 422, "Low", false, false,
            [
            "EXPORT_LIMIT", "EXPORT_CHANGED", "ZIP_LIMIT", "INCOMING_SIZE", "LOGO_EMPTY", "LOGO_SIZE", "LOGO_TYPE"
            ],
            NextStep: "Filtreyi daraltın veya dosya biçimi ve satır sınırlarını kontrol edin.",
            Meaning: "İçe veya dışa aktarılan dosya sınırları aşıyor ya da desteklenmeyen türde.",
            Trigger: "Satır veya dosya boyutu sınırı aşıldı; görsel türü desteklenmiyor; liste aktarım sırasında değişti.",
            AdminStep: "Sınırları yükseltmeden önce sunucu belleğini ve istek boyutu ayarını değerlendirin.",
            Component: "ExportService, DocumentsArchiveController",
            Tests: ["ExportKeepsSupplementaryCharactersAndReportsOversize"]),
        new("GIBF-NOTIFY-001", "Bildirim (e-posta / SMS) teslimi başarısız", "İletişim", 422, "Medium", true, false,
            [
            "MESSAGING_INVALID", "MESSAGING_TEST", "INVOICE_LINK_CODE_FAILED", "INVOICE_LINK_CODE_LOCKED"
            ],
            NextStep: "SMTP/Netgsm ayarlarını ve alıcı iletişim bilgisini doğrulayıp yalnızca bildirimi yeniden deneyin.",
            Meaning: "E-posta veya SMS gönderilemedi ya da müşteri bağlantı kodu doğrulanamadı.",
            Trigger: "SMTP/Netgsm hatası; ayarlar eksik; müşteri kodu art arda yanlış girdi.",
            AdminStep: "Gönderim kayıtlarındaki son hatayı ve sağlayıcı bakiyesini inceleyin. Faturanın durumu bildirimden etkilenmez.",
            Component: "MessagingWorker, PublicInvoiceController",
            Tests: ["TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract"]),
        new("GIBF-CARGO-001", "Kargo işlemi tamamlanamadı", "Kargo", 422, "Medium", false, false,
            [
            "CARGO_CARRIER_EXCLUDED", "CARGO_PACKAGES", "CARGO_INVALID_EXT_ID", "KARGONOMI_BUYER_ADDRESS", "KARGONOMI_BUYER_NAME", "KARGONOMI_BUYER_PHONE"
            ],
            NextStep: "Gönderi, paket ve alıcı bilgilerini kontrol edip yeniden deneyin.",
            Meaning: "Kargo taşıyıcısı veya gönderi verisi işlemi engelledi.",
            Trigger: "Taşıyıcı hariç tutulmuş; paket bilgisi eksik; alıcı adı, adresi veya telefonu taşıyıcının kuralına uymuyor.",
            AdminStep: "Taşıyıcı hesabını ve yanıt kaydını inceleyin; belge gönderiminden bağımsız bir işlemdir.",
            Component: "CargoService, KargonomiClient",
            Tests: ["TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract"]),
        new("GIBF-UPD-001", "Veri paketi doğrulanamadı", "Veri Güncelleme", 422, "High", false, false,
            [
            "SNAPSHOT_DIFF", "SNAPSHOT_NOT_APPROVED"
            ],
            NextStep: "Paketi yeniden içe aktarıp farkları inceleyin.",
            Meaning: "Vergi dairesi veya mevzuat veri paketi onaylanmış sürümle eşleşmiyor.",
            Trigger: "Veri paketi incelenmeden uygulanmak istendi veya içerik karşılaştırması değişti.",
            AdminStep: "Paketi resmî kaynaktan yeniden alıp fark ekranında inceleyin.",
            Component: "TaxOfficeImportService",
            Tests: ["TC_ERR_CONTRACT_EveryCatalogCodeFollowsTheSharedResponseContract"]),
        new("GIBF-UPD-002", "Yeni sürüm bilgisi alınamadı", "Sistem Güncellemesi", 503, "Low", true, false,
            [
            "UPDATE_SOURCE_NOT_FOUND", "UPDATE_SOURCE_FORBIDDEN", "UPDATE_SOURCE_RATE_LIMITED", "UPDATE_SOURCE_UNAVAILABLE",
            "UPDATE_SOURCE_INVALID", "UPDATE_SOURCE_DNS", "UPDATE_SOURCE_TLS", "UPDATE_SOURCE_NETWORK", "UPDATE_SOURCE_TIMEOUT",
            "UPDATE_DOWNLOAD_INTERRUPTED"
            ],
            NextStep: "Daha sonra yeniden denetleyin; mevcut sürüm çalışmayı sürdürür.",
            Meaning: "GitHub yayın bilgisi veya paket dosyası okunamadı. Son başarılı denetim korunur.",
            Trigger: "Ağ, DNS veya TLS hatası; GitHub istek sınırı; beklenmeyen yanıt.",
            AdminStep: "Sunucunun api.github.com ve github.com adreslerine HTTPS çıkışını denetleyin. İstek sınırında panelde yazan zamana kadar bekleyin.",
            Component: "GitHubReleaseClient, UpdateService",
            Tests: ["UPD_SourceErrorsAreDistinctAndKeepTheLastSuccess"]),
        new("GIBF-UPD-003", "Güncelleme paketi doğrulanamadı", "Sistem Güncellemesi", 422, "High", false, false,
            [
            "UPDATE_MANIFEST_INVALID", "UPDATE_MANIFEST_MISMATCH", "UPDATE_SIGNATURE_INVALID", "UPDATE_KEY_UNKNOWN",
            "UPDATE_TRUST_INVALID", "UPDATE_TRUST_MISSING", "UPDATE_PACKAGE_SIZE", "UPDATE_PACKAGE_HASH", "UPDATE_PACKAGE_INVALID",
            "UPDATE_PACKAGE_PATH", "UPDATE_PACKAGE_CONTENT", "UPDATE_PACKAGE_VERSION", "UPDATE_PACKAGE_TOO_LARGE",
            "UPDATE_PACKAGE_MISSING", "UPDATE_REDIRECT_REJECTED", "UPDATE_PLATFORM", "UPDATE_NO_PACKAGE", "UPDATE_TAG_INVALID",
            "UPDATE_NOT_NEWER", "UPDATE_SCHEMA_INCOMPATIBLE", "UPDATE_MIGRATION_REQUIRED"
            ],
            NextStep: "Paketi kurmayın. Yayın düzeltildiğinde yeniden indirin.",
            Meaning: "İmza, yayın kimliği, dosya özeti, içerik veya veritabanı şeması beklenen değerle uyuşmuyor.",
            Trigger: "Eksik ya da değiştirilmiş dosya, güvenilmeyen anahtar, yanlış platform, uyumsuz şema veya tehlikeli ZIP yolu.",
            AdminStep: "Yayın sahibine bildirin. Doğrulamayı atlamak için ayar yoktur; gerekiyorsa docs/guncelleme.md içindeki elle dağıtımı kullanın.",
            Component: "UpdateVerifier, PackageArchive",
            Tests: ["UPD_VerifierRejectsEveryMismatch", "UPD_PackageRejectsUnsafeContent"]),
        new("GIBF-UPD-004", "Güncelleme başlatılamadı veya tamamlanamadı", "Sistem Güncellemesi", 422, "High", false, false,
            [
            "UPDATE_DISABLED", "UPDATE_CONFIG_INVALID", "UPDATE_POLICY_INVALID", "UPDATE_NOTIFY_ONLY", "UPDATE_IN_PROGRESS",
            "UPDATE_HELPER_UNAVAILABLE", "UPDATE_REQUEST_INVALID", "UPDATE_DISK_SPACE", "UPDATE_FILE_ACCESS", "UPDATE_TARGET_NOT_EMPTY",
            "UPDATE_SITE_INVALID", "UPDATE_SITE_CHANGED", "UPDATE_SITE_UNHEALTHY", "UPDATE_FOREIGN_MAINTENANCE", "UPDATE_PREVIOUSLY_FAILED",
            "UPDATE_WINDOW_MISSED", "UPDATE_DRAIN_TIMEOUT", "UPDATE_STOP_TIMEOUT", "UPDATE_INTERRUPTED", "UPDATE_HEALTH_FAILED",
            "UPDATE_NOT_READY", "UPDATE_WRONG_VERSION", "UPDATE_NO_PREVIOUS", "UPDATE_ROLLBACK_INCOMPATIBLE", "UPDATE_ROLLED_BACK",
            "UPDATE_RESTORE_INCOMPLETE", "UPDATE_ROLLBACK_FAILED", "UPDATE_UNEXPECTED", "UPDATE_DATABASE_ACCESS", "UPDATE_DATABASE_BACKUP",
            "UPDATE_DATABASE_FAILED"
            ],
            NextStep: "İşlem kaydındaki açıklamayı izleyin. Önceki sürüm geri yüklendiyse sistemi kullanmayı sürdürebilirsiniz.",
            Meaning: "Kurulum ön koşulu sağlanmadı ya da yeni sürüm açılmadığı için önceki sürüme dönüldü.",
            Trigger: "Yardımcı uygulama çalışmıyor; işler zamanında bitmedi; disk veya yetki yetersiz; veritabanı yedeklenemedi veya güncellenemedi; sağlık denetimi başarısız.",
            AdminStep: "Yardımcı uygulama günlüğünü ve docs/guncelleme.md içindeki kurtarma adımlarını inceleyin.",
            Component: "UpdateService, UpdateEngine",
            Tests: ["UPD_FailedStartRestoresThePreviousVersion", "UPD_FailedRollbackKeepsMaintenance"]),
        new("GIBF-UPD-005", "Sistem güncelleme için bakımda", "Sistem Güncellemesi", 503, "Low", true, false,
            [
            "MAINTENANCE_MODE"
            ],
            NextStep: "Birkaç dakika bekleyip işlemi yeniden deneyin. Okuma ekranları çalışmayı sürdürür.",
            Meaning: "Kurulumdan önce yeni yazma işlemleri durduruldu; başlamış işlemler tamamlanıyor.",
            Trigger: "Yönetici onaylı veya zamanlanmış bir güncelleme başladı.",
            AdminStep: "Bakım uzun sürerse Sistem durumu ekranındaki işlem kaydını inceleyin.",
            Component: "MaintenanceGate",
            Tests: ["UPD_MaintenanceBlocksNewWorkAndLetsStartedWorkFinish"]),
        new("GIBF-SETUP-001", "Bu bilgisayar kurulum için uygun değil", "Masaüstü Kurulumu", 0, "Medium", false, false,
            [
            "SETUP_UNSUPPORTED_WINDOWS"
            ],
            NextStep: "64 bit Windows 10 22H2, Windows 11 veya Windows Server 2016 ve üzeri bir bilgisayar kullanın.",
            Meaning: "Windows sürümü veya işlemci mimarisi uygulamanın çalışma zamanı tarafından desteklenmiyor.",
            Trigger: "Kurulum sihirbazının başlangıç denetimi.",
            AdminStep: "Desteklenen sürümler docs/DESKTOP_SETUP_GUIDE.md içindedir. Sessiz kurulum çıkış kodu 1 döner.",
            Component: "installer/GIBFrameworkDeskop.iss",
            Tests: ["SET-19"]),
        new("GIBF-SETUP-002", "Bilgisayarda daha yeni bir sürüm kurulu", "Masaüstü Kurulumu", 0, "Medium", false, false,
            [
            "SETUP_DOWNGRADE_BLOCKED"
            ],
            NextStep: "Kurulu sürümü kullanın. Eski sürüm gerçekten gerekiyorsa önce uygulamayı kaldırın.",
            Meaning: "Eski sürüm yeni sürümün ayar dosyalarını okuyamayabileceği için üzerine kurulmaz.",
            Trigger: "Kurulu sürüm, kurulum paketinin sürümünden büyük.",
            AdminStep: "Kaldırma kullanıcı verilerini korur. Sessiz kurulum çıkış kodu 1 döner.",
            Component: "installer/GIBFrameworkDeskop.iss",
            Tests: ["SET-09"]),
        new("GIBF-SETUP-003", "Uygulama açık olduğu için kurulum sürdürülemedi", "Masaüstü Kurulumu", 0, "Medium", false, false,
            [
            "SETUP_APP_RUNNING"
            ],
            NextStep: "Kaydedilmemiş işinizi kaydedip GIB Framework Desktop uygulamasını kapatın ve kurulumu yeniden başlatın.",
            Meaning: "Çalışan uygulamanın dosyaları değiştirilemez; kurulum uygulamayı zorla kapatmaz.",
            Trigger: "Uygulamanın kilidi kurulum veya kaldırma sırasında bulunuyor.",
            AdminStep: "Sessiz kurulum bu durumda çıkış kodu 1 döner; uygulamayı süreç sonlandırarak kapatmayın.",
            Component: "installer/GIBFrameworkDeskop.iss, Program",
            Tests: ["SET-10"]),
        new("GIBF-SETUP-004", "Dosyalar kopyalanamadı", "Masaüstü Kurulumu", 0, "High", false, false,
            [
            "SETUP_COPY_FAILED"
            ],
            NextStep: "Boş disk alanını ve seçtiğiniz klasöre yazma izninizi kontrol edip kurulumu yeniden başlatın.",
            Meaning: "Disk alanı yetersiz, hedef klasöre yazılamıyor veya kurulum yarıda kesildi.",
            Trigger: "Kurulum motorunun hazırlık ya da kopyalama aşaması hata verdi (çıkış kodu 4, 5 veya 8).",
            AdminStep: "/LOG ile üretilen günlükte ilk hata satırını bulun. Aynı kurulum yeniden çalıştırılarak onarılır.",
            Component: "installer/GIBFrameworkDeskop.iss",
            Tests: ["SET-11"]),
        new("GIBF-SYS-001", "Beklenmeyen uygulama hatası", "Sistem", 500, "Critical", false, false,
            [
            "INTERNAL_ERROR", "PDF_ENCODING", "PDF_GLYPH", "CERTIFICATE_READ_FAILED"
            ],
            NextStep: "İşlemi bir kez daha deneyin; sürerse istek kimliğini yöneticinize iletin.",
            Meaning: "Uygulama öngörülmeyen bir durumla karşılaştı; ayrıntı kullanıcıya gösterilmez.",
            Trigger: "İşlenmemiş istisna; PDF üretiminde yazı tipi hatası.",
            AdminStep: "İstek kimliğiyle sunucu günlüğündeki tam istisnayı bulun; destek paketinde sırların maskelendiğini doğrulayın.",
            Component: "ExceptionHandlingMiddleware, UiHelpers",
            Tests: ["QA20_ErrorsCarryCatalogCodeAndCorrelation_WithoutInternals"]),
    ];

    private static readonly Dictionary<string, string> LegacyToCanonical = BuildMap();

    private static Dictionary<string, string> BuildMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in All)
        {
            map[entry.Code] = entry.Code;
            foreach (var alias in entry.LegacyCodes)
            {
                map.TryAdd(alias, entry.Code);
            }
        }
        return map;
    }

    public static ErrorCatalogEntry? Find(string canonicalCode) => All.FirstOrDefault(e => string.Equals(e.Code, canonicalCode, StringComparison.OrdinalIgnoreCase));

    public static bool IsMapped(string runtimeCode) => Explicit(runtimeCode) is not null;

    public static string CanonicalCode(string runtimeCode, int httpStatus = 500) => Explicit(runtimeCode) ?? httpStatus switch
    {
        400 or 415 or 422 => "GIBF-VAL-001",
        401 => "GIBF-AUTH-001",
        403 or 405 => "GIBF-AUTHZ-001",
        404 => "GIBF-ARCH-001",
        409 => "GIBF-INV-004",
        429 => "GIBF-NET-002",
        502 => "GIBF-PRV-002",
        503 or 504 => "GIBF-NET-001",
        _ => "GIBF-SYS-001",
    };

    private static string? Explicit(string runtimeCode)
    {
        if (string.IsNullOrWhiteSpace(runtimeCode)) return null;
        if (LegacyToCanonical.TryGetValue(runtimeCode, out var mapped)) return mapped;
        if (runtimeCode.StartsWith("UBL-SCHEMATRON", StringComparison.OrdinalIgnoreCase)) return "GIBF-UBL-002";
        if (runtimeCode.StartsWith("UBL-XSD", StringComparison.OrdinalIgnoreCase)) return "GIBF-UBL-001";
        if (runtimeCode.StartsWith("DB_INTEGRITY_", StringComparison.OrdinalIgnoreCase)) return "GIBF-DB-001";
        if (runtimeCode.StartsWith("VUK-", StringComparison.OrdinalIgnoreCase)) return "GIBF-VAL-001";
        return null;
    }

    public static bool IsSafeReadRetryable(string runtimeCode, int httpStatus) =>
        httpStatus is 429 or 503 or 504
        || string.Equals(runtimeCode, "PROVIDER_UNAVAILABLE", StringComparison.OrdinalIgnoreCase)
        || string.Equals(runtimeCode, "TIMEOUT", StringComparison.OrdinalIgnoreCase)
        || string.Equals(runtimeCode, "CRAWL_RATE_LIMITED", StringComparison.OrdinalIgnoreCase);
}
