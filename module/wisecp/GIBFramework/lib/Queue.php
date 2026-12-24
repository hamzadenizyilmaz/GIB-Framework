<?php

namespace GibFramework\Wisecp;

defined('CORE_FOLDER') || defined('COREMIO') || defined('ROOTDIR') || exit;

/**
 * WISECP faturalarını veritabanında kuyruklar, kilitler, GMB/GİB paneline aktarır ve
 * panelden dönen olayları (durum, belge no, Resmi Fatura linki, 8 haneli erişim kodu) işler.
 */
final class Queue
{
    public const INVOICES = 'mod_gibframework_wisecp_queue';
    public const STATE = 'mod_gibframework_wisecp_state';
    public const REQUESTS = 'mod_gibframework_wisecp_requests';
    public const STATUSES = [
        'Taslak'          => ['Draft', 'Validating', 'Validated', 'AwaitingApproval'],
        'İmza bekleyen'   => ['Approved', 'Signing'],
        'İmzalı / iletimde' => ['Signed', 'Queued', 'Transmitting'],
        'Kesinleşen'      => ['Sent', 'Acknowledged', 'Delivered', 'Accepted'],
        'İnceleme'        => ['InDoubt', 'Rejected', 'Cancelled', 'Objected', 'Failed'],
    ];

