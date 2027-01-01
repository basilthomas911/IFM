//! Native counterpart of the hybrid MarketOutlookPresentation. This module
//! formats backend values and maps semantic colors; it computes no indicators.
use crate::models::{
    cells::{Cell, Cells},
    trade_contracts::MarketOutlookReadModel,
    wire_types::FromBackend,
};
use crate::{
    backend::{contracts::*, schema::Registry, transport::Backend},
    market_outlook::OutlookCell,
    services::{actor_requests, business_context::BusinessContext, market_history},
};
use chrono::{DateTime, NaiveDate, Utc};
use std::collections::BTreeMap;

/// Outlook used by the outlook component.
pub struct Outlook {
    /// Keyed cells retained by Outlook.
    pub cells: BTreeMap<String, OutlookCell>,
    /// Current status text or state exposed by this component.
    pub status: String,
    /// Summary associated with this outlook.
    pub summary: String,
}


/// Returns the display text for the requested value or field.
fn text(value: &Cell<'_>) -> String {
    value.text()
}


/// Provides numeric for the outlook implementation.
fn numeric(value: &Cell<'_>) -> Option<f64> {
    value.number()
}


/// Decimal display rounding works on the preserved 96-bit coefficient. Even a
/// very large price retains its cents; conversion to f64 is only used for color
/// comparisons against small thresholds, never to format the decimal itself.
pub fn decimal_fixed(text: &str, places: u32, percent: bool) -> Result<String, String> {
    ExactDecimal::parse(text)?;
    if places > 8 {
        return Err("Unsupported display precision".into());
    }
    let negative = text.starts_with('-');
    let digits = text.trim_start_matches('-');
    let scale = digits
        .split_once('.')
        .map(|(_, s)| s.len() as u32)
        .unwrap_or(0);
    let mut coefficient = digits
        .bytes()
        .filter(|b| *b != b'.')
        .fold(0u128, |n, b| n * 10 + (b - b'0') as u128);
    let target = places + if percent { 2 } else { 0 };
    if scale > target {
        let divisor = 10u128.pow(scale - target);
        coefficient = coefficient / divisor + u128::from(coefficient % divisor >= divisor / 2);
    } else {
        coefficient = coefficient
            .checked_mul(10u128.pow(target - scale))
            .ok_or("Display overflow")?;
    }
    let divisor = 10u128.pow(places);
    let sign = if negative && coefficient != 0 {
        "-"
    } else {
        ""
    };
    let value = if places == 0 {
        format!("{sign}{coefficient}")
    } else {
        format!(
            "{sign}{}.{:0width$}",
            coefficient / divisor,
            coefficient % divisor,
            width = places as usize
        )
    };
    if !percent {
        return Ok(value);
    }
    let (whole, fraction) = value.split_once('.').unwrap_or((&value, ""));
    let digits = whole.trim_start_matches('-');
    let mut grouped = String::new();
    if whole.starts_with('-') {
        grouped.push('-');
    }
    for (index, ch) in digits.chars().enumerate() {
        if index > 0 && (digits.len() - index) % 3 == 0 {
            grouped.push(',');
        }
        grouped.push(ch);
    }
    if places > 0 {
        grouped.push('.');
        grouped.push_str(fraction);
    }
    Ok(format!("{grouped}%"))
}


/// Provides fixed for the outlook implementation.
fn fixed(value: &Cell<'_>, places: u32) -> String {
    if let Some(s) = value.as_str() {
        return decimal_fixed(s, places, false).unwrap_or_else(|_| "N/A".into());
    }
    numeric(value)
        .map(|n| format!("{n:.precision$}", precision = places as usize))
        .unwrap_or_else(|| "N/A".into())
}


/// Resolves a named display cell; unsupported columns remain missing.
fn cell(
    cells: &mut BTreeMap<String, OutlookCell>,
    key: &str,
    value: String,
    foreground: &str,
    background: &str,
) {
    cells.insert(
        key.into(),
        OutlookCell {
            value,
            foreground: foreground.into(),
            background: background.into(),
        },
    );
}


/// Provides simple for the outlook implementation.
fn simple(cells: &mut BTreeMap<String, OutlookCell>, key: &str, value: String) {
    cell(cells, key, value, "LightText", "DarkSurface")
}


