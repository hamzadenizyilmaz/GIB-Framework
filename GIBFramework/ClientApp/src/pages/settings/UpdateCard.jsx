import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router';
import { api } from '../../api.js';
import { fmtDate } from '../../format.js';
import { BusyButton, Card, ErrorAlert, useDialogs, useToast } from '../../components/ui.jsx';
import { useSession } from '../../session.jsx';

const API = '/v3/api/system/updates';

const PHASES = {
  Downloading: 'Paket indiriliyor',
  Verified: 'Paket doğrulandı',
  Queued: 'Kurulum sırada',
  Checking: 'Ön koşullar denetleniyor',
  Extracting: 'Paket yeniden doğrulanıyor ve açılıyor',
  Draining: 'Süren işlemlerin bitmesi bekleniyor',
  Stopping: 'Uygulama kapatılıyor',
  UpdatingDatabase: 'Veritabanı yedekleniyor ve güncelleniyor',
  Replacing: 'Program dosyaları değiştiriliyor',
  Starting: 'Uygulama açılıyor',
  RollingBack: 'Önceki sürüm geri yükleniyor',
  Succeeded: 'Tamamlandı',
  RolledBack: 'Kurulum geri alındı',
  Postponed: 'Kurulum ertelendi',
  Failed: 'Tamamlanamadı',
  RollbackFailed: 'Geri alma başarısız, müdahale gerekli',
};
const phaseLabel = (job) => (job.phase === 'Verifying' ? (job.kind === 'Stage' ? 'Paket doğrulanıyor' : 'Yeni sürüm doğrulanıyor') : PHASES[job.phase] || job.phase);
const TONES = { Succeeded: 'success', Verified: 'success', RolledBack: 'warning', Postponed: 'warning', Failed: 'danger', RollbackFailed: 'danger' };

const isRestart = (error) => ['NETWORK', 'TIMEOUT', 'INVALID_RESPONSE'].includes(error?.code) || [502, 503, 504].includes(error?.status);

function useUpdates() {
  const [state, setState] = useState({ data: null, error: null, offline: false });
  const latest = useRef(null);

  const load = useCallback(async (signal) => {
    try {
      const data = await api.get(API, { signal });
      latest.current = data;
      setState({ data, error: null, offline: false });
    } catch (error) {
      if (error?.code === 'ABORTED') return;
      const installing = latest.current?.job && !latest.current.job.finished;
      setState((s) => (installing && isRestart(error) ? { ...s, error: null, offline: true } : { ...s, error, offline: false }));
    }
  }, []);

  const { data, offline } = state;
  const active = offline || data?.checking || (data?.stage && !['Verified', 'Failed'].includes(data.stage.phase)) || (data?.job && !data.job.finished);
  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal);
    const id = setInterval(() => { if (!document.hidden) load(controller.signal); }, active ? 2000 : 60000);
    return () => {
      clearInterval(id);
      controller.abort();
    };
  }, [active, load]);
  return { ...state, load };
}

function JobProgress({ job, offline }) {
  const tone = TONES[job.phase] || 'primary';
  return (
    <div className="border rounded p-3 mb-3" role="status" aria-live="polite">
      <div className="d-flex flex-wrap justify-content-between gap-2 mb-2">
        <strong>{job.kind === 'Rollback' ? `v${job.version} sürümüne dönüş` : `v${job.version}`}</strong>
        <span className={`badge text-bg-${tone}`}>{offline ? 'Uygulama yeniden başlıyor' : phaseLabel(job)}</span>
      </div>
      {!job.finished && (
        <div className="progress mb-2" role="progressbar" aria-label="Güncelleme ilerlemesi" aria-valuenow={job.progress} aria-valuemin={0} aria-valuemax={100} style={{ height: '.45rem' }}>
          <div className="progress-bar" style={{ width: `${Math.max(3, job.progress)}%` }} />
        </div>
      )}
      {offline && <div className="small text-body-secondary">Bağlantının kesilmesi bu aşamada beklenir. Uygulama açılınca işlem kaydı buradan sürer.</div>}
      {!offline && job.phase === 'Queued' && job.notBefore && new Date(job.notBefore) > new Date() && <div className="small text-body-secondary">Planlanan başlangıç: {fmtDate(job.notBefore)}</div>}
      {job.message && <div className="small">{job.message}</div>}
      {job.errorCode && <div className="small text-body-secondary">Kod: <code>{job.errorCode}</code></div>}
    </div>
  );
}

