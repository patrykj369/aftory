<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** What the application runs, as the event names it. */
final class Observation
{
    /** @var array<string, array{digest: ?string, changed: bool, loaded: bool}> by the name of the tree */
    public array $trees = [];
    /** For the log: what the operator should know. @var list<string> */
    public array $notes = [];

    public function set(string $tree, ?string $digest, bool $changed, bool $loaded): void
    {
        $this->trees[$tree] = ['digest' => $digest, 'changed' => $changed, 'loaded' => $loaded];
    }

    public function note(string $text): void
    {
        if (!in_array($text, $this->notes, true)) {
            $this->notes[] = $text;
        }
    }

    /** One artifact for each name: Aftory does not tell upper and lower case apart. @return list<array<string, mixed>> */
    public function artifacts(): array
    {
        $byName = [];
        foreach ($this->trees as $name => $tree) {
            $key = strtolower($name);
            if (isset($byName[$key])) {
                $byName[$key]['digest'] = $byName[$key]['digest'] === $tree['digest'] ? $tree['digest'] : null;
                $byName[$key]['diskChangedSinceStartup'] = $byName[$key]['diskChangedSinceStartup'] || $tree['changed'];
                $byName[$key]['loaded'] = $byName[$key]['loaded'] || $tree['loaded'];
            } else {
                $byName[$key] = ['name' => $name, 'algorithm' => 'sha256', 'digest' => $tree['digest'], 'diskChangedSinceStartup' => $tree['changed'], 'loaded' => $tree['loaded']];
            }
        }
        ksort($byName, SORT_STRING);
        return array_values($byName);
    }

    /** The same for processes that would say the same. Which trees are loaded differs from process to process and does not count. */
    public function key(): string
    {
        return hash('sha256', (string) json_encode(array_map(static fn (array $a): array => [$a['name'], $a['digest'], $a['diskChangedSinceStartup']], $this->artifacts())));
    }
}
