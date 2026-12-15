// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.sun.net.httpserver.HttpServer;
import java.io.IOException;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.ZoneOffset;
import java.util.List;
import java.util.Map;
import java.util.Properties;
import java.util.concurrent.ConcurrentLinkedQueue;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.logging.Handler;
import java.util.logging.LogRecord;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;

class AftoryCollectorTest {
    private static final Instant STARTED = Instant.parse("2026-12-15T08:00:00.123Z");
    private static final Clock CLOCK = Clock.fixed(Instant.parse("2026-12-15T09:30:00.456Z"), ZoneOffset.UTC);
    private static final List<JarObserver.Artifact> JARS = List.of(new JarObserver.Artifact("app.jar", "a".repeat(64), false, true),
        new JarObserver.Artifact("lib-1.0.jar", "b".repeat(64), false, false));

    private HttpServer server;
    private final ConcurrentLinkedQueue<String> bodies = new ConcurrentLinkedQueue<>();
    private final ConcurrentLinkedQueue<Map<String, List<String>>> headers = new ConcurrentLinkedQueue<>();
    private final CountDownLatch hang = new CountDownLatch(1);

    /** A receiver that answers every request with the given status, body and headers. */
    private String serve(int status, String body, String... extraHeaders) throws IOException {
        server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        server.createContext("/", exchange -> {
            bodies.add(new String(exchange.getRequestBody().readAllBytes(), StandardCharsets.UTF_8));
            headers.add(exchange.getRequestHeaders());
            if (status == 0) {
                try {
                    hang.await(30, TimeUnit.SECONDS);
                } catch (InterruptedException e) {
                    Thread.currentThread().interrupt();
                }
            }
            for (int i = 0; i < extraHeaders.length; i += 2) {
                exchange.getResponseHeaders().add(extraHeaders[i], extraHeaders[i + 1]);
            }
            byte[] bytes = body.getBytes(StandardCharsets.UTF_8);
            exchange.sendResponseHeaders(status == 0 ? 200 : status, bytes.length == 0 ? -1 : bytes.length);
            if (bytes.length > 0) {
                try (OutputStream out = exchange.getResponseBody()) {
                    out.write(bytes);
                }
            }
            exchange.close();
        });
        server.start();
        return "http://127.0.0.1:" + server.getAddress().getPort();
    }

    @AfterEach
    void stop() {
        hang.countDown();
        if (server != null) {
            server.stop(0);
        }
    }

    static CollectorSettings settings(String endpoint, String... more) {
        Properties p = CollectorSettingsTest.file("enabled", "true", "endpoint", endpoint, "installationExternalId", "lab-java-prod", "nodeExternalId", "j1",
            "requestTimeout", "PT1S", "maxRetryDelay", "PT20S");
        for (int i = 0; i < more.length; i += 2) {
            p.setProperty(more[i], more[i + 1]);
        }
        return CollectorSettings.from(p, Map.of(), CollectorSettingsTest.token()::get);
    }

    static AftoryCollector collector(CollectorSettings settings, AftoryCollector.Observation observation) {
        return new AftoryCollector(settings, observation, STARTED, "Java 21 (Test)", CLOCK);
    }

    @Test
    void an_observation_is_one_ingest_event_with_the_token_only_in_the_header() throws Exception {
        AftoryCollector c = collector(settings(serve(202, "{\"validation\":\"accepted\"}")), () -> JARS);

        assertTrue(c.observe());
        assertNull(c.deliver());

        String body = bodies.peek();
        assertEquals("{\"schemaVersion\":1,\"eventId\":\"jvm-j1-1797321600123-1797327000456\",\"kind\":\"runtime\",\"installationExternalId\":\"lab-java-prod\","
            + "\"nodeExternalId\":\"j1\",\"observedAt\":\"2026-12-15T09:30:00.456Z\",\"processStartedAt\":\"2026-12-15T08:00:00.123Z\","
            + "\"method\":\"collector-sdk-jvm-v1\",\"runtime\":\"Java 21 (Test)\",\"artifacts\":[{\"name\":\"app.jar\",\"algorithm\":\"sha256\",\"digest\":\""
            + "a".repeat(64) + "\",\"diskChangedSinceStartup\":false},{\"name\":\"lib-1.0.jar\",\"algorithm\":\"sha256\",\"digest\":\"" + "b".repeat(64)
            + "\",\"diskChangedSinceStartup\":false,\"loaded\":false}]}", body);
        assertFalse(body.contains("aft_src_secret"));
        Map<String, List<String>> h = headers.peek();
        assertEquals(List.of("Bearer aft_src_secret"), h.get("Authorization"));
        assertEquals(List.of(AftoryCollector.USER_AGENT), h.get("User-agent"));
        CollectorStatus s = c.status();
        assertEquals(0, s.queued());
        assertNotNull(s.lastDeliveredAt());
        assertNull(s.lastFailure());
        assertFalse(s.toString().contains("aft_src_secret"));
    }

