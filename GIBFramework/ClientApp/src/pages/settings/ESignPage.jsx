import { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router';
import { api } from '../../api.js';
import { fmtDate, fmtMoney } from '../../format.js';
import { useSession } from '../../session.jsx';
import {
  checkGibOfficialSigner,
  checkLocalBridge,
  GIB_OFFICIAL_SIGNER_URL,
  listBridgeCertificates,
  LOCAL_BRIDGE_URL,
  signInvoiceWithESign,
  testBridgeSign,
} from '../../esignBridge.js';
import { BusyButton, Card, DocTypeBadge, Empty, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';

const SOURCE_LABELS = {
  WindowsStore: ['Windows Akıllı Kart Deposu', 'success'],
  LocalBridge: ['Yerel PC USB Köprüsü', 'primary'],
  PfxSession: ['PFX / P12 Oturumu (Bellek)', 'info'],
  DevSelfSigned: ['Test / Geliştirme Sertifikası', 'warning'],
};

function CategoryBadge({ category }) {
  const tone = category === 'Mali Mühür' ? 'primary'
    : category === 'E-İmza (NES)' ? 'success'
      : category === 'Test Sertifikası' ? 'warning' : 'secondary';
  return <span className={`badge text-bg-${tone}`}>{category || 'Sertifika'}</span>;
}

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
        const r = await testBridgeSign(sess.thumbprint, sess.storeLocation, sess.bridgeUrl || LOCAL_BRIDGE_URL);
        toast(r.message || 'Yerel USB E-İmza / Mali Mühür doğrulaması başarılı.');
      } else if (sess?.connected) {
        const r = await api.post('/v3/api/esign/test-sign', {});
        toast(r.message || 'RSA-SHA256 imza doğrulaması başarılı.');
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
              Aşağıdaki sekmelerden USB Mali Mühür / E-İmza kartınızı (Windows deposu veya yerel PC köprüsü) ya da PFX/P12 sertifikanızı bağlayarak web üzerinden doğrudan XAdES-BES imzalama yapabilirsiniz.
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
          <label className="form-check-label" htmlFor="es-verify-pin">Bağlanırken PIN & RSA-SHA256 imza testi yap</label>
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
                      <span className={`badge text-bg-${!c.isValidNow ? 'danger' : c.daysLeft <= 30 ? 'warning' : 'light border'}`}>
                        {c.isValidNow ? `${c.daysLeft} gün` : 'Geçersiz'}
                      </span>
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
          Sunucu / yerel Windows deposunda özel anahtarlı sertifika bulunamadı. USB Mali Mühür veya E-İmza kartınızı takıp AKİS/KSP sürücüsünü kurduktan sonra yeniden tarayın; uzak sunucudaysanız <strong>Yerel PC USB Köprüsü</strong> sekmesini kullanın.
        </Empty>
      )}
    </div>
  );
}

