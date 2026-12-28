const money = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const number = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 4 });

export const fmtMoney = (value, currency = 'TRY') => `${money.format(Number(value || 0))} ${currency === 'TRY' ? '₺' : currency}`;

export const fmtNumber = (value) => number.format(Number(value || 0));

export const TIME_ZONE = 'Europe/Istanbul';

const dateTimeFormat = new Intl.DateTimeFormat('tr-TR', {
  timeZone: TIME_ZONE, day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit',
});

const isoParts = new Intl.DateTimeFormat('en-CA', {
  timeZone: TIME_ZONE, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
});

function istanbulParts(date = new Date()) {
  const p = Object.fromEntries(isoParts.formatToParts(date).map((x) => [x.type, x.value]));
  return { date: `${p.year}-${p.month}-${p.day}`, trDate: `${p.day}.${p.month}.${p.year}`, time: `${p.hour}:${p.minute}:${p.second}`, hm: `${p.hour}:${p.minute}` };
}

export const istanbulNow = (date = new Date()) => istanbulParts(date);

export function fmtDate(value) {
  if (!value) return '';
  const s = String(value);
  if (/^\d{4}-\d{2}-\d{2}$/.test(s)) {
    const [y, m, d] = s.split('-');
    return `${d}.${m}.${y}`;
  }
  const date = new Date(s);
  return Number.isNaN(date.getTime()) ? s : dateTimeFormat.format(date);
}

export const todayIso = () => istanbulParts().date;

export const toLocalInput = (iso) => {
  if (!iso) return '';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  const p = istanbulParts(date);
  return `${p.date}T${p.hm}`;
};

export const fromLocalInput = (value) => {
  if (!value) return null;
  const normalized = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value) ? `${value}:00+03:00` : `${value}+03:00`;
  const date = new Date(normalized);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
};

export const ETTN_STATUS = {
  LocalDraft: ['GİB’e iletilmedi', 'secondary', false],
  PortalDraft: ['GİB portal taslağı, imza bekliyor', 'warning', true],
  Pending: ['GİB onayı bekleniyor', 'info', true],
  Test: ['Test ortamı, mali değeri yok', 'warning', true],
  Verified: ['GİB tarafından doğrulandı', 'success', true],
  Rejected: ['Reddedildi', 'danger', false],
};

export const ettnInfo = (row) => {
  const [label, tone, known] = ETTN_STATUS[row?.ettnStatus] || ETTN_STATUS.LocalDraft;
  return { label, tone, known, verified: row?.ettnStatus === 'Verified', value: known ? row.ettn : null };
};

export const STATUS = {
  Draft: ['Taslak', 'secondary'],
  Validating: ['Doğrulanıyor', 'info'],
  Validated: ['Doğrulandı', 'info'],
  AwaitingApproval: ['Onay bekliyor', 'warning'],
  Approved: ['Onaylandı', 'primary'],
  Signing: ['İmzalanıyor', 'primary'],
  Signed: ['İmzalandı', 'primary'],
  Queued: ['Gönderim kuyruğunda', 'info'],
  Transmitting: ['Gönderiliyor', 'info'],
  InDoubt: ['Belirsiz (uzlaştırma)', 'warning'],
  Sent: ['Gönderildi', 'success'],
  Acknowledged: ['Alındı', 'success'],
  Delivered: ['Teslim edildi', 'success'],
  Accepted: ['Kabul edildi', 'success'],
  Rejected: ['Reddedildi', 'danger'],
  Cancelled: ['İptal edildi', 'dark'],
  Objected: ['İtiraz edildi', 'dark'],
  Failed: ['Başarısız', 'danger'],
};

export const DOC_TYPES = { EFatura: 'e-Fatura', EArsiv: 'e-Arşiv', PaperInvoice: 'Kâğıt fatura', Undetermined: 'Belirlenemedi' };

