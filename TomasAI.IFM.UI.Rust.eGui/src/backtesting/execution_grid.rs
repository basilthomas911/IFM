//! Authoritative Application execution cells. No price averaging, P&L or indicator lookup occurs here.
use eframe::egui;
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};
#[derive(Clone, Debug, Default, Deserialize, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct IndicatorContext {
    pub availability: String,
    pub ema20: Option<String>,
    pub ema50: Option<String>,
    pub ema200: Option<String>,
    pub atr: Option<String>,
    pub bar_end_utc: Option<String>,
    pub available_at_utc: Option<String>,
    pub ema_event_log_id: Option<serde_json::Value>,
    pub atr_event_log_id: Option<serde_json::Value>,
    pub evidence_identity: Option<String>,
    pub unavailable_reason: Option<String>,
}
#[derive(Clone, Debug, Default, Deserialize, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct ExecutionContext {
    pub version: i32,
    pub basis: String,
    pub verification: String,
    pub entry_price: Option<String>,
    pub exit_price: Option<String>,
    pub first_entry_at_utc: Option<String>,
    pub last_entry_at_utc: Option<String>,
    pub first_exit_at_utc: Option<String>,
    pub final_exit_at_utc: Option<String>,
    pub opening_quantity: Option<serde_json::Value>,
    pub closing_quantity: Option<serde_json::Value>,
    pub gross_usd: Option<String>,
    pub fees_usd: Option<String>,
    pub net_usd: Option<String>,
    pub outcome: Option<String>,
    pub dc_at_utc: Option<String>,
    pub dc_price: Option<String>,
    pub signal_at_utc: Option<String>,
    pub signal_price: Option<String>,
    pub locked_threshold: Option<String>,
    pub entry_fraction: Option<String>,
    pub trail_distance: Option<String>,
    pub signal_target_price: Option<String>,
    pub at_dc: Option<IndicatorContext>,
    pub at_entry: Option<IndicatorContext>,
    pub exit_reason: Option<String>,
    pub exit_reason_at_utc: Option<String>,
    pub current_stop_price: Option<String>,
    pub position_observed_at_utc: Option<String>,
    pub coverage: BTreeMap<String, String>,
    pub evidence: BTreeMap<String, String>,
}
impl ExecutionContext {
    pub fn valid(&self) -> bool {
        self.version == 1
            && self.coverage.len() <= 128
            && self.evidence.len() <= 128
            && serde_json::to_vec(self).is_ok_and(|bytes| bytes.len() <= 64 * 1024)
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum Column {
    Strategy,
    Contract,
    Side,
    Quantity,
    Status,
    EntryTime,
    EntryPrice,
    ExitTime,
    ExitPrice,
    DcEma,
    DcAtr,
    EntryEma,
    EntryAtr,
    Gross,
    Fees,
    Net,
    Outcome,
    ExitReason,
    Verification,
}
pub const COLUMNS: [Column; 19] = [
    Column::Strategy,
    Column::Contract,
    Column::Side,
    Column::Quantity,
    Column::Status,
    Column::EntryTime,
    Column::EntryPrice,
    Column::ExitTime,
    Column::ExitPrice,
    Column::DcEma,
    Column::DcAtr,
    Column::EntryEma,
    Column::EntryAtr,
    Column::Gross,
    Column::Fees,
    Column::Net,
    Column::Outcome,
    Column::ExitReason,
    Column::Verification,
];
impl Column {
    pub fn label(self) -> &'static str {
        match self {
            Self::Strategy => "Strategy",
            Self::Contract => "Contract",
            Self::Side => "Side",
            Self::Quantity => "Executed / open qty",
            Self::Status => "Status",
            Self::EntryTime => "First entry (ET)",
            Self::EntryPrice => "Entry fill-weighted price",
            Self::ExitTime => "Final exit (ET)",
            Self::ExitPrice => "Closing fill-weighted price",
            Self::DcEma => "EMA state / values at DC",
            Self::DcAtr => "ATR at DC",
            Self::EntryEma => "EMA at entry",
            Self::EntryAtr => "ATR at entry",
            Self::Gross => "Gross USD",
            Self::Fees => "Fees USD",
            Self::Net => "Net USD",
            Self::Outcome => "Final outcome",
            Self::ExitReason => "Committed exit intent",
            Self::Verification => "Verification",
        }
    }
}
pub struct Columns(pub BTreeSet<Column>);
impl Default for Columns {
    fn default() -> Self {
        Self(COLUMNS.into_iter().collect())
    }
}
impl Columns {
    pub fn picker(&mut self, ui: &mut egui::Ui) {
        egui::CollapsingHeader::new("Position columns").show(ui, |ui| {
            ui.horizontal_wrapped(|ui| {
                for column in COLUMNS {
                    let mut enabled = self.0.contains(&column);
                    if ui.checkbox(&mut enabled, column.label()).changed() {
                        if enabled {
                            self.0.insert(column);
                        } else {
                            self.0.remove(&column);
                        }
                    }
                }
            });
        });
    }
}
fn text(value: Option<&str>) -> String {
    value
        .filter(|v| !v.is_empty())
        .unwrap_or("Unavailable")
        .into()
}
fn et(value: Option<&str>) -> String {
    value
        .and_then(|utc| chrono::DateTime::parse_from_rfc3339(utc).ok())
        .map(|utc| {
            utc.with_timezone(&chrono_tz::America::New_York)
                .format("%Y-%m-%d %H:%M:%S%.3f %Z")
                .to_string()
        })
        .unwrap_or_else(|| "Unavailable".into())
}
fn indicator(value: Option<&IndicatorContext>, atr: bool) -> String {
    let Some(value) = value else {
        return "Unavailable — frozen context not captured".into();
    };
    if value.availability != "Ready" && value.availability != "Available" {
        return format!(
            "Unavailable — {}",
            value
                .unavailable_reason
                .as_deref()
                .unwrap_or("Context not qualified")
        );
    }
    if atr {
        text(value.atr.as_deref())
    } else {
        format!(
            "20:{} / 50:{} / 200:{}",
            text(value.ema20.as_deref()),
            text(value.ema50.as_deref()),
            text(value.ema200.as_deref())
        )
    }
}
pub fn cell(position: &super::results::Position, column: Column) -> String {
    let context = position.execution_context.as_ref();
    match column {
        Column::Strategy => position.policy.clone(),
        Column::Contract => position.contract_id.clone(),
        Column::Side => position.side.clone(),
        Column::Quantity => format!("{} / {}", position.quantity, position.open_quantity),
        Column::Status => position.status.clone(),
        Column::EntryTime => et(context
            .and_then(|c| c.first_entry_at_utc.as_deref())
            .or(Some(&position.opened_at_utc))),
        Column::ExitTime => et(context
            .and_then(|c| c.final_exit_at_utc.as_deref())
            .or(position.closed_at_utc.as_deref())),
        Column::EntryPrice => text(context.and_then(|c| c.entry_price.as_deref())),
        Column::ExitPrice => text(context.and_then(|c| c.exit_price.as_deref())),
        Column::DcEma => format!(
            "State: {} • {}",
            text(context.and_then(|c| c.evidence.get("emaStateAtDc").map(String::as_str))),
            indicator(context.and_then(|c| c.at_dc.as_ref()), false)
        ),
        Column::DcAtr => indicator(context.and_then(|c| c.at_dc.as_ref()), true),
        Column::EntryEma => indicator(context.and_then(|c| c.at_entry.as_ref()), false),
        Column::EntryAtr => indicator(context.and_then(|c| c.at_entry.as_ref()), true),
        Column::Gross => text(context.and_then(|c| c.gross_usd.as_deref())),
        Column::Fees => text(context.and_then(|c| c.fees_usd.as_deref())),
        Column::Net => text(context.and_then(|c| c.net_usd.as_deref())),
        Column::Outcome => {
            if position.status == "Closed" {
                text(context.and_then(|c| c.outcome.as_deref()))
            } else {
                "Not final".into()
            }
        }
        Column::ExitReason => text(context.and_then(|c| c.exit_reason.as_deref())),
        Column::Verification => text(context.map(|c| c.verification.as_str())),
    }
}
pub fn details(ui: &mut egui::Ui, context: Option<&ExecutionContext>) {
    ui.strong("Frozen decision / execution evidence");
    if let Some(context) = context {
        ui.label(&context.basis);
        ui.label(format!("Verification: {}", context.verification));
        if let Some(dc) = &context.at_dc {
            ui.label(format!(
                "DC context: {} • bar end {} • available {} • evidence {}",
                dc.availability,
                text(dc.bar_end_utc.as_deref()),
                text(dc.available_at_utc.as_deref()),
                text(dc.evidence_identity.as_deref())
            ));
        }
        if let Some(entry) = &context.at_entry {
            ui.label(format!(
                "Entry context: {} • {}",
                entry.availability,
                text(entry.unavailable_reason.as_deref())
            ));
        }
        for (key, reason) in &context.coverage {
            ui.label(format!("{key}: {reason}"));
        }
        egui::CollapsingHeader::new("Original ownership and execution evidence").show(ui, |ui| {
            ui.monospace(serde_json::to_string_pretty(context).unwrap_or_default());
        });
    } else {
        ui.label("Execution context was not published for this historical snapshot. Current indicators are never substituted.");
    }
}

pub fn tooltip(position: &super::results::Position, column: Column) -> String {
    let context = position.execution_context.as_ref();
    match column {
        Column::EntryTime => text(
            context
                .and_then(|c| c.first_entry_at_utc.as_deref())
                .or(Some(&position.opened_at_utc)),
        ),
        Column::ExitTime => text(
            context
                .and_then(|c| c.final_exit_at_utc.as_deref())
                .or(position.closed_at_utc.as_deref()),
        ),
        Column::DcEma | Column::DcAtr | Column::EntryEma | Column::EntryAtr => context
            .and_then(|c| {
                if matches!(column, Column::DcEma | Column::DcAtr) {
                    c.at_dc.as_ref()
                } else {
                    c.at_entry.as_ref()
                }
            })
            .map(|value| serde_json::to_string_pretty(value).unwrap_or_default())
            .unwrap_or_else(|| "Frozen evidence not captured".into()),
        Column::ExitReason => context.and_then(|c|c.coverage.get("exitReason")).cloned().unwrap_or_else(||"Committed monitor intent; independent closing-order causation has not been asserted.".into()),
        _ => context.map(|c| c.basis.clone()).unwrap_or_else(|| {
            "Owning committed position snapshot; no execution-context projection available".into()
        }),
    }
}
