//! Compact typed workflow state. Full immutable backend evidence remains encoded
//! until the operator opens its schema-driven inspector; no JSON tree is retained.
use super::{
    cells::{Cell, Cells},
    trade_contracts::FuturesItiSignalV2ReadModel,
    wire_types::FromBackend,
};
use crate::backend::{
    codec,
    contracts::{timestamp, utc_roundtrip},
    schema::Registry,
};
use rmpv::Value;
use std::sync::Arc;
pub const VIEW: &str = "TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model.IntrinsicTimeStrategyWorkflowView";
pub const STAGE: &str = "TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model.StrategyWorkflowStageState";
pub const STAGES: [(&str, &str, &str); 5] = [
    ("RegimeDiscovery", "regime-discovery", "Regime Discovery"),
    ("MarketCondition", "market-condition", "Market Condition"),
    ("TradeSelection", "trade-selection", "Trade Selection"),
    ("OrderComposition", "order-composition", "Order Composition"),
    ("RiskManagement", "risk-management", "Risk Management"),
];

/// Stage Header used by the strategy component.
#[derive(Clone, Debug)]
pub struct StageHeader {
    /// Processing associated with this stage header.
    pub processing: String,
    /// Continuation associated with this stage header.
    pub continuation: String,
    /// Optional completed; `None` represents an absent value.
    pub completed: Option<chrono::DateTime<chrono::Utc>>,
    /// Optional failed; `None` represents an absent value.
    pub failed: Option<chrono::DateTime<chrono::Utc>>,
    /// Optional failure; `None` represents an absent value.
    pub failure: Option<StageFailure>,
    /// User-facing sentence recorded in C# workflow evidence.
    pub reason_sentence: String,
}

/// Stage Failure used by the strategy component.
#[derive(Clone, Debug)]
pub struct StageFailure {
    /// Error type associated with this stage failure.
    pub error_type: String,
    /// Error code associated with this stage failure.
    pub error_code: String,
    /// Error message associated with this stage failure.
    pub error_message: String,
}

/// Workflow Header used by the strategy component.
#[derive(Clone, Debug)]
pub struct WorkflowHeader {
    /// Id associated with this workflow header.
    pub id: String,
    /// Definition id associated with this workflow header.
    pub definition_id: String,
    /// Entity contract associated with this workflow header.
    pub entity_contract: String,
    pub assignment_key: Option<String>,
    pub signal_sequence: i64,
    /// Entity date associated with this workflow header.
    pub entity_date: String,
    /// Frame associated with this workflow header.
    pub frame: String,
    /// Trigger id associated with this workflow header.
    pub trigger_id: String,
    /// Correlation id associated with this workflow header.
    pub correlation_id: String,
    /// Causation id associated with this workflow header.
    pub causation_id: String,
    /// Definition version associated with this workflow header.
    pub definition_version: String,
    /// Revision associated with this workflow header.
    pub revision: u64,
    /// Current status text or state exposed by this component.
    pub status: String,
    /// Outcome associated with this workflow header.
    pub outcome: String,
    /// End-state text derived from original receipt fields, never tooltip text.
    pub end_state: String,
    /// Current stage associated with this workflow header.
    pub current_stage: String,
    /// Stop reason associated with this workflow header.
    pub stop_reason: String,
    /// Started associated with this workflow header.
    pub started: chrono::DateTime<chrono::Utc>,
    /// Updated associated with this workflow header.
    pub updated: chrono::DateTime<chrono::Utc>,
    /// Expires associated with this workflow header.
    pub expires: chrono::DateTime<chrono::Utc>,
    /// Optional terminal; `None` represents an absent value.
    pub terminal: Option<chrono::DateTime<chrono::Utc>>,
    /// Trigger created associated with this workflow header.
    pub trigger_created: chrono::DateTime<chrono::Utc>,
    /// Signal associated with this workflow header.
    pub signal: FuturesItiSignalV2ReadModel,
    /// Ordered stages retained by WorkflowHeader.
    pub stages: Vec<StageHeader>,
}

/// Workflow View used by the strategy component.
#[derive(Clone)]
pub struct WorkflowView {
    /// Header associated with this workflow view.
    pub header: WorkflowHeader,
    /// Evidence associated with this workflow view.
    pub evidence: Arc<[u8]>,
}

