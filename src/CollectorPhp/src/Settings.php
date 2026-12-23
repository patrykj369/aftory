<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** Settings after opt-in, opt-out and validation (docs/85 §2): either usable, or the reason the collector stays off. */
final class Settings
{
    public const OPT_OUT_VARIABLE = 'AFTORY_COLLECTOR_DISABLED';
    public const TOKEN_VARIABLE = 'AFTORY_COLLECTOR_TOKEN';

    private const KNOWN = [
        'enabled', 'endpoint', 'installationExternalId', 'nodeExternalId', 'claimedReleaseExternalId', 'applicationDirectory', 'exclude', 'extensions',
        'heartbeatInterval', 'maxQueuedEvents', 'requestTimeout', 'maxRetryDelay', 'log',
    ];

    /**
     * @param list<string> $exclude
     * @param list<string> $extensions
     * @param (callable(string, string): void)|null $log
     */
    private function __construct(
        public readonly ?string $disabledReason,
        public readonly string $ingestUrl = '',
        #[\SensitiveParameter] public readonly string $token = '',
        public readonly string $installation = '',
        public readonly string $node = '',
        public readonly ?string $claimedRelease = null,
        /** As the application gave it, which may be a link to the current release, and where that led. */
        public readonly string $givenDirectory = '',
        public readonly string $applicationDirectory = '',
        public readonly array $exclude = [],
        public readonly array $extensions = [],
        public readonly float $heartbeat = 900.0,
        public readonly int $maxQueued = 10,
        public readonly float $timeout = 10.0,
        public readonly float $maxRetryDelay = 300.0,
        public readonly mixed $log = null,
    ) {
    }

    /** var_dump() and error pages of frameworks show objects; the token is not for them. */
    public function __debugInfo(): array
    {
        return ['token' => $this->token === '' ? '' : '(hidden)'] + get_object_vars($this);
    }

    /**
     * Opt-out first, then opt-in, then everything a request needs. Never throws for a wrong value.
     *
     * @param array<string, mixed> $options
     */
    public static function read(array $options): self
    {
        if (in_array(strtolower(trim(self::variable(self::OPT_OUT_VARIABLE))), ['1', 'true', 'yes'], true)) {
            return new self('opted_out');
        }
        if (!in_array($options['enabled'] ?? null, [true, 1, '1', 'true'], true)) {
            return new self('not_enabled');
        }
        $url = self::ingestUrl(self::text($options['endpoint'] ?? null));
        if ($url === null) {
            return new self('endpoint_invalid');
        }
        // A token with a line break or a letter outside ASCII could not be a header; it is not one of Aftory's either.
        $token = trim(self::variable(self::TOKEN_VARIABLE));
        if (preg_match('/^[\x21-\x7e]+$/D', $token) !== 1) {
            return new self('token_missing');
        }
        $installation = self::text($options['installationExternalId'] ?? null) ?? '';
        $node = self::text($options['nodeExternalId'] ?? null) ?? strtolower((string) gethostname());
        $claimed = self::text($options['claimedReleaseExternalId'] ?? null);
        foreach ([$installation, $node, $claimed ?? 'none'] as $id) {
            if (preg_match('~^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$~D', $id) !== 1) {
                return new self('identity_invalid');
            }
        }

        $heartbeat = self::number($options['heartbeatInterval'] ?? 900);
        $queued = self::number($options['maxQueuedEvents'] ?? 10);
        $timeout = self::number($options['requestTimeout'] ?? 10);
        $retry = self::number($options['maxRetryDelay'] ?? 300);
        if ($heartbeat !== null && ($heartbeat < 10 || $heartbeat > 86_400)) {
            return new self('heartbeat_invalid');
        }
        $given = self::text($options['applicationDirectory'] ?? null) ?? '';
        $directory = $given === '' ? false : realpath($given);
        $exclude = self::texts($options['exclude'] ?? []);
        $extensions = self::texts($options['extensions'] ?? []);
        $log = $options['log'] ?? null;
        if (array_diff(array_keys($options), self::KNOWN) !== [] || $heartbeat === null || $directory === false || !is_dir($directory)
            || $queued === null || $queued < 1 || $queued > 1000 || $timeout === null || $timeout <= 0 || $timeout > 3600
            || $retry === null || $retry < 2 || $retry > 86_400 || $exclude === null || $extensions === null || ($log !== null && !is_callable($log))) {
            return new self('setting_invalid');
        }
        return new self(null, $url, $token, $installation, $node, $claimed, $given, $directory, $exclude, $extensions, $heartbeat, (int) $queued, $timeout, $retry, $log);
    }

    /** From the process, or from a .env file the framework has read. */
    private static function variable(string $name): string
    {
        $value = getenv($name);
        $value = $value === false ? ($_ENV[$name] ?? '') : $value;
        return is_string($value) ? $value : '';
    }

    private static function text(mixed $value): ?string
    {
        $text = is_scalar($value) || $value instanceof \Stringable ? trim((string) $value) : '';
        return $text === '' ? null : $text;
    }

    /** @return list<string>|null */
    private static function texts(mixed $value): ?array
    {
        return is_array($value) && array_filter($value, 'is_string') === $value ? array_values($value) : null;
    }

    private static function number(mixed $value): ?float
    {
        return is_numeric($value) && is_finite((float) $value) ? (float) $value : null;
    }

    /** https, or http to this machine; no credentials in the address. */
    private static function ingestUrl(?string $endpoint): ?string
    {
        if ($endpoint === null || preg_match('/^[\x21-\x7e]+$/D', $endpoint) !== 1 || str_contains($endpoint, '\\')) {
            return null;
        }
        $url = parse_url($endpoint);
        $host = $url['host'] ?? '';
        if ($host === '' || isset($url['user']) || isset($url['pass']) || isset($url['query']) || isset($url['fragment']) || preg_match('/[?#@]/', $endpoint) === 1) {
            return null;
        }
        $scheme = strtolower($url['scheme'] ?? '');
        $local = strtolower($host) === 'localhost' || $host === '[::1]'
            || (filter_var($host, FILTER_VALIDATE_IP, FILTER_FLAG_IPV4) !== false && str_starts_with($host, '127.'));
        if ($scheme !== 'https' && !($scheme === 'http' && $local)) {
            return null;
        }
        return rtrim($endpoint, '/') . '/api/v1/ingest/events';
    }
}
