import { Link } from 'react-router';
import { api } from '../api.js';
import { Card, Empty, ErrorAlert, PageHeader, Spinner, useLoad } from '../components/ui.jsx';
import { fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';

export function PortalClosed() {
  const session = useSession();
  const tenantId = session.tenant?.id;
  const canRead = Boolean(tenantId) && session.can('InvoiceRead');
  const { data, error, loading } = useLoad(async () => {
    if (!canRead) return [];
    const [approved, signing] = await Promise.all([
      api.get('/v3/api/invoices/page?status=Approved&take=20'),
      api.get('/v3/api/invoices/page?status=Signing&take=20'),
    ]);
    return [...signing.items.filter((i) => i.issuanceChannel === 'GibPortal'), ...approved.items];
  }, [tenantId, canRead]);

  return (
    <>
      <PageHeader icon="bank" title="GİB portal bağlantısı kapalı" subtitle="e-Arşiv ve e-Fatura portal işlemleri bu sunucuda kullanılamıyor" />
      <div className="alert alert-warning" role="status">
        <p className="mb-2">Bağlantı sistem ayarlarından kapatılmış. Açılana kadar bu ekrandan oturum açılamaz, taslak gönderilemez ve belge listelenemez.</p>
        {session.can('PlatformAdmin') ? (
          <Link className="btn btn-primary btn-sm" to="/settings/system-settings">Sistem ayarlarını aç</Link>
        ) : (
          <p className="mb-0">Açılması için platform yöneticinize başvurun. Bu sırada belgenizi GİB’in resmî portalında düzenleyip imzalı XML dosyasını fatura ekranından içe aktarabilirsiniz.</p>
        )}
      </div>
      <ErrorAlert error={error} />
      {canRead && (loading && !data ? <Spinner /> : data && (
        <Card title="GİB’e gönderilmeyi veya imzalanmayı bekleyen faturalar" icon="hourglass-split">
          {data.length ? (
            <div className="table-responsive">
              <table className="table table-hover align-middle mb-0">
                <thead><tr><th scope="col">Fatura</th><th scope="col">Alıcı</th><th scope="col">Tarih</th><th scope="col" className="text-end">Tutar</th><th scope="col"><span className="visually-hidden">İşlem</span></th></tr></thead>
                <tbody>
                  {data.map((i) => (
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
          ) : <Empty icon="check2-circle">Bekleyen fatura yok.</Empty>}
        </Card>
      ))}
    </>
  );
}
