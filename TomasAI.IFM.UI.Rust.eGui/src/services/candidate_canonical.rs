//! Serialization parity for existing C# JSON getters. These values participate
//! in signed intent; they are never used to authorize, size or admit a trade.
//! The backend remains the sole risk authority. No binary floats are used.
use rust_decimal::Decimal;
use serde_json::{Map, Value};
use std::str::FromStr;

pub(super) fn append_stop_risk_json(value: &mut Map<String, Value>) -> Result<(), String> {
    let number = |name: &str| -> Result<Decimal, String> {
        Decimal::from_str(&value.get(name).ok_or("Missing stop-risk canonical member")?.to_string())
            .map_err(|_| "Invalid exact stop-risk decimal".into())
    };
    let distance = number("InitialTrailingStopDistance")?;
    let multiplier = number("Multiplier")?;
    let commission = number("RoundTripCommissionUsd")?;
    let allowance = number("ExecutionAllowanceUsd")?;
    let reserve = number("IncrementalLossReserveUsd")?;
    let hundred = Decimal::from(100);
    let charge = distance.checked_mul(multiplier)
        .and_then(|v| v.checked_add(commission)).and_then(|v| v.checked_add(allowance))
        .and_then(|v| v.checked_add(reserve)).and_then(|v| v.checked_mul(hundred))
        .and_then(|v| v.ceil().checked_div(hundred)).ok_or("Stop-risk canonical decimal overflow")?;
    let hash = value.get("PolicyHash").and_then(Value::as_str).unwrap_or("");
    let valid = value.get("Basis").and_then(Value::as_str) == Some("ES.Daily.EntryStop.v1")
        && distance > Decimal::ZERO && distance % Decimal::new(25, 2) == Decimal::ZERO
        && multiplier == Decimal::from(50)
        && (Decimal::ZERO..=Decimal::from(2000)).contains(&commission)
        && (Decimal::ZERO..=Decimal::from(125000)).contains(&allowance)
        && (Decimal::ZERO..=Decimal::from(1000000)).contains(&reserve)
        && value.get("PolicyId").and_then(Value::as_str).and_then(|s| uuid::Uuid::parse_str(s).ok()).is_some_and(|id| !id.is_nil())
        && value.get("PolicyVersion").and_then(Value::as_i64).is_some_and(|n| n >= 2)
        && hash.len() == 64 && hash.bytes().all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b));
    value.insert("LossCharge".into(), serde_json::from_str(&charge.to_string()).map_err(|e| e.to_string())?);
    value.insert("IsValid".into(), valid.into());
    Ok(())
}
