import { HtmlPreview, printHtmlDocument } from '../components/HtmlPreview.jsx';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, todayIso } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, PageHeader, Spinner, useDialogs, useLoad, useToast } from '../components/ui.jsx';

const rangeStart = (n) => {
  const d = new Date(`${todayIso()}T12:00:00+03:00`);
  d.setUTCDate(d.getUTCDate() - Math.max(0, n - 1));
  return d.toISOString().slice(0, 10);
};

const clampRangeDays = (fromIso, toIso, maxDays) => {
  const from = new Date(`${fromIso}T12:00:00Z`);
  const to = new Date(`${toIso}T12:00:00Z`);
  const diff = Math.round((to - from) / 86400000);
  if (diff <= maxDays) return { from: fromIso, to: toIso, clamped: false };
  const clampedFrom = new Date(to.getTime() - maxDays * 86400000);
  return { from: clampedFrom.toISOString().slice(0, 10), to: toIso, clamped: true };
};

const sortDateKey = (value) => {
  const s = String(value || '').trim();
  const dmy = /^(\d{2})[./-](\d{2})[./-](\d{4})/.exec(s);
  if (dmy) return `${dmy[3]}-${dmy[2]}-${dmy[1]}`;
  const ymd = /^(\d{4})[./-](\d{2})[./-](\d{2})/.exec(s);
  if (ymd) return `${ymd[1]}-${ymd[2]}-${ymd[3]}`;
  return s;
};

const pick = (row, ...keys) => keys.map((k) => row?.[k]).find((v) => v !== undefined && v !== null && v !== '');

const shortEttn = (id) => {
  const s = String(id || '').trim();
  return s.length > 16 ? `${s.slice(0, 8)}…${s.slice(-6)}` : (s || '—');
};

const cleanCode = (val) => String(val || '').trim().replaceAll('ı', 'I').replaceAll('i', 'I').toUpperCase();

const splitStatus = (text) => {
  const parts = String(text || '').split(/\s*(?:—|–|\|)\s*/).map((s) => s.trim()).filter(Boolean);
  return { primary: parts[0] || '—', detail: parts.slice(1).join(' · ') };
};

const PAGE_SIZE = 50;

const PRESETS = [
  { label: 'Bugün', days: 1 },
  { label: 'Son 7 gün', days: 7 },
  { label: 'Son 30 gün', days: 30 },
  { label: 'Son 90 gün', days: 90 },
  { label: 'Son 1 yıl', days: 365 },
];

function normalizeEArsivRow(r, direction, seq) {
  const raw = r.raw || r;
  const ettn = r.ettn || pick(raw, 'ettn', 'faturaUuid', 'uuid') || '';
  const docNo = r.documentNumber || pick(raw, 'belgeNumarasi', 'faturaNo') || '—';
  const approval = r.approvalStatus || pick(raw, 'onayDurumu', 'durum');
  const approved = approval === 'Onaylandı' || (direction === 'received' && !approval);
  const amount = pick(raw, 'odenecekTutar', 'toplamTutar', 'tutar');
  const currency = pick(raw, 'paraBirimi') || 'TL';
  return {
    key: `earsiv:${direction}:${ettn || docNo}:${seq}`,
    channel: 'EArsiv',
    direction,
    ettn,
    documentNumber: docNo,
    documentDate: r.documentDate || pick(raw, 'belgeTarihi', 'faturaTarihi') || '—',
    counterpartyTitle: (direction === 'received'
      ? pick(raw, 'saticiUnvanAdSoyad', 'saticiUnvan', 'saticiAdiSoyadi', 'unvan')
      : r.recipientTitle || pick(raw, 'aliciUnvanAdSoyad', 'aliciUnvan', 'unvan')) || '—',
    counterpartyTaxId: (direction === 'received'
      ? pick(raw, 'saticiVknTckn', 'saticiVkn', 'vknTckn')
      : r.recipientTaxId || pick(raw, 'aliciVknTckn', 'vknTckn')) || '',
    status: approval || (direction === 'received' ? 'Düzenlendi' : '—'),
    statusOk: approved,
    meta: amount !== undefined && amount !== null && amount !== '' ? `${amount} ${currency}` : null,
    approved,
    _seq: seq,
    raw,
  };
}

