import { Link, useParams } from 'react-router';
import { api } from '../api.js';
import { fmtDate, fmtMoney, UNITS } from '../format.js';
import { Card, Empty, ErrorAlert, PageHeader, Spinner, useLoad } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

export const ProductDetail = () => <TenantRequired><ProductDetailView /></TenantRequired>;

function ProductDetailView() {
  const { id } = useParams();
  const unitLabel = Object.fromEntries(UNITS);

  const { data, loading, error } = useLoad(async () => {
    const [product, movements] = await Promise.all([
      api.get(`/v3/api/products/${id}`),
      api.get('/v3/api/catalog-ext/items/StockMovement').catch(() => []),
    ]);
    const related = (movements || []).filter((m) =>
      (product.code && `${m.name} ${m.code || ''}`.toLowerCase().includes(product.code.toLowerCase()))
      || `${m.name}`.toLowerCase().includes(product.name.toLowerCase()));
    return { product, movements: related };
  }, [id]);

  if (loading && !data) return <Spinner />;
  if (error) {
    return (
      <Card title="Ürün kartı yüklenemedi">
        <ErrorAlert error={error} />
        <Link className="btn btn-outline-secondary mt-2" to="/products">Ürünlere Dön</Link>
      </Card>
    );
  }
  if (!data?.product) return null;

  const { product: p, movements } = data;
  const inclVat = Math.round(Number(p.unitPrice) * (1 + Number(p.vatRate) / 100) * 100) / 100;

  return (
    <>
      <PageHeader
        breadcrumb={[['Ürünler', '/products'], [p.name]]}
        icon="box-seam"
        title={p.name}
        subtitle={`SKU / Kod: ${p.code || '—'} · ${p.isActive ? 'Aktif' : 'Pasif'}`}
        actions={<Link className="btn btn-outline-secondary" to="/products">Ürün Kataloğuna Dön</Link>}
      />

      <div className="row g-4 mb-4">
        <div className="col-lg-6">
          <Card title="Ürün / Hizmet Detayları" icon="info-circle">
            <dl className="row small mb-0">
              <dt className="col-4">Kod / SKU</dt><dd className="col-8 font-monospace fw-semibold">{p.code || '—'}</dd>
              <dt className="col-4">Ad</dt><dd className="col-8 fw-semibold">{p.name}</dd>
              <dt className="col-4">Açıklama</dt><dd className="col-8">{p.description || '—'}</dd>
              <dt className="col-4">Birim</dt><dd className="col-8">{unitLabel[p.unitCode] || p.unitCode} ({p.unitCode})</dd>
              <dt className="col-4">Durum</dt><dd className="col-8">{p.isActive ? <span className="badge text-bg-success">Aktif</span> : <span className="badge text-bg-secondary">Pasif</span>}</dd>
              <dt className="col-4">Oluşturma</dt><dd className="col-8">{fmtDate(p.createdAt)}</dd>
              <dt className="col-4">Güncelleme</dt><dd className="col-8">{fmtDate(p.updatedAt)}</dd>
            </dl>
          </Card>
        </div>

        <div className="col-lg-6">
          <Card title="Fiyatlandırma ve Vergi" icon="percent">
            <dl className="row small mb-0">
              <dt className="col-5">KDV Hariç Birim Fiyat</dt><dd className="col-7 fw-bold">{fmtMoney(p.unitPrice, p.currency)}</dd>
              <dt className="col-5">KDV Oranı</dt><dd className="col-7">%{Number(p.vatRate)}</dd>
              <dt className="col-5">KDV Dahil Fiyat</dt><dd className="col-7 fw-bold text-primary">{fmtMoney(inclVat, p.currency)}</dd>
              <dt className="col-5">KDV İstisna Kodu</dt><dd className="col-7">{p.vatExemptionCode || '—'}</dd>
              <dt className="col-5">Tevkifat Kodu</dt><dd className="col-7">{p.withholdingCode || '—'}</dd>
              <dt className="col-5">Para Birimi</dt><dd className="col-7">{p.currency}</dd>
            </dl>
          </Card>
        </div>
      </div>

      <Card title={`Stok Hareketleri (${movements.length})`} icon="arrow-left-right" bodyClass="invoice-table-body">
        {movements.length ? (
          <div className="table-responsive">
            <table className="table table-hover table-sm align-middle mb-0 small">
              <thead><tr><th>Tarih</th><th>Ürün / SKU</th><th>Tür</th><th>Detay</th></tr></thead>
              <tbody>
                {movements.map((m) => (
                  <tr key={m.id}>
                    <td>{fmtDate(m.updatedAt)}</td>
                    <td className="fw-semibold">{m.name}</td>
                    <td>{m.code || 'Stok'}</td>
                    <td>{m.data?.detail || '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : <Empty icon="arrow-left-right" text="Bu ürüne ait kayıtlı stok hareketi bulunmuyor." />}
      </Card>
    </>
  );
}