export const ROLE_LABELS = {
  PlatformSuperAdmin: 'Platform yöneticisi',
  TenantOwner: 'Genel Müdür / CEO',
  CompanyAdmin: 'Firma yöneticisi',
  AccountingManager: 'Muhasebe müdürü',
  SecurityOfficer: 'Güvenlik sorumlusu',
  ComplianceOfficer: 'Uyum sorumlusu',
  InvoiceApprover: 'Onay yetkilisi',
  InvoiceSigner: 'İmza yetkilisi',
  IntegratorManager: 'Entegrasyon yöneticisi',
  Accountant: 'Muhasebeci',
  InvoiceCreator: 'Fatura hazırlayan',
  ArchiveAuditor: 'Arşiv denetçisi',
  ReadOnlyAuditor: 'Salt okunur denetçi',
  ApiClient: 'API istemcisi',
};

export const ANNOUNCEMENT_LEVELS = {
  Info: ['Bilgi', 'info', 'info-circle'],
  Success: ['Başarılı', 'success', 'check-circle'],
  Warning: ['Uyarı', 'warning', 'exclamation-triangle'],
  Danger: ['Önemli', 'danger', 'exclamation-octagon'],
};

export const ANNOUNCEMENT_AUDIENCES = { Everyone: 'Herkes', Authenticated: 'Giriş yapanlar', Tenant: 'Firma' };

export const UNITS = [
  ['C62', 'Adet'], ['HUR', 'Saat'], ['DAY', 'Gün'], ['MON', 'Ay'], ['KGM', 'Kilogram'], ['GRM', 'Gram'], ['LTR', 'Litre'],
  ['MTR', 'Metre'], ['MTK', 'Metrekare'], ['MTQ', 'Metreküp'], ['KWH', 'Kilovatsaat'], ['SET', 'Set'], ['PA', 'Paket'],
];

export const round2 = (v) => {
  const n = Number(v);
  if (!Number.isFinite(n)) return 0;
  const rounded = Math.round(Math.abs(n) * 100 + 1e-9) / 100;
  return n < 0 ? -rounded : rounded;
};

export function actorLabel(value) {
  if (!value) return { label: '—', icon: null };
  const integration = /^entegrasyon:(.+)$/i.exec(value);
  if (integration) return { label: `${integration[1]} entegrasyonu`, icon: 'plug', integration: true };
  if (value === 'system') return { label: 'Sistem', icon: 'cpu' };
  return { label: value, icon: 'person' };
}

const ISSUE_HINTS = {
  'COMPLIANCE-NO-ROUTING-RULE': ['Belge türü belirlenemedi', 'Onaylı kural yoksa belge türü hesap türüne göre seçilir: bireysel / e-Fatura kayıtsız alıcıya e-Arşiv için Ayarlar › Firma profili › e-Belge kayıtları bölümünde “e-Arşiv kullanıcısı” açık olmalı; e-Fatura için hem firmanız hem alıcı e-Fatura kayıtlı olmalı. Ayarı düzeltip “Doğrulamaya gönder” ile yeniden deneyin.'],
  'COMPLIANCE-DOCUMENT-TYPE': ['Belge türü belirlenemedi', 'Belge türü belirlenmeden fatura düzenlenemez. Kural sorunu giderildikten sonra “Doğrulamaya gönder” ile yeniden deneyin.'],
};

export function parseIssues(text) {
  if (!text) return [];
  return String(text).split(/\s+\|\s+/).map((part) => {
    const m = /^([A-Z][A-Z0-9-]{2,63}):\s*(.*)$/s.exec(part.trim());
    const code = m ? m[1] : null;
    const message = m ? m[2] : part.trim();
    const hint = code && ISSUE_HINTS[code];
    return { code, message, title: hint ? hint[0] : null, hint: hint ? hint[1] : null };
  });
}

