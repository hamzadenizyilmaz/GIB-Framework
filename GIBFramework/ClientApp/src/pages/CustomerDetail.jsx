import { Link, useParams } from 'react-router';
import { api } from '../api.js';
import { fmtDate, fmtMoney } from '../format.js';
import { Card, Empty, ErrorAlert, PageHeader, Spinner, StatusBadge, useLoad } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

export const CustomerDetail = () => <TenantRequired><CustomerDetailView /></TenantRequired>;

function CustomerDetailView() {
  const { id } = useParams();

  const { data, loading, error } = useLoad(async () => {
    const customer = await api.get(`/v3/api/customers/${id}`);
    const [invoicesPage, ledger] = await Promise.all([
      api.get(`/v3/api/invoices/page?customerTaxId=${encodeURIComponent(customer.taxId)}&take=50`),
      api.get(`/v3/api/catalog-ext/ledger?includeBalances=true&customerId=${encodeURIComponent(customer.id)}`),
    ]);
    return {
      customer,
      invoices: invoicesPage?.items || [],
      ledger: ledger.items, balances: ledger.balances,
    };
  }, [id]);

  if (loading && !data) return <Spinner />;
  if (error) {
    return (
      <Card title="Cari kart yüklenemedi">
        <ErrorAlert error={error} />
        <Link className="btn btn-outline-secondary mt-2" to="/customers">Carilere Dön</Link>
      </Card>
    );
  }
  if (!data?.customer) return null;

  const { customer: c, invoices, ledger } = data;
  return (
    <>
      <PageHeader
        breadcrumb={[['Cariler', '/customers'], [c.title]]}
        icon="person-vcard"
        title={c.title}
        subtitle={`VKN / TCKN: ${c.taxId} · ${c.taxOffice || 'Vergi dairesi belirtilmedi'}`}
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <Link className="btn btn-primary" to="/invoices/new"><i className="bi bi-plus-lg me-1" />Fatura Oluştur</Link>
            <Link className="btn btn-outline-secondary" to="/customers">Tüm Cariler</Link>
          </div>
        )}
      />

      <div className="row g-4 mb-4">
        <div className="col-lg-6">
          <Card title="Cari Kart Bilgileri" icon="info-circle">
            <dl className="row small mb-0">
              <dt className="col-4">VKN / TCKN</dt><dd className="col-8 font-monospace fw-semibold">{c.taxId}</dd>
              <dt className="col-4">Unvan</dt><dd className="col-8 fw-semibold">{c.title}</dd>
              <dt className="col-4">Vergi Dairesi</dt><dd className="col-8">{c.taxOffice || '—'}</dd>
              <dt className="col-4">Mükellefiyet</dt><dd className="col-8">{c.regime}</dd>
              <dt className="col-4">e-Fatura</dt><dd className="col-8">{c.isEFaturaRegistered ? <span className="badge text-bg-success">Kayıtlı ({c.eFaturaAlias || 'Varsayılan'})</span> : <span className="badge text-bg-secondary">e-Arşiv</span>}</dd>
              <dt className="col-4">E-posta / Tel</dt><dd className="col-8">{c.email || '—'} · {c.phone || '—'}</dd>
              <dt className="col-4">Adres</dt><dd className="col-8">{[c.neighborhoodName, c.street, c.buildingNumber, c.districtName, c.provinceName, c.country].filter(Boolean).join(' ') || '—'}</dd>
              <dt className="col-4">Notlar</dt><dd className="col-8">{c.notes || '—'}</dd>
            </dl>
          </Card>
        </div>

        <div className="col-lg-6">
          <Card title="Cari Hesap Özeti" icon="cash-stack">
            {data.balances.map(({ currency, debit: totalDebit, credit: totalCredit, net: netBalance }) => (
            <div key={currency} className="row g-3 text-center mb-3">
              <div className="col-4"><div className="p-3 rounded border bg-body-tertiary"><div className="small text-body-secondary">Toplam Borç</div><div className="fw-bold">{fmtMoney(totalDebit, currency)}</div></div></div>
              <div className="col-4"><div className="p-3 rounded border bg-body-tertiary"><div className="small text-body-secondary">Toplam Alacak</div><div className="fw-bold">{fmtMoney(totalCredit, currency)}</div></div></div>
              <div className="col-4"><div className="p-3 rounded border bg-body-tertiary"><div className="small text-body-secondary">Net Bakiye</div><div className={`fw-bold ${netBalance > 0 ? 'text-danger' : 'text-success'}`}>{fmtMoney(netBalance, currency)}</div></div></div>
            </div>
            ))}
            {data.balances.length === 0 && <p>Hesap hareketi bulunamadı.</p>}
            <div className="small text-body-secondary">Özet tüm hareketleri kapsar. Listede {ledger.length} hareket gösteriliyor.</div>
          </Card>
        </div>
      </div>

      <div className="row g-4">
        <div className="col-lg-6">
          <Card title={`Faturalar (${invoices.length})`} icon="receipt" bodyClass="invoice-table-body">
            {invoices.length ? (
              <div className="table-responsive">
                <table className="table table-hover table-sm align-middle mb-0 small">
                  <thead><tr><th>Belge No</th><th>Tarih</th><th>Durum</th><th className="num">Tutar</th></tr></thead>
                  <tbody>
                    {invoices.map((i) => (
                      <tr key={i.id}>
                        <td><Link className="font-monospace fw-semibold text-decoration-none" to={`/invoices/${i.id}`}>{i.documentNumber || i.draftNumber}</Link></td>
                        <td>{fmtDate(i.issueDate)}</td>
                        <td><StatusBadge status={i.status} /></td>
                        <td className="num">{fmtMoney(i.payableAmount, i.currency)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="receipt" text="Bu cariye ait fatura bulunmuyor." />}
          </Card>
        </div>

        <div className="col-lg-6">
          <Card title={`Cari Hesap Hareketleri (${ledger.length})`} icon="journal-text" bodyClass="invoice-table-body">
            {ledger.length ? (
              <div className="table-responsive">
                <table className="table table-hover table-sm align-middle mb-0 small">
                  <thead><tr><th>Tarih</th><th>Tür</th><th>Açıklama</th><th className="num">Borç</th><th className="num">Alacak</th></tr></thead>
                  <tbody>
                    {ledger.map((e) => (
                      <tr key={e.id}>
                        <td>{fmtDate(e.entryDate)}</td>
                        <td>{e.kind}</td>
                        <td>{e.description}</td>
                        <td className="num">{fmtMoney(e.debit, e.currency)}</td>
                        <td className="num">{fmtMoney(e.credit, e.currency)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="journal-text" text="Bu cariye ait hesap hareketi yok." />}
          </Card>
        </div>
      </div>
    </>
  );
}
