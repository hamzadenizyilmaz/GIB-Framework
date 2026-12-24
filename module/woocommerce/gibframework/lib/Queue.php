<?php

namespace GibFramework\WooCommerce;

defined('ABSPATH') || exit;

/**
 * WooCommerce siparişlerini veritabanında kuyruklar, kilitler, GIB Framework paneline aktarır ve
 * panelden dönen olayları (durum, belge no, Resmi Fatura linki, 8 haneli erişim kodu) işler.
 * HPOS (Custom Order Tables) ve klasik wp_posts ile %100 uyumludur.
 */
final class Queue
{
    public const STATUSES = [
        'Taslak'            => ['Draft', 'Validating', 'Validated', 'AwaitingApproval'],
        'İmza bekleyen'     => ['Approved', 'Signing'],
        'İmzalı / iletimde' => ['Signed', 'Queued', 'Transmitting'],
        'Kesinleşen'        => ['Sent', 'Acknowledged', 'Delivered', 'Accepted'],
        'İnceleme'          => ['InDoubt', 'Rejected', 'Cancelled', 'Objected', 'Failed'],
    ];

    /** @var array<string, bool> */
    private static array $schemaCache = [];

    public static function tableInvoices(): string
    {
        global $wpdb;
        return $wpdb->prefix . 'gibframework_woo_queue';
    }

    public static function tableState(): string
    {
        global $wpdb;
        return $wpdb->prefix . 'gibframework_woo_state';
    }

    public static function tableRequests(): string
    {
        global $wpdb;
        return $wpdb->prefix . 'gibframework_woo_requests';
    }

    public static function hasTable(string $table): bool
    {
        return self::$schemaCache[$table] ??= self::checkTable($table);
    }

    public static function hasColumn(string $table, string $column): bool
    {
        $key = $table . '.' . $column;
        return self::$schemaCache[$key] ??= self::checkColumn($table, $column);
    }

    private static function checkTable(string $table): bool
    {
        global $wpdb;
        try {
            $sql = $wpdb->prepare(
                'SELECT 1 FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = %s LIMIT 1',
                $table
            );
            return $wpdb->get_var($sql) !== null;
        } catch (\Throwable $e) {
            return false;
        }
    }

    private static function checkColumn(string $table, string $column): bool
    {
        global $wpdb;
        try {
            $sql = $wpdb->prepare(
                'SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = %s AND column_name = %s LIMIT 1',
                $table,
                $column
            );
            return $wpdb->get_var($sql) !== null;
        } catch (\Throwable $e) {
            return false;
        }
    }

    public static function install(): void
    {
        global $wpdb;
        $charset = $wpdb->get_charset_collate();
        $inv = self::tableInvoices();
        $st = self::tableState();
        $req = self::tableRequests();

        $wpdb->query("CREATE TABLE IF NOT EXISTS `{$inv}` (
            `order_id` bigint unsigned NOT NULL PRIMARY KEY,
            `attempts` int unsigned NOT NULL DEFAULT 0,
            `next_at` bigint unsigned NOT NULL DEFAULT 0,
            `draft_id` varchar(36) NULL,
            `reason` varchar(64) NULL,
            `detail` varchar(255) NULL,
            `delivery_key` varchar(100) NULL,
            `document_status` varchar(32) NULL,
            `document_number` varchar(50) NULL,
            `draft_number` varchar(50) NULL,
            `submitted_at` bigint unsigned NULL,
            `checked_at` bigint unsigned NULL,
            `check_due_at` bigint unsigned NOT NULL DEFAULT 0,
            `check_reason` varchar(64) NULL,
            `public_url` varchar(600) NULL,
            `access_code` varchar(16) NULL,
            `last_event_sequence` bigint unsigned NULL,
            KEY `idx_draft_next` (`draft_id`, `next_at`, `order_id`),
            KEY `idx_doc_status` (`document_status`, `order_id`),
            KEY `idx_check_due` (`check_due_at`, `order_id`)
        ) {$charset}");

        $wpdb->query("CREATE TABLE IF NOT EXISTS `{$st}` (
            `id` int unsigned NOT NULL PRIMARY KEY,
            `source_id` varchar(32) NOT NULL,
            `target_id` varchar(36) NULL,
            `next_at` bigint unsigned NOT NULL DEFAULT 0,
            `reason` varchar(64) NULL,
            `last_cron_at` bigint unsigned NULL,
            `last_success_at` bigint unsigned NULL,
            `last_callback_at` bigint unsigned NULL
        ) {$charset}");

        $wpdb->query("CREATE TABLE IF NOT EXISTS `{$req}` (
            `id` bigint unsigned NOT NULL AUTO_INCREMENT PRIMARY KEY,
            `requested_at` bigint unsigned NOT NULL,
            `method` varchar(8) NOT NULL,
            `endpoint` varchar(100) NOT NULL,
            `http_status` int unsigned NOT NULL DEFAULT 0,
            `duration_ms` int unsigned NOT NULL DEFAULT 0,
            `reason` varchar(64) NULL,
            `order_id` bigint unsigned NULL,
            KEY `idx_req_at` (`requested_at`),
            KEY `idx_req_ord` (`order_id`)
        ) {$charset}");

        $wpdb->query($wpdb->prepare(
            "INSERT IGNORE INTO `{$st}` (`id`, `source_id`) VALUES (1, %s)",
            bin2hex(random_bytes(16))
        ));
        self::$schemaCache = [];
        self::upgrade();
    }

