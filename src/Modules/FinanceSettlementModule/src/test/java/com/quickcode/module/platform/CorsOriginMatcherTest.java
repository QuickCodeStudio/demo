package com.quickcode.module.platform;

import static org.junit.jupiter.api.Assertions.*;
import java.util.List;
import org.junit.jupiter.api.Test;

class CorsOriginMatcherTest {
    @Test void acceptsOnlyExplicitOrigins() {
        assertTrue(CorsOriginMatcher.parseOriginsList("").isEmpty());
        assertTrue(CorsOriginMatcher.parseOriginsList("*,https://*.quickcode.net").isEmpty());
        assertEquals(List.of("https://demo-portal.quickcode.net"),
                CorsOriginMatcher.parseOriginsList("https://demo-portal.quickcode.net;*.example.net"));
    }
}
