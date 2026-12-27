import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { api } from '../../api.js';
import { fmtDate } from '../../format.js';
import { useSession } from '../../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';

export function SecurityShieldSettings() {
  const session = useSession();
  const toast = useToast();
  const canEdit = session.can('PlatformAdmin');
  const { data, loading, error, reload } = useLoad(() => api.get('/v3/api/security/shield'), []);
  const [form, setForm] = useState(null);
  const [banForm, setBanForm] = useState({ ipAddress: '', reason: 'Yetkisiz veya şüpheli trafik', category: 'Manual', isPermanent: true, durationMinutes: 1440 });
  const [saveError, setSaveError] = useState(null);

  useEffect(() => {
    if (data?.settings) setForm({ ...data.settings });
  }, [data]);

  const save = async () => {
    setSaveError(null);
    try {
      await api.put('/v3/api/security/shield', {
        ...form,
        autoBanThreshold: Math.min(200, Math.max(3, Number(form.autoBanThreshold) || 12)),
        autoBanMinutes: Math.min(525600, Math.max(5, Number(form.autoBanMinutes) || 1440)),
      });
      toast('Güvenlik kalkanı ayarları güncellendi ve anında devreye alındı.');
      await reload();
    } catch (err) {
      setSaveError(err);
    }
  };

  const banIp = async () => {
    const ip = banForm.ipAddress.trim();
    if (!ip) {
      setSaveError({ message: 'Yasaklanacak IP adresini girin.' });
      return;
    }
    setSaveError(null);
    try {
      await api.post('/v3/api/security/shield/bans', {
        ...banForm,
        ipAddress: ip,
        durationMinutes: banForm.isPermanent ? null : Math.min(525600, Math.max(5, Number(banForm.durationMinutes) || 1440)),
      });
      setBanForm((b) => ({ ...b, ipAddress: '' }));
      toast('IP adresi yasaklı listesine eklendi.');
      await reload();
    } catch (err) {
      setSaveError(err);
    }
  };

  const unbanIp = async (ip) => {
    setSaveError(null);
    try {
      await api.post('/v3/api/security/shield/bans/remove', { ipAddress: ip });
      toast(`${ip} yasağı kaldırıldı.`);
      await reload();
    } catch (err) {
      setSaveError(err);
    }
  };

  const canEnableOnlyLocal = Boolean(data?.callerIsLocal || data?.callerAllowedByIpList);

  return (
    <SettingsLayout
      icon="shield-shaded"
      title="Güvenlik Kalkanı ve Otomatik IP Ban"
      parent={['Güvenlik politikası', '/settings/security']}
      subtitle="Sadece yerel ağ (Only-Local) izolasyonu, müşteri fatura bağlantısı (/f/...) istisnası, WebCopy koruması ve otomatik IP yasağı">
      <ErrorAlert error={error || saveError} />
      {loading && !data ? <Spinner /> : form && (
        <div className="row g-4">
          <div className="col-lg-6">
            <Card
              title="İzolasyon ve Saldırı Koruması"
              icon="shield-lock"
              footer={canEdit && <BusyButton className="btn btn-primary" onClick={save}><i className="bi bi-save me-1" />Ayarları Kaydet</BusyButton>}>
              <div className="alert alert-light border small mb-3 d-flex flex-wrap align-items-center justify-content-between gap-2">
                <div>
                  Bağlantı IP adresiniz: <strong className="font-monospace user-select-all">{data.callerIp || '—'}</strong>
                </div>
                <div className="d-flex flex-wrap gap-1">
                  {data.callerIsLocal
                    ? <span className="badge text-bg-success">Yerel / LAN</span>
                    : <span className="badge text-bg-warning">Harici Ağ</span>}
                  {data.callerAllowedByIpList && <span className="badge text-bg-primary">İzinli IP Listesinde</span>}
                </div>
              </div>

              {!canEnableOnlyLocal && (
                <div className="alert alert-info small py-2 mb-3">
                  <i className="bi bi-info-circle me-1" />
                  Harici IP üzerinden bağlanıyorsunuz. <strong>Only-Local</strong> modunu açmadan önce kendi IP adresinizi{' '}
                  <Link to="/settings/ip-access" className="alert-link">IP Erişimi</Link> izin listesine ekleyin.
                </div>
              )}

              <div className="d-grid gap-3">
                <div className="form-check form-switch p-2 rounded border">
                  <input className="form-check-input ms-0 me-2" type="checkbox" id="sh-local" disabled={!canEdit} checked={form.onlyLocalMode}
                    onChange={(e) => setForm((f) => ({ ...f, onlyLocalMode: e.target.checked, strictLoopbackOnly: e.target.checked ? f.strictLoopbackOnly : false }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-local">Only-Local Modu (Dış İnternete Kapat)</label>
                  <div className="form-text ms-4">Etkinleştirildiğinde yalnızca sunucu içi (localhost), özel LAN (10.x / 172.16–31.x / 192.168.x) ve Platform IP İzin Listesindeki adresler kabul edilir.</div>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-loop" checked={form.strictLoopbackOnly}
                    disabled={!canEdit || !form.onlyLocalMode || !data.callerIsLoopback}
                    onChange={(e) => setForm((f) => ({ ...f, strictLoopbackOnly: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-loop">Sıkı Localhost Modu (Yalnızca 127.0.0.1 / ::1 izin ver)</label>
                  {form.onlyLocalMode && !data.callerIsLoopback && (
                    <div className="form-text">Yalnızca doğrudan sunucu içinden (127.0.0.1 / ::1) etkinleştirilebilir.</div>
                  )}
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-pub" checked={form.allowPublicInvoiceLinksInOnlyLocal}
                    disabled={!canEdit || !form.onlyLocalMode}
                    onChange={(e) => setForm((f) => ({ ...f, allowPublicInvoiceLinksInOnlyLocal: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-pub">Only-Local açıkken müşterilere giden /f/... fatura linklerini istisna tut</label>
                  <div className="form-text">
                    Açıkken müşterilere e-posta/SMS ile gönderilen <code>/f/...</code> fatura görüntüleme ve PDF/HTML/XML indirme linkleri Only-Local, Sıkı Localhost ve IP erişim kısıtlamasından muaf tutulur (erişim kodu koruması devam eder).
                  </div>
                </div>

                <hr className="my-1" />

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-wc" disabled={!canEdit} checked={form.antiWebCopyEnabled}
                    onChange={(e) => setForm((f) => ({ ...f, antiWebCopyEnabled: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-wc">WebCopy, HTTrack, SiteSucker ve Tarayıcı Bot Koruması</label>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-ban" disabled={!canEdit} checked={form.autoBanEnabled}
                    onChange={(e) => setForm((f) => ({ ...f, autoBanEnabled: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-ban">Spam ve Saldırgan IP&apos;leri Otomatik Yasakla</label>
                </div>

                <div className="row g-2">
                  <div className="col-6">
                    <label className="form-label small" htmlFor="sh-thr">Oto-Ban İhlal Eşiği (2 dk içindeki hata)</label>
                    <input id="sh-thr" className="form-control" type="number" min="3" max="200" disabled={!canEdit || !form.autoBanEnabled} value={form.autoBanThreshold}
                      onChange={(e) => setForm((f) => ({ ...f, autoBanThreshold: e.target.value }))} />
                  </div>
                  <div className="col-6">
                    <label className="form-label small" htmlFor="sh-min">Yasaklama Süresi (Dakika)</label>
                    <input id="sh-min" className="form-control" type="number" min="5" max="525600" disabled={!canEdit || !form.autoBanEnabled} value={form.autoBanMinutes}
                      onChange={(e) => setForm((f) => ({ ...f, autoBanMinutes: e.target.value }))} />
                  </div>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-cp" disabled={!canEdit} checked={form.allowInternalCopyPaste}
                    onChange={(e) => setForm((f) => ({ ...f, allowInternalCopyPaste: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-cp">Panel içinde kopyala-yapıştır işlemlerine izin ver</label>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-fr" disabled={!canEdit} checked={form.blockExternalFraming}
                    onChange={(e) => setForm((f) => ({ ...f, blockExternalFraming: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-fr">Harici sitelerde IFrame içine gömmeyi engelle</label>
                </div>
              </div>
            </Card>
          </div>

          <div className="col-lg-6">
            {canEdit && (
              <Card title="Manuel IP Yasaklama" icon="slash-circle" className="mb-4">
                <form className="row g-2" onSubmit={(e) => { e.preventDefault(); banIp(); }}>
                  <div className="col-md-5"><input className="form-control font-monospace" aria-label="IP adresi" placeholder="IP Adresi (ör. 185.x.x.x)" value={banForm.ipAddress} onChange={(e) => setBanForm((b) => ({ ...b, ipAddress: e.target.value }))} /></div>
                  <div className="col-md-5"><input className="form-control" aria-label="Yasaklama nedeni" placeholder="Yasaklama nedeni" value={banForm.reason} onChange={(e) => setBanForm((b) => ({ ...b, reason: e.target.value }))} /></div>
                  <div className="col-md-2"><BusyButton className="btn btn-danger w-100" onClick={banIp}>Yasakla</BusyButton></div>
                  <div className="col-12 d-flex flex-wrap align-items-center gap-3 small">
                    <label className="form-check mb-0"><input className="form-check-input" type="checkbox" checked={banForm.isPermanent} onChange={(e) => setBanForm((b) => ({ ...b, isPermanent: e.target.checked }))} /> Kalıcı Yasak</label>
                    {!banForm.isPermanent && (
                      <div className="d-flex align-items-center gap-1">
                        <span>Süre (dk):</span>
                        <input className="form-control form-control-sm" style={{ width: 90 }} type="number" min="5" max="525600" value={banForm.durationMinutes} onChange={(e) => setBanForm((b) => ({ ...b, durationMinutes: e.target.value }))} />
                      </div>
                    )}
                  </div>
                </form>
              </Card>
            )}

            <Card title={`Yasaklı IP Adresleri (${(data.bans || []).length})`} icon="ban" bodyClass="invoice-table-body">
              {(data.bans || []).length ? (
                <div className="table-responsive">
                  <table className="table table-hover align-middle mb-0">
                    <thead><tr><th>IP Adresi</th><th>Kategori / Neden</th><th>Süre</th><th /></tr></thead>
                    <tbody>
                      {data.bans.map((b) => (
                        <tr key={b.ipAddress}>
                          <td className="font-monospace small fw-bold text-nowrap">{b.ipAddress}</td>
                          <td className="small">
                            <span className="badge text-bg-danger me-1">{b.category}</span>
                            {b.reason}
                            {b.lastPath && <div className="text-body-secondary font-monospace">{b.lastPath} ({b.hitCount}x)</div>}
                          </td>
                          <td className="small text-nowrap">{b.isPermanent ? 'Kalıcı' : b.bannedUntilUtc ? fmtDate(b.bannedUntilUtc) : '—'}</td>
                          <td className="text-end">
                            {canEdit && <BusyButton className="btn btn-sm btn-outline-success" onClick={() => unbanIp(b.ipAddress)}>Kaldır</BusyButton>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : <Empty icon="shield-check">Şu anda yasaklı IP adresi bulunmuyor.</Empty>}
            </Card>
          </div>
        </div>
      )}
    </SettingsLayout>
  );
}