/// Provides mood for the outlook implementation.
fn mood(value: Option<f64>, up: f64, down: f64) -> &'static str {
    match value {
        Some(n) if n > up => "Positive",
        Some(n) if n < down => "Negative",
        _ => "Caution",
    }
}


/// Projects backend data into the UI's display representation.
pub fn project(
    snapshot: &MarketOutlookReadModel,
    live: bool,
    now: DateTime<Utc>,
) -> Result<Outlook, String> {
    let mut cells = BTreeMap::new();
    let e = snapshot.futures_eod_data.as_ref();
    let trade = snapshot.futures_trade_signal.as_ref();
    if e.is_none() {
        return Err("Market outlook lacks EOD display state".into());
    }
    for (key, field) in [
        ("openPrice", "OpenPrice"),
        ("highPrice", "HighPrice"),
        ("lowPrice", "LowPrice"),
        ("closePrice", "ClosePrice"),
    ] {
        simple(&mut cells, key, fixed(&e.cell(field), 2));
    }
    cells.get_mut("closePrice").unwrap().foreground = "Caution".into();
    simple(&mut cells, "volume", text(&e.cell("Volume")));
    for (key, field, colors) in [
        (
            "marketVolatility",
            "MarketVolatility",
            &[
                ("High", "Negative"),
                ("Low", "Caution"),
                ("Rising", "Warning"),
            ][..],
        ),
        (
            "priceDirection",
            "PriceDirection",
            &[
                ("Rising", "Positive"),
                ("RisingSlowly", "PositiveMuted"),
                ("Flat", "Caution"),
                ("FallingSlowly", "NegativeMuted"),
                ("Falling", "Negative"),
            ][..],
        ),
        (
            "priceVolatility",
            "PriceVolatility",
            &[("Rising", "Negative"), ("Flat", "Caution")][..],
        ),
    ] {
        let value = text(&e.cell(field));
        let color = colors
            .iter()
            .find(|(name, _)| *name == value)
            .map(|(_, color)| *color)
            .unwrap_or("Positive");
        cell(&mut cells, key, value, "DarkText", color);
    }
    if snapshot.vx_enabled == Some(false) {
        cell(&mut cells, "priceVolatility", "Disabled—ES-only mode".into(), "LightText", "DarkSurface");
    }
    let direction = snapshot.five_minute_ema_state.as_deref().unwrap_or("Unavailable");
    let (direction, background) = match direction {
        "StronglyBullish" => ("StronglyBullish", "Positive"),
        "RangeBound" => ("RangeBound", "Caution"),
        "StronglyBearish" => ("StronglyBearish", "Negative"),
        _ => ("Unavailable", "DarkSurface"),
    };
    cell(&mut cells, "marketDirection", direction.into(),
        if background == "DarkSurface" { "LightText" } else { "DarkText" }, background);
    let change = &e.cell("DailyPercentChange");
    let percent = change
        .as_str()
        .map(|s| decimal_fixed(s, 2, true).unwrap_or_else(|_| "N/A".into()))
        .unwrap_or_else(|| {
            numeric(change)
                .map(|n| format!("{:.2}%", n * 100.0))
                .unwrap_or_else(|| "N/A".into())
        });
    cell(
        &mut cells,
        "dailyPercentChange",
        percent,
        "DarkText",
        mood(numeric(change), 0.0, 0.0),
    );
    let bb = snapshot.futures_bb_signal.as_ref();
    for (key, field) in [
        ("dailyStdDev", "StandardDeviation20"),
        ("upperBand", "Upper20"),
        ("mean", "Ema20Center"),
        ("lowerBand", "Lower20"),
    ] {
        simple(&mut cells, key, fixed(&bb.cell(field), 2));
    }
    let mdi = &snapshot.cell("MdiPercent");
    let m = numeric(mdi);
    cell(
        &mut cells,
        "mdi",
        fixed(mdi, 2),
        "DarkText",
        match m {
            None => "Default",
            Some(n) if n >= 60.0 => "Positive",
            Some(n) if n >= 30.0 => "Caution",
            _ => "Negative",
        },
    );
    for key in ["vwap", "adx", "atr", "macd"] {
        cell(&mut cells, key, "N/A".into(), "LightText", "Default");
    }
    let vwap = snapshot.futures_vwap_signal.as_ref();
    if vwap.cell("IsWarm") == Cell::Boolean(true)
        && numeric(&vwap.cell("Vwap")).is_some_and(|n| n > 0.0)
    {
        let exact = vwap.cell("IsValid") == Cell::Boolean(true)
            && vwap.cell("IsTickExact") == Cell::Boolean(true);
        let value = format!(
            "{}{}",
            if exact { "" } else { "~" },
            fixed(&vwap.cell("Vwap"), 2)
        );
        let comparison = numeric(&vwap.cell("Vwap"))
            .zip(numeric(&e.cell("ClosePrice")))
            .map(|(a, b)| a - b);
        cell(
            &mut cells,
            "vwap",
            value,
            "DarkText",
            if !exact {
                "Caution"
            } else {
                match comparison {
                    Some(n) if n > 0.0 => "Negative",
                    Some(n) if n < 0.0 => "Positive",
                    _ => "Caution",
                }
            },
        );
    }
    let adx = snapshot.futures_adx_signal.as_ref();
    if adx.cell("IsWarm") == Cell::Boolean(true) {
        let plus = numeric(&adx.cell("PlusDI"));
        let minus = numeric(&adx.cell("MinusDI"));
        let color = if numeric(&adx.cell("AdxValue")).is_some_and(|v| v < 25.0) {
            "Caution"
        } else if plus > minus {
            "Positive"
        } else if minus > plus {
            "Negative"
        } else {
            "Caution"
        };
        cell(
            &mut cells,
            "adx",
            fixed(&adx.cell("AdxValue"), 2),
            "DarkText",
            color,
        );
    }
    let atr = snapshot.futures_atr_signal.as_ref();
    if atr.cell("IsWarm") == Cell::Boolean(true) {
        if let Some(ratio) = numeric(&atr.cell("AtrRatio")) {
            cell(
                &mut cells,
                "atr",
                fixed(&atr.cell("AtrValue"), 2),
                "DarkText",
                if !(0.60..=1.50).contains(&ratio) {
                    "Negative"
                } else if !(0.80..=1.25).contains(&ratio) {
                    "Caution"
                } else {
                    "Positive"
                },
            );
        }
    }
    let macd = snapshot.futures_macd_signal.as_ref();
    if macd.cell("IsWarm") == Cell::Boolean(true) {
        let value = numeric(&macd.cell("Histogram")).unwrap_or(0.0);
        cell(
            &mut cells,
            "macd",
            fixed(&macd.cell("Histogram"), 2),
            "DarkText",
            if value >= 2.0 {
                "Positive"
            } else if value <= -2.0 {
                "Negative"
            } else {
                "Caution"
            },
        );
    }
    simple(
        &mut cells,
        "contractId",
        if trade.is_none() {
            text(&snapshot.cell("ContractId"))
        } else {
            text(&trade.cell("ContractId"))
        },
    );
    let trend_color = match trade.cell("TrendType").as_str().unwrap_or("") {
        "UpTrend" | "UpTrending" => "Positive",
        "DownTrend" | "DownTrending" => "Negative",
        _ => "Caution",
    };
    cell(&mut cells, "trend", "N/A".into(), "DarkText", trend_color);
    // These colors intentionally follow the hybrid composite's base trade model;
    // replacing the displayed ITI trend does not silently alter its color rules.
    for (key, field, color) in [
        ("mdiDownLimit", "MDIDownTrendLimit", "Negative"),
        ("mdiUpLimit", "MDIUpTrendLimit", "Positive"),
    ] {
        cell(
            &mut cells,
            key,
            if trade.is_none() {
                "0.00".into()
            } else {
                fixed(&trade.cell(field), 2)
            },
            "DarkText",
            color,
        );
    }
    let rsi = snapshot.futures_rsi_signal.as_ref();
    cell(
        &mut cells,
        "rsi",
        fixed(&rsi.cell("RSI"), 2),
        "DarkText",
        if rsi.is_none() {
            "Default"
        } else {
            mood(numeric(&rsi.cell("RSI")), 60.0, 40.0)
        },
    );
    let classification = &snapshot.cell("MdiClassification");
    let mdi_color = match classification.as_str() {
        Some("UpTrending") => "Positive",
        Some("DownTrending") => "Negative",
        None => "Default",
        _ => "Caution",
    };
    cell(
        &mut cells,
        "mdiTrend",
        if classification.is_missing() {
            "N/A".into()
        } else {
            text(classification)
        },
        "DarkText",
        mdi_color,
    );
    if !classification.is_missing() {
        cells.get_mut("mdiUpLimit").unwrap().value = "60.00".into();
        cells.get_mut("mdiDownLimit").unwrap().value = "30.00".into();
    }
    let valid_eod = e.cell("ContractId").as_str().is_some_and(|v| !v.is_empty())
        && e.cell("ValueDate")
            .as_str()
            .is_some_and(|v| v > "0001-01-01");
    let risk = text(&trade.cell("TrendStrength"));
    let risk_color = match risk.as_str() {
        "High" => "Positive",
        "Medium" => "Caution",
        _ => "Negative",
    };
    cell(
        &mut cells,
        "riskPosition",
        if valid_eod {
            if trade.is_none() { "None".into() } else { risk }
        } else {
            "N/A".into()
        },
        "DarkText",
        risk_color,
    );
    let direction = snapshot.latest_iti_trend_signal.as_ref();
    if !direction.is_none() {
        cells.get_mut("trend").unwrap().value = match direction.cell("IntrinsicTimeTrend").as_str()
        {
            Some("UpTrend") => "UpTrending",
            Some("DownTrend") => "DownTrending",
            _ => "RangeBound",
        }
        .into();
    }
    for (key, field) in [
        ("upTrendLimit", "UpTrendTrigger"),
        ("downLimitTrigger", "DownTrendTrigger"),
        ("tradeEntry", "IntrinsicPrice"),
        ("trendDelta", "TrendDelta"),
        ("trendExtreme", "TrendExtreme"),
        ("trendReversal", "TrendReversal"),
    ] {
        simple(&mut cells, key, fixed(&direction.cell(field), 2));
    }
    simple(
        &mut cells,
        "tradeExit",
        if direction.is_none() {
            "N/A".into()
        } else if trade.is_none() {
            "0.00".into()
        } else {
            fixed(&trade.cell("ExitTrigger"), 2)
        },
    );
    let ema = snapshot.futures_ema_signal.as_ref();
    simple(&mut cells, "fiftyDMA", fixed(&ema.cell("Ema50"), 2));
    simple(
        &mut cells,
        "twoHundredDMA",
        if ema.cell("IsWarm") == Cell::Boolean(true) {
            fixed(&ema.cell("Ema200"), 2)
        } else {
            "N/A".into()
        },
    );
    let tdi = snapshot.futures_tdi_signal.as_ref();
    for (key, field) in [
        ("tdiDirection", "TDI"),
        ("tdiStrength", "TDIStrength"),
        ("tdiMarketState", "MarketState"),
        ("tdiCross", "Cross"),
    ] {
        simple(
            &mut cells,
            key,
            if tdi.is_none() {
                if key == "tdiDirection" {
                    "Warming".into()
                } else {
                    "N/A".into()
                }
            } else {
                text(&tdi.cell(field))
            },
        );
    }
    simple(
        &mut cells,
        "tdiDivergence",
        fixed(&tdi.cell("PriceSignalDivergence"), 2),
    );
    let updated = DateTime::parse_from_rfc3339(
        snapshot
            .cell("UpdatedAtUtc")
            .as_str()
            .ok_or("Missing outlook observation time")?,
    )
    .map_err(|_| "Invalid outlook observation time")?
    .with_timezone(&Utc);
    let freshness = if live && now - updated > chrono::Duration::minutes(5) {
        "STALE"
    } else if live {
        "live"
    } else {
        "current"
    };
    let missing = text(&snapshot.cell("MissingInputs"));
    let completeness = if missing.trim().is_empty() {
        "complete".into()
    } else {
        format!("warming/degraded: {missing}")
    };
    let baseline = ema
        .and_then(|value| value.baseline_value_date.as_ref())
        .or(bb.and_then(|value| value.baseline_value_date.as_ref()))
        .or_else(|| {
            ema.filter(|value| value.is_warm == Some(true))
                .and_then(|value| value.metadata.as_ref())
                .and_then(|value| value.value_date.as_ref())
        })
        .map(|date| date.as_str());
    let baseline = baseline
        .map(|d| format!("EMA/BB baseline {d}"))
        .unwrap_or("EMA/BB baseline unavailable".into());
    Ok(Outlook {
        status: format!(
            "Market Outlook {} | {} | {freshness} | {completeness} | {baseline}",
            text(&snapshot.cell("RefreshTrigger")),
            text(&snapshot.cell("ValueDate"))
        ),
        summary: String::new(),
        cells,
    })
}