    @Test
    void a_heartbeat_is_a_new_event_and_the_claimed_release_is_sent_as_a_claim() throws Exception {
        AtomicInteger tick = new AtomicInteger();
        Clock moving = new Clock() {
            @Override
            public java.time.ZoneId getZone() {
                return ZoneOffset.UTC;
            }

            @Override
            public Clock withZone(java.time.ZoneId zone) {
                return this;
            }

            @Override
            public Instant instant() {
                return CLOCK.instant().plusSeconds(tick.getAndIncrement());
            }
        };
        AftoryCollector c = new AftoryCollector(settings(serve(202, ""), "claimedReleaseExternalId", "lab-java-b102"), () -> JARS, STARTED, "Java", moving);

        c.observe();
        c.observe();
        c.deliver();

        List<String> sent = List.copyOf(bodies);
        assertEquals(2, sent.size());
        assertFalse(sent.get(0).equals(sent.get(1)));
        assertTrue(sent.get(0).contains("\"claimedReleaseExternalId\":\"lab-java-b102\""));
        assertTrue(sent.get(1).contains("\"processStartedAt\":\"2026-12-15T08:00:00.123Z\""));
    }

    @Test
    void refusals_are_not_retried_and_count_as_dropped() throws Exception {
        for (int status : new int[] {400, 401, 403, 409, 413, 415}) {
            AftoryCollector c = collector(settings(serve(status, "")), () -> JARS);
            c.observe();

            assertNull(c.deliver());
            CollectorStatus s = c.status();
            String expected = status == 401 ? AftoryCollector.UNAUTHORIZED : status == 403 ? AftoryCollector.FORBIDDEN : AftoryCollector.REJECTED;
            assertEquals(expected, s.lastFailure(), "status " + status);
            assertEquals(0, s.queued());
            assertEquals(1, s.dropped());
            server.stop(0);
        }
    }

    @Test
    void a_redirect_is_not_followed_so_the_token_never_leaves_for_another_address() throws Exception {
        AftoryCollector c = collector(settings(serve(302, "", "Location", "https://elsewhere.example/steal")), () -> JARS);
        c.observe();

        assertNull(c.deliver());
        assertEquals(1, bodies.size());
        assertEquals(AftoryCollector.REJECTED, c.status().lastFailure());
    }

    @Test
    void server_errors_keep_the_event_and_back_off() throws Exception {
        AftoryCollector c = collector(settings(serve(503, "")), () -> JARS);
        c.observe();

        Duration wait = c.deliver();

        assertNotNull(wait);
        assertTrue(wait.toMillis() >= 1600 && wait.toMillis() <= 2400, wait.toString());
        assertEquals(AftoryCollector.SERVER_ERROR, c.status().lastFailure());
        assertEquals(1, c.status().queued());
    }

    @Test
    void retry_after_is_obeyed_up_to_the_maximum() throws Exception {
        AftoryCollector c = collector(settings(serve(429, "", "Retry-After", "7")), () -> JARS);
        c.observe();
        assertEquals(Duration.ofSeconds(7), c.deliver());
        server.stop(0);

        AftoryCollector capped = collector(settings(serve(429, "", "Retry-After", "3600")), () -> JARS);
        capped.observe();
        assertEquals(Duration.ofSeconds(20), capped.deliver());
        assertEquals(AftoryCollector.RATE_LIMITED, capped.status().lastFailure());
    }

