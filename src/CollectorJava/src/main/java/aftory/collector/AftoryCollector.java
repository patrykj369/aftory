// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.List;
import java.util.concurrent.ThreadLocalRandom;
import java.util.logging.Level;
import java.util.logging.Logger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * The Collector SDK for the JVM (PSCP-089, docs/58): observes its own JVM at start-up and on a heartbeat, and pushes
 * each observation to the operator's Aftory over HTTPS with a source credential. Outbound only: it opens no port, and
 * a response is only ever a delivery receipt, never something to execute. Nothing it does can block or fail the
 * application: it runs on one daemon thread, observations queue in a bounded buffer, deliveries retry with a capped
 * backoff, and every error is caught, counted and logged without the token.
 */
public final class AftoryCollector {
    /** Evidence method of these observations; a tenant's evidence policy must list it (docs/58 §4). */
    public static final String METHOD = "collector-sdk-jvm-v1";
    public static final String USER_AGENT = "aftory-collector-jvm/0.1";

    public static final String UNAUTHORIZED = "unauthorized";
    public static final String FORBIDDEN = "forbidden";
    public static final String REJECTED = "rejected";
    public static final String RATE_LIMITED = "rate_limited";
    public static final String SERVER_ERROR = "server_error";
    public static final String TIMEOUT = "timeout";
    public static final String UNREACHABLE = "unreachable";
    public static final String NOT_OBSERVED = "not_observed";
    public static final String TOO_LARGE = "too_large";

    static final Logger LOG = Logger.getLogger("aftory.collector");
    private static final Pattern QUARANTINED = Pattern.compile("\"validation\"\\s*:\\s*\"quarantined\"");
    private static final Pattern REASONS = Pattern.compile("\"validationReasons\"\\s*:\\s*\\[([^\\]]*)\\]");
    private static volatile AftoryCollector current;

    /** What a run of the observation gives: the JARs, or an exception when the JVM could not be observed. */
    interface Observation {
        List<JarObserver.Artifact> read() throws IOException;
    }

    private final CollectorSettings settings;
    private final Observation observation;
    private final Instant processStartedAt;
    private final String runtime;
    private final Clock clock;
    private final Deque<String> queue = new ArrayDeque<>();
    private final Object gate = new Object();
    private Instant lastObserved;
    private Instant lastDelivered;
    private String lastFailure;
    private Instant lastFailureAt;
    private int failures;
    private long dropped;
    private volatile boolean stopped;

    AftoryCollector(CollectorSettings settings, Observation observation, Instant processStartedAt, String runtime, Clock clock) {
        this.settings = settings;
        this.observation = observation;
        this.processStartedAt = processStartedAt;
        this.runtime = runtime;
        this.clock = clock;
    }

    /** The collector of this JVM, or null when the agent is not loaded. */
    public static AftoryCollector current() {
        return current;
    }

    static void setCurrent(AftoryCollector collector) {
        current = collector;
    }

    public CollectorSettings settings() {
        return settings;
    }

    public CollectorStatus status() {
        synchronized (gate) {
            return new CollectorStatus(settings.enabled, settings.disabledReason, lastObserved, lastDelivered, lastFailure, lastFailureAt, failures,
                queue.size(), dropped);
        }
    }

    /** Observes the JVM once and queues the event. False when disabled or when there is nothing trustworthy to send. */
    public boolean observe() {
        if (!settings.enabled) {
            return false;
        }
        String body;
        try {
            List<JarObserver.Artifact> artifacts = observation.read();
            Instant observedAt = clock.instant();
            body = RuntimeEvent.json(settings, processStartedAt, observedAt, runtime, artifacts);
            synchronized (gate) {
                lastObserved = observedAt;
            }
        } catch (IOException | RuntimeException e) {
            // No event: Aftory keeps what it knew and freshness shows the gap.
            fail(NOT_OBSERVED, "The JVM could not be observed: " + e.getMessage(), false);
            return false;
        }
        if (body.getBytes(StandardCharsets.UTF_8).length > settings.maxEventBytes) {
            fail(TOO_LARGE, "The observation is larger than the event limit and was not sent.", false);
            return false;
        }
        synchronized (gate) {
            while (queue.size() >= settings.maxQueuedEvents) {
                queue.removeFirst();
                dropped++;
            }
            queue.addLast(body);
        }
        return true;
    }

