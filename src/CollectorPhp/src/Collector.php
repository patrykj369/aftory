<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * The Aftory Collector SDK for PHP (PSCP-109, docs/89). Under PHP-FPM one call in the application's front controller is
 * all; a long-lived CLI process also calls tick() in its loop. Nothing here throws into the application.
 */
final class Collector
{
    private static ?self $current = null;

    private function __construct(private readonly Settings $settings, private readonly ?Engine $engine, private readonly ?string $disabledReason)
    {
    }

    /**
     * Starts the collector, once; a second call returns the first one. A wrong setting leaves it off, with the reason in
     * its status.
     *
     * @param array{enabled?: bool, endpoint?: string, installationExternalId?: string, nodeExternalId?: string,
     *     claimedReleaseExternalId?: string, applicationDirectory?: string, exclude?: list<string>, extensions?: list<string>,
     *     heartbeatInterval?: int|float, maxQueuedEvents?: int, requestTimeout?: int|float, maxRetryDelay?: int|float,
     *     log?: callable(string, string): void} $options
     */
    public static function start(array $options): self
    {
        if (self::$current === null) {
            $settings = null;
            $engine = null;
            $reason = 'setting_invalid';
            self::quietly(static function () use ($options, &$settings, &$engine, &$reason): void {
                $settings = Settings::read($options);
                $reason = $settings->disabledReason;
                if ($reason === null) {
                    $engine = match (PHP_SAPI) {
                        'fpm-fcgi' => new ServerEngine($settings),
                        'cli' => new ProcessEngine($settings),
                        default => null,
                    };
                    $reason = $engine === null ? 'server_unsupported' : null;
                }
            });
            self::$current = new self($settings ?? Settings::read([]), $engine, $engine === null ? $reason ?? 'internal' : null);
        }
        return self::$current;
    }

    /** For the loop of a long-lived CLI process: observes and sends a little further, for at most so many milliseconds of its own work. */
    public static function tick(float $milliseconds = 10.0): void
    {
        $engine = self::$current?->engine;
        if ($engine !== null) {
            self::quietly(static fn () => $engine->tick($milliseconds / 1000));
        }
    }

    /** Ends the reports of this process. Not needed at its end. */
    public function stop(): void
    {
        self::quietly(fn () => $this->engine?->stop());
    }

    /**
     * What the collector did last, for the application's own health page. Never contains the token.
     *
     * @return array{enabled: bool, disabledReason: ?string, lastObservedAt: ?string, lastDeliveredAt: ?string, lastFailure: ?string,
     *     lastFailureAt: ?string, consecutiveFailures: int, queued: int, dropped: int, standby: bool}
     */
    public function status(): array
    {
        $reporter = null;
        $observedAt = null;
        $standby = false;
        self::quietly(function () use (&$reporter, &$observedAt, &$standby): void {
            [$reporter, $observedAt, $standby] = $this->engine?->state() ?? [null, null, false];
        });
        $time = static fn (?float $at): ?string => $at === null ? null : Event::time($at);
        return [
            'enabled' => $this->engine !== null, 'disabledReason' => $this->disabledReason, 'lastObservedAt' => $time($observedAt),
            'lastDeliveredAt' => $time($reporter?->deliveredAt), 'lastFailure' => $reporter?->failure, 'lastFailureAt' => $time($reporter?->failureAt),
            'consecutiveFailures' => $reporter?->failures ?? 0, 'queued' => $reporter?->queued() ?? 0, 'dropped' => $reporter?->dropped ?? 0, 'standby' => $standby,
        ];
    }

    /** @internal Runs a part of the collector: whatever goes wrong there is not the application's, nor its error handler's. */
    public static function quietly(callable $work): void
    {
        set_error_handler(static fn (): bool => true);
        try {
            $work();
        } catch (\Throwable) {
            // The application comes first.
        } finally {
            restore_error_handler();
        }
    }

    /** @internal */
    public static function log(Settings $settings, string $level, string $message): void
    {
        if ($settings->log !== null) {
            ($settings->log)($level, "Aftory collector: $message");
        } elseif ($level === 'warning') {
            error_log("Aftory collector: $message");
        }
    }
}