    public static function upgrade(): void
    {
        self::locked(function (): void {
            self::migrate();
            self::$schemaCache = [];
        }, true);
    }

    private static function migrate(): void
    {
        $inv = self::tableInvoices();
        $st = self::tableState();
        $req = self::tableRequests();
        if (!self::hasTable($inv) || !self::hasTable($st) || !self::hasTable($req)) {
            self::install();
            return;
        }
        global $wpdb;
        if (!self::hasColumn($inv, 'access_code')) {
            $wpdb->query("ALTER TABLE `{$inv}` ADD COLUMN `access_code` varchar(16) NULL AFTER `public_url`");
        }
        if (!self::hasColumn($inv, 'last_event_sequence')) {
            $wpdb->query("ALTER TABLE `{$inv}` ADD COLUMN `last_event_sequence` bigint unsigned NULL AFTER `access_code`");
        }
        if (!self::hasColumn($st, 'last_callback_at')) {
            $wpdb->query("ALTER TABLE `{$st}` ADD COLUMN `last_callback_at` bigint unsigned NULL AFTER `last_success_at`");
        }
    }

    /** @return array<string, mixed>|null */
    public static function getOrderRow(int $orderId): ?array
    {
        if ($orderId <= 0 || !self::hasTable(self::tableInvoices())) {
            return null;
        }
        global $wpdb;
        $inv = self::tableInvoices();
        $row = $wpdb->get_row($wpdb->prepare("SELECT * FROM `{$inv}` WHERE `order_id` = %d LIMIT 1", $orderId), ARRAY_A);
        return is_array($row) ? $row : null;
    }

    public static function enqueue(int $orderId): void
    {
        if ($orderId <= 0) {
            return;
        }
        $inv = self::tableInvoices();
        if (!self::hasTable($inv)) {
            self::install();
        }
        global $wpdb;
        $wpdb->query($wpdb->prepare(
            "INSERT IGNORE INTO `{$inv}` (`order_id`, `next_at`) VALUES (%d, %d)",
            $orderId,
            time()
        ));
    }

    public static function retry(int $orderId): bool
    {
        global $wpdb;
        $inv = self::tableInvoices();
        $updated = $wpdb->query($wpdb->prepare(
            "UPDATE `{$inv}` SET `next_at` = %d, `reason` = NULL, `detail` = NULL WHERE `order_id` = %d AND `draft_id` IS NULL",
            time(),
            $orderId
        ));
        return (int) $updated > 0;
    }

    public static function resend(int $orderId): bool
    {
        global $wpdb;
        $inv = self::tableInvoices();
        $updated = $wpdb->query($wpdb->prepare(
            "UPDATE `{$inv}`
             SET `draft_id` = NULL, `attempts` = 0, `next_at` = %d, `reason` = NULL, `detail` = NULL,
                 `document_status` = NULL, `document_number` = NULL, `draft_number` = NULL,
                 `check_reason` = NULL, `public_url` = NULL, `access_code` = NULL, `last_event_sequence` = NULL
             WHERE `order_id` = %d",
            time(),
            $orderId
        ));
        return (int) $updated > 0;
    }

    public static function resumeQueue(): void
    {
        global $wpdb;
        $st = self::tableState();
        if (!self::hasTable($st)) {
            self::install();
        }
        $wpdb->query("UPDATE `{$st}` SET `reason` = NULL, `next_at` = 0 WHERE `id` = 1");
    }

