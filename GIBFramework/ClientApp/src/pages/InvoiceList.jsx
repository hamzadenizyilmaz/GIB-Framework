import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { ettnInfo, fmtDate, fmtMoney, STATUS } from '../format.js';
import { useSession } from '../session.jsx';
import { Card, DocTypeBadge, Empty, ErrorAlert, PageHeader, Spinner, StatusBadge, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const PAGE_SIZES = [25, 50, 100, 250, 500];
const EMPTY = { q: '', status: '', outgoingOnly: false, documentType: '', typeCode: '', from: '', to: '' };
const TYPE_CODES = {
  SATIS: 'Satış',
  IADE: 'İade',
  TEVKIFAT: 'Tevkifat',
  ISTISNA: 'İstisna',
  OZELMATRAH: 'Özel Matrah',
  IHRACKAYITLI: 'İhraç Kayıtlı',
};

export function InvoiceList() {
  const [params] = useSearchParams();
  const q = params.get('q')?.slice(0, 100) || '';
  const rawStatus = params.get('status') || '';
  const outgoingOnly = params.get('outgoingOnly') === 'true' || rawStatus === 'Transmitted';
  const status = rawStatus === 'Transmitted' ? '' : rawStatus;
  const documentType = params.get('documentType') || '';
  const typeCode = params.get('typeCode') || '';
  return (
    <TenantRequired>
      <InvoiceResults
        key={`${q}|${status}|${outgoingOnly}|${documentType}|${typeCode}`}
        initialQuery={q}
        initialStatus={status}
        initialOutgoingOnly={outgoingOnly}
        initialType={documentType}
        initialTypeCode={typeCode}
      />
    </TenantRequired>
  );
}

function InvoiceResults({ initialQuery, initialStatus, initialOutgoingOnly, initialType, initialTypeCode }) {
  const session = useSession();
  const toast = useToast();
  const [draft, setDraft] = useState({ ...EMPTY, q: initialQuery, status: initialStatus, outgoingOnly: initialOutgoingOnly, documentType: initialType, typeCode: initialTypeCode });
  const [filters, setFilters] = useState({ ...EMPTY, q: initialQuery, status: initialStatus, outgoingOnly: initialOutgoingOnly, documentType: initialType, typeCode: initialTypeCode, skip: 0, take: 50 });

  const buildQuery = (f, includePaging) => {
    const q = new URLSearchParams();
    if (includePaging) {
      q.set('take', String(f.take));
      q.set('skip', String(f.skip));
    }
    ['q', 'status', 'documentType', 'typeCode', 'from', 'to'].forEach((k) => f[k] && q.set(k, f[k]));
    if (f.outgoingOnly) q.set('outgoingOnly', 'true');
    return q;
  };

  const { data, loading, error } = useLoad(() => api.get(`/v3/api/invoices/page?${buildQuery(filters, true)}`), [filters]);

  const exportList = async (format) => {
    try {
      const q = buildQuery(filters, false);
      q.set('format', format);
      await download(`/v3/api/invoices/export?${q}`, `faturalar.${format}`);
      toast(`Fatura listesi ${format.toUpperCase()} olarak indirildi.`);
    } catch (err) {
      toast.error(err);
    }
  };

  const set = (name) => (e) => setDraft((d) => ({ ...d, [name]: e.target.value, ...(name === 'status' && e.target.value ? { outgoingOnly: false } : {}) }));
  const rows = data?.items || [];
  const total = data?.total || 0;
  const pageSum = rows
    .filter((i) => i.currency === 'TRY' && !['Cancelled', 'Rejected', 'Objected'].includes(i.status))
    .reduce((s, i) => s + (i.typeCode === 'IADE' ? -Number(i.payableAmount || 0) : Number(i.payableAmount || 0)), 0);
  const page = Math.floor(filters.skip / filters.take) + 1;
  const pages = Math.max(1, Math.ceil(total / filters.take));

  return (
    <>
      <PageHeader
        icon="receipt"
        title={filters.outgoingOnly ? 'Giden Faturalar' : filters.typeCode ? `${TYPE_CODES[filters.typeCode] || filters.typeCode} Faturaları` : 'Faturalar'}
        subtitle={`${new Intl.NumberFormat('tr-TR').format(total)} fatura · Belge sorgulama`}
        actions={(
          <div className="d-flex flex-wrap gap-2">
            {session.can('ReportExport') && (
              <>
                <button type="button" className="btn btn-outline-success" onClick={() => exportList('xlsx')}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
                <button type="button" className="btn btn-outline-danger" onClick={() => exportList('pdf')}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
              </>
            )}
            {session.can('InvoiceCreate') && <Link className="btn btn-primary" to="/invoices/new"><i className="bi bi-plus-lg me-1" />Yeni fatura</Link>}
          </div>
        )}
      />

      <Card className="mb-4" title="Arama ve filtreler">
        <form className="invoice-filters" onSubmit={(e) => { e.preventDefault(); setFilters((f) => ({ ...f, ...draft, q: draft.q.trim(), skip: 0 })); }}>
          <div>
            <label className="form-label small" htmlFor="f-q">Ara</label>
            <input className="form-control" id="f-q" placeholder="Belge no, taslak no, alıcı, VKN/TCKN" maxLength={100} value={draft.q} onChange={set('q')} />
          </div>
          <div>
            <label className="form-label small" htmlFor="f-status">Durum</label>
            <select className="form-select" id="f-status" value={draft.outgoingOnly ? '__OUTGOING__' : draft.status}
              onChange={(e) => {
                const v = e.target.value;
                if (v === '__OUTGOING__') setDraft((d) => ({ ...d, status: '', outgoingOnly: true }));
                else setDraft((d) => ({ ...d, status: v, outgoingOnly: false }));
              }}>
              <option value="">Tümü</option>
              <option value="__OUTGOING__">Giden (Gönderildi / Teslim / Kabul)</option>
              {Object.entries(STATUS).map(([k, [label]]) => <option key={k} value={k}>{label}</option>)}
            </select>
          </div>
          <div>
            <label className="form-label small" htmlFor="f-type">Belge Türü</label>
            <select className="form-select" id="f-type" value={draft.documentType} onChange={set('documentType')}>
              <option value="">Tümü</option>
              <option value="EArsiv">e-Arşiv</option>
              <option value="EFatura">e-Fatura</option>
            </select>
          </div>
          <div>
            <label className="form-label small" htmlFor="f-typecode">Fatura Tipi</label>
            <select className="form-select" id="f-typecode" value={draft.typeCode} onChange={set('typeCode')}>
              <option value="">Tümü</option>
              {Object.entries(TYPE_CODES).map(([k, label]) => <option key={k} value={k}>{label}</option>)}
            </select>
          </div>
          <div><label className="form-label small" htmlFor="f-from">Başlangıç</label><input className="form-control" type="date" id="f-from" value={draft.from} onChange={set('from')} /></div>
          <div><label className="form-label small" htmlFor="f-to">Bitiş</label><input className="form-control" type="date" id="f-to" value={draft.to} onChange={set('to')} /></div>
          <button className="btn btn-primary" type="submit"><i className="bi bi-sliders" aria-hidden="true" />Filtrele</button>
        </form>
      </Card>

      <Card title="Belge kayıtları" bodyClass="invoice-table-body" footer={(
        <div className="d-flex flex-wrap justify-content-between align-items-center gap-2">
          <div className="d-flex flex-wrap align-items-center gap-2 small text-body-secondary">
            <span>Sayfa başına</span>
            <select className="form-select form-select-sm" style={{ width: 'auto' }} aria-label="Sayfa başına" value={filters.take}
              onChange={(e) => setFilters((f) => ({ ...f, take: Number(e.target.value), skip: 0 }))}>
              {PAGE_SIZES.map((v) => <option key={v} value={v}>{v}</option>)}
            </select>
            <span>{total ? `${filters.skip + 1}–${filters.skip + rows.length} / ${total}` : ''}</span>
            {rows.length > 0 && <span className="ms-2">Sayfa net toplamı (TL): <strong>{fmtMoney(pageSum)}</strong></span>}
          </div>
          {pages > 1 && (
            <div className="btn-group">
              <button className="btn btn-sm btn-outline-secondary" disabled={page === 1} onClick={() => setFilters((f) => ({ ...f, skip: Math.max(0, f.skip - f.take) }))}><i className="bi bi-chevron-left" /> Önceki</button>
              <span className="btn btn-sm btn-outline-secondary disabled">{page} / {pages}</span>
              <button className="btn btn-sm btn-outline-secondary" disabled={page >= pages} onClick={() => setFilters((f) => ({ ...f, skip: f.skip + f.take }))}>Sonraki <i className="bi bi-chevron-right" /></button>
            </div>
          )}
        </div>
      )}>
        {loading ? <div className="px-3"><Spinner /></div>
          : error ? <div className="card-body"><ErrorAlert error={error} /></div>
            : rows.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0 invoice-results">
                  <thead><tr><th>Belge no</th><th>Tarih</th><th>Tür / Tip</th><th>Alıcı</th><th className="num">Ödenecek</th><th>Durum</th><th>Oluşturan</th><th>Güncelleme</th><th /></tr></thead>
                  <tbody>
                    {rows.map((i) => (
                      <tr key={i.id}>
                        <td className="mono" data-label="Belge no">
                          <Link to={`/invoices/${i.id}`}>{i.documentNumber || i.draftNumber || 'Faturayı aç'}</Link>
                          {i.issuanceChannel === 'GibPortal' && <i className="bi bi-bank ms-1 text-warning" title="GİB Portal" />}
                        </td>
                        <td data-label="Tarih">{fmtDate(i.issueDate)}</td>
                        <td data-label="Tür">
                          <DocTypeBadge type={i.documentType} />
                          {i.typeCode && i.typeCode !== 'SATIS' && (
                            <span className={`badge ms-1 text-bg-${i.typeCode === 'IADE' ? 'warning' : 'light border'}`}>
                              {TYPE_CODES[i.typeCode] || i.typeCode}
                            </span>
                          )}
                        </td>
                        <td data-label="Alıcı">
                          <div className="invoice-result-customer">{i.customerTitle || '—'}</div>
                          <div className="small text-body-secondary font-monospace">{i.customerTaxId}</div>
                        </td>
                        <td className="num" data-label="Ödenecek">{fmtMoney(i.payableAmount, i.currency)}</td>
                        <td data-label="Durum">
                          <StatusBadge status={i.status} />
                          {ettnInfo(i).known && !ettnInfo(i).verified && <div className="small text-body-secondary">{ettnInfo(i).label}</div>}
                        </td>
                        <td className="small" data-label="Oluşturan">{i.createdBy}</td>
                        <td className="small text-body-secondary" data-label="Güncelleme">{fmtDate(i.updatedAt)}</td>
                        <td className="text-end">
                          <div className="btn-group btn-group-sm">
                            {i.status === 'Draft' && session.can('InvoiceCreate') && (
                              <Link className="btn btn-outline-secondary" to={`/invoices/${i.id}/edit`} title="Taslağı düzenle"><i className="bi bi-pencil" /></Link>
                            )}
                            <Link className="btn btn-outline-primary" to={`/invoices/${i.id}`}><i className="bi bi-eye me-1" />Detay</Link>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="search">Kriterlere uyan fatura yok.</Empty>}
      </Card>
    </>
  );
}
