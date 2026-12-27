import { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney, fmtReturnStatus } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const TABS = [
  ['shipments', 'truck', 'Gönderiler'],
  ['movements', 'signpost-split', 'Kargo Hareketleri'],
  ['labels', 'upc-scan', 'Kargo Etiketleri'],
  ['create', 'plus-square', 'Kargo Oluşturma'],
  ['returns', 'arrow-return-left', 'İade Kodları'],
  ['create-return', 'qr-code', 'İade Kodu Oluşturma'],
  ['settings', 'sliders2', 'Kargo Ayarları'],
];

const STATUS_STEPS = ['Taslak', 'Hazırlanıyor', 'Kargoya Verildi', 'Transfer Merkezinde', 'Dağıtımda', 'Teslim Edildi', 'İade Sürecinde', 'İptal Edildi'];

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

const CARRIER_SCHEMAS = {
  Kargonomi: {
    subtitle: 'REST v1 Bearer Token ve kayıtlı gönderici deposu (warehouse_id) yapılandırması',
    supportsResources: true,
    resourceLabel: 'Varsayılan Gönderici Deposu (Warehouse)',
    resourceButton: 'Depoları API\'den Çek',
    accountLabel: 'Depo ID (Warehouse ID)',
    accountPlaceholder: 'Depoları API\'den çekin veya ID girin',
    keyLabel: 'Kargonomi API Token (Bearer) *',
    secretLabel: 'Webhook Gizli Anahtarı (Opsiyonel)',
    showSecret: true,
    showWebhookHint: true,
    envs: [['https://app.kargonomi.com.tr/api/v1', 'Canlı (app.kargonomi.com.tr)']],
  },
  Navlungo: {
    subtitle: 'OAuth2 Client Credentials ve kayıtlı mağaza (Store) yapılandırması',
    supportsResources: true,
    resourceLabel: 'Navlungo Mağaza / Depo',
    resourceButton: 'Mağazaları API\'den Çek',
    accountLabel: 'Mağaza / Müşteri ID',
    accountPlaceholder: 'Mağazaları API\'den çekin veya ID girin',
    keyLabel: 'OAuth2 Client ID *',
    secretLabel: 'OAuth2 Client Secret *',
    showSecret: true,
    envs: [
      ['https://domestic-api.navlungo.com/v2.1', 'Canlı (domestic-api.navlungo.com/v2.1)'],
      ['https://domestic-api-qa.navlungo.com/v2.1', 'Test / QA (domestic-api-qa.navlungo.com/v2.1)'],
    ],
  },
  PttKargo: {
    subtitle: 'PttAVM / PTT Kargo Api-Key, Access-Token ve Depo (Warehouse) yapılandırması',
    supportsResources: true,
    resourceLabel: 'PTT Depo (Warehouse - Opsiyonel)',
    resourceButton: 'Depoları API\'den Çek',
    accountLabel: 'Warehouse ID (Opsiyonel)',
    accountPlaceholder: 'Depoları API\'den çekin veya ID girin',
    keyLabel: 'Api-Key *',
    secretLabel: 'Access-Token *',
    showSecret: true,
    envs: [['https://shipment.pttavm.com/api/v1', 'Canlı (shipment.pttavm.com/api/v1)']],
  },
  UpsKargo: {
    subtitle: 'UPS REST OAuth2 Client Credentials ve Shipper Hesap Numarası',
    supportsResources: false,
    accountLabel: 'Shipper / Account Number *',
    accountPlaceholder: 'Örn: 6 haneli UPS hesap no',
    keyLabel: 'UPS OAuth2 Client ID *',
    secretLabel: 'UPS OAuth2 Client Secret *',
    showSecret: true,
    envs: [
      ['https://onlinetools.ups.com/api', 'Canlı (onlinetools.ups.com/api)'],
      ['https://wwwcie.ups.com/api', 'Test / CIE Sandbox (wwwcie.ups.com/api)'],
    ],
  },
  DhlEcommerce: {
    subtitle: 'DHL eCommerce / MNG Kargo IBM Client + JWT Token yapılandırması',
    supportsResources: false,
    accountLabel: 'Müşteri Numarası *',
    accountPlaceholder: 'MNG / DHL müşteri numaranız',
    keyLabel: 'X-IBM-Client-Id *',
    secretLabel: 'API Şifresi / X-IBM-Client-Secret *',
    showSecret: true,
    envs: [
      ['https://api.mngkargo.com.tr/mngapi/api', 'Canlı (api.mngkargo.com.tr)'],
      ['https://testapi.mngkargo.com.tr/mngapi/api', 'Test (testapi.mngkargo.com.tr)'],
    ],
  },
  HepsiJet: {
    subtitle: 'hepsiJET Basic Auth + X-Auth-Token ve Depo yapılandırması',
    supportsResources: true,
    resourceLabel: 'hepsiJET Depo / Firma Kodu (Opsiyonel)',
    resourceButton: 'Depoları API\'den Çek',
    accountLabel: 'Firma / Depo Kodu (Opsiyonel)',
    accountPlaceholder: 'Depoları API\'den çekin veya firma kodu girin',
    keyLabel: 'API Kullanıcı Adı *',
    secretLabel: 'API Şifresi *',
    showSecret: true,
    envs: [
      ['https://integration.hepsijet.com', 'Canlı (integration.hepsijet.com)'],
      ['https://integration-apitest.hepsijet.com', 'Test (integration-apitest.hepsijet.com)'],
    ],
  },
  SuratKargo: {
    subtitle: 'Sürat Kargo Swagger v2 Web Servis kimlik bilgileri',
    supportsResources: false,
    accountLabel: 'Cari / Hesap Kodu *',
    accountPlaceholder: 'Sürat Kargo cari kodunuz',
    keyLabel: 'Web Servis Kullanıcı Adı *',
    secretLabel: 'Web Servis Şifresi *',
    showSecret: true,
    envs: [['https://api02.suratkargo.com.tr', 'Canlı (api02.suratkargo.com.tr)']],
  },
  YurticiKargo: {
    subtitle: 'Yurtiçi Kargo KOPS SOAP Web Servis kimlik bilgileri',
    supportsResources: false,
    accountLabel: 'Müşteri Kodu',
    accountPlaceholder: 'Yurtiçi Kargo müşteri kodu',
    keyLabel: 'KOPS WS Kullanıcı Adı *',
    secretLabel: 'KOPS WS Şifresi *',
    showSecret: true,
    envs: [
      ['https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices', 'Canlı KOPS SOAP'],
      ['https://testwebservices.yurticikargo.com:9090/KOPSWebServices/ShippingOrderDispatcherServices', 'Test KOPS SOAP'],
    ],
  },
  ArasKargo: {
    subtitle: 'Aras Kargo SOAP Web Servis kimlik bilgileri',
    supportsResources: false,
    accountLabel: 'Sözleşme / Müşteri Kodu *',
    accountPlaceholder: 'Aras Kargo sözleşme kodu',
    keyLabel: 'Web Servis Kullanıcı Adı *',
    secretLabel: 'Web Servis Şifresi *',
    showSecret: true,
    envs: [['https://customerapi.araskargo.com.tr', 'Canlı (customerapi.araskargo.com.tr)']],
  },
  KolayGelsin: {
    subtitle: 'Kolay Gelsin REST Bearer Token yapılandırması',
    supportsResources: false,
    accountLabel: 'Müşteri Kodu *',
    accountPlaceholder: 'Kolay Gelsin müşteri kodunuz',
    keyLabel: 'API Bearer Token *',
    secretLabel: 'Gizli Anahtar (Opsiyonel)',
    showSecret: false,
    envs: [['https://api.kolaygelsin.com', 'Canlı (api.kolaygelsin.com)']],
  },
};

export const Cargo = () => <TenantRequired><CargoView /></TenantRequired>;

