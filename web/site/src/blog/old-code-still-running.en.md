---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: new-file-on-disk-old-code-running
title: The new file is on the disk. Why does the old code still run?
description: What happens to a running .NET, Java, PHP, Linux or Windows program when somebody replaces its files, and why checking the file on the server says little about the fix. Results from our own tests.
date: 2026-12-24
figure: disk
---
A customer copies the new files to the server and writes back: updated. The file on the disk has the right version and the right checksum. The process that serves requests started three weeks ago, though, and still runs the old code.

While building Aftory we replaced files under running programs on purpose and checked what they execute afterwards. The results differ by technology, but one rule holds everywhere: a look at the disk does not answer the question of what is running.

![disk]

## .NET

A loaded assembly stays in memory until the process ends. On Linux you can swap the DLL while the app runs and nothing visible happens. Builds from different code have different identifiers (MVID), so the difference is easy to prove: the one in memory is still from the old build, the one in the file is from the new build.

## Java

The JVM opens the JAR files from the class path at start and reads classes from them when they are first needed. After the swap the path leads to a new file, but the JVM still holds the one it opened. A class loaded an hour later still comes from the old JAR.

## PHP

This one surprises people, because PHP is said to pick up changes at once. By default it does: OPcache compares the date of the file and compiles it again. There are two common exceptions:

- `opcache.validate_timestamps=0`, a popular production setting. The old code runs until PHP-FPM is reloaded.
- A new file with **the same date** as the old one. Reproducible container images and archives give every file one fixed date, so OPcache sees no change. The new code lies on the disk and the old code answers requests.

Queue workers are a separate case. A PHP process that runs for days compiles a file once and never looks at it again.

## C, C++, Go and Rust on Linux

A package manager writes a new file and renames it into place. The running process keeps the old one: the system holds it until the last process using it ends. Under `/proc/<pid>/exe` you can still read the program that is really running, even if the path now shows another one.

One warning. If you overwrite a loaded library with `cp`, you change the file the process is using, and the program may crash. It is safer to write a new file and rename it.

## Windows

Windows does not let you delete or overwrite a running program, but it does let you rename it, or its whole directory. Many updaters use that. When the whole directory was renamed and a new one took its place, every path that Windows 11 reported for the process in our test led to **the new file**, although the old one was running. The right answer came only from asking the system whether this very file is the one mapped into the process.

## What to check instead

1. Compare the start time of the process with the time the files changed. If the files are newer, somebody still has to restart the app.
2. Ask the process, not the disk: a version endpoint that reads the build identifier from memory is a good start.
3. Compare the checksum with the release you published, not with the version label. Two builds can carry the same label.
4. Repeat it. A rollback next week changes the answer. How to keep such a list for all customers is described in [another article](track-software-versions-installed-at-customers.html).

Aftory does this with a small library inside your app. It reports the checksums of the code that was really loaded and says when the files on the disk have changed since the start. Such an installation is marked for review, not as fixed.

We ran these tests on Linux and on one computer with Windows 11. We have not tested Windows Server or IIS yet. Details and limits for each language are in the [repository](https://github.com/patrykj369/aftory/tree/main/docs).
