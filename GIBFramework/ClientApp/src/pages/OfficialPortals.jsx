import { Link } from 'react-router';
import { api } from '../api.js';
import { Card, Empty, ErrorAlert, PageHeader, Spinner, useLoad } from '../components/ui.jsx';
import { fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';

/** GİB e-Arşiv, e-Fatura ve E-İmza bağlantılarını tek sistem içinde birleştiren merkez. */
export function OfficialPortals() {
  const session = useSession();
  const tenantId = session.tenant?.id;
  const { data, error, loading } = useLoad(async () => {
    const [approved, signing] = await Promise.all([
      tenantId && session.can('InvoiceRead') ? api.get('/v3/api/invoices/page?status=Approved&take=20') : null,
      tenantId && session.can('InvoiceRead') ? api.get('/v3/api/invoices/page?status=Signing&take=20') : null,
    ]);
    return { waiting: [...(signing?.items || []).filter((i) => i.issuanceChannel === 'GibPortal'), ...(approved?.items || [])] };
  }, [tenantId]);

  if (loading && !data) return <Spinner />;
  return (
    <>
      <PageHeader icon="bank" title="GİB Bağlantı Merkezi" subtitle="Tüm e-Arşiv, e-Fatura ve E-İmza / Mali Mühür işlemlerini harici portala gitmeden doğrudan sistem içinde yönetin." />
      <ErrorAlert error={error} />
      {data && (
        <>
          <div className="row g-3 mb-4">
            <div className="col-md-4">
              <Card title="GİB e-Arşiv Portal" icon="archive" className="h-100">
                <p className="small text-body-secondary">e-Arşiv oturumunu bağlayın, faturaları doğrudan sistem içinden GİB’e gönderin ve SMS ile imzalayın.</p>
                <Link className="btn btn-primary btn-sm" to="/gib-portal">e-Arşiv Bağlantısını Aç</Link>
              </Card>
            </div>
            <div className="col-md-4">
              <Card title="GİB e-Fatura Portal" icon="patch-check" className="h-100">
                <p className="small text-body-secondary">e-Fatura oturumunu bağlayın, taslak oluşturun, Mali Mühür ile sistem içinden onaylayıp gönderin.</p>
                <Link className="btn btn-primary btn-sm" to="/efatura-portal">e-Fatura Bağlantısını Aç</Link>
              </Card>
            </div>
            <div className="col-md-4">
              <Card title="E-İmza / Mali Mühür" icon="usb-symbol" className="h-100">
                <p className="small text-body-secondary">USB Mali Mühür, E-İmza (NES), Yerel PC Köprüsü veya PFX sertifikanızı doğrudan sistemde bağlayın.</p>
                <Link className="btn btn-success btn-sm" to="/settings/certificate">E-İmza / Mali Mühür’ü Aç</Link>
              </Card>
            </div>
          </div>
          <Card title="GİB’e gönderilmeyi / imzalanmayı bekleyen faturalar" icon="hourglass-split">
            {data.waiting.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead><tr><th scope="col">Fatura</th><th scope="col">Alıcı</th><th scope="col">Tarih</th><th scope="col" className="text-end">Tutar</th><th scope="col"><span className="visually-hidden">İşlem</span></th></tr></thead>
                  <tbody>
                    {data.waiting.map((i) => (
                      <tr key={i.id}>
                        <td className="font-monospace small">{i.documentNumber || i.draftNumber}</td>
                        <td>{i.customerTitle}</td>
                        <td>{fmtDate(i.issueDate)}</td>
                        <td className="text-end">{fmtMoney(i.payableAmount, i.currency)}</td>
                        <td className="text-end"><Link className="btn btn-sm btn-outline-primary" to={`/invoices/${i.id}`}>Faturayı aç</Link></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="check2-circle">Bekleyen onaylı fatura yok.</Empty>}
          </Card>
        </>
      )}
    </>
  );
}