    public static function run(array $settings, bool $force = false): void
    {
        self::locked(static function () use ($settings, $force): void {
            if (!self::hasColumn(self::tableInvoices(), 'access_code')) {
                self::migrate();
                self::$schemaCache = [];
            }
            global $wpdb;
            $st = self::tableState();
            $req = self::tableRequests();
            if ($force) {
                $wpdb->query("UPDATE `{$st}` SET `next_at` = 0 WHERE `id` = 1");
            }
            self::backfill($settings);
            self::process($settings);

            // Son 1000 istek kaydını tut
            $cutoff = $wpdb->get_var("SELECT `id` FROM `{$req}` ORDER BY `id` DESC LIMIT 1 OFFSET 999");
            if ($cutoff !== null && is_numeric($cutoff)) {
                $wpdb->query($wpdb->prepare("DELETE FROM `{$req}` WHERE `id` < %d", (int) $cutoff));
            }

            $wpdb->query($wpdb->prepare("UPDATE `{$st}` SET `last_cron_at` = %d WHERE `id` = 1", time()));
        });
    }

    public static function sendOne(int $orderId, array $settings): void
    {
        self::locked(static function () use ($orderId, $settings): void {
            if (!self::hasColumn(self::tableInvoices(), 'access_code')) {
                self::migrate();
                self::$schemaCache = [];
            }
            global $wpdb;
            $inv = self::tableInvoices();
            $st = self::tableState();
            $state = $wpdb->get_row("SELECT * FROM `{$st}` WHERE `id` = 1", ARRAY_A) ?: [];
            $row = $wpdb->get_row($wpdb->prepare("SELECT * FROM `{$inv}` WHERE `order_id` = %d", $orderId), ARRAY_A);
            if (!$row || $row['draft_id'] !== null || ((int) ($state['next_at'] ?? 0)) > time()) {
                return;
            }
            $trackedId = $orderId;
            try {
                $client = self::client($settings, $trackedId);
            } catch (DeliveryException $error) {
                self::pause($error);
                return;
            }
            self::deliver($client, $row, $settings);
        });
    }

    public static function recordRequest(string $method, string $endpoint, int $status, int $duration, ?string $reason, ?int $orderId = null): void
    {
        $req = self::tableRequests();
        if (!self::hasTable($req)) {
            return;
        }
        global $wpdb;
        $wpdb->query($wpdb->prepare(
            "INSERT INTO `{$req}` (`requested_at`, `method`, `endpoint`, `http_status`, `duration_ms`, `reason`, `order_id`)
             VALUES (%d, %s, %s, %d, %d, NULLIF(%s, ''), NULLIF(%d, 0))",
            time(),
            substr($method, 0, 8),
            substr($endpoint, 0, 100),
            max(0, $status),
            max(0, $duration),
            $reason === null ? '' : substr($reason, 0, 64),
            $orderId === null ? 0 : (int) $orderId
        ));
    }