/// Provides value for the strategy implementation.
fn value<'a>(r: &Registry, kind: &str, wire: &'a Value, name: &str) -> Result<&'a Value, String> {
    if wire.is_nil() {
        Ok(&Value::Nil)
    } else if wire.is_array() {
        Ok(r.wire_field(kind, name, wire).unwrap_or(&Value::Nil))
    } else {
        r.wire_field(kind, name, wire)
    }
}

/// Returns the display text for the requested value or field.
fn text(r: &Registry, kind: &str, wire: &Value, name: &str) -> Result<String, String> {
    let v = value(r, kind, wire, name)?;
    if v.is_nil() {
        return Ok(String::new());
    }
    if let Some(text) = v.as_str() {
        return Ok(text.into());
    }
    let field = r.field_kind(kind, name)?;
    if let Some(number) = v.as_i64() {
        return r
            .enum_name(field, number)
            .or_else(|_| Ok(number.to_string()));
    }
    Err(format!("Invalid workflow text {kind}.{name}"))
}

/// Reads a timestamp as an instant while retaining the supported precision.
fn instant(
    r: &Registry,
    kind: &str,
    wire: &Value,
    name: &str,
) -> Result<chrono::DateTime<chrono::Utc>, String> {
    timestamp(value(r, kind, wire, name)?)
}

/// Reads an optional timestamp without inventing a value for missing data.
fn optional_instant(
    r: &Registry,
    kind: &str,
    wire: &Value,
    name: &str,
) -> Result<Option<chrono::DateTime<chrono::Utc>>, String> {
    let v = value(r, kind, wire, name)?;
    if v.is_nil() {
        Ok(None)
    } else {
        timestamp(v).map(Some)
    }
}
impl WorkflowView {
    /// Reads the pinned backend representation and validates its scalar values.
    pub fn from_backend(r: &Registry, wire: &Value) -> Result<Self, String> {
        Ok(Self {
            header: WorkflowHeader::from_backend(r, wire)?,
            evidence: codec::raw(wire)?.into(),
        })
    }
}
impl WorkflowHeader {
    /// Reads the pinned backend representation and validates its scalar values.
    pub fn from_backend(r: &Registry, wire: &Value) -> Result<Self, String> {
        let entity = value(r, VIEW, wire, "EntityId")?;
        let entity_kind = r.field_kind(VIEW, "EntityId")?;
        let iti = value(r, entity_kind, entity, "ItiSignalEntityId")?;
        let iti_kind = r.field_kind(entity_kind, "ItiSignalEntityId")?;
        let id = value(r, VIEW, wire, "WorkflowId")?;
        let id_kind = r.field_kind(VIEW, "WorkflowId")?;
        let id = text(r, id_kind, id, "Value")?;
        let id = uuid::Uuid::parse_str(&id)
            .ok()
            .filter(|id| !id.is_nil())
            .ok_or("Missing workflow identity")?
            .simple()
            .to_string();
        let trigger = value(r, VIEW, wire, "TriggerEvent")?;
        let trigger_kind = r.field_kind(VIEW, "TriggerEvent")?;
        let revision = value(r, VIEW, wire, "WorkflowRevision")?
            .as_i64()
            .filter(|value| *value > 0)
            .ok_or("Invalid workflow revision")? as u64;
        let outcome = text(r, VIEW, wire, "Outcome")?;
        let end_state = committed_end_state(r, wire)?;
        let stop_reason = text(r, VIEW, wire, "StopReasonCode")?;
        let mut stages = Vec::with_capacity(5);
        for (name, _, _) in STAGES {
            let stage = value(r, VIEW, wire, name)?;
            let failure = value(r, STAGE, stage, "Failure")?;
            let failure = if failure.is_nil() {
                None
            } else {
                let kind = r.field_kind(STAGE, "Failure")?;
                Some(StageFailure {
                    error_type: text(r, kind, failure, "ErrorType")?,
                    error_code: text(r, kind, failure, "ErrorCode")?,
                    error_message: text(r, kind, failure, "ErrorMessage")?,
                })
            };
            let continuation = text(r, STAGE, stage, "ContinuationDecision")?;
            stages.push(StageHeader {
                processing: text(r, STAGE, stage, "ProcessingStatus")?,
                continuation,
                completed: optional_instant(r, STAGE, stage, "CompletedAtUtc")?,
                failed: optional_instant(r, STAGE, stage, "FailedAtUtc")?,
                failure,
                reason_sentence: value(r, STAGE, stage, "ReasonSentence")?
                    .as_str().unwrap_or_default().to_owned(),
            });
        }
        Ok(Self {
            id,
            definition_id: text(r, entity_kind, entity, "WorkflowDefinitionId")?,
            entity_contract: text(r, iti_kind, iti, "ContractId")?,
            assignment_key: entity.as_array().and_then(|fields| fields.get(2)).filter(|value| !value.is_nil())
                .map(crate::services::strategy::assignment_key).transpose()?,
            signal_sequence: value(r, trigger_kind, trigger, "EventId")?.as_i64().unwrap_or_default(),
            entity_date: crate::backend::contracts::date_only(value(
                r,
                iti_kind,
                iti,
                "ValueDate",
            )?)?
            .to_string(),
            frame: text(r, iti_kind, iti, "TimePeriod")?,
            trigger_id: text(r, VIEW, wire, "TriggerEventId")?,
            correlation_id: text(r, VIEW, wire, "CorrelationId")?,
            causation_id: text(r, VIEW, wire, "CausationId")?,
            definition_version: text(r, VIEW, wire, "WorkflowDefinitionVersion")?,
            revision,
            status: text(r, VIEW, wire, "Status")?,
            outcome,
            end_state,
            current_stage: text(r, VIEW, wire, "CurrentStage")?,
            stop_reason,
            started: instant(r, VIEW, wire, "StartedAtUtc")?,
            updated: instant(r, VIEW, wire, "UpdatedAtUtc")?,
            expires: instant(r, VIEW, wire, "ExpiresAtUtc")?,
            terminal: optional_instant(r, VIEW, wire, "TerminalAtUtc")?,
            trigger_created: instant(r, trigger_kind, trigger, "CreatedOn")?,
            signal: FuturesItiSignalV2ReadModel::from_backend(value(
                r,
                trigger_kind,
                trigger,
                "FuturesItiSignal",
            )?)?,
            stages,
        })
    }

