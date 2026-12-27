import { useEffect, useId, useRef, useState } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router';
import { api } from '../api.js';
import { useTenantLogo } from './useTenantLogo.js';
import { ROLE_LABELS } from '../format.js';
import { useSession } from '../session.jsx';
import { useLoad, useToast } from './ui.jsx';
import { Brand, LegalStrip } from './Brand.jsx';
import { Icon } from './Icon.jsx';
import { readAppearance, resolvedTheme, saveAppearance } from '../theme.js';

export const MENU = [
  { to: '/', icon: 'panel', label: 'Panel', end: true },
  {
    label: 'Faturalar', icon: 'invoices', size: 'medium', prefix: ['/invoices', '/incoming', '/earsiv-reports'],
    columns: [
      {
        title: 'Fatura Yönetimi', icon: 'receipt',
        items: [
          { to: '/invoices', icon: 'list-ul', label: 'Tüm Faturalar', policy: 'InvoiceRead' },
          { to: '/invoices/new', icon: 'plus-circle', label: 'Yeni Fatura', policy: 'InvoiceCreate' },
          { to: '/invoices?status=Draft', icon: 'file-earmark', label: 'Taslak Faturalar', policy: 'InvoiceRead' },
          { to: '/incoming', icon: 'inbox', label: 'Gelen Faturalar', policy: 'IncomingManage' },
          { to: '/invoices?outgoingOnly=true', icon: 'send', label: 'Giden Faturalar', policy: 'InvoiceRead' },
        ],
      },
      {
        title: 'Fatura Türleri', icon: 'file-earmark-code',
        items: [
          { to: '/invoices?documentType=EFatura', icon: 'patch-check', label: 'E-Fatura', policy: 'InvoiceRead' },
          { to: '/invoices?documentType=EArsiv', icon: 'archive', label: 'E-Arşiv Fatura', policy: 'InvoiceRead' },
          { to: '/incoming', icon: 'box-arrow-in-down', label: 'Alış Faturaları', policy: 'IncomingManage' },
          { to: '/invoices?typeCode=SATIS', icon: 'box-arrow-up', label: 'Satış Faturaları', policy: 'InvoiceRead' },
          { to: '/invoices?typeCode=IADE', icon: 'arrow-return-left', label: 'İade Faturaları', policy: 'InvoiceRead' },
        ],
      },
      {
        title: 'Fatura İşlemleri', icon: 'layers',
        items: [
          { to: '/invoices?status=AwaitingApproval', icon: 'clock', label: 'Onay Bekleyenler', policy: 'InvoiceRead' },
          { to: '/invoices?status=Approved', icon: 'pen', label: 'İmza Bekleyenler', policy: 'InvoiceRead' },
          { to: '/invoices?status=Cancelled', icon: 'x-square', label: 'İptal Edilenler', policy: 'InvoiceRead' },
          { to: '/invoices?status=Failed', icon: 'exclamation-circle', label: 'Hatalı Faturalar', policy: 'InvoiceRead' },
          { to: '/orders?tab=bulk-invoice', icon: 'stack', label: 'Toplu Fatura İşlemleri', policy: 'OrderRead' },
          { to: '/earsiv-reports', icon: 'calendar2-check', label: 'e-Arşiv Raporları', policy: 'InvoiceRead' },
        ],
      },
    ],
    footer: {
      note: 'Resmi UBL-TR & GİB e-Belge İşlemleri',
      actions: [
        { to: '/invoices', icon: 'list-ul', label: 'Tüm Faturalar', policy: 'InvoiceRead' },
        { to: '/invoices/new', icon: 'plus-lg', label: 'Yeni Fatura', primary: true, policy: 'InvoiceCreate' },
      ],
    },
  },
  {
    label: 'Siparişler', icon: 'bag-check', size: 'wide', prefix: ['/orders'],
    columns: [
      {
        title: 'Sipariş Yönetimi', icon: 'bag',
        items: [
          { to: '/orders', icon: 'grid', label: 'Tüm Siparişler', policy: 'OrderRead' },
          { to: '/orders?status=New', icon: 'stars', label: 'Yeni Siparişler', policy: 'OrderRead' },
          { to: '/orders?status=PendingApproval', icon: 'clock-history', label: 'Onay Bekleyenler', policy: 'OrderRead' },
          { to: '/orders?status=Preparing', icon: 'box-seam', label: 'Hazırlanan Siparişler', policy: 'OrderRead' },
          { to: '/orders?status=Completed', icon: 'check2-circle', label: 'Tamamlanan Siparişler', policy: 'OrderRead' },
          { to: '/orders?tab=new', icon: 'plus-circle', label: 'Manuel Sipariş Oluştur', policy: 'OrderManage' },
        ],
      },
      {
        title: 'Satış Kanalları', icon: 'shop',
        items: [
          { to: '/orders?channel=Marketplace', icon: 'shop', label: 'Pazaryeri Siparişleri', policy: 'OrderRead' },
          { to: '/orders?channel=Webhook', icon: 'globe', label: 'E-Ticaret Siparişleri', policy: 'OrderRead' },
          { to: '/orders?channel=Manual', icon: 'pencil-square', label: 'Manuel Siparişler', policy: 'OrderRead' },
          { to: '/orders?foreignOnly=true', icon: 'airplane', label: 'Yurt Dışı Siparişleri', policy: 'OrderRead' },
          { to: '/reports?key=sales-stores', icon: 'building', label: 'Mağaza Bazlı Siparişler', policy: 'ReportRead' },
          { to: '/orders?tab=sync', icon: 'arrow-repeat', label: 'Sipariş Aktarımı', policy: 'OrderManage' },
        ],
      },
      {
        title: 'Faturalandırma', icon: 'receipt-cutoff',
        items: [
          { to: '/orders?invoiceStatus=Pending', icon: 'hourglass', label: 'Fatura Bekleyen Siparişler', policy: 'OrderRead' },
          { to: '/orders?invoiceStatus=Invoiced', icon: 'file-earmark-check', label: 'Faturalandırılmış Siparişler', policy: 'OrderRead' },
          { to: '/orders?invoiceStatus=Failed', icon: 'exclamation-diamond', label: 'Hatalı Faturalandırmalar', policy: 'OrderRead' },
          { to: '/orders?tab=bulk-invoice', icon: 'layers', label: 'Toplu Fatura Oluşturma', policy: 'OrderManage' },
          { to: '/orders?tab=rules', icon: 'lightning-charge', label: 'Otomatik Faturalandırma', policy: 'OrderRead' },
          { to: '/settings/messages', icon: 'mailbox', label: 'Fatura Gönderim Durumları', policy: 'MessagingManage' },
        ],
      },
      {
        title: 'Kargo ve Teslimat', icon: 'truck',
        items: [
          { to: '/orders?fulfillmentStatus=Unfulfilled', icon: 'hourglass-split', label: 'Kargo Bekleyen Siparişler', policy: 'OrderRead' },
          { to: '/orders?fulfillmentStatus=Shipped', icon: 'send', label: 'Kargoya Verilenler', policy: 'OrderRead' },
          { to: '/orders?fulfillmentStatus=Delivered', icon: 'house-check', label: 'Teslim Edilenler', policy: 'OrderRead' },
          { to: '/orders?fulfillmentStatus=DeliveryFailed', icon: 'exclamation-triangle', label: 'Teslim Edilemeyenler', policy: 'OrderRead' },
          { to: '/cargo?tab=labels', icon: 'upc-scan', label: 'Kargo Etiketi Oluşturma', policy: 'CargoRead' },
          { to: '/orders?tab=shipping', icon: 'boxes', label: 'Toplu Kargo İşlemleri', policy: 'OrderManage' },
        ],
      },
      {
        title: 'İptal ve İade', icon: 'arrow-counterclockwise',
        items: [
          { to: '/orders?status=CancelRequested', icon: 'slash-circle', label: 'İptal Talepleri', policy: 'OrderRead' },
          { to: '/orders?status=Cancelled', icon: 'x-octagon', label: 'İptal Edilen Siparişler', policy: 'OrderRead' },
          { to: '/orders?status=ReturnRequested', icon: 'arrow-return-left', label: 'İade Talepleri', policy: 'OrderRead' },
          { to: '/orders?status=Returned', icon: 'check-square', label: 'İade Edilen Siparişler', policy: 'OrderRead' },
          { to: '/orders?status=ExchangeRequested', icon: 'arrow-left-right', label: 'Değişim Talepleri', policy: 'OrderRead' },
          { to: '/orders?status=RefundProcessing', icon: 'cash-coin', label: 'Geri Ödeme İşlemleri', policy: 'OrderRead' },
        ],
      },
      {
        title: 'Sipariş Ayarları', icon: 'gear',
        items: [
          { to: '/orders?tab=rules', icon: 'sliders', label: 'Sipariş Kuralları', policy: 'OrderRead' },
          { to: '/orders?tab=rules', icon: 'diagram-3', label: 'Otomasyon Kuralları', policy: 'OrderRead' },
          { to: '/orders?tab=statuses', icon: 'toggles', label: 'Sipariş Durum Ayarları', policy: 'OrderRead' },
          { to: '/orders?tab=templates', icon: 'file-text', label: 'Sipariş Şablonları', policy: 'OrderRead' },
          { to: '/orders?tab=sync-logs', icon: 'clock-history', label: 'Senkronizasyon Geçmişi', policy: 'OrderRead' },
          { to: '/orders?tab=failed-imports', icon: 'bug', label: 'Hatalı Sipariş Aktarımları', policy: 'OrderRead' },
        ],
      },
    ],
    footer: {
      note: 'Sipariş Genel Bakış · Tüm modüllerle 1-1 entegre',
      actions: [
        { to: '/orders', icon: 'speedometer2', label: 'Sipariş Genel Bakış', policy: 'OrderRead' },
        { to: '/orders?tab=new', icon: 'plus-lg', label: 'Yeni Sipariş', primary: true, policy: 'OrderManage' },
      ],
    },
  },
  {
    label: 'Kargo', icon: 'truck', size: 'wide', prefix: ['/cargo', '/shipping'],
    columns: [
      {
        title: 'Gönderi Yönetimi', icon: 'box-seam',
        items: [
          { to: '/cargo?tab=shipments', icon: 'truck', label: 'Gönderiler', policy: 'CargoRead' },
          { to: '/cargo?tab=create', icon: 'plus-square', label: 'Yeni Kargo Oluştur', policy: 'CargoManage' },
          { to: '/cargo?tab=movements', icon: 'signpost-split', label: 'Kargo Hareketleri', policy: 'CargoRead' },
          { to: '/cargo?tab=shipments&status=Teslim%20Edildi', icon: 'check2-circle', label: 'Teslim Edilenler', policy: 'CargoRead' },
          { to: '/cargo?tab=shipments&status=%C4%B0ptal%20Edildi', icon: 'x-circle', label: 'İptal Edilen Gönderiler', policy: 'CargoRead' },
        ],
      },
      {
        title: 'Etiket ve Barkod', icon: 'upc-scan',
        items: [
          { to: '/cargo?tab=labels', icon: 'upc-scan', label: 'Kargo Etiketleri', policy: 'CargoRead' },
          { to: '/cargo?tab=labels', icon: 'printer', label: 'Barkod Yazdırma', policy: 'CargoRead' },
          { to: '/orders?tab=shipping', icon: 'boxes', label: 'Toplu Etiket İşlemleri', policy: 'OrderManage' },
        ],
      },
      {
        title: 'İade Yönetimi', icon: 'arrow-return-left',
        items: [
          { to: '/cargo?tab=returns', icon: 'arrow-return-left', label: 'İade Kodları', policy: 'CargoRead' },
          { to: '/cargo?tab=create-return', icon: 'qr-code', label: 'İade Kodu Oluştur', policy: 'CargoManage' },
          { to: '/cargo?tab=shipments&status=%C4%B0ade%20S%C3%BCre%C3%A7inde', icon: 'box-arrow-in-left', label: 'İade Gönderileri', policy: 'CargoRead' },
        ],
      },
      {
        title: 'Yapılandırma', icon: 'sliders2',
        items: [
          { to: '/cargo?tab=settings', icon: 'buildings', label: 'Kargo Firmaları', policy: 'CargoRead' },
          { to: '/cargo?tab=settings', icon: 'gear-wide-connected', label: 'Kargo Ayarları', policy: 'CargoRead' },
          { to: '/cargo?tab=settings&carrier=Kargonomi', icon: 'key', label: 'Kargonomi Ayarları', policy: 'CargoManage' },
          { to: '/cargo?tab=settings', icon: 'plug', label: 'Taşıyıcı Entegrasyonları', policy: 'CargoRead' },
        ],
      },
    ],
    footer: {
      note: 'Kargonomi & 10 Resmi Taşıyıcı Entegrasyonu',
      actions: [
        { to: '/cargo?tab=settings', icon: 'buildings', label: 'Kargo Firmaları', policy: 'CargoRead' },
        { to: '/cargo?tab=create', icon: 'calculator', label: 'Canlı Fiyat Karşılaştır', primary: true, policy: 'CargoManage' },
      ],
    },
  },
  {
    label: 'Kayıtlar', icon: 'users', size: 'narrow', prefix: ['/customers', '/products'],
    columns: [
      {
        title: 'Cari Yönetimi', icon: 'person-vcard',
        items: [
          { to: '/customers', icon: 'person-vcard', label: 'Cari Kartlar', policy: 'InvoiceRead' },
          { to: '/customers?tab=customers', icon: 'people', label: 'Müşteriler', policy: 'InvoiceRead' },
          { to: '/customers?tab=suppliers', icon: 'buildings', label: 'Tedarikçiler', policy: 'InvoiceRead' },
          { to: '/customers?new=1', icon: 'person-plus', label: 'Yeni Cari Kart', policy: 'CatalogManage' },
          { to: '/customers?tab=ledger', icon: 'journal-text', label: 'Cari Hesap Hareketleri', policy: 'InvoiceRead' },
          { to: '/customers?tab=groups', icon: 'collection', label: 'Cari Grupları', policy: 'InvoiceRead' },
        ],
      },
      {
        title: 'Ürün ve Hizmet Yönetimi', icon: 'boxes',
        items: [
          { to: '/products', icon: 'box-seam', label: 'Ürün & Hizmetler', policy: 'InvoiceRead' },
          { to: '/products?new=1', icon: 'plus-square', label: 'Yeni Ürün / Hizmet', policy: 'CatalogManage' },
          { to: '/products?tab=categories', icon: 'tags', label: 'Kategoriler', policy: 'InvoiceRead' },
          { to: '/products?tab=units', icon: 'rulers', label: 'Birim Tanımları', policy: 'InvoiceRead' },
          { to: '/products?tab=prices', icon: 'currency-exchange', label: 'Fiyat Listeleri', policy: 'InvoiceRead' },
          { to: '/products?tab=taxes', icon: 'percent', label: 'Vergi Tanımları', policy: 'InvoiceRead' },
        ],
      },
    ],
    footer: {
      note: 'Cari, Ürün, Stok ve Resmi Vergi Tanımları',
      actions: [
        { to: '/customers', icon: 'person-vcard', label: 'Cariler', policy: 'InvoiceRead' },
        { to: '/products', icon: 'box-seam', label: 'Ürünler', policy: 'InvoiceRead' },
      ],
    },
  },
  {
    label: 'Belgeler', icon: 'folder2-open', size: 'narrow', prefix: ['/documents'],
    columns: [
      {
        title: 'Elektronik Belgeler', icon: 'file-earmark-zip',
        items: [
          { to: '/documents?view=all', icon: 'archive', label: 'Belge Arşivi', policy: 'InvoiceRead' },
          { to: '/documents?view=xml', icon: 'filetype-xml', label: 'UBL-TR / XML Belgeleri', policy: 'InvoiceRead' },
          { to: '/documents?view=pdf', icon: 'filetype-pdf', label: 'PDF Belgeleri', policy: 'InvoiceRead' },
          { to: '/documents?view=signed', icon: 'patch-check-fill', label: 'İmzalanmış Belgeler', policy: 'InvoiceRead' },
          { to: '/documents?view=incoming', icon: 'inbox', label: 'Gelen Faturalar', policy: 'IncomingManage' },
        ],
      },
      {
        title: 'Belge Yönetimi', icon: 'tools',
        items: [
          { to: '/documents?view=import', icon: 'upload', label: 'Belge İçe Aktarma', policy: 'IncomingManage' },
          { to: '/documents?view=export', icon: 'download', label: 'Belge Dışa Aktarma', policy: 'InvoiceRead' },
          { to: '/documents?view=templates', icon: 'layout-text-window-reverse', label: 'Belge Şablonları', policy: 'InvoiceRead' },
          { to: '/documents?view=xslt', icon: 'filetype-html', label: 'XSLT Tasarımları', policy: 'InvoiceRead' },
          { to: '/documents?view=history', icon: 'clock-history', label: 'Belge İşlem Geçmişi', policy: 'AuditRead' },
        ],
      },
    ],
    footer: {
      note: 'e-Belge Arşivi, XAdES İmza ve UBL-TR Araçları',
      actions: [
        { to: '/documents?view=all', icon: 'folder2-open', label: 'Arşive Git', policy: 'InvoiceRead' },
        { to: '/documents?view=import', icon: 'cloud-arrow-up', label: 'XML Doğrula / Aktar', primary: true, policy: 'IncomingManage' },
      ],
    },
  },
  {
    label: 'Raporlar', icon: 'bar-chart-line', size: 'wide', prefix: ['/reports'],
    columns: [
      {
        title: 'Satış Raporları', icon: 'graph-up-arrow',
        items: [
          { to: '/reports?key=sales-products', icon: 'box', label: 'Ürün Satış Analizi', policy: 'ReportRead' },
          { to: '/reports?key=top-products', icon: 'trophy', label: 'En Çok Satan Ürünler', policy: 'ReportRead' },
          { to: '/reports?key=least-products', icon: 'graph-down', label: 'En Az Satan Ürünler', policy: 'ReportRead' },
          { to: '/reports?key=sales-categories', icon: 'tags', label: 'Kategori Bazlı Satışlar', policy: 'ReportRead' },
          { to: '/reports?key=sales-stores', icon: 'shop-window', label: 'Mağaza İstatistikleri', policy: 'ReportRead' },
          { to: '/reports?key=sales-regions', icon: 'geo-alt', label: 'Bölgesel Satış Analizi', policy: 'ReportRead' },
        ],
      },
      {
        title: 'Finans Raporları', icon: 'cash-stack',
        items: [
          { to: '/reports?key=finance-cashflow', icon: 'cash-coin', label: 'Gelir ve Gider', policy: 'ReportRead' },
          { to: '/reports?key=finance-pnl', icon: 'pie-chart', label: 'Kâr ve Zarar', policy: 'ReportRead' },
          { to: '/reports?key=finance-vat', icon: 'percent', label: 'KDV Raporu', policy: 'ReportRead' },
          { to: '/reports?key=finance-commissions', icon: 'receipt', label: 'Komisyonlar', policy: 'ReportRead' },
          { to: '/reports?key=finance-settlements', icon: 'bank', label: 'Hakediş ve Mutabakat', policy: 'ReportRead' },
          { to: '/reports?key=finance-payments', icon: 'credit-card', label: 'Tahsilat ve Ödemeler', policy: 'ReportRead' },
        ],
      },
      {
        title: 'Stok Raporları', icon: 'boxes',
        items: [
          { to: '/reports?key=stock-current', icon: 'clipboard-data', label: 'Güncel Stok Durumu', policy: 'ReportRead' },
          { to: '/reports?key=stock-critical', icon: 'exclamation-octagon', label: 'Kritik Stoklar', policy: 'ReportRead' },
          { to: '/reports?key=stock-movements', icon: 'arrow-left-right', label: 'Stok Hareketleri', policy: 'ReportRead' },
          { to: '/reports?key=stock-valuation', icon: 'calculator', label: 'Stok Değerleme', policy: 'ReportRead' },
          { to: '/reports?key=stock-warehouse', icon: 'building', label: 'Depo İstatistikleri', policy: 'ReportRead' },
          { to: '/reports?key=stock-dead', icon: 'pause-circle', label: 'Hareketsiz Ürünler', policy: 'ReportRead' },
        ],
      },
      {
        title: 'Sipariş ve Kargo', icon: 'cart3',
        items: [
          { to: '/reports?key=ops-orders', icon: 'cart-check', label: 'Sipariş Analizi', policy: 'ReportRead' },
          { to: '/reports?key=ops-returns', icon: 'arrow-return-left', label: 'İptal ve İade Raporu', policy: 'ReportRead' },
          { to: '/reports?key=ops-uninvoiced', icon: 'receipt', label: 'Faturalanmamış Siparişler', policy: 'ReportRead' },
          { to: '/reports?key=ops-cargo', icon: 'truck', label: 'Kargo Raporu', policy: 'ReportRead' },
          { to: '/reports?key=ops-cargo-cost', icon: 'currency-lira', label: 'Kargo Maliyetleri', policy: 'ReportRead' },
          { to: '/reports?key=ops-delivery', icon: 'truck-flatbed', label: 'Teslimat Performansı', policy: 'ReportRead' },
        ],
      },
      {
        title: 'Müşteri ve Fatura', icon: 'people',
        items: [
          { to: '/reports?key=crm-customers', icon: 'person-lines-fill', label: 'Müşteri Analizi', policy: 'ReportRead' },
          { to: '/reports?key=crm-ledger', icon: 'journal-text', label: 'Cari Hesap Raporu', policy: 'ReportRead' },
          { to: '/reports?key=inv-buysell', icon: 'file-earmark-spreadsheet', label: 'Alış ve Satış Faturaları', policy: 'ReportRead' },
          { to: '/reports?key=inv-edoc', icon: 'send-check', label: 'E-Fatura ve E-Arşiv', policy: 'ReportRead' },
          { to: '/reports?key=inv-cancelled', icon: 'file-earmark-x', label: 'İptal ve İade Faturaları', policy: 'ReportRead' },
          { to: '/reports?key=inv-failed', icon: 'x-octagon', label: 'Hatalı Faturalar', policy: 'ReportRead' },
        ],
      },
      {
        title: 'Rapor Yönetimi', icon: 'gear',
        items: [
          { to: '/reports?key=executive', icon: 'award', label: 'Patron Raporu', policy: 'ReportRead' },
          { to: '/reports?key=custom', icon: 'sliders', label: 'Özel Rapor Oluştur', policy: 'ReportRead' },
          { to: '/reports?key=mgmt-templates', icon: 'layout-text-window', label: 'Rapor Şablon Ayarları', policy: 'ReportRead' },
          { to: '/reports?key=mgmt-requested', icon: 'inbox', label: 'Talep Edilmiş Raporlar', policy: 'ReportRead' },
          { to: '/reports?key=schedules', icon: 'calendar-check', label: 'Zamanlanmış Raporlar', policy: 'ReportRead' },
          { to: '/reports?key=mgmt-history', icon: 'clock-history', label: 'Rapor Geçmişi', policy: 'ReportRead' },
        ],
      },
    ],
    footer: {
      note: 'Tüm Raporlarda Anında Excel (.xlsx) ve PDF Çıktısı',
      actions: [
        { to: '/reports?key=summary', icon: 'bar-chart-line', label: 'Genel Rapor Özeti', policy: 'ReportRead' },
        { to: '/reports?key=executive', icon: 'file-earmark-pdf', label: 'Patron Raporu', primary: true, policy: 'ReportRead' },
      ],
    },
  },
  {
    label: 'GİB', icon: 'shield', size: 'medium', prefix: ['/efatura-portal', '/gib-portal', '/esign', '/tax-offices', '/settings/certificate'],
    columns: [
      {
        title: 'Portal & Bağlantı', icon: 'bank',
        items: [
          { to: '/gib-portal', icon: 'plug', label: 'E-Arşiv Portal Bağlantısı', policy: 'GibPortal' },
          { to: '/efatura-portal', icon: 'patch-check', label: 'E-Fatura Portal Bağlantısı', policy: 'GibPortal' },
          { to: '/gib-portal/documents', icon: 'files', label: 'Portal Belgeleri', policy: 'GibPortal' },
          { to: '/settings/gib-connections', icon: 'diagram-3', label: 'Doğrudan GİB Bağlantıları', policy: 'IntegrationManage' },
          { to: '/settings/audit', icon: 'clock-history', label: 'Bağlantı Geçmişi', policy: 'AuditRead' },
        ],
      },
      {
        title: 'Belge İşlemleri', icon: 'search',
        items: [
          { to: '/gib-portal?tab=lookup', icon: 'search', label: 'Mükellef Sorgulama', policy: 'GibPortal' },
          { to: '/invoices', icon: 'file-earmark-check', label: 'Belge Durumu Sorgulama', policy: 'InvoiceRead' },
          { to: '/incoming', icon: 'inbox', label: 'Gelen Faturalar', policy: 'IncomingManage' },
          { to: '/earsiv-reports', icon: 'calendar2-check', label: 'e-Arşiv Raporları', policy: 'InvoiceRead' },
          { to: '/invoices?status=Cancelled', icon: 'file-earmark-x', label: 'İptal ve İtiraz İşlemleri', policy: 'InvoiceRead' },
        ],
      },
      {
        title: 'E-İmza / Mali Mühür', icon: 'patch-check',
        items: [
          { to: '/settings/certificate', icon: 'usb-symbol', label: 'E-İmza / Mali Mühür Bağlantısı' },
          { to: '/documents?view=import', icon: 'code-slash', label: 'UBL-TR Doğrulama', policy: 'IncomingManage' },
          { to: '/settings/audit', icon: 'card-checklist', label: 'İşlem Kayıtları', policy: 'AuditRead' },
          { to: '/invoices?status=Failed', icon: 'exclamation-circle', label: 'Başarısız İşlemler', policy: 'InvoiceRead' },
        ],
      },
    ],
    footer: {
      note: 'T.C. GİB e-Arşiv, e-Fatura & Web E-İmza Merkezi',
      actions: [
        { to: '/settings/certificate', icon: 'usb-symbol', label: 'E-İmza / Mali Mühür' },
        { to: '/gib-portal/documents', icon: 'files', label: 'Portal Belgeleri', policy: 'GibPortal' },
        { to: '/gib-portal?test-user=1', icon: 'person-plus', label: 'Test Kullanıcısı Al', primary: true, policy: 'GibPortal' },
      ],
    },
  },
  { to: '/settings', icon: 'settings', label: 'Ayarlar' },
];

