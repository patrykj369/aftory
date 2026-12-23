<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A long-lived process of the test application: takes one command a line and answers with one line.

declare(strict_types=1);

use Aftory\Collector\NotObserved;
use Aftory\Collector\ProcessCode;
use Aftory\Collector\ProcessStart;
use Aftory\Collector\Settings;

require __DIR__ . '/vendor/autoload.php';

Conformance\Library::ready();
$settings = Settings::read(json_decode($argv[1], true));
$start = ProcessStart::read();
$code = new ProcessCode($settings, $start);
while (($line = fgets(STDIN)) !== false) {
    $code->notice();
    [$command, $argument] = array_pad(explode(' ', trim($line), 2), 2, '');
    $answer = [];
    if ($command === 'include') {
        include __DIR__ . "/$argument";
    } elseif ($command === 'fork') {
        $child = pcntl_fork();
        if ($child === 0) {
            $forked = ProcessStart::read();
            echo json_encode(['parent' => $start->application, 'application' => $forked->application, 'sameId' => $forked->id === $start->id, 'own' => $forked->own]), "\n";
            posix_kill((int) getmypid(), SIGKILL);
        }
        pcntl_waitpid($child, $status);
        continue;
    } elseif ($command === 'look') {
        try {
            $work = $code->observe();
            foreach ($work as $_) {
            }
            $answer = ['trees' => $work->getReturn()->trees, 'notes' => $work->getReturn()->notes];
        } catch (NotObserved $e) {
            $answer = ['problem' => $e->getMessage()];
        }
    }
    echo json_encode($answer), "\n";
}
