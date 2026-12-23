<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

require __DIR__ . '/../vendor/autoload.php';

Lab\Shop::report();
header('Content-Type: text/plain');
echo Lab\Shop::page();