    @Test
    void retry_delays_double_up_to_the_maximum() {
        Duration max = Duration.ofMinutes(5);
        assertEquals(Duration.ofSeconds(2), AftoryCollector.retryDelay(1, max));
        assertEquals(Duration.ofSeconds(4), AftoryCollector.retryDelay(2, max));
        assertEquals(Duration.ofSeconds(8), AftoryCollector.retryDelay(3, max));
        assertEquals(max, AftoryCollector.retryDelay(20, max));
    }

    @Test
    void an_unreachable_or_silent_aftory_keeps_the_event_and_never_blocks_for_long() throws Exception {
        AftoryCollector down = collector(settings("http://127.0.0.1:9"), () -> JARS);
        down.observe();
        assertNotNull(down.deliver());
        assertEquals(AftoryCollector.UNREACHABLE, down.status().lastFailure());

        AftoryCollector silent = collector(settings(serve(0, "")), () -> JARS);
        silent.observe();
        long start = System.nanoTime();
        assertNotNull(silent.deliver());
        assertTrue(Duration.ofNanos(System.nanoTime() - start).compareTo(Duration.ofSeconds(5)) < 0);
        assertEquals(AftoryCollector.TIMEOUT, silent.status().lastFailure());
        assertEquals(1, silent.status().queued());
    }

    @Test
    void the_queue_is_bounded_and_drops_the_oldest() throws Exception {
        AftoryCollector c = collector(settings("http://127.0.0.1:9", "maxQueuedEvents", "2"), () -> JARS);
        for (int i = 0; i < 5; i++) {
            c.observe();
        }

        assertEquals(2, c.status().queued());
        assertEquals(3, c.status().dropped());
    }

    @Test
    void an_unobservable_jvm_or_an_oversized_event_sends_nothing() throws Exception {
        AftoryCollector broken = collector(settings(serve(202, "")), () -> {
            throw new IOException("No class of the application is loaded from a JAR file.");
        });
        assertFalse(broken.observe());
        assertEquals(AftoryCollector.NOT_OBSERVED, broken.status().lastFailure());

        AftoryCollector big = collector(settings(server == null ? "http://127.0.0.1:9" : "http://127.0.0.1:" + server.getAddress().getPort()).withMaxEventBytes(100),
            () -> JARS);
        assertFalse(big.observe());
        assertEquals(AftoryCollector.TOO_LARGE, big.status().lastFailure());
        assertNull(big.deliver());
        assertTrue(bodies.isEmpty());
    }

    @Test
    void a_quarantined_observation_is_logged_with_its_reasons() throws Exception {
        AftoryCollector c = collector(settings(serve(202, "{\"validation\":\"quarantined\",\"validationReasons\":[\"method_not_in_policy\",\"node_unknown\"]}")),
            () -> JARS);
        ConcurrentLinkedQueue<String> messages = new ConcurrentLinkedQueue<>();
        Handler handler = new Handler() {
            @Override
            public void publish(LogRecord record) {
                messages.add(record.getMessage());
            }

            @Override
            public void flush() {
            }

            @Override
            public void close() {
            }
        };
        AftoryCollector.LOG.addHandler(handler);
        try {
            c.observe();
            c.deliver();
        } finally {
            AftoryCollector.LOG.removeHandler(handler);
        }

        assertTrue(messages.stream().anyMatch(m -> m.contains("quarantined") && m.contains("method_not_in_policy, node_unknown")), messages.toString());
        assertTrue(messages.stream().noneMatch(m -> m.contains("aft_src_secret")));
    }

    @Test
    void a_disabled_collector_observes_and_sends_nothing() {
        CollectorSettings off = CollectorSettings.from(new Properties(), Map.of(), CollectorSettingsTest.token()::get);
        AftoryCollector c = collector(off, () -> JARS);

        assertFalse(c.observe());
        assertEquals("not_enabled", c.status().disabledReason());
        c.run();
    }

    @Test
    void long_event_ids_are_hashed_to_the_contract_limit() {
        String id = RuntimeEvent.eventId("n".repeat(120), STARTED, CLOCK.instant());
        assertTrue(id.length() <= 128);
        assertTrue(id.startsWith("jvm-"));
    }

    @Test
    void names_are_escaped_as_json() {
        StringBuilder sb = new StringBuilder();
        RuntimeEvent.string(sb, "a\"b\\c\u0001");
        assertEquals("\"a\\\"b\\\\c\\u0001\"", sb.toString());
    }
}
