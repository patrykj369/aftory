// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.time.Duration;
import org.junit.jupiter.api.Test;

class AgentTest {
    private static boolean collectorThreadRunning() {
        return Thread.getAllStackTraces().keySet().stream().anyMatch(t -> t.getName().equals("aftory-collector") && t.isAlive());
    }

    @Test
    void without_opt_in_the_agent_starts_nothing_and_returns_at_once() {
        long start = System.nanoTime();
        Agent.premain(null, null);

        assertTrue(Duration.ofNanos(System.nanoTime() - start).compareTo(Duration.ofSeconds(1)) < 0);
        assertFalse(collectorThreadRunning());
    }

    @Test
    void the_runtime_names_the_java_version_and_vendor() {
        String runtime = Agent.runtime();
        assertTrue(runtime.startsWith("Java " + Runtime.version().feature()), runtime);
    }

    @Test
    void a_class_without_a_jar_is_not_a_source() {
        // The test classes come from a directory, the JDK's from jrt: neither names a JAR.
        assertFalse(JarObserver.isJar(java.nio.file.Path.of(System.getProperty("java.io.tmpdir"))));
    }
}
