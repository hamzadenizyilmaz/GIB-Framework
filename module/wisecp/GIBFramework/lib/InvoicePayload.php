<?php

namespace GibFramework\Wisecp;

defined('CORE_FOLDER') || defined('COREMIO') || defined('ROOTDIR') || exit;

/**
 * WISECP faturasını (Invoices/GetInvoice) GIB Framework'ün genel webhook JSON şemasına dönüştürür.
 * Dövizli faturalarda TL çevrimi yapar (birim fiyat 4 ondalık korunur), KDV/indirim/tutar mutabakatını doğrular.
 */
final class InvoicePayload
{
    private const VAT_RATES = [0, 1, 8, 10, 18, 20];

    public static function externalId(int $invoiceId): string
    {
        return 'wisecp-' . $invoiceId;
    }

    public static function isEligible(array $invoice): bool
    {
        return ($invoice['status'] ?? '') === 'paid' && is_numeric($invoice['total'] ?? null) && (float) $invoice['total'] > 0;
    }

    public static function create(array $invoice, string $currency, ?float $rate, array $settings): array
    {
        if (!self::isEligible($invoice)) {
            throw new DeliveryException('WISECP_INVOICE_RESPONSE');
        }
        $currency = strtoupper(trim($currency));
        $currency = $currency === 'TL' ? 'TRY' : $currency;
        if (!preg_match('/^[A-Z]{3}$/', $currency)) {
            throw new DeliveryException('INVOICE_CURRENCY');
        }
        if ($currency !== 'TRY' && ($rate === null || $rate <= 0)) {
            throw new DeliveryException('INVOICE_EXCHANGE_RATE', false, 0, $currency . ' faturası için modül ayarlarında TL kuru yok.');
        }

        $user = $invoice['user_data'] ?? [];
        if (is_string($user)) {
            $user = json_decode($user, true) ?: [];
        }
        if (!is_array($user)) {
            $user = [];
        }
        $address = $user['address'] ?? [];
        if (is_string($address)) {
            $address = json_decode($address, true) ?: ['address' => $address];
        }
        if (!is_array($address)) {
            $address = [];
        }

        $vknRaw = self::readUserTax($user, (string) ($settings['vknField'] ?? ''), ['company_tax_number', 'tax_number', 'vkn', 'vergi_no']);
        $tcknRaw = self::readUserTax($user, (string) ($settings['tcknField'] ?? ''), ['identity', 'identity_number', 'tckn', 'tc_no']);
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
            $legacyRaw = self::readUserTax($user, (string) $settings['taxIdField'], ['company_tax_number', 'tax_number', 'identity', 'identity_number']);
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

        $firstName = self::pick($user, ['name']);
        $surname = self::pick($user, ['surname']);
        $name = self::text(self::pick($user, ['full_name'], trim($firstName . ' ' . $surname)), 200);
        $company = self::text(self::pick($user, ['company_name']), 250);
        if (($corporate && $company === '' && $name === '') || (!$corporate && $name === '' && $company === '')) {
            throw new DeliveryException('CUSTOMER_BILLING_DETAILS', false, 0, 'Fatura alıcısının adı veya firma adı boş.');
        }

        $taxOffice = self::readUserTax($user, (string) ($settings['taxOfficeField'] ?? ''), ['company_tax_office', 'tax_office']);
        $city = self::text(self::pick($address, ['city']), 100);
        $district = self::text(self::pick($address, ['counti', 'district']), 100);
        $country = strtoupper(self::text(self::pick($address, ['country_code', 'country'], 'TR'), 100));

        $invoiceId = (int) ($invoice['id'] ?? 0);
        $orderNumber = self::text(self::pick($invoice, ['number', 'id']), 50);
        if ($orderNumber === '') {
            $orderNumber = (string) $invoiceId;
        }

        [$lines, $inclusive] = self::lines($invoice);

        $notes = ['Hesap türü: ' . ($corporate ? 'Şirket (VKN)' : 'Şahıs (TCKN)')];
        $store = self::text($settings['storeName'] ?? '', 100) ?: self::text(Config::companyName(), 100);
        $website = self::text($settings['storeUrl'] ?? '', 180) ?: self::text(Config::systemUrl(), 180);
        if ($store !== '') {
            $notes[] = 'Satış sitesi: ' . $store;
        }
        if ($website !== '' && filter_var($website, FILTER_VALIDATE_URL) && preg_match('~^https?://~i', $website)
            && !array_intersect(['user', 'pass', 'query', 'fragment'], array_keys(parse_url($website) ?: []))) {
            $notes[] = 'Site adresi: ' . $website;
        }
        $paidDate = (string) ($invoice['datepaid'] ?? $invoice['pmethod_date'] ?? '');
        if (preg_match('/^\d{4}-\d{2}-\d{2}/', $paidDate, $paid) && $paid[0] !== '0000-00-00') {
            $notes[] = 'Ödeme tarihi: ' . $paid[0];
        }
        $pmethod = self::text($invoice['pmethod'] ?? '', 60);
        if ($pmethod !== '') {
            $notes[] = 'Ödeme yöntemi: ' . $pmethod;
        }

        $totalRaw = (float) $invoice['total'];
        if ($currency !== 'TRY') {
            $notes[] = sprintf(
                'Döviz: %s · Kur: %s TL · WISECP tutarı: %s %s',
                $currency,
                rtrim(rtrim(number_format((float) $rate, 6, ',', ''), '0'), ','),
                number_format($totalRaw, 2, ',', '.'),
                $currency
            );
            foreach ($lines as &$line) {
                $line['unitPrice'] = round($line['unitPrice'] * (float) $rate, 4);
                $line['discount'] = round($line['discount'] * (float) $rate, 2);
            }
            unset($line);
        }

        $normalizedCountry = in_array($country, ['', 'TR', 'TURKEY', 'TÜRKIYE', 'TÜRKİYE'], true) ? 'TR' : $country;
        $scenario = strtoupper(trim((string) ($settings['invoiceScenario'] ?? '')));
        $formalize = ($settings['formalizeInvoices'] ?? 'off') === 'on';
        $tags = Config::evaluateTags(
            $normalizedCountry,
            (string) ($user['lang'] ?? ($invoice['lang'] ?? '')),
            $currency,
            $pmethod,
            $settings
        );

        $body = [
            'event' => 'invoice.paid',
            'externalId' => self::externalId($invoiceId),
            'orderNumber' => $orderNumber,
            'currency' => 'TRY',
            'pricesIncludeTax' => $inclusive,
            'expectedTotal' => round($totalRaw * ($currency === 'TRY' ? 1.0 : (float) $rate), 2),
            'customer' => [
                'taxId' => $taxId,
                'name' => $name !== '' ? $name : $company,
                'company' => $company,
                'taxOffice' => self::text($taxOffice, 100),
                'email' => self::text(self::pick($user, ['email']), 200),
                'phone' => self::text(self::pick($user, ['gsm', 'phone', 'landline_phone']), 30),
                'address' => self::text(self::pick($address, ['address']), 250),
                'district' => $district,
                'city' => $city,
                'postalCode' => self::text(self::pick($address, ['zipcode', 'postcode']), 10),
                'country' => $normalizedCountry,
                'accountType' => $corporate ? 'Corporate' : 'Individual',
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

    /** @return array{0: list<array>, 1: bool} */
    private static function lines(array $invoice): array
    {
        $inclusive = ($invoice['taxation_type'] ?? '') === 'inclusive';
        $invoiceRate = (float) ($invoice['tax_rate'] ?? 0);
        $lines = [];
        $gross = 0.0;

        foreach (($invoice['items'] ?? []) as $item) {
            if (!is_array($item)) {
                continue;
            }
            $quantity = (float) ($item['quantity'] ?? 0);
            $amount = (float) ($item['amount'] ?? 0);
            $total = $item['total_amount'] ?? null;
            if ($quantity <= 0 || $amount < 0 || !is_numeric($total) || (float) $total < 0
                || (float) $total > $quantity * $amount + 0.005) {
                throw new DeliveryException('INVOICE_AMOUNT_INVALID');
            }
            if ((float) ($item['additional_tax_total'] ?? 0) != 0.0) {
                throw new DeliveryException('INVOICE_SECOND_TAX', false, 0, 'Ek vergi (additional_tax_total) içeren faturalar desteklenmiyor.');
            }
            $rate = (float) ($item['tax_rate'] ?? -1);
            $rate = !empty($item['tax_exempt']) || !empty($invoice['taxfree']) ? 0.0 : ($rate === -1.0 ? $invoiceRate : $rate);
            $vat = (int) round($rate);
            if (!in_array($vat, self::VAT_RATES, true) || abs($rate - $vat) > 0.001) {
                throw new DeliveryException('INVOICE_VAT_RATE', false, 0, 'KDV oranı %' . $rate . ' desteklenmiyor (0, 1, 8, 10, 18, 20).');
            }

            $lineTotal = (float) $total;
            if ($lineTotal == 0.0 && $amount == 0.0) {
                continue;
            }
            $name = self::text($item['description'] ?? '', 250);
            $gross += $inclusive ? $lineTotal : $lineTotal + round($lineTotal * $rate / 100.0, 2);
            $lines[] = [
                'name' => $name === '' ? 'Hizmet' : $name,
                'quantity' => $quantity,
                'unitPrice' => $amount,
                'discount' => max(0.0, round($quantity * $amount - $lineTotal, 2)),
                'vatRate' => $rate,
            ];
        }

        if ($lines === [] || $gross <= 0 || abs($gross - (float) $invoice['total']) >= max(0.02, 0.005 * count($lines))) {
            throw new DeliveryException('INVOICE_TOTAL_MISMATCH', false, 0, 'WISECP satır toplamı ile fatura toplamı uyuşmuyor.');
        }

        return [$lines, $inclusive];
    }

    private static function readUserTax(array $user, string $customKey, array $fallbacks): string
    {
        $customKey = trim($customKey);
        if ($customKey !== '') {
            if (isset($user[$customKey]) && !is_array($user[$customKey]) && trim((string) $user[$customKey]) !== '') {
                return trim((string) $user[$customKey]);
            }
            $customFields = is_array($user['custom_fields'] ?? null) ? $user['custom_fields'] : [];
            if (isset($customFields[$customKey]) && !is_array($customFields[$customKey]) && trim((string) $customFields[$customKey]) !== '') {
                return trim((string) $customFields[$customKey]);
            }
            if (preg_match('/^cf:([0-9]+)$/D', $customKey, $m)) {
                $cid = $m[1];
                foreach ([$cid, (int) $cid, 'cf_' . $cid, 'custom_field_' . $cid, 'field_' . $cid] as $candidate) {
                    if (isset($customFields[$candidate]) && !is_array($customFields[$candidate]) && trim((string) $customFields[$candidate]) !== '') {
                        return trim((string) $customFields[$candidate]);
                    }
                    if (isset($user[$candidate]) && !is_array($user[$candidate]) && trim((string) $user[$candidate]) !== '') {
                        return trim((string) $user[$candidate]);
                    }
                }
            }
        }
        return trim((string) self::pick($user, $fallbacks));
    }

    private static function pick(array $source, array $keys, string $default = ''): string
    {
        foreach ($keys as $key) {
            if (isset($source[$key]) && $source[$key] !== '' && !is_array($source[$key])) {
                return (string) $source[$key];
            }
        }
        return $default;
    }

    public static function text($value, int $length): string
    {
        $text = trim(preg_replace('/\s+/u', ' ', html_entity_decode((string) $value, ENT_QUOTES | ENT_HTML5, 'UTF-8')) ?? '');
        return preg_match('/^.{0,' . $length . '}/us', $text, $match) ? $match[0] : '';
    }
}