    public static function applyEvent(string $event, array $data, ?int $sequence): string
    {
        if (!self::hasColumn(self::tableState(), 'last_callback_at')) {
            self::migrate();
            self::$schemaCache = [];
        }
        global $wpdb;
        $now = time();
        $inv = self::tableInvoices();
        $st = self::tableState();
        $wpdb->query($wpdb->prepare("UPDATE `{$st}` SET `last_callback_at` = %d WHERE `id` = 1", $now));

        if ($event === 'ping') {
            return 'pong';
        }

        $draftId = is_string($data['invoiceId'] ?? null) && WebhookClient::isUuid($data['invoiceId'])
            ? strtolower($data['invoiceId']) : null;
        $orderId = preg_match('/^woo-([1-9][0-9]{0,18})$/D', (string) ($data['externalOrderId'] ?? ''), $match)
            ? (int) $match[1] : 0;

        $row = null;
        if ($orderId > 0) {
            $row = $wpdb->get_row($wpdb->prepare("SELECT * FROM `{$inv}` WHERE `order_id` = %d", $orderId), ARRAY_A);
        } elseif ($draftId !== null) {
            $row = $wpdb->get_row($wpdb->prepare("SELECT * FROM `{$inv}` WHERE `draft_id` = %s", $draftId), ARRAY_A);
        }

        if (is_array($row) && $draftId !== null && !empty($row['draft_id']) && strtolower((string) $row['draft_id']) !== $draftId) {
            return 'unmatched';
        }
        if (!is_array($row)) {
            if ($orderId <= 0 || !function_exists('wc_get_order')) {
                return 'unmatched';
            }
            $wcOrder = wc_get_order($orderId);
            if (!($wcOrder instanceof \WC_Order)) {
                return 'unmatched';
            }
            $wpdb->query($wpdb->prepare(
                "INSERT IGNORE INTO `{$inv}` (`order_id`, `next_at`, `submitted_at`) VALUES (%d, %d, %d)",
                $orderId,
                $now,
                $now
            ));
            $row = ['order_id' => $orderId, 'draft_id' => null];
        }

        $status = is_string($data['status'] ?? null) && preg_match('/^[A-Za-z]{3,30}$/', $data['status'])
            ? $data['status'] : null;

        $sets = ['`checked_at` = %d', '`check_reason` = NULL'];
        $params = [$now];

        if ($draftId !== null && empty($row['draft_id'])) {
            $sets[] = '`draft_id` = %s';
            $params[] = $draftId;
        }
        if ($status !== null) {
            $sets[] = '`document_status` = %s';
            $params[] = $status;
        }
        foreach (['documentNumber' => 'document_number', 'draftNumber' => 'draft_number'] as $key => $column) {
            if (is_string($data[$key] ?? null) && trim($data[$key]) !== '') {
                $sets[] = "`{$column}` = %s";
                $params[] = substr(trim($data[$key]), 0, 50);
            }
        }

        $links = is_array($data['links'] ?? null) ? $data['links'] : [];
        foreach (['archive', 'view'] as $key) {
            $link = is_string($links[$key] ?? null) ? trim($links[$key]) : '';
            if ($link !== '' && strlen($link) <= 600 && preg_match('~^https://[^\s"<>]+$~D', $link)) {
                $sets[] = '`public_url` = %s';
                $params[] = $link;
                break;
            }
        }
        if (in_array($status, ['Cancelled', 'Rejected', 'Failed'], true)) {
            $sets[] = '`public_url` = NULL';
        }

        if (is_string($data['accessCode'] ?? null)) {
            $cleanCode = strtoupper(preg_replace('/[^A-Z0-9-]/i', '', trim($data['accessCode'])) ?? '');
            if ($cleanCode !== '' && strlen($cleanCode) <= 16) {
                $sets[] = '`access_code` = %s';
                $params[] = $cleanCode;
            }
        }

        if (is_string($data['note'] ?? null) && trim($data['note']) !== '' && in_array($status, self::STATUSES['İnceleme'], true)) {
            $sets[] = '`detail` = %s';
            $params[] = InvoicePayload::text($data['note'], 250);
        }

        $targetId = $orderId > 0 ? $orderId : (int) $row['order_id'];
        $where = ['`order_id` = %d'];
        $whereParams = [$targetId];
        if ($draftId !== null) {
            $where[] = '(`draft_id` IS NULL OR `draft_id` = %s)';
            $whereParams[] = $draftId;
        }
        if ($sequence !== null) {
            $sets[] = '`last_event_sequence` = %d';
            $params[] = $sequence;
            $where[] = '(`last_event_sequence` IS NULL OR `last_event_sequence` < %d)';
            $whereParams[] = $sequence;
        } else {
            $where[] = '`last_event_sequence` IS NULL';
        }

        $sql = "UPDATE `{$inv}` SET " . implode(', ', $sets) . ' WHERE ' . implode(' AND ', $where);
        $updated = $wpdb->query($wpdb->prepare($sql, array_merge($params, $whereParams)));
        return (int) $updated > 0 ? 'updated' : 'unchanged';
    }

    private static function locked(callable $work, bool $wait = false): void
    {
        global $wpdb;
        $dbName = (string) ($wpdb->get_var('SELECT DATABASE()') ?: 'wordpress');
        $lock = 'gibframework-woo:' . substr(hash('sha256', $dbName . ':' . $wpdb->prefix), 0, 32);
        $locked = (int) $wpdb->get_var($wpdb->prepare('SELECT GET_LOCK(%s, %d)', $lock, $wait ? 10 : 0)) === 1;
        if (!$locked) {
            if ($wait) {
                throw new \RuntimeException('Eklenti kuyruğu şu anda çalışıyor. Birkaç saniye sonra tekrar deneyin.');
            }
            return;
        }

        try {
            $work();
        } finally {
            $wpdb->get_var($wpdb->prepare('SELECT RELEASE_LOCK(%s)', $lock));
        }
    }

