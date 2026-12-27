import { useEffect, useEffectEvent, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { api, uuid } from '../api.js';
import { fmtDate, fmtMoney, istanbulNow, round2, todayIso, UNITS } from '../format.js';
import { validateTaxId, ANONYMOUS_TCKN } from '../taxid.js';
import { useSession } from '../session.jsx';
import { LocationPicker, TaxIdInput } from '../components/inputs.jsx';
import { BusyButton, Card, ErrorAlert, PageHeader, Spinner, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const EMPTY_CUSTOMER = {
  taxId: '', title: '', firstName: '', familyName: '', regime: 'NotATaxpayer', taxOffice: '', neighborhood: '', street: '', buildingNumber: '',
  district: '', city: '', postalCode: '', email: '', phone: '',
};

const SALE_NOTES = [['referenceNumber', 'Fatura referans numarası'], ['storeName', 'Mağaza adı']];
export const PAYMENT_METHODS = [
  ['KART', 'Kredi kartı / banka kartı'], ['HAVALE', 'EFT / havale'], ['KAPIDAODEME', 'Kapıda ödeme'], ['ODEMEARACISI', 'Ödeme aracısı'], ['DIGER', 'Diğer'],
];
// GİB raporundaki internet satışı alanları; faturanın üzerindeki satırları sunucu bu bilgilerden yazar.
const SALE_FIELDS = [
  ['webAddress', 'Satış yapılan web adresi', 'text', 300],
  ['paymentMethod', 'Ödeme şekli', 'select'],
  ['paymentDescription', 'Ödeme açıklaması', 'text', 100, (s) => s.paymentMethod === 'DIGER'],
  ['paymentAgent', 'Ödeme aracısı', 'text', 200],
  ['paymentDate', 'Ödeme tarihi', 'date'],
  ['shipmentDate', 'Gönderim tarihi', 'date'],
  ['carrierTitle', 'Taşıyıcı unvanı', 'text', 200],
  ['carrierTaxId', 'Taşıyıcı VKN/TCKN', 'text', 11],
];

const REGIMES = [
  ['NotATaxpayer', 'Nihai tüketici'], ['Bilanco', 'Bilanço esası'], ['IsletmeHesabi', 'İşletme hesabı'], ['BasitUsul', 'Basit usul'], ['SerbestMeslek', 'Serbest meslek'],
];

const newLine = (defaults) => ({
  key: uuid(), productId: '', productCode: '', name: '', description: '', quantity: '1', unitCode: defaults?.unitCode || 'C62', unitPrice: '',
  discountMode: 'amount', discount: '', vatRate: String(defaults?.vatRate ?? 20), vatIncluded: false, vatExemptionCode: '', withholdingCode: '', advanced: false,
});

const INVOICE_TYPE_CODES = [
  ['SATIS', 'Satış Faturası'],
  ['IADE', 'İade Faturası'],
  ['TEVKIFAT', 'Tevkifatlı Fatura'],
  ['ISTISNA', 'İstisna Faturası'],
  ['OZELMATRAH', 'Özel Matrah'],
  ['IHRACKAYITLI', 'İhraç Kayıtlı'],
];

const num = (v) => {
  const n = Number(String(v ?? '').replace(',', '.'));
  return Number.isFinite(n) ? n : 0;
};

function lineAmounts(l, ratios) {
  const gross = round2(num(l.quantity) * num(l.unitPrice));
  const discount = l.discountMode === 'percent' ? round2(gross * Math.min(100, num(l.discount)) / 100) : round2(num(l.discount));
  const rate = num(l.vatRate);
  let net;
  let vat;
  if (l.vatIncluded && rate > 0) {
    const grossIncl = round2(gross - discount);
    const divisor = 1 + (rate / 100);
    net = round2(grossIncl / divisor);
    vat = round2(grossIncl - net);
  } else {
    net = round2(gross - discount);
    vat = round2(net * rate / 100);
  }
  let withholding = 0;
  if (l.withholdingCode && ratios[l.withholdingCode]) {
    const [a, b] = ratios[l.withholdingCode].split('/').map(Number);
    withholding = round2(vat * a / b);
  }
  return { gross, discount, net, vat, withholding };
}

function Clock() {
  const [now, setNow] = useState(istanbulNow());
  useEffect(() => {
    const t = setInterval(() => setNow(istanbulNow()), 1000);
    return () => clearInterval(t);
  }, []);
  return <span className="font-monospace">{fmtDate(now.date)} {now.time}</span>;
}

export const InvoiceForm = () => <TenantRequired><InvoiceFormView /></TenantRequired>;

function InvoiceFormView() {
  const { id: editId } = useParams();
  const isEdit = Boolean(editId);
  const lookupRequest = useRef(null);
  const session = useSession();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const toast = useToast();
  const formRef = useRef(null);
  const submission = useRef(false);
  const autoFilledTitle = useRef(false);
  const idempotencyKey = useMemo(() => uuid(), []);

  const { data: refs, error: referenceError, reload: reloadReferences } = useLoad(async () => {
    const [defs, settings, products, customers, carriers, orders, shipments, existing] = await Promise.all([
      api.get('/v3/api/compliance/tax-definitions'),
      api.get('/v3/api/settings'),
      api.get('/v3/api/products?activeOnly=true').catch(() => []),
      api.get('/v3/api/customers?take=2000').catch(() => []),
      api.get('/v3/api/cargo/carriers').catch(() => []),
      api.get('/v3/api/orders').catch(() => []),
      api.get('/v3/api/cargo/shipments').catch(() => []),
      editId ? api.get(`/v3/api/invoices/${editId}`) : Promise.resolve(null),
    ]);
    return { defs, settings, products, customers, carriers, orders, shipments, existing };
  }, [editId]);

  const [customer, setCustomer] = useState(EMPTY_CUSTOMER);
  const [card, setCard] = useState({ save: true, isEFatura: false });
  const [doc, setDoc] = useState({ deliveryDate: todayIso(), profile: 'TEMELFATURA', typeCode: searchParams.get('typeCode') || 'SATIS', currency: 'TRY', exchangeRate: '', orderNumber: '', despatchNumber: '', despatchRequired: false });
  const [shipping, setShipping] = useState({ orderId: '', cargoShipmentId: '', deliveryMode: '', carrierCode: '', carrierName: '', carrierTaxId: '', trackingNumber: '', createShipment: false });
  const [lines, setLines] = useState(null);
  const [notes, setNotes] = useState({ selected: [], banks: [], free: '' });
  const [sale, setSale] = useState({});
  const [alias, setAlias] = useState('');
  const [lookupInfo, setLookupInfo] = useState(null);
  const [customerSearch, setCustomerSearch] = useState('');
  const [taxOffices, setTaxOffices] = useState([]);
  const [validated, setValidated] = useState(false);
  const [error, setError] = useState(null);
  const [checkingTaxId, setCheckingTaxId] = useState(false);
  const autoLookup = useEffectEvent(() => lookup().catch(toast.error));
  const ready = Boolean(refs && lines);

  useEffect(() => {
    if (!ready || lookupInfo || customer.taxId === ANONYMOUS_TCKN || validateTaxId(customer.taxId)) return undefined;
    const timer = setTimeout(() => autoLookup(), 450);
    return () => clearTimeout(timer);
  }, [ready, customer.taxId, lookupInfo]);

  useEffect(() => () => lookupRequest.current?.controller.abort(), []);

  useEffect(() => {
    if (!refs) return;
    if (refs.existing) {
      const ex = refs.existing;
      if (ex.status !== 'Draft') {
        setError({ message: 'Yalnızca taslak (Draft) durumundaki faturalar düzenlenebilir.' });
      }
      const c = ex.customer || {};
      setCustomer({
        taxId: c.taxId || '', natural: c.kind === 'NaturalPerson',
        title: c.title || '',
        firstName: c.firstName || '',
        familyName: c.familyName || '',
        regime: c.regime || 'NotATaxpayer',
        taxOffice: c.taxOffice || '',
        neighborhood: c.neighborhood || '',
        street: c.street || '',
        buildingNumber: c.buildingNumber || '',
        district: c.district || '',
        city: c.city || '',
        postalCode: c.postalCode || '',
        email: c.email || '',
        phone: c.phone || '',
      });
      setCard({ save: false, isEFatura: Boolean(c.isEFaturaRegistered || ex.documentType === 'EFatura') });
      setLookupInfo(null);
      setAlias(c.alias || '');
      setDoc({
        deliveryDate: ex.deliveryDate || todayIso(),
        profile: ex.profile === 'TICARIFATURA' ? 'TICARIFATURA' : 'TEMELFATURA',
        typeCode: ex.typeCode || 'SATIS',
        currency: ex.currency || 'TRY',
        exchangeRate: ex.exchangeRate != null ? String(ex.exchangeRate) : '',
        orderNumber: ex.orderNumber || '',
        despatchNumber: ex.despatchNumber || '',
        despatchRequired: Boolean(ex.despatchRequired),
        despatchDate: ex.despatchDate || '',
        issueDate: ex.issueDate,
      });
      setShipping({
        orderId: ex.orderId || '',
        cargoShipmentId: ex.cargoShipmentId || '',
        deliveryMode: ex.deliveryMode || '',
        carrierCode: ex.cargoCarrierCode || '',
        carrierName: ex.cargoCarrierName || '',
        carrierTaxId: ex.cargoCarrierTaxId || '',
        trackingNumber: ex.cargoTrackingNumber || '',
        createShipment: false,
      });
      setLines((ex.lines || []).map((l) => ({
        key: uuid(),
        productId: '',
        productCode: l.productCode || '',
        name: l.name || '',
        description: l.description || '',
        quantity: String(l.quantity ?? 1),
        unitCode: l.unitCode || 'C62',
        unitPrice: String(l.vatIncludedUnitPrice ?? l.unitPrice ?? 0),
        discountMode: 'amount',
        discount: String(l.vatIncludedDiscount ?? l.discountAmount ?? 0),
        vatRate: String(Number(l.vatRate ?? 20)),
        vatIncluded: l.vatIncludedUnitPrice != null || Boolean(l.vatIncluded),
        vatExemptionCode: l.vatExemptionCode || '',
        withholdingCode: l.withholdingCode || '',
        advanced: Boolean(l.vatExemptionCode || l.withholdingCode || l.description),
      })));
      setSale(ex.internetSale ? { ...ex.internetSale, internet: true } : {});
      const automatic = new Set(['Teslimat şekli: Fiziksel / Elden teslimat']);
      if (ex.cargoTrackingNumber) automatic.add('Kargo takip no: ' + ex.cargoTrackingNumber.trim());
      if (ex.cargoCarrierName) automatic.add('Kargo firması: ' + ex.cargoCarrierName + (ex.cargoCarrierTaxId ? ' (VKN: ' + ex.cargoCarrierTaxId + ')' : ''));
      setNotes({ selected: [], banks: [], free: (ex.notes || []).filter((n) => !automatic.has(n)).join('\n') });
      return;
    }
    const d = refs.settings.defaults || {};
    setDoc((x) => ({ ...x, profile: d.profile || 'TEMELFATURA', currency: d.currency || 'TRY' }));
    setLines([newLine(d)]);
    setCard((c) => ({ ...c, save: d.saveCustomer !== false }));
    setNotes({
      selected: refs.settings.noteTemplates.filter((n) => n.autoAdd).map((n) => n.id),
      banks: refs.settings.bankAccounts.filter((b) => b.addToNotes).map((b) => b.id),
      free: '',
    });
  }, [refs]);

  useEffect(() => {
    if (!customer.city) {
      setTaxOffices([]);
      return undefined;
    }
    let cancelled = false;
    api.get(`/v3/api/tax-offices?q=${encodeURIComponent(customer.city)}&take=100`)
      .then((rows) => !cancelled && setTaxOffices([...new Set(rows.map((r) => r.data.name.replace(/ Vergi Dairesi Müdürlüğü$/, '')))]))
      .catch(() => !cancelled && setTaxOffices([]));
    return () => { cancelled = true; };
  }, [customer.city]);

  const cancelLookup = () => {
    lookupRequest.current?.controller.abort();
    lookupRequest.current = null;
    setCheckingTaxId(false);
  };

  const applyPreOrder = useEffectEvent((orderId) => {
    applyOrderSelection(orderId);
  });

  useEffect(() => {
    const preOrderId = searchParams.get('orderId');
    if (!ready || !preOrderId) return;
    if ((refs?.orders || []).some((o) => o.id === preOrderId) && shipping.orderId !== preOrderId) {
      applyPreOrder(preOrderId);
    }
  }, [ready, searchParams]);

  const ratios = useMemo(() => Object.fromEntries((refs?.defs.withholdings || []).map((w) => [w.code, w.ratio])), [refs]);
  const totals = useMemo(() => {
    const t = { net: 0, discount: 0, vat: 0, withholding: 0, byRate: {}, perLine: {} };
    (lines || []).forEach((l) => {
      const a = lineAmounts(l, ratios);
      t.net += a.net; t.discount += a.discount; t.vat += a.vat; t.withholding += a.withholding;
      t.byRate[l.vatRate] = (t.byRate[l.vatRate] || 0) + a.vat;
      t.perLine[l.key] = a;
    });
    return t;
  }, [lines, ratios]);

  if (referenceError) return <Card title="Fatura ayarları yüklenemedi">
    <ErrorAlert error={referenceError} />
    <button className="btn btn-primary" onClick={reloadReferences}>Tekrar dene</button>
  </Card>;
  if (!refs || !lines) return <Spinner />;

  const { defs, settings, products, customers, carriers = [], orders = [], shipments = [] } = refs;
  const openOrders = orders.filter((o) => !o.invoiceId && o.status !== 'Cancelled' && o.status !== 'Returned');

  const pickCarrier = (code) => {
    const found = carriers.find((c) => c.code === code);
    if (!found) {
      setShipping((s) => ({ ...s, carrierCode: '', carrierName: '', carrierTaxId: '' }));
      return;
    }
    setShipping((s) => ({
      ...s,
      deliveryMode: 'Cargo',
      carrierCode: found.code,
      carrierName: found.legalTitle || found.brandName,
      carrierTaxId: found.taxId || '',
    }));
    setSale((prev) => ({
      ...prev,
      carrierTitle: found.legalTitle || found.brandName,
      carrierTaxId: found.taxId || prev.carrierTaxId || '',
      shipmentDate: prev.shipmentDate || todayIso(),
    }));
  };

  function applyOrderSelection(orderId) {
    const o = orders.find((x) => x.id === orderId);
    if (!o) {
      setShipping((s) => ({ ...s, orderId: '', cargoShipmentId: '' }));
      return;
    }
    const addr = o.billingAddress || o.shippingAddress || {};
    const taxId = (o.customerTaxId || '').trim() || ANONYMOUS_TCKN;
    cancelLookup();
    setCustomer({
      taxId,
      title: o.customerTitle || '',
      firstName: '',
      familyName: '',
      regime: taxId.length === 10 ? 'Bilanco' : 'NotATaxpayer',
      taxOffice: '',
      neighborhood: '',
      street: addr.address || '',
      buildingNumber: '',
      district: addr.district || '',
      city: addr.city || 'İstanbul',
      postalCode: addr.postalCode || '',
      email: o.customerEmail || '',
      phone: o.customerPhone || '',
    });
    setAlias('');
    if (taxId === ANONYMOUS_TCKN) {
      setLookupInfo({ inSystem: false, isEFatura: false });
    } else {
      setLookupInfo(null);
    }
    setDoc((d) => ({ ...d, orderNumber: o.orderNumber || d.orderNumber, currency: o.currency || 'TRY' }));

    const orderLines = (o.items || []).map((it) => ({
      ...newLine(settings.defaults),
      productCode: it.productCode || '',
      name: it.name || 'Sipariş Kalemi',
      quantity: String(it.quantity || 1),
      unitCode: it.unitCode || 'C62',
      unitPrice: String(it.unitPrice || 0),
      discountMode: 'amount',
      discount: String(it.discountAmount || 0),
      vatRate: String(Number(it.vatRate ?? 20)),
    }));
    if (Number(o.shippingCost) > 0) {
      orderLines.push({
        ...newLine(settings.defaults),
        productCode: 'KARGO',
        name: 'Kargo / Teslimat Hizmeti',
        quantity: '1',
        unitCode: 'C62',
        unitPrice: String(o.shippingCost),
        vatRate: '20',
        vatIncluded: true,
      });
    }
    if (orderLines.length > 0) setLines(orderLines);

    const ship = o.cargoShipmentId ? shipments.find((s) => s.id === o.cargoShipmentId) : null;
    const seedCarrier = ship ? carriers.find((c) => c.code === ship.carrierCode) : null;
    setShipping((s) => ({
      ...s,
      orderId: o.id,
      cargoShipmentId: ship?.id || '',
      deliveryMode: ship ? 'Cargo' : (s.deliveryMode || 'Physical'),
      carrierCode: ship?.carrierCode || s.carrierCode,
      carrierName: ship?.carrierName || seedCarrier?.legalTitle || s.carrierName,
      carrierTaxId: seedCarrier?.taxId || s.carrierTaxId,
      trackingNumber: ship?.trackingNumber || '',
      createShipment: ship ? false : s.createShipment,
    }));
    setSale((prev) => ({
      ...prev,
      referenceNumber: o.orderNumber || prev.referenceNumber || '',
      storeName: o.storeName || prev.storeName || '',
      internet: prev.internet || Boolean(o.storeName),
      carrierTitle: ship?.carrierName || seedCarrier?.legalTitle || prev.carrierTitle || '',
      carrierTaxId: seedCarrier?.taxId || prev.carrierTaxId || '',
    }));
  }

  const consumer = !customer.taxId || customer.taxId === ANONYMOUS_TCKN;
  const isSandbox = !consumer && lookupInfo?.source === 'Sandbox';
  const docType = consumer
    ? 'EArsiv'
    : isSandbox
      ? (card.isEFatura ? 'EFatura' : 'EArsiv')
      : (lookupInfo?.documentType || 'Undetermined');
  const cur = doc.currency;
  const dueDays = settings.defaults?.paymentDueDays;
  const applyCustomer = (c, fromLookup = false) => {
    if (!fromLookup) {
      cancelLookup();
    }
    setCustomer({
      taxId: c.taxId, natural: !!c.firstName && !!c.familyName, title: c.title || '', firstName: c.firstName || '', familyName: c.familyName || '', regime: c.regime || 'NotATaxpayer',
      taxOffice: c.taxOffice || '', neighborhood: c.neighborhoodName || '', street: c.street || '', buildingNumber: c.buildingNumber || '',
      district: c.districtName || '', city: c.provinceName || '', postalCode: c.postalCode || '', email: c.email || '', phone: c.phone || '',
    });
    setCard((x) => ({ ...x, isEFatura: Boolean(c.isEFaturaRegistered) }));
    autoFilledTitle.current = true;
    if (!fromLookup) { setAlias(c.eFaturaAlias || ''); setLookupInfo(null); }
  };

  const setC = (name) => (e) => setCustomer((c) => ({ ...c, [name]: e.target.value }));
  const setD = (name) => (e) => setDoc((d) => ({ ...d, [name]: e.target.type === 'checkbox' ? e.target.checked : e.target.value }));
  const setL = (key, patch) => setLines((ls) => ls.map((l) => {
    if (l.key !== key) return l;
    const next = { ...l, ...patch };
    if ('vatRate' in patch && patch.vatRate !== '0') next.vatExemptionCode = '';
    if ('vatRate' in patch && patch.vatRate === '0') next.advanced = true;
    return next;
  }));

  const pickProduct = (key, productId) => {
    const p = products.find((x) => x.id === productId);
    if (!p) {
      setL(key, { productId: '' });
      return;
    }
    setL(key, {
      productId, productCode: p.code || '', name: p.name, description: p.description || '', unitCode: p.unitCode, unitPrice: String(p.unitPrice), vatRate: String(Number(p.vatRate)),
      vatExemptionCode: p.vatExemptionCode || '', withholdingCode: p.withholdingCode || '', advanced: !!(p.vatExemptionCode || p.withholdingCode),
    });
  };

  const lookup = async () => {
    const taxId = customer.taxId;
    if (taxId === ANONYMOUS_TCKN) {
      setLookupInfo({ error: 'Nihai tüketici (11111111111) için sorgu yapılmaz; belge e-Arşiv olarak kesilir.' });
      return;
    }
    const problem = validateTaxId(taxId);
    if (problem) {
      setLookupInfo({ error: problem });
      return;
    }
    if (lookupRequest.current?.taxId === taxId) return;
    cancelLookup();
    const request = { taxId, controller: new AbortController() };
    const options = { signal: request.controller.signal };
    lookupRequest.current = request;
    setCheckingTaxId(true);
    try {
      const info = await api.get(`/v3/api/taxpayers/${taxId}`, options);
      if (lookupRequest.current !== request) return;
      let resolvedTitle = false;
      if (!isEdit) {
        if (info.customer) {
          applyCustomer(info.customer, true);
          resolvedTitle = Boolean(info.customer.title);
        } else if (info.title) {
          setCustomer((c) => c.taxId !== taxId ? c : ({ ...c, title: info.title }));
          autoFilledTitle.current = true;
          resolvedTitle = true;
        }
      }
      if (info.source === 'Sandbox') {
        const keepExisting = isEdit && refs.existing?.customer?.taxId === taxId
          ? Boolean(refs.existing.customer.isEFaturaRegistered || refs.existing.documentType === 'EFatura')
          : Boolean(info.isEFaturaRegistered);
        setCard((x) => ({ ...x, isEFatura: keepExisting }));
      } else {
        setCard((x) => ({ ...x, isEFatura: Boolean(info.isEFaturaRegistered) }));
      }
      const aliases = info.aliases || [];
      setAlias((previous) => aliases.length === 1 ? aliases[0] : aliases.includes(previous) ? previous : '');
      const result = { inSystem: info.inSystem, isEFatura: info.isEFaturaRegistered, documentType: info.documentType, aliases, source: info.source, asOf: info.asOf, title: info.title };
      if (info.documentType === 'Undetermined') result.error = 'Firmanın belge kanalını ve kayıt durumunu kontrol edin.';
      if (!isEdit && !resolvedTitle && session.permissions.portalEnabled && session.can('GibPortal')) {
        const status = await api.get('/v3/api/gib-portal/status', options).catch(() => null);
        if (lookupRequest.current !== request) return;
        if (status?.connected) {
          const r = await api.get(`/v3/api/gib-portal/recipients/${taxId}`, options).catch(() => null);
          if (lookupRequest.current !== request) return;
          if (r?.found) {
            const gibTitle = r.title || [r.firstName, r.lastName].filter(Boolean).join(' ');
            setCustomer((c) => c.taxId !== taxId ? c : ({
              ...c,
              title: gibTitle || c.title,
              firstName: r.firstName || c.firstName,
              familyName: r.lastName || c.familyName,
              taxOffice: r.taxOffice || c.taxOffice,
            }));
            if (gibTitle) autoFilledTitle.current = true;
            result.gib = 'found';
          } else {
            result.gib = 'notFound';
          }
        }
      }
      setLookupInfo({ ...result });
    } catch (error) {
      if (lookupRequest.current === request && error.code !== 'ABORTED') {
        setLookupInfo({ error: error.message || 'Mükellefiyet doğrulanamadı. Tekrar sorgulayın.' });
        setAlias('');
      }
    } finally {
      if (lookupRequest.current === request) {
        lookupRequest.current = null;
        setCheckingTaxId(false);
      }
    }
  };

  const notesList = (() => {
    const list = [];
    if (docType === 'EArsiv') {
      SALE_NOTES.forEach(([key, label]) => {
        if (sale[key]?.trim()) list.push(`${label}: ${sale[key].trim()}`);
      });
    }
    if (shipping.deliveryMode === 'Cargo') {
      if (shipping.carrierName && !(docType === 'EArsiv' && sale.internet && sale.carrierTitle?.trim())) {
        list.push(`Kargo firması: ${shipping.carrierName}${shipping.carrierTaxId ? ` (VKN: ${shipping.carrierTaxId})` : ''}`);
      }
      if (shipping.trackingNumber?.trim()) list.push(`Kargo takip no: ${shipping.trackingNumber.trim()}`);
    } else if (shipping.deliveryMode === 'Physical') {
      list.push('Teslimat şekli: Fiziksel / Elden teslimat');
    }
    settings.noteTemplates.filter((n) => notes.selected.includes(n.id)).forEach((n) => list.push(n.text));
    settings.bankAccounts.filter((b) => notes.banks.includes(b.id)).forEach((b) => {
      const fields = [b.bankName, b.branch || '—', b.iban, b.currency].map((value) => value.replaceAll('|', '/'));
      list.push(`Banka hesabı: ${fields.join(' | ')}`);
      if (b.accountHolder) list.push(`Hesap sahibi: ${b.accountHolder}`);
    });
    if (dueDays && !notes.free.split('\n').some((n) => n.startsWith('Son ödeme tarihi: '))) {
      const d = new Date(`${doc.issueDate || todayIso()}T12:00:00+03:00`);
      d.setDate(d.getDate() + Number(dueDays));
      list.push(`Son ödeme tarihi: ${fmtDate(d.toISOString().slice(0, 10))}`);
    }
    notes.free.split('\n').map((n) => n.trim()).filter(Boolean).forEach((n) => list.push(n));
    return [...new Set(list)];
  })();

  const submit = async () => {
    setValidated(true);
    const problems = [];
    const taxIdValue = customer.taxId || ANONYMOUS_TCKN;
    const taxProblem = validateTaxId(taxIdValue);
    if (taxProblem) problems.push(taxProblem);
    if (!consumer && !taxProblem && (checkingTaxId || docType === 'Undetermined' || lookupInfo?.error)) {
      problems.push('VKN veya TCKN sorgusunun tamamlanmasını bekleyin. Gerekirse Sorgula düğmesini kullanın.');
    }
    if (!consumer && lookupInfo?.aliases?.length > 1 && !alias) problems.push('e-Fatura posta kutusunu seçin.');
    if (!formRef.current.reportValidity()) problems.push('İşaretli alanı kontrol edin.');
    if (lines.some((l) => num(l.quantity) <= 0)) problems.push('Miktar sıfırdan büyük olmalıdır.');
    if (lines.some((l) => totals.perLine[l.key].net < 0)) problems.push('İskonto satır tutarını aşamaz.');
    if (problems.length) {
      setError({ message: 'Eksik veya hatalı alanlar var.', details: problems });
      window.scrollTo({ top: 0, behavior: 'smooth' });
      return;
    }

    const trim = (v) => (v || '').trim() || null;
    const taxId = taxIdValue;
    const anonymousBuyer = taxId === ANONYMOUS_TCKN;
    const body = {
      deliveryDate: doc.deliveryDate || null,
      profile: docType === 'EFatura' ? (doc.profile === 'TICARIFATURA' ? doc.profile : 'TEMELFATURA') : 'EARSIVFATURA',
      typeCode: doc.typeCode || 'SATIS',
      currency: doc.currency,
      exchangeRate: doc.currency === 'TRY' ? null : num(doc.exchangeRate),
      customer: {
        taxId,
        alias: docType === 'EFatura' ? trim(alias) : null,
        kind: taxId.length === 11 || customer.natural ? 'NaturalPerson' : 'LegalEntity',
        regime: customer.regime,
        title: customer.title.trim(),
        firstName: trim(customer.firstName),
        familyName: trim(customer.familyName),
        taxOffice: trim(customer.taxOffice),
        neighborhood: trim(customer.neighborhood),
        street: trim(customer.street),
        buildingNumber: trim(customer.buildingNumber),
        district: trim(customer.district),
        city: customer.city.trim(),
        postalCode: trim(customer.postalCode),
        email: trim(customer.email),
        phone: trim(customer.phone),
      },
      lines: lines.map((l) => ({
        productCode: trim(l.productCode),
        name: l.name.trim(),
        description: trim(l.description),
        quantity: num(l.quantity),
        unitCode: l.unitCode,
        unitPrice: num(l.unitPrice),
        discountAmount: totals.perLine[l.key].discount,
        vatRate: num(l.vatRate),
        vatIncluded: Boolean(l.vatIncluded),
        vatExemptionCode: l.vatExemptionCode || null,
        withholdingCode: l.withholdingCode || null,
      })),
      notes: notesList,
      internetSale: docType === 'EArsiv' && sale.internet
        ? Object.fromEntries(SALE_FIELDS.map(([key, , , , when]) => [key, (!when || when(sale)) ? trim(sale[key]) : null]))
        : null,
      orderNumber: trim(doc.orderNumber),
      orderId: shipping.orderId || null,
      cargoShipmentId: shipping.cargoShipmentId || null,
      deliveryMode: trim(shipping.deliveryMode),
      cargoCarrierCode: shipping.deliveryMode === 'Cargo' ? trim(shipping.carrierCode) : null,
      cargoCarrierName: shipping.deliveryMode === 'Cargo' ? trim(shipping.carrierName) : null,
      cargoCarrierTaxId: shipping.deliveryMode === 'Cargo' ? trim(shipping.carrierTaxId) : null,
      cargoTrackingNumber: shipping.deliveryMode === 'Cargo' ? trim(shipping.trackingNumber) : null,
      createCargoShipment: !isEdit && shipping.deliveryMode === 'Cargo' && Boolean(shipping.createShipment) && !shipping.cargoShipmentId,
      despatchNumber: trim(doc.despatchNumber),
      despatchRequired: doc.despatchRequired,
      despatchDate: doc.despatchDate || null,
      saveCustomer: card.save && !anonymousBuyer,
      customerIsEFaturaRegistered: !anonymousBuyer && isSandbox ? Boolean(card.isEFatura) : null,
      expectedUpdatedAt: isEdit ? refs.existing?.updatedAt : null,
    };

    if (submission.current) return;
    submission.current = true;
    try {
      const saved = isEdit
        ? await api.put(`/v3/api/invoices/${editId}`, body)
        : await api.post('/v3/api/invoices', body, { headers: { 'Idempotency-Key': idempotencyKey } });
      toast(isEdit
        ? `${saved.draftNumber || 'Taslak'} güncellendi.`
        : `${saved.draftNumber || 'Taslak'} oluşturuldu (${saved.documentType === 'EFatura' ? 'e-Fatura' : 'e-Arşiv'}).`);
      navigate(`/invoices/${saved.id}`);
    } catch (err) {
      setError(err);
      window.scrollTo({ top: 0, behavior: 'smooth' });
    } finally {
      submission.current = false;
    }
  };

  const filteredCustomers = customerSearch.trim()
    ? customers.filter((c) => `${c.title} ${c.taxId}`.toLocaleLowerCase('tr-TR').includes(customerSearch.toLocaleLowerCase('tr-TR'))).slice(0, 8)
    : [];

  return (
    <>
      <PageHeader
        breadcrumb={isEdit ? [['Faturalar', '/invoices'], [refs.existing?.draftNumber || 'Taslak', `/invoices/${editId}`], ['Düzenle']] : [['Faturalar', '/invoices'], ['Yeni fatura']]}
        icon={isEdit ? 'pencil-square' : 'plus-circle'}
        title={isEdit ? `Taslak faturayı düzenle (${refs.existing?.draftNumber || ''})` : 'Yeni fatura'}
        subtitle="Alıcı bilgilerini, belge kalemlerini ve vergileri düzenleyin."
        actions={(
          <>
            <span className={`badge align-self-center text-bg-${docType === 'EFatura' ? 'primary' : 'info'}`}>
              <i className="bi bi-file-earmark-text me-1" aria-hidden="true" />{docType === 'EFatura' ? 'e-Fatura' : docType === 'EArsiv' ? 'e-Arşiv Fatura' : 'Kayıt bekleniyor'}
            </span>
            <BusyButton className="btn btn-primary" onClick={submit}>
              <i className={`bi bi-${isEdit ? 'save' : 'plus-lg'}`} aria-hidden="true" />{isEdit ? 'Taslağı kaydet' : 'Taslak oluştur'}
            </BusyButton>
          </>
        )} />
      <ErrorAlert error={error} />
      <form ref={formRef} noValidate className={validated ? 'was-validated' : ''} onSubmit={(e) => e.preventDefault()}>
        <div className="row g-4">
          <div className="col-xl-8 d-flex flex-column gap-4">
            <Card title="Alıcı" icon="person-vcard"
              actions={customers.length > 0 && (
                <div className="invoice-customer-search position-relative">
                  <input className="form-control form-control-sm" aria-label="Kayıtlı cari ara" placeholder="Kayıtlı cari ara…" value={customerSearch} onChange={(e) => setCustomerSearch(e.target.value)} />
                  {filteredCustomers.length > 0 && (
                    <div className="list-group invoice-customer-results w-100 shadow mt-1">
                      {filteredCustomers.map((c) => (
                        <button key={c.id} type="button" className="list-group-item list-group-item-action small" onClick={() => { applyCustomer(c); setCustomerSearch(''); }}>
                          <div className="fw-semibold text-truncate">{c.title}</div>
                          <div className="text-body-secondary font-monospace">{c.taxId}{c.isEFaturaRegistered && <span className="badge text-bg-primary ms-2">e-Fatura</span>}</div>
                        </button>
                      ))}
                    </div>
                  )}
                </div>
              )}>
              <div className="row g-3">
                <div className="col-md-6">
                  <label className="form-label" htmlFor="taxId">VKN / TCKN</label>
                  <TaxIdInput value={customer.taxId} autoFocus anonymous required={false} onChange={(v) => {
                    cancelLookup();
                    setAlias('');
                    setCustomer((c) => ({
                      ...c,
                      taxId: v,
                      natural: false,
                      ...(autoFilledTitle.current && c.taxId !== v ? { title: '', firstName: '', familyName: '' } : {}),
                    }));
                    if (autoFilledTitle.current) autoFilledTitle.current = false;
                    setLookupInfo(null);
                  }}
                    onBlur={() => { if (!consumer && !validateTaxId(customer.taxId) && !lookupInfo) lookup().catch(toast.error); }}
                    append={<BusyButton className="btn btn-outline-primary text-nowrap flex-shrink-0" onClick={lookup}><i className="bi bi-search me-1" />Sorgula</BusyButton>} />
                  {lookupInfo && (
                    <div className="form-text mt-2">
                      {lookupInfo.error ? <span className="text-danger">{lookupInfo.error}</span> : (
                        <div className="d-flex flex-column gap-1">
                          <div>
                            {lookupInfo.inSystem ? 'Kayıtlı cari' : 'Yeni cari'} ·{' '}
                            <strong className={docType === 'EFatura' ? 'text-primary' : 'text-body'}>
                              {docType === 'EFatura' ? 'e-Fatura olarak kesilir' : 'e-Arşiv olarak kesilir'}
                            </strong>
                          </div>
                          <div className="d-flex flex-wrap align-items-center gap-2">
                            {lookupInfo.source === 'GibPortalUserList' && <span className="badge text-bg-success py-1 px-2">GİB Test PK</span>}
                            {lookupInfo.source === 'UserList' && <span className="badge text-bg-success py-1 px-2">Doğrulanmış PK</span>}
                            {lookupInfo.source === 'Sandbox' && <span className="badge text-bg-warning py-1 px-2">Yerel Test Modu</span>}
                            {lookupInfo.asOf && <span className="text-body-secondary text-nowrap">{fmtDate(lookupInfo.asOf)}</span>}
                            {lookupInfo.gib === 'found' && <span className="text-success">· GİB sicil kaydı dolduruldu</span>}
                            {lookupInfo.gib === 'notFound' && <span className="text-body-secondary">· GİB sicil kaydı yok</span>}
                          </div>
                        </div>
                      )}
                    </div>
                  )}
                </div>
                <div className="col-md-6">
                  <label className="form-label" htmlFor="title">Unvan / ad soyad</label>
                  <input className="form-control" id="title" required maxLength={250} value={customer.title} onChange={(e) => { autoFilledTitle.current = false; setC('title')(e); }} />
                  <div className="invalid-feedback">Zorunlu.</div>
                </div>
                {customer.taxId.length === 10 && <div className="col-12">
                  <label><input type="checkbox" className="form-check-input me-2" checked={!!customer.natural}
                    onChange={(e) => setCustomer((c) => ({ ...c, natural: e.target.checked }))} />VKN ile işlem yapan gerçek kişi</label>
                </div>}
                {isSandbox && !lookupInfo?.error && (
                  <div className="col-12">
                    <div className="alert alert-warning py-2 px-3 mb-0 small d-flex flex-wrap justify-content-between align-items-center gap-2">
                      <div>
                        <i className="bi bi-info-circle me-1" />
                        Doğrulanmış GİB PK listesi yüklü değil (yerel/test modu). Gerçek belge için sistem yöneticisi GİB PK listesini
                        sunucuya yüklemelidir. Test amacıyla belge türünü yandaki anahtarla belirleyebilirsiniz.
                      </div>
                      <div className="form-check form-switch mb-0">
                        <input className="form-check-input" type="checkbox" role="switch" id="isEFaturaSandbox"
                          checked={Boolean(card.isEFatura)}
                          onChange={(e) => setCard((x) => ({ ...x, isEFatura: e.target.checked }))} />
                        <label className="form-check-label fw-semibold" htmlFor="isEFaturaSandbox">
                          Alıcı e-Fatura mükellefi (Test)
                        </label>
                      </div>
                    </div>
                  </div>
                )}
                {docType === 'EFatura' && lookupInfo?.aliases?.length > 0 && <div className="col-12">
                  <label htmlFor="pkAlias" className="form-label">e-Fatura posta kutusu</label>
                  <select id="pkAlias" className="form-select" required value={alias} onChange={(e) => setAlias(e.target.value)}>
                    {lookupInfo.aliases.length > 1 && <option value="">Posta kutusu seçin</option>}
                    {lookupInfo.aliases.map((a) => <option key={a} value={a}>{a}</option>)}
                  </select>
                </div>}
                {docType === 'EFatura' && isSandbox && (!lookupInfo?.aliases || lookupInfo.aliases.length === 0) && <div className="col-12">
                  <label htmlFor="pkAliasManual" className="form-label">e-Fatura posta kutusu (Test / opsiyonel)</label>
                  <input id="pkAliasManual" className="form-control font-monospace" maxLength={200} placeholder="urn:mail:defaultpk@ornek.com" value={alias} onChange={(e) => setAlias(e.target.value)} />
                </div>}
                {(customer.taxId.length === 11 || !customer.taxId || customer.natural) && (
                  <>
                    <div className="col-md-6"><label className="form-label" htmlFor="firstName">Ad</label><input className="form-control" id="firstName" maxLength={100} value={customer.firstName} onChange={setC('firstName')} /></div>
                    <div className="col-md-6"><label className="form-label" htmlFor="familyName">Soyad</label><input className="form-control" id="familyName" maxLength={100} value={customer.familyName} onChange={setC('familyName')} /></div>
                  </>
                )}
                <div className="col-md-4">
                  <label className="form-label" htmlFor="regime">Alıcı türü</label>
                  <select className="form-select" id="regime" value={customer.regime} onChange={setC('regime')}>
                    {REGIMES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                  </select>
                </div>
                <div className="col-md-8">
                  <label className="form-label" htmlFor="taxOffice">Vergi dairesi</label>
                  <input className="form-control" id="taxOffice" list="tax-office-list" maxLength={100} value={customer.taxOffice} onChange={setC('taxOffice')} />
                  <datalist id="tax-office-list">{taxOffices.map((t) => <option key={t} value={t} />)}</datalist>
                </div>
                <div className="col-12">
                  <LocationPicker value={{ city: customer.city, district: customer.district, neighborhood: customer.neighborhood }}
                    onChange={(v) => setCustomer((c) => ({ ...c, city: v.city, district: v.district, neighborhood: v.neighborhood }))} />
                </div>
                <div className="col-md-7"><label className="form-label" htmlFor="street">Cadde / sokak</label><input className="form-control" id="street" maxLength={250} value={customer.street} onChange={setC('street')} /></div>
                <div className="col-md-2"><label className="form-label" htmlFor="buildingNumber">No</label><input className="form-control" id="buildingNumber" maxLength={20} value={customer.buildingNumber} onChange={setC('buildingNumber')} /></div>
                <div className="col-md-3"><label className="form-label" htmlFor="postalCode">Posta kodu</label><input className="form-control" id="postalCode" inputMode="numeric" maxLength={5} value={customer.postalCode} onChange={(e) => setCustomer((c) => ({ ...c, postalCode: e.target.value.replace(/\D/g, '').slice(0, 5) }))} /></div>
                <div className="col-md-6"><label className="form-label" htmlFor="email">E-posta</label><input className="form-control" id="email" type="email" maxLength={200} value={customer.email} onChange={setC('email')} /></div>
                <div className="col-md-6"><label className="form-label" htmlFor="phone">Telefon</label><input className="form-control" id="phone" type="tel" maxLength={30} value={customer.phone} onChange={setC('phone')} /></div>
                <div className="col-12 d-flex flex-wrap gap-4">
                  <div className="form-check form-switch">
                    <input className="form-check-input" type="checkbox" role="switch" id="saveCustomer" checked={card.save} onChange={(e) => setCard((x) => ({ ...x, save: e.target.checked }))} />
                    <label className="form-check-label" htmlFor="saveCustomer">Cari kartı kaydet / güncelle</label>
                  </div>
                </div>
              </div>
            </Card>

            <Card title="Mal / hizmet satırları" icon="list-ul"
              actions={<button className="btn btn-sm btn-primary" type="button" onClick={() => setLines((ls) => [...ls, newLine(settings.defaults)])}><i className="bi bi-plus-lg me-1" />Satır ekle</button>}>
              {lines.map((l, idx) => {
                const a = totals.perLine[l.key];
                return (
                  <div className="line-card" key={l.key}>
                    <span className="line-no">{idx + 1}</span>
                    <div className="row g-2 align-items-end">
                      {products.length > 0 && (
                        <div className="col-md-4">
                          <label className="form-label" htmlFor={`p-${l.key}`}>Kayıtlı ürün</label>
                          <select className="form-select form-select-sm" id={`p-${l.key}`} value={l.productId} onChange={(e) => pickProduct(l.key, e.target.value)}>
                            <option value="">— Seçin —</option>
                            {products.map((p) => <option key={p.id} value={p.id}>{p.code ? `${p.code} · ` : ''}{p.name}</option>)}
                          </select>
                        </div>
                      )}
                      <div className={products.length > 0 ? 'col-md-5' : 'col-md-9'}>
                        <label className="form-label" htmlFor={`n-${l.key}`}>Mal / hizmet adı</label>
                        <input className="form-control form-control-sm" id={`n-${l.key}`} required maxLength={250} value={l.name} onChange={(e) => setL(l.key, { name: e.target.value })} />
                      </div>
                      <div className="col-md-3">
                        <label className="form-label" htmlFor={`code-${l.key}`}>Ürün kodu</label>
                        <input className="form-control form-control-sm" id={`code-${l.key}`} maxLength={100} value={l.productCode} onChange={(e) => setL(l.key, { productCode: e.target.value })} />
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2">
                        <label className="form-label" htmlFor={`q-${l.key}`}>Miktar</label>
                        <input className="form-control form-control-sm text-end" id={`q-${l.key}`} type="number" step="any" min="0.0001" required value={l.quantity} onChange={(e) => setL(l.key, { quantity: e.target.value })} />
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2">
                        <label className="form-label" htmlFor={`u-${l.key}`}>Birim</label>
                        <select className="form-select form-select-sm" id={`u-${l.key}`} value={l.unitCode} onChange={(e) => setL(l.key, { unitCode: e.target.value })}>
                          {UNITS.map(([c, label]) => <option key={c} value={c}>{label}</option>)}
                        </select>
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2">
                        <label className="form-label" htmlFor={`pr-${l.key}`}>Birim fiyat ({cur})</label>
                        <div className="input-group input-group-sm">
                          <input className="form-control text-end" id={`pr-${l.key}`} type="number" step="any" min="0" required placeholder="0,00" value={l.unitPrice} onChange={(e) => setL(l.key, { unitPrice: e.target.value })} />
                          <button type="button" className={`btn ${l.vatIncluded ? 'btn-primary' : 'btn-outline-secondary'}`} title="KDV Dahil / KDV Hariç fiyat girişi"
                            onClick={() => setL(l.key, { vatIncluded: !l.vatIncluded })}>
                            {l.vatIncluded ? 'Dahil' : 'Hariç'}
                          </button>
                        </div>
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2">
                        <label className="form-label" htmlFor={`d-${l.key}`}>İskonto</label>
                        <div className="input-group input-group-sm">
                          <input className="form-control text-end" id={`d-${l.key}`} type="number" step="0.01" min="0" placeholder="0" value={l.discount} onChange={(e) => setL(l.key, { discount: e.target.value })} />
                          <button className="btn btn-outline-secondary" type="button" title="Tutar / yüzde" onClick={() => setL(l.key, { discountMode: l.discountMode === 'amount' ? 'percent' : 'amount' })}>
                            {l.discountMode === 'amount' ? '₺' : '%'}
                          </button>
                        </div>
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2">
                        <label className="form-label" htmlFor={`v-${l.key}`}>KDV</label>
                        <select className="form-select form-select-sm" id={`v-${l.key}`} value={l.vatRate} onChange={(e) => setL(l.key, { vatRate: e.target.value })}>
                          {defs.vatRates.map((r) => <option key={r} value={String(r)}>%{r}</option>)}
                        </select>
                      </div>
                      <div className="col-12 col-sm-6 col-lg-2 text-end">
                        <div className="form-label">Tutar</div>
                        <div className="line-total">{fmtMoney(a.net, cur)}</div>
                      </div>
                      {l.advanced && (
                        <>
                          <div className="col-md-4">
                            <label className="form-label" htmlFor={`ex-${l.key}`}>KDV istisna kodu</label>
                            <select className="form-select form-select-sm" id={`ex-${l.key}`} disabled={l.vatRate !== '0'} required={l.vatRate === '0'} value={l.vatExemptionCode} onChange={(e) => setL(l.key, { vatExemptionCode: e.target.value })}>
                              <option value="">—</option>
                              {defs.exemptions.map((x) => <option key={x.code} value={x.code}>{x.code} · {x.name}</option>)}
                            </select>
                          </div>
                          <div className="col-md-4">
                            <label className="form-label" htmlFor={`wh-${l.key}`}>KDV tevkifatı</label>
                            <select className="form-select form-select-sm" id={`wh-${l.key}`} value={l.withholdingCode} onChange={(e) => setL(l.key, { withholdingCode: e.target.value })}>
                              <option value="">—</option>
                              {defs.withholdings.map((w) => <option key={w.code} value={w.code}>{w.code} ({w.ratio}) · {w.name}</option>)}
                            </select>
                          </div>
                          <div className="col-md-4">
                            <label className="form-label" htmlFor={`ds-${l.key}`}>Açıklama</label>
                            <input className="form-control form-control-sm" id={`ds-${l.key}`} maxLength={500} value={l.description} onChange={(e) => setL(l.key, { description: e.target.value })} />
                          </div>
                        </>
                      )}
                    </div>
                    <div className="d-flex justify-content-between align-items-center mt-2 small">
                      <button type="button" className="btn btn-link btn-sm p-0 text-decoration-none" onClick={() => setL(l.key, { advanced: !l.advanced })}>
                        <i className={`bi bi-chevron-${l.advanced ? 'up' : 'down'} me-1`} />İstisna, tevkifat, açıklama
                      </button>
                      <span className="text-body-secondary">
                        KDV {fmtMoney(a.vat, cur)}{a.discount > 0 && ` · İskonto ${fmtMoney(a.discount, cur)}`}{a.withholding > 0 && ` · Tevkifat ${fmtMoney(a.withholding, cur)}`}
                        <button type="button" className="btn btn-sm btn-outline-danger ms-3" aria-label="Satırı sil" disabled={lines.length === 1}
                          onClick={() => setLines((ls) => ls.filter((x) => x.key !== l.key))}><i className="bi bi-trash" /></button>
                      </span>
                    </div>
                  </div>
                );
              })}
            </Card>

            <Card title="Notlar" icon="sticky" actions={session.can('SettingsManage') && <Link className="btn btn-sm btn-outline-secondary" to="/settings/notes"><i className="bi bi-sliders me-1" />Şablonları düzenle</Link>}>
              {settings.noteTemplates.length > 0 && (
                <div className="d-flex flex-wrap gap-2 mb-3">
                  {settings.noteTemplates.map((n) => {
                    const on = notes.selected.includes(n.id);
                    return (
                      <button key={n.id} type="button" className={`btn btn-sm ${on ? 'btn-primary' : 'btn-outline-primary'} note-chip`} title={n.text}
                        onClick={() => setNotes((x) => ({ ...x, selected: on ? x.selected.filter((id) => id !== n.id) : [...x.selected, n.id] }))}>
                        <i className={`bi bi-${on ? 'check2-square' : 'square'} me-1`} />{n.title}
                      </button>
                    );
                  })}
                </div>
              )}
              {settings.bankAccounts.length > 0 && (
                <div className="mb-3">
                  {settings.bankAccounts.map((b) => (
                    <div className="form-check" key={b.id}>
                      <input className="form-check-input" type="checkbox" id={`bank-${b.id}`} checked={notes.banks.includes(b.id)}
                        onChange={(e) => setNotes((x) => ({ ...x, banks: e.target.checked ? [...x.banks, b.id] : x.banks.filter((id) => id !== b.id) }))} />
                      <label className="form-check-label small" htmlFor={`bank-${b.id}`}>{b.bankName} · <span className="font-monospace">{b.iban}</span> ({b.currency})</label>
                    </div>
                  ))}
                </div>
              )}
              {docType === 'EArsiv' && <fieldset className="row g-3 mb-3">
                <legend className="h6">e-Arşiv satış bilgileri</legend>
                {SALE_NOTES.map(([key, label]) => <div key={key} className="col-sm-6">
                  <label className="form-label" htmlFor={`sale-${key}`}>{label}</label>
                  <input className="form-control" id={`sale-${key}`} maxLength={180} value={sale[key] || ''} onChange={(e) => setSale((current) => ({ ...current, [key]: e.target.value }))} />
                </div>)}
                <div className="col-12"><div className="form-check form-switch">
                  <input className="form-check-input" type="checkbox" role="switch" id="sale-internet" checked={Boolean(sale.internet)} onChange={(e) => setSale((current) => ({ ...current, internet: e.target.checked }))} />
                  <label className="form-check-label" htmlFor="sale-internet">İnternet üzerinden satış</label>
                  <div className="form-text">Ödeme ve gönderim bilgileri faturaya ve GİB’e gönderilen günlük rapora yazılır.</div>
                </div></div>
                {sale.internet && SALE_FIELDS.filter(([, , , , when]) => !when || when(sale)).map(([key, label, type, max]) => <div key={key} className="col-sm-6">
                  <label className="form-label" htmlFor={`sale-${key}`}>{label}</label>
                  {type === 'select' ? <select className="form-select" id={`sale-${key}`} value={sale[key] || ''} onChange={(e) => setSale((current) => ({ ...current, [key]: e.target.value }))}>
                    <option value="">Seçin</option>
                    {PAYMENT_METHODS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
                  </select> : <input className="form-control" id={`sale-${key}`} type={type} maxLength={max}
                    inputMode={key === 'carrierTaxId' ? 'numeric' : undefined} value={sale[key] || ''}
                    onChange={(e) => setSale((current) => ({ ...current, [key]: key === 'carrierTaxId' ? e.target.value.replace(/\D/g, '') : e.target.value }))} />}
                </div>)}
              </fieldset>}
              <textarea className="form-control" rows={3} maxLength={1000} placeholder="Ek not (her satır ayrı not)" aria-label="Ek not" value={notes.free} onChange={(e) => setNotes((x) => ({ ...x, free: e.target.value }))} />
              {notesList.length > 0 && (
                <ul className="small text-body-secondary mt-2 mb-0">{notesList.map((n, i) => <li key={`${i}-${n}`}>{n}</li>)}</ul>
              )}
            </Card>
          </div>

          <div className="col-xl-4 d-flex flex-column gap-4">
            <Card title="Belge" icon="calendar3">
              <dl className="row small mb-3">
                <dt className="col-5">Düzenleme</dt><dd className="col-7"><Clock /></dd>
                <dt className="col-5">Belge no</dt><dd className="col-7">Sistem atar</dd>
              </dl>
              <div className="mb-3"><label className="form-label" htmlFor="deliveryDate">Teslim / hizmet tarihi</label><input className="form-control" type="date" id="deliveryDate" max={todayIso()} value={doc.deliveryDate} onChange={setD('deliveryDate')} /></div>
              <div className="mb-3">
                <label className="form-label" htmlFor="typeCode">Fatura tipi</label>
                <select className="form-select" id="typeCode" value={doc.typeCode} onChange={setD('typeCode')}>
                  {INVOICE_TYPE_CODES.map(([code, label]) => <option key={code} value={code}>{label} ({code})</option>)}
                </select>
              </div>
              {docType === 'EFatura' && (
                <div className="mb-3">
                  <label className="form-label" htmlFor="profile">Senaryo</label>
                  <select className="form-select" id="profile" value={doc.profile} onChange={setD('profile')}>
                    <option value="TEMELFATURA">Temel fatura</option>
                    <option value="TICARIFATURA">Ticari fatura</option>
                  </select>
                </div>
              )}
              <div className="row g-2 mb-3">
                <div className="col-6">
                  <label className="form-label" htmlFor="currency">Para birimi</label>
                  <select className="form-select" id="currency" value={doc.currency} onChange={setD('currency')}>
                    {['TRY', 'USD', 'EUR', 'GBP'].map((c) => <option key={c}>{c}</option>)}
                  </select>
                </div>
                <div className="col-6">
                  <label className="form-label" htmlFor="exchangeRate">TL kuru</label>
                  <input className="form-control" id="exchangeRate" type="number" step="0.0001" min="0.0001" disabled={doc.currency === 'TRY'} required={doc.currency !== 'TRY'} value={doc.exchangeRate} onChange={setD('exchangeRate')} />
                </div>
              </div>
              <div className="row g-2 mb-3">
                <div className="col-6"><label className="form-label" htmlFor="orderNumber">Sipariş no</label><input className="form-control" id="orderNumber" maxLength={50} value={doc.orderNumber} onChange={setD('orderNumber')} /></div>
                <div className="col-6"><label className="form-label" htmlFor="despatchDate">İrsaliye tarihi</label><input className="form-control" id="despatchDate" type="date" value={doc.despatchDate || ''} onChange={setD('despatchDate')} /></div>
                <div className="col-6"><label className="form-label" htmlFor="despatchNumber">İrsaliye no</label><input className="form-control" id="despatchNumber" maxLength={50} value={doc.despatchNumber} onChange={setD('despatchNumber')} /></div>
              </div>
              <div className="form-check">
                <input className="form-check-input" type="checkbox" id="despatchRequired" checked={doc.despatchRequired} onChange={setD('despatchRequired')} />
                <label className="form-check-label" htmlFor="despatchRequired">İrsaliyeli mal teslimi</label>
              </div>
            </Card>

            <Card title="Sipariş & Kargo Çıkışı" icon="truck">
              <div className="mb-3">
                <label className="form-label" htmlFor="assignOrder">Atanacak sipariş (isteğe bağlı)</label>
                <select className="form-select" id="assignOrder" value={shipping.orderId} onChange={(e) => applyOrderSelection(e.target.value)}>
                  <option value="">— Doğrudan fatura (sipariş yok) —</option>
                  {openOrders.map((o) => (
                    <option key={o.id} value={o.id}>
                      {o.orderNumber} · {o.customerTitle} ({fmtMoney(o.payableAmount, o.currency)}){o.cargoShipmentId ? ' · Kargolu' : ''}
                    </option>
                  ))}
                </select>
                <div className="form-text">Sipariş seçildiğinde kalemler, alıcı ve kargo bilgisi otomatik yüklenir; taslak siparişe atanır.</div>
              </div>

              <div className="mb-3">
                <label className="form-label" htmlFor="deliveryMode">Teslimat / gönderim şekli</label>
                <select className="form-select" id="deliveryMode" value={shipping.deliveryMode}
                  onChange={(e) => setShipping((s) => ({ ...s, deliveryMode: e.target.value, createShipment: e.target.value === 'Cargo' ? s.createShipment : false }))}>
                  <option value="">Belirtilmedi</option>
                  <option value="Cargo">Kargo firması ile çıkış</option>
                  <option value="Physical">Fiziksel / elden teslimat</option>
                  <option value="Digital">Dijital / kargosuz hizmet</option>
                </select>
              </div>

              {shipping.deliveryMode === 'Cargo' && (
                <div className="d-grid gap-3 border rounded p-3 bg-body-tertiary">
                  <div>
                    <label className="form-label" htmlFor="inv-carrier">Kargo firması</label>
                    <select className="form-select" id="inv-carrier" value={shipping.carrierCode} onChange={(e) => pickCarrier(e.target.value)}>
                      <option value="">— Kargo firması seçin —</option>
                      {carriers.filter((c) => c.isEnabled !== false).map((c) => (
                        <option key={c.code} value={c.code}>
                          {c.brandName} ({c.taxId ? `VKN ${c.taxId}` : c.legalTitle})
                        </option>
                      ))}
                    </select>
                  </div>
                  <div>
                    <label className="form-label" htmlFor="inv-trk">Kargo takip / gönderi no</label>
                    <input className="form-control font-monospace" id="inv-trk" maxLength={120} placeholder="Opsiyonel veya otomatik oluşturulur"
                      value={shipping.trackingNumber} onChange={(e) => setShipping((s) => ({ ...s, trackingNumber: e.target.value }))} />
                  </div>
                  {!isEdit && !shipping.cargoShipmentId && (
                    <div className="form-check">
                      <input className="form-check-input" type="checkbox" id="createCargoShipment" checked={shipping.createShipment}
                        onChange={(e) => setShipping((s) => ({ ...s, createShipment: e.target.checked }))} />
                      <label className="form-check-label small" htmlFor="createCargoShipment">
                        Taslakla birlikte kargo gönderi kaydı ve PDF etiketi de oluştur
                      </label>
                    </div>
                  )}
                </div>
              )}
            </Card>

            <Card title="Toplamlar" icon="calculator" className="invoice-totals" bodyClass="card-body"
              footer={<BusyButton className="btn btn-primary btn-lg w-100" onClick={submit}><i className="bi bi-save me-1" />{isEdit ? 'Taslağı kaydet' : 'Taslak oluştur'}</BusyButton>}>
              <table className="table table-sm mb-0">
                <tbody>
                  <tr><th>Mal/hizmet (net)</th><td className="num">{fmtMoney(totals.net, cur)}</td></tr>
                  {totals.discount > 0 && <tr><th>İskonto</th><td className="num">{fmtMoney(totals.discount, cur)}</td></tr>}
                  {Object.entries(totals.byRate).filter(([, v]) => v).map(([r, v]) => <tr key={r}><th className="fw-normal">KDV %{r}</th><td className="num">{fmtMoney(v, cur)}</td></tr>)}
                  <tr><th>Vergiler dahil</th><td className="num">{fmtMoney(totals.net + totals.vat, cur)}</td></tr>
                  {totals.withholding > 0 && <tr><th>Tevkifat</th><td className="num">− {fmtMoney(totals.withholding, cur)}</td></tr>}
                  <tr className="table-primary"><th>Ödenecek</th><td className="num fw-bold fs-5">{fmtMoney(totals.net + totals.vat - totals.withholding, cur)}</td></tr>
                </tbody>
              </table>
            </Card>
          </div>
        </div>
      </form>
    </>
  );
}
