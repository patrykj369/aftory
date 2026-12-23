<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** The runtime event of the ingest contract. */
final class Event
{
    public const METHOD = 'collector-sdk-php-v1';
    public const MAX_BYTES = 1_048_576;

    /** @param list<array<string, mixed>> $artifacts */
    public static function write(Settings $s, array $artifacts, ?int $startedAt, float $observedAt): string
    {
        $id = 'php-' . $s->node . '-' . (int) ($observedAt * 1000) . '-' . getmypid();
        $event = [
            'schemaVersion' => 1,
            'eventId' => strlen($id) <= 128 ? $id : 'php-' . substr(hash('sha256', $id), 0, 40),
            'kind' => 'runtime',
            'installationExternalId' => $s->installation,
            'nodeExternalId' => $s->node,
            'observedAt' => self::time($observedAt),
            'method' => self::METHOD,
            'runtime' => 'PHP ' . PHP_VERSION . ' ' . PHP_SAPI,
        ];
        if ($startedAt !== null) {
            $event['processStartedAt'] = self::time(min((float) $startedAt, $observedAt));
        }
        if ($s->claimedRelease !== null) {
            $event['claimedReleaseExternalId'] = $s->claimedRelease;
        }
        $event['artifacts'] = $artifacts;
        return json_encode($event, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE);
    }

    public static function time(float $at): string
    {
        $milliseconds = (int) ($at * 1000);
        return gmdate('Y-m-d\TH:i:s', intdiv($milliseconds, 1000)) . sprintf('.%03dZ', $milliseconds % 1000);
    }
}