export function UpdateCard({ onRestarting }) {
  const { data, error, offline, load } = useUpdates();
  const firstVersion = useRef(null);
  if (data && !firstVersion.current) firstVersion.current = data.installedVersion;
  useEffect(() => { onRestarting?.(offline); }, [offline, onRestarting]);
  const session = useSession();
  const dialogs = useDialogs();
  const toast = useToast();
  const [actionError, setActionError] = useState(null);
  if (!session.can('PlatformAdmin')) return null;

  const act = (work, message) => async () => {
    setActionError(null);
    try {
      if (await work() === false) return;
      toast(message);
    } catch (e) {
      setActionError(e);
    }
    await load();
  };

  const confirmed = async (title, body, submitText, submit) => {
    const form = await dialogs.form({
      title, body: <p>{body}</p>, submitText,
      fields: [
        { name: 'password', label: 'Mevcut şifreniz', type: 'password', required: true, autocomplete: 'current-password' },
        { name: 'totpCode', label: 'Doğrulama kodu (iki adımlı doğrulama açıksa)', pattern: '[0-9]{6}', invalid: '6 haneli kodu girin.', inputmode: 'numeric', autocomplete: 'one-time-code' },
      ],
    });
    if (!form) return false;
    await submit({ password: form.password, totpCode: form.totpCode || null });
    return true;
  };

  const candidate = data?.candidate;
  const available = data?.availability === 'Available';
  const mode = data?.policy?.mode;
  const canInstall = ['Approval', 'Automatic'].includes(mode) && data?.trustConfigured;
  const staged = available && data?.staged?.releaseId === candidate?.releaseId ? data.staged : null;
  const job = data?.job;
  const busy = Boolean(job && !job.finished) || Boolean(data?.stage && !['Verified', 'Failed'].includes(data.stage.phase));
  const databaseNote = staged?.databaseChange ? ' Veritabanı da güncellenecek; değişiklikten önce yedeği alınır.' : '';
  const databaseBlocked = Boolean(staged?.databaseChange && data.helper.available && data.helper.databaseProblem);
  const install = (inWindow) => act(() => confirmed(
    inWindow ? 'Bakım saatinde kur' : 'Şimdi kur',
    inWindow ? `v${candidate.version}, ${fmtDate(data.nextWindow.start)} ile ${fmtDate(data.nextWindow.end)} arasında kurulacak. Uygulama kısa süre kapanır.${databaseNote}`
      : `v${candidate.version} hemen kurulacak. Yeni işlemler durdurulur, süren işlemler tamamlanır ve uygulama kısa süre kapanır.${databaseNote}`,
    'Kur', (credentials) => api.post(`${API}/apply`, { releaseId: candidate.releaseId, inWindow, ...credentials })), 'Kurulum isteği alındı.');

  return (
    <Card title="Sürüm ve güncelleme" icon="cloud-arrow-down" className="mb-4"
      actions={data?.enabled && mode !== 'Off' && (
        <BusyButton className="btn btn-sm btn-outline-primary" disabled={data.checking} onClick={act(() => api.post(`${API}/check`), 'Denetim başlatıldı.')}>
          {data.checking ? 'Denetleniyor…' : 'Güncellemeleri denetle'}
        </BusyButton>
      )}>
      <ErrorAlert error={error || actionError} />
      {data && (
        <>
          {(offline || (job && (!job.finished || job.phase !== 'Succeeded'))) && <JobProgress job={job} offline={offline} />}
          {data.stage && data.stage.phase !== 'Verified' && !(job && !job.finished) && <JobProgress job={{ ...data.stage, kind: 'Stage', finished: data.stage.phase === 'Failed' }} />}
          {data.installedVersion !== firstVersion.current && (
            <div className="alert alert-success d-flex flex-wrap justify-content-between align-items-center gap-2" role="status">
              <span>Sunucu v{data.installedVersion} sürümüne geçti. Yeni ekranlar için paneli yenileyin.</span>
              <button type="button" className="btn btn-sm btn-success" onClick={() => window.location.reload()}>Paneli yenile</button>
            </div>
          )}
          {data.problem && <div className="alert alert-danger">{data.problem}</div>}
          <dl className="kv mb-3">
            <dt>Kurulu sürüm</dt><dd>v{data.installedVersion}</dd>
            <dt>Durum</dt>
            <dd>
              {!data.enabled || mode === 'Off' ? 'Denetim kapalı'
                : data.availability === 'Unknown' ? 'Henüz denetlenmedi'
                  : available ? <strong>v{data.candidateVersion} kurulabilir</strong>
                    : data.availability === 'NoPackage' ? `v${data.candidateVersion} yayımlandı, kurulabilir paket yok`
                      : data.checkFailed ? 'Son başarılı denetimde güncel' : 'Güncel'}
            </dd>
            <dt>Son başarılı denetim</dt><dd>{data.lastSuccessAt ? fmtDate(data.lastSuccessAt) : '—'}</dd>
            {candidate && <><dt>Kanaldaki son yayın</dt><dd>{candidate.tag}{candidate.prerelease && <span className="badge text-bg-warning ms-2">Ön sürüm</span>}{candidate.packageProblem && <div className="small text-body-secondary">{candidate.packageProblem}</div>}</dd></>}
          </dl>
          {data.error && (
            <div className="alert alert-warning py-2 small" role="status">
              Son denetim başarısız: {data.error.message} <code>{data.error.code}</code>
              {data.retryAt && new Date(data.retryAt) > new Date() && <div>Yeniden deneme: {fmtDate(data.retryAt)}</div>}
            </div>
          )}
          {available && candidate.notes && (
            <details className="mb-3">
              <summary>Sürüm notları</summary>
              <pre className="small border rounded p-3 mt-2 mb-0 text-wrap" style={{ maxHeight: '18rem', overflow: 'auto' }}>{candidate.notes}</pre>
            </details>
          )}
          {data.enabled && !data.trustConfigured && <div className="alert alert-info py-2 small">Yayın anahtarı tanımlı değil. Yeni sürümler bildirilir, panelden indirilip kurulamaz.</div>}
          {available && canInstall && !data.helper.available && <div className="alert alert-info py-2 small">{data.helper.problem} Paketi indirip doğrulayabilirsiniz; kurulum için yardımcı uygulamayı çalıştırın veya elle dağıtım yapın.</div>}
          {staged?.databaseChange && <div className={`alert alert-${databaseBlocked ? 'warning' : 'info'} py-2 small`}>{databaseBlocked ? data.helper.databaseProblem : 'Bu sürüm program dosyalarıyla birlikte veritabanını da günceller. Önce veritabanı yedeği alınır.'}</div>}
          <div className="d-flex flex-wrap gap-2">
            {available && canInstall && !staged && <BusyButton className="btn btn-primary" disabled={busy} onClick={act(() => api.post(`${API}/stage`, { releaseId: candidate.releaseId }), 'İndirme başlatıldı.')}>İndir ve doğrula</BusyButton>}
            {staged && canInstall && (
              <>
                <BusyButton className="btn btn-primary" disabled={busy || databaseBlocked || !data.helper.available} onClick={install(true)}>Bakım saatinde kur</BusyButton>
                <BusyButton className="btn btn-outline-primary" disabled={busy || databaseBlocked || !data.helper.available} onClick={install(false)}>Şimdi kur</BusyButton>
              </>
            )}
            {data.previousVersion && (
              <BusyButton className="btn btn-outline-danger" disabled={busy || !data.helper.available} onClick={act(() => confirmed('Önceki sürüme dön',
                `v${data.previousVersion} sürümü yeniden kurulacak. Veritabanı ve belgeler değişmez. Uygulama kısa süre kapanır.`, 'Geri dön',
                (credentials) => api.post(`${API}/rollback`, credentials)), 'Geri dönüş isteği alındı.')}>Önceki sürüme dön</BusyButton>
            )}
            <Link className="btn btn-outline-secondary" to="/settings/system-settings#guncelleme">Güncelleme ayarları</Link>
          </div>
        </>
      )}
    </Card>
  );
}