    private static function backfill(array $settings): void
    {
        $start = trim((string) ($settings['startDate'] ?? ''));
        if (!preg_match('/^\d{4}-\d{2}-\d{2}$/D', $start) || !checkdate((int) substr($start, 5, 2), (int) substr($start, 8, 2), (int) substr($start, 0, 4))) {
            return;
        }
        if (!function_exists('wc_get_orders')) {
            return;
        }
        global $wpdb;
        $inv = self::tableInvoices();
        $existingIds = $wpdb->get_col("SELECT `order_id` FROM `{$inv}`");
        $existingMap = is_array($existingIds) ? array_flip(array_map('intval', $existingIds)) : [];

        $page = 1;
        $previous = null;
        $queued = 0;
        do {
            $orders = wc_get_orders([
                'status'       => ['wc-processing', 'wc-completed'],
                'date_created' => '>=' . $start . ' 00:00:00',
                'limit'        => 250,
                'page'         => $page,
                'orderby'      => 'ID',
                'order'        => 'ASC',
                'return'       => 'ids',
            ]);
            if (!is_array($orders) || $orders === [] || $orders === $previous) {
                return;
            }
            $now = time();
            foreach ($orders as $rawId) {
                $id = (int) $rawId;
                if ($id <= 0 || isset($existingMap[$id])) {
                    continue;
                }
                $wcOrder = wc_get_order($id);
                if (!($wcOrder instanceof \WC_Order) || !InvoicePayload::isEligible($wcOrder)) {
                    continue;
                }
                $wpdb->query($wpdb->prepare(
                    "INSERT IGNORE INTO `{$inv}` (`order_id`, `next_at`) VALUES (%d, %d)",
                    $id,
                    $now
                ));
                if (++$queued >= 250) return;
            }
            $previous = $orders;
            ++$page;
        } while (count($orders) === 250);
    }

    private static function process(array $settings): void
    {
        global $wpdb;
        $inv = self::tableInvoices();
        $st = self::tableState();
        $state = $wpdb->get_row("SELECT * FROM `{$st}` WHERE `id` = 1", ARRAY_A) ?: [];
        if (((int) ($state['next_at'] ?? 0)) > time()) {
            return;
        }
        $rows = $wpdb->get_results(
            $wpdb->prepare(
                "SELECT * FROM `{$inv}` WHERE `draft_id` IS NULL AND `next_at` <= %d ORDER BY `next_at`, `order_id` LIMIT 25",
                time()
            ),
            ARRAY_A
        );
        if (!is_array($rows) || $rows === []) {
            return;
        }

        $orderId = null;
        try {
            $client = self::client($settings, $orderId);
        } catch (DeliveryException $error) {
            self::pause($error);
            return;
        }

        $deadline = hrtime(true) + 50_000_000_000;
        foreach ($rows as $row) {
            if (hrtime(true) >= $deadline) {
                break;
            }
            $orderId = (int) $row['order_id'];
            if (!self::deliver($client, $row, $settings)) {
                break;
            }
        }
    }

    private static function client(array $settings, ?int &$orderId): WebhookClient
    {
        return new WebhookClient(
            (string) ($settings['webhookUrl'] ?? ''),
            (string) ($settings['signingSecret'] ?? ''),
            static function ($method, $path, $status, $duration, $reason) use (&$orderId): void {
                self::recordRequest($method, $path, $status, $duration, $reason, $orderId);
            }
        );
    }

    private static function pause(DeliveryException $error): void
    {
        global $wpdb;
        $st = self::tableState();
        $wpdb->query($wpdb->prepare(
            "UPDATE `{$st}` SET `next_at` = %d, `reason` = %s WHERE `id` = 1",
            time() + max(60, $error->retryAfter),
            $error->reason
        ));
    }

