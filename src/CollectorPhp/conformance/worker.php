<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The long-lived CLI process the conformance kit talks to (PSCP-109, docs/85 §4): worker.php <settings.json>.

declare(strict_types=1);

use Aftory\Collector\Collector;

require __DIR__ . '/vendor/autoload.php';

$collector = Collector::start(json_decode((string) file_get_contents($argv[1]), true));
echo json_encode(['ready' => Conformance\Library::ready()]), "\n";
stream_set_blocking(STDIN, false);
$line = '';
while (!feof(STDIN)) {
    Collector::tick();
    $line .= (string) fgets(STDIN);
    if (str_ends_with($line, "\n")) {
        $command = trim($line);
        $line = '';
        if ($command === 'stop') {
            break;
        }
        $status = $collector->status();
        unset($status['standby']);
        echo json_encode(['status' => $status]), "\n";
    }
    usleep(20_000);
}
