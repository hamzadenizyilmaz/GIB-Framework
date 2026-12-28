import { Fragment, useCallback, useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api } from '../../api.js';
import { fmtDate, fmtMoney } from '../../format.js';
import { useSession } from '../../session.jsx';
import { testBridgeSign } from '../../esignBridge.js';
import { BusyButton, Card, DocTypeBadge, Empty, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { DesktopBridgeCard, DevicesCard } from './ESignDevices.jsx';
import { CategoryBadge, DaysBadge } from './ESignParts.jsx';
import { PolicyCard, ServerKeyCard } from './ESignPolicy.jsx';
import { HistoryCard, QueueCard } from './ESignQueue.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';
import { TimestampCard } from './TimestampCard.jsx';

const SOURCE_LABELS = {
  WindowsStore: ['Windows Akıllı Kart Deposu', 'success'],
  LocalBridge: ['Yerel PC USB Köprüsü', 'primary'],
  PfxSession: ['PFX / P12 Oturumu (Bellek)', 'info'],
  DevSelfSigned: ['Test / Geliştirme Sertifikası', 'warning'],
};

function ActiveSessionCard({ status, onReload }) {
  const toast = useToast();
  const [testing, setTesting] = useState(false);
  const [testError, setTestError] = useState(null);

  const sess = status?.session;
  const fallback = status?.serverDefault;
  const active = sess?.connected ? sess : (fallback?.configured ? { ...fallback, source: fallback.mode, isServerDefault: true } : null);

  const runTest = async () => {
    setTestError(null);
    setTesting(true);
    try {
      if (sess?.connected && sess.source === 'LocalBridge') {
        const r = await testBridgeSign(sess.thumbprint, sess.storeLocation);
        toast(r.message || 'Yerel USB E-İmza / Mali Mühür doğrulaması başarılı.');
      } else if (sess?.connected) {
        const r = await api.post('/v3/api/esign/test-sign', {});
        toast(r.message || 'İmza doğrulaması başarılı.');
      } else {
        toast('İmza testi için önce aşağıdan bir E-İmza / Mali Mühür bağlantısı kurun.', 'info');
      }
      await onReload();
    } catch (err) {
      setTestError(err);
    } finally {
      setTesting(false);
    }
  };

  const disconnect = async () => {
    await api.post('/v3/api/esign/disconnect', {});
    toast('Web E-İmza / Mali Mühür bağlantısı kapatıldı.', 'info');
    await onReload();
  };

  if (!active) {
    return (
      <Card title="Aktif E-İmza / Mali Mühür Durumu" icon="shield-exclamation" className="mb-4 border-warning">
        <div className="d-flex flex-wrap justify-content-between align-items-center gap-3">
          <div>
            <div className="fw-semibold text-warning-emphasis mb-1">Henüz aktif bir E-İmza veya Mali Mühür bağlı değil</div>
            <div className="small text-body-secondary">
              Kendi bilgisayarınızdaki USB mali mühür veya e-imzayı Cihazlar bölümünden bağlayın. Sunucuya takılı kartı veya PFX/P12 sertifikasını aşağıdan seçebilirsiniz.
            </div>
          </div>
          <span className="badge text-bg-warning">Bağlı değil</span>
        </div>
      </Card>
    );
  }

  const total = Math.max(1, (new Date(active.validTo) - new Date(active.validFrom)) / 86400000);
  const daysLeft = Number(active.daysLeft ?? 0);
  const used = Math.min(100, Math.max(0, Math.round(((total - daysLeft) / total) * 100)));
  const tone = active.expired ? 'danger' : daysLeft <= 30 ? 'warning' : 'success';
  const [srcLabel, srcTone] = SOURCE_LABELS[active.source] || [active.source || 'Sunucu', 'secondary'];

  return (
    <Card
      title={active.isServerDefault ? 'Aktif İmza Sertifikası (Sunucu Varsayılanı)' : 'Aktif Web E-İmza / Mali Mühür Oturumu'}
      icon="patch-check-fill"
      className="mb-4 border-success"
      actions={(
        <div className="d-flex flex-wrap gap-2">
          {sess?.connected && (
            <>
              <button type="button" className="btn btn-sm btn-outline-primary" disabled={testing} onClick={runTest}>
                <i className="bi bi-key me-1" />{testing ? 'Doğrulanıyor…' : 'İmza Testi (PIN)'}
              </button>
              <BusyButton className="btn btn-sm btn-outline-danger" onClick={disconnect}>
                <i className="bi bi-plug me-1" />Bağlantıyı Kes
              </BusyButton>
            </>
          )}
        </div>
      )}
    >
      <ErrorAlert error={testError} />
      <div className="d-flex flex-wrap align-items-center gap-2 mb-3">
        <span className="badge text-bg-success"><i className="bi bi-check-circle me-1" />Bağlı</span>
        <span className={`badge text-bg-${srcTone}`}>{srcLabel}</span>
        <CategoryBadge category={active.category} />
        <span className={`badge text-bg-${tone}`}>{active.expired ? 'Süresi doldu' : `${daysLeft} gün kaldı`}</span>
        {active.matchesTenantTaxId === true && <span className="badge text-bg-success-subtle text-success-emphasis border border-success-subtle">Firma VKN/TCKN uyumlu</span>}
        {active.matchesTenantTaxId === false && (
          <span className="badge text-bg-warning">Sertifika VKN/TCKN ({active.ownerTaxId || 'yok'}) firma ile ({status.tenantTaxId}) farklı</span>
        )}
      </div>
      <div className="progress mb-1" role="progressbar" aria-valuenow={used} aria-valuemin={0} aria-valuemax={100} style={{ height: '.45rem' }}>
        <div className={`progress-bar bg-${tone}`} style={{ width: `${used}%` }} />
      </div>
      <div className="d-flex justify-content-between small text-body-secondary mb-3">
        <span>{fmtDate(active.validFrom)}</span><span>{fmtDate(active.validTo)}</span>
      </div>
      <div className="row g-3 small">
        <div className="col-md-6">
          <dl className="kv mb-0">
            <dt>Sertifika sahibi</dt><dd className="fw-semibold">{active.commonName || active.subject}</dd>
            <dt>VKN / TCKN (OID 2.5.4.5)</dt><dd className="mono">{active.ownerTaxId || 'Belirtilmemiş'}</dd>
            <dt>Yayıncı (CA)</dt><dd className="mono text-truncate" title={active.issuer}>{active.issuer}</dd>
          </dl>
        </div>
        <div className="col-md-6">
          <dl className="kv mb-0">
            <dt>Seri numarası</dt><dd className="mono">{active.serialNumber || '—'}</dd>
            <dt>Parmak izi (SHA-1)</dt><dd className="mono user-select-all">{active.thumbprint}</dd>
            {active.lastVerifiedAt && <><dt>Son PIN doğrulaması</dt><dd>{fmtDate(active.lastVerifiedAt)}</dd></>}
          </dl>
        </div>
      </div>
    </Card>
  );
}

function WindowsStoreTab({ status, onConnected }) {
  const toast = useToast();
  const [certs, setCerts] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [verifyPin, setVerifyPin] = useState(true);
  const [saveDefault, setSaveDefault] = useState(false);

  const scan = useCallback(async () => {
    setError(null);
    setLoading(true);
    try {
      const r = await api.get('/v3/api/esign/certificates');
      setCerts(r.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (status?.isWindowsHost && status?.canSign) scan();
  }, [status?.isWindowsHost, status?.canSign, scan]);

  const connect = async (cert) => {
    setError(null);
    try {
      await api.post('/v3/api/esign/connect-store', {
        thumbprint: cert.thumbprint,
        storeLocation: cert.storeLocation,
        verifyPrivateKey: verifyPin,
        saveAsServerDefault: saveDefault,
      });
      toast(`E-İmza / Mali Mühür bağlandı: ${cert.commonName || cert.thumbprint}`);
      await onConnected();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div>
      <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3">
        <div className="small text-body-secondary">
          USB Mali Mühür (TÜBİTAK KamuSM) veya E-İmza (AKİS / SafeNet / e-Tuğra / TurkTrust / E-Güven) takılıysa Windows sertifika deposundan otomatik algılanır.
        </div>
        <BusyButton className="btn btn-sm btn-outline-primary" onClick={scan}>
          <i className="bi bi-arrow-clockwise me-1" />Kartları Yeniden Tara
        </BusyButton>
      </div>

      <div className="d-flex flex-wrap gap-4 mb-3 small">
        <div className="form-check form-switch">
          <input className="form-check-input" type="checkbox" id="es-verify-pin" checked={verifyPin} onChange={(e) => setVerifyPin(e.target.checked)} />
          <label className="form-check-label" htmlFor="es-verify-pin">Bağlanırken PIN ile imza testi yap</label>
        </div>
        {status?.isPlatformAdmin && (
          <div className="form-check form-switch">
            <input className="form-check-input" type="checkbox" id="es-save-def" checked={saveDefault} onChange={(e) => setSaveDefault(e.target.checked)} />
            <label className="form-check-label" htmlFor="es-save-def">Sunucu varsayılanı olarak kaydet</label>
          </div>
        )}
      </div>

      <ErrorAlert error={error} />
      {loading && certs === null ? <Spinner /> : certs?.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead className="table-light">
              <tr>
                <th>Sertifika / Sahibi</th>
                <th>Tür</th>
                <th>VKN / TCKN</th>
                <th>Depo</th>
                <th>Geçerlilik</th>
                <th className="text-end">Bağlantı</th>
              </tr>
            </thead>
            <tbody>
              {certs.map((c) => {
                const isCurrent = status?.session?.connected && status.session.thumbprint === c.thumbprint;
                return (
                  <tr key={`${c.storeLocation}:${c.thumbprint}`} className={isCurrent ? 'table-success' : ''}>
                    <td>
                      <div className="fw-semibold">{c.commonName || c.subject}</div>
                      <div className="small text-body-secondary mono">{c.thumbprint.slice(0, 16)}…</div>
                    </td>
                    <td>
                      <CategoryBadge category={c.category} />
                      {!c.hasPrivateKey && <div><span className="badge text-bg-secondary mt-1">Özel anahtar yok</span></div>}
                    </td>
                    <td className="mono small">
                      {c.ownerTaxId || '—'}
                      {c.matchesTenantTaxId && <div><span className="badge text-bg-success-subtle text-success-emphasis">Firma ile eşleşiyor</span></div>}
                    </td>
                    <td className="small">{c.storeLocation === 'CurrentUser' ? 'Kullanıcı' : 'Bilgisayar'}</td>
                    <td className="small">
                      <div>{fmtDate(c.validTo)}</div>
                      <DaysBadge valid={c.isValidNow} days={c.daysLeft} />
                    </td>
                    <td className="text-end">
                      <BusyButton
                        className={`btn btn-sm ${isCurrent ? 'btn-success' : 'btn-primary'}`}
                        disabled={!c.hasPrivateKey}
                        onClick={() => connect(c)}
                      >
                        <i className={`bi bi-${isCurrent ? 'check2' : 'usb-symbol'} me-1`} />
                        {isCurrent ? 'Bağlı' : 'Bağlan'}
                      </BusyButton>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : (
        <Empty icon="usb-plug">
          Sunucu / yerel Windows deposunda özel anahtarlı sertifika bulunamadı. USB Mali Mühür veya E-İmza kartınızı takıp AKİS/KSP sürücüsünü kurduktan sonra yeniden tarayın; uzak sunucudaysanız <strong>Cihazlar</strong> bölümünü kullanın.
        </Empty>
      )}
    </div>
  );
}

function PfxUploadTab({ status, onConnected }) {
  const toast = useToast();
  const fileRef = useRef(null);
  const [password, setPassword] = useState('');
  const [error, setError] = useState(null);

  const connectPfx = async (e) => {
    e?.preventDefault();
    setError(null);
    const file = fileRef.current?.files?.[0];
    if (!file) {
      setError({ message: 'Lütfen bir .pfx veya .p12 sertifika dosyası seçin.' });
      return;
    }
    const fd = new FormData();
    fd.append('file', file);
    fd.append('password', password);
    try {
      const r = await api.upload('/v3/api/esign/connect-pfx', fd);
      setPassword('');
      if (fileRef.current) fileRef.current.value = '';
      toast(`PFX/P12 sertifikası bağlandı: ${r.commonName || r.thumbprint}`);
      await onConnected();
    } catch (err) {
      setPassword('');
      setError(err);
    }
  };

  const connectDev = async () => {
    setError(null);
    try {
      await api.post('/v3/api/esign/connect-dev', {});
      toast('Test / geliştirme XAdES-BES sertifikası etkinleştirildi.', 'info');
      await onConnected();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="row g-4">
      <div className="col-lg-7">
        <ErrorAlert error={error} />
        <form onSubmit={connectPfx} autoComplete="off" className="d-grid gap-3">
          <div>
            <label className="form-label" htmlFor="es-pfx-file">Sertifika dosyası (.pfx / .p12)</label>
            <input className="form-control" id="es-pfx-file" ref={fileRef} type="file" accept=".pfx,.p12,application/x-pkcs12" />
            <div className="form-text">Dosya diske yazılmaz; yalnızca aktif oturumunuz süresince bellekte tutulur ve çıkışta silinir.</div>
          </div>
          <div>
            <label className="form-label" htmlFor="es-pfx-pass">Sertifika Parolası / PIN</label>
            <input className="form-control" id="es-pfx-pass" type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
          </div>
          <div>
            <BusyButton className="btn btn-primary" onClick={connectPfx}>
              <i className="bi bi-file-earmark-lock me-1" />PFX Sertifikası ile Bağlan
            </BusyButton>
          </div>
        </form>
      </div>
      {status?.allowDevCertificate && (
        <div className="col-lg-5">
          <div className="border rounded p-3 bg-body-tertiary h-100 d-flex flex-column justify-content-between gap-3">
            <div>
              <div className="fw-semibold mb-1"><i className="bi bi-flask me-1" />Test / Geliştirme Modu</div>
              <p className="small text-body-secondary mb-0">
                Fiziksel Mali Mühür veya E-İmza takılı değilken XAdES-BES imzalama, XSD ve Schematron doğrulamasını test etmek için geçici test sertifikası bağlayabilirsiniz.
              </p>
            </div>
            <BusyButton className="btn btn-outline-warning btn-sm" onClick={connectDev}>
              <i className="bi bi-patch-check me-1" />Test Sertifikası ile Bağlan
            </BusyButton>
          </div>
        </div>
      )}
    </div>
  );
}

const REVOCATION = { Good: ['İptal edilmemiş', 'success'], Revoked: ['İptal edilmiş veya askıda', 'danger'], Unknown: ['Sorgulanamadı', 'warning'], NotChecked: ['Denetlenmedi', 'secondary'] };

function CertificateCheckCard() {
  const [report, setReport] = useState(null);
  const [error, setError] = useState(null);
  const check = async () => {
    setError(null);
    try {
      setReport(await api.get('/v3/api/esign/certificate-check'));
    } catch (err) {
      setReport(null);
      setError(err);
    }
  };
  const rows = report && [
    ['Geçerlilik süresi', report.inValidityPeriod ? [`${fmtDate(report.validFrom)} – ${fmtDate(report.validTo)}`, 'success'] : ['Süresi dışında', 'danger']],
    ['Kök ve ara sertifikalar', report.chainTrusted ? ['Güvenilen Kamu SM köküne bağlı', 'success'] : ['Güvenilen köke bağlanmıyor', 'danger']],
    ['İptal durumu', [REVOCATION[report.revocation][0] + (report.revocationSource ? ` (${report.revocationSource})` : ''), REVOCATION[report.revocation][1]]],
    ['Firma eşleşmesi', report.matchesTaxId ? [`${report.ownerTaxId} firma ile eşleşiyor`, 'success'] : [report.ownerTaxId ? `${report.ownerTaxId} bu firmaya ait değil` : 'Sertifikada VKN/TCKN yok', 'danger']],
    ['Anahtar türü', [report.algorithm, 'secondary']],
  ];
  return (
    <Card title="Sertifika geçerlilik durumu ve firma eşleşmesi" icon="shield-check" className="mb-4" actions={<BusyButton className="btn btn-sm btn-outline-primary" onClick={check}>Kamu SM'den denetle</BusyButton>}>
      <ErrorAlert error={error} />
      {rows ? (
        <>
          <dl className="kv mb-0">{rows.map(([label, [text, tone]]) => <Fragment key={label}><dt>{label}</dt><dd><span className={`badge text-bg-${tone}`}>{text}</span></dd></Fragment>)}</dl>
          {report.problems.length > 0 && <div className="alert alert-warning small mt-3 mb-0" role="alert">{report.problems.join(' ')}</div>}
        </>
      ) : !error && <p className="small text-body-secondary mb-0">Etkin sertifikanın süresini, kökünü, OCSP veya iptal listesi durumunu ve firmanın VKN/TCKN'siyle eşleşmesini denetler.</p>}
    </Card>
  );
}

function ConnectCard({ status, reload }) {
  const [source, setSource] = useState('store');
  const sources = [['store', 'usb-drive', 'Sunucuya takılı kart (Windows deposu)'], ['pfx', 'file-earmark-lock', 'PFX / P12 sertifikası']];
  return (
    <Card title="Sertifika bağla" icon="usb-symbol">
      <ul className="nav nav-tabs mb-3">
        {sources.map(([key, icon, label]) => <li className="nav-item" key={key}><button type="button" className={`nav-link ${source === key ? 'active' : ''}`} onClick={() => setSource(key)}><i className={`bi bi-${icon} me-1`} />{label}</button></li>)}
      </ul>
      {source === 'store' ? <WindowsStoreTab status={status} onConnected={reload} /> : <PfxUploadTab status={status} onConnected={reload} />}
    </Card>
  );
}

function PortalInvoices() {
  const toast = useToast();
  const { data, loading, error, reload } = useLoad(() => api.get('/v3/api/invoices/page?status=Approved&take=20'), []);
  const items = data?.items || [];
  const send = (invoice) => async () => {
    const portal = invoice.documentType === 'EFatura' ? 'efatura-portal' : 'gib-portal';
    const connection = await api.get(`/v3/api/${portal}/status`);
    if (!connection?.connected) throw new Error('GİB Portal oturumu bağlı değil. Önce portala bağlanın; resmî ETTN yalnız GİB\'den alınır.');
    const reply = await api.post(`/v3/api/${portal}/invoices/${invoice.id}/draft`);
    toast(`GİB Portal'a gönderildi (${reply.portalDocumentNumber || reply.ettn}).`);
    await reload();
  };
  return (
    <Card title="GİB Portal’a gönderilmeyi bekleyen onaylı faturalar" icon="bank" className="mt-4" actions={<Link className="btn btn-sm btn-outline-secondary" to="/invoices?status=Approved">Tümünü gör</Link>}>
      <ErrorAlert error={error} />
      {loading ? <Spinner /> : items.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead className="table-light"><tr><th>Belge</th><th>Tür</th><th>Alıcı</th><th>Tarih</th><th className="text-end">Tutar</th><th className="text-end">İşlem</th></tr></thead>
            <tbody>{items.map((i) => (
              <tr key={i.id}>
                <td className="mono small"><Link to={`/invoices/${i.id}`}>{i.documentNumber || i.draftNumber}</Link></td>
                <td><DocTypeBadge type={i.documentType} /></td>
                <td>{i.customerTitle || i.customerTaxId}</td>
                <td className="small">{fmtDate(i.issueDate)}</td>
                <td className="text-end fw-semibold">{fmtMoney(i.payableAmount, i.currency)}</td>
                <td className="text-end"><BusyButton className="btn btn-sm btn-primary" onClick={send(i)}><i className="bi bi-bank me-1" />GİB Portal’a gönder</BusyButton></td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      ) : !error && <Empty icon="check2-circle">Gönderilmeyi bekleyen onaylı fatura yok.</Empty>}
    </Card>
  );
}

export function ESignPage() {
  const { tenant } = useSession();
  return <ESignWorkspace key={tenant?.id || 'platform'} />;
}

function ESignWorkspace() {
  const { tenant, permissions, can } = useSession();
  const [params, setParams] = useSearchParams();
  const { data: status, loading, error, reload } = useLoad(() => api.get('/v3/api/esign/status'), []);
  const readsPolicy = Boolean(tenant?.id) && can('InvoiceRead');
  const { data: policy, error: policyError, setData: setPolicy } = useLoad(() => (readsPolicy ? api.get('/v3/api/esign/policy') : Promise.resolve(null)), [readsPolicy]);
  const [deviceVersion, setDeviceVersion] = useState(0);
  const devicesChanged = useCallback(() => setDeviceVersion((v) => v + 1), []);

  const signs = Boolean(tenant?.id) && Boolean(status?.canSign) && can('InvoiceSign');
  const integrator = Boolean(permissions?.integratorAvailable);
  const connected = Boolean(status?.session?.connected || status?.serverDefault?.configured || (policy?.method === 'Server' && policy.serverKey));
  const sections = [
    ['overview', 'patch-check', 'Genel bakış', true],
    ['devices', 'pc-display', 'Cihazlar', signs],
    ['queue', 'pen', 'Bekleyen imzalar', signs && integrator],
    ['history', 'clock-history', 'Geçmiş ve hatalar', signs],
    ['settings', 'sliders', 'İmzalama ayarları', readsPolicy],
  ].filter(([, , , visible]) => visible);
  const section = sections.some(([key]) => key === params.get('bolum')) ? params.get('bolum') : 'overview';

  return (
    <SettingsLayout
      icon="patch-check"
      title="E-İmza ve Mali Mühür Merkezi"
      subtitle="Sertifikaları, imza cihazlarını, bekleyen imzaları ve firmanın imzalama ayarlarını yönetin."
      actions={(
        <div className="d-flex flex-wrap gap-2">
          <Link className="btn btn-sm btn-outline-primary" to="/gib-portal"><i className="bi bi-bank me-1" />GİB Portal</Link>
          <BusyButton className="btn btn-sm btn-outline-secondary" onClick={reload}><i className="bi bi-arrow-clockwise me-1" />Yenile</BusyButton>
        </div>
      )}
    >
      <ErrorAlert error={error || policyError} />
      {loading && !status ? <Spinner /> : status && (
        <>
          <ul className="nav nav-tabs mb-4" aria-label="E-İmza Merkezi bölümleri">
            {sections.map(([key, icon, label]) => (
              <li className="nav-item" key={key}>
                <button type="button" className={`nav-link ${section === key ? 'active' : ''}`} aria-current={section === key ? 'page' : undefined} onClick={() => setParams(key === 'overview' ? {} : { bolum: key }, { replace: true })}>
                  <i className={`bi bi-${icon} me-1`} />{label}
                </button>
              </li>
            ))}
          </ul>

          {section === 'overview' && (
            <>
              <ActiveSessionCard status={status} onReload={reload} />
              {signs && connected && <CertificateCheckCard />}
              {status.canSign ? <ConnectCard status={status} reload={reload} /> : (
                <div className="alert alert-info small">Sertifika bağlamak ve imzalamak için fatura imzalama yetkisi gerekir.</div>
              )}
              {tenant?.id && !integrator && permissions?.portalEnabled && can('GibPortal') && <PortalInvoices />}
            </>
          )}
          {section === 'devices' && <><DesktopBridgeCard status={status} onConnected={reload} onDevices={devicesChanged} /><DevicesCard version={deviceVersion} /></>}
          {section === 'queue' && <QueueCard connected={connected} method={policy?.method} />}
          {section === 'history' && <HistoryCard />}
          {section === 'settings' && (
            <>
              <PolicyCard policy={policy} setPolicy={setPolicy} />
              <ServerKeyCard policy={policy} setPolicy={setPolicy} isPlatformAdmin={status.isPlatformAdmin} />
              {status.isPlatformAdmin && <TimestampCard />}
            </>
          )}
        </>
      )}
    </SettingsLayout>
  );
}
