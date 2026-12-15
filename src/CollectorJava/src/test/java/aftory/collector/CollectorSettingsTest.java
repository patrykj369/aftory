// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.time.Duration;
import java.util.HashMap;
import java.util.Map;
import java.util.Properties;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class CollectorSettingsTest {
    static Properties file(String... pairs) {
        Properties p = new Properties();
        for (int i = 0; i < pairs.length; i += 2) {
            p.setProperty(pairs[i], pairs[i + 1]);
        }
        return p;
    }

    static Properties valid() {
        return file("enabled", "true", "endpoint", "https://aftory.example", "installationExternalId", "hospital-north-prod", "nodeExternalId", "web-01");
    }

    static CollectorSettings settings(Properties file, Map<String, String> env) {
        return CollectorSettings.from(file, Map.of(), env::get);
    }

    static Map<String, String> token() {
        Map<String, String> env = new HashMap<>();
        env.put(CollectorSettings.TOKEN_VARIABLE, "aft_src_secret");
        return env;
    }

    @Test
    void a_valid_configuration_is_enabled_with_the_ingest_address_and_defaults() {
        CollectorSettings s = settings(valid(), token());

        assertTrue(s.enabled());
        assertNull(s.disabledReason());
        assertEquals("https://aftory.example/api/v1/ingest/events", s.ingestUri.toString());
        assertEquals("web-01", s.nodeExternalId());
        assertEquals(Duration.ofMinutes(15), s.heartbeatInterval());
        assertEquals(10, s.maxQueuedEvents);
        assertEquals(Duration.ofSeconds(10), s.requestTimeout);
    }

    @Test
    void the_jar_alone_sends_nothing_and_the_operator_opt_out_wins() {
        assertEquals("not_enabled", settings(file(), token()).disabledReason());
        Map<String, String> env = token();
        env.put(CollectorSettings.OPT_OUT_VARIABLE, "true");
        assertEquals("opted_out", settings(valid(), env).disabledReason());
        assertFalse(CollectorSettings.wanted(valid(), Map.of(), env::get));
        assertTrue(CollectorSettings.wanted(valid(), Map.of(), token()::get));
        assertFalse(CollectorSettings.wanted(file(), Map.of(), token()::get));
    }

    @Test
    void system_properties_win_over_the_file() {
        CollectorSettings s = CollectorSettings.from(valid(), Map.of("aftory.collector.nodeExternalId", "web-02", "aftory.collector.heartbeatInterval", "30"),
            token()::get);

        assertEquals("web-02", s.nodeExternalId());
        assertEquals(Duration.ofSeconds(30), s.heartbeatInterval());
    }

    @ParameterizedTest
    @CsvSource({
        "http://aftory.example, endpoint_invalid",
        "https://user:pass@aftory.example, endpoint_invalid",
        "ftp://aftory.example, endpoint_invalid",
        "aftory.example, endpoint_invalid",
        "https://aftory.example/?x=1, endpoint_invalid",
    })
    void an_unsafe_endpoint_turns_the_collector_off(String endpoint, String reason) {
        Properties p = valid();
        p.setProperty("endpoint", endpoint);
        assertEquals(reason, settings(p, token()).disabledReason());
    }

    @Test
    void plain_http_is_only_for_this_machine_and_a_base_path_is_kept() {
        Properties p = valid();
        p.setProperty("endpoint", "http://127.0.0.1:8080/aftory");
        assertEquals("http://127.0.0.1:8080/aftory/api/v1/ingest/events", settings(p, token()).ingestUri.toString());
        p.setProperty("endpoint", "http://localhost:8080/");
        assertTrue(settings(p, token()).enabled());
    }

    @Test
    void the_token_comes_only_from_the_environment() {
        Properties p = valid();
        p.setProperty("token", "in-a-file");
        assertEquals("token_missing", settings(p, new HashMap<>()).disabledReason());
        assertEquals("token_missing",
            CollectorSettings.from(valid(), Map.of("aftory.collector.token", "in-a-property"), new HashMap<String, String>()::get).disabledReason());
    }

    @ParameterizedTest
    @CsvSource({
        "installationExternalId, '', identity_invalid",
        "installationExternalId, has space, identity_invalid",
        "nodeExternalId, -leading-dash, identity_invalid",
        "claimedReleaseExternalId, bad id, identity_invalid",
        "heartbeatInterval, 5, heartbeat_invalid",
        "heartbeatInterval, P2D, heartbeat_invalid",
        "heartbeatInterval, soon, setting_invalid",
        "maxQueuedEvents, 0, setting_invalid",
        "maxRetryDelay, PT1S, setting_invalid",
    })
    void a_bad_setting_turns_the_collector_off_with_a_reason(String key, String value, String reason) {
        Properties p = valid();
        p.setProperty(key, value);
        assertEquals(reason, settings(p, token()).disabledReason());
    }

    @Test
    void the_default_node_is_the_machine_name_in_lower_case() {
        Properties p = valid();
        p.remove("nodeExternalId");
        String node = settings(p, token()).nodeExternalId();
        assertEquals(node.toLowerCase(java.util.Locale.ROOT), node);
        assertFalse(node.isBlank());
    }
}