    /**
     * Sends the queued observations, oldest first, until the queue is empty or a delivery fails for a reason that may
     * pass. Returns how long to wait before trying again, or null when there is nothing to retry.
     */
    public Duration deliver() throws InterruptedException {
        while (settings.enabled && !stopped) {
            String body;
            synchronized (gate) {
                body = queue.peekFirst();
            }
            if (body == null) {
                return null;
            }
            Outcome outcome = send(body);
            if (outcome.retryAfter != null) {
                return outcome.retryAfter;
            }
            synchronized (gate) {
                // Delivered, or refused for good: either way this event is done.
                if (queue.peekFirst() == body) {
                    queue.removeFirst();
                }
                if (!outcome.delivered) {
                    dropped++;
                }
            }
        }
        return null;
    }

    /** Start-up observation, then one every heartbeat; deliveries in between. Returns when stopped or interrupted. */
    void run() {
        if (!settings.enabled) {
            LOG.info("Aftory collector is off (" + settings.disabledReason + ").");
            return;
        }
        LOG.info("Aftory collector reports node " + settings.nodeExternalId + " of installation " + settings.installationExternalId + " to "
            + settings.ingestUri.getScheme() + "://" + settings.ingestUri.getAuthority() + " every " + settings.heartbeatInterval + ".");
        Instant nextObservation = clock.instant();
        while (!stopped) {
            try {
                if (!clock.instant().isBefore(nextObservation)) {
                    nextObservation = clock.instant().plus(settings.heartbeatInterval);
                    observe();
                }
                Duration retry = deliver();
                Duration untilObservation = Duration.between(clock.instant(), nextObservation);
                Duration wait = retry != null && retry.compareTo(untilObservation) < 0 ? retry : untilObservation;
                if (!wait.isNegative() && !wait.isZero()) {
                    Thread.sleep(Math.max(1, wait.toMillis()));
                }
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return;
            } catch (RuntimeException | LinkageError e) {
                // A bug here must not touch the application: note it and carry on at the next heartbeat.
                fail("internal", "Unexpected collector error: " + e.getClass().getSimpleName(), false);
                try {
                    Thread.sleep(30_000);
                } catch (InterruptedException ie) {
                    Thread.currentThread().interrupt();
                    return;
                }
            }
        }
    }

    void stop() {
        stopped = true;
    }

    /** 2 s, 4 s, 8 s ... up to the given maximum; jitter is added by the caller. */
    static Duration retryDelay(int consecutiveFailures, Duration max) {
        int exponent = Math.max(0, Math.min(consecutiveFailures - 1, 30));
        double seconds = 2 * Math.pow(2, exponent);
        return seconds >= max.getSeconds() ? max : Duration.ofMillis((long) (seconds * 1000));
    }

    private static final class Outcome {
        final boolean delivered;
        final Duration retryAfter;

        Outcome(boolean delivered, Duration retryAfter) {
            this.delivered = delivered;
            this.retryAfter = retryAfter;
        }
    }

