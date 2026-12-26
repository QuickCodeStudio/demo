/// Only the Gateway signs service tokens. Never redirect caller credentials.
pub async fn mint_catalog_token(audience: &str) -> anyhow::Result<String> {
    let url = std::env::var("QC_GATEWAY_URL")?;
    let caller = std::env::var("QC_SERVICE_NAME")?;
    let key = std::env::var("GATEWAY_INTERNAL_TOKEN_KEY")?;
    anyhow::ensure!(
        !caller.is_empty() && !key.is_empty(),
        "Missing service credentials"
    );
    let response = reqwest::Client::builder()
        .timeout(std::time::Duration::from_secs(5))
        .redirect(reqwest::redirect::Policy::none())
        .build()?
        .post(format!(
            "{}/api/gateway/service-token",
            url.trim_end_matches('/')
        ))
        .header("X-QC-Service", caller)
        .header("X-Gateway-Internal-Key", key)
        .json(&serde_json::json!({"targetModuleName": audience, "systemAccess": false}))
        .send()
        .await?;
    anyhow::ensure!(
        response.status().is_success(),
        "Gateway denied service token"
    );
    let payload: serde_json::Value = response.json().await?;
    payload["token"]
        .as_str()
        .filter(|s| !s.trim().is_empty())
        .map(str::to_owned)
        .ok_or_else(|| anyhow::anyhow!("Missing Gateway service token"))
}
