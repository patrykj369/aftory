<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** A file as it was read. The change time also moves when a file with an old date is put in place. */
final class FileState
{
    public function __construct(
        public readonly int $size,
        public readonly int $modified,
        public readonly int $changed,
        public readonly int $inode,
        public readonly ?string $digest,
        private readonly int $readAt,
    ) {
    }

    public static function read(string $path, ?self $known): self
    {
        clearstatcache(true, $path);
        $before = stat($path);
        if ($before === false) {
            return new self(0, 0, 0, 0, null, 0);
        }
        // PHP knows the times of a file in whole seconds only: what was read in the second of its last change is read again.
        if ($known !== null && $known->digest !== null && $known->looksLike($before) && $known->changed < $known->readAt) {
            return $known;
        }
        $now = time();
        $digest = hash_file('sha256', $path);
        clearstatcache(true, $path);
        $after = stat($path);
        $state = new self($before['size'], $before['mtime'], $before['ctime'], $before['ino'], $digest === false ? null : $digest, $now);
        return $after !== false && $state->looksLike($after) ? $state : new self($before['size'], $before['mtime'], $before['ctime'], $before['ino'], null, $now);
    }

    /** @param array<string|int, int> $stat */
    private function looksLike(array $stat): bool
    {
        return $this->size === $stat['size'] && $this->modified === $stat['mtime'] && $this->changed === $stat['ctime'] && $this->inode === $stat['ino'];
    }

    /** @return list<int|string|null> */
    public function toArray(): array
    {
        return [$this->size, $this->modified, $this->changed, $this->inode, $this->digest, $this->readAt];
    }
}
