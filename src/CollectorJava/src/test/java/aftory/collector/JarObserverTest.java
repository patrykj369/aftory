// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.io.IOException;
import java.io.OutputStream;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.util.List;
import java.util.Set;
import java.util.jar.Attributes;
import java.util.jar.JarOutputStream;
import java.util.jar.Manifest;
import java.util.zip.ZipEntry;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;

class JarObserverTest {
    @TempDir
    Path dir;

    static Path jar(Path path, String content, String classPath) throws IOException {
        Manifest manifest = new Manifest();
        manifest.getMainAttributes().put(Attributes.Name.MANIFEST_VERSION, "1.0");
        if (classPath != null) {
            manifest.getMainAttributes().put(Attributes.Name.CLASS_PATH, classPath);
        }
        Files.createDirectories(path.getParent());
        try (OutputStream out = Files.newOutputStream(path); JarOutputStream jar = new JarOutputStream(out, manifest)) {
            jar.putNextEntry(new ZipEntry("content.txt"));
            jar.write(content.getBytes(StandardCharsets.UTF_8));
            jar.closeEntry();
        }
        return path;
    }

    static String sha256(Path path) throws Exception {
        return JarObserver.hex(MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(path)));
    }

    static JarObserver.Artifact named(List<JarObserver.Artifact> artifacts, String name) {
        return artifacts.stream().filter(a -> a.name.equals(name)).findFirst().orElseThrow();
    }

    @Test
    void every_class_path_jar_is_reported_and_only_those_with_a_loaded_class_count_as_loaded() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        Path lib = jar(dir.resolve("lib/lib-1.0.jar"), "lib", null);
        JarObserver observer = new JarObserver(null);
        observer.capture(List.of(app, lib));

        List<JarObserver.Artifact> artifacts = observer.observe(Set.of(app));

        assertEquals(List.of("app.jar", "lib-1.0.jar"), artifacts.stream().map(a -> a.name).collect(java.util.stream.Collectors.toList()));
        assertTrue(named(artifacts, "app.jar").loaded);
        assertFalse(named(artifacts, "lib-1.0.jar").loaded);
        assertEquals(sha256(lib), named(artifacts, "lib-1.0.jar").digest);
        assertFalse(named(artifacts, "lib-1.0.jar").diskChangedSinceStartup);
    }

    @Test
    void a_jar_replaced_after_start_up_keeps_the_start_up_digest_and_is_flagged() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        Path lib = jar(dir.resolve("lib/lib.jar"), "version 1", null);
        String original = sha256(lib);
        JarObserver observer = new JarObserver(null);
        observer.capture(List.of(app, lib));

        // A deployment without a restart: the new file is renamed into place, the old one moved aside, before the
        // collector hashed anything. The handle opened at start-up still reads the old file.
        Path fresh = jar(dir.resolve("lib/lib.jar.new"), "version 2 with other bytes", null);
        Files.move(lib, dir.resolve("lib/lib.jar.old"));
        Files.move(fresh, lib, StandardCopyOption.ATOMIC_MOVE);
        List<JarObserver.Artifact> artifacts = observer.observe(Set.of(app, lib));

        JarObserver.Artifact reported = named(artifacts, "lib.jar");
        assertEquals(original, reported.digest);
        assertTrue(reported.diskChangedSinceStartup);
    }

    @Test
    void a_jar_replaced_after_the_first_observation_is_flagged() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        Path lib = jar(dir.resolve("lib.jar"), "version 1", null);
        JarObserver observer = new JarObserver(null);
        observer.capture(List.of(app, lib));
        String original = named(observer.observe(Set.of(app, lib)), "lib.jar").digest;

        Path fresh = jar(dir.resolve("lib.jar.new"), "version 2 with other bytes", null);
        Files.move(fresh, lib, StandardCopyOption.REPLACE_EXISTING);
        JarObserver.Artifact after = named(observer.observe(Set.of(app, lib)), "lib.jar");

        assertEquals(original, after.digest);
        assertTrue(after.diskChangedSinceStartup);
    }

    @Test
    void a_jar_outside_the_start_up_class_path_is_added_when_a_class_is_first_loaded_from_it() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        Path plugin = jar(dir.resolve("webapps/shop/WEB-INF/lib/plugin.jar"), "plugin", null);
        JarObserver observer = new JarObserver(null);
        observer.capture(List.of(app));

        List<JarObserver.Artifact> artifacts = observer.observe(Set.of(app, plugin));

        assertEquals(sha256(plugin), named(artifacts, "plugin.jar").digest);
        assertTrue(named(artifacts, "plugin.jar").loaded);
    }

    @Test
    void nothing_loaded_from_a_jar_is_not_an_observation() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        JarObserver observer = new JarObserver(null);
        observer.capture(List.of(app));

        assertThrows(IOException.class, () -> observer.observe(Set.of()));
    }

    @Test
    void the_collector_never_reports_its_own_jar() throws Exception {
        Path app = jar(dir.resolve("app.jar"), "app", null);
        Path self = jar(dir.resolve("aftory-collector.jar"), "agent", null);
        JarObserver observer = new JarObserver(self);
        observer.capture(List.of(app, self));

        List<JarObserver.Artifact> artifacts = observer.observe(Set.of(app, self));

        assertEquals(1, artifacts.size());
        assertEquals("app.jar", artifacts.get(0).name);
    }

    @Test
    void java_jar_follows_the_class_path_of_the_manifest() throws Exception {
        jar(dir.resolve("lib/a.jar"), "a", null);
        jar(dir.resolve("lib/b c.jar"), "b", null);
        Path app = jar(dir.resolve("app.jar"), "app", "lib/a.jar lib/b%20c.jar ../outside.jar");

        List<Path> paths = JarObserver.startupClassPath(app.toString(), null);

        assertEquals(app.toAbsolutePath(), paths.get(0));
        assertTrue(paths.contains(dir.resolve("lib/a.jar").toAbsolutePath()));
        assertTrue(paths.contains(dir.resolve("lib/b c.jar").toAbsolutePath()));
    }

    @Test
    void a_module_path_directory_is_read_for_jars_and_a_class_directory_is_skipped() throws Exception {
        Path modules = Files.createDirectories(dir.resolve("mods"));
        jar(modules.resolve("m.jar"), "m", null);
        Path classes = Files.createDirectories(dir.resolve("classes"));

        List<Path> paths = JarObserver.startupClassPath(classes.toString(), modules.toString());

        assertEquals(List.of(modules.resolve("m.jar").toAbsolutePath()), paths);
    }

    @Test
    void code_sources_name_the_file_on_disk() throws Exception {
        assertEquals(Path.of("/app/lib/x.jar"), JarObserver.codeSourceFile(new URL("file:/app/lib/x.jar")));
        assertEquals(Path.of("/app/lib/a b.jar"), JarObserver.codeSourceFile("file:/app/lib/a%20b.jar"));
        // Spring Boot fat jars: the nested JAR is reported as the outer file, the one a release manifest can name.
        assertEquals(Path.of("/app/app.jar"), JarObserver.codeSourceFile("jar:file:/app/app.jar!/BOOT-INF/lib/x.jar!/"));
        assertEquals(Path.of("/app/app.jar"), JarObserver.codeSourceFile("jar:nested:/app/app.jar/!BOOT-INF/lib/x.jar!/"));
        assertEquals(Path.of("/app/app.jar"), JarObserver.codeSourceFile("nested:/app/app.jar/!BOOT-INF/classes/!/"));
        // The JDK's own modules and class directories have no file a release could name.
        assertNull(JarObserver.codeSourceFile("jrt:/java.base"));
        assertNull(JarObserver.codeSourceFile(new URL("file:/app/classes/")));
        assertNull(JarObserver.codeSourceFile((URL) null));
    }
}
