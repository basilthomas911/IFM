//! Working-order display and backend-published action capabilities.
//! Business eligibility and price validation belong to the backend actors.
use super::{broker_reads, option_selection::compare, outlook::decimal_fixed};
use crate::backend::contracts::ExactDecimal;
use crate::models::{
    broker_presentation::{BrokerMutation, BrokerSummary, Properties, Property},
    cells::{Cell, Cells},
    labels::Label,
    trade_contracts::*,
};


fn dec(value: Cell<'_>) -> Result<ExactDecimal, String> {
    ExactDecimal::parse(&value.text())
}

/// Provides component for the broker order ui implementation.
pub fn component(order: &BrokerOrderDefinition) -> Result<&TradeOrderComponentDefinition, String> {
    let id = order.id.as_ref().and_then(|id| id.component_id.as_ref());
    let found = order
        .order
        .as_ref()
        .and_then(|o| o.components.as_ref())
        .ok_or("Missing broker components")?
        .iter()
        .filter(|c| c.component_id.as_ref() == id)
        .collect::<Vec<_>>();
    if found.len() != 1 {
        return Err("Broker order component is unavailable or ambiguous".into());
    }
    Ok(found[0])
}


/// Provides compact for the broker order ui implementation.
fn compact(value: Cell<'_>) -> Result<String, String> {
    let mut text = decimal_fixed(&value.text(), 8, false)?;
    if text.contains('.') {
        text = text.trim_end_matches('0').trim_end_matches('.').into();
    }
    Ok(text)
}


/// Provides caption for the broker order ui implementation.
pub fn caption(order: &BrokerOrderDefinition) -> Result<String, String> {
    let c = component(order)?;
    let legs = c.legs.as_ref().ok_or("Missing broker caption legs")?;
    let leg = |l: &TradeLegDefinition| -> Result<String, String> {
        if l.asset_family == Some(TradeAssetFamily::FuturesOption) {
            if l.cell("Strike").is_missing() {
                Ok(String::new())
            } else {
                compact(l.cell("Strike"))
            }
        } else {
            Ok(format!(
                "{} {}",
                if l.cell("SignedQuantity").as_i64().unwrap_or_default() > 0 {
                    "buy"
                } else {
                    "sell"
                },
                l.cell("ContractId").text().as_str()
            ))
        }
    };
    let mut calls: Vec<_> = legs.iter().filter(|l| l.put_call == Some(1)).collect();
    calls.sort_by_key(|l| std::cmp::Reverse(l.cell("SignedQuantity").as_i64().unwrap_or_default()));
    let mut puts: Vec<_> = legs.iter().filter(|l| l.put_call == Some(2)).collect();
    puts.sort_by_key(|l| l.cell("SignedQuantity").as_i64().unwrap_or_default());
    let mut groups = vec![];
    for side in [&calls, &puts] {
        let value = side
            .iter()
            .map(|l| leg(l))
            .collect::<Result<Vec<_>, _>>()?
            .join("-");
        if !value.is_empty() {
            groups.push(value);
        }
    }
    let description = if legs
        .iter()
        .all(|l| l.asset_family == Some(TradeAssetFamily::FuturesOption))
    {
        groups.join(":")
    } else {
        legs.iter()
            .map(leg)
            .collect::<Result<Vec<_>, _>>()?
            .join("-")
    };
    let strategy = c
        .strategy_kind
        .as_ref()
        .filter(|kind| !matches!(kind, TradeStrategyKind::Unrecognized(_)))
        .map(|kind| kind.label().into_owned())
        .unwrap_or_default();
    let kind = match strategy.as_str() {
        "IronCondor" => {
            let mut highest: Option<ExactDecimal> = None;
            for call in &calls {
                if !call.cell("Strike").is_missing() {
                    let value = dec(call.cell("Strike"))?;
                    if highest
                        .as_ref()
                        .is_none_or(|old| compare(&value, old).is_gt())
                    {
                        highest = Some(value);
                    }
                }
            }
            let short = calls.iter().any(|l| {
                l.cell("SignedQuantity").as_i64().unwrap_or_default() > 0
                    && highest.as_ref().is_some_and(|v| {
                        dec(l.cell("Strike")).is_ok_and(|s| compare(&s, v).is_eq())
                    })
            });
            if short {
                "ShortIronCondor"
            } else {
                "LongIronCondor"
            }
        }
        "VerticalSpread" => "Vertical Spread",
        "FuturesOutright" => "Futures",
        other => other,
    };
    Ok(format!(
        "{kind} = {description} @ {}",
        compact(order.cell("CurrentSignedNetDebitLimit"))?
    ))
}


