package com.quickcode.module.platform;

import jakarta.servlet.http.HttpServletRequest;
import java.util.List;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.web.cors.CorsConfiguration;
import org.springframework.web.cors.CorsConfigurationSource;
import org.springframework.web.filter.CorsFilter;

@Configuration
public class CorsConfig {


    @Bean
    CorsFilter corsFilter() {
        return new CorsFilter(corsConfigurationSource());
    }

    @Bean
    CorsConfigurationSource corsConfigurationSource() {
        return request -> buildForRequest(request);
    }

    static CorsConfiguration buildForRequest(HttpServletRequest request) {
        String raw =
                firstNonBlank(
                        System.getenv("CORS_ALLOW_ORIGINS"),
                        System.getenv("CorsSettings__AllowOrigins"),
                        "");
        List<String> list = CorsOriginMatcher.parseOriginsList(raw);

        CorsConfiguration config = new CorsConfiguration();
        config.setAllowCredentials(false);
        config.setAllowedMethods(List.of("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"));
        config.addAllowedHeader(CorsConfiguration.ALL);
        config.setMaxAge(3600L);

        config.setAllowedOrigins(list);
        return config;
    }

    private static String firstNonBlank(String... values) {
        for (String v : values) {
            if (v != null && !v.isBlank()) {
                return v.trim();
            }
        }
        return "";
    }
}
