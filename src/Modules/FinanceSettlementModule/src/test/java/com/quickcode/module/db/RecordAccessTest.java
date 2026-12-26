package com.quickcode.module.db;

import java.util.Map;
import org.junit.jupiter.api.Test;
import org.springframework.web.server.ResponseStatusException;
import static org.junit.jupiter.api.Assertions.*;

class RecordAccessTest {
    @Test void onlyVerifiedClaimsSupplyTheOwner() {
        String raw = """
                --qc-access-v1 {"args":["id"],"write":false,"single":true,"variants":{"role:seller":{"sql":"SELECT id FROM t WHERE seller_id=@owner AND id=@id","bindings":[{"name":"owner","claim":"record:SELLERID","type":"Int32"}]}}}
                """;
        var params = Map.of("owner", 99);
        var denied = assertThrows(ResponseStatusException.class, () ->
                RecordAccess.select(raw, params, Map.of("PermissionGroupName", "Seller")));
        assertEquals(403, denied.getStatusCode().value());
        var query = RecordAccess.select(raw, params, Map.of("PermissionGroupName","Seller","record:SELLERID","42"));
        assertEquals(42, query.params().get("owner"));
        assertEquals(404, assertThrows(ResponseStatusException.class, () -> query.check(0)).getStatusCode().value());
        query.check(1);
    }
}
