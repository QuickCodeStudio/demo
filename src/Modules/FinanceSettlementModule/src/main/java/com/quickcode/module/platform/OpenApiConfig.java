package com.quickcode.module.platform;

import io.swagger.v3.oas.models.Components;
import io.swagger.v3.oas.models.OpenAPI;
import io.swagger.v3.oas.models.info.Contact;
import io.swagger.v3.oas.models.info.Info;
import io.swagger.v3.oas.models.info.License;
import io.swagger.v3.oas.models.security.SecurityRequirement;
import io.swagger.v3.oas.models.security.SecurityScheme;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

/** OpenAPI document branding + Bearer auth, matching the .NET/Node/Rust module specs. */
@Configuration
public class OpenApiConfig {

    @Bean
    public OpenAPI quickCodeOpenApi() {
        String module = firstNonBlank(System.getenv("MODULE_NAME"), "FinanceSettlementModule");
        return new OpenAPI()
                .info(new Info()
                        .title("QuickCode - " + module + " Api")
                        .termsOfService("https://www.quickcode.net")
                        .contact(new Contact()
                                .name("Üzeyir Apaydın")
                                .url("https://www.quickcode.net"))
                        .license(new License()
                                .name("QuickCode.Net License")
                                .url("https://www.quickcode.net"))
                        .version("v1"))
                .components(new Components()
                        .addSecuritySchemes("Bearer", new SecurityScheme()
                                .type(SecurityScheme.Type.HTTP)
                                .scheme("bearer")
                                .bearerFormat("JWT")))
                .addSecurityItem(new SecurityRequirement().addList("Bearer"));
    }

    private static String firstNonBlank(String... values) {
        for (String value : values) {
            if (value != null && !value.isBlank()) {
                return value.trim();
            }
        }
        return "";
    }
}
