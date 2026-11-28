import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const REPORT_CATALOG = [
  { group: 'Satış', items: [
    ['summary', 'Genel Satış Özeti'],
    ['sales-products', 'Ürün Bazlı Satışlar'],
    ['top-products', 'En Çok Satan Ürünler'],
    ['least-products', 'En Az Satan Ürünler'],
    ['sales-stores', 'Mağaza / Kanal Bazlı'],
    ['sales-regions', 'Bölgesel Satış Analizi'],
  ]},
  { group: 'Finans', items: [
    ['finance-cashflow', 'Gelir ve Gider'],
    ['finance-pnl', 'Kâr ve Zarar'],
    ['finance-vat', 'KDV Raporu'],
    ['finance-commissions', 'Komisyonlar'],
    ['finance-settlements', 'Hakediş ve Mutabakat'],
    ['finance-payments', 'Tahsilat ve Ödemeler'],
  ]},
  { group: 'Stok', items: [
    ['stock-current', 'Güncel Stok Durumu'],
    ['stock-critical', 'Kritik Stoklar'],
    ['stock-movements', 'Stok Hareketleri'],
    ['stock-valuation', 'Stok Değerleme'],
    ['stock-warehouse', 'Depo İstatistikleri'],
    ['stock-dead', 'Hareketsiz Ürünler'],
  ]},
  { group: 'Sipariş & Kargo', items: [
    ['ops-orders', 'Sipariş Analizi'],
    ['ops-returns', 'İptal ve İade Raporu'],
    ['ops-uninvoiced', 'Faturalanmamış Siparişler'],
    ['ops-cargo', 'Kargo Raporu'],
    ['ops-cargo-cost', 'Kargo Maliyetleri'],
    ['ops-delivery', 'Teslimat Performansı'],
  ]},
  { group: 'Müşteri & Fatura', items: [
    ['crm-customers', 'Müşteri Analizi'],
    ['crm-ledger', 'Cari Hesap Raporu'],
    ['inv-buysell', 'Alış ve Satış Faturaları'],
    ['inv-edoc', 'E-Fatura ve E-Arşiv'],
    ['inv-cancelled', 'İptal ve İade Faturaları'],
    ['inv-failed', 'Hatalı Faturalar'],
  ]},
  { group: 'Yönetim', items: [
    ['executive', 'Patron Raporu'],
    ['custom', 'Özel Rapor Oluştur'],
    ['mgmt-templates', 'Rapor Şablon Ayarları'],
    ['mgmt-requested', 'Talep Edilmiş Raporlar'],
    ['schedules', 'Zamanlanmış Raporlar'],
    ['mgmt-history', 'Rapor Geçmişi'],
  ]},
];

export const Reports = () => <TenantRequired><ReportsView /></TenantRequired>;

