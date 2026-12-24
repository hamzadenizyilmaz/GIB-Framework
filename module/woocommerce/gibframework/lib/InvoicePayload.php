<?php

namespace GibFramework\WooCommerce;

defined('ABSPATH') || exit;

/**
 * WooCommerce siparişini (WC_Order — HPOS ve klasik uyumlu) GIB Framework'ün
 * genel webhook JSON şemasına (/v3/api/hooks/{id}) dönüştürür.
 * Dövizli siparişlerde TL çevrimi yapar (birim fiyat 4 ondalık korunur), KDV/indirim/tutar mutabakatını doğrular.
 */
final class InvoicePayload
{
    private const VAT_RATES = [0, 1, 8, 10, 18, 20];

    private const TR_PROVINCES = [
        'TR01' => 'Adana', 'TR02' => 'Adıyaman', 'TR03' => 'Afyonkarahisar', 'TR04' => 'Ağrı',
        'TR05' => 'Amasya', 'TR06' => 'Ankara', 'TR07' => 'Antalya', 'TR08' => 'Artvin',
        'TR09' => 'Aydın', 'TR10' => 'Balıkesir', 'TR11' => 'Bilecik', 'TR12' => 'Bingöl',
        'TR13' => 'Bitlis', 'TR14' => 'Bolu', 'TR15' => 'Burdur', 'TR16' => 'Bursa',
        'TR17' => 'Çanakkale', 'TR18' => 'Çankırı', 'TR19' => 'Çorum', 'TR20' => 'Denizli',
        'TR21' => 'Diyarbakır', 'TR22' => 'Edirne', 'TR23' => 'Elazığ', 'TR24' => 'Erzincan',
        'TR25' => 'Erzurum', 'TR26' => 'Eskişehir', 'TR27' => 'Gaziantep', 'TR28' => 'Giresun',
        'TR29' => 'Gümüşhane', 'TR30' => 'Hakkari', 'TR31' => 'Hatay', 'TR32' => 'Isparta',
        'TR33' => 'Mersin', 'TR34' => 'İstanbul', 'TR35' => 'İzmir', 'TR36' => 'Kars',
        'TR37' => 'Kastamonu', 'TR38' => 'Kayseri', 'TR39' => 'Kırklareli', 'TR40' => 'Kırşehir',
        'TR41' => 'Kocaeli', 'TR42' => 'Konya', 'TR43' => 'Kütahya', 'TR44' => 'Malatya',
        'TR45' => 'Manisa', 'TR46' => 'Kahramanmaraş', 'TR47' => 'Mardin', 'TR48' => 'Muğla',
        'TR49' => 'Muş', 'TR50' => 'Nevşehir', 'TR51' => 'Niğde', 'TR52' => 'Ordu',
        'TR53' => 'Rize', 'TR54' => 'Sakarya', 'TR55' => 'Samsun', 'TR56' => 'Siirt',
        'TR57' => 'Sinop', 'TR58' => 'Sivas', 'TR59' => 'Tekirdağ', 'TR60' => 'Tokat',
        'TR61' => 'Trabzon', 'TR62' => 'Tunceli', 'TR63' => 'Şanlıurfa', 'TR64' => 'Uşak',
        'TR65' => 'Van', 'TR66' => 'Yozgat', 'TR67' => 'Zonguldak', 'TR68' => 'Aksaray',
        'TR69' => 'Bayburt', 'TR70' => 'Karaman', 'TR71' => 'Kırıkkale', 'TR72' => 'Batman',
        'TR73' => 'Şırnak', 'TR74' => 'Bartın', 'TR75' => 'Ardahan', 'TR76' => 'Iğdır',
        'TR77' => 'Yalova', 'TR78' => 'Karabük', 'TR79' => 'Kilis', 'TR80' => 'Osmaniye',
        'TR81' => 'Düzce',
    ];

    public static function externalId(int $orderId): string
    {
        return 'woo-' . $orderId;
    }

