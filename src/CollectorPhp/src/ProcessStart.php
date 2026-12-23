<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** When this process and its application started, from /proc. */
final class ProcessStart
{
    /** Linux marks a process that was forked and has run no other program since (PF_FORKNOEXEC). */
    private const FORKED_ONLY = 0x40;

    /** @param ?int $application seconds since 1970, of the first process that forked the others; null when nobody can tell */
    private function __construct(public readonly int $own, public readonly ?int $application, public readonly string $id)
    {
    }

    public static function read(): self
    {
        $me = $first = self::process((int) getmypid());
        if ($me === null) {
            // Without /proc: this request or script began at the latest now.
            return new self((int) ($_SERVER['REQUEST_TIME'] ?? time()), null, (string) getmypid());
        }
        while (($first['flags'] & self::FORKED_ONLY) !== 0 && ($parent = self::process($first['parent'])) !== null && $parent['name'] === $me['name']) {
            $first = $parent;
        }
        return new self($me['started'], $first['started'], "{$first['pid']}/{$first['ticks']}");
    }

    /** The start of the PHP-FPM server this process works for. */
    public static function ofServer(): ?int
    {
        $me = self::process((int) getmypid());
        return $me === null ? null : self::process($me['parent'])['started'] ?? null;
    }

    /** @return array{pid: int, name: string, parent: int, flags: int, ticks: int, started: int}|null */
    private static function process(int $pid): ?array
    {
        $stat = $pid > 0 ? file_get_contents("/proc/$pid/stat") : false;
        $system = file_get_contents('/proc/stat');
        if ($stat === false || $system === false || preg_match('/^btime (\d+)$/m', $system, $booted) !== 1
            || preg_match('/^\d+ \((.*)\) \S (.*)$/s', trim($stat), $parts) !== 1) {
            return null;
        }
        // After the name and the state: ppid, pgrp, session, tty, tpgid, flags, 12 more, starttime.
        $fields = explode(' ', $parts[2]);
        // The unit is 1/100 s for every program, whatever the kernel's own clock does.
        return ['pid' => $pid, 'name' => $parts[1], 'parent' => (int) $fields[0], 'flags' => (int) $fields[5], 'ticks' => (int) $fields[18],
            'started' => (int) $booted[1] + intdiv((int) $fields[18], 100)];
    }
}
