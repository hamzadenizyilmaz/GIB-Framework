import { useState } from 'react';
import { Link } from 'react-router';
import { api } from '../../api.js';
import { signInvoices } from '../../esignBridge.js';
import { fmtDate, fmtMoney } from '../../format.js';
import { BusyButton, Card, DocTypeBadge, Empty, ErrorAlert, Spinner, useDialogs, useLoad, useToast } from '../../components/ui.jsx';

const PAGE_SIZE = 25;
const CHANNELS = { WebESign: 'Web oturumu', WebLocalBridgeESign: 'Masaüstü köprüsü', ServerKey: 'Sunucu / HSM', GibPortal: 'GİB Portal' };
const STATES = { Waiting: ['Bekliyor', 'secondary'], Signing: ['İmzalanıyor', 'info'], Failed: ['Başarısız', 'danger'], Signed: ['İmzalandı', 'success'], Cancelled: ['Kuyruktan çıktı', 'secondary'] };

function StateBadge({ status }) {
  const [label, tone] = STATES[status] || [status, 'secondary'];
  return <span className={`badge text-bg-${tone}`}>{label}</span>;
}

function Pager({ data, page, setPage }) {
  const pages = Math.max(1, Math.ceil((data?.total || 0) / PAGE_SIZE));
  if (pages < 2) return null;
  return (
    <div className="d-flex justify-content-end align-items-center gap-2 mt-3">
      <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>Önceki</button>
      <span className="small text-body-secondary">{page} / {pages}</span>
      <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>Sonraki</button>
    </div>
  );
}

const DocumentCell = ({ job }) => <td className="mono small"><Link to={`/invoices/${job.invoiceId}`}>{job.documentNumber || job.draftNumber}</Link></td>;