function CargoView() {
  const session = useSession();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const tab = TABS.some(([k]) => k === params.get('tab')) ? params.get('tab') : 'shipments';
  const urlStatus = params.get('status') || '';
  const urlFocusCarrier = params.get('carrier') || '';

  const setTab = (next, extra = {}) => setParams({ tab: next, ...extra });

  const [statusFilter, setStatusFilter] = useState(urlStatus);
  const [q, setQ] = useState('');
  const [editingCarrier, setEditingCarrier] = useState(null);
  const [movementModal, setMovementModal] = useState(null);

  useEffect(() => {
    setStatusFilter(urlStatus);
  }, [urlStatus]);

  const canManage = session.can('CargoManage');

  const { data, loading, error, reload } = useLoad(async () => {
    const qs = new URLSearchParams();
    if (statusFilter) qs.set('status', statusFilter);
    if (q.trim()) qs.set('q', q.trim());
    const [carriers, shipments, returns, capabilities] = await Promise.all([
      api.get('/v3/api/cargo/carriers'),
      api.get(`/v3/api/cargo/shipments?${qs}`),
      api.get('/v3/api/cargo/returns'),
      api.get('/v3/api/cargo/providers/capabilities').catch(() => []),
    ]);
    return { carriers, shipments, returns, capabilities };
  }, [statusFilter, q]);

  useEffect(() => {
    if (tab === 'settings' && urlFocusCarrier && data?.carriers?.length && canManage) {
      const target = data.carriers.find((c) => c.code.toLowerCase() === urlFocusCarrier.toLowerCase());
      if (target) {
        setEditingCarrier(target);
        setParams({ tab: 'settings' }, { replace: true });
      }
    }
  }, [tab, urlFocusCarrier, data?.carriers, canManage, setParams]);

  const exportFile = async (format) => {
    try {
      const qs = new URLSearchParams({ format });
      if (statusFilter) qs.set('status', statusFilter);
      if (q.trim()) qs.set('q', q.trim());
      await download(`/v3/api/cargo/shipments/export?${qs}`, `kargo-gonderileri.${format}`);
      toast(`${format.toUpperCase()} dosyası indirildi.`);
    } catch (err) {
      toast.error(err);
    }
  };

  if (loading && !data) return <Spinner />;
  if (error) return <Card title="Kargo verileri yüklenemedi"><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></Card>;
  const { carriers, shipments, returns, capabilities } = data;

  return (
    <>
      <PageHeader
        icon="truck"
        title="Kargo ve Lojistik Merkezi"
        subtitle={`${carriers.filter((c) => c.isEnabled).length} aktif taşıyıcı · ${shipments.length} gönderi · ${returns.length} iade kodu`}
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <button type="button" className="btn btn-outline-success" onClick={() => exportFile('xlsx')}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
            <button type="button" className="btn btn-outline-danger" onClick={() => exportFile('pdf')}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
            {canManage && (
              <button type="button" className="btn btn-primary" onClick={() => setTab('create')}>
                <i className="bi bi-plus-lg me-1" />Yeni Kargo Oluştur
              </button>
            )}
          </div>
        )}
      />

      <ul className="nav nav-pills flex-wrap gap-1 mb-4 p-2 rounded border bg-body-tertiary">
        {TABS.map(([key, icon, label]) => (
          <li className="nav-item" key={key}>
            <button
              type="button"
              className={`nav-link d-flex align-items-center gap-2 ${tab === key ? 'active' : ''}`}
              onClick={() => setTab(key)}>
              <i className={`bi bi-${icon}`} aria-hidden="true" />
              <span>{label}</span>
            </button>
          </li>
        ))}
      </ul>

      {(tab === 'shipments' || tab === 'movements' || tab === 'labels') && (
        <ShipmentsPanel
          tab={tab}
          shipments={shipments}
          statusFilter={statusFilter}
          setStatusFilter={setStatusFilter}
          q={q}
          setQ={setQ}
          canManage={canManage}
          onMove={setMovementModal}
          onSync={async (s) => {
            try {
              await api.post(`/v3/api/cargo/shipments/${s.id}/sync`);
              toast('Kargo durumu güncellendi.');
              await reload();
            } catch (err) {
              toast.error(err);
            }
          }}
          onCancel={async (s) => {
            try {
              await api.post(`/v3/api/cargo/shipments/${s.id}/cancel`, { reason: 'Panelden iptal edildi' });
              toast('Kargo gönderisi iptal edildi.');
              await reload();
            } catch (err) {
              toast.error(err);
            }
          }}
          onCreateClick={() => setTab('create')}
        />
      )}

      {tab === 'create' && (
        <CreateShipmentPanel
          carriers={carriers}
          canManage={canManage}
          onOpenKargonomiSettings={() => setTab('settings', { carrier: 'Kargonomi' })}
          onCreated={async () => {
            await reload();
            setTab('shipments');
          }}
        />
      )}

      {tab === 'returns' && (
        <ReturnCodesPanel returns={returns} canManage={canManage} onNewClick={() => setTab('create-return')} />
      )}

      {tab === 'create-return' && (
        <CreateReturnPanel
          carriers={carriers}
          shipments={shipments}
          canManage={canManage}
          onCreated={async () => {
            await reload();
            setTab('returns');
          }}
        />
      )}

      {tab === 'settings' && (
        <CarrierSettingsPanel
          carriers={carriers}
          capabilities={capabilities}
          canManage={canManage}
          onEdit={setEditingCarrier}
          onSyncCustomers={async () => {
            await api.post('/v3/api/cargo/carriers/sync-customers');
            toast('Vergi numaralı tüm aktif kargo firmaları Cari Kartlar tablosuna aktarıldı.');
            await reload();
          }}
        />
      )}

      {editingCarrier && (
        <CarrierEditorModal
          carrier={editingCarrier}
          onClose={() => setEditingCarrier(null)}
          onSaved={async () => {
            setEditingCarrier(null);
            toast('Kargo firması ayarları güncellendi.');
            await reload();
          }}
        />
      )}

      {movementModal && (
        <MovementModal
          shipment={movementModal}
          canManage={canManage}
          onClose={() => setMovementModal(null)}
          onUpdated={async () => {
            setMovementModal(null);
            toast('Kargo hareketi işlendi.');
            await reload();
          }}
        />
      )}
    </>
  );
}

