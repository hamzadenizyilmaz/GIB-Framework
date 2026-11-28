<?php

use GibFramework\Wisecp\Config;
use GibFramework\Wisecp\Queue;

if (!defined('GIBFRAMEWORK_WISECP_VERSION')) {
    define('GIBFRAMEWORK_WISECP_VERSION', '2.3.3');
}

require_once __DIR__ . '/lib/Config.php';
require_once __DIR__ . '/lib/WebhookClient.php';
require_once __DIR__ . '/lib/InvoicePayload.php';
require_once __DIR__ . '/lib/Queue.php';

/**
 * WISECP GIB Framework Eklenti Modülü.
 * Resmi WISECP SampleAddon / AddonModule yapısıyla, PHP 7.4–8.4 ve GIB Framework paneliyle 1-1 uyumludur.
 */
class GIBFramework extends AddonModule
{
    public $version = '2.3.3';

    function __construct()
    {
        $this->_name = __CLASS__;
        parent::__construct();
        if (empty($this->config) && is_file(__DIR__ . '/config.php')) {
            $loaded = require __DIR__ . '/config.php';
            if (is_array($loaded)) {
                $this->config = $loaded;
            }
        }
    }

    public function activate()
    {
        try {
            if (PHP_VERSION_ID < 70400 || !extension_loaded('curl')) {
                $this->error = 'PHP 7.4+ ve cURL eklentisi gereklidir.';
                return false;
            }
            Queue::install();
            return true;
        } catch (\Throwable $e) {
            $this->error = 'WISECP veritabanında modül tabloları oluşturulamadı: ' . $e->getMessage();
            return false;
        }
    }

    public function deactivate()
    {
        return true;
    }

    public function upgrade()
    {
        try {
            Queue::upgrade();
            return true;
        } catch (\Throwable $e) {
            $this->error = $e->getMessage();
            return false;
        }
    }

