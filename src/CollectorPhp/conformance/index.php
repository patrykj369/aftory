<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The page the conformance kit asks for, again and again, under PHP-FPM (PSCP-109, docs/85 §4).

declare(strict_types=1);

use Aftory\Collector\Collector;

require __DIR__ . '/vendor/autoload.php';

$collector = Collector::start(json_decode((string) file_get_contents($_SERVER['CONFORMANCE_SETTINGS']), true));
$status = $collector->status();
unset($status['standby']);
echo json_encode(['ready' => Conformance\Library::ready(), 'status' => $status]);
