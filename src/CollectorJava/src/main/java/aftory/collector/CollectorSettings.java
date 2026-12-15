// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.net.InetAddress;
import java.net.URI;
import java.net.URISyntaxException;
import java.time.Duration;
import java.time.format.DateTimeParseException;
import java.util.Locale;
import java.util.Map;
import java.util.Properties;
import java.util.function.Function;
import java.util.regex.Pattern;

/**
 * Settings of the Collector SDK after opt-in, opt-out and validation (docs/58): either usable, or the reason the
 * collector stays off. A misconfiguration disables the collector; it never throws into the application.
 */
public final class CollectorSettings {
    /** Environment variable that turns the collector off on this machine, whatever the application says (FR-078). */
    public static final String OPT_OUT_VARIABLE = "AFTORY_COLLECTOR_DISABLED";
    /** Environment variable with the source credential. The token is never read from a file or a system property. */
    public static final String TOKEN_VARIABLE = "AFTORY_COLLECTOR_TOKEN";
    /** Prefix of the system properties that override the settings file, e.g. -Daftory.collector.enabled=true. */
    public static final String PROPERTY_PREFIX = "aftory.collector.";

    static final Duration MIN_HEARTBEAT = Duration.ofSeconds(10);
    static final Duration MAX_HEARTBEAT = Duration.ofHours(24);
    private static final Pattern EXTERNAL_ID = Pattern.compile("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$");

    final boolean enabled;
    final String disabledReason;
    final URI ingestUri;
    final String token;
    final String installationExternalId;
    final String nodeExternalId;
    final String claimedReleaseExternalId;
    final Duration heartbeatInterval;
    final int maxQueuedEvents;
    final Duration requestTimeout;
    final Duration maxRetryDelay;
    final int maxEventBytes;

    private CollectorSettings(boolean enabled, String disabledReason, URI ingestUri, String token, String installation, String node, String claimed,
            Duration heartbeat, int maxQueued, Duration timeout, Duration maxRetry, int maxEventBytes) {
        this.enabled = enabled;
        this.disabledReason = disabledReason;
        this.ingestUri = ingestUri;
        this.token = token;
        this.installationExternalId = installation;
        this.nodeExternalId = node;
        this.claimedReleaseExternalId = claimed;
        this.heartbeatInterval = heartbeat;
        this.maxQueuedEvents = maxQueued;
        this.requestTimeout = timeout;
        this.maxRetryDelay = maxRetry;
        this.maxEventBytes = maxEventBytes;
    }

    public boolean enabled() {
        return enabled;
    }

    /** Null when enabled; otherwise opted_out, not_enabled, endpoint_invalid, token_missing, identity_invalid or a setting_invalid code. */
    public String disabledReason() {
        return disabledReason;
    }

    public String nodeExternalId() {
        return nodeExternalId;
    }

    public String installationExternalId() {
        return installationExternalId;
    }

    public Duration heartbeatInterval() {
        return heartbeatInterval;
    }

    /** Cheap check for the agent's start-up path: true only when opted in and not opted out. Nothing else is read there. */
    static boolean wanted(Properties file, Map<String, String> properties, Function<String, String> environment) {
        String optOut = environment.apply(OPT_OUT_VARIABLE);
        if (optOut != null && (optOut.trim().equalsIgnoreCase("1") || optOut.trim().equalsIgnoreCase("true") || optOut.trim().equalsIgnoreCase("yes"))) {
            return false;
        }
        String enabled = properties.get(PROPERTY_PREFIX + "enabled");
        return "true".equalsIgnoreCase((enabled != null ? enabled : file.getProperty("enabled", "")).trim());
    }