export function QueueCard({ connected, method }) {
  const toast = useToast();
  const dialogs = useDialogs();
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState(new Set());
  const [progress, setProgress] = useState(null);
  const [failures, setFailures] = useState([]);
  const { data, loading, error, reload } = useLoad(() => api.get(`/v3/api/esign/queue?view=open&page=${page}&pageSize=${PAGE_SIZE}`), [page]);
  const items = data?.items || [];
  const chosen = items.filter((j) => selected.has(j.invoiceId));
  const toggle = (id) => setSelected((s) => {
    const next = new Set(s);
    if (!next.delete(id)) next.add(id);
    return next;
  });

  const sign = async (jobs) => {
    if (jobs.length > 1 && !await dialogs.confirm('Toplu imzala', `${jobs.length} fatura imzalanıp gönderim kuyruğuna alınacak. Devam edilsin mi?`, 'İmzala')) return;
    setFailures([]);
    setProgress([0, jobs.length]);
    try {
      const results = await signInvoices(jobs.map((j) => ({ id: j.invoiceId, label: j.customerTitle })), (done, total) => setProgress([done, total]));
      const failed = results.filter((r) => !r.signed);
      const signed = results.length - failed.length;
      setFailures(failed.map((f) => ({ ...f, name: jobs.find((j) => j.invoiceId === f.invoiceId)?.draftNumber })));
      if (signed) toast(`${signed} fatura imzalandı ve gönderim kuyruğuna alındı.`);
      if (results.length < jobs.length) toast(`${jobs.length - results.length} fatura işlenmeden kuyrukta kaldı.`, 'warning');
    } finally {
      setProgress(null);
      setSelected(new Set());
      await reload();
    }
  };
  const retry = async () => {
    const { count } = await api.post('/v3/api/esign/queue/retry', { jobIds: [] });
    toast(`${count} kayıt yeniden kuyruğa alındı.`);
    await reload();
  };

  const server = method === 'Server';
  return (
    <Card title="Bekleyen imzalar" icon="pen" actions={(
      <div className="d-flex flex-wrap gap-2">
        {server && <BusyButton className="btn btn-sm btn-outline-primary" onClick={retry}>Sunucuda yeniden dene</BusyButton>}
        <BusyButton className="btn btn-sm btn-primary" disabled={!connected || !chosen.length || Boolean(progress)} onClick={() => sign(chosen)}>
          <i className="bi bi-patch-check me-1" />Seçilenleri imzala{chosen.length ? ` (${chosen.length})` : ''}</BusyButton>
        <BusyButton className="btn btn-sm btn-outline-secondary" onClick={reload}><i className="bi bi-arrow-clockwise me-1" />Yenile</BusyButton>
      </div>
    )}>
      {!connected && !server && <div className="alert alert-warning small">İmzalamak için önce Genel bakış veya Cihazlar bölümünden mali mühür ya da e-imzanızı bağlayın. Faturalar bu sırada kuyrukta bekler.</div>}
      {server && <div className="alert alert-info small">Bu firma sunucu imzası kullanıyor. Faturalar sırayla kendiliğinden imzalanır; burada kalanların nedeni Durum sütunundadır.</div>}
      {progress && <div className="progress mb-3" role="progressbar" aria-label="Toplu imza" aria-valuenow={progress[0]} aria-valuemin={0} aria-valuemax={progress[1]}><div className="progress-bar" style={{ width: `${(progress[0] / progress[1]) * 100}%` }}>{progress[0]} / {progress[1]}</div></div>}
      {failures.length > 0 && <div className="alert alert-danger small" role="alert"><strong>{failures.length} fatura imzalanamadı.</strong><ul className="mb-0">{failures.map((f) => <li key={f.invoiceId}>{f.name}: {f.message}</li>)}</ul></div>}
      <ErrorAlert error={error} />
      {loading ? <Spinner /> : items.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead className="table-light"><tr>
              <th><input className="form-check-input" type="checkbox" aria-label="Sayfadaki tüm faturaları seç" checked={chosen.length === items.length} onChange={(e) => setSelected(e.target.checked ? new Set(items.map((j) => j.invoiceId)) : new Set())} /></th>
              <th>Belge</th><th>Tür</th><th>Alıcı</th><th>Tarih</th><th className="text-end">Tutar</th><th>Durum</th></tr></thead>
            <tbody>{items.map((j) => (
              <tr key={j.id}>
                <td><input className="form-check-input" type="checkbox" aria-label={`${j.draftNumber} seç`} checked={selected.has(j.invoiceId)} onChange={() => toggle(j.invoiceId)} /></td>
                <DocumentCell job={j} />
                <td><DocTypeBadge type={j.documentType} /></td>
                <td>{j.customerTitle}</td>
                <td className="small">{fmtDate(j.issueDate)}</td>
                <td className="text-end fw-semibold">{fmtMoney(j.payableAmount, j.currency)}</td>
                <td className="small"><StateBadge status={j.status} />{j.error && <div className="text-danger mt-1">{j.error}</div>}{j.nextAttemptAt && <div className="text-body-secondary">Sonraki deneme: {fmtDate(j.nextAttemptAt)}</div>}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      ) : !error && <Empty icon="check2-circle">İmza bekleyen fatura yok.</Empty>}
      <Pager data={data} page={page} setPage={(p) => { setSelected(new Set()); setPage(p); }} />
    </Card>
  );
}

export function HistoryCard() {
  const [view, setView] = useState('history');
  const [page, setPage] = useState(1);
  const { data, loading, error } = useLoad(() => api.get(`/v3/api/esign/queue?view=${view}&page=${page}&pageSize=${PAGE_SIZE}`), [view, page]);
  const choose = (next) => { setPage(1); setView(next); };
  const items = data?.items || [];
  return (
    <Card title={view === 'history' ? 'İmzalama geçmişi' : 'Hata kayıtları'} icon="clock-history" actions={(
      <div className="btn-group btn-group-sm" role="group" aria-label="Kayıt türü">
        {[['history', 'Geçmiş'], ['errors', 'Hatalar']].map(([key, label]) => <button key={key} type="button" className={`btn btn-outline-primary ${view === key ? 'active' : ''}`} aria-pressed={view === key} onClick={() => choose(key)}>{label}</button>)}
      </div>
    )}>
      <ErrorAlert error={error} />
      {loading ? <Spinner /> : items.length ? (
        <div className="table-responsive">
          <table className="table align-middle mb-0">
            <thead className="table-light"><tr><th>Belge</th><th>Alıcı</th><th>Durum</th>{view === 'history' ? <><th>Yöntem</th><th>İmzalayan</th></> : <><th>Hata</th><th>Deneme</th></>}<th>Zaman</th></tr></thead>
            <tbody>{items.map((j) => (
              <tr key={j.id}>
                <DocumentCell job={j} />
                <td>{j.customerTitle}</td>
                <td><StateBadge status={j.status} /></td>
                {view === 'history'
                  ? <><td className="small">{CHANNELS[j.channel] || '—'}</td><td className="small"><div>{j.signedBy === 'system' ? 'Otomatik' : j.signedBy || '—'}</div><div className="text-body-secondary text-truncate" style={{ maxWidth: '18rem' }} title={j.signerSubject || ''}>{j.signerSubject}</div></td></>
                  : <><td className="small"><div>{j.error}</div><div className="mono text-body-secondary">{j.errorCode}</div></td><td className="small">{j.attempts}</td></>}
                <td className="small">{fmtDate(j.completedAt || j.updatedAt)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      ) : !error && <Empty icon="clock-history">{view === 'history' ? 'Henüz imzalanmış fatura yok.' : 'Kayıtlı imza hatası yok.'}</Empty>}
      <Pager data={data} page={page} setPage={setPage} />
    </Card>
  );
}
