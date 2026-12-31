<?php

declare(strict_types=1);

use GibFramework\Whmcs\Queue;
use GibFramework\Whmcs\Rules;
use WHMCS\Config\Setting;

defined('WHMCS') || exit;

const GIBFRAMEWORK_MODULE_VERSION = '3.0.0';

require_once __DIR__ . '/lib/WebhookClient.php';
require_once __DIR__ . '/lib/Rules.php';
require_once __DIR__ . '/lib/InvoicePayload.php';
require_once __DIR__ . '/lib/Queue.php';

function gibframework_config(): array
{
    return [
        'name' => 'GIB Framework',
        'description' => 'Ödenen WHMCS faturalarını GIB Framework paneline imzalı webhook ile aktarır ve belge durumlarını panelden geri alır.',
        'version' => GIBFRAMEWORK_MODULE_VERSION,
        'author' => 'GIB Framework',
        'fields' => [
            'enabled' => [
                'FriendlyName' => 'Otomatik aktarım',
                'Type' => 'yesno',
                'Description' => 'Ödenen faturaları GIB Framework\'e gönder.',
            ],
            'webhookUrl' => [
                'FriendlyName' => 'Gelen adres (webhook URL)',
                'Type' => 'text',
                'Size' => '80',
                'Description' => 'Panel › Ayarlar › Entegrasyonlar › WHMCS › Kurulum bölümündeki "Gelen adres". Örn. https://panel.ornek.com/v3/api/hooks/…',
            ],
            'signingSecret' => [
                'FriendlyName' => 'İmza anahtarı',
                'Type' => 'password',
                'Size' => '60',
                'Description' => 'Aynı bölümdeki "İmza anahtarı · X-GibFramework-Signature" (gfs_ ile başlar). Panelde anahtarı yenilerseniz buraya da girin.',
            ],
            'tcknField' => [
                'FriendlyName' => 'TCKN (TC Kimlik No) özel alanı',
                'Type' => 'dropdown',
                'Options' => Rules::clientFieldOptions('tckn'),
                'Description' => 'Bireysel müşterilerin 11 haneli TCKN bilgisi buradan okunur (WHMCS özel alanlarından çekilir).',
            ],
            'vknField' => [
                'FriendlyName' => 'VKN (Vergi Numarası) özel alanı',
                'Type' => 'dropdown',
                'Options' => Rules::clientFieldOptions('vkn'),
                'Description' => 'Kurumsal müşterilerin 10 haneli VKN bilgisi buradan okunur (WHMCS özel alanlarından çekilir).',
            ],
            'taxField' => [
                'FriendlyName' => 'Birleşik TCKN / VKN alanı (yedek)',
                'Type' => 'text',
                'Size' => '40',
                'Default' => 'TC Kimlik / Vergi No',
                'Description' => 'Eski kurulumlarla uyumluluk için. TCKN/VKN seçilmemişse okunur; o da boşsa WHMCS Tax ID kullanılır.',
            ],
            'taxOfficeField' => [
                'FriendlyName' => 'Vergi dairesi özel alanı',
                'Type' => 'dropdown',
                'Options' => Rules::clientFieldOptions('tax_office'),
                'Description' => 'Kurumsal müşteriler için vergi dairesi özel alanı (WHMCS özel alanlarından çekilir).',
            ],
            'invoiceScenario' => [
                'FriendlyName' => 'e-Fatura Senaryosu',
                'Type' => 'dropdown',
                'Options' => [
                    '' => 'Otomatik / Panel varsayılanı',
                    'TEMELFATURA' => 'Temel Fatura (TEMELFATURA)',
                    'TICARIFATURA' => 'Ticari Fatura (TICARIFATURA)',
                    'EARSIVFATURA' => 'e-Arşiv Fatura (EARSIVFATURA)',
                ],
                'Description' => 'Aktarılan faturalar için kullanılacak e-Fatura senaryosu.',
            ],
            'formalizeInvoices' => [
                'FriendlyName' => 'Faturaları Resmileştir',
                'Type' => 'yesno',
                'Description' => 'Aktarılan faturaların otomatik onaylanıp imzalanmasını ister. Panelde entegrasyonun Resmileştirme isteğini kabul et ayarı ve otomatik onay politikası da açık olmalıdır.',
            ],
            'ignoredPaymentMethods' => [
                'FriendlyName' => 'Ödeme Yöntemlerini Yoksay',
                'Type' => 'text',
                'Size' => '60',
                'Description' => 'Virgülle ayırın (ör. banktransfer, credit). Çoklu seçim/ekleme için Modül › Ayarlar sekmesini kullanın.',
            ],
            'acceptedPaymentMethods' => [
                'FriendlyName' => 'Kabul Edilen Ödeme Yöntemleri',
                'Type' => 'text',
                'Size' => '60',
                'Description' => 'Boşsa yoksayılanlar dışındaki tüm yöntemler; doluysa yalnızca listedekiler gönderilir (çoklu ekleme).',
            ],
            'tagRules' => [
                'FriendlyName' => 'Etiketleme Kuralları (JSON)',
                'Type' => 'textarea',
                'Rows' => '3',
                'Default' => '[]',
                'Description' => 'Modül › Ayarlar sekmesindeki "+ Kural Ekle" arayüzünden görsel olarak yönetebilirsiniz.',
            ],
            'sendImmediately' => [
                'FriendlyName' => 'Ödeme anında gönder',
                'Type' => 'yesno',
                'Default' => 'yes',
                'Description' => 'Açıksa fatura ödendiği anda gönderilir; kapalıysa yalnızca WHMCS cron\'unda gönderilir.',
            ],
            'startDate' => [
                'FriendlyName' => 'Geçmiş faturalar için başlangıç tarihi',
                'Type' => 'text',
                'Size' => '12',
                'Description' => 'İsteğe bağlı, YYYY-AA-GG. Doluysa bu tarihten sonra ödenmiş eski faturalar da cron ile kuyruğa alınır. Boşsa yalnızca yeni ödemeler gönderilir.',
            ],
            'storeName' => [
                'FriendlyName' => 'Satış sitesi adı',
                'Type' => 'text',
                'Size' => '45',
                'Description' => 'Fatura notunda görünür. Boşsa WHMCS firma adı kullanılır.',
            ],
            'storeUrl' => [
                'FriendlyName' => 'Satış sitesi adresi',
                'Type' => 'text',
                'Size' => '60',
                'Description' => 'Fatura notunda görünür. Boşsa WHMCS sistem adresi kullanılır.',
            ],
            'tryRates' => [
                'FriendlyName' => 'Döviz → TL kurları',
                'Type' => 'text',
                'Size' => '50',
                'Description' => 'Döviz faturaları TL\'ye çevrilerek gönderilir. Örn. USD=41.25 EUR=48.10 (ondalık ayırıcı nokta, girişler boşlukla ayrılır).',
            ],
        ],
    ];
}

