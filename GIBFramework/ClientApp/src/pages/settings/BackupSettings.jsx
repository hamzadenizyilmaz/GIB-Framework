import { useState } from 'react';
import { api, download } from '../../api.js';
import { fmtDate } from '../../format.js';
import { BusyButton, Card, Empty, ErrorAlert, Modal, Spinner, useDialogs, useLoad, useToast } from '../../components/ui.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';

const SCHEDULE_OPTIONS = [
  ['', 'Yalnızca Manuel'],
  ['hourly', 'Saatlik (Otomatik)'],
  ['6h', '6 Saatte Bir'],
  ['12h', '12 Saatte Bir'],
  ['daily', 'Günlük (24 Saat)'],
  ['weekly', 'Haftalık'],
  ['monthly', '30 Günde Bir'],
];

const restoreWarning = (scope, securitySettings) => [
  scope !== 'Files' && 'Mevcut veritabanı kayıtları korunacak. Yalnızca eksik kayıtlar eklenecek.',
  scope !== 'Database' && 'Belge kasasındaki mevcut dosyalar korunacak.',
  scope !== 'Database' && (securitySettings
    ? 'IP kuralları, güvenlik kalkanı, dış bağlantı izinleri ve mevzuat onayları yedektekilerle değiştirilecek.'
    : 'Güvenlik ayarları değiştirilmeyecek.'),
].filter(Boolean).join(' ');

const MIN_PASSPHRASE = 12;

const EMPTY_SETTINGS = {
  directoryPath: '',
  endpointUrl: '',
  region: 'eu-central-1',
  bucketName: '',
  pathPrefix: 'gib-backups',
  accessKey: '',
  accountName: '',
  host: '',
  port: 22,
  protocol: 'SFTP',
  username: '',
  sharePath: '',
  webDavUrl: '',
  forcePathStyle: true,
  useSsl: true,
  hostKeyFingerprint: '',
};

const EMPTY_CFG = {
  name: '',
  provider: 'LocalDisk',
  isEnabled: true,
  isDefault: false,
  scheduleCron: 'daily',
  retentionCount: 14,
  includeDatabase: true,
  includeVault: true,
  includeConfig: true,
  encryptArchive: true,
  settings: { ...EMPTY_SETTINGS },
  secretKeyOrPassword: '',
  encryptionPassphrase: '',
};

const fmtSize = (bytes) => {
  if (!bytes) return '0 B';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
};

