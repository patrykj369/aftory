<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Aftory\Collector;

/** A directory of this user alone for what requests and processes have to know of each other. */
final class PrivateDirectory
{
    /** Null when there is none to rely on: everybody may write to the temporary directory, and somebody else may have been first. */
    public static function path(): ?string
    {
        $user = function_exists('posix_geteuid') ? posix_geteuid() : (stat('/proc/' . getmypid())['uid'] ?? null);
        if ($user === null) {
            return null;
        }
        $path = rtrim(sys_get_temp_dir(), '/') . "/aftory-collector-$user";
        $found = lstat($path);
        if ($found === false) {
            mkdir($path, 0700);
            clearstatcache(true, $path);
            $found = lstat($path);
        }
        return $found !== false && ($found['mode'] & 0170000) === 0040000 && $found['uid'] === $user && ($found['mode'] & 0022) === 0 ? $path : null;
    }

    /** One user of a name at a time, freed by the system when the process ends. False when somebody else has it. @return resource|false|null */
    public static function lock(string $name): mixed
    {
        $directory = self::path();
        $file = $directory === null ? false : fopen("$directory/$name.lock", 'ce');
        if ($file === false) {
            return null;
        }
        return flock($file, LOCK_EX | LOCK_NB) ? $file : false;
    }
}
