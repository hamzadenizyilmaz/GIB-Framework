<?php

use GibFramework\Wisecp\Config;
use GibFramework\Wisecp\DeliveryException;
use GibFramework\Wisecp\Queue;
use GibFramework\Wisecp\WebhookClient;

defined('CORE_FOLDER') || defined('COREMIO') || defined('ROOTDIR') || exit;

$escape = static fn ($value): string => htmlspecialchars((string) $value, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
$timeZone = new DateTimeZone('Europe/Istanbul');
$date = static fn ($value): string => $value ? (new DateTimeImmutable('@' . (int) $value))->setTimezone($timeZone)->format('d.m.Y H:i') : '—';
$assetBase = '';
if (isset($dirUrl) && is_string($dirUrl) && $dirUrl !== '') {
    $assetBase = rtrim($dirUrl, '/') . '/assets/';
} else {
    $sys = rtrim(Config::systemUrl(), '/');
    $assetBase = ($sys !== '' && substr($sys, 0, 4) === 'http' ? $sys : '') . '/coremio/modules/Addons/GIBFramework/assets/';
}
$asset = static fn (string $name): string => $assetBase . $name . '?v=' . GIBFRAMEWORK_WISECP_VERSION;
$icon = static fn (string $name): string => '<i class="bi bi-' . $name . '" aria-hidden="true"></i>';

$rawBase = (isset($areaLink) && is_string($areaLink) && $areaLink !== '')
    ? $areaLink
    : (strtok((string) ($_SERVER['REQUEST_URI'] ?? ''), '?') ?: 'tools/addons/GIBFramework');
$baseParts = parse_url($rawBase);
$base = ($baseParts['path'] ?? $rawBase) ?: $rawBase;
$persistedModule = null;
if (!empty($baseParts['query'])) {
    parse_str($baseParts['query'], $bq);
    if (is_string($bq['module'] ?? null) && $bq['module'] !== '') {
        $persistedModule = $bq['module'];
    }
} elseif (is_string($_GET['module'] ?? null) && $_GET['module'] !== '') {
    $persistedModule = $_GET['module'];
}
$buildUrl = static function (array $query) use ($base, $persistedModule): string {
    if ($persistedModule !== null) {
        $query = ['module' => $persistedModule] + $query;
    }
    return $query === [] ? $base : $base . '?' . http_build_query($query);
};

$sections = ['invoices' => 'Faturalar', 'setup' => 'Kurulum', 'settings' => 'Ayarlar', 'logs' => 'İstek geçmişi'];
$section = is_string($_GET['section'] ?? null) && isset($sections[$_GET['section']]) ? $_GET['section'] : 'invoices';
$tabs = ['all' => 'Tümü', 'pending' => 'Kuyrukta', 'outbound' => 'Aktarılan', 'draft' => 'Taslak / onay', 'signature' => 'İmza bekleyen', 'transmitting' => 'İmzalı / iletimde', 'issued' => 'Kesinleşen', 'errors' => 'İnceleme'];
$tab = is_string($_GET['view'] ?? null) && isset($tabs[$_GET['view']]) ? $_GET['view'] : 'all';
$search = is_string($_GET['q'] ?? null) ? trim(substr($_GET['q'], 0, 70)) : '';
$page = filter_var($_GET['page'] ?? 1, FILTER_VALIDATE_INT, ['options' => ['min_range' => 1, 'max_range' => 1000000]]) ?: 1;
$perPage = 25;
$url = static fn (string $view, int $number = 1, string $query = ''): string => $buildUrl(['view' => $view, 'page' => $number, 'q' => $query]);
$sectionUrl = static fn (string $name): string => $name === 'invoices' ? $buildUrl([]) : $buildUrl(['section' => $name]);

$labels = [
    'Draft' => 'Taslak', 'Validating' => 'Doğrulanıyor', 'Validated' => 'Doğrulandı', 'AwaitingApproval' => 'Onay bekliyor',
    'Approved' => 'Onaylandı', 'Signing' => 'İmza bekliyor', 'Signed' => 'İmzalandı', 'Queued' => 'İletim kuyruğunda',
    'Transmitting' => 'İletiliyor', 'Sent' => 'Gönderildi', 'Acknowledged' => 'Alındı', 'Delivered' => 'Teslim edildi',
    'Accepted' => 'Kabul edildi', 'InDoubt' => 'Sonuç belirsiz', 'Rejected' => 'Reddedildi', 'Cancelled' => 'İptal edildi',
    'Objected' => 'İtiraz edildi', 'Failed' => 'Başarısız',
];
$paymentLabels = ['paid' => 'Ödendi', 'unpaid' => 'Ödenmedi', 'refunded' => 'İade edildi', 'cancelled' => 'İptal edildi'];
$reasons = [
    'CONFIG_WEBHOOK_URL_MISSING' => 'Modül ayarlarında "Gelen adres (webhook URL)" boş.',
    'CONFIG_WEBHOOK_URL' => 'Gelen adres https://…/v3/api/hooks/{entegrasyon-id} biçiminde olmalı.',
    'CONFIG_SIGNING_SECRET_MISSING' => 'Modül ayarlarında "İmza anahtarı" boş.',
    'CONFIG_SIGNING_SECRET' => 'İmza anahtarı gfs_ ile başlayan 52 karakterlik değer olmalı.',
    'SIGNATURE_REJECTED' => 'Panel imzayı reddetti: imza anahtarı paneldekiyle aynı değil (anahtar yenilendiyse modüle de girin).',
    'PANEL_IP_DENIED' => 'Panelin site geneli IP kuralları isteği durdurdu. Ayarlar › Güvenlik › IP erişimi kurallarını kontrol edin.',
    'PANEL_TENANT_IP_DENIED' => 'Panelin firma IP listesi isteği engelledi. Firma IP erişim listesine WISECP çıkış IP\'sini ekleyin.',
    'CLOUDFLARE_BLOCKED' => 'Panelin önündeki Cloudflare isteği engelledi. Cloudflare WAF üzerinde /v3/api/hooks/ için Skip kuralı ekleyin.',
    'HTTP_403' => 'Panel erişimi reddetti (403). IP erişimi / Cloudflare / güvenlik duvarını kontrol edin.',
    'INTEGRATION_DISABLED' => 'Panelde WISECP entegrasyonu kapalı ya da silinmiş. Entegrasyonu "Etkin" yapıp kaydedin.',
    'FRAMEWORK_CONNECTION' => 'Panele bağlanılamadı (DNS, SSL veya güvenlik duvarı).',
    'FRAMEWORK_RESPONSE' => 'Panelden beklenmeyen yanıt geldi.',
    'FRAMEWORK_REJECTED' => 'Panel faturayı kabul etmedi; ayrıntıya bakıp faturayı / müşteri bilgisini düzeltin ve yeniden deneyin.',
    'FRAMEWORK_IGNORED' => 'Panel isteği yok saydı.',
    'RATE_LIMITED' => 'Panel istek sınırına ulaşıldı; kısa süre sonra devam edilecek.',
    'CALLBACK_SIGNATURE' => 'Panelden gelen bildirimin imzası doğrulanamadı (anahtar farklı veya saat farkı 5 dakikadan fazla).',
    'INVOICE_EXCHANGE_RATE' => 'Döviz faturası: modül ayarlarına TL kuru girin.',
    'INVOICE_CURRENCY' => 'Fatura para birimi okunamadı.',
    'INVOICE_SECOND_TAX' => 'Ek vergi içeren fatura desteklenmiyor; panelde elle düzenleyin.',
    'INVOICE_VAT_RATE' => 'KDV oranı desteklenmiyor (0, 1, 8, 10, 18, 20).',
    'INVOICE_TOTAL_MISMATCH' => 'Satırlar ile fatura toplamı uyuşmuyor.',
    'INVOICE_AMOUNT_INVALID' => 'Faturada geçersiz tutar var.',
    'CUSTOMER_TAX_ID' => 'Müşterinin TCKN / VKN değeri geçersiz.',
    'CUSTOMER_BILLING_DETAILS' => 'Müşteri adı / firma adı boş.',
    'WISECP_INVOICE_RESPONSE' => 'WISECP faturası okunamadı.',
    'PAYLOAD_JSON' => 'Fatura verisi JSON\'a çevrilemedi.',
];
$reasonText = static function (?string $code) use ($reasons): string {
    if ($code === null) {
        return '';
    }
    if (isset($reasons[$code])) {
        return $reasons[$code];
    }
    return substr($code, 0, 5) === 'HTTP_' ? 'Panel ' . substr($code, 5) . ' hata kodu döndürdü.' : $code;
};

if (session_status() !== PHP_SESSION_ACTIVE) {
    @session_start();
}
$_SESSION['gibframework_wisecp_token'] ??= bin2hex(random_bytes(32));
$token = $_SESSION['gibframework_wisecp_token'];

$settings = Config::all(true);
$flash = null;
$pdo = Config::pdo();

if (($_SERVER['REQUEST_METHOD'] ?? '') === 'POST' && is_string($_POST['gib_action'] ?? null)) {
    if (!is_string($_POST['gib_token'] ?? null) || !hash_equals($token, $_POST['gib_token'])) {
        $flash = ['warning', 'İstek doğrulanamadı. Sayfayı yenileyip tekrar deneyin.', null];
    } else {
        $target = (int) ($_POST['invoice_id'] ?? 0);
        try {
            switch ($_POST['gib_action']) {
                case 'save_settings':
                    $settings = Config::save([
                        'enabled'                => isset($_POST['enabled']) ? 'on' : 'off',
                        'webhookUrl'             => $_POST['webhookUrl'] ?? '',
                        'signingSecret'          => $_POST['signingSecret'] ?? '',
                        'tcknField'              => $_POST['tcknField'] ?? '',
                        'vknField'               => $_POST['vknField'] ?? '',
                        'taxOfficeField'         => $_POST['taxOfficeField'] ?? '',
                        'ignoredPaymentMethods'  => $_POST['ignoredPaymentMethods'] ?? '',
                        'acceptedPaymentMethods' => $_POST['acceptedPaymentMethods'] ?? '',
                        'invoiceScenario'        => $_POST['invoiceScenario'] ?? '',
                        'formalizeInvoices'      => isset($_POST['formalizeInvoices']) ? 'on' : 'off',
                        'tagRules'               => $_POST['tagRules'] ?? '[]',
                        'sendImmediately'        => isset($_POST['sendImmediately']) ? 'on' : 'off',
                        'startDate'              => $_POST['startDate'] ?? '',
                        'storeName'              => $_POST['storeName'] ?? '',
                        'storeUrl'               => $_POST['storeUrl'] ?? '',
                        'tryRates'               => $_POST['tryRates'] ?? '',
                    ], true);
                    $flash = ['success', 'Modül ayarları kaydedildi.', null];
                    break;
                case 'probe':
                    $webhookUrl = trim((string) ($settings['webhookUrl'] ?? ''));
                    $probe = new WebhookClient(
                        $webhookUrl,
                        (string) ($settings['signingSecret'] ?? ''),
                        static function ($method, $path, $status, $duration, $reason): void {
                            Queue::recordRequest($method, $path . ' (test)', $status, $duration, $reason === 'FRAMEWORK_IGNORED' ? null : $reason);
                        }
                    );
                    $probe->ping();
                    Queue::resumeQueue();
                    $flash = ['success', 'Bağlantı başarılı: gelen adres erişilebilir ve imza anahtarı panelle eşleşiyor. Fatura oluşturulmadı.', null];
                    break;
                case 'run':
                    if (($settings['enabled'] ?? 'off') !== 'on') {
                        $flash = ['warning', 'Önce Ayarlar bölümünden "Otomatik aktarım"ı açın.', null];
                        break;
                    }
                    Queue::run($settings, true);
                    $flash = ['success', 'Kuyruk çalıştırıldı. Sonuçlar aşağıdaki tabloda.', null];
                    break;
                case 'enqueue':
                    $chk = $pdo->prepare('SELECT 1 FROM `invoices` WHERE `id` = ? AND `status` = ? AND `total` > 0');
                    $chk->execute([$target, 'paid']);
                    if ($target <= 0 || $chk->fetchColumn() === false) {
                        $flash = ['warning', '#' . $target . ' numaralı ödenmiş (tutarı sıfırdan büyük) WISECP faturası bulunamadı.', null];
                        break;
                    }
                    Queue::enqueue($target);
                    Queue::retry($target);
                    $flash = ['success', 'Fatura #' . $target . ' kuyruğa eklendi. "Şimdi gönder" ile hemen aktarabilirsiniz.', null];
                    break;
                case 'retry':
                    $flash = Queue::retry($target) ? ['success', 'Fatura #' . $target . ' yeniden denenecek.', null] : ['warning', 'Fatura bulunamadı veya zaten aktarılmış.', null];
                    break;
                case 'resend':
                    $flash = Queue::resend($target) ? ['success', 'Fatura #' . $target . ' eşleşmesi sıfırlandı; bir sonraki çalışmada yeniden gönderilecek.', null] : ['warning', 'Fatura bulunamadı.', null];
                    break;
                case 'resume':
                    Queue::resumeQueue();
                    $flash = ['success', 'Kuyruk beklemesi kaldırıldı. "Şimdi gönder" ile hemen deneyebilirsiniz.', null];
                    break;
            }
        } catch (DeliveryException $error) {
            $detail = $error->detail;
            $webhookUrl = trim((string) ($settings['webhookUrl'] ?? ''));
            if ($error->observedIp === null && in_array($error->reason, ['PANEL_IP_DENIED', 'PANEL_TENANT_IP_DENIED', 'CLOUDFLARE_BLOCKED', 'HTTP_403'], true)
                && ($ip = WebhookClient::outboundIp($webhookUrl)) !== null) {
                $detail = trim(($detail ?? '') . ' · WISECP çıkış IP’si: ' . $ip, ' ·');
            }
            $flash = ['warning', $reasonText($error->reason), trim(($detail ?? '') . ' · ' . $error->reason, ' ·')];
        } catch (Throwable $error) {
            $flash = ['warning', $error instanceof RuntimeException ? $error->getMessage() : 'İşlem tamamlanamadı.', null];
        }
    }
}

$enabled = ($settings['enabled'] ?? 'off') === 'on';
$webhookUrl = trim((string) ($settings['webhookUrl'] ?? ''));
$secretSet = WebhookClient::secret((string) ($settings['signingSecret'] ?? '')) !== '';
$panelOrigin = WebhookClient::panelOrigin($webhookUrl);
$panelApp = $panelOrigin === '' ? '' : $panelOrigin . '/app/#';
$callbackUrl = rtrim(Config::systemUrl(), '/') . '/?gibframework_callback=1';
$configured = $webhookUrl !== '' && WebhookClient::isWebhookUrl($webhookUrl) && $secretSet;

$stateStmt = $pdo->query('SELECT * FROM `' . Queue::STATE . '` WHERE `id` = 1');
$state = $stateStmt ? ($stateStmt->fetch(\PDO::FETCH_ASSOC) ?: []) : [];
$summary = ['pending' => 0, 'outbound' => 0, 'signature' => 0, 'issued' => 0, 'errors' => 0];
$summaryIcons = ['pending' => 'hourglass-split', 'outbound' => 'send-check', 'signature' => 'pen', 'issued' => 'patch-check', 'errors' => 'exclamation-triangle'];

$invoices = [];
$pages = 1;
$logs = [];
$requestPages = 1;
$requestPage = 1;
$requestErrors = false;

if ($section === 'invoices') {
    $groupsStmt = $pdo->query('SELECT `document_status`, CASE WHEN `draft_id` IS NULL THEN 0 ELSE 1 END AS submitted,
        SUM(CASE WHEN `reason` IS NULL THEN 0 ELSE 1 END) AS failing, COUNT(*) AS total
        FROM `' . Queue::INVOICES . '` GROUP BY `document_status`, CASE WHEN `draft_id` IS NULL THEN 0 ELSE 1 END');
    $groups = $groupsStmt ? $groupsStmt->fetchAll(\PDO::FETCH_ASSOC) : [];
    foreach ($groups as $g) {
        $summary['errors'] += (int) $g['failing'];
        if (!(int) $g['submitted']) {
            $summary['pending'] += (int) $g['total'];
            continue;
        }
        $summary['outbound'] += (int) $g['total'];
        if (in_array($g['document_status'], Queue::STATUSES['İmza bekleyen'], true)) {
            $summary['signature'] += (int) $g['total'];
        }
        if (in_array($g['document_status'], Queue::STATUSES['Kesinleşen'], true)) {
            $summary['issued'] += (int) $g['total'];
        }
        if (in_array($g['document_status'], Queue::STATUSES['İnceleme'], true)) {
            $summary['errors'] += (int) $g['total'];
        }
    }

    $where = ['1=1'];
    $params = [];
    $inList = static function (array $vals) use (&$params): string {
        $ph = implode(',', array_fill(0, count($vals), '?'));
        foreach ($vals as $v) {
            $params[] = $v;
        }
        return $ph;
    };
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
        $or = ['i.`number` = ?', 'q.`document_number` = ?', 'q.`draft_number` = ?', 'q.`access_code` = ?'];
        array_push($params, $search, $search, $search, strtoupper($search));
        if (ctype_digit($search) && strlen($search) < 19) {
            $or[] = 'q.`invoice_id` = ?';
            $params[] = (int) $search;
        }
        $where[] = '(' . implode(' OR ', $or) . ')';
    }
    $whereSql = implode(' AND ', $where);
    $cntStmt = $pdo->prepare('SELECT COUNT(*) FROM `' . Queue::INVOICES . '` q LEFT JOIN `invoices` i ON i.`id` = q.`invoice_id` WHERE ' . $whereSql);
    $cntStmt->execute($params);
    $totalRows = (int) $cntStmt->fetchColumn();
    $pages = max(1, (int) ceil($totalRows / $perPage));
    $page = min($page, $pages);
    $offset = ($page - 1) * $perPage;
    $invStmt = $pdo->prepare('SELECT q.*, i.`number` AS wisecp_number, i.`status` AS payment_status, i.`total` AS wisecp_total
        FROM `' . Queue::INVOICES . '` q LEFT JOIN `invoices` i ON i.`id` = q.`invoice_id`
        WHERE ' . $whereSql . ' ORDER BY q.`invoice_id` DESC LIMIT ' . $perPage . ' OFFSET ' . $offset);
    $invStmt->execute($params);
    $invoices = $invStmt->fetchAll(\PDO::FETCH_ASSOC);
} elseif ($section === 'logs') {
    $requestErrors = ($_GET['result'] ?? '') === 'error';
    $reqWhere = $requestErrors ? 'WHERE `reason` IS NOT NULL' : '';
    $totLogStmt = $pdo->query('SELECT COUNT(*) FROM `' . Queue::REQUESTS . '` ' . $reqWhere);
    $totalLogs = $totLogStmt ? (int) $totLogStmt->fetchColumn() : 0;
    $requestPages = max(1, (int) ceil($totalLogs / $perPage));
    $requestPage = min($page, $requestPages);
    $offset = ($requestPage - 1) * $perPage;
    $logsStmt = $pdo->query('SELECT * FROM `' . Queue::REQUESTS . '` ' . $reqWhere . ' ORDER BY `id` DESC LIMIT ' . $perPage . ' OFFSET ' . $offset);
    $logs = $logsStmt ? $logsStmt->fetchAll(\PDO::FETCH_ASSOC) : [];
}

$hidden = static fn (string $action, int $invoiceId = 0): string => '<input type="hidden" name="gib_action" value="' . $escape($action) . '">'
    . '<input type="hidden" name="gib_token" value="' . $escape($token) . '">'
    . ($invoiceId > 0 ? '<input type="hidden" name="invoice_id" value="' . $invoiceId . '">' : '');
$form = static function (string $action, string $label, string $class = 'gf-btn gf-btn-primary', int $invoiceId = 0, string $busy = 'İşleniyor…', string $bi = '') use ($escape, $hidden, $icon): string {
    return '<form method="post" class="gf-form-inline" data-gib-busy>' . $hidden($action, $invoiceId)
        . '<button class="' . $escape($class) . '" type="submit" data-busy-label="' . $escape($busy) . '">'
        . ($bi !== '' ? $icon($bi) : '') . '<span>' . $escape($label) . '</span></button></form>';
};
$badge = static fn (string $tone, string $text, string $bi = ''): string => '<span class="gf-badge gf-badge-' . $tone . '">' . ($bi !== '' ? '<i class="bi bi-' . $bi . '" aria-hidden="true"></i>' : '') . htmlspecialchars($text, ENT_QUOTES, 'UTF-8') . '</span>';
$titles = ['invoices' => 'Fatura aktarımı', 'setup' => 'Kurulum ve bağlantı', 'settings' => 'Modül ayarları', 'logs' => 'İstek geçmişi'];
$subtitles = [
    'invoices' => 'Ödenen WISECP faturaları GIB Framework paneline imzalı webhook ile aktarılır.',
    'setup' => 'Paneldeki WISECP entegrasyonunu bu modüle bağlayın.',
    'settings' => 'TCKN/VKN alanları, ödeme yöntemi filtreleri, e-Fatura senaryosu, resmileştirme ve etiketleme kuralları.',
    'logs' => 'Panele gönderilen ve panelden gelen son 1000 istek.',
];
?>
<link rel="stylesheet" href="<?= $escape($asset('fonts.css')) ?>">
<link rel="stylesheet" href="<?= $escape($asset('bootstrap-icons.min.css')) ?>">
<link rel="stylesheet" href="<?= $escape($asset('dashboard.css')) ?>">
<script defer src="<?= $escape($asset('dashboard.js')) ?>"></script>
<div class="gibframework-app" id="gibframework-app" lang="tr">
    <header class="gf-navbar">
        <a class="gf-brand" href="<?= $escape($base) ?>">
            <img src="<?= $escape($asset('mark.svg')) ?>" width="43" height="43" alt="">
            <span class="gf-wordmark"><strong>GIB</strong> Framework</span>
        </a>
        <nav class="gf-primary-nav" aria-label="Modül bölümleri">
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
            <a class="gf-chip" href="javascript:history.back()" title="WISECP yönetim paneline dön"><?= $icon('arrow-left') ?><span>WISECP</span></a>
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
                    <span>Modül ayarlarına paneldeki <em>Gelen adres (webhook URL)</em> ve <em>İmza anahtarı</em> değerlerini girin.</span></div>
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
            $tcknOptions = Config::clientFieldOptions('tckn', (string) ($settings['tcknField'] ?? ''));
            $vknOptions = Config::clientFieldOptions('vkn', (string) ($settings['vknField'] ?? ''));
            $taxOfficeOptions = Config::clientFieldOptions('tax_office', (string) ($settings['taxOfficeField'] ?? ''));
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
                <div class="gf-card-header"><h2><?= $icon('sliders') ?>WISECP entegrasyon ayarları</h2></div>
                <form method="post" class="gf-settings-form">
                    <?= $hidden('save_settings') ?>

                    <div class="gf-toggle-grid">
                        <label class="gf-check-card">
                            <input type="checkbox" name="enabled" value="on"<?= $enabled ? ' checked' : '' ?>>
                            <span class="gf-check-copy">
                                <strong>Otomatik aktarım</strong>
                                <small>Ödenen WISECP faturalarını otomatik olarak GIB Framework paneline aktar.</small>
                            </span>
                        </label>
                        <label class="gf-check-card">
                            <input type="checkbox" name="sendImmediately" value="on"<?= $sendImm ? ' checked' : '' ?>>
                            <span class="gf-check-copy">
                                <strong>Ödeme anında hemen gönder</strong>
                                <small>Kapalıysa faturalar yalnızca WISECP zamanlanmış görevinde gönderilir.</small>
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
                                <small class="gf-field-hint">Panel › Entegrasyonlar › WISECP › Kurulum ekranındaki Gelen adres.</small>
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
                                <label class="gf-field-label" for="gf-taxoffice">Vergi dairesi özel alan anahtarı</label>
                                <select id="gf-taxoffice" class="gf-input" name="taxOfficeField">
                                    <?php foreach ($taxOfficeOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curTaxOffice === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">WISECP müşteri ve özel alanlarından otomatik çekilir.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-tckn">TCKN (TC Kimlik No) alanı</label>
                                <select id="gf-tckn" class="gf-input" name="tcknField">
                                    <?php foreach ($tcknOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curTckn === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">Bireysel müşterilerin 11 haneli TC Kimlik numarası alanı.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-vkn">VKN (Vergi Numarası) alanı</label>
                                <select id="gf-vkn" class="gf-input" name="vknField">
                                    <?php foreach ($vknOptions as $optKey => $optLabel): ?>
                                        <option value="<?= $escape($optKey) ?>"<?= $curVkn === (string) $optKey ? ' selected' : '' ?>><?= $escape($optLabel) ?></option>
                                    <?php endforeach; ?>
                                </select>
                                <small class="gf-field-hint">Kurumsal müşterilerin 10 haneli Vergi Numarası alanı.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-rates">Döviz → TL kurları</label>
                                <input id="gf-rates" class="gf-input" name="tryRates" value="<?= $escape($settings['tryRates'] ?? '') ?>" placeholder="USD=41.25 EUR=48.10">
                                <small class="gf-field-hint">Döviz faturalarını TL’ye çevirmek için (boşlukla ayırın).</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-startdate">Geçmiş faturalar başlangıç tarihi</label>
                                <input id="gf-startdate" class="gf-input" name="startDate" value="<?= $escape($settings['startDate'] ?? '') ?>" placeholder="YYYY-AA-GG">
                                <small class="gf-field-hint">Boş bırakılırsa yalnızca yeni ödenen faturalar aktarılır.</small>
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-storename">Satış sitesi adı</label>
                                <input id="gf-storename" class="gf-input" name="storeName" value="<?= $escape($settings['storeName'] ?? '') ?>">
                            </div>
                            <div class="gf-field">
                                <label class="gf-field-label" for="gf-storeurl">Satış sitesi adresi</label>
                                <input id="gf-storeurl" class="gf-input" name="storeUrl" value="<?= $escape($settings['storeUrl'] ?? '') ?>" placeholder="https://...">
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
                                    <small class="gf-field-hint">Listedeki yöntemlerle ödenen faturalar asla gönderilmez.</small>
                                </div>
                                <div class="gf-multi-chips" data-gf-chips></div>
                                <div class="gf-multi-controls">
                                    <select class="gf-input" data-gf-select aria-label="Yoksayılacak ödeme yöntemini seçin">
                                        <option value="">Listeden ödeme yöntemi seçip ekleyin…</option>
                                        <?php foreach ($paymentOptions as $pmKey => $pmLabel): ?>
                                            <option value="<?= $escape($pmKey) ?>"><?= $escape($pmLabel) ?></option>
                                        <?php endforeach; ?>
                                    </select>
                                    <input type="text" class="gf-input" data-gf-add-input placeholder="veya özel ad girin (ör. havale)">
                                    <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-btn>+ Ekle</button>
                                </div>
                            </div>

                            <div class="gf-multi-box" data-gf-multi data-gf-labels="<?= $escape($paymentJson) ?>" data-gf-empty="Tümü kabul edilir (yoksayılanlar hariç)">
                                <input type="hidden" name="acceptedPaymentMethods" value="<?= $escape($settings['acceptedPaymentMethods'] ?? '') ?>">
                                <div class="gf-multi-header">
                                    <label class="gf-field-label">Kabul Edilen Ödeme Yöntemleri (Çoklu)</label>
                                    <small class="gf-field-hint">Doluysa yalnızca seçili yöntemlerle ödenen faturalar gönderilir.</small>
                                </div>
                                <div class="gf-multi-chips" data-gf-chips></div>
                                <div class="gf-multi-controls">
                                    <select class="gf-input" data-gf-select aria-label="Kabul edilecek ödeme yöntemini seçin">
                                        <option value="">Listeden ödeme yöntemi seçip ekleyin…</option>
                                        <?php foreach ($paymentOptions as $pmKey => $pmLabel): ?>
                                            <option value="<?= $escape($pmKey) ?>"><?= $escape($pmLabel) ?></option>
                                        <?php endforeach; ?>
                                    </select>
                                    <input type="text" class="gf-input" data-gf-add-input placeholder="veya özel ad girin (ör. paytr)">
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
                                    <small class="gf-field-hint">Faturayı GIB Framework panelinde otomatik etiketler. Her kural bir ölçüte bakar ve eşleşen faturaya belirlediğiniz etiketi uygular.</small>
                                </div>
                                <button type="button" class="gf-btn gf-btn-light gf-btn-sm" data-gf-add-rule>+ Kural Ekle</button>
                            </div>
                            <div class="gf-rules-empty" data-gf-rules-empty>
                                <?= $icon('tags') ?>
                                <p>Henüz etiketleme kuralı tanımlanmadı. Faturaları ülkeye, dile, para birimine veya ödeme yöntemine göre etiketlemek için bir kural ekleyin.</p>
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
                        <div><dt>Ödeme anında gönder</dt><dd><?= ($settings['sendImmediately'] ?? 'on') === 'on' ? $badge('success', 'Açık') : $badge('muted', 'Kapalı (yalnızca cron)') ?></dd></div>
                        <div><dt>Müşteri erişim güvenliği</dt><dd>Her kesilen fatura müşteriye SMS / e-posta ve müşteri paneli üzerinden kendisine özel <strong>8 haneli kod</strong> (ör. <code>A8R6-H9B0</code>) ile iletilir.</dd></div>
                    </dl>
                    <div class="gf-card-actions">
                        <a class="gf-btn gf-btn-light" href="<?= $escape($sectionUrl('settings')) ?>"><?= $icon('sliders') ?><span>Modül ayarlarını aç</span></a>
                        <?= $form('probe', 'Bağlantıyı test et', 'gf-btn gf-btn-primary', 0, 'Test ediliyor…', 'plug') ?>
                    </div>
                </section>

                <section class="gf-card">
                    <div class="gf-card-header"><h2><?= $icon('tools') ?>Kurulum adımları</h2></div>
                    <ol class="gf-steps">
                        <li><span class="gf-step-no">1</span><div><strong>Panelde WISECP entegrasyonunu açın</strong><p>GIB Framework › Ayarlar › Entegrasyonlar › WISECP sayfasında <b>Etkin</b>'i açıp kaydedin.</p></div></li>
                        <li><span class="gf-step-no">2</span><div><strong>Gelen adresi ve imza anahtarını girin</strong><p>Bu eklentinin <b>Ayarlar</b> sekmesine <b>Gelen adres (webhook URL)</b> ve <b>İmza anahtarı</b> değerlerini yapıştırın.</p></div></li>
                        <li><span class="gf-step-no">3</span><div><strong>Bildirim adresini tanımlayın</strong><p>Aşağıdaki callback adresini GIB Framework › WISECP › <b>Bildirim adresi</b> alanına yazın.</p></div></li>
                        <li><span class="gf-step-no">4</span><div><strong>Bağlantıyı test edin</strong><p><b>Bağlantıyı test et</b> düğmesiyle imzalı ping doğrulaması yapın.</p></div></li>
                    </ol>
                </section>
            </div>

            <section class="gf-card">
                <div class="gf-card-header"><h2><?= $icon('bell') ?>Durum bildirimleri &amp; 8 haneli müşteri erişim kodu senkronizasyonu</h2>
                    <?= !empty($state['last_callback_at']) ? $badge('success', 'Bildirim alınıyor', 'check2') : $badge('muted', 'Henüz bildirim yok') ?></div>
                <p>Paneldeki WISECP entegrasyonunun <b>Bildirim adresi (webhook URL)</b> alanına aşağıdaki adresi yazın ve fatura olaylarını seçin.
                    (Not: WISECP güvenlik kuralları <code>/coremio/</code> altındaki PHP dosyalarını engellediği için doğrudan site kökündeki <code>?gibframework_callback=1</code> adresi kullanılır.)
                    Belge durumu, belge numarası, Resmi Fatura bağlantısı ve <strong>8 haneli erişim kodu</strong> otomatik olarak WISECP'e aktarılır.</p>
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
                        <thead><tr><th>İstek</th><th>Sonuç</th><th>Süre</th><th>Fatura</th><th>Zaman (TSİ)</th></tr></thead>
                        <tbody>
                        <?php foreach ($logs as $log): ?>
                            <tr>
                                <td><span class="gf-method gf-method-<?= $log['method'] === 'IN' ? 'in' : 'out' ?>"><?= $log['method'] === 'IN' ? 'GELEN' : $escape($log['method']) ?></span> <code><?= $escape($log['endpoint']) ?></code></td>
                                <td><?= $log['reason'] === null ? $badge('success', (string) ($log['http_status'] ?: 'OK')) : $badge('warning', (string) ($log['http_status'] ?: 'Bağlantı hatası')) ?>
                                    <?php if ($log['reason'] !== null): ?><span class="gf-cell-note"><?= $escape($reasonText($log['reason'])) ?></span><?php endif; ?></td>
                                <td class="gf-nowrap"><?= (int) $log['duration_ms'] ?> ms</td>
                                <td><?= !empty($log['invoice_id']) ? '#' . (int) $log['invoice_id'] : '—' ?></td>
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
                            <?php $logPage = $sectionUrl('logs') . ($requestErrors ? '&result=error' : '') . '&page='; ?>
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
                        <?php if ($persistedModule !== null): ?><input type="hidden" name="module" value="<?= $escape($persistedModule) ?>"><?php endif; ?>
                        <input type="hidden" name="view" value="<?= $escape($tab) ?>">
                        <span class="gf-input-icon"><img src="<?= $escape($asset('icons/search.svg')) ?>" width="17" height="17" alt="">
                            <input id="gib-invoice-search" class="gf-input" name="q" maxlength="70" value="<?= $escape($search) ?>" placeholder="Fatura ID, belge no veya erişim kodu"></span>
                        <button type="submit" class="gf-btn gf-btn-primary"><?= $icon('search') ?><span>Ara</span></button>
                        <?php if ($search !== ''): ?><a class="gf-btn gf-btn-light" href="<?= $escape($url($tab)) ?>"><?= $icon('x-lg') ?><span>Temizle</span></a><?php endif; ?>
                    </form>
                    <form class="gf-search" method="post" data-gib-busy>
                        <?= $hidden('enqueue') ?>
                        <input id="gib-enqueue" class="gf-input gf-input-narrow" name="invoice_id" inputmode="numeric" pattern="[0-9]+" required placeholder="Fatura ID">
                        <button type="submit" class="gf-btn gf-btn-light" data-busy-label="Ekleniyor…"><?= $icon('plus-lg') ?><span>Kuyruğa ekle</span></button>
                    </form>
                </div>
                <div class="gf-table-wrap" tabindex="0">
                    <table class="gf-table">
                        <thead><tr>
                            <th>WISECP faturası</th><th>Ödeme</th><th>GIB Framework durumu</th>
                            <th>Belge no &amp; Erişim kodu</th><th>Aktarım (TSİ)</th><th class="gf-right">İşlem</th>
                        </tr></thead>
                        <tbody>
                        <?php foreach ($invoices as $invoice):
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
                                <td><strong><?= $escape(!empty($invoice['wisecp_number']) ? $invoice['wisecp_number'] : '#' . $invoice['invoice_id']) ?></strong>
                                    <?php if (!empty($invoice['wisecp_number'])): ?><span class="gf-cell-sub">#<?= (int) $invoice['invoice_id'] ?></span><?php endif; ?></td>
                                <td><?= $escape($paymentLabels[$invoice['payment_status'] ?? ''] ?? $invoice['payment_status'] ?? '—') ?>
                                    <?php if (is_numeric($invoice['wisecp_total'] ?? null)): ?><span class="gf-cell-sub"><?= $escape(number_format((float) $invoice['wisecp_total'], 2, ',', '.')) ?></span><?php endif; ?></td>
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
                                        <?= $form('retry', 'Şimdi dene', 'gf-btn gf-btn-light gf-btn-sm', (int) $invoice['invoice_id'], 'İşleniyor…', 'arrow-clockwise') ?>
                                    <?php elseif (in_array($status, Queue::STATUSES['İnceleme'], true)): ?>
                                        <?= $form('resend', 'Yeniden gönder', 'gf-btn gf-btn-light gf-btn-sm', (int) $invoice['invoice_id'], 'İşleniyor…', 'arrow-repeat') ?>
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
    <footer class="gf-footer">GIB Framework WISECP modülü v<?= $escape(GIBFRAMEWORK_WISECP_VERSION) ?></footer>
</div>