export function BackupSettings() {
  const toast = useToast();
  const dialogs = useDialogs();
  const [editing, setEditing] = useState(null);
  const [restoreRun, setRestoreRun] = useState(null);
  const [uploadScope, setUploadScope] = useState('Full');
  const [uploadPass, setUploadPass] = useState('');
  const [uploadRestoreAudit, setUploadRestoreAudit] = useState(false);
  const [uploadSecurity, setUploadSecurity] = useState(false);

  const { data, loading, error, reload } = useLoad(async () => {
    const [providers, configs, runs] = await Promise.all([
      api.get('/v3/api/backups/providers'),
      api.get('/v3/api/backups/configs'),
      api.get('/v3/api/backups/runs'),
    ]);
    return { providers, configs, runs };
  }, []);

  const runManual = async (configId, scope) => {
    const run = (encryptionPassphrase) => api.post('/v3/api/backups/runs', { configId: configId || null, scope, encryptionPassphrase }, { timeoutMs: 600000 });
    try {
      let r;
      try {
        r = await run(null);
      } catch (err) {
        if (err.code !== 'BACKUP_PASSPHRASE_REQUIRED') throw err;
        const form = await dialogs.form({
          title: 'Yedek parolası', submitText: 'Yedeği al',
          body: <p>Bu yedek için bir parola belirleyin. Parola olmadan yedek açılamaz; sunucunun dışında, güvenli bir yerde saklayın. Her seferinde girmemek için yedek profiline kaydedebilirsiniz.</p>,
          fields: [{ name: 'passphrase', label: 'Yedek parolası', type: 'password', required: true, min: MIN_PASSPHRASE, autocomplete: 'new-password' }],
        });
        if (!form) return;
        r = await run(form.passphrase);
      }
      toast(`Yedek alındı: ${r.fileName} (${fmtSize(r.sizeBytes)})`);
      await reload();
    } catch (err) {
      toast.error(err);
    }
  };

  const uploadRestore = async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    e.target.value = '';
    if (!await dialogs.confirm('Arşivden Geri Yükleme', `${file.name} · ${restoreWarning(uploadScope, uploadSecurity)} Devam edilsin mi?`, 'Geri Yükle', 'danger')) return;
    const fd = new FormData();
    fd.append('file', file);
    fd.append('scope', uploadScope);
    fd.append('confirmMerge', String(uploadScope !== 'Files'));
    if (uploadPass) fd.append('encryptionPassphrase', uploadPass);
    fd.append('restoreAuditEvents', String(uploadRestoreAudit));
    fd.append('restoreSecuritySettings', String(uploadSecurity));
    try {
      const r = await api.upload('/v3/api/backups/restore/upload', fd);
      toast(`Arşiv uygulandı · ${r.tableCount} tablo, ${r.recordCount} kayıt.`);
      await reload();
    } catch (err) {
      toast.error(err);
    }
  };

  return (
    <SettingsLayout
      icon="cloud-arrow-up"
      title="Yedekleme ve Geri Yükleme Merkezi"
      parent={['Sistem durumu', '/settings/system']}
      subtitle="12 depolama hedefi ile şifreli tam/artımlı veritabanı, belge kasası ve ayar yedeklemesi"
      actions={(
        <div className="d-flex flex-wrap gap-2">
          <BusyButton className="btn btn-outline-secondary" onClick={() => runManual(null, 'Incremental')}>
            <i className="bi bi-layers me-1" />Artımlı Yedek Al
          </BusyButton>
          <BusyButton className="btn btn-outline-primary" onClick={() => runManual(null, 'Database')}>
            <i className="bi bi-database-down me-1" />Yalnızca Veritabanı Yedeği
          </BusyButton>
          <BusyButton className="btn btn-primary" onClick={() => runManual(null, 'Full')}>
            <i className="bi bi-cloud-check me-1" />Şimdi Tam Yedek Al
          </BusyButton>
        </div>
      )}>
      <ErrorAlert error={error} />
      {loading && !data ? <Spinner /> : data && (
        <>
          <Card
            title="Depolama Hedefleri (12 Sağlayıcı Desteği)"
            icon="hdd-stack"
            className="mb-4"
            actions={(
              <button type="button" className="btn btn-sm btn-primary" onClick={() => setEditing({ ...EMPTY_CFG, settings: { ...EMPTY_SETTINGS } })}>
                <i className="bi bi-plus-lg me-1" />Yeni Yedek Hedefi Ekle
              </button>
            )}>
            <div className="row g-2 mb-3">
              {data.providers.map((p) => (
                <div className="col-sm-6 col-md-4 col-xl-3" key={p.kind}>
                  <button
                    type="button"
                    className="w-100 text-start p-2 rounded border bg-body-tertiary btn btn-link text-decoration-none"
                    onClick={() => setEditing({ ...EMPTY_CFG, provider: p.kind, name: `${p.label} Yedeği`, settings: { ...EMPTY_SETTINGS } })}>
                    <div className="fw-semibold small text-body">{p.label}</div>
                    <div className="text-body-secondary" style={{ fontSize: '.74rem' }}>{p.description}</div>
                  </button>
                </div>
              ))}
            </div>

            {data.configs.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead>
                    <tr>
                      <th>Profil Adı</th>
                      <th>Sağlayıcı</th>
                      <th>Kapsam</th>
                      <th>Zamanlama / Saklama</th>
                      <th>Son Çalışma</th>
                      <th className="text-end">İşlemler</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.configs.map((c) => (
                      <tr key={c.id} className={c.isEnabled ? '' : 'opacity-50'}>
                        <td>
                          <div className="fw-semibold">
                            {c.name}
                            {c.isDefault && <span className="badge text-bg-primary ms-2">Varsayılan</span>}
                            {c.encryptArchive && <span className="badge text-bg-dark ms-1">AES-256</span>}
                            {c.encryptArchive && !c.hasEncryptionPassphrase && <span className="badge text-bg-danger ms-1">Parola gerekli</span>}
                          </div>
                          <div className="small text-body-secondary">{c.settings?.bucketName || c.settings?.directoryPath || c.settings?.sharePath || c.settings?.host || c.settings?.webDavUrl || 'Varsayılan konum'}</div>
                        </td>
                        <td className="small">{c.providerLabel}</td>
                        <td className="small">
                          {c.includeDatabase && <span className="badge text-bg-light border me-1">Veritabanı</span>}
                          {c.includeVault && <span className="badge text-bg-light border me-1">Belgeler</span>}
                          {c.includeConfig && <span className="badge text-bg-light border">Ayarlar</span>}
                        </td>
                        <td className="small">{SCHEDULE_OPTIONS.find(([k]) => k === (c.scheduleCron || ''))?.[1] || c.scheduleCron} · Son {c.retentionCount}</td>
                        <td className="small">
                          {c.lastRunAt ? fmtDate(c.lastRunAt) : 'Henüz çalışmadı'}
                          {c.lastStatus && <div className="text-body-secondary">{c.lastStatus}</div>}
                        </td>
                        <td className="text-end">
                          <div className="btn-group btn-group-sm">
                            <BusyButton className="btn btn-outline-secondary" title="Bağlantı Testi" onClick={async () => {
                              const r = await api.post(`/v3/api/backups/configs/${c.id}/test`);
                              toast(r.message || 'Bağlantı başarılı.');
                            }}><i className="bi bi-plug" /></BusyButton>
                            <BusyButton className="btn btn-outline-success" title="Bu Hedefe Şimdi Yedek Al" onClick={() => runManual(c.id, 'Full')}>
                              <i className="bi bi-play-fill" />
                            </BusyButton>
                            <button type="button" className="btn btn-outline-primary" title="Düzenle" onClick={() => setEditing(c)}>
                              <i className="bi bi-pencil" />
                            </button>
                            <BusyButton className="btn btn-outline-danger" title="Sil" onClick={async () => {
                              if (!await dialogs.confirm('Profili Sil', `${c.name} profilini silmek istiyor musunuz?`, 'Sil', 'danger')) return;
                              await api.del(`/v3/api/backups/configs/${c.id}`);
                              toast('Yedek profili silindi.');
                              await reload();
                            }}><i className="bi bi-trash" /></BusyButton>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="hdd-stack" text="Henüz harici yedek hedefi eklenmedi. Üstten istediğiniz sağlayıcıya tıklayarak hemen ekleyebilir veya Yerel Disk'e yedek alabilirsiniz." />}
          </Card>

          <Card title="Dosyadan Doğrudan Yedek Geri Yükle (.zip / .gfbak)" icon="upload" className="mb-4">
            <div className="row g-3 align-items-end">
              <div className="col-md-3">
                <label className="form-label small" htmlFor="backup-settings-1">Geri Yükleme Kapsamı</label>
                <select id="backup-settings-1" className="form-select" value={uploadScope} onChange={(e) => setUploadScope(e.target.value)}>
                  <option value="Full">Eksik kayıtları ekle ve dosyaları değiştir</option>
                  <option value="Database">Yalnızca eksik kayıtları ekle</option>
                  <option value="Files">Yalnızca Belge Kasası / Ayarlar</option>
                </select>
              </div>
              <div className="col-md-3">
                <label className="form-label small" htmlFor="backup-settings-2">Yedek Parolası</label>
                <input id="backup-settings-2" className="form-control" type="password" autoComplete="new-password" value={uploadPass} onChange={(e) => setUploadPass(e.target.value)} />
                <div className="form-text">Şifreli arşivi açar. Yedek profiliniz yoksa işlemden önce alınan yedek de bu parolayla korunur.</div>
              </div>
              <div className="col-md-3 d-flex align-items-center">
                <div className="form-check">
                  <input className="form-check-input" type="checkbox" id="up-aud" checked={uploadRestoreAudit} onChange={(e) => setUploadRestoreAudit(e.target.checked)} />
                  <label className="form-check-label small" htmlFor="up-aud">Denetim kayıtlarını da geri yükle</label>
                  <input className="form-check-input" type="checkbox" id="up-sec" checked={uploadSecurity} onChange={(e) => setUploadSecurity(e.target.checked)} />
                  <label className="form-check-label small" htmlFor="up-sec">Güvenlik ayarlarını da değiştir</label>
                </div>
              </div>
              <div className="col-md-3">
                <label className="btn btn-outline-danger w-100 mb-0">
                  <i className="bi bi-upload me-1" />Yedek Dosyası Seç & Geri Yükle
                  <input type="file" hidden accept=".zip,.gfbak" onChange={uploadRestore} />
                </label>
              </div>
            </div>
          </Card>

          <Card title="Yedekleme ve Geri Yükleme Geçmişi" icon="clock-history" bodyClass="invoice-table-body">
            {data.runs.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead>
                    <tr>
                      <th>Tarih</th>
                      <th>Profil / Sağlayıcı</th>
                      <th>Tür / Kapsam</th>
                      <th>Dosya</th>
                      <th className="num">Boyut / İçerik</th>
                      <th>Durum</th>
                      <th className="text-end">İşlemler</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.runs.map((r) => (
                      <tr key={r.id}>
                        <td className="small">{fmtDate(r.startedAt)}</td>
                        <td>
                          <div className="fw-semibold small">{r.configName}</div>
                          <div className="small text-body-secondary">{r.provider}</div>
                        </td>
                        <td className="small">
                          <span className="badge text-bg-light border me-1">{r.kind}</span>
                          <span className="badge text-bg-light border">{r.scope}</span>
                          {r.encrypted && <span className="badge text-bg-dark ms-1">AES-256</span>}
                        </td>
                        <td className="font-monospace small">{r.fileName}</td>
                        <td className="num small">
                          <div>{fmtSize(r.sizeBytes)}</div>
                          <div className="text-body-secondary">{r.tableCount} tablo · {r.recordCount} kayıt</div>
                        </td>
                        <td>
                          <span className={`badge text-bg-${r.status === 'Succeeded' || r.status === 'Success' ? 'success' : 'danger'}`}>{r.status === 'Succeeded' || r.status === 'Success' ? 'Başarılı' : 'Hata'}</span>
                          {r.errorMessage && <div className="small text-danger">{r.errorMessage}</div>}
                        </td>
                        <td className="text-end">
                          {(r.status === 'Succeeded' || r.status === 'Success') && r.kind !== 'Restore' && r.remoteKey && (
                            <div className="btn-group btn-group-sm">
                              <button type="button" className="btn btn-outline-primary" title="Yedek Dosyasını İndir"
                                onClick={() => download(`/v3/api/backups/runs/${r.id}/download`, r.fileName)}>
                                <i className="bi bi-download" />
                              </button>
                              <button type="button" className="btn btn-outline-danger" title="Bu Yedekten Geri Yükle"
                                onClick={() => setRestoreRun(r)}>
                                <i className="bi bi-arrow-counterclockwise" /> Geri Dön
                              </button>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="cloud-arrow-up" text="Henüz yedekleme işlemi çalıştırılmadı." />}
          </Card>

          {editing && (
            <BackupConfigModal
              config={editing}
              providers={data.providers}
              onClose={() => setEditing(null)}
              onSaved={async () => {
                setEditing(null);
                toast('Yedekleme profili kaydedildi.');
                await reload();
              }}
            />
          )}

          {restoreRun && (
            <RestoreModal
              run={restoreRun}
              onClose={() => setRestoreRun(null)}
              onDone={async (res) => {
                setRestoreRun(null);
                toast(`Arşiv uygulandı (${res.tableCount} tablo, ${res.recordCount} kayıt).`);
                await reload();
              }}
            />
          )}
        </>
      )}
    </SettingsLayout>
  );
}

function BackupConfigModal({ config, providers, onClose, onSaved }) {
  const [form, setForm] = useState(() => ({
    ...EMPTY_CFG,
    ...config,
    settings: { ...EMPTY_SETTINGS, ...(config.settings || {}) },
    secretKeyOrPassword: '',
    encryptionPassphrase: '',
  }));
  const [error, setError] = useState(null);
  const setS = (key, val) => setForm((f) => ({ ...f, settings: { ...f.settings, [key]: val } }));

  const isS3 = ['AmazonS3', 'CloudflareR2', 'MinIO', 'BackblazeB2', 'Wasabi'].includes(form.provider);
  const isSftp = ['Sftp', 'Ftps', 'SftpFtps'].includes(form.provider);
  const isLocal = form.provider === 'LocalDisk';
  const isSmb = form.provider === 'NasSmb';
  const isWebDav = form.provider === 'WebDav';
  const isAzure = form.provider === 'AzureBlob';
  const isGcs = form.provider === 'GoogleCloudStorage';

  const save = async () => {
    setError(null);
    if (!form.name.trim()) {
      setError({ message: 'Yedek profil adı zorunludur.' });
      return;
    }
    if (form.encryptArchive && !config.hasEncryptionPassphrase && !form.encryptionPassphrase) {
      setError({ message: 'Şifreli yedek için bir yedek parolası girin.' });
      return;
    }
    try {
      const payload = {
        ...form,
        retentionCount: Number(form.retentionCount) || 14,
        settings: { ...form.settings, port: form.settings.port ? Number(form.settings.port) : null },
        secretKeyOrPassword: form.secretKeyOrPassword || null,
        encryptionPassphrase: form.encryptionPassphrase || null,
      };
      if (config.id) await api.put(`/v3/api/backups/configs/${config.id}`, payload);
      else await api.post('/v3/api/backups/configs', payload);
      await onSaved();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Modal title={config.id ? 'Yedek Hedefi Düzenle' : 'Yeni Yedek Hedefi Ekle'} size="lg" scrollable onClose={onClose}
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
          <BusyButton className="btn btn-primary" onClick={save}><i className="bi bi-save me-1" />Kaydet</BusyButton>
        </div>
      )}>
      <div className="modal-body">
        <ErrorAlert error={error} />
        <div className="row g-3">
          <div className="col-md-6">
            <label className="form-label" htmlFor="backup-settings-3">Profil Adı *</label>
            <input id="backup-settings-3" className="form-control" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} />
          </div>
          <div className="col-md-6">
            <label className="form-label" htmlFor="backup-settings-4">Depolama Sağlayıcısı</label>
            <select id="backup-settings-4" className="form-select" value={form.provider} onChange={(e) => setForm((f) => ({ ...f, provider: e.target.value }))}>
              {providers.map((p) => <option key={p.kind} value={p.kind}>{p.label} — {p.description}</option>)}
            </select>
          </div>

          {isLocal && (
            <div className="col-12">
              <label className="form-label" htmlFor="backup-settings-5">Sunucu Klasör Yolu (Boşsa varsayılan uygulama yedek klasörü)</label>
              <input id="backup-settings-5" className="form-control font-monospace" placeholder="D:\Backups\GIBFramework" value={form.settings.directoryPath || ''} onChange={(e) => setS('directoryPath', e.target.value)} />
            </div>
          )}

          {(isS3 || isGcs) && (
            <>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-6">Bucket Adı *</label><input id="backup-settings-6" className="form-control font-monospace" value={form.settings.bucketName || ''} onChange={(e) => setS('bucketName', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-7">Bölge (Region)</label><input id="backup-settings-7" className="form-control font-monospace" value={form.settings.region || ''} onChange={(e) => setS('region', e.target.value)} /></div>
              <div className="col-md-8"><label className="form-label" htmlFor="backup-settings-8">S3 / Servis Endpoint URL</label><input id="backup-settings-8" className="form-control font-monospace" placeholder="https://<account>.r2.cloudflarestorage.com veya s3.wasabisys.com" value={form.settings.endpointUrl || ''} onChange={(e) => setS('endpointUrl', e.target.value)} /></div>
              <div className="col-md-4"><label className="form-label" htmlFor="backup-settings-9">Ön Ek Klasör (Prefix)</label><input id="backup-settings-9" className="form-control font-monospace" value={form.settings.pathPrefix || ''} onChange={(e) => setS('pathPrefix', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-10">{isGcs ? 'Access Key / Hizmet Hesabı E-postası' : 'Access Key ID'}</label><input id="backup-settings-10" className="form-control font-monospace" value={form.settings.accessKey || ''} onChange={(e) => setS('accessKey', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-11">{isGcs ? 'Secret Key veya Service Account JSON' : 'Secret Access Key'}</label><input id="backup-settings-11" className="form-control" type="password" placeholder={config.hasSecret ? 'Değiştirmek için girin' : ''} value={form.secretKeyOrPassword} onChange={(e) => setForm((f) => ({ ...f, secretKeyOrPassword: e.target.value }))} /></div>
            </>
          )}

          {isAzure && (
            <>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-12">Storage Account Adı</label><input id="backup-settings-12" className="form-control font-monospace" value={form.settings.accountName || ''} onChange={(e) => setS('accountName', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-13">Container Adı</label><input id="backup-settings-13" className="form-control font-monospace" value={form.settings.bucketName || ''} onChange={(e) => setS('bucketName', e.target.value)} /></div>
              <div className="col-12"><label className="form-label" htmlFor="backup-settings-14">Account Shared Key veya SAS Token</label><input id="backup-settings-14" className="form-control" type="password" value={form.secretKeyOrPassword} onChange={(e) => setForm((f) => ({ ...f, secretKeyOrPassword: e.target.value }))} /></div>
            </>
          )}

          {isSftp && (
            <>
              <div className="col-md-5"><label className="form-label" htmlFor="backup-settings-15">Sunucu Host / IP *</label><input id="backup-settings-15" className="form-control font-monospace" value={form.settings.host || ''} onChange={(e) => setS('host', e.target.value)} /></div>
              <div className="col-md-3"><label className="form-label" htmlFor="backup-settings-16">Port</label><input id="backup-settings-16" className="form-control" type="number" value={form.settings.port || 22} onChange={(e) => setS('port', e.target.value)} /></div>
              <div className="col-md-4"><label className="form-label" htmlFor="backup-settings-17">Protokol</label>
                <select id="backup-settings-17" className="form-select" value={form.settings.protocol || 'SFTP'} onChange={(e) => setS('protocol', e.target.value)}>
                  <option value="SFTP">SFTP (SSH)</option>
                  <option value="FTPS">FTPS (TLS)</option>
                </select>
              </div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-18">Kullanıcı Adı</label><input id="backup-settings-18" className="form-control" value={form.settings.username || ''} onChange={(e) => setS('username', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-19">Şifre veya Private Key (PEM)</label><input id="backup-settings-19" className="form-control" type="password" value={form.secretKeyOrPassword} onChange={(e) => setForm((f) => ({ ...f, secretKeyOrPassword: e.target.value }))} /></div>
              <div className="col-12"><label className="form-label" htmlFor="backup-settings-20">Uzak Klasör Yolu</label><input id="backup-settings-20" className="form-control font-monospace" value={form.settings.pathPrefix || ''} onChange={(e) => setS('pathPrefix', e.target.value)} /></div>
              {form.provider !== 'Ftps' && (form.settings.protocol || 'SFTP') === 'SFTP' && (
                <div className="col-12"><label className="form-label" htmlFor="backup-settings-24">SFTP sunucu anahtarı parmak izi (SHA256)</label><input id="backup-settings-24" className="form-control font-monospace" placeholder="SHA256:…" value={form.settings.hostKeyFingerprint || ''} onChange={(e) => setS('hostKeyFingerprint', e.target.value)} aria-describedby="backup-settings-24-help" /><div id="backup-settings-24-help" className="form-text">Boşken bağlantı denemesi sunucunun parmak izini gösterir ve bağlanmaz. Değeri sunucu yöneticisiyle doğrulayıp kaydedin.</div></div>
              )}
            </>
          )}

          {isSmb && (
            <>
              <div className="col-12"><label className="form-label" htmlFor="backup-settings-21">UNC Paylaşım Yolu * (ör. \\192.168.1.50\Backups)</label><input id="backup-settings-21" className="form-control font-monospace" value={form.settings.sharePath || ''} onChange={(e) => setS('sharePath', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-22">Kullanıcı Adı</label><input id="backup-settings-22" className="form-control" value={form.settings.username || ''} onChange={(e) => setS('username', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-23">Parola</label><input id="backup-settings-23" className="form-control" type="password" value={form.secretKeyOrPassword} onChange={(e) => setForm((f) => ({ ...f, secretKeyOrPassword: e.target.value }))} /></div>
            </>
          )}

          {isWebDav && (
            <>
              <div className="col-12"><label className="form-label" htmlFor="backup-settings-24">WebDAV / Nextcloud URL *</label><input id="backup-settings-24" className="form-control font-monospace" placeholder="https://cloud.ornek.com/remote.php/dav/files/kullanici/" value={form.settings.webDavUrl || ''} onChange={(e) => setS('webDavUrl', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-25">Kullanıcı Adı</label><input id="backup-settings-25" className="form-control" value={form.settings.username || ''} onChange={(e) => setS('username', e.target.value)} /></div>
              <div className="col-md-6"><label className="form-label" htmlFor="backup-settings-26">Uygulama Parolası</label><input id="backup-settings-26" className="form-control" type="password" value={form.secretKeyOrPassword} onChange={(e) => setForm((f) => ({ ...f, secretKeyOrPassword: e.target.value }))} /></div>
            </>
          )}

          <div className="col-md-4"><label className="form-label" htmlFor="backup-settings-27">Zamanlama</label>
            <select id="backup-settings-27" className="form-select" value={form.scheduleCron || ''} onChange={(e) => setForm((f) => ({ ...f, scheduleCron: e.target.value }))}>
              {SCHEDULE_OPTIONS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </select>
          </div>
          <div className="col-md-4"><label className="form-label" htmlFor="backup-settings-28">Saklanacak Yedek Sayısı</label>
            <input id="backup-settings-28" className="form-control" type="number" min="1" max="365" value={form.retentionCount} onChange={(e) => setForm((f) => ({ ...f, retentionCount: e.target.value }))} />
          </div>
          <div className="col-md-4"><label className="form-label" htmlFor="backup-settings-29">Yedek Parolası{form.encryptArchive && ' *'}</label>
            <input id="backup-settings-29" className="form-control" type="password" autoComplete="new-password" minLength={MIN_PASSPHRASE} placeholder={config.hasEncryptionPassphrase ? '•••••••• (kayıtlı)' : `En az ${MIN_PASSPHRASE} karakter`} value={form.encryptionPassphrase} onChange={(e) => setForm((f) => ({ ...f, encryptionPassphrase: e.target.value }))} />
            <div className="form-text">Parola olmadan yedek açılamaz. Sunucunun dışında saklayın.</div>
          </div>

          <div className="col-12 d-flex flex-wrap gap-4 border-top pt-3">
            <label className="form-check form-switch"><input className="form-check-input" type="checkbox" checked={form.includeDatabase} onChange={(e) => setForm((f) => ({ ...f, includeDatabase: e.target.checked }))} /><span className="form-check-label">Veritabanı</span></label>
            <label className="form-check form-switch"><input className="form-check-input" type="checkbox" checked={form.includeVault} onChange={(e) => setForm((f) => ({ ...f, includeVault: e.target.checked }))} /><span className="form-check-label">Belge Kasası (XML/PDF)</span></label>
            <label className="form-check form-switch"><input className="form-check-input" type="checkbox" checked={form.includeConfig} onChange={(e) => setForm((f) => ({ ...f, includeConfig: e.target.checked }))} /><span className="form-check-label">Sistem Ayarları</span></label>
            <label className="form-check form-switch"><input className="form-check-input" type="checkbox" checked={form.encryptArchive} onChange={(e) => setForm((f) => ({ ...f, encryptArchive: e.target.checked }))} /><span className="form-check-label">AES-256-GCM Şifrele</span></label>
            <label className="form-check form-switch"><input className="form-check-input" type="checkbox" checked={form.isDefault} onChange={(e) => setForm((f) => ({ ...f, isDefault: e.target.checked }))} /><span className="form-check-label">Varsayılan Profil</span></label>
          </div>
        </div>
      </div>
    </Modal>
  );
}

function RestoreModal({ run, onClose, onDone }) {
  const [scope, setScope] = useState('Full');
  const [pass, setPass] = useState('');
  const [restoreAuditEvents, setRestoreAuditEvents] = useState(false);
  const [restoreSecuritySettings, setRestoreSecuritySettings] = useState(false);
  const [error, setError] = useState(null);

  const dialogs = useDialogs();
  const restore = async () => {
    if (!await dialogs.confirm('Geri yüklemeyi onayla', restoreWarning(scope, restoreSecuritySettings), 'Uygula', 'danger')) return;
    setError(null);
    try {
      const res = await api.post(`/v3/api/backups/runs/${run.id}/restore`, {
        scope,
        encryptionPassphrase: pass || null,
        restoreAuditEvents,
        restoreSecuritySettings,
        confirmMerge: scope !== 'Files',
      });
      await onDone(res);
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Modal title="Yedekten Geri Yükleme Onayı" onClose={onClose}
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
          <BusyButton className="btn btn-danger" onClick={restore}><i className="bi bi-arrow-counterclockwise me-1" />Geri Yüklemeyi Başlat</BusyButton>
        </div>
      )}>
      <div className="modal-body">
        <ErrorAlert error={error} />
        <p className="small"><strong>{run.fileName}</strong> yedeği sisteme geri uygulanacaktır.</p>
        <div className="mb-3">
          <label className="form-label small" htmlFor="backup-settings-30">Kapsam</label>
          <select id="backup-settings-30" className="form-select" value={scope} onChange={(e) => setScope(e.target.value)}>
            <option value="Full">Eksik kayıtları ekle ve dosyaları değiştir</option>
            <option value="Database">Yalnızca eksik kayıtları ekle</option>
            <option value="Files">Yalnızca Dosyalar</option>
          </select>
        </div>
        {run.encrypted && (
          <div className="mb-3">
            <label className="form-label small" htmlFor="backup-settings-31">Arşiv Parolası (Özel parola belirlendiyse)</label>
            <input id="backup-settings-31" className="form-control" type="password" value={pass} onChange={(e) => setPass(e.target.value)} />
          </div>
        )}
        <div className="form-check">
          <input className="form-check-input" type="checkbox" id="rest-aud" checked={restoreAuditEvents} onChange={(e) => setRestoreAuditEvents(e.target.checked)} />
          <label className="form-check-label small" htmlFor="rest-aud">Denetim zinciri kayıtlarını da geri yükle</label>
        </div>
        {scope !== 'Database' && <div className="form-check">
          <input className="form-check-input" type="checkbox" id="rest-sec" checked={restoreSecuritySettings} onChange={(e) => setRestoreSecuritySettings(e.target.checked)} />
          <label className="form-check-label small" htmlFor="rest-sec">Güvenlik ayarlarını da yedektekilerle değiştir</label>
        </div>}
      </div>
    </Modal>
  );
}
