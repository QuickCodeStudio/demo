use axum::http::HeaderValue;
use tower_http::cors::{AllowOrigin, CorsLayer};

pub fn build_cors() -> CorsLayer {
    let raw = std::env::var("CORS_ALLOW_ORIGINS")
        .or_else(|_| std::env::var("CorsSettings__AllowOrigins"))
        .unwrap_or_default();
    let origins = parse_origins(&raw);
    if origins.is_empty() {
        return CorsLayer::new();
    }
    CorsLayer::new()
        .allow_origin(AllowOrigin::list(origins))
        .allow_methods(tower_http::cors::AllowMethods::mirror_request())
        .allow_headers(tower_http::cors::AllowHeaders::mirror_request())
}

fn parse_origins(raw: &str) -> Vec<HeaderValue> {
    raw.split([',', ';'])
        .map(str::trim)
        .filter(|o| !o.contains('*') && (o.starts_with("https://") || o.starts_with("http://")))
        .filter_map(|o| HeaderValue::from_str(o).ok())
        .collect()
}

#[test]
fn only_explicit_origins() {
    assert!(parse_origins("").is_empty());
    assert!(parse_origins("*,https://*.quickcode.net").is_empty());
    assert_eq!(parse_origins("https://demo-portal.quickcode.net;*").len(), 1);
}
