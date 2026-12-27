import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtAuditAction, fmtAuditResult, fmtDate, fmtMoney } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const STATUS_TONE = {
  'Taslak': 'secondary',
  'Hazırlanıyor': 'secondary',
  'Kargoya Verildi': 'primary',
  'Transfer Merkezinde': 'info',
  'Yolda': 'info',
  'Dağıtımda': 'warning',
  'Teslim Edildi': 'success',
  'İade Sürecinde': 'danger',
  'İptal Edildi': 'dark',
};

const STATUS_STEPS = ['Hazırlanıyor', 'Kargoya Verildi', 'Transfer Merkezinde', 'Dağıtımda', 'Teslim Edildi'];

export const ShipmentDetail = () => <TenantRequired><ShipmentDetailView /></TenantRequired>;

function ShipmentDetailView() {
  const { id } = useParams();
  const session = useSession();
  const toast = useToast();
  const canManage = session.can('CargoManage');
  const canAudit = session.can('AuditRead');

  const { data: shipment, loading, error, reload } = useLoad(() => api.get(`/v3/api/cargo/shipments/${id}`), [id]);
  const auditLoad = useLoad(
    () => (canAudit ? api.get(`/v3/api/audit/events?entityId=${encodeURIComponent(id)}&take=30`).catch(() => []) : Promise.resolve([])),
    [id, canAudit],
  );

  const [labelPreviewUrl, setLabelPreviewUrl] = useState(null);
  const [labelError, setLabelError] = useState(null);
  const [moveModal, setMoveModal] = useState(false);
  const [moveStatus, setMoveStatus] = useState('Kargoya Verildi');
  const [moveLoc, setMoveLoc] = useState('');
  const [moveDesc, setMoveDesc] = useState('');
  const [cancelModal, setCancelModal] = useState(false);
  const [cancelReason, setCancelReason] = useState('Gönderici talebi');
  const [confirmCarrier, setConfirmCarrier] = useState('');

  useEffect(() => () => {
    if (labelPreviewUrl) URL.revokeObjectURL(labelPreviewUrl);
  }, [labelPreviewUrl]);

  if (loading && !shipment) return <Spinner />;
  if (error) {
    return (
      <Card title="Kargo gönderisi yüklenemedi">
        <ErrorAlert error={error} />
        <Link className="btn btn-outline-secondary mt-2" to="/cargo?tab=shipments">Gönderilere Dön</Link>
      </Card>
    );
  }
  if (!shipment) return null;

  const isTerminal = ['Teslim Edildi', 'İptal Edildi'].includes(shipment.status);
  const isDraft = shipment.status === 'Taslak';

  const openLabelPreview = async (refresh = false) => {
    setLabelError(null);
    try {
      const qs = refresh ? '?refresh=true' : '';
      const { blob } = await api.blob(`/v3/api/cargo/shipments/${shipment.id}/label${qs}`);
      if (labelPreviewUrl) URL.revokeObjectURL(labelPreviewUrl);
      setLabelPreviewUrl(URL.createObjectURL(blob));
      if (refresh) {
        toast('Resmi taşıyıcı PDF etiketi yenilendi.');
        await reload();
      }
    } catch (err) {
      setLabelError(err);
      toast.error(err);
    }
  };

  const downloadLabel = async () => {
    setLabelError(null);
    try {
      await download(`/v3/api/cargo/shipments/${shipment.id}/label`, `kargo-etiket-${shipment.trackingNumber || shipment.id}.pdf`);
      toast('Resmi PDF kargo etiketi indirildi.');
    } catch (err) {
      setLabelError(err);
      toast.error(err);
    }
  };

  const printLabel = async () => {
    setLabelError(null);
    try {
      const { blob } = await api.blob(`/v3/api/cargo/shipments/${shipment.id}/label`);
      const url = URL.createObjectURL(blob);
      const iframe = document.createElement('iframe');
      iframe.style.display = 'none';
      iframe.src = url;
      document.body.appendChild(iframe);
      iframe.onload = () => {
        iframe.contentWindow?.focus();
        iframe.contentWindow?.print();
        setTimeout(() => {
          URL.revokeObjectURL(url);
          iframe.remove();
        }, 60000);
      };
    } catch (err) {
      setLabelError(err);
      toast.error(err);
    }
  };

  const syncTracking = async () => {
    try {
      await api.post(`/v3/api/cargo/shipments/${shipment.id}/sync`);
      toast('Taşıyıcı takip durumu senkronize edildi.');
      await reload();
      await auditLoad.reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const sendNotification = async () => {
    try {
      const res = await api.post(`/v3/api/cargo/shipments/${shipment.id}/notify`, {});
      if (res.smsSent || res.emailSent) toast(res.message || 'Alıcıya SMS / E-posta bildirimi gönderildi.');
      else toast(res.message || 'SMS / E-posta gönderilemedi.', 'warning');
      await reload();
      await auditLoad.reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const confirmDraft = async () => {
    try {
      await api.post(`/v3/api/cargo/shipments/${shipment.id}/confirm`, {
        providerId: confirmCarrier || null,
        selectCheapest: !confirmCarrier,
      });
      toast('Kargonomi gönderisi onaylandı ve takip bilgileri alındı.');
      await reload();
      await auditLoad.reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const submitCancel = async () => {
    try {
      await api.post(`/v3/api/cargo/shipments/${shipment.id}/cancel`, { reason: cancelReason || 'Kullanıcı talebi' });
      setCancelModal(false);
      toast('Gönderi iptal edildi.');
      await reload();
      await auditLoad.reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const submitMove = async () => {
    try {
      await api.post(`/v3/api/cargo/shipments/${shipment.id}/status`, {
        status: moveStatus,
        location: moveLoc || shipment.receiverCity,
        description: moveDesc || moveStatus,
      });
      setMoveModal(false);
      setMoveLoc('');
      setMoveDesc('');
      toast('Kargo hareketi eklendi.');
      await reload();
      await auditLoad.reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const availableQuotes = (shipment.quotes || []).filter((q) => q.available !== false);

  return (
    <>
      <PageHeader
        breadcrumb={[['Kargo', '/cargo?tab=shipments'], [`Gönderi ${shipment.trackingNumber || shipment.externalShipmentId || shipment.id.slice(0, 8)}`]]}
        icon="truck"
        title={`Kargo Gönderisi | ${shipment.trackingNumber || (isDraft ? 'Taslak' : 'Bekleniyor')}`}
        subtitle={`${shipment.carrierName} | ${shipment.aggregator === 'Kargonomi' ? 'Kargonomi' : 'Doğrudan Taşıyıcı API'} | ${fmtDate(shipment.createdAt)}`}
        actions={(
          <div className="d-flex flex-wrap gap-2 align-items-center">
            <span className={`badge text-bg-${STATUS_TONE[shipment.status] || 'secondary'} fs-6`}>{shipment.status}</span>
            {shipment.trackingUrl && (
              <a className="btn btn-outline-success" href={shipment.trackingUrl} target="_blank" rel="noopener noreferrer">
                <i className="bi bi-box-arrow-up-right me-1" />Taşıyıcıda Takip Et
              </a>
            )}
            {canManage && !isDraft && shipment.status !== 'İptal Edildi' && (
              <BusyButton className="btn btn-outline-primary" onClick={sendNotification}>
                <i className="bi bi-send me-1" />SMS / E-posta Gönder
              </BusyButton>
            )}
            {canManage && !isTerminal && !isDraft && (
              <BusyButton className="btn btn-outline-info" onClick={syncTracking}>
                <i className="bi bi-arrow-repeat me-1" />Takibi Senkronize Et
              </BusyButton>
            )}
            <BusyButton className="btn btn-outline-secondary" onClick={() => openLabelPreview(false)}>
              <i className="bi bi-file-earmark-pdf me-1" />Etiket Önizle
            </BusyButton>
            <BusyButton className="btn btn-primary" onClick={downloadLabel}>
              <i className="bi bi-download me-1" />Etiket İndir
            </BusyButton>
            <BusyButton className="btn btn-outline-dark" onClick={printLabel}>
              <i className="bi bi-printer me-1" />Yazdır
            </BusyButton>
          </div>
        )}
      />

      {shipment.providerError && (
        <div className="alert alert-danger mb-4">
          <div className="fw-semibold"><i className="bi bi-exclamation-triangle me-2" />Taşıyıcı Entegrasyon Hatası</div>
          <div className="small mt-1">{shipment.providerError}</div>
        </div>
      )}

      {isDraft && canManage && (
        <Card title="Taslak Gönderi — Kargonomi Fiyat Onayı" icon="check2-circle" className="mb-4 border-primary">
          <div className="row g-3 align-items-end">
            <div className="col-md-7">
              <label className="form-label small" htmlFor="confirm-prov">Onaylanacak Taşıyıcı</label>
              <select className="form-select" id="confirm-prov" value={confirmCarrier} onChange={(e) => setConfirmCarrier(e.target.value)}>
                <option value="">En avantajlı (ucuz) canlı teklifi otomatik seç</option>
                {availableQuotes.map((q) => (
                  <option key={q.providerId || q.carrierCode} value={q.providerId}>
                    {q.carrierName} — {q.priceInclVat != null ? fmtMoney(q.priceInclVat, q.currency) : 'Fiyat yok'}
                  </option>
                ))}
              </select>
            </div>
            <div className="col-md-5 d-flex gap-2">
              <BusyButton className="btn btn-primary" onClick={confirmDraft}>
                <i className="bi bi-check-lg me-1" />Fiyatı Onayla & Barkod Üret
              </BusyButton>
              <button type="button" className="btn btn-outline-danger" onClick={() => setCancelModal(true)}>İptal Et</button>
            </div>
          </div>
        </Card>
      )}

      <div className="row g-4 mb-4">
        <div className="col-lg-4">
          <Card title="1. Genel Bilgiler" icon="info-circle">
            <dl className="row small mb-0">
              <dt className="col-5">Gönderi ID</dt><dd className="col-7 font-monospace text-break">{shipment.id}</dd>
              <dt className="col-5">Entegrasyon</dt><dd className="col-7">{shipment.aggregator === 'Kargonomi' ? 'Kargonomi' : 'Doğrudan API'}</dd>
              <dt className="col-5">Taşıyıcı</dt><dd className="col-7 fw-semibold">{shipment.carrierName} <span className="text-body-secondary">({shipment.carrierCode})</span></dd>
              <dt className="col-5">Uzak Gönderi ID</dt><dd className="col-7 font-monospace">{shipment.externalShipmentId || '—'}</dd>
              <dt className="col-5">Takip Numarası</dt><dd className="col-7 font-monospace fw-bold">{shipment.trackingNumber || 'Henüz atanmadı'}</dd>
              <dt className="col-5">Barkod</dt><dd className="col-7 font-monospace">{shipment.barcode || '—'}</dd>
              <dt className="col-5">Durum</dt><dd className="col-7"><span className={`badge text-bg-${STATUS_TONE[shipment.status] || 'secondary'}`}>{shipment.status}</span></dd>
              {shipment.remoteStatus && <><dt className="col-5">Uzak Durum</dt><dd className="col-7 font-monospace">{shipment.remoteStatus}</dd></>}
              <dt className="col-5">Oluşturan</dt><dd className="col-7">{shipment.createdBy}</dd>
              <dt className="col-5">Oluşturma</dt><dd className="col-7">{fmtDate(shipment.createdAt)}</dd>
              <dt className="col-5">Son Güncelleme</dt><dd className="col-7">{fmtDate(shipment.updatedAt)}</dd>
            </dl>
            {(shipment.orderId || shipment.invoiceId) && (
              <div className="d-flex flex-wrap gap-2 mt-3 pt-2 border-top">
                {shipment.orderId && <Link className="btn btn-sm btn-outline-primary" to={`/orders/${shipment.orderId}`}><i className="bi bi-bag me-1" />Siparişi Aç</Link>}
                {shipment.invoiceId && <Link className="btn btn-sm btn-outline-primary" to={`/invoices/${shipment.invoiceId}`}><i className="bi bi-receipt me-1" />Faturayı Aç</Link>}
              </div>
            )}
          </Card>
        </div>

        <div className="col-lg-4">
          <Card title="2. Gönderici Bilgileri" icon="building">
            <dl className="row small mb-0">
              <dt className="col-4">Gönderici</dt><dd className="col-8 fw-semibold">{shipment.senderName || 'Varsayılan Firma / Depo'}</dd>
              <dt className="col-4">Telefon</dt><dd className="col-8">{shipment.senderPhone || '—'}</dd>
              <dt className="col-4">İl / İlçe</dt><dd className="col-8">{shipment.senderCity || '—'}{shipment.senderDistrict ? ` / ${shipment.senderDistrict}` : ''}</dd>
              <dt className="col-4">Adres</dt><dd className="col-8">{shipment.senderAddress || '—'}</dd>
            </dl>
          </Card>
          <Card title="4. Paket ve Ölçü Bilgileri" icon="box-seam" className="mt-4">
            <div className="row text-center g-2">
              <div className="col-4"><div className="p-2 rounded border bg-body-tertiary"><div className="small text-body-secondary">Paket</div><div className="fw-bold">{shipment.packageCount} Koli</div></div></div>
              <div className="col-4"><div className="p-2 rounded border bg-body-tertiary"><div className="small text-body-secondary">Ağırlık</div><div className="fw-bold">{shipment.weightKg} kg</div></div></div>
              <div className="col-4"><div className="p-2 rounded border bg-body-tertiary"><div className="small text-body-secondary">Desi</div><div className="fw-bold">{shipment.desi}</div></div></div>
            </div>
          </Card>
        </div>

        <div className="col-lg-4">
          <Card title="3. Alıcı Bilgileri" icon="person">
            <dl className="row small mb-0">
              <dt className="col-4">Alıcı</dt><dd className="col-8 fw-semibold">{shipment.receiverName}</dd>
              <dt className="col-4">Telefon</dt><dd className="col-8">{shipment.receiverPhone || '—'}</dd>
              <dt className="col-4">E-posta</dt><dd className="col-8">{shipment.receiverEmail || '—'}</dd>
              <dt className="col-4">İl / İlçe</dt><dd className="col-8">{shipment.receiverCity}{shipment.receiverDistrict ? ` / ${shipment.receiverDistrict}` : ''}</dd>
              <dt className="col-4">Açık Adres</dt><dd className="col-8">{shipment.receiverAddress}</dd>
              <dt className="col-4">Bildirim</dt>
              <dd className="col-8">
                {shipment.notificationSentAt
                  ? <span className="badge text-bg-success">SMS / E-posta Gönderildi ({fmtDate(shipment.notificationSentAt)})</span>
                  : <span className="badge text-bg-secondary">Henüz gönderilmedi</span>}
              </dd>
            </dl>
          </Card>
          <Card title="6. Finansal Özet" icon="cash-stack" className="mt-4">
            <dl className="row small mb-0">
              <dt className="col-6">Teklif Tutarı</dt><dd className="col-6 text-end fw-semibold">{fmtMoney(shipment.quotedPrice, shipment.currency)}</dd>
              <dt className="col-6">Onaylı Tutar</dt><dd className="col-6 text-end fw-semibold">{shipment.confirmedPrice != null ? fmtMoney(shipment.confirmedPrice, shipment.currency) : '—'}</dd>
              <dt className="col-6">Gerçekleşen Maliyet</dt><dd className="col-6 text-end fw-semibold">{shipment.actualCost != null ? fmtMoney(shipment.actualCost, shipment.currency) : '—'}</dd>
              <dt className="col-6">Para Birimi</dt><dd className="col-6 text-end">{shipment.currency}</dd>
            </dl>
          </Card>
        </div>
      </div>

      {/* 7. Etiketler & Belgeler + 8. İptal & İade */}
      <div className="row g-4 mb-4">
        <div className="col-lg-7">
          <Card
            title="7. Resmi Kargo Etiketi ve Belgeler"
            icon="upc-scan"
            actions={canManage && !isDraft && (
              <BusyButton className="btn btn-sm btn-outline-primary" onClick={() => openLabelPreview(true)}>
                <i className="bi bi-arrow-clockwise me-1" />Taşıyıcıdan Etiketi Yenile
              </BusyButton>
            )}>
            <ErrorAlert error={labelError} />
            <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3 small">
              <div>
                <span className="me-3"><strong>Format:</strong> {shipment.labelFormat} ({shipment.labelMimeType || 'application/pdf'})</span>
                <span className="me-3"><strong>Etiket Durumu:</strong> {shipment.hasLabel ? <span className="badge text-bg-success">Resmi PDF Hazır</span> : <span className="badge text-bg-warning">Henüz Çekilmedi</span>}</span>
                {shipment.labelFetchedAt && <span><strong>Son Çekim:</strong> {fmtDate(shipment.labelFetchedAt)}</span>}
              </div>
              <div className="btn-group btn-group-sm">
                <BusyButton className="btn btn-outline-secondary" onClick={() => openLabelPreview(false)}>Önizle</BusyButton>
                <BusyButton className="btn btn-outline-primary" onClick={downloadLabel}>PDF İndir</BusyButton>
                <BusyButton className="btn btn-outline-dark" onClick={printLabel}>Yazdır</BusyButton>
              </div>
            </div>
            {labelPreviewUrl ? (
              <iframe title="Resmi Kargo Etiketi PDF" src={labelPreviewUrl} className="w-100 rounded border" style={{ height: 480 }} />
            ) : (
              <div className="p-4 text-center rounded border bg-body-tertiary small text-body-secondary">
                Taşıyıcı tarafından üretilmiş resmi PDF etiketi görüntülemek için <strong>Önizle</strong> veya <strong>Taşıyıcıdan Etiketi Yenile</strong> düğmesine tıklayın.
              </div>
            )}
          </Card>
        </div>

        <div className="col-lg-5">
          <Card
            title="5. Takip ve Hareket Geçmişi"
            icon="signpost-split"
            actions={canManage && !isTerminal && (
              <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => setMoveModal(true)}>
                <i className="bi bi-plus-lg me-1" />Hareket Ekle
              </button>
            )}>
            {shipment.history?.length ? (
              <ul className="list-group list-group-flush small">
                {[...shipment.history].reverse().map((m, idx) => (
                  <li className="list-group-item px-0" key={`${m.at}-${idx}`}>
                    <div className="d-flex justify-content-between">
                      <strong>{m.status}</strong>
                      <span className="text-body-secondary">{fmtDate(m.at)}</span>
                    </div>
                    <div className="text-body-secondary">{m.location} | {m.description}</div>
                  </li>
                ))}
              </ul>
            ) : <Empty icon="signpost-split" text="Henüz hareket kaydı yok." />}
          </Card>

          <Card title="8. İptal ve İade İşlemleri" icon="arrow-return-left" className="mt-4">
            {shipment.cancellationReason && (
              <div className="alert alert-secondary small mb-3">
                <strong>İptal Nedeni:</strong> {shipment.cancellationReason}
              </div>
            )}
            <div className="d-flex flex-wrap gap-2">
              {canManage && !isTerminal && (
                <button type="button" className="btn btn-outline-danger btn-sm" onClick={() => setCancelModal(true)}>
                  <i className="bi bi-x-circle me-1" />Gönderiyi İptal Et
                </button>
              )}
              {canManage && (
                <Link className="btn btn-outline-secondary btn-sm" to="/cargo?tab=create-return">
                  <i className="bi bi-qr-code me-1" />İade Kodu Oluştur
                </Link>
              )}
              <Link className="btn btn-outline-secondary btn-sm" to="/cargo?tab=shipments">
                <i className="bi bi-arrow-left me-1" />Tüm Gönderiler
              </Link>
            </div>
          </Card>
        </div>
      </div>

      {/* Karşılaştırma Teklifleri ve 9. Denetim Geçmişi */}
      <div className="row g-4">
        {shipment.quotes?.length > 0 && (
          <div className="col-lg-6">
            <Card title="Alınan Taşıyıcı Teklifleri" icon="calculator" bodyClass="invoice-table-body">
              <div className="table-responsive">
                <table className="table table-sm align-middle mb-0 small">
                  <thead><tr><th>Taşıyıcı</th><th>Durum</th><th className="num">KDV Hariç</th><th className="num">KDV Dahil</th></tr></thead>
                  <tbody>
                    {shipment.quotes.map((q, i) => (
                      <tr key={`${q.carrierCode}-${i}`} className={q.cheapest ? 'table-success' : ''}>
                        <td className="fw-semibold">{q.carrierName}</td>
                        <td>{q.available === false ? <span className="text-body-secondary">{q.unavailableReason || 'Hizmet dışı'}</span> : 'Uygun'}</td>
                        <td className="num">{q.priceExclVat != null ? fmtMoney(q.priceExclVat, q.currency) : '—'}</td>
                        <td className="num fw-semibold">{q.priceInclVat != null ? fmtMoney(q.priceInclVat, q.currency) : '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </Card>
          </div>
        )}

        <div className={shipment.quotes?.length > 0 ? 'col-lg-6' : 'col-12'}>
          <Card title="9. Denetim ve Entegrasyon Kayıtları" icon="shield-check" bodyClass="invoice-table-body">
            {auditLoad.loading ? <Spinner /> : (auditLoad.data || []).length ? (
              <div className="table-responsive">
                <table className="table table-sm align-middle mb-0 small">
                  <thead><tr><th>Tarih</th><th>Kullanıcı</th><th>İşlem</th><th>Sonuç</th></tr></thead>
                  <tbody>
                    {auditLoad.data.map((ev) => {
                      const res = fmtAuditResult(ev.result);
                      return (
                        <tr key={ev.sequence}>
                          <td>{fmtDate(ev.timestampUtc)}</td>
                          <td className="font-monospace">{ev.userId || 'Sistem'}</td>
                          <td>{fmtAuditAction(ev.action)}</td>
                          <td><span className={`badge text-bg-${res.tone}`}>{res.label}</span></td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="shield-check" text="Bu gönderi için denetim kaydı bulunamadı." />}
          </Card>
        </div>
      </div>

      {moveModal && (
        <Modal title="Manuel Kargo Hareketi Ekle" size="md" onClose={() => setMoveModal(false)}
          footer={(
            <div className="modal-footer">
              <button type="button" className="btn btn-outline-secondary" onClick={() => setMoveModal(false)}>Vazgeç</button>
              <BusyButton className="btn btn-primary" onClick={submitMove}>Hareketi Kaydet</BusyButton>
            </div>
          )}>
          <div className="modal-body">
            <div className="mb-3">
              <label className="form-label" htmlFor="shipment-detail-1">Durum</label>
              <select id="shipment-detail-1" className="form-select" value={moveStatus} onChange={(e) => setMoveStatus(e.target.value)}>
                {STATUS_STEPS.map((st) => <option key={st} value={st}>{st}</option>)}
                <option value="İade Sürecinde">İade Sürecinde</option>
              </select>
            </div>
            <div className="mb-3">
              <label className="form-label" htmlFor="shipment-detail-2">Konum / Şube</label>
              <input id="shipment-detail-2" className="form-control" value={moveLoc} onChange={(e) => setMoveLoc(e.target.value)} placeholder={shipment.receiverCity} />
            </div>
            <div className="mb-0">
              <label className="form-label" htmlFor="shipment-detail-3">Açıklama</label>
              <input id="shipment-detail-3" className="form-control" value={moveDesc} onChange={(e) => setMoveDesc(e.target.value)} placeholder="Transfer merkezine ulaştı..." />
            </div>
          </div>
        </Modal>
      )}

      {cancelModal && (
        <Modal title="Gönderiyi İptal Et" size="md" onClose={() => setCancelModal(false)}
          footer={(
            <div className="modal-footer">
              <button type="button" className="btn btn-outline-secondary" onClick={() => setCancelModal(false)}>Vazgeç</button>
              <BusyButton className="btn btn-danger" onClick={submitCancel}>İptali Onayla</BusyButton>
            </div>
          )}>
          <div className="modal-body">
            <p className="small text-body-secondary">Onaylanmış gönderiler ilgili taşıyıcı API üzerinden iptal edilir ve ilişkili gider kaydı ters kayıtla kapatılır.</p>
            <label className="form-label" htmlFor="shipment-detail-4">İptal Nedeni</label>
            <input id="shipment-detail-4" className="form-control" value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} />
          </div>
        </Modal>
      )}
    </>
  );
}
