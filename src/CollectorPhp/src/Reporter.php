<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** The queue and its delivery (docs/85 §3.2). Never waits: each call of advance() does what can be done at that moment. */
final class Reporter
{
    private const USER_AGENT = 'aftory-collector-php/0.1';
    private const ANSWER_LIMIT = 65_536;

    /** @var list<string> */
    private array $queue = [];
    private float $nextAttempt = 0.0;
    public ?float $deliveredAt = null;
    public ?string $failure = null;
    public ?float $failureAt = null;
    public int $failures = 0;
    public int $dropped = 0;

    private ?\CurlMultiHandle $multi = null;
    private ?\CurlHandle $request = null;
    private string $sending = '';
    private string $answer = '';
    private ?string $retryAfter = null;

    /**
     * @param \Closure(string, string): void $log
     * @param \Closure(string): void|null $counted told of each event that Aftory has accepted
     */
    public function __construct(private readonly Settings $settings, private readonly \Closure $log, private readonly ?\Closure $counted = null)
    {
    }

    public function add(string $body): void
    {
        while (count($this->queue) >= $this->settings->maxQueued) {
            array_shift($this->queue);
            $this->dropped++;
        }
        $this->queue[] = $body;
    }

    public function queued(): int
    {
        return count($this->queue);
    }

    /** When there is something to do: 0 for now, null for nothing. */
    public function due(): ?float
    {
        return $this->request !== null ? 0.0 : ($this->queue === [] ? null : $this->nextAttempt);
    }

    public function advance(float $wait = 0.0): void
    {
        if ($this->request === null) {
            if ($this->queue === [] || microtime(true) < $this->nextAttempt) {
                return;
            }
            $this->send($this->queue[0]);
        }
        curl_multi_exec($this->multi, $running);
        if ($running > 0 && $wait > 0) {
            curl_multi_select($this->multi, $wait);
            curl_multi_exec($this->multi, $running);
        }
        while (($done = curl_multi_info_read($this->multi)) !== false) {
            $status = curl_getinfo($this->request, CURLINFO_RESPONSE_CODE);
            curl_multi_remove_handle($this->multi, $this->request);
            $this->request = null;
            $this->finish($done['result'], $status);
        }
    }

    private function send(string $body): void
    {
        $this->multi ??= curl_multi_init();
        $this->sending = $body;
        $this->answer = '';
        $this->retryAfter = null;
        $request = curl_init($this->settings->ingestUrl);
        curl_setopt_array($request, [
            CURLOPT_POST => true,
            CURLOPT_POSTFIELDS => $body,
            CURLOPT_HTTPHEADER => ['Content-Type: application/json', 'Authorization: Bearer ' . $this->settings->token, 'Expect:'],
            CURLOPT_USERAGENT => self::USER_AGENT,
            // The token must not follow a redirect, and goes to nobody in between.
            CURLOPT_FOLLOWLOCATION => false,
            CURLOPT_PROXY => '',
            CURLOPT_PROTOCOLS => CURLPROTO_HTTP | CURLPROTO_HTTPS,
            CURLOPT_SSLVERSION => CURL_SSLVERSION_TLSv1_2,
            CURLOPT_NOSIGNAL => true,
            CURLOPT_TIMEOUT_MS => (int) ceil($this->settings->timeout * 1000),
            CURLOPT_HEADERFUNCTION => function (\CurlHandle $c, string $line): int {
                if (preg_match('/^retry-after:\s*(\d{1,9})\s*$/i', $line, $match) === 1) {
                    $this->retryAfter = $match[1];
                }
                return strlen($line);
            },
            CURLOPT_WRITEFUNCTION => function (\CurlHandle $c, string $part): int {
                $this->answer .= substr($part, 0, max(0, self::ANSWER_LIMIT - strlen($this->answer)));
                return strlen($part);
            },
        ]);
        curl_multi_add_handle($this->multi, $request);
        $this->request = $request;
    }

    private function finish(int $result, int $status): void
    {
        if ($result === CURLE_OPERATION_TIMEDOUT) {
            $this->fail('timeout', 'Aftory did not answer in time.');
            $this->retry();
        } elseif ($result !== CURLE_OK) {
            $this->fail('unreachable', 'Aftory could not be reached: ' . curl_strerror($result) . '.');
            $this->retry();
        } elseif ($status === 200 || $status === 201 || $status === 202) {
            if ($this->readReceipt() && $this->counted !== null) {
                ($this->counted)($this->sending);
            }
            $this->deliveredAt = microtime(true);
            $this->failure = null;
            $this->failures = 0;
            $this->forget(false);
        } elseif ($status === 429) {
            $this->fail('rate_limited', 'Aftory asked to slow down.');
            $this->retry($this->retryAfter === null ? null : (float) $this->retryAfter);
        } elseif ($status >= 500) {
            $this->fail('server_error', "Aftory answered $status.");
            $this->retry();
        } else {
            $this->fail([401 => 'unauthorized', 403 => 'forbidden'][$status] ?? 'rejected', "Aftory refused the observation ($status); it is not sent again.", 'warning');
            $this->forget(true);
        }
        $this->sending = '';
    }

    /** The event may have left the queue meanwhile, because newer ones needed the place. */
    private function forget(bool $lost): void
    {
        if (($this->queue[0] ?? null) === $this->sending) {
            array_shift($this->queue);
            $this->dropped += $lost ? 1 : 0;
        }
        $this->nextAttempt = 0.0;
    }

    /** 2 s, 4 s, 8 s ... up to the maximum, give or take 20%. */
    private function retry(?float $asked = null): void
    {
        $wait = $asked !== null
            ? min($asked, $this->settings->maxRetryDelay)
            : min(2.0 ** min(max($this->failures, 1), 30), $this->settings->maxRetryDelay) * random_int(800, 1200) / 1000;
        $this->nextAttempt = microtime(true) + $wait;
    }

    public function fail(string $code, string $message, string $level = 'info'): void
    {
        $this->failures++;
        $this->failure = $code;
        $this->failureAt = microtime(true);
        ($this->log)($level, "$message [$code]");
    }

    /** Whether the observation counts. A quarantined one does not: the log says why, so that the vendor can fix the identity. */
    private function readReceipt(): bool
    {
        $receipt = json_decode($this->answer, true);
        if (is_array($receipt) && ($receipt['validation'] ?? null) === 'quarantined') {
            $reasons = array_filter(is_array($receipt['validationReasons'] ?? null) ? $receipt['validationReasons'] : [], 'is_string');
            $reasons = array_map(static fn (string $r): string => preg_replace('/[^\x20-\x7e]/', '?', substr($r, 0, 100)), array_slice($reasons, 0, 10));
            ($this->log)('warning', "Aftory quarantined the observation of node {$this->settings->node}: " . implode(', ', $reasons) . '.');
            return false;
        }
        return true;
    }

    /** What the next request goes on with. @return array<string, mixed> */
    public function toArray(): array
    {
        return ['queue' => $this->queue, 'nextAttempt' => $this->nextAttempt, 'deliveredAt' => $this->deliveredAt, 'failure' => $this->failure,
            'failureAt' => $this->failureAt, 'failures' => $this->failures, 'dropped' => $this->dropped];
    }

    /** @param array<string, mixed> $state */
    public function restore(array $state): void
    {
        foreach ($state as $name => $value) {
            $this->$name = $value;
        }
    }
}
