import { HtmlPreview } from '../components/HtmlPreview.jsx';
import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { api, download } from '../api.js';
import { signInvoiceWithESign } from '../esignBridge.js';
import { actorLabel, fmtActorType, fmtAuditAction, fmtDate, fmtMoney, fmtNumber, parseIssues, STATUS, todayIso, UNITS } from '../format.js';
import { useSession } from '../session.jsx';
import { ReportStatus } from './EArchiveReports.jsx';
import { PAYMENT_METHODS } from './InvoiceForm.jsx';
import {
  BusyButton, Card, DocTypeBadge, ErrorAlert, Modal, PageHeader, Spinner, StatusBadge, useDialogs, useLoad, useToast,
} from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const UNIT_LABELS = Object.fromEntries(UNITS);

const isPortal = (i) => i.issuanceChannel === 'GibPortal';
const hasOfficialGibEttn = (i) => (
  (isPortal(i) && ['Signing', 'Signed', 'Queued', 'Transmitting', 'Sent', 'Acknowledged', 'Delivered', 'Accepted', 'Cancelled', 'Objected'].includes(i.status))
  || (!isPortal(i) && Boolean(i.providerReference) && !String(i.providerReference).startsWith('SBX-')
    && ['Sent', 'Acknowledged', 'Delivered', 'Accepted', 'Cancelled', 'Objected'].includes(i.status))
);

