// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.conformance;

import aftory.collector.AftoryCollector;
import aftory.collector.CollectorStatus;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;

/** The application the conformance kit talks to (PSCP-105, docs/85 §4). It knows the collector only to show its status. */
public final class App {
    private App() {
    }

    public static void main(String[] args) throws IOException {
        System.out.println(Library.ready());
        BufferedReader in = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
        String command = in.readLine();
        while (command != null && !"stop".equals(command)) {
            if ("status".equals(command)) {
                System.out.println("{\"status\":" + status() + "}");
            }
            command = in.readLine();
        }
    }

    private static String status() {
        AftoryCollector collector = AftoryCollector.current();
        return collector == null ? "{\"enabled\":false,\"disabledReason\":null}" : json(collector.status());
    }

    private static String json(CollectorStatus s) {
        return "{\"enabled\":" + s.enabled()
            + ",\"disabledReason\":" + text(s.disabledReason())
            + ",\"lastObservedAt\":" + text(s.lastObservedAt())
            + ",\"lastDeliveredAt\":" + text(s.lastDeliveredAt())
            + ",\"lastFailure\":" + text(s.lastFailure())
            + ",\"lastFailureAt\":" + text(s.lastFailureAt())
            + ",\"consecutiveFailures\":" + s.consecutiveFailures()
            + ",\"queued\":" + s.queued()
            + ",\"dropped\":" + s.dropped() + "}";
    }

    /** Codes and times only: nothing in them needs escaping. */
    private static String text(Object value) {
        return value == null ? "null" : "\"" + value + "\"";
    }
}
