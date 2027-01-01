//! Normal v2 snapshot presentation: cheap projected summaries and lazy canonical details.
use serde::{Deserialize, Serialize};
use eframe::egui;
use chrono::{DateTime, Utc};
use chrono_tz::Tz;

pub const VERSION: &str = "EsDailySnapshotPresentation.v2";
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Page { pub schema:String, pub payload_kind:String, pub query_state:String, pub cursor_order:String, pub has_more:bool, pub next_evaluation_id:Option<String>, pub evaluations:Vec<Evaluation> }
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Evaluation {
    pub evaluation_id:String, pub snapshot_id:String, pub snapshot_hash:String, pub group_id:String, pub strategy:Strategy,
    pub original_trigger_id:String, pub horizon:String, pub contract:Option<String>, pub value_date:Option<String>,
    pub signal_mode:Option<String>,pub signal_trend:Option<String>,pub original_price_number_json:Option<String>,pub original_signal_time:OriginalTime,
    pub operators:Vec<OperatorRow>, pub recording:Recording, pub financial:Financial, pub risk_approved:bool,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, Deserialize, Serialize)]
pub enum Strategy { MorningBull, MorningBear, AfternoonBullFade, AfternoonBearExtension }
#[derive(Clone, Copy, Debug, PartialEq, Eq, Deserialize, Serialize)]
pub enum Operator { RegimeDiscovery, MarketCondition, TradeSelection, OrderComposition, RiskManagement }
impl Operator {
    pub fn ordinal(self)->usize {match self {Self::RegimeDiscovery=>1,Self::MarketCondition=>2,Self::TradeSelection=>3,Self::OrderComposition=>4,Self::RiskManagement=>5}}
    pub fn label(self)->&'static str {match self {Self::RegimeDiscovery=>"Regime Discovery",Self::MarketCondition=>"Market Condition",Self::TradeSelection=>"Trade Selection",Self::OrderComposition=>"Order Composition",Self::RiskManagement=>"Risk Management"}}
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, Deserialize, Serialize)]
pub enum Execution { Pending, Running, Evaluated, Failed, TimedOut, NotExecuted, Interrupted }
#[derive(Clone, Copy, Debug, PartialEq, Eq, Deserialize, Serialize)]
pub enum Decision { Eligible, NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, Selected, Composed, RiskApproved, BlockedByUpstream, NoDecision }
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct OriginalTime {pub status:String,pub exact_nanoseconds:Option<String>,pub encoding:String,pub clock_domain:Option<String>,pub reason:Option<String>}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Prior {pub decision_id:String,pub content_sha256:String,pub operator:Operator}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Check {pub rule_code:String,pub state:String,pub explanation:String,pub actual_canonical_json:String,pub required_canonical_json:String,pub missing_fields:Vec<String>,pub upstream_decision_id:Option<String>}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct OperatorRow {pub ordinal:usize,pub operator:Operator,pub projection_state:String,pub decision_id:Option<String>,pub content_sha256:Option<String>,pub execution_status:Option<Execution>,pub business_decision:Option<Decision>,pub reason_code:Option<String>,pub explanation:Option<String>,pub checks_projection:String,pub previous_results:Vec<Prior>,pub checks:Vec<Check>}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Recording {pub stored_recording_state:String,pub projection_state:String,pub five_operator_rows_observed:bool,pub finalization_observed:bool,pub source_coverage:String,pub integrity_scope:String,
    #[serde(default,skip_serializing_if="Option::is_none")]pub processed_decision_prefix_complete:Option<bool>,
    #[serde(default,skip_serializing_if="Option::is_none")]pub processed_operator_count:Option<usize>,
    #[serde(default,skip_serializing_if="Option::is_none")]pub workflow_failure:Option<WorkflowFailure>,
    #[serde(default,skip_serializing_if="Option::is_none")]pub workflow_terminal_outcome:Option<String>}
#[derive(Clone, Debug, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct WorkflowFailure {pub operator:Operator,pub boundary:String,pub category:String,pub explanation:String}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all="camelCase", deny_unknown_fields)]
pub struct Financial {pub observation_state:String,pub recorded_financial_effect:Option<String>,pub handoff_disposition:Option<String>,pub actual_receipt_count:usize,pub receipt_projection:String,pub actual_receipt_json:Vec<String>}

fn hash(s:&str)->bool {s.len()==64&&s.bytes().all(|b|b.is_ascii_digit()||(b'a'..=b'f').contains(&b))}
fn opaque(s:&str)->bool {!s.is_empty()&&s.len()<=512&&!s.chars().any(char::is_control)}
fn identity(s:&str,prefix:&str)->bool {s.strip_prefix(prefix).is_some_and(hash)}
fn bounded(s:&str,max:usize)->bool {s.len()<=max}
fn integer(s:&str)->Option<i64> {let n=s.parse::<i64>().ok()?;(n.to_string()==s||s=="-0").then_some(n)}

pub fn decode(bytes:&[u8])->Result<Page,String> {
    if bytes.is_empty()||bytes.len()>768*1024 {return Err("Snapshot presentation byte bound".into());}
    let page:Page=serde_json::from_slice(bytes).map_err(|e|format!("Snapshot presentation contract: {e}"))?;
    if page.schema!=VERSION||page.evaluations.len()>20||page.cursor_order.len()>512 {return Err("Unsupported/bounded presentation schema".into());}
    if !matches!(page.payload_kind.as_str(),"SummaryPage"|"EvaluationDetail")||page.payload_kind=="SummaryPage"&&bytes.len()>256*1024||page.payload_kind=="EvaluationDetail"&&page.evaluations.len()!=1{return Err("Snapshot presentation payload kind/bound".into());}
    let mut seen=std::collections::HashSet::new();
    for evaluation in &page.evaluations {validate(evaluation)?;if !seen.insert(&evaluation.evaluation_id){return Err("Duplicate evaluation identity".into());}}
    if page.has_more&&page.next_evaluation_id.as_ref()!=page.evaluations.last().map(|e|&e.evaluation_id) {return Err("Cursor does not bind the last actual evaluation".into());}
    Ok(page)
}
fn validate(e:&Evaluation)->Result<(),String> {
    if !identity(&e.evaluation_id,"esdaily.eval.v1:")||!identity(&e.snapshot_id,"esdaily.snapshot.v1:")||!identity(&e.group_id,"esdaily.group.v1:")||!hash(&e.snapshot_hash)||!opaque(&e.original_trigger_id)||e.horizon!="Daily"||e.operators.len()!=5 {return Err("Snapshot identity/five-slot contract".into());}
    let time=&e.original_signal_time;
    if !matches!(time.status.as_str(),"Present"|"NotObserved"|"NotAvailableAtCapture"|"NotCaptured"|"SourceFault")||!matches!(time.encoding.as_str(),"UnixNanoseconds.v1"|"Uninterpreted")||time.exact_nanoseconds.as_ref().is_some_and(|s|integer(s).is_none())||time.encoding=="UnixNanoseconds.v1"&&(time.status!="Present"||time.exact_nanoseconds.is_none()) {return Err("Lossless original time contract".into());}
    let mut ids=std::collections::HashSet::new();
    for (i,row) in e.operators.iter().enumerate() {
        if row.ordinal!=i+1||row.operator.ordinal()!=row.ordinal||row.checks.len()>512 {return Err("Operator ordinal/roster bound".into());}
        if !matches!(row.checks_projection.as_str(),"NotObserved"|"NotFetched"|"Observed")||row.checks_projection=="NotFetched"&&(!row.previous_results.is_empty()||!row.checks.is_empty()){return Err("Summary/detail projection contract".into());}
        if matches!(row.projection_state.as_str(),"NotObserved"|"NotRun") {
            if row.checks_projection!="NotObserved"{return Err("Missing result has a false check projection".into());}
            if row.decision_id.is_some()||row.content_sha256.is_some()||row.execution_status.is_some()||row.business_decision.is_some()||row.reason_code.is_some()||row.explanation.is_some()||!row.previous_results.is_empty()||!row.checks.is_empty(){return Err("Missing stage contains fabricated result".into());}
            continue;
        }
        if !matches!(row.projection_state.as_str(),"Observed"|"ObservedPriorUnavailable")||!row.decision_id.as_deref().is_some_and(opaque)||!row.content_sha256.as_deref().is_some_and(hash)||row.execution_status.is_none()||row.business_decision.is_none()||!row.reason_code.as_deref().is_some_and(opaque)||!row.explanation.as_deref().is_some_and(|s|!s.is_empty()&&bounded(s,65536))||(row.checks_projection!="NotFetched"&&row.previous_results.len()!=i)||!ids.insert(row.decision_id.as_ref().unwrap()) {return Err("Actual result metadata/chain contract".into());}
        let positive=match row.operator {Operator::RegimeDiscovery|Operator::MarketCondition=>Decision::Eligible,Operator::TradeSelection=>Decision::Selected,Operator::OrderComposition=>Decision::Composed,Operator::RiskManagement=>Decision::RiskApproved};
        let legal=if row.execution_status==Some(Execution::Evaluated) {row.business_decision==Some(positive)||matches!(row.business_decision,Some(Decision::NotEligible|Decision::NotApplicable|Decision::InputUnavailable|Decision::ConfigurationUnavailable))||i>0&&row.business_decision==Some(Decision::BlockedByUpstream)}else{!matches!(row.execution_status,Some(Execution::Pending|Execution::Running))&&row.business_decision==Some(Decision::NoDecision)};
        if !legal {return Err("Operator execution/business decision mismatch".into());}
        let mut prior_ids=std::collections::HashSet::new();let mut unresolved=false;
        for (p,prior) in row.previous_results.iter().enumerate() {
            let previous=&e.operators[p];
            if prior.operator.ordinal()!=p+1||!opaque(&prior.decision_id)||!hash(&prior.content_sha256)||!prior_ids.insert(&prior.decision_id)||previous.decision_id.as_ref().is_some_and(|id|id!=&prior.decision_id)||previous.content_sha256.as_ref().is_some_and(|h|h!=&prior.content_sha256) {return Err("Canonical earlier-stage reference conflict".into());}
            unresolved|=previous.decision_id.is_none();
        }
        if row.checks_projection!="NotFetched"&&(row.projection_state=="ObservedPriorUnavailable")!=unresolved {return Err("Prior projection availability mismatch".into());}
        for check in &row.checks {if !opaque(&check.rule_code)||check.missing_fields.len()>512||!bounded(&check.explanation,65536)||!bounded(&check.actual_canonical_json,1024*1024)||!bounded(&check.required_canonical_json,1024*1024){return Err("Check payload bound".into());}}
    }
    let observed=e.operators.iter().filter(|o|o.decision_id.is_some()).count();
    if let Some(failure)=&e.recording.workflow_failure {
        let last=e.operators.get(observed.wrapping_sub(1)).ok_or("Workflow failure has no actual decision")?;
        if failure.operator!=last.operator||!matches!(failure.boundary.as_str(),"Before"|"After")||failure.category.is_empty()||failure.category.len()>128||failure.explanation.len()>512||failure.boundary=="Before"&&last.execution_status==Some(Execution::Evaluated)||e.recording.workflow_terminal_outcome.as_deref()!=Some("StrategyError") {return Err("Workflow failure metadata conflicts with the actual processed prefix".into());}
    }else if e.recording.workflow_terminal_outcome.is_some(){return Err("Workflow terminal failure has no actual failure metadata".into());}
    let prefix_complete=e.recording.processed_decision_prefix_complete.unwrap_or(e.recording.finalization_observed&&observed==5);
    if e.recording.five_operator_rows_observed!=(observed==5)||e.recording.processed_operator_count.is_some_and(|count|count!=observed)||e.recording.finalization_observed&&(!prefix_complete||observed==0)||e.recording.finalization_observed!=(e.recording.projection_state=="Finalized")||!matches!(e.recording.projection_state.as_str(),"Partial"|"Finalized") {return Err("Recording dimension conflict".into());}
    if e.recording.finalization_observed&&observed<5||e.operators.iter().any(|row|row.projection_state=="NotRun") {
        if !e.recording.finalization_observed||!prefix_complete||observed>=5||!e.operators[..observed].iter().all(|row|row.decision_id.is_some())||!e.operators[observed..].iter().all(|row|row.projection_state=="NotRun"){return Err("Not Run slots do not follow a completed actual prefix".into());}
        for row in &e.operators[..observed-1] {let positive=match row.operator{Operator::RegimeDiscovery|Operator::MarketCondition=>Decision::Eligible,Operator::TradeSelection=>Decision::Selected,Operator::OrderComposition=>Decision::Composed,Operator::RiskManagement=>Decision::RiskApproved};if row.execution_status!=Some(Execution::Evaluated)||row.business_decision!=Some(positive){return Err("A processed decision follows a terminal outcome".into());}}
        let last=&e.operators[observed-1];if last.execution_status==Some(Execution::Evaluated)&&matches!(last.business_decision,Some(Decision::Eligible|Decision::Selected|Decision::Composed|Decision::RiskApproved|Decision::BlockedByUpstream))&&e.recording.workflow_failure.is_none(){return Err("Finalized short prefix has no terminal decision".into());}
    }
    let risk=&e.operators[4];if e.risk_approved!=(risk.execution_status==Some(Execution::Evaluated)&&risk.business_decision==Some(Decision::RiskApproved)){return Err("Risk decision dimension conflict".into());}
    if e.financial.actual_receipt_count>128||e.financial.actual_receipt_json.len()>128||e.financial.actual_receipt_json.iter().any(|s|!bounded(s,1024*1024))||!matches!(e.financial.receipt_projection.as_str(),"NotFetched"|"Observed")||e.financial.receipt_projection=="NotFetched"&&!e.financial.actual_receipt_json.is_empty()||!matches!(e.financial.observation_state.as_str(),"NotObserved"|"RecordedReceipts")||(e.financial.observation_state=="NotObserved")!=(e.financial.actual_receipt_count==0)||e.financial.receipt_projection=="Observed"&&e.financial.actual_receipt_json.len()!=e.financial.actual_receipt_count{return Err("Financial observation dimension conflict".into());}
    Ok(())
}

pub fn original_datetime(e:&Evaluation,zone:Tz)->Option<String> {
    let time=&e.original_signal_time;if time.status!="Present"||time.encoding!="UnixNanoseconds.v1" {return None;}
    let ns=integer(time.exact_nanoseconds.as_deref()?)?;
    let utc=DateTime::<Utc>::from_timestamp(ns.div_euclid(1_000_000_000),ns.rem_euclid(1_000_000_000) as u32)?;
    Some(utc.with_timezone(&zone).format("%Y-%m-%d %H:%M:%S%.9f %Z").to_string())
}
/// Operator hashes are immutable; finalization and financial read models may advance later.
pub fn detail_matches_summary(detail:&Evaluation,summary:&Evaluation)->bool {
    detail.evaluation_id==summary.evaluation_id&&detail.snapshot_hash==summary.snapshot_hash&&
    detail.operators.iter().map(|s|&s.content_sha256).eq(summary.operators.iter().map(|s|&s.content_sha256))&&
    detail.recording.stored_recording_state==summary.recording.stored_recording_state&&
    detail.recording.projection_state==summary.recording.projection_state&&
    detail.recording.five_operator_rows_observed==summary.recording.five_operator_rows_observed&&
    detail.recording.processed_decision_prefix_complete==summary.recording.processed_decision_prefix_complete&&
    detail.recording.processed_operator_count==summary.recording.processed_operator_count&&
    detail.recording.workflow_failure==summary.recording.workflow_failure&&detail.recording.workflow_terminal_outcome==summary.recording.workflow_terminal_outcome&&
    detail.recording.finalization_observed==summary.recording.finalization_observed&&
    detail.recording.source_coverage==summary.recording.source_coverage&&
    detail.financial.observation_state==summary.financial.observation_state&&
    detail.financial.recorded_financial_effect==summary.financial.recorded_financial_effect&&
    detail.financial.handoff_disposition==summary.financial.handoff_disposition&&
    detail.financial.actual_receipt_count==summary.financial.actual_receipt_count
}
pub fn end_state(e:&Evaluation)->String {
    if !e.recording.finalization_observed {return "Pending: recording is incomplete".into();}
    if let Some(failure)=&e.recording.workflow_failure{return format!("Strategy Error: {} {}: {}",failure.operator.label(),failure.boundary,failure.explanation);}
    if e.risk_approved {return if e.financial.recorded_financial_effect.as_deref()==Some("OrderSubmitted")&&e.financial.actual_receipt_count>0{"Order Submitted".into()}else if e.financial.handoff_disposition.as_deref()==Some("Rejected"){"No Trade: Risk Management: submission was refused".into()}else{"Pending: Risk Management: waiting for actual submission acceptance".into()};}
    for row in &e.operators {
        let label=match row.execution_status {Some(Execution::Failed|Execution::TimedOut|Execution::Interrupted|Execution::NotExecuted)=>"Strategy Error",_=>match row.business_decision {Some(Decision::NotEligible|Decision::NotApplicable)=>"No Trade",Some(Decision::InputUnavailable|Decision::ConfigurationUnavailable|Decision::NoDecision)=>"Strategy Error",_=>continue}};
        return format!("{label}: {}: {}",row.operator.label(),row.explanation.as_deref().unwrap_or("No explanation observed"));
    }
    "Strategy Error: no terminal decision is present".into()
}
/// Authoritative persisted explanation; status, reason code and operator remain separate metadata.
pub fn operator_tooltip(row:&OperatorRow)->&str {row.explanation.as_deref().unwrap_or("No result observed")}

/// Headless-testable egui component; selection returns the exact opaque ID, never a fabricated legacy action/Guid.
pub fn render(ui:&mut egui::Ui,e:&Evaluation,zone:Tz)->Option<String> {
    let mut selected=None;
    ui.push_id(&e.evaluation_id,|ui| {
    ui.horizontal(|ui| {
        if ui.selectable_label(false,format!("{:?}",e.strategy)).clicked(){selected=Some(e.evaluation_id.clone());}
        ui.label(original_datetime(e,zone).unwrap_or_else(||"—".into())).on_hover_text(format!("Original signal: {:?}; clock: {:?}; {}",e.original_signal_time.exact_nanoseconds,e.original_signal_time.clock_domain,e.original_signal_time.status));
        ui.label(e.signal_mode.as_deref().unwrap_or("—"));ui.label(e.signal_trend.as_deref().unwrap_or("—"));
        let price=e.original_price_number_json.as_deref().and_then(|s|serde_json::from_str::<serde_json::Value>(s).ok()).and_then(|v|v.get("exactText").and_then(|x|x.as_str()).map(str::to_owned));
        ui.label(price.as_deref().unwrap_or("—"));
        for row in &e.operators {
            if matches!(row.projection_state.as_str(),"NotRun"|"NotObserved")||row.business_decision==Some(Decision::BlockedByUpstream){break;}
            let color=if matches!(row.execution_status,Some(Execution::Failed|Execution::TimedOut|Execution::Interrupted|Execution::NotExecuted))||matches!(row.business_decision,Some(Decision::InputUnavailable|Decision::ConfigurationUnavailable|Decision::NoDecision)){egui::Color32::RED}else{match row.business_decision {Some(Decision::RiskApproved) if e.recording.workflow_failure.is_none()&&!end_state(e).starts_with("Order Submitted")=>egui::Color32::YELLOW,Some(Decision::Eligible|Decision::Selected|Decision::Composed|Decision::RiskApproved)=>egui::Color32::GREEN,Some(Decision::NotEligible|Decision::NotApplicable)=>egui::Color32::from_rgb(90,155,255),_=>egui::Color32::GRAY}};
            ui.colored_label(color,row.operator.label()).on_hover_text(operator_tooltip(row));
            if row.execution_status!=Some(Execution::Evaluated)||!matches!(row.business_decision,Some(Decision::Eligible|Decision::Selected|Decision::Composed|Decision::RiskApproved)){break;}
        }
    });let terminal=end_state(e);ui.label(short_text(&terminal,240)).on_hover_text(&terminal);
    ui.small(format!("Recording: {}; source coverage: {}; financial: {}; handoff: {}",e.recording.projection_state,e.recording.source_coverage,e.financial.observation_state,e.financial.handoff_disposition.as_deref().unwrap_or("NotObserved")));
    });selected
}
fn short_text(text:&str,limit:usize)->String {let mut chars=text.chars();let mut value:String=chars.by_ref().take(limit).collect();if chars.next().is_some(){value.push('…');}value}

/// All five actual operator details remain available, including downstream blocked or missing stages.
pub fn render_details(ui:&mut egui::Ui,e:&Evaluation) {
    ui.monospace(&e.evaluation_id);ui.small(format!("Snapshot {} / {}",e.snapshot_id,e.snapshot_hash));
    for row in &e.operators {
        ui.push_id((&e.evaluation_id,row.ordinal),|ui| {
            ui.collapsing(row.operator.label(),|ui| {
                ui.label(format!("{}; {:?}; {:?}",row.projection_state,row.execution_status,row.business_decision));
                ui.label(row.explanation.as_deref().unwrap_or("No operator result was observed."));
                if let Some(reason)=&row.reason_code {ui.monospace(reason);}
                for prior in &row.previous_results {ui.small(format!("{}: {} / {}",prior.operator.label(),prior.decision_id,prior.content_sha256));}
                for check in &row.checks {ui.collapsing(&check.rule_code,|ui| {
                    ui.label(format!("{}: {}",check.state,check.explanation));
                    ui.monospace(format!("Actual: {}",check.actual_canonical_json));ui.monospace(format!("Required: {}",check.required_canonical_json));
                    for missing in &check.missing_fields {ui.label(format!("Missing: {missing}"));}
                });}
            });
        });
    }
    ui.push_id((&e.evaluation_id,"financial"),|ui| {ui.collapsing("Observed financial receipts (independent of strategy decisions)",|ui| {
        if e.financial.actual_receipt_json.is_empty(){ui.label("Not observed");}
        for receipt in &e.financial.actual_receipt_json {ui.monospace(receipt);}
    });});
}