function ActionDropdown({ label, icon, variant = 'outline-secondary', align = 'start', items }) {
  const [open, setOpen] = useState(false);
  const [busyKey, setBusyKey] = useState(null);
  const wrapRef = useRef(null);
  const toast = useToast();

  useEffect(() => {
    if (!open) return undefined;
    const onDocClick = (e) => {
      if (wrapRef.current && !wrapRef.current.contains(e.target)) setOpen(false);
    };
    const onKey = (e) => {
      if (e.key === 'Escape') setOpen(false);
    };
    document.addEventListener('mousedown', onDocClick);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDocClick);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  if (!items.length) return null;

  const invoke = async (item) => {
    setOpen(false);
    setBusyKey(item.key);
    try {
      await item.onClick();
    } catch (err) {
      toast.error(err);
    } finally {
      setBusyKey(null);
    }
  };

  return (
    <div ref={wrapRef} className="position-relative d-inline-block">
      <button
        type="button"
        className={`btn btn-sm btn-${variant} dropdown-toggle text-nowrap`}
        aria-expanded={open}
        disabled={Boolean(busyKey)}
        onClick={() => setOpen((v) => !v)}
      >
        {busyKey
          ? <span className="spinner-border spinner-border-sm me-1" role="status" />
          : (icon ? <i className={`bi bi-${icon} me-1`} aria-hidden="true" /> : null)}
        {label}
      </button>
      {open && (
        <ul
          className={`dropdown-menu show shadow-sm py-1 ${align === 'end' ? 'dropdown-menu-end' : ''}`}
          style={{
            position: 'absolute',
            top: '100%',
            marginTop: '4px',
            ...(align === 'end' ? { right: 0, left: 'auto' } : { left: 0 }),
            minWidth: '13rem',
            zIndex: 1055,
          }}
        >
          {items.map((item) => (
            item.divider ? (
              <li key={item.key}><hr className="dropdown-divider my-1" /></li>
            ) : (
              <li key={item.key}>
                <button
                  type="button"
                  className={`dropdown-item small py-1 ${item.danger ? 'text-danger' : ''}`}
                  onClick={() => invoke(item)}
                >
                  {item.icon && <i className={`bi bi-${item.icon} me-2 ${item.danger ? '' : 'text-body-secondary'}`} aria-hidden="true" />}
                  {item.label}
                </button>
              </li>
            )
          ))}
        </ul>
      )}
    </div>
  );
}

const STEP_ICONS = {
  Draft: 'file-earmark-plus', Validating: 'search', Validated: 'check2-circle', AwaitingApproval: 'hourglass-split', Approved: 'hand-thumbs-up',
  Signing: 'pen', Signed: 'patch-check', Queued: 'clock', Transmitting: 'send', InDoubt: 'question-circle', Sent: 'send-check',
  Acknowledged: 'envelope-check', Delivered: 'envelope-open', Accepted: 'check2-all', Rejected: 'x-octagon', Cancelled: 'slash-circle',
  Objected: 'exclamation-octagon', Failed: 'exclamation-triangle',
};

const GUID = /([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/i;

function cleanNote(note) {
  if (!note || note.includes('CN=') || note.startsWith('Uyum kararı')) return null;
  const m = GUID.exec(note);
  return m ? { text: note.replace(m[0], '').replace(/[:s—-]+$/, ''), ref: m[0] } : { text: note, ref: null };
}

function gap(from, to) {
  const s = Math.max(0, Math.round((new Date(to) - new Date(from)) / 1000));
  if (s < 60) return `${s} sn`;
  if (s < 3600) return `${Math.round(s / 60)} dk`;
  if (s < 86400) return `${Math.round(s / 3600)} sa`;
  return `${Math.round(s / 86400)} gün`;
}

function HistoryTimeline({ items }) {
  const rows = [...items].reverse();
  return (
    <ol className="history">
      {rows.map((h, idx) => {
        const [label, color] = STATUS[h.to] || [h.to, 'secondary'];
        const note = cleanNote(h.note);
        const prev = rows[idx + 1];
        const [date, time] = fmtDate(h.at).split(' ');
        return (
          <li key={`${h.at}-${h.to}`} className={idx === 0 ? 'current' : ''}>
            <span className={`history-icon text-bg-${color}`}><i className={`bi bi-${STEP_ICONS[h.to] || 'dot'}`} /></span>
            <div className="history-body">
              <div className="d-flex justify-content-between align-items-start gap-2">
                <span className="fw-semibold">{label}{idx === 0 && <span className="badge rounded-pill text-bg-light border ms-2 fw-normal">Güncel</span>}</span>
                <span className="text-body-secondary small text-nowrap" title={fmtDate(h.at)}>{time}</span>
              </div>
              <div className="small text-body-secondary d-flex flex-wrap gap-2">
                <span><i className="bi bi-person me-1" />{h.actor}</span>
                <span>{date}</span>
                {prev && <span><i className="bi bi-stopwatch me-1" />+{gap(prev.at, h.at)}</span>}
              </div>
              {note && (
                <div className="history-note small">
                  {note.text}
                  {note.ref && <div className="font-monospace text-body-secondary text-truncate" title={note.ref}>{note.ref}</div>}
                </div>
              )}
            </div>
          </li>
        );
      })}
    </ol>
  );
}

const ACTIONS = [
  { id: 'submit', label: 'Doğrulamaya gönder', icon: 'check2-square', variant: 'primary', policy: 'InvoiceCreate', when: (i) => i.status === 'Draft' },
  { id: 'approve', label: 'Onayla', icon: 'hand-thumbs-up', variant: 'success', policy: 'InvoiceApprove', when: (i) => i.status === 'AwaitingApproval' },
  { id: 'reject', label: 'Reddet', icon: 'hand-thumbs-down', variant: 'outline-danger', policy: 'InvoiceApprove', when: (i) => i.status === 'AwaitingApproval' },
  { id: 'portal-draft', label: "GİB e-Arşiv'e Gönder", icon: 'bank', variant: 'primary', policy: 'GibPortal', when: (i) => i.status === 'Approved' && i.documentType === 'EArsiv' },
  { id: 'efatura-draft', label: "GİB e-Fatura'ya Gönder", icon: 'bank', variant: 'primary', policy: 'GibPortal', when: (i) => i.status === 'Approved' && i.documentType === 'EFatura' },
  { id: 'sign', label: 'E-İmza / Mali Mühür ile İmzala', icon: 'pen', variant: 'primary', policy: 'InvoiceSign', when: (i) => i.status === 'Approved' || (i.status === 'Signing' && !isPortal(i)) },
  { id: 'import-signed', label: 'Portal belgesini içe aktar', icon: 'file-earmark-arrow-up', variant: 'outline-secondary', secondary: true, policy: 'GibPortal', when: (i) => i.status === 'Approved' || (i.status === 'Signing' && isPortal(i)) },
  { id: 'release-portal', label: 'Portal bağını kaldır', icon: 'link-45deg', variant: 'outline-danger', secondary: true, danger: true, policy: 'GibPortal', when: (i) => i.status === 'Signing' && isPortal(i) },
  { id: 'portal-preview', label: 'GİB önizleme', icon: 'eye', variant: 'outline-secondary', secondary: true, policy: 'GibPortal', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EArsiv' },
  { id: 'efatura-preview', label: 'GİB önizleme', icon: 'eye', variant: 'outline-secondary', secondary: true, policy: 'GibPortal', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EFatura' },
  { id: 'efatura-sign', label: 'İmzala ve Gönder', icon: 'patch-check', variant: 'success', policy: 'InvoiceSign', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EFatura' },
  { id: 'efatura-send', label: "Zarfı GİB'e Gönder", icon: 'send', variant: 'outline-primary', secondary: true, policy: 'InvoiceSign', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EFatura' },
  { id: 'portal-sms', label: 'SMS onay kodu gönder', icon: 'phone', variant: 'outline-primary', policy: 'InvoiceSign', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EArsiv' && i.portalEnvironment === 'Production' && !i.portalReconciliationRequired },
  { id: 'portal-sign', label: 'GİB ile imzala', icon: 'patch-check', variant: 'success', policy: 'InvoiceSign', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EArsiv' },
  { id: 'portal-delete', label: 'Portal taslağını sil', icon: 'trash', variant: 'outline-danger', secondary: true, danger: true, policy: 'GibPortal', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EArsiv' },
  { id: 'efatura-delete', label: 'Portal taslağını sil', icon: 'trash', variant: 'outline-danger', secondary: true, danger: true, policy: 'GibPortal', when: (i) => i.status === 'Signing' && isPortal(i) && i.documentType === 'EFatura' },
  { id: 'transmit', label: 'Gönder', icon: 'send', variant: 'primary', policy: 'InvoiceTransmit', when: (i) => i.status === 'Queued' },
  { id: 'refresh', label: 'Durum sorgula', icon: 'arrow-repeat', variant: 'outline-primary', policy: 'InvoiceTransmit', when: (i) => !isPortal(i) && ['Transmitting', 'InDoubt', 'Sent', 'Acknowledged', 'Delivered'].includes(i.status) },
  { id: 'retry', label: 'Yeniden dene', icon: 'arrow-clockwise', variant: 'outline-warning', policy: 'InvoiceTransmit', when: (i) => i.status === 'Failed' },
  { id: 'cancel', label: 'İptal et', icon: 'x-octagon', variant: 'outline-danger', policy: 'InvoiceCancel', when: (i) => !isPortal(i) && i.status === 'Delivered' && i.documentType === 'EArsiv' },
  { id: 'portal-cancel', label: 'İptal talebi (GİB)', icon: 'x-octagon', variant: 'outline-danger', policy: 'InvoiceCancel', when: (i) => isPortal(i) && i.documentType === 'EArsiv' && i.status === 'Sent' },
  { id: 'objection', label: 'İtiraz kaydet', icon: 'megaphone', variant: 'outline-dark', policy: 'InvoiceCancel', when: (i) => ['Delivered', 'Accepted'].includes(i.status) },
];

function pickFile(accept) {
  return new Promise((resolve) => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = accept;
    input.addEventListener('change', () => resolve(input.files?.[0] || null), { once: true });
    input.addEventListener('cancel', () => resolve(null), { once: true });
    input.click();
  });
}

const REASON_FIELD = [{ name: 'reason', label: 'Gerekçe', type: 'textarea', required: true, min: 3, invalid: 'En az 3 karakterlik bir gerekçe yazın.' }];
const INTEGRATOR_ACTIONS = new Set(['sign', 'transmit', 'refresh', 'retry', 'cancel']);

function Party({ title, party, showRegistration }) {
  return (
    <Card title={title} icon={title === 'Satıcı' ? 'shop' : 'person-vcard'} className="h-100">
      <div className="fw-semibold">{party.title}</div>
      <div className="small mono">{party.taxId}</div>
      <div className="small">{[party.street, party.buildingNumber, party.district, party.city].filter(Boolean).join(' ')}</div>
      {party.taxOffice && <div className="small text-body-secondary">VD: {party.taxOffice}</div>}
      {showRegistration && (
        <div className="mt-2 d-flex flex-wrap gap-1 align-items-center">
          {party.isEFaturaRegistered ? <span className="badge text-bg-primary">e-Fatura kayıtlı</span> : <span className="badge text-bg-light border">e-Fatura kayıtlı değil</span>}
          {party.alias && <span className="badge text-bg-light border mono">{party.alias}</span>}
        </div>
      )}
    </Card>
  );
}

function SendInvoiceModal({ invoice, base, initialChannels, onClose, toast }) {
  const [channels, setChannels] = useState(() => (initialChannels?.length ? initialChannels : ['Email']));
  const [email, setEmail] = useState(invoice.customer?.email || '');
  const [phone, setPhone] = useState(invoice.customer?.phone || '');
  const [sending, setSending] = useState(false);
  const [error, setError] = useState(null);
  const [result, setResult] = useState(null);

  const toggle = (channel, checked) => {
    setChannels((prev) => (checked ? [...new Set([...prev, channel])] : prev.filter((c) => c !== channel)));
  };

  const accessCode = result?.accessCode || invoice.accessCode;

  const copyCode = async () => {
    if (!accessCode) return;
    try {
      await navigator.clipboard.writeText(accessCode);
      toast(`Erişim kodu kopyalandı: ${accessCode}`);
    } catch {
      toast(`Erişim kodu: ${accessCode}`, 'info');
    }
  };

  const submit = async (e) => {
    e.preventDefault();
    if (!channels.length) {
      toast('En az bir gönderim kanalı seçin.', 'warning');
      return;
    }
    if (channels.includes('Email') && !email.trim()) {
      toast('E-posta kanalı için alıcı adresi girin.', 'warning');
      return;
    }
    if (channels.includes('Sms') && !phone.trim()) {
      toast('SMS kanalı için alıcı telefon numarası girin.', 'warning');
      return;
    }
    setError(null);
    setSending(true);
    try {
      const r = await api.post(`${base}/send`, {
        channels,
        email: email.trim() || null,
        phone: phone.trim() || null,
      });
      setResult(r);
      if (r.sent > 0 && r.failed === 0) toast(`Resmi fatura ve erişim kodu doğrudan iletildi (${r.sent} kanal).`);
      else if (r.sent > 0) toast(`${r.sent} kanal iletildi, ${r.failed} kanal başarısız.`, 'warning');
      else if (r.failed > 0) toast('Gönderim başarısız oldu. Ayrıntıyı inceleyin.', 'danger');
      else toast(`Gönderilemedi: ${(r.skipped || []).join(' ')}`, 'warning');
    } catch (err) {
      setError(err);
    } finally {
      setSending(false);
    }
  };

  return (
    <Modal title="Resmi faturayı müşteriye gönder" size="md" onClose={sending ? undefined : onClose}>
      <form onSubmit={submit}>
        <div className="modal-body d-grid gap-3">
          <div className="border rounded p-2 px-3 bg-body-tertiary d-flex flex-wrap justify-content-between align-items-center gap-2">
            <div>
              <div className="fw-semibold">{invoice.documentNumber || invoice.draftNumber}</div>
              <div className="small text-body-secondary">{invoice.customer?.title} · {fmtMoney(invoice.totals?.payableAmount, invoice.currency)}</div>
            </div>
            {accessCode && (
              <div className="text-end">
                <div className="small text-body-secondary">Erişim kodu</div>
                <button type="button" className="btn btn-sm btn-dark mono" onClick={copyCode} title="Kopyala">
                  {accessCode} <i className="bi bi-clipboard ms-1" />
                </button>
              </div>
            )}
          </div>

          <div className={`border rounded p-3 ${channels.includes('Email') ? 'border-primary bg-primary-subtle bg-opacity-10' : ''}`}>
            <div className="form-check">
              <input className="form-check-input" type="checkbox" id="send-ch-email" checked={channels.includes('Email')}
                onChange={(e) => toggle('Email', e.target.checked)} disabled={sending} />
              <label className="form-check-label fw-semibold" htmlFor="send-ch-email">
                <i className="bi bi-envelope me-1" />E-posta ile gönder
              </label>
            </div>
            <div className="small text-body-secondary mt-1 mb-2">
              Resmi fatura (PDF, HTML, UBL XML) ve erişim kodu müşteriye doğrudan iletilir.
            </div>
            <input type="email" className="form-control" placeholder="ornek@firma.com" aria-label="Alıcı e-posta adresi"
              value={email} onChange={(e) => setEmail(e.target.value)} disabled={sending} />
          </div>

          <div className={`border rounded p-3 ${channels.includes('Sms') ? 'border-primary bg-primary-subtle bg-opacity-10' : ''}`}>
            <div className="form-check">
              <input className="form-check-input" type="checkbox" id="send-ch-sms" checked={channels.includes('Sms')}
                onChange={(e) => toggle('Sms', e.target.checked)} disabled={sending} />
              <label className="form-check-label fw-semibold" htmlFor="send-ch-sms">
                <i className="bi bi-chat-dots me-1" />SMS ile gönder
              </label>
            </div>
            <div className="small text-body-secondary mt-1 mb-2">
              Resmi fatura bağlantısı ve 8 haneli erişim kodu SMS olarak doğrudan iletilir.
            </div>
            <input type="tel" className="form-control" placeholder="05XX XXX XX XX" aria-label="Alıcı cep telefonu"
              value={phone} onChange={(e) => setPhone(e.target.value)} disabled={sending} />
          </div>

          {!invoice.shareable && (
            <div className="alert alert-warning mb-0 small py-2">
              Bu fatura henüz taslak/iptal aşamasında olduğu için gönderime kapalı. Göndermek için faturayı onaylayın veya düzenleyin.
            </div>
          )}

          <ErrorAlert error={error} />

          {result && (
            <div className="border rounded p-3 bg-body-tertiary small d-grid gap-2">
              <div className="fw-semibold">Gönderim sonucu</div>
              {(result.deliveries || []).map((d) => (
                <div key={d.id} className="d-flex justify-content-between align-items-start gap-2 border-bottom pb-2">
                  <div>
                    <span className="fw-semibold me-1">{d.channel === 'Email' ? 'E-posta' : 'SMS'}</span>
                    <span className="mono">{d.recipient}</span>
                    {d.lastError && <div className="text-danger mt-1">{d.lastError}</div>}
                  </div>
                  <span className={`badge text-bg-${d.status === 'Sent' ? 'success' : d.status === 'Failed' ? 'danger' : 'secondary'}`}>
                    {d.status === 'Sent' ? 'İletildi' : d.status === 'Failed' ? 'Başarısız' : d.status}
                  </span>
                </div>
              ))}
              {result.skipped?.length > 0 && (
                <div className="text-warning-emphasis">{result.skipped.join(' ')}</div>
              )}
              {result.publicUrl && (
                <div className="input-group input-group-sm">
                  <span className="input-group-text">Fatura URL</span>
                  <input className="form-control mono" readOnly value={result.publicUrl} onFocus={(e) => e.target.select()} />
                </div>
              )}
            </div>
          )}
        </div>
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose} disabled={sending}>Kapat</button>
          <button type="submit" className="btn btn-primary" disabled={sending || !invoice.shareable}>
            {sending ? <><span className="spinner-border spinner-border-sm me-2" role="status" />Gönderiliyor…</> : <><i className="bi bi-send me-1" />Resmi faturayı gönder</>}
          </button>
        </div>
      </form>
    </Modal>
  );
}

function EFaturaSignModal({ invoice, efaturaBase, onCompleted, onClose, toast }) {
  const [params, setParams] = useState(null);
  const [phase, setPhase] = useState('loading'); // loading | ready | connecting | signing | sending | done | error
  const [statusMsg, setStatusMsg] = useState('GİB e-Fatura taslak durumu kontrol ediliyor…');
  const [errorMsg, setErrorMsg] = useState(null);
  const [note, setNote] = useState('');
  const wsRef = useRef(null);

  const closeSocket = () => {
    try { wsRef.current?.close(); } catch { }
    wsRef.current = null;
  };

  const loadParams = async () => {
    setErrorMsg(null);
    setPhase('loading');
    setStatusMsg('GİB e-Fatura taslak durumu kontrol ediliyor…');
    try {
      const p = await api.get(`${efaturaBase}/sign-params`);
      setParams(p);
      setPhase('ready');
      setStatusMsg(p.alreadyApproved
        ? 'Taslak Mali Mühür / E-İmza ile onaylanmış. Şimdi doğrudan GİB üzerinden alıcıya gönderebilirsiniz.'
        : 'Taslak GİB üzerinde hazır. Sistem içi Mali Mühür / E-İmza onayı sonrası otomatik olarak zarflanıp gönderilecektir.');
    } catch (err) {
      setPhase('error');
      setErrorMsg(err?.message || 'GİB taslak bilgileri alınamadı.');
    }
  };

  useEffect(() => {
    loadParams();
    return () => closeSocket();
  }, [efaturaBase]);

  const sendEnvelope = async () => {
    setErrorMsg(null);
    setPhase('sending');
    setStatusMsg('Onaylı e-Fatura zarflanıp GİB üzerinden alıcıya gönderiliyor…');
    try {
      await api.post(`${efaturaBase}/send`, { note: note.trim() || null });
      setPhase('done');
      setStatusMsg('e-Fatura başarıyla onaylandı ve GİB üzerinden gönderildi!');
      toast('e-Fatura onaylandı ve GİB üzerinden gönderildi.');
      await onCompleted();
    } catch (err) {
      setPhase('error');
      setErrorMsg(err?.message || 'Zarf gönderimi başarısız oldu.');
    }
  };

  const startInAppSign = () => {
    if (!params) return;
    if (params.alreadyApproved) {
      sendEnvelope();
      return;
    }

    closeSocket();
    setErrorMsg(null);
    setPhase('connecting');
    setStatusMsg('Bilgisayarınızdaki GİB İmza Aracına (localhost:8543) bağlanılıyor…');

    const extractArg = (raw) => {
      const m = /\(\s*['"]([\s\S]*?)['"]\s*\)/.exec(String(raw || ''));
      return m ? m[1] : String(raw || '');
    };

    const wsUrl = window.location.protocol === 'http:' ? 'ws://localhost:8543/' : 'wss://localhost:8543/';
    let ws;
    try {
      ws = new WebSocket(wsUrl);
      wsRef.current = ws;
    } catch (err) {
      setPhase('error');
      setErrorMsg(`İmza aracına bağlanılamadı: ${err?.message || err}`);
      return;
    }

    let settled = false;
    ws.onopen = () => {
      setStatusMsg('İmza aracı oturumu başlatılıyor…');
      ws.send(JSON.stringify({ method: 'signWsct' }));
    };

    ws.onmessage = (evt) => {
      const msg = String(evt.data || '');
      if (msg.startsWith('signWsctLoaded')) {
        setPhase('signing');
        setStatusMsg('Belge GİB sunucusundan alınıyor…');
        ws.send(JSON.stringify({
          method: 'setParameterFinished',
          kullaniciId: params.kullaniciId,
          testSign: params.testSign || 'false',
          docType: params.docType || 'fatura',
          xmlCount: '1',
          serverBase: params.serverBase,
          xmlData0: params.xmlData0,
        }));
      } else if (msg.startsWith('xmlAlindi')) {
        setPhase('signing');
        setStatusMsg('Belge alındı — lütfen Mali Mühür / E-İmza PIN penceresini onaylayın…');
      } else if (msg.startsWith('islemBasarili')) {
        settled = true;
        closeSocket();
        sendEnvelope();
      } else if (msg.startsWith('hataGoster') || msg.startsWith('hataDialog')) {
        settled = true;
        closeSocket();
        setPhase('error');
        setErrorMsg(extractArg(msg) || 'Mali Mühür / E-İmza onay işlemi başarısız oldu.');
      }
    };

    ws.onerror = () => {
      if (settled) return;
      settled = true;
      closeSocket();
      setPhase('error');
      setErrorMsg('Bilgisayarınızda GİB İmza Aracı (localhost:8543) çalışmıyor veya erişilemiyor. GİB İmza Aracını başlatıp "Tekrar Dene"ye tıklayın.');
    };

    ws.onclose = () => {
      if (!settled && phase !== 'sending' && phase !== 'done' && phase !== 'error') {
        setPhase('ready');
      }
    };
  };

  const busy = phase === 'loading' || phase === 'connecting' || phase === 'signing' || phase === 'sending';

  return (
    <Modal title="e-Fatura İmzala ve GİB’e Gönder" size="md" onClose={busy ? undefined : onClose}>
      <div className="modal-body d-grid gap-3">
        <div className="border rounded p-2 px-3 bg-body-tertiary d-flex flex-wrap justify-content-between align-items-center gap-2">
          <div>
            <div className="fw-semibold mono">{params?.documentNumber || invoice.documentNumber || invoice.draftNumber}</div>
            <div className="small text-body-secondary">{invoice.customer?.title} · {fmtMoney(invoice.totals?.payableAmount, invoice.currency)}</div>
          </div>
          {params && (
            <span className={`badge ${params.alreadyApproved ? 'text-bg-success' : 'text-bg-warning'}`}>
              {params.alreadyApproved ? 'Onaylandı' : (params.approvalStatus || 'Onaylanmadı')}
            </span>
          )}
        </div>

        <div className="small d-flex align-items-center gap-2">
          {busy && <span className="spinner-border spinner-border-sm text-primary flex-shrink-0" role="status" />}
          {phase === 'done' && <i className="bi bi-check-circle-fill text-success fs-5" />}
          <span>{statusMsg}</span>
        </div>

        {!busy && phase !== 'done' && (
          <div>
            <label className="form-label small" htmlFor="ef-envelope-note">Zarf notu (isteğe bağlı)</label>
            <input
              id="ef-envelope-note"
              className="form-control form-control-sm"
              maxLength={500}
              placeholder="İsteğe bağlı zarf açıklaması…"
              value={note}
              onChange={(e) => setNote(e.target.value)}
            />
          </div>
        )}

        {errorMsg && (
          <div className="alert alert-danger small mb-0 d-grid gap-2">
            <div><i className="bi bi-exclamation-triangle me-1" />{errorMsg}</div>
            {errorMsg.includes('8543') && (
              <div className="small text-body-secondary">
                Bilgisayarınızda yerel imza servisini (<code>localhost:8543</code>) başlatıp <strong>Tekrar Dene</strong> düğmesine basın; ya da{' '}
                <Link to="/settings/gib-connections">Doğrudan GİB Bağlantıları</Link> üzerinden sunucu imzalı doğrudan entegrasyon (SOAP) kullanın.
              </div>
            )}
          </div>
        )}
      </div>
      <div className="modal-footer d-flex justify-content-between">
        <button type="button" className="btn btn-outline-secondary btn-sm" onClick={onClose} disabled={busy}>
          Kapat
        </button>
        <div className="d-flex gap-2">
          {phase !== 'done' && (
            <button type="button" className="btn btn-outline-primary btn-sm" disabled={busy} onClick={sendEnvelope}>
              <i className="bi bi-send me-1" />Durumu Kontrol Et & Gönder
            </button>
          )}
          {phase !== 'done' && (
            <button type="button" className="btn btn-success btn-sm" disabled={busy || !params} onClick={startInAppSign}>
              <i className="bi bi-patch-check me-1" />
              {params?.alreadyApproved ? 'Zarfı GİB’e Gönder' : (phase === 'error' ? 'Tekrar Dene' : 'Mali Mühür ile Onayla ve Gönder')}
            </button>
          )}
        </div>
      </div>
    </Modal>
  );
}

export const InvoiceDetail = () => <TenantRequired><InvoiceDetailView /></TenantRequired>;

function InvoiceDetailView() {
  const { id } = useParams();
  const session = useSession();
  const dialogs = useDialogs();
  const toast = useToast();
  const navigate = useNavigate();
  const [sendModalChannels, setSendModalChannels] = useState(null);
  const [efaturaSignOpen, setEfaturaSignOpen] = useState(false);

  const { data, loading, error, reload } = useLoad(async () => {
    const [invoice, history, auditEvents, reports] = await Promise.all([
      api.get(`/v3/api/invoices/${id}`),
      api.get(`/v3/api/invoices/${id}/history`),
      session.can('AuditRead') ? api.get(`/v3/api/audit/events?entityId=${encodeURIComponent(id)}&take=25`).catch(() => []) : Promise.resolve([]),
      api.get(`/v3/api/earsiv-reports?invoiceId=${id}`).then((r) => r.items).catch(() => []),
    ]);
    return { invoice, history, auditEvents, reports };
  }, [id]);

  if (loading && !data) return <Spinner />;
  if (error) return <Card title="Fatura yüklenemedi"><ErrorAlert error={error} /><Link className="btn btn-outline-secondary mt-2" to="/invoices">Faturalara Dön</Link></Card>;

  const { invoice: i, history, auditEvents = [] } = data;
  const d = i.decision;
  const signed = !!i.signedXmlSha256;
  const p = session.permissions;
  const selfApprovalBlocked = p.requireMakerChecker && i.createdBy?.toLowerCase() === p.userId?.toLowerCase()
    && !p.roles.some((r) => (p.selfApprovalRoles || []).includes(r));
  const blocking = (d?.findings || []).filter((f) => f.blocking && f.code !== 'COMPLIANCE-UNAPPROVED-RULES');
  const actions = ACTIONS.filter((a) => a.when(i) && session.can(a.policy)
    && (!a.id.startsWith('portal-') || (p.portalEnabled && session.can('GibPortal')))
    && (!a.id.startsWith('efatura-') || (p.portalEnabled && session.can('GibPortal')))
    && (a.id !== 'release-portal' || !p.portalEnabled)
    && (a.id !== 'import-signed' || !p.portalEnabled)
    && (!INTEGRATOR_ACTIONS.has(a.id) || p.integratorAvailable)
    && !(selfApprovalBlocked && (a.id === 'approve' || a.id === 'reject')));
  const base = `/v3/api/invoices/${i.id}`;
  const portal = `/v3/api/gib-portal/invoices/${i.id}`;
  const efatura = `/v3/api/efatura-portal/invoices/${i.id}`;

  const showHtml = async (content) => dialogs.show('GİB görünümü', <HtmlPreview className="preview-frame" title="Fatura önizleme" html={content} />, 'xl');

  const run = async (action) => {
    switch (action) {
      case 'submit': await api.post(`${base}/submit`); toast('Fatura doğrulandı ve onaya gönderildi.'); break;
      case 'approve': await api.post(`${base}/approve`); toast('Fatura onaylandı.'); break;
      case 'reject': {
        const f = await dialogs.form({ title: 'Faturayı reddet', fields: REASON_FIELD, submitText: 'Reddet', submitVariant: 'danger' });
        if (!f) return;
        await api.post(`${base}/reject`, f); toast('Fatura taslağa geri gönderildi.', 'warning');
        break;
      }
      case 'sign':
        if (!await dialogs.confirm('Yerel E-İmza / XAdES-BES İmzalama', 'Bu işlem faturayı GİB Portal yerine yerel E-İmza / Mali Mühür (veya test ortamında Sandbox) ile XAdES-BES olarak imzalar. GİB Portal üzerinden kesmek için "GİB Portal\'da Düzenle" düğmesini kullanın. Devam edilsin mi?', 'Yerel İmzala')) return;
        try {
          await signInvoiceWithESign(i.id);
          toast('Fatura E-İmza / Mali Mühür (XAdES-BES) ile imzalandı.');
        } catch (signErr) {
          if (['SIGN_CERT_NOT_CONFIGURED', 'SIGN_CERT_NOT_FOUND', 'SIGN_NO_PRIVATE_KEY', 'ESIGN_NOT_CONNECTED'].includes(signErr?.code)) {
            if (await dialogs.confirm('E-İmza / Mali Mühür Bağlı Değil', `${signErr.message} Şimdi E-İmza / Mali Mühür bağlantı sayfasına gitmek ister misiniz?`, 'E-İmza Bağla')) {
              navigate('/settings/certificate');
              return;
            }
          }
          throw signErr;
        }
        break;
      case 'import-signed': {
        const file = await pickFile('.xml,.zip,application/xml,text/xml,application/zip');
        if (!file) return;
        if (file.size > 10 * 1024 * 1024) { toast('Dosya 10 MB sınırını aşıyor.', 'warning'); return; }
        const body = new FormData();
        body.append('file', file);
        await api.upload(`${base}/portal-document`, body); toast('İmzalı portal belgesi doğrulandı ve faturaya bağlandı.');
        break;
      }
      case 'release-portal': {
        const f = await dialogs.form({ title: 'Portal bağını kaldır', body: <p className="small">Fatura onaylı duruma döner. Portaldaki taslağa dokunulmaz; onu GİB portalında kendiniz silin.</p>, fields: REASON_FIELD, submitText: 'Bağı kaldır', submitVariant: 'danger' });
        if (!f) return;
        await api.post(`${base}/portal-document/release`, f); toast('Portal bağı kaldırıldı.', 'warning');
        break;
      }
      case 'portal-draft': {
        const status = await api.get('/v3/api/gib-portal/status');
        if (!status.connected) {
          toast('Önce GİB e-Arşiv Portal’a bağlanın. Bağlantı olmadan ETTN alınamaz.', 'warning');
          navigate('/gib-portal');
          return;
        }
        if (!await dialogs.confirm(
          'GİB e-Arşiv Portal’a Gönder',
          `Fatura GİB e-Arşiv Portal (${status.environment === 'Production' ? 'CANLI' : 'Test'}) üzerine imzasız taslak olarak gönderilecek ve resmî GİB ETTN / belge numarası alınacaktır. Son adımda "GİB ile imzala" ile onaylayabilirsiniz. Devam edilsin mi?`,
          'GİB’e Gönder',
        )) return;
        const checkDraft = () => api.post(`${portal}/draft`);
        try {
          const r = await checkDraft();
          toast(`Fatura GİB e-Arşiv Portal’a imzasız taslak olarak gönderildi (${r.portalDocumentNumber || r.ettn}).`);
        } catch (error) {
          if (error.code !== 'GIB_PORTAL_DRAFT_RECONCILIATION') throw error;
          if (!await dialogs.confirm('GİB taslak durumu', error.message, 'Taslağı tekrar kontrol et')) return;
          try {
            const r = await checkDraft();
            toast(`GİB taslağı hazır: ${r.portalDocumentNumber || r.ettn}`);
          } catch (retryError) {
            if (retryError.code !== 'GIB_PORTAL_DRAFT_RECONCILIATION') throw retryError;
            if (await dialogs.confirm('Taslak henüz doğrulanmadı', retryError.message, 'Portal belgelerini aç')) {
              navigate('/gib-portal/documents');
            }
          }
        }
        break;
      }
      case 'portal-preview': await showHtml(await api.text(`${portal}/html`)); return;
      case 'portal-sms': {
        const r = await api.post(`${portal}/sms`);
        toast(`Onay kodu GİB'e kayıtlı ${r.maskedPhone} numarasına gönderildi (${r.validMinutes} dk).`, 'info');
        return;
      }
      case 'portal-sign': {
        let smsCode = null;
        if (!i.portalReconciliationRequired && i.portalEnvironment === 'Production') {
          const f = await dialogs.form({
            title: 'GİB imza — SMS onayı', submitText: 'İmzala', submitVariant: 'success',
            fields: [{ name: 'smsCode', label: 'SMS kodu', required: true, pattern: '[0-9]{6}', inputmode: 'numeric', autocomplete: 'one-time-code', invalid: '6 haneli kod girin.' }],
          });
          if (!f) return;
          smsCode = f.smsCode;
        } else if (!i.portalReconciliationRequired && !await dialogs.confirm('GİB imza (test portalı)', 'Fatura test portalının imza komutuyla imzalanacak.', 'İmzala', 'success')) {
          return;
        }
        try {
          await api.post(`${portal}/sign`, { smsCode });
          toast('Fatura GİB tarafından imzalandı ve düzenlendi.');
        } finally {
          await reload();
        }
        return;
      }
      case 'portal-delete': {
        const f = await dialogs.form({ title: 'Portal taslağını sil', fields: REASON_FIELD, submitText: 'Sil', submitVariant: 'danger' });
        if (!f) return;
        await api.post(`${portal}/delete-draft`, f); toast('GİB portal taslağı silindi; fatura onaylı duruma döndü.', 'warning');
        break;
      }
      case 'efatura-draft': {
        const status = await api.get('/v3/api/efatura-portal/status');
        if (!status.connected) {
          toast('Önce GİB e-Fatura Portal’a bağlanın.', 'warning');
          navigate('/efatura-portal');
          return;
        }
        if (!await dialogs.confirm('GİB e-Fatura taslağı', `Fatura GİB e-Fatura Portal (${status.environment === 'Production' ? 'CANLI' : 'test'}) üzerinde taslak olarak hazırlanacak ve resmî ETTN ile belge numarası alınacak.`, 'Devam et')) return;
        const r = await api.post(`${efatura}/draft`);
        toast(`GİB e-Fatura taslağı GİB Portal'da oluşturuldu: ${r.portalDocumentNumber || r.ettn}. GİB Portal Belgeleri ekranından ve PDF önizlemeden görebilirsiniz.`);
        break;
      }
      case 'efatura-preview': await showHtml(await api.text(`${efatura}/html`)); return;
      case 'efatura-sign':
        setEfaturaSignOpen(true);
        return;
      case 'efatura-send': {
        await api.post(`${efatura}/send`, {});
        toast('e-Fatura zarflanıp GİB üzerinden gönderildi.');
        break;
      }
      case 'efatura-delete': {
        const f = await dialogs.form({ title: 'e-Fatura portal taslağını sil', fields: REASON_FIELD, submitText: 'Sil', submitVariant: 'danger' });
        if (!f) return;
        await api.post(`${efatura}/delete-draft`, f); toast('GİB e-Fatura taslağı silindi; fatura onaylı duruma döndü.', 'warning');
        break;
      }
      case 'transmit': {
        const result = await api.post(base + '/transmit');
        if (['Delivered', 'Accepted', 'Sent', 'Acknowledged'].includes(result?.status)) toast('Gönderim tamamlandı.');
        else if (['Failed', 'Rejected', 'Cancelled'].includes(result?.status)) toast.error('Gönderim başarısız. İşlem geçmişini kontrol edin.');
        else toast('Gönderim sonucu kesinleşmedi. Durum sorgulayın.', 'warning');
      } break;
      case 'refresh': await api.post(`${base}/refresh-status`); toast('Durum güncellendi.', 'info'); break;
      case 'retry': await api.post(`${base}/retry`); toast('Fatura yeniden kuyruğa alındı.'); break;
      case 'cancel': {
        const f = await dialogs.form({ title: 'e-Arşiv iptali', fields: REASON_FIELD, submitText: 'İptal et', submitVariant: 'danger' });
        if (!f) return;
        await api.post(`${base}/cancel`, f); toast('Fatura iptal edildi.', 'warning');
        break;
      }
      case 'portal-cancel': {
        const f = await dialogs.form({ title: 'GİB iptal talebi', fields: REASON_FIELD, submitText: 'Talep oluştur', submitVariant: 'danger' });
        if (!f) return;
        const r = await api.post(`${portal}/cancel`, f); toast(r.message || 'İptal talebi oluşturuldu.', 'warning');
        break;
      }
      case 'objection': {
        const f = await dialogs.form({
          title: 'İtiraz kaydı', submitText: 'Kaydet', submitVariant: 'dark',
          fields: [
            {
              name: 'method', label: 'Bildirim yöntemi', type: 'select', required: true, value: 'NOTER',
              options: [{ value: 'NOTER', label: 'Noter' }, { value: 'TAAHHUTLU_MEKTUP', label: 'Taahhütlü mektup' }, { value: 'TELGRAF', label: 'Telgraf' }, { value: 'KEP', label: 'KEP' }],
            },
            { name: 'referenceNumber', label: 'İtiraz belge numarası', required: true, help: 'Yevmiye, gönderi veya KEP numarası' },
            { name: 'notificationDate', label: 'Bildirim tarihi', type: 'date', required: true, value: todayIso() },
            ...REASON_FIELD,
          ],
        });
        if (!f) return;
        await api.post(`${base}/objection`, f); toast('İtiraz kaydedildi.', 'info');
        break;
      }
      default: return;
    }
    await reload();
  };

  const showQr = async () => {
    const { blob } = await api.blob(`${base}/qr`);
    const url = URL.createObjectURL(blob);
    try {
      await dialogs.show('GİB karekodu', <div className="text-center"><img className="img-fluid" alt="Fatura karekodu" src={url} /></div>, null);
    } finally {
      URL.revokeObjectURL(url);
    }
  };

  const openSendModal = (initialChannels) => setSendModalChannels(initialChannels);

  const showInvoice = async () => {
    const content = await api.text(`${base}/preview`);
    await dialogs.show('Fatura', <HtmlPreview className="preview-frame" title="Fatura" html={content} />, 'xl');
  };

  const showXml = async () => {
    const xml = await api.text(`${base}/ubl`);
    await dialogs.show('UBL-TR XML Önizleme', (
      <div>
        <div className="d-flex justify-content-end gap-2 mb-2">
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={async () => {
            try { await navigator.clipboard.writeText(xml); toast('XML panoya kopyalandı.'); } catch { }
          }}><i className="bi bi-clipboard me-1" />Kopyala</button>
          <button type="button" className="btn btn-sm btn-primary" onClick={() => download(`${base}/ubl`, `${i.documentNumber || i.draftNumber || i.id}.xml`)}>
            <i className="bi bi-download me-1" />XML İndir
          </button>
        </div>
        <pre className="small font-monospace border rounded p-3 bg-body-tertiary mb-0" style={{ maxHeight: '60vh', overflow: 'auto', whiteSpace: 'pre-wrap' }}>{xml}</pre>
      </div>
    ), 'xl');
  };

  const showPdfPreview = async () => {
    const { blob, source } = await api.blob(`${base}/pdf?_t=${Date.now()}`);
    const isGibDoc = source === 'gib';
    const url = URL.createObjectURL(blob);
    try {
      await dialogs.show(isGibDoc ? 'GİB Fatura PDF Önizleme' : 'Fatura PDF Önizleme', (
        <div>
          <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2">
            {isGibDoc ? (
              <span className="badge text-bg-success"><i className="bi bi-patch-check me-1" />GİB Resmî Belgesi · {i.documentNumber || i.ettn}</span>
            ) : (
              <span className="badge text-bg-warning-subtle text-warning-emphasis border border-warning-subtle">
                <i className="bi bi-info-circle me-1" />Taslak Önizleme (Henüz GİB’e iletilmedi) · {i.documentNumber || i.draftNumber}
              </span>
            )}
            <div className="d-flex gap-2">
              <button type="button" className="btn btn-sm btn-primary" onClick={() => download(`${base}/pdf`, `${i.documentNumber || i.draftNumber || i.id}.pdf`)}>
                <i className="bi bi-download me-1" />PDF İndir
              </button>
              <BusyButton className="btn btn-sm btn-outline-secondary" onClick={printInvoice}>
                <i className="bi bi-printer me-1" />Yazdır
              </BusyButton>
            </div>
          </div>
          <iframe title="Fatura PDF" src={url} style={{ width: '100%', height: '72vh', border: 0 }} />
        </div>
      ), 'xl');
    } finally {
      URL.revokeObjectURL(url);
    }
  };

  const printInvoice = async () => {
    const { blob } = await api.blob(`${base}/pdf?_t=${Date.now()}`);
    const url = URL.createObjectURL(blob);
    const frame = document.createElement('iframe');
    frame.style.position = 'fixed';
    frame.style.right = '0';
    frame.style.bottom = '0';
    frame.style.width = '0';
    frame.style.height = '0';
    frame.style.border = '0';
    frame.src = url;
    document.body.appendChild(frame);
    frame.onload = () => {
      try {
        frame.contentWindow?.focus();
        frame.contentWindow?.print();
      } catch {
        window.open(url, '_blank', 'noopener,noreferrer');
      }
      setTimeout(() => {
        frame.remove();
        URL.revokeObjectURL(url);
      }, 60_000);
    };
    toast('Yazdırma isteği başlatıldı.');
  };

  const share = async () => {
    const external = i.shareable && session.can('InvoiceFullDocument') && session.can('InvoiceRead');
    const panelUrl = new URL(`#/invoices/${i.id}`, window.location.href).href;
    const link = external ? await api.get(`${base}/share-link`) : null;
    const url = link?.url || panelUrl;
    const code = link?.accessCode || i.accessCode;
    const copyText = external && code ? `${url}\nErişim kodu: ${code}` : url;
    try {
      await navigator.clipboard.writeText(copyText);
      toast(external ? `Müşteri bağlantısı ve erişim kodu kopyalandı (${code}).` : 'Fatura panel bağlantısı kopyalandı. Açmak için oturum gerekir.');
      return;
    } catch {
      // Selecting the field also works without the clipboard API.
    }
    await dialogs.show('Fatura bağlantısı', (
      <>
        <p>{external ? 'Müşteriye iletilebilir bağlantı ve yalnızca o faturaya özel 8 haneli erişim kodu.' : 'Panel bağlantısı. Açmak için oturum ve fatura erişim yetkisi gerekir.'}</p>
        <div className="input-group mb-2">
          <input className="form-control font-monospace small" readOnly value={url} aria-label="Fatura URL’si" onFocus={(e) => e.target.select()} />
          <a className="btn btn-primary" href={url} target="_blank" rel="noopener noreferrer"><i className="bi bi-box-arrow-up-right me-1" />Aç</a>
        </div>
        {external && code && (
          <div className="input-group">
            <span className="input-group-text">Erişim kodu</span>
            <input className="form-control font-monospace fw-bold" readOnly value={code} aria-label="Erişim kodu" onFocus={(e) => e.target.select()} />
          </div>
        )}
      </>
    ), 'lg');
  };

  const verify = async () => {
    const v = await api.get(`${base}/evidence/verify`);
    if (v.isValid) toast(`Kanıt paketi doğrulandı (${v.manifestCount} manifest, zincir sağlam).`);
    else toast(`Kanıt bütünlüğü sorunu: ${v.problems.join('; ')}`, 'danger');
  };

  return (
    <>
      <PageHeader
        breadcrumb={[['Faturalar', '/invoices'], [i.documentNumber || i.draftNumber || 'Taslak']]}
        title="Fatura ayrıntısı"
        subtitle={(
          <span className="d-inline-flex flex-wrap gap-2 align-items-center">
            <span>{i.documentNumber || i.draftNumber}</span><DocTypeBadge type={i.documentType} /><span className="fw-semibold text-body">{i.customer.title}</span>
            {isPortal(i) && (
              <span className="badge text-bg-warning">
                <i className="bi bi-bank me-1" />
                {i.documentType === 'EFatura' ? 'GİB e-Fatura Portal' : 'GİB e-Arşiv Portal'}
              </span>
            )}
          </span>
        )}
        actions={(
          <div className="text-end">
            <StatusBadge status={i.status} />
            <div className="small text-body-secondary">Ödenecek</div>
            <div className="fs-3 fw-bold">{fmtMoney(i.totals.payableAmount, i.currency)}</div>
          </div>
        )}
      />

      {i.lastError && (
        <div className="alert alert-warning mb-3" role="alert">
          <div className="fw-semibold mb-2"><i className="bi bi-exclamation-triangle me-2" />Fatura düzenlenemiyor</div>
          <ul className="mb-0 ps-3 d-grid gap-2">
            {parseIssues(i.lastError).map((issue, index) => (
              <li key={index}>
                {issue.title && <strong className="d-block">{issue.title}</strong>}
                <div className="d-flex flex-wrap align-items-baseline gap-2">
                  <span>{issue.message}</span>
                  {issue.code && <code className="small px-2 py-0 rounded border bg-body-tertiary text-nowrap">{issue.code}</code>}
                </div>
                {issue.hint && <span className="d-block small mt-1 opacity-75"><i className="bi bi-lightbulb me-1" />{issue.hint}</span>}
              </li>
            ))}
          </ul>
        </div>
      )}

      <div className="card mb-4" style={i.lastError ? undefined : { marginTop: '-0.85rem' }}>
        <div className="card-body py-2 px-3">
          {(() => {
            const fileNameBase = i.documentNumber || i.draftNumber || i.id;
            const gibVerified = hasOfficialGibEttn(i);
            const formatItems = [];
            if (session.can('InvoiceFullDocument')) {
              formatItems.push(
                { key: 'html-view', label: 'HTML Önizle', icon: 'eye', onClick: showInvoice },
                { key: 'html-dl', label: 'HTML İndir', icon: 'filetype-html', onClick: () => download(`${base}/html`, `${fileNameBase}.html`) },
                { key: 'xml-view', label: 'XML Önizle', icon: 'code-slash', onClick: showXml },
                { key: 'xml-dl', label: 'XML İndir', icon: 'filetype-xml', onClick: () => download(`${base}/ubl`, `${fileNameBase}.xml`) },
              );
            }
            const extraItems = [];
            if (isPortal(i) && p.portalEnabled && session.can('GibPortal')) {
              extraItems.push({ key: 'gib-html', label: 'GİB Portal Görünümü', icon: 'bank', onClick: async () => showHtml(await api.text(`${i.documentType === 'EFatura' ? efatura : portal}/html`)) });
            }
            if (signed && !isPortal(i) && session.can('InvoiceFullDocument')) {
              extraItems.push({ key: 'qr', label: 'Karekod Göster', icon: 'qr-code', onClick: showQr });
            }
            if (signed && session.can('AuditRead')) {
              extraItems.push({ key: 'verify', label: 'Kanıt Doğrula', icon: 'shield-check', onClick: verify });
            }
            if (formatItems.length && extraItems.length) {
              formatItems.push({ key: 'div-extra', divider: true }, ...extraItems);
            } else {
              formatItems.push(...extraItems);
            }

            const primaryActions = actions.filter((a) => !a.secondary);
            const secondaryActions = actions.filter((a) => a.secondary);
            const visibleActions = primaryActions.length > 0 ? primaryActions : actions;
            const overflowActions = primaryActions.length > 0 ? secondaryActions : [];

            return (
              <div className="invoice-actions">
                <section aria-label="Belge ve doğrulama">
                  <h2>Belge ve işlemler</h2>
                  <div className="d-flex flex-wrap gap-2 align-items-center">
                    {session.can('InvoiceFullDocument') && (
                      <>
                        <div className="btn-group btn-group-sm" role="group" aria-label="PDF işlemleri">
                          <BusyButton className="btn btn-primary" onClick={showPdfPreview}>
                            <i className="bi bi-file-earmark-pdf me-1" />PDF Önizle
                          </BusyButton>
                          <BusyButton className="btn btn-outline-primary" title="PDF olarak indir" onClick={() => download(`${base}/pdf`, `${fileNameBase}.pdf`)}>
                            <i className="bi bi-download me-1" />İndir
                          </BusyButton>
                        </div>
                        <BusyButton className="btn btn-sm btn-outline-secondary" onClick={printInvoice}>
                          <i className="bi bi-printer me-1" />Yazdır
                        </BusyButton>
                      </>
                    )}
                    <ActionDropdown label="Biçimler" icon="files" items={formatItems} />
                    {i.status === 'Draft' && session.can('InvoiceCreate') && (
                      <Link className="btn btn-sm btn-outline-warning" to={`/invoices/${i.id}/edit`}>
                        <i className="bi bi-pencil-square me-1" />Düzenle
                      </Link>
                    )}
                    <button type="button" className="btn btn-sm btn-success" title="Müşteriye E-posta veya SMS ile gönder" onClick={() => openSendModal(['Email', 'Sms'])}>
                      <i className="bi bi-send me-1" />Gönder
                    </button>
                    <BusyButton className="btn btn-sm btn-outline-secondary" title="Müşteri bağlantısını ve erişim kodunu kopyala" onClick={share}>
                      <i className="bi bi-link-45deg me-1" />Bağlantı
                    </BusyButton>
                  </div>
                </section>
                <section aria-label="İş akışı" className="invoice-workflow">
                  <h2>İş akışı</h2>
                  <div className="d-flex flex-wrap gap-2 align-items-center">
                    {visibleActions.length > 0 || overflowActions.length > 0 ? (
                      <>
                        {visibleActions.map((a) => (
                          <BusyButton key={a.id} className={`btn btn-sm btn-${a.variant}`} onClick={() => run(a.id)}>
                            <i className={`bi bi-${a.icon} me-1`} />
                            {a.id === 'portal-sign' && i.portalReconciliationRequired ? 'GİB durumunu doğrula' : a.label}
                          </BusyButton>
                        ))}
                        {overflowActions.length > 0 && (
                          <ActionDropdown
                            label="Diğer"
                            icon="three-dots"
                            align="end"
                            items={overflowActions.map((a) => ({
                              key: a.id,
                              label: a.label,
                              icon: a.icon,
                              danger: Boolean(a.danger),
                              onClick: () => run(a.id),
                            }))}
                          />
                        )}
                      </>
                    ) : selfApprovalBlocked && i.status === 'AwaitingApproval' ? (
                      <span className="badge text-bg-warning-subtle text-warning-emphasis border border-warning-subtle py-2 px-2">
                        <i className="bi bi-person-lock me-1" />Farklı onaylayıcı gerekli
                      </span>
                    ) : isPortal(i) ? (
                      <div className="d-inline-flex align-items-center gap-2 flex-wrap">
                        <span className="badge text-bg-success-subtle text-success-emphasis border border-success-subtle py-2 px-2">
                          <i className="bi bi-patch-check me-1" />GİB Portal’a iletildi
                        </span>
                        <Link className="btn btn-sm btn-outline-secondary" to="/gib-portal/documents">
                          <i className="bi bi-bank me-1" />GİB Belgeleri
                        </Link>
                      </div>
                    ) : gibVerified ? (
                      <span className="badge text-bg-success-subtle text-success-emphasis border border-success-subtle py-2 px-2">
                        <i className="bi bi-patch-check me-1" />GİB’e iletildi
                      </span>
                    ) : i.status === 'Signed' ? (
                      <span className="badge text-bg-warning-subtle text-warning-emphasis border border-warning-subtle py-2 px-2">
                        <i className="bi bi-exclamation-triangle me-1" />GİB’e iletilmedi (yerel kayıt)
                      </span>
                    ) : (
                      <span className="badge text-bg-light border text-body-secondary py-2 px-2">
                        <i className="bi bi-check2-circle me-1" />İşlem tamamlandı
                      </span>
                    )}
                  </div>
                </section>
              </div>
            );
          })()}
        </div>
      </div>

      {efaturaSignOpen && (
        <EFaturaSignModal
          invoice={i}
          efaturaBase={efatura}
          onCompleted={async () => {
            setEfaturaSignOpen(false);
            await reload();
          }}
          onClose={() => setEfaturaSignOpen(false)}
          toast={toast}
        />
      )}

      {sendModalChannels && (
        <SendInvoiceModal
          invoice={i}
          base={base}
          initialChannels={sendModalChannels}
          onClose={() => setSendModalChannels(null)}
          toast={toast}
        />
      )}

      <div className="row g-4">
        <div className="col-xl-8 d-flex flex-column gap-4">
          <div className="row g-4">
            <div className="col-md-6"><Party title="Satıcı" party={i.supplier} /></div>
            <div className="col-md-6"><Party title="Alıcı" party={i.customer} showRegistration /></div>
          </div>

          <Card title="Satırlar" icon="list-ul" bodyClass="">
            <div className="table-responsive">
              <table className="table align-middle mb-0">
                <thead><tr><th>#</th><th>Ürün kodu</th><th>Mal / hizmet</th><th className="num">Miktar</th><th className="num">Birim fiyat</th><th className="num">İskonto</th><th className="num">KDV</th><th className="num">Tevkifat</th><th className="num">Tutar</th></tr></thead>
                <tbody>
                  {i.lines.map((l) => (
                    <tr key={l.lineNo}>
                      <td>{l.lineNo}</td>
                      <td>{l.productCode || '—'}</td>
                      <td>{l.name}{l.description && <div className="small text-body-secondary">{l.description}</div>}</td>
                      <td className="num">{fmtNumber(l.quantity)} {UNIT_LABELS[l.unitCode] || l.unitCode}</td>
                      <td className="num">{Number(l.unitPrice).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 16 })} {i.currency === 'TRY' ? '₺' : i.currency}</td>
                      <td className="num">{l.discountAmount ? fmtMoney(l.discountAmount, i.currency) : '—'}</td>
                      <td className="num">%{fmtNumber(l.vatRate)} · {fmtMoney(l.vatAmount, i.currency)}{l.vatExemptionCode && <div className="small">İstisna {l.vatExemptionCode}</div>}</td>
                      <td className="num">{l.withholdingAmount ? `${l.withholdingCode} · ${fmtMoney(l.withholdingAmount, i.currency)}` : '—'}</td>
                      <td className="num">{fmtMoney(l.lineExtensionAmount, i.currency)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="card-body border-top">
              <div className="row justify-content-end">
                <div className="col-md-6">
                  <table className="table table-sm mb-0">
                    <tbody>
                      <tr><th>Mal/hizmet toplamı</th><td className="num">{fmtMoney(i.totals.lineExtensionAmount, i.currency)}</td></tr>
                      <tr><th>Toplam iskonto</th><td className="num">{fmtMoney(i.totals.allowanceTotalAmount, i.currency)}</td></tr>
                      {i.totals.vatSubtotals.map((s) => (
                        <tr key={`${s.percent}-${s.exemptionCode || ''}-${s.taxTypeCode || ''}`}><th className="fw-normal">KDV %{fmtNumber(s.percent)} (matrah {fmtMoney(s.taxableAmount, i.currency)})</th><td className="num">{fmtMoney(s.taxAmount, i.currency)}</td></tr>
                      ))}
                      <tr><th>Vergiler dahil toplam</th><td className="num">{fmtMoney(i.totals.taxInclusiveAmount, i.currency)}</td></tr>
                      {i.totals.withholdingTotal > 0 && <tr><th>KDV tevkifatı</th><td className="num">− {fmtMoney(i.totals.withholdingTotal, i.currency)}</td></tr>}
                      <tr className="table-primary"><th>Ödenecek tutar</th><td className="num fw-bold">{fmtMoney(i.totals.payableAmount, i.currency)}</td></tr>
                    </tbody>
                  </table>
                </div>
              </div>
            </div>
          </Card>

          {blocking.length > 0 && (
            <div className="alert alert-danger mb-0">
              <div className="fw-semibold mb-1"><i className="bi bi-exclamation-octagon me-1" />Düzeltilmesi gerekenler</div>
              <ul className="mb-0 small">{blocking.map((f) => <li key={f.code + f.message}>{f.message}</li>)}</ul>
            </div>
          )}
        </div>

        <div className="col-xl-4 d-flex flex-column gap-4">
          <Card title="Bilgiler" icon="info-circle">
            <dl className="row mb-0 small">
              <dt className="col-6">Belge no</dt><dd className="col-6 mono">{i.documentNumber || '—'}</dd>
              <dt className="col-6">Taslak no</dt><dd className="col-6 mono">{i.draftNumber || '—'}</dd>
              <dt className="col-6">Senaryo / Profil</dt><dd className="col-6 mono">{i.profile || '—'}</dd>
              <dt className="col-6">ETTN</dt>
              <dd className="col-6 mono">
                {hasOfficialGibEttn(i) ? (
                  <>
                    {i.ettn}
                    {isPortal(i) && i.status === 'Signing' && (
                      <span className="d-block text-warning-emphasis small" style={{ fontFamily: 'inherit' }}>
                        {i.documentType === 'EFatura' ? 'GİB e-Fatura Portal taslağı · Mali Mühür onayı bekliyor' : 'GİB e-Arşiv Portal taslağı · İmza bekliyor'}
                      </span>
                    )}
                  </>
                ) : (
                  <span className="text-body-secondary" style={{ fontFamily: 'inherit' }}>
                    —
                    <span className="d-block small">GİB’e iletilmedi (ETTN yalnızca GİB kabulüyle alınır)</span>
                  </span>
                )}
              </dd>
              <dt className="col-6">Düzenleme</dt><dd className="col-6">{fmtDate(i.issueDate)} {String(i.issueTime).slice(0, 8)}</dd>
              <dt className="col-6">Teslim/hizmet</dt><dd className="col-6">{fmtDate(i.deliveryDate) || '—'}</dd>
              <dt className="col-6">Oluşturan</dt><dd className="col-6">{(() => { const a = actorLabel(i.createdBy); return a.integration
                ? <span className="badge text-bg-light border" title={i.createdBy}><i className={`bi bi-${a.icon} me-1`} />{a.label}</span>
                : <span title={i.createdBy}>{a.label}</span>; })()}</dd>
              <dt className="col-6">Onaylayan</dt><dd className="col-6">{i.approvedBy || '—'}</dd>
              <dt className="col-6">İmzalayan</dt><dd className="col-6">{i.signedBy || '—'}</dd>
              <dt className="col-6">Sağlayıcı ref.</dt><dd className="col-6 mono">{i.providerReference || '—'}</dd>
              {i.accessCode && <><dt className="col-6">Erişim kodu</dt><dd className="col-6"><span className="badge text-bg-dark mono user-select-all">{i.accessCode}</span></dd></>}
              {i.orderNumber && <><dt className="col-6">Sipariş</dt><dd className="col-6">{i.orderId ? <Link to={`/orders/${i.orderId}`}>{i.orderNumber}</Link> : i.orderNumber}</dd></>}
              {i.despatchNumber && <><dt className="col-6">İrsaliye</dt><dd className="col-6">{i.despatchNumber}</dd></>}
              {i.deliveryMode && (
                <><dt className="col-6">Teslimat şekli</dt><dd className="col-6">
                  {i.deliveryMode === 'Cargo' ? 'Kargo gönderimi' : i.deliveryMode === 'Physical' ? 'Fiziksel / elden teslim' : i.deliveryMode === 'Digital' ? 'Dijital / hizmet' : i.deliveryMode}
                </dd></>
              )}
              {i.cargoCarrierName && (
                <><dt className="col-6">Kargo firması</dt><dd className="col-6">{i.cargoCarrierName}{i.cargoCarrierTaxId ? <span className="d-block text-body-secondary mono">VKN {i.cargoCarrierTaxId}</span> : ''}</dd></>
              )}
              {(i.cargoTrackingNumber || i.cargoShipmentId) && (
                <><dt className="col-6">Kargo takip no</dt><dd className="col-6 mono">
                  <Link to={i.cargoShipmentId ? `/cargo/shipments/${i.cargoShipmentId}` : '/cargo?tab=shipments'}>
                    {i.cargoTrackingNumber || 'Gönderiyi aç'}
                  </Link>
                </dd></>
              )}
              {signed && <><dt className="col-6">İmzalı XML SHA-256</dt><dd className="col-6 mono">{i.signedXmlSha256.slice(0, 20)}…</dd></>}
            </dl>
            {i.internetSale && (
              <>
                <hr />
                <div className="text-body-secondary small mb-1">İnternet satışı</div>
                <div className="small">{i.internetSale.webAddress || 'Web adresi eksik'}</div>
                <div className="small">{[PAYMENT_METHODS.find(([k]) => k === i.internetSale.paymentMethod)?.[1] || 'Ödeme şekli eksik', i.internetSale.paymentDescription, i.internetSale.paymentAgent, fmtDate(i.internetSale.paymentDate)].filter(Boolean).join(' · ')}</div>
                <div className="small">{[i.internetSale.carrierTitle || 'Taşıyıcı eksik', i.internetSale.carrierTaxId, fmtDate(i.internetSale.shipmentDate)].filter(Boolean).join(' · ')}</div>
              </>
            )}
            {(i.notes || []).length > 0 && (
              <>
                <hr />
                <div className="text-body-secondary small mb-1">Notlar</div>
                {i.notes.map((n, idx) => <div key={`${idx}-${n}`} className="small">{n}</div>)}
              </>
            )}
          </Card>
          {data.reports.length > 0 && <Card title="GİB e-Arşiv raporu" icon="calendar2-check">
            {data.reports.map((r) => (
              <div key={r.id} className="small d-flex flex-wrap justify-content-between gap-2 mb-1">
                <span>{fmtDate(r.periodDate)} · bölüm {r.sectionNo}</span><ReportStatus status={r.status} />
                {(r.lastError || r.gibMessage) && <span className="w-100 text-body-secondary">{r.lastError || r.gibMessage}</span>}
              </div>
            ))}
            <Link className="small" to="/earsiv-reports">Raporları aç</Link>
          </Card>}
          <Card title="Durum geçmişi" icon="clock-history">
            <HistoryTimeline items={history.history} />
            {history.actions.length > 0 && (
              <>
                <h2 className="h6 text-body-secondary mt-3">İptal / itiraz kayıtları</h2>
                {history.actions.map((a) => (
                  <div key={a.id || a.createdAt} className="small border rounded p-2 mb-2">
                    <span className="badge text-bg-dark me-1">{a.kind === 'Cancellation' ? 'İptal' : 'İtiraz'}</span>{a.status}
                    <div>{a.reason}</div>
                    <div className="text-body-secondary">{a.requestedBy} · {fmtDate(a.createdAt)}</div>
                  </div>
                ))}
              </>
            )}
          </Card>
          {auditEvents.length > 0 && (
            <Card title="Denetim kayıtları" icon="shield-check">
              <ul className="list-group list-group-flush small">
                {auditEvents.slice(0, 12).map((ev) => (
                  <li key={ev.sequence} className="list-group-item px-0 d-flex justify-content-between align-items-start gap-2">
                    <div>
                      <div className="fw-semibold">{fmtAuditAction(ev.action)}</div>
                      <div className="text-body-secondary">{ev.userId || fmtActorType(ev.actorType)}{ev.failureReason ? ` | ${ev.failureReason}` : ''}</div>
                    </div>
                    <span className="text-body-secondary text-nowrap">{fmtDate(ev.timestampUtc)}</span>
                  </li>
                ))}
              </ul>
            </Card>
          )}
        </div>
      </div>
    </>
  );
}
