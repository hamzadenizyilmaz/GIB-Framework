import { useCallback, useEffect, useRef, useState } from 'react';
import { api, download } from '../api.js';
import { fmtActorType, fmtAuditAction, fmtAuditResult, fmtDate, fmtEntityType, ROLE_LABELS } from '../format.js';
import { BusyButton, Card, Empty, ErrorAlert, PageHeader, Spinner, useDialogs, useToast } from '../components/ui.jsx';
import { useSession } from '../session.jsx';

const TAKE = 100;

export function Audit() {
  const dialogs = useDialogs();
  const toast = useToast();
  const session = useSession();
  const tenant = session.tenant;
  const [platform, setPlatform] = useState(false);
  const [entityId, setEntityId] = useState('');
  const [userId, setUserId] = useState('');
  const [action, setAction] = useState('');
  const [role, setRole] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [result, setResult] = useState('');
  const [filter, setFilter] = useState({});
  const [rows, setRows] = useState(null);
  const [hasMore, setHasMore] = useState(false);
  const [verify, setVerify] = useState(null);
  const [error, setError] = useState(null);
  const request = useRef(0);

  const load = useCallback(async (append, current) => {
    const id = ++request.current;
    const q = new URLSearchParams({ take: String(TAKE) });
    if (platform) q.set('platform', 'true');
    for (const [key, value] of Object.entries(filter)) if (value) q.set(key, value);
    if (append && current?.length) q.set('before', String(current[current.length - 1].sequence));
    const page = await api.get(`/v3/api/audit/events?${q}`);
    if (request.current !== id) return;
    setRows(append ? [...current, ...page] : page);
    setHasMore(page.length === TAKE);
    setError(null);
  }, [filter, platform]);

  useEffect(() => {
    setRows(null);
    setHasMore(false);
    setVerify(null);
    setError(null);
    const pending = load(false);
    const id = request.current;
    pending.catch((failure) => { if (request.current === id) setError(failure); });
    return () => { ++request.current; };
  }, [load, tenant?.id]);

  return (
    <>
      <PageHeader breadcrumb={[[ 'Ayarlar', '/settings' ], [ 'Denetim izi' ]]} icon="shield-check" title="Denetim izi" subtitle="Kullanıcı hareketleri, ekleme/indirme/silme kayıtları ve hash zinciri doğrulaması"
        actions={(
          <div className="d-flex gap-2">
            <button type="button" className="btn btn-outline-success" onClick={async () => {
              try {
                const q = new URLSearchParams({ format: 'xlsx' });
                if (platform) q.set('platform', 'true');
                for (const [k, v] of Object.entries(filter)) if (v) q.set(k, v);
                await download(`/v3/api/audit/export?${q}`, 'denetim-izi.xlsx');
                toast('Denetim kayıtları Excel olarak indirildi.');
              } catch (err) { toast.error(err); }
            }}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
            <button type="button" className="btn btn-outline-danger" onClick={async () => {
              try {
                const q = new URLSearchParams({ format: 'pdf' });
                if (platform) q.set('platform', 'true');
                for (const [k, v] of Object.entries(filter)) if (v) q.set(k, v);
                await download(`/v3/api/audit/export?${q}`, 'denetim-izi.pdf');
                toast('Denetim kayıtları PDF olarak indirildi.');
              } catch (err) { toast.error(err); }
            }}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
          </div>
        )} />

      <Card title="Zincir bütünlüğü" className="mb-4" actions={(
        <BusyButton className="btn btn-outline-primary" onClick={async () => setVerify(await api.get(`/v3/api/audit/verify?platform=${platform}`))}>
          <i className="bi bi-link-45deg" aria-hidden="true" />Hash zincirini doğrula
        </BusyButton>
      )}>
        {verify ? (verify.isValid
          ? <div role="status"><span className="badge text-bg-success">Bütünlük doğrulandı</span> {verify.eventCount} kayıt. Son hash <span className="mono">{(verify.lastHash || '').slice(0, 24)}…</span></div>
          : <div className="alert alert-danger mb-0" role="alert">İlk bozuk kayıt #{verify.firstBrokenSequence}</div>)
          : <p className="text-body-secondary mb-0">Bu oturumda zincir doğrulaması henüz çalıştırılmadı.</p>}
      </Card>

      <Card title="Denetim günlükleri" footer={hasMore && <BusyButton className="btn btn-sm btn-outline-secondary" onClick={() => load(true, rows)}>Daha eski kayıtlar</BusyButton>}>
        {session.hasRole('PlatformSuperAdmin') && tenant && <div className="mb-3">
          <label className="form-label" htmlFor="audit-scope">Kayıt kaynağı</label>
          <select className="form-select w-auto mw-100" id="audit-scope" value={platform ? 'platform' : 'tenant'} onChange={(e) => setPlatform(e.target.value === 'platform')}>
            <option value="tenant">{tenant.name || 'Seçili firma'}</option>
            <option value="platform">Platform</option>
          </select>
        </div>}
        <form className="row g-2 mb-3" onSubmit={(event) => {
          event.preventDefault();
          setFilter({
            entityId: entityId.trim(), userId: userId.trim(), action: action.trim(), role, result,
            from: from ? new Date(`${from}T00:00:00+03:00`).toISOString() : '',
            until: to ? new Date(new Date(`${to}T00:00:00+03:00`).valueOf() + 86_400_000).toISOString() : '',
          });
        }}>
          <div className="col-md-3"><input className="form-control" placeholder="Kayıt kimliği" aria-label="Kayıt kimliği" value={entityId} onChange={(e) => setEntityId(e.target.value)} /></div>
          <div className="col-md-3"><input className="form-control" placeholder="Kullanıcı kodu" aria-label="Kullanıcı kodu" value={userId} onChange={(e) => setUserId(e.target.value)} /></div>
          <div className="col-md-3"><input className="form-control" placeholder="İşlem kodu" aria-label="İşlem kodu" value={action} onChange={(e) => setAction(e.target.value)} /></div>
          <div className="col-md-3"><select className="form-select" aria-label="İşlem anındaki rol" value={role} onChange={(e) => setRole(e.target.value)}>
            <option value="">Tüm roller</option>{Object.entries(ROLE_LABELS).map(([code, label]) => <option key={code} value={code}>{label}</option>)}
          </select></div>
          <div className="col-md-3"><label className="form-label" htmlFor="audit-from">Başlangıç</label><input className="form-control" id="audit-from" type="date" max={to || undefined} value={from} onChange={(e) => setFrom(e.target.value)} /></div>
          <div className="col-md-3"><label className="form-label" htmlFor="audit-to">Bitiş</label><input className="form-control" id="audit-to" type="date" min={from || undefined} value={to} onChange={(e) => setTo(e.target.value)} /></div>
          <div className="col-md-3"><label className="form-label" htmlFor="audit-result">Sonuç</label><select className="form-select" id="audit-result" value={result} onChange={(e) => setResult(e.target.value)}>
            <option value="">Tümü</option><option value="Success">Başarılı</option><option value="Failure">Başarısız</option>
          </select></div>
          <div className="col-auto align-self-end"><button className="btn btn-outline-primary" type="submit">Filtrele</button></div>
        </form>
        <ErrorAlert error={error} />
        {!rows ? !error && <Spinner /> : rows.length ? (
          <div className="table-responsive">
            <table className="table table-sm align-middle mb-0">
              <thead><tr><th>#</th><th>Zaman</th><th>Kullanıcı</th><th>İşlem</th><th>Kayıt</th><th>Sonuç</th><th>Hash</th><th>Ayrıntı</th></tr></thead>
              <tbody>
                {rows.map((e) => {
                  const res = fmtAuditResult(e.result);
                  return (
                  <tr key={e.sequence}>
                    <td className="mono">{e.sequence}</td>
                    <td className="small">{fmtDate(e.timestampUtc)}</td>
                    <td className="small">{e.userId || 'Sistem'} <span className="text-body-secondary">({fmtActorType(e.actorType)})</span></td>
                    <td className="small"><span className="fw-medium">{fmtAuditAction(e.action)}</span>{auditOperation(e.dataJson) && <div className="text-body-secondary">{auditOperation(e.dataJson)}</div>}</td>
                    <td className="small">{fmtEntityType(e.entityType)} <span className="mono">{(e.entityId || '').slice(0, 13)}</span></td>
                    <td><span className={`badge text-bg-${res.tone}`} title={e.failureReason || ''}>{res.label}</span></td>
                    <td className="mono small">{e.hash.slice(0, 12)}…</td>
                    <td><button className="btn btn-sm btn-outline-secondary" type="button" onClick={() => dialogs.show('Denetim kaydı', (
                      <dl className="mb-0">
                        <dt>İşlem</dt><dd>{fmtAuditAction(e.action)}</dd>
                        <dt>Kayıt türü ve kimliği</dt><dd className="text-break">{fmtEntityType(e.entityType)} | {e.entityId || '—'}</dd>
                        <dt>Firma</dt><dd className="text-break">{e.tenantId === '00000000-0000-0000-0000-000000000000' ? 'Platform' : tenant?.name || e.tenantId}</dd>
                        <dt>İşlemi yapan</dt><dd>{e.userId || e.entityId || 'Sistem'} | {fmtActorType(e.actorType)}</dd>
                        <dt>İşlem anındaki roller</dt><dd>{auditData(e.dataJson)?.actorRoles?.map((item) => ROLE_LABELS[item] || item).join(', ') || '—'}</dd>
                        {e.failureReason && <><dt>Hata nedeni</dt><dd>{e.failureReason}</dd></>}
                        <dt>IP adresi</dt><dd>{e.ip || '—'}</dd>
                        <dt>İz kimliği</dt><dd className="text-break">{e.traceId || e.correlationId || '—'}</dd>
                        <dt>İşlem ayrıntıları</dt><dd><AuditDataView value={e.dataJson} /></dd>
                      </dl>
                    ), 'lg')}>Aç</button></td>
                  </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        ) : <Empty icon="shield-check">Kayıt yok.</Empty>}
      </Card>
    </>
  );
}

const METHOD_LABELS = {
  GET: 'Görüntüleme (GET)',
  POST: 'İşlem / Oluşturma (POST)',
  PUT: 'Güncelleme (PUT)',
  PATCH: 'Kısmi güncelleme (PATCH)',
  DELETE: 'Silme (DELETE)',
};

const STATUS_LABELS = {
  200: '200 — Başarılı',
  201: '201 — Oluşturuldu',
  202: '202 — Kabul edildi',
  204: '204 — Başarılı',
  400: '400 — Geçersiz istek',
  401: '401 — Oturum geçersiz',
  403: '403 — Yetkisiz erişim',
  404: '404 — Kayıt bulunamadı',
  409: '409 — İşlem çakışması',
  422: '422 — Doğrulama hatası',
  429: '429 — İstek sınırı aşıldı',
  500: '500 — Sunucu hatası',
};

const OPERATION_LABELS = {
  Status: 'Durum sorgulama',
  List: 'Listeleme',
  Page: 'Sayfalı listeleme',
  Get: 'Detay görüntüleme',
  Create: 'Yeni kayıt oluşturma',
  Update: 'Güncelleme',
  Delete: 'Silme',
  Download: 'Dosya indirme',
  Export: 'Dışa aktarma',
  Overview: 'Özet görüntüleme',
  Verify: 'Doğrulama',
  Login: 'Oturum açma',
  Logout: 'Oturum kapatma',
  RunNow: 'Yedekleme başlatma',
  Restore: 'Yedek geri yükleme',
  RestoreUpload: 'Dosyadan yedek geri yükleme',
  Upload: 'Dosya yükleme',
  Info: 'Bilgi görüntüleme',
  Preview: 'Önizleme',
  Send: 'Gönderme',
  Approve: 'Onaylama',
  Reject: 'Reddetme',
  Cancel: 'İptal etme',
  Sign: 'İmzalama',
  Test: 'Bağlantı testi',
  TestConfig: 'Yedekleme bağlantı testi',
  Sync: 'Senkronizasyon',
};

const ROUTE_SECTION_LABELS = [
  ['v3/api/gib-portal', 'GİB e-Arşiv Portalı'],
  ['v3/api/invoices', 'Faturalar'],
  ['v3/api/incoming', 'Gelen Faturalar'],
  ['v3/api/customers', 'Cariler'],
  ['v3/api/products', 'Ürünler'],
  ['v3/api/orders', 'Siparişler'],
  ['v3/api/cargo', 'Kargo Yönetimi'],
  ['v3/api/reports', 'Raporlar'],
  ['v3/api/backups', 'Yedekleme ve Geri Yükleme'],
  ['v3/api/audit', 'Denetim İzi'],
  ['v3/api/users', 'Kullanıcılar'],
  ['v3/api/tenants', 'Firma Yönetimi'],
  ['v3/api/auth', 'Kimlik Doğrulama'],
  ['v3/api/certificates', 'İmza Sertifikası'],
  ['v3/api/settings', 'Ayarlar'],
  ['v3/api/security', 'Güvenlik'],
  ['v3/api/messaging', 'E-posta ve SMS'],
  ['v3/api/integrations', 'Entegrasyonlar'],
  ['v3/api/announcements', 'Duyurular'],
  ['v3/api/locations', 'İl ve İlçe Kayıtları'],
  ['v3/api/tax-offices', 'Vergi Daireleri'],
  ['v3/api/compliance', 'Mevzuat ve Kurallar'],
  ['v3/api/documents-archive', 'Belge Arşivi'],
  ['v3/api/system', 'Sistem Durumu'],
];

const FIELD_LABELS = {
  label: 'Yapılan işlem',
  operation: 'İşlem türü',
  method: 'İstek yöntemi',
  route: 'Bölüm / adres',
  status: 'Sonuç kodu',
  query: 'Sorgu ölçütleri',
  name: 'Ad',
  provider: 'Sağlayıcı',
  fileName: 'Dosya adı',
  sizeBytes: 'Dosya boyutu',
  scope: 'Kapsam',
  tableCount: 'Tablo sayısı',
  recordCount: 'Kayıt sayısı',
  format: 'Dosya biçimi',
  count: 'Adet',
  reason: 'Neden',
  userCode: 'Kullanıcı kodu',
  displayName: 'Ad soyad',
  email: 'E-posta',
  phone: 'Telefon',
  documentNumber: 'Belge numarası',
  trackingNumber: 'Takip numarası',
  carrier: 'Kargo firması',
  amount: 'Tutar',
  total: 'Toplam',
  currency: 'Para birimi',
  ip: 'IP adresi',
  rule: 'Kural',
  host: 'Sunucu',
  enabled: 'Etkin',
  isActive: 'Aktif',
};

function fmtRoute(route) {
  if (!route) return '';
  const clean = String(route).replace(/^\/+/, '');
  const matched = ROUTE_SECTION_LABELS.find(([prefix]) => clean.startsWith(prefix));
  return matched ? `${matched[1]} (/${clean})` : `/${clean}`;
}

function fmtBytes(bytes) {
  const n = Number(bytes);
  if (!Number.isFinite(n)) return String(bytes);
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
  return `${(n / (1024 * 1024)).toFixed(2)} MB`;
}

function fmtLabelText(text) {
  if (!text) return '';
  return String(text).replace(/\(([A-Za-z0-9_]+)\)/g, (_, op) => (OPERATION_LABELS[op] ? `— ${OPERATION_LABELS[op]}` : '')).trim();
}

function fmtFieldValue(key, val) {
  if (val === null || val === undefined || val === '') return null;
  if (key === 'method') return METHOD_LABELS[String(val).toUpperCase()] || String(val);
  if (key === 'status') return STATUS_LABELS[Number(val)] || String(val);
  if (key === 'operation') return OPERATION_LABELS[val] || String(val);
  if (key === 'route') return fmtRoute(val);
  if (key === 'label') return fmtLabelText(val);
  if (key === 'sizeBytes') return fmtBytes(val);
  if (key === 'actorRoles' && Array.isArray(val)) return val.map((r) => ROLE_LABELS[r] || r).join(', ');
  if (typeof val === 'boolean') return val ? 'Evet' : 'Hayır';
  if (Array.isArray(val)) return val.length ? val.map((item) => (typeof item === 'object' ? JSON.stringify(item) : String(item))).join(', ') : null;
  if (typeof val === 'object') {
    const entries = Object.entries(val).filter(([, v]) => v !== null && v !== undefined && v !== '');
    return entries.length ? entries.map(([k, v]) => `${FIELD_LABELS[k] || k}: ${v}`).join(' | ') : null;
  }
  return String(val);
}

function AuditDataView({ value }) {
  const parsed = auditData(value);
  if (!parsed) return <span className="text-body-secondary">Ek ayrıntı yok.</span>;
  if (typeof parsed !== 'object') return <span>{String(parsed)}</span>;

  const source = parsed.details && typeof parsed.details === 'object'
    ? { ...Object.fromEntries(Object.entries(parsed).filter(([k]) => k !== 'details' && k !== 'actorRoles')), ...parsed.details }
    : Object.fromEntries(Object.entries(parsed).filter(([k]) => k !== 'actorRoles'));

  const rows = Object.entries(source)
    .map(([key, val]) => [FIELD_LABELS[key] || key, fmtFieldValue(key, val)])
    .filter(([, text]) => text !== null && text !== '');

  if (!rows.length) return <span className="text-body-secondary">Ek ayrıntı yok.</span>;

  return (
    <div className="border rounded p-2 bg-body-tertiary">
      <table className="table table-sm table-borderless mb-0 small">
        <tbody>
          {rows.map(([label, text]) => (
            <tr key={label}>
              <th className="text-body-secondary fw-medium text-nowrap pe-3" style={{ width: '1%' }}>{label}</th>
              <td className="text-break">{text}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function auditData(value) {
  try { return JSON.parse(value || 'null'); } catch { return null; }
}

function auditOperation(value) {
  const data = auditData(value);
  const details = data?.details || data;
  if (!details || typeof details !== 'object') return '';
  const section = details.route
    ? (ROUTE_SECTION_LABELS.find(([prefix]) => String(details.route).replace(/^\/+/, '').startsWith(prefix))?.[1] || '')
    : '';
  const op = details.operation ? (OPERATION_LABELS[details.operation] || '') : '';
  const cleanLabel = details.label ? fmtLabelText(details.label) : '';
  if (section && op) return `${section} — ${op}`;
  if (section && cleanLabel) return `${section} — ${cleanLabel}`;
  if (cleanLabel) return cleanLabel;
  return section;
}
