package com.quickcode.module.db;

import com.fasterxml.jackson.databind.ObjectMapper;
import java.util.*;
import org.springframework.http.HttpStatus;
import org.springframework.web.context.request.RequestAttributes;
import org.springframework.web.context.request.RequestContextHolder;
import org.springframework.web.server.ResponseStatusException;

final class RecordAccess {
    private static final String PREFIX = "--qc-access-v1 ";
    private static final ObjectMapper JSON = new ObjectMapper();
    record Binding(String name, String claim, String type) {}
    record Statement(String sql, Binding[] bindings) {}
    record Plan(String[] args, boolean single, boolean write, Map<String, Statement> variants) {}
    record Query(String sql, Map<String, ?> params, boolean requireResult) {
        void check(int count) {
            if (requireResult && count == 0) throw new ResponseStatusException(HttpStatus.NOT_FOUND);
        }
    }

    static Query prepare(String raw, Map<String, ?> params) {
        var header = raw.lines().filter(line -> line.startsWith(PREFIX)).findFirst();
        if (header.isEmpty()) return new Query(raw, params, false);
        var request = RequestContextHolder.getRequestAttributes();
        Object user = request == null ? null : request.getAttribute("qc.verifiedClaims", RequestAttributes.SCOPE_REQUEST);
        return select(header.get(), params, user instanceof Map<?, ?> claims ? claims : Map.of());
    }

    static Query select(String raw, Map<String, ?> params, Map<?, ?> claims) {
        Plan plan;
        try {
            plan = JSON.readValue(raw.lines().findFirst().orElseThrow().substring(PREFIX.length()), Plan.class);
        } catch (java.io.IOException ex) {
            throw new IllegalStateException("Invalid record access plan", ex);
        }
        String key = "system".equals(claims.get("record_access")) ? "system" :
                claims.get("PermissionGroupName") instanceof String role ? "role:" + role.toLowerCase(Locale.ROOT) : "public";
        var statement = plan.variants().getOrDefault(key, plan.variants().get("public"));
        if (statement == null) throw new ResponseStatusException(HttpStatus.FORBIDDEN);
        var bound = new LinkedHashMap<String, Object>(params);
        for (var b : statement.bindings()) {
            if (!(claims.get(b.claim()) instanceof String id) || id.isBlank())
                throw new ResponseStatusException(HttpStatus.FORBIDDEN);
            try {
                Object value = switch (b.type()) {
                    case "Int32" -> Integer.valueOf(id);
                    case "Int64" -> Long.valueOf(id);
                    case "Guid" -> UUID.fromString(id);
                    case "Text" -> id;
                    default -> throw new IllegalArgumentException();
                };
                bound.put(b.name(), value);
            } catch (IllegalArgumentException ex) {
                throw new ResponseStatusException(HttpStatus.FORBIDDEN);
            }
        }
        return new Query(statement.sql(), bound, plan.single() || plan.write());
    }
}