function ReportsView() {
  const session = useSession();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const key = params.get('key') || 'summary';
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const canExport = session.can('ReportExport');

  const isScheduleView = key === 'schedules' || key === 'custom';

  const { data, loading, error, reload } = useLoad(() => {
    if (key === 'schedules') return api.get('/v3/api/catalog-ext/items/ReportSchedule');
    const targetKey = key === 'custom' ? 'summary' : key;
    const qs = new URLSearchParams();
    if (from) qs.set('from', from);
    if (to) qs.set('to', to);
    return api.get(`/v3/api/reports/${encodeURIComponent(targetKey)}?${qs}`);
  }, [key, from, to]);

  const exportFile = async (format) => {
    try {
      const targetKey = key === 'custom' || key === 'schedules' ? 'summary' : key;
      const qs = new URLSearchParams({ format });
      if (from) qs.set('from', from);
      if (to) qs.set('to', to);
      await download(`/v3/api/reports/${encodeURIComponent(targetKey)}/export?${qs}`, `rapor-${targetKey}.${format}`);
      toast(`${format.toUpperCase()} raporu indirildi.`);
    } catch (err) {
      toast.error(err);
    }
  };

  return (
    <>
      <PageHeader
        icon="bar-chart-line"
        title={data?.title || 'Detaylı Rapor Merkezi'}
        subtitle={data?.subtitle || 'Satış, finans, stok, sipariş, kargo ve resmi e-Belge analizleri'}
        actions={canExport && (
          <div className="d-flex flex-wrap gap-2">
            <button type="button" className="btn btn-outline-success" onClick={() => exportFile('xlsx')}>
              <i className="bi bi-file-earmark-excel me-1" />Excel İndir (.xlsx)
            </button>
            <button type="button" className="btn btn-outline-danger" onClick={() => exportFile('pdf')}>
              <i className="bi bi-file-earmark-pdf me-1" />PDF İndir (.pdf)
            </button>
          </div>
        )}
      />

      <div className="row g-4">
        <div className="col-lg-3">
          <Card title="Rapor Kategorileri" icon="list-nested" bodyClass="p-2">
            <div className="accordion accordion-flush">
              {REPORT_CATALOG.map((g) => (
                <div className="mb-2" key={g.group}>
                  <div className="px-2 py-1 small fw-bold text-uppercase text-body-secondary">{g.group}</div>
                  <div className="list-group list-group-flush">
                    {g.items.map(([k, label]) => (
                      <button key={k} type="button"
                        className={`list-group-item list-group-item-action border-0 rounded py-2 px-2 small ${key === k ? 'active' : ''}`}
                        onClick={() => setParams({ key: k })}>
                        {label}
                      </button>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          </Card>
        </div>

        <div className="col-lg-9">
          <Card title="Tarih ve Rapor Filtresi" className="mb-4">
            <div className="row g-3 align-items-end">
              <div className="col-md-4">
                <label className="form-label small" htmlFor="rep-from">Başlangıç Tarihi</label>
                <input className="form-control" id="rep-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
              </div>
              <div className="col-md-4">
                <label className="form-label small" htmlFor="rep-to">Bitiş Tarihi</label>
                <input className="form-control" id="rep-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} />
              </div>
              <div className="col-md-4 d-flex gap-2">
                <button type="button" className="btn btn-outline-secondary w-100" onClick={() => { setFrom(''); setTo(''); }}>Tarihi Sıfırla</button>
                <BusyButton className="btn btn-primary w-100" onClick={reload}><i className="bi bi-arrow-clockwise me-1" />Yenile</BusyButton>
              </div>
            </div>
          </Card>

          {loading && !data ? <Spinner />
            : error ? <Card title="Rapor yüklenemedi"><ErrorAlert error={error} /></Card>
              : isScheduleView && key === 'schedules' ? <ScheduledReportsPanel items={data || []} reload={reload} />
                : (
                  <>
                    {(data?.cards || []).length > 0 && (
                      <div className="row g-3 mb-4">
                        {data.cards.map((c, idx) => (
                          <div className="col-sm-6 col-xl-3" key={idx}>
                            <div className="card h-100">
                              <div className="card-body">
                                <div className="small text-body-secondary">{c.label}</div>
                                <div className="fs-4 fw-bold mt-1">{c.value}</div>
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    )}

                    <Card title={data?.title || 'Rapor Tablosu'} bodyClass="invoice-table-body">
                      {(data?.rows || []).length ? (
                        <div className="table-responsive">
                          <table className="table table-hover align-middle mb-0">
                            <thead>
                              <tr>{(data.columns || []).map((col, i) => <th key={i}>{col}</th>)}</tr>
                            </thead>
                            <tbody>
                              {data.rows.map((row, ri) => (
                                <tr key={ri}>
                                  {row.map((cell, ci) => (
                                    <td key={ci} className="small">{formatCell(cell)}</td>
                                  ))}
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>
                      ) : <Empty icon="bar-chart" text="Seçilen dönem için rapor kaydı bulunamadı." />}
                    </Card>
                  </>
                )}
        </div>
      </div>
    </>
  );
}

function formatCell(val) {
  if (val === null || val === undefined || val === '') return '—';
  if (typeof val === 'number') return new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(val);
  if (typeof val === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(val)) return fmtDate(val);
  return String(val);
}

function ScheduledReportsPanel({ items, reload }) {
  const toast = useToast();
  const [name, setName] = useState('');
  const [reportKey, setReportKey] = useState('executive');
  const [freq, setFreq] = useState('Günlük');
  const [recipient, setRecipient] = useState('');

  const add = async () => {
    if (!name.trim()) return;
    await api.post('/v3/api/catalog-ext/items/ReportSchedule', {
      name,
      code: reportKey,
      data: { frequency: freq, recipient },
      isActive: true,
    });
    setName('');
    setRecipient('');
    toast('Zamanlanmış rapor kaydedildi.');
    await reload();
  };

  return (
    <Card title="Zamanlanmış Otomatik Rapor Görevleri" icon="calendar-check">
      <div className="row g-2 mb-3">
        <div className="col-md-3"><input className="form-control" placeholder="Görev adı" value={name} onChange={(e) => setName(e.target.value)} /></div>
        <div className="col-md-3">
          <select className="form-select" value={reportKey} onChange={(e) => setReportKey(e.target.value)}>
            {REPORT_CATALOG.flatMap((g) => g.items).filter(([k]) => k !== 'schedules' && k !== 'custom')
              .map(([k, l]) => <option key={k} value={k}>{l}</option>)}
          </select>
        </div>
        <div className="col-md-2">
          <select className="form-select" value={freq} onChange={(e) => setFreq(e.target.value)}>
            <option value="Günlük">Günlük</option>
            <option value="Haftalık">Haftalık</option>
            <option value="Aylık">Aylık</option>
          </select>
        </div>
        <div className="col-md-2"><input className="form-control" placeholder="Alıcı e-posta" value={recipient} onChange={(e) => setRecipient(e.target.value)} /></div>
        <div className="col-md-2"><BusyButton className="btn btn-primary w-100" onClick={add}>Oluştur</BusyButton></div>
      </div>
      {items.length ? (
        <ul className="list-group">
          {items.map((x) => (
            <li key={x.id} className="list-group-item d-flex justify-content-between align-items-center">
              <div>
                <div className="fw-semibold">{x.name} <span className="badge text-bg-light border ms-1">{x.code}</span></div>
                <div className="small text-body-secondary">{x.data?.frequency} · Alıcı: {x.data?.recipient || 'Panel İndirme'}</div>
              </div>
              <BusyButton className="btn btn-sm btn-outline-danger" onClick={async () => { await api.del(`/v3/api/catalog-ext/items/${x.id}`); await reload(); }}>Sil</BusyButton>
            </li>
          ))}
        </ul>
      ) : <Empty icon="calendar" text="Henüz zamanlanmış rapor bulunmuyor." />}
    </Card>
  );
}
