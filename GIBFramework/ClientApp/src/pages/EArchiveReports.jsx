import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, PageHeader, Spinner, useDialogs, useLoad, useToast } from '../components/ui.jsx';

export const REPORT_STATUS = {
  Preparing: ['Hazırlanıyor', 'secondary'], Ready: ['Gönderilecek', 'info'], Sending: ['Gönderiliyor', 'info'], Unknown: ['Sonuç belirsiz', 'warning'],
  Processing: ['GİB işliyor', 'primary'], Accepted: ['GİB kabul etti', 'success'], Rejected: ['Reddedildi', 'danger'],
};
const KINDS = { Invoice: 'Fatura', Cancellation: 'İptal', Objection: 'İtiraz' };
const NEXT = { Preparing: 'İmzala ve gönder', Ready: 'Gönder', Sending: 'Durumu sor', Unknown: 'Durumu sor', Processing: 'Durumu sor' };
const PAGE_SIZE = 25;

const counts = (r) => [[r.invoiceCount ?? r.invoices, 'fatura'], [r.cancellationCount ?? r.cancellations, 'iptal'], [r.objectionCount ?? r.objections, 'itiraz']]
  .filter(([n]) => n > 0).map(([n, label]) => `${n} ${label}`).join(', ');

export function ReportStatus({ status }) {
  const [label, color] = REPORT_STATUS[status] || [status, 'secondary'];
  return <span className={`badge text-bg-${color}`}>{label}</span>;
}

function ReportDetail({ data }) {
  const { report: r, items } = data;
  return (
    <>
      <dl className="row small">
        <dt className="col-sm-4">Durum</dt><dd className="col-sm-8"><ReportStatus status={r.status} /></dd>
        <dt className="col-sm-4">Dönem / bölüm</dt><dd className="col-sm-8">{fmtDate(r.periodDate)} · {r.sectionNo}</dd>
        <dt className="col-sm-4">Son gönderim günü</dt><dd className="col-sm-8">{fmtDate(r.deadline)}</dd>
        <dt className="col-sm-4">Ortam</dt><dd className="col-sm-8">{r.environment === 'Production' ? 'GİB canlı' : 'GİB test'}</dd>
        <dt className="col-sm-4">Paket kimliği</dt><dd className="col-sm-8 mono user-select-all text-break">{r.id}</dd>
        <dt className="col-sm-4">İmza / gönderim</dt><dd className="col-sm-8">{fmtDate(r.signedAt) || '—'} / {fmtDate(r.sentAt) || '—'}</dd>
        {r.gibCode != null && <><dt className="col-sm-4">GİB yanıtı</dt><dd className="col-sm-8">{r.gibCode} {r.gibMessage}</dd></>}
        {r.lastError && <><dt className="col-sm-4">Son hata</dt><dd className="col-sm-8 text-danger-emphasis">{r.lastError}</dd></>}
        {r.nextAttemptAt && <><dt className="col-sm-4">Sonraki deneme</dt><dd className="col-sm-8">{fmtDate(r.nextAttemptAt)}</dd></>}
        {r.packageSha256 && <><dt className="col-sm-4">Paket SHA-256</dt><dd className="col-sm-8 mono text-break">{r.packageSha256}</dd></>}
      </dl>
      <div className="table-responsive">
        <table className="table table-sm align-middle mb-0">
          <thead><tr><th>Kayıt</th><th>Belge no</th><th>Alıcı</th><th className="text-end">Tutar</th></tr></thead>
          <tbody>{items.map((x) => (
            <tr key={`${x.kind}-${x.invoiceId}`}>
              <td>{KINDS[x.kind] || x.kind}</td><td className="mono text-nowrap">{x.documentNumber}</td><td>{x.customerTitle}</td>
              <td className="text-end text-nowrap">{fmtMoney(x.payableAmount, x.currency)}</td>
            </tr>))}</tbody>
        </table>
      </div>
    </>
  );
}

