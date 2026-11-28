<?php
/**
 * Plugin Name: GIB Framework e-Fatura & e-Arşiv
 * Plugin URI: https://github.com/gibframework
 * Description: WooCommerce siparişlerini GIB Framework paneline imzalı webhook (/v3/api/hooks/{id}) ile aktarır; resmi fatura bağlantısını ve 8 haneli erişim kodunu siparişle eşitler. HPOS (Özel Sipariş Tabloları) uyumludur.
 * Version: 2.3.3
 * Requires at least: 6.0
 * Requires PHP: 7.4
 * WC requires at least: 7.0
 * WC tested up to: 9.6
 * Author: GIB Framework
 * Text Domain: gibframework
 */

defined('ABSPATH') || exit;

define('GIBFRAMEWORK_WOO_VERSION', '2.3.3');
define('GIBFRAMEWORK_WOO_FILE', __FILE__);
define('GIBFRAMEWORK_WOO_DIR', __DIR__);
define('GIBFRAMEWORK_WOO_URL', plugin_dir_url(__FILE__));

require_once __DIR__ . '/lib/WebhookClient.php';
require_once __DIR__ . '/lib/Config.php';
require_once __DIR__ . '/lib/InvoicePayload.php';
require_once __DIR__ . '/lib/Queue.php';
require_once __DIR__ . '/lib/CallbackHandler.php';

use GibFramework\WooCommerce\CallbackHandler;
use GibFramework\WooCommerce\Config;
use GibFramework\WooCommerce\InvoicePayload;
use GibFramework\WooCommerce\Queue;

// WooCommerce HPOS (Custom Order Tables) ve Checkout Blocks uyumluluğunu bildir
add_action('before_woocommerce_init', static function (): void {
    if (class_exists('\Automattic\WooCommerce\Utilities\FeaturesUtil')) {
        \Automattic\WooCommerce\Utilities\FeaturesUtil::declare_compatibility('custom_order_tables', GIBFRAMEWORK_WOO_FILE, true);
    }
});

// Eklenti etkinleştirildiğinde tabloları kur ve 5 dakikalık WP-Cron görevini başlat
register_activation_hook(__FILE__, static function (): void {
    Queue::install();
    if (!wp_next_scheduled('gibframework_woo_cron')) {
        wp_schedule_event(time() + 60, 'gibframework_5min', 'gibframework_woo_cron');
    }
    update_option('gibframework_woo_db_version', GIBFRAMEWORK_WOO_VERSION, false);
});

register_deactivation_hook(__FILE__, static function (): void {
    wp_clear_scheduled_hook('gibframework_woo_cron');
});

add_filter('cron_schedules', static function (array $schedules): array {
    if (!isset($schedules['gibframework_5min'])) {
        $schedules['gibframework_5min'] = [
            'interval' => 300,
            'display'  => 'Her 5 dakikada bir (GIB Framework)',
        ];
    }
    return $schedules;
});

add_action('plugins_loaded', static function (): void {
    if (!class_exists('WooCommerce')) {
        add_action('admin_notices', static function (): void {
            if (!current_user_can('activate_plugins')) {
                return;
            }
            echo '<div class="notice notice-error"><p><strong>GIB Framework:</strong> Bu eklentinin çalışabilmesi için <strong>WooCommerce</strong> eklentisinin etkin olması gerekir.</p></div>';
        });
        return;
    }

    $installed = get_option('gibframework_woo_db_version', '');
    if ($installed !== GIBFRAMEWORK_WOO_VERSION) {
        try {
            Queue::upgrade();
            update_option('gibframework_woo_db_version', GIBFRAMEWORK_WOO_VERSION, false);
        } catch (\Throwable $e) {
        }
    }

    if (!wp_next_scheduled('gibframework_woo_cron')) {
        wp_schedule_event(time() + 120, 'gibframework_5min', 'gibframework_woo_cron');
    }
});

// Panelden gelen imzalı callback isteklerini (?gibframework_callback=1) yakala
add_action('init', static function (): void {
    if (isset($_GET['gibframework_callback']) && (string) $_GET['gibframework_callback'] === '1') {
        CallbackHandler::handle();
    }
}, 1);

// Alternatif REST callback adresi (/wp-json/gibframework/v1/callback)
add_action('rest_api_init', static function (): void {
    register_rest_route('gibframework/v1', '/callback', [
        'methods'             => 'POST',
        'permission_callback' => '__return_true',
        'callback'            => static function (): void {
            CallbackHandler::handle(true);
        },
    ]);
});

// Zamanlanmış kuyruk çalıştırıcısı
add_action('gibframework_woo_cron', static function (): void {
    try {
        $settings = Config::all(true);
        if (($settings['enabled'] ?? 'off') !== 'on') {
            return;
        }
        Queue::run($settings);
    } catch (\Throwable $e) {
    }
});