/// Loads outlook for outlook.
pub async fn load(backend: &Backend, registry: &Registry) -> Result<Outlook, String> {
    tokio::time::timeout(backend.default_timeout(), async {
        let context = BusinessContext::load(backend).await?;
        load_for_session(backend, registry, Some(&context)).await
    })
    .await
    .map_err(|_| "Market outlook refresh deadline expired".to_string())?
}


/// Loads the live snapshot during both overnight and regular open-market sessions.
pub async fn load_for_session(
    backend: &Backend,
    registry: &Registry,
    context: Option<&BusinessContext>,
) -> Result<Outlook, String> {
    let Some(context) = context else {
        return Ok(Outlook {
            cells: BTreeMap::new(),
            status: "Market Outlook paused until the API confirms an open session".into(),
            summary: "Market session unavailable".into(),
        });
    };
    let Some(value_date) = context.active_value_date.filter(|_| context.is_market_open()) else {
        return Ok(Outlook {
            cells: BTreeMap::new(),
            status: "Market Outlook paused while the market is closed".into(),
            summary: format!("{} | Market closed", context.value_date),
        });
    };
    tokio::time::timeout(backend.default_timeout(), async {
        let contract = market_history::current_contract(backend, registry, "ES").await?;
        let root = "TomasAI.IFM.Domain.MarketData.Analytics.Shared.";
        let wire = actor_requests::query(
            backend,
            registry,
            &format!("{root}Queries.GetMarketOutlookSnapshotQuery"),
            &format!("{contract}.{}", value_date.format("%Y%m%d")),
            BTreeMap::from([
                ("ContractId".into(), contract.clone().into()),
                ("ValueDate".into(), date_only_wire(value_date)),
            ]),
        )
        .await;
        let wire = match wire {
            Ok(wire) => wire,
            Err(error) if snapshot_not_available(&error) => return Ok(warming(&contract, value_date)),
            Err(error) => return Err(error),
        };
        let mut snapshot = MarketOutlookReadModel::from_backend(&wire)?;
        let workload = super::workload::Workload::load(tokio::time::Instant::now() + backend.default_timeout()).await;
        if workload.as_ref().is_ok_and(|value| !value.includes_vx) {
            snapshot.vx_enabled = Some(false);
            snapshot.vix_futures_price = None;
        }
        let mut outlook = project_for_session(&snapshot, &contract, value_date, context)?;
        if workload.is_err() && !outlook.cells.is_empty() {
            cell(&mut outlook.cells, "priceVolatility", "Workload information unavailable".into(), "LightText", "DarkSurface");
        }
        Ok(outlook)
    })
    .await
    .map_err(|_| "Market outlook refresh deadline expired".to_string())?
}


