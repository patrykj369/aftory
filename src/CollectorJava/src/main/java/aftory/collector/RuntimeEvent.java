// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.time.Instant;
import java.time.temporal.ChronoUnit;
import java.util.List;

/** One observation as an ingest event v1 (contracts/schemas/ingest-event.v1.schema.json), kind runtime. */
final class RuntimeEvent {
    private RuntimeEvent() {
    }

    static String json(CollectorSettings settings, Instant processStartedAt, Instant observedAt, String runtime, List<JarObserver.Artifact> artifacts) {
        Instant started = processStartedAt.truncatedTo(ChronoUnit.MILLIS);
        Instant observed = observedAt.truncatedTo(ChronoUnit.MILLIS);
        StringBuilder sb = new StringBuilder(256 + artifacts.size() * 160);
        sb.append("{\"schemaVersion\":1");
        field(sb, "eventId", eventId(settings.nodeExternalId, started, observed));
        field(sb, "kind", "runtime");
        field(sb, "installationExternalId", settings.installationExternalId);
        field(sb, "nodeExternalId", settings.nodeExternalId);
        field(sb, "observedAt", observed.toString());
        field(sb, "processStartedAt", started.toString());
        field(sb, "method", AftoryCollector.METHOD);
        field(sb, "runtime", runtime.length() <= 100 ? runtime : runtime.substring(0, 100));
        if (settings.claimedReleaseExternalId != null) {
            field(sb, "claimedReleaseExternalId", settings.claimedReleaseExternalId);
        }
        sb.append(",\"artifacts\":[");
        for (int i = 0; i < artifacts.size(); i++) {
            JarObserver.Artifact a = artifacts.get(i);
            sb.append(i == 0 ? "{" : ",{");
            sb.append("\"name\":");
            string(sb, a.name);
            sb.append(",\"algorithm\":\"sha256\",\"digest\":");
            if (a.digest == null) {
                sb.append("null");
            } else {
                string(sb, a.digest);
            }
            sb.append(",\"diskChangedSinceStartup\":").append(a.diskChangedSinceStartup);
            if (!a.loaded) {
                sb.append(",\"loaded\":false");
            }
            sb.append('}');
        }
        sb.append("]}");
        return sb.toString();
    }

    /**
     * One id per observation: node, process start and observation time (lab/README.md, conclusion 5). Observing the
     * same process again is a new event; sending the same observation twice is the same one.
     */
    static String eventId(String node, Instant started, Instant observed) {
        String id = "jvm-" + node + "-" + started.toEpochMilli() + "-" + observed.toEpochMilli();
        if (id.length() <= 128) {
            return id;
        }
        try {
            byte[] hash = MessageDigest.getInstance("SHA-256").digest(id.getBytes(StandardCharsets.UTF_8));
            return "jvm-" + JarObserver.hex(hash).substring(0, 40);
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }

    private static void field(StringBuilder sb, String name, String value) {
        sb.append(",\"").append(name).append("\":");
        string(sb, value);
    }

    static void string(StringBuilder sb, String value) {
        sb.append('"');
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            switch (c) {
                case '"':
                    sb.append("\\\"");
                    break;
                case '\\':
                    sb.append("\\\\");
                    break;
                case '\n':
                    sb.append("\\n");
                    break;
                case '\r':
                    sb.append("\\r");
                    break;
                case '\t':
                    sb.append("\\t");
                    break;
                default:
                    if (c < 0x20 || c == 0x2028 || c == 0x2029) {
                        sb.append(String.format("\\u%04x", (int) c));
                    } else {
                        sb.append(c);
                    }
            }
        }
        sb.append('"');
    }
}
