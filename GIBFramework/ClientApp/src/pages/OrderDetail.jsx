import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { api } from '../api.js';
import { fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, ErrorAlert, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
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

const FULFILL_STATUSES = {
  Unfulfilled: ['Kargo Bekliyor', 'secondary'],
  ReadyToShip: ['Kargoya Hazır', 'info'],
  Shipped: ['Kargoya Verildi', 'primary'],
  Delivered: ['Teslim Edildi', 'success'],
  DeliveryFailed: ['Teslim Edilemedi', 'danger'],
};

export const OrderDetail = () => <TenantRequired><OrderDetailView /></TenantRequired>;

function OrderDetailView() {
  const { id } = useParams();
  const session = useSession();
  const toast = useToast();
  const canManage = session.can('OrderManage');

  const { data: order, loading, error, reload } = useLoad(() => api.get(`/v3/api/orders/${id}`), [id]);
  const [status, setStatus] = useState('');
  const [fulfill, setFulfill] = useState('');

  if (loading && !order) return <Spinner />;
  if (error) return <Card title="Sipariş yüklenemedi"><ErrorAlert error={error} /><Link className="btn btn-outline-secondary mt-2" to="/orders">Siparişlere Dön</Link></Card>;
  if (!order) return null;

  const st = ORDER_STATUSES[order.status] || [order.status, 'secondary'];
  const curStatus = status || order.status;
  const curFulfill = fulfill || order.fulfillmentStatus;

  const createInvoice = async () => {
    await api.post(`/v3/api/orders/${order.id}/invoice`, { submitToApproval: true });
    toast('Siparişten resmi fatura taslağı oluşturuldu.');
    await reload();
  };

  const createCargo = async () => {
    const sh = await api.post(`/v3/api/orders/${order.id}/cargo`, { carrierCode: 'Kargonomi', useKargonomi: true, selectCheapest: true });
    toast(`Kargonomi gönderisi oluşturuldu: ${sh.trackingNumber}`);
    await reload();
  };

  const updateStatuses = async () => {
    await api.post(`/v3/api/orders/${order.id}/status`, { status: curStatus, fulfillmentStatus: curFulfill });
    toast('Sipariş durumu ve geçmişi güncellendi.');
    await reload();
  };

  return (
    <>
      <PageHeader
        breadcrumb={[['Siparişler', '/orders'], [order.orderNumber]]}
        icon="bag-check"
        title={`Sipariş ${order.orderNumber}`}
        subtitle={`${order.channel} · ${order.storeName || 'Merkez'} · ${fmtDate(order.orderedAt)}`}
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <span className={`badge text-bg-${st[1]} fs-6 align-self-center`}>{st[0]}</span>
            {order.invoiceId ? (
              <Link className="btn btn-outline-primary" to={`/invoices/${order.invoiceId}`}><i className="bi bi-receipt me-1" />Faturayı Aç</Link>
            ) : canManage && !['Cancelled', 'Returned'].includes(order.status) && (
              <BusyButton className="btn btn-primary" onClick={createInvoice}><i className="bi bi-receipt me-1" />Faturalandır</BusyButton>
            )}
            {order.cargoShipmentId ? (
              <Link className="btn btn-outline-dark" to={`/cargo/shipments/${order.cargoShipmentId}`}><i className="bi bi-truck me-1" />Kargo Detayı</Link>
            ) : canManage && !['Cancelled', 'Returned'].includes(order.status) && (
              <BusyButton className="btn btn-dark" onClick={createCargo}><i className="bi bi-truck me-1" />Kargonomi Gönder</BusyButton>
            )}
          </div>
        )}
      />

      <div className="row g-4 mb-4">
        <div className="col-md-4">
          <Card title="Müşteri & Ödeme" icon="person-vcard">
            <div className="fw-bold fs-6">{order.customerTitle}</div>
            <div className="font-monospace small text-body-secondary mb-2">{order.customerTaxId || '11111111111'}</div>
            <div className="small">{order.customerEmail || '—'}</div>
            <div className="small mb-2">{order.customerPhone || '—'}</div>
            <hr />
            <div className="small"><strong>Ödeme Yöntemi:</strong> {order.paymentMethod || 'Online'}</div>
            <div className="small"><strong>Ödeme Durumu:</strong> {order.paymentStatus || 'Paid'}</div>
          </Card>
        </div>

        <div className="col-md-4">
          <Card title="Teslimat & Fatura Adresi" icon="geo-alt">
            <div className="small fw-semibold">Teslimat Adresi</div>
            <div className="small mb-2">{order.shippingAddress?.address || 'Belirtilmedi'}<br />{order.shippingAddress?.city || ''} {order.shippingAddress?.district || ''}</div>
            <div className="small fw-semibold">Fatura Adresi</div>
            <div className="small">{order.billingAddress?.address || order.shippingAddress?.address || 'Aynı'}</div>
          </Card>
        </div>

        <div className="col-md-4">
          <Card title="Finansal Özet ve Kârlılık" icon="cash-stack">
            <div className="d-flex justify-content-between small mb-1"><span>Ara Toplam</span><strong>{fmtMoney(order.subtotal - order.discountTotal, order.currency)}</strong></div>
            <div className="d-flex justify-content-between small mb-1"><span>KDV Toplamı</span><span>{fmtMoney(order.taxTotal, order.currency)}</span></div>
            <div className="d-flex justify-content-between small mb-1"><span>Kargo Bedeli</span><span>{fmtMoney(order.shippingCost, order.currency)}</span></div>
            <div className="d-flex justify-content-between small mb-1 text-danger"><span>Ürün Maliyeti</span><span>-{fmtMoney(order.costTotal, order.currency)}</span></div>
            <div className="d-flex justify-content-between small mb-1 text-danger"><span>Komisyon Kesintisi</span><span>-{fmtMoney(order.commissionTotal, order.currency)}</span></div>
            {order.refundAmount > 0 && <div className="d-flex justify-content-between small mb-1 text-danger"><span>İade / İptal</span><span>-{fmtMoney(order.refundAmount, order.currency)}</span></div>}
            <hr className="my-2" />
            <div className="d-flex justify-content-between fw-bold mb-1"><span>Ödenecek Toplam</span><span>{fmtMoney(order.payableAmount, order.currency)}</span></div>
            <div className={`d-flex justify-content-between fw-bold ${order.netProfit >= 0 ? 'text-success' : 'text-danger'}`}>
              <span>Net Tahmini Kâr</span><span>{fmtMoney(order.netProfit, order.currency)}</span>
            </div>
          </Card>
        </div>
      </div>

      <div className="row g-4">
        <div className="col-lg-8">
          <Card title="Sipariş Kalemleri" icon="box-seam" bodyClass="invoice-table-body" className="mb-4">
            <div className="table-responsive">
              <table className="table table-hover align-middle mb-0">
                <thead><tr><th>Kod</th><th>Ürün / Hizmet</th><th className="num">Miktar</th><th className="num">Birim Fiyat</th><th className="num">Maliyet</th><th className="num">KDV</th></tr></thead>
                <tbody>
                  {(order.items || []).map((it, idx) => (
                    <tr key={idx}>
                      <td className="font-monospace small">{it.productCode || '—'}</td>
                      <td className="fw-semibold">{it.name}</td>
                      <td className="num">{it.quantity} {it.unitCode}</td>
                      <td className="num">{fmtMoney(it.unitPrice, order.currency)}</td>
                      <td className="num text-body-secondary">{fmtMoney(it.unitCost || 0, order.currency)}</td>
                      <td className="num">%{it.vatRate}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Card>

          <Card title="Sipariş İşlem Geçmişi" icon="clock-history">
            {(order.history || []).length ? (
              <ul className="list-group list-group-flush">
                {order.history.map((h, i) => (
                  <li key={i} className="list-group-item d-flex justify-content-between align-items-start px-0">
                    <div>
                      <div className="fw-semibold small">{h.action} · {h.actor}</div>
                      <div className="small text-body-secondary">{h.description}</div>
                    </div>
                    <span className="small text-body-secondary">{fmtDate(h.at)}</span>
                  </li>
                ))}
              </ul>
            ) : <div className="small text-body-secondary">Sipariş açılış kaydı: {fmtDate(order.createdAt)} · {order.createdBy}</div>}
          </Card>
        </div>

        <div className="col-lg-4">
          {canManage && (
            <Card title="Durum Güncelleme" icon="sliders">
              <div className="mb-3">
                <label className="form-label small" htmlFor="order-detail-1">Sipariş Durumu</label>
                <select id="order-detail-1" className="form-select" disabled={['Cancelled', 'Returned'].includes(order.status)} value={curStatus} onChange={(e) => setStatus(e.target.value)}>
                  {Object.entries(ORDER_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
                </select>
              </div>
              <div className="mb-3">
                <label className="form-label small" htmlFor="order-detail-2">Kargo & Teslimat Durumu</label>
                <select id="order-detail-2" className="form-select" value={curFulfill} onChange={(e) => setFulfill(e.target.value)}>
                  {Object.entries(FULFILL_STATUSES).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
                </select>
              </div>
              <BusyButton className="btn btn-primary w-100" onClick={updateStatuses}><i className="bi bi-check2 me-1" />Durumu Kaydet</BusyButton>
            </Card>
          )}
        </div>
      </div>
    </>
  );
}