function useDropdown() {
  const [open, setOpen] = useState(false);
  const ref = useRef(null);
  const location = useLocation();
  useEffect(() => { setOpen(false); }, [location.pathname, location.search]);
  useEffect(() => {
    if (!open) return undefined;
    const closeOutside = (e) => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
    const onKey = (e) => {
      if (e.key === 'Escape' && ref.current?.contains(e.target)) {
        e.preventDefault();
        setOpen(false);
        ref.current.querySelector('button[aria-expanded]')?.focus();
      }
    };
    document.addEventListener('pointerdown', closeOutside);
    document.addEventListener('focusin', closeOutside);
    ref.current?.addEventListener('keydown', onKey);
    const menu = ref.current;
    return () => {
      document.removeEventListener('pointerdown', closeOutside);
      document.removeEventListener('focusin', closeOutside);
      menu?.removeEventListener('keydown', onKey);
    };
  }, [open]);
  return { open, setOpen, ref };
}

function NavDropdown({ entry }) {
  const { open, setOpen, ref } = useDropdown();
  const id = useId();
  const location = useLocation();
  const active = (entry.prefix || []).some((p) => location.pathname === p || location.pathname.startsWith(`${p}/`));
  const sizeClass = entry.size === 'narrow' ? 'mega-menu-narrow' : entry.size === 'medium' ? 'mega-menu-medium' : '';
  return (
    <li className={`nav-item mega-dropdown ${open ? 'show' : ''}`} ref={ref}>
      <button type="button" className={`nav-link ${active ? 'active' : ''}`} aria-expanded={open} aria-controls={id} onClick={() => setOpen(!open)}>
        <Icon name={entry.icon} />{entry.label}
      </button>
      {open && (
        <div id={id} className={`mega-menu ${sizeClass}`} role="region" aria-label={entry.label}>
          <div className="mega-grid">
            {entry.columns.map((col) => (
              <div className="mega-col" key={col.title}>
                <div className="mega-col-title"><i className={`bi bi-${col.icon}`} aria-hidden="true" />{col.title}</div>
                <ul className="mega-col-list">
                  {col.items.map((i) => (
                    <li key={i.to + i.label}>
                      <Link className={`mega-link ${location.pathname + location.search === i.to ? 'active' : ''}`} to={i.to} onClick={() => setOpen(false)}>
                        <i className={`bi bi-${i.icon}`} aria-hidden="true" />
                        <span>{i.label}</span>
                      </Link>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
          {entry.footer && (
            <div className="mega-footer">
              <div className="mega-footer-title"><i className="bi bi-compass" aria-hidden="true" />{entry.footer.note}</div>
              <div className="mega-footer-actions">
                {entry.footer.actions.map((a) => (
                  <Link key={a.to + a.label} to={a.to} onClick={() => setOpen(false)}
                    className={`btn btn-sm ${a.primary ? 'btn-primary' : 'btn-outline-secondary'}`}>
                    <i className={`bi bi-${a.icon} me-1`} aria-hidden="true" />{a.label}
                  </Link>
                ))}
              </div>
            </div>
          )}
        </div>
      )}
    </li>
  );
}

function ApiLinks() {
  const session = useSession();
  return (
    <>
        <li><a className="dropdown-item" href="/swagger" target="_blank" rel="noopener noreferrer"><i className="bi bi-braces me-2" />Swagger UI</a></li>
        <li><a className="dropdown-item" href="/redoc" target="_blank" rel="noopener noreferrer"><i className="bi bi-book me-2" />API dokümantasyonu (ReDoc)</a></li>
        <li><Link className="dropdown-item" to="/developers"><i className="bi bi-code-square me-2" />Geliştirici dokümanı</Link></li>
        {session.can('ApiKeyManage') && <li><Link className="dropdown-item" to="/settings/api-keys"><i className="bi bi-key me-2" />API anahtarları</Link></li>}
    </>
  );
}

function TenantLogo() {
  const session = useSession();
  const url = useTenantLogo(session.tenant?.id);
  if (!url) return null;
  return <img className="navbar-tenant-logo d-none d-md-inline" src={url} alt={session.tenant?.name || 'Firma logosu'} />;
}

function ThemeToggle() {
  const [theme, setTheme] = useState(() => resolvedTheme(readAppearance().theme));
  const next = theme === 'dark' ? 'light' : 'dark';
  return (
    <button type="button" className="dropdown-item" title={next === 'dark' ? 'Koyu tema' : 'Açık tema'}
      onClick={() => {
        saveAppearance({ ...readAppearance(), theme: next });
        setTheme(next);
      }}>
      <i className={`bi bi-${theme === 'dark' ? 'sun' : 'moon-stars'} me-2`} aria-hidden="true" />
      {next === 'dark' ? 'Koyu temaya geç' : 'Açık temaya geç'}
    </button>
  );
}

function TenantSwitcher() {
  const session = useSession();
  const toast = useToast();
  const { data, loading, error, reload } = useLoad(() => api.get('/v3/api/tenants'), []);
  if (error) return <button type="button" className="btn btn-outline-danger btn-sm" onClick={reload} title={error.message}>Firmaları tekrar yükle</button>;
  return (
    <select className="form-select form-select-sm tenant-switch" aria-label="Firma seç" value={session.tenantOverride || ''} disabled={loading}
      onChange={async (e) => {
        const id = e.target.value;
        const selected = data?.find((tenant) => tenant.id === id);
        if (await session.selectTenant(id)) {
          toast(selected ? `${selected.name} seçildi.` : 'Firma bağlamı kaldırıldı.', 'info');
        }
      }}>
      <option value="">{loading ? 'Firmalar yükleniyor…' : 'Platform geneli'}</option>
      {(data || []).filter((tenant) => tenant.isActive).map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
    </select>
  );
}

function UserMenu() {
  const session = useSession();
  const navigate = useNavigate();
  const toast = useToast();
  const { open, setOpen, ref } = useDropdown();
  const p = session.permissions;
  return (
    <div className="dropdown" ref={ref}>
      <button className="btn btn-sm user-chip d-flex align-items-center gap-2" type="button" aria-expanded={open} onClick={() => setOpen(!open)}>
        <span className="app-account-icon"><Icon name="person" /></span>
        Hesabım
        <Icon name="chevron" />
      </button>
      <ul className={`dropdown-menu dropdown-menu-end shadow ${open ? 'show' : ''}`} style={{ right: 0, minWidth: '16rem' }}>
        <li className="px-3 py-2">
          <div className="fw-semibold">{p.displayName || p.userId}</div>
          {session.tenant?.name && <div className="small">{session.tenant.name}</div>}
          <div className="small text-body-secondary">{p.roles.map((r) => ROLE_LABELS[r] || r).join(', ')}</div>
        </li>
        {session.hasRole('PlatformSuperAdmin') && <li className="px-3 py-2"><TenantSwitcher /></li>}
        <li><hr className="dropdown-divider" /></li>
        <li><Link className="dropdown-item" to="/settings/account" onClick={() => setOpen(false)}><i className="bi bi-person-gear me-2" />Hesabım ve güvenlik</Link></li>
        <li><Link className="dropdown-item" to="/settings/appearance" onClick={() => setOpen(false)}><i className="bi bi-palette me-2" />Görünüm</Link></li>
        <li><Link className="dropdown-item" to="/settings" onClick={() => setOpen(false)}><i className="bi bi-gear me-2" />Ayarlar</Link></li>
        <li><ThemeToggle /></li>
        <li><hr className="dropdown-divider" /></li>
        <ApiLinks />
        <li><hr className="dropdown-divider" /></li>
        <li>
          <button className="dropdown-item text-danger" type="button" onClick={async () => {
            setOpen(false);
            try {
              await session.logout();
              navigate('/login');
            } catch (error) {
              toast.error(error);
            }
          }}><i className="bi bi-box-arrow-right me-2" aria-hidden="true" />Çıkış</button>
        </li>
      </ul>
    </div>
  );
}

function InvoiceSearch() {
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  return (
    <form className="app-search" role="search" onSubmit={(event) => {
      event.preventDefault();
      const q = query.trim();
      if (q) navigate({ pathname: '/invoices', search: new URLSearchParams({ q }).toString() });
    }}>
      <Icon name="search" />
      <input className="form-control" type="search" aria-label="Faturalarda ara" placeholder="Ara…" maxLength={100} value={query} onChange={(event) => setQuery(event.target.value)} />
    </form>
  );
}

export function Layout({ children }) {
  const session = useSession();
  const [collapsed, setCollapsed] = useState(true);
  const location = useLocation();
  const menuToggle = useRef(null);
  useEffect(() => {
    setCollapsed(true);
    window.scrollTo(0, 0);
  }, [location.pathname]);

  const visible = MENU
    .map((e) => {
      if (!e.columns) return e;
      const columns = e.columns
        .map((c) => ({ ...c, items: c.items.filter((i) => !i.policy || session.can(i.policy)) }))
        .filter((c) => c.items.length > 0);
      const footer = e.footer ? {
        ...e.footer,
        actions: e.footer.actions.filter((a) => !a.policy || session.can(a.policy)),
      } : null;
      return { ...e, columns, footer };
    })
    .filter((e) => !e.columns || e.columns.length > 0);

  return (
    <div className="app-shell">
      <a className="visually-hidden-focusable app-skip" href="#app-main" onClick={(event) => {
        event.preventDefault();
        document.getElementById('app-main')?.focus();
      }}>Ana içeriğe geç</a>
      <nav className="navbar navbar-expand-xl app-navbar sticky-top" aria-label="Ana menü" onKeyDown={(event) => {
        if (event.key === 'Escape' && !event.defaultPrevented && !collapsed) {
          setCollapsed(true);
          menuToggle.current?.focus();
        }
      }}>
        <div className="container-fluid px-3 px-xl-4">
          <div className="app-nav-brand">
            <Link className="navbar-brand" to="/"><Brand /></Link>
            <TenantLogo />
          </div>
          <button ref={menuToggle} className="navbar-toggler" type="button" aria-controls="app-nav" aria-expanded={!collapsed} aria-label="Menüyü aç/kapat" onClick={() => setCollapsed(!collapsed)}>
            <Icon name="menu" />
          </button>
          <div className={`collapse navbar-collapse ${collapsed ? '' : 'show'}`} id="app-nav">
            <ul className="navbar-nav app-primary-nav mb-2 mb-xl-0">
              {visible.map((e) => (e.columns
                ? <NavDropdown key={e.label} entry={e} />
                : (
                  <li className="nav-item" key={e.to}>
                    <NavLink className="nav-link" to={e.to} end={e.end}><Icon name={e.icon} />{e.label}</NavLink>
                  </li>
                )))}
            </ul>
            <div className="app-nav-tools d-flex flex-wrap align-items-center gap-2 pb-2 pb-xl-0">
              {session.can('InvoiceRead') && session.tenant && <InvoiceSearch />}
              {session.permissions?.portalEnabled && session.can('GibPortal') && session.tenant && <Link className="btn btn-primary app-test-link" to="/gib-portal?test-user=1"><Icon name="test" />Test Kullanıcı Al</Link>}
              <UserMenu />
            </div>
          </div>
        </div>
      </nav>
      <main id="app-main" className="app-content container-fluid" tabIndex={-1}>{children}</main>
      <LegalStrip />
    </div>
  );
}
