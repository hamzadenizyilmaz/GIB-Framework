import { useId, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { api } from '../api.js';
import { fmtDate, fmtMoney, istanbulNow } from '../format.js';
import { useSession } from '../session.jsx';
import { Card, DocTypeBadge, Empty, ErrorAlert, PageHeader, Spinner, StatusBadge, useLoad } from '../components/ui.jsx';

const MONTHS = ['Oca', 'Şub', 'Mar', 'Nis', 'May', 'Haz', 'Tem', 'Ağu', 'Eyl', 'Eki', 'Kas', 'Ara'];
const ISSUED = new Set(['Sent', 'Acknowledged', 'Delivered', 'Accepted']);
const TASKS = [
  { task: 'approve', policy: 'InvoiceApprove', title: 'Onayınızı bekleyen', icon: 'hourglass-split', color: 'warning', empty: 'Onay bekleyen fatura yok.' },
  { task: 'sign', policy: 'InvoiceSign', title: 'İmza bekleyen', icon: 'pen', color: 'primary', empty: 'İmza bekleyen fatura yok.' },
  { task: 'send', policy: 'InvoiceTransmit', title: 'Gönderim bekleyen', icon: 'send', color: 'info', empty: 'Gönderim bekleyen fatura yok.' },
  { task: 'draft', policy: 'InvoiceCreate', title: 'Taslaklarınız', icon: 'pencil-square', color: 'secondary', empty: 'Taslak yok.' },
];

function Kpi({ icon, color, label, value, hint }) {
  return (
    <div className="card stat-card shadow-sm h-100">
      <div className="card-body ivory-kpi">
        <div className="ivory-kpi-label">{label}</div>
        <div className="stat-value">{value}</div>
        {hint && <span className={`badge text-bg-${color}`}><i className={`bi bi-${icon} me-1`} aria-hidden="true" />{hint}</span>}
      </div>
    </div>
  );
}

function MonthlyChart({ groups, currency }) {
  const gradient = useId();
  const now = istanbulNow().date;
  const [y, m] = now.split('-').map(Number);
  const months = Array.from({ length: 6 }, (_, i) => {
    const d = new Date(Date.UTC(y, m - 1 - (5 - i), 1));
    return { key: `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}`, label: MONTHS[d.getUTCMonth()] };
  });
  const totals = months.map((mo) => groups
    .filter((i) => i.currency === currency && ISSUED.has(i.status) && i.month?.startsWith(mo.key))
    .reduce((s, i) => s + Number(i.amount || 0), 0));
  const maximum = Math.max(...totals, 1);
  const minimum = Math.min(...totals, 0);
  const top = 16;
  const bottom = 168;
  const points = totals.map((total, index) => [55 + index * 100, bottom - (total - minimum) * (bottom - top) / (maximum - minimum)]);
  const line = points.reduce((path, [x, y], index) => {
    if (!index) return `M ${x} ${y}`;
    const [previousX, previousY] = points[index - 1];
    const midpoint = (previousX + x) / 2;
    return `${path} C ${midpoint} ${previousY}, ${midpoint} ${y}, ${x} ${y}`;
  }, '');
  const ticks = [0, 1, 2, 3, 4];
  const number = new Intl.NumberFormat('tr-TR', { notation: 'compact', maximumFractionDigits: 1 });
  return (
    <div className="ivory-chart">
      <div className="ivory-chart-summary"><strong>{fmtMoney(totals.reduce((sum, total) => sum + total, 0), currency)}</strong><small>6 aylık toplam</small></div>
      <div className="ivory-chart-scroll" tabIndex={0} role="region" aria-label="Altı aylık fatura grafiği">
      <svg viewBox="0 0 590 207" role="img" aria-label={months.map((mo, i) => `${mo.label}: ${fmtMoney(totals[i], currency)}`).join(', ')}>
        <defs><linearGradient id={gradient} x1="0" y1="0" x2="0" y2="1"><stop stopColor="currentColor" stopOpacity=".22" /><stop offset="100%" stopColor="currentColor" stopOpacity=".02" /></linearGradient></defs>
        {ticks.map((tick) => {
          const y = top + tick * (bottom - top) / 4;
          return <g key={tick}><line x1="49" x2="575" y1={y} y2={y} className="ivory-chart-grid" /><text x="0" y={y + 4}>{number.format(maximum - tick * (maximum - minimum) / 4)}</text></g>;
        })}
        <path d={`${line} L 555 ${bottom} H 55 Z`} fill={`url(#${gradient})`} />
        <path d={line} stroke="currentColor" strokeWidth="2.5" fill="none" />
        {points.map(([x, y], index) => <g key={months[index].key}>
          <circle cx={x} cy={y} r="3" stroke="currentColor" strokeWidth="1.8" className="ivory-chart-point"><title>{months[index].label}: {fmtMoney(totals[index], currency)}</title></circle>
          <text x={x} y="194" textAnchor="middle">{months[index].label}</text>
        </g>)}
      </svg>
      </div>
    </div>
  );
}

function TaskList({ task, title, icon, color, empty }) {
  const navigate = useNavigate();
  const [skip, setSkip] = useState(0);
  const { data, loading, error, reload } = useLoad(() => api.get(`/v3/api/invoices/tasks/${task}?skip=${skip}&take=5`), [task, skip]);
  const items = data?.items || [];
  return (
    <details className="ivory-task">
      <summary><span className={`badge text-bg-${color}`}>{data?.total ?? '—'}</span><i className={`bi bi-${icon}`} aria-hidden="true" />{title}</summary>
      <div className="ivory-task-content">
      {loading ? <div className="px-3"><Spinner /></div> : error ? (
        <div className="card-body"><ErrorAlert error={error} /><button className="btn btn-outline-secondary btn-sm" onClick={reload}>Tekrar dene</button></div>
      ) : items.length ? (
        <div className="list-group list-group-flush">
          {items.slice(0, 5).map((i) => (
            <button key={i.id} type="button" className="list-group-item list-group-item-action d-flex justify-content-between align-items-center gap-2" onClick={() => navigate(`/invoices/${i.id}`)}>
              <span className="min-w-0">
                <span className="d-block text-truncate fw-semibold small">{i.customerTitle || i.customerTaxId}</span>
                <span className="d-block small text-body-secondary font-monospace">{i.documentNumber || i.draftNumber}</span>
              </span>
              <span className="small fw-semibold text-nowrap">{fmtMoney(i.payableAmount, i.currency)}</span>
            </button>
          ))}
        </div>
      ) : <div className="card-body small text-body-secondary py-4 text-center">{empty}</div>}
      {data && (skip > 0 || data.total > 5) && <div className="card-footer d-flex justify-content-between">
        <button className="btn btn-outline-secondary btn-sm" disabled={skip === 0} onClick={() => setSkip(skip - 5)}>Önceki</button>
        <button className="btn btn-outline-secondary btn-sm" disabled={skip + 5 >= data.total} onClick={() => setSkip(skip + 5)}>Sonraki</button>
      </div>}
      </div>
    </details>
  );
}

export function Dashboard() {
  const session = useSession();
  const p = session.permissions;
  const tenantId = p.tenantId || session.tenantOverride;
  const now = istanbulNow();
  const [currency, setCurrency] = useState('TRY');
  const canRead = session.can('InvoiceRead') && !!tenantId;

  const { data, loading, error, reload } = useLoad(async () => {
    const [groups, page, cert, portal, locations] = await Promise.all([
      canRead ? api.get('/v3/api/invoices/overview') : null,
      canRead ? api.get('/v3/api/invoices/page?take=8') : null,
      api.get('/v3/api/certificates/current').then((c) => (c?.configured === false ? null : c)).catch(() => null),
      session.permissions.portalEnabled && session.can('GibPortal') && tenantId ? api.get('/v3/api/gib-portal/status').catch(() => null) : null,
      api.get('/v3/api/locations/status').catch(() => null),
    ]);
    return { groups, invoices: page?.items || null, cert, portal, locations };
  }, [tenantId, canRead]);

  const invoices = data?.invoices;
  const groups = data?.groups || [];
  const thisMonth = now.date.slice(0, 7);
  const monthItems = groups.filter((i) => i.month?.startsWith(thisMonth) && ISSUED.has(i.status) && i.currency === currency);
  const monthTotal = monthItems.reduce((s, i) => s + i.amount, 0);
  const count = (rows) => rows.reduce((s, i) => s + i.count, 0);
  const currencies = [...new Set(['TRY', ...groups.map((i) => i.currency)])];
  const tasks = canRead ? TASKS.filter((task) => session.can(task.policy)
    && (task.task !== 'send' || p.integratorAvailable)) : [];

  return (
    <>
      <PageHeader title="Genel bakış" subtitle="Firma işlemleri, belge durumları ve bekleyen görevler" actions={<>
        {session.can('InvoiceCreate') && tenantId && <Link className="btn btn-primary" to="/invoices/new"><i className="bi bi-plus-lg" aria-hidden="true" />Yeni fatura</Link>}
        {session.can('PlatformAdmin') && <Link className="btn btn-outline-secondary" to="/settings/tenants"><i className="bi bi-buildings" aria-hidden="true" />Firmalar</Link>}
      </>} />

      {!tenantId && (
        <div className="alert alert-info d-flex align-items-center gap-2"><i className="bi bi-info-circle" />Fatura işlemleri için üst çubuktan bir firma seçin.</div>
      )}

      {loading ? <Spinner /> : error ? <Card title="Panel verileri yüklenemedi">
        <ErrorAlert error={error} /><button className="btn btn-primary" onClick={reload}>Tekrar dene</button>
      </Card> : (
        <>
          {invoices && (
            <div className="row row-cols-1 row-cols-sm-2 row-cols-xl-4 g-3 mb-4">
              <div className="col"><Kpi icon="file-earmark-text" color="secondary" label="Bu ayın belgeleri" value={count(groups.filter((i) => i.month?.startsWith(thisMonth)))} /></div>
              <div className="col"><Kpi icon="cash-stack" color="success" label={`Bu ayın cirosu · ${currency}`} value={fmtMoney(monthTotal, currency)} hint={`${count(monthItems)} düzenlenen fatura`} /></div>
              <div className="col"><Kpi icon="clock" color="warning" label="Onay bekleyen" value={count(groups.filter((i) => i.status === 'AwaitingApproval'))} /></div>
              <div className="col"><Kpi icon="send" color="success" label="Gönderilen" value={count(groups.filter((i) => ISSUED.has(i.status)))} hint={`Toplam ${count(groups)} fatura`} /></div>
            </div>
          )}

          <div className="row g-4">
            <div className="col-xl-8 d-flex flex-column gap-4">
              {invoices && (
                <Card title="Fatura hacmi" actions={
                  <select className="form-select form-select-sm w-auto" aria-label="Para birimi" value={currency} onChange={(event) => setCurrency(event.target.value)}>
                    {currencies.map((code) => <option key={code}>{code}</option>)}
                  </select>}>
                  <MonthlyChart groups={groups} currency={currency} />
                </Card>
              )}
            </div>
            {tasks.length > 0 && <div className="col-xl-4">
              <Card title="Aksiyon merkezi" className="h-100">
                <p className="small text-body-secondary">Yetki kapsamınızdaki iş kuyruğu</p>
                {tasks.map((t) => <TaskList key={t.task} {...t} />)}
              </Card>
            </div>}
              {invoices && (
                <div className="col-12"><Card title="Son faturalar" bodyClass="invoice-table-body"
                  actions={<Link className="btn btn-sm btn-outline-primary btn-pill px-3" to="/invoices">Tümü</Link>}>
                  {invoices.length ? (
                    <div className="table-responsive">
                      <table className="table table-hover table-click align-middle mb-0">
                        <thead><tr><th>Belge no</th><th>Tarih</th><th>Tür</th><th>Alıcı</th><th className="num">Tutar</th><th>Durum</th></tr></thead>
                        <tbody>
                          {invoices.slice(0, 8).map((i) => (
                            <tr key={i.id}>
                              <td className="mono"><Link to={`/invoices/${i.id}`}>{i.documentNumber || i.draftNumber || i.ettn || 'Taslak'}</Link></td>
                              <td>{fmtDate(i.issueDate)}</td>
                              <td><DocTypeBadge type={i.documentType} /></td>
                              <td><div className="invoice-result-customer">{i.customerTitle || i.customerTaxId}</div></td>
                              <td className="num">{fmtMoney(i.payableAmount, i.currency)}</td>
                              <td><StatusBadge status={i.status} /></td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  ) : <Empty icon="receipt">Henüz fatura yok.</Empty>}
                </Card></div>
              )}

            <div className="col-12"><div className="dashboard-system-grid">
              {data?.portal && (
                <Card title="GİB e-Arşiv Portal" icon="bank">
                  {data.portal.connected ? (
                    <>
                      <div className="d-flex align-items-center gap-2 mb-2"><span className="badge text-bg-success">Bağlı</span><span className="small">{data.portal.environment === 'Production' ? 'Canlı ortam' : 'Test ortamı'}</span></div>
                      <div className="fw-semibold">{data.portal.portalTitle}</div>
                      <div className="small text-body-secondary font-monospace">{data.portal.portalTaxId}</div>
                      <Link className="btn btn-sm btn-outline-primary btn-pill px-3 mt-3" to="/gib-portal/documents">Portal belgeleri</Link>
                    </>
                  ) : (
                    <div className="d-flex justify-content-between align-items-center">
                      <span className="badge text-bg-secondary">Bağlı değil</span>
                      <Link className="btn btn-sm btn-primary btn-pill px-3" to="/gib-portal">Bağlan</Link>
                    </div>
                  )}
                </Card>
              )}
              <Card title="E-İmza / Mali Mühür" icon="patch-check">
                {data?.cert ? (
                  <>
                    <div className="small mono mb-2">{data.cert.subject}</div>
                    <div className="d-flex justify-content-between small"><span>Geçerlilik sonu</span><span>{fmtDate(data.cert.validTo)}</span></div>
                    <div className="progress mt-2" role="progressbar" aria-label="Kalan gün" aria-valuenow={data.cert.daysLeft} aria-valuemin={0} aria-valuemax={365}>
                      <div className={`progress-bar ${data.cert.daysLeft <= 30 ? 'bg-danger' : data.cert.daysLeft <= 90 ? 'bg-warning' : 'bg-success'}`}
                        style={{ width: `${Math.max(2, Math.min(100, data.cert.daysLeft / 3.65))}%` }}>{data.cert.daysLeft} gün</div>
                    </div>
                    <Link className="btn btn-sm btn-outline-primary btn-pill px-3 mt-3" to="/settings/certificate">E-İmza yönet</Link>
                  </>
                ) : (
                  <div className="d-flex justify-content-between align-items-center">
                    <span className="badge text-bg-secondary">Bağlı değil</span>
                    <Link className="btn btn-sm btn-primary btn-pill px-3" to="/settings/certificate">Bağlan</Link>
                  </div>
                )}
              </Card>
              {data?.locations && (
                <Card title="Adres verisi" icon="geo-alt" actions={<span className="badge text-bg-primary source-badge">TKGM</span>}>
                  <div className="d-flex justify-content-between small mb-1"><span>İl</span><strong>{data.locations.provinces}</strong></div>
                  <div className="d-flex justify-content-between small mb-1"><span>İlçe</span><strong>{data.locations.districts.toLocaleString('tr-TR')}</strong></div>
                  <div className="d-flex justify-content-between small"><span>Mahalle / köy</span><strong>{data.locations.neighborhoods.toLocaleString('tr-TR')}</strong></div>
                  <Link className="btn btn-sm btn-outline-primary btn-pill px-3 mt-3" to="/settings/locations">Görüntüle</Link>
                </Card>
              )}
            </div></div>
          </div>
        </>
      )}
    </>
  );
}
