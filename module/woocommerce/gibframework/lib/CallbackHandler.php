<?php

namespace GibFramework\WooCommerce;

defined('ABSPATH') || exit;

/**
 * GIB Framework panelinden WooCommerce'e gönderilen imzalı durum, belge numarası ve
 * 8 haneli müşteri erişim kodu bildirimlerini (?gibframework_callback=1) işler.
 */
final class CallbackHandler
{
    public static function handle(bool $returnOnly = false): void
    {
        $reply = static function (int $status, array $body) use ($returnOnly): void {
            header('Content-Type: application/json; charset=utf-8');
            header('Cache-Control: no-store');
            header('X-Robots-Tag: noindex');
            if ($returnOnly && function_exists('status_header')) {
                status_header($status);
            } else {
                http_response_code($status);
            }
            echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
            exit;
        };

        if (($_SERVER['REQUEST_METHOD'] ?? '') !== 'POST') {
            $reply(405, ['error' => 'Yalnızca POST kabul edilir.']);
        }

        try {
            $settings = Config::all(true);
        } catch (\Throwable $e) {
            $reply(503, ['error' => 'Eklenti ayarları okunamadı.']);
        }

        if (($settings['enabled'] ?? '') !== 'on') {
            $reply(404, ['error' => 'Eklenti kapalı.']);
        }

        $secret = WebhookClient::secret((string) ($settings['signingSecret'] ?? ''));
        $body = (string) file_get_contents('php://input', false, null, 0, 1048577);
        $timestamp = (string) ($_SERVER['HTTP_X_GIBFRAMEWORK_TIMESTAMP'] ?? '');
        $given = strtolower(trim((string) ($_SERVER['HTTP_X_GIBFRAMEWORK_SIGNATURE'] ?? '')));

        if ($secret === '' || $body === '' || strlen($body) > 1048576 || !ctype_digit($timestamp)
            || abs(time() - (int) $timestamp) > 300
            || !hash_equals('sha256=' . hash_hmac('sha256', $timestamp . '.' . $body, $secret), $given)) {
            try {
                Queue::recordRequest('IN', '/callback', 401, 0, 'CALLBACK_SIGNATURE');
            } catch (\Throwable $e) {
            }
            $reply(401, ['error' => 'İmza doğrulanamadı.']);
        }

        $payload = json_decode($body, true);
        $event = is_array($payload) && is_string($payload['event'] ?? null) ? $payload['event'] : '';
        $data = is_array($payload['data'] ?? null) ? $payload['data'] : [];
        $sequence = $payload['sequence'] ?? null;
        if ($event === '' || ($sequence !== null && (!is_int($sequence) || $sequence < 1))) {
            $reply(400, ['error' => 'Bildirim içeriği geçersiz.']);
        }
        if (!preg_match('/^(?:ping|invoice\.[a-z_]{2,40})$/D', $event)) {
            $reply(200, ['ok' => true, 'ignored' => 'Olay türü işlenmiyor.']);
        }

        try {
            $result = Queue::applyEvent($event, $data, $sequence);
            Queue::recordRequest(
                'IN',
                substr('/callback ' . $event, 0, 90),
                200,
                0,
                null,
                preg_match('/^woo-([1-9][0-9]{0,18})$/D', (string) ($data['externalOrderId'] ?? ''), $m) ? (int) $m[1] : null
            );
        } catch (\Throwable $e) {
            $reply(500, ['error' => 'Olay kaydedilemedi.']);
        }

        $reply(200, ['ok' => true, 'result' => $result]);
    }
}
