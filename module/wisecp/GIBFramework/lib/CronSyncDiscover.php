<?php

namespace GibFramework\Wisecp;

defined('CORE_FOLDER') || defined('COREMIO') || defined('ROOTDIR') || exit;

/**
 * WISECP zamanlanmış görev kuyruğu (cronjob_queue / CronJobHandler) işleyicisi.
 * Modül etkinse her dakika bekleyen ve geçmiş WISECP faturalarını GIB Framework paneline aktarır.
 */
if (interface_exists('\WISECP\CronJobs\CronJobHandler')) {
    final class CronSyncDiscover implements \WISECP\CronJobs\CronJobHandler
    {
        public const TYPE = 'gibframework.sync.discover';
        public const FREQUENCY = 'minute';

        public static function available(): bool
        {
            try {
                return (Config::all()['enabled'] ?? 'off') === 'on';
            } catch (\Throwable $e) {
                return false;
            }
        }

        public function handle(array $payload, array $job)
        {
            try {
                $settings = Config::all();
                if (($settings['enabled'] ?? 'off') !== 'on') {
                    return true;
                }
                Queue::run($settings);
                return ['ok' => true];
            } catch (\Throwable $error) {
                error_log('GIB Framework (WISECP Cron): ' . $error->getMessage());
                return false;
            }
        }
    }
} else {
    final class CronSyncDiscover
    {
        public const TYPE = 'gibframework.sync.discover';
        public const FREQUENCY = 'minute';

        public static function available(): bool
        {
            return (Config::all()['enabled'] ?? 'off') === 'on';
        }

        public function handle(array $payload, array $job)
        {
            $settings = Config::all();
            if (($settings['enabled'] ?? 'off') !== 'on') {
                return true;
            }
            Queue::run($settings);
            return ['ok' => true];
        }
    }
}