    public static function netTotal(\WC_Order $order): float
    {
        $total = (float) $order->get_total();
        $refunded = (float) $order->get_total_refunded();
        return round(max(0.0, $total - $refunded), 2);
    }

    public static function isEligible(\WC_Order $order): bool
    {
        $status = strtolower(trim((string) $order->get_status()));
        if (in_array($status, ['cancelled', 'refunded', 'failed', 'trash', 'auto-draft', 'checkout-draft'], true)) {
            return false;
        }
        $paid = $order->is_paid() || in_array($status, ['processing', 'completed'], true);
        return $paid && self::netTotal($order) > 0;
    }

    public static function create(\WC_Order $order, string $currency, ?float $rate, array $settings): array
    {
        if (!self::isEligible($order)) {
            throw new DeliveryException('WOO_ORDER_MISSING', false, 0, 'Sipariş ödenmiş/uygun durumda değil.');
        }

        $currency = strtoupper(trim($currency));
        $currency = $currency === 'TL' ? 'TRY' : $currency;
        if (!preg_match('/^[A-Z]{3}$/', $currency)) {
            throw new DeliveryException('INVOICE_CURRENCY');
        }
        if ($currency !== 'TRY' && ($rate === null || $rate <= 0)) {
            throw new DeliveryException('INVOICE_EXCHANGE_RATE', false, 0, $currency . ' siparişi için eklenti ayarlarında TL kuru yok.');
        }

        $vknRaw = self::readOrderMeta($order, (string) ($settings['vknField'] ?? ''), [
            '_billing_vkn', '_billing_vergi_no', '_billing_vergi_numarasi', '_billing_tax_no', '_billing_tax_number', '_billing_tax_id', '_wc_other/gib/vkn',
        ]);
        $tcknRaw = self::readOrderMeta($order, (string) ($settings['tcknField'] ?? ''), [
            '_billing_tckn', '_billing_tc', '_billing_tc_no', '_billing_tc_number', '_billing_identity_number', '_billing_kimlik_no', '_wc_other/gib/tckn',
        ]);
        $vknDigits = preg_replace('/\D+/', '', $vknRaw) ?? '';
        $tcknDigits = preg_replace('/\D+/', '', $tcknRaw) ?? '';

        $digits = '';
        if (strlen($vknDigits) === 10) {
            $digits = $vknDigits;
        } elseif (strlen($tcknDigits) === 11) {
            $digits = $tcknDigits;
        } elseif (strlen($vknDigits) === 11) {
            $digits = $vknDigits;
        } elseif (strlen($tcknDigits) === 10) {
            $digits = $tcknDigits;
        } elseif (trim((string) ($settings['taxIdField'] ?? '')) !== '') {
            $legacyRaw = self::readOrderMeta($order, (string) $settings['taxIdField'], []);
            $digits = preg_replace('/\D+/', '', $legacyRaw) ?? '';
        }

        if ($digits === '' && ($vknDigits !== '' || $tcknDigits !== '')) {
            $bad = $vknDigits !== '' ? $vknDigits : $tcknDigits;
            throw new DeliveryException('CUSTOMER_TAX_ID', false, 0, 'Müşterinin TCKN/VKN değeri 10 veya 11 haneli değil (' . $bad . ').');
        }
        if ($digits !== '' && strlen($digits) !== 10 && strlen($digits) !== 11) {
            throw new DeliveryException('CUSTOMER_TAX_ID', false, 0, 'Müşterinin TCKN/VKN değeri 10 veya 11 haneli değil (' . $digits . ').');
        }
        $taxId = $digits !== '' ? $digits : '11111111111';
        $corporate = strlen($taxId) === 10;

        $firstName = self::text((string) $order->get_billing_first_name(), 100);
        $lastName = self::text((string) $order->get_billing_last_name(), 100);
        $name = self::text(trim($firstName . ' ' . $lastName), 200);
        $company = self::text((string) $order->get_billing_company(), 250);
        if (($corporate && $company === '' && $name === '') || (!$corporate && $name === '' && $company === '')) {
            throw new DeliveryException('CUSTOMER_BILLING_DETAILS', false, 0, 'Sipariş fatura alıcısının adı veya firma unvanı boş.');
        }

        $taxOffice = self::readOrderMeta($order, (string) ($settings['taxOfficeField'] ?? ''), [
            '_billing_vergi_dairesi', '_billing_tax_office', '_billing_vd', '_wc_other/gib/tax_office',
        ]);

        $rawCountry = strtoupper(self::text((string) $order->get_billing_country(), 10) ?: 'TR');
        $rawState = self::text((string) $order->get_billing_state(), 100);
        $rawCity = self::text((string) $order->get_billing_city(), 100);
        [$city, $district] = self::resolveCityAndDistrict($rawCountry, $rawState, $rawCity);

        $orderId = (int) $order->get_id();
        $orderNumber = self::text((string) $order->get_order_number(), 50);
        if ($orderNumber === '') {
            $orderNumber = (string) $orderId;
        }

        $netTotal = self::netTotal($order);
        $lines = self::lines($order, $netTotal);
        if ($lines === []) {
            throw new DeliveryException('INVOICE_LINES_EMPTY', false, 0, 'Siparişte faturalanacak ürün veya hizmet satırı bulunamadı.');
        }

        if ((float) $order->get_total_refunded() > 0) {
            $payable = 0.0;
            foreach ($lines as $line) {
                $base = round($line['unitPrice'] * $line['quantity'] - $line['discount'], 2);
                $payable += $base + round($base * $line['vatRate'] / 100, 2);
            }
            if (round($payable, 2) !== $netTotal) {
                throw new DeliveryException('REFUND_ALLOCATION_REQUIRED', false, 0,
                    'Sipariş iadesi satırlarla uyuşmuyor. İade tutarını ve vergisini ilgili satırlara dağıtın.');
            }
        }

        $notes = ['Hesap türü: ' . ($corporate ? 'Şirket (VKN)' : 'Şahıs (TCKN)')];
        $store = self::text($settings['storeName'] ?? '', 100) ?: self::text(Config::siteName(), 100);
        $website = self::text($settings['storeUrl'] ?? '', 180) ?: self::text(Config::siteUrl(), 180);
        if ($store !== '') {
            $notes[] = 'Satış sitesi: ' . $store;
        }
        if ($website !== '' && filter_var($website, FILTER_VALIDATE_URL) && preg_match('~^https?://~i', $website)
            && !array_intersect(['user', 'pass', 'query', 'fragment'], array_keys(parse_url($website) ?: []))) {
            $notes[] = 'Site adresi: ' . $website;
        }
        $datePaid = $order->get_date_paid();
        if ($datePaid instanceof \WC_DateTime) {
            $notes[] = 'Ödeme tarihi: ' . $datePaid->date('Y-m-d');
        } elseif ($order->get_date_created() instanceof \WC_DateTime) {
            $notes[] = 'Sipariş tarihi: ' . $order->get_date_created()->date('Y-m-d');
        }
        $pmethod = self::text((string) $order->get_payment_method(), 60);
        $pmTitle = self::text(strip_tags((string) $order->get_payment_method_title()), 80);
        if ($pmTitle !== '' || $pmethod !== '') {
            $notes[] = 'Ödeme yöntemi: ' . ($pmTitle !== '' ? $pmTitle : $pmethod);
        }

        if ($currency !== 'TRY') {
            $notes[] = sprintf(
                'Döviz: %s · Kur: %s TL · WooCommerce tutarı: %s %s',
                $currency,
                rtrim(rtrim(number_format((float) $rate, 6, ',', ''), '0'), ','),
                number_format($netTotal, 2, ',', '.'),
                $currency
            );
            foreach ($lines as &$line) {
                $line['unitPrice'] = round($line['unitPrice'] * (float) $rate, 4);
                $line['discount'] = round($line['discount'] * (float) $rate, 2);
            }
            unset($line);
        }

        $normalizedCountry = in_array($rawCountry, ['', 'TR', 'TURKEY', 'TÜRKIYE', 'TÜRKİYE'], true) ? 'TR' : $rawCountry;
        $orderLocale = (string) $order->get_meta('wpml_language', true);
        if ($orderLocale === '' && function_exists('determine_locale')) {
            $orderLocale = (string) determine_locale();
        }
        if (strpos($orderLocale, '_') !== false) {
            $parts = explode('_', $orderLocale);
            $orderLocale = (string) $parts[0];
        }

        $scenario = strtoupper(trim((string) ($settings['invoiceScenario'] ?? '')));
        $formalize = ($settings['formalizeInvoices'] ?? 'off') === 'on';
        $tags = Config::evaluateTags(
            $normalizedCountry,
            $orderLocale,
            $currency,
            $pmethod,
            $settings
        );

        $address = trim(implode(' ', array_filter([
            self::text((string) $order->get_billing_address_1(), 180),
            self::text((string) $order->get_billing_address_2(), 120),
        ])));

        $body = [
            'event' => 'invoice.paid',
            'externalId' => self::externalId($orderId),
            'orderNumber' => $orderNumber,
            'currency' => 'TRY',
            'pricesIncludeTax' => false,
            'expectedTotal' => round($netTotal * ($currency === 'TRY' ? 1.0 : (float) $rate), 2),
            'customer' => [
                'taxId' => $taxId,
                'name' => $name !== '' ? $name : $company,
                'company' => $company,
                'taxOffice' => self::text($taxOffice, 100),
                'email' => self::text((string) $order->get_billing_email(), 200),
                'phone' => self::text((string) $order->get_billing_phone(), 30),
                'address' => self::text($address, 250),
                'district' => $district,
                'city' => $city,
                'postalCode' => self::text((string) $order->get_billing_postcode(), 20),
                'country' => $normalizedCountry,
            ],
            'lines' => $lines,
            'notes' => $notes,
        ];

        if (in_array($scenario, ['TEMELFATURA', 'TICARIFATURA', 'EARSIVFATURA'], true)) {
            $body['scenario'] = $scenario;
        }
        if ($formalize) {
            $body['formalize'] = true;
        }
        if ($tags !== []) {
            $body['tags'] = $tags;
        }

        return $body;
    }