export const AUDIT_ACTION_LABELS = {
  USER_VIEWED: 'Kayıt görüntülendi',
  USER_CREATED_OR_EXECUTED: 'İşlem yürütüldü / kayıt oluşturuldu',
  USER_UPDATED: 'Kayıt güncellendi',
  USER_DELETED: 'Kayıt silindi',
  USER_DOWNLOADED: 'Belge / dosya indirildi',
  USER_EXPORTED: 'Veri dışa aktarıldı',
  API_REQUEST: 'API isteği işlendi',
  ACCESS_DENIED: 'Erişim reddedildi',
  ACCOUNT_LOCKED: 'Hesap kilitlendi',
  AUDIT_ACCESSED: 'Denetim kayıtları görüntülendi',
  AUDIT_PLATFORM_SCOPE: 'Platform denetim kayıtları görüntülendi',
  LOGIN_SUCCEEDED: 'Oturum açıldı',
  LOGIN_FAILED: 'Başarısız oturum denemesi',
  LOGOUT: 'Oturum kapatıldı',
  MFA_REQUIRED: 'İki adımlı doğrulama istendi',
  TOTP_REQUIRED: 'Doğrulama kodu istendi',
  PASSWORD_CHANGE_REQUIRED: 'Parola değişikliği istendi',
  CARGO_SHIPMENT_CREATED: 'Kargo gönderisi oluşturuldu',
  SIGNING_POLICY_UPDATED: 'İmzalama ayarları değiştirildi',
  SIGNING_KEY_ASSIGNED: 'Sunucu imza anahtarı atandı',
  SIGNING_KEY_REMOVED: 'Sunucu imza anahtarı kaldırıldı',
  SIGNING_KEY_TESTED: 'Sunucu imza anahtarı denendi',
  SIGNING_DEVICE_REGISTERED: 'İmza cihazı kaydedildi',
  SIGNING_DEVICE_REVOKED: 'İmza cihazı kaldırıldı',
  SIGNING_DEVICE_RESTORED: 'İmza cihazına yeniden izin verildi',
  SIGNING_QUEUE_RETRIED: 'İmza kuyruğu yeniden denendi',
  INVOICE_BULK_SIGN: 'Toplu imza yapıldı',
  INVOICE_AUTO_APPROVAL_SKIPPED: 'Otomatik onay atlandı',
  CARGO_SHIPMENT_CONFIRMED: 'Kargo fiyatı onaylandı ve barkod üretildi',
  CARGO_SHIPMENT_CANCELLED: 'Kargo gönderisi iptal edildi',
  CARGO_TRACKING_SYNCED: 'Kargo takibi senkronize edildi',
  CARGO_STATUS_UPDATED: 'Kargo durumu güncellendi',
  CARGO_LABEL_DOWNLOADED: 'Resmi kargo etiketi indirildi',
  CARGO_LABEL_REFRESHED: 'Resmi kargo etiketi yenilendi',
  CARGO_NOTIFICATION_SENT: 'Alıcıya SMS / E-posta bildirimi gönderildi',
  CARGO_CARRIER_UPDATED: 'Kargo firması ayarları güncellendi',
  CARGO_CARRIER_TESTED: 'Kargo API bağlantısı test edildi',
  CARGO_CARRIERS_SYNCED_TO_CUSTOMERS: 'Kargo firmaları carilerle eşlendi',
  CARGO_RETURN_CODE_CREATED: 'Kargo iade kodu oluşturuldu',
  CARGO_EXPORTED: 'Kargo listesi dışa aktarıldı',
  INVOICE_CREATED: 'Fatura oluşturuldu',
  INVOICE_DRAFT_UPDATED: 'Taslak fatura güncellendi',
  INVOICE_SUBMITTED: 'Fatura doğrulamaya gönderildi',
  INVOICE_APPROVED: 'Fatura onaylandı',
  INVOICE_REJECTED: 'Fatura reddedildi',
  INVOICE_SIGNED: 'Fatura imzalandı',
  INVOICE_TRANSMITTED: 'Fatura iletildi',
  INVOICE_CANCELLED: 'Fatura iptal edildi',
  INVOICE_OBJECTED: 'Fatura itirazı kaydedildi',
  INVOICE_PREVIEWED: 'Fatura önizlendi',
  INVOICE_PDF_DOWNLOADED: 'Fatura PDF indirildi',
  INVOICE_LIST_EXPORTED: 'Fatura listesi dışa aktarıldı',
  INVOICE_DELIVERED_DIRECT: 'Fatura alıcıya gönderildi',
  INVOICE_LINK_CREATED: 'Fatura paylaşım bağlantısı oluşturuldu',
  INVOICE_LINK_VIEWED: 'Fatura bağlantısı görüntülendi',
  INVOICE_LINK_UNLOCKED: 'Fatura erişim kodu doğrulandı',
  INVOICE_LINK_PDF: 'Fatura PDF bağlantısından indirildi',
  INVOICE_LINK_XML: 'Fatura XML bağlantısından indirildi',
  INVOICE_LINK_HTML: 'Fatura HTML bağlantısından görüntülendi',
  INVOICE_LINK_CODE_FAILED: 'Hatalı fatura erişim kodu denemesi',
  INVOICE_LINK_CODE_LOCKED: 'Fatura erişim bağlantısı kilitlendi',
  DOCUMENTS_BULK_ZIP_EXPORTED: 'Toplu XML arşivi (ZIP) dışa aktarıldı',
  XML_INSPECTED: 'UBL-TR XML doğrulandı',
  ORDER_CREATED: 'Sipariş oluşturuldu',
  ORDER_STATUS_UPDATED: 'Sipariş durumu güncellendi',
  ORDER_INVOICE_CREATED: 'Siparişten fatura oluşturuldu',
  ORDER_CARGO_CREATED: 'Siparişten kargo gönderisi oluşturuldu',
  ORDERS_BULK_INVOICED: 'Toplu sipariş faturalandırıldı',
  ORDERS_BULK_CARGO: 'Toplu sipariş kargolandı',
  ORDERS_SYNCED: 'Pazaryeri siparişleri senkronize edildi',
  ORDERS_EXPORTED: 'Sipariş listesi dışa aktarıldı',
  LEDGER_ENTRY_CREATED: 'Cari / kasa hareketi eklendi',
  LEDGER_ENTRY_DELETED: 'Cari / kasa hareketi silindi',
  REPORT_EXPORTED: 'Rapor dışa aktarıldı',
  BACKUP_CONFIG_CREATED: 'Yedekleme planı oluşturuldu',
  BACKUP_CONFIG_UPDATED: 'Yedekleme planı güncellendi',
  BACKUP_CONFIG_DELETED: 'Yedekleme planı silindi',
  BACKUP_EXECUTED: 'Sistem yedeği alındı',
  BACKUP_DOWNLOADED: 'Yedek dosyası indirildi',
  BACKUP_RESTORED: 'Sistem yedeği geri yüklendi',
  BACKUP_RESTORED_UPLOAD: 'Yüklenen yedek geri yüklendi',
  MESSAGING_SMTP_UPDATED: 'E-posta (SMTP) ayarları güncellendi',
  MESSAGING_SMS_UPDATED: 'SMS (Netgsm) ayarları güncellendi',
  MESSAGING_TEMPLATE_UPDATED: 'Bildirim şablonu güncellendi',
  MESSAGING_TEMPLATE_RESET: 'Bildirim şablonu sıfırlandı',
  MESSAGING_CUSTOM_TEMPLATE_CREATED: 'Özel bildirim şablonu oluşturuldu',
  MESSAGING_CUSTOM_TEMPLATE_UPDATED: 'Özel bildirim şablonu güncellendi',
  MESSAGING_CUSTOM_TEMPLATE_DELETED: 'Özel bildirim şablonu silindi',
  MESSAGING_TEST: 'E-posta / SMS test gönderimi yapıldı',
  TENANT_CREATED: 'Firma kaydı oluşturuldu',
  TENANT_UPDATED: 'Firma bilgileri güncellendi',
  TENANT_LOGO_UPDATED: 'Firma logosu güncellendi',
  TENANT_LOGO_DELETED: 'Firma logosu silindi',
  SYSTEM_SETTINGS_UPDATED: 'Sistem ayarları güncellendi',
  SECURITY_SHIELD_UPDATED: 'Güvenlik kalkanı ayarları güncellendi',
  IP_ACCESS_UPDATED: 'IP erişim kuralları güncellendi',
  IP_BANNED_MANUAL: 'IP adresi engellendi',
  IP_UNBANNED: 'IP adresi engeli kaldırıldı',
  OUTBOUND_NETWORK_UPDATED: 'Dış bağlantı izinleri güncellendi',
  RULE_APPROVED: 'Uyum kuralı onaylandı',
  RULE_REVIEWED: 'Uyum kuralı incelendi',
  RULE_REVIEW_REVOKED: 'Uyum kuralı incelemesi geri alındı',
  CATALOG_EXT_SAVED: 'Şablon / katalog kaydı kaydedildi',
  CATALOG_EXT_DELETED: 'Şablon / katalog kaydı silindi',
  SCANNER_BLOCKED: 'Güvenlik tarayıcısı engellendi',
  SCRAPER_BLOCKED: 'Otomatik veri çekme engellendi',
  WEBCOPY_BLOCKED: 'Sayfa kopyalama girişimi engellendi',
  CRAWL_RATE_LIMITED: 'İstek hız sınırı uygulandı',
  WEBHOOK_INVALID_SECRET: 'Geçersiz webhook imzası reddedildi',
};