    public function fields()
    {
        $saved = Config::all(true);
        $fileSettings = isset($this->config['settings']) && is_array($this->config['settings']) ? $this->config['settings'] : [];
        $merged = array_merge($fileSettings, $saved);

        return [
            'enabled' => [
                'wrap_width'  => 100,
                'type'        => 'approval',
                'name'        => 'Otomatik aktarım',
                'description' => 'Ödenen faturaları GIB Framework paneline gönder.',
                'checked'     => ($merged['enabled'] ?? 'off') === 'on' || ($merged['enabled'] ?? '') === '1' || ($merged['enabled'] ?? false) === true,
            ],
            'webhookUrl' => [
                'wrap_width'  => 100,
                'type'        => 'text',
                'name'        => 'Gelen adres (webhook URL)',
                'description' => 'Panel › Ayarlar › Entegrasyonlar › WISECP › Kurulum bölümündeki "Gelen adres". Örn. https://panel.ornek.com/v3/api/hooks/…',
                'value'       => (string) ($merged['webhookUrl'] ?? ''),
                'placeholder' => 'https://panel.ornek.com/v3/api/hooks/...',
            ],
            'signingSecret' => [
                'wrap_width'  => 100,
                'type'        => 'password',
                'name'        => 'İmza anahtarı',
                'description' => 'Aynı bölümdeki "İmza anahtarı · X-GibFramework-Signature" (gfs_ ile başlar).',
                'value'       => (string) ($merged['signingSecret'] ?? ''),
                'placeholder' => 'gfs_...',
            ],
            'tcknField' => [
                'wrap_width'  => 50,
                'type'        => 'dropdown',
                'name'        => 'TCKN (TC Kimlik No) alanı',
                'description' => 'WISECP müşteri ve özel alanlarından çekilir. Bireysel faturalarda TCKN (11 hane) buradan okunur.',
                'options'     => Config::clientFieldOptions('tckn', (string) ($merged['tcknField'] ?? '')),
                'value'       => (string) ($merged['tcknField'] ?? ''),
            ],
            'vknField' => [
                'wrap_width'  => 50,
                'type'        => 'dropdown',
                'name'        => 'VKN (Vergi No) alanı',
                'description' => 'WISECP müşteri ve özel alanlarından çekilir. Kurumsal faturalarda VKN (10 hane) buradan okunur.',
                'options'     => Config::clientFieldOptions('vkn', (string) ($merged['vknField'] ?? '')),
                'value'       => (string) ($merged['vknField'] ?? ''),
            ],
            'taxOfficeField' => [
                'wrap_width'  => 100,
                'type'        => 'dropdown',
                'name'        => 'Vergi dairesi özel alan anahtarı',
                'description' => 'WISECP müşteri ve özel alanlarından otomatik çekilir. Otomatik bırakılırsa company_tax_office / tax_office okunur.',
                'options'     => Config::clientFieldOptions('tax_office', (string) ($merged['taxOfficeField'] ?? '')),
                'value'       => (string) ($merged['taxOfficeField'] ?? ''),
            ],
            'sendImmediately' => [
                'wrap_width'  => 50,
                'type'        => 'approval',
                'name'        => 'Ödeme anında gönder',
                'description' => 'Açıksa fatura ödendiği anda gönderilir; kapalıysa yalnızca WISECP zamanlanmış görevinde gönderilir.',
                'checked'     => ($merged['sendImmediately'] ?? 'on') === 'on' || ($merged['sendImmediately'] ?? '') === '1' || ($merged['sendImmediately'] ?? false) === true,
            ],
            'formalizeInvoices' => [
                'wrap_width'  => 50,
                'type'        => 'approval',
                'name'        => 'Faturaları Resmileştir',
                'description' => 'Açıksa aktarılan faturalar panelde otomatik olarak doğrulanır, onaylanır ve imzalama/iletim kuyruğuna alınır.',
                'checked'     => ($merged['formalizeInvoices'] ?? 'off') === 'on' || ($merged['formalizeInvoices'] ?? '') === '1' || ($merged['formalizeInvoices'] ?? false) === true,
            ],
            'invoiceScenario' => [
                'wrap_width'  => 100,
                'type'        => 'dropdown',
                'name'        => 'e-Fatura Senaryosu',
                'description' => 'Aktarılan faturalar için kullanılacak e-Fatura senaryosu (Temel / Ticari / e-Arşiv).',
                'options'     => [
                    ''             => 'Otomatik / Panel varsayılanı',
                    'TEMELFATURA'  => 'Temel Fatura (TEMELFATURA)',
                    'TICARIFATURA' => 'Ticari Fatura (TICARIFATURA)',
                    'EARSIVFATURA' => 'e-Arşiv Fatura (EARSIVFATURA)',
                ],
                'value'       => (string) ($merged['invoiceScenario'] ?? ''),
            ],
            'ignoredPaymentMethods' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Ödeme Yöntemlerini Yoksay',
                'description' => 'Virgülle ayırın (ör. banktransfer, credit). Çoklu seçim/ekleme için modül › Ayarlar sekmesini kullanabilirsiniz.',
                'value'       => (string) ($merged['ignoredPaymentMethods'] ?? ''),
                'placeholder' => 'banktransfer, credit',
            ],
            'acceptedPaymentMethods' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Kabul Edilen Ödeme Yöntemleri',
                'description' => 'Boşsa yoksayılanlar dışındaki tümü gönderilir; doluysa yalnızca listedekiler gönderilir (çoklu ekleme).',
                'value'       => (string) ($merged['acceptedPaymentMethods'] ?? ''),
                'placeholder' => 'paytr, iyzico, stripe',
            ],
            'tagRules' => [
                'wrap_width'  => 100,
                'type'        => 'textarea',
                'rows'        => '3',
                'name'        => 'Etiketleme Kuralları (JSON)',
                'description' => 'Modül › Ayarlar sekmesindeki "+ Kural Ekle" arayüzünden görsel olarak yönetebilirsiniz.',
                'value'       => (string) ($merged['tagRules'] ?? '[]'),
            ],
            'startDate' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Geçmiş faturalar için başlangıç tarihi',
                'description' => 'İsteğe bağlı, YYYY-AA-GG. Doluysa bu tarihten sonra ödenmiş eski faturalar da kuyruğa alınır.',
                'value'       => (string) ($merged['startDate'] ?? ''),
                'placeholder' => '2026-01-01',
            ],
            'tryRates' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Döviz → TL kurları',
                'description' => 'Örn. USD=41.25 EUR=48.10 (ondalık ayırıcı nokta, boşlukla ayrılır).',
                'value'       => (string) ($merged['tryRates'] ?? ''),
                'placeholder' => 'USD=41.25 EUR=48.10',
            ],
            'storeName' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Satış sitesi adı',
                'description' => 'Fatura notunda görünür. Boşsa WISECP firma adı kullanılır.',
                'value'       => (string) ($merged['storeName'] ?? ''),
            ],
            'storeUrl' => [
                'wrap_width'  => 50,
                'type'        => 'text',
                'name'        => 'Satış sitesi adresi',
                'description' => 'Fatura notunda görünür. Boşsa WISECP site adresi kullanılır.',
                'value'       => (string) ($merged['storeUrl'] ?? ''),
            ],
        ];
    }

    public function save_fields($fields = [])
    {
        if (!is_array($fields)) {
            $fields = [];
        }
        try {
            return Config::save($fields, true);
        } catch (\Throwable $e) {
            $this->error = $e->getMessage();
            return false;
        }
    }

    public function adminArea()
    {
        if (!Queue::hasTable(Queue::INVOICES) || !Queue::hasColumn(Queue::INVOICES, 'access_code') || !Queue::hasColumn(Queue::STATE, 'last_callback_at')) {
            Queue::install();
        }
        $vars = Config::all(true);
        $areaLink = isset($this->area_link) && is_string($this->area_link) ? $this->area_link : '';
        $dirUrl = isset($this->url) && is_string($this->url) ? $this->url : '';

        ob_start();
        require __DIR__ . '/views/admin.php';
        $content = (string) ob_get_clean();

        $title = isset($this->lang['meta']['name']) && is_string($this->lang['meta']['name'])
            ? $this->lang['meta']['name']
            : 'GIB Framework';

        return [
            'page_title'  => $title,
            'breadcrumbs' => [
                [
                    'link'  => '',
                    'title' => $title,
                ],
            ],
            'content'     => $content,
        ];
    }

    public function clientArea()
    {
        return '';
    }

    public function main()
    {
        return $this->adminArea();
    }
}
