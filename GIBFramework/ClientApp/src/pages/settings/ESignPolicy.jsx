import { useEffect, useState } from 'react';
import { api } from '../../api.js';
import { fmtDate } from '../../format.js';
import { useSession } from '../../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Spinner, useDialogs, useLoad, useToast } from '../../components/ui.jsx';
import { Switch } from '../../components/inputs.jsx';
import { DaysBadge } from './ESignParts.jsx';

const keyLabel = (key) => (key.mode === 'Pkcs11' ? `HSM / PKCS#11 (${key.module})` : `Windows sertifika deposu (${key.storeLocation})`);

export function PolicyCard({ policy, setPolicy }) {
  const toast = useToast();
  const { can } = useSession();
  const [form, setForm] = useState(null);
  const [error, setError] = useState(null);
  useEffect(() => {
    if (policy) setForm({ method: policy.method, autoApprove: policy.autoApprove, autoApproveLimit: policy.autoApproveLimit ?? '' });
  }, [policy]);
  if (!form) return <Spinner />;
  const editable = can('SettingsManage');
  const save = async () => {
    setError(null);
    try {
      setPolicy(await api.put('/v3/api/esign/policy', { ...form, autoApproveLimit: form.autoApproveLimit === '' ? null : Number(form.autoApproveLimit) }));
      toast('İmzalama ayarları kaydedildi.');
    } catch (err) {
      setError(err);
    }
  };
  const methods = [
    ['Device', 'USB cihaz ile', 'Onaylanan faturalar kuyrukta bekler. Mali mühür veya e-imza takılı bilgisayardan, PIN onayıyla tek tek ya da toplu imzalanır.'],
    ['Server', 'Sunucu veya HSM ile', 'Onaylanan faturalar bilgisayarınız kapalıyken de sunucuda imzalanır ve gönderilir. Platform yöneticisinin firmaya bir anahtar ataması gerekir.'],
  ];
  return (
    <Card title="İmzalama yöntemi ve otomatik faturalama" icon="sliders">
      <ErrorAlert error={error} />
      <fieldset disabled={!editable}>
        <legend className="fs-6 fw-semibold">İmzalama yöntemi</legend>
        <div className="row g-3 mb-4">
          {methods.map(([value, label, text]) => (
            <div className="col-md-6" key={value}>
              <div className="form-check border rounded p-3 ps-5 h-100">
                <input className="form-check-input" type="radio" name="es-method" id={`es-method-${value}`} checked={form.method === value} disabled={value === 'Server' && !policy.serverKey} onChange={() => setForm({ ...form, method: value })} />
                <label className="form-check-label fw-semibold" htmlFor={`es-method-${value}`}>{label}</label>
                <div className="small text-body-secondary">{text}</div>
              </div>
            </div>
          ))}
        </div>
        <legend className="fs-6 fw-semibold">Otomatik faturalama</legend>
        <Switch id="es-auto" label="Ödemesi alınan siparişlerin faturasını kendiliğinden onayla" checked={form.autoApprove} onChange={(v) => setForm({ ...form, autoApprove: v })}
          hint="WooCommerce, Shopify, WHMCS, WISECP, pazaryeri ve API siparişlerinde geçerlidir. Mükellef sorgusu, vergi hesabı ve belge doğrulaması geçmeyen, ödemesi bildirilmeyen veya olası mükerrer siparişler elle onay bekler." />
        <div className="row mt-3"><div className="col-md-5">
          <label className="form-label" htmlFor="es-limit">Otomatik onay üst sınırı (TL)</label>
          <input className="form-control" id="es-limit" type="number" min="0.01" step="0.01" placeholder="Sınır yok" value={form.autoApproveLimit} disabled={!form.autoApprove} onChange={(e) => setForm({ ...form, autoApproveLimit: e.target.value })} />
          <div className="form-text">Üstündeki ve dövizli faturalar elle onay bekler.</div>
        </div></div>
      </fieldset>
      <div className="d-flex flex-wrap align-items-center gap-3 mt-3">
        {editable ? <BusyButton onClick={save}>Ayarları kaydet</BusyButton> : <span className="small text-body-secondary">Bu ayarları değiştirme yetkiniz yok.</span>}
        {policy.updatedAt && <span className="small text-body-secondary">Son değişiklik: {policy.updatedBy}, {fmtDate(policy.updatedAt)}</span>}
      </div>
    </Card>
  );
}