// Sipariş ödendiğinde kuyruğa al ve ayar açıksa hemen gönder
$gibframeworkOnPaid = static function ($orderId): void {
    static $handled = [];
    $id = (int) $orderId;
    if ($id <= 0 || isset($handled[$id]) || !function_exists('wc_get_order')) {
        return;
    }
    $handled[$id] = true;

    try {
        $settings = Config::all();
        if (($settings['enabled'] ?? 'off') !== 'on') {
            return;
        }
        $order = wc_get_order($id);
        if (!($order instanceof \WC_Order) || !InvoicePayload::isEligible($order)) {
            return;
        }
        [$allowed, $skipReason] = Config::isPaymentAllowed(
            (string) $order->get_payment_method(),
            (string) $order->get_payment_method_title(),
            $settings
        );
        if (!$allowed) {
            Queue::recordRequest('SKIP', '/filter (' . ($skipReason ?? 'PAYMENT') . ')', 200, 0, null, $id);
            return;
        }
        Queue::enqueue($id);
        if (($settings['sendImmediately'] ?? 'on') === 'on') {
            Queue::sendOne($id, $settings);
        }
    } catch (\Throwable $e) {
    }
};

add_action('woocommerce_payment_complete', $gibframeworkOnPaid, 20, 1);
add_action('woocommerce_order_status_processing', $gibframeworkOnPaid, 20, 1);
add_action('woocommerce_order_status_completed', $gibframeworkOnPaid, 20, 1);

// Admin menüsü: WooCommerce > GIB Framework
add_action('admin_menu', static function (): void {
    add_submenu_page(
        'woocommerce',
        'GIB Framework',
        'GIB Framework',
        'manage_woocommerce',
        'gibframework',
        static function (): void {
            if (!current_user_can('manage_woocommerce')) {
                wp_die('Bu sayfaya erişim izniniz yok.');
            }
            require GIBFRAMEWORK_WOO_DIR . '/views/admin.php';
        },
        56
    );
}, 60);

add_filter('plugin_action_links_' . plugin_basename(__FILE__), static function (array $links): array {
    $custom = [
        '<a href="' . esc_url(admin_url('admin.php?page=gibframework')) . '">Faturalar</a>',
        '<a href="' . esc_url(admin_url('admin.php?page=gibframework&section=settings')) . '">Ayarlar</a>',
    ];
    return array_merge($custom, $links);
});

// Müşteri tarafı stilleri (Hesabım > Siparişler, Sipariş Detayı ve Sipariş Alındı sayfaları)
add_action('wp_enqueue_scripts', static function (): void {
    if (!function_exists('is_account_page') || !function_exists('is_wc_endpoint_url')) {
        return;
    }
    if (is_account_page() || is_wc_endpoint_url('order-received') || is_wc_endpoint_url('view-order')) {
        wp_enqueue_style('gibframework-woo-client', GIBFRAMEWORK_WOO_URL . 'assets/client.css', [], GIBFRAMEWORK_WOO_VERSION);
    }
});

// Hesabım > Siparişler tablosuna "Resmi Fatura" işlem düğmesi ekle
add_filter('woocommerce_my_account_my_orders_actions', static function (array $actions, $order): array {
    if (!($order instanceof \WC_Order)) {
        return $actions;
    }
    try {
        $row = Queue::getOrderRow((int) $order->get_id());
        $publicUrl = is_array($row) ? trim((string) ($row['public_url'] ?? '')) : '';
        if ($publicUrl !== '' && preg_match('~^https://~i', $publicUrl)) {
            $actions['gibframework_official_invoice'] = [
                'url'  => $publicUrl,
                'name' => 'Resmi Fatura',
            ];
        }
    } catch (\Throwable $e) {
    }
    return $actions;
}, 20, 2);

