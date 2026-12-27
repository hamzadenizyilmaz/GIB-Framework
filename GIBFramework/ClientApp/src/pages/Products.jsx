import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { api } from '../api.js';
import { fmtMoney, UNITS } from '../format.js';
import { useSession } from '../session.jsx';
import { BusyButton, Card, Empty, ErrorAlert, Modal, PageHeader, Spinner, useDialogs, useLoad, useToast } from '../components/ui.jsx';
import { TenantRequired } from './settings/SettingsLayout.jsx';

export const Products = () => <TenantRequired><ProductsView /></TenantRequired>;

function ProductsView() {
  const session = useSession();
  const dialogs = useDialogs();
  const toast = useToast();
  const [params, setParams] = useSearchParams();
  const tab = ['list', 'stock', 'categories', 'units', 'prices', 'taxes'].includes(params.get('tab')) ? params.get('tab') : 'list';
  const [q, setQ] = useState('');
  const [page, setPage] = useState(0);
  const [detail, setDetail] = useState(null);
  const canEdit = session.can('CatalogManage');
  const { data, loading, error, reload } = useLoad(async () => {
    const [rows, defs] = await Promise.all([
      api.get('/v3/api/products?take=101&skip=' + (page * 100) + '&q=' + encodeURIComponent(q.trim())),
      api.get('/v3/api/compliance/tax-definitions').catch(() => ({ vatRates: [20, 10, 1, 0], withholdings: [], exemptions: [] })),
    ]);
    return { rows, defs };
  }, [q, page]);

  if (loading && !data) return <Spinner />;
  if (error) return <Card title="Ürün kataloğu yüklenemedi"><ErrorAlert error={error} /><BusyButton onClick={reload}>Tekrar dene</BusyButton></Card>;
  const { rows, defs } = data;
  const unitLabel = Object.fromEntries(UNITS);
  const filtered = rows.slice(0, 100);

  const edit = async (p) => {
    const f = await dialogs.form({
      title: p ? 'Ürün / hizmet düzenle' : 'Yeni ürün / hizmet', size: 'lg',
      fields: [
        { name: 'code', label: 'Kod', value: p?.code || '' },
        { name: 'name', label: 'Ad', required: true, value: p?.name || '' },
        { name: 'description', label: 'Açıklama', type: 'textarea', rows: 2, value: p?.description || '' },
        { name: 'unitCode', label: 'Birim', type: 'select', value: p?.unitCode || 'C62', options: UNITS.map(([value, label]) => ({ value, label })) },
        { name: 'unitPrice', label: 'Birim fiyat', type: 'number', step: '0.0001', minValue: '0', required: true, value: p ? String(p.unitPrice) : '' },
        { name: 'currency', label: 'Para birimi', type: 'select', value: p?.currency || 'TRY', options: ['TRY', 'USD', 'EUR', 'GBP'].map((c) => ({ value: c, label: c })) },
        { name: 'vatRate', label: 'KDV oranı', type: 'select', value: String(Number(p?.vatRate ?? 20)), options: defs.vatRates.map((r) => ({ value: String(r), label: `%${r}` })) },
        { name: 'vatExemptionCode', label: 'KDV istisna kodu (KDV %0 ise)', type: 'select', value: p?.vatExemptionCode || '', options: [{ value: '', label: '—' }, ...defs.exemptions.map((x) => ({ value: x.code, label: `${x.code} · ${x.name}` }))] },
        { name: 'withholdingCode', label: 'KDV tevkifatı', type: 'select', value: p?.withholdingCode || '', options: [{ value: '', label: '—' }, ...defs.withholdings.map((w) => ({ value: w.code, label: `${w.code} (${w.ratio}) · ${w.name}` }))] },
        { name: 'isActive', label: 'Durum', type: 'select', value: p && !p.isActive ? 'false' : 'true', options: [{ value: 'true', label: 'Aktif' }, { value: 'false', label: 'Pasif' }] },
      ],
    });
    if (!f) return;
    const body = {
      code: f.code || null,
      name: f.name,
      description: f.description || null,
      unitCode: f.unitCode,
      unitPrice: Number(String(f.unitPrice).replace(',', '.')),
      currency: f.currency,
      vatRate: Number(f.vatRate),
      vatExemptionCode: f.vatExemptionCode || null,
      withholdingCode: f.withholdingCode || null,
      isActive: f.isActive === 'true',
      expectedUpdatedAt: p?.updatedAt || null,
    };
    if (p) await api.put(`/v3/api/products/${p.id}`, body);
    else await api.post('/v3/api/products', body);
    toast('Ürün kaydedildi.');
    await reload();
  };

  return (
    <>
      <PageHeader icon="box-seam" title="Ürün, Hizmet ve Stok Yönetimi" subtitle={`${rows.length} katalog kaydı`}
        actions={canEdit && tab === 'list' && <BusyButton onClick={() => edit(null)}><i className="bi bi-plus-lg me-1" />Yeni ürün / hizmet</BusyButton>} />

      <ul className="nav nav-pills flex-wrap gap-1 mb-4 p-2 rounded border bg-body-tertiary">
        {[
          ['list', 'box-seam', 'Ürün & Hizmetler'],
          ['stock', 'arrow-left-right', 'Stok Hareketleri'],
          ['categories', 'tags', 'Kategoriler'],
          ['units', 'rulers', 'Birim Tanımları'],
          ['prices', 'currency-exchange', 'Fiyat Listeleri'],
          ['taxes', 'percent', 'Vergi Tanımları'],
        ].map(([k, ic, lb]) => (
          <li className="nav-item" key={k}>
            <button type="button" className={`nav-link d-flex align-items-center gap-2 ${tab === k ? 'active' : ''}`}
              onClick={() => setParams(k === 'list' ? {} : { tab: k })}>
              <i className={`bi bi-${ic}`} />{lb}
            </button>
          </li>
        ))}
      </ul>

      {tab === 'stock' && <ProductCatalogExt kind="StockMovement" title="Stok Giriş / Çıkış Hareketleri" label1="Ürün Adı / SKU" label2="Miktar ve Hareket Tipi (ör. +50 Giriş - Depo A)" canEdit={canEdit} />}
      {tab === 'categories' && <ProductCatalogExt kind="ProductCategory" title="Ürün Kategorileri" label1="Kategori Adı" label2="Açıklama" canEdit={canEdit} />}
      {tab === 'units' && <ProductCatalogExt kind="Unit" title="Resmi GİB & Özel Birim Tanımları" label1="Birim Adı (ör. Kutu / Set)" label2="Evrensel UBL Birim Kodu (C62, KGM, MTR, BX...)" canEdit={canEdit} />}
      {tab === 'prices' && <ProductCatalogExt kind="PriceList" title="Özel Fiyat Listeleri" label1="Fiyat Listesi Adı (ör. Toptan Liste)" label2="Para Birimi / İskonto Notu" canEdit={canEdit} />}
      {tab === 'taxes' && <ProductCatalogExt kind="TaxDef" title="Vergi, KDV, ÖTV ve Tevkifat Tanımları" label1="Vergi / İstisna Adı" label2="Oran / GİB Kodu (ör. %20 KDV veya 351 İstisna)" canEdit={canEdit} />}

      {tab === 'list' && (
        <>
          <Card title="Ürün ve hizmet arama" className="mb-4">
            <input className="form-control" placeholder="Kod veya ad ile ara" aria-label="Ara" value={q} onChange={(e) => { setQ(e.target.value); setPage(0); }} />
            <div className="d-flex align-items-center gap-2 mt-2">
              <button className="btn btn-sm btn-outline-secondary" disabled={loading || page === 0} onClick={() => setPage(page - 1)}>Önceki</button>
              <span>Sayfa {page + 1}</span>
              <button className="btn btn-sm btn-outline-secondary" disabled={loading || rows.length <= 100} onClick={() => setPage(page + 1)}>Sonraki</button>
            </div>
          </Card>
          <Card title="Katalog kayıtları" bodyClass="invoice-table-body">
            {filtered.length ? (
              <div className="table-responsive">
                <table className="table table-hover align-middle mb-0">
                  <thead><tr><th>Kod</th><th>Ad</th><th>Birim</th><th className="num">Birim fiyat</th><th>KDV</th><th>Durum</th><th /></tr></thead>
                  <tbody>
                    {filtered.map((p) => (
                      <tr key={p.id} className={p.isActive ? '' : 'opacity-50'}>
                        <td className="font-monospace small">{p.code || '—'}</td>
                        <td><Link className="fw-semibold text-decoration-none" to={`/products/${p.id}`}>{p.name}</Link>{p.description && <div className="small text-body-secondary">{p.description}</div>}</td>
                        <td>{unitLabel[p.unitCode] || p.unitCode}</td>
                        <td className="num">{fmtMoney(p.unitPrice, p.currency)}</td>
                        <td>%{Number(p.vatRate)}{p.vatExemptionCode && <span className="badge text-bg-light border ms-1">{p.vatExemptionCode}</span>}{p.withholdingCode && <span className="badge text-bg-light border ms-1">T{p.withholdingCode}</span>}</td>
                        <td>{p.isActive ? <span className="badge text-bg-success">Aktif</span> : <span className="badge text-bg-secondary">Pasif</span>}</td>
                        <td className="text-end">
                          <div className="btn-group btn-group-sm">
                            <Link className="btn btn-outline-secondary" title="Ürün Detay Sayfası" to={`/products/${p.id}`}><i className="bi bi-eye me-1" />Detay</Link>
                            {canEdit && (
                              <>
                                <BusyButton className="btn btn-outline-primary" title="Düzenle" onClick={() => edit(p)}><i className="bi bi-pencil" /></BusyButton>
                                <BusyButton className="btn btn-outline-danger" title="Sil" onClick={async () => {
                                  if (!await dialogs.confirm('Ürünü sil', `"${p.name}" silinsin mi?`, 'Sil', 'danger')) return;
                                  await api.del(`/v3/api/products/${p.id}`);
                                  toast('Ürün silindi.');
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
            ) : <Empty icon="box-seam">{q ? 'Eşleşen ürün yok.' : 'Henüz ürün / hizmet yok.'}</Empty>}
          </Card>
        </>
      )}
      {detail && (
        <Modal title={`Ürün / Hizmet Detayı — ${detail.name}`} size="md" onClose={() => setDetail(null)}
          footer={(
            <div className="modal-footer">
              {canEdit && <button type="button" className="btn btn-primary" onClick={() => { const p = detail; setDetail(null); edit(p); }}><i className="bi bi-pencil me-1" />Düzenle</button>}
              <button type="button" className="btn btn-outline-secondary" onClick={() => setDetail(null)}>Kapat</button>
            </div>
          )}>
          <div className="modal-body small">
            <dl className="row mb-0">
              <dt className="col-5">Kod / SKU</dt><dd className="col-7 font-monospace">{detail.code || '—'}</dd>
              <dt className="col-5">Ürün / Hizmet</dt><dd className="col-7 fw-semibold">{detail.name}</dd>
              <dt className="col-5">Açıklama</dt><dd className="col-7">{detail.description || '—'}</dd>
              <dt className="col-5">Birim</dt><dd className="col-7">{unitLabel[detail.unitCode] || detail.unitCode}</dd>
              <dt className="col-5">Birim Fiyat</dt><dd className="col-7 fw-semibold">{fmtMoney(detail.unitPrice, detail.currency)}</dd>
              <dt className="col-5">KDV</dt><dd className="col-7">%{Number(detail.vatRate)}{detail.vatExemptionCode ? ` (İstisna ${detail.vatExemptionCode})` : ''}</dd>
              <dt className="col-5">Tevkifat</dt><dd className="col-7">{detail.withholdingCode || '—'}</dd>
              <dt className="col-5">Durum</dt><dd className="col-7">{detail.isActive ? 'Aktif' : 'Pasif'}</dd>
            </dl>
          </div>
        </Modal>
      )}
    </>
  );
}

function ProductCatalogExt({ kind, title, label1, label2, canEdit }) {
  const toast = useToast();
  const [name, setName] = useState('');
  const [detail, setDetail] = useState('');
  const { data: items, loading, reload } = useLoad(() => api.get(`/v3/api/catalog-ext/items/${kind}`), [kind]);

  const add = async () => {
    if (!name.trim()) return;
    const data = { detail };
    if (kind === 'StockMovement') {
      const products = await api.get('/v3/api/products?q=' + encodeURIComponent(name.trim()));
      const matches = products.filter((p) => [p.code, p.name].includes(name.trim()));
      if (matches.length !== 1) return toast.error('Tek bir ürünü belirleyen tam ürün kodunu veya adını girin.');
      data.productId = matches[0].id;
    }
    await api.post('/v3/api/catalog-ext/items/' + kind, { name, code: kind, data, isActive: true });
    setName('');
    setDetail('');
    toast('Kayıt eklendi.');
    await reload();
  };

  return (
    <Card title={title}>
      {canEdit && (
        <div className="row g-2 mb-3">
          <div className="col-md-4"><input className="form-control" placeholder={label1} value={name} onChange={(e) => setName(e.target.value)} /></div>
          <div className="col-md-6"><input className="form-control" placeholder={label2} value={detail} onChange={(e) => setDetail(e.target.value)} /></div>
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
      ) : <Empty icon="box-seam" text="Henüz kayıt bulunmuyor." />}
    </Card>
  );
}