    /// Reads the occurrence time used to order the supplied event.
    pub fn occurred(&self) -> chrono::DateTime<chrono::Utc> {
        if self.trigger_created.timestamp() <= -62_135_596_800 {
            self.started
        } else {
            self.trigger_created
        }
    }

    /// Provides header for the workflow header implementation.
    pub fn header(&self) -> String {
        let mut out = "=== WORKFLOW ===\r\n".to_owned();
        let id = uuid::Uuid::parse_str(&self.id)
            .map(|id| id.to_string())
            .unwrap_or_default();
        let entity = format!(
            "{}.{}.{}.{}",
            self.definition_id,
            self.entity_contract,
            self.entity_date.replace('-', ""),
            self.frame
        );
        for (label, value) in [
            ("Workflow ID", id),
            ("Workflow entity", entity),
            ("Trigger event ID", self.trigger_id.clone()),
            ("Correlation ID", self.correlation_id.clone()),
            ("Causation ID", self.causation_id.clone()),
            ("Definition", self.definition_id.clone()),
            ("Definition version", self.definition_version.clone()),
            ("Revision", self.revision.to_string()),
            ("Machine status", self.status.clone()),
            ("Business outcome", self.outcome.clone()),
            ("Current stage", self.current_stage.clone()),
            ("Stop reason", self.stop_reason.clone()),
            ("Started UTC", utc_roundtrip(self.started)),
            ("Updated UTC", utc_roundtrip(self.updated)),
            ("Expires UTC", utc_roundtrip(self.expires)),
            (
                "Terminal UTC",
                self.terminal.map(utc_roundtrip).unwrap_or_default(),
            ),
        ] {
            out.push_str(&format!(
                "{label}: {}\r\n",
                if value.trim().is_empty() {
                    "None"
                } else {
                    &value
                }
            ));
        }
        out.push_str("\r\n");
        out
    }
}

/// Extracts the workflow signal's published event time.
pub fn signal_time(
    signal: &FuturesItiSignalV2ReadModel,
) -> Result<chrono::DateTime<chrono::Utc>, String> {
    chrono::DateTime::parse_from_rfc3339(
        signal
            .intrinsic_time
            .as_ref()
            .map(|v| v.as_str())
            .ok_or("Missing strategy timestamp")?,
    )
    .map(|v| v.to_utc())
    .map_err(|_| "Invalid strategy timestamp".into())
}