function LocalBridgeTab({ status, onConnected }) {
  const toast = useToast();
  const [bridgeState, setBridgeState] = useState({ checking: true, available: false, info: null });
  const [gibSigner, setGibSigner] = useState({ checking: true, available: false });
  const [certs, setCerts] = useState([]);
  const [error, setError] = useState(null);

  const probe = useCallback(async () => {
    setError(null);
    setBridgeState((s) => ({ ...s, checking: true }));
    setGibSigner((s) => ({ ...s, checking: true }));
    const [b, g] = await Promise.all([
      checkLocalBridge(LOCAL_BRIDGE_URL),
      checkGibOfficialSigner(GIB_OFFICIAL_SIGNER_URL),
    ]);
    setBridgeState({ checking: false, ...b });
    setGibSigner({ checking: false, ...g });
    if (b.available) {
      try {
        setCerts(await listBridgeCertificates(LOCAL_BRIDGE_URL));
      } catch (err) {
        setError(err);
      }
    } else {
      setCerts([]);
    }
  }, []);

  useEffect(() => {
    probe();
  }, [probe]);

  const connectBridgeCert = async (c) => {
    setError(null);
    try {
      await testBridgeSign(c.thumbprint, c.storeLocation, LOCAL_BRIDGE_URL);
      await api.post('/v3/api/esign/connect-bridge', {
        bridgeUrl: LOCAL_BRIDGE_URL,
        thumbprint: c.thumbprint,
        storeLocation: c.storeLocation,
        subject: c.subject,
        issuer: c.issuer,
        serialNumber: c.serialNumber,
        ownerTaxId: c.ownerTaxId || null,
        validFrom: c.validFrom,
        validTo: c.validTo,
      });
      toast(`Yerel PC USB E-İmza / Mali Mühür bağlandı: ${c.commonName || c.thumbprint}`);
      await onConnected();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div>
      <div className="row g-3 mb-4">
        <div className="col-md-6">
          <div className={`border rounded p-3 h-100 ${bridgeState.available ? 'border-success bg-success-subtle bg-opacity-10' : 'bg-body-tertiary'}`}>
            <div className="d-flex justify-content-between align-items-center mb-1">
              <strong className="small"><i className="bi bi-pc-display me-1" />GIB Framework Masaüstü Köprüsü</strong>
              <span className={`badge text-bg-${bridgeState.checking ? 'secondary' : bridgeState.available ? 'success' : 'warning'}`}>
                {bridgeState.checking ? 'Kontrol…' : bridgeState.available ? 'Çalışıyor' : 'Algılanmadı'}
              </span>
            </div>
            <div className="small text-body-secondary mono mb-2">{LOCAL_BRIDGE_URL}</div>
            <div className="small text-body-secondary">
              {bridgeState.available
                ? `Bağlı bilgisayar: ${bridgeState.info?.machine || 'Yerel PC'} (v${bridgeState.info?.version || ''}). Özel anahtarınız USB kartınızdan hiç çıkmadan web üzerinden imzalama yapabilirsiniz.`
                : 'Uzak sunucudaki web panelinden kendi bilgisayarınızdaki USB Mali Mühür / E-İmza kartına bağlanmak için bilgisayarınızda GIB Framework Masaüstü uygulamasını (veya --esign-bridge modunu) çalıştırın.'}
            </div>
          </div>
        </div>
        <div className="col-md-6">
          <div className={`border rounded p-3 h-100 ${gibSigner.available ? 'border-success bg-success-subtle bg-opacity-10' : 'bg-body-tertiary'}`}>
            <div className="d-flex justify-content-between align-items-center mb-1">
              <strong className="small"><i className="bi bi-bank me-1" />GİB Resmî İmzalama Aracı</strong>
              <span className={`badge text-bg-${gibSigner.checking ? 'secondary' : gibSigner.available ? 'success' : 'secondary'}`}>
                {gibSigner.checking ? 'Kontrol…' : gibSigner.available ? 'Aktif' : 'Kapalı / Kurulu değil'}
              </span>
            </div>
            <div className="small text-body-secondary mono mb-2">{GIB_OFFICIAL_SIGNER_URL}</div>
            <div className="small text-body-secondary mb-0">
              Sistem içi e-Fatura Mali Mühür / E-İmza onayı ve gönderimi için bilgisayarınızda çalışan resmî GİB yerel imza servisi.
            </div>
          </div>
        </div>
      </div>

      <div className="d-flex justify-content-between align-items-center mb-3">
        <span className="small fw-semibold">Yerel Bilgisayarınızdaki USB E-İmza / Mali Mühür Kartları</span>
        <BusyButton className="btn btn-sm btn-outline-primary" onClick={probe}>
          <i className="bi bi-arrow-clockwise me-1" />Köprüyü Kontrol Et ve Tara
        </BusyButton>
      </div>

      <ErrorAlert error={error} />
      {bridgeState.available ? (
        certs.length ? (
          <div className="table-responsive">
            <table className="table table-hover align-middle mb-0">
              <thead className="table-light">
                <tr>
                  <th>Sertifika</th>
                  <th>Tür</th>
                  <th>VKN / TCKN</th>
                  <th>Geçerlilik</th>
                  <th className="text-end">Bağlan</th>
                </tr>
              </thead>
              <tbody>
                {certs.map((c) => {
                  const isCurrent = status?.session?.connected && status.session.source === 'LocalBridge' && status.session.thumbprint === c.thumbprint;
                  return (
                    <tr key={`${c.storeLocation}:${c.thumbprint}`} className={isCurrent ? 'table-success' : ''}>
                      <td>
                        <div className="fw-semibold">{c.commonName || c.subject}</div>
                        <div className="small text-body-secondary mono">{c.thumbprint.slice(0, 16)}…</div>
                      </td>
                      <td><CategoryBadge category={c.category} /></td>
                      <td className="mono small">{c.ownerTaxId || '—'}</td>
                      <td className="small">{fmtDate(c.validTo)} ({c.daysLeft} gün)</td>
                      <td className="text-end">
                        <BusyButton
                          className={`btn btn-sm ${isCurrent ? 'btn-success' : 'btn-primary'}`}
                          disabled={!c.hasPrivateKey}
                          onClick={() => connectBridgeCert(c)}
                        >
                          <i className="bi bi-usb-symbol me-1" />{isCurrent ? 'Bağlı' : 'PIN ile Bağlan'}
                        </BusyButton>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        ) : <Empty icon="usb-plug">Yerel bilgisayarınızda takılı özel anahtarlı sertifika bulunamadı.</Empty>
      ) : (
        <div className="alert alert-secondary small mb-0">
          Masaüstü köprüsü açık değil. Bilgisayarınızda <code>GIBFrameworkDeskop.exe</code> uygulamasını açtığınızda <code>127.0.0.1:18543</code> üzerinden otomatik bağlanır ve USB Mali Mühür / E-İmza kartlarınız burada listelenir.
        </div>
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

function PendingSignInvoices({ canSign, connected }) {
  const toast = useToast();
  const session = useSession();
  const { tenant } = session;
  const integratorAvailable = Boolean(session.permissions?.integratorAvailable);
  const canPortal = Boolean(session.permissions?.portalEnabled && session.can('GibPortal'));
  const { data, loading, error, reload } = useLoad(
    () => (tenant?.id ? api.get('/v3/api/invoices/page?status=Approved&take=20') : Promise.resolve(null)),
    [tenant?.id],
  );
  const [signingId, setSigningId] = useState(null);

  if (!tenant?.id) return null;
  const items = data?.items || [];

  const signOne = async (inv) => {
    setSigningId(inv.id);
    try {
      if (integratorAvailable) {
        await signInvoiceWithESign(inv.id);
        toast(`${inv.draftNumber || inv.customerTitle} E-İmza / Mali Mühür ile imzalandı ve GİB kuyruğuna alındı.`);
      } else if (inv.documentType === 'EFatura') {
        const st = await api.get('/v3/api/efatura-portal/status');
        if (!st?.connected) {
          throw new Error('GİB e-Fatura Portal oturumu bağlı değil. Önce GİB e-Fatura Portal’a bağlanın; GİB’e gitmeden ETTN alınamaz.');
        }
        const r = await api.post(`/v3/api/efatura-portal/invoices/${inv.id}/draft`);
        toast(`GİB e-Fatura Portal’a gönderildi (${r.portalDocumentNumber || r.ettn}).`);
      } else {
        const st = await api.get('/v3/api/gib-portal/status');
        if (!st?.connected) {
          throw new Error('GİB e-Arşiv Portal oturumu bağlı değil. Önce GİB e-Arşiv Portal’a bağlanın; GİB’e gitmeden ETTN alınamaz.');
        }
        const r = await api.post(`/v3/api/gib-portal/invoices/${inv.id}/draft`);
        toast(`GİB e-Arşiv Portal’a imzasız taslak olarak gönderildi (${r.portalDocumentNumber || r.ettn}). Fatura detayından "GİB ile imzala" adımına geçebilirsiniz.`);
      }
      await reload();
    } catch (err) {
      toast.error(err);
    } finally {
      setSigningId(null);
    }
  };

  return (
    <Card
      title={integratorAvailable ? 'İmza Bekleyen Onaylı Faturalar — Hızlı E-İmza İşlemi' : 'GİB Portal’a Gönderilmeyi Bekleyen Onaylı Faturalar'}
      icon={integratorAvailable ? 'pen' : 'bank'}
      className="mt-4"
      actions={<Link className="btn btn-sm btn-outline-secondary" to="/invoices?status=Approved">Tümünü gör</Link>}
    >
      <ErrorAlert error={error} />
      {loading && !data ? <Spinner /> : items.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead className="table-light">
              <tr>
                <th>Taslak / Belge No</th>
                <th>Tür</th>
                <th>Alıcı</th>
                <th>Tarih</th>
                <th className="text-end">Tutar</th>
                <th className="text-end">{integratorAvailable ? 'E-İmza İşlemi' : 'GİB Gönderimi'}</th>
              </tr>
            </thead>
            <tbody>
              {items.map((inv) => (
                <tr key={inv.id}>
                  <td className="mono small"><Link to={`/invoices/${inv.id}`}>{inv.documentNumber || inv.draftNumber}</Link></td>
                  <td><DocTypeBadge type={inv.documentType} /></td>
                  <td>{inv.customerTitle || inv.customerTaxId}</td>
                  <td className="small">{fmtDate(inv.issueDate)}</td>
                  <td className="text-end fw-semibold">{fmtMoney(inv.payableAmount, inv.currency)}</td>
                  <td className="text-end text-nowrap">
                    {(integratorAvailable ? canSign : canPortal) && (
                      <button
                        type="button"
                        className="btn btn-sm btn-primary"
                        disabled={(integratorAvailable && !connected) || signingId === inv.id}
                        title={integratorAvailable
                          ? (!connected ? 'Önce yukarıdan E-İmza / Mali Mühür bağlayın.' : 'XAdES-BES ile İmzala ve GİB’e Gönder')
                          : 'Faturayı doğrudan GİB Portal’a gönder ve resmî ETTN al'}
                        onClick={() => signOne(inv)}
                      >
                        <i className={`bi bi-${integratorAvailable ? 'patch-check' : 'bank'} me-1`} />
                        {signingId === inv.id
                          ? (integratorAvailable ? 'İmzalanıyor…' : 'GİB’e gönderiliyor…')
                          : (integratorAvailable ? 'E-İmza ile İmzala' : 'GİB Portal’a Gönder')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <Empty icon="check2-circle">Gönderim veya imza bekleyen onaylı fatura bulunmuyor.</Empty>
      )}
    </Card>
  );
}

export function ESignPage() {
  const { tenant } = useSession();
  return <ESignWorkspace key={tenant?.id || 'platform'} />;
}

function ESignWorkspace() {
  const { data: status, loading, error, reload } = useLoad(() => api.get('/v3/api/esign/status'), []);
  const [tab, setTab] = useState('store'); // store | bridge | pfx

  const isConnected = Boolean(status?.session?.connected || status?.serverDefault?.configured);

  return (
    <SettingsLayout
      icon="patch-check"
      title="E-İmza / Mali Mühür Bağlantısı"
      subtitle="Web üzerinden USB Mali Mühür, E-İmza (NES) veya PFX sertifikanızı bağlayın ve UBL-TR belgelerini XAdES-BES ile imzalayın."
      actions={(
        <div className="d-flex flex-wrap gap-2">
          <Link className="btn btn-sm btn-outline-primary" to="/gib-portal"><i className="bi bi-bank me-1" />GİB Portal</Link>
          <BusyButton className="btn btn-sm btn-outline-secondary" onClick={reload}><i className="bi bi-arrow-clockwise me-1" />Yenile</BusyButton>
        </div>
      )}
    >
      <ErrorAlert error={error} />
      {loading && !status ? <Spinner /> : status && (
        <>
          <ActiveSessionCard status={status} onReload={reload} />

          {status.canSign ? (
            <Card title="E-İmza / Mali Mühür Bağlantı Yöntemi Seçin" icon="usb-symbol">
              <ul className="nav nav-tabs mb-3" role="tablist">
                <li className="nav-item">
                  <button type="button" className={`nav-link ${tab === 'store' ? 'active' : ''}`} onClick={() => setTab('store')}>
                    <i className="bi bi-usb-drive me-1" />Akıllı Kart / USB Token (Windows Deposu)
                  </button>
                </li>
                <li className="nav-item">
                  <button type="button" className={`nav-link ${tab === 'bridge' ? 'active' : ''}`} onClick={() => setTab('bridge')}>
                    <i className="bi bi-pc-display me-1" />Yerel PC USB Köprüsü & GİB Aracı
                  </button>
                </li>
                <li className="nav-item">
                  <button type="button" className={`nav-link ${tab === 'pfx' ? 'active' : ''}`} onClick={() => setTab('pfx')}>
                    <i className="bi bi-file-earmark-lock me-1" />PFX / P12 Sertifika ile Bağlan
                  </button>
                </li>
              </ul>

              {tab === 'store' && <WindowsStoreTab status={status} onConnected={reload} />}
              {tab === 'bridge' && <LocalBridgeTab status={status} onConnected={reload} />}
              {tab === 'pfx' && <PfxUploadTab status={status} onConnected={reload} />}
            </Card>
          ) : (
            <div className="alert alert-info small">
              E-İmza / Mali Mühür bağlantısı ve imzalama işlemleri için fatura imzalama yetkisi (<code>InvoiceSign</code>) gereklidir.
            </div>
          )}

          <PendingSignInvoices canSign={Boolean(status.canSign)} connected={isConnected} />
        </>
      )}
    </SettingsLayout>
  );
}
