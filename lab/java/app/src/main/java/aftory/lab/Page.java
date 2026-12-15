// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.lab;

import org.apache.commons.text.StringEscapeUtils;

/** Kept apart from the main class so Commons Text loads with the first request, not at start-up. */
final class Page {
    private Page() {
    }

    static String escape(String value) {
        return StringEscapeUtils.escapeJson(value == null ? "" : value);
    }

    static String greeting(String variant) {
        return "hotfix".equals(variant) ? "Synthetic lab data. Hotfix build." : "Synthetic lab data.";
    }
}
