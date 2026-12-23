<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A queue worker of the lab application without a queue: it lives long and has the same code as the pages.

declare(strict_types=1);

require __DIR__ . '/vendor/autoload.php';

Lab\Shop::report();
Lab\Shop::page();
while (true) {
    Aftory\Collector\Collector::tick();
    usleep(100_000);
}