/// Extracts the workflow signal identity used for correlation and deduplication.
pub fn signal_identity(signal: &FuturesItiSignalV2ReadModel) -> Result<String, String> {
    let at = signal_time(signal)?;
    let ticks = at.timestamp() as i128 * 10_000_000
        + at.timestamp_subsec_nanos() as i128 / 100
        + 621_355_968_000_000_000i128;
    let mut fields = vec![
        signal.cell("ContractId").text(),
        signal.cell("ValueDate").text(),
        signal.cell("TimePeriod").text(),
        ticks.to_string(),
        signal.cell("IntrinsicTimeMode").text(),
        signal.cell("IntrinsicTimeTrend").text(),
    ];
    for name in [
        "IntrinsicPrice",
        "IntrinsicTimeGroupId",
        "IntrinsicTimeLength",
        "TrendPrice",
        "TrendExtreme",
        "TrendReversal",
        "TrendDelta",
        "TargetDelta",
        "Threshold",
        "UpTrendTrigger",
        "DownTrendTrigger",
        "BandLevel",
        "ReversalLevel",
    ] {
        let value = signal.cell(name);
        if value.number().is_none() {
            return Err("Invalid workflow display number".into());
        }
        fields.push(match value {
            Cell::Number(value) => value.to_string(),
            value => value.text(),
        });
    }
    fields.push(signal.cell("TradeState").text());
    Ok(fields.join("|"))
}

impl WorkflowHeader {
    /// Provides row for the workflow header implementation.
    pub fn row(&self, action: u32) -> Result<crate::strategy_workspace::WorkflowRow, String> {
        let mut row = workflow_grid_row(
            &self.id,
            action,
            self.occurred(),
            &self.frame,
            &self.status,
            &self.outcome,
            &self.signal,
            &self.stages,
        )?;
        if self.status == "Completed" && (
            self.outcome == "Completed" && matches!(self.end_state.as_str(), "Submission accepted" | "Submission unconfirmed" | "Entry committed" | "Entry commitment pending" | "Entry commitment unconfirmed")
            || self.outcome == "NoTrade" && matches!(self.end_state.as_str(), "Submission refused" | "Submission unconfirmed")) {
            row.end_state = self.end_state.clone();
        }
        apply_receipt_display(&mut row);
        Ok(row)
    }
}

/// Mirrors the common C# presentation using structured committed evidence. It never authorizes trading.
fn committed_end_state(r: &Registry, wire: &Value) -> Result<String, String> {
    let status = text(r, VIEW, wire, "Status")?;
    let outcome = text(r, VIEW, wire, "Outcome")?;
    if status == "Started" { return Ok("In Progress".into()); }
    let risk = value(r, VIEW, wire, "RiskManagement")?;
    if text(r, STAGE, risk, "ContinuationRuleSetId")? == "EsDailySubmission" {
        let nonempty_id = |kind, object, field| -> Result<bool, String> {
            Ok(uuid::Uuid::parse_str(&text(r, kind, object, field)?).is_ok_and(|id| !id.is_nil()))
        };
        let receipt = status == "Completed" && nonempty_id(VIEW, wire, "ExecutionGrantId")?
            && nonempty_id(STAGE, risk, "SourceEventId")?
            && value(r, STAGE, risk, "ContinuationRuleSetVersion")?.as_i64() == Some(1)
            && text(r, STAGE, risk, "ProcessingStatus")? == "Completed"
            && text(r, STAGE, risk, "ContinuationDecision")? == "Stop";
        let reasons = value(r, STAGE, risk, "ContinuationReasonCodes")?.as_array();
        let reason = reasons.filter(|rows| rows.len() == 1).and_then(|rows| rows[0].as_str());
        return Ok(match (receipt, outcome.as_str(), reason) {
            (true, "Completed", Some("ES_DAILY.SUBMISSION.Accepted")) => "Submission accepted",
            (true, "NoTrade", Some("ES_DAILY.SUBMISSION.Refused")) => "Submission refused",
            _ if status == "Completed" => "Submission unconfirmed",
            _ => fallback_end_state(&status, &outcome),
        }.into());
    }
    if outcome == "Completed" {
        let entry = value(r, VIEW, wire, "EntryCommit")?;
        if !entry.is_nil() {
            let phase = text(r, r.field_kind(VIEW, "EntryCommit")?, entry, "Phase")?;
            return Ok(match phase.as_str() {
                "Committed" => "Entry committed", "Approved" => "Entry commitment pending",
                "OutcomeUnknown" => "Entry commitment unconfirmed", _ => "Completed (submission unconfirmed)",
            }.into());
        }
    }
    Ok(fallback_end_state(&status, &outcome).into())
}

