import { useEffect, useState } from 'react';
import { api } from '../../api.js';
import { BusyButton, Card, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { Switch } from '../../components/inputs.jsx';

const TIMESTAMP_AUTH = [['None', 'Kimlik gerekmiyor'], ['Basic', 'Kullanıcı adı ve parola (HTTP Basic)'], ['KamuSm', 'Kamu SM müşteri numarası ve parola']];

export function TimestampCard() {
  const toast = useToast();
  const { data, loading, error, setData } = useLoad(() => api.get('/v3/api/settings/timestamp'), []);
  const [form, setForm] = useState(null);
  const [saveError, setSaveError] = useState(null);
  useEffect(() => {
    if (data) setForm({ url: data.url || '', auth: data.auth, userName: data.userName || '', password: '', clearPassword: false });
  }, [data]);
  const set = (key) => (e) => setForm((f) => ({ ...f, [key]: e.target.value }));
  const save = async () => {
    setSaveError(null);
    try {
      setData(await api.put('/v3/api/settings/timestamp', { ...form, url: form.url.trim() || null, userName: form.userName.trim() || null, password: form.password || null }));
      toast('Zaman damgası ayarı kaydedildi.');
    } catch (err) {
      setSaveError(err);
    }
  };
  const test = async () => {
    setSaveError(null);
    try {
      const r = await api.post('/v3/api/settings/timestamp/test', {});
      toast(`Zaman damgası alındı: ${new Date(r.time).toLocaleString('tr-TR', { timeZone: 'Europe/Istanbul' })}`);
    } catch (err) {
      setSaveError(err);
    }
  };
  return (
    <Card title="Zaman damgası (e-Arşiv raporu)" icon="clock" className="mt-4">
      <ErrorAlert error={error || saveError} />
      {loading || !form ? (error ? null : <Spinner />) : (
        <div className="row g-3">
          <div className="col-md-6"><label className="form-label" htmlFor="ts-url">Hizmet adresi</label>
            <input className="form-control font-monospace" id="ts-url" maxLength={400} value={form.url} onChange={set('url')} />
            <div className="form-text">Kamu SM veya BTK’nın yetkilendirdiği sağlayıcının size verdiği adres.</div></div>
          <div className="col-md-6"><label className="form-label" htmlFor="ts-auth">Kimlik doğrulama</label>
            <select className="form-select" id="ts-auth" value={form.auth} onChange={set('auth')}>{TIMESTAMP_AUTH.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select>
            {form.auth === 'KamuSm' && <div className="form-text">Kamu SM bu giriş biçimini yayımlamıyor; gerçek hesapla denenmedi. Kullanmadan önce “Dene” ile doğrulayın.</div>}</div>
          {form.auth !== 'None' && <>
            <div className="col-md-6"><label className="form-label" htmlFor="ts-user">Kullanıcı / müşteri no</label><input className="form-control" id="ts-user" maxLength={200} autoComplete="off" value={form.userName} onChange={set('userName')} /></div>
            <div className="col-md-6"><label className="form-label" htmlFor="ts-pass">Parola</label>
              <input className="form-control" id="ts-pass" type="password" maxLength={500} autoComplete="new-password" placeholder={data.hasPassword ? 'Kayıtlı; değiştirmek için yazın' : ''} value={form.password} onChange={set('password')} /></div>
          </>}
          {data.hasPassword && <div className="col-12"><Switch id="ts-clear" label="Kayıtlı parolayı sil" checked={form.clearPassword} onChange={(v) => setForm((f) => ({ ...f, clearPassword: v }))} /></div>}
          <div className="col-12 d-flex flex-wrap align-items-center gap-2">
            <BusyButton onClick={save}>Zaman damgası ayarını kaydet</BusyButton>
            <BusyButton className="btn btn-outline-secondary" disabled={!data.configured} onClick={test}>Dene</BusyButton>
            <span className="small text-body-secondary">Deneme, ücretli hesapta bir kontör harcar.</span>
          </div>
        </div>
      )}
    </Card>
  );
}