function normalizeEFaturaRow(r, direction, seq) {
  const uuid = r.uuid || pick(r.raw, 'faturaUUID', 'pk_invoiceUuid');
  const status = r.status || (direction === 'received' ? 'Alındı' : 'Gönderildi');
  const statusLower = String(status).toLocaleLowerCase('tr-TR');
  const statusOk = !statusLower.includes('red') && !statusLower.includes('hata') && !statusLower.includes('iptal');
  return {
    key: `efatura:${direction}:${uuid}`,
    channel: 'EFatura',
    direction,
    ettn: uuid,
    documentNumber: r.documentNumber || '—',
    documentDate: r.documentDate || '—',
    counterpartyTitle: r.counterpartyTitle || '—',
    counterpartyTaxId: r.counterpartyTaxId || '',
    status,
    statusOk,
    meta: [cleanCode(r.profileId), cleanCode(r.invoiceType)].filter(Boolean).join(' · ') || null,
    docType: direction === 'received' ? (cleanCode(r.profileId) || 'TEMELFATURA') : (cleanCode(r.invoiceType) || 'SATIS'),
    _seq: seq,
    raw: r.raw || r,
  };
}

function comparePortalRows(a, b) {
  const dateDiff = sortDateKey(b.documentDate).localeCompare(sortDateKey(a.documentDate));
  if (dateDiff !== 0) return dateDiff;
  const noA = a.documentNumber && a.documentNumber !== '—' ? String(a.documentNumber) : '';
  const noB = b.documentNumber && b.documentNumber !== '—' ? String(b.documentNumber) : '';
  if (noA && noB && noA !== noB) {
    const noDiff = noB.localeCompare(noA, undefined, { numeric: true });
    if (noDiff !== 0) return noDiff;
  }
  return (b._seq ?? 0) - (a._seq ?? 0);
}

function ChannelStatusCard({ title, icon, status, connectTo, accentClass }) {
  const connected = Boolean(status?.connected);
  return (
    <div className={`card h-100 ${connected ? 'border-success' : ''}`}>
      <div className="card-body py-3 d-flex justify-content-between align-items-center gap-3 flex-nowrap">
        <div className="d-flex align-items-center gap-3 min-w-0 flex-grow-1">
          <span className={`badge rounded-pill p-2 px-3 flex-shrink-0 ${accentClass}`}>
            <i className={`bi bi-${icon} fs-6`} aria-hidden="true" />
          </span>
          <div className="min-w-0 flex-grow-1">
            <div className="d-flex align-items-center gap-2 flex-wrap">
              <span className="fw-semibold">{title}</span>
              <span className={`badge ${connected ? 'text-bg-success' : 'text-bg-secondary'}`}>
                {connected ? (status.environment === 'Production' ? 'Bağlı · Canlı' : 'Bağlı · Test') : 'Bağlı değil'}
              </span>
            </div>
            <div className="small text-body-secondary text-truncate" title={connected ? `${status.portalTitle || status.portalUserCode} · ${status.portalTaxId || ''}` : undefined}>
              {connected
                ? `${status.portalTitle || status.portalUserCode} · ${status.portalTaxId || ''}`
                : 'Bu kanalın portal belgelerini getirmek için oturum açın.'}
            </div>
            {connected && (status.connectedByName || status.connectedBy || status.connectedAt) && (
              <div className="small text-body-secondary text-truncate">
                Bağlayan: <strong>{status.connectedByName || status.connectedBy || '—'}</strong>
                {status.connectedAt ? ` · ${fmtDate(status.connectedAt)}` : ''}
              </div>
            )}
          </div>
        </div>
        <Link className={`btn btn-sm flex-shrink-0 text-nowrap ${connected ? 'btn-outline-secondary' : 'btn-primary'}`} to={connectTo}>
          <i className={`bi bi-${connected ? 'sliders' : 'plug'} me-1`} aria-hidden="true" />
          {connected ? 'Bağlantıyı yönet' : 'Bağlan'}
        </Link>
      </div>
    </div>
  );
}

