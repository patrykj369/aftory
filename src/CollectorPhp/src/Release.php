<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/**
 * Which files a PHP release consists of, and their tree digests (docs/89 §2, ADR-033). The release manifest and the
 * collector use this one class, so both choose the same files.
 */
final class Release
{
    /** Never part of a release: the collector itself. */
    public const OWN_NAME = 'aftory/collector';
    private const MAX_FILES = 200_000;
    private const NOT_CODE = ['.git', '.hg', '.svn'];
    private const EXTENSIONS = ['php', 'phtml', 'inc', 'phar', 'module', 'theme', 'install', 'profile', 'engine'];

    /** Path => what is in it; every code file of the application and its packages. @var array<string, ?FileState> */
    public array $files = [];
    /** Tree name => the paths of its files. @var array<string, list<string>> */
    public array $trees = [];
    /** Path => the tree of the file. @var array<string, string> */
    public array $owners = [];
    /** Tree name => digest, null when it cannot be known. @var array<string, ?string> */
    public array $digests = [];
    /** Real directories that belong to no tree: excluded ones and the collector's own. @var list<string> */
    public array $ignored = [];
    /** Packages without a directory of their own on this machine. */
    public int $missing = 0;

    /** Directory of a package => its tree. @var array<string, string> */
    private array $packages = [];

    /**
     * @param list<string> $exclude directories relative to the application's, such as a cache the application writes
     * @param list<string> $extensions of files the application runs besides the usual ones
     */
    public function __construct(public readonly string $root, private readonly array $exclude, private readonly array $extensions)
    {
    }

    /**
     * Reads the release, a little at each step. A file that looks as it did in $known is not read again.
     *
     * @param array<string, FileState> $known
     * @return \Generator<int, null>
     */
    public function scan(array $known): \Generator
    {
        foreach ($this->exclude as $directory) {
            $this->ignored[] = $this->root . '/' . trim(str_replace('\\', '/', $directory), '/');
        }
        $names = [];
        $found = $this->walk($this->root, $names);
        foreach ($found as $path) {
            yield;
            $this->files[$path] = null;
        }
        // Packages that lie elsewhere and are linked into the vendor directory.
        foreach ($this->packages as $directory => $tree) {
            if (!self::under($directory, $this->root)) {
                foreach ($this->walk($directory, $names) as $path) {
                    yield;
                    $this->files[$path] = null;
                }
            }
        }

        $copies = [];
        foreach (array_keys($this->files) as $path) {
            $path = (string) $path;
            [$tree, $directory] = $this->owner($path);
            $this->files[$path] = FileState::read($path, $known[$path] ?? null);
            $this->trees[$tree][] = $path;
            $this->owners[$path] = $tree;
            // The same package in several places is one tree, and has no digest when the copies differ.
            $copies[$tree][$directory][substr($path, strlen($directory) + 1)] = $this->files[$path]->digest;
            yield;
        }
        foreach ($copies as $tree => $places) {
            $digests = array_unique(array_map(self::treeDigest(...), array_values($places)));
            $this->digests[$tree] = count($digests) === 1 ? $digests[0] : null;
            yield;
        }
    }

    /** The tree of a file, and the directory its paths in the tree start from. @return array{string, string} */
    private function owner(string $path): array
    {
        for ($at = dirname($path); strlen($at) > 1; $at = dirname($at)) {
            if (isset($this->packages[$at])) {
                return [$this->packages[$at], $at];
            }
            if ($at === $this->root) {
                break;
            }
        }
        return ['tree:app', $this->root];
    }

    /**
     * Code under a directory of the application, and everything in a package: some of them run what does not look like
     * code, and nobody but Composer writes there. Links to directories are not followed: the code there belongs to its real path.
     *
     * @param array<string, string> $names
     * @return \Generator<int, string>
     */
    private function walk(string $directory, array &$names): \Generator
    {
        $todo = [[$directory, isset($this->packages[$directory])]];
        while ($todo !== []) {
            [$folder, $inPackage] = array_pop($todo);
            if (in_array($folder, $this->ignored, true)) {
                continue;
            }
            $entries = scandir($folder);
            if ($entries === false) {
                throw new NotObserved('a directory of the application cannot be read');
            }
            if (is_file("$folder/composer/installed.json")) {
                $this->readPackages("$folder/composer", $names);
            }
            foreach ($entries as $entry) {
                $path = "$folder/$entry";
                if ($entry === '.' || $entry === '..' || in_array($entry, self::NOT_CODE, true)) {
                    continue;
                }
                if (is_dir($path)) {
                    if (!is_link($path)) {
                        $todo[] = [$path, $inPackage || isset($this->packages[$path])];
                    }
                } elseif ($inPackage || $this->isCode(substr($path, strlen($directory) + 1))) {
                    if (count($this->files) >= self::MAX_FILES) {
                        throw new NotObserved('the application has more than ' . self::MAX_FILES . ' code files; is it the right directory?');
                    }
                    yield $path;
                }
            }
        }
    }

