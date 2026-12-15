// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.io.IOException;
import java.net.URI;
import java.net.URISyntaxException;
import java.net.URL;
import java.nio.ByteBuffer;
import java.nio.channels.FileChannel;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardOpenOption;
import java.nio.file.attribute.BasicFileAttributes;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Collection;
import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import java.util.jar.Attributes;
import java.util.jar.JarFile;
import java.util.jar.Manifest;

/**
 * Identity of the JARs this JVM runs (docs/58 §2). A JAR's identity is the SHA-256 of the file the JVM opened at
 * start-up: the agent opens every JAR of the class path itself before the application's main method runs, and hashes
 * through that handle, so a file replaced later on disk does not change what is reported. A JAR counts as loaded only
 * when at least one class from it is loaded (from Instrumentation); the others are reported with loaded=false.
 * Reads nothing else: no other process, no environment, no configuration, no request or business data (FR-076).
 */
final class JarObserver {
    /** One JAR: what was opened at start-up (or at first sight) and how the file looked then. */
    static final class Jar {
        final Path path;
        final String name;
        final String digest;
        final Object fileKey;
        final long size;
        final long modified;

        Jar(Path path, String digest, Object fileKey, long size, long modified) {
            this.path = path;
            this.name = path.getFileName().toString();
            this.digest = digest;
            this.fileKey = fileKey;
            this.size = size;
            this.modified = modified;
        }
    }

    /** One artifact of an observation. Digest null: the file could not be read. */
    static final class Artifact {
        final String name;
        final String digest;
        final boolean diskChangedSinceStartup;
        final boolean loaded;

        Artifact(String name, String digest, boolean diskChangedSinceStartup, boolean loaded) {
            this.name = name;
            this.digest = digest;
            this.diskChangedSinceStartup = diskChangedSinceStartup;
            this.loaded = loaded;
        }
    }

    private final Map<Path, Jar> known = new LinkedHashMap<>();
    private final Map<Path, Opened> pending = new LinkedHashMap<>();

    /** A JAR opened at start-up, with how its path looked at that moment. */
    private static final class Opened {
        final FileChannel channel;
        final BasicFileAttributes attributes;

        Opened(FileChannel channel, BasicFileAttributes attributes) {
            this.channel = channel;
            this.attributes = attributes;
        }
    }
    private final Path self;

    /** @param self the collector's own JAR, never reported. */
    JarObserver(Path self) {
        this.self = self == null ? null : normalise(self);
    }

    /**
     * Opens every JAR of the class path now, before the application runs. Only opens: hashing happens later on the
     * collector's thread, through these handles, so the start-up path pays for a few file opens, nothing more.
     */
    synchronized void capture(Collection<Path> classPath) {
        for (Path entry : classPath) {
            Path path = normalise(entry);
            if (path == null || path.equals(self) || known.containsKey(path) || pending.containsKey(path) || !isJar(path)) {
                continue;
            }
            try {
                FileChannel channel = FileChannel.open(path, StandardOpenOption.READ);
                pending.put(path, new Opened(channel, attributes(path)));
            } catch (IOException | SecurityException | UnsupportedOperationException e) {
                known.put(path, new Jar(path, null, null, -1, -1));
            }
        }
    }

