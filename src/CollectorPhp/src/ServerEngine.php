<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * PHP-FPM (docs/89 §4). No process of the application outlives its request, so the requests report: the first one after
 * the heartbeat is due does it, after its visitor has the answer. What the next one has to know is in a private file,
 * and the date of that file says when there is something to do again. All other requests only look at that date.
 */
final class ServerEngine implements Engine
{
    /** Another request takes over when the one that reports was ended in the middle. */
    private const TAKE_OVER = 60;

    private readonly ?string $directory;
    private readonly ?int $since;
    private readonly string $identity;
    private bool $finished = false;
    /** @var list<array{string, string}> */
    private array $messages = [];

    public function __construct(private readonly Settings $settings)
    {
        $this->directory = PrivateDirectory::path();
        $s = $settings;
        $this->identity = 'fpm-' . substr(hash('sha256', json_encode([$s->ingestUrl, $s->installation, $s->node, $s->claimedRelease, $s->applicationDirectory,
            $s->exclude, $s->extensions, $s->heartbeat], JSON_THROW_ON_ERROR)), 0, 24);
        try {
            $since = SharedCode::since();
        } catch (NotObserved) {
            $since = null;
        }
        $this->since = $since ?? ProcessStart::ofServer();
        if ($this->directory !== null && $this->due()) {
            // Registered twice, to come after every shutdown function of the application.
            register_shutdown_function(fn () => register_shutdown_function(fn () => Collector::quietly($this->report(...))));
        }
    }

    public function tick(float $budget): void
    {
    }

    public function stop(): void
    {
    }

    public function state(): array
    {
        $state = $this->read();
        $reporter = new Reporter($this->settings, $this->say(...));
        $reporter->restore($state['reporter'] ?? []);
        if ($this->directory === null) {
            $reporter->failure = 'state_unavailable';
        }
        return [$reporter, $state['observedAt'] ?? null, false];
    }

    private function name(): string
    {
        return "$this->identity-" . ($this->since ?? 0);
    }

    private function file(): string
    {
        return "$this->directory/" . $this->name() . '.json';
    }

    private function due(): bool
    {
        clearstatcache(true, $this->file());
        $next = is_file($this->file()) ? filemtime($this->file()) : 0;
        return time() >= $next;
    }

    /** @return array<string, mixed> */
    private function read(): array
    {
        $text = $this->directory !== null && is_file($this->file()) ? file_get_contents($this->file()) : false;
        $state = $text === false ? null : json_decode($text, true);
        return is_array($state) ? $state : [];
    }

    private function report(): void
    {
        $lock = PrivateDirectory::lock($this->identity);
        if (!is_resource($lock) || !$this->due()) {
            return;
        }
        $state = $this->read();
        foreach ($state['messages'] ?? [] as [$level, $message]) {
            Collector::log($this->settings, $level, $message);
        }
        $cache = SharedCode::memory();
        if (($state['cache'] ?? $cache) !== $cache) {
            // Reloaded in the second in which it started: another cache under the same name, about which nothing is known yet.
            $state = [];
        }
        $state['cache'] = $cache;
        if (!is_file($this->file())) {
            $this->tidy();
        }
        touch($this->file(), time() + self::TAKE_OVER);

        // PHP would write the session and end the request now anyway; the visitor and their next request do not wait for the rest.
        ignore_user_abort(true);
        if (session_status() === PHP_SESSION_ACTIVE) {
            session_write_close();
        }
        fastcgi_finish_request();
        $this->finished = true;
        if (function_exists('set_time_limit')) {
            set_time_limit(0);
        }

        $reporter = new Reporter($this->settings, $this->say(...));
        $reporter->restore($state['reporter'] ?? []);
        $observeAt = $state['observeAt'] ?? 0.0;
        if (microtime(true) >= $observeAt) {
            $observeAt = microtime(true) + $this->settings->heartbeat;
            $this->observe($state, $reporter);
        }
        while (($due = $reporter->due()) !== null && $due <= microtime(true)) {
            $reporter->advance(0.5);
        }

        $state['reporter'] = $reporter->toArray();
        $state['observeAt'] = $observeAt;
        $state['messages'] = $this->messages;
        $written = $this->file() . '.new';
        file_put_contents($written, json_encode($state, JSON_THROW_ON_ERROR | JSON_INVALID_UTF8_SUBSTITUTE));
        chmod($written, 0600);
        touch($written, $this->messages !== [] ? time() : (int) ceil(min($observeAt, $reporter->due() ?? $observeAt)));
        rename($written, $this->file());
    }

    /** @param array<string, mixed> $state */
    private function observe(array &$state, Reporter $reporter): void
    {
        try {
            $s = $this->settings;
            $work = SharedCode::observe(new Release($s->applicationDirectory, $s->exclude, $s->extensions), $state['memory'] ?? [], get_included_files());
            foreach ($work as $_) {
                // All at once: nobody waits for this request any more.
            }
            [$observation, $state['memory']] = $work->getReturn();
        } catch (\Throwable $e) {
            $reporter->fail('not_observed', 'The application could not be observed: ' . ($e instanceof NotObserved ? $e->getMessage() : $e::class) . '.', 'warning');
            return;
        }
        $notes = $state['notes'] ?? [];
        foreach (array_diff($observation->notes, $notes) as $note) {
            $this->say('warning', "$note.");
        }
        $state['notes'] = $observation->notes;
        $state['observedAt'] = microtime(true);
        $body = Event::write($s, $observation->artifacts(), $this->since, $state['observedAt']);
        if (strlen($body) > Event::MAX_BYTES) {
            $reporter->fail('too_large', 'The observation is larger than the event limit and was not sent.', 'warning');
        } else {
            $reporter->add($body);
        }
    }

    /** After the end of the request PHP-FPM has no log for it, unless the application or php.ini names one: the next request writes it down. */
    private function say(string $level, string $message): void
    {
        if ($this->finished && $this->settings->log === null && (string) ini_get('error_log') === '') {
            if ($level === 'warning') {
                $this->messages[] = [$level, $message];
            }
        } else {
            Collector::log($this->settings, $level, $message);
        }
    }

    /** What the server knew before its last reload is of no use. Another server of the same application goes on touching its own file. */
    private function tidy(): void
    {
        foreach (glob("$this->directory/$this->identity-*.json") ?: [] as $file) {
            if (filemtime($file) < time() - 2 * $this->settings->heartbeat) {
                unlink($file);
            }
        }
    }
}