    /**
     * Opt-out first, then opt-in, then everything a request needs. {@code file} is the settings file (may be empty),
     * {@code properties} the JVM system properties, which win over the file.
     */
    public static CollectorSettings from(Properties file, Map<String, String> properties, Function<String, String> environment) {
        Function<String, String> value = key -> {
            String fromProperty = properties.get(PROPERTY_PREFIX + key);
            String raw = fromProperty != null ? fromProperty : file.getProperty(key);
            return raw == null || raw.isBlank() ? null : raw.trim();
        };
        String node = value.apply("nodeExternalId");
        if (node == null) {
            node = machineName();
        }
        String installation = value.apply("installationExternalId");
        String token = environment.apply(TOKEN_VARIABLE);
        token = token == null || token.isBlank() ? null : token.trim();

        Duration heartbeat;
        int maxQueued;
        Duration timeout;
        Duration maxRetry;
        try {
            heartbeat = duration(value.apply("heartbeatInterval"), Duration.ofMinutes(15));
            maxQueued = value.apply("maxQueuedEvents") == null ? 10 : Integer.parseInt(value.apply("maxQueuedEvents"));
            timeout = duration(value.apply("requestTimeout"), Duration.ofSeconds(10));
            maxRetry = duration(value.apply("maxRetryDelay"), Duration.ofMinutes(5));
        } catch (NumberFormatException | DateTimeParseException e) {
            return off("setting_invalid", installation, node);
        }

        String optOut = environment.apply(OPT_OUT_VARIABLE);
        if (optOut != null && (optOut.trim().equalsIgnoreCase("1") || optOut.trim().equalsIgnoreCase("true") || optOut.trim().equalsIgnoreCase("yes"))) {
            return off("opted_out", installation, node);
        }
        if (!"true".equalsIgnoreCase(value.apply("enabled"))) {
            return off("not_enabled", installation, node);
        }
        URI ingest = ingestUri(value.apply("endpoint"));
        if (ingest == null) {
            return off("endpoint_invalid", installation, node);
        }
        if (token == null) {
            return off("token_missing", installation, node);
        }
        String claimed = value.apply("claimedReleaseExternalId");
        if (installation == null || !EXTERNAL_ID.matcher(installation).matches() || !EXTERNAL_ID.matcher(node).matches()
                || (claimed != null && !EXTERNAL_ID.matcher(claimed).matches())) {
            return off("identity_invalid", installation, node);
        }
        if (heartbeat.compareTo(MIN_HEARTBEAT) < 0 || heartbeat.compareTo(MAX_HEARTBEAT) > 0) {
            return off("heartbeat_invalid", installation, node);
        }
        if (maxQueued < 1 || maxQueued > 1000 || timeout.isNegative() || timeout.isZero() || maxRetry.compareTo(Duration.ofSeconds(2)) < 0) {
            return off("setting_invalid", installation, node);
        }
        return new CollectorSettings(true, null, ingest, token, installation, node, claimed, heartbeat, maxQueued, timeout, maxRetry, 1024 * 1024);
    }

    /** Test seam: the same rules with another event limit. */
    CollectorSettings withMaxEventBytes(int bytes) {
        return new CollectorSettings(enabled, disabledReason, ingestUri, token, installationExternalId, nodeExternalId, claimedReleaseExternalId,
            heartbeatInterval, maxQueuedEvents, requestTimeout, maxRetryDelay, bytes);
    }

    private static CollectorSettings off(String reason, String installation, String node) {
        return new CollectorSettings(false, reason, null, null, installation == null ? "" : installation, node, null, Duration.ofMinutes(15), 10,
            Duration.ofSeconds(10), Duration.ofMinutes(5), 1024 * 1024);
    }

    /** https, or http only to this machine; no credentials in the address. */
    static URI ingestUri(String endpoint) {
        if (endpoint == null) {
            return null;
        }
        try {
            URI uri = new URI(endpoint);
            if (!uri.isAbsolute() || uri.getHost() == null || uri.getRawUserInfo() != null || uri.getRawQuery() != null || uri.getRawFragment() != null) {
                return null;
            }
            String scheme = uri.getScheme().toLowerCase(Locale.ROOT);
            boolean loopback = "localhost".equalsIgnoreCase(uri.getHost()) || uri.getHost().startsWith("127.") || "[::1]".equals(uri.getHost());
            if (!"https".equals(scheme) && !("http".equals(scheme) && loopback)) {
                return null;
            }
            String base = endpoint.endsWith("/") ? endpoint : endpoint + "/";
            return new URI(base).resolve("api/v1/ingest/events");
        } catch (URISyntaxException | IllegalArgumentException e) {
            return null;
        }
    }

    /** ISO-8601 (PT15M) or a number of seconds. */
    static Duration duration(String text, Duration fallback) {
        if (text == null) {
            return fallback;
        }
        return text.chars().allMatch(Character::isDigit) ? Duration.ofSeconds(Long.parseLong(text)) : Duration.parse(text);
    }

    /** The machine name in lower case: stays the same across restarts and updates of the application. */
    static String machineName() {
        String name = System.getenv("HOSTNAME");
        if (name == null || name.isBlank()) {
            name = System.getenv("COMPUTERNAME");
        }
        if (name == null || name.isBlank()) {
            try {
                name = InetAddress.getLocalHost().getHostName();
            } catch (java.io.IOException e) {
                name = "unknown-node";
            }
        }
        return name.trim().toLowerCase(Locale.ROOT);
    }
}
