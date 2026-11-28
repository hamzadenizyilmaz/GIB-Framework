<?php

/**
 * WISECP eklenti kancaları.
 * Kütüphane dosyaları (Queue, WebhookClient vb.) yalnızca ilgili kanca veya bildirim tetiklendiğinde
 * tembel olarak (lazy-load) yüklenir; normal sayfa yüklemelerinde sıfır yük ve sıfır çökme riski sağlar.
 * PHP 7.4–8.4 ile tam uyumludur.
 */

if (defined('GIBFRAMEWORK_WISECP_HOOKS_LOADED')) {
    return;
}
define('GIBFRAMEWORK_WISECP_HOOKS_LOADED', true);

if (!defined('GIBFRAMEWORK_WISECP_VERSION')) {
    define('GIBFRAMEWORK_WISECP_VERSION', '2.3.3');
}

// WISECP /coremio/.htaccess çoğu sunucuda callback.php'ye doğrudan erişimi 403 ile engeller.
// https://WISECP_ADRESI/?gibframework_callback=1 isteği doğrudan güvenli şekilde işlenir.
if (($_GET['gibframework_callback'] ?? '') === '1') {
    require_once __DIR__ . '/lib/Config.php';
    require_once __DIR__ . '/lib/WebhookClient.php';
    require_once __DIR__ . '/lib/InvoicePayload.php';
    require_once __DIR__ . '/lib/Queue.php';
    require_once __DIR__ . '/lib/CallbackHandler.php';
    \GibFramework\Wisecp\CallbackHandler::handle();
}

if (!class_exists('\Hook')) {
    return;
}

if (!function_exists('gibframework_wisecp_boot')) {
    function gibframework_wisecp_boot(): void
    {
        require_once __DIR__ . '/lib/Config.php';
        require_once __DIR__ . '/lib/WebhookClient.php';
        require_once __DIR__ . '/lib/InvoicePayload.php';
        require_once __DIR__ . '/lib/Queue.php';
    }
}

if (!function_exists('gibframework_wisecp_client_records')) {
    function gibframework_wisecp_client_records(int $clientId, array $invoiceIds = []): array
    {
        if ($clientId <= 0 || !\GibFramework\Wisecp\Queue::hasTable(\GibFramework\Wisecp\Queue::INVOICES)) {
            return [];
        }
        $pdo = \GibFramework\Wisecp\Config::pdo();
        if ($invoiceIds !== []) {
            $ids = array_values(array_filter(array_map('intval', $invoiceIds), static function (int $v): bool {
                return $v > 0;
            }));
            if ($ids === []) {
                return [];
            }
            $placeholders = implode(',', array_fill(0, count($ids), '?'));
            $sql = 'SELECT q.`invoice_id`, q.`public_url`, q.`access_code`, q.`document_number`
                    FROM `' . \GibFramework\Wisecp\Queue::INVOICES . '` q
                    INNER JOIN `invoices` i ON i.`id` = q.`invoice_id`
                    WHERE i.`user_id` = ? AND q.`public_url` IS NOT NULL AND q.`invoice_id` IN (' . $placeholders . ')';
            $stmt = $pdo->prepare($sql);
            $stmt->execute(array_merge([$clientId], $ids));
        } else {
            $sql = 'SELECT q.`invoice_id`, q.`public_url`, q.`access_code`, q.`document_number`
                    FROM `' . \GibFramework\Wisecp\Queue::INVOICES . '` q
                    INNER JOIN `invoices` i ON i.`id` = q.`invoice_id`
                    WHERE i.`user_id` = ? AND q.`public_url` IS NOT NULL
                    ORDER BY q.`invoice_id` DESC LIMIT 250';
            $stmt = $pdo->prepare($sql);
            $stmt->execute([$clientId]);
        }

        $map = [];
        while ($row = $stmt->fetch(\PDO::FETCH_ASSOC)) {
            $url = trim((string) ($row['public_url'] ?? ''));
            if ($url === '') {
                continue;
            }
            $map[(int) $row['invoice_id']] = [
                'url'  => $url,
                'code' => !empty($row['access_code']) ? (string) $row['access_code'] : null,
                'doc'  => !empty($row['document_number']) ? (string) $row['document_number'] : null,
            ];
        }
        return $map;
    }
}