export function EArchiveReports() {
  const session = useSession();
  const dialogs = useDialogs();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const status = params.get('status') || '';
  const page = Math.max(1, Number(params.get('page')) || 1);
  const canSend = session.can('InvoiceTransmit');
  const { data, loading, error, reload } = useLoad(async () => {
    const [overview, reports] = await Promise.all([
      api.get('/v3/api/earsiv-reports/pending'),
      api.get(`/v3/api/earsiv-reports?page=${page}&pageSize=${PAGE_SIZE}${status ? `&status=${encodeURIComponent(status)}` : ''}`),
    ]);
    return { overview, reports };
  }, [page, status]);

  // İşlem yarıda kalsa da sunucudaki son durum ekrana gelir.
  const run = async (work) => { try { await work(); } finally { await reload(); } };
  const create = (day) => run(async () => {
    if (day.requiresManualReport && !await dialogs.confirm('Raporu yeniden oluştur', `${fmtDate(day.date)} raporu daha önce reddedildi. Ret nedenini giderdiyseniz kayıtlar yeni bir bölümle raporlanır.`, 'Yeniden oluştur')) return;
    const created = await api.post('/v3/api/earsiv-reports', { date: day.date });
    toast(created.length === 1 ? 'Rapor oluşturuldu; imzalanıp gönderilmeyi bekliyor.' : `${created.length} rapor bölümü oluşturuldu.`);
  });
  const advance = (r) => run(async () => {
    if (['Preparing', 'Ready'].includes(r.status) && r.environment === 'Production'
      && !await dialogs.confirm('Raporu GİB’e gönder', `${fmtDate(r.periodDate)} raporu (${counts(r)}) GİB canlı ortamına gönderilecek. Geri alınamaz.`, 'Gönder', 'warning')) return;
    const next = await api.post(`/v3/api/earsiv-reports/${r.id}/advance`, {});
    if (next.status === 'Rejected') toast(`GİB raporu reddetti: ${next.gibMessage || next.gibCode}`, 'danger');
    else toast(`Rapor durumu: ${REPORT_STATUS[next.status]?.[0] || next.status}`, next.status === 'Accepted' ? 'success' : 'info');
  });
  const discard = (r) => run(async () => {
    if (!await dialogs.confirm('Raporu bırak', 'Rapor gönderilmeyecek; içindeki kayıtlar yeni bir rapora alınabilir.', 'Raporu bırak', 'danger')) return;
    await api.post(`/v3/api/earsiv-reports/${r.id}/discard`, {});
    toast('Rapor bırakıldı.', 'warning');
  });
  const open = async (r) => dialogs.show(`e-Arşiv raporu · ${fmtDate(r.periodDate)} / ${r.sectionNo}`, <ReportDetail data={await api.get(`/v3/api/earsiv-reports/${r.id}`)} />, 'lg');
  const go = (next) => setParams({ ...(status && { status }), ...next });

  const pages = data ? Math.max(1, Math.ceil(data.reports.total / PAGE_SIZE)) : 1;
  return (
    <>
      <PageHeader icon="calendar2-check" title="e-Arşiv raporları" subtitle="Düzenlenen, iptal edilen ve itiraz edilen e-Arşiv faturaları günlük raporla, en geç izleyen günün sonuna kadar GİB’e bildirilir."
        actions={<BusyButton className="btn btn-outline-secondary btn-sm" onClick={reload}><i className="bi bi-arrow-repeat me-1" />Yenile</BusyButton>} />
      <ErrorAlert error={error} />
      {loading && !data ? <Spinner /> : data && (
        <div className="d-flex flex-column gap-4">
          {!data.overview.enabled && <div className="alert alert-warning mb-0" role="status">{data.overview.reason}</div>}
          {data.overview.enabled && <Card title="Rapor bekleyen günler" icon="calendar-event" bodyClass="">
            {data.overview.pendingDays.length === 0 ? <Empty icon="check2-circle">Rapor bekleyen gün yok.</Empty> : (
              <div className="table-responsive"><table className="table align-middle mb-0">
                <thead><tr><th>Gün</th><th>Kayıtlar</th><th>Son gönderim günü</th><th className="text-end">İşlem</th></tr></thead>
                <tbody>{data.overview.pendingDays.map((d) => (
                  <tr key={d.date}>
                    <td className="text-nowrap">{fmtDate(d.date)}</td><td>{counts(d)}</td>
                    <td className="text-nowrap">{fmtDate(d.deadline)} {d.overdue && <span className="badge text-bg-danger">Süresi geçti</span>}</td>
                    <td className="text-end">{canSend && <BusyButton className={`btn btn-sm btn-${d.requiresManualReport ? 'outline-danger' : 'primary'}`} onClick={() => create(d)}>{d.requiresManualReport ? 'Yeniden oluştur' : 'Raporu oluştur'}</BusyButton>}</td>
                  </tr>))}</tbody>
              </table></div>)}
          </Card>}
          <Card title="Raporlar" icon="list-check" bodyClass="" actions={
            <select className="form-select form-select-sm w-auto" aria-label="Durum süzgeci" value={status} onChange={(e) => setParams(e.target.value ? { status: e.target.value } : {})}>
              <option value="">Tüm durumlar</option>
              {Object.entries(REPORT_STATUS).map(([key, [label]]) => <option key={key} value={key}>{label}</option>)}
            </select>}
            footer={pages > 1 && <div className="d-flex justify-content-between align-items-center">
              <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page <= 1} onClick={() => go({ page: page - 1 })}>Önceki</button>
              <span className="small">{page} / {pages}</span>
              <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page >= pages} onClick={() => go({ page: page + 1 })}>Sonraki</button>
            </div>}>
            {data.reports.items.length === 0 ? <Empty icon="inbox">Rapor yok.</Empty> : (
              <div className="table-responsive"><table className="table table-hover align-middle mb-0">
                <thead><tr><th>Dönem</th><th>Bölüm</th><th>Kayıtlar</th><th>Ortam</th><th>Durum</th><th className="text-end">İşlem</th></tr></thead>
                <tbody>{data.reports.items.map((r) => (
                  <tr key={r.id}>
                    <td className="text-nowrap">{fmtDate(r.periodDate)}</td><td>{r.sectionNo}</td><td>{counts(r)}</td>
                    <td>{r.environment === 'Production' ? 'Canlı' : 'Test'}</td>
                    <td><ReportStatus status={r.status} />{(r.lastError || r.gibMessage) && <div className="small text-body-secondary">{r.lastError || r.gibMessage}</div>}</td>
                    <td className="text-end"><div className="d-inline-flex flex-wrap justify-content-end gap-1">
                      <BusyButton className="btn btn-sm btn-outline-secondary" onClick={() => open(r)}>Ayrıntı</BusyButton>
                      {r.packageSha256 && session.can('InvoiceFullDocument') && <BusyButton className="btn btn-sm btn-outline-secondary" onClick={() => download(`/v3/api/earsiv-reports/${r.id}/xml`, `${r.id}.xml`)}>XML</BusyButton>}
                      {canSend && NEXT[r.status] && <BusyButton className="btn btn-sm btn-primary" onClick={() => advance(r)}>{NEXT[r.status]}</BusyButton>}
                      {canSend && ['Preparing', 'Ready'].includes(r.status) && <BusyButton className="btn btn-sm btn-outline-danger" onClick={() => discard(r)}>Bırak</BusyButton>}
                    </div></td>
                  </tr>))}</tbody>
              </table></div>)}
          </Card>
          <p className="small text-body-secondary mb-0">Rapor gönderilse de imzalı faturaları saklamanız gerekir: <Link to="/invoices?documentType=EArsiv">e-Arşiv faturaları</Link>.</p>
        </div>
      )}
    </>
  );
}