export function fmtAuditAction(action) {
  if (!action) return '—';
  if (AUDIT_ACTION_LABELS[action]) return AUDIT_ACTION_LABELS[action];
  return String(action).replace(/_/g, ' ').toLowerCase().replace(/^./, (c) => c.toUpperCase());
}

export function fmtAuditResult(result) {
  const key = String(result || '').toLowerCase();
  if (key === 'success' || key === 'ok' || key === 'succeeded') return { label: 'Başarılı', tone: 'success' };
  if (key === 'denied' || key === 'forbidden' || key === 'unauthorized') return { label: 'Reddedildi', tone: 'warning' };
  if (key === 'blocked') return { label: 'Engellendi', tone: 'dark' };
  if (key === 'failure' || key === 'failed' || key === 'error') return { label: 'Başarısız', tone: 'danger' };
  return { label: result || 'Bilinmiyor', tone: 'secondary' };
}

export const ENTITY_TYPE_LABELS = {
  CargoShipment: 'Kargo Gönderisi',
  CargoReturn: 'Kargo İade Kodu',
  Cargo: 'Kargo',
  Invoice: 'Fatura',
  Order: 'Sipariş',
  Customer: 'Cari',
  Product: 'Ürün / Hizmet',
  Backup: 'Yedekleme',
  User: 'Kullanıcı',
  Tenant: 'Firma',
  Security: 'Güvenlik',
  Report: 'Rapor',
  Document: 'Belge',
  System: 'Sistem',
  Auth: 'Oturum',
  Catalog: 'Katalog',
  Rule: 'Uyum Kuralı',
  Ledger: 'Cari Defter',
  Webhook: 'Webhook',
};

export function fmtEntityType(type) {
  if (!type) return '—';
  return ENTITY_TYPE_LABELS[type] || type;
}

export const ACTOR_TYPE_LABELS = {
  User: 'Kullanıcı',
  System: 'Sistem',
  Integration: 'Entegrasyon',
  ApiClient: 'API İstemcisi',
  Anonymous: 'Ziyaretçi',
};

export function fmtActorType(type) {
  if (!type) return 'Sistem';
  return ACTOR_TYPE_LABELS[type] || type;
}

export const RETURN_STATUS_LABELS = {
  Active: 'Aktif',
  Used: 'Kullanıldı',
  Expired: 'Süresi Doldu',
  Cancelled: 'İptal Edildi',
};

export function fmtReturnStatus(status) {
  if (!status) return 'Aktif';
  return RETURN_STATUS_LABELS[status] || status;
}