if (!function_exists('gibframework_wisecp_client_id')) {
    function gibframework_wisecp_client_id(): int
    {
        if (class_exists('\User') && method_exists('\User', 'LoginData')) {
            $login = \User::LoginData();
            if (is_array($login) && !empty($login['id'])) {
                return (int) $login['id'];
            }
            if (is_object($login) && !empty($login->id)) {
                return (int) $login->id;
            }
        }
        if (class_exists('\UserManager') && method_exists('\UserManager', 'GetSession')) {
            $session = \UserManager::GetSession('login');
            if (is_array($session) && !empty($session['id'])) {
                return (int) $session['id'];
            }
        }
        return (int) ($_SESSION['user_login']['id'] ?? $_SESSION['uid'] ?? 0);
    }
}

if (!function_exists('gibframework_wisecp_extract_invoice_id')) {
    function gibframework_wisecp_extract_invoice_id($invoice = null): int
    {
        if (is_array($invoice) && !empty($invoice['id'])) {
            return (int) $invoice['id'];
        }
        if (is_object($invoice) && !empty($invoice->id)) {
            return (int) $invoice->id;
        }
        if (is_numeric($invoice) && (int) $invoice > 0) {
            return (int) $invoice;
        }
        $fromGet = $_GET['id'] ?? ($_GET['invoice_id'] ?? 0);
        if (is_numeric($fromGet) && (int) $fromGet > 0) {
            return (int) $fromGet;
        }
        $uri = (string) ($_SERVER['REQUEST_URI'] ?? '');
        if (preg_match('~/(?:invoices?/detail|invoice(?:-detail)?)/([1-9][0-9]*)(?:[/?#]|$)~i', $uri, $match)) {
            return (int) $match[1];
        }
        return 0;
    }
}