// Sipariş Detayı ve Teşekkür sayfasında Resmi Fatura ve 8 haneli erişim kodu kutusu
add_action('woocommerce_order_details_after_order_table', static function ($order): void {
    if (!($order instanceof \WC_Order) || !$order->is_paid()) {
        return;
    }
    $orderId = (int) $order->get_id();
    $orderKey = isset($_GET['key']) ? sanitize_text_field(wp_unslash((string) $_GET['key'])) : '';
    $canView = ($order->get_user_id() > 0 && $order->get_user_id() === get_current_user_id())
        || ($orderKey !== '' && hash_equals((string) $order->get_order_key(), $orderKey))
        || current_user_can('manage_woocommerce');
    if (!$canView) {
        return;
    }

    try {
        $row = Queue::getOrderRow($orderId);
    } catch (\Throwable $e) {
        return;
    }
    if (!is_array($row)) {
        return;
    }

    $publicUrl = trim((string) ($row['public_url'] ?? ''));
    $accessCode = trim((string) ($row['access_code'] ?? ''));
    $docNo = trim((string) ($row['document_number'] ?? ''));
    if ($publicUrl === '' && $accessCode === '') {
        return;
    }
    ?>
    <section class="gibframework-woo-box" aria-label="Resmi e-Fatura / e-Arşiv Bilgileri">
        <div class="gibframework-woo-meta">
            <strong>Resmi Fatura<?= $docNo !== '' ? ' · ' . esc_html($docNo) : '' ?></strong>
            <?php if ($accessCode !== ''): ?>
                <span>Güvenli görüntüleme için 8 haneli erişim kodunuz</span>
            <?php endif; ?>
        </div>
        <div class="gibframework-woo-actions">
            <?php if ($accessCode !== ''): ?>
                <span class="gibframework-woo-code" title="Erişim kodu"><?= esc_html($accessCode) ?></span>
            <?php endif; ?>
            <?php if ($publicUrl !== '' && preg_match('~^https://~i', $publicUrl)): ?>
                <a class="gibframework-woo-btn" href="<?= esc_url($publicUrl) ?>" target="_blank" rel="noopener noreferrer">Resmi Faturayı Aç</a>
            <?php endif; ?>
        </div>
    </section>
    <?php
}, 20, 1);

// WP Admin sipariş düzenleme ekranında (HPOS ve klasik) GIB Framework bilgi kutusu
add_action('add_meta_boxes', static function (): void {
    if (!current_user_can('manage_woocommerce')) {
        return;
    }
    $screens = ['shop_order'];
    if (class_exists('\Automattic\WooCommerce\Internal\DataStores\Orders\CustomOrdersTableController')
        && function_exists('wc_get_page_screen_id')) {
        $hposScreen = wc_get_page_screen_id('shop-order');
        if (is_string($hposScreen) && $hposScreen !== '' && !in_array($hposScreen, $screens, true)) {
            $screens[] = $hposScreen;
        }
    }

    foreach ($screens as $screen) {
        add_meta_box(
            'gibframework-woo-order-box',
            'GIB Framework Fatura',
            static function ($postOrOrder): void {
                $order = ($postOrOrder instanceof \WC_Order)
                    ? $postOrOrder
                    : (function_exists('wc_get_order') ? wc_get_order($postOrOrder->ID ?? 0) : null);
                if (!($order instanceof \WC_Order)) {
                    echo '<p>Sipariş okunamadı.</p>';
                    return;
                }
                $oid = (int) $order->get_id();
                $row = Queue::getOrderRow($oid);
                $manageUrl = admin_url('admin.php?page=gibframework&q=' . $oid);
                if (!is_array($row)) {
                    echo '<p>Bu sipariş henüz GIB Framework kuyruğuna alınmamış.</p>';
                    echo '<p><a class="button" href="' . esc_url($manageUrl) . '">Eklentide Aç</a></p>';
                    return;
                }
                $status = (string) ($row['document_status'] ?? ($row['reason'] ? 'Hata / Beklemede' : 'Kuyrukta'));
                $docNo = (string) ($row['document_number'] ?? $row['draft_number'] ?? '—');
                $code = (string) ($row['access_code'] ?? '');
                $publicUrl = (string) ($row['public_url'] ?? '');
                $reason = (string) ($row['reason'] ?? '');
                $detail = (string) ($row['detail'] ?? '');
                echo '<p><strong>Durum:</strong> ' . esc_html($status) . '</p>';
                echo '<p><strong>Belge / Taslak No:</strong> ' . esc_html($docNo) . '</p>';
                if ($code !== '') {
                    echo '<p><strong>8 Haneli Kod:</strong> <code>' . esc_html($code) . '</code></p>';
                }
                if ($reason !== '') {
                    echo '<p style="color:#8a2433;"><strong>Neden:</strong> ' . esc_html(Config::reasonDescription($reason)) . '</p>';
                }
                if ($detail !== '') {
                    echo '<p><small>' . esc_html($detail) . '</small></p>';
                }
                echo '<p style="display:flex;gap:6px;flex-wrap:wrap;">';
                if ($publicUrl !== '' && preg_match('~^https://~i', $publicUrl)) {
                    echo '<a class="button button-primary" target="_blank" rel="noopener" href="' . esc_url($publicUrl) . '">Resmi Fatura</a>';
                }
                echo '<a class="button" href="' . esc_url($manageUrl) . '">GIB Framework\'te Yönet</a>';
                echo '</p>';
            },
            $screen,
            'side',
            'default'
        );
    }
});
