// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.io.IOException;
import java.io.InputStream;
import java.lang.instrument.Instrumentation;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.security.CodeSource;
import java.security.ProtectionDomain;
import java.time.Clock;
import java.time.Instant;
import java.util.HashMap;
import java.util.HashSet;
import java.util.IdentityHashMap;
import java.util.Map;
import java.util.Properties;
import java.util.Set;
import java.util.logging.Level;

/**
 * Entry point of the Java agent (docs/58 §1): {@code java -javaagent:aftory-collector.jar[=settings.properties] ...},
 * or Launcher-Agent-Class in the application's own manifest. The start-up path only reads the settings' opt-in, opens
 * the class path's JARs and starts one daemon thread; it never throws into the application and never waits for Aftory.
 */
public final class Agent {
    private Agent() {
    }

    public static void premain(String args, Instrumentation instrumentation) {
        start(args, instrumentation);
    }

    public static void agentmain(String args, Instrumentation instrumentation) {
        start(args, instrumentation);
    }

    private static void start(String args, Instrumentation instrumentation) {
        try {
            if (AftoryCollector.current() != null) {
                return;
            }
            Properties file = settingsFile(args);
            Map<String, String> properties = systemProperties();
            if (!CollectorSettings.wanted(file, properties, System::getenv)) {
                // Off: nothing opened, nothing started. Say why only on the collector's own logger.
                AftoryCollector.LOG.fine("Aftory collector is off (not enabled or opted out).");
                return;
            }
            Path self = ownJar();
            JarObserver observer = new JarObserver(self);
            observer.capture(JarObserver.startupClassPath(System.getProperty("java.class.path"), System.getProperty("jdk.module.path")));
            Instant started = ProcessHandle.current().info().startInstant().orElse(Instant.now());
            Thread thread = new Thread(() -> {
                CollectorSettings settings = CollectorSettings.from(file, properties, System::getenv);
                AftoryCollector collector = new AftoryCollector(settings, () -> observer.observe(loadedJars(instrumentation)), started, runtime(),
                    Clock.systemUTC());
                AftoryCollector.setCurrent(collector);
                collector.run();
            }, "aftory-collector");
            thread.setDaemon(true);
            thread.setPriority(Thread.MIN_PRIORITY);
            thread.start();
        } catch (RuntimeException | LinkageError e) {
            AftoryCollector.LOG.log(Level.WARNING, "Aftory collector could not start: " + e.getClass().getSimpleName());
        }
    }

    /** The JAR files that at least one loaded class came from. One look per protection domain, not per class. */
    static Set<Path> loadedJars(Instrumentation instrumentation) {
        Set<Path> jars = new HashSet<>();
        Map<ProtectionDomain, Boolean> seen = new IdentityHashMap<>();
        for (Class<?> type : instrumentation.getAllLoadedClasses()) {
            try {
                ProtectionDomain domain = type.getProtectionDomain();
                if (domain == null || seen.put(domain, Boolean.TRUE) != null) {
                    continue;
                }
                CodeSource source = domain.getCodeSource();
                Path path = source == null ? null : JarObserver.codeSourceFile(source.getLocation());
                if (path != null) {
                    jars.add(path);
                }
            } catch (RuntimeException e) {
                // A class whose domain cannot be read says nothing about a JAR.
            }
        }
        return jars;
    }

    private static Properties settingsFile(String args) {
        Properties file = new Properties();
        String path = args == null || args.isBlank() ? System.getProperty(CollectorSettings.PROPERTY_PREFIX + "config") : args.trim();
        if (path == null || path.isBlank()) {
            return file;
        }
        try (InputStream in = Files.newInputStream(Paths.get(path))) {
            file.load(in);
            file.remove("token");
        } catch (IOException | RuntimeException e) {
            AftoryCollector.LOG.warning("Aftory collector settings file could not be read: " + e.getClass().getSimpleName());
        }
        return file;
    }

    private static Map<String, String> systemProperties() {
        Map<String, String> map = new HashMap<>();
        for (String name : System.getProperties().stringPropertyNames()) {
            if (name.startsWith(CollectorSettings.PROPERTY_PREFIX) && !name.equals(CollectorSettings.PROPERTY_PREFIX + "token")) {
                map.put(name, System.getProperty(name));
            }
        }
        return map;
    }

    private static Path ownJar() {
        try {
            CodeSource source = Agent.class.getProtectionDomain().getCodeSource();
            return source == null ? null : Paths.get(source.getLocation().toURI());
        } catch (Exception e) {
            return null;
        }
    }

    static String runtime() {
        return "Java " + System.getProperty("java.runtime.version", System.getProperty("java.version", "?")) + " ("
            + System.getProperty("java.vendor", "?") + ")";
    }
}
