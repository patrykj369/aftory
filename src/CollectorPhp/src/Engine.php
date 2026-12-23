<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** How one kind of PHP process observes and reports. */
interface Engine
{
    /** Called by the application where it has a moment; does nothing for PHP-FPM. */
    public function tick(float $budget): void;

    public function stop(): void;

    /** @return array{Reporter, ?float, bool} the deliveries, the time of the last observation, and whether another process reports */
    public function state(): array;
}
