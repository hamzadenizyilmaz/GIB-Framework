import { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router';
import { api } from '../../api.js';
import { useSession } from '../../session.jsx';
import { ErrorAlert, Modal, Spinner, useToast } from '../../components/ui.jsx';
import { SettingsLayout, TenantRequired } from './SettingsLayout.jsx';

const EMPTY_FORM = {
  name: '',
  provider: 'GibDirectEFatura',
  channel: 'DirectIntegration',
  environment: 'Test',
  contractVersion: '',
  accountCode: '',
  secret: '',
  clearSecret: false,
  isPersonal: false,
  taxId: '',
  senderAlias: '',
  receiverAlias: '',
  seriesPrefix: '',
  endpointBaseUrl: '',
  isDefault: false,
  isActive: true,
};

function channelForProvider(provider) {
  if (provider.startsWith('GibDirect')) return 'DirectIntegration';
  return 'LocalTestHarness';
}

const PROVIDER_LABELS = {
  GibDirectEFatura: 'GİB e-Fatura Doğrudan Entegrasyon (SOAP Ek-3 + Resmî İzin + Mali Mühür)',
  GibDirectEArsiv: 'GİB e-Arşiv Doğrudan Entegrasyon (SOAP EArsivWs + Resmî İzin + Mali Mühür)',
  Sandbox: 'Yerel Test Simülatörü (Yalnız Çevrimdışı Test — Gerçek GİB Değildir)',
};

export function ProviderProfilesSettings() {
  const session = useSession();
  const toast = useToast();
  const canManage = session.can('IntegrationManage');
  const [profiles, setProfiles] = useState([]);
  const [catalog, setCatalog] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [editing, setEditing] = useState(null);
  const [form, setForm] = useState(EMPTY_FORM);
  const [saving, setSaving] = useState(false);
  const [testingId, setTestingId] = useState(null);
  const [testResult, setTestResult] = useState(null);
  const reqSeq = useRef(0);

  const load = useCallback(async () => {
    const seq = ++reqSeq.current;
    setLoading(true);
    setError(null);
    try {
      const [profs, cat] = await Promise.all([
        api.get('/v3/api/gib-connections'),
        api.get('/v3/api/gib-connections/catalog'),
      ]);
      if (reqSeq.current !== seq) return;
      setProfiles(Array.isArray(profs) ? profs : []);
      setCatalog(Array.isArray(cat) ? cat : []);
    } catch (err) {
      if (reqSeq.current !== seq) return;
      setError(err);
    } finally {
      if (reqSeq.current === seq) setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load, session.tenant?.id]);

  const openCreate = () => {
    setEditing({ isNew: true });
    setForm({ ...EMPTY_FORM, taxId: session.tenant?.profile?.taxId || '' });
  };

  const openEdit = (p) => {
    setEditing(p);
    setForm({
      name: p.name || '',
      provider: PROVIDER_LABELS[p.provider] ? p.provider : 'GibDirectEFatura',
      channel: p.channel || channelForProvider(p.provider || ''),
      environment: p.environment || 'Test',
      contractVersion: p.contractVersion || '',
      accountCode: p.accountCode || '',
      secret: '',
      clearSecret: false,
      isPersonal: Boolean(p.isPersonal),
      taxId: p.taxId || '',
      senderAlias: p.senderAlias || '',
      receiverAlias: p.receiverAlias || '',
      seriesPrefix: p.seriesPrefix || '',
      endpointBaseUrl: p.endpointBaseUrl || '',
      isDefault: Boolean(p.isDefault),
      isActive: Boolean(p.isActive),
    });
  };

  const saveProfile = async (e) => {
    e.preventDefault();
    if (saving) return;
    setSaving(true);
    try {
      const body = {
        ...form,
        channel: channelForProvider(form.provider),
        secret: form.secret || null,
        contractVersion: form.contractVersion || null,
        endpointBaseUrl: form.endpointBaseUrl || null,
        expectedUpdatedAt: editing?.updatedAt || null,
      };
      if (editing?.isNew) {
        await api.post('/v3/api/gib-connections', body);
        toast('GİB bağlantısı oluşturuldu.');
      } else {
        await api.put(`/v3/api/gib-connections/${editing.id}`, body);
        toast('GİB bağlantısı güncellendi.');
      }
      setEditing(null);
      await load();
    } catch (err) {
      toast.error(err);
    } finally {
      setSaving(false);
    }
  };

  const testProfile = async (p) => {
    if (testingId) return;
    setTestingId(p.id);
    try {
      const res = await api.post(`/v3/api/provider-profiles/${p.id}/test`, {});
      setTestResult(res);
      toast(res.success ? 'Bağlantı testi başarılı.' : `Bağlantı testi başarısız: ${res.message}`, res.success ? 'success' : 'warning');
      await load();
    } catch (err) {
      toast.error(err);
    } finally {
      setTestingId(null);
    }
  };

  const setDefault = async (p) => {
    try {
      await api.post(`/v3/api/provider-profiles/${p.id}/set-default`, {});
      toast(`'${p.name}' varsayılan profil yapıldı.`);
      await load();
    } catch (err) {
      toast.error(err);
    }
  };

  const removeProfile = async (p) => {
    if (!window.confirm(`'${p.name}' profili silinsin mi?`)) return;
    try {
      await api.del(`/v3/api/provider-profiles/${p.id}`);
      toast('Profil silindi.');
      await load();
    } catch (err) {
      toast.error(err);
    }
  };

  return (
    <SettingsLayout
      icon="bank"
      title="GİB Bağlantıları"
      subtitle="Kullanıcı ve firma bazında resmî GİB e-Fatura / e-Arşiv bağlantıları, ortam ayrımı, sertifika gereksinimleri ve yetenek matrisi"
      actions={canManage && (
        <button type="button" className="btn btn-primary btn-sm" onClick={openCreate}>
          <i className="bi bi-plus-lg me-1" /> Yeni GİB Bağlantısı
        </button>
      )}
    >
      <TenantRequired>
        <div className="alert alert-info small mb-3">
          <strong>Yalnız GİB’in yayımladığı servisler:</strong> Doğrudan entegrasyon; GİB onayı, tanımlı IP ve mali mühür ister.
          Portal kullanıcı adı ve parolası buraya girilmez. Portalda düzenlenen belgeler için{' '}
          <Link className="alert-link" to="/gib-portal">resmî GİB portalları</Link> sayfasını kullanın.
        </div>
        {error && <ErrorAlert error={error} />}
        {testResult && (
          <div className={`alert ${testResult.success ? 'alert-success' : 'alert-warning'} d-flex justify-content-between align-items-start`}>
            <div>
              <strong>Yan Etkisiz Bağlantı Testi ({testResult.provider} / {testResult.environment}):</strong>{' '}
              {testResult.message} <span className="text-muted">({testResult.durationMs} ms)</span>
              {testResult.errorCode && <span className="badge text-bg-secondary ms-2">{testResult.errorCode}</span>}
            </div>
            <button type="button" className="btn-close" aria-label="Kapat" onClick={() => setTestResult(null)} />
          </div>
        )}

        {loading ? <Spinner /> : (
          <>
            <div className="card shadow-sm mb-4">
              <div className="card-header fw-semibold">Tanımlı GİB Bağlantıları ({profiles.length})</div>
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead className="table-light">
                    <tr>
                      <th>Bağlantı</th>
                      <th>Kapsam</th>
                      <th>GİB Kanalı</th>
                      <th>Ortam</th>
                      <th>Hesap / Sır</th>
                      <th>Son Doğrulama</th>
                      <th className="text-end">İşlemler</th>
                    </tr>
                  </thead>
                  <tbody>
                    {profiles.length === 0 ? (
                      <tr><td colSpan={7} className="text-center text-body-secondary py-4">Henüz kayıtlı GİB bağlantısı yok.</td></tr>
                    ) : profiles.map((p) => (
                      <tr key={p.id}>
                        <td>
                          <div className="fw-semibold">{p.name} {p.isDefault && <span className="badge text-bg-primary ms-1">Varsayılan</span>}</div>
                          <div className="small text-body-secondary">{p.endpointBaseUrl || 'Varsayılan resmî adres'}</div>
                        </td>
                        <td>{p.isPersonal ? <span className="badge text-bg-info">Kişisel</span> : <span className="badge text-bg-secondary">Firma</span>}</td>
                        <td><code>{p.provider}</code>{!PROVIDER_LABELS[p.provider] && <div><span className="badge text-bg-warning">Artık desteklenmiyor</span></div>}</td>
                        <td>
                          <span className={`badge ${p.environment === 'Production' ? 'text-bg-danger' : 'text-bg-success'}`}>
                            {p.environment === 'Production' ? 'CANLI' : 'TEST'}
                          </span>
                        </td>
                        <td>
                          <div>{p.accountCode || '-'}</div>
                          <div className="small text-body-secondary">{p.hasSecret ? '●●●●●●●● (Korumalı)' : 'Sır tanımlı değil'}</div>
                        </td>
                        <td>
                          <div>{p.lastVerificationStatus || 'Doğrulanmadı'}</div>
                          {p.lastVerifiedAt && <div className="small text-body-secondary">{new Date(p.lastVerifiedAt).toLocaleString('tr-TR')}</div>}
                        </td>
                        <td className="text-end text-nowrap">
                          {canManage && (
                            <div className="btn-group btn-group-sm">
                              <button type="button" className="btn btn-outline-primary" disabled={testingId === p.id || !PROVIDER_LABELS[p.provider]} onClick={() => testProfile(p)}>
                                {testingId === p.id ? 'Test...' : 'Test Et'}
                              </button>
                              <button type="button" className="btn btn-outline-secondary" onClick={() => openEdit(p)}>Düzenle</button>
                              {!p.isDefault && PROVIDER_LABELS[p.provider] && <button type="button" className="btn btn-outline-secondary" onClick={() => setDefault(p)}>Varsayılan</button>}
                              <button type="button" className="btn btn-outline-danger" onClick={() => removeProfile(p)}>Sil</button>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>

            <div className="card shadow-sm">
              <div className="card-header fw-semibold">Resmî GİB Bağlantı Yöntemleri ve Yetenek Matrisi</div>
              <div className="table-responsive">
                <table className="table table-sm align-middle mb-0">
                  <thead className="table-light">
                    <tr>
                      <th>GİB Bağlantı Türü</th>
                      <th>Protokol / Kılavuz</th>
                      <th>e-Fatura</th>
                      <th>e-Arşiv</th>
                      <th>Gelen</th>
                      <th>PDF</th>
                      <th>Mali Mühür</th>
                      <th>Erişim Koşulları & Açıklama</th>
                    </tr>
                  </thead>
                  <tbody>
                    {catalog.map((c) => (
                      <tr key={c.provider}>
                        <td><code>{c.provider}</code></td>
                        <td>{c.protocol} ({c.contractVersion})</td>
                        <td>{c.canSendEFatura ? 'Evet' : 'Hayır'}</td>
                        <td>{c.canSendEArsiv ? 'Evet' : 'Hayır'}</td>
                        <td>{c.canListIncoming ? 'Evet' : 'Hayır'}</td>
                        <td>{c.canDownloadPdf ? 'Evet' : 'Hayır'}</td>
                        <td>{c.requiresLocalSmartCard ? 'Gerekli' : 'Yok'}</td>
                        <td className="small text-body-secondary">{c.notes}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </>
        )}

        {editing && (
          <Modal
            title={editing.isNew ? 'Yeni GİB Bağlantısı' : `GİB Bağlantısını Düzenle — ${editing.name}`}
            size="lg"
            onClose={() => !saving && setEditing(null)}
            footer={(
              <div className="modal-footer">
                <button type="button" className="btn btn-outline-secondary" disabled={saving} onClick={() => setEditing(null)}>Vazgeç</button>
                <button type="submit" form="provider-profile-form" className="btn btn-primary" disabled={saving}>
                  {saving ? 'Kaydediliyor...' : 'Kaydet'}
                </button>
              </div>
            )}
          >
            <form id="provider-profile-form" className="modal-body" onSubmit={saveProfile}>
              <div className="row g-3">
                <div className="col-md-5">
                  <label className="form-label" htmlFor="provider-profiles-settings-1">Bağlantı Adı</label>
                  <input id="provider-profiles-settings-1" className="form-control" required maxLength={120} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                </div>
                <div className="col-md-4">
                  <label className="form-label" htmlFor="provider-profiles-settings-2">GİB Bağlantı Yöntemi</label>
                  <select id="provider-profiles-settings-2" className="form-select" value={form.provider} onChange={(e) => setForm({ ...form, provider: e.target.value })}>
                    <option value="GibDirectEFatura">GibDirectEFatura (Doğrudan SOAP Ek-3)</option>
                    <option value="GibDirectEArsiv">GibDirectEArsiv (Doğrudan SOAP EArsivWs)</option>
                    <option value="Sandbox">Sandbox (Yerel Test Simülatörü)</option>
                  </select>
                </div>
                <div className="col-md-3">
                  <label className="form-label" htmlFor="provider-profiles-settings-3">Ortam</label>
                  <select id="provider-profiles-settings-3" className="form-select" value={form.environment} onChange={(e) => setForm({ ...form, environment: e.target.value })}>
                    <option value="Test">Test</option>
                    <option value="Production">Production (Canlı)</option>
                  </select>
                </div>
                <div className="col-12">
                  <div className="small text-body-secondary bg-light border rounded p-2">
                    <strong>Seçili Yöntem Koşulu:</strong> {PROVIDER_LABELS[form.provider] || form.provider}
                  </div>
                </div>
                <div className="col-md-6">
                  <label className="form-label" htmlFor="provider-profiles-settings-4">Hesap / Kullanıcı Kodu</label>
                  <input id="provider-profiles-settings-4" className="form-control" value={form.accountCode} onChange={(e) => setForm({ ...form, accountCode: e.target.value })} />
                </div>
                <div className="col-md-6">
                  <label className="form-label" htmlFor="provider-profiles-settings-5">Parola / API Sırrı (Maskeli Saklanır)</label>
                  <input id="provider-profiles-settings-5" type="password" className="form-control" autoComplete="new-password"
                    placeholder={editing?.hasSecret ? 'Boş bırakılırsa mevcut sır korunur' : 'Parola veya API anahtarı'}
                    value={form.secret} onChange={(e) => setForm({ ...form, secret: e.target.value })} />
                  {editing?.hasSecret && (
                    <div className="form-check mt-1">
                      <input className="form-check-input" type="checkbox" id="chk-clear-sec" checked={form.clearSecret}
                        onChange={(e) => setForm({ ...form, clearSecret: e.target.checked })} />
                      <label className="form-check-label small" htmlFor="chk-clear-sec">Mevcut sırrı açıkça temizle</label>
                    </div>
                  )}
                </div>
                <div className="col-12">
                  <label className="form-label" htmlFor="provider-profiles-settings-6">Doğrulanmış Servis Adresi (HTTPS — boş bırakılırsa resmî varsayılan)</label>
                  <input id="provider-profiles-settings-6" className="form-control" value={form.endpointBaseUrl} onChange={(e) => setForm({ ...form, endpointBaseUrl: e.target.value })} />
                  <div className="form-text">Güvenlik gereği sağlayıcı, ortam veya sunucu adresi değiştiğinde eski parola otomatik taşınmaz.</div>
                </div>
                <div className="col-md-5">
                  <label className="form-label" htmlFor="provider-profiles-settings-7">Gönderici Birim (GB)</label>
                  <input id="provider-profiles-settings-7" className="form-control" placeholder="urn:mail:defaultgb@..." value={form.senderAlias} onChange={(e) => setForm({ ...form, senderAlias: e.target.value })} />
                </div>
                <div className="col-md-5">
                  <label className="form-label" htmlFor="provider-profiles-settings-8">Posta Kutusu (PK)</label>
                  <input id="provider-profiles-settings-8" className="form-control" placeholder="urn:mail:defaultpk@..." value={form.receiverAlias} onChange={(e) => setForm({ ...form, receiverAlias: e.target.value })} />
                </div>
                <div className="col-md-2">
                  <label className="form-label" htmlFor="provider-profiles-settings-9">Seri (3)</label>
                  <input id="provider-profiles-settings-9" className="form-control" maxLength={3} value={form.seriesPrefix} onChange={(e) => setForm({ ...form, seriesPrefix: e.target.value.toUpperCase() })} />
                </div>
                <div className="col-12 d-flex gap-4">
                  <div className="form-check">
                    <input className="form-check-input" type="checkbox" id="chk-pers" checked={form.isPersonal} onChange={(e) => setForm({ ...form, isPersonal: e.target.checked })} />
                    <label className="form-check-label" htmlFor="chk-pers">Yalnızca bana özel profil</label>
                  </div>
                  <div className="form-check">
                    <input className="form-check-input" type="checkbox" id="chk-def" checked={form.isDefault} onChange={(e) => setForm({ ...form, isDefault: e.target.checked })} />
                    <label className="form-check-label" htmlFor="chk-def">Varsayılan</label>
                  </div>
                  <div className="form-check">
                    <input className="form-check-input" type="checkbox" id="chk-act" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
                    <label className="form-check-label" htmlFor="chk-act">Etkin</label>
                  </div>
                </div>
              </div>
            </form>
          </Modal>
        )}
      </TenantRequired>
    </SettingsLayout>
  );
}
