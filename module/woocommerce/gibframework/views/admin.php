<?php

use GibFramework\WooCommerce\Config;
use GibFramework\WooCommerce\DeliveryException;
use GibFramework\WooCommerce\InvoicePayload;
use GibFramework\WooCommerce\Queue;
use GibFramework\WooCommerce\WebhookClient;

defined('ABSPATH') || exit;

$escape = static fn ($value): string => htmlspecialchars((string) $value, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
$timeZone = new DateTimeZone('Europe/Istanbul');
$date = static fn ($value): string => $value ? (new DateTimeImmutable('@' . (int) $value))->setTimezone($timeZone)->format('d.m.Y H:i') : '—';
$assetBase = defined('GIBFRAMEWORK_WOO_URL') ? rtrim(GIBFRAMEWORK_WOO_URL, '/') . '/assets/' : '';
$asset = static fn (string $name): string => $assetBase . $name . '?v=' . (defined('GIBFRAMEWORK_WOO_VERSION') ? GIBFRAMEWORK_WOO_VERSION : '3.0.0');
$icon = static fn (string $name): string => '<i class="bi bi-' . $name . '" aria-hidden="true"></i>';

$base = admin_url('admin.php');
$buildUrl = static function (array $query) use ($base): string {
    return $base . '?' . http_build_query(['page' => 'gibframework'] + $query);
};

$sections = ['invoices' => 'Faturalar', 'setup' => 'Kurulum', 'settings' => 'Ayarlar', 'logs' => 'İstek geçmişi'];
$section = is_string($_GET['section'] ?? null) && isset($sections[$_GET['section']]) ? $_GET['section'] : 'invoices';
$tabs = [
    'all' => 'Tümü',
    'pending' => 'Kuyrukta',
    'outbound' => 'Aktarılan',
    'draft' => 'Taslak / onay',
    'signature' => 'İmza bekleyen',
    'transmitting' => 'İmzalı / iletimde',
    'issued' => 'Kesinleşen',
    'errors' => 'İnceleme',
];
$tab = is_string($_GET['view'] ?? null) && isset($tabs[$_GET['view']]) ? $_GET['view'] : 'all';
$search = is_string($_GET['q'] ?? null) ? trim(substr(wp_unslash($_GET['q']), 0, 70)) : '';
$page = filter_var($_GET['gf_page'] ?? 1, FILTER_VALIDATE_INT, ['options' => ['min_range' => 1, 'max_range' => 1000000]]) ?: 1;
$perPage = 25;
$url = static fn (string $view, int $number = 1, string $query = ''): string => $buildUrl(['view' => $view, 'gf_page' => $number, 'q' => $query]);
$sectionUrl = static fn (string $name): string => $name === 'invoices' ? $buildUrl([]) : $buildUrl(['section' => $name]);

$labels = [
    'Draft' => 'Taslak', 'Validating' => 'Doğrulanıyor', 'Validated' => 'Doğrulandı', 'AwaitingApproval' => 'Onay bekliyor',
    'Approved' => 'Onaylandı', 'Signing' => 'İmza bekliyor', 'Signed' => 'İmzalandı', 'Queued' => 'İletim kuyruğunda',
    'Transmitting' => 'İletiliyor', 'Sent' => 'Gönderildi', 'Acknowledged' => 'Alındı', 'Delivered' => 'Teslim edildi',
    'Accepted' => 'Kabul edildi', 'InDoubt' => 'Sonuç belirsiz', 'Rejected' => 'Reddedildi', 'Cancelled' => 'İptal edildi',
    'Objected' => 'İtiraz edildi', 'Failed' => 'Başarısız',
];
$reasons = [
    'CONFIG_WEBHOOK_URL_MISSING' => 'Eklenti ayarlarında "Gelen adres (webhook URL)" boş.',
    'CONFIG_WEBHOOK_URL' => 'Gelen adres https://…/v3/api/hooks/{entegrasyon-id} biçiminde olmalı.',
    'CONFIG_SIGNING_SECRET_MISSING' => 'Eklenti ayarlarında "İmza anahtarı" boş.',
    'CONFIG_SIGNING_SECRET' => 'İmza anahtarı gfs_ ile başlayan 52 karakterlik değer olmalı.',
    'SIGNATURE_REJECTED' => 'Panel imzayı reddetti: imza anahtarı paneldekiyle aynı değil (anahtar yenilendiyse eklentiye de girin).',
    'PANEL_IP_DENIED' => 'Panelin site geneli IP kuralları isteği durdurdu. Ayarlar › Güvenlik › IP erişimi kurallarını kontrol edin.',
    'PANEL_TENANT_IP_DENIED' => 'Panelin firma IP listesi isteği engelledi. Firma IP erişim listesine WordPress çıkış IP\'sini ekleyin.',
    'CLOUDFLARE_BLOCKED' => 'Panelin önündeki Cloudflare isteği engelledi. Cloudflare WAF üzerinde /v3/api/hooks/ için Skip kuralı ekleyin.',
    'HTTP_403' => 'Panel erişimi reddetti (403). IP erişimi / Cloudflare / güvenlik duvarını kontrol edin.',
    'INTEGRATION_DISABLED' => 'Panelde WooCommerce / Webhook entegrasyonu kapalı ya da silinmiş. Entegrasyonu "Etkin" yapıp kaydedin.',
    'FRAMEWORK_CONNECTION' => 'Panele bağlanılamadı (DNS, SSL veya güvenlik duvarı).',
    'FRAMEWORK_RESPONSE' => 'Panelden beklenmeyen yanıt geldi.',
    'FRAMEWORK_REJECTED' => 'Panel faturayı kabul etmedi; ayrıntıya bakıp siparişi / müşteri bilgisini düzeltin ve yeniden deneyin.',
    'FRAMEWORK_IGNORED' => 'Panel isteği yok saydı.',
    'RATE_LIMITED' => 'Panel istek sınırına ulaşıldı; kısa süre sonra devam edilecek.',
    'CALLBACK_SIGNATURE' => 'Panelden gelen bildirimin imzası doğrulanamadı (anahtar farklı veya saat farkı 5 dakikadan fazla).',
    'INVOICE_EXCHANGE_RATE' => 'Döviz siparişi: eklenti ayarlarına TL kuru girin.',
    'INVOICE_CURRENCY' => 'Sipariş para birimi okunamadı.',
    'INVOICE_LINES_EMPTY' => 'Siparişte faturalanabilir pozitif ürün veya hizmet satırı bulunamadı.',
    'CUSTOMER_TAX_ID' => 'Müşterinin TCKN / VKN değeri geçersiz.',
    'CUSTOMER_BILLING_DETAILS' => 'Müşteri adı / firma adı boş.',
    'WOO_ORDER_MISSING' => 'WooCommerce siparişi okunamadı.',
    'PAYLOAD_JSON' => 'Sipariş verisi JSON\'a çevrilemedi.',
];
$reasonText = static function (?string $code) use ($reasons): string {
    if ($code === null) {
        return '';
    }
    if (isset($reasons[$code])) {
        return $reasons[$code];
    }
    if (preg_match('/^HTTP_(\d{3})$/', $code, $m)) {
        return 'Panel HTTP ' . $m[1] . ' yanıtı döndürdü.';
    }
    return Config::reasonDescription($code);
};

$flash = null;
$probeFailure = static function (DeliveryException $error, string $webhookUrl) use ($reasonText): array {
    $parts = array_filter([
        $reasonText($error->reason),
        $error->detail,
        $error->observedIp ? 'Panelin / Cloudflare\'in gördüğü IP: ' . $error->observedIp : null,
    ]);
    if (in_array($error->reason, ['PANEL_IP_DENIED', 'PANEL_TENANT_IP_DENIED', 'CLOUDFLARE_BLOCKED'], true)) {
        $egress = $error->observedIp ?? WebhookClient::outboundIp($webhookUrl);
        $action = [
            'PANEL_IP_DENIED' => 'Platform yöneticisi GIB Framework › Ayarlar › Güvenlik › IP erişimi altından bu sunucu IP\'sini izin listesine eklemeli.',
            'PANEL_TENANT_IP_DENIED' => 'GIB Framework firma ayarlarındaki "Firma IP erişim kuralları" listesine aşağıdaki WordPress çıkış IP\'sini ekleyin.',
            'CLOUDFLARE_BLOCKED' => 'Cloudflare Security › WAF üzerinde URI Path /v3/api/hooks/ içeren istekler için Skip kuralı oluşturun.',
        ][$error->reason];
        if ($egress !== null) {
            $action .= ' WordPress sunucu çıkış IP\'si: ' . $egress;
        }
        $parts[] = $action;
    }
    $parts[] = 'Kod: ' . $error->reason;
    return ['error', 'Bağlantı başarısız.', implode(' · ', $parts)];
};

Queue::install();

if (($_SERVER['REQUEST_METHOD'] ?? '') === 'POST') {
    $nonce = is_string($_POST['gib_nonce'] ?? null) ? wp_unslash($_POST['gib_nonce']) : '';
    $action = is_string($_POST['gib_action'] ?? null) ? wp_unslash($_POST['gib_action']) : '';
    $orderId = filter_var($_POST['order_id'] ?? 0, FILTER_VALIDATE_INT) ?: 0;

    if (!current_user_can('manage_woocommerce')) {
        $flash = ['error', 'Yetki hatası.', 'Bu işlemi yapmak için WooCommerce yöneticisi yetkisi gerekir.'];
    } elseif (!wp_verify_nonce($nonce, 'gibframework_woo_admin')) {
        $flash = ['error', 'Güvenlik doğrulaması geçemedi.', 'Sayfayı yenileyip yeniden deneyin.'];
    } elseif ($action === 'save_settings') {
        $incomingUrl = trim(wp_unslash((string) ($_POST['webhookUrl'] ?? '')));
        $incomingSecret = trim(wp_unslash((string) ($_POST['signingSecret'] ?? '')));
        $incomingRates = trim(wp_unslash((string) ($_POST['tryRates'] ?? '')));
        $incomingStartDate = trim(wp_unslash((string) ($_POST['startDate'] ?? '')));
        $incomingScenario = strtoupper(trim(wp_unslash((string) ($_POST['invoiceScenario'] ?? ''))));

        if ($incomingUrl !== '' && !WebhookClient::isWebhookUrl($incomingUrl)) {
            $flash = ['error', 'Gelen adres geçersiz.', 'Panel › Entegrasyonlar ekranındaki https://…/v3/api/hooks/{id} adresini girin.'];
        } elseif ($incomingSecret !== '' && !preg_match('/^[•*]+$/u', $incomingSecret) && !preg_match('/^gfs_[a-f0-9]{48}$/D', $incomingSecret)) {
            $flash = ['error', 'İmza anahtarı biçimi hatalı.', 'Panelden kopyalanan gfs_ ile başlayan 52 karakterlik imza anahtarını girin.'];
        } elseif ($incomingStartDate !== '' && (!preg_match('/^\d{4}-\d{2}-\d{2}$/D', $incomingStartDate) || !checkdate((int) substr($incomingStartDate, 5, 2), (int) substr($incomingStartDate, 8, 2), (int) substr($incomingStartDate, 0, 4)))) {
            $flash = ['error', 'Başlangıç tarihi geçersiz.', 'YYYY-AA-GG biçiminde geçerli bir tarih girin.'];
        } elseif ($incomingScenario !== '' && !in_array($incomingScenario, ['TEMELFATURA', 'TICARIFATURA', 'EARSIVFATURA'], true)) {
            $flash = ['error', 'e-Fatura senaryosu geçersiz.', 'TEMELFATURA, TICARIFATURA veya EARSIVFATURA seçin.'];
        } else {
            Config::save([
                'enabled'                => wp_unslash($_POST['enabled'] ?? 'off'),
                'sendImmediately'        => wp_unslash($_POST['sendImmediately'] ?? 'off'),
                'formalizeInvoices'      => wp_unslash($_POST['formalizeInvoices'] ?? 'off'),
                'webhookUrl'             => $incomingUrl,
                'signingSecret'          => $incomingSecret,
                'tcknField'              => wp_unslash($_POST['tcknField'] ?? ''),
                'vknField'               => wp_unslash($_POST['vknField'] ?? ''),
                'taxOfficeField'         => wp_unslash($_POST['taxOfficeField'] ?? ''),
                'ignoredPaymentMethods'  => wp_unslash($_POST['ignoredPaymentMethods'] ?? ''),
                'acceptedPaymentMethods' => wp_unslash($_POST['acceptedPaymentMethods'] ?? ''),
                'invoiceScenario'        => $incomingScenario,
                'tagRules'               => wp_unslash($_POST['tagRules'] ?? '[]'),
                'tryRates'               => $incomingRates,
                'startDate'              => $incomingStartDate,
                'storeName'              => wp_unslash($_POST['storeName'] ?? ''),
                'storeUrl'               => wp_unslash($_POST['storeUrl'] ?? ''),
            ], true);
            $flash = ['success', 'Eklenti ayarları kaydedildi.', 'Tüm kurallar ve ödeme filtreleri anında etkinleşti.'];
        }
    } elseif ($action === 'probe') {
        $cfg = Config::all(true);
        try {
            $probeClient = new WebhookClient((string) ($cfg['webhookUrl'] ?? ''), (string) ($cfg['signingSecret'] ?? ''),
                static function ($method, $path, $status, $duration, $reason): void {
                    Queue::recordRequest($method, $path, $status, $duration, $reason);
                });
            $probeClient->ping();
            $flash = ['success', 'Bağlantı doğrulandı.', 'İmza kabul edildi ve GIB Framework webhook adresi ulaşıldı.'];
        } catch (DeliveryException $error) {
            $flash = $probeFailure($error, (string) ($cfg['webhookUrl'] ?? ''));
        }
    } elseif ($action === 'run') {
        try {
            Queue::run(Config::all(true), true);
            $flash = ['success', 'Kuyruk çalıştırıldı.', null];
        } catch (\Throwable $e) {
            $flash = ['error', $e->getMessage(), null];
        }
    } elseif ($action === 'resume') {
        Queue::resumeQueue();
        try {
            Queue::run(Config::all(true), true);
            $flash = ['success', 'Kuyruk yeniden denendi.', null];
        } catch (\Throwable $e) {
            $flash = ['error', $e->getMessage(), null];
        }
    } elseif ($action === 'enqueue' && $orderId > 0) {
        $wcOrder = function_exists('wc_get_order') ? wc_get_order($orderId) : null;
        if (!($wcOrder instanceof \WC_Order)) {
            $flash = ['error', 'WooCommerce siparişi #' . $orderId . ' bulunamadı.', null];
        } else {
            $settingsNow = Config::all(true);
            [$paymentAllowed, $skipReason] = Config::isPaymentAllowed(
                (string) $wcOrder->get_payment_method(),
                (string) $wcOrder->get_payment_method_title(),
                $settingsNow
            );
            if (!$paymentAllowed) {
                $flash = ['error', 'Sipariş ödeme filtresine takıldı.', $reasonText($skipReason)];
            } elseif (!InvoicePayload::isEligible($wcOrder)) {
                $flash = ['error', 'Sipariş uygun değil.', 'Yalnızca ödenmiş (İşleniyor / Tamamlandı) ve net tutarı sıfırdan büyük siparişler aktarılır.'];
            } else {
                Queue::enqueue($orderId);
                try {
                    Queue::sendOne($orderId, $settingsNow);
                    $flash = ['success', 'Sipariş #' . $orderId . ' işleme alındı.', null];
                } catch (\Throwable $e) {
                    $flash = ['success', 'Sipariş #' . $orderId . ' kuyruğa eklendi.', null];
                }
            }
        }
    } elseif ($action === 'retry' && $orderId > 0) {
        $flash = Queue::retry($orderId)
            ? ['success', 'Sipariş #' . $orderId . ' yeniden denenmek üzere planlandı.', null]
            : ['error', 'Sipariş yalnızca henüz aktarılmamışsa yeniden denenebilir.', null];
    } elseif ($action === 'resend' && $orderId > 0) {
        $flash = Queue::resend($orderId)
            ? ['success', 'Sipariş #' . $orderId . ' temizlenip yeniden kuyruğa alındı.', null]
            : ['error', 'Kuyrukta bu sipariş bulunamadı.', null];
    }
}

$settings = Config::all(true);
$enabled = ($settings['enabled'] ?? 'off') === 'on';
$webhookUrl = trim((string) ($settings['webhookUrl'] ?? ''));
$secretSet = trim((string) ($settings['signingSecret'] ?? '')) !== '';
$configured = $webhookUrl !== '' && $secretSet;
$panelOrigin = WebhookClient::panelOrigin($webhookUrl);
$panelApp = $panelOrigin === '' ? '' : rtrim($panelOrigin, '/') . '/app/#';
$callbackUrl = Config::callbackUrl();

global $wpdb;
$invTable = Queue::tableInvoices();
$stTable = Queue::tableState();
$reqTable = Queue::tableRequests();

$state = $wpdb->get_row("SELECT * FROM `{$stTable}` WHERE `id` = 1", ARRAY_A) ?: [];
$inList = static fn (array $items): string => "'" . implode("','", $items) . "'";
$summary = [
    'all' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}`"),
    'pending' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `draft_id` IS NULL"),
    'outbound' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `draft_id` IS NOT NULL"),
    'draft' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `draft_id` IS NOT NULL AND `document_status` IN ({$inList(Queue::STATUSES['Taslak'])})"),
    'signature' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `document_status` IN ({$inList(Queue::STATUSES['İmza bekleyen'])})"),
    'transmitting' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `draft_id` IS NOT NULL AND `document_status` IN ({$inList(Queue::STATUSES['İmzalı / iletimde'])})"),
    'issued' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `draft_id` IS NOT NULL AND `document_status` IN ({$inList(Queue::STATUSES['Kesinleşen'])})"),
    'errors' => (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$invTable}` WHERE `reason` IS NOT NULL OR `document_status` IN ({$inList(Queue::STATUSES['İnceleme'])})"),
];
$summaryIcons = [
    'all' => 'layers', 'pending' => 'hourglass-split', 'outbound' => 'cloud-upload', 'draft' => 'file-earmark',
    'signature' => 'pen', 'transmitting' => 'send-check', 'issued' => 'patch-check', 'errors' => 'exclamation-triangle',
];