    /** By the path alone, for the application's own files: next to them lie uploads, logs and texts. */
    private function isCode(string $relative): bool
    {
        $name = basename($relative);
        $dot = strrpos($name, '.');
        if ($dot === false) {
            // bin/console, vendor/bin/phpunit, artisan
            return $name === 'artisan' || preg_match('~(^|/)bin/[^/]+$~D', $relative) === 1;
        }
        $extension = strtolower(substr($name, $dot + 1));
        return in_array($extension, self::EXTENSIONS, true) || in_array($extension, $this->extensions, true);
    }

    /** What Composer installed: vendor/composer/installed.json names each package and its directory. @param array<string, string> $names */
    private function readPackages(string $composer, array &$names): void
    {
        $installed = json_decode((string) file_get_contents("$composer/installed.json"), true);
        foreach (is_array($installed) ? ($installed['packages'] ?? []) : [] as $package) {
            $name = $package['name'] ?? null;
            $version = $package['version'] ?? null;
            $place = $package['install-path'] ?? null;
            // A metapackage has no directory.
            if (!is_string($name) || !is_string($version) || !is_string($place)) {
                continue;
            }
            $directory = realpath(str_starts_with($place, '/') ? $place : "$composer/$place");
            if ($directory === false) {
                $this->missing++;
            } elseif ($name === self::OWN_NAME) {
                $this->ignored[] = $directory;
            } elseif ($directory !== $this->root) {
                $this->packages[$directory] = 'tree:' . str_replace('/', '+', preg_replace('/[\s\\\\\x00-\x1f]/', '_', "$name@$version"));
            }
        }
    }

    /** The file of the release that a running script came from: a script inside a PHAR is the PHAR. Null for anything else. */
    public function fileOf(string $script): ?string
    {
        if (str_starts_with($script, 'phar://')) {
            for ($at = substr($script, 7); strlen($at) > 1; $at = dirname($at)) {
                if (isset($this->files[$at])) {
                    return $at;
                }
            }
            return null;
        }
        return isset($this->files[$script]) ? $script : null;
    }

    /**
     * The tree of a script that runs from the application's directory although nothing in its name says that it is code,
     * for example a template with the ending .html. Null when the script is not of that kind.
     */
    public function unexpected(string $script): ?string
    {
        if (!self::under($script, $this->root)) {
            return null;
        }
        foreach ($this->ignored as $directory) {
            if (self::under($script, $directory)) {
                return null;
            }
        }
        return $this->owner($script)[0] !== 'tree:app' || $this->isCode(substr($script, strlen($this->root) + 1)) || !is_file($script) ? null : 'tree:app';
    }

    public static function under(string $path, string $directory): bool
    {
        return str_starts_with($path, rtrim($directory, '/') . '/');
    }

    /**
     * docs/85 §3.4: the SHA-256 of the list of (path, sha256), ordered by the bytes of the path. Null when a digest is
     * missing or a path is not one the format allows.
     *
     * @param array<string, ?string> $files
     */
    public static function treeDigest(array $files): ?string
    {
        if ($files === []) {
            return null;
        }
        ksort($files, SORT_STRING);
        $sha = hash_init('sha256');
        hash_update($sha, "aftory-tree-v1\n");
        foreach ($files as $path => $digest) {
            $path = (string) $path;
            if ($digest === null || preg_match('/^[0-9a-f]{64}$/D', $digest) !== 1 || preg_match('/[\x00-\x1f\\\\\x7f]/', $path) === 1
                || preg_match('//u', $path) !== 1 || array_intersect(explode('/', $path), ['', '.', '..']) !== []) {
                return null;
            }
            hash_update($sha, "$digest  $path\n");
        }
        return hash_final($sha);
    }
}
