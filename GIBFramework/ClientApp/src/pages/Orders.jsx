import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney, UNITS } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const ORDER_STATUSES = {
  New: ['Yeni', 'primary'],
  PendingApproval: ['Onay Bekliyor', 'warning'],
  Preparing: ['Hazırlanıyor', 'info'],
  Completed: ['Tamamlandı', 'success'],
  CancelRequested: ['İptal Talebi', 'warning'],
  Cancelled: ['İptal Edildi', 'danger'],
  ReturnRequested: ['İade Talebi', 'warning'],
  Returned: ['İade Edildi', 'secondary'],
  ExchangeRequested: ['Değişim Talebi', 'info'],
  RefundProcessing: ['Geri Ödeme Süreci', 'warning'],
};

const INVOICE_STATUSES = {
  Pending: ['Fatura Bekliyor', 'warning'],
  Invoiced: ['Faturalandı', 'success'],
  Failed: ['Fatura Hatası', 'danger'],
};

const FULFILL_STATUSES = {
  Unfulfilled: ['Beklemede', 'secondary'],
  AwaitingShipment: ['Kargo Bekliyor', 'secondary'],
  ReadyToShip: ['Kargoya Hazır', 'info'],
  Shipped: ['Kargoda', 'primary'],
  Delivered: ['Teslim Edildi', 'success'],
  DeliveryFailed: ['Teslim Edilemedi', 'danger'],
};

export const Orders = () => <TenantRequired><OrdersView /></TenantRequired>;

