<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A page with a session, a strict error handler and output in a late shutdown function, and with the collector in it.

declare(strict_types=1);

use Aftory\Collector\Collector;

require __DIR__ . '/vendor/autoload.php';

set_error_handler(static fn (int $level, string $message) => throw new ErrorException($message));
session_start(['use_strict_mode' => 0]);
$_SESSION['visits'] = ($_SESSION['visits'] ?? 0) + 1;
$settings = json_decode($_SERVER['SETTINGS'], true);
$collector = Collector::start($settings);
if (Collector::start([]) !== $collector) {
    throw new LogicException('a second collector');
}
echo json_encode($collector->status());
register_shutdown_function(static function (): void {
    echo "\nlater shutdown function";
});