/// A historical fallback is not current-session data; keep the panel empty until the first new snapshot.
fn warming(contract: &str, value_date: NaiveDate) -> Outlook {
    Outlook {
        cells: BTreeMap::new(),
        status: format!("Market Outlook warming: awaiting {contract} | {value_date}"),
        summary: format!("{contract} | {value_date} | Awaiting current-session snapshot"),
    }
}

/// Distinguishes the documented absence reply from provider failures using the same error family.
fn snapshot_not_available(error: &str) -> bool {
    error.starts_with("Backend error 1019: No Market Outlook snapshot is available for ")
}

/// Validates identity before projection, rejecting foreign/future data while clearing historical fallback cells.
fn project_for_session(
    snapshot: &MarketOutlookReadModel,
    contract: &str,
    value_date: NaiveDate,
    context: &BusinessContext,
) -> Result<Outlook, String> {
    let actual_date = snapshot.value_date.as_ref()
        .and_then(|value| NaiveDate::parse_from_str(value.as_str(), "%Y-%m-%d").ok());
    if snapshot.contract_id.as_deref() != Some(contract) || actual_date.is_none_or(|date| date > value_date) {
        return Err(format!(
            "Market outlook identity is invalid: expected {contract} | {value_date}; received {} | {}",
            snapshot.contract_id.as_deref().unwrap_or("unknown"),
            actual_date.map(|date| date.to_string()).unwrap_or_else(|| "unknown".into())
        ));
    }
    if actual_date != Some(value_date) {
        return Ok(warming(contract, value_date));
    }
    let mut outlook = project(snapshot, true, context.as_of_utc)?;
    let state = if context.is_live_trading() { "LiveTrading" } else { "OffTrading" };
    outlook.summary = format!("{contract} | {value_date} | {state}");
    Ok(outlook)
}