    /** @return bool false ise kuyruk durdu */
    private static function deliver(WebhookClient $client, array $row, array $settings): bool
    {
        global $wpdb;
        $inv = self::tableInvoices();
        $st = self::tableState();
        $id = (int) $row['order_id'];

        try {
            if (!function_exists('wc_get_order')) {
                throw new DeliveryException('WOO_ORDER_MISSING');
            }
            $order = wc_get_order($id);
            if (!($order instanceof \WC_Order)) {
                throw new DeliveryException('WOO_ORDER_MISSING');
            }
            if (!InvoicePayload::isEligible($order)) {
                $wpdb->delete($inv, ['order_id' => $id], ['%d']);
                return true;
            }
            [$paymentAllowed, $skipReason] = Config::isPaymentAllowed(
                (string) $order->get_payment_method(),
                (string) $order->get_payment_method_title(),
                $settings
            );
            if (!$paymentAllowed) {
                self::recordRequest('SKIP', '/filter (' . ($skipReason ?? 'PAYMENT') . ')', 200, 0, null, $id);
                $wpdb->delete($inv, ['order_id' => $id], ['%d']);
                return true;
            }

            $currency = strtoupper(trim((string) $order->get_currency()));
            $currency = $currency === 'TL' ? 'TRY' : $currency;
            $payload = InvoicePayload::create(
                $order,
                $currency,
                self::exchangeRate((string) ($settings['tryRates'] ?? ''), $currency),
                $settings
            );

            $response = $client->send($payload);
            $now = time();

            $wpdb->query($wpdb->prepare(
                "UPDATE `{$inv}` SET `draft_id` = %s, `submitted_at` = %d, `checked_at` = %d, `reason` = NULL WHERE `order_id` = %d",
                strtolower($response['invoiceId']),
                $now,
                $now,
                $id
            ));

            $docStatus = is_string($response['status'] ?? null) ? substr($response['status'], 0, 32) : 'Draft';
            $draftNum = is_string($response['draftNumber'] ?? null) ? substr($response['draftNumber'], 0, 50) : null;
            $warning = is_string($response['warning'] ?? null) && $response['warning'] !== '' ? InvoicePayload::text($response['warning'], 250) : null;

            $wpdb->query($wpdb->prepare(
                "UPDATE `{$inv}` SET `document_status` = %s, `draft_number` = NULLIF(%s, ''), `detail` = NULLIF(%s, '')
                 WHERE `order_id` = %d AND `last_event_sequence` IS NULL",
                $docStatus,
                $draftNum ?? '',
                $warning ?? '',
                $id
            ));

            $wpdb->query($wpdb->prepare(
                "UPDATE `{$st}` SET `last_success_at` = %d, `reason` = NULL, `next_at` = 0 WHERE `id` = 1",
                $now
            ));
            return true;
        } catch (DeliveryException $error) {
            if ($error->pauseQueue) {
                self::pause($error);
                return false;
            }
            $attempt = min(10, (int) $row['attempts'] + 1);
            $wpdb->query($wpdb->prepare(
                "UPDATE `{$inv}` SET `attempts` = %d, `next_at` = %d, `reason` = %s, `detail` = NULLIF(%s, '') WHERE `order_id` = %d",
                $attempt,
                time() + max(min(21600, 300 * (2 ** ($attempt - 1))), $error->retryAfter),
                $error->reason,
                $error->detail === null ? '' : InvoicePayload::text($error->detail, 250),
                $id
            ));
            return true;
        } catch (\JsonException $e) {
            $attempt = min(10, (int) $row['attempts'] + 1);
            $wpdb->update(
                $inv,
                ['attempts' => $attempt, 'next_at' => time() + 3600, 'reason' => 'PAYLOAD_JSON'],
                ['order_id' => $id]
            );
            return true;
        } catch (\Throwable $e) {
            $attempt = min(10, (int) $row['attempts'] + 1);
            $wpdb->update(
                $inv,
                ['attempts' => $attempt, 'next_at' => time() + 600, 'reason' => 'WOO_ORDER_MISSING'],
                ['order_id' => $id]
            );
            return true;
        }
    }

    private static function exchangeRate(string $setting, string $currency): ?float
    {
        if ($currency === 'TRY') {
            return 1.0;
        }
        $pairs = preg_replace('/\s*[:=]\s*/', '=', trim($setting));
        foreach (preg_split('/(?:[\s;]+|,(?=[a-z]{3}=))/i', $pairs ?? '') ?: [] as $pair) {
            if (preg_match('/^([A-Z]{3})=([0-9]+(?:[.,][0-9]+)?)$/i', $pair, $match)
                && strtoupper($match[1]) === $currency) {
                $rate = (float) str_replace(',', '.', $match[2]);
                return is_finite($rate) && $rate > 0 ? $rate : null;
            }
        }
        return null;
    }
}