    /** @var array<string, bool> */
    private static array $schemaCache = [];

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
        try {
            $stmt = Config::pdo()->prepare('SELECT 1 FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = ? LIMIT 1');
            $stmt->execute([$table]);
            return $stmt->fetchColumn() !== false;
        } catch (\Throwable $e) {
            return false;
        }
    }

    private static function checkColumn(string $table, string $column): bool
    {
        try {
            $stmt = Config::pdo()->prepare('SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = ? AND column_name = ? LIMIT 1');
            $stmt->execute([$table, $column]);
            return $stmt->fetchColumn() !== false;
        } catch (\Throwable $e) {
            return false;
        }
    }

    public static function install(): void
    {
        Config::ensureTable();
        $pdo = Config::pdo();

        $pdo->exec('CREATE TABLE IF NOT EXISTS `' . self::INVOICES . '` (
            `invoice_id` bigint unsigned NOT NULL PRIMARY KEY,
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
            KEY `idx_draft_next` (`draft_id`, `next_at`, `invoice_id`),
            KEY `idx_doc_status` (`document_status`, `invoice_id`),
            KEY `idx_check_due` (`check_due_at`, `invoice_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci');

        $pdo->exec('CREATE TABLE IF NOT EXISTS `' . self::STATE . '` (
            `id` int unsigned NOT NULL PRIMARY KEY,
            `source_id` varchar(32) NOT NULL,
            `target_id` varchar(36) NULL,
            `next_at` bigint unsigned NOT NULL DEFAULT 0,
            `reason` varchar(64) NULL,
            `last_cron_at` bigint unsigned NULL,
            `last_success_at` bigint unsigned NULL,
            `last_callback_at` bigint unsigned NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci');

        $pdo->exec('CREATE TABLE IF NOT EXISTS `' . self::REQUESTS . '` (
            `id` bigint unsigned NOT NULL AUTO_INCREMENT PRIMARY KEY,
            `requested_at` bigint unsigned NOT NULL,
            `method` varchar(8) NOT NULL,
            `endpoint` varchar(100) NOT NULL,
            `http_status` int unsigned NOT NULL DEFAULT 0,
            `duration_ms` int unsigned NOT NULL DEFAULT 0,
            `reason` varchar(64) NULL,
            `invoice_id` bigint unsigned NULL,
            KEY `idx_req_at` (`requested_at`),
            KEY `idx_req_inv` (`invoice_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci');

        $stmt = $pdo->prepare('INSERT IGNORE INTO `' . self::STATE . '` (`id`, `source_id`) VALUES (1, ?)');
        $stmt->execute([bin2hex(random_bytes(16))]);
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
        if (!self::hasTable(self::INVOICES) || !self::hasTable(self::STATE) || !self::hasTable(self::REQUESTS)) {
            self::install();
            return;
        }
        $pdo = Config::pdo();
        if (!self::hasColumn(self::INVOICES, 'access_code')) {
            $pdo->exec('ALTER TABLE `' . self::INVOICES . '` ADD COLUMN `access_code` varchar(16) NULL AFTER `public_url`');
        }
        if (!self::hasColumn(self::INVOICES, 'last_event_sequence')) {
            $pdo->exec('ALTER TABLE `' . self::INVOICES . '` ADD COLUMN `last_event_sequence` bigint unsigned NULL AFTER `access_code`');
        }
        if (!self::hasColumn(self::STATE, 'last_callback_at')) {
            $pdo->exec('ALTER TABLE `' . self::STATE . '` ADD COLUMN `last_callback_at` bigint unsigned NULL AFTER `last_success_at`');
        }
    }

    public static function enqueue(int $invoiceId): void
    {
        if ($invoiceId <= 0) {
            return;
        }
        if (!self::hasTable(self::INVOICES)) {
            self::install();
        }
        $stmt = Config::pdo()->prepare('INSERT IGNORE INTO `' . self::INVOICES . '` (`invoice_id`, `next_at`) VALUES (?, ?)');
        $stmt->execute([$invoiceId, time()]);
    }

    public static function retry(int $invoiceId): bool
    {
        $stmt = Config::pdo()->prepare('UPDATE `' . self::INVOICES . '` SET `next_at` = ?, `reason` = NULL, `detail` = NULL WHERE `invoice_id` = ? AND `draft_id` IS NULL');
        $stmt->execute([time(), $invoiceId]);
        return $stmt->rowCount() > 0;
    }

    public static function resend(int $invoiceId): bool
    {
        $stmt = Config::pdo()->prepare('UPDATE `' . self::INVOICES . '`
            SET `draft_id` = NULL, `attempts` = 0, `next_at` = ?, `reason` = NULL, `detail` = NULL,
                `document_status` = NULL, `document_number` = NULL, `draft_number` = NULL,
                `check_reason` = NULL, `public_url` = NULL, `access_code` = NULL, `last_event_sequence` = NULL
            WHERE `invoice_id` = ?');
        $stmt->execute([time(), $invoiceId]);
        return $stmt->rowCount() > 0;
    }

    public static function resumeQueue(): void
    {
        Config::pdo()->exec('UPDATE `' . self::STATE . '` SET `reason` = NULL, `next_at` = 0 WHERE `id` = 1');
    }

    public static function run(array $settings, bool $force = false): void
    {
        self::locked(static function () use ($settings, $force): void {
            if (!self::hasColumn(self::INVOICES, 'access_code')) {
                self::migrate();
                self::$schemaCache = [];
            }
            $pdo = Config::pdo();
            if ($force) {
                $pdo->exec('UPDATE `' . self::STATE . '` SET `next_at` = 0 WHERE `id` = 1');
            }
            self::backfill($settings);
            self::process($settings);

            // Son 1000 istek kaydını tut
            $cutStmt = $pdo->query('SELECT `id` FROM `' . self::REQUESTS . '` ORDER BY `id` DESC LIMIT 1 OFFSET 999');
            $cutoff = $cutStmt ? $cutStmt->fetchColumn() : false;
            if ($cutoff !== false) {
                $del = $pdo->prepare('DELETE FROM `' . self::REQUESTS . '` WHERE `id` < ?');
                $del->execute([(int) $cutoff]);
            }

            $upd = $pdo->prepare('UPDATE `' . self::STATE . '` SET `last_cron_at` = ? WHERE `id` = 1');
            $upd->execute([time()]);
        });
    }

    public static function sendOne(int $invoiceId, array $settings): void
    {
        self::locked(static function () use ($invoiceId, $settings): void {
            if (!self::hasColumn(self::INVOICES, 'access_code')) {
                self::migrate();
                self::$schemaCache = [];
            }
            $pdo = Config::pdo();
            $stStmt = $pdo->query('SELECT * FROM `' . self::STATE . '` WHERE `id` = 1');
            $state = $stStmt ? ($stStmt->fetch(\PDO::FETCH_ASSOC) ?: []) : [];
            $rowStmt = $pdo->prepare('SELECT * FROM `' . self::INVOICES . '` WHERE `invoice_id` = ?');
            $rowStmt->execute([$invoiceId]);
            $row = $rowStmt->fetch(\PDO::FETCH_ASSOC);
            if (!$row || $row['draft_id'] !== null || ((int) ($state['next_at'] ?? 0)) > time()) {
                return;
            }
            $trackedId = $invoiceId;
            try {
                $client = self::client($settings, $trackedId);
            } catch (DeliveryException $error) {
                self::pause($error);
                return;
            }
            self::deliver($client, $row, $settings);
        });
    }

    public static function recordRequest(string $method, string $endpoint, int $status, int $duration, ?string $reason, ?int $invoiceId = null): void
    {
        if (!self::hasTable(self::REQUESTS)) {
            return;
        }
        $stmt = Config::pdo()->prepare('INSERT INTO `' . self::REQUESTS . '`
            (`requested_at`, `method`, `endpoint`, `http_status`, `duration_ms`, `reason`, `invoice_id`)
            VALUES (?, ?, ?, ?, ?, ?, ?)');
        $stmt->execute([
            time(),
            substr($method, 0, 8),
            substr($endpoint, 0, 100),
            max(0, $status),
            max(0, $duration),
            $reason === null ? null : substr($reason, 0, 64),
            $invoiceId,
        ]);
    }

    public static function applyEvent(string $event, array $data, ?int $sequence): string
    {
        if (!self::hasColumn(self::STATE, 'last_callback_at')) {
            self::migrate();
            self::$schemaCache = [];
        }
        $now = time();
        $pdo = Config::pdo();
        $cb = $pdo->prepare('UPDATE `' . self::STATE . '` SET `last_callback_at` = ? WHERE `id` = 1');
        $cb->execute([$now]);

        if ($event === 'ping') {
            return 'pong';
        }

        $draftId = is_string($data['invoiceId'] ?? null) && WebhookClient::isUuid($data['invoiceId'])
            ? strtolower($data['invoiceId']) : null;
        $invoiceId = preg_match('/^wisecp-([1-9][0-9]{0,18})$/D', (string) ($data['externalOrderId'] ?? ''), $match)
            ? (int) $match[1] : 0;

        $row = false;
        if ($invoiceId > 0) {
            $s = $pdo->prepare('SELECT * FROM `' . self::INVOICES . '` WHERE `invoice_id` = ?');
            $s->execute([$invoiceId]);
            $row = $s->fetch(\PDO::FETCH_ASSOC);
        } elseif ($draftId !== null) {
            $s = $pdo->prepare('SELECT * FROM `' . self::INVOICES . '` WHERE `draft_id` = ?');
            $s->execute([$draftId]);
            $row = $s->fetch(\PDO::FETCH_ASSOC);
        }
        if ($row !== false && $draftId !== null && !empty($row['draft_id']) && strtolower((string) $row['draft_id']) !== $draftId) {
            return 'unmatched';
        }
        if ($row === false) {
            if ($invoiceId <= 0) {
                return 'unmatched';
            }
            $chk = $pdo->prepare('SELECT 1 FROM `invoices` WHERE `id` = ? LIMIT 1');
            $chk->execute([$invoiceId]);
            if ($chk->fetchColumn() === false) {
                return 'unmatched';
            }
            $ins = $pdo->prepare('INSERT IGNORE INTO `' . self::INVOICES . '` (`invoice_id`, `next_at`, `submitted_at`) VALUES (?, ?, ?)');
            $ins->execute([$invoiceId, $now, $now]);
            $row = ['invoice_id' => $invoiceId, 'draft_id' => null];
        }

        $status = is_string($data['status'] ?? null) && preg_match('/^[A-Za-z]{3,30}$/', $data['status'])
            ? $data['status'] : null;

        $sets = ['`checked_at` = ?', '`check_reason` = NULL'];
        $params = [$now];

        if ($draftId !== null && $row['draft_id'] === null) {
            $sets[] = '`draft_id` = ?';
            $params[] = $draftId;
        }
        if ($status !== null) {
            $sets[] = '`document_status` = ?';
            $params[] = $status;
        }
        foreach (['documentNumber' => 'document_number', 'draftNumber' => 'draft_number'] as $key => $column) {
            if (is_string($data[$key] ?? null) && trim($data[$key]) !== '') {
                $sets[] = '`' . $column . '` = ?';
                $params[] = substr(trim($data[$key]), 0, 50);
            }
        }

        // Resmi fatura görüntüleme bağlantısı
        $links = is_array($data['links'] ?? null) ? $data['links'] : [];
        foreach (['archive', 'view'] as $key) {
            $link = is_string($links[$key] ?? null) ? trim($links[$key]) : '';
            if ($link !== '' && strlen($link) <= 600 && preg_match('~^https://[^\s"<>]+$~D', $link)) {
                $sets[] = '`public_url` = ?';
                $params[] = $link;
                break;
            }
        }
        if (in_array($status, ['Cancelled', 'Rejected', 'Failed'], true)) {
            $sets[] = '`public_url` = NULL';
        }

        // Müşteriye özel 8 haneli erişim kodu (ör. A8R6-H9B0)
        if (is_string($data['accessCode'] ?? null)) {
            $cleanCode = strtoupper(preg_replace('/[^A-Z0-9-]/i', '', trim($data['accessCode'])) ?? '');
            if ($cleanCode !== '' && strlen($cleanCode) <= 16) {
                $sets[] = '`access_code` = ?';
                $params[] = $cleanCode;
            }
        }

        if (is_string($data['note'] ?? null) && trim($data['note']) !== '' && in_array($status, self::STATUSES['İnceleme'], true)) {
            $sets[] = '`detail` = ?';
            $params[] = InvoicePayload::text($data['note'], 250);
        }

        $targetId = $invoiceId > 0 ? $invoiceId : (int) $row['invoice_id'];
        $where = ['`invoice_id` = ?'];
        $whereParams = [$targetId];
        if ($draftId !== null) {
            $where[] = '(`draft_id` IS NULL OR `draft_id` = ?)';
            $whereParams[] = $draftId;
        }
        if ($sequence !== null) {
            $sets[] = '`last_event_sequence` = ?';
            $params[] = $sequence;
            $where[] = '(`last_event_sequence` IS NULL OR `last_event_sequence` < ?)';
            $whereParams[] = $sequence;
        } else {
            $where[] = '`last_event_sequence` IS NULL';
        }

        $sql = 'UPDATE `' . self::INVOICES . '` SET ' . implode(', ', $sets) . ' WHERE ' . implode(' AND ', $where);
        $upd = $pdo->prepare($sql);
        $upd->execute(array_merge($params, $whereParams));
        return $upd->rowCount() > 0 ? 'updated' : 'unchanged';
    }

    private static function locked(callable $work, bool $wait = false): void
    {
        $pdo = Config::pdo();
        $dbName = (string) ($pdo->query('SELECT DATABASE()')->fetchColumn() ?: 'wisecp');
        $lock = 'gibframework-wisecp:' . substr(hash('sha256', $dbName), 0, 34);
        $acquire = $pdo->prepare('SELECT GET_LOCK(?, ?)');
        $acquire->execute([$lock, $wait ? 10 : 0]);
        $locked = (int) $acquire->fetchColumn() === 1;
        $acquire->closeCursor();
        if (!$locked) {
            if ($wait) {
                throw new \RuntimeException('Modül kuyruğu şu anda çalışıyor. Birkaç saniye sonra tekrar deneyin.');
            }
            return;
        }

        try {
            $work();
        } finally {
            $release = $pdo->prepare('SELECT RELEASE_LOCK(?)');
            $release->execute([$lock]);
            $release->closeCursor();
        }
    }

    private static function backfill(array $settings): void
    {
        $start = trim((string) ($settings['startDate'] ?? ''));
        if (!preg_match('/^\d{4}-\d{2}-\d{2}$/D', $start) || !checkdate((int) substr($start, 5, 2), (int) substr($start, 8, 2), (int) substr($start, 0, 4))) {
            return;
        }
        $pdo = Config::pdo();
        $sql = 'SELECT i.`id` FROM `invoices` i
                LEFT JOIN `' . self::INVOICES . '` q ON q.`invoice_id` = i.`id`
                WHERE i.`status` = ? AND i.`total` > 0 AND i.`datepaid` >= ? AND q.`invoice_id` IS NULL
                ORDER BY i.`id` ASC LIMIT 250';
        $stmt = $pdo->prepare($sql);
        $stmt->execute(['paid', $start . ' 00:00:00']);
        $ids = $stmt->fetchAll(\PDO::FETCH_COLUMN);
        if ($ids !== []) {
            $now = time();
            $ins = $pdo->prepare('INSERT IGNORE INTO `' . self::INVOICES . '` (`invoice_id`, `next_at`) VALUES (?, ?)');
            foreach ($ids as $id) {
                $ins->execute([(int) $id, $now]);
            }
        }
    }

    private static function process(array $settings): void
    {
        $pdo = Config::pdo();
        $stStmt = $pdo->query('SELECT * FROM `' . self::STATE . '` WHERE `id` = 1');
        $state = $stStmt ? ($stStmt->fetch(\PDO::FETCH_ASSOC) ?: []) : [];
        if (((int) ($state['next_at'] ?? 0)) > time()) {
            return;
        }
        $stmt = $pdo->prepare('SELECT * FROM `' . self::INVOICES . '` WHERE `draft_id` IS NULL AND `next_at` <= ? ORDER BY `next_at`, `invoice_id` LIMIT 25');
        $stmt->execute([time()]);
        $rows = $stmt->fetchAll(\PDO::FETCH_ASSOC);
        if ($rows === []) {
            return;
        }

        $invoiceId = null;
        try {
            $client = self::client($settings, $invoiceId);
        } catch (DeliveryException $error) {
            self::pause($error);
            return;
        }

        $deadline = hrtime(true) + 50_000_000_000;
        foreach ($rows as $row) {
            if (hrtime(true) >= $deadline) {
                break;
            }
            $invoiceId = (int) $row['invoice_id'];
            if (!self::deliver($client, $row, $settings)) {
                break;
            }
        }
    }

    private static function client(array $settings, ?int &$invoiceId): WebhookClient
    {
        return new WebhookClient((string) ($settings['webhookUrl'] ?? ''), (string) ($settings['signingSecret'] ?? ''),
            static function ($method, $path, $status, $duration, $reason) use (&$invoiceId): void {
                self::recordRequest($method, $path, $status, $duration, $reason, $invoiceId);
            });
    }

    private static function pause(DeliveryException $error): void
    {
        $stmt = Config::pdo()->prepare('UPDATE `' . self::STATE . '` SET `next_at` = ?, `reason` = ? WHERE `id` = 1');
        $stmt->execute([time() + max(60, $error->retryAfter), $error->reason]);
    }

    /** @return bool false ise kuyruk durdu */
    private static function deliver(WebhookClient $client, array $row, array $settings): bool
    {
        $id = (int) $row['invoice_id'];
        $pdo = Config::pdo();
        try {
            $invoice = self::loadWisecpInvoice($pdo, $id);
            if (!is_array($invoice) || (int) ($invoice['id'] ?? 0) !== $id) {
                throw new DeliveryException('WISECP_INVOICE_RESPONSE');
            }
            if (!InvoicePayload::isEligible($invoice)) {
                $del = $pdo->prepare('DELETE FROM `' . self::INVOICES . '` WHERE `invoice_id` = ?');
                $del->execute([$id]);
                return true;
            }
            [$paymentAllowed, $skipReason] = Config::isPaymentAllowed((string) ($invoice['pmethod'] ?? ''), $settings);
            if (!$paymentAllowed) {
                self::recordRequest('SKIP', '/filter (' . ($skipReason ?? 'PAYMENT') . ')', 200, 0, null, $id);
                $del = $pdo->prepare('DELETE FROM `' . self::INVOICES . '` WHERE `invoice_id` = ?');
                $del->execute([$id]);
                return true;
            }

            $currency = self::loadCurrencyCode($pdo, $invoice);
            $payload = InvoicePayload::create(
                $invoice,
                $currency,
                self::exchangeRate((string) ($settings['tryRates'] ?? ''), $currency),
                $settings
            );

            $response = $client->send($payload);
            $now = time();

            $upd1 = $pdo->prepare('UPDATE `' . self::INVOICES . '` SET `draft_id` = ?, `submitted_at` = ?, `checked_at` = ?, `reason` = NULL WHERE `invoice_id` = ?');
            $upd1->execute([strtolower($response['invoiceId']), $now, $now, $id]);

            $upd2 = $pdo->prepare('UPDATE `' . self::INVOICES . '` SET `document_status` = ?, `draft_number` = ?, `detail` = ? WHERE `invoice_id` = ? AND `last_event_sequence` IS NULL');
            $upd2->execute([
                is_string($response['status'] ?? null) ? substr($response['status'], 0, 32) : 'Draft',
                is_string($response['draftNumber'] ?? null) ? substr($response['draftNumber'], 0, 50) : null,
                is_string($response['warning'] ?? null) && $response['warning'] !== '' ? InvoicePayload::text($response['warning'], 250) : null,
                $id,
            ]);

            $st = $pdo->prepare('UPDATE `' . self::STATE . '` SET `last_success_at` = ?, `reason` = NULL, `next_at` = 0 WHERE `id` = 1');
            $st->execute([$now]);
            return true;
        } catch (DeliveryException $error) {
            if ($error->pauseQueue) {
                self::pause($error);
                return false;
            }
            $attempt = min(10, (int) $row['attempts'] + 1);
            $upd = $pdo->prepare('UPDATE `' . self::INVOICES . '` SET `attempts` = ?, `next_at` = ?, `reason` = ?, `detail` = ? WHERE `invoice_id` = ?');
            $upd->execute([
                $attempt,
                time() + max(min(21600, 300 * (2 ** ($attempt - 1))), $error->retryAfter),
                $error->reason,
                $error->detail === null ? null : InvoicePayload::text($error->detail, 250),
                $id,
            ]);
            return true;
        } catch (\JsonException $e) {
            $attempt = min(10, (int) $row['attempts'] + 1);
            $upd = $pdo->prepare('UPDATE `' . self::INVOICES . '` SET `attempts` = ?, `next_at` = ?, `reason` = ? WHERE `invoice_id` = ?');
            $upd->execute([$attempt, time() + 3600, 'PAYLOAD_JSON', $id]);
            return true;
        } catch (\Throwable $e) {
            $attempt = min(10, (int) $row['attempts'] + 1);
            $upd = $pdo->prepare('UPDATE `' . self::INVOICES . '` SET `attempts` = ?, `next_at` = ?, `reason` = ? WHERE `invoice_id` = ?');
            $upd->execute([$attempt, time() + 600, 'WISECP_INVOICE_RESPONSE', $id]);
            return true;
        }
    }

    private static function loadWisecpInvoice($pdo, int $id): ?array
    {
        $invoice = null;
        if (class_exists('\WISECP\Api\Kernel') && method_exists('\WISECP\Api\Kernel', 'internal')) {
            try {
                $result = \WISECP\Api\Kernel::internal('Invoices/GetInvoice', ['id' => $id]);
                if (is_array($result['data'] ?? null) && (int) ($result['data']['id'] ?? 0) === $id) {
                    $invoice = $result['data'];
                }
            } catch (\Throwable $e) {
            }
        }

        if ($invoice === null) {
            // Doğrudan PDO yedek okuma (API Kernel olmayan veya kapalı WISECP sürümleri için)
            $stmt = $pdo->prepare('SELECT * FROM `invoices` WHERE `id` = ? LIMIT 1');
            $stmt->execute([$id]);
            $row = $stmt->fetch(\PDO::FETCH_ASSOC);
            if (!is_array($row)) {
                return null;
            }
            $invoice = $row;
            $itemsStmt = $pdo->prepare('SELECT * FROM `invoices_items` WHERE `invoice_id` = ? ORDER BY `id` ASC');
            $itemsStmt->execute([$id]);
            $rawItems = $itemsStmt->fetchAll(\PDO::FETCH_ASSOC) ?: [];
            foreach ($rawItems as &$item) {
                if (empty($item['description']) && !empty($item['title'])) {
                    $item['description'] = $item['title'];
                }
                if (!isset($item['amount']) && isset($item['price'])) {
                    $item['amount'] = $item['price'];
                }
                if (!isset($item['total_amount']) && isset($item['total'])) {
                    $item['total_amount'] = $item['total'];
                }
            }
            unset($item);
            $invoice['items'] = $rawItems;

            if (empty($invoice['taxation_type']) && !empty($invoice['taxation'])) {
                $invoice['taxation_type'] = $invoice['taxation'];
            }
            if (empty($invoice['currency_id']) && !empty($invoice['currency'])) {
                $invoice['currency_id'] = $invoice['currency'];
            }
        }

        // Seçilen özel alanların (users_informations / custom_fields) her senaryoda okunabilmesi için user_data zenginleştirilir
        $user = $invoice['user_data'] ?? [];
        if (is_string($user)) {
            $user = json_decode($user, true) ?: [];
        }
        if (!is_array($user)) {
            $user = [];
        }
        $userId = (int) ($invoice['user_id'] ?? ($user['id'] ?? 0));
        if ($userId > 0) {
            try {
                if (self::hasTable('users')) {
                    $uStmt = $pdo->prepare('SELECT * FROM `users` WHERE `id` = ? LIMIT 1');
                    $uStmt->execute([$userId]);
                    $uRow = $uStmt->fetch(\PDO::FETCH_ASSOC);
                    if (is_array($uRow)) {
                        foreach ($uRow as $uk => $uv) {
                            if (!isset($user[$uk]) || $user[$uk] === '' || $user[$uk] === null) {
                                $user[$uk] = $uv;
                            }
                        }
                    }
                }
                if (self::hasTable('users_informations')) {
                    $iStmt = $pdo->prepare('SELECT `name`, `content` FROM `users_informations` WHERE `owner_id` = ?');
                    $iStmt->execute([$userId]);
                    while ($meta = $iStmt->fetch(\PDO::FETCH_ASSOC)) {
                        $k = (string) ($meta['name'] ?? '');
                        if ($k !== '' && (!isset($user[$k]) || $user[$k] === '' || $user[$k] === null)) {
                            $user[$k] = $meta['content'];
                        }
                    }
                }
            } catch (\Throwable $e) {
            }
        }
        $invoice['user_data'] = $user;
        return $invoice;
    }

    private static function loadCurrencyCode($pdo, array $invoice): string
    {
        $currencyId = $invoice['currency_id'] ?? ($invoice['currency'] ?? 0);
        if (is_string($currencyId) && preg_match('/^[A-Za-z]{2,3}$/', trim($currencyId))) {
            $raw = strtoupper(trim($currencyId));
            return $raw === 'TL' ? 'TRY' : $raw;
        }
        if (class_exists('\WISECP\Api\Kernel') && method_exists('\WISECP\Api\Kernel', 'internal')) {
            try {
                $currencies = \WISECP\Api\Kernel::internal('Reference/GetCurrencies');
                $codes = array_column($currencies['data'] ?? [], 'code', 'id');
                $code = strtoupper(trim((string) ($codes[$currencyId] ?? '')));
                if ($code !== '') {
                    return $code === 'TL' ? 'TRY' : $code;
                }
            } catch (\Throwable $e) {
            }
        }
        if ((int) $currencyId > 0) {
            try {
                $stmt = $pdo->prepare('SELECT `code` FROM `currencies` WHERE `id` = ? LIMIT 1');
                $stmt->execute([(int) $currencyId]);
                $code = strtoupper(trim((string) ($stmt->fetchColumn() ?: '')));
                if ($code !== '') {
                    return $code === 'TL' ? 'TRY' : $code;
                }
            } catch (\Throwable $e) {
            }
        }
        return '';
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
