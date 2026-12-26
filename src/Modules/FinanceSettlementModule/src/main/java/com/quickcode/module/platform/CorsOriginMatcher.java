package com.quickcode.module.platform;

import java.util.Arrays;
import java.util.List;

public final class CorsOriginMatcher {
    private CorsOriginMatcher() {}

    public static List<String> parseOriginsList(String raw) {
        if (raw == null) return List.of();
        return Arrays.stream(raw.split("[,;]"))
                .map(String::trim)
                .filter(origin -> origin.startsWith("https://") || origin.startsWith("http://"))
                .filter(origin -> !origin.contains("*"))
                .distinct()
                .toList();
    }
}