function RowActions({ row, dropup, onView, onCopyEttn }) {
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const wrapRef = useRef(null);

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

  if (!row.ettn) return null;

  const baseName = row.documentNumber && row.documentNumber !== '—' ? row.documentNumber : row.ettn;
  const pdfUrl = row.channel === 'EFatura'
    ? `/v3/api/efatura-portal/documents/${row.ettn}/pdf?incoming=${row.direction === 'received'}&type=${encodeURIComponent(row.docType || '')}`
    : `/v3/api/gib-portal/documents/${row.ettn}/download?kind=pdf&approved=${row.approved}`;
  const htmlUrl = row.channel === 'EFatura'
    ? `/v3/api/efatura-portal/documents/${row.ettn}/html?incoming=${row.direction === 'received'}&type=${encodeURIComponent(row.docType || '')}`
    : `/v3/api/gib-portal/documents/${row.ettn}/download?kind=html&approved=${row.approved}`;

  const runDownload = async (url, filename) => {
    setOpen(false);
    setBusy(true);
    try {
      await download(url, filename);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div ref={wrapRef} className={`d-inline-flex align-items-center justify-content-end position-relative ${dropup ? 'dropup' : ''}`}>
      <div className="btn-group btn-group-sm flex-nowrap" role="group" aria-label="Belge işlemleri">
        <BusyButton className="btn btn-outline-primary px-2 text-nowrap" onClick={() => onView(row)}>
          <i className="bi bi-eye me-1" aria-hidden="true" />Görüntüle
        </BusyButton>
        <BusyButton className="btn btn-outline-secondary px-2 text-nowrap" title="GİB Resmî PDF indir" onClick={() => download(pdfUrl, `${baseName}.pdf`)}>
          PDF
        </BusyButton>
        <button
          type="button"
          className="btn btn-outline-secondary px-2 dropdown-toggle"
          title="Diğer biçimler"
          aria-label="Diğer indirme biçimleri"
          aria-expanded={open}
          disabled={busy}
          onClick={() => setOpen((v) => !v)}
        >
          {busy ? <span className="spinner-border spinner-border-sm" role="status" /> : <i className="bi bi-download" aria-hidden="true" />}
        </button>
      </div>
      {open && (
        <ul
          className="dropdown-menu dropdown-menu-end show shadow-sm py-1"
          style={{
            position: 'absolute',
            right: 0,
            ...(dropup ? { bottom: '100%', top: 'auto', marginBottom: '4px' } : { top: '100%', marginTop: '4px' }),
            minWidth: '10.5rem',
            zIndex: 1055,
          }}
        >
          <li>
            <button type="button" className="dropdown-item small py-1" onClick={() => runDownload(htmlUrl, `${baseName}.html`)}>
              <i className="bi bi-filetype-html me-2 text-body-secondary" />HTML indir
            </button>
          </li>
          {row.channel === 'EArsiv' && (
            <>
              <li>
                <button type="button" className="dropdown-item small py-1" onClick={() => runDownload(`/v3/api/gib-portal/documents/${row.ettn}/download?kind=xml&approved=${row.approved}`, `${baseName}.xml`)}>
                  <i className="bi bi-filetype-xml me-2 text-body-secondary" />XML indir
                </button>
              </li>
              <li>
                <button type="button" className="dropdown-item small py-1" onClick={() => runDownload(`/v3/api/gib-portal/documents/${row.ettn}/download?kind=zip&approved=${row.approved}`, `${baseName}.zip`)}>
                  <i className="bi bi-file-earmark-zip me-2 text-body-secondary" />ZIP indir
                </button>
              </li>
            </>
          )}
          <li><hr className="dropdown-divider my-1" /></li>
          <li>
            <button type="button" className="dropdown-item small py-1" onClick={() => { setOpen(false); onCopyEttn(row.ettn); }}>
              <i className="bi bi-clipboard me-2 text-body-secondary" />ETTN kopyala
            </button>
          </li>
        </ul>
      )}
    </div>
  );
}

function GibPdfOrHtmlModalBody({ row, pdfUrl, htmlUrl }) {
  const [mode, setMode] = useState('pdf');
  const [pdfObjUrl, setPdfObjUrl] = useState(null);
  const [htmlContent, setHtmlContent] = useState(null);
  const [loading, setLoading] = useState(true);
  const [fallbackNote, setFallbackNote] = useState(null);
  const [error, setError] = useState(null);

  useEffect(() => {
    let active = true;
    let createdUrl = null;
    (async () => {
      setLoading(true);
      setError(null);
      try {
        const { blob } = await api.blob(`${pdfUrl}${pdfUrl.includes('?') ? '&' : '?'}_t=${Date.now()}`);
        if (!active) return;
        createdUrl = URL.createObjectURL(blob);
        setPdfObjUrl(createdUrl);
        setMode('pdf');
      } catch {
        // PDF dönüştürücü yoksa doğrudan GİB HTML görünümüne düş.
        try {
          const html = await api.text(htmlUrl);
          if (!active) return;
          setHtmlContent(html);
          setFallbackNote('PDF dönüştürme kullanılamadığı için GİB HTML görünümü gösteriliyor.');
          setMode('html');
        } catch (htmlErr) {
          if (active) setError(htmlErr);
        }
      } finally {
        if (active) setLoading(false);
      }
    })();
    return () => {
      active = false;
      if (createdUrl) URL.revokeObjectURL(createdUrl);
    };
  }, [pdfUrl, htmlUrl]);

  const switchToHtml = async () => {
    setMode('html');
    if (htmlContent !== null) return;
    setLoading(true);
    try {
      setHtmlContent(await api.text(htmlUrl));
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const printDoc = async () => {
    if (mode === 'pdf' && pdfObjUrl) {
      const frame = document.createElement('iframe');
      frame.style.position = 'fixed';
      frame.style.right = '0';
      frame.style.bottom = '0';
      frame.style.width = '0';
      frame.style.height = '0';
      frame.style.border = '0';
      frame.src = pdfObjUrl;
      document.body.appendChild(frame);
      frame.onload = () => {
        try { frame.contentWindow?.focus(); frame.contentWindow?.print(); } catch { }
        setTimeout(() => frame.remove(), 60000);
      };
      return;
    }
    const html = htmlContent ?? await api.text(htmlUrl);
    printHtmlDocument(html, row.documentNumber || row.ettn);
  };

  return (
    <div>
      <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2">
        <span className="badge text-bg-success">
          <i className="bi bi-patch-check me-1" />GİB Resmî Belgesi · {row.documentNumber || shortEttn(row.ettn)}
        </span>
        <div className="d-flex flex-wrap gap-2 align-items-center">
          <div className="btn-group btn-group-sm" role="group" aria-label="Görünüm">
            <button type="button" className={`btn ${mode === 'pdf' ? 'btn-primary' : 'btn-outline-secondary'}`} disabled={!pdfObjUrl} onClick={() => setMode('pdf')}>
              GİB PDF
            </button>
            <button type="button" className={`btn ${mode === 'html' ? 'btn-primary' : 'btn-outline-secondary'}`} onClick={switchToHtml}>
              GİB HTML
            </button>
          </div>
          <button type="button" className="btn btn-sm btn-primary" onClick={() => download(pdfUrl, `${row.documentNumber || row.ettn}.pdf`)}>
            <i className="bi bi-filetype-pdf me-1" />PDF İndir
          </button>
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={printDoc}>
            <i className="bi bi-printer me-1" />Yazdır
          </button>
        </div>
      </div>
      {fallbackNote && <div className="alert alert-info small py-1 mb-2">{fallbackNote}</div>}
      <ErrorAlert error={error} />
      {loading ? <Spinner /> : mode === 'pdf' && pdfObjUrl ? (
        <iframe title="GİB Fatura PDF" src={pdfObjUrl} style={{ width: '100%', height: '74vh', border: 0 }} />
      ) : htmlContent ? (
        <HtmlPreview className="preview-frame" title="GİB Belge önizleme" html={htmlContent} style={{ height: '74vh' }} />
      ) : null}
    </div>
  );
}

export function GibDocuments() {
  const { tenant } = useSession();
  return <GibDocumentsView key={tenant?.id} />;
}

function GibDocumentsView() {
  const dialogs = useDialogs();
  const toast = useToast();
  const [searchParams] = useSearchParams();
  const { data: channels, loading, error: statusError, reload } = useLoad(async () => {
    const [earsiv, efatura] = await Promise.all([
      api.get('/v3/api/gib-portal/status').catch(() => ({ connected: false })),
      api.get('/v3/api/efatura-portal/status').catch(() => ({ connected: false })),
    ]);
    return { earsiv, efatura };
  }, []);

  const [channelFilter, setChannelFilter] = useState('all'); // all | earsiv | efatura
  const [tab, setTab] = useState('issued'); // issued | received
  const [range, setRange] = useState({ from: rangeStart(30), to: todayIso() });
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  const [result, setResult] = useState(null);
  const [fetching, setFetching] = useState(false);
  const [channelErrors, setChannelErrors] = useState([]);
  const [rangeNote, setRangeNote] = useState('');
  const requestSeq = useRef(0);

  const eaConnected = Boolean(channels?.earsiv?.connected);
  const efConnected = Boolean(channels?.efatura?.connected);
  const anyConnected = eaConnected || efConnected;

  const load = async (which = tab, activeRange = range, filter = channelFilter) => {
    if (!anyConnected) return;
    const seq = ++requestSeq.current;
    const bust = Date.now();
    setChannelErrors([]);
    setRangeNote('');
    setFetching(true);

    const wantEArsiv = eaConnected && (filter === 'all' || filter === 'earsiv');
    const wantEFatura = efConnected && (filter === 'all' || filter === 'efatura');
    const tasks = [];
    const errs = [];
    let clampedNotice = '';

    if (wantEArsiv) {
      const eaRange = clampRangeDays(activeRange.from, activeRange.to, 30);
      if (eaRange.clamped) {
        clampedNotice = `GİB e-Arşiv Portal en fazla 31 gün desteklediği için e-Arşiv sorgusu ${eaRange.from} – ${eaRange.to} aralığında, e-Fatura sorgusu ise seçili tüm aralıkta çalıştırıldı.`;
      }
      const url = which === 'issued' ? '/v3/api/gib-portal/documents' : '/v3/api/gib-portal/documents/issued-to-me';
      tasks.push(
        api.get(`${url}?from=${eaRange.from}&to=${eaRange.to}&_t=${bust}`)
          .then((rows) => (rows || []).map((r, idx) => normalizeEArsivRow(r, which, idx)))
          .catch((err) => { errs.push(`e-Arşiv: ${err.message || 'Belgeler alınamadı.'}`); return []; })
      );
    }

    if (wantEFatura) {
      const efRange = clampRangeDays(activeRange.from, activeRange.to, 365);
      const url = which === 'issued' ? '/v3/api/efatura-portal/documents' : '/v3/api/efatura-portal/documents/incoming';
      tasks.push(
        api.get(`${url}?from=${efRange.from}&to=${efRange.to}&_t=${bust}`)
          .then((rows) => (rows || []).map((r, idx) => normalizeEFaturaRow(r, which, idx)))
          .catch((err) => { errs.push(`e-Fatura: ${err.message || 'Belgeler alınamadı.'}`); return []; })
      );
    }

    try {
      const parts = await Promise.all(tasks);
      if (seq === requestSeq.current) {
        const merged = parts.flat().sort(comparePortalRows);
        setResult({ tab: which, rows: merged });
        setChannelErrors(errs);
        setRangeNote(clampedNotice);
      }
    } finally {
      if (seq === requestSeq.current) setFetching(false);
    }
  };

  useEffect(() => {
    if (anyConnected) load(tab, range, channelFilter);
  }, [eaConnected, efConnected, tab, channelFilter, searchParams.get('sync')]);

  useEffect(() => {
    setPage(1);
  }, [tab, channelFilter, query, result]);

  const rawRows = result?.tab === tab ? result.rows : null;
  const filteredRows = useMemo(() => {
    if (!rawRows) return null;
    const q = query.trim().toLocaleLowerCase('tr-TR');
    return rawRows.filter((r) => {
      if (channelFilter === 'earsiv' && r.channel !== 'EArsiv') return false;
      if (channelFilter === 'efatura' && r.channel !== 'EFatura') return false;
      if (!q) return true;
      return `${r.documentNumber} ${r.counterpartyTitle} ${r.counterpartyTaxId} ${r.ettn} ${r.status} ${r.meta || ''}`
        .toLocaleLowerCase('tr-TR')
        .includes(q);
    });
  }, [rawRows, channelFilter, query]);

  const totalPages = Math.max(1, Math.ceil((filteredRows?.length || 0) / PAGE_SIZE));
  const safePage = Math.min(page, totalPages);
  const pagedRows = useMemo(() => {
    if (!filteredRows) return null;
    const start = (safePage - 1) * PAGE_SIZE;
    return filteredRows.slice(start, start + PAGE_SIZE);
  }, [filteredRows, safePage]);

  const copyEttn = async (ettn) => {
    if (!ettn) return;
    try {
      await navigator.clipboard.writeText(ettn);
      toast('ETTN panoya kopyalandı.');
    } catch {
      toast(`ETTN: ${ettn}`, 'info');
    }
  };

  const counts = useMemo(() => {
    const list = rawRows || [];
    return {
      total: list.length,
      earsiv: list.filter((r) => r.channel === 'EArsiv').length,
      efatura: list.filter((r) => r.channel === 'EFatura').length,
    };
  }, [rawRows]);

  if (loading) return <Spinner />;
  if (statusError) {
    return (
      <Card title="Portal durumu alınamadı">
        <ErrorAlert error={statusError} />
        <BusyButton onClick={reload}>Tekrar dene</BusyButton>
      </Card>
    );
  }

  const viewDocument = async (row) => {
    const htmlUrl = row.channel === 'EFatura'
      ? `/v3/api/efatura-portal/documents/${row.ettn}/html?incoming=${row.direction === 'received'}&type=${encodeURIComponent(row.docType || '')}`
      : `/v3/api/gib-portal/documents/${row.ettn}/html?approved=${row.approved}`;
    const pdfUrl = row.channel === 'EFatura'
      ? `/v3/api/efatura-portal/documents/${row.ettn}/pdf?incoming=${row.direction === 'received'}&type=${encodeURIComponent(row.docType || '')}`
      : `/v3/api/gib-portal/documents/${row.ettn}/download?kind=pdf&approved=${row.approved}`;
    const title = row.channel === 'EFatura' ? 'GİB e-Fatura PDF Önizleme' : 'GİB e-Arşiv PDF Önizleme';
    await dialogs.show(title, <GibPdfOrHtmlModalBody row={row} pdfUrl={pdfUrl} htmlUrl={htmlUrl} />, 'xl');
  };

  return (
    <>
      <PageHeader
        icon="files"
        title="GİB portal belgeleri"
        subtitle="GİB e-Arşiv ve GİB e-Fatura portallarındaki tüm giden ve gelen belgeleri tek ekrandan görüntüleyin ve kontrol edin."
        actions={(
          <div className="d-flex flex-wrap gap-2">
            <Link className="btn btn-outline-secondary btn-sm" to="/gib-portal"><i className="bi bi-archive me-1" />e-Arşiv girişi</Link>
            <Link className="btn btn-outline-secondary btn-sm" to="/efatura-portal"><i className="bi bi-patch-check me-1" />e-Fatura girişi</Link>
            {anyConnected && <BusyButton className="btn btn-primary btn-sm" onClick={() => load()}><i className="bi bi-arrow-repeat me-1" />Yenile</BusyButton>}
          </div>
        )}
      />

      <div className="row g-3 mb-4">
        <div className="col-lg-6">
          <ChannelStatusCard
            title="GİB e-Arşiv Portal"
            icon="archive"
            status={channels.earsiv}
            connectTo="/gib-portal"
            accentClass="text-bg-info"
          />
        </div>
        <div className="col-lg-6">
          <ChannelStatusCard
            title="GİB e-Fatura Portal"
            icon="patch-check"
            status={channels.efatura}
            connectTo="/efatura-portal"
            accentClass="text-bg-primary"
          />
        </div>
      </div>

      {!anyConnected ? (
        <Card title="Portal bağlantısı gerekli" icon="plug">
          <p className="mb-3 small text-body-secondary">
            GİB portallarındaki belgeleri listelemek ve kontrol etmek için en az bir kanala (e-Arşiv veya e-Fatura) bağlanın. İki kanala birden bağlandığınızda tüm belgeler bu ekranda birleştirilir.
          </p>
          <div className="d-flex flex-wrap gap-2">
            <Link className="btn btn-primary" to="/gib-portal"><i className="bi bi-archive me-1" />e-Arşiv Portal’a bağlan</Link>
            <Link className="btn btn-outline-primary" to="/efatura-portal"><i className="bi bi-patch-check me-1" />e-Fatura Portal’a bağlan</Link>
          </div>
        </Card>
      ) : (
        <Card bodyClass="">
          <div className="card-header bg-body d-flex flex-wrap justify-content-between align-items-center gap-2">
            <ul className="nav nav-tabs card-header-tabs">
              {[
                ['issued', 'Giden / Düzenlenen belgeler', 'box-arrow-up'],
                ['received', 'Gelen / Adıma düzenlenen belgeler', 'box-arrow-in-down'],
              ].map(([key, label, ic]) => (
                <li className="nav-item" key={key}>
                  <button type="button" className={`nav-link ${tab === key ? 'active' : ''}`} onClick={() => { setTab(key); setChannelErrors([]); }}>
                    <i className={`bi bi-${ic} me-1`} aria-hidden="true" />{label}
                  </button>
                </li>
              ))}
            </ul>
            <div className="btn-group btn-group-sm" role="group" aria-label="Kanal filtresi">
              <button type="button" className={`btn ${channelFilter === 'all' ? 'btn-primary' : 'btn-outline-secondary'}`} onClick={() => setChannelFilter('all')}>
                Tümü ({counts.total})
              </button>
              <button type="button" className={`btn ${channelFilter === 'earsiv' ? 'btn-primary' : 'btn-outline-secondary'}`} disabled={!eaConnected} onClick={() => setChannelFilter('earsiv')}>
                e-Arşiv ({counts.earsiv})
              </button>
              <button type="button" className={`btn ${channelFilter === 'efatura' ? 'btn-primary' : 'btn-outline-secondary'}`} disabled={!efConnected} onClick={() => setChannelFilter('efatura')}>
                e-Fatura ({counts.efatura})
              </button>
            </div>
          </div>

          <div className="card-body">
            <div className="row g-2 align-items-end mb-2">
              <div className="col-6 col-md-2">
                <label className="form-label small" htmlFor="g-from">Başlangıç</label>
                <input className="form-control form-control-sm" type="date" id="g-from" value={range.from} max={range.to} onChange={(e) => setRange((r) => ({ ...r, from: e.target.value }))} />
              </div>
              <div className="col-6 col-md-2">
                <label className="form-label small" htmlFor="g-to">Bitiş</label>
                <input className="form-control form-control-sm" type="date" id="g-to" value={range.to} max={todayIso()} onChange={(e) => setRange((r) => ({ ...r, to: e.target.value }))} />
              </div>
              <div className="col-md-3">
                <label className="form-label small" htmlFor="g-search">Hızlı ara</label>
                <input className="form-control form-control-sm" id="g-search" placeholder="Belge no, unvan, VKN, ETTN…" value={query} onChange={(e) => setQuery(e.target.value)} />
              </div>
              <div className="col-md-2 d-grid">
                <BusyButton className="btn btn-primary btn-sm" onClick={() => load()}><i className="bi bi-arrow-repeat me-1" />Belgeleri getir</BusyButton>
              </div>
              <div className="col-md-3 d-flex flex-wrap gap-1 justify-content-md-end">
                {PRESETS.map((p) => {
                  const target = { from: rangeStart(p.days), to: todayIso() };
                  const active = range.from === target.from && range.to === target.to;
                  return (
                    <button key={p.days} type="button" className={`btn btn-sm ${active ? 'btn-primary' : 'btn-outline-secondary'}`}
                      onClick={() => { setRange(target); load(tab, target, channelFilter); }}>
                      {p.label}
                    </button>
                  );
                })}
              </div>
            </div>

            <div className="small text-body-secondary mb-3 d-flex flex-wrap justify-content-between gap-2">
              <span>e-Fatura en fazla 1 yıl, e-Arşiv en fazla 31 gün sorgulanabilir. Bağlı olan tüm kanallar eşzamanlı getirilir.</span>
              {(!eaConnected || !efConnected) && (
                <span>
                  {!eaConnected && <Link to="/gib-portal" className="text-decoration-none me-2">+ e-Arşiv bağla</Link>}
                  {!efConnected && <Link to="/efatura-portal" className="text-decoration-none">+ e-Fatura bağla</Link>}
                </span>
              )}
            </div>

            {rangeNote && (
              <div className="alert alert-info small py-2 mb-3">
                <i className="bi bi-info-circle me-1" />{rangeNote}
              </div>
            )}

            {channelErrors.length > 0 && (
              <div className="alert alert-warning small py-2 mb-3">
                {channelErrors.map((msg) => <div key={msg}><i className="bi bi-exclamation-triangle me-1" />{msg}</div>)}
              </div>
            )}

            {fetching && filteredRows === null ? (
              <Spinner />
            ) : filteredRows === null ? (
              <Empty icon="files">Tarih aralığı seçip “Belgeleri getir”e basın.</Empty>
            ) : filteredRows.length === 0 ? (
              <Empty icon="inbox">Seçili tarih aralığında ve kanal filtresinde belge bulunamadı.</Empty>
            ) : (
              <>
                <div className="w-100">
                  <table className="table table-hover align-middle mb-0 w-100" style={{ tableLayout: 'fixed' }}>
                    <colgroup>
                      <col style={{ width: '82px' }} />
                      <col style={{ width: '17%' }} />
                      <col style={{ width: '96px' }} />
                      <col />
                      <col style={{ width: '150px' }} />
                      <col style={{ width: '17%' }} />
                      <col style={{ width: '196px' }} />
                    </colgroup>
                    <thead>
                      <tr>
                        <th className="text-nowrap">Kanal</th>
                        <th className="text-nowrap">Belge no</th>
                        <th className="text-nowrap">Tarih</th>
                        <th>{tab === 'issued' ? 'Alıcı' : 'Düzenleyen'}</th>
                        <th className="text-nowrap">ETTN / UUID</th>
                        <th>Durum</th>
                        <th className="text-end text-nowrap">İşlemler</th>
                      </tr>
                    </thead>
                    <tbody>
                      {pagedRows.map((row, idx) => (
                        <tr key={row.key}>
                          <td className="text-nowrap">
                            <span className={`badge ${row.channel === 'EFatura' ? 'text-bg-primary' : 'text-bg-info'}`}>
                              {row.channel === 'EFatura' ? 'e-Fatura' : 'e-Arşiv'}
                            </span>
                          </td>
                          <td>
                            <div className="font-monospace fw-semibold text-truncate" title={row.documentNumber}>{row.documentNumber}</div>
                            {row.meta && <div className="small text-body-secondary text-truncate" title={row.meta}>{row.meta}</div>}
                          </td>
                          <td className="small text-nowrap">{row.documentDate}</td>
                          <td>
                            <div className="text-truncate fw-medium" title={row.counterpartyTitle}>{row.counterpartyTitle}</div>
                            {row.counterpartyTaxId && <div className="small text-body-secondary font-monospace text-truncate">{row.counterpartyTaxId}</div>}
                          </td>
                          <td className="text-nowrap">
                            {row.ettn ? (
                              <span className="d-inline-flex align-items-center gap-1 mw-100">
                                <code className="small text-body text-truncate" title={row.ettn}>{shortEttn(row.ettn)}</code>
                                <button type="button" className="btn btn-link btn-sm p-0 text-body-secondary flex-shrink-0" title="ETTN kopyala" aria-label="ETTN kopyala" onClick={() => copyEttn(row.ettn)}>
                                  <i className="bi bi-clipboard" aria-hidden="true" />
                                </button>
                              </span>
                            ) : '—'}
                          </td>
                          <td>
                            {(() => {
                              const st = splitStatus(row.status);
                              return (
                                <div className="d-flex flex-column align-items-start gap-1 min-w-0">
                                  <span className={`badge text-wrap text-start ${row.statusOk ? 'text-bg-success' : 'text-bg-warning'}`}>{st.primary}</span>
                                  {st.detail && <span className="small text-body-secondary lh-sm text-break">{st.detail}</span>}
                                </div>
                              );
                            })()}
                          </td>
                          <td className="text-end text-nowrap">
                            <RowActions
                              row={row}
                              dropup={pagedRows.length > 3 && idx >= pagedRows.length - 2}
                              onView={viewDocument}
                              onCopyEttn={copyEttn}
                            />
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                {totalPages > 1 && (
                  <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 pt-3 mt-2 border-top small">
                    <span className="text-body-secondary">
                      {(safePage - 1) * PAGE_SIZE + 1}–{Math.min(safePage * PAGE_SIZE, filteredRows.length)} / {filteredRows.length.toLocaleString('tr-TR')} belge
                    </span>
                    <div className="btn-group btn-group-sm">
                      <button type="button" className="btn btn-outline-secondary" disabled={safePage <= 1} onClick={() => setPage(1)}>« İlk</button>
                      <button type="button" className="btn btn-outline-secondary" disabled={safePage <= 1} onClick={() => setPage((p) => Math.max(1, p - 1))}>‹ Önceki</button>
                      <span className="btn btn-outline-secondary disabled text-body">Sayfa {safePage} / {totalPages}</span>
                      <button type="button" className="btn btn-outline-secondary" disabled={safePage >= totalPages} onClick={() => setPage((p) => Math.min(totalPages, p + 1))}>Sonraki ›</button>
                      <button type="button" className="btn btn-outline-secondary" disabled={safePage >= totalPages} onClick={() => setPage(totalPages)}>Son »</button>
                    </div>
                  </div>
                )}
              </>
            )}
          </div>
        </Card>
      )}
    </>
  );
}