    /** @return list<array<string, mixed>> */
    private static function lines(\WC_Order $order, float $netTotal): array
    {
        $lines = [];
        $hasOrderRefund = (float) $order->get_total_refunded() > 0;

        foreach ($order->get_items() as $itemId => $item) {
            if (!($item instanceof \WC_Order_Item_Product)) {
                continue;
            }
            $origQty = (float) $item->get_quantity();
            $refQty = $hasOrderRefund ? abs((float) $order->get_qty_refunded_for_item($itemId, 'line_item')) : 0.0;
            $qty = round(max(0.0, $origQty - $refQty), 4);
            if ($qty <= 0) {
                $qty = $origQty > 0 ? $origQty : 1.0;
            }

            $subtotal = (float) $item->get_subtotal();
            $total = (float) $item->get_total();
            $refTotal = $hasOrderRefund ? abs((float) $order->get_total_refunded_for_item($itemId, 'line_item')) : 0.0;
            $refTax = $hasOrderRefund ? abs((float) $order->get_tax_refunded_for_item($itemId, 'line_item')) : 0.0;
            $netTax = max(0.0, (float) $item->get_total_tax() - $refTax);

            if ($hasOrderRefund && ($refQty > 0 || $refTotal > 0)) {
                $netLine = round(max(0.0, $total - $refTotal), 4);
                if ($netLine <= 0 && $netTax <= 0) {
                    continue;
                }
                $unitPrice = round($netLine / $qty, 4);
                $discount = 0.0;
            } else {
                if ($origQty <= 0) {
                    continue;
                }
                $grossBeforeDiscount = max($subtotal, $total);
                $unitPrice = round($grossBeforeDiscount / $origQty, 4);
                $discount = round(max(0.0, $grossBeforeDiscount - $total), 2);
                $netLine = max(0.0, $unitPrice * $origQty - $discount);
                $qty = $origQty;
            }

            $vatRate = $netLine > 0 ? self::snapVat($netTax / $netLine * 100) : self::defaultVatRate();
            $lines[] = [
                'name' => self::text((string) $item->get_name(), 250) ?: 'Ürün',
                'quantity' => $qty,
                'unitPrice' => $unitPrice,
                'vatRate' => $vatRate,
                'discount' => $discount,
                'unitCode' => 'C62',
            ];
        }

        foreach ($order->get_items('shipping') as $shipId => $ship) {
            $refShip = $hasOrderRefund ? abs((float) $order->get_total_refunded_for_item($shipId, 'shipping')) : 0.0;
            $refShipTax = $hasOrderRefund ? abs((float) $order->get_tax_refunded_for_item($shipId, 'shipping')) : 0.0;
            $shipTotal = round(max(0.0, (float) $ship->get_total() - $refShip), 4);
            $shipTax = max(0.0, (float) $ship->get_total_tax() - $refShipTax);
            if ($shipTotal <= 0 && $shipTax <= 0) {
                continue;
            }
            $lines[] = [
                'name' => self::text((string) $ship->get_name(), 250) ?: 'Kargo',
                'quantity' => 1,
                'unitPrice' => $shipTotal,
                'vatRate' => $shipTotal > 0 ? self::snapVat($shipTax / $shipTotal * 100) : 0,
                'discount' => 0,
                'unitCode' => 'C62',
            ];
        }

        $negFeeDiscount = 0.0;
        foreach ($order->get_items('fee') as $feeId => $fee) {
            $refFee = $hasOrderRefund ? abs((float) $order->get_total_refunded_for_item($feeId, 'fee')) : 0.0;
            $refFeeTax = $hasOrderRefund ? abs((float) $order->get_tax_refunded_for_item($feeId, 'fee')) : 0.0;
            $feeTotal = round((float) $fee->get_total() - ($fee->get_total() >= 0 ? $refFee : -$refFee), 4);
            $feeTax = max(0.0, (float) $fee->get_total_tax() - $refFeeTax);
            if ($feeTotal < 0) {
                $negFeeDiscount += abs($feeTotal);
                continue;
            }
            if ($feeTotal == 0.0 && $feeTax <= 0) {
                continue;
            }
            $lines[] = [
                'name' => self::text((string) $fee->get_name(), 250) ?: 'Ek Hizmet',
                'quantity' => 1,
                'unitPrice' => $feeTotal,
                'vatRate' => $feeTotal > 0 ? self::snapVat($feeTax / $feeTotal * 100) : 0,
                'discount' => 0,
                'unitCode' => 'C62',
            ];
        }

        // Eksi tutarlı fee (özel eklenti indirimi) varsa net pozitif satıra indirim olarak yansıt
        if ($negFeeDiscount > 0 && $lines !== []) {
            $remaining = round($negFeeDiscount, 2);
            foreach ($lines as $idx => &$line) {
                if ($remaining <= 0) {
                    break;
                }
                $available = round(max(0.0, $line['unitPrice'] * $line['quantity'] - $line['discount']), 2);
                if ($available <= 0) {
                    continue;
                }
                $take = min($available, $remaining);
                $line['discount'] = round($line['discount'] + $take, 2);
                $remaining = round($remaining - $take, 2);
            }
            unset($line);
        }

        if ($lines === [] && $netTotal > 0) {
            $orderTax = max(0.0, (float) $order->get_total_tax() - (float) $order->get_tax_refunded());
            $base = max(0.01, round($netTotal - $orderTax, 2));
            $lines[] = [
                'name' => 'Sipariş #' . ($order->get_order_number() ?: $order->get_id()),
                'quantity' => 1,
                'unitPrice' => $base,
                'vatRate' => $base > 0 ? self::snapVat($orderTax / $base * 100) : self::defaultVatRate(),
                'discount' => 0,
                'unitCode' => 'C62',
            ];
        }

        return $lines;
    }

