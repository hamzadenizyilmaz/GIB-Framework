<?php

/**
 * GIB Framework -> WISECP doğrudan bildirim dosyası.
 * Not: Birçok WISECP sunucusunda /coremio/ altı .htaccess ile 403 engelli olduğundan
 * birincil bildirim adresi olarak `https://WISECP_ADRESINIZ/?gibframework_callback=1` önerilir.
 */

use GibFramework\Wisecp\CallbackHandler;

if (!defined('ROOTDIR')) {
    $root = realpath(dirname(__DIR__, 4));
    define('ROOTDIR', ($root !== false ? $root : dirname(__DIR__, 4)) . DIRECTORY_SEPARATOR);
}
if (!defined('CORE_FOLDER')) {
    $core = ROOTDIR . 'coremio';
    if (is_dir($core)) {
        define('CORE_FOLDER', $core . DIRECTORY_SEPARATOR);
    }
}

$initFile = ROOTDIR . 'coremio' . DIRECTORY_SEPARATOR . 'init.php';
if (is_file($initFile)) {
    include_once $initFile;
}

require_once __DIR__ . '/lib/Config.php';
require_once __DIR__ . '/lib/WebhookClient.php';
require_once __DIR__ . '/lib/InvoicePayload.php';
require_once __DIR__ . '/lib/Queue.php';
require_once __DIR__ . '/lib/CallbackHandler.php';

CallbackHandler::handle();
