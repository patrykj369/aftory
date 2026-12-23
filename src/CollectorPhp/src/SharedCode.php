<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * What the requests of one PHP-FPM server run (docs/89 §3). OPcache holds the compiled scripts for all of its processes;
 * a script that is not there is read from the disk by the next request that needs it.
 *
 * OPcache keeps no digest and no source. It keeps the date of the file it compiled, and that decides: a script with the
 * date of the file on the disk was compiled from it, unless the file came later under the same date. Then only what the
 * last observation saw is known.
 */
final class SharedCode
{
    /** Files written this many seconds after the start may be the ones it read: PHP knows whole seconds only. */
    private const SLACK = 1;

    /** Since when the cache holds what it holds: the start or the last reload of the server. Null without OPcache. */
    public static function since(): ?int
    {
        $status = self::status(false);
        return $status === null ? null : max((int) $status['opcache_statistics']['start_time'], (int) $status['opcache_statistics']['last_restart_time']);
    }

    /**
     * Which cache this is. PHP tells the start in whole seconds, so a reload in the second of the start is not visible there.
     * The shared memory is a new one after every reload, and the number that the kernel gave it is in the list of mappings.
     */
    public static function memory(): ?string
    {
        $size = 0;
        $number = null;
        foreach (is_readable('/proc/self/maps') ? file('/proc/self/maps') : [] as $line) {
            if (preg_match('~^([0-9a-f]+)-([0-9a-f]+) rw-s \S+ \S+ (\d+) +/(?:dev/zero|anon_hugepage)~', $line, $m) && hexdec($m[2]) - hexdec($m[1]) > $size) {
                $size = hexdec($m[2]) - hexdec($m[1]);
                $number = $m[3];
            }
        }
        return $number;
    }

    /** @return array<string, mixed>|null */
    private static function status(bool $scripts): ?array
    {
        if (!function_exists('opcache_get_status') || !filter_var(ini_get('opcache.enable'), FILTER_VALIDATE_BOOL)) {
            return null;
        }
        $status = opcache_get_status($scripts);
        if ($status === false) {
            throw new NotObserved('opcache.restrict_api keeps the application from its own OPcache');
        }
        return $status;
    }

    /**
     * @param array<string, mixed> $memory what the last observation of the same cache returned as its memory; empty for the first
     * @param list<string> $included the scripts of this request
     * @return \Generator<int, null, null, array{Observation, array<string, mixed>}>
     */
    public static function observe(Release $release, array $memory, array $included): \Generator
    {
        $known = array_map(static fn (array $f): FileState => new FileState(...$f), $memory['files'] ?? []);
        yield from $release->scan($known);
        $status = self::status(true);
        if ($status !== null && (string) ini_get('opcache.file_cache') !== '') {
            throw new NotObserved('opcache.file_cache keeps compiled code over restarts, and nothing says from which file it came');
        }
        $since = $status === null ? PHP_INT_MAX : self::since();
        $follows = filter_var(ini_get('opcache.validate_timestamps'), FILTER_VALIDATE_BOOL);
        $delay = (int) ini_get('opcache.revalidate_freq');
        $preloaded = array_flip($status['preload_statistics']['scripts'] ?? []);
        $scripts = $status['scripts'] ?? [];
        $run = $memory['run'] ?? null;
        $now = time();

        $observation = new Observation();
        $loaded = $unknown = $stale = [];
        foreach ($included as $script) {
            self::uses($release, $script, $loaded, $unknown, $observation);
        }
        foreach ($scripts as $script => $entry) {
            $script = (string) $script;
            $path = self::uses($release, $script, $loaded, $unknown, $observation);
            $frozen = !$follows || isset($preloaded[$script]);
            if ($path === null) {
                // The file is gone, and OPcache does not look: what it compiled goes on running.
                if ($frozen && isset($run[$script]) && !is_file($script)) {
                    $stale[$run[$script][0]] = true;
                    $loaded[$run[$script][0]] = true;
                }
                continue;
            }
            $file = $release->files[$path];
            $compiledFrom = (int) ($entry['timestamp'] ?? 0);
            if ($path !== $script) {
                // OPcache keeps no date for what is inside a PHAR.
                $frozen = true;
            }
            if (!$frozen && $compiledFrom !== $file->modified) {
                // The next request that needs it compiles it again, or, when it was looked at a moment ago, the one after.
                $current = $now >= $file->changed + $delay;
            } elseif (isset($run[$path])) {
                // The same content as then, or another date than then: compiled since, from the file with this date.
                $current = $run[$path][2] === $file->digest || (!$frozen && $run[$path][1] !== $compiledFrom);
            } elseif ($run !== null && (!isset($known[$path]) || (!$frozen && $known[$path]->modified !== $compiledFrom))) {
                // It was not there at the last look, or not with this date, so the cache has it from the new file.
                $current = true;
            } else {
                $current = $file->changed <= $since + self::SLACK || (!$frozen && $file->changed <= $file->modified + 2);
            }
            if ($current) {
                continue;
            }
            if (isset($run[$path])) {
                $stale[$run[$path][0]] = true;
                $stale[$release->owners[$path]] ??= false;
            } else {
                $unknown[$release->owners[$path]] = true;
            }
        }

        $next = ['files' => array_map(static fn (FileState $f): array => $f->toArray(), $release->files), 'run' => [], 'trees' => []];
        foreach ($release->trees as $tree => $paths) {
            yield;
            if (isset($stale[$tree])) {
                continue;
            }
            $digest = isset($unknown[$tree]) ? null : $release->digests[$tree];
            $observation->set($tree, $digest, isset($unknown[$tree]), isset($loaded[$tree]));
            if ($digest !== null) {
                $next['trees'][$tree] = $digest;
                foreach ($paths as $path) {
                    $next['run'][$path] = [$tree, $release->files[$path]->modified, $release->files[$path]->digest];
                }
            }
        }
        // Replaced on the disk, but the server runs what was there before.
        foreach (array_keys(array_filter($stale)) as $tree) {
            $observation->set($tree, $memory['trees'][$tree] ?? null, true, true);
            $next['trees'][$tree] = $memory['trees'][$tree] ?? null;
            $next['run'] += array_filter($run, static fn (array $f): bool => $f[0] === $tree);
        }
        if ($unknown !== []) {
            $observation->note('files were replaced after the start of the server, and OPcache does not say which it runs; reload PHP-FPM');
        }
        return [$observation, $next];
    }

    /**
     * @param array<string, true> $loaded
     * @param array<string, true> $unknown
     */
    private static function uses(Release $release, string $script, array &$loaded, array &$unknown, Observation $observation): ?string
    {
        $path = $release->fileOf($script);
        if ($path !== null) {
            $loaded[$release->owners[$path]] = true;
        } elseif (($tree = $release->unexpected($script)) !== null) {
            $loaded[$tree] = $unknown[$tree] = true;
            $observation->note('the application runs files with an ending that is not known as code; name it in "extensions", also for the manifest');
        }
        return $path;
    }
}
