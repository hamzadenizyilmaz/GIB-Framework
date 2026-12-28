import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { ettnInfo, fmtAuditAction, fmtAuditResult, fmtDate, fmtEntityType, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, StatusBadge, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const VIEWS = [
  ['all', 'archive', 'Belge Arşivi'],
  ['xml', 'filetype-xml', 'UBL-TR / XML'],
  ['pdf', 'filetype-pdf', 'PDF Belgeleri'],
  ['signed', 'patch-check', 'İmzalanmış Belgeler'],
  ['incoming', 'inbox', 'Gelen Faturalar'],
  ['import', 'upload', 'XML İçe / Dışa Aktar'],
  ['templates', 'layout-text-window-reverse', 'Şablonlar'],
  ['xslt', 'filetype-html', 'XSLT Tasarımları'],
  ['history', 'clock-history', 'İşlem Geçmişi'],
];

const documentEttn = (d) => {
  if (d.source !== 'Outgoing') return d.ettn;
  const { value, label, verified } = ettnInfo(d);
  return value ? (verified ? value : `${value} (${label})`) : label;
};

export const DocumentsHub = () => <TenantRequired><DocumentsHubView /></TenantRequired>;

function DocumentsHubView() {
  const session = useSession();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const view = params.get('view') === 'responses' ? 'incoming' : VIEWS.some(([k]) => k === params.get('view')) ? params.get('view') : 'all';
  const [q, setQ] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [detail, setDetail] = useState(null);

  const { data, loading, error, reload } = useLoad(() => {
    if (view === 'import') return Promise.resolve([]);
    if (view === 'templates') return api.get('/v3/api/catalog-ext/items/DocumentTemplate');
    if (view === 'xslt') return api.get('/v3/api/catalog-ext/items/XsltDesign');
    if (view === 'history') return api.get('/v3/api/audit/events?take=150');
    const qs = new URLSearchParams({ view });
    if (q.trim()) qs.set('q', q.trim());
    if (from) qs.set('from', from);
    if (to) qs.set('to', to);
    return api.get(`/v3/api/documents-archive?${qs}`);
  }, [view, q, from, to]);

  const exportArchive = async (format) => {
    try {
      const qs = new URLSearchParams({ view, format });
      if (q.trim()) qs.set('q', q.trim());
      if (from) qs.set('from', from);
      if (to) qs.set('to', to);
      await download(`/v3/api/documents-archive/export?${qs}`, format === 'zip' ? 'gib-belge-arsivi.zip' : `belge-arsivi.${format}`);
      toast(`${format.toUpperCase()} dışa aktarıldı.`);
    } catch (err) {
      toast.error(err);
    }
  };

  return (
    <>
      <PageHeader
        icon="folder2-open"
        title="Elektronik Belge Merkezi"
        subtitle="UBL-TR XML, PDF, XAdES imzalı arşivler, gelen faturalar ve XSLT şablonları"
        actions={session.can('InvoiceFullDocument') && (
          <div className="d-flex flex-wrap gap-2">
            <button type="button" className="btn btn-outline-success" onClick={() => exportArchive('xlsx')}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
            <button type="button" className="btn btn-outline-danger" onClick={() => exportArchive('pdf')}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
            <button type="button" className="btn btn-primary" onClick={() => exportArchive('zip')}><i className="bi bi-file-earmark-zip me-1" />Toplu XML ZIP</button>
          </div>
        )}
      />

      <ul className="nav nav-pills flex-wrap gap-1 mb-4 p-2 rounded border bg-body-tertiary">
        {VIEWS.map(([k, icon, label]) => (
          <li className="nav-item" key={k}>
            <button type="button" className={`nav-link d-flex align-items-center gap-2 ${view === k ? 'active' : ''}`}
              onClick={() => setParams({ view: k })}>
              <i className={`bi bi-${icon}`} aria-hidden="true" />
              <span>{label}</span>
            </button>
          </li>
        ))}
      </ul>

      {view === 'import' && <XmlImportPanel />}
      {(view === 'templates' || view === 'xslt') && <CatalogDesignPanel kind={view === 'templates' ? 'DocumentTemplate' : 'XsltDesign'} items={data || []} loading={loading} reload={reload} />}
      {view === 'history' && <DocHistoryPanel rows={data || []} loading={loading} />}

      {!['import', 'templates', 'xslt', 'history'].includes(view) && (
        <>
          <Card title="Arşiv Arama" className="mb-4">
            <div className="row g-3 align-items-end">
              <div className="col-md-5"><label className="form-label small" htmlFor="documents-hub-1">Belge no, ETTN, VKN veya unvan</label><input id="documents-hub-1" className="form-control" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Ara..." /></div>
              <div className="col-md-3"><label className="form-label small" htmlFor="documents-hub-2">Başlangıç</label><input id="documents-hub-2" className="form-control" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></div>
              <div className="col-md-3"><label className="form-label small" htmlFor="documents-hub-3">Bitiş</label><input id="documents-hub-3" className="form-control" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></div>
              <div className="col-md-1"><BusyButton className="btn btn-outline-primary w-100" title="Yenile" onClick={reload}><i className="bi bi-arrow-clockwise" /></BusyButton></div>
            </div>
          </Card>

          {loading && !data ? <Spinner />
            : error ? <Card title="Belgeler yüklenemedi"><ErrorAlert error={error} /></Card>
              : (
                <Card title="Belge Kayıtları" bodyClass="invoice-table-body">
                  {(data || []).length ? (
                    <div className="table-responsive">
                      <table className="table table-hover align-middle mb-0">
                        <thead><tr><th>Kaynak</th><th>Belge No / ETTN</th><th>Taraf</th><th>Tür</th><th>Durum</th><th>İmza</th><th className="num">Tutar</th><th>Tarih</th><th /></tr></thead>
                        <tbody>
                          {data.map((d) => (
                            <tr key={`${d.source}-${d.id}`}>
                              <td><span className={`badge text-bg-${d.source === 'Outgoing' ? 'primary' : 'info'}`}>{d.source === 'Outgoing' ? 'Giden' : 'Gelen'}</span></td>
                              <td>
                                <div className="font-monospace fw-semibold small">{d.documentNumber || '—'}</div>
                                <div className="font-monospace small text-body-secondary">{documentEttn(d)}</div>
                              </td>
                              <td>
                                <div className="fw-semibold">{d.partyTitle}</div>
                                <div className="small text-body-secondary font-monospace">{d.partyTaxId || '—'}</div>
                              </td>
                              <td className="small">{d.documentType}</td>
                              <td><StatusBadge status={d.status} /></td>
                              <td>{d.hasSignedXml ? <span className="badge text-bg-success"><i className="bi bi-shield-check me-1" />XAdES İmzalı</span> : <span className="badge text-bg-secondary">{d.signaturePresent === false ? 'İmza yok' : 'İmza doğrulanmadı'}</span>}</td>
                              <td className="num">{fmtMoney(d.payableAmount, d.currency)}</td>
                              <td className="small">{fmtDate(d.date)}</td>
                              <td className="text-end">
                                <div className="btn-group btn-group-sm">
                                  <button type="button" className="btn btn-outline-secondary" title="Belge Detayı" onClick={() => setDetail(d)}>
                                    <i className="bi bi-eye me-1" />Detay
                                  </button>
                                  {d.source === 'Outgoing' ? (
                                    <>
                                      <Link className="btn btn-outline-primary" to={`/invoices/${d.id}`} title="Faturaya Git"><i className="bi bi-box-arrow-up-right" /></Link>
                                      <button type="button" className="btn btn-outline-secondary" title="UBL XML İndir"
                                        onClick={() => download(`/v3/api/documents-archive/${d.id}/xml`, `${d.documentNumber || d.ettn}.xml`)}>
                                        <i className="bi bi-filetype-xml" />
                                      </button>
                                    </>
                                  ) : <Link className="btn btn-outline-info" to="/incoming">Gelen</Link>}
                                </div>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  ) : <Empty icon="folder2-open" text="Seçilen kriterlerde belge bulunamadı." />}
                </Card>
              )}
        </>
      )}
      {detail && (
        <Modal title={`Belge Detayı — ${detail.documentNumber || documentEttn(detail)}`} size="md" onClose={() => setDetail(null)}
          footer={(
            <div className="modal-footer">
              {detail.source === 'Outgoing' && (
                <>
                  <Link className="btn btn-primary" to={`/invoices/${detail.id}`} onClick={() => setDetail(null)}><i className="bi bi-box-arrow-up-right me-1" />Faturayı Aç</Link>
                  <button type="button" className="btn btn-outline-secondary" onClick={() => download(`/v3/api/documents-archive/${detail.id}/xml`, `${detail.documentNumber || detail.ettn}.xml`)}><i className="bi bi-filetype-xml me-1" />XML İndir</button>
                </>
              )}
              <button type="button" className="btn btn-outline-secondary" onClick={() => setDetail(null)}>Kapat</button>
            </div>
          )}>
          <div className="modal-body small">
            <dl className="row mb-0">
              <dt className="col-4">Kaynak</dt><dd className="col-8">{detail.source === 'Outgoing' ? 'Giden Belge' : 'Gelen Belge'}</dd>
              <dt className="col-4">Belge No</dt><dd className="col-8 font-monospace fw-semibold">{detail.documentNumber || '—'}</dd>
              <dt className="col-4">ETTN</dt><dd className="col-8 font-monospace">{documentEttn(detail)}</dd>
              <dt className="col-4">Taraf</dt><dd className="col-8 fw-semibold">{detail.partyTitle} ({detail.partyTaxId || '—'})</dd>
              <dt className="col-4">Tür</dt><dd className="col-8">{detail.documentType}</dd>
              <dt className="col-4">Durum</dt><dd className="col-8"><StatusBadge status={detail.status} /></dd>
              <dt className="col-4">XAdES İmza</dt><dd className="col-8">{detail.signaturePresent === false ? 'İmza yok' : detail.hasSignedXml ? 'İmzalı XML' : 'İmza doğrulanmadı'}</dd>
              <dt className="col-4">Tutar</dt><dd className="col-8 fw-semibold">{fmtMoney(detail.payableAmount, detail.currency)}</dd>
              <dt className="col-4">Tarih</dt><dd className="col-8">{fmtDate(detail.date)}</dd>
            </dl>
          </div>
        </Modal>
      )}
    </>
  );
}

function XmlImportPanel() {
  const toast = useToast();
  const [xmlContent, setXmlContent] = useState('');
  const [saveAsIncoming, setSaveAsIncoming] = useState(false);
  const [result, setResult] = useState(null);
  const [error, setError] = useState(null);

  const onFile = async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setXmlContent(await file.text());
  };

  const inspect = async () => {
    setError(null);
    try {
      setResult(null);
      const res = await api.post('/v3/api/documents-archive/import-xml', { xmlContent, saveAsIncoming });
      setResult(res);
      if (!res.valid) return toast.error('Desteklenmeyen belge türü veya eksik belge bilgisi.');
      toast(res.savedIncomingId ? 'Fatura gelen kutusuna kaydedildi.' : 'Belge alanları okundu. Şema ve imza kontrolü yapılmadı.');
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Card title="UBL-TR XML Önizleme ve İçe Aktarma" icon="upload"
      footer={<BusyButton className="btn btn-primary" onClick={inspect}><i className="bi bi-check2-circle me-1" />XML Çözümle</BusyButton>}>
      <ErrorAlert error={error} />
      <div className="mb-3">
        <label className="form-label" htmlFor="documents-hub-4">XML Dosyası Seçin (.xml)</label>
        <input id="documents-hub-4" className="form-control" type="file" accept=".xml,text/xml,application/xml" onChange={onFile} />
      </div>
      <div className="mb-3">
        <label className="form-label" htmlFor="documents-hub-5">Veya UBL-TR XML İçeriğini Yapıştırın</label>
        <textarea id="documents-hub-5" className="form-control font-monospace small" rows={8} value={xmlContent} onChange={(e) => setXmlContent(e.target.value)} />
      </div>
      <div className="form-check mb-3">
        <input className="form-check-input" type="checkbox" id="saveInc" checked={saveAsIncoming} onChange={(e) => setSaveAsIncoming(e.target.checked)} />
        <label className="form-check-label" htmlFor="saveInc">Geçerli bir fatura ise Gelen Faturalar kutusuna kaydet</label>
      </div>
      {result && (
        <div className="p-3 rounded border bg-body-tertiary small">
          <div className="fw-bold mb-2">Çözümleme Sonucu ({result.rootElement})</div>
          <div className="row g-2">
            <div className="col-md-4"><strong>Belge No:</strong> {result.documentId || '—'}</div>
            <div className="col-md-4"><strong>ETTN/UUID:</strong> <span className="font-monospace">{result.uuid || '—'}</span></div>
            <div className="col-md-4"><strong>Tarih:</strong> {result.issueDate || '—'}</div>
            <div className="col-md-6"><strong>Gönderici:</strong> {result.senderTitle || '—'} ({result.senderTaxId || '—'})</div>
            <div className="col-md-6"><strong>Alıcı:</strong> {result.receiverTitle || '—'} ({result.receiverTaxId || '—'})</div>
            <div className="col-md-4"><strong>Ödenecek Tutar:</strong> {result.payableAmount != null ? fmtMoney(result.payableAmount, result.currency || 'TRY') : '—'}</div>
          </div>
        </div>
      )}
    </Card>
  );
}

function CatalogDesignPanel({ kind, items, loading, reload }) {
  const toast = useToast();
  const [name, setName] = useState('');
  const [code, setCode] = useState('');
  const [content, setContent] = useState('');
  const isXslt = kind === 'XsltDesign';

  const save = async () => {
    if (!name.trim()) return;
    await api.post(`/v3/api/catalog-ext/items/${kind}`, { name, code: code || null, data: { body: content }, isActive: true });
    setName('');
    setCode('');
    setContent('');
    toast('Tasarım / şablon kaydedildi.');
    await reload();
  };

  return (
    <Card title={isXslt ? 'XSLT Fatura Tasarımları' : 'Belge Şablonları'} icon="filetype-html">
      <div className="row g-2 mb-3">
        <div className="col-md-4"><input className="form-control" placeholder="Şablon adı" value={name} onChange={(e) => setName(e.target.value)} /></div>
        <div className="col-md-3"><input className="form-control" placeholder="Belge türü (EArsiv / EFatura)" value={code} onChange={(e) => setCode(e.target.value)} /></div>
        <div className="col-md-5"><input className="form-control" placeholder={isXslt ? 'Özel XSLT XML veya açıklama' : 'Şablon açıklaması'} value={content} onChange={(e) => setContent(e.target.value)} /></div>
        <div className="col-12 text-end"><BusyButton className="btn btn-primary btn-sm" onClick={save}>Ekle / Kaydet</BusyButton></div>
      </div>
      {loading ? <Spinner /> : items.length ? (
        <ul className="list-group">
          {items.map((x) => (
            <li key={x.id} className="list-group-item d-flex justify-content-between align-items-center">
              <div><div className="fw-semibold">{x.name} <span className="badge text-bg-light border">{x.code || 'Genel'}</span></div><div className="small text-body-secondary">{x.data?.body || ''}</div></div>
              <BusyButton className="btn btn-sm btn-outline-danger" onClick={async () => { await api.del(`/v3/api/catalog-ext/items/${x.id}`); await reload(); }}>Sil</BusyButton>
            </li>
          ))}
        </ul>
      ) : <Empty icon="layout-text-window-reverse" text="Henüz özel şablon eklenmemiş." />}
    </Card>
  );
}

function DocHistoryPanel({ rows, loading }) {
  if (loading) return <Spinner />;
  const docEvents = (rows || []).filter((e) => /INVOICE|DOCUMENT|XML|SIGN|ARCHIVE|UBL|GIB/i.test(`${e.action} ${e.entityType}`));
  return (
    <Card title="Elektronik Belge İşlem Geçmişi" icon="clock-history" bodyClass="invoice-table-body">
      {docEvents.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead><tr><th>Zaman</th><th>Kullanıcı</th><th>İşlem</th><th>Varlık</th><th>Sonuç</th></tr></thead>
            <tbody>
              {docEvents.slice(0, 150).map((e) => {
                const res = fmtAuditResult(e.result);
                return (
                <tr key={e.sequence ?? e.id}>
                  <td className="small">{fmtDate(e.timestampUtc ?? e.createdAt)}</td>
                  <td className="font-monospace small">{e.userId ?? e.actor ?? 'Sistem'}</td>
                  <td className="small">{fmtAuditAction(e.action)}</td>
                  <td className="small">{fmtEntityType(e.entityType)} {e.entityId ? `| ${e.entityId}` : ''}</td>
                  <td><span className={`badge text-bg-${res.tone}`}>{res.label}</span></td>
                </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : <Empty icon="clock-history" text="Henüz belge işlem geçmişi kaydedilmedi." />}
    </Card>
  );
}
