<?php

namespace GibFramework\Wisecp;

defined('CORE_FOLDER') || defined('COREMIO') || defined('ROOTDIR') || exit;

/**
 * WISECP eklenti ayarlarını veritabanında (mod_gibframework_wisecp_config) tutar.
 */
final class Config
{
    public const TABLE = 'mod_gibframework_wisecp_config';

    private const KEYS = [
        'enabled',
        'webhookUrl',
        'signingSecret',
        'tcknField',
        'vknField',
        'taxIdField',
        'taxOfficeField',
        'ignoredPaymentMethods',
        'acceptedPaymentMethods',
        'invoiceScenario',
        'formalizeInvoices',
        'tagRules',
        'sendImmediately',
        'startDate',
        'storeName',
        'storeUrl',
        'tryRates',
    ];

    /** @var array<string, string>|null */
    private static ?array $cache = null;

    /** @var object|null */
    private static $pdoInstance = null;

    public static function ensureTable(): void
    {
        $pdo = self::pdo();
        $pdo->exec('CREATE TABLE IF NOT EXISTS `' . self::TABLE . '` (
            `setting` varchar(64) NOT NULL PRIMARY KEY,
            `value` text NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci');
    }

    /** @return array<string, string> */
    public static function all(bool $fresh = false): array
    {
        if (self::$cache !== null && !$fresh) {
            return self::$cache;
        }

        $defaults = [
            'enabled'                => 'off',
            'webhookUrl'             => '',
            'signingSecret'          => '',
            'tcknField'              => '',
            'vknField'               => '',
            'taxIdField'             => '',
            'taxOfficeField'         => '',
            'ignoredPaymentMethods'  => '',
            'acceptedPaymentMethods' => '',
            'invoiceScenario'        => '',
            'formalizeInvoices'      => 'off',
            'tagRules'               => '[]',
            'sendImmediately'        => 'on',
            'startDate'              => '',
            'storeName'              => '',
            'storeUrl'               => '',
            'tryRates'               => '',
        ];

        $file = dirname(__DIR__) . '/config.php';
        if (is_file($file)) {
            $cfg = require $file;
            if (is_array($cfg['settings'] ?? null)) {
                foreach ($cfg['settings'] as $k => $v) {
                    if (is_string($k) && in_array($k, self::KEYS, true)) {
                        $defaults[$k] = self::normalizeSettingValue($k, $v);
                    }
                }
            }
        }

        if (class_exists('\Modules') && method_exists('\Modules', 'Config')) {
            try {
                $modCfg = \Modules::Config('Addons', 'GIBFramework');
                if (is_array($modCfg['settings'] ?? null)) {
                    foreach ($modCfg['settings'] as $k => $v) {
                        if (is_string($k) && in_array($k, self::KEYS, true) && $v !== '' && $v !== null) {
                            $defaults[$k] = self::normalizeSettingValue($k, $v);
                        }
                    }
                }
            } catch (\Throwable $e) {
            }
        }

        try {
            $pdo = self::pdo();
            $stmt = $pdo->query('SELECT `setting`, `value` FROM `' . self::TABLE . '`');
            if ($stmt !== false) {
                while ($row = $stmt->fetch(\PDO::FETCH_ASSOC)) {
                    $k = (string) ($row['setting'] ?? '');
                    if (in_array($k, self::KEYS, true)) {
                        $defaults[$k] = (string) ($row['value'] ?? '');
                    }
                }
            }
        } catch (\Throwable $e) {
        }

        self::$cache = $defaults;
        return $defaults;
    }

    /** @param array<string, mixed> $input */
    public static function save(array $input, bool $fullForm = false): array
    {
        self::ensureTable();
        $current = self::all(true);
        $next = [];
        foreach (self::KEYS as $key) {
            if ($key === 'enabled' || $key === 'sendImmediately' || $key === 'formalizeInvoices') {
                if (array_key_exists($key, $input)) {
                    $val = $input[$key];
                } else {
                    $val = $fullForm ? 'off' : ($current[$key] ?? 'off');
                }
                $next[$key] = self::normalizeBool($val) ? 'on' : 'off';
                continue;
            }
            if ($key === 'tagRules') {
                $raw = array_key_exists($key, $input) ? $input[$key] : ($current[$key] ?? '[]');
                $next[$key] = self::normalizeTagRulesJson($raw);
                continue;
            }
            if ($key === 'signingSecret') {
                $incoming = trim((string) ($input[$key] ?? ''));
                $isMasked = $incoming === '' || preg_match('/^[•*]+$/u', $incoming) === 1;
                $next[$key] = !$isMasked ? $incoming : (string) ($current[$key] ?? '');
                continue;
            }
            $next[$key] = array_key_exists($key, $input) ? trim((string) $input[$key]) : (string) ($current[$key] ?? '');
        }

        $pdo = self::pdo();
        $stmt = $pdo->prepare('INSERT INTO `' . self::TABLE . '` (`setting`, `value`) VALUES (?, ?) ON DUPLICATE KEY UPDATE `value` = VALUES(`value`)');
        foreach ($next as $k => $v) {
            $stmt->execute([$k, $v]);
        }

        self::$cache = $next;
        return $next;
    }

    /**
     * WISECP veritabanından (yerleşik müşteri alanları, users sütunları, users_custom_fields,
     * users_informations ve son fatura user_data anlık görüntüleri) kullanılabilir alanları çekip
     * selectbox / dropdown seçenek dizisi (key => etiket) döndürür.
     *
     * @return array<string, string>
     */
    public static function clientFieldOptions(string $kind = 'tckn', string $currentValue = ''): array
    {
        if ($kind === 'tax_office') {
            $options = [
                ''                   => 'Otomatik algıla (company_tax_office / tax_office)',
                'company_tax_office' => 'Şirket Vergi Dairesi (company_tax_office)',
                'tax_office'         => 'Vergi Dairesi (tax_office)',
                'taxoffice'          => 'Vergi Dairesi (taxoffice)',
            ];
        } elseif ($kind === 'vkn') {
            $options = [
                ''                   => 'Otomatik algıla (company_tax_number → tax_number)',
                'company_tax_number' => 'Şirket Vergi Numarası (company_tax_number)',
                'tax_number'         => 'Vergi Numarası (tax_number)',
                'vkn'                => 'VKN (vkn)',
                'vergi_no'           => 'Vergi No (vergi_no)',
            ];
        } elseif ($kind === 'tckn') {
            $options = [
                ''                => 'Otomatik algıla (identity → identity_number)',
                'identity'        => 'TC Kimlik No (identity)',
                'identity_number' => 'Kimlik Numarası (identity_number)',
                'tckn'            => 'TCKN (tckn)',
                'tc_no'           => 'TC No (tc_no)',
                'company_tax_number' => 'Şirket Vergi / TCKN No (company_tax_number)',
            ];
        } else {
            $options = [
                ''                   => 'Otomatik algıla (company_tax_number → tax_number → identity)',
                'company_tax_number' => 'Şirket Vergi / TCKN No (company_tax_number)',
                'tax_number'         => 'Vergi Numarası (tax_number)',
                'identity'           => 'TC Kimlik No (identity)',
                'identity_number'    => 'Kimlik Numarası (identity_number)',
            ];
        }

        $skipKeys = [
            'id', 'password', 'pass', 'salt', 'token', 'remember_token', 'secret', 'two_factor',
            'api_key', 'api_secret', 'session_id', 'avatar', 'lang', 'status', 'type', 'kind',
            'creation_time', 'last_login_time', 'ctime', 'mtime', 'ip', 'creation_ip', 'last_login_ip',
            'full_name', 'name', 'surname', 'email', 'gsm', 'phone', 'landline_phone',
            'address', 'city', 'counti', 'district', 'country', 'country_code', 'zipcode', 'postcode',
            'taxation', 'taxation_type', 'currency', 'currency_id', 'balance', 'credit',
        ];

        $addOption = static function (string $key, string $label) use (&$options, $skipKeys): void {
            $key = trim($key);
            if ($key === '' || isset($options[$key]) || in_array(strtolower($key), $skipKeys, true)) {
                return;
            }
            $label = trim(preg_replace('/\s+/u', ' ', $label) ?? '');
            $options[$key] = $label !== '' && $label !== $key ? ($label . ' (' . $key . ')') : $key;
        };

        try {
            $pdo = self::pdo();

            $tblStmt = $pdo->prepare('SELECT `table_name` FROM information_schema.tables WHERE table_schema = DATABASE()');
            $tables = [];
            if ($tblStmt && $tblStmt->execute()) {
                while ($t = $tblStmt->fetchColumn()) {
                    $tables[strtolower((string) $t)] = (string) $t;
                }
            }

            // 1) WISECP özel müşteri alanları (users_custom_fields)
            foreach (['users_custom_fields', 'custom_fields'] as $cfKey) {
                if (!isset($tables[$cfKey])) {
                    continue;
                }
                $tbl = $tables[$cfKey];
                $sql = 'SELECT * FROM `' . $tbl . '` ORDER BY `id` ASC LIMIT 200';
                $cfStmt = $pdo->query($sql);
                if ($cfStmt === false) {
                    continue;
                }
                while ($cf = $cfStmt->fetch(\PDO::FETCH_ASSOC)) {
                    $cfId = (int) ($cf['id'] ?? 0);
                    $slug = trim((string) ($cf['slug'] ?? ($cf['key'] ?? ($cf['name_key'] ?? ''))));
                    $rawTitle = (string) ($cf['title'] ?? ($cf['name'] ?? ($cf['label'] ?? '')));
                    $title = self::decodeFieldLabel($rawTitle);

                    if ($title === '' && $cfId > 0) {
                        foreach ([$cfKey . '_lang', $cfKey . '_languages'] as $langKey) {
                            if (!isset($tables[$langKey])) {
                                continue;
                            }
                            try {
                                $ls = $pdo->prepare('SELECT * FROM `' . $tables[$langKey] . '` WHERE `owner_id` = ? OR `field_id` = ? LIMIT 5');
                                if ($ls && $ls->execute([$cfId, $cfId])) {
                                    while ($lr = $ls->fetch(\PDO::FETCH_ASSOC)) {
                                        $candidate = self::decodeFieldLabel((string) ($lr['name'] ?? ($lr['title'] ?? ($lr['label'] ?? ''))));
                                        if ($candidate !== '') {
                                            $title = $candidate;
                                            if (strtolower((string) ($lr['lang'] ?? '')) === 'tr') {
                                                break;
                                            }
                                        }
                                    }
                                }
                            } catch (\Throwable $e) {
                            }
                        }
                    }

                    if ($slug !== '') {
                        $addOption($slug, $title !== '' ? 'Özel alan: ' . $title : $slug);
                    } elseif ($cfId > 0) {
                        $cfKeyName = 'cf:' . $cfId;
                        $addOption($cfKeyName, $title !== '' ? 'Özel alan: ' . $title : ('Özel Alan #' . $cfId));
                    }
                }
            }

            // 2) WISECP users_informations EAV tablosundaki anahtarlar
            if (isset($tables['users_informations'])) {
                $uiStmt = $pdo->query('SELECT DISTINCT `name` FROM `' . $tables['users_informations'] . '` WHERE `name` IS NOT NULL AND `name` != \'\' ORDER BY `name` ASC LIMIT 150');
                if ($uiStmt !== false) {
                    while ($row = $uiStmt->fetch(\PDO::FETCH_ASSOC)) {
                        $k = (string) ($row['name'] ?? '');
                        if (strpos($k, 'password') !== false || strpos($k, 'token') !== false || strpos($k, 'secret') !== false) {
                            continue;
                        }
                        $addOption($k, 'Müşteri bilgisi: ' . $k);
                    }
                }
            }

            // 3) WISECP users tablosu sütunları
            if (isset($tables['users'])) {
                $colStmt = $pdo->prepare('SELECT `column_name` FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = ? ORDER BY `ordinal_position` ASC');
                if ($colStmt && $colStmt->execute([$tables['users']])) {
                    while ($col = $colStmt->fetchColumn()) {
                        $colName = (string) $col;
                        if (strpos($colName, 'password') !== false || strpos($colName, 'token') !== false || strpos($colName, 'secret') !== false) {
                            continue;
                        }
                        $addOption($colName, 'Üye sütunu: ' . $colName);
                    }
                }
            }

            // 4) Son faturaların user_data JSON anlık görüntülerindeki gerçek anahtarlar
            if (isset($tables['invoices'])) {
                $udStmt = $pdo->query('SELECT `user_data` FROM `' . $tables['invoices'] . '` WHERE `user_data` IS NOT NULL AND `user_data` != \'\' ORDER BY `id` DESC LIMIT 30');
                if ($udStmt !== false) {
                    while ($ud = $udStmt->fetch(\PDO::FETCH_ASSOC)) {
                        $decoded = json_decode((string) ($ud['user_data'] ?? ''), true);
                        if (!is_array($decoded)) {
                            continue;
                        }
                        foreach ($decoded as $uk => $uv) {
                            if (is_string($uk) && (is_scalar($uv) || $uv === null)) {
                                $addOption($uk, 'Fatura verisi: ' . $uk);
                            }
                        }
                        if (is_array($decoded['custom_fields'] ?? null)) {
                            foreach ($decoded['custom_fields'] as $ck => $cv) {
                                $keyStr = is_int($ck) ? ('cf:' . $ck) : (string) $ck;
                                $addOption($keyStr, 'Fatura özel alanı: ' . $keyStr);
                            }
                        }
                    }
                }
            }
        } catch (\Throwable $e) {
        }

        $currentValue = trim($currentValue);
        if ($currentValue !== '' && !isset($options[$currentValue])) {
            $options[$currentValue] = $currentValue . ' (kayıtlı değer)';
        }

        return $options;
    }

    private static function decodeFieldLabel(string $raw): string
    {
        $raw = trim($raw);
        if ($raw === '') {
            return '';
        }
        if ($raw[0] === '{' || $raw[0] === '[') {
            $arr = json_decode($raw, true);
            if (is_array($arr)) {
                foreach (['tr', 'en'] as $lang) {
                    if (is_string($arr[$lang] ?? null) && trim($arr[$lang]) !== '') {
                        return trim($arr[$lang]);
                    }
                }
                foreach ($arr as $v) {
                    if (is_string($v) && trim($v) !== '') {
                        return trim($v);
                    }
                }
            }
        }
        return trim(strip_tags($raw));
    }

    private static function normalizeBool($val): bool
    {
        if (is_bool($val)) {
            return $val;
        }
        return in_array(strtolower(trim((string) $val)), ['on', '1', 'true', 'yes'], true);
    }

    private static function normalizeSettingValue(string $key, $val): string
    {
        if ($key === 'enabled' || $key === 'sendImmediately' || $key === 'formalizeInvoices') {
            return self::normalizeBool($val) ? 'on' : 'off';
        }
        return (string) $val;
    }

    /** @return array<string, string> */
    public static function paymentMethodOptions(): array
    {
        $options = [
            'balance'      => 'Hesap Bakiyesi / Kredi (balance)',
            'credit'       => 'Bakiye / Credit (credit)',
            'banktransfer' => 'Banka Havale / EFT (banktransfer)',
            'free'         => 'Ücretsiz / Sıfır Bakiye (free)',
        ];

        $paymentDir = dirname(__DIR__, 2);
        $paymentRoot = dirname($paymentDir) . DIRECTORY_SEPARATOR . 'Payment';
        if (is_dir($paymentRoot)) {
            $entries = @scandir($paymentRoot);
            if (is_array($entries)) {
                foreach ($entries as $entry) {
                    if ($entry === '.' || $entry === '..' || !is_dir($paymentRoot . DIRECTORY_SEPARATOR . $entry)) {
                        continue;
                    }
                    if (!isset($options[$entry])) {
                        $options[$entry] = $entry;
                    }
                }
            }
        }

        try {
            $pdo = self::pdo();
            $stmt = $pdo->query('SELECT DISTINCT `pmethod` FROM `invoices` WHERE `pmethod` IS NOT NULL AND `pmethod` != \'\' ORDER BY `pmethod` ASC LIMIT 100');
            if ($stmt !== false) {
                while ($val = $stmt->fetchColumn()) {
                    $m = trim((string) $val);
                    if ($m !== '' && !isset($options[$m])) {
                        $options[$m] = $m;
                    }
                }
            }
        } catch (\Throwable $e) {
        }

        return $options;
    }

    /** @return list<string> */
    public static function parseList($raw): array
    {
        if (is_array($raw)) {
            $items = $raw;
        } else {
            $str = trim((string) $raw);
            if ($str === '') {
                return [];
            }
            if ($str[0] === '[') {
                $decoded = json_decode($str, true);
                $items = is_array($decoded) ? $decoded : [];
            } else {
                $items = preg_split('/[\r\n,;]+/', $str) ?: [];
            }
        }
        $out = [];
        $seen = [];
        foreach ($items as $item) {
            $v = trim((string) $item);
            $k = strtolower($v);
            if ($v !== '' && !isset($seen[$k])) {
                $seen[$k] = true;
                $out[] = $v;
            }
        }
        return $out;
    }

    /** @return array{0: bool, 1: ?string} */
    public static function isPaymentAllowed(?string $method, array $settings): array
    {
        $actual = strtolower(trim((string) $method));
        $ignored = self::parseList($settings['ignoredPaymentMethods'] ?? '');
        foreach ($ignored as $rule) {
            $needle = strtolower($rule);
            if ($needle !== '' && ($actual === $needle || ($actual !== '' && strpos($actual, $needle) !== false))) {
                return [false, 'PAYMENT_METHOD_IGNORED'];
            }
        }

        $accepted = self::parseList($settings['acceptedPaymentMethods'] ?? '');
        if ($accepted !== []) {
            foreach ($accepted as $rule) {
                $needle = strtolower($rule);
                if ($needle !== '' && ($actual === $needle || ($actual !== '' && strpos($actual, $needle) !== false))) {
                    return [true, null];
                }
            }
            return [false, 'PAYMENT_METHOD_NOT_ACCEPTED'];
        }

        return [true, null];
    }

    public static function normalizeTagRulesJson($raw): string
    {
        $rules = self::parseTagRules($raw);
        $encoded = json_encode($rules, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
        return is_string($encoded) ? $encoded : '[]';
    }

    /** @return list<array{criterion: string, value: string, tag: string}> */
    public static function parseTagRules($raw): array
    {
        if (is_string($raw)) {
            $trimmed = trim($raw);
            if ($trimmed === '') {
                return [];
            }
            $decoded = json_decode($trimmed, true);
        } elseif (is_array($raw)) {
            $decoded = $raw;
        } else {
            return [];
        }

        if (!is_array($decoded)) {
            return [];
        }

        $allowed = ['country', 'language', 'currency', 'payment_method'];
        $clean = [];
        foreach ($decoded as $row) {
            if (!is_array($row)) {
                continue;
            }
            $criterion = strtolower(trim((string) ($row['criterion'] ?? 'country')));
            $value = trim((string) ($row['value'] ?? ''));
            $tag = trim((string) ($row['tag'] ?? ''));
            if (!in_array($criterion, $allowed, true) || $value === '' || $tag === '') {
                continue;
            }
            $clean[] = [
                'criterion' => $criterion,
                'value'     => preg_match('/^.{0,120}/us', $value, $valueMatch) ? $valueMatch[0] : '',
                'tag'       => preg_match('/^.{0,50}/us', $tag, $tagMatch) ? $tagMatch[0] : '',
            ];
            if (count($clean) >= 50) {
                break;
            }
        }
        return $clean;
    }

    /** @return list<string> */
    public static function evaluateTags(string $country, string $language, string $currency, string $paymentMethod, array $settings): array
    {
        $rules = self::parseTagRules($settings['tagRules'] ?? '[]');
        if ($rules === []) {
            return [];
        }

        $facts = [
            'country'        => strtolower(trim($country)),
            'language'       => strtolower(trim($language)),
            'currency'       => strtolower(trim($currency)),
            'payment_method' => strtolower(trim($paymentMethod)),
        ];

        $tags = [];
        $seen = [];
        foreach ($rules as $rule) {
            $actual = $facts[$rule['criterion']] ?? '';
            if ($actual === '') {
                continue;
            }
            $candidates = self::parseList($rule['value']);
            $matched = false;
            foreach ($candidates as $cand) {
                $needle = strtolower($cand);
                if ($needle === '*') {
                    $matched = true;
                    break;
                }
                if ($rule['criterion'] === 'payment_method' ? strpos($actual, $needle) !== false : $actual === $needle) {
                    $matched = true;
                    break;
                }
            }
            if ($matched) {
                $tk = strtolower($rule['tag']);
                if (!isset($seen[$tk])) {
                    $seen[$tk] = true;
                    $tags[] = $rule['tag'];
                }
            }
        }
        return $tags;
    }

    public static function pdo()
    {
        if (self::$pdoInstance !== null) {
            return self::$pdoInstance;
        }

        $diagnostics = [];

        // 1) Öncelik: \Config::get('database') veya coremio/configuration/database.php ile izole PDO
        $cfgCandidates = [];
        if (class_exists('\Config') && method_exists('\Config', 'get')) {
            try {
                $dbCfg = \Config::get('database');
                if (is_array($dbCfg) && $dbCfg !== []) {
                    $cfgCandidates['Config::get(database)'] = $dbCfg;
                } else {
                    $byPath = [];
                    foreach (['host', 'port', 'name', 'database', 'db', 'dbname', 'user', 'username', 'pass', 'password', 'socket'] as $k) {
                        $val = \Config::get('database/' . $k);
                        if ($val !== null && $val !== '') {
                            $byPath[$k] = $val;
                        }
                    }
                    if ($byPath !== []) {
                        $cfgCandidates['Config::get(database/*)'] = $byPath;
                    }
                }
            } catch (\Throwable $e) {
                $diagnostics[] = 'cfg:' . $e->getMessage();
            }
        }

        $dirs = [
            dirname(__DIR__, 4), // .../coremio
            dirname(__DIR__, 4) . DIRECTORY_SEPARATOR . 'coremio',
            dirname(__DIR__, 5) . DIRECTORY_SEPARATOR . 'coremio',
        ];
        if (defined('CORE_FOLDER')) {
            $cf = rtrim((string) CORE_FOLDER, '/\\');
            array_unshift($dirs, $cf, $cf . DIRECTORY_SEPARATOR . 'coremio');
        }
        if (defined('COREMIO_DIR')) {
            array_unshift($dirs, rtrim((string) COREMIO_DIR, '/\\'));
        }
        if (defined('ROOTDIR')) {
            array_unshift($dirs, rtrim((string) ROOTDIR, '/\\') . DIRECTORY_SEPARATOR . 'coremio');
        }
        if (defined('ROOT_DIR')) {
            array_unshift($dirs, rtrim((string) ROOT_DIR, '/\\') . DIRECTORY_SEPARATOR . 'coremio');
        }
        if (!empty($_SERVER['DOCUMENT_ROOT'])) {
            $dirs[] = rtrim((string) $_SERVER['DOCUMENT_ROOT'], '/\\') . DIRECTORY_SEPARATOR . 'coremio';
        }

        $foundFiles = 0;
        foreach (array_unique($dirs) as $dir) {
            $file = rtrim($dir, '/\\') . DIRECTORY_SEPARATOR . 'configuration' . DIRECTORY_SEPARATOR . 'database.php';
            if (!is_file($file)) {
                continue;
            }
            $foundFiles++;
            $loaded = @include $file;
            if (is_array($loaded) && $loaded !== []) {
                $cfgCandidates['file:' . basename($dir)] = $loaded;
            } else {
                $diagnostics[] = 'file_non_array(' . gettype($loaded) . ')';
            }
        }

        foreach ($cfgCandidates as $label => $raw) {
            $db = (isset($raw['database']) && is_array($raw['database'])) ? $raw['database'] : $raw;
            $host = trim((string) ($db['host'] ?? ($db['hostname'] ?? ($db['server'] ?? ($db['db_host'] ?? '')))));
            $nameRaw = $db['name'] ?? (is_string($db['database'] ?? null) ? $db['database'] : ($db['db'] ?? ($db['dbname'] ?? ($db['db_name'] ?? ''))));
            $name = trim((string) $nameRaw);
            $user = (string) ($db['user'] ?? ($db['username'] ?? ($db['db_user'] ?? ($db['db_username'] ?? ''))));
            $pass = (string) ($db['pass'] ?? ($db['password'] ?? ($db['db_pass'] ?? ($db['db_password'] ?? ''))));
            $port = (int) ($db['port'] ?? ($db['db_port'] ?? 3306));
            $socket = trim((string) ($db['socket'] ?? ($db['unix_socket'] ?? '')));

            if ($host !== '' && $socket === '' && preg_match('/^([^:]+):([0-9]+)$/', $host, $hm)) {
                $host = $hm[1];
                $port = (int) $hm[2];
            }

            if (($host !== '' || $socket !== '') && $name !== '') {
                $connErr = null;
                $pdo = self::connectPdo($host, $port > 0 ? $port : 3306, $name, $user, $pass, $socket, $connErr);
                if ($pdo !== null) {
                    self::$pdoInstance = $pdo;
                    return $pdo;
                }
                $diagnostics[] = $label . ':' . ($connErr ?? 'connect_failed');
            } else {
                $diagnostics[] = $label . ':keys[' . implode(',', array_keys($db)) . ']';
            }
        }

        // 2) Tembel (lazy) WDB bağlantısını uyandır ve aktif PDO nesnesini çıkar
        $wdbAwake = false;
        if (class_exists('\WDB') && method_exists('\WDB', 'query')) {
            try {
                $probe = \WDB::query('SELECT 1');
                $wdbAwake = $probe !== false;
            } catch (\Throwable $e) {
                $diagnostics[] = 'wdb_wake:' . $e->getMessage();
            }
        }

        $sources = [];
        if (class_exists('\Modules') && isset(\Modules::$init)) {
            $sources[] = \Modules::$init;
        }
        if (isset($GLOBALS['db'])) {
            $sources[] = $GLOBALS['db'];
        }
        $inspectClasses = ['\WDB', '\Database', '\DB', '\Model'];
        foreach (get_declared_classes() as $decl) {
            if (preg_match('/(?:Database|WDB|\\bDb\\b)/i', $decl)) {
                $inspectClasses[] = $decl;
            }
        }
        foreach (array_unique($inspectClasses) as $cls) {
            if (!class_exists($cls)) {
                continue;
            }
            foreach (['getPDO', 'pdo', 'conn', 'connection', 'getInstance', 'init'] as $m) {
                if (method_exists($cls, $m)) {
                    try {
                        $sources[] = $cls::$m();
                    } catch (\Throwable $e) {
                    }
                }
            }
            try {
                $ref = new \ReflectionClass($cls);
                foreach ($ref->getStaticProperties() as $propVal) {
                    $sources[] = $propVal;
                }
            } catch (\Throwable $e) {
            }
        }

        $visited = [];
        foreach ($sources as $src) {
            $pdo = self::extractPdoFromSource($src, 0, $visited);
            if ($pdo instanceof \PDO) {
                self::$pdoInstance = $pdo;
                return $pdo;
            }
        }

        // 3) Doğrudan \WDB::query / \WDB::exec çalıştırılabiliyorsa WISECP'in kendi DB katmanını köprüle
        if ($wdbAwake && class_exists('\WDB') && method_exists('\WDB', 'query') && method_exists('\WDB', 'exec')) {
            self::$pdoInstance = new WdbPdoProxy();
            return self::$pdoInstance;
        }

        $diagnostics[] = 'files=' . $foundFiles;
        $diagnostics[] = 'wdb=' . (class_exists('\WDB') ? ($wdbAwake ? 'awake' : 'sleeping') : 'missing');
        throw new \RuntimeException('WISECP veritabanı bağlantısı kurulamadı (' . implode('; ', array_slice($diagnostics, 0, 5)) . ').');
    }

    private static function connectPdo(
        string $host,
        int $port,
        string $name,
        string $user,
        string $pass,
        string $socket = '',
        ?string &$error = null
    ): ?\PDO {
        $opts = [
            \PDO::ATTR_ERRMODE => \PDO::ERRMODE_EXCEPTION,
            \PDO::ATTR_DEFAULT_FETCH_MODE => \PDO::FETCH_ASSOC,
        ];
        $decode = static function (string $val): string {
            if ($val !== '' && class_exists('\Crypt') && method_exists('\Crypt', 'decode')) {
                try {
                    $plain = (string) \Crypt::decode($val);
                    if ($plain !== '') {
                        return $plain;
                    }
                } catch (\Throwable $e) {
                }
            }
            return $val;
        };

        $attempts = [
            [$host, $name, $user, $pass],
            [$decode($host), $decode($name), $decode($user), $decode($pass)],
        ];

        foreach ($attempts as $i => $cred) {
            if ($i > 0 && $cred === $attempts[0]) {
                continue;
            }
            [$h, $n, $u, $p] = $cred;
            if ($socket !== '') {
                $dsn = sprintf('mysql:unix_socket=%s;dbname=%s;charset=utf8mb4', $socket, $n);
            } else {
                $dsn = sprintf('mysql:host=%s;port=%d;dbname=%s;charset=utf8mb4', $h, $port, $n);
            }
            try {
                return new \PDO($dsn, $u, $p, $opts);
            } catch (\Throwable $e) {
                $error = $e->getMessage();
            }
        }
        return null;
    }

    private static function extractPdoFromSource($src, int $depth, array &$visited): ?\PDO
    {
        if ($src instanceof \PDO) {
            return $src;
        }
        if ($depth > 4) {
            return null;
        }
        if (is_array($src)) {
            foreach ($src as $item) {
                if (is_object($item) || is_array($item)) {
                    $found = self::extractPdoFromSource($item, $depth + 1, $visited);
                    if ($found instanceof \PDO) {
                        return $found;
                    }
                }
            }
            return null;
        }
        if (!is_object($src)) {
            return null;
        }
        $oid = spl_object_id($src);
        if (isset($visited[$oid])) {
            return null;
        }
        $visited[$oid] = true;

        try {
            $ref = new \ReflectionObject($src);
            while ($ref !== false) {
                foreach ($ref->getProperties() as $prop) {
                    $prop->setAccessible(true);
                    if (method_exists($prop, 'isInitialized') && !$prop->isInitialized($src)) {
                        continue;
                    }
                    $val = $prop->getValue($src);
                    if ($val instanceof \PDO) {
                        return $val;
                    }
                    if (is_object($val) || is_array($val)) {
                        $found = self::extractPdoFromSource($val, $depth + 1, $visited);
                        if ($found instanceof \PDO) {
                            return $found;
                        }
                    }
                }
                $ref = $ref->getParentClass();
            }
        } catch (\Throwable $e) {
        }
        return null;
    }

    public static function systemUrl(): string
    {
        if (class_exists('\Utility') && method_exists('\Utility', 'getDomain')) {
            $domain = trim((string) \Utility::getDomain());
            if ($domain !== '') {
                return (substr($domain, 0, 4) === 'http' ? '' : 'https://') . rtrim($domain, '/');
            }
        }
        if (class_exists('\Config') && method_exists('\Config', 'get')) {
            $url = trim((string) \Config::get('general/url'));
            if ($url !== '') {
                return rtrim($url, '/');
            }
        }
        $host = trim((string) ($_SERVER['HTTP_HOST'] ?? ''));
        if ($host === '') {
            return '';
        }
        $scheme = (!empty($_SERVER['HTTPS']) && $_SERVER['HTTPS'] !== 'off') ? 'https' : 'http';
        return $scheme . '://' . $host;
    }

    public static function companyName(): string
    {
        if (class_exists('\Config') && method_exists('\Config', 'get')) {
            $name = trim((string) \Config::get('general/company_name'));
            if ($name !== '') {
                return $name;
            }
        }
        return '';
    }
}

/**
 * Doğrudan PDO çıkarılamadığı durumda WISECP'in kendi \WDB::query / \WDB::exec katmanını kullanan köprü.
 */
final class WdbPdoProxy
{
    public function exec(string $sql): int
    {
        return (int) \WDB::exec($sql);
    }

    public function query(string $sql)
    {
        $res = \WDB::query($sql);
        return $res !== false ? $res : false;
    }

    public function prepare(string $sql): WdbStatementProxy
    {
        return new WdbStatementProxy($sql);
    }
}

final class WdbStatementProxy
{
    private string $sql;
    /** @var mixed */
    private $stmt = false;

    public function __construct(string $sql)
    {
        $this->sql = $sql;
    }

    public function execute(array $params = []): bool
    {
        $bound = $this->bindParams($this->sql, $params);
        $this->stmt = \WDB::query($bound);
        if ($this->stmt === false) {
            $err = method_exists('\WDB', 'getErrorMessage') ? (string) \WDB::getErrorMessage() : 'WDB query failed';
            throw new \RuntimeException($err !== '' ? $err : 'WDB sorgu hatası.');
        }
        return true;
    }

    public function fetch(int $mode = \PDO::FETCH_ASSOC)
    {
        return $this->stmt instanceof \PDOStatement ? $this->stmt->fetch($mode) : false;
    }

    public function fetchAll(int $mode = \PDO::FETCH_ASSOC): array
    {
        return $this->stmt instanceof \PDOStatement ? ($this->stmt->fetchAll($mode) ?: []) : [];
    }

    public function fetchColumn(int $column = 0)
    {
        return $this->stmt instanceof \PDOStatement ? $this->stmt->fetchColumn($column) : false;
    }

    public function rowCount(): int
    {
        return $this->stmt instanceof \PDOStatement ? (int) $this->stmt->rowCount() : 0;
    }

    public function closeCursor(): bool
    {
        return $this->stmt instanceof \PDOStatement ? $this->stmt->closeCursor() : true;
    }

    private function bindParams(string $sql, array $params): string
    {
        if ($params === []) {
            return $sql;
        }
        $idx = 0;
        $out = '';
        $len = strlen($sql);
        $inQuote = null;
        for ($i = 0; $i < $len; $i++) {
            $ch = $sql[$i];
            if ($inQuote !== null) {
                $out .= $ch;
                if ($ch === '\\' && $i + 1 < $len) {
                    $out .= $sql[++$i];
                    continue;
                }
                if ($ch === $inQuote) {
                    $inQuote = null;
                }
                continue;
            }
            if ($ch === '\'' || $ch === '`') {
                $inQuote = $ch;
                $out .= $ch;
                continue;
            }
            if ($ch === '?' && array_key_exists($idx, $params)) {
                $out .= $this->quoteValue($params[$idx++]);
                continue;
            }
            $out .= $ch;
        }
        return $out;
    }

    private function quoteValue($val): string
    {
        if ($val === null) {
            return 'NULL';
        }
        if (is_bool($val)) {
            return $val ? '1' : '0';
        }
        if (is_int($val) || is_float($val)) {
            return (string) $val;
        }
        $escaped = strtr((string) $val, [
            '\\'   => '\\\\',
            "\0"   => '\\0',
            "\n"   => '\\n',
            "\r"   => '\\r',
            "'"    => "\\'",
            '"'    => '\\"',
            "\x1a" => '\\Z',
        ]);
        return "'" . $escaped . "'";
    }
}
