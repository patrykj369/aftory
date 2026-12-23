<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A page of the test application: does what the query names, then looks at the server the way the collector does and
// keeps what the next look has to know.

declare(strict_types=1);

use Aftory\Collector\NotObserved;
use Aftory\Collector\Release;
use Aftory\Collector\SharedCode;

require __DIR__ . '/vendor/autoload.php';

$answer = ['library' => Conformance\Library::ready()];
foreach ((array) ($_SERVER['RUN'] ?? []) as $file) {
    if ($file !== '') {
        ob_start();
        include __DIR__ . "/$file";
        ob_end_clean();
    }
}
$options = json_decode($_SERVER['OPTIONS'] ?? '{}', true);
if (!isset($options['skip'])) {
    $memory = $_SERVER['MEMORY'];
    try {
        $before = is_file($memory) ? json_decode((string) file_get_contents($memory), true) : ['since' => null];
        $since = SharedCode::since();
        $work = SharedCode::observe(new Release(__DIR__, $options['exclude'] ?? [], $options['extensions'] ?? []), $before['since'] === $since ? $before['memory'] ?? [] : [], get_included_files());
        foreach ($work as $_) {
        }
        [$observation, $next] = $work->getReturn();
        file_put_contents($memory, json_encode(['since' => $since, 'memory' => $next]));
        $answer += ['trees' => $observation->trees, 'notes' => $observation->notes];
    } catch (NotObserved $e) {
        $answer['problem'] = $e->getMessage();
    }
}
echo json_encode($answer);
