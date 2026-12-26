package com.quickcode.module.platform;

import java.util.Locale;

/** Nest {@code swagger-ui.ts} path checks. */
public final class SwaggerPathUtil {

    private SwaggerPathUtil() {}

    public static boolean isSwaggerPath(String path) {
        if (path == null || path.isBlank()) {
            return false;
        }
        String pathname = path.split("\\?", 2)[0].toLowerCase(Locale.ROOT);
        return pathname.equals("/swagger")
                || pathname.startsWith("/swagger/")
                || pathname.equals("/v3/api-docs")
                || pathname.startsWith("/v3/api-docs/")
                || pathname.equals("/swagger-ui")
                || pathname.startsWith("/swagger-ui/");
    }

    /**
     * Rewrites Gateway/Swashbuckle-style {@code /swagger/*} paths to Springdoc endpoints:
     * <ul>
     *   <li>{@code /swagger/v1/swagger.json} -&gt; {@code /v3/api-docs}</li>
     *   <li>{@code /swagger/{asset}} -&gt; {@code /swagger-ui/{asset}} (including {@code index.html})</li>
     * </ul>
     */
    public static String rewriteSwaggerIndexHtmlUrl(String url) {
        if (url == null) {
            return null;
        }
        int q = url.indexOf('?');
        int hash = url.indexOf('#');
        int end = url.length();
        if (q >= 0) {
            end = q;
        }
        if (hash >= 0 && hash < end) {
            end = hash;
        }
        String pathname = url.substring(0, end);
        String suffix = url.substring(end);
        // Gateway fetches the OpenAPI document from /swagger/v1/swagger.json (Swashbuckle/Nest
        // convention); springdoc serves it at /v3/api-docs, so rewrite before dispatch.
        if ("/swagger/v1/swagger.json".equals(pathname)) {
            return "/v3/api-docs" + suffix;
        }
        if (pathname.startsWith("/swagger/") && pathname.length() > "/swagger/".length()) {
            return "/swagger-ui/" + pathname.substring("/swagger/".length()) + suffix;
        }
        return url;
    }
}