#[cfg(test)]
mod rollover_tests {
    use super::*;

    fn source() -> MarketOutlookReadModel {
        let bytes = std::fs::read(std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("tests/fixtures/backend/outlook-1-True.msgpack")).unwrap();
        MarketOutlookReadModel::from_backend(&crate::backend::codec::decode(&bytes).unwrap()).unwrap()
    }

    #[test]
    fn es_only_disabled_vx_cannot_show_a_stale_price_volatility_classification() {
        let mut snapshot = source();
        snapshot.vx_enabled = Some(false);
        let view = project(&snapshot, true, "2026-10-26T12:30:00Z".parse().unwrap()).unwrap();
        assert_eq!(view.cells["priceVolatility"].value, "Disabled—ES-only mode");
        assert!(view.cells.contains_key("marketDirection"));
        assert!(view.cells.contains_key("closePrice"));
    }

    fn context(date: NaiveDate) -> BusinessContext {
        BusinessContext { value_date: date, active_value_date: Some(date),
            as_of_utc: "2026-10-26T12:30:00Z".parse().unwrap(), revision: 1,
            market_state: 1, allow_development_emulator: true }
    }

    #[test]
    fn yesterday_is_warming_without_any_old_display_values_and_current_snapshot_recovers() {
        let mut snapshot = source();
        let contract = snapshot.contract_id.clone().unwrap();
        let date = NaiveDate::parse_from_str(snapshot.value_date.as_ref().unwrap().as_str(), "%Y-%m-%d").unwrap();
        let session = context(date.succ_opt().unwrap());
        let pending = project_for_session(&snapshot, &contract, session.value_date, &session).unwrap();
        assert!(pending.cells.is_empty());
        assert!(pending.status.contains("warming"));
        snapshot.value_date = Some(serde_json::from_value(serde_json::json!(session.value_date.to_string())).unwrap());
        let current = project_for_session(&snapshot, &contract, session.value_date, &session).unwrap();
        assert!(!current.cells.is_empty());
        assert!(current.summary.ends_with("OffTrading"));
    }

    #[test]
    fn a_different_contract_or_future_date_still_fails_identity_validation() {
        let snapshot = source();
        let contract = snapshot.contract_id.as_ref().unwrap();
        let date = NaiveDate::parse_from_str(snapshot.value_date.as_ref().unwrap().as_str(), "%Y-%m-%d").unwrap();
        assert!(project_for_session(&snapshot, "WRONG", date, &context(date)).is_err());
        let previous = date.pred_opt().unwrap();
        assert!(project_for_session(&snapshot, contract, previous, &context(previous)).is_err());
    }

    #[test]
    fn missing_snapshot_is_warming_but_storage_errors_are_not_suppressed() {
        assert!(snapshot_not_available("Backend error 1019: No Market Outlook snapshot is available for ES20261218 on or before 2026-11-10."));
        assert!(!snapshot_not_available("Backend error 1019: PostgreSQL command timeout"));
        assert!(!snapshot_not_available("Backend error 1019: Market Outlook snapshot payload identity is invalid"));
    }
}