    /** @return array{0: string, 1: string} */
    private static function resolveCityAndDistrict(string $country, string $state, string $city): array
    {
        if ($country === 'TR') {
            $stateUpper = strtoupper($state);
            $resolvedProvince = '';
            if (isset(self::TR_PROVINCES[$stateUpper])) {
                $resolvedProvince = self::TR_PROVINCES[$stateUpper];
            } elseif (function_exists('WC') && WC() && isset(WC()->countries)) {
                $states = WC()->countries->get_states('TR');
                if (is_array($states) && isset($states[$stateUpper])) {
                    $resolvedProvince = self::text((string) $states[$stateUpper], 100);
                } elseif (is_array($states) && isset($states[$state])) {
                    $resolvedProvince = self::text((string) $states[$state], 100);
                }
            }
            if ($resolvedProvince === '' && $state !== '' && !preg_match('/^TR\d+$/i', $state)) {
                $resolvedProvince = $state;
            }
            if ($resolvedProvince !== '') {
                return [$resolvedProvince, $city];
            }
            return [$city, ''];
        }

        $province = $city !== '' ? $city : $state;
        $district = ($city !== '' && $state !== '' && strcasecmp($city, $state) !== 0) ? $state : '';
        return [$province, $district];
    }

    private static function readOrderMeta(\WC_Order $order, string $configured, array $fallbacks): string
    {
        $keys = [];
        if (trim($configured) !== '') {
            $cfg = trim($configured);
            $keys[] = $cfg;
            if (strpos($cfg, '_') === 0) {
                $keys[] = substr($cfg, 1);
            } else {
                $keys[] = '_' . $cfg;
            }
        }
        foreach ($fallbacks as $fb) {
            $keys[] = $fb;
            if (strpos($fb, '_') === 0) {
                $keys[] = substr($fb, 1);
            }
        }
        $keys = array_values(array_unique(array_filter($keys)));

        $userId = (int) $order->get_customer_id();
        foreach ($keys as $key) {
            $val = $order->get_meta($key, true);
            if (is_scalar($val) && trim((string) $val) !== '') {
                return trim((string) $val);
            }
        }
        if ($userId > 0 && function_exists('get_user_meta')) {
            foreach ($keys as $key) {
                $uval = get_user_meta($userId, $key, true);
                if (is_scalar($uval) && trim((string) $uval) !== '') {
                    return trim((string) $uval);
                }
            }
        }
        return '';
    }

    private static function snapVat(float $rate): int
    {
        $best = 20;
        $bestDiff = INF;
        foreach (self::VAT_RATES as $allowed) {
            $diff = abs($allowed - $rate);
            if ($diff < $bestDiff) {
                $bestDiff = $diff;
                $best = $allowed;
            }
        }
        if ($bestDiff > 0.05) {
            throw new DeliveryException('VAT_RATE_UNSUPPORTED', false, 0,
                'Hesaplanan KDV oranı desteklenmiyor. Vergi oranını ve satır tutarlarını kontrol edin.');
        }
        return $best;
    }

    private static function defaultVatRate(): int
    {
        return 20;
    }

    public static function text(string $value, int $limit): string
    {
        $clean = trim(preg_replace('/\s+/u', ' ', strip_tags($value)) ?? '');
        if ($clean === '') {
            return '';
        }
        if (function_exists('mb_substr')) {
            return mb_substr($clean, 0, $limit, 'UTF-8');
        }
        return substr($clean, 0, $limit);
    }
}