function gibframework_activate(): array
{
    try {
        $version = (string) Setting::getValue('Version');
        if (!preg_match('/^(\d+\.\d+\.\d+)/', $version, $match) || version_compare($match[1], '8.0.0', '<')
            || PHP_VERSION_ID < 80100 || !extension_loaded('curl')) {
            return ['status' => 'error', 'description' => 'WHMCS 8.0+, PHP 8.1+ ve cURL eklentisi gerekli.'];
        }
        Queue::install();
        return ['status' => 'success', 'description' => 'Modül hazır. Ayarlara paneldeki gelen adresi ve imza anahtarını girip otomatik aktarımı açın.'];
    } catch (Throwable) {
        return ['status' => 'error', 'description' => 'WHMCS veritabanında modül tabloları oluşturulamadı.'];
    }
}

function gibframework_upgrade(array $vars): void
{
    if (version_compare((string) ($vars['version'] ?? '0'), GIBFRAMEWORK_MODULE_VERSION, '<')) {
        Queue::upgrade();
    }
}

function gibframework_deactivate(): array
{
    return ['status' => 'success', 'description' => 'Aktarım durduruldu. Kuyruk ve fatura eşleştirmeleri saklandı.'];
}

function gibframework_output(array $vars): void
{
    require __DIR__ . '/lib/dashboard.php';
}
