import { Link, useParams } from 'react-router';
import { api } from '../api.js';
import { fmtDate, fmtReturnStatus } from '../format.js';
import { Card, ErrorAlert, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

export const ReturnCodeDetail = () => <TenantRequired><ReturnCodeDetailView /></TenantRequired>;

function ReturnCodeDetailView() {
  const { id } = useParams();
  const toast = useToast();
  const { data: rc, loading, error } = useLoad(() => api.get(`/v3/api/cargo/returns/${id}`), [id]);

  if (loading && !rc) return <Spinner />;
  if (error) {
    return (
      <Card title="İade kodu yüklenemedi">
        <ErrorAlert error={error} />
        <Link className="btn btn-outline-secondary mt-2" to="/cargo?tab=returns">İade Kodlarına Dön</Link>
      </Card>
    );
  }
  if (!rc) return null;

  const isExpired = rc.expiresAt && new Date(rc.expiresAt) < new Date();

  return (
    <>
      <PageHeader
        breadcrumb={[['Kargo', '/cargo?tab=returns'], ['İade Kodları', '/cargo?tab=returns'], [rc.returnCode]]}
        icon="qr-code"
        title={`İade Kodu — ${rc.returnCode}`}
        subtitle={`${rc.carrierName} · ${rc.customerName}`}
        actions={(
          <div className="d-flex gap-2">
            <button type="button" className="btn btn-primary" onClick={async () => {
              await navigator.clipboard?.writeText(rc.returnCode);
              toast('İade kodu panoya kopyalandı.');
            }}>
              <i className="bi bi-clipboard me-1" />Kodu Kopyala
            </button>
            <Link className="btn btn-outline-secondary" to="/cargo?tab=returns">Listeye Dön</Link>
          </div>
        )}
      />

      <div className="row g-4">
        <div className="col-lg-6">
          <Card title="İade Kodu Bilgileri" icon="arrow-return-left">
            <div className="p-3 mb-3 rounded border bg-body-tertiary text-center">
              <div className="small text-body-secondary">MÜŞTERİ İADE KODU</div>
              <div className="fs-4 font-monospace fw-bold">{rc.returnCode}</div>
            </div>
            <dl className="row small mb-0">
              <dt className="col-4">Taşıyıcı</dt><dd className="col-8 fw-semibold">{rc.carrierName} ({rc.carrierCode})</dd>
              <dt className="col-4">Durum</dt><dd className="col-8"><span className={`badge text-bg-${isExpired ? 'secondary' : 'success'}`}>{isExpired ? 'Süresi Doldu' : fmtReturnStatus(rc.status)}</span></dd>
              <dt className="col-4">Son Geçerlilik</dt><dd className="col-8">{fmtDate(rc.expiresAt)}</dd>
              <dt className="col-4">Oluşturan</dt><dd className="col-8">{rc.createdBy}</dd>
              <dt className="col-4">Oluşturma</dt><dd className="col-8">{fmtDate(rc.createdAt)}</dd>
            </dl>
          </Card>
        </div>

        <div className="col-lg-6">
          <Card title="Müşteri ve İlişkili Kayıtlar" icon="person">
            <dl className="row small mb-3">
              <dt className="col-4">Müşteri</dt><dd className="col-8 fw-semibold">{rc.customerName}</dd>
              <dt className="col-4">Telefon</dt><dd className="col-8">{rc.customerPhone || '—'}</dd>
              <dt className="col-4">İade Nedeni</dt><dd className="col-8">{rc.reason || '—'}</dd>
            </dl>
            <div className="d-flex flex-wrap gap-2">
              {rc.shipmentId && <Link className="btn btn-sm btn-outline-primary" to={`/cargo/shipments/${rc.shipmentId}`}><i className="bi bi-truck me-1" />İlişkili Gönderiyi Aç</Link>}
              {rc.orderId && <Link className="btn btn-sm btn-outline-primary" to={`/orders/${rc.orderId}`}><i className="bi bi-bag me-1" />İlişkili Siparişi Aç</Link>}
            </div>
          </Card>
        </div>
      </div>
    </>
  );
}