$invoices = [];
$totalRows = 0;
$pages = 1;
$logs = [];
$requestErrors = false;
$requestPages = 1;
$requestPage = 1;

if ($section === 'invoices') {
    $where = ['1=1'];
    $params = [];
    switch ($tab) {
        case 'pending': $where[] = 'q.`draft_id` IS NULL'; break;
        case 'outbound': $where[] = 'q.`draft_id` IS NOT NULL'; break;
        case 'draft': $where[] = 'q.`draft_id` IS NOT NULL AND q.`document_status` IN (' . $inList(Queue::STATUSES['Taslak']) . ')'; break;
        case 'signature': $where[] = 'q.`document_status` IN (' . $inList(Queue::STATUSES['İmza bekleyen']) . ')'; break;
        case 'transmitting': $where[] = 'q.`draft_id` IS NOT NULL AND q.`document_status` IN (' . $inList(Queue::STATUSES['İmzalı / iletimde']) . ')'; break;
        case 'issued': $where[] = 'q.`draft_id` IS NOT NULL AND q.`document_status` IN (' . $inList(Queue::STATUSES['Kesinleşen']) . ')'; break;
        case 'errors': $where[] = '(q.`reason` IS NOT NULL OR q.`document_status` IN (' . $inList(Queue::STATUSES['İnceleme']) . '))'; break;
    }
    if ($search !== '') {
        $or = ['q.`document_number` = %s', 'q.`draft_number` = %s', 'q.`access_code` = %s'];
        array_push($params, $search, $search, strtoupper($search));
        $digitsOnly = ltrim($search, '#');
        if (ctype_digit($digitsOnly) && strlen($digitsOnly) < 19) {
            $or[] = 'q.`order_id` = %d';
            $params[] = (int) $digitsOnly;
        }
        $where[] = '(' . implode(' OR ', $or) . ')';
    }
    $whereSql = implode(' AND ', $where);
    $cntQuery = "SELECT COUNT(*) FROM `{$invTable}` q WHERE {$whereSql}";
    $totalRows = (int) $wpdb->get_var($params === [] ? $cntQuery : $wpdb->prepare($cntQuery, $params));
    $pages = max(1, (int) ceil($totalRows / $perPage));
    $page = min($page, $pages);
    $offset = ($page - 1) * $perPage;
    $listQuery = "SELECT q.* FROM `{$invTable}` q WHERE {$whereSql} ORDER BY q.`order_id` DESC LIMIT %d OFFSET %d";
    $listParams = array_merge($params, [$perPage, $offset]);
    $invoices = $wpdb->get_results($wpdb->prepare($listQuery, $listParams), ARRAY_A) ?: [];
} elseif ($section === 'logs') {
    $requestErrors = ($_GET['result'] ?? '') === 'error';
    $reqWhere = $requestErrors ? 'WHERE `reason` IS NOT NULL' : '';
    $totalLogs = (int) $wpdb->get_var("SELECT COUNT(*) FROM `{$reqTable}` {$reqWhere}");
    $requestPages = max(1, (int) ceil($totalLogs / $perPage));
    $requestPage = min($page, $requestPages);
    $offset = ($requestPage - 1) * $perPage;
    $logs = $wpdb->get_results($wpdb->prepare(
        "SELECT * FROM `{$reqTable}` {$reqWhere} ORDER BY `id` DESC LIMIT %d OFFSET %d",
        $perPage,
        $offset
    ), ARRAY_A) ?: [];
}

