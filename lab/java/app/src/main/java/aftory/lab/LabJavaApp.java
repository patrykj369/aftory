// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.lab;

import com.sun.net.httpserver.HttpServer;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.Properties;

/**
 * The Java lab application (PSCP-089): synthetic data, one read-only page, no commands. Commons Text is used on every
 * request, so it is really loaded in the process only once the first request came in.
 */
public final class LabJavaApp {
    private LabJavaApp() {
    }

    public static void main(String[] args) throws IOException {
        Properties lab = new Properties();
        try (InputStream in = LabJavaApp.class.getResourceAsStream("/lab.properties")) {
            lab.load(in);
        }
        String installation = env("LAB_INSTALLATION_ID", "lab-unknown");
        String node = env("LAB_NODE_ID", "node-unknown");
        int port = Integer.parseInt(env("LAB_PORT", "9120"));
        HttpServer server = HttpServer.create(new InetSocketAddress("127.0.0.1", port), 0);
        server.createContext("/", exchange -> {
            String body = "{\"app\":\"Aftory Lab Java App\",\"version\":\"" + Page.escape(lab.getProperty("version"))
                + "\",\"variant\":\"" + Page.escape(lab.getProperty("variant")) + "\",\"installation\":\"" + Page.escape(installation)
                + "\",\"node\":\"" + Page.escape(node) + "\",\"notice\":\"" + Page.escape(Page.greeting(lab.getProperty("variant"))) + "\"}";
            byte[] bytes = body.getBytes(StandardCharsets.UTF_8);
            exchange.getResponseHeaders().set("Content-Type", "application/json");
            exchange.sendResponseHeaders(200, bytes.length);
            try (OutputStream out = exchange.getResponseBody()) {
                out.write(bytes);
            }
        });
        server.start();
        System.out.println("Lab Java app listening on 127.0.0.1:" + port);
    }

    private static String env(String name, String fallback) {
        String value = System.getenv(name);
        return value == null || value.isBlank() ? fallback : value;
    }
}
