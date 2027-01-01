//! Passive API-advertised feed capabilities. Never infer disabled from an unhealthy feed.
use crate::backend::{configuration, health_http::HealthClient};

#[derive(Clone, Debug, serde::Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Workload {
    pub profile: String,
    pub includes_options: bool,
    pub includes_vx: bool,
    pub futures_roots: Vec<String>,
}

impl Workload {
    fn endpoint_url(endpoint: Option<String>) -> Result<reqwest::Url, String> {
        let endpoint = endpoint.ok_or("Trading workload information unavailable: no operational HTTP endpoint configured")?;
        let url = reqwest::Url::parse(&endpoint).and_then(|url| url.join("/api/market-data/workload"))
            .map_err(|_| "Invalid API workload endpoint")?;
        if !matches!(url.scheme(), "http" | "https") { return Err("Invalid API workload endpoint scheme".into()); }
        Ok(url)
    }
    pub fn decode(value: serde_json::Value) -> Result<Self, String> {
        let value: Self = serde_json::from_value(value).map_err(|_| "Invalid API workload capabilities")?;
        let expected = match value.profile.as_str() {
            "FullTrading.v1" => (true, true),
            "DailyFutures.v1" => (false, true),
            "EsOnly.v1" => (false, false),
            _ => return Err("Unknown API trading workload profile".into()),
        };
        let roots = if expected.1 { vec!["ES", "VX"] } else { vec!["ES"] };
        if (value.includes_options, value.includes_vx) != expected
            || value.futures_roots.iter().map(String::as_str).collect::<Vec<_>>() != roots {
            return Err("Inconsistent API trading workload capabilities".into());
        }
        Ok(value)
    }
    pub async fn load(deadline: tokio::time::Instant) -> Result<Self, String> {
        let endpoint = configuration::value("IFM_UI_LIVE_PIPELINE_HEALTH_URL")?
            .or(configuration::value("IFM_UI_OPERATIONS_HEALTH_URL")?);
        // Optional-feed reads require an explicit advertised capability. An absent
        // endpoint is unknown, never evidence that Full or ES-only is selected.
        let url = Self::endpoint_url(endpoint)?;
        let value = HealthClient::new()?.get(url.as_str(), 16384, deadline).await?;
        Self::decode(value)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn es_only_is_explicit_and_preserves_es() {
        let value = Workload::decode(serde_json::json!({"profile":"EsOnly.v1","includesOptions":false,"includesVx":false,"futuresRoots":["ES"]})).unwrap();
        assert!(!value.includes_options && !value.includes_vx);
        for value in [serde_json::json!({"profile":"EsOnly.v1","includesOptions":false,"includesVx":true,"futuresRoots":["ES"]}),
            serde_json::json!({"profile":"Unknown","includesOptions":false,"includesVx":false,"futuresRoots":["ES"]})] {
            assert!(Workload::decode(value).is_err());
        }
        assert!(Workload::decode(serde_json::json!({"profile":"FullTrading.v1","includesOptions":true,"includesVx":true,"futuresRoots":["ES","VX"]})).unwrap().includes_options);
        assert!(Workload::decode(serde_json::json!({"profile":"DailyFutures.v1","includesOptions":false,"includesVx":true,"futuresRoots":["ES","VX"]})).unwrap().includes_vx);
    }
    #[test]
    fn es_only_optional_feeds_require_explicit_endpoint() {
        assert!(Workload::endpoint_url(None).unwrap_err().contains("information unavailable"));
        assert!(Workload::endpoint_url(Some("file:///tmp/status".into())).is_err());
        let url=Workload::endpoint_url(Some("http://localhost:22543/health/operations".into())).unwrap();
        assert_eq!(url.path(), "/api/market-data/workload");
    }
}