$nonceValue = wp_create_nonce('gibframework_woo_admin');
$hidden = static fn (string $action, int $orderId = 0): string => '<input type="hidden" name="gib_action" value="' . $escape($action) . '">'
    . '<input type="hidden" name="gib_nonce" value="' . $escape($nonceValue) . '">'
    . ($orderId > 0 ? '<input type="hidden" name="order_id" value="' . $orderId . '">' : '');
$form = static function (string $action, string $label, string $class = 'gf-btn gf-btn-primary', int $orderId = 0, string $busy = 'İşleniyor…', string $bi = '') use ($escape, $hidden, $icon): string {
    return '<form method="post" class="gf-form-inline" data-gib-busy>' . $hidden($action, $orderId)
        . '<button class="' . $escape($class) . '" type="submit" data-busy-label="' . $escape($busy) . '">'
        . ($bi !== '' ? $icon($bi) : '') . '<span>' . $escape($label) . '</span></button></form>';
};
$badge = static fn (string $tone, string $text, string $bi = ''): string => '<span class="gf-badge gf-badge-' . $tone . '">' . ($bi !== '' ? '<i class="bi bi-' . $bi . '" aria-hidden="true"></i>' : '') . htmlspecialchars($text, ENT_QUOTES, 'UTF-8') . '</span>';
$titles = ['invoices' => 'Fatura aktarımı', 'setup' => 'Kurulum ve bağlantı', 'settings' => 'Eklenti ayarları', 'logs' => 'İstek geçmişi'];
$subtitles = [
    'invoices' => 'Ödenen WooCommerce siparişleri GIB Framework paneline imzalı webhook ile aktarılır.',
    'setup' => 'Paneldeki WooCommerce (veya Özel uygulama) entegrasyonunu bu eklentiye bağlayın.',
    'settings' => 'TCKN/VKN alanları, ödeme yöntemi filtreleri, e-Fatura senaryosu, resmileştirme ve etiketleme kuralları.',
    'logs' => 'Panele gönderilen ve panelden gelen son 1000 istek.',
];
?>
<link rel="stylesheet" href="<?= $escape($asset('fonts.css')) ?>">
<link rel="stylesheet" href="<?= $escape($asset('bootstrap-icons.min.css')) ?>">
<link rel="stylesheet" href="<?= $escape($asset('dashboard.css')) ?>">
<style>
#wpcontent { padding-left: 0 !important; }
#wpbody-content { padding-bottom: 0 !important; }
#wpfooter { display: none !important; }
.gibframework-app { min-height: calc(100vh - 32px); }
</style>
<script defer src="<?= $escape($asset('dashboard.js')) ?>"></script>
<div class="gibframework-app" id="gibframework-app" lang="tr">
    <header class="gf-navbar">
        <a class="gf-brand" href="<?= $escape($buildUrl([])) ?>">
            <img src="<?= $escape($asset('mark.svg')) ?>" width="43" height="43" alt="">
            <span class="gf-wordmark"><strong>GIB</strong> Framework</span>
        </a>
        <nav class="gf-primary-nav" aria-label="Eklenti bölümleri">
            <a href="<?= $escape($sectionUrl('invoices')) ?>"<?= $section === 'invoices' ? ' class="active" aria-current="page"' : '' ?>>
                <img src="<?= $escape($asset('icons/invoices.svg')) ?>" width="18" height="18" alt="">Faturalar</a>
            <a href="<?= $escape($sectionUrl('setup')) ?>"<?= $section === 'setup' ? ' class="active" aria-current="page"' : '' ?>>
                <img src="<?= $escape($asset('icons/settings.svg')) ?>" width="18" height="18" alt="">Kurulum</a>
            <a href="<?= $escape($sectionUrl('settings')) ?>"<?= $section === 'settings' ? ' class="active" aria-current="page"' : '' ?>>
                <?= $icon('sliders') ?>Ayarlar</a>
            <a href="<?= $escape($sectionUrl('logs')) ?>"<?= $section === 'logs' ? ' class="active" aria-current="page"' : '' ?>>
                <?= $icon('activity') ?>İstek geçmişi</a>
        </nav>
        <div class="gf-nav-tools">
            <?php if ($panelApp !== ''): ?>
                <a class="gf-btn gf-btn-primary" href="<?= $escape($panelApp . '/invoices') ?>" target="_blank" rel="noopener"><?= $icon('box-arrow-up-right') ?><span>GIB paneli</span></a>
            <?php endif; ?>
            <?php
            $ordersAdminUrl = (class_exists('\Automattic\WooCommerce\Utilities\OrderUtil') && \Automattic\WooCommerce\Utilities\OrderUtil::custom_orders_table_usage_is_enabled())
                ? admin_url('admin.php?page=wc-orders')
                : admin_url('edit.php?post_type=shop_order');
            ?>
            <a class="gf-chip" href="<?= $escape($ordersAdminUrl) ?>" title="WooCommerce Siparişler sayfasına dön"><?= $icon('arrow-left') ?><span>WooCommerce</span></a>
        </div>
    </header>

    <main class="gf-content">
        <div class="gf-page-header">
            <div class="gf-page-title">
                <h1><?= $escape($titles[$section]) ?></h1>
                <p><?= $escape($subtitles[$section]) ?></p>
            </div>
            <div class="gf-page-actions">
                <?= $enabled ? $badge('success', 'Otomatik aktarım açık', 'circle-fill') : $badge('muted', 'Otomatik aktarım kapalı', 'pause-circle') ?>
                <?php if ($section === 'invoices'): ?><?= $form('run', 'Şimdi gönder', 'gf-btn gf-btn-primary', 0, 'Gönderiliyor…', 'send') ?><?php endif; ?>
                <?php if ($section === 'setup'): ?><?= $form('probe', 'Bağlantıyı test et', 'gf-btn gf-btn-primary', 0, 'Test ediliyor…', 'plug') ?><?php endif; ?>
            </div>
        </div>

        <div class="gf-status-strip">
            <div><?= $icon('clock-history') ?><span>Son çalışma</span><strong><?= $escape(!empty($state['last_cron_at']) ? $date($state['last_cron_at']) : 'Henüz yok') ?></strong></div>
            <div><?= $icon('cloud-check') ?><span>Son başarılı aktarım</span><strong><?= $escape(!empty($state['last_success_at']) ? $date($state['last_success_at']) : 'Henüz yok') ?></strong></div>
            <div><?= $icon('bell') ?><span>Son panel bildirimi</span><strong><?= $escape(!empty($state['last_callback_at']) ? $date($state['last_callback_at']) : 'Henüz yok') ?></strong></div>
        </div>

        <?php if ($flash !== null): ?>
            <div class="gf-alert gf-alert-<?= $flash[0] ?>" role="status">
                <?= $icon($flash[0] === 'success' ? 'check-circle-fill' : 'exclamation-triangle-fill') ?>
                <div class="gf-alert-body"><strong><?= $escape($flash[1]) ?></strong><?php if ($flash[2]): ?><span><?= $escape($flash[2]) ?></span><?php endif; ?></div>
            </div>
        <?php endif; ?>

        <?php if (!$configured): ?>
            <div class="gf-alert gf-alert-warning" role="status">
                <?= $icon('exclamation-triangle-fill') ?>
                <div class="gf-alert-body"><strong>Kurulum tamamlanmadı.</strong>
                    <span>Eklenti ayarlarına paneldeki <em>Gelen adres (webhook URL)</em> ve <em>İmza anahtarı</em> değerlerini girin.</span></div>
                <a class="gf-btn gf-btn-light" href="<?= $escape($sectionUrl('settings')) ?>"><?= $icon('sliders') ?><span>Ayarları aç</span></a>
            </div>
        <?php elseif (!empty($state['reason'])): ?>
            <div class="gf-alert gf-alert-warning" role="status">
                <?= $icon('pause-circle-fill') ?>
                <div class="gf-alert-body"><strong>Aktarım duraklatıldı.</strong>
                    <span><?= $escape($reasonText($state['reason'])) ?></span>
                    <small><code><?= $escape($state['reason']) ?></code> · Sonraki otomatik deneme <?= $escape($date($state['next_at'] ?? 0)) ?></small></div>
                <?= $form('resume', 'Şimdi yeniden dene', 'gf-btn gf-btn-light', 0, 'İşleniyor…', 'arrow-clockwise') ?>
            </div>
        <?php endif; ?>

        <?php if ($section === 'settings'): ?>
            <?php
            $tcknOptions = Config::clientFieldOptions('tckn');
            $vknOptions = Config::clientFieldOptions('vkn');
            $taxOfficeOptions = Config::clientFieldOptions('tax_office');
            $paymentOptions = Config::paymentMethodOptions();
            $paymentJson = (string) json_encode($paymentOptions, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
            $curTckn = trim((string) ($settings['tcknField'] ?? ''));
            $curVkn = trim((string) ($settings['vknField'] ?? ''));
            $curTaxOffice = trim((string) ($settings['taxOfficeField'] ?? ''));
            $curScenario = strtoupper(trim((string) ($settings['invoiceScenario'] ?? '')));
            $sendImm = ($settings['sendImmediately'] ?? 'on') === 'on';
            $formalizeInv = ($settings['formalizeInvoices'] ?? 'off') === 'on';
            ?>
            <section class="gf-card">
                <div class="gf-card-header"><h2><?= $icon('sliders') ?>WooCommerce entegrasyon ayarları</h2></div>
                <form method="post" class="gf-settings-form">
                    <?= $hidden('save_settings') ?>

                    <div class="gf-toggle-grid">
                        <label class="gf-check-card">
                            <input type="checkbox" name="enabled" value="on"<?= $enabled ? ' checked' : '' ?>>
                            <span class="gf-check-copy">
                                <strong>Otomatik aktarım</strong>
                                <small>Ödenen WooCommerce siparişlerini otomatik olarak GIB Framework paneline aktar.</small>
                            </span>
                        </label>
                        <label class="gf-check-card">
                            <input type="checkbox" name="sendImmediately" value="on"<?= $sendImm ? ' checked' : '' ?>>
                            <span class="gf-check-copy">
                                <strong>Ödeme anında hemen gönder</strong>
                                <small>Kapalıysa siparişler yalnızca WordPress zamanlanmış görevinde (WP-Cron) gönderilir.</small>
                            </span>
                        </label>
                        <label class="gf-check-card">
                            <input type="checkbox" name="formalizeInvoices" value="on"<?= $formalizeInv ? ' checked' : '' ?>>
                            <span class="gf-check-copy">
                                <strong>Faturaları Resmileştir</strong>
                                <small>Aktarılan faturaların otomatik onaylanıp imzalanmasını ister. Panelde entegrasyonun Resmileştirme isteğini kabul et ayarı ve otomatik onay politikası da açık olmalıdır.</small>
                            </span>
                        </label>
                    </div>

                    <div class="gf-settings-section">
                        <h3 class="gf-settings-title"><?= $icon('plug') ?> Bağlantı ve e-Fatura Ayarları</h3>
                        <div class="gf-grid-2">
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-webhook">Gelen adres (webhook URL)</label>
                                <input id="gf-webhook" class="gf-input gf-mono" name="webhookUrl" type="url" value="<?= $escape($webhookUrl) ?>" placeholder="https://panel.ornek.com/v3/api/hooks/…">
                                <small class="gf-field-hint">Panel › Entegrasyonlar › WooCommerce (veya Özel uygulama) sayfasındaki Gelen adres.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-secret">İmza anahtarı (X-GibFramework-Signature)</label>
                                <input id="gf-secret" class="gf-input gf-mono" name="signingSecret" type="password" value="" placeholder="<?= $secretSet ? '•••••••• (kayıtlı — değiştirmek için yeni değeri girin)' : 'gfs_...' ?>">
                                <small class="gf-field-hint">Mevcut anahtarı korumak için boş bırakabilirsiniz.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-scenario">e-Fatura Senaryosu</label>
                                <select id="gf-scenario" class="gf-input" name="invoiceScenario">
                                    <option value=""<?= $curScenario === '' ? ' selected' : '' ?>>Otomatik / Panel varsayılanı</option>
                                    <option value="TEMELFATURA"<?= $curScenario === 'TEMELFATURA' ? ' selected' : '' ?>>Temel Fatura (TEMELFATURA)</option>
                                    <option value="TICARIFATURA"<?= $curScenario === 'TICARIFATURA' ? ' selected' : '' ?>>Ticari Fatura (TICARIFATURA)</option>
                                    <option value="EARSIVFATURA"<?= $curScenario === 'EARSIVFATURA' ? ' selected' : '' ?>>e-Arşiv Fatura (EARSIVFATURA)</option>
                                </select>
                                <small class="gf-field-hint">Aktarılan tüm faturalar için varsayılan GIB profili.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-taxoffice">Vergi dairesi meta anahtarı</label>
                                <select id="gf-taxoffice" class="gf-input" name="taxOfficeField">
                                    <option value="">Otomatik algıla (_billing_vergi_dairesi, _billing_tax_office…)</option>
                                    <?php foreach ($taxOfficeOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curTaxOffice === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">WooCommerce ödeme sayfası, HPOS ve sipariş meta alanlarından çekilir.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-tckn">TCKN (TC Kimlik No) meta anahtarı</label>
                                <select id="gf-tckn" class="gf-input" name="tcknField">
                                    <option value="">Otomatik algıla (_billing_tckn, _billing_tc…)</option>
                                    <?php foreach ($tcknOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curTckn === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">Bireysel müşterilerin 11 haneli TC Kimlik numarası alanı.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-vkn">VKN (Vergi Numarası) meta anahtarı</label>
                                <select id="gf-vkn" class="gf-input" name="vknField">
                                    <option value="">Otomatik algıla (_billing_vkn, _billing_tax_number…)</option>
                                    <?php foreach ($vknOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curVkn === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">Kurumsal müşterilerin 10 haneli Vergi Numarası alanı.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-rates">Döviz → TL kurları</label>
                                <input id="gf-rates" class="gf-input" name="tryRates" value="<?= $escape($settings['tryRates'] ?? '') ?>" placeholder="USD=41.25 EUR=48.10">
                                <small class="gf-field-hint">Dövizli siparişleri TL’ye çevirmek için (boşlukla ayırın).</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-startdate">Geçmiş siparişler başlangıç tarihi</label>
                                <input id="gf-startdate" class="gf-input" name="startDate" value="<?= $escape($settings['startDate'] ?? '') ?>" placeholder="YYYY-AA-GG">
                                <small class="gf-field-hint">Boş bırakılırsa yalnızca yeni ödenen siparişler aktarılır.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-storename">Satış sitesi adı</label>
                                <input id="gf-storename" class="gf-input" name="storeName" value="<?= $escape($settings['storeName'] ?? '') ?>" placeholder="<?= $escape(Config::siteName()) ?>">
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-storeurl">Satış sitesi adresi</label>
                                <input id="gf-storeurl" class="gf-input" name="storeUrl" value="<?= $escape($settings['storeUrl'] ?? '') ?>" placeholder="<?= $escape(Config::siteUrl() ?: 'https://...') ?>">
                            </div>
                        </div>
                    </div>

                    <div class="gf-settings-section">
                        <h3 class="gf-settings-title"><?= $icon('funnel') ?> Ödeme Yöntemi Filtreleri</h3>
                        <div class="gf-grid-2">
                            <div class="gf-multi-box" data-gf-multi data-gf-labels="<?= $escape($paymentJson) ?>" data-gf-empty="Yoksayılan ödeme yöntemi yok">
                                <input type="hidden" name="ignoredPaymentMethods" value="<?= $escape($settings['ignoredPaymentMethods'] ?? '') ?>">
                                <div class="gf-multi-header">
                                    <label class="gf-field-label">Ödeme Yöntemlerini Yoksay (Çoklu)</label>
                                    <small class="gf-field-hint">Listedeki yöntemlerle ödenen siparişler asla gönderilmez.</small>
                                </div>
                                <div class="gf-multi-chips" data-gf-chips></div>
                                <div class="gf-multi-controls">
                                    <select class="gf-input" data-gf-select aria-label="Yoksayılacak ödeme yöntemini seçin">
                                        <option value="">Listeden ödeme yöntemi seçip ekleyin…</option>
                                        <?php foreach ($paymentOptions as $pmKey => $pmLabel): ?>
                                            <option value="<?= $escape($pmKey) ?>"><?= $escape($pmLabel) ?></option>
                                        <?php endforeach; ?>
                                    </select>
                                    <input type="text" class="gf-input" data-gf-add-input placeholder="veya özel kod girin (ör. bacs)">
                                    <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-btn>+ Ekle</button>
                                </div>
                            </div>

                            <div class="gf-multi-box" data-gf-multi data-gf-labels="<?= $escape($paymentJson) ?>" data-gf-empty="Tümü kabul edilir (yoksayılanlar hariç)">
                                <input type="hidden" name="acceptedPaymentMethods" value="<?= $escape($settings['acceptedPaymentMethods'] ?? '') ?>">
                                <div class="gf-multi-header">
                                    <label class="gf-field-label">Kabul Edilen Ödeme Yöntemleri (Çoklu)</label>
                                    <small class="gf-field-hint">Doluysa yalnızca seçili yöntemlerle ödenen siparişler gönderilir.</small>
                                </div>
                                <div class="gf-multi-chips" data-gf-chips></div>
                                <div class="gf-multi-controls">
                                    <select class="gf-input" data-gf-select aria-label="Kabul edilecek ödeme yöntemini seçin">
                                        <option value="">Listeden ödeme yöntemi seçip ekleyin…</option>
                                        <?php foreach ($paymentOptions as $pmKey => $pmLabel): ?>
                                            <option value="<?= $escape($pmKey) ?>"><?= $escape($pmLabel) ?></option>
                                        <?php endforeach; ?>
                                    </select>
                                    <input type="text" class="gf-input" data-gf-add-input placeholder="veya özel kod girin (ör. iyzico)">
                                    <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-btn>+ Ekle</button>
                                </div>
                            </div>
                        </div>
                    </div>

                    <div class="gf-settings-section">
                        <div class="gf-rules-box" data-gf-tagrules>
                            <input type="hidden" name="tagRules" value="<?= $escape(Config::normalizeTagRulesJson($settings['tagRules'] ?? '[]')) ?>">
                            <div class="gf-rules-top">
                                <div>
                                    <strong class="gf-rules-title"><?= $icon('tags') ?> Etiketleme Kuralları</strong>
                                    <small class="gf-field-hint">Faturayı GIB Framework panelinde otomatik etiketler. Her kural bir ölçüte bakar ve eşleşen siparişe belirlediğiniz etiketi uygular.</small>
                                </div>
                                <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-rule>+ Kural Ekle</button>
                            </div>
                            <div class="gf-rules-empty" data-gf-rules-empty>
                                <?= $icon('tags') ?>
                                <p>Henüz etiketleme kuralı tanımlanmadı. Siparişleri ülkeye, dile, para birimine veya ödeme yöntemine göre etiketlemek için bir kural ekleyin.</p>
                                <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-rule>+ Kural Ekle</button>
                            </div>
                            <div class="gf-rules-head" data-gf-rules-head hidden>
                                <span>Ölçüt</span>
                                <span>Eşleşen Değer (virgülle çoklu veya *)</span>
                                <span>Etiket Adı</span>
                                <span aria-hidden="true"></span>
                            </div>
                            <div class="gf-rules-list" data-gf-rules-list></div>
                        </div>
                    </div>

                    <div class="gf-form-footer">
                        <button type="submit" class="gf-btn gf-btn-primary"><?= $icon('check2') ?><span>Ayarları kaydet</span></button>
                    </div>
                </form>
            </section>

        <?php elseif ($section === 'setup'): ?>
            <div class="gf-grid-2">
                <section class="gf-card">
                    <div class="gf-card-header"><h2><?= $icon('plug') ?>Bağlantı</h2>
                        <?= $configured ? $badge('success', 'Yapılandırıldı', 'check2') : $badge('warning', 'Eksik', 'exclamation') ?></div>
                    <dl class="gf-facts">
                        <div><dt>Gelen adres (webhook URL)</dt><dd><?= $webhookUrl === '' ? $badge('warning', 'Girilmedi') : '<code>' . $escape($webhookUrl) . '</code>' . (WebhookClient::isWebhookUrl($webhookUrl) ? '' : ' ' . $badge('warning', 'Biçim hatalı')) ?></dd></div>
                        <div><dt>İmza anahtarı</dt><dd><?= $secretSet ? $badge('success', 'Girildi', 'key') : $badge('warning', 'Girilmedi') ?></dd></div>
                        <div><dt>TCKN / VKN alanları</dt><dd>TCKN: <strong><?= $escape(($settings['tcknField'] ?? '') !== '' ? $settings['tcknField'] : 'Otomatik') ?></strong> · VKN: <strong><?= $escape(($settings['vknField'] ?? '') !== '' ? $settings['vknField'] : 'Otomatik') ?></strong></dd></div>
                        <div><dt>e-Fatura senaryosu</dt><dd><?= $escape(($settings['invoiceScenario'] ?? '') !== '' ? $settings['invoiceScenario'] : 'Otomatik / Panel varsayılanı') ?></dd></div>
                        <div><dt>Faturaları resmileştir</dt><dd><?= ($settings['formalizeInvoices'] ?? 'off') === 'on' ? $badge('success', 'Açık (otomatik onay + imza)') : $badge('muted', 'Kapalı (taslak / ayarlanan akış)') ?></dd></div>
                        <div><dt>Ödeme anında gönder</dt><dd><?= ($settings['sendImmediately'] ?? 'on') === 'on' ? $badge('success', 'Açık') : $badge('muted', 'Kapalı (yalnızca WP-Cron)') ?></dd></div>
                        <div><dt>Müşteri erişim güvenliği</dt><dd>Her kesilen fatura müşteriye SMS / e-posta ve Hesabım › Siparişler ekranından kendisine özel <strong>8 haneli kod</strong> (ör. <code>A8R6-H9B0</code>) ile gösterilir.</dd></div>
                    </dl>
                    <div class="gf-card-actions">
                        <a class="gf-btn gf-btn-light" href="<?= $escape($sectionUrl('settings')) ?>"><?= $icon('sliders') ?><span>Eklenti ayarlarını aç</span></a>
                        <?= $form('probe', 'Bağlantıyı test et', 'gf-btn gf-btn-primary', 0, 'Test ediliyor…', 'plug') ?>
                    </div>
                </section>

                <section class="gf-card">
                    <div class="gf-card-header"><h2><?= $icon('tools') ?>Kurulum adımları</h2></div>
                    <ol class="gf-steps">
                        <li><span class="gf-step-no">1</span><div><strong>Panelde WooCommerce entegrasyonunu açın</strong><p>GIB Framework › Ayarlar › Entegrasyonlar › WooCommerce (veya Özel uygulama) sayfasında <b>Etkin</b>'i açıp kaydedin.</p></div></li>
                        <li><span class="gf-step-no">2</span><div><strong>Gelen adresi ve imza anahtarını girin</strong><p>Bu eklentinin <b>Ayarlar</b> sekmesine paneldeki <b>Gelen adres (webhook URL)</b> ve <b>İmza anahtarı</b> değerlerini yapıştırın.</p></div></li>
                        <li><span class="gf-step-no">3</span><div><strong>Bildirim adresini tanımlayın</strong><p>Aşağıdaki callback adresini paneldeki <b>Bildirim adresi</b> alanına yazıp fatura olaylarını işaretleyin.</p></div></li>
                        <li><span class="gf-step-no">4</span><div><strong>Bağlantıyı test edin</strong><p><b>Bağlantıyı test et</b> düğmesiyle imzalı ping doğrulaması yapın.</p></div></li>
                    </ol>
                </section>
            </div>

            <section class="gf-card">
                <div class="gf-card-header"><h2><?= $icon('bell') ?>Durum bildirimleri &amp; 8 haneli müşteri erişim kodu senkronizasyonu</h2>
                    <?= !empty($state['last_callback_at']) ? $badge('success', 'Bildirim alınıyor', 'check2') : $badge('muted', 'Henüz bildirim yok') ?></div>
                <p>Paneldeki WooCommerce / Özel uygulama entegrasyonunun <b>Bildirim adresi (webhook URL)</b> alanına aşağıdaki adresi yazın ve fatura olaylarını seçin.
                    Belge durumu, belge numarası, Resmi Fatura bağlantısı ve <strong>8 haneli erişim kodu</strong> otomatik olarak WooCommerce siparişine ve müşteri hesabına işlenir.</p>
                <div class="gf-input-group">
                    <input class="gf-input gf-mono" id="gib-callback" readonly value="<?= $escape($callbackUrl) ?>" aria-label="Bildirim adresi">
                    <button class="gf-btn gf-btn-light" type="button" data-gib-copy="#gib-callback"><?= $icon('clipboard') ?><span>Kopyala</span></button>
                </div>
            </section>

        <?php elseif ($section === 'logs'): ?>
            <section class="gf-card gf-card-flush">
                <div class="gf-card-header gf-card-header-bar">
                    <h2><?= $icon('activity') ?>İstekler</h2>
                    <div class="gf-segmented" role="group" aria-label="İstek filtresi">
                        <a href="<?= $escape($sectionUrl('logs')) ?>"<?= !$requestErrors ? ' class="active" aria-current="page"' : '' ?>>Tümü</a>
                        <a href="<?= $escape($sectionUrl('logs') . '&result=error') ?>"<?= $requestErrors ? ' class="active" aria-current="page"' : '' ?>>Hatalar</a>
                    </div>
                </div>
                <div class="gf-table-wrap" tabindex="0">
                    <table class="gf-table">
                        <thead><tr><th>İstek</th><th>Sonuç</th><th>Süre</th><th>Sipariş</th><th>Zaman (TSİ)</th></tr></thead>
                        <tbody>
                        <?php foreach ($logs as $log): ?>
                            <tr>
                                <td><span class="gf-method gf-method-<?= $log['method'] === 'IN' ? 'in' : 'out' ?>"><?= $log['method'] === 'IN' ? 'GELEN' : $escape($log['method']) ?></span> <code><?= $escape($log['endpoint']) ?></code></td>
                                <td><?= $log['reason'] === null ? $badge('success', (string) ($log['http_status'] ?: 'OK')) : $badge('warning', (string) ($log['http_status'] ?: 'Bağlantı hatası')) ?>
                                    <?php if ($log['reason'] !== null): ?><span class="gf-cell-note"><?= $escape($reasonText($log['reason'])) ?></span><?php endif; ?></td>
                                <td class="gf-nowrap"><?= (int) $log['duration_ms'] ?> ms</td>
                                <td><?= !empty($log['order_id']) ? '#' . (int) $log['order_id'] : '—' ?></td>
                                <td class="gf-nowrap"><?= $escape($date($log['requested_at'])) ?></td>
                            </tr>
                        <?php endforeach; ?>
                        <?php if ($logs === []): ?><tr><td colspan="5" class="gf-empty"><?= $icon('inbox') ?>Bu görünümde istek yok.</td></tr><?php endif; ?>
                        </tbody>
                    </table>
                </div>
                <?php if ($requestPages > 1): ?>
                    <nav class="gf-pagination" aria-label="İstek sayfaları">
                        <span>Sayfa <?= $requestPage ?> / <?= $requestPages ?></span>
                        <div>
                            <?php $logPage = $sectionUrl('logs') . ($requestErrors ? '&result=error' : '') . '&gf_page='; ?>
                            <?php if ($requestPage > 1): ?><a class="gf-btn gf-btn-light" href="<?= $escape($logPage . ($requestPage - 1)) ?>"><?= $icon('chevron-left') ?><span>Önceki</span></a><?php endif; ?>
                            <?php if ($requestPage < $requestPages): ?><a class="gf-btn gf-btn-light" href="<?= $escape($logPage . ($requestPage + 1)) ?>"><span>Sonraki</span><?= $icon('chevron-right') ?></a><?php endif; ?>
                        </div>
                    </nav>
                <?php endif; ?>
            </section>

        <?php else: ?>
            <div class="gf-kpis">
                <?php foreach ($summary as $key => $total): ?>
                    <a class="gf-kpi<?= $key === 'errors' && $total > 0 ? ' is-warning' : '' ?><?= $key === $tab ? ' is-active' : '' ?>" href="<?= $escape($url($key)) ?>">
                        <span class="gf-kpi-icon"><?= $icon($summaryIcons[$key]) ?></span>
                        <span class="gf-kpi-label"><?= $escape($tabs[$key]) ?></span>
                        <strong><?= $escape(number_format($total, 0, ',', '.')) ?></strong>
                    </a>
                <?php endforeach; ?>
            </div>

            <section class="gf-card gf-card-flush">
                <nav class="gf-tabs" aria-label="Fatura durumları">
                    <?php foreach ($tabs as $key => $label): ?>
                        <a href="<?= $escape($url($key, 1, $search)) ?>"<?= $key === $tab ? ' class="active" aria-current="true"' : '' ?>><?= $escape($label) ?></a>
                    <?php endforeach; ?>
                </nav>
                <div class="gf-toolbar">
                    <form class="gf-search" method="get" action="<?= $escape($base) ?>" role="search">
                        <input type="hidden" name="page" value="gibframework">
                        <input type="hidden" name="view" value="<?= $escape($tab) ?>">
                        <span class="gf-input-icon"><img src="<?= $escape($asset('icons/search.svg')) ?>" width="17" height="17" alt="">
                            <input id="gib-invoice-search" class="gf-input" name="q" maxlength="70" value="<?= $escape($search) ?>" placeholder="Sipariş ID, belge no veya erişim kodu"></span>
                        <button type="submit" class="gf-btn gf-btn-primary"><?= $icon('search') ?><span>Ara</span></button>
                        <?php if ($search !== ''): ?><a class="gf-btn gf-btn-light" href="<?= $escape($url($tab)) ?>"><?= $icon('x-lg') ?><span>Temizle</span></a><?php endif; ?>
                    </form>
                    <form class="gf-search" method="post" data-gib-busy>
                        <?= $hidden('enqueue') ?>
                        <input id="gib-enqueue" class="gf-input gf-input-narrow" name="order_id" inputmode="numeric" pattern="[0-9]+" required placeholder="Sipariş ID">
                        <button type="submit" class="gf-btn gf-btn-light" data-busy-label="Ekleniyor…"><?= $icon('plus-lg') ?><span>Kuyruğa ekle</span></button>
                    </form>
                </div>
                <div class="gf-table-wrap" tabindex="0">
                    <table class="gf-table">
                        <thead><tr>
                            <th>WooCommerce siparişi</th><th>Ödeme</th><th>GIB Framework durumu</th>
                            <th>Belge no &amp; Erişim kodu</th><th>Aktarım (TSİ)</th><th class="gf-right">İşlem</th>
                        </tr></thead>
                        <tbody>
                        <?php foreach ($invoices as $invoice):
                            $oid = (int) $invoice['order_id'];
                            $wcOrder = function_exists('wc_get_order') ? wc_get_order($oid) : null;
                            $orderNum = $wcOrder instanceof \WC_Order ? (string) $wcOrder->get_order_number() : '';
                            $orderStatusLabel = ($wcOrder instanceof \WC_Order && function_exists('wc_get_order_status_name'))
                                ? wc_get_order_status_name($wcOrder->get_status())
                                : ($wcOrder instanceof \WC_Order ? $wcOrder->get_status() : '—');
                            $orderTotal = $wcOrder instanceof \WC_Order ? (float) $wcOrder->get_total() : null;
                            $orderCurrency = $wcOrder instanceof \WC_Order ? (string) $wcOrder->get_currency() : 'TRY';
                            $editOrderUrl = $wcOrder instanceof \WC_Order && method_exists($wcOrder, 'get_edit_order_url') ? (string) $wcOrder->get_edit_order_url() : '';

                            $status = $invoice['document_status'] ?? null;
                            $reason = $invoice['reason'] ?? null;
                            $label = empty($invoice['draft_id']) ? ($reason === null ? 'Kuyrukta' : 'Yeniden denenecek') : ($labels[$status] ?? 'Aktarıldı');
                            if ($reason !== null || in_array($status, Queue::STATUSES['İnceleme'], true)) {
                                $tone = 'warning';
                                $toneIcon = 'exclamation-circle';
                            } elseif (in_array($status, Queue::STATUSES['Kesinleşen'], true)) {
                                $tone = 'success';
                                $toneIcon = 'patch-check';
                            } elseif (!empty($invoice['draft_id'])) {
                                $tone = 'info';
                                $toneIcon = 'send-check';
                            } else {
                                $tone = 'muted';
                                $toneIcon = 'hourglass-split';
                            }
                            $documentLabel = $invoice['document_number'] ?? (!empty($invoice['draft_number']) ? 'Taslak ' . $invoice['draft_number'] : null);
                        ?>
                            <tr>
                                <td>
                                    <?php if ($editOrderUrl !== ''): ?>
                                        <a class="gf-strong-link" href="<?= $escape($editOrderUrl) ?>"><strong><?= $escape($orderNum !== '' ? '#' . $orderNum : '#' . $oid) ?></strong></a>
                                    <?php else: ?>
                                        <strong><?= $escape($orderNum !== '' ? '#' . $orderNum : '#' . $oid) ?></strong>
                                    <?php endif; ?>
                                    <?php if ($orderNum !== '' && $orderNum !== (string) $oid): ?><span class="gf-cell-sub">ID #<?= $oid ?></span><?php endif; ?>
                                </td>
                                <td><?= $escape($orderStatusLabel) ?>
                                    <?php if ($orderTotal !== null): ?><span class="gf-cell-sub"><?= $escape(number_format($orderTotal, 2, ',', '.') . ' ' . $orderCurrency) ?></span><?php endif; ?></td>
                                <td class="gf-status-cell"><?= $badge($tone, $label, $toneIcon) ?>
                                    <?php if ($reason !== null): ?>
                                        <span class="gf-cell-note"><?= $escape($reasonText($reason)) ?></span>
                                        <span class="gf-cell-sub">Sonraki deneme <?= $escape($date($invoice['next_at'] ?? 0)) ?> · <code><?= $escape($reason) ?></code></span>
                                    <?php endif; ?>
                                    <?php if (!empty($invoice['detail'])): ?><span class="gf-detail"><?= $escape($invoice['detail']) ?></span><?php endif; ?></td>
                                <td>
                                    <?php if ($panelApp !== '' && WebhookClient::isUuid((string) ($invoice['draft_id'] ?? ''))): ?>
                                        <a class="gf-strong-link" href="<?= $escape($panelApp . '/invoices/' . $invoice['draft_id']) ?>" target="_blank" rel="noopener"><?= $escape($documentLabel ?? 'Panelde aç') ?> <?= $icon('box-arrow-up-right') ?></a>
                                    <?php else: ?><?= $escape($documentLabel ?? '—') ?><?php endif; ?>
                                    <?php if (!empty($invoice['access_code'])): ?> <code class="gf-mono" title="Müşteri 8 haneli erişim kodu"><?= $escape($invoice['access_code']) ?></code><?php endif; ?>
                                    <?php if (!empty($invoice['public_url'])): ?><a class="gf-btn gf-btn-primary gf-btn-sm gf-official" href="<?= $escape($invoice['public_url']) ?>" target="_blank" rel="noopener"><?= $icon('file-earmark-text') ?><span>Resmi Fatura</span></a><?php endif; ?>
                                </td>
                                <td class="gf-nowrap"><?= $escape($date($invoice['submitted_at'] ?? 0)) ?>
                                    <?php if (!empty($invoice['checked_at']) && $invoice['checked_at'] !== $invoice['submitted_at']): ?><span class="gf-cell-sub">Güncellendi <?= $escape($date($invoice['checked_at'])) ?></span><?php endif; ?></td>
                                <td class="gf-right gf-nowrap">
                                    <?php if (empty($invoice['draft_id'])): ?>
                                        <?= $form('retry', 'Şimdi dene', 'gf-btn gf-btn-light gf-btn-sm', $oid, 'İşleniyor…', 'arrow-clockwise') ?>
                                    <?php elseif (in_array($status, Queue::STATUSES['İnceleme'], true)): ?>
                                        <?= $form('resend', 'Yeniden gönder', 'gf-btn gf-btn-light gf-btn-sm', $oid, 'İşleniyor…', 'arrow-repeat') ?>
                                    <?php else: ?><span class="gf-muted">—</span><?php endif; ?>
                                </td>
                            </tr>
                        <?php endforeach; ?>
                        <?php if ($invoices === []): ?><tr><td class="gf-empty" colspan="6"><?= $icon('inbox') ?>Bu görünümde fatura yok.</td></tr><?php endif; ?>
                        </tbody>
                    </table>
                </div>
                <?php if ($pages > 1): ?>
                    <nav class="gf-pagination" aria-label="Fatura sayfaları">
                        <span>Sayfa <?= $page ?> / <?= $pages ?></span>
                        <div>
                            <?php if ($page > 1): ?><a class="gf-btn gf-btn-light" href="<?= $escape($url($tab, $page - 1, $search)) ?>"><?= $icon('chevron-left') ?><span>Önceki</span></a><?php endif; ?>
                            <?php if ($page < $pages): ?><a class="gf-btn gf-btn-light" href="<?= $escape($url($tab, $page + 1, $search)) ?>"><span>Sonraki</span><?= $icon('chevron-right') ?></a><?php endif; ?>
                        </div>
                    </nav>
                <?php endif; ?>
            </section>
        <?php endif; ?>
    </main>
    <footer class="gf-footer">GIB Framework WooCommerce eklentisi v<?= $escape(defined('GIBFRAMEWORK_WOO_VERSION') ? GIBFRAMEWORK_WOO_VERSION : '3.0.0') ?></footer>
</div>
