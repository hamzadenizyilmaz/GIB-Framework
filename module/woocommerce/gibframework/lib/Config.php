<?php

namespace GibFramework\WooCommerce;

defined('ABSPATH') || exit;

/**
 * WordPress / WooCommerce eklenti ayarlarını (wp_options: gibframework_woo_settings) yönetir,
 * canlı sipariş/müşteri meta alanları ile ödeme ağ geçitlerini keşfeder ve etiketleme kurallarını değerlendirir.
 * PHP 7.4+ ve WooCommerce HPOS ile tam uyumludur.
 */
final class Config
{
    public const OPTION_NAME = 'gibframework_woo_settings';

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

        if (function_exists('get_option')) {
            $stored = get_option(self::OPTION_NAME, []);
            if (is_array($stored)) {
                foreach ($stored as $k => $v) {
                    if (is_string($k) && in_array($k, self::KEYS, true)) {
                        $defaults[$k] = self::normalizeSettingValue($k, $v);
                    }
                }
            }
        }

        self::$cache = $defaults;
        return $defaults;
    }

    /** @param array<string, mixed> $input */
    public static function save(array $input, bool $fullForm = false): array
    {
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

        if (function_exists('update_option')) {
            update_option(self::OPTION_NAME, $next, false);
        }

        self::$cache = $next;
        return $next;
    }

    /**
     * Mağazada gerçek sipariş/müşteri/checkout meta anahtarlarını canlı olarak okuyup
     * ayrı TCKN, VKN ve Vergi Dairesi seçim listelerine uygun etiketli seçenekler döner.
     * HPOS (wc_orders_meta), klasik (postmeta) ve kullanıcı (usermeta) tablolarını birlikte tarar.
     *
     * @param 'all'|'tckn'|'vkn'|'tax_office' $kind
     * @return array<string, string>
     */
    public static function clientFieldOptions(string $kind = 'all'): array
    {
        global $wpdb;

        $knownTckn = [
            '_billing_tckn'             => 'Hazır Alan: _billing_tckn (TC Kimlik No)',
            'billing_tckn'              => 'Hazır Alan: billing_tckn (TC Kimlik No)',
            '_billing_tc'               => 'Hazır Alan: _billing_tc (TC Kimlik No)',
            'billing_tc'                => 'Hazır Alan: billing_tc (TC Kimlik No)',
            '_billing_tc_no'            => 'Hazır Alan: _billing_tc_no (TC Kimlik No)',
            '_billing_tc_number'        => 'Hazır Alan: _billing_tc_number (Hezarfen / TCKN)',
            '_billing_identity_number'  => 'Hazır Alan: _billing_identity_number (Kimlik No)',
            '_billing_kimlik_no'        => 'Hazır Alan: _billing_kimlik_no (Kimlik No)',
            '_wc_other/gib/tckn'        => 'Blok Ödeme: _wc_other/gib/tckn',
        ];
        $knownVkn = [
            '_billing_vkn'              => 'Hazır Alan: _billing_vkn (Vergi No)',
            'billing_vkn'               => 'Hazır Alan: billing_vkn (Vergi No)',
            '_billing_vergi_no'         => 'Hazır Alan: _billing_vergi_no (Vergi No)',
            'billing_vergi_no'          => 'Hazır Alan: billing_vergi_no (Vergi No)',
            '_billing_vergi_numarasi'   => 'Hazır Alan: _billing_vergi_numarasi (Hezarfen / VKN)',
            '_billing_tax_no'           => 'Hazır Alan: _billing_tax_no (Tax No)',
            '_billing_tax_number'       => 'Hazır Alan: _billing_tax_number (Tax Number)',
            'billing_tax_number'        => 'Hazır Alan: billing_tax_number (Tax Number)',
            '_billing_tax_id'           => 'Hazır Alan: _billing_tax_id (Tax ID)',
            '_wc_other/gib/vkn'         => 'Blok Ödeme: _wc_other/gib/vkn',
        ];
        $knownTaxOffice = [
            '_billing_vergi_dairesi'    => 'Hazır Alan: _billing_vergi_dairesi (Vergi Dairesi)',
            'billing_vergi_dairesi'     => 'Hazır Alan: billing_vergi_dairesi (Vergi Dairesi)',
            '_billing_tax_office'       => 'Hazır Alan: _billing_tax_office (Tax Office)',
            'billing_tax_office'        => 'Hazır Alan: billing_tax_office (Tax Office)',
            '_billing_vd'               => 'Hazır Alan: _billing_vd (Vergi Dairesi)',
            '_wc_other/gib/tax_office'  => 'Blok Ödeme: _wc_other/gib/tax_office',
        ];

        $options = [];
        if ($kind === 'tckn') {
            $options = $knownTckn;
        } elseif ($kind === 'vkn') {
            $options = $knownVkn;
        } elseif ($kind === 'tax_office') {
            $options = $knownTaxOffice;
        } else {
            $options = $knownTckn + $knownVkn + $knownTaxOffice;
        }

        // 1) WooCommerce klasik Checkout alanları (wc_get_checkout_fields)
        if (function_exists('WC') && WC() && method_exists(WC(), 'checkout')) {
            try {
                $checkout = WC()->checkout();
                if ($checkout && method_exists($checkout, 'get_checkout_fields')) {
                    $groups = $checkout->get_checkout_fields();
                    if (is_array($groups)) {
                        foreach (['billing', 'order'] as $groupName) {
                            if (!is_array($groups[$groupName] ?? null)) {
                                continue;
                            }
                            foreach ($groups[$groupName] as $fieldKey => $fieldCfg) {
                                if (!is_string($fieldKey) || $fieldKey === '') {
                                    continue;
                                }
                                $metaKey = strpos($fieldKey, 'billing_') === 0 ? '_' . $fieldKey : $fieldKey;
                                $label = trim((string) ($fieldCfg['label'] ?? ''));
                                if (self::isGenericAddressMetaKey($metaKey)) {
                                    continue;
                                }
                                if (self::matchesFieldKind($metaKey . ' ' . $label, $kind)) {
                                    $options[$metaKey] = 'Ödeme Sayfası: ' . ($label !== '' ? $label . ' (' . $metaKey . ')' : $metaKey);
                                }
                            }
                        }
                    }
                }
            } catch (\Throwable $e) {
            }
        }

        // 2) Gerçek veritabanı meta anahtarları (HPOS wc_orders_meta, postmeta, usermeta)
        if (isset($wpdb) && is_object($wpdb)) {
            $discovered = [];

            // HPOS wc_orders_meta tablosu
            $hposTable = $wpdb->prefix . 'wc_orders_meta';
            if (Queue::hasTable($hposTable)) {
                try {
                    $rows = $wpdb->get_col(
                        "SELECT DISTINCT `meta_key` FROM `{$hposTable}`
                         WHERE `meta_key` IS NOT NULL AND `meta_key` != ''
                           AND `meta_key` NOT LIKE '_wc_order_%'
                           AND `meta_key` NOT LIKE '_edit_%'
                           AND `meta_key` NOT LIKE '_gibframework_%'
                         ORDER BY `meta_key` ASC LIMIT 250"
                    );
                    if (is_array($rows)) {
                        foreach ($rows as $rk) {
                            $k = trim((string) $rk);
                            if ($k !== '' && !self::isGenericAddressMetaKey($k)) {
                                $discovered[$k] = 'Sipariş Meta (HPOS): ' . $k;
                            }
                        }
                    }
                } catch (\Throwable $e) {
                }
            }

            // Klasik wp_postmeta (shop_order)
            try {
                $rows = $wpdb->get_col(
                    "SELECT DISTINCT pm.`meta_key`
                     FROM `{$wpdb->postmeta}` pm
                     INNER JOIN `{$wpdb->posts}` p ON p.`ID` = pm.`post_id`
                     WHERE p.`post_type` IN ('shop_order', 'shop_order_placehold')
                       AND pm.`meta_key` IS NOT NULL AND pm.`meta_key` != ''
                       AND pm.`meta_key` NOT LIKE '_edit_%'
                       AND pm.`meta_key` NOT LIKE '_gibframework_%'
                     ORDER BY pm.`meta_key` ASC LIMIT 250"
                );
                if (is_array($rows)) {
                    foreach ($rows as $rk) {
                        $k = trim((string) $rk);
                        if ($k !== '' && !self::isGenericAddressMetaKey($k) && !isset($discovered[$k])) {
                            $discovered[$k] = 'Sipariş Meta: ' . $k;
                        }
                    }
                }
            } catch (\Throwable $e) {
            }

            // Müşteri wp_usermeta
            try {
                $rows = $wpdb->get_col(
                    "SELECT DISTINCT `meta_key` FROM `{$wpdb->usermeta}`
                     WHERE `meta_key` IS NOT NULL AND `meta_key` != ''
                       AND (
                           `meta_key` LIKE '%billing%'
                           OR `meta_key` LIKE '%tckn%'
                           OR `meta_key` LIKE '%vkn%'
                           OR `meta_key` LIKE '%vergi%'
                           OR `meta_key` LIKE '%tax%'
                           OR `meta_key` LIKE '%identity%'
                           OR `meta_key` LIKE '%kimlik%'
                       )
                     ORDER BY `meta_key` ASC LIMIT 150"
                );
                if (is_array($rows)) {
                    foreach ($rows as $rk) {
                        $k = trim((string) $rk);
                        if ($k !== '' && !self::isGenericAddressMetaKey($k) && !isset($discovered[$k])) {
                            $discovered[$k] = 'Müşteri Meta: ' . $k;
                        }
                    }
                }
            } catch (\Throwable $e) {
            }

            // Önce ilgili türdeki bulunanları, ardından diğer özel sipariş alanlarını sırala
            foreach ($discovered as $metaKey => $desc) {
                if (isset($options[$metaKey])) {
                    $options[$metaKey] = $desc . ' [Mevcut]';
                } elseif (self::matchesFieldKind($metaKey, $kind)) {
                    $options[$metaKey] = $desc;
                }
            }
            if ($kind !== 'all') {
                foreach ($discovered as $metaKey => $desc) {
                    if (!isset($options[$metaKey]) && self::looksCustomCheckoutMeta($metaKey)) {
                        $options[$metaKey] = $desc;
                    }
                }
            }
        }

        // Kullanıcının daha önce kaydettiği değer mutlaka seçili görünsün
        $settings = self::all();
        $savedKeys = $kind === 'tckn'
            ? [$settings['tcknField'] ?? '', $settings['taxIdField'] ?? '']
            : ($kind === 'vkn'
                ? [$settings['vknField'] ?? '']
                : ($kind === 'tax_office'
                    ? [$settings['taxOfficeField'] ?? '']
                    : [$settings['tcknField'] ?? '', $settings['vknField'] ?? '', $settings['taxIdField'] ?? '', $settings['taxOfficeField'] ?? '']));
        foreach ($savedKeys as $saved) {
            $saved = trim((string) $saved);
            if ($saved !== '' && !isset($options[$saved])) {
                $options[$saved] = 'Kayıtlı Alan (' . $saved . ')';
            }
        }

        return $options;
    }

    private static function isGenericAddressMetaKey(string $key): bool
    {
        static $standard = [
            '_billing_first_name', '_billing_last_name', '_billing_company', '_billing_address_1', '_billing_address_2',
            '_billing_city', '_billing_state', '_billing_postcode', '_billing_country', '_billing_email', '_billing_phone',
            '_billing_address_index', 'billing_first_name', 'billing_last_name', 'billing_company', 'billing_address_1',
            'billing_address_2', 'billing_city', 'billing_state', 'billing_postcode', 'billing_country', 'billing_email', 'billing_phone',
            '_shipping_first_name', '_shipping_last_name', '_shipping_company', '_shipping_address_1', '_shipping_address_2',
            '_shipping_city', '_shipping_state', '_shipping_postcode', '_shipping_country', '_shipping_phone', '_shipping_address_index',
            '_order_key', '_customer_user', '_payment_method', '_payment_method_title', '_customer_ip_address',
            '_customer_user_agent', '_created_via', '_cart_hash', '_order_currency', '_order_total', '_order_tax',
            '_order_shipping', '_order_shipping_tax', '_order_version', '_prices_include_tax', '_recorded_sales',
            '_recorded_coupon_usage_counts', '_download_permissions_granted', '_order_stock_reduced', '_paid_date',
            '_completed_date', '_date_paid', '_date_completed', '_transaction_id', '_cart_discount', '_cart_discount_tax',
            '_billing_interval', '_billing_period', '_wp_old_slug',
        ];
        return in_array($key, $standard, true);
    }

    private static function looksCustomCheckoutMeta(string $key): bool
    {
        if (strpos($key, '_billing_') === 0 || strpos($key, 'billing_') === 0 || strpos($key, '_wc_other/') === 0) {
            return true;
        }
        return preg_match('/(?:tax|vat|vkn|tckn|tc_?no|vergi|daire|kimlik|identity|mersis|fatura|invoice)/i', $key) === 1;
    }

    private static function matchesFieldKind(string $haystack, string $kind): bool
    {
        if ($kind === 'all') {
            return true;
        }
        $h = strtolower($haystack);
        if ($kind === 'tax_office') {
            return preg_match('/(?:daire|office|vd\b|_vd$|vergi_dairesi|taxoffice|tax_office)/', $h) === 1;
        }
        if ($kind === 'vkn') {
            return preg_match('/(?:vkn|vergi|vat|tax_number|tax_id|taxid|kurum|company_tax)/', $h) === 1
                && preg_match('/(?:daire|office|tckn)/', $h) !== 1;
        }
        return preg_match('/(?:tckn|tc_?no|_tc$|kimlik|identity|national|ssn|citizenship|tax_id|taxid)/', $h) === 1
            && preg_match('/(?:daire|office)/', $h) !== 1;
    }

    /** @return array<string, string> */
    public static function paymentMethodOptions(): array
    {
        $options = [];

        if (function_exists('WC') && WC() && method_exists(WC(), 'payment_gateways')) {
            try {
                $gwContainer = WC()->payment_gateways();
                $gateways = $gwContainer ? $gwContainer->payment_gateways() : [];
                if (is_array($gateways)) {
                    foreach ($gateways as $id => $gw) {
                        $key = trim((string) $id);
                        if ($key === '') {
                            continue;
                        }
                        $title = '';
                        if (is_object($gw)) {
                            $title = method_exists($gw, 'get_method_title') ? (string) $gw->get_method_title() : '';
                            if ($title === '' && method_exists($gw, 'get_title')) {
                                $title = (string) $gw->get_title();
                            }
                        }
                        $title = trim(strip_tags($title));
                        $options[$key] = ($title !== '' ? $title . ' (' . $key . ')' : $key);
                    }
                }
            } catch (\Throwable $e) {
            }
        }

        // Geçmiş siparişlerde kullanılan ödeme yöntemlerini de ekle (kaldırılmış veya blok ödeme ağ geçitleri için)
        global $wpdb;
        if (isset($wpdb) && is_object($wpdb)) {
            $hposOrders = $wpdb->prefix . 'wc_orders';
            if (Queue::hasTable($hposOrders)) {
                try {
                    $rows = $wpdb->get_results(
                        "SELECT DISTINCT `payment_method`, `payment_method_title` FROM `{$hposOrders}`
                         WHERE `payment_method` IS NOT NULL AND `payment_method` != '' LIMIT 100",
                        ARRAY_A
                    );
                    if (is_array($rows)) {
                        foreach ($rows as $row) {
                            $k = trim((string) ($row['payment_method'] ?? ''));
                            $t = trim(strip_tags((string) ($row['payment_method_title'] ?? '')));
                            if ($k !== '' && !isset($options[$k])) {
                                $options[$k] = ($t !== '' && $t !== $k ? $t . ' (' . $k . ')' : $k);
                            }
                        }
                    }
                } catch (\Throwable $e) {
                }
            }
            try {
                $rows = $wpdb->get_col(
                    "SELECT DISTINCT `meta_value` FROM `{$wpdb->postmeta}`
                     WHERE `meta_key` = '_payment_method' AND `meta_value` != '' LIMIT 100"
                );
                if (is_array($rows)) {
                    foreach ($rows as $rv) {
                        $k = trim((string) $rv);
                        if ($k !== '' && !isset($options[$k])) {
                            $options[$k] = $k;
                        }
                    }
                }
            } catch (\Throwable $e) {
            }
        }

        foreach (['bacs' => 'Banka Havalesi / EFT (bacs)', 'cod' => 'Kapıda Ödeme (cod)', 'cheque' => 'Çek Ödemesi (cheque)'] as $fk => $fl) {
            if (!isset($options[$fk])) {
                $options[$fk] = $fl;
            }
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
    public static function isPaymentAllowed(?string $method, ?string $methodTitle, array $settings): array
    {
        $actual = strtolower(trim((string) $method));
        $actualTitle = strtolower(trim((string) $methodTitle));

        $matches = static function (string $needle) use ($actual, $actualTitle): bool {
            if ($needle === '') {
                return false;
            }
            if ($actual !== '' && ($actual === $needle || strpos($actual, $needle) !== false)) {
                return true;
            }
            return $actualTitle !== '' && ($actualTitle === $needle || strpos($actualTitle, $needle) !== false);
        };

        $ignored = self::parseList($settings['ignoredPaymentMethods'] ?? '');
        foreach ($ignored as $rule) {
            if ($matches(strtolower($rule))) {
                return [false, 'PAYMENT_METHOD_IGNORED'];
            }
        }

        $accepted = self::parseList($settings['acceptedPaymentMethods'] ?? '');
        if ($accepted !== []) {
            foreach ($accepted as $rule) {
                if ($matches(strtolower($rule))) {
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

    public static function siteName(): string
    {
        return function_exists('get_bloginfo') ? trim((string) get_bloginfo('name')) : '';
    }

    public static function siteUrl(): string
    {
        $url = function_exists('home_url') ? (string) home_url('/') : '';
        return rtrim(trim($url), '/');
    }

    public static function callbackUrl(): string
    {
        $base = self::siteUrl();
        if ($base === '') {
            return '';
        }
        return $base . '/?gibframework_callback=1';
    }

    public static function formatDateTime(?int $ts): string
    {
        if (!$ts || $ts <= 0) {
            return '';
        }
        if (function_exists('wp_date')) {
            return wp_date('Y-m-d H:i', $ts);
        }
        return date('Y-m-d H:i', $ts);
    }

    public static function reasonDescription(?string $reason): string
    {
        static $map = [
            'CONFIG_WEBHOOK_URL_MISSING' => 'Gelen webhook adresi henüz girilmedi.',
            'CONFIG_WEBHOOK_URL'         => 'Gelen webhook adresi https://…/v3/api/hooks/{id} biçiminde değil.',
            'CONFIG_SIGNING_SECRET_MISSING' => 'İmza anahtarı henüz girilmedi.',
            'CONFIG_SIGNING_SECRET'      => 'İmza anahtarı gfs_ ile başlayan 52 karakterli anahtar biçiminde değil.',
            'FRAMEWORK_CONNECTION'       => 'GIB Framework sunucusuna HTTPS bağlantısı kurulamadı veya zaman aşımına uğradı.',
            'SIGNATURE_REJECTED'         => 'Webhook imzası GIB Framework paneli tarafından reddedildi (401). İmza anahtarını kontrol edin.',
            'PANEL_IP_DENIED'            => 'GIB Framework site geneli IP kısıtlaması WordPress sunucunuzun IP adresini engelledi (403).',
            'PANEL_TENANT_IP_DENIED'     => 'Şirket IP kısıtlaması WordPress sunucunuzun IP adresini engelledi (403).',
            'CLOUDFLARE_BLOCKED'         => 'Cloudflare güvenlik duvarı WordPress sunucunuzdan gelen isteği engelledi (403).',
            'HTTP_403'                   => 'GIB Framework paneli isteği reddetti (403).',
            'INTEGRATION_DISABLED'       => 'GIB Framework panelindeki entegrasyon kapalı veya bulunamadı (404).',
            'FRAMEWORK_REJECTED'         => 'Fatura içeriği GIB Framework paneli doğrulamasından geçemedi (400/422).',
            'RATE_LIMITED'               => 'Panel istek hız sınırı aşıldı (429). Kuyruk kısa süre bekleyecek.',
            'FRAMEWORK_RESPONSE'         => 'GIB Framework panelinden beklenen JSON yanıtı alınamadı.',
            'FRAMEWORK_IGNORED'          => 'İstek panel tarafından bilgi amaçlı yok sayıldı.',
            'WOO_ORDER_MISSING'          => 'WooCommerce siparişi bulunamadı veya silinmiş.',
            'INVOICE_CURRENCY'           => 'Sipariş para birimi desteklenmiyor (3 harfli ISO kodu beklenir).',
            'INVOICE_EXCHANGE_RATE'      => 'Dövizli sipariş için TL kuru tanımlanmamış.',
            'CUSTOMER_TAX_ID'            => 'Müşterinin TCKN/VKN değeri geçerli 10 veya 11 haneli değil.',
            'CUSTOMER_BILLING_DETAILS'   => 'Sipariş fatura alıcısının adı veya firma unvanı boş.',
            'INVOICE_LINES_EMPTY'        => 'Siparişte faturalanabilir kalem veya pozitif tutar bulunamadı.',
            'PAYLOAD_JSON'               => 'Fatura verisi JSON biçimine dönüştürülemedi.',
            'PAYMENT_METHOD_IGNORED'     => 'Ödeme yöntemi yok sayılanlar listesinde olduğu için atlandı.',
            'PAYMENT_METHOD_NOT_ACCEPTED'=> 'Ödeme yöntemi kabul edilenler listesinde olmadığı için atlandı.',
            'CALLBACK_SIGNATURE'         => 'Panelden gelen geri bildirim imzası doğrulanamadı (401).',
        ];
        if ($reason === null || $reason === '') {
            return '';
        }
        return $map[$reason] ?? $reason;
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
}
