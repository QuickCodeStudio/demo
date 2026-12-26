package com.quickcode.module.platform;

import jakarta.servlet.FilterChain;
import jakarta.servlet.ServletException;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletRequestWrapper;
import jakarta.servlet.http.HttpServletResponse;
import java.io.IOException;
import org.springframework.web.filter.OncePerRequestFilter;

/** Nest {@code rewriteSwaggerIndexHtmlUrl} — gateway iframe path rewrite. */
public class SwaggerGatewayRewriteFilter extends OncePerRequestFilter {

    private static final String SWAGGER_INITIALIZER_JS = """
            window.onload = function() {
              window.ui = SwaggerUIBundle({
                url: "./v1/swagger.json",
                dom_id: '#swagger-ui',
                deepLinking: true,
                presets: [
                  SwaggerUIBundle.presets.apis,
                  SwaggerUIStandalonePreset
                ],
                plugins: [
                  SwaggerUIBundle.plugins.DownloadUrl
                ],
                layout: "StandaloneLayout"
              });
            };
            """;

    @Override
    protected void doFilterInternal(
            HttpServletRequest request, HttpServletResponse response, FilterChain filterChain)
            throws ServletException, IOException {
        String uri = request.getRequestURI();
        if ("/swagger/swagger-initializer.js".equals(uri)) {
            response.setStatus(HttpServletResponse.SC_OK);
            response.setContentType("application/javascript;charset=UTF-8");
            response.getWriter().write(SWAGGER_INITIALIZER_JS);
            return;
        }
        String rewritten = SwaggerPathUtil.rewriteSwaggerIndexHtmlUrl(uri);
        if (rewritten != null && !rewritten.equals(uri)) {
            filterChain.doFilter(new RewrittenRequest(request, rewritten), response);
            return;
        }
        filterChain.doFilter(request, response);
    }

    private static final class RewrittenRequest extends HttpServletRequestWrapper {

        private final String path;

        RewrittenRequest(HttpServletRequest request, String path) {
            super(request);
            this.path = path;
        }

        @Override
        public String getRequestURI() {
            return path;
        }

        @Override
        public String getServletPath() {
            return path;
        }
    }
}
