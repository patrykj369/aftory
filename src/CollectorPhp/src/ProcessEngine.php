<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * A long-lived CLI process, such as a queue worker (docs/89 §4). PHP has no threads, so the application calls tick() in
 * its loop, and each call works for a few milliseconds at the most. Nothing here waits for the network.
 */
final class ProcessEngine implements Engine
{
    /** A forked child lets its parent go first; often it lives for a moment only. */
    private const AFTER_FORK = 10.0;

    /** Connections a child got from its parent: closing them would speak to Aftory in the parent's name. @var list<Reporter> */
    private static array $inherited = [];

    private int $process;
    private ProcessStart $start;
    private ProcessCode $code;
    private Reporter $reporter;
    private float $observeAt = 0.0;
    private ?float $observedAt = null;
    /** @var \Generator<int, null, null, Observation>|null */
    private ?\Generator $work = null;
    /** @var list<string> */
    private array $notes = [];
    private string $turn = '';
    private mixed $lock = null;
    private bool $standby = false;
    private bool $stopped = false;

    public function __construct(private readonly Settings $settings)
    {
        $this->begin();
    }

    private function begin(): void
    {
        $this->process = (int) getmypid();
        $this->start = ProcessStart::read();
        $this->code = new ProcessCode($this->settings, $this->start);
        $this->reporter = new Reporter($this->settings, fn (string $level, string $message) => Collector::log($this->settings, $level, $message));
        $this->work = null;
        $this->lock = null;
        $this->turn = '';
        $this->standby = false;
    }

    public function tick(float $budget): void
    {
        if ($this->stopped) {
            return;
        }
        if ($this->process !== getmypid()) {
            self::$inherited[] = $this->reporter;
            $this->begin();
            $this->observeAt = microtime(true) + self::AFTER_FORK;
        }
        $until = microtime(true) + $budget;
        $this->code->notice();
        if ($this->work === null && microtime(true) >= $this->observeAt) {
            $this->observeAt = microtime(true) + $this->settings->heartbeat;
            $this->work = $this->code->observe();
        }
        try {
            while ($this->work?->valid() && microtime(true) < $until) {
                $this->work->next();
            }
            if ($this->work !== null && !$this->work->valid()) {
                $observation = $this->work->getReturn();
                $this->work = null;
                $this->observed($observation);
            }
        } catch (\Throwable $e) {
            $this->work = null;
            $this->reporter->fail('not_observed', 'The process could not be observed: ' . ($e instanceof NotObserved ? $e->getMessage() : $e::class) . '.', 'warning');
        }
        $this->reporter->advance();
    }

    private function observed(Observation $observation): void
    {
        foreach (array_diff($observation->notes, $this->notes) as $note) {
            Collector::log($this->settings, 'warning', "$note.");
        }
        $this->notes = $observation->notes;
        $this->observedAt = microtime(true);
        $this->standby = !$this->take($observation->key());
        if ($this->standby) {
            return;
        }
        $body = Event::write($this->settings, $observation->artifacts(), $this->start->application, $this->observedAt);
        if (strlen($body) > Event::MAX_BYTES) {
            $this->reporter->fail('too_large', 'The observation is larger than the event limit and was not sent.', 'warning');
        } else {
            $this->reporter->add($body);
        }
    }

    /** Workers that see the same code share a lock, and the one that holds it reports. The system frees it when that process ends. */
    private function take(string $observed): bool
    {
        $s = $this->settings;
        $turn = 'cli-' . substr(hash('sha256', json_encode([$s->ingestUrl, $s->installation, $s->node, $s->applicationDirectory, $s->claimedRelease,
            $this->start->id, $observed], JSON_THROW_ON_ERROR)), 0, 32);
        if ($this->lock !== null && $this->turn === $turn) {
            return true;
        }
        $this->giveUp();
        $lock = PrivateDirectory::lock($turn);
        if ($lock === false) {
            return false;
        }
        [$this->turn, $this->lock] = [$turn, $lock];
        return true;
    }

    private function giveUp(): void
    {
        if (is_resource($this->lock)) {
            unlink(PrivateDirectory::path() . "/$this->turn.lock");
            fclose($this->lock);
        }
        $this->lock = null;
    }

    public function stop(): void
    {
        $this->stopped = true;
        $this->giveUp();
    }

    public function state(): array
    {
        return [$this->reporter, $this->observedAt, $this->standby];
    }
}
