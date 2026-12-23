<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * What one long-lived PHP process runs, such as a queue worker (docs/89 §3). PHP compiles a file when it is included and
 * never looks at it again, so the dates of the files are compared with the time of the include.
 */
final class ProcessCode
{
    private const SLACK = 1;

    /** Script => between which two moments it was included. @var array<string, array{int, int}> */
    private array $included = [];
    /** Scripts that were included when the first look read their files. @var array<string, true> */
    private array $settled = [];
    private int $lastLook;
    private ?Release $first = null;
    /** @var array<string, array{digest: ?string, changed: bool}> */
    private array $trees = [];

    public function __construct(private readonly Settings $settings, private readonly ProcessStart $start)
    {
        // A forked worker may have inherited what its server included long ago.
        $this->lastLook = $start->application ?? 0;
        $this->notice();
    }

    /** Cheap enough for every call of tick(). */
    public function notice(): void
    {
        $now = time();
        $scripts = get_included_files();
        if (count($scripts) !== count($this->included)) {
            foreach ($scripts as $script) {
                $this->included[$script] ??= [$this->lastLook, $now];
            }
        }
        $this->lastLook = $now;
    }

    /** @return \Generator<int, null, null, Observation> */
    public function observe(): \Generator
    {
        if (filter_var(ini_get('opcache.enable_cli'), FILTER_VALIDATE_BOOL) && (string) ini_get('opcache.file_cache') !== '') {
            throw new NotObserved('opcache.file_cache keeps compiled code over restarts, and nothing says from which file it came');
        }
        $s = $this->settings;
        $observation = new Observation();
        $release = null;
        // PHP remembers for minutes where a link leads.
        clearstatcache(true, $s->givenDirectory);
        if (realpath($s->givenDirectory) === $s->applicationDirectory) {
            $release = new Release($s->applicationDirectory, $s->exclude, $s->extensions);
            yield from $release->scan($this->first->files ?? []);
        } elseif ($this->first === null) {
            throw new NotObserved('the application directory is gone');
        }
        if ($this->first === null) {
            $this->first = $release;
            $this->settled = array_fill_keys(array_keys($this->included), true);
            foreach ($release->digests as $tree => $digest) {
                $this->trees[$tree] = ['digest' => $digest, 'changed' => false];
            }
            foreach ($release->files as $path => $file) {
                $since = $this->included[$path][0] ?? $this->start->own;
                if ($file->changed > $since + self::SLACK) {
                    $this->trees[$release->owners[$path]] = ['digest' => null, 'changed' => true];
                }
            }
        }

        foreach ($this->trees as $tree => $known) {
            // A link that leads to another directory now, a file that is another one, is gone or is new.
            if ($release === null || ($release->trees[$tree] ?? null) !== $this->first->trees[$tree] || !$this->sameFiles($release, $tree)) {
                $this->trees[$tree]['changed'] = true;
            }
        }
        $loaded = [];
        foreach ($this->included as $script => $between) {
            yield;
            $path = $this->first->fileOf($script);
            if ($path !== null) {
                $tree = $this->first->owners[$path];
                $loaded[$tree] = true;
                $now = $release?->files[$path] ?? null;
                // Included after the first look, when the other file was there already or may have been.
                if (!isset($this->settled[$script]) && $now?->digest !== $this->first->files[$path]->digest && ($now->changed ?? 0) <= $between[1]) {
                    $this->trees[$tree]['digest'] = null;
                }
                continue;
            }
            $path = $release?->fileOf($script);
            $tree = $path !== null ? $release->owners[$path] : $this->first->unexpected($script);
            if ($tree !== null) {
                $loaded[$tree] = true;
                $this->trees[$tree] = ['digest' => null, 'changed' => $path !== null];
                $this->first->trees[$tree] ??= [];
                if ($path === null) {
                    $observation->note('the application runs files with an ending that is not known as code; name it in "extensions", also for the manifest');
                }
            }
        }
        if ($loaded === []) {
            throw new NotObserved('no code of the application directory is loaded; check that setting');
        }
        foreach ($this->trees as $tree => $known) {
            $observation->set($tree, $known['digest'], $known['changed'], isset($loaded[$tree]));
        }
        return $observation;
    }

    private function sameFiles(Release $release, string $tree): bool
    {
        foreach ($release->trees[$tree] as $path) {
            if ($release->files[$path]->digest !== $this->first->files[$path]->digest) {
                return false;
            }
        }
        return true;
    }
}
