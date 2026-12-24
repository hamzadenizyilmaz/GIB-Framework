<?php

declare(strict_types=1);

namespace GibFramework\Whmcs;

use WHMCS\Database\Capsule;

defined('WHMCS') || exit;

/**
 * WHMCS özel alan (TCKN/VKN/vergi dairesi) keşfi, ödeme yöntemi filtreleri ve
 * dinamik etiketleme kuralları yardımcısı (WISECP modülü ile 1-1 uyumlu).
 */
final class Rules
{
    /** @return array<string, string> */
    public static function clientFieldOptions(string $kind = 'tckn', string $currentValue = ''): array
    {
        if ($kind === 'tax_office') {
            $options = ['' => 'Kullanma / Otomatik'];
        } elseif ($kind === 'vkn') {
            $options = ['' => 'Otomatik (WHMCS Tax ID veya taxField)'];
        } else {
            $options = ['' => 'Otomatik (WHMCS Tax ID veya taxField)'];
        }

        try {
            $fields = Capsule::table('tblcustomfields')
                ->where('type', 'client')
                ->orderBy('sortorder')
                ->orderBy('id')
                ->get(['id', 'fieldname']);
            foreach ($fields as $f) {
                $name = trim((string) ($f->fieldname ?? ''));
                $id = (int) ($f->id ?? 0);
                if ($name !== '' && !isset($options[$name])) {
                    $options[$name] = $name . ($id > 0 ? ' (#' . $id . ')' : '');
                }
            }
        } catch (\Throwable) {
        }

        $currentValue = trim($currentValue);
        if ($currentValue !== '' && !isset($options[$currentValue])) {
            $options[$currentValue] = $currentValue . ' (kayıtlı değer)';
        }

        return $options;
    }

    /** @return array<string, string> */
    public static function paymentMethodOptions(): array
    {
        $options = [
            'banktransfer' => 'Banka Havalesi / EFT (banktransfer)',
            'mailin'       => 'Posta / Havale (mailin)',
            'credit'       => 'Kredi / Bakiye (credit)',
        ];

        try {
            $rows = Capsule::table('tblpaymentgateways')
                ->where('setting', 'name')
                ->orderBy('value')
                ->get(['gateway', 'value']);
            foreach ($rows as $row) {
                $gw = trim((string) ($row->gateway ?? ''));
                $label = trim((string) ($row->value ?? ''));
                if ($gw !== '') {
                    $options[$gw] = ($label !== '' ? $label : $gw) . ' (' . $gw . ')';
                }
            }
            $used = Capsule::table('tblinvoices')
                ->whereNotNull('paymentmethod')
                ->where('paymentmethod', '!=', '')
                ->distinct()
                ->orderBy('paymentmethod')
                ->limit(100)
                ->pluck('paymentmethod');
            foreach ($used as $pm) {
                $m = trim((string) $pm);
                if ($m !== '' && !isset($options[$m])) {
                    $options[$m] = $m;
                }
            }
        } catch (\Throwable) {
        }

        return $options;
    }

    /** @return list<string> */
    public static function parseList(mixed $raw): array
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
        foreach (self::parseList($settings['ignoredPaymentMethods'] ?? '') as $rule) {
            $needle = strtolower($rule);
            if ($needle !== '' && ($actual === $needle || ($actual !== '' && str_contains($actual, $needle)))) {
                return [false, 'PAYMENT_METHOD_IGNORED'];
            }
        }

        $accepted = self::parseList($settings['acceptedPaymentMethods'] ?? '');
        if ($accepted !== []) {
            foreach ($accepted as $rule) {
                $needle = strtolower($rule);
                if ($needle !== '' && ($actual === $needle || ($actual !== '' && str_contains($actual, $needle)))) {
                    return [true, null];
                }
            }
            return [false, 'PAYMENT_METHOD_NOT_ACCEPTED'];
        }

        return [true, null];
    }

    public static function normalizeTagRulesJson(mixed $raw): string
    {
        $rules = self::parseTagRules($raw);
        $encoded = json_encode($rules, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
        return is_string($encoded) ? $encoded : '[]';
    }

    /** @return list<array{criterion: string, value: string, tag: string}> */
    public static function parseTagRules(mixed $raw): array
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
            $matched = false;
            foreach (self::parseList($rule['value']) as $cand) {
                $needle = strtolower($cand);
                if ($needle === '*') {
                    $matched = true;
                    break;
                }
                if ($rule['criterion'] === 'payment_method' ? str_contains($actual, $needle) : $actual === $needle) {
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

    public static function saveAddonSettings(array $values): array
    {
        foreach ($values as $setting => $value) {
            $val = (string) $value;
            if ($setting === 'signingSecret') {
                $isMasked = trim($val) === '' || preg_match('/^[•*]+$/u', trim($val)) === 1;
                if ($isMasked) {
                    continue;
                }
                if (function_exists('encrypt')) {
                    $val = (string) encrypt(trim($val));
                }
            }
            $exists = Capsule::table('tbladdonmodules')->where('module', 'gibframework')->where('setting', $setting)->exists();
            if ($exists) {
                Capsule::table('tbladdonmodules')->where('module', 'gibframework')->where('setting', $setting)->update(['value' => $val]);
            } else {
                Capsule::table('tbladdonmodules')->insert(['module' => 'gibframework', 'setting' => $setting, 'value' => $val]);
            }
        }
        return Capsule::table('tbladdonmodules')->where('module', 'gibframework')->pluck('value', 'setting')->all();
    }
}