    /**
     * One POST over HttpURLConnection: light (no extra threads), no redirects (the token must not follow one), no cookies
     * unless the application installed a CookieHandler for itself, the JVM's proxy settings.
     */
    private Outcome send(String body) throws InterruptedException {
        if (Thread.currentThread().isInterrupted()) {
            throw new InterruptedException();
        }
        int status;
        String answer;
        String retryAfterHeader;
        HttpURLConnection connection = null;
        try {
            connection = (HttpURLConnection) settings.ingestUri.toURL().openConnection();
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout((int) Math.min(Integer.MAX_VALUE, settings.requestTimeout.toMillis()));
            connection.setReadTimeout((int) Math.min(Integer.MAX_VALUE, settings.requestTimeout.toMillis()));
            connection.setRequestMethod("POST");
            connection.setDoOutput(true);
            connection.setRequestProperty("Authorization", "Bearer " + settings.token);
            connection.setRequestProperty("User-Agent", USER_AGENT);
            connection.setRequestProperty("Content-Type", "application/json");
            byte[] bytes = body.getBytes(StandardCharsets.UTF_8);
            connection.setFixedLengthStreamingMode(bytes.length);
            try (OutputStream out = connection.getOutputStream()) {
                out.write(bytes);
            }
            status = connection.getResponseCode();
            retryAfterHeader = connection.getHeaderField("Retry-After");
            answer = read(status < 400 ? connection.getInputStream() : connection.getErrorStream());
        } catch (SocketTimeoutException e) {
            fail(TIMEOUT, "Aftory did not answer in time.", false);
            return new Outcome(false, jittered(retryDelay(failures(), settings.maxRetryDelay)));
        } catch (IOException | IllegalArgumentException e) {
            fail(UNREACHABLE, "Aftory could not be reached: " + e.getClass().getSimpleName() + ".", false);
            return new Outcome(false, jittered(retryDelay(failures(), settings.maxRetryDelay)));
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
        if (status == 200 || status == 201 || status == 202) {
            noteReceipt(answer);
            synchronized (gate) {
                lastDelivered = clock.instant();
                failures = 0;
                lastFailure = null;
            }
            return new Outcome(true, null);
        }
        if (status == 429) {
            Duration wait = retryAfterHeader == null ? null : seconds(retryAfterHeader);
            if (wait == null) {
                wait = retryDelay(failures() + 1, settings.maxRetryDelay);
            }
            fail(RATE_LIMITED, "Aftory asked to slow down.", false);
            return new Outcome(false, wait.compareTo(settings.maxRetryDelay) < 0 ? wait : settings.maxRetryDelay);
        }
        if (status >= 500) {
            fail(SERVER_ERROR, "Aftory answered " + status + ".", false);
            return new Outcome(false, jittered(retryDelay(failures(), settings.maxRetryDelay)));
        }
        String code = status == 401 ? UNAUTHORIZED : status == 403 ? FORBIDDEN : REJECTED;
        fail(code, "Aftory refused the observation (" + status + "); it is not sent again.", true);
        return new Outcome(false, null);
    }

    /** A quarantined observation is accepted but does not count: say so in the log, with the reasons, so the vendor can fix the identity. */
    private void noteReceipt(String body) {
        if (body == null || body.length() > 64 * 1024 || !QUARANTINED.matcher(body).find()) {
            return;
        }
        Matcher reasons = REASONS.matcher(body);
        List<String> list = new ArrayList<>();
        if (reasons.find()) {
            for (String part : reasons.group(1).split(",")) {
                String reason = part.trim().replace("\"", "");
                if (!reason.isEmpty()) {
                    list.add(reason);
                }
            }
        }
        LOG.warning("Aftory quarantined the observation of node " + settings.nodeExternalId + ": " + String.join(", ", list) + ".");
    }

    /** At most 64 KiB of the answer: it is only read for the quarantine note. */
    private static String read(InputStream in) throws IOException {
        if (in == null) {
            return "";
        }
        try (InputStream stream = in) {
            byte[] bytes = stream.readNBytes(64 * 1024);
            return new String(bytes, StandardCharsets.UTF_8);
        }
    }

    private static Duration seconds(String header) {
        try {
            long s = Long.parseLong(header.trim());
            return s >= 0 ? Duration.ofSeconds(s) : null;
        } catch (NumberFormatException e) {
            return null;
        }
    }

    private int failures() {
        synchronized (gate) {
            return failures;
        }
    }

    private void fail(String code, String message, boolean warn) {
        synchronized (gate) {
            failures++;
            lastFailure = code;
            lastFailureAt = clock.instant();
        }
        LOG.log(warn ? Level.WARNING : Level.INFO, "Aftory collector: " + message + " [" + code + "]");
    }

    private static Duration jittered(Duration delay) {
        return Duration.ofMillis((long) (delay.toMillis() * (0.8 + ThreadLocalRandom.current().nextDouble() * 0.4)));
    }
}