const DAYS = [['Monday', 'Pazartesi'], ['Tuesday', 'Salı'], ['Wednesday', 'Çarşamba'], ['Thursday', 'Perşembe'], ['Friday', 'Cuma'], ['Saturday', 'Cumartesi'], ['Sunday', 'Pazar']];
const MODES = [
  ['Off', 'Kapalı', 'GitHub denetlenmez.'],
  ['Notify', 'Yalnız bildir', 'Yeni sürüm gösterilir; panelden indirilip kurulmaz.'],
  ['Approval', 'Onayla kur', 'Paketi yönetici indirir ve kurar.'],
  ['Automatic', 'Yamaları otomatik kur', 'Doğrulanmış yamalar bakım penceresinde kendiliğinden kurulur. Veritabanını değiştiren sürümler onayınızı bekler.'],
];

export function UpdatePolicyCard() {
  const toast = useToast();
  const { hash } = useLocation();
  const root = useRef(null);
  const [form, setForm] = useState(null);
  const [error, setError] = useState(null);
  const load = useCallback(() => {
    setError(null);
    return api.get(API).then((d) => setForm(d.policy)).catch(setError);
  }, []);
  useEffect(() => { load(); }, [load]);
  const loaded = Boolean(form);
  useEffect(() => { if (loaded && hash === '#guncelleme') root.current?.scrollIntoView(); }, [loaded, hash]);
  const set = (key, value) => setForm((f) => ({ ...f, [key]: value }));
  const save = async () => {
    setError(null);
    try {
      setForm(await api.put(`${API}/settings`, { ...form, checkIntervalHours: Number(form.checkIntervalHours), windowMinutes: Number(form.windowMinutes) }));
      toast('Güncelleme ayarları kaydedildi.');
    } catch (e) {
      setError(e);
    }
  };
  const mode = MODES.find(([value]) => value === form?.mode);
  return (
    <div ref={root}>
      <Card title="Güncelleme" icon="cloud-arrow-down" className="my-4" actions={form && <BusyButton className="btn btn-sm btn-primary" onClick={save}>Güncelleme ayarını kaydet</BusyButton>}>
        <ErrorAlert error={error} />
        {error && !form && <button type="button" className="btn btn-outline-secondary btn-sm" onClick={load}>Tekrar dene</button>}
        {form && (
          <div className="row g-3">
            <div className="col-md-6">
              <label className="form-label" htmlFor="upd-mode">Kurulum biçimi</label>
              <select className="form-select" id="upd-mode" value={form.mode} aria-describedby="upd-mode-hint" onChange={(e) => set('mode', e.target.value)}>
                {MODES.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
              </select>
              <div className="form-text" id="upd-mode-hint">{mode?.[2]}</div>
            </div>
            <div className="col-md-3">
              <label className="form-label" htmlFor="upd-channel">Kanal</label>
              <select className="form-select" id="upd-channel" value={form.channel} onChange={(e) => set('channel', e.target.value)}>
                <option value="Stable">Kararlı</option><option value="Prerelease">Ön sürümler dahil</option>
              </select>
            </div>
            <div className="col-md-3">
              <label className="form-label" htmlFor="upd-interval">Denetim aralığı (saat)</label>
              <input className="form-control" id="upd-interval" type="number" min={1} max={168} value={form.checkIntervalHours} onChange={(e) => set('checkIntervalHours', e.target.value)} />
            </div>
            <div className="col-md-3">
              <label className="form-label" htmlFor="upd-start">Bakım başlangıcı</label>
              <input className="form-control" id="upd-start" type="time" value={form.windowStart} onChange={(e) => set('windowStart', e.target.value)} />
            </div>
            <div className="col-md-3">
              <label className="form-label" htmlFor="upd-minutes">Bakım süresi (dakika)</label>
              <input className="form-control" id="upd-minutes" type="number" min={30} max={720} step={15} value={form.windowMinutes} onChange={(e) => set('windowMinutes', e.target.value)} />
            </div>
            <fieldset className="col-md-6">
              <legend className="form-label fs-6">Bakım günleri</legend>
              <div className="d-flex flex-wrap gap-3">
                {DAYS.map(([value, label]) => (
                  <div className="form-check" key={value}>
                    <input className="form-check-input" type="checkbox" id={`upd-${value}`} checked={form.windowDays.includes(value)}
                      onChange={(e) => set('windowDays', e.target.checked ? [...form.windowDays, value] : form.windowDays.filter((d) => d !== value))} />
                    <label className="form-check-label" htmlFor={`upd-${value}`}>{label}</label>
                  </div>
                ))}
              </div>
              <div className="form-text">Saatler Türkiye saatidir.</div>
            </fieldset>
          </div>
        )}
      </Card>
    </div>
  );
}
