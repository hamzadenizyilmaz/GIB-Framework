import { useEffect, useState } from 'react';
import { api } from '../../api.js';
import { BusyButton, Card, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';

function Switch({ id, label, hint, checked, onChange }) {
  return (
    <div className="form-check form-switch">
      <input className="form-check-input" type="checkbox" role="switch" id={id} checked={Boolean(checked)} onChange={(e) => onChange(e.target.checked)} />
      <label className="form-check-label fw-medium" htmlFor={id}>{label}</label>
      {hint && <div className="small text-body-secondary">{hint}</div>}
    </div>
  );
}

const TIMESTAMP_AUTH = [['None', 'Kimlik gerekmiyor'], ['Basic', 'Kullanıcı adı ve parola (HTTP Basic)'], ['KamuSm', 'Kamu SM müşteri numarası ve parola']];

/** e-Arşiv raporunun imzasına eklenen zaman damgasının kaynağı; ötekilerden ayrı kaydedilir. */
function TimestampCard() {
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

export function PlatformSystemSettings() {
  const toast = useToast();
  const { data, loading, error, setData } = useLoad(() => api.get('/v3/api/system/settings'), []);
  const [form, setForm] = useState(null);
  const [saveError, setSaveError] = useState(null);

  useEffect(() => {
    if (data) setForm(structuredClone(data));
  }, [data]);

  const setField = (section, key) => (val) =>
    setForm((f) => ({ ...f, [section]: { ...f[section], [key]: val } }));

  const save = async () => {
    setSaveError(null);
    try {
      const payload = {
        app: {
          ...form.app,
          productName: form.app.productName.trim(),
          publicUrl: form.app.publicUrl.trim(),
          invoiceViewUrl: (form.app.invoiceViewUrl || '').trim(),
          isolateInvoiceDomain: Boolean(form.app.isolateInvoiceDomain),
          exemptPublicInvoiceFromIpList: Boolean(form.app.exemptPublicInvoiceFromIpList),
          allowedHosts: form.app.allowedHosts.trim(),
        },
        gibPortal: {
          ...form.gibPortal,
          productionBaseUrl: (form.gibPortal.productionBaseUrl || '').trim(),
          testBaseUrl: (form.gibPortal.testBaseUrl || '').trim(),
          requestTimeoutSeconds: Number(form.gibPortal.requestTimeoutSeconds) || 30,
          sessionIdleMinutes: Number(form.gibPortal.sessionIdleMinutes) || 20,
        },
        eFatura: {
          enabled: form.eFatura?.enabled !== false,
          allowProductionLogin: Boolean(form.eFatura?.allowProductionLogin),
          productionLoginUrl: (form.eFatura?.productionLoginUrl || '').trim(),
          testLoginUrl: (form.eFatura?.testLoginUrl || '').trim(),
          directoryPath: (form.eFatura?.directoryPath || '').trim(),
        },
        providers: {
          ...form.providers,
          requestTimeoutSeconds: Number(form.providers.requestTimeoutSeconds) || 30,
        },
        signing: {
          ...form.signing,
          thumbprint: form.signing.thumbprint.trim(),
        },
        workers: {
          ...form.workers,
          dispatcherIntervalSeconds: Number(form.workers.dispatcherIntervalSeconds) || 5,
          reconciliationIntervalMinutes: Number(form.workers.reconciliationIntervalMinutes) || 1,
          inDoubtGraceMinutes: Number(form.workers.inDoubtGraceMinutes) || 5,
          legalSourceWatcherIntervalHours: Number(form.workers.legalSourceWatcherIntervalHours) || 24,
          messagingWorkerIntervalSeconds: Number(form.workers.messagingWorkerIntervalSeconds) || 10,
          messagingBatchSize: Number(form.workers.messagingBatchSize) || 20,
          messagingMaxAttempts: Number(form.workers.messagingMaxAttempts) || 6,
          smtpTimeoutSeconds: Number(form.workers.smtpTimeoutSeconds) || 30,
          netgsmBaseUrl: form.workers.netgsmBaseUrl.trim(),
          locationsRequestDelaySeconds: Number(form.workers.locationsRequestDelaySeconds) || 3,
          locationsRetryAfterLimitHours: Number(form.workers.locationsRetryAfterLimitHours) || 6,
        },
      };
      const saved = await api.put('/v3/api/system/settings', payload);
      if (saved) setData(saved);
      toast('Sistem ayarları kaydedildi ve anında etkinleştirildi.');
    } catch (err) {
      setSaveError(err);
    }
  };

  return (
    <SettingsLayout
      icon="sliders"
      title="Sistem ayarları"
      subtitle="Alan adı, güvenlik izolasyonu, GİB gönderimi, e-imza ve arka plan servis ayarları"
      actions={form && <BusyButton onClick={save}><i className="bi bi-save me-1" />Tümünü kaydet</BusyButton>}
    >
      <div className="alert alert-info small d-flex align-items-start gap-2 mb-4">
        <i className="bi bi-info-circle mt-1" aria-hidden="true" />
        <div>
          Buradan yapılan ayarlar sunucu yapılandırmasına kalıcı olarak kaydedilir ve sistemde anında etkinleşir.
          E-posta ve SMS bilgileri kendi ayar sayfalarıyla çift yönlü eşitlenir. İzinli sunucu alan adları ve API dokümantasyon değişiklikleri uygulama yeniden başlatıldığında devreye girer.
        </div>
      </div>

      <ErrorAlert error={error || saveError} />
      {loading || !form ? (error ? null : <Spinner />) : (
        <div className="row g-4">
          <div className="col-lg-6">
            <Card title="Alan Adı, Müşteri Bağlantısı & İzolasyon" icon="shield-lock" className="h-100">
              <div className="row g-3">
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-product">Ürün / sistem adı</label>
                  <input className="form-control" id="sys-product" maxLength={100} value={form.app.productName} onChange={(e) => setField('app', 'productName')(e.target.value)} />
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-url">Ana yönetim paneli adresi</label>
                  <input className="form-control font-monospace" id="sys-url" placeholder="https://panel.alanadiniz.com" value={form.app.publicUrl} onChange={(e) => setField('app', 'publicUrl')(e.target.value)} />
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-invoice-url">Müşteri fatura görüntüleme adresi (SMS / E-posta bağlantısı)</label>
                  <input className="form-control font-monospace" id="sys-invoice-url" placeholder="https://fatura.alanadiniz.com (isteğe bağlı)" value={form.app.invoiceViewUrl || ''} onChange={(e) => setField('app', 'invoiceViewUrl')(e.target.value)} />
                  <div className="form-text">Buraya ayrı bir alan adı girilirse müşterilere giden kısa SMS/e-posta bağlantılarında yönetim paneli adresi görünmez, bu adres kullanılır.</div>
                </div>
                <div className="col-12">
                  <Switch
                    id="sys-isolate-domain"
                    label="Müşteri fatura alan adını tam izole et"
                    hint="Ayrı fatura adresi tanımlıysa, bu adresten gelen ziyaretçiler yalnızca fatura doğrulama ekranını açabilir; yönetim paneli ve tüm API yolları engellenir."
                    checked={form.app.isolateInvoiceDomain}
                    onChange={setField('app', 'isolateInvoiceDomain')}
                  />
                </div>
                <div className="col-12">
                  <Switch
                    id="sys-exempt-ip"
                    label="Müşteri fatura bağlantılarını IP kısıtlamasından muaf tut"
                    hint="Yönetim paneli IP kısıtlama listesi aktif olsa bile müşteriler SMS ve e-posta ile gönderilen kısa fatura bağlantılarını her IP adresinden açabilir (8 haneli erişim kodu zorunlu kalır)."
                    checked={form.app.exemptPublicInvoiceFromIpList}
                    onChange={setField('app', 'exemptPublicInvoiceFromIpList')}
                  />
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-hosts">İzinli sunucu alan adları</label>
                  <input className="form-control font-monospace" id="sys-hosts" placeholder="panel.alanadiniz.com;fatura.alanadiniz.com" value={form.app.allowedHosts} onChange={(e) => setField('app', 'allowedHosts')(e.target.value)} />
                </div>
                <div className="col-12">
                  <Switch id="sys-swagger" label="Geliştirici API dokümantasyonunu aç" hint="Açıkken geliştirici API test sayfaları etkinleşir (sunucu yeniden başlatma sonrası)." checked={form.app.swaggerEnabled} onChange={setField('app', 'swaggerEnabled')} />
                </div>
              </div>
            </Card>
          </div>

          <div className="col-lg-6">
            <Card title="GİB Portal, Doğrudan Bağlantı & PK Listesi" icon="bank" className="h-100">
              <div className="row g-3">
                <div className="col-sm-6">
                  <Switch id="sys-gp-on" label="GİB e-Arşiv Portal etkin" checked={form.gibPortal.enabled} onChange={setField('gibPortal', 'enabled')} />
                </div>
                <div className="col-sm-6">
                  <Switch id="sys-gp-prod" label="Canlı e-Arşiv Portal izni" checked={form.gibPortal.allowProduction} onChange={setField('gibPortal', 'allowProduction')} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-gp-to">Portal zaman aşımı (sn)</label>
                  <input className="form-control" id="sys-gp-to" type="number" min={5} max={120} value={form.gibPortal.requestTimeoutSeconds} onChange={(e) => setField('gibPortal', 'requestTimeoutSeconds')(e.target.value)} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-gp-idle">Oturum süresi (dk)</label>
                  <input className="form-control" id="sys-gp-idle" type="number" min={1} max={240} value={form.gibPortal.sessionIdleMinutes} onChange={(e) => setField('gibPortal', 'sessionIdleMinutes')(e.target.value)} />
                </div>
                <div className="col-12 border-top pt-3">
                  <div className="small fw-semibold text-body-secondary mb-2">GİB e-Fatura Portal & Kayıtlı Kullanıcı (PK) Listesi</div>
                  <div className="row g-3">
                    <div className="col-sm-6">
                      <Switch
                        id="sys-ef-on"
                        label="e-Fatura Portal etkin"
                        checked={form.eFatura?.enabled !== false}
                        onChange={(v) => setForm((f) => ({ ...f, eFatura: { ...(f.eFatura || {}), enabled: v } }))}
                      />
                    </div>
                    <div className="col-sm-6">
                      <Switch
                        id="sys-ef-prod"
                        label="Canlı e-Fatura giriş izni"
                        checked={Boolean(form.eFatura?.allowProductionLogin)}
                        onChange={(v) => setForm((f) => ({ ...f, eFatura: { ...(f.eFatura || {}), allowProductionLogin: v } }))}
                      />
                    </div>
                    <div className="col-12">
                      <label className="form-label" htmlFor="sys-ef-dir">GİB e-Fatura PK listesi dizini</label>
                      <input
                        className="form-control font-monospace"
                        id="sys-ef-dir"
                        maxLength={500}
                        placeholder="pk.json ve pk.xml içeren dizin yolu (ör. data/gib-pk)"
                        value={form.eFatura?.directoryPath || ''}
                        onChange={(e) => setForm((f) => ({ ...f, eFatura: { ...(f.eFatura || {}), directoryPath: e.target.value } }))}
                      />
                    </div>
                  </div>
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-prov-active">Etkin fatura sağlayıcısı</label>
                  <select className="form-select" id="sys-prov-active" value={form.providers.active} onChange={(e) => setField('providers', 'active')(e.target.value)}>
                    <option value="Sandbox">Test Ortamı (Sandbox)</option>
                    <option value="GibDirect">Doğrudan GİB Entegrasyonu</option>
                  </select>
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-prov-to">Sağlayıcı zaman aşımı (sn)</label>
                  <input className="form-control" id="sys-prov-to" type="number" min={5} max={180} value={form.providers.requestTimeoutSeconds} onChange={(e) => setField('providers', 'requestTimeoutSeconds')(e.target.value)} />
                </div>
                <div className="col-sm-6">
                  <Switch id="sys-prov-portalonly" label="Yalnızca GİB Portal kullan" checked={form.providers.portalOnly} onChange={setField('providers', 'portalOnly')} />
                </div>
                <div className="col-sm-6">
                  <Switch id="sys-prov-direct" label="Doğrudan GİB bağlantısını aç" checked={form.providers.gibDirectEnabled} onChange={setField('providers', 'gibDirectEnabled')} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-prov-env">GİB gönderim ortamı</label>
                  <select className="form-select" id="sys-prov-env" value={form.providers.gibDirectEnvironment || 'Test'} onChange={(e) => setField('providers', 'gibDirectEnvironment')(e.target.value)}>
                    <option value="Test">GİB test ortamı</option>
                    <option value="Production">GİB canlı ortam</option>
                  </select>
                </div>
              </div>
            </Card>
          </div>

          <div className="col-lg-6">
            <Card title="İmza & Onay Güvenliği" icon="patch-check" className="h-100">
              <div className="row g-3">
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-sign-mode">İmza yöntemi</label>
                  <select className="form-select" id="sys-sign-mode" value={form.signing.mode} onChange={(e) => setField('signing', 'mode')(e.target.value)}>
                    <option value="WindowsStore">Windows Sertifika Deposu (Mali mühür / e-imza)</option>
                    <option value="DevSelfSigned">Geliştirme / Test Sertifikası</option>
                  </select>
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-sign-loc">Sertifika konumu</label>
                  <select className="form-select" id="sys-sign-loc" value={form.signing.storeLocation} onChange={(e) => setField('signing', 'storeLocation')(e.target.value)}>
                    <option value="LocalMachine">Yerel Bilgisayar</option>
                    <option value="CurrentUser">Etkin Kullanıcı</option>
                  </select>
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-sign-tp">Sertifika parmak izi (40 haneli doğrulama kodu)</label>
                  <input className="form-control font-monospace" id="sys-sign-tp" placeholder="Boş bırakılabilir veya sertifika parmak izi" value={form.signing.thumbprint} onChange={(e) => setField('signing', 'thumbprint')(e.target.value)} />
                </div>
                <div className="col-12">
                  <Switch id="sys-wf-maker" label="Çift onay ilkesi (Hazırlayan onaylayamaz)" hint="Faturayı oluşturan kullanıcının kendi faturasını onaylamasını güvenlik gereği engeller." checked={form.signing.requireMakerChecker} onChange={setField('signing', 'requireMakerChecker')} />
                </div>
              </div>
            </Card>
          </div>

          <div className="col-lg-6">
            <Card title="Arka Plan Servisleri & İletişim" icon="cpu" className="h-100">
              <div className="row g-3">
                <div className="col-sm-6">
                  <Switch id="sys-w-disp" label="Otomatik fatura gönderimi" checked={form.workers.dispatcherEnabled} onChange={setField('workers', 'dispatcherEnabled')} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-w-disp-s">Gönderim aralığı (sn)</label>
                  <input className="form-control" id="sys-w-disp-s" type="number" min={1} max={300} value={form.workers.dispatcherIntervalSeconds} onChange={(e) => setField('workers', 'dispatcherIntervalSeconds')(e.target.value)} />
                </div>
                <div className="col-sm-6">
                  <Switch id="sys-w-rec" label="Otomatik mutabakat kontrolü" checked={form.workers.reconciliationEnabled} onChange={setField('workers', 'reconciliationEnabled')} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-w-rec-m">Mutabakat aralığı (dk)</label>
                  <input className="form-control" id="sys-w-rec-m" type="number" min={1} max={1440} value={form.workers.reconciliationIntervalMinutes} onChange={(e) => setField('workers', 'reconciliationIntervalMinutes')(e.target.value)} />
                </div>
                <div className="col-sm-6">
                  <Switch id="sys-m-on" label="Mesaj ve bildirim servisi" checked={form.workers.messagingWorkerEnabled} onChange={setField('workers', 'messagingWorkerEnabled')} />
                </div>
                <div className="col-sm-6">
                  <label className="form-label" htmlFor="sys-m-s">Kuyruk kontrol aralığı (sn)</label>
                  <input className="form-control" id="sys-m-s" type="number" min={2} max={300} value={form.workers.messagingWorkerIntervalSeconds} onChange={(e) => setField('workers', 'messagingWorkerIntervalSeconds')(e.target.value)} />
                </div>
                <div className="col-sm-4">
                  <label className="form-label" htmlFor="sys-m-batch">Tek seferde gönderim</label>
                  <input className="form-control" id="sys-m-batch" type="number" min={1} max={100} value={form.workers.messagingBatchSize} onChange={(e) => setField('workers', 'messagingBatchSize')(e.target.value)} />
                </div>
                <div className="col-sm-4">
                  <label className="form-label" htmlFor="sys-m-max">En fazla deneme</label>
                  <input className="form-control" id="sys-m-max" type="number" min={1} max={20} value={form.workers.messagingMaxAttempts} onChange={(e) => setField('workers', 'messagingMaxAttempts')(e.target.value)} />
                </div>
                <div className="col-sm-4">
                  <label className="form-label" htmlFor="sys-m-smtp">E-posta zaman aşımı (sn)</label>
                  <input className="form-control" id="sys-m-smtp" type="number" min={5} max={180} value={form.workers.smtpTimeoutSeconds} onChange={(e) => setField('workers', 'smtpTimeoutSeconds')(e.target.value)} />
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="sys-m-netgsm">SMS Sağlayıcı Adresi (Netgsm)</label>
                  <input className="form-control font-monospace" id="sys-m-netgsm" value={form.workers.netgsmBaseUrl} onChange={(e) => setField('workers', 'netgsmBaseUrl')(e.target.value)} />
                </div>
                <div className="col-sm-4">
                  <Switch id="sys-loc-on" label="Adres listesi eşitleme" checked={form.workers.locationsSyncEnabled} onChange={setField('workers', 'locationsSyncEnabled')} />
                </div>
                <div className="col-sm-4">
                  <Switch id="sys-to-on" label="Vergi dairesi yükle" checked={form.workers.taxOfficesAutoLoad} onChange={setField('workers', 'taxOfficesAutoLoad')} />
                </div>
                <div className="col-sm-4">
                  <Switch id="sys-cert-mon" label="Sertifika süre izleme" checked={form.workers.certificateMonitorEnabled} onChange={setField('workers', 'certificateMonitorEnabled')} />
                </div>
              </div>
            </Card>
          </div>
        </div>
      )}
      {form && (
        <div className="d-flex justify-content-end mt-4">
          <BusyButton onClick={save}><i className="bi bi-save me-1" />Tümünü kaydet</BusyButton>
        </div>
      )}
      <TimestampCard />
    </SettingsLayout>
  );
}
