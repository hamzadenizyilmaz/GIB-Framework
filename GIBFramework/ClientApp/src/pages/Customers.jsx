import { useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api, download } from '../api.js';
import { fmtDate, fmtMoney, todayIso } from '../format.js';
import { validateTaxId } from '../taxid.js';
import { useSession } from '../session.jsx';
import { LocationPicker, TaxIdInput } from '../components/inputs.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, useDialogs, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

const REGIMES = [
  ['NotATaxpayer', 'Nihai tüketici'], ['Bilanco', 'Bilanço esası'], ['IsletmeHesabi', 'İşletme hesabı'], ['BasitUsul', 'Basit usul'], ['SerbestMeslek', 'Serbest meslek'],
];

const EMPTY = {
  taxId: '', title: '', firstName: '', familyName: '', regime: 'NotATaxpayer', taxOffice: '', provinceName: '', districtName: '', neighborhoodName: '',
  street: '', buildingNumber: '', postalCode: '', country: 'Türkiye', email: '', phone: '', isEFaturaRegistered: false, eFaturaAlias: '', notes: '', isActive: true,
};

function CustomerEditor({ customer, onClose, onSaved }) {
  const [form, setForm] = useState(() => ({ ...EMPTY, ...Object.fromEntries(Object.entries(customer || {}).map(([k, v]) => [k, v ?? ''])) }));
  const [validated, setValidated] = useState(false);
  const [error, setError] = useState(null);
  const ref = useRef(null);
  const set = (name) => (e) => setForm((f) => ({ ...f, [name]: e.target.type === 'checkbox' ? e.target.checked : e.target.value }));

  const save = async () => {
    setValidated(true);
    const taxProblem = validateTaxId(form.taxId);
    if (taxProblem || !ref.current.checkValidity()) {
      setError({ message: taxProblem || 'Zorunlu alanları doldurun.' });
      return;
    }
    const body = { ...form, email: form.email || null, expectedUpdatedAt: customer?.updatedAt || null };
    try {
      const saved = customer?.id ? await api.put(`/v3/api/customers/${customer.id}`, body) : await api.post('/v3/api/customers', body);
      onSaved(saved);
    } catch (err) {
      setError(err);
    }
  };

  return (
    <Modal title={customer?.id ? 'Cari kartı düzenle' : 'Yeni cari kart'} size="lg" onClose={onClose} scrollable
      footer={(
        <div className="modal-footer">
          <button type="button" className="btn btn-outline-secondary" onClick={onClose}>Vazgeç</button>
          <BusyButton onClick={save}><i className="bi bi-save me-1" />Kaydet</BusyButton>
        </div>
      )}>
      <div className="modal-body">
        <ErrorAlert error={error} />
        <form ref={ref} noValidate className={validated ? 'was-validated' : ''} onSubmit={(e) => e.preventDefault()}>
          <div className="row g-3">
            <div className="col-md-5">
              <label className="form-label" htmlFor="taxId">VKN / TCKN</label>
              {customer?.id
                ? <input className="form-control font-monospace" id="taxId" value={form.taxId} disabled />
                : <TaxIdInput value={form.taxId} onChange={(v) => setForm((f) => ({ ...f, taxId: v }))} autoFocus />}
            </div>
            <div className="col-md-7">
              <label className="form-label" htmlFor="title">Unvan / ad soyad</label>
              <input className="form-control" id="title" required maxLength={250} value={form.title} onChange={set('title')} />
              <div className="invalid-feedback">Zorunlu.</div>
            </div>
            {form.taxId.length === 11 && (
              <>
                <div className="col-md-6"><label className="form-label" htmlFor="firstName">Ad</label><input className="form-control" id="firstName" maxLength={100} value={form.firstName} onChange={set('firstName')} /></div>
                <div className="col-md-6"><label className="form-label" htmlFor="familyName">Soyad</label><input className="form-control" id="familyName" maxLength={100} value={form.familyName} onChange={set('familyName')} /></div>
              </>
            )}
            <div className="col-md-5">
              <label className="form-label" htmlFor="regime">Alıcı türü</label>
              <select className="form-select" id="regime" value={form.regime} onChange={set('regime')}>{REGIMES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
            </div>
            <div className="col-md-7"><label className="form-label" htmlFor="taxOffice">Vergi dairesi</label><input className="form-control" id="taxOffice" maxLength={100} value={form.taxOffice} onChange={set('taxOffice')} /></div>
            <div className="col-12">
              <LocationPicker required={false} value={{ city: form.provinceName, district: form.districtName, neighborhood: form.neighborhoodName }}
                onChange={(v) => setForm((f) => ({ ...f, provinceName: v.city, districtName: v.district, neighborhoodName: v.neighborhood }))} />
            </div>
            <div className="col-md-7"><label className="form-label" htmlFor="street">Cadde / sokak</label><input className="form-control" id="street" maxLength={250} value={form.street} onChange={set('street')} /></div>
            <div className="col-md-2"><label className="form-label" htmlFor="bno">No</label><input className="form-control" id="bno" maxLength={20} value={form.buildingNumber} onChange={set('buildingNumber')} /></div>
            <div className="col-md-3"><label className="form-label" htmlFor="pk">Posta kodu</label><input className="form-control" id="pk" inputMode="numeric" maxLength={5} value={form.postalCode} onChange={(e) => setForm((f) => ({ ...f, postalCode: e.target.value.replace(/\D/g, '').slice(0, 5) }))} /></div>
            <div className="col-md-6"><label className="form-label" htmlFor="email">E-posta</label><input className="form-control" id="email" type="email" maxLength={200} value={form.email} onChange={set('email')} /></div>
            <div className="col-md-6"><label className="form-label" htmlFor="phone">Telefon</label><input className="form-control" id="phone" type="tel" maxLength={30} value={form.phone} onChange={set('phone')} /></div>
            <div className="col-md-5 d-flex align-items-end">
              <div className="form-check form-switch">
                <input className="form-check-input" type="checkbox" role="switch" id="ef" checked={form.isEFaturaRegistered} onChange={set('isEFaturaRegistered')} />
                <label className="form-check-label" htmlFor="ef">e-Fatura mükellefi</label>
              </div>
            </div>
            <div className="col-md-7">
              <label className="form-label" htmlFor="alias">e-Fatura posta kutusu etiketi</label>
              <input className="form-control" id="alias" maxLength={200} placeholder="urn:mail:defaultpk@..." disabled={!form.isEFaturaRegistered} value={form.eFaturaAlias} onChange={set('eFaturaAlias')} />
            </div>
            <div className="col-12"><label className="form-label" htmlFor="notes">Not</label><textarea className="form-control" id="notes" rows={2} maxLength={1000} value={form.notes} onChange={set('notes')} /></div>
            <div className="col-12">
              <div className="form-check form-switch">
                <input className="form-check-input" type="checkbox" role="switch" id="active" checked={form.isActive} onChange={set('isActive')} />
                <label className="form-check-label" htmlFor="active">Aktif</label>
              </div>
            </div>
          </div>
        </form>
      </div>
    </Modal>
  );
}

export const Customers = () => <TenantRequired><CustomersView /></TenantRequired>;

function CustomersView() {
  const session = useSession();
  const dialogs = useDialogs();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const tab = ['cards', 'customers', 'suppliers', 'ledger', 'groups', 'risk'].includes(params.get('tab')) ? params.get('tab') : 'cards';
  const [q, setQ] = useState('');
  const [editing, setEditing] = useState(() => (params.get('new') === '1' ? {} : null));
  const [detail, setDetail] = useState(null);
  const { data: rows, loading, reload } = useLoad(() => api.get('/v3/api/customers?take=5000'), []);
  const canEdit = session.can('CatalogManage');

  const filtered = (rows || []).filter((c) => {
    if (tab === 'customers' && c.regime === 'Supplier') return false;
    if (tab === 'suppliers' && !(c.notes || '').toLowerCase().includes('kargo') && !(c.notes || '').toLowerCase().includes('tedarik')) return false;
    return !q.trim() || `${c.title} ${c.taxId} ${c.email || ''}`.toLocaleLowerCase('tr-TR').includes(q.toLocaleLowerCase('tr-TR'));
  });

  return (
    <>
      <PageHeader icon="person-vcard" title="Cari ve Hesap Yönetimi" subtitle={rows ? `${rows.length} kayıt · ${rows.filter((c) => c.isEFaturaRegistered).length} e-Fatura mükellefi` : null}
        actions={canEdit && ['cards', 'customers', 'suppliers'].includes(tab) && <button className="btn btn-primary" type="button" onClick={() => setEditing({})}><i className="bi bi-plus-lg me-1" />Yeni cari</button>} />

      <ul className="nav nav-pills flex-wrap gap-1 mb-4 p-2 rounded border bg-body-tertiary">
        {[
          ['cards', 'person-vcard', 'Cari Kartlar'],
          ['customers', 'people', 'Müşteriler'],
          ['suppliers', 'buildings', 'Tedarikçiler'],
          ['ledger', 'journal-text', 'Cari Hesap Hareketleri'],
          ['groups', 'collection', 'Cari Grupları'],
          ['risk', 'shield-exclamation', 'Risk & Limit'],
        ].map(([k, ic, lb]) => (
          <li className="nav-item" key={k}>
            <button type="button" className={`nav-link d-flex align-items-center gap-2 ${tab === k ? 'active' : ''}`}
              onClick={() => setParams(k === 'cards' ? {} : { tab: k })}>
              <i className={`bi bi-${ic}`} />{lb}
            </button>
          </li>
        ))}
      </ul>

      {tab === 'ledger' && <CustomerLedgerPanel customers={rows || []} canEdit={canEdit} />}
      {(tab === 'groups' || tab === 'risk') && <CustomerExtPanel kind={tab === 'groups' ? 'CustomerGroup' : 'CustomerRisk'} canEdit={canEdit} />}

      {['cards', 'customers', 'suppliers'].includes(tab) && (
        <>
          <Card title="Cari arama" className="mb-4">
            <input className="form-control" placeholder="Unvan, VKN/TCKN veya e-posta ile ara" aria-label="Ara" value={q} onChange={(e) => setQ(e.target.value)} />
          </Card>
          <Card title="Cari kayıtları" bodyClass="invoice-table-body">
            {loading ? <div className="px-3"><Spinner /></div> : filtered.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead><tr><th>Unvan</th><th>VKN/TCKN</th><th>Adres</th><th>İletişim</th><th>Tür</th><th>Güncelleme</th><th /></tr></thead>
                  <tbody>
                    {filtered.map((c) => (
                      <tr key={c.id} className={c.isActive ? '' : 'opacity-50'}>
                        <td className="fw-semibold"><Link className="text-decoration-none" to={`/customers/${c.id}`}>{c.title}</Link></td>
                        <td className="font-monospace">{c.taxId}</td>
                        <td className="small">{[c.neighborhoodName, c.districtName, c.provinceName].filter(Boolean).join(', ') || '—'}</td>
                        <td className="small">{c.email || ''}<div>{c.phone || ''}</div></td>
                        <td>{c.isEFaturaRegistered ? <span className="badge text-bg-primary">e-Fatura</span> : <span className="badge text-bg-info">e-Arşiv</span>}</td>
                        <td className="small text-body-secondary">{fmtDate(c.updatedAt)}</td>
                        <td className="text-end">
                          <div className="btn-group btn-group-sm">
                            <Link className="btn btn-outline-secondary" title="Cari Detay Sayfası" to={`/customers/${c.id}`}><i className="bi bi-eye me-1" />Detay</Link>
                            {canEdit && (
                              <>
                                <button className="btn btn-outline-primary" type="button" title="Düzenle" onClick={() => setEditing(c)}><i className="bi bi-pencil" /></button>
                                <BusyButton className="btn btn-outline-danger" title="Sil" onClick={async () => {
                                  if (!await dialogs.confirm('Cari kartı sil', `"${c.title}" silinsin mi? Kesilmiş faturalar etkilenmez.`, 'Sil', 'danger')) return;
                                  await api.del(`/v3/api/customers/${c.id}`);
                                  toast('Cari kart silindi.');
                                  await reload();
                                }}><i className="bi bi-trash" /></BusyButton>
                              </>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : <Empty icon="person-vcard">{q ? 'Eşleşen cari yok.' : 'Henüz cari kart yok. Fatura keserken kaydedilen cariler burada görünür.'}</Empty>}
          </Card>
        </>
      )}
      {editing && (
        <CustomerEditor customer={editing.id ? editing : null} onClose={() => setEditing(null)}
          onSaved={async () => { setEditing(null); toast('Cari kart kaydedildi.'); await reload(); }} />
      )}
      {detail && (
        <Modal title={`Cari Detayı — ${detail.title}`} size="md" onClose={() => setDetail(null)}
          footer={(
            <div className="modal-footer">
              {canEdit && <button type="button" className="btn btn-primary" onClick={() => { const c = detail; setDetail(null); setEditing(c); }}><i className="bi bi-pencil me-1" />Düzenle</button>}
              <button type="button" className="btn btn-outline-secondary" onClick={() => setDetail(null)}>Kapat</button>
            </div>
          )}>
          <div className="modal-body small">
            <dl className="row mb-0">
              <dt className="col-5">Unvan</dt><dd className="col-7 fw-semibold">{detail.title}</dd>
              <dt className="col-5">VKN / TCKN</dt><dd className="col-7 font-monospace">{detail.taxId}</dd>
              <dt className="col-5">Vergi Dairesi</dt><dd className="col-7">{detail.taxOffice || '—'}</dd>
              <dt className="col-5">e-Fatura</dt><dd className="col-7">{detail.isEFaturaRegistered ? `Evet (${detail.eFaturaAlias || 'PK kayıtlı'})` : 'Hayır (e-Arşiv)'}</dd>
              <dt className="col-5">Adres</dt><dd className="col-7">{[detail.street, detail.buildingNumber, detail.neighborhoodName, detail.districtName, detail.provinceName, detail.postalCode].filter(Boolean).join(', ') || '—'}</dd>
              <dt className="col-5">E-posta</dt><dd className="col-7">{detail.email || '—'}</dd>
              <dt className="col-5">Telefon</dt><dd className="col-7 font-monospace">{detail.phone || '—'}</dd>
              <dt className="col-5">Not</dt><dd className="col-7">{detail.notes || '—'}</dd>
            </dl>
          </div>
        </Modal>
      )}
    </>
  );
}

function CustomerLedgerPanel({ customers, canEdit }) {
  const toast = useToast();
  const [q, setQ] = useState('');
  const [form, setForm] = useState({ customerId: '', customerTitle: '', customerTaxId: '', entryDate: todayIso(), kind: 'Tahsilat', description: '', debit: 0, credit: 0, currency: 'TRY' });
  const { data: ledger, error: ledgerError, loading, reload } = useLoad(() => api.get(`/v3/api/catalog-ext/ledger?includeBalances=true&q=${encodeURIComponent(q)}`), [q]);

  const pickCustomer = (cid) => {
    const c = customers.find((x) => x.id === cid);
    setForm((f) => ({ ...f, customerId: cid, customerTitle: c?.title || '', customerTaxId: c?.taxId || '' }));
  };

  const add = async () => {
    if (!form.customerTitle.trim() || !form.description.trim()) return toast('Cari ve açıklama girin.', 'error');
    await api.post('/v3/api/catalog-ext/ledger', {
      ...form,
      customerId: form.customerId || null,
      debit: Number(form.debit) || 0,
      credit: Number(form.credit) || 0,
    });
    setForm((f) => ({ ...f, description: '', debit: 0, credit: 0 }));
    toast('Cari hesap hareketi eklendi.');
    await reload();
  };

  const items = ledger?.items || [];

  return (
    <>
      <Card title="Yeni Cari Hareket İşle (Borç / Alacak)" className="mb-4"
        actions={(
          <div className="d-flex gap-2">
            <button type="button" className="btn btn-sm btn-outline-success" onClick={() => download(`/v3/api/catalog-ext/ledger/export?format=xlsx&q=${encodeURIComponent(q)}`, 'cari-ekstre.xlsx')}><i className="bi bi-file-earmark-excel me-1" />Excel</button>
            <button type="button" className="btn btn-sm btn-outline-danger" onClick={() => download(`/v3/api/catalog-ext/ledger/export?format=pdf&q=${encodeURIComponent(q)}`, 'cari-ekstre.pdf')}><i className="bi bi-file-earmark-pdf me-1" />PDF</button>
          </div>
        )}>
        {canEdit && (
          <div className="row g-2 align-items-end">
            <div className="col-md-3">
              <label className="form-label small" htmlFor="customers-1">Kayıtlı Cariden Seç</label>
              <select id="customers-1" className="form-select form-select-sm" value={form.customerId} onChange={(e) => pickCustomer(e.target.value)}>
                <option value="">Manuel Unvan</option>
                {customers.map((c) => <option key={c.id} value={c.id}>{c.title}</option>)}
              </select>
            </div>
            <div className="col-md-3"><label className="form-label small" htmlFor="customers-2">Cari Unvan *</label><input id="customers-2" className="form-control form-control-sm" value={form.customerTitle} onChange={(e) => setForm((f) => ({ ...f, customerTitle: e.target.value }))} /></div>
            <div className="col-md-2"><label className="form-label small" htmlFor="customers-3">Tarih</label><input id="customers-3" className="form-control form-control-sm" type="date" value={form.entryDate} onChange={(e) => setForm((f) => ({ ...f, entryDate: e.target.value }))} /></div>
            <div className="col-md-2"><label className="form-label small" htmlFor="customers-4">İşlem Türü</label>
              <select id="customers-4" className="form-select form-select-sm" value={form.kind} onChange={(e) => setForm((f) => ({ ...f, kind: e.target.value }))}>
                <option value="Tahsilat">Tahsilat (Alacak)</option>
                <option value="Ödeme">Ödeme (Borç)</option>
                <option value="Açılış Fişi">Açılış / Devir</option>
                <option value="Fatura">Fatura</option>
              </select>
            </div>
            <div className="col-md-2"><label className="form-label small" htmlFor="customers-5">Açıklama *</label><input id="customers-5" className="form-control form-control-sm" value={form.description} onChange={(e) => setForm((f) => ({ ...f, description: e.target.value }))} /></div>
            <div className="col-md-2"><label className="form-label small" htmlFor="customers-6">Borç</label><input id="customers-6" className="form-control form-control-sm" type="number" min="0" step="0.01" value={form.debit} onChange={(e) => setForm((f) => ({ ...f, debit: e.target.value }))} /></div>
            <div className="col-md-2"><label className="form-label small" htmlFor="customers-7">Alacak</label><input id="customers-7" className="form-control form-control-sm" type="number" min="0" step="0.01" value={form.credit} onChange={(e) => setForm((f) => ({ ...f, credit: e.target.value }))} /></div>
            <div className="col-md-2"><BusyButton className="btn btn-sm btn-primary w-100" onClick={add}>İşle</BusyButton></div>
          </div>
        )}
      </Card>
      <ErrorAlert error={ledgerError} />
      {!ledgerError && ledger?.balances?.map((b) => (
        <div className="alert alert-light border d-flex flex-wrap gap-3" key={b.currency}>
          <strong>{b.currency} · {b.count} hareket</strong>
          <span>Borç {fmtMoney(b.debit, b.currency)}</span><span>Alacak {fmtMoney(b.credit, b.currency)}</span>
          <strong>Bakiye {fmtMoney(b.net, b.currency)}</strong>
        </div>
      ))}
      <Card title="Cari Hesap Hareketleri" bodyClass="invoice-table-body"
        actions={<input className="form-control form-control-sm" style={{ width: 220 }} placeholder="Cari veya açıklama ara..." value={q} onChange={(e) => setQ(e.target.value)} />}>
        {loading ? <Spinner /> : items.length ? (
          <div className="table-responsive">
            <table className="table table-hover align-middle mb-0">
              <thead><tr><th>Tarih</th><th>Cari</th><th>Tür</th><th>Açıklama</th><th className="num">Borç</th><th className="num">Alacak</th><th /></tr></thead>
              <tbody>
                {items.map((x) => (
                  <tr key={x.id}>
                    <td className="small">{x.entryDate}</td>
                    <td><div className="fw-semibold small">{x.customerTitle}</div><div className="small text-body-secondary font-monospace">{x.customerTaxId || ''}</div></td>
                    <td><span className="badge text-bg-light border">{x.kind}</span></td>
                    <td className="small">{x.description}</td>
                    <td className="num small">{fmtMoney(x.debit, x.currency)}</td>
                    <td className="num small">{fmtMoney(x.credit, x.currency)}</td>
                    <td className="text-end">{canEdit && <BusyButton className="btn btn-sm btn-outline-danger" onClick={async () => { await api.del(`/v3/api/catalog-ext/ledger/${x.id}`); await reload(); }}><i className="bi bi-trash" /></BusyButton>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : <Empty icon="journal-text" text="Henüz cari hesap hareketi yok." />}
      </Card>
    </>
  );
}

function CustomerExtPanel({ kind, canEdit }) {
  const toast = useToast();
  const [name, setName] = useState('');
  const [extra, setExtra] = useState('');
  const { data: items, loading, reload } = useLoad(() => api.get(`/v3/api/catalog-ext/items/${kind}`), [kind]);
  const isGroup = kind === 'CustomerGroup';

  const add = async () => {
    if (!name.trim()) return;
    await api.post(`/v3/api/catalog-ext/items/${kind}`, { name, code: kind, data: { detail: extra }, isActive: true });
    setName('');
    setExtra('');
    toast('Kayıt eklendi.');
    await reload();
  };

  return (
    <Card title={isGroup ? 'Cari Grupları' : 'Cari Risk & Kredi Limit Tanımları'}>
      {canEdit && (
        <div className="row g-2 mb-3">
          <div className="col-md-4"><input className="form-control" placeholder={isGroup ? 'Grup adı (ör. Bayiler / VIP)' : 'Cari / Risk kuralı adı'} value={name} onChange={(e) => setName(e.target.value)} /></div>
          <div className="col-md-6"><input className="form-control" placeholder={isGroup ? 'İskonto oranı veya açıklama' : 'Kredi limiti (ör. 250.000 TL) ve vade şartı'} value={extra} onChange={(e) => setExtra(e.target.value)} /></div>
          <div className="col-md-2"><BusyButton className="btn btn-primary w-100" onClick={add}>Ekle</BusyButton></div>
        </div>
      )}
      {loading ? <Spinner /> : (items || []).length ? (
        <ul className="list-group">
          {items.map((x) => (
            <li key={x.id} className="list-group-item d-flex justify-content-between align-items-center">
              <div><div className="fw-semibold">{x.name}</div><div className="small text-body-secondary">{x.data?.detail || ''}</div></div>
              {canEdit && <BusyButton className="btn btn-sm btn-outline-danger" onClick={async () => { await api.del(`/v3/api/catalog-ext/items/${x.id}`); await reload(); }}>Sil</BusyButton>}
            </li>
          ))}
        </ul>
      ) : <Empty icon="collection" text="Henüz kayıt eklenmedi." />}
    </Card>
  );
}