    /**
     * The JARs to report: every JAR known since start-up plus every JAR a loaded class came from. Sorted by name, then
     * digest. Throws when no JAR of the application is loaded: then there is nothing a release manifest could match.
     */
    synchronized List<Artifact> observe(Set<Path> loadedSources) throws IOException {
        hashPending();
        Set<Path> loadedFrom = new java.util.HashSet<>();
        for (Path source : loadedSources) {
            Path path = normalise(source);
            if (path != null) {
                loadedFrom.add(path);
            }
        }
        for (Path path : loadedFrom) {
            if (!path.equals(self) && !known.containsKey(path) && isJar(path)) {
                // A JAR outside the start-up class path (a web application's WEB-INF/lib, a plug-in): first seen now.
                try (FileChannel channel = FileChannel.open(path, StandardOpenOption.READ)) {
                    known.put(path, read(path, channel, attributes(path)));
                } catch (IOException | SecurityException e) {
                    known.put(path, new Jar(path, null, null, -1, -1));
                }
            }
        }
        List<Artifact> artifacts = new ArrayList<>();
        boolean anyLoaded = false;
        for (Jar jar : known.values()) {
            boolean loaded = loadedFrom.contains(jar.path);
            anyLoaded |= loaded;
            artifacts.add(new Artifact(jar.name, jar.digest, changedOnDisk(jar), loaded));
        }
        if (!anyLoaded) {
            throw new IOException("No class of the application is loaded from a JAR file.");
        }
        artifacts.sort(Comparator.comparing((Artifact a) -> a.name).thenComparing(a -> a.digest == null ? "" : a.digest));
        return artifacts;
    }

    private void hashPending() {
        for (Map.Entry<Path, Opened> e : pending.entrySet()) {
            try (FileChannel channel = e.getValue().channel) {
                known.put(e.getKey(), read(e.getKey(), channel, e.getValue().attributes));
            } catch (IOException | SecurityException ex) {
                known.put(e.getKey(), new Jar(e.getKey(), null, null, -1, -1));
            }
        }
        pending.clear();
    }

    /** How the path looks now; null when it cannot be read. Taken right after opening, so it describes the opened file. */
    private static BasicFileAttributes attributes(Path path) {
        try {
            return Files.readAttributes(path, BasicFileAttributes.class);
        } catch (IOException | SecurityException e) {
            return null;
        }
    }

    /** Hashes through the handle opened earlier, so this is the file the JVM opened even if the path now names another. */
    private static Jar read(Path path, FileChannel channel, BasicFileAttributes attributes) throws IOException {
        Object key = attributes == null ? null : attributes.fileKey();
        long size = attributes == null ? -1 : attributes.size();
        long modified = attributes == null ? -1 : attributes.lastModifiedTime().toMillis();
        MessageDigest sha;
        try {
            sha = MessageDigest.getInstance("SHA-256");
        } catch (NoSuchAlgorithmException e) {
            throw new IOException("SHA-256 is not available", e);
        }
        ByteBuffer buffer = ByteBuffer.allocate(64 * 1024);
        long position = 0;
        int n;
        while ((n = channel.read(buffer, position)) > 0) {
            position += n;
            buffer.flip();
            sha.update(buffer);
            buffer.clear();
        }
        if (size >= 0 && size != position) {
            // Replaced or rewritten while we were opening it: do not pretend to know which file the JVM has.
            return new Jar(path, null, key, size, modified);
        }
        return new Jar(path, hex(sha.digest()), key, position, modified);
    }

    /** The path now names another file (replaced or rewritten without a restart), or nothing. */
    private static boolean changedOnDisk(Jar jar) {
        if (jar.size < 0) {
            return false;
        }
        try {
            BasicFileAttributes now = Files.readAttributes(jar.path, BasicFileAttributes.class);
            return now.size() != jar.size || now.lastModifiedTime().toMillis() != jar.modified
                || (jar.fileKey != null && !Objects.equals(jar.fileKey, now.fileKey()));
        } catch (IOException e) {
            return true;
        }
    }

    /** The class path the JVM starts with: -cp entries, the Class-Path of an executable JAR's manifest, and the module path. */
    static List<Path> startupClassPath(String classPath, String modulePath) {
        List<Path> paths = new ArrayList<>();
        String[] properties = {classPath, modulePath};
        for (int i = 0; i < properties.length; i++) {
            String property = properties[i];
            boolean modules = i == 1;
            if (property == null) {
                continue;
            }
            for (String entry : property.split(java.io.File.pathSeparator)) {
                if (entry.isEmpty()) {
                    continue;
                }
                try {
                    Path path = Paths.get(entry).toAbsolutePath();
                    if (Files.isDirectory(path)) {
                        // A module path directory holds JARs; a class path directory holds classes, which have no single identity.
                        if (modules) {
                            try (var list = Files.list(path)) {
                                list.filter(JarObserver::isJar).sorted().forEach(paths::add);
                            }
                        }
                        continue;
                    }
                    paths.add(path);
                    paths.addAll(manifestClassPath(path));
                } catch (IOException | RuntimeException e) {
                    // An entry that cannot be read is skipped; the JVM will not load from it either.
                }
            }
        }
        return paths;
    }

