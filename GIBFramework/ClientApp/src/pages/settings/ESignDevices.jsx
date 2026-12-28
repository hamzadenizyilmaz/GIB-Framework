import { useCallback, useEffect, useState } from 'react';
import { api } from '../../api.js';
import {
  checkGibOfficialSigner, checkLocalBridge, connectBridgeCertificate, GIB_OFFICIAL_SIGNER_URL, listBridgeCertificates, LOCAL_BRIDGE_URL, pairBridge, registerBridgeDevice, testBridgeSign, unpairBridge,
} from '../../esignBridge.js';
import { fmtDate } from '../../format.js';
import { BusyButton, Card, Empty, ErrorAlert, Spinner, useDialogs, useLoad, useToast } from '../../components/ui.jsx';
import { CategoryBadge, DaysBadge } from './ESignParts.jsx';

function StateBox({ icon, title, address, state, tone, children }) {
  return (
    <div className="col-md-6">
      <div className={`border rounded p-3 h-100 ${tone === 'success' ? 'border-success bg-success-subtle bg-opacity-10' : 'bg-body-tertiary'}`}>
        <div className="d-flex justify-content-between align-items-center mb-1">
          <strong className="small"><i className={`bi bi-${icon} me-1`} />{title}</strong>
          <span className={`badge text-bg-${tone}`}>{state}</span>
        </div>
        <div className="small text-body-secondary mono mb-2">{address}</div>
        <div className="small text-body-secondary">{children}</div>
      </div>
    </div>
  );
}

