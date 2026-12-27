import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router';
import { useSession } from '../session.jsx';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney, todayIso } from '../format.js';
import { HtmlPreview } from '../components/HtmlPreview.jsx';
import { BusyButton, Card, Empty, ErrorAlert, PageHeader, Spinner, useDialogs, useLoad, useToast } from '../components/ui.jsx';

const STATUS = {
  Received: ['Alındı', 'secondary'], Validated: ['Doğrulandı', 'success'], Rejected: ['Doğrulanamadı', 'danger'],
  Accepted: ['Kabul edildi', 'primary'], Declined: ['Reddedildi', 'dark'],
};

const yearStart = () => {
  const d = new Date(`${todayIso()}T12:00:00+03:00`);
  d.setUTCDate(d.getUTCDate() - 364);
  return d.toISOString().slice(0, 10);
};

export function Incoming() {
  const session = useSession();
  const portalLab = Boolean(session.permissions.portalEnabled);
  const toast = useToast();
  const dialogs = useDialogs();
  const fileRef = useRef(null);
  const [result, setResult] = useState(null);
  const { data: rows, loading, error, reload } = useLoad(() => api.get('/v3/api/incoming-invoices?take=200'), []);
  const { data: efStatus } = useLoad(async () => portalLab ? api.get('/v3/api/efatura-portal/status').catch(() => ({ connected: false })) : { connected: false }, [portalLab]);
  const [portalRange, setPortalRange] = useState({ from: yearStart(), to: todayIso() });
  const [portalDocs, setPortalDocs] = useState(null);
  const [portalLoading, setPortalLoading] = useState(false);
  const [portalError, setPortalError] = useState(null);

  const loadPortalIncoming = async (activeRange = portalRange) => {
    setPortalError(null);
    setPortalLoading(true);
    try {
      const list = await api.get(`/v3/api/efatura-portal/documents/incoming?from=${activeRange.from}&to=${activeRange.to}`);
      setPortalDocs(list || []);
    } catch (err) {
      setPortalError(err);
    } finally {
      setPortalLoading(false);
    }
  };

  useEffect(() => {
    if (efStatus?.connected) loadPortalIncoming();
  }, [efStatus?.connected]);

  const viewPortalDoc = async (doc) => {
    const type = encodeURIComponent(doc.profileId || 'TEMELFATURA');
    const pdfUrl = `/v3/api/efatura-portal/documents/${doc.uuid}/pdf?incoming=true&type=${type}`;
    const htmlUrl = `/v3/api/efatura-portal/documents/${doc.uuid}/html?incoming=true&type=${type}`;
    try {
      const { blob } = await api.blob(`${pdfUrl}&_t=${Date.now()}`);
      const objUrl = URL.createObjectURL(blob);
      try {
        await dialogs.show(`GİB Gelen e-Fatura · ${doc.documentNumber || doc.uuid}`, (
          <div>
            <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2">
              <span className="badge text-bg-success"><i className="bi bi-patch-check me-1" />GİB Resmî Belgesi · {doc.documentNumber || doc.uuid}</span>
              <button type="button" className="btn btn-sm btn-primary" onClick={() => download(pdfUrl, `${doc.documentNumber || doc.uuid}.pdf`)}>
                <i className="bi bi-filetype-pdf me-1" />PDF İndir
              </button>
            </div>
            <iframe title="GİB Gelen e-Fatura PDF" src={objUrl} style={{ width: '100%', height: '72vh', border: 0 }} />
          </div>
        ), 'xl');
      } finally {
        URL.revokeObjectURL(objUrl);
      }
    } catch {
      const html = await api.text(htmlUrl);
      await dialogs.show(`GİB e-Fatura · ${doc.documentNumber || doc.uuid}`, <HtmlPreview className="preview-frame" title="Gelen e-Fatura" html={html} />, 'xl');
    }
  };

  const upload = async () => {
    const file = fileRef.current.files[0];
    if (!file) {
      setResult({ error: { message: 'Bir XML dosyası seçin.' } });
      return;
    }
    try {
      const r = await api.postRaw('/v3/api/incoming-invoices', await file.arrayBuffer(), 'application/xml');
      setResult({ invoice: r });
      fileRef.current.value = '';
      await reload();
    } catch (error) {
      setResult({ error });
    }
  };

  return (
    <>
      <PageHeader icon="inbox" title="Gelen faturalar" subtitle="GİB e-Fatura gelen belgelerini sistem içinden görüntüleyin, PDF/HTML indirin veya UBL-TR XML doğrulayın."
        actions={session.can('GibPortal') && <Link className="btn btn-outline-primary btn-sm" to="/gib-portal/documents"><i className="bi bi-files me-1" />GİB Portal Belgeleri</Link>} />

      {portalLab && <Card
        title="GİB e-Fatura Portal — Gelen e-Faturalar"
        icon="patch-check"
        className="mb-4"
        actions={efStatus?.connected
          ? <BusyButton className="btn btn-sm btn-primary" onClick={() => loadPortalIncoming()}><i className="bi bi-arrow-repeat me-1" />GİB’den yenile</BusyButton>
          : <Link className="btn btn-sm btn-primary" to="/efatura-portal"><i className="bi bi-plug me-1" />e-Fatura Portal’a bağlan</Link>}
      >
        {!efStatus?.connected ? (
          <div className="small text-body-secondary">
            GİB e-Fatura Portal’daki gelen faturaları doğrudan listelemek için önce <Link to="/efatura-portal">e-Fatura Portal’a bağlanın</Link>.
          </div>
        ) : (
          <>
            <div className="row g-2 align-items-end mb-3">
              <div className="col-6 col-md-3">
                <label className="form-label small" htmlFor="inc-from">Başlangıç</label>
                <input className="form-control form-control-sm" id="inc-from" type="date" value={portalRange.from} max={portalRange.to}
                  onChange={(e) => setPortalRange((r) => ({ ...r, from: e.target.value }))} />
              </div>
              <div className="col-6 col-md-3">
                <label className="form-label small" htmlFor="inc-to">Bitiş</label>
                <input className="form-control form-control-sm" id="inc-to" type="date" value={portalRange.to} max={todayIso()}
                  onChange={(e) => setPortalRange((r) => ({ ...r, to: e.target.value }))} />
              </div>
              <div className="col-md-3 d-grid">
                <BusyButton className="btn btn-sm btn-outline-primary" onClick={() => loadPortalIncoming()}>
                  <i className="bi bi-search me-1" />Gelen e-Faturaları getir
                </BusyButton>
              </div>
              <div className="col-md-3 small text-body-secondary text-md-end">
                {efStatus.portalTitle} ({efStatus.portalTaxId})
              </div>
            </div>
            {portalError && <ErrorAlert error={portalError} />}
            {portalLoading && portalDocs === null ? <Spinner /> : portalDocs?.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead><tr><th className="text-nowrap">Belge no</th><th className="text-nowrap">Tarih</th><th>Gönderen</th><th className="text-nowrap">ETTN</th><th>Durum</th><th className="text-end text-nowrap">İşlem</th></tr></thead>
                  <tbody>
                    {portalDocs.map((d) => (
                      <tr key={d.uuid}>
                        <td className="text-nowrap">
                          <div className="font-monospace fw-semibold">{d.documentNumber || '—'}</div>
                          <div className="small text-body-secondary">{[d.profileId, d.invoiceType].filter(Boolean).join(' · ')}</div>
                        </td>
                        <td className="text-nowrap">{d.documentDate || '—'}</td>
                        <td>
                          <div className="text-truncate fw-medium" style={{ maxWidth: '15rem' }} title={d.counterpartyTitle}>{d.counterpartyTitle || '—'}</div>
                          <div className="small font-monospace text-body-secondary text-nowrap">{d.counterpartyTaxId}</div>
                        </td>
                        <td className="text-nowrap">
                          <span className="d-inline-flex align-items-center gap-1">
                            <code className="small text-body" title={d.uuid}>{d.uuid?.length > 16 ? `${d.uuid.slice(0, 8)}…${d.uuid.slice(-6)}` : d.uuid}</code>
                            <button type="button" className="btn btn-link btn-sm p-0 text-body-secondary" title="ETTN kopyala" aria-label="ETTN kopyala" onClick={async () => {
                              try { await navigator.clipboard.writeText(d.uuid); toast('ETTN panoya kopyalandı.'); } catch { toast(`ETTN: ${d.uuid}`, 'info'); }
                            }}><i className="bi bi-clipboard" aria-hidden="true" /></button>
                          </span>
                        </td>
                        <td><span className="badge text-bg-primary text-start lh-sm" style={{ maxWidth: '14rem', whiteSpace: 'normal', borderRadius: '.65rem' }}>{d.status || 'Alındı'}</span></td>
                        <td className="text-end text-nowrap">
                          <div className="btn-group btn-group-sm flex-nowrap">
                            <BusyButton className="btn btn-outline-primary px-2" onClick={() => viewPortalDoc(d)}><i className="bi bi-eye me-1" />Görüntüle</BusyButton>
                            <BusyButton className="btn btn-outline-secondary px-2" title="GİB Resmî PDF indir" onClick={() => download(`/v3/api/efatura-portal/documents/${d.uuid}/pdf?incoming=true&type=${encodeURIComponent(d.profileId || 'TEMELFATURA')}`, `${d.documentNumber || d.uuid}.pdf`)}>PDF</BusyButton>
                            <BusyButton className="btn btn-outline-secondary px-2" title="GİB HTML indir" onClick={() => download(`/v3/api/efatura-portal/documents/${d.uuid}/html?incoming=true&type=${encodeURIComponent(d.profileId || 'TEMELFATURA')}`, `${d.documentNumber || d.uuid}.html`)}>HTML</BusyButton>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="inbox">Seçili tarih aralığında GİB e-Fatura Portal’da gelen fatura bulunamadı.</Empty>}
          </>
        )}
      </Card>}

      <Card title="UBL-TR XML yükle ve doğrula" icon="upload" className="mb-4">
        <div className="row g-2 align-items-end">
          <div className="col-md-8">
            <label className="form-label" htmlFor="file">UBL-TR fatura XML dosyası</label>
            <input ref={fileRef} className="form-control" type="file" id="file" accept=".xml,application/xml,text/xml" />
          </div>
          <div className="col-md-4 d-grid">
            <BusyButton className="btn btn-primary" onClick={upload}><i className="bi bi-upload me-1" />Yükle ve doğrula</BusyButton>
          </div>
        </div>
        {result?.error && <div className="mt-3"><ErrorAlert error={result.error} /></div>}
        {result?.invoice && (result.invoice.status === 'Validated'
          ? <div className="alert alert-success mt-3 mb-0"><i className="bi bi-check-circle me-1" />{result.invoice.documentNumber} doğrulandı (imza geçerli).</div>
          : (
            <div className="alert alert-warning mt-3 mb-0">
              <div className="fw-semibold">{result.invoice.documentNumber}: doğrulanamadı</div>
              <ul className="mb-0 small">{result.invoice.issues.map((x) => <li key={x}>{x}</li>)}</ul>
            </div>
          ))}
      </Card>

      <Card title="Gelen kutusu" icon="inbox" bodyClass="invoice-table-body">
        <p className="small text-body-secondary px-3 pt-2 mb-2">Kabul/ret yalnız TICARIFATURA senaryosunda verilir ve bu uygulamaya kaydedilir; GİB’e veya gönderene iletilmez.</p>
        {loading ? <div className="px-3"><Spinner /></div> : error ? <><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></> : rows?.length ? (
          <div className="table-responsive">
            <table className="table align-middle mb-0">
              <thead><tr><th>Belge no</th><th>Tarih</th><th>Satıcı</th><th className="num">Tutar</th><th>İmza</th><th>Durum</th><th /></tr></thead>
              <tbody>
                {rows.map((r) => {
                  const [label, color] = STATUS[r.status] || [r.status, 'secondary'];
                  return (
                    <tr key={r.id}>
                      <td className="mono">{r.documentNumber}<div className="small text-body-secondary">{r.profile}</div></td>
                      <td>{fmtDate(r.issueDate)}</td>
                      <td>{r.supplierTitle}<div className="small mono">{r.supplierTaxId}</div></td>
                      <td className="num">{fmtMoney(r.payableAmount, r.currency)}</td>
                      <td>{r.signatureValid ? <span className="badge text-bg-success"><i className="bi bi-patch-check" /> Geçerli</span> : <span className="badge text-bg-danger">Geçersiz</span>}</td>
                      <td>
                        <span className={`badge text-bg-${color}`}>{label}</span>
                        {r.issues.length > 0 && (
                          <details className="small mt-1"><summary>{r.issues.length} sorun</summary><ul className="mb-0">{r.issues.map((x) => <li key={x}>{x}</li>)}</ul></details>
                        )}
                      </td>
                      <td className="text-end">
                        {r.status === 'Validated' && r.profile === 'TICARIFATURA' && (
                          <div className="btn-group btn-group-sm">
                            {[[true, 'Kabul', 'success'], [false, 'Ret', 'danger']].map(([accept, text, variant]) => (
                              <BusyButton key={text} className={`btn btn-outline-${variant}`} onClick={async () => {
                                await api.post(`/v3/api/incoming-invoices/${r.id}/decision`, { accept });
                                toast('Karar bu uygulamaya kaydedildi. Resmî ticari yanıtı resmî kanaldan ayrıca verin.');
                                await reload();
                              }}>{text}</BusyButton>
                            ))}
                          </div>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        ) : <Empty icon="inbox">Gelen fatura yok.</Empty>}
      </Card>
    </>
  );
}