    /** Class-Path of a JAR's manifest, relative to the JAR (java -jar app.jar with lib/*.jar next to it). */
    static List<Path> manifestClassPath(Path jar) {
        List<Path> paths = new ArrayList<>();
        if (!isJar(jar)) {
            return paths;
        }
        try (JarFile file = new JarFile(jar.toFile(), false)) {
            Manifest manifest = file.getManifest();
            String value = manifest == null ? null : manifest.getMainAttributes().getValue(Attributes.Name.CLASS_PATH);
            if (value == null) {
                return paths;
            }
            for (String entry : value.trim().split("\\s+")) {
                if (entry.isEmpty()) {
                    continue;
                }
                try {
                    // Entries are relative URLs, already encoded (a space is %20), as the JVM reads them.
                    URI uri = jar.toUri().resolve(new URI(entry));
                    if ("file".equalsIgnoreCase(uri.getScheme())) {
                        paths.add(Paths.get(uri));
                    }
                } catch (URISyntaxException | IllegalArgumentException e) {
                    // Not a relative file reference; the JVM ignores it too.
                }
            }
        } catch (IOException | SecurityException e) {
            // Not readable as a JAR.
        }
        return paths;
    }

    /**
     * The file a code source names. file:/app/lib/x.jar is the JAR itself. A JAR nested in another (Spring Boot:
     * jar:nested:/app/app.jar/!BOOT-INF/lib/x.jar!/ or jar:file:/app/app.jar!/BOOT-INF/lib/x.jar!/) is reported as
     * the outer file, the one on disk. jrt: (the JDK's own modules) and directories give null.
     */
    static Path codeSourceFile(URL location) {
        return location == null ? null : codeSourceFile(location.toString());
    }

    static Path codeSourceFile(String text) {
        if (text == null) {
            return null;
        }
        try {
            if (text.startsWith("jar:nested:")) {
                String rest = text.substring("jar:nested:".length());
                int end = rest.indexOf("/!");
                return end > 0 ? Paths.get(rest.substring(0, end)) : null;
            }
            if (text.startsWith("jar:file:")) {
                int end = text.indexOf("!/");
                return end > 0 ? Paths.get(new URI(text.substring("jar:".length(), end))) : null;
            }
            if (text.startsWith("nested:")) {
                String rest = text.substring("nested:".length());
                int end = rest.indexOf("/!");
                return Paths.get(end > 0 ? rest.substring(0, end) : rest);
            }
            if (text.startsWith("file:")) {
                Path path = Paths.get(new URI(text));
                return isJar(path) ? path : null;
            }
        } catch (URISyntaxException | IllegalArgumentException | java.nio.file.FileSystemNotFoundException e) {
            return null;
        }
        return null;
    }

    static boolean isJar(Path path) {
        if (path == null || path.getFileName() == null) {
            return false;
        }
        String name = path.getFileName().toString().toLowerCase(Locale.ROOT);
        return (name.endsWith(".jar") || name.endsWith(".war")) && !Files.isDirectory(path, LinkOption.NOFOLLOW_LINKS);
    }

    private static Path normalise(Path path) {
        if (path == null) {
            return null;
        }
        try {
            return path.toAbsolutePath().normalize();
        } catch (java.io.IOError | SecurityException e) {
            return null;
        }
    }

    static String hex(byte[] bytes) {
        StringBuilder sb = new StringBuilder(bytes.length * 2);
        for (byte b : bytes) {
            sb.append(Character.forDigit((b >> 4) & 0xF, 16)).append(Character.forDigit(b & 0xF, 16));
        }
        return sb.toString();
    }
}