function ShipmentsPanel({ tab, shipments, statusFilter, setStatusFilter, q, setQ, canManage, onMove, onSync, onCancel, onCreateClick }) {
  const toast = useToast();

  const downloadLabel = async (s) => {
    try {
      await download(`/v3/api/cargo/shipments/${s.id}/label`, `kargo-etiket-${s.trackingNumber || s.id}.pdf`);
      toast('Resmi PDF kargo etiketi indirildi.');
    } catch (err) {
      toast.error(err);
    }
  };

  return (
    <>
      <Card title="Gönderi Arama ve Filtreleme" className="mb-4">
        <div className="row g-3 align-items-end">
          <div className="col-md-6">
            <label className="form-label small" htmlFor="c-q">Takip no, barkod veya alıcı ara</label>
            <input className="form-control" id="c-q" placeholder="Takip no, barkod, alıcı adı, şehir..." value={q} onChange={(e) => setQ(e.target.value)} />
          </div>
          <div className="col-md-4">
            <label className="form-label small" htmlFor="c-st">Gönderi Durumu</label>
            <select className="form-select" id="c-st" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)}>
              <option value="">Tümü</option>
              {STATUS_STEPS.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </div>
          <div className="col-md-2 d-flex gap-2">
            {canManage && <button type="button" className="btn btn-outline-primary w-100" onClick={onCreateClick}><i className="bi bi-plus-lg me-1" />Yeni</button>}
          </div>
        </div>
      </Card>

      {tab === 'labels' && (
        <div className="row g-3 mb-4">
          {shipments.length ? shipments.map((s) => (
            <div className="col-md-6 col-xl-4" key={s.id}>
              <Card
                title={`${s.carrierName} · ${s.trackingNumber || 'Taslak'}`}
                icon="upc-scan"
                footer={(
                  <div className="d-flex justify-content-between align-items-center gap-2">
                    <span className="small text-body-secondary">{s.packageCount} Paket · {s.desi} Desi</span>
                    <div className="btn-group btn-group-sm">
                      <Link className="btn btn-outline-secondary" to={`/cargo/shipments/${s.id}`}>
                        <i className="bi bi-eye me-1" />Detay
                      </Link>
                      <button type="button" className="btn btn-primary" onClick={() => downloadLabel(s)}>
                        <i className="bi bi-printer me-1" />Resmi PDF
                      </button>
                    </div>
                  </div>
                )}>
                <div className="small">
                  <div className="fw-semibold fs-6 mb-1">{s.receiverName}</div>
                  <div className="text-body-secondary mb-2">{s.receiverCity} {s.receiverDistrict || ''} · {s.receiverAddress}</div>
                  <div className="p-2 rounded border bg-body-tertiary font-monospace text-center">
                    <div className="small text-body-secondary">BARKOD / ETİKET DURUMU</div>
                    <div className="fw-bold">{s.barcode || s.trackingNumber || 'Onay bekleniyor'}</div>
                    <div className="mt-1">
                      {s.hasLabel
                        ? <span className="badge text-bg-success">Resmi PDF Hazır</span>
                        : <span className="badge text-bg-warning">Taşıyıcıdan Çekilecek</span>}
                    </div>
                  </div>
                </div>
              </Card>
            </div>
          )) : <Card title="Kargo Etiketleri"><Empty icon="upc-scan" text="Yazdırılacak gönderi etiketi bulunamadı." /></Card>}
        </div>
      )}

      {tab !== 'labels' && (
        <Card title={tab === 'movements' ? 'Kargo Hareketleri ve Takip Akışı' : 'Tüm Kargo Gönderileri'} bodyClass="invoice-table-body">
          {shipments.length ? (
            <div className="table-responsive">
              <table className="table table-hover align-middle mb-0">
                <thead>
                  <tr>
                    <th>Takip / Barkod</th>
                    <th>Taşıyıcı</th>
                    <th>Alıcı</th>
                    <th>Desi / Paket</th>
                    <th className="num">Ücret</th>
                    <th>Durum & Son Hareket</th>
                    <th className="text-end">İşlemler</th>
                  </tr>
                </thead>
                <tbody>
                  {shipments.map((s) => {
                    const lastMove = s.history?.length ? s.history[s.history.length - 1] : null;
                    const price = s.confirmedPrice ?? s.quotedPrice;
                    return (
                      <tr key={s.id}>
                        <td>
                          <Link className="font-monospace fw-semibold small text-decoration-none" to={`/cargo/shipments/${s.id}`}>
                            {s.trackingNumber || (s.status === 'Taslak' ? `Taslak #${s.externalShipmentId || s.id.slice(0, 6)}` : '—')}
                          </Link>
                          <div className="font-monospace small text-body-secondary">{s.barcode || ''}</div>
                        </td>
                        <td>
                          <div className="fw-semibold">{s.carrierName}</div>
                          <div className="small text-body-secondary d-flex flex-wrap gap-2">
                            <span>{s.aggregator === 'Kargonomi' ? <span className="badge text-bg-dark">Kargonomi</span> : 'Direkt API'}</span>
                            {s.orderId && <Link to={`/orders/${s.orderId}`}>Sipariş</Link>}
                            {s.invoiceId && <Link to={`/invoices/${s.invoiceId}`}>Fatura</Link>}
                          </div>
                        </td>
                        <td>
                          <div className="fw-semibold">{s.receiverName}</div>
                          <div className="small text-body-secondary">{s.receiverCity}{s.receiverDistrict ? ` / ${s.receiverDistrict}` : ''}</div>
                        </td>
                        <td className="small">{s.desi} Desi · {s.packageCount} Koli</td>
                        <td className="num">{price > 0 ? fmtMoney(price, s.currency) : <span className="text-body-secondary">—</span>}</td>
                        <td>
                          <span className={`badge text-bg-${STATUS_TONE[s.status] || 'secondary'}`}>{s.status}</span>
                          {lastMove && <div className="small text-body-secondary mt-1">{lastMove.location} | {lastMove.description}</div>}
                        </td>
                        <td className="text-end">
                          <div className="btn-group btn-group-sm">
                            <Link className="btn btn-outline-secondary" title="Gönderi Detayı" to={`/cargo/shipments/${s.id}`}>
                              <i className="bi bi-eye me-1" />Detay
                            </Link>
                            {canManage && !['Teslim Edildi', 'İptal Edildi', 'Taslak'].includes(s.status) && (
                              <BusyButton className="btn btn-outline-info" title="Canlı Takip Sorgula" onClick={() => onSync(s)}>
                                <i className="bi bi-arrow-repeat" />
                              </BusyButton>
                            )}
                            <button type="button" className="btn btn-outline-secondary" title="Hareket Geçmişi / Güncelle" onClick={() => onMove(s)}>
                              <i className="bi bi-signpost-split" />
                            </button>
                            <button type="button" className="btn btn-outline-primary" title="Resmi PDF Etiket" onClick={() => downloadLabel(s)}>
                              <i className="bi bi-upc-scan" />
                            </button>
                            {canManage && !['Teslim Edildi', 'İptal Edildi'].includes(s.status) && (
                              <BusyButton className="btn btn-outline-danger" title="Gönderiyi İptal Et" onClick={() => onCancel(s)}>
                                <i className="bi bi-x-lg" />
                              </BusyButton>
                            )}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          ) : <Empty icon="truck" text="Henüz kargo gönderisi oluşturulmadı." />}
        </Card>
      )}
    </>
  );
}

function CreateShipmentPanel({ carriers, canManage, onOpenKargonomiSettings, onCreated }) {
  const toast = useToast();
  const kargonomiCarrier = carriers.find((c) => c.code === 'Kargonomi');
  const kargonomiConfigured = Boolean(kargonomiCarrier?.isEnabled && kargonomiCarrier.hasCredentials);

  const [form, setForm] = useState({
    carrierCode: '',
    useKargonomi: false,
    selectCheapest: true,
    selectedProviderId: '',
    receiverName: '',
    receiverEmail: '',
    receiverTaxId: '',
    receiverTaxOffice: '',
    receiverPhone: '',
    receiverPhone2: '',
    receiverCity: 'İstanbul',
    receiverDistrict: '',
    receiverAddress: '',
  });
  const [packages, setPackages] = useState([
    { id: 1, referenceNo: '', desi: '1', weightKg: '1', content: '' },
  ]);
  const [calcTargetIdx, setCalcTargetIdx] = useState(null);

  const [quoteState, setQuoteState] = useState({
    loading: false,
    succeeded: false,
    requiresConfiguration: !kargonomiConfigured,
    externalShipmentId: null,
    quotes: [],
    quotedAt: null,
    message: kargonomiConfigured ? null : 'Canlı fiyat karşılaştırması için Kargonomi API anahtarınızı yapılandırın.',
  });
  const [error, setError] = useState(null);
  const reqSeqRef = useRef(0);
  const draftExtIdRef = useRef(null);

  const [provinces, setProvinces] = useState([]);
  const [districts, setDistricts] = useState([]);
  const [loadingLocations, setLoadingLocations] = useState(false);

  const normTr = (s) => (s || '').trim().toLocaleLowerCase('tr-TR');

  useEffect(() => {
    let alive = true;
    api.get('/v3/api/locations/provinces')
      .then((res) => {
        if (!alive) return;
        const list = Array.isArray(res) ? res : (res?.items || []);
        setProvinces(list);
      })
      .catch(() => { if (alive) setProvinces([]); });
    return () => { alive = false; };
  }, []);

  const selectedProvince = provinces.find((p) => normTr(p.name) === normTr(form.receiverCity));

  useEffect(() => {
    if (!selectedProvince?.id) {
      setDistricts([]);
      return undefined;
    }
    let alive = true;
    setLoadingLocations(true);
    api.get(`/v3/api/locations/provinces/${selectedProvince.id}/districts`)
      .then((res) => {
        if (!alive) return;
        const list = Array.isArray(res) ? res : (res?.items || []);
        setDistricts(list);
        setLoadingLocations(false);
        setForm((f) => {
          if (!list.length) return f;
          const exists = list.some((d) => normTr(d.name) === normTr(f.receiverDistrict));
          return exists ? f : { ...f, receiverDistrict: list[0].name };
        });
      })
      .catch(() => {
        if (alive) {
          setDistricts([]);
          setLoadingLocations(false);
        }
      });
    return () => { alive = false; };
  }, [selectedProvince?.id]);

  const normalizedPackages = packages.map((p, idx) => ({
    referenceNo: p.referenceNo?.trim() || null,
    desi: Math.max(0.5, Number(String(p.desi).replace(',', '.')) || 1),
    weightKg: Number(String(p.weightKg).replace(',', '.')),
    content: p.content?.trim() || `Koli ${idx + 1}`,
  }));
  const totalDesi = normalizedPackages.reduce((sum, p) => sum + p.desi, 0);
  const totalWeight = normalizedPackages.reduce((sum, p) => sum + p.weightKg, 0);
  const pkgSignature = normalizedPackages.map((p) => `${p.desi}:${p.weightKg}`).join('|');

  const updatePkg = (idx, patch) => setPackages((list) => list.map((item, i) => (i === idx ? { ...item, ...patch } : item)));
  const addPkg = () => setPackages((list) => [...list, { id: Date.now(), referenceNo: '', desi: '1', weightKg: '1', content: '' }]);
  const removePkg = (idx) => setPackages((list) => (list.length > 1 ? list.filter((_, i) => i !== idx) : list));

  const compareQuotes = async (silent = false) => {
    if (!form.useKargonomi) return;
    const seq = ++reqSeqRef.current;
    setQuoteState((s) => ({ ...s, loading: true }));
    if (!silent) setError(null);
    try {
      const res = await api.post('/v3/api/cargo/quotes', {
        desi: totalDesi || 1,
        weightKg: totalWeight || 1,
        packageCount: normalizedPackages.length,
        city: form.receiverCity || 'İstanbul',
        district: form.receiverDistrict || null,
        receiverName: form.receiverName || null,
        receiverEmail: form.receiverEmail || null,
        receiverTaxId: form.receiverTaxId || null,
        receiverTaxOffice: form.receiverTaxOffice || null,
        receiverPhone: form.receiverPhone || null,
        receiverPhone2: form.receiverPhone2 || null,
        receiverAddress: form.receiverAddress || null,
        contentDescription: normalizedPackages.map((p) => p.content).join(', '),
        packages: normalizedPackages,
        existingExternalShipmentId: draftExtIdRef.current,
      });
      if (seq !== reqSeqRef.current) return;
      if (res.externalShipmentId) draftExtIdRef.current = res.externalShipmentId;
      const list = Array.isArray(res.quotes) ? res.quotes.filter((q) => carriers.some((c) => c.isEnabled && c.code === q.carrierCode)) : [];
      setQuoteState({
        loading: false,
        succeeded: Boolean(res.succeeded),
        requiresConfiguration: Boolean(res.requiresConfiguration),
        externalShipmentId: res.externalShipmentId || draftExtIdRef.current,
        quotes: list,
        quotedAt: res.quotedAt || null,
        message: res.message || null,
      });
      const cheapest = list.find((q) => q.cheapest && q.available !== false);
      if (cheapest && form.selectCheapest) {
        setForm((f) => ({ ...f, carrierCode: cheapest.carrierCode, selectedProviderId: cheapest.providerId }));
      }
    } catch (err) {
      if (seq !== reqSeqRef.current) return;
      setQuoteState((s) => ({ ...s, loading: false, succeeded: false, message: err.message || 'Canlı fiyat sorgusu başarısız oldu.' }));
      if (!silent) setError(err);
    }
  };

  useEffect(() => {
    if (!form.useKargonomi || !kargonomiConfigured || !form.receiverCity.trim()) return undefined;
    const timer = setTimeout(() => { compareQuotes(true); }, 650);
    return () => clearTimeout(timer);
  }, [form.useKargonomi, kargonomiConfigured, form.receiverCity, form.receiverDistrict, pkgSignature]);

  const submit = async (saveAsDraft = false) => {
    setError(null);
    if (!enabledCarriers.some((c) => c.code === form.carrierCode) || normalizedPackages.some((p) => !Number.isFinite(p.weightKg) || p.weightKg < 0.1))
      return setError({ message: 'Etkin taşıyıcı ve her paket için en az 0,1 kg ağırlık girin.' });
    if (!form.receiverName.trim() || !form.receiverPhone.trim() || !form.receiverCity.trim() || !form.receiverAddress.trim()) {
      setError({ message: 'Alıcı adı, mobil telefon, şehir ve açık adres alanları zorunludur.' });
      return;
    }
    try {
      const created = await api.post('/v3/api/cargo/shipments', {
        ...form,
        weightKg: totalWeight || 1,
        desi: totalDesi || 1,
        packageCount: normalizedPackages.length,
        contentDescription: normalizedPackages.map((p) => p.content).join(', '),
        packages: normalizedPackages,
        existingExternalShipmentId: draftExtIdRef.current,
        selectedProviderId: form.useKargonomi && quoteState.quotes.some((q) => q.carrierCode === form.carrierCode &&
          q.providerId === form.selectedProviderId && q.available !== false) ? form.selectedProviderId : null,
        saveAsDraft,
      });
      draftExtIdRef.current = null;
      toast(saveAsDraft
        ? `Taslak gönderi kaydedildi (#${created.externalShipmentId || created.id.slice(0, 8)}).`
        : `Kargo oluşturuldu: ${created.trackingNumber || created.externalShipmentId}`);
      await onCreated();
    } catch (err) {
      setError(err);
    }
  };

  const enabledCarriers = carriers.filter((c) => c.isEnabled);
  useEffect(() => {
    if (!form.carrierCode && !carriers.some((c) => c.isEnabled)) return;
    if (carriers.some((c) => c.isEnabled && c.code === form.carrierCode)) return;
    const chosen = carriers.find((c) => c.isEnabled && c.isDefault) || carriers.find((c) => c.isEnabled);
    setForm((f) => ({ ...f, carrierCode: chosen?.code || '', selectedProviderId: '', useKargonomi: chosen?.code === 'Kargonomi', selectCheapest: chosen?.code === 'Kargonomi' }));
  }, [carriers, form.carrierCode]);

  return (
    <div className="row g-4">
      <div className="col-lg-7 d-grid gap-4">
        <Card title="Alıcı Bilgileri" subtitle="Teslimat alıcısı ve iletişim bilgileri" icon="person-vcard">
          <ErrorAlert error={error} />
          <div className="row g-3">
            <div className="col-12">
              <div className="form-check form-switch p-2 rounded border bg-body-tertiary">
                <input className="form-check-input ms-0 me-2" type="checkbox" id="useKargonomi" checked={form.useKargonomi}
                  onChange={(e) => setForm((f) => ({ ...f, useKargonomi: e.target.checked }))} />
                <label className="form-check-label fw-semibold" htmlFor="useKargonomi">
                  Kargonomi ile Gönder (Canlı Fiyat Karşılaştırma & Resmi Barkod)
                </label>
              </div>
            </div>
            <div className="col-md-8">
              <label className="form-label" htmlFor="c-carrier">Kargo Firması</label>
              <select className="form-select" id="c-carrier" value={form.carrierCode}
                onChange={(e) => {
                  const carrierCode = e.target.value;
                  const quote = quoteState.quotes.find((q) => q.carrierCode === carrierCode && q.available !== false);
                  setForm((f) => ({ ...f, carrierCode, selectedProviderId: f.useKargonomi ? quote?.providerId || '' : '', selectCheapest: carrierCode === 'Kargonomi' }));
                }}>
                {enabledCarriers.map((c) => <option key={c.code} value={c.code}>{c.brandName} — {c.legalTitle}</option>)}
              </select>
            </div>
            <div className="col-md-4 d-flex align-items-end">
              <div className="form-check mb-2">
                <input className="form-check-input" type="checkbox" id="cheapest" checked={form.selectCheapest}
                  onChange={(e) => setForm((f) => ({ ...f, selectCheapest: e.target.checked }))} />
                <label className="form-check-label small" htmlFor="cheapest">En ucuz canlı teklifi seç</label>
              </div>
            </div>

            <div className="col-md-6">
              <label className="form-label" htmlFor="r-name">Alıcı Adı Soyadı / Ünvanı <span className="text-danger">*</span></label>
              <input className="form-control" id="r-name" placeholder="Ad Soyad veya Firma Unvanı" value={form.receiverName} onChange={(e) => setForm((f) => ({ ...f, receiverName: e.target.value }))} />
            </div>
            <div className="col-md-6">
              <label className="form-label" htmlFor="r-email">Alıcı E-Posta</label>
              <input className="form-control" id="r-email" type="email" placeholder="ornek@eposta.com" value={form.receiverEmail} onChange={(e) => setForm((f) => ({ ...f, receiverEmail: e.target.value }))} />
            </div>

            <div className="col-md-6">
              <label className="form-label" htmlFor="r-taxid">Vergi No / Kimlik No</label>
              <input className="form-control font-monospace" id="r-taxid" maxLength={11} placeholder="10 veya 11 haneli VKN/TCKN" value={form.receiverTaxId}
                onChange={(e) => setForm((f) => ({ ...f, receiverTaxId: e.target.value.replace(/\D/g, '').slice(0, 11) }))} />
            </div>
            <div className="col-md-6">
              <label className="form-label" htmlFor="r-taxoff">Vergi Dairesi</label>
              <input className="form-control" id="r-taxoff" maxLength={20} placeholder="En fazla 20 karakter" value={form.receiverTaxOffice}
                onChange={(e) => setForm((f) => ({ ...f, receiverTaxOffice: e.target.value }))} />
            </div>

            <div className="col-md-6">
              <label className="form-label" htmlFor="r-phone">Telefon 1 (Mobil) <span className="text-danger">*</span></label>
              <input className="form-control font-monospace" id="r-phone" placeholder="5XX1234567" value={form.receiverPhone}
                onChange={(e) => setForm((f) => ({ ...f, receiverPhone: e.target.value }))} />
              <div className="form-text">5XX1234567 formatında</div>
            </div>
            <div className="col-md-6">
              <label className="form-label" htmlFor="r-phone2">Telefon 2 (İş)</label>
              <input className="form-control font-monospace" id="r-phone2" placeholder="5XX1234567" value={form.receiverPhone2}
                onChange={(e) => setForm((f) => ({ ...f, receiverPhone2: e.target.value }))} />
              <div className="form-text">5XX1234567 formatında</div>
            </div>

            <div className="col-12">
              <label className="form-label" htmlFor="r-addr">Alıcı Adres <span className="text-danger">*</span></label>
              <textarea className="form-control" id="r-addr" rows={3} placeholder="Mahalle, cadde, sokak, bina ve daire no (en az 10 karakter)" value={form.receiverAddress}
                onChange={(e) => setForm((f) => ({ ...f, receiverAddress: e.target.value }))} />
            </div>

            <div className="col-md-6">
              <label className="form-label" htmlFor="r-city">Şehir <span className="text-danger">*</span> <span className="badge text-bg-light border small">TKGM</span></label>
              <select
                className="form-select"
                id="r-city"
                value={selectedProvince ? selectedProvince.name : form.receiverCity}
                onChange={(e) => setForm((f) => ({ ...f, receiverCity: e.target.value, receiverDistrict: '' }))}>
                <option value="">Şehir seçiniz…</option>
                {form.receiverCity && !selectedProvince && <option value={form.receiverCity}>{form.receiverCity}</option>}
                {provinces.map((p) => <option key={p.id} value={p.name}>{p.name}</option>)}
              </select>
            </div>
            <div className="col-md-6">
              <label className="form-label" htmlFor="r-dist">İlçe <span className="text-danger">*</span> <span className="badge text-bg-light border small">TKGM</span></label>
              <select
                className="form-select"
                id="r-dist"
                disabled={!selectedProvince || loadingLocations}
                value={form.receiverDistrict}
                onChange={(e) => setForm((f) => ({ ...f, receiverDistrict: e.target.value }))}>
                <option value="">{loadingLocations ? 'İlçeler yükleniyor…' : (!selectedProvince ? 'Önce şehir seçiniz…' : 'İlçe seçiniz…')}</option>
                {districts.map((d) => <option key={d.id} value={d.name}>{d.name}</option>)}
              </select>
            </div>
          </div>
        </Card>

        <Card
          title="Kargolanacak Ürünler / Paketler"
          subtitle="Her satır ayrı bir koli olarak ücretlendirilir"
          icon="box-seam"
          footer={canManage && (
            <div className="d-flex flex-wrap gap-2 justify-content-between align-items-center">
              <span className="small text-body-secondary">
                Toplam <strong>{normalizedPackages.length} koli</strong> · <strong>{totalDesi.toFixed(2)} desi</strong> · <strong>{totalWeight.toFixed(2)} kg</strong>
              </span>
              <div className="d-flex flex-wrap gap-2">
                {form.useKargonomi && (
                  <BusyButton className="btn btn-outline-secondary" onClick={() => submit(true)}>
                    <i className="bi bi-file-earmark me-1" />Taslak Kaydet
                  </BusyButton>
                )}
                <BusyButton className="btn btn-primary" onClick={() => submit(false)}>
                  <i className="bi bi-box-seam me-1" />Onayla & Kargoyu Oluştur
                </BusyButton>
              </div>
            </div>
          )}>
          <div className="alert alert-warning py-2 small mb-3 d-flex align-items-center gap-2">
            <i className="bi bi-exclamation-triangle-fill flex-shrink-0" />
            <span>Bu alanda eklenen her bir satır, kargo firması nezdinde ayrı bir paket olarak hesaplanıp, her koli için ayrı ücretlendirmeye tabi olur.</span>
          </div>

          <div className="table-responsive">
            <table className="table align-middle mb-3">
              <thead>
                <tr className="small text-body-secondary">
                  <th style={{ width: 82 }}>KOLİ NO</th>
                  <th style={{ width: 140 }}>REFERANS NO</th>
                  <th style={{ width: 155 }}>KOLİ DESİ <span className="text-danger">*</span></th>
                  <th style={{ width: 120 }}>GERÇEK DESİ/KG</th>
                  <th>İÇERİK</th>
                  <th style={{ width: 46 }} className="text-center">İŞLEM</th>
                </tr>
              </thead>
              <tbody>
                {packages.map((pkg, idx) => (
                  <tr key={pkg.id}>
                    <td><span className="badge text-bg-light border text-dark">Koli {idx + 1}</span></td>
                    <td>
                      <input className="form-control form-control-sm font-monospace" placeholder={`Örn: ABC123_${idx + 1}`}
                        value={pkg.referenceNo} onChange={(e) => updatePkg(idx, { referenceNo: e.target.value })} />
                    </td>
                    <td>
                      <div className="input-group input-group-sm">
                        <input className="form-control" type="number" min="0.1" step="0.05" placeholder="Örn: 1.45"
                          value={pkg.desi} onChange={(e) => updatePkg(idx, { desi: e.target.value })} />
                        <button type="button" className="btn btn-outline-secondary" title="En × Boy × Yükseklik ile Desi Hesapla"
                          onClick={() => setCalcTargetIdx(idx)}>
                          <i className="bi bi-calculator" />
                        </button>
                      </div>
                    </td>
                    <td>
                      <input className="form-control form-control-sm bg-body-tertiary" type="number" min="0.1" step="0.1" placeholder="kg"
                        value={pkg.weightKg} onChange={(e) => updatePkg(idx, { weightKg: e.target.value })} />
                    </td>
                    <td>
                      <textarea className="form-control form-control-sm" rows={2} placeholder="- Ürün 1&#10;- Ürün 2"
                        value={pkg.content} onChange={(e) => updatePkg(idx, { content: e.target.value })} />
                    </td>
                    <td className="text-center">
                      <button type="button" className="btn btn-sm btn-outline-danger" title="Koliyi Sil" disabled={packages.length <= 1}
                        onClick={() => removePkg(idx)}>
                        <i className="bi bi-trash" />
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <button type="button" className="btn btn-sm btn-outline-primary" onClick={addPkg}>
            <i className="bi bi-plus-lg me-1" />Yeni Koli / Paket Ekle
          </button>
        </Card>
      </div>

      <div className="col-lg-5">
        <Card
          title="Kargonomi Canlı Fiyat Karşılaştırması"
          icon="calculator"
          actions={(
            <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => compareQuotes(false)} disabled={quoteState.loading || !form.useKargonomi}>
              <i className="bi bi-arrow-clockwise me-1" />Canlı Fiyat Sorgula
            </button>
          )}>
          {quoteState.requiresConfiguration ? (
            <div className="alert alert-warning mb-0 small">
              <div className="fw-semibold mb-1"><i className="bi bi-key me-1" />Kargonomi API Anahtarı Gerekli</div>
              <p className="mb-2">{quoteState.message}</p>
              <button type="button" className="btn btn-sm btn-warning" onClick={onOpenKargonomiSettings}>
                <i className="bi bi-gear me-1" />Kargonomi Ayarlarını Aç
              </button>
            </div>
          ) : quoteState.loading ? <Spinner /> : (
            <>
              {quoteState.message && (
                <div className={`alert alert-${quoteState.succeeded ? 'info' : 'danger'} py-2 small mb-3`}>
                  {quoteState.message}
                  {quoteState.quotedAt && <span className="ms-2 text-body-secondary">({fmtDate(quoteState.quotedAt)})</span>}
                  {quoteState.externalShipmentId && <span className="ms-2 font-monospace">Taslak #{quoteState.externalShipmentId}</span>}
                </div>
              )}
              {quoteState.quotes.length ? (
                <div className="table-responsive">
                  <table className="table table-hover align-middle mb-0 small">
                    <thead><tr><th>Taşıyıcı</th><th>Durum</th><th className="num">KDV Hariç</th><th className="num">KDV Dahil</th><th /></tr></thead>
                    <tbody>
                      {quoteState.quotes.map((qt) => {
                        const isAvail = qt.available !== false && qt.priceInclVat != null;
                        const isSelected = form.carrierCode === qt.carrierCode && form.selectedProviderId === qt.providerId;
                        return (
                          <tr key={`${qt.providerId}-${qt.carrierCode}`} className={qt.cheapest ? 'table-success' : (!isAvail ? 'opacity-50' : '')}>
                            <td>
                              <div className="fw-semibold">{qt.carrierName}</div>
                              {qt.cheapest && <span className="badge text-bg-success">En Avantajlı</span>}
                            </td>
                            <td className="text-body-secondary">{isAvail ? 'Canlı Tarife' : (qt.unavailableReason || 'Hizmet Dışı')}</td>
                            <td className="num">{qt.priceExclVat != null ? fmtMoney(qt.priceExclVat, qt.currency) : '—'}</td>
                            <td className="num fw-bold">{isAvail ? fmtMoney(qt.priceInclVat, qt.currency) : <span className="text-body-secondary">Yok</span>}</td>
                            <td className="text-end">
                              <button type="button"
                                disabled={!isAvail}
                                className={`btn btn-sm ${isSelected && isAvail ? 'btn-primary' : 'btn-outline-primary'}`}
                                onClick={() => setForm((f) => ({ ...f, carrierCode: qt.carrierCode, selectedProviderId: qt.providerId, selectCheapest: false }))}>
                                {isSelected && isAvail ? 'Seçili' : 'Seç'}
                              </button>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              ) : (
                <Empty icon="calculator" text="Canlı teklifleri görmek için alıcı şehir/ilçe ve koli ölçüsünü girip 'Canlı Fiyat Sorgula' düğmesine basın." />
              )}
            </>
          )}
        </Card>
      </div>

      {calcTargetIdx !== null && (
        <DesiCalculatorModal
          koliNo={calcTargetIdx + 1}
          initialWeight={packages[calcTargetIdx]?.weightKg || '1'}
          onClose={() => setCalcTargetIdx(null)}
          onApply={(desiVal, kgVal) => {
            updatePkg(calcTargetIdx, { desi: String(desiVal), weightKg: String(kgVal) });
            setCalcTargetIdx(null);
          }}
        />
      )}
    </div>
  );
}

function DesiCalculatorModal({ koliNo, initialWeight, onClose, onApply }) {
  const [en, setEn] = useState('20');
  const [boy, setBoy] = useState('30');
  const [yukseklik, setYukseklik] = useState('15');
  const [agirlik, setAgirlik] = useState(String(initialWeight || '1'));

  const w = Math.max(0, Number(String(en).replace(',', '.')) || 0);
  const l = Math.max(0, Number(String(boy).replace(',', '.')) || 0);
  const h = Math.max(0, Number(String(yukseklik).replace(',', '.')) || 0);
  const kg = Math.max(0.1, Number(String(agirlik).replace(',', '.')) || 0);
  const volumetricDesi = Math.round(((w * l * h) / 3000) * 100) / 100;
  const chargeableDesi = Math.max(0.5, Math.round(Math.max(volumetricDesi, kg) * 100) / 100);

  return (
    <Modal title={`Koli ${koliNo} — Desi Hesaplayıcı`} size="md" onClose={onClose}
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
          <button type="button" className="btn btn-primary" onClick={() => onApply(chargeableDesi, kg)}>
            <i className="bi bi-check2 me-1" />Desi Uygula ({chargeableDesi})
          </button>
        </div>
      )}>
      <div className="modal-body">
        <div className="row g-3 mb-3">
          <div className="col-4">
            <label className="form-label small" htmlFor="cargo-1">En (cm)</label>
            <input id="cargo-1" className="form-control" type="number" min="1" step="0.5" value={en} onChange={(e) => setEn(e.target.value)} />
          </div>
          <div className="col-4">
            <label className="form-label small" htmlFor="cargo-2">Boy (cm)</label>
            <input id="cargo-2" className="form-control" type="number" min="1" step="0.5" value={boy} onChange={(e) => setBoy(e.target.value)} />
          </div>
          <div className="col-4">
            <label className="form-label small" htmlFor="cargo-3">Yükseklik (cm)</label>
            <input id="cargo-3" className="form-control" type="number" min="1" step="0.5" value={yukseklik} onChange={(e) => setYukseklik(e.target.value)} />
          </div>
          <div className="col-12">
            <label className="form-label small" htmlFor="cargo-4">Gerçek Ağırlık (kg)</label>
            <input id="cargo-4" className="form-control" type="number" min="0.1" step="0.1" value={agirlik} onChange={(e) => setAgirlik(e.target.value)} />
          </div>
        </div>
        <div className="p-3 rounded border bg-body-tertiary small d-grid gap-1">
          <div className="d-flex justify-content-between"><span>Hacimsel Desi (En × Boy × Yükseklik ÷ 3000):</span><strong>{volumetricDesi.toFixed(2)}</strong></div>
          <div className="d-flex justify-content-between"><span>Gerçek Ağırlık:</span><strong>{kg.toFixed(2)} kg</strong></div>
          <hr className="my-1" />
          <div className="d-flex justify-content-between fs-6"><span>Uygulanacak Koli Desi:</span><strong className="text-primary">{chargeableDesi.toFixed(2)}</strong></div>
        </div>
      </div>
    </Modal>
  );
}

function ReturnCodesPanel({ returns, canManage, onNewClick }) {
  const toast = useToast();
  return (
    <Card
      title="Müşteri İade Kargo Kodları"
      icon="arrow-return-left"
      actions={canManage && <button type="button" className="btn btn-sm btn-primary" onClick={onNewClick}><i className="bi bi-plus-lg me-1" />Yeni İade Kodu</button>}
      bodyClass="invoice-table-body">
      {returns.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead><tr><th>İade Kodu</th><th>Taşıyıcı</th><th>Müşteri</th><th>İade Nedeni</th><th>Son Geçerlilik</th><th>Durum</th><th /></tr></thead>
            <tbody>
              {returns.map((rc) => (
                <tr key={rc.id}>
                  <td>
                    <Link className="font-monospace fw-bold text-decoration-none" to={`/cargo/returns/${rc.id}`}>
                      {rc.returnCode}
                    </Link>
                  </td>
                  <td>{rc.carrierName}</td>
                  <td>
                    <div className="fw-semibold">{rc.customerName}</div>
                    {rc.customerPhone && <div className="small text-body-secondary">{rc.customerPhone}</div>}
                  </td>
                  <td className="small">{rc.reason || '—'}</td>
                  <td className="small">{fmtDate(rc.expiresAt)}</td>
                  <td><span className="badge text-bg-success">{fmtReturnStatus(rc.Status || rc.status)}</span></td>
                  <td className="text-end">
                    <div className="btn-group btn-group-sm">
                      <Link className="btn btn-outline-secondary" to={`/cargo/returns/${rc.id}`}>
                        <i className="bi bi-eye me-1" />Detay
                      </Link>
                      <button type="button" className="btn btn-outline-secondary" onClick={async () => {
                        await navigator.clipboard?.writeText(rc.returnCode);
                        toast('İade kodu kopyalandı.');
                      }}><i className="bi bi-clipboard me-1" />Kopyala</button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : <Empty icon="qr-code" text="Henüz oluşturulmuş iade kodu bulunmuyor." />}
    </Card>
  );
}

function CreateReturnPanel({ carriers, shipments, canManage, onCreated }) {
  const toast = useToast();
  const [form, setForm] = useState({
    carrierCode: '',
    shipmentId: '',
    customerName: '',
    customerPhone: '',
    reason: 'Ürün değişimi / iade talebi',
    validDays: 14,
  });
  const [error, setError] = useState(null);

  useEffect(() => {
    if (!form.carrierCode && !carriers.some((c) => c.isEnabled)) return;
    if (carriers.some((c) => c.isEnabled && c.code === form.carrierCode)) return;
    const chosen = carriers.find((c) => c.isEnabled && c.isDefault) || carriers.find((c) => c.isEnabled);
    setForm((f) => ({ ...f, carrierCode: chosen?.code || '' }));
  }, [carriers, form.carrierCode]);

  const pickShipment = (id) => {
    const found = shipments.find((s) => s.id === id);
    if (!found) return setForm((f) => ({ ...f, shipmentId: '' }));
    setForm((f) => ({
      ...f,
      shipmentId: id,
      carrierCode: found.carrierCode,
      customerName: found.receiverName,
      customerPhone: found.receiverPhone || '',
    }));
  };

  const submit = async () => {
    setError(null);
    if (!carriers.some((c) => c.isEnabled && c.code === form.carrierCode)) return setError({ message: 'Etkin taşıyıcı seçin.' });
    if (!form.customerName.trim()) {
      setError({ message: 'Müşteri adı zorunludur.' });
      return;
    }
    try {
      const created = await api.post('/v3/api/cargo/returns', {
        ...form,
        shipmentId: form.shipmentId || null,
        validDays: Number(form.validDays) || 14,
      });
      toast(`İade kodu üretildi: ${created.returnCode}`);
      await onCreated();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Card title="Müşteri İade Kodu Oluştur" icon="qr-code"
      footer={canManage && <BusyButton className="btn btn-primary" onClick={submit}><i className="bi bi-qr-code me-1" />İade Kodu Oluştur</BusyButton>}>
      <ErrorAlert error={error} />
      <div className="row g-3">
        <div className="col-md-6">
          <label className="form-label" htmlFor="ret-ship">Mevcut Gönderiden Seç (İsteğe Bağlı)</label>
          <select className="form-select" id="ret-ship" value={form.shipmentId} onChange={(e) => pickShipment(e.target.value)}>
            <option value="">Manuel Giriş</option>
            {shipments.map((s) => <option key={s.id} value={s.id}>{s.trackingNumber || s.id.slice(0, 8)} — {s.receiverName}</option>)}
          </select>
        </div>
        <div className="col-md-6">
          <label className="form-label" htmlFor="ret-car">Kargo Firması</label>
          <select className="form-select" id="ret-car" value={form.carrierCode} onChange={(e) => setForm((f) => ({ ...f, carrierCode: e.target.value }))}>
            {carriers.filter((c) => c.isEnabled).map((c) => <option key={c.code} value={c.code}>{c.brandName}</option>)}
          </select>
        </div>
        <div className="col-md-5">
          <label className="form-label" htmlFor="ret-cust">Müşteri Adı / Unvanı *</label>
          <input className="form-control" id="ret-cust" value={form.customerName} onChange={(e) => setForm((f) => ({ ...f, customerName: e.target.value }))} />
        </div>
        <div className="col-md-4">
          <label className="form-label" htmlFor="ret-phone">Telefon</label>
          <input className="form-control" id="ret-phone" value={form.customerPhone} onChange={(e) => setForm((f) => ({ ...f, customerPhone: e.target.value }))} />
        </div>
        <div className="col-md-3">
          <label className="form-label" htmlFor="ret-days">Geçerlilik (Gün)</label>
          <input className="form-control" id="ret-days" type="number" min="1" max="90" value={form.validDays} onChange={(e) => setForm((f) => ({ ...f, validDays: e.target.value }))} />
        </div>
        <div className="col-12">
          <label className="form-label" htmlFor="ret-reason">İade Açıklaması</label>
          <input className="form-control" id="ret-reason" value={form.reason} onChange={(e) => setForm((f) => ({ ...f, reason: e.target.value }))} />
        </div>
      </div>
    </Card>
  );
}

function CarrierSettingsPanel({ carriers, capabilities, canManage, onEdit, onSyncCustomers }) {
  const toast = useToast();
  const [search, setSearch] = useState('');
  const capByCode = Object.fromEntries((capabilities || []).map((c) => [c.code, c]));
  const filtered = carriers.filter((c) => !search.trim()
    || `${c.brandName} ${c.legalTitle} ${c.taxId || ''}`.toLocaleLowerCase('tr-TR').includes(search.toLocaleLowerCase('tr-TR')));

  return (
    <Card
      title={`Resmi Kargo Entegrasyonları (${carriers.filter((c) => c.isEnabled).length} Aktif Taşıyıcı)`}
      icon="buildings"
      actions={(
        <div className="d-flex flex-wrap gap-2">
          <input className="form-control form-control-sm" style={{ width: 220 }} placeholder="Firma veya VKN ara..." value={search} onChange={(e) => setSearch(e.target.value)} />
          {canManage && (
            <BusyButton className="btn btn-sm btn-outline-success" onClick={onSyncCustomers}>
              <i className="bi bi-people me-1" />Vergi No'lu Firmaları Carilere Aktar
            </BusyButton>
          )}
        </div>
      )}
      bodyClass="invoice-table-body">
      <div className="table-responsive">
        <table className="table table-hover align-middle mb-0">
          <thead>
            <tr>
              <th>Taşıyıcı</th>
              <th>Resmi Şirket Unvanı</th>
              <th>Yetenekler</th>
              <th>VKN</th>
              <th>Durum & API</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {filtered.map((c) => {
              const cap = capByCode[c.code];
              return (
                <tr key={c.code} className={c.isEnabled ? '' : 'opacity-50'}>
                  <td>
                    <div className="fw-bold d-flex align-items-center gap-2">
                      <span>{c.brandName}</span>
                      {c.isDefault && <span className="badge text-bg-primary">Varsayılan</span>}
                    </div>
                    {c.website && <div className="small text-body-secondary">{c.website}</div>}
                  </td>
                  <td className="small">
                    <div className="fw-semibold">{c.legalTitle}</div>
                    {c.taxOffice && <div className="text-body-secondary">{c.taxOffice}</div>}
                  </td>
                  <td className="small">
                    <div className="d-flex flex-wrap gap-1">
                      {cap?.supportsLiveRates && <span className="badge text-bg-light border text-dark">Canlı Fiyat</span>}
                      {cap?.supportsOfficialPdfLabel && <span className="badge text-bg-light border text-dark">Resmi PDF</span>}
                      {cap?.supportsTracking && <span className="badge text-bg-light border text-dark">Takip</span>}
                      {cap?.supportsCancellation && <span className="badge text-bg-light border text-dark">İptal</span>}
                    </div>
                  </td>
                  <td className="font-monospace small">{c.taxId || <span className="text-body-secondary">—</span>}</td>
                  <td className="small">
                    {c.isEnabled ? <span className="badge text-bg-success me-1">Aktif</span> : <span className="badge text-bg-secondary me-1">Pasif</span>}
                    {c.hasCredentials ? <span className="badge text-bg-info">API Kayıtlı</span> : <span className="badge text-bg-light text-dark border">API Bekliyor</span>}
                  </td>
                  <td className="text-end">
                    {canManage && (
                      <div className="btn-group btn-group-sm">
                        <BusyButton className="btn btn-outline-secondary" title="API Bağlantı Testi" onClick={async () => {
                          const r = await api.post(`/v3/api/cargo/carriers/${c.code}/test`);
                          toast(r.message || 'Test tamamlandı.', r.connected ? 'success' : 'error');
                        }}><i className="bi bi-plug me-1" />Test</BusyButton>
                        <button type="button" className="btn btn-outline-primary" onClick={() => onEdit(c)}>
                          <i className="bi bi-gear me-1" />Ayarla
                        </button>
                      </div>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </Card>
  );
}

function CarrierEditorModal({ carrier, onClose, onSaved }) {
  const session = useSession();
  const toast = useToast();
  const schema = CARRIER_SCHEMAS[carrier.code] || {
    subtitle: 'Taşıyıcı API ve firma yapılandırması',
    supportsResources: false,
    accountLabel: 'Müşteri / Şube Kodu',
    accountPlaceholder: '',
    keyLabel: 'API Kullanıcı / Anahtar',
    secretLabel: 'API Gizli Anahtar / Şifre',
    showSecret: true,
    envs: [],
  };

  const [form, setForm] = useState({
    legalTitle: carrier.legalTitle || '',
    taxOffice: carrier.taxOffice || '',
    taxId: carrier.taxId || '',
    isEnabled: carrier.isEnabled,
    isDefault: carrier.isDefault,
    apiBaseUrl: carrier.apiBaseUrl || schema.envs?.[0]?.[0] || '',
    accountCode: carrier.accountCode || '',
    apiKey: '',
    apiSecret: '',
    settings: {
      pricesIncludeVat: carrier.settings?.pricesIncludeVat ?? true,
      vatRate: carrier.settings?.vatRate ?? 20,
    },
  });
  const [resources, setResources] = useState([]);
  const [resourceMsg, setResourceMsg] = useState(null);
  const [creditInfo, setCreditInfo] = useState(null);
  const [loadingRes, setLoadingRes] = useState(false);
  const [error, setError] = useState(null);

  const fetchResources = async (silent = false) => {
    setLoadingRes(true);
    if (!silent) setResourceMsg(null);
    try {
      const res = await api.post(`/v3/api/cargo/carriers/${carrier.code}/resources`, {
        apiBaseUrl: form.apiBaseUrl || null,
        accountCode: form.accountCode || null,
        apiKey: form.apiKey || null,
        apiSecret: form.apiSecret || null,
      });
      setResources(Array.isArray(res.items) ? res.items : []);
      setCreditInfo(res.creditSummary || null);
      setResourceMsg({ ok: res.succeeded, text: res.message });
      if (res.items?.length && !form.accountCode) {
        setForm((f) => ({ ...f, accountCode: res.items[0].id }));
      }
    } catch (err) {
      if (!silent) setResourceMsg({ ok: false, text: err.message || 'Kaynaklar çekilemedi.' });
    } finally {
      setLoadingRes(false);
    }
  };

  useEffect(() => {
    if (carrier.hasCredentials && schema.supportsResources) {
      fetchResources(true);
    }
  }, [carrier.code]);

  const save = async () => {
    setError(null);
    try {
      await api.put(`/v3/api/cargo/carriers/${carrier.code}`, form);
      await onSaved();
    } catch (err) {
      setError(err);
    }
  };

  const webhookUrl = session.tenant?.id ? `${window.location.origin}/v3/api/hooks/kargonomi/${session.tenant.id}` : '';

  return (
    <Modal title={`${carrier.brandName} — Özel API ve Entegrasyon Ayarları`} size="lg" scrollable onClose={onClose}
      footer={(
        <div className="modal-footer d-flex justify-content-between flex-wrap gap-2">
          <BusyButton className="btn btn-outline-secondary" onClick={() => fetchResources(false)}>
            <i className={`bi bi-${schema.supportsResources ? 'cloud-download' : 'plug'} me-1`} />
            {schema.supportsResources ? schema.resourceButton : 'Bağlantıyı Test Et'}
          </BusyButton>
          <div className="d-flex gap-2">
            <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
            <BusyButton className="btn btn-primary" onClick={save}><i className="bi bi-save me-1" />Kaydet & Cariyle Eşle</BusyButton>
          </div>
        </div>
      )}>
      <div className="modal-body">
        <div className="small text-body-secondary mb-3">{schema.subtitle}</div>
        <ErrorAlert error={error} />

        {resourceMsg && (
          <div className={`alert alert-${resourceMsg.ok ? 'success' : 'warning'} py-2 small d-flex justify-content-between align-items-center`}>
            <span>{resourceMsg.text}</span>
            {creditInfo && <span className="badge text-bg-dark">{creditInfo}</span>}
          </div>
        )}

        <div className="row g-3">
          {schema.envs?.length > 1 ? (
            <div className="col-md-7">
              <label className="form-label" htmlFor="cargo-5">Ortam / API Adresi</label>
              <select id="cargo-5" className="form-select font-monospace" value={form.apiBaseUrl} onChange={(e) => setForm((f) => ({ ...f, apiBaseUrl: e.target.value }))}>
                {schema.envs.map(([url, lbl]) => <option key={url} value={url}>{lbl}</option>)}
                {form.apiBaseUrl && !schema.envs.some(([u]) => u === form.apiBaseUrl) && <option value={form.apiBaseUrl}>{form.apiBaseUrl}</option>}
              </select>
            </div>
          ) : (
            <div className="col-md-7">
              <label className="form-label" htmlFor="cargo-6">API Adresi</label>
              <input id="cargo-6" className="form-control font-monospace" value={form.apiBaseUrl} onChange={(e) => setForm((f) => ({ ...f, apiBaseUrl: e.target.value }))} />
            </div>
          )}

          <div className="col-md-5 d-flex align-items-end gap-3 pb-1">
            <div className="form-check form-switch">
              <input className="form-check-input" type="checkbox" id="ce-en" checked={form.isEnabled} onChange={(e) => setForm((f) => ({ ...f, isEnabled: e.target.checked }))} />
              <label className="form-check-label" htmlFor="ce-en">Aktif</label>
            </div>
            <div className="form-check form-switch">
              <input className="form-check-input" type="checkbox" id="ce-def" checked={form.isDefault} onChange={(e) => setForm((f) => ({ ...f, isDefault: e.target.checked }))} />
              <label className="form-check-label" htmlFor="ce-def">Varsayılan</label>
            </div>
          </div>

          <div className={schema.showSecret ? 'col-md-6' : 'col-12'}>
            <label className="form-label" htmlFor="cargo-7">{schema.keyLabel}</label>
            <input id="cargo-7" className="form-control" type="password" placeholder={carrier.hasCredentials ? 'Kayıtlı (değiştirmek için yeni değer girin)' : ''}
              value={form.apiKey} onChange={(e) => setForm((f) => ({ ...f, apiKey: e.target.value }))} />
          </div>

          {schema.showSecret && (
            <div className="col-md-6">
              <label className="form-label" htmlFor="cargo-8">{schema.secretLabel}</label>
              <input id="cargo-8" className="form-control" type="password" placeholder={carrier.hasCredentials ? 'Kayıtlı (değiştirmek için yeni değer girin)' : ''}
                value={form.apiSecret} onChange={(e) => setForm((f) => ({ ...f, apiSecret: e.target.value }))} />
            </div>
          )}

          {schema.supportsResources ? (
            <div className="col-12">
              <label className="form-label d-flex justify-content-between align-items-center" htmlFor="cargo-9">
                <span>{schema.resourceLabel}</span>
                <button type="button" className="btn btn-link btn-sm p-0 text-decoration-none" disabled={loadingRes} onClick={() => fetchResources(false)}>
                  <i className="bi bi-arrow-clockwise me-1" />{loadingRes ? 'Çekiliyor…' : schema.resourceButton}
                </button>
              </label>
              {resources.length > 0 ? (
                <select id="cargo-9" className="form-select" value={form.accountCode} onChange={(e) => setForm((f) => ({ ...f, accountCode: e.target.value }))}>
                  <option value="">Otomatik / Seçiniz…</option>
                  {resources.map((r) => (
                    <option key={r.id} value={r.id}>
                      {r.name} (#{r.id}){r.detail ? ` — ${r.detail}` : ''}
                    </option>
                  ))}
                </select>
              ) : (
                <input className="form-control font-monospace" placeholder={schema.accountPlaceholder}
                  value={form.accountCode} onChange={(e) => setForm((f) => ({ ...f, accountCode: e.target.value }))} />
              )}
            </div>
          ) : (
            <div className="col-12">
              <label className="form-label" htmlFor="cargo-10">{schema.accountLabel}</label>
              <input id="cargo-10" className="form-control font-monospace" placeholder={schema.accountPlaceholder}
                value={form.accountCode} onChange={(e) => setForm((f) => ({ ...f, accountCode: e.target.value }))} />
            </div>
          )}

          {schema.showWebhookHint && webhookUrl && (
            <div className="col-12">
              <label className="form-label small text-body-secondary" htmlFor="cargo-11">Kargonomi Webhook Bildirim Adresi</label>
              <div className="input-group input-group-sm">
                <input id="cargo-11" className="form-control font-monospace bg-body-tertiary" readOnly value={webhookUrl} />
                <button type="button" className="btn btn-outline-secondary" onClick={async () => {
                  await navigator.clipboard?.writeText(webhookUrl);
                  toast('Webhook adresi kopyalandı.');
                }}><i className="bi bi-clipboard" /></button>
              </div>
            </div>
          )}

          <div className="col-12">
            <div className="p-3 rounded border bg-body-tertiary">
              <div className="row g-2 align-items-center">
                <div className="col-md-8">
                  <div className="form-check form-switch mb-0">
                    <input
                      className="form-check-input"
                      type="checkbox"
                      id="ce-vat-incl"
                      checked={form.settings.pricesIncludeVat}
                      onChange={(e) => setForm((f) => ({ ...f, settings: { ...f.settings, pricesIncludeVat: e.target.checked } }))}
                    />
                    <label className="form-check-label fw-semibold" htmlFor="ce-vat-incl">
                      API fiyatları KDV dahildir (sistem ekstra KDV eklemesin)
                    </label>
                    <div className="form-text mt-1">
                      {form.settings.pricesIncludeVat
                        ? 'Açık: Taşıyıcı API’den dönen tutar nihai KDV dahil fiyat olarak kullanılır; matrah içinden ayrıştırılır.'
                        : 'Kapalı: Taşıyıcı API’den dönen tutar KDV hariç kabul edilir ve sistem seçilen KDV oranını üzerine ekler.'}
                    </div>
                  </div>
                </div>
                <div className="col-md-4">
                  <label className="form-label small mb-1" htmlFor="ce-vat-rate">KDV Oranı (%)</label>
                  <select
                    className="form-select form-select-sm"
                    id="ce-vat-rate"
                    value={String(form.settings.vatRate)}
                    onChange={(e) => setForm((f) => ({ ...f, settings: { ...f.settings, vatRate: Number(e.target.value) } }))}>
                    <option value="20">%20</option>
                    <option value="10">%10</option>
                    <option value="0">%0</option>
                  </select>
                </div>
              </div>
            </div>
          </div>

          <div className="col-12 border-top pt-3 mt-2">
            <div className="small fw-semibold text-body-secondary mb-2">Resmi Şirket / Cari Kart Eşleştirme Bilgileri</div>
            <div className="row g-2">
              <div className="col-12">
                <label className="form-label small" htmlFor="cargo-12">Resmi Şirket Unvanı</label>
                <input id="cargo-12" className="form-control form-control-sm" value={form.legalTitle} onChange={(e) => setForm((f) => ({ ...f, legalTitle: e.target.value }))} />
              </div>
              <div className="col-md-6">
                <label className="form-label small" htmlFor="cargo-13">Vergi Dairesi</label>
                <input id="cargo-13" className="form-control form-control-sm" value={form.taxOffice} onChange={(e) => setForm((f) => ({ ...f, taxOffice: e.target.value }))} />
              </div>
              <div className="col-md-6">
                <label className="form-label small" htmlFor="cargo-14">Vergi Kimlik Numarası (VKN)</label>
                <input id="cargo-14" className="form-control form-control-sm font-monospace" maxLength={11} value={form.taxId}
                  onChange={(e) => setForm((f) => ({ ...f, taxId: e.target.value.replace(/\D/g, '').slice(0, 11) }))} />
              </div>
            </div>
          </div>
        </div>
      </div>
    </Modal>
  );
}

function MovementModal({ shipment, canManage, onClose, onUpdated }) {
  const [status, setStatus] = useState(shipment.status);
  const [location, setLocation] = useState(shipment.receiverCity || 'Aktarma Merkezi');
  const [description, setDescription] = useState('Gönderi durumu güncellendi.');
  const [error, setError] = useState(null);

  const advance = async () => {
    setError(null);
    try {
      await api.post(`/v3/api/cargo/shipments/${shipment.id}/status`, { status, location, description });
      await onUpdated();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Modal title={`Kargo Hareketleri — ${shipment.trackingNumber || shipment.id.slice(0, 8)}`} size="lg" onClose={onClose}
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Kapat</button>
          {canManage && <BusyButton className="btn btn-primary" onClick={advance}><i className="bi bi-check2-circle me-1" />Hareket Ekle</BusyButton>}
        </div>
      )}>
      <div className="modal-body">
        <ErrorAlert error={error} />
        <div className="list-group mb-3">
          {(shipment.history || []).map((h, i) => (
            <div key={i} className="list-group-item d-flex justify-content-between align-items-start">
              <div>
                <div className="fw-semibold">{h.status} | <span className="text-body-secondary">{h.location}</span></div>
                <div className="small text-body-secondary">{h.description}</div>
              </div>
              <span className="small text-body-secondary">{fmtDate(h.at)}</span>
            </div>
          ))}
        </div>
        {canManage && (
          <div className="row g-2 border-top pt-3">
            <div className="col-md-4">
              <label className="form-label small" htmlFor="cargo-15">Yeni Durum</label>
              <select id="cargo-15" className="form-select form-select-sm" value={status} onChange={(e) => setStatus(e.target.value)}>
                {STATUS_STEPS.filter((s) => s !== 'Taslak' && s !== 'İptal Edildi').map((s) => <option key={s} value={s}>{s}</option>)}
              </select>
            </div>
            <div className="col-md-4">
              <label className="form-label small" htmlFor="cargo-16">Konum / Şube</label>
              <input id="cargo-16" className="form-control form-control-sm" value={location} onChange={(e) => setLocation(e.target.value)} />
            </div>
            <div className="col-md-4">
              <label className="form-label small" htmlFor="cargo-17">Açıklama</label>
              <input id="cargo-17" className="form-control form-control-sm" value={description} onChange={(e) => setDescription(e.target.value)} />
            </div>
          </div>
        )}
      </div>
    </Modal>
  );
}
