package com.quickcode.module.platform.http;

import com.fasterxml.jackson.databind.ObjectMapper;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.time.Duration;
import java.util.Map;
import org.springframework.stereotype.Component;

/** Request a target-scoped token without holding the Gateway signing key. */
@Component
public class GatewayServiceTokenGenerator {
    private static final ObjectMapper JSON = new ObjectMapper();
    private static final HttpClient CLIENT = HttpClient.newBuilder()
            .connectTimeout(Duration.ofSeconds(5))
            .followRedirects(HttpClient.Redirect.NEVER).build();

    public String mint(String targetModuleName) {
        String url = System.getenv("QC_GATEWAY_URL");
        String caller = System.getenv("QC_SERVICE_NAME");
        String key = System.getenv("GATEWAY_INTERNAL_TOKEN_KEY");
        if (url == null || url.isBlank() || caller == null || caller.isBlank() || key == null || key.isBlank())
            return null;
        try {
            var request = HttpRequest.newBuilder(URI.create(url).resolve("/api/gateway/service-token"))
                    .timeout(Duration.ofSeconds(5))
                    .header("Content-Type", "application/json")
                    .header("X-QC-Service", caller)
                    .header("X-Gateway-Internal-Key", key)
                    .POST(HttpRequest.BodyPublishers.ofString(JSON.writeValueAsString(
                            Map.of("targetModuleName", targetModuleName, "systemAccess", false))))
                    .build();
            var response = CLIENT.send(request, HttpResponse.BodyHandlers.ofString());
            if (response.statusCode() != 200) return null;
            return JSON.readTree(response.body()).path("token").asText(null);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            return null;
        } catch (java.io.IOException | IllegalArgumentException ex) {
            return null;
        }
    }
}