if (!function_exists('gibframework_wisecp_render_client_widget')) {
    function gibframework_wisecp_render_client_widget(array $records, ?int $currentInvoiceId = null): string
    {
        if ($records === []) {
            return '';
        }
        $e = static function ($v): string {
            return htmlspecialchars((string) $v, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
        };
        $assetBase = rtrim(\GibFramework\Wisecp\Config::systemUrl(), '/');
        $prefix = ($assetBase !== '' ? $assetBase : '') . '/coremio/modules/Addons/GIBFramework/assets/';
        $ver = GIBFRAMEWORK_WISECP_VERSION;

        $html = '<link rel="stylesheet" href="' . $e($prefix . 'client.css?v=' . $ver) . '">';
        if ($currentInvoiceId !== null && isset($records[$currentInvoiceId])) {
            $r = $records[$currentInvoiceId];
            $html .= '<div class="gibframework-wisecp-box">'
                . '<div><strong>Resmi E-Fatura / E-Arşiv Belgesi Hazır</strong>'
                . ($r['doc'] ? ' · Belge no: <code>' . $e($r['doc']) . '</code>' : '')
                . ($r['code'] ? ' · Size özel erişim kodu: <span class="gibframework-wisecp-code">' . $e($r['code']) . '</span>' : '')
                . '</div>'
                . '<a class="gibframework-wisecp-btn" href="' . $e($r['url']) . '" target="_blank" rel="noopener">Resmi Faturayı Görüntüle</a>'
                . '</div>';
        }

        $json = (string) json_encode($records, JSON_UNESCAPED_SLASHES | JSON_HEX_TAG | JSON_HEX_AMP | JSON_HEX_APOS | JSON_HEX_QUOT);
        $html .= '<div id="gibframework-wisecp-data" data-records="' . $e($json) . '" hidden></div>'
            . '<script defer src="' . $e($prefix . 'client.js?v=' . $ver) . '"></script>';
        return $html;
    }
}

/**
 * WISECP zamanlanmış görev kuyruğu kaydı (WISECP v3/v5 CronJobQueue).
 */
\Hook::add('register:cronjobs', 1, static function (): void {
    try {
        gibframework_wisecp_boot();
        if (class_exists('\WISECP\CronJobs\CronJobQueue') && method_exists('\WISECP\CronJobs\CronJobQueue', 'register')) {
            require_once __DIR__ . '/lib/CronSyncDiscover.php';
            \WISECP\CronJobs\CronJobQueue::register(
                \GibFramework\Wisecp\CronSyncDiscover::TYPE,
                \GibFramework\Wisecp\CronSyncDiscover::class
            );
        }
    } catch (\Throwable $e) {
        error_log('GIB Framework (WISECP): Cron görevi kaydedilemedi (' . $e->getMessage() . ').');
    }
});

/**
 * Eski WISECP sürümleri için uyumlu CronJobs kancası.
 */
\Hook::add('CronJobs', 10, static function (): void {
    try {
        gibframework_wisecp_boot();
        $settings = \GibFramework\Wisecp\Config::all();
        if (($settings['enabled'] ?? 'off') !== 'on') {
            return;
        }
        \GibFramework\Wisecp\Queue::run($settings);
    } catch (\Throwable $e) {
        error_log('GIB Framework (WISECP): Fatura kuyruğu çalıştırılamadı.');
    }
});

/**
 * WISECP fatura "paid" durumuna geçtiğinde kuyruğa ekler ve anlık gönderim açıksa gönderir.
 */
\Hook::add('action:invoice.status_changed', 10, static function ($snapshot, $status = '', $oldStatus = null, $options = []): void {
    $id = (int) (is_array($snapshot) ? ($snapshot['id'] ?? 0)
        : (is_object($snapshot) ? ($snapshot->id ?? 0) : (is_numeric($snapshot) ? $snapshot : 0)));
    if (strtolower((string) $status) !== 'paid' || $id <= 0) {
        return;
    }

    try {
        gibframework_wisecp_boot();
        $settings = \GibFramework\Wisecp\Config::all();
        if (($settings['enabled'] ?? 'off') !== 'on') {
            return;
        }
        \GibFramework\Wisecp\Queue::enqueue($id);
    } catch (\Throwable $e) {
        error_log('GIB Framework (WISECP): Fatura #' . $id . ' kuyruğa yazılamadı.');
        return;
    }

    if (($settings['sendImmediately'] ?? 'on') === 'on') {
        try {
            \GibFramework\Wisecp\Queue::sendOne($id, $settings);
        } catch (\Throwable $e) {
            error_log('GIB Framework (WISECP): Fatura #' . $id . ' hemen gönderilemedi; cron yeniden deneyecek.');
        }
    }
});

$renderClientDetail = static function ($invoice = null): string {
    static $rendered = false;
    if ($rendered) {
        return '';
    }
    try {
        gibframework_wisecp_boot();
        if ((\GibFramework\Wisecp\Config::all()['enabled'] ?? 'off') !== 'on') {
            return '';
        }
        $clientId = gibframework_wisecp_client_id();
        $invId = gibframework_wisecp_extract_invoice_id($invoice);
        if ($clientId <= 0 || $invId <= 0) {
            return '';
        }
        $records = gibframework_wisecp_client_records($clientId, [$invId]);
        if ($records === []) {
            return '';
        }
        $rendered = true;
        return gibframework_wisecp_render_client_widget($records, $invId);
    } catch (\Throwable $e) {
        return '';
    }
};

$renderClientList = static function (): string {
    static $rendered = false;
    if ($rendered) {
        return '';
    }
    try {
        gibframework_wisecp_boot();
        if ((\GibFramework\Wisecp\Config::all()['enabled'] ?? 'off') !== 'on') {
            return '';
        }
        $clientId = gibframework_wisecp_client_id();
        if ($clientId <= 0) {
            return '';
        }
        $records = gibframework_wisecp_client_records($clientId);
        if ($records === []) {
            return '';
        }
        $rendered = true;
        return gibframework_wisecp_render_client_widget($records, null);
    } catch (\Throwable $e) {
        return '';
    }
};

foreach ([
    'ui:client.account/invoice-detail.bottom',
    'ui:client.account/invoice-detail.after',
    'ui:client.account.invoice-detail.bottom',
    'ui:client.invoice_detail.bottom',
    'ui:client.invoice_detail.items_after',
    'ui:account/invoice-detail:bottom',
] as $detailHook) {
    \Hook::add($detailHook, 10, $renderClientDetail);
}

foreach ([
    'ui:client.account/invoices.bottom',
    'ui:client.account.invoices.bottom',
    'ui:client.account_invoices.bottom',
] as $listHook) {
    \Hook::add($listHook, 10, $renderClientList);
}

$renderAdminDetail = static function ($invoice = null): string {
    static $rendered = false;
    if ($rendered) {
        return '';
    }
    try {
        gibframework_wisecp_boot();
        $id = gibframework_wisecp_extract_invoice_id($invoice);
        if ($id <= 0 || !\GibFramework\Wisecp\Queue::hasTable(\GibFramework\Wisecp\Queue::INVOICES)) {
            return '';
        }
        $stmt = \GibFramework\Wisecp\Config::pdo()->prepare('SELECT * FROM `' . \GibFramework\Wisecp\Queue::INVOICES . '` WHERE `invoice_id` = ?');
        $stmt->execute([$id]);
        $row = $stmt->fetch(\PDO::FETCH_ASSOC);
        if (!$row) {
            return '';
        }
        $rendered = true;
        $e = static function ($v): string {
            return htmlspecialchars((string) $v, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
        };
        $statusText = $row['document_status'] ?: (!empty($row['draft_id']) ? 'Aktarıldı' : 'Kuyrukta');
        $html = '<div style="margin:12px 0;padding:12px 16px;border:1px solid #e6d8ca;border-radius:10px;background:#fffdfa;font-size:13px;color:#181a2f">'
            . '<strong>GIB Framework:</strong> ' . $e($statusText)
            . (!empty($row['document_number']) ? ' · Belge no: <code>' . $e($row['document_number']) . '</code>' : '')
            . (!empty($row['access_code']) ? ' · Erişim kodu: <code style="font-weight:700;letter-spacing:.05em">' . $e($row['access_code']) . '</code>' : '');
        if (!empty($row['public_url'])) {
            $html .= ' <a style="display:inline-block;margin-left:8px;padding:4px 10px;border-radius:6px;background:#1c3934;color:#fff;text-decoration:none;font-weight:600" href="'
                . $e($row['public_url']) . '" target="_blank" rel="noopener">Resmi Fatura</a>';
        }
        $adminDir = defined('ADMINDIR') ? trim((string) ADMINDIR, '/') : (preg_match('~^/([^/]+)/~', (string) ($_SERVER['REQUEST_URI'] ?? ''), $am) ? $am[1] : 'admin');
        $addonUrl = '/' . $adminDir . '/tools/addons/GIBFramework?q=' . $id;
        $html .= ' <a style="display:inline-block;margin-left:6px;padding:4px 10px;border-radius:6px;background:#f2ebe2;color:#181a2f;text-decoration:none" href="' . $e($addonUrl) . '">Modülde aç</a></div>';
        return $html;
    } catch (\Throwable $e) {
        return '';
    }
};

\Hook::add('ui:admin.invoice_detail.bottom', 10, $renderAdminDetail);
\Hook::add('ui:admin.invoice_detail.summary', 10, $renderAdminDetail);
