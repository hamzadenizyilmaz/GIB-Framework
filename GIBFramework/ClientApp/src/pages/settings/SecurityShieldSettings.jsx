import { useEffect, useState } from 'react';
import { api } from '../../api.js';
import { fmtDate } from '../../format.js';
import { useSession } from '../../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Spinner, useLoad, useToast } from '../../components/ui.jsx';
import { SettingsLayout } from './SettingsLayout.jsx';

export function SecurityShieldSettings() {
  const session = useSession();
  const toast = useToast();
  const canEdit = session.can('IpAccessManage');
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
        autoBanThreshold: Number(form.autoBanThreshold) || 8,
        autoBanMinutes: Number(form.autoBanMinutes) || 1440,
      });
      toast('Güvenlik kalkanı ayarları güncellendi ve anında devreye alındı.');
      await reload();
    } catch (err) {
      setSaveError(err);
    }
  };

  const banIp = async () => {
    setSaveError(null);
    try {
      await api.post('/v3/api/security/shield/bans', {
        ...banForm,
        durationMinutes: banForm.isPermanent ? null : Number(banForm.durationMinutes) || 1440,
      });
      setBanForm((b) => ({ ...b, ipAddress: '' }));
      toast('IP adresi yasaklı listesine eklendi.');
      await reload();
    } catch (err) {
      setSaveError(err);
    }
  };

  const unbanIp = async (ip) => {
    await api.post('/v3/api/security/shield/bans/remove', { ipAddress: ip });
    toast(`${ip} yasağı kaldırıldı.`);
    await reload();
  };

  return (
    <SettingsLayout
      icon="shield-shaded"
      title="Güvenlik Kalkanı ve Otomatik IP Ban"
      parent={['Güvenlik politikası', '/settings/security']}
      subtitle="Sadece yerel ağ (Only-Local) izolasyonu, WebCopy / tarayıcı engellemesi, otomatik spam-IP yasağı">
      <ErrorAlert error={error || saveError} />
      {loading && !data ? <Spinner /> : form && (
        <div className="row g-4">
          <div className="col-lg-6">
            <Card
              title="İzolasyon ve Saldırı Koruması"
              icon="shield-lock"
              footer={canEdit && <BusyButton className="btn btn-primary" onClick={save}><i className="bi bi-save me-1" />Ayarları Kaydet</BusyButton>}>
              <div className="alert alert-light border small mb-3">
                Şu anki bağlantı IP adresiniz: <strong className="font-monospace">{data.callerIp || '—'}</strong>{' '}
                {data.callerIsLocal
                  ? <span className="badge text-bg-success ms-1">Yerel / LAN</span>
                  : <span className="badge text-bg-warning ms-1">Harici Ağ</span>}
              </div>

              <div className="d-grid gap-3">
                <div className="form-check form-switch p-2 rounded border">
                  <input className="form-check-input ms-0 me-2" type="checkbox" id="sh-local" checked={form.onlyLocalMode}
                    onChange={(e) => setForm((f) => ({ ...f, onlyLocalMode: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-local">Only-Local Modu (Dış İnternete %100 Kapat)</label>
                  <div className="form-text ms-4">Etkinleştirildiğinde yalnızca sunucu içi (localhost) ve özel LAN (10.x / 172.16.x / 192.168.x) bağlantıları kabul edilir.</div>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-loop" checked={form.strictLoopbackOnly}
                    disabled={!form.onlyLocalMode}
                    onChange={(e) => setForm((f) => ({ ...f, strictLoopbackOnly: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-loop">Sıkı Localhost Modu (Yalnızca 127.0.0.1 / ::1 izin ver)</label>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-pub" checked={form.allowPublicInvoiceLinksInOnlyLocal}
                    disabled={!form.onlyLocalMode}
                    onChange={(e) => setForm((f) => ({ ...f, allowPublicInvoiceLinksInOnlyLocal: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-pub">Only-Local açıkken müşterilere giden /f/... fatura linklerini istisna tut</label>
                </div>

                <hr className="my-1" />

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-wc" checked={form.antiWebCopyEnabled}
                    onChange={(e) => setForm((f) => ({ ...f, antiWebCopyEnabled: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-wc">WebCopy, HTTrack, SiteSucker ve Tarayıcı Bot Koruması</label>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-ban" checked={form.autoBanEnabled}
                    onChange={(e) => setForm((f) => ({ ...f, autoBanEnabled: e.target.checked }))} />
                  <label className="form-check-label fw-semibold" htmlFor="sh-ban">Spam ve Saldırgan IP&apos;leri Otomatik Yasakla</label>
                </div>

                <div className="row g-2">
                  <div className="col-6">
                    <label className="form-label small">Oto-Ban İhlal Eşiği (İstek / dk)</label>
                    <input className="form-control" type="number" min="2" max="100" value={form.autoBanThreshold}
                      onChange={(e) => setForm((f) => ({ ...f, autoBanThreshold: e.target.value }))} />
                  </div>
                  <div className="col-6">
                    <label className="form-label small">Yasaklama Süresi (Dakika)</label>
                    <input className="form-control" type="number" min="5" max="525600" value={form.autoBanMinutes}
                      onChange={(e) => setForm((f) => ({ ...f, autoBanMinutes: e.target.value }))} />
                  </div>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-cp" checked={form.allowInternalCopyPaste}
                    onChange={(e) => setForm((f) => ({ ...f, allowInternalCopyPaste: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-cp">Panel içinde kopyala-yapıştır işlemlerine izin ver</label>
                </div>

                <div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" id="sh-fr" checked={form.blockExternalFraming}
                    onChange={(e) => setForm((f) => ({ ...f, blockExternalFraming: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sh-fr">Harici sitelerde IFrame içine gömmeyi engelle</label>
                </div>
              </div>
            </Card>
          </div>

          <div className="col-lg-6">
            <Card title="Manuel IP Yasaklama" icon="slash-circle" className="mb-4">
              <div className="row g-2">
                <div className="col-md-5"><input className="form-control font-monospace" placeholder="IP Adresi (ör. 185.x.x.x)" value={banForm.ipAddress} onChange={(e) => setBanForm((b) => ({ ...b, ipAddress: e.target.value }))} /></div>
                <div className="col-md-5"><input className="form-control" placeholder="Yasaklama nedeni" value={banForm.reason} onChange={(e) => setBanForm((b) => ({ ...b, reason: e.target.value }))} /></div>
                <div className="col-md-2"><BusyButton className="btn btn-danger w-100" onClick={banIp}>Yasakla</BusyButton></div>
                <div className="col-12 d-flex align-items-center gap-3 small">
                  <label className="form-check"><input className="form-check-input" type="checkbox" checked={banForm.isPermanent} onChange={(e) => setBanForm((b) => ({ ...b, isPermanent: e.target.checked }))} /> Kalıcı Yasak</label>
                  {!banForm.isPermanent && (
                    <div className="d-flex align-items-center gap-1">
                      <span>Süre (dk):</span>
                      <input className="form-control form-control-sm" style={{ width: 90 }} type="number" value={banForm.durationMinutes} onChange={(e) => setBanForm((b) => ({ ...b, durationMinutes: e.target.value }))} />
                    </div>
                  )}
                </div>
              </div>
            </Card>

            <Card title={`Yasaklı IP Adresleri (${(data.bans || []).length})`} icon="ban" bodyClass="invoice-table-body">
              {(data.bans || []).length ? (
                <div className="table-responsive">
                  <table className="table table-hover align-middle mb-0">
                    <thead><tr><th>IP Adresi</th><th>Kategori / Neden</th><th>Süre</th><th /></tr></thead>
                    <tbody>
                      {data.bans.map((b) => (
                        <tr key={b.ipAddress}>
                          <td className="font-monospace small fw-bold">{b.ipAddress}</td>
                          <td className="small">
                            <span className="badge text-bg-danger me-1">{b.category}</span>
                            {b.reason}
                            {b.lastPath && <div className="text-body-secondary font-monospace">{b.lastPath} ({b.hitCount}x)</div>}
                          </td>
                          <td className="small">{b.isPermanent ? 'Kalıcı' : b.bannedUntilUtc ? fmtDate(b.bannedUntilUtc) : '—'}</td>
                          <td className="text-end">
                            {canEdit && <BusyButton className="btn btn-sm btn-outline-success" onClick={() => unbanIp(b.ipAddress)}>Kaldır</BusyButton>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : <Empty icon="shield-check" text="Şu anda yasaklı IP adresi bulunmuyor." />}
            </Card>
          </div>
        </div>
      )}
    </SettingsLayout>
  );
}