fn fallback_end_state<'a>(status: &str, outcome: &'a str) -> &'a str {
    match outcome {
        "Completed" => "Completed (submission unconfirmed)", "NoTrade" => "No Trade",
        "PipelineFailed" => "Pipeline Failed", "InvalidResult" => "Invalid Result",
        "TimedOut" => "Timed Out", "Cancelled" => "Cancelled", "ConsistencyFault" => "Consistency Fault",
        _ => match status { "Failed" => "Pipeline Failed", "TimedOut" => "Timed Out", "Cancelled" => "Cancelled", _ => "Unknown" },
    }
}

pub fn apply_receipt_display(row:&mut crate::strategy_workspace::WorkflowRow) {
    if let Some(risk)=row.actors.iter_mut().find(|actor|actor.name=="RM") {
        match row.end_state.as_str() {
            "Submission accepted" | "Entry committed" => risk.state="Continued".into(),
            "Submission unconfirmed" | "Completed (submission unconfirmed)" | "Entry commitment unconfirmed" | "Entry commitment pending" => risk.state="Stopped".into(),
            _=>{}
        }
    }
}

/// Formats the same grid columns for historical summaries and live updates.
pub fn workflow_grid_row(
    id: &str,
    action: u32,
    occurred: chrono::DateTime<chrono::Utc>,
    frame: &str,
    status: &str,
    outcome: &str,
    signal: &FuturesItiSignalV2ReadModel,
    stages: &[StageHeader],
) -> Result<crate::strategy_workspace::WorkflowRow, String> {
    use crate::strategy_workspace::{WorkflowActor, WorkflowRow};
    let local = occurred.with_timezone(&chrono_tz::America::New_York);
    let occurred_on = if frame == "Daily" {
        local.format("%I:%M:%S%.3f %p")
    } else {
        local.format("%d-%b-%Y %I:%M:%S%.3f %p")
    }
    .to_string();
    let resolved = if outcome != "None" {
        outcome
    } else {
        match status {
            "Failed" => "PipelineFailed",
            "TimedOut" => "TimedOut",
            "Cancelled" => "Cancelled",
            _ => "None",
        }
    };
    let end_state = if status == "Started" {
        "In Progress"
    } else {
        match resolved {
            "Completed" => "Completed (submission unconfirmed)",
            "NoTrade" => "No Trade",
            "PipelineFailed" => "Pipeline Failed",
            "InvalidResult" => "Invalid Result",
            "TimedOut" => "Timed Out",
            "Cancelled" => "Cancelled",
            "ConsistencyFault" => "Consistency Fault",
            _ => "Unknown",
        }
    }
    .into();
    let mut actors = Vec::new();
    for (stage, short) in stages.iter().zip(["RD", "MC", "TS", "OC", "RM"]) {
        if stage.processing == "NotStarted" {
            continue;
        }
        let state = match (stage.processing.as_str(), stage.continuation.as_str()) {
            ("Processing", _) => "Processing",
            ("Completed", "Proceed") => "Continued",
            ("Completed", "Stop") if resolved == "NoTrade" => "No Trade",
            ("Completed", "Stop") if resolved == "Completed" => "Continued",
            ("Completed", "Stop") => "Stopped",
            ("Completed", _) => "Processing",
            ("Failed", _) => "Failed",
            ("TimedOut", _) => "Timed Out",
            ("Cancelled", _) => "Cancelled",
            _ => "Stopped",
        };
        actors.push(WorkflowActor {
            name: short.into(),
            value: stage.reason_sentence.clone(),
            state: state.into(),
        });
        if !matches!(state, "Processing" | "Continued") {
            break;
        }
    }
    Ok(WorkflowRow {
        legacy_unassigned: false,
        id: id.into(),
        action,
        trigger_identity: signal_identity(signal)?,
        occurred_on,
        signal: signal.cell("IntrinsicTimeMode").text(),
        trend: signal.cell("IntrinsicTimeTrend").text(),
        futures_price: format!(
            "{:.2}",
            signal
                .cell("IntrinsicPrice")
                .number()
                .ok_or("Invalid workflow display number")?
        ),
        outcome: outcome.into(),
        end_state,
        actors,
    })
}