export function DesktopBridgeCard({ status, onConnected, onDevices }) {
  const toast = useToast();
  const [bridge, setBridge] = useState(null);
  const [gibSigner, setGibSigner] = useState(null);
  const [certificates, setCertificates] = useState([]);
  const [error, setError] = useState(null);

  const probe = useCallback(async () => {
    setError(null);
    const [found, official] = await Promise.all([checkLocalBridge(), checkGibOfficialSigner()]);
    setBridge(found);
    setGibSigner(official);
    setCertificates([]);
    if (!found.paired) return;
    try {
      const items = await listBridgeCertificates();
      setCertificates(items);
      await registerBridgeDevice(found.info, items);
      onDevices();
    } catch (err) {
      setError(err);
    }
  }, [onDevices]);

  useEffect(() => { probe(); }, [probe]);

  const guard = (action) => async () => {
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(err);
    }
  };
  const pair = guard(async () => {
    const reply = await pairBridge();
    toast(`${reply.machine} bu panelle eşleştirildi.`);
    await probe();
  });
  const unpair = guard(async () => {
    await unpairBridge();
    toast('Masaüstü eşleşmesi kaldırıldı.', 'info');
    await probe();
  });
  const connect = (certificate) => guard(async () => {
    await testBridgeSign(certificate.thumbprint, certificate.storeLocation);
    await connectBridgeCertificate(certificate);
    toast(`Mali mühür / e-imza bağlandı: ${certificate.commonName}`);
    await onConnected();
  });

  const bridgeText = !bridge ? 'Masaüstü uygulaması aranıyor…'
    : !bridge.available ? 'Kendi bilgisayarınızdaki USB mali mühür veya e-imzayı kullanmak için GIB Framework Masaüstü uygulamasını açın.'
      : bridge.paired ? `${bridge.info.machine} (v${bridge.info.version}). Özel anahtar karttan çıkmaz; PIN'i yalnız kart sürücüsü görür.`
        : 'Uygulama çalışıyor, ancak bu panelle eşleştirilmemiş. Eşleştir düğmesine basıp bilgisayarınızda açılan pencereyi onaylayın.';

  return (
    <Card title="Masaüstü uygulaması bağlantısı" icon="pc-display" actions={(
      <div className="d-flex flex-wrap gap-2">
        {bridge?.available && !bridge.paired && <BusyButton className="btn btn-sm btn-primary" onClick={pair}><i className="bi bi-link-45deg me-1" />Eşleştir</BusyButton>}
        {bridge?.paired && <BusyButton className="btn btn-sm btn-outline-danger" onClick={unpair}>Eşleşmeyi kaldır</BusyButton>}
        <BusyButton className="btn btn-sm btn-outline-primary" onClick={probe}><i className="bi bi-arrow-clockwise me-1" />Yeniden tara</BusyButton>
      </div>
    )}>
      <div className="row g-3 mb-3">
        <StateBox icon="pc-display" title="GIB Framework Masaüstü" address={LOCAL_BRIDGE_URL} tone={!bridge ? 'secondary' : bridge.paired ? 'success' : 'warning'}
          state={!bridge ? 'Kontrol…' : !bridge.available ? 'Algılanmadı' : bridge.paired ? 'Eşleşti' : 'Eşleşme bekliyor'}>{bridgeText}</StateBox>
        <StateBox icon="bank" title="GİB resmî imzalama aracı" address={GIB_OFFICIAL_SIGNER_URL} tone={gibSigner?.available ? 'success' : 'secondary'}
          state={!gibSigner ? 'Kontrol…' : gibSigner.available ? 'Aktif' : 'Kapalı veya kurulu değil'}>GİB e-Fatura Portal işlemlerinin kullandığı, GİB'in dağıttığı yerel imza servisi.</StateBox>
      </div>
      <ErrorAlert error={error} />
      {bridge?.paired && (certificates.length ? (
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead className="table-light"><tr><th>Sertifika</th><th>Tür</th><th>VKN / TCKN</th><th>Anahtar</th><th>Geçerlilik</th><th className="text-end">Bağlantı</th></tr></thead>
            <tbody>
              {certificates.map((c) => {
                const current = status.session?.connected && status.session.source === 'LocalBridge' && status.session.thumbprint === c.thumbprint;
                return (
                  <tr key={`${c.storeLocation}:${c.thumbprint}`} className={current ? 'table-success' : ''}>
                    <td><div className="fw-semibold">{c.commonName || c.subject}</div><div className="small text-body-secondary mono">{c.thumbprint.slice(0, 16)}…</div></td>
                    <td><CategoryBadge category={c.category} /></td>
                    <td className="mono small">{c.ownerTaxId || '—'}</td>
                    <td className="small">{c.algorithm}</td>
                    <td className="small"><div>{fmtDate(c.validTo)}</div><DaysBadge valid={c.isValidNow} days={c.daysLeft} /></td>
                    <td className="text-end"><BusyButton className={`btn btn-sm ${current ? 'btn-success' : 'btn-primary'}`} disabled={!c.hasPrivateKey || !c.isValidNow} onClick={connect(c)}>
                      <i className="bi bi-usb-symbol me-1" />{current ? 'Bağlı' : 'PIN ile bağlan'}</BusyButton></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : !error && <Empty icon="usb-plug">Bu bilgisayarda özel anahtarı olan sertifika bulunamadı. Kartı takıp yeniden tarayın.</Empty>)}
    </Card>
  );
}

export function DevicesCard({ version }) {
  const toast = useToast();
  const dialogs = useDialogs();
  const { data, loading, error, reload } = useLoad(() => api.get('/v3/api/esign/devices'), [version]);
  const revoke = (device) => async () => {
    if (!await dialogs.confirm('Cihazı kaldır', `${device.name} bu firmanın faturalarını imzalayamayacak. Kaldırılsın mı?`, 'Kaldır')) return;
    await api.del(`/v3/api/esign/devices/${device.id}`);
    toast('İmza cihazı kaldırıldı.', 'info');
    await reload();
  };
  const restore = (device) => async () => {
    await api.post(`/v3/api/esign/devices/${device.id}/restore`, {});
    toast('İmza cihazına yeniden izin verildi.');
    await reload();
  };
  return (
    <Card title="Bağlı cihazlar" icon="usb-drive" className="mt-4">
      <ErrorAlert error={error} />
      {loading ? <Spinner /> : data?.length ? (
        <div className="table-responsive">
          <table className="table align-middle mb-0">
            <thead className="table-light"><tr><th>Bilgisayar</th><th>Kullanıcı</th><th>Sertifikalar</th><th>Son görülme</th><th>Durum</th><th className="text-end">İşlem</th></tr></thead>
            <tbody>
              {data.map((d) => (
                <tr key={d.id}>
                  <td><div className="fw-semibold">{d.name}</div><div className="small text-body-secondary">{d.appVersion ? `v${d.appVersion}` : ''}</div></td>
                  <td className="small">{d.userId}</td>
                  <td className="small">{d.certificates.length ? d.certificates.map((c) => <div key={c.thumbprint} className="mono">{c.ownerTaxId} · {c.algorithm} · {fmtDate(c.validTo)}</div>) : 'Kart takılı değil'}</td>
                  <td className="small">{fmtDate(d.lastSeenAt)}</td>
                  <td><span className={`badge text-bg-${d.revokedAt ? 'danger' : d.online ? 'success' : 'secondary'}`}>{d.revokedAt ? 'Kaldırıldı' : d.online ? 'Çevrimiçi' : 'Çevrimdışı'}</span></td>
                  <td className="text-end">{d.revokedAt
                    ? <BusyButton className="btn btn-sm btn-outline-primary" onClick={restore(d)}>Yeniden izin ver</BusyButton>
                    : <BusyButton className="btn btn-sm btn-outline-danger" onClick={revoke(d)}>Kaldır</BusyButton>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : !error && <Empty icon="pc-display">Henüz kayıtlı imza cihazı yok. Masaüstü uygulamasını eşleştirdiğinizde burada görünür.</Empty>}
    </Card>
  );
}