function KeyPicker({ setPolicy }) {
  const toast = useToast();
  const { data, loading, error, reload } = useLoad(() => api.get('/v3/api/esign/server-keys'), []);
  const [assignError, setAssignError] = useState(null);
  const assign = ({ key }) => async () => {
    setAssignError(null);
    try {
      setPolicy(await api.put('/v3/api/esign/server-key', { source: key.mode, thumbprint: key.thumbprint, storeLocation: key.storeLocation, module: key.module }));
      toast('Sunucu imza anahtarı atandı.');
    } catch (err) {
      setAssignError(err);
    }
  };
  return (
    <div className="border-top pt-3 mt-3">
      <div className="d-flex justify-content-between align-items-center mb-2"><strong className="small">Sunucuda bulunan anahtarlar</strong>
        <BusyButton className="btn btn-sm btn-outline-primary" onClick={reload}>Yeniden tara</BusyButton></div>
      <ErrorAlert error={error || assignError} />
      {data?.modules.map((m) => <div key={m.name} className={`small mb-2 ${m.available ? 'text-success' : 'text-danger'}`}><i className={`bi bi-${m.available ? 'check-circle' : 'x-circle'} me-1`} />HSM modülü {m.name}: {m.available ? 'bağlı' : m.problem}</div>)}
      {loading ? <Spinner /> : data?.certificates.length ? (
        <div className="table-responsive"><table className="table align-middle mb-0">
          <thead className="table-light"><tr><th>Sertifika</th><th>Kaynak</th><th>VKN / TCKN</th><th>Geçerlilik</th><th className="text-end">İşlem</th></tr></thead>
          <tbody>{data.certificates.map(({ key, certificate: c }) => (
            <tr key={`${key.mode}:${key.module}:${key.storeLocation}:${key.thumbprint}`}>
              <td><div className="fw-semibold">{c.commonName}</div><div className="small text-body-secondary">{c.algorithm}</div></td>
              <td className="small">{keyLabel(key)}</td>
              <td className="mono small">{c.ownerTaxId || '—'}</td>
              <td className="small"><div>{fmtDate(c.validTo)}</div><DaysBadge valid={c.isValidNow} days={c.daysLeft} /></td>
              <td className="text-end"><BusyButton className="btn btn-sm btn-primary" disabled={!c.matchesTenantTaxId || !c.isValidNow} title={c.matchesTenantTaxId ? '' : 'Sertifika bu firmaya ait değil'} onClick={assign({ key })}>Bu firmaya ata</BusyButton></td>
            </tr>
          ))}</tbody>
        </table></div>
      ) : !error && <Empty icon="hdd-network">Sunucuda özel anahtarı olan sertifika bulunamadı. HSM modülleri sunucunun appsettings.json dosyasında, Signing:Modules altında tanımlanır.</Empty>}
    </div>
  );
}

export function ServerKeyCard({ policy, setPolicy, isPlatformAdmin }) {
  const toast = useToast();
  const dialogs = useDialogs();
  const { can } = useSession();
  const [result, setResult] = useState(null);
  const key = policy?.serverKey;
  const test = async () => {
    setResult(null);
    setResult(await api.post('/v3/api/esign/server-key/test', {}));
  };
  const remove = async () => {
    if (!await dialogs.confirm('Sunucu anahtarını kaldır', 'Bu firmanın faturaları artık sunucuda kendiliğinden imzalanmayacak; USB cihaz bekleyecek. Devam edilsin mi?', 'Kaldır')) return;
    setPolicy(await api.del('/v3/api/esign/server-key'));
    toast('Sunucu imza anahtarı kaldırıldı.', 'info');
  };
  return (
    <Card title="Sunucu ve HSM bağlantısı" icon="hdd-network" className="mt-4" actions={key && (
      <div className="d-flex gap-2">
        {can('SettingsManage') && <BusyButton className="btn btn-sm btn-outline-primary" onClick={test}>Bağlantıyı ve imzayı dene</BusyButton>}
        {isPlatformAdmin && <BusyButton className="btn btn-sm btn-outline-danger" onClick={remove}>Kaldır</BusyButton>}
      </div>
    )}>
      {key ? (
        <dl className="kv mb-0">
          <dt>Kaynak</dt><dd>{keyLabel(key)}</dd>
          <dt>Parmak izi</dt><dd className="mono text-break">{key.thumbprint}</dd>
          <dt>Yetkilendiren</dt><dd>{policy.keyApprovedBy}, {fmtDate(policy.keyApprovedAt)}</dd>
        </dl>
      ) : <p className="small text-body-secondary mb-0">Bu firmaya atanmış sunucu anahtarı yok. USB mali mühür sunucuya kopyalanamaz; bilgisayar kapalıyken imza için firmanın HSM'de tutulan veya sunucuya kurulu kendi sertifikası gerekir.</p>}
      {result && (result.ready
        ? <div className="alert alert-success small mt-3 mb-0" role="status">İmza denemesi başarılı. Sertifika geçerli ({result.certificate.algorithm}, iptal denetimi: {result.certificate.revocationSource}).</div>
        : <div className="alert alert-danger small mt-3 mb-0" role="alert">{result.message}</div>)}
      {isPlatformAdmin && <KeyPicker setPolicy={setPolicy} />}
    </Card>
  );
}