/// Returns the user-facing label for this value.
fn label(value: Cell<'_>) -> Option<Label> {
    match value {
        Cell::Missing => None,
        Cell::Signed(n) => Some(Label::Number(n)),
        Cell::Unsigned(n) => Some(Label::Number(n as i64)),
        other => Some(Label::Text(other.text())),
    }
}


/// Provides summary for the broker order ui implementation.
pub fn summary(
    order: &BrokerOrderDefinition,
    execution: Option<&OrderExecutionDefinition>,
) -> Result<BrokerSummary, String> {
    let terminal = execution.filter(|e| {
        matches!(
            e.status,
            Some(
                OrderExecutionStatus::Filled
                    | OrderExecutionStatus::Cancelled
                    | OrderExecutionStatus::Rejected
            )
        )
    });
    let details = order.order.as_ref();
    Ok(BrokerSummary {
        order_id: broker_reads::typed_identity(
            order.id.as_ref().ok_or("Missing broker order identity")?,
        )?,
        status: label(
            terminal
                .map(|e| e.cell("Status"))
                .unwrap_or_else(|| order.cell("Status")),
        ),
        broker_status: label(order.cell("Status")),
        execution_status: label(execution.cell("Status")),
        price: order.current_signed_net_debit_limit.clone(),
        broker_revision: order.broker_revision,
        time_in_force: details.and_then(|d| d.time_in_force.clone()),
        broker_algorithm: label(details.cell("BrokerAlgorithm")),
        algorithm_pace: details.and_then(|d| d.algorithm_pace.clone()),
        requested: execution.and_then(|e| e.order_quantity),
        filled: execution.and_then(|e| e.cumulative_filled_quantity),
        remaining: execution.map(|e| {
            (i64::from(e.order_quantity.unwrap_or_default())
                - i64::from(e.cumulative_filled_quantity.unwrap_or_default()))
            .max(0)
        }),
        dispatch_category: order.dispatch_category.clone(),
        dispatch_detail: order.dispatch_detail.clone(),
        changed_at_utc: order.changed_at_utc.clone(),
    })
}


/// Provides mutation for the broker order ui implementation.
pub fn mutation(
    order: &BrokerOrderDefinition,
    _execution: Option<&OrderExecutionDefinition>,
    pending: bool,
) -> Result<BrokerMutation, String> {
    let c = component(order)?;
    Ok(BrokerMutation {
        can_update: !pending && order.can_update == Some(true),
        can_cancel: !pending && order.can_cancel == Some(true),
        update_disabled_reason: order.update_disabled_reason.clone(),
        cancel_disabled_reason: order.cancel_disabled_reason.clone(),
        minimum: c.minimum_signed_net_debit_limit.clone(),
        maximum: c.maximum_signed_net_debit_limit.clone(),
        tick: c.tick_increment.clone(),
        pending,
    })
}


/// Provides properties for the broker order ui implementation.
pub fn properties(value: &impl Cells, names: &[&str]) -> Result<Properties, String> {
    Ok(Properties {
        properties: names
            .iter()
            .map(|name| {
                let value = value.cell(name);
                let display = if name.ends_with("AtUtc") && !value.is_missing() {
                    crate::backend::date_display::general(&value.text())?
                } else {
                    match value {
                        Cell::Boolean(v) => if v { "True" } else { "False" }.into(),
                        _ => value.text(),
                    }
                };
                Ok(Property {
                    name: (*name).into(),
                    display,
                })
            })
            .collect::<Result<Vec<_>, String>>()?,
    })
}
pub const SUMMARY_NAMES: &[&str] = &[
    "OrderId",
    "Status",
    "BrokerStatus",
    "ExecutionStatus",
    "Price",
    "BrokerRevision",
    "TimeInForce",
    "BrokerAlgorithm",
    "AlgorithmPace",
    "Requested",
    "Filled",
    "Remaining",
    "DispatchCategory",
    "DispatchDetail",
    "ChangedAtUtc",
];
pub const FILL_NAMES: &[&str] = &[
    "ExecutionFillId",
    "ExecutionAttemptId",
    "ComponentId",
    "TradeLegId",
    "LegacyMarketInstrumentId",
    "SignedQuantity",
    "Price",
    "Commission",
    "FilledAtUtc",
    "ExternalExecutionId",
    "ContractId",
];