function OrdersView() {
  const session = useSession();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const canManage = session.can('OrderManage');

  const urlTab = params.get('tab') || 'list';
  const [filters, setFilters] = useState({
    status: params.get('status') || '',
    invoiceStatus: params.get('invoiceStatus') || '',
    fulfillmentStatus: params.get('fulfillmentStatus') || '',
    channel: params.get('channel') || '',
    foreignOnly: params.get('foreignOnly') === 'true',
    q: params.get('q') || '',
  });
  const [selection, setSelectedIds] = useState([]);
  const [detailOrder, setDetailOrder] = useState(null);
  const [showCreate, setShowCreate] = useState(urlTab === 'new');

  useEffect(() => {
    setFilters({
      status: params.get('status') || '',
      invoiceStatus: params.get('invoiceStatus') || '',
      fulfillmentStatus: params.get('fulfillmentStatus') || '',
      channel: params.get('channel') || '',
      foreignOnly: params.get('foreignOnly') === 'true',
      q: params.get('q') || '',
    });
    if (params.get('tab') === 'new') setShowCreate(true);
  }, [params]);

  const { data: orders, loading, error, reload } = useLoad(() => {
    if (urlTab === 'sync-logs' || urlTab === 'failed-imports') return api.get('/v3/api/orders/sync-logs');
    const qs = new URLSearchParams();
    Object.entries(filters).forEach(([k, v]) => { if (v) qs.set(k, String(v)); });
    return api.get(`/v3/api/orders?${qs}`);
  }, [filters, urlTab]);

  const visibleIds = new Set((orders || []).map((o) => o.id));
  const selectedIds = selection.filter((id) => visibleIds.has(id));
  useEffect(() => { setSelectedIds([]); }, [filters, urlTab]);

  const toggleAll = (checked) => {
    setSelectedIds(checked ? (orders || []).map((o) => o.id) : []);
  };

  const toggleOne = (id) => {
    setSelectedIds((prev) => prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]);
  };

  const exportFile = async (format) => {
    try {
      const qs = new URLSearchParams({ format });
      Object.entries(filters).forEach(([k, v]) => { if (v) qs.set(k, v); });
      await download(`/v3/api/orders/export?${qs}`, `siparisler.${format}`);
      toast(`${format.toUpperCase()} raporu indirildi.`);
    } catch (err) {
      toast.error(err);
    }
  };

  const syncChannels = async () => {
    const res = await api.post('/v3/api/orders/sync');
    toast(`${res.imported} adet sipariş / fatura bağlantısı senkronize edildi.`);
    await reload();
  };

  const bulkInvoice = async () => {
    if (!selectedIds.length) return toast('Önce sipariş seçin.', 'info');
    const res = await api.post('/v3/api/orders/bulk-invoice', { orderIds: selectedIds, submitToApproval: true });
    toast(`${res.count} sipariş için resmi fatura taslağı oluşturuldu.`);
    setSelectedIds([]);
    await reload();
  };

  const bulkCargo = async () => {
    if (!selectedIds.length) return toast('Önce sipariş seçin.', 'info');
    const res = await api.post('/v3/api/orders/bulk-cargo', { orderIds: selectedIds, carrierCode: 'Kargonomi', useKargonomi: true, selectCheapest: true });
    toast(`${res.count} sipariş için Kargonomi gönderisi oluşturuldu.`);
    setSelectedIds([]);
    await reload();
  };

  if (loading && !orders) return <Spinner />;
  if (error) return <Card title="Siparişler yüklenemedi"><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></Card>;

  const isSyncView = urlTab === 'sync-logs' || urlTab === 'failed-imports';
  const rows = isSyncView ? [] : (orders || []);
  const syncRows = isSyncView ? (orders || []).filter((l) => urlTab !== 'failed-imports' || l.status === 'Failed' || (l.httpStatus && l.httpStatus >= 400)) : [];
  const totals = new Map();
  for (const order of rows) {
    const currency = order.currency || 'TRY';
    totals.set(currency, (totals.get(currency) || 0) + Number(order.payableAmount || 0));
  }
  const totalVolume = [...totals].map(([currency, amount]) => fmtMoney(amount, currency)).join(' / ') || fmtMoney(0);

  return (
    <>
      <PageHeader
        icon="bag-check"
        title={urlTab === 'failed-imports' ? 'Hatalı Sipariş Aktarımları' : urlTab === 'sync-logs' ? 'Sipariş Senkronizasyon Geçmişi' : 'Sipariş Yönetimi'}
        subtitle={isSyncView ? `${syncRows.length} entegrasyon kaydı` : `${rows.length} sipariş · Toplam hacim ${totalVolume} · Fatura & Kargo 1-1 uyumlu`}
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <button type="button" className="btn btn-outline-success" onClick={() => exportFile('xlsx')}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
            <button type="button" className="btn btn-outline-danger" onClick={() => exportFile('pdf')}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
            {canManage && (
              <>
                <BusyButton className="btn btn-outline-secondary" onClick={syncChannels}>
                  <i className="bi bi-arrow-repeat me-1" />Kanalları Senkronize Et
                </BusyButton>
                <button type="button" className="btn btn-primary" onClick={() => setShowCreate(true)}>
                  <i className="bi bi-plus-lg me-1" />Manuel Sipariş
                </button>
              </>
            )}
          </div>
        )}
      />

      {(urlTab === 'rules' || urlTab === 'templates' || urlTab === 'statuses') && (
        <OrderCatalogExtensionPanel kind={urlTab === 'templates' ? 'OrderTemplate' : 'OrderRule'} onBack={() => setParams({})} />
      )}

      {isSyncView && (
        <Card title={urlTab === 'failed-imports' ? 'Hatalı Aktarım Kayıtları' : 'Kanal Senkronizasyon Geçmişi'}
          actions={<button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setParams({})}>Siparişlere Dön</button>}
          bodyClass="invoice-table-body">
          {syncRows.length ? (
            <div className="table-responsive">
              <table className="table table-hover align-middle mb-0">
                <thead><tr><th>Zaman</th><th>Entegrasyon</th><th>Olay</th><th>Dış ID</th><th>Durum / HTTP</th><th>Hata</th></tr></thead>
                <tbody>
                  {syncRows.map((l) => (
                    <tr key={l.id}>
                      <td className="small">{fmtDate(l.createdAt)}</td>
                      <td className="fw-semibold small">{l.integrationName}</td>
                      <td className="font-monospace small">{l.eventType}</td>
                      <td className="font-monospace small">{l.externalId || '—'}</td>
                      <td><span className={`badge text-bg-${l.status === 'Failed' ? 'danger' : 'success'}`}>{l.status} {l.httpStatus ? `(${l.httpStatus})` : ''}</span></td>
                      <td className="small text-danger">{l.error || '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : <Empty icon="arrow-repeat" text="Kayıtlı senkronizasyon hareketi bulunamadı." />}
        </Card>
      )}

      {urlTab !== 'rules' && urlTab !== 'templates' && urlTab !== 'statuses' && !isSyncView && (
        <>
          <Card title="Sipariş Filtreleri" className="mb-4">
            <div className="row g-3 align-items-end">
              <div className="col-md-3">
                <label className="form-label small" htmlFor="o-q">Sipariş no, müşteri, mağaza</label>
                <input className="form-control" id="o-q" value={filters.q} onChange={(e) => setFilters((f) => ({ ...f, q: e.target.value }))} placeholder="Ara..." />
              </div>
              <div className="col-md-2">
                <label className="form-label small" htmlFor="o-s">Sipariş Durumu</label>
                <select className="form-select" id="o-s" value={filters.status} onChange={(e) => setFilters((f) => ({ ...f, status: e.target.value }))}>
                  <option value="">Tümü</option>
                  {Object.entries(ORDER_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
                </select>
              </div>
              <div className="col-md-2">
                <label className="form-label small" htmlFor="o-is">Fatura Durumu</label>
                <select className="form-select" id="o-is" value={filters.invoiceStatus} onChange={(e) => setFilters((f) => ({ ...f, invoiceStatus: e.target.value }))}>
                  <option value="">Tümü</option>
                  {Object.entries(INVOICE_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
                </select>
              </div>
              <div className="col-md-2">
                <label className="form-label small" htmlFor="o-fs">Kargo Durumu</label>
                <select className="form-select" id="o-fs" value={filters.fulfillmentStatus} onChange={(e) => setFilters((f) => ({ ...f, fulfillmentStatus: e.target.value }))}>
                  <option value="">Tümü</option>
                  {Object.entries(FULFILL_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
                </select>
              </div>
              <div className="col-md-3 d-flex gap-2">
                <select className="form-select" aria-label="Satış Kanalı" value={filters.channel} onChange={(e) => setFilters((f) => ({ ...f, channel: e.target.value }))}>
                  <option value="">Tüm Kanallar</option>
                  <option value="Manual">Manuel</option>
                  <option value="Marketplace">Pazaryeri</option>
                  <option value="Panel">Panel Fatura</option>
                  <option value="Webhook">Web / E-Ticaret</option>
                </select>
                <button type="button" className="btn btn-outline-secondary" onClick={() => setParams({})}>Temizle</button>
              </div>
            </div>

            {selectedIds.length > 0 && canManage && (
              <div className="mt-3 p-2 rounded border bg-body-tertiary d-flex flex-wrap align-items-center justify-content-between gap-2">
                <span className="small fw-semibold">{selectedIds.length} sipariş seçildi</span>
                <div className="d-flex gap-2">
                  <BusyButton className="btn btn-sm btn-primary" onClick={bulkInvoice}><i className="bi bi-receipt me-1" />Toplu Fatura Kes</BusyButton>
                  <BusyButton className="btn btn-sm btn-dark" onClick={bulkCargo}><i className="bi bi-truck me-1" />Toplu Kargo Oluştur (Kargonomi)</BusyButton>
                </div>
              </div>
            )}
          </Card>

          <Card title="Sipariş Listesi" bodyClass="invoice-table-body">
            {rows.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead>
                    <tr>
                      <th style={{ width: 32 }}>
                        <input className="form-check-input" type="checkbox" aria-label="Tümünü seç"
                          checked={rows.length > 0 && rows.every((o) => selectedIds.includes(o.id))}
                          onChange={(e) => toggleAll(e.target.checked)} />
                      </th>
                      <th>Sipariş No / Kanal</th>
                      <th>Müşteri</th>
                      <th>Sipariş Durumu</th>
                      <th>Fatura</th>
                      <th>Kargo & Teslimat</th>
                      <th className="num">Tutar / Kâr</th>
                      <th>Tarih</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((o) => {
                      const st = ORDER_STATUSES[o.status] || [o.status, 'secondary'];
                      const inv = INVOICE_STATUSES[o.invoiceStatus] || [o.invoiceStatus, 'secondary'];
                      const ful = FULFILL_STATUSES[o.fulfillmentStatus] || [o.fulfillmentStatus, 'secondary'];
                      return (
                        <tr key={o.id}>
                          <td>
                            <input className="form-check-input" type="checkbox" checked={selectedIds.includes(o.id)} onChange={() => toggleOne(o.id)} />
                          </td>
                          <td>
                            <Link className="font-monospace fw-semibold text-decoration-none" to={`/orders/${o.id}`}>{o.orderNumber}</Link>
                            <div className="small text-body-secondary">{o.channel} {o.storeName ? `· ${o.storeName}` : ''}</div>
                          </td>
                          <td>
                            <div className="fw-semibold">{o.customerTitle}</div>
                            <div className="small text-body-secondary font-monospace">{o.customerTaxId || 'Bireysel'}</div>
                          </td>
                          <td><span className={`badge text-bg-${st[1]}`}>{st[0]}</span></td>
                          <td>
                            <span className={`badge text-bg-${inv[1]}`}>{inv[0]}</span>
                            {o.invoiceId && <Link className="d-block small mt-1" to={`/invoices/${o.invoiceId}`}>Faturaya git</Link>}
                          </td>
                          <td>
                            <span className={`badge text-bg-${ful[1]}`}>{ful[0]}</span>
                            {o.cargoShipmentId && <Link className="d-block small mt-1" to="/cargo?tab=shipments">Kargoya git</Link>}
                          </td>
                          <td className="num">
                            <div className="fw-semibold">{fmtMoney(o.payableAmount, o.currency)}</div>
                            <div className={`small ${o.netProfit >= 0 ? 'text-success' : 'text-danger'}`}>Kâr: {fmtMoney(o.netProfit, o.currency)}</div>
                          </td>
                          <td className="small">{fmtDate(o.orderedAt)}</td>
                          <td className="text-end">
                            <div className="btn-group btn-group-sm">
                              <Link className="btn btn-outline-primary" to={`/orders/${o.id}`} title="Bağımsız Detay Sayfası">
                                <i className="bi bi-eye me-1" />Detay
                              </Link>
                              <button type="button" className="btn btn-outline-secondary" onClick={() => setDetailOrder(o)} title="Hızlı İşlem">
                                <i className="bi bi-sliders" />
                              </button>
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="bag-check" text="Filtreye uygun sipariş kaydı bulunamadı." />}
          </Card>
        </>
      )}

      {showCreate && (
        <CreateOrderModal
          onClose={() => setShowCreate(false)}
          onSaved={async () => {
            setShowCreate(false);
            toast('Yeni sipariş kaydedildi.');
            await reload();
          }}
        />
      )}

      {detailOrder && (
        <OrderDetailModal
          order={detailOrder}
          canManage={canManage}
          onClose={() => setDetailOrder(null)}
          onChanged={async () => {
            setDetailOrder(null);
            await reload();
          }}
        />
      )}
    </>
  );
}

function CreateOrderModal({ onClose, onSaved }) {
  const [form, setForm] = useState({
    orderNumber: '',
    channel: 'Manual',
    storeName: 'Merkez Mağaza',
    customerTitle: '',
    customerTaxId: '11111111111',
    customerEmail: '',
    customerPhone: '',
    city: 'İstanbul',
    district: '',
    address: '',
    currency: 'TRY',
    shippingCost: 0,
    paymentMethod: 'Kredi Kartı / Online',
    notes: '',
    items: [{ productCode: '', name: '', quantity: 1, unitCode: 'C62', unitPrice: 0, discountAmount: 0, vatRate: 20 }],
  });
  const [error, setError] = useState(null);

  const updateItem = (idx, key, val) => {
    setForm((f) => ({
      ...f,
      items: f.items.map((it, i) => (i === idx ? { ...it, [key]: val } : it)),
    }));
  };

  const save = async () => {
    setError(null);
    if (!form.customerTitle.trim() || form.items.some((i) => !i.name.trim())) {
      setError({ message: 'Müşteri adı ve en az bir ürün kalemi zorunludur.' });
      return;
    }
    if (form.items.some((i) => !Number.isFinite(Number(i.quantity)) || Number(i.quantity) <= 0)) {
      setError({ message: 'Sipariş miktarı sıfırdan büyük olmalıdır.' });
      return;
    }
    try {
      await api.post('/v3/api/orders', {
        orderNumber: form.orderNumber || null,
        channel: form.channel,
        storeName: form.storeName,
        customerTitle: form.customerTitle,
        customerTaxId: form.customerTaxId || '11111111111',
        customerEmail: form.customerEmail || null,
        customerPhone: form.customerPhone || null,
        shippingAddress: { title: form.customerTitle, city: form.city, district: form.district, address: form.address, postalCode: '', country: 'Türkiye' },
        billingAddress: { title: form.customerTitle, city: form.city, district: form.district, address: form.address, postalCode: '', country: 'Türkiye' },
        currency: form.currency,
        shippingCost: Number(form.shippingCost) || 0,
        paymentMethod: form.paymentMethod,
        paymentStatus: 'Paid',
        items: form.items.map((it) => ({
          productCode: it.productCode || null,
          name: it.name,
          quantity: Number(it.quantity),
          unitCode: it.unitCode,
          unitPrice: Number(it.unitPrice) || 0,
          discountAmount: Number(it.discountAmount) || 0,
          vatRate: it.vatRate == null || it.vatRate === '' ? 20 : Number(it.vatRate),
        })),
        notes: form.notes || null,
      });
      await onSaved();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Modal title="Manuel Sipariş Oluştur" size="xl" scrollable onClose={onClose}
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
          <BusyButton className="btn btn-primary" onClick={save}><i className="bi bi-save me-1" />Siparişi Kaydet</BusyButton>
        </div>
      )}>
      <div className="modal-body">
        <ErrorAlert error={error} />
        <div className="row g-3 mb-3">
          <div className="col-md-4"><label className="form-label" htmlFor="orders-1">Sipariş No (Boş bırakılabilir)</label><input id="orders-1" className="form-control" value={form.orderNumber} onChange={(e) => setForm((f) => ({ ...f, orderNumber: e.target.value }))} /></div>
          <div className="col-md-4"><label className="form-label" htmlFor="orders-2">Müşteri Adı / Unvan *</label><input id="orders-2" className="form-control" value={form.customerTitle} onChange={(e) => setForm((f) => ({ ...f, customerTitle: e.target.value }))} /></div>
          <div className="col-md-4"><label className="form-label" htmlFor="orders-3">VKN / TCKN</label><input id="orders-3" className="form-control font-monospace" maxLength={11} value={form.customerTaxId} onChange={(e) => setForm((f) => ({ ...f, customerTaxId: e.target.value }))} /></div>
          <div className="col-md-4"><label className="form-label" htmlFor="orders-4">E-posta</label><input id="orders-4" className="form-control" value={form.customerEmail} onChange={(e) => setForm((f) => ({ ...f, customerEmail: e.target.value }))} /></div>
          <div className="col-md-4"><label className="form-label" htmlFor="orders-5">Telefon</label><input id="orders-5" className="form-control" value={form.customerPhone} onChange={(e) => setForm((f) => ({ ...f, customerPhone: e.target.value }))} /></div>
          <div className="col-md-4"><label className="form-label" htmlFor="orders-6">İl / İlçe</label>
            <div className="input-group">
              <input id="orders-6" className="form-control" placeholder="İl" value={form.city} onChange={(e) => setForm((f) => ({ ...f, city: e.target.value }))} />
              <input className="form-control" placeholder="İlçe" value={form.district} onChange={(e) => setForm((f) => ({ ...f, district: e.target.value }))} />
            </div>
          </div>
          <div className="col-12"><label className="form-label" htmlFor="orders-7">Teslimat Adresi</label><input id="orders-7" className="form-control" value={form.address} onChange={(e) => setForm((f) => ({ ...f, address: e.target.value }))} /></div>
        </div>
        <h6 className="fw-bold mb-2">Sipariş Kalemleri</h6>
        {form.items.map((it, idx) => (
          <div className="row g-2 mb-2 align-items-end" key={idx}>
            <div className="col-md-2"><label className="form-label small">Ürün Kodu</label><input aria-label="Ürün Kodu" className="form-control form-control-sm" value={it.productCode} onChange={(e) => updateItem(idx, 'productCode', e.target.value)} /></div>
            <div className="col-md-3"><label className="form-label small">Ürün / Hizmet Adı *</label><input aria-label="Ürün / Hizmet Adı" className="form-control form-control-sm" value={it.name} onChange={(e) => updateItem(idx, 'name', e.target.value)} /></div>
            <div className="col-md-2"><label className="form-label small">Miktar</label><input aria-label="Miktar" className="form-control form-control-sm" type="number" min="0.01" step="0.01" value={it.quantity} onChange={(e) => updateItem(idx, 'quantity', e.target.value)} /></div>
            <div className="col-md-2"><label className="form-label small">Birim Fiyat</label><input aria-label="Birim Fiyat" className="form-control form-control-sm" type="number" min="0" step="0.01" value={it.unitPrice} onChange={(e) => updateItem(idx, 'unitPrice', e.target.value)} /></div>
            <div className="col-md-2"><label className="form-label small">KDV %</label>
              <select aria-label="KDV %" className="form-select form-select-sm" value={it.vatRate} onChange={(e) => updateItem(idx, 'vatRate', e.target.value)}>
                {[20, 10, 1, 0].map((v) => <option key={v} value={v}>%{v}</option>)}
              </select>
            </div>
            <div className="col-md-1">
              <button type="button" className="btn btn-sm btn-outline-danger w-100" disabled={form.items.length === 1}
                onClick={() => setForm((f) => ({ ...f, items: f.items.filter((_, i) => i !== idx) }))}><i className="bi bi-trash" /></button>
            </div>
          </div>
        ))}
        <button type="button" className="btn btn-sm btn-outline-primary mt-1"
          onClick={() => setForm((f) => ({ ...f, items: [...f.items, { productCode: '', name: '', quantity: 1, unitCode: UNITS[0][0], unitPrice: 0, discountAmount: 0, vatRate: 20 }] }))}>
          <i className="bi bi-plus-lg me-1" />Satır Ekle
        </button>
      </div>
    </Modal>
  );
}

function OrderDetailModal({ order, canManage, onClose, onChanged }) {
  const toast = useToast();
  const [status, setStatus] = useState(order.status);
  const [fulfill, setFulfill] = useState(order.fulfillmentStatus);

  const createInvoice = async () => {
    const res = await api.post(`/v3/api/orders/${order.id}/invoice`, { submitToApproval: true });
    toast(`Siparişten resmi fatura taslağı üretildi.`);
    if (res.invoiceId) await onChanged();
  };

  const createCargo = async () => {
    const sh = await api.post(`/v3/api/orders/${order.id}/cargo`, { carrierCode: 'Kargonomi', useKargonomi: true, selectCheapest: true });
    toast(`Kargonomi ile gönderi açıldı: ${sh.trackingNumber}`);
    await onChanged();
  };

  const saveStatus = async () => {
    await api.post(`/v3/api/orders/${order.id}/status`, { status, fulfillmentStatus: fulfill });
    toast('Sipariş durumu güncellendi.');
    await onChanged();
  };

  return (
    <Modal title={`Sipariş Detayı — ${order.orderNumber}`} size="lg" onClose={onClose} scrollable
      footer={(
        <div className="modal-footer justify-content-between">
          <div className="d-flex flex-wrap gap-2">
            {order.invoiceId ? (
              <Link className="btn btn-sm btn-outline-primary" to={`/invoices/${order.invoiceId}`}>
                <i className="bi bi-receipt me-1" />Bağlı Faturayı Aç
              </Link>
            ) : canManage && !['Cancelled', 'Returned'].includes(order.status) && (
              <BusyButton className="btn btn-sm btn-primary" onClick={createInvoice}>
                <i className="bi bi-receipt me-1" />Tek Tıkla Faturalandır
              </BusyButton>
            )}
            {order.cargoShipmentId ? (
              <Link className="btn btn-sm btn-outline-dark" to="/cargo?tab=shipments">
                <i className="bi bi-truck me-1" />Kargoyu Görüntüle
              </Link>
            ) : canManage && (
              <BusyButton className="btn btn-sm btn-dark" onClick={createCargo}>
                <i className="bi bi-truck me-1" />Kargonomi ile Gönder
              </BusyButton>
            )}
          </div>
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Kapat</button>
        </div>
      )}>
      <div className="modal-body">
        <div className="row g-3 mb-3 small">
          <div className="col-md-6">
            <div className="p-3 rounded border bg-body-tertiary">
              <div className="text-body-secondary">Müşteri Bilgileri</div>
              <div className="fw-bold fs-6">{order.customerTitle}</div>
              <div>VKN/TCKN: <span className="font-monospace">{order.customerTaxId || '11111111111'}</span></div>
              <div>{order.customerEmail || '—'} · {order.customerPhone || '—'}</div>
            </div>
          </div>
          <div className="col-md-6">
            <div className="p-3 rounded border bg-body-tertiary">
              <div className="text-body-secondary">Teslimat Adresi & Ödeme</div>
              <div>{order.shippingAddress?.address || 'Belirtilmedi'}</div>
              <div>{order.shippingAddress?.city || ''} {order.shippingAddress?.district || ''}</div>
              <div className="mt-1 fw-semibold">{order.paymentMethod || 'Online'} · Toplam: {fmtMoney(order.payableAmount, order.currency)}</div>
            </div>
          </div>
        </div>
        <div className="table-responsive mb-3">
          <table className="table table-sm table-bordered mb-0">
            <thead><tr><th>Ürün</th><th className="num">Miktar</th><th className="num">Birim Fiyat</th><th className="num">KDV</th></tr></thead>
            <tbody>
              {(order.items || []).map((it, idx) => (
                <tr key={idx}>
                  <td>{it.name}</td>
                  <td className="num">{it.quantity}</td>
                  <td className="num">{fmtMoney(it.unitPrice, order.currency)}</td>
                  <td className="num">%{it.vatRate}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {canManage && (
          <div className="row g-2 border-top pt-3 align-items-end">
            <div className="col-md-5">
              <label className="form-label small" htmlFor="orders-13">Sipariş Durumu</label>
              <select id="orders-13" className="form-select form-select-sm" value={status} onChange={(e) => setStatus(e.target.value)}>
                {Object.entries(ORDER_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
              </select>
            </div>
            <div className="col-md-5">
              <label className="form-label small" htmlFor="orders-14">Kargo Durumu</label>
              <select id="orders-14" className="form-select form-select-sm" value={fulfill} onChange={(e) => setFulfill(e.target.value)}>
                {Object.entries(FULFILL_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
              </select>
            </div>
            <div className="col-md-2">
              <BusyButton className="btn btn-sm btn-primary w-100" onClick={saveStatus}>Güncelle</BusyButton>
            </div>
          </div>
        )}
      </div>
    </Modal>
  );
}

function OrderCatalogExtensionPanel({ kind, onBack }) {
  const toast = useToast();
  const [name, setName] = useState('');
  const [desc, setDesc] = useState('');
  const { data: items, loading, reload } = useLoad(() => api.get(`/v3/api/catalog-ext/items/${kind}`), [kind]);
  const title = kind === 'OrderRule' ? 'Otomasyon Kuralları' : 'Sipariş Şablonları';

  const add = async () => {
    if (!name.trim()) return;
    await api.post(`/v3/api/catalog-ext/items/${kind}`, { name, code: kind, data: { description: desc }, isActive: true });
    setName('');
    setDesc('');
    toast('Kayıt eklendi.');
    await reload();
  };

  return (
    <Card title={title} icon="sliders" actions={<button type="button" className="btn btn-sm btn-outline-secondary" onClick={onBack}>Siparişlere Dön</button>}>
      <div className="row g-2 mb-3">
        <div className="col-md-4"><input className="form-control" placeholder="Kural / Şablon adı" value={name} onChange={(e) => setName(e.target.value)} /></div>
        <div className="col-md-6"><input className="form-control" placeholder="Açıklama veya koşul (örn. Onaylanan siparişi Kargonomi'ye aktar)" value={desc} onChange={(e) => setDesc(e.target.value)} /></div>
        <div className="col-md-2"><BusyButton className="btn btn-primary w-100" onClick={add}>Ekle</BusyButton></div>
      </div>
      {loading ? <Spinner /> : (
        <ul className="list-group">
          {(items || []).map((x) => (
            <li key={x.id} className="list-group-item d-flex justify-content-between align-items-center">
              <div><div className="fw-semibold">{x.name}</div><div className="small text-body-secondary">{x.data?.description || ''}</div></div>
              <BusyButton className="btn btn-sm btn-outline-danger" onClick={async () => { await api.del(`/v3/api/catalog-ext/items/${x.id}`); await reload(); }}>Sil</BusyButton>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
