<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** The manifest of a release (docs/89 §5), from the directory that ships. */
final class Manifest
{
    /**
     * @param list<string> $exclude
     * @param list<string> $extensions
     * @return array<string, mixed>
     */
    public static function of(string $release, string $version, string $directory, array $exclude, array $extensions, ?string $publishedAt): array
    {
        $root = realpath($directory);
        if ($root === false) {
            throw new NotObserved('The application directory does not exist.');
        }
        $found = new Release($root, $exclude, $extensions);
        foreach ($found->scan([]) as $_) {
            // Nobody waits for anything else here.
        }
        $observation = new Observation();
        foreach ($found->digests as $tree => $digest) {
            $observation->set($tree, $digest, false, true);
        }
        $artifacts = $observation->artifacts();
        $broken = array_column(array_filter($artifacts, static fn (array $a): bool => $a['digest'] === null), 'name');
        if ($artifacts === [] || !isset($found->digests['tree:app'])) {
            throw new NotObserved('No code in the application directory.');
        }
        if ($found->missing > 0) {
            throw new NotObserved("$found->missing packages that Composer names are not there.");
        }
        if ($broken !== []) {
            throw new NotObserved('Files cannot be read, or copies of one package differ: ' . implode(', ', $broken) . '.');
        }
        return [
            'schemaVersion' => 1, 'releaseExternalId' => $release, 'versionLabel' => $version,
            'identity' => 'tree digest of the application and of each package (ADR-033)',
        ] + ($publishedAt === null ? [] : ['publishedAt' => $publishedAt]) + [
            'artifacts' => array_map(static fn (array $a): array => ['name' => $a['name'], 'algorithm' => 'sha256', 'digest' => $a['digest']], $artifacts),
        ];
    }
}
