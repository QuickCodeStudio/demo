use anyhow::Result;
use axum::http::StatusCode;
use serde::Deserialize;
use serde_json::Value;
use std::collections::HashMap;

tokio::task_local! {
    pub static CALLER: Value;
}

#[derive(Debug)]
pub struct Denied(pub StatusCode);
impl std::fmt::Display for Denied {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}", self.0)
    }
}
impl std::error::Error for Denied {}

pub fn status(err: &anyhow::Error) -> StatusCode {
    err.downcast_ref::<Denied>()
        .map_or(StatusCode::BAD_REQUEST, |e| e.0)
}

#[derive(Deserialize)]
struct Binding {
    name: String,
    claim: String,
    #[serde(rename = "type")]
    kind: String,
}
#[derive(Deserialize)]
struct Statement {
    sql: String,
    bindings: Vec<Binding>,
}
#[derive(Deserialize)]
struct Plan {
    args: Vec<String>,
    write: bool,
    single: bool,
    variants: HashMap<String, Statement>,
}

pub struct Query {
    pub sql: String,
    pub params: HashMap<String, Value>,
    pub write: bool,
    pub single: bool,
}

pub fn prepare(
    raw: &str,
    named: Option<&HashMap<String, Value>>,
    values: &[Value],
) -> Result<Option<Query>> {
    let Some(header) = raw
        .lines()
        .find_map(|line| line.strip_prefix("--qc-access-v1 "))
    else {
        return Ok(None);
    };
    let mut plan: Plan = serde_json::from_str(header.lines().next().unwrap_or(""))?;
    let claims = CALLER.try_with(Clone::clone).unwrap_or(Value::Null);
    let key = if claims["record_access"] == "system" {
        "system".to_owned()
    } else if let Some(role) = claims["PermissionGroupName"].as_str() {
        format!("role:{}", role.to_lowercase())
    } else {
        "public".to_owned()
    };
    let denied = || Denied(StatusCode::FORBIDDEN);
    let statement = plan
        .variants
        .remove(&key)
        .or_else(|| plan.variants.remove("public"))
        .ok_or_else(denied)?;
    let mut params = named
        .cloned()
        .unwrap_or_else(|| plan.args.into_iter().zip(values.iter().cloned()).collect());
    for b in statement.bindings {
        let id = claims[&b.claim]
            .as_str()
            .filter(|s| !s.trim().is_empty())
            .ok_or_else(denied)?;
        let value = match b.kind.as_str() {
            "Int32" => Value::from(id.parse::<i32>().map_err(|_| denied())?),
            "Int64" => Value::from(id.parse::<i64>().map_err(|_| denied())?),
            "Guid" => Value::from(uuid::Uuid::parse_str(id).map_err(|_| denied())?.to_string()),
            "Text" => Value::from(id),
            _ => return Err(denied().into()),
        };
        params.insert(b.name, value);
    }
    Ok(Some(Query {
        sql: statement.sql,
        params,
        write: plan.write,
        single: plan.single,
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;
    #[tokio::test]
    async fn only_verified_claims_supply_the_owner() {
        let raw = r#"-- generated
--qc-access-v1 {"args":["id"],"write":false,"single":true,"variants":{"role:seller":{"sql":"SELECT id FROM t WHERE seller_id=@owner AND id=@id","bindings":[{"name":"owner","claim":"record:SELLERID","type":"Int32"}]}}}"#;
        assert_eq!(
            status(&anyhow::anyhow!("invalid request")),
            StatusCode::BAD_REQUEST
        );
        assert_eq!(
            status(&prepare(raw, None, &[]).err().unwrap()),
            StatusCode::FORBIDDEN
        );
        CALLER
            .scope(
                json!({"PermissionGroupName":"Seller","record:SELLERID":"42"}),
                async {
                    let params = HashMap::from([("owner".to_owned(), json!(99))]);
                    let query = prepare(raw, Some(&params), &[]).unwrap().unwrap();
                    assert_eq!(query.params["owner"], json!(42));
                    assert!(query.single);
                },
            )
            .await;
        assert!(prepare(raw, None, &[]).is_err());
    }
}
