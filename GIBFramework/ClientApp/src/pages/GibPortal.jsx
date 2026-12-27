import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useSession } from '../session.jsx';
import { api } from '../api.js';
import { fmtDate } from '../format.js';
import { validateTaxId } from '../taxid.js';
import { TaxIdInput } from '../components/inputs.jsx';
import { BusyButton, Card, ErrorAlert, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';

function ConnectForm({ status, onConnected }) {
  const [params] = useSearchParams();
  const toast = useToast();
  const [environment, setEnvironment] = useState('Test');
  const [userCode, setUserCode] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState(null);

  const connect = async () => {
    if (!userCode.trim() || !password) {
      setError({ message: 'GİB kullanıcı kodu ve şifre zorunludur.' });
      return;
    }
    try {
      await api.post('/v3/api/gib-portal/connect', { environment, userCode: userCode.trim(), password });
      setPassword('');
      toast(`GİB e-Arşiv Portal'a bağlanıldı (${environment === 'Production' ? 'canlı' : 'test'}).`);
      await onConnected();
    } catch (err) {
      setPassword('');
      setError(err);
    }
  };

  const testUser = async (autoConnect = false) => {
    setError(null);
    try {
      const r = await api.post('/v3/api/gib-portal/test-user');
      setEnvironment('Test');
      setUserCode(r.userCode);
      setPassword(r.password);
      if (autoConnect) {
        await api.post('/v3/api/gib-portal/connect', { environment: 'Test', userCode: r.userCode, password: r.password });
        setPassword('');
        toast(`Test kullanıcısı (${r.userCode}) ile GİB e-Arşiv Test Portal'a bağlanıldı.`);
        await onConnected();
      } else {
        toast(`e-Arşiv test kullanıcısı alındı: ${r.userCode}`, 'info');
      }
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Card title="GİB e-Arşiv girişi">
      <ErrorAlert error={error} />
      <form className="portal-connection-form" noValidate autoComplete="off" onSubmit={(e) => { e.preventDefault(); connect(); }}>
        <div className="mb-3">
          <div className="form-label">Ortam</div>
          <div className="btn-group w-100" role="group" aria-label="Ortam">
            <input type="radio" className="btn-check" name="environment" id="env-test" checked={environment === 'Test'} onChange={() => setEnvironment('Test')} />
            <label className="btn btn-outline-primary" htmlFor="env-test"><i className="bi bi-flask me-1" />Test portalı</label>
            <input type="radio" className="btn-check" name="environment" id="env-prod" checked={environment === 'Production'} disabled={!status.productionAllowed} onChange={() => setEnvironment('Production')} />
            <label className="btn btn-outline-danger" htmlFor="env-prod"><i className="bi bi-lightning-charge me-1" />Canlı (GİB)</label>
          </div>
        </div>
        {environment === 'Test' && (
          <div className={`d-flex flex-wrap gap-2 justify-content-between align-items-center border rounded p-2 mb-3 ${params.get('test-user') === '1' ? 'portal-test-highlight' : 'bg-body-tertiary'}`}>
            <span className="small">e-Arşiv test portalından hazır test hesabı</span>
            <div className="d-flex flex-wrap gap-1">
              <BusyButton className="btn btn-sm btn-outline-primary" onClick={() => testUser(false)}><i className="bi bi-person-plus me-1" />Test kullanıcısı al</BusyButton>
              <BusyButton className="btn btn-sm btn-primary" onClick={() => testUser(true)}><i className="bi bi-lightning me-1" />Al ve bağlan</BusyButton>
            </div>
          </div>
        )}
        <div className="portal-credentials">
          <div className="mb-3">
            <label className="form-label" htmlFor="gib-user">GİB kullanıcı kodu</label>
            <input className="form-control" id="gib-user" maxLength={50} autoComplete="off" value={userCode} onChange={(e) => setUserCode(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="gib-pass">GİB şifresi</label>
            <input className="form-control" id="gib-pass" type="password" maxLength={100} autoComplete="off" value={password} onChange={(e) => setPassword(e.target.value)} />
            <div className="form-text">Giriş bilgileri veritabanında şifreli kaydedilir. Yeni giriş yapıldığında eski hesap silinip yeni hesap kaydedilir (firma başına en fazla 1 e-Arşiv hesabı).</div>
          </div>
        </div>
        <BusyButton className="btn btn-primary w-100" onClick={connect}><i className="bi bi-link-45deg" aria-hidden="true" />Bağlan</BusyButton>
      </form>
    </Card>
  );
}

function EFaturaConnectForm({ status, onConnected }) {
  const [params] = useSearchParams();
  const toast = useToast();
  const [environment, setEnvironment] = useState('Test');
  const [userCode, setUserCode] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState(null);

  const connect = async () => {
    if (!userCode.trim() || !password) {
      setError({ message: 'GİB e-Fatura kullanıcı kodu ve şifre zorunludur.' });
      return;
    }
    setError(null);
    try {
      await api.post('/v3/api/efatura-portal/connect', { environment, userCode: userCode.trim(), password });
      setPassword('');
      toast("GİB e-Fatura Portal'a bağlanıldı (test).");
      await onConnected();
    } catch (err) {
      setPassword('');
      setError(err);
    }
  };

  const testUser = async (autoConnect = false) => {
    setError(null);
    try {
      const r = await api.post('/v3/api/efatura-portal/test-user');
      setEnvironment('Test');
      setUserCode(r.userCode);
      setPassword(r.password);
      if (autoConnect) {
        await api.post('/v3/api/efatura-portal/connect', { environment: 'Test', userCode: r.userCode, password: r.password });
        setPassword('');
        toast(`Test kullanıcısı (${r.userCode}) ile GİB e-Fatura Test Portal'a bağlanıldı.`);
        await onConnected();
      } else {
        toast(`e-Fatura test kullanıcısı alındı: ${r.userCode}`, 'info');
      }
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Card title="GİB e-Fatura girişi">
      <ErrorAlert error={error} />
      <form className="portal-connection-form" noValidate autoComplete="off" onSubmit={(e) => { e.preventDefault(); if (environment === 'Test') connect(); }}>
        <div className="mb-3">
          <div className="form-label">Ortam</div>
          <div className="btn-group w-100" role="group" aria-label="e-Fatura ortamı">
            <input type="radio" className="btn-check" name="ef-environment" id="ef-env-test" checked={environment === 'Test'} onChange={() => { setError(null); setEnvironment('Test'); }} />
            <label className="btn btn-outline-primary" htmlFor="ef-env-test"><i className="bi bi-flask me-1" />Test portalı</label>
            <input type="radio" className="btn-check" name="ef-environment" id="ef-env-prod" checked={environment === 'Production'} disabled={!status.productionAllowed} onChange={() => { setError(null); setEnvironment('Production'); }} />
            <label className="btn btn-outline-danger" htmlFor="ef-env-prod"><i className="bi bi-lightning-charge me-1" />Canlı (GİB)</label>
          </div>
        </div>

        {environment === 'Test' ? (
          <>
            <div className={`d-flex flex-wrap gap-2 justify-content-between align-items-center border rounded p-2 mb-3 ${params.get('test-user') === '1' ? 'portal-test-highlight' : 'bg-body-tertiary'}`}>
              <span className="small">e-Fatura test portalından hazır test hesabı</span>
              <div className="d-flex flex-wrap gap-1">
                <BusyButton className="btn btn-sm btn-outline-primary" onClick={() => testUser(false)}><i className="bi bi-person-plus me-1" />Test kullanıcısı al</BusyButton>
                <BusyButton className="btn btn-sm btn-primary" onClick={() => testUser(true)}><i className="bi bi-lightning me-1" />Al ve bağlan</BusyButton>
              </div>
            </div>
            <div className="portal-credentials">
              <div className="mb-3">
                <label className="form-label" htmlFor="ef-gib-user">GİB kullanıcı kodu</label>
                <input className="form-control" id="ef-gib-user" maxLength={50} autoComplete="off" value={userCode} onChange={(e) => setUserCode(e.target.value)} />
              </div>
              <div className="mb-3">
                <label className="form-label" htmlFor="ef-gib-pass">GİB şifresi</label>
                <input className="form-control" id="ef-gib-pass" type="password" maxLength={100} autoComplete="off" value={password} onChange={(e) => setPassword(e.target.value)} />
                <div className="form-text">Giriş bilgileri veritabanında şifreli kaydedilir. Yeni giriş yapıldığında eski hesap silinip yeni hesap kaydedilir (firma başına en fazla 1 e-Fatura hesabı).</div>
              </div>
            </div>
            <BusyButton className="btn btn-primary w-100" onClick={connect}><i className="bi bi-link-45deg" aria-hidden="true" />Bağlan</BusyButton>
          </>
        ) : (
          <div className="d-grid gap-3">
            <div className="border rounded p-3 bg-body-tertiary small">
              <div className="fw-semibold">{status.company}</div>
              <div className="font-monospace text-body-secondary">{status.identifier}</div>
              <div className="mt-2 text-body-secondary">Canlı GİB e-Fatura işlemleri Mali Mühür veya E-İmza ile doğrudan sistem içinden yürütülür.</div>
            </div>
            <Link className="btn btn-success w-100" to="/settings/certificate">
              <i className="bi bi-usb-symbol me-1" aria-hidden="true" />Sistem İçi E-İmza / Mali Mühür Bağla
            </Link>
            {!status.registered && (
              <div className="alert alert-warning small mb-0">
                Firma profilinde e-Fatura mükellefiyeti etkin değil.
              </div>
            )}
          </div>
        )}
      </form>
    </Card>
  );
}

function RecipientLookup() {
  const [taxId, setTaxId] = useState('');
  const [result, setResult] = useState(null);
  const search = async () => {
    const problem = validateTaxId(taxId);
    if (problem) {
      setResult({ error: problem });
      return;
    }
    setResult(await api.get(`/v3/api/gib-portal/recipients/${taxId}`));
  };
  return (
    <>
      <TaxIdInput id="recipient-tax-id" value={taxId} required={false} onChange={(v) => { setTaxId(v); setResult(null); }}
        append={<BusyButton className="btn btn-outline-primary" title="Ara" onClick={search}><i className="bi bi-search" /></BusyButton>} />
      {result?.error && <div className="small text-danger mt-2">{result.error}</div>}
      {result && !result.error && (result.found ? (
        <div className="border rounded p-2 mt-2 small">
          <div className="fw-semibold">{result.title || [result.firstName, result.lastName].filter(Boolean).join(' ')}</div>
          {result.taxOffice && <div className="text-body-secondary">Vergi dairesi: {result.taxOffice}</div>}
        </div>
      ) : (
        <div className="alert alert-secondary small mt-2 mb-0">GİB sicil / MERNİS kaydı bulunamadı.</div>
      ))}
    </>
  );
}

function Channels({ invoice = false }) {
  return (
    <nav className="d-flex flex-wrap gap-2 mb-4" aria-label="GİB girişleri">
      <Link className={`btn btn-sm ${invoice ? 'btn-outline-secondary' : 'btn-primary'}`} aria-current={!invoice ? 'page' : undefined} to="/gib-portal">
        <i className="bi bi-archive me-1" aria-hidden="true" />e-Arşiv girişi
      </Link>
      <Link className={`btn btn-sm ${invoice ? 'btn-primary' : 'btn-outline-secondary'}`} aria-current={invoice ? 'page' : undefined} to="/efatura-portal">
        <i className="bi bi-patch-check me-1" aria-hidden="true" />e-Fatura girişi
      </Link>
      <Link className="btn btn-sm btn-outline-success" to="/settings/certificate">
        <i className="bi bi-usb-symbol me-1" aria-hidden="true" />E-İmza / Mali Mühür
      </Link>
    </nav>
  );
}

export function EFaturaPortal() {
  const { tenant } = useSession();
  return <InvoiceLogin key={tenant?.id} />;
}

function InvoiceLogin() {
  const toast = useToast();
  const { data: status, loading, error, reload } = useLoad(() => api.get('/v3/api/efatura-portal/status'), []);
  const [switching, setSwitching] = useState(false);

  if (loading && !status) return <Spinner />;

  return (
    <>
      <PageHeader icon="patch-check" title="GİB e-Fatura Portal" subtitle="e-Fatura portal oturumunu ve test veya canlı ortam bağlantısını yönetin."
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <Link className="btn btn-primary" to="/gib-portal/documents"><i className="bi bi-search me-1" aria-hidden="true" />Belgeleri görüntüle</Link>
            <Link className="btn btn-outline-success" to="/settings/certificate"><i className="bi bi-usb-symbol me-1" aria-hidden="true" />E-İmza / Mali Mühür</Link>
          </div>
        )} />
      <Channels invoice />
      {error && <Card title="Portal durumu alınamadı"><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></Card>}
      {status && (
        <div className="portal-shell">
          <div>
            {status.connected && !switching ? (
              <Card title="Bağlantı" icon="plug" className="border-success">
                <h2 className="h5"><span className="badge text-bg-success me-2">Bağlı</span>{status.environment === 'Production' ? 'Canlı ortam' : 'Test ortamı'}</h2>
                <dl className="row small mb-3">
                  <dt className="col-5">Mükellef</dt><dd className="col-7">{status.portalTitle}</dd>
                  <dt className="col-5">VKN/TCKN</dt><dd className="col-7 mono">{status.portalTaxId}</dd>
                  <dt className="col-5">Kullanıcı kodu</dt><dd className="col-7 mono">{status.portalUserCode}</dd>
                  <dt className="col-5">Bağlayan kullanıcı</dt><dd className="col-7">{status.connectedByName || status.connectedBy || '—'}</dd>
                  <dt className="col-5">Bağlantı zamanı</dt><dd className="col-7">{fmtDate(status.connectedAt)}</dd>
                </dl>
                <div className="d-flex flex-wrap gap-2">
                  <button type="button" className="btn btn-outline-primary btn-sm" onClick={() => setSwitching(true)}>
                    <i className="bi bi-arrow-left-right me-1" />Hesabı değiştir
                  </button>
                  <BusyButton className="btn btn-outline-danger btn-sm" onClick={async () => {
                    await api.post('/v3/api/efatura-portal/disconnect');
                    toast('e-Fatura bağlantısı kapatıldı ve kayıt silindi.', 'info');
                    await reload();
                  }}><i className="bi bi-plug me-1" />Bağlantıyı kes</BusyButton>
                </div>
              </Card>
            ) : (
              <div>
                {switching && (
                  <div className="mb-2">
                    <button type="button" className="btn btn-link btn-sm p-0 text-decoration-none" onClick={() => setSwitching(false)}>
                      &larr; Mevcut bağlantıya dön
                    </button>
                  </div>
                )}
                <EFaturaConnectForm status={status} onConnected={async () => { setSwitching(false); await reload(); }} />
              </div>
            )}
          </div>
          <div>
            <Card title="Akış" icon="diagram-3" className="h-100">
              <ol className="small mb-3">
                <li>Test ortamında <strong>“Al ve bağlan”</strong> ile e-Fatura hesabınızı sisteme kaydedin (kalıcı olarak saklanır).</li>
                <li>Fatura ekranında <strong>“GİB e-Fatura’ya Gönder”</strong> ile GİB üzerinde imzasız taslak ve resmî ETTN oluşturun.</li>
                <li>Son adımda sistem içindeki <strong>“İmzala ve Gönder”</strong> ile Mali Mühür / E-İmza onayını yapıp faturayı GİB’e gönderin.</li>
                <li>Alıcı VKN/TCKN sorgulamaları ve giden/gelen belgeler tamamen sistem içinden yönetilir.</li>
              </ol>
              <div className="border rounded p-2 px-3 bg-body-tertiary small d-flex flex-wrap justify-content-between align-items-center gap-2">
                <div>
                  <div className="fw-semibold mb-1">Alıcı PK listesi</div>
                  <div className={status.directoryReady ? 'text-success' : 'text-body-secondary'}>
                    {status.directoryReady
                      ? `Doğrulanmış liste (${status.directorySource === 'GibPortalUserList' ? 'GİB Test PK' : status.directorySource || 'PK XML'}): ${(status.directoryUserCount || 0).toLocaleString('tr-TR')} mükellef · ${fmtDate(status.asOf)}`
                      : 'Yerel / test modu · doğrulanmış harici PK listesi tanımlı değil.'}
                  </div>
                </div>
                {status.connected && (
                  <BusyButton className="btn btn-sm btn-outline-primary" onClick={async () => {
                    const r = await api.post('/v3/api/efatura-portal/sync-directory');
                    toast(`GİB PK listesi güncellendi (${(r.directoryUserCount || 0).toLocaleString('tr-TR')} mükellef).`);
                    await reload();
                  }}><i className="bi bi-arrow-repeat me-1" />PK listesini GİB’den güncelle</BusyButton>
                )}
              </div>
            </Card>
          </div>
        </div>
      )}
    </>
  );
}

export function GibPortal() {
  const { tenant } = useSession();
  return <ArchiveLogin key={tenant?.id} />;
}

function ArchiveLogin() {
  const toast = useToast();
  const { data: status, loading, error, reload } = useLoad(() => api.get('/v3/api/gib-portal/status'), []);
  const [switching, setSwitching] = useState(false);

  if (loading && !status) return <Spinner />;

  return (
    <>
      <PageHeader icon="bank" title="GİB e-Arşiv Portal" subtitle="Portal oturumunu ve test veya canlı ortam bağlantısını yönetin."
        actions={<Link className="btn btn-primary" to="/gib-portal/documents"><i className="bi bi-search" aria-hidden="true" />Belgeleri görüntüle</Link>} />
      <Channels />
      {error && <Card title="Portal durumu alınamadı"><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></Card>}
      {status && <div className="portal-shell">
        <div>
          {status.connected && !switching ? (
            <Card title="Bağlantı" icon="plug" className="border-success">
              <h2 className="h5"><span className="badge text-bg-success me-2">Bağlı</span>{status.environment === 'Production' ? 'Canlı ortam' : 'Test ortamı'}</h2>
              <dl className="row small mb-3">
                <dt className="col-5">Mükellef</dt><dd className="col-7">{status.portalTitle}</dd>
                <dt className="col-5">VKN/TCKN</dt><dd className="col-7 mono">{status.portalTaxId}</dd>
                <dt className="col-5">Kullanıcı kodu</dt><dd className="col-7 mono">{status.portalUserCode}</dd>
                <dt className="col-5">Bağlayan kullanıcı</dt><dd className="col-7">{status.connectedByName || status.connectedBy || '—'}</dd>
                <dt className="col-5">Bağlantı zamanı</dt><dd className="col-7">{fmtDate(status.connectedAt)}</dd>
              </dl>
              <div className="d-flex flex-wrap gap-2">
                <button type="button" className="btn btn-outline-primary btn-sm" onClick={() => setSwitching(true)}>
                  <i className="bi bi-arrow-left-right me-1" />Hesabı değiştir
                </button>
                <BusyButton className="btn btn-outline-danger btn-sm" onClick={async () => {
                  await api.post('/v3/api/gib-portal/disconnect');
                  toast('e-Arşiv bağlantısı kapatıldı ve kayıt silindi.', 'info');
                  await reload();
                }}><i className="bi bi-plug me-1" />Bağlantıyı kes</BusyButton>
              </div>
            </Card>
          ) : (
            <div>
              {switching && (
                <div className="mb-2">
                  <button type="button" className="btn btn-link btn-sm p-0 text-decoration-none" onClick={() => setSwitching(false)}>
                    &larr; Mevcut bağlantıya dön
                  </button>
                </div>
              )}
              <ConnectForm status={status} onConnected={async () => { setSwitching(false); await reload(); }} />
            </div>
          )}
        </div>
        <div>
          <Card title="Akış" icon="diagram-3" className="h-100">
            <ol className="small mb-3">
              <li>Faturayı oluşturun, doğrulamaya gönderin ve onaylayın.</li>
              <li>Fatura ekranında <strong>“GİB e-Arşiv’e Gönder”</strong> ile GİB üzerinde imzasız taslak ve resmî ETTN oluşturun.</li>
              <li>Canlı ortamda <strong>“SMS onay kodu gönder”</strong>, ardından <strong>“GİB ile imzala”</strong> ile işlemi sistem içinden tamamlayın.</li>
              <li>Resmî GİB PDF, imzalı UBL XML ve kanıt paketi doğrudan sistemde arşivlenir.</li>
            </ol>
            {status.connected && (
              <>
                <h2 className="h6">Alıcı sorgula (GİB sicil / MERNİS)</h2>
                <RecipientLookup />
              </>
            )}
          </Card>
        </div>
      </div>}
    </>
  );
}
