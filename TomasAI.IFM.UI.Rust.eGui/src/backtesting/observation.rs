//! Bounded display cache for already committed, run-fenced read projections.
//! Pagination and selection here issue GET requests only; they never submit an
//! actor command or recalculate a strategy decision or financial result.
use serde_json::Value;
use std::collections::HashSet;

pub const SELECT_ACTION_BASE:u32=0xBA000000;
const MAX_ROWS:usize=4096;

/// Preserve console transitions across observer refreshes, just as the Development sidebar does.
pub fn append_status_rows(history:&mut Vec<crate::sidebar::StatusRow>, incoming:Vec<crate::sidebar::StatusRow>) {
    for row in incoming {
        if !history.iter().any(|old| old.id==row.id && old.message==row.message) { history.push(row); }
    }
    crate::console_capacity::trim_to(history,crate::console_capacity::current());
}

#[cfg(test)]
mod console_regression_tests {
    use super::*;
    #[test]
    fn observer_updates_append_changed_messages_and_deduplicate_poll_repeats() {
        let row=|message:&str|crate::sidebar::StatusRow{id:"startup".into(),time:"13:00".into(),message:message.into()};
        let mut history=vec![row("Preparing")];
        append_status_rows(&mut history,vec![row("Running")]);
        append_status_rows(&mut history,vec![row("Running")]);
        assert_eq!(history.iter().map(|r|r.message.as_str()).collect::<Vec<_>>(),vec!["Preparing","Running"]);
    }
}

/// Decode the same complete publication consumed by the actual shell. Keep the
/// failing contract/field visible instead of replacing it with a generic error.
pub fn decode_shell_publication(value:&Value)->Result<(crate::Snapshot,crate::shell::Dashboard,crate::sidebar::SidebarPublication),String>{
    let mut snapshot:crate::Snapshot=serde_json::from_value(value["snapshot"].clone()).map_err(|error|format!("Backtesting strategy publication: {error}"))?;
    // The ordinary shell plots Eastern wall-clock coordinates directly. This
    // observer's contract retains true UTC seconds, so derive display-only
    // coordinates through the same DST-aware owner used by normal market history.
    for signal in &mut snapshot.signals {signal.market_seconds=Some(shell_market_seconds(signal.utc_seconds)?);}
    snapshot.graph_start_market=Some(shell_market_seconds(snapshot.graph_start_utc)?);
    snapshot.graph_end_market=Some(shell_market_seconds(snapshot.graph_end_utc)?);
    let mut dashboard:crate::shell::Dashboard=serde_json::from_value(value["dashboard"].clone()).map_err(|error|format!("Backtesting dashboard publication: {error}"))?;
    if let Some(raw)=value["dashboard"].get("outlookSnapshot").filter(|raw|!raw.is_null()) {
        let outlook:crate::models::trade_contracts::MarketOutlookReadModel=serde_json::from_value(raw.clone())
            .map_err(|error|format!("Backtesting Market Outlook publication: {error}"))?;
        let logical=value["logicalUtc"].as_str().ok_or("Market Outlook logical observation time is missing.")?;
        let now=chrono::DateTime::parse_from_rfc3339(logical).map_err(|_|"Invalid Market Outlook logical observation time.")?.with_timezone(&chrono::Utc);
        let display=crate::services::outlook::project(&outlook,true,now)?;
        dashboard.outlook=display.cells.iter().map(|(key,cell)|(key.clone(),cell.value.clone())).collect();
        dashboard.outlook_cells=display.cells;dashboard.outlook_status=display.status;
    }
    let mut sidebar:crate::sidebar::SidebarPublication=serde_json::from_value(value["sidebar"].clone()).map_err(|error|format!("Backtesting sidebar publication: {error}"))?;
    for row in &mut sidebar.status_rows {
        if let Ok(at)=chrono::DateTime::parse_from_rfc3339(&row.time) {
            row.time=at.with_timezone(&chrono_tz::America::New_York).format("%I:%M:%S%.3f %p").to_string();
        }
    }
    Ok((snapshot,dashboard,sidebar))
}

fn shell_market_seconds(seconds:f64)->Result<f64,String>{
    if !seconds.is_finite(){return Err("Backtesting chart UTC timestamp is invalid.".into());}
    let utc=chrono::DateTime::from_timestamp_millis((seconds*1000.0) as i64)
        .ok_or("Backtesting chart UTC timestamp is outside the display range.")?;
    Ok(crate::services::market_history::market_seconds(utc))
}

/// Chart pages retain UTC coordinates; normal shell charts display Eastern coordinates.
pub fn shell_chart(source:&crate::market_charts::ChartSnapshot)->Result<crate::market_charts::ChartSnapshot,String> {
    let mut chart=source.clone();chart.start=shell_market_seconds(chart.start)?;chart.end=shell_market_seconds(chart.end)?;
    for series in &mut chart.series { for point in &mut series.points { point[0]=shell_market_seconds(point[0])?; } }
    Ok(chart)
}

#[derive(Default)]
pub struct ObservationCache {
    identity:Option<(String,i64)>,rows:Vec<Value>,signals:Vec<Value>,
    pub cursor:Option<Value>,pub detail:Option<Value>,pages:u64,
}
impl ObservationCache {
    pub fn bind(&mut self,id:&str,generation:i64) {
        if self.identity.as_ref()!=Some(&(id.to_owned(),generation)){*self=Self{identity:Some((id.into(),generation)),..Default::default()};}
    }
    pub fn select(&mut self,id:&str){if self.detail.as_ref().and_then(|value|value["workflowId"].as_str())!=Some(id){self.detail=None;}}
    pub fn details(&mut self,id:&str,minimum_revision:i64,value:Value)->Result<(),String> {
        let Some((run,generation))=&self.identity else{return Err("Run observation identity is unavailable.".into())};
        if value["runId"].as_str()!=Some(run)||value["generation"].as_i64()!=Some(*generation)||value["workflowId"].as_str()!=Some(id)
            ||value["revision"].as_i64().is_none_or(|revision|revision<minimum_revision){return Err("Workflow detail belongs to a different run or is behind its selected grid revision.".into());}
        if self.detail.as_ref().is_some_and(|prior|prior["workflowId"].as_str()==Some(id)&&prior["revision"].as_i64()>value["revision"].as_i64()) {return Ok(());}
        self.detail=Some(value);Ok(())
    }
    pub fn merge(&mut self,mut value:Value,append:bool)->Result<Value,String> {
        let Some((run,generation))=&self.identity else{return Err("Run observation identity is unavailable.".into())};
        if value["runId"].as_str()!=Some(run)||value["generation"].as_i64()!=Some(*generation){return Err("Run observation was fenced after worker replacement.".into());}
        let incoming=value["snapshot"]["rows"].as_array().ok_or("Missing Strategy Updates rows.")?;
        if incoming.len()>128{return Err("Strategy Updates page exceeded its bounded row count.".into());}
        let mut next=if append{self.rows.clone()}else{Vec::new()};
        let mut seen:HashSet<String>=next.iter().filter_map(|row|row["id"].as_str().map(str::to_owned)).collect();
        for row in incoming {
            let id=row["id"].as_str().ok_or("Missing workflow UUID.")?;
            if uuid::Uuid::parse_str(id).is_err(){return Err("Invalid native workflow UUID.".into());}
            let old=self.rows.iter().find(|old|old["id"].as_str()==Some(id));
            let selected=old.filter(|old|old["revision"].as_i64()>row["revision"].as_i64()).unwrap_or(row).clone();
            if seen.insert(id.into()){next.push(selected);}else if let Some(existing)=next.iter_mut().find(|old|old["id"].as_str()==Some(id)){
                if selected["revision"].as_i64()>=existing["revision"].as_i64(){*existing=selected;}
            }
        }
        if !append {for old in &self.rows {if let Some(id)=old["id"].as_str(){if seen.insert(id.into()){next.push(old.clone());}}}}
        next.truncate(MAX_ROWS);self.rows=next;
        if self.pages==0||append {self.cursor=value["strategyPage"]["nextCursor"].is_object().then(||value["strategyPage"]["nextCursor"].clone());self.pages+=1;}
        for (index,row) in self.rows.iter_mut().enumerate(){row["action"]=Value::from(SELECT_ACTION_BASE+index as u32);}
        if let Some(signals)=value["snapshot"]["signals"].as_array(){
            for signal in signals {let identity=signal["identity"].as_str().ok_or("Missing original signal identity.")?;
                if signal["utcSeconds"].as_f64().is_none_or(|at|!at.is_finite())||signal["price"].as_f64().is_none_or(|price|!price.is_finite()||price<=0.0){return Err("Original signal time or price is unavailable.".into());}
                if !self.signals.iter().any(|old|old["identity"].as_str()==Some(identity)){self.signals.push(signal.clone());}}
        }
        self.signals.sort_by(|a,b|a["utcSeconds"].as_f64().unwrap().total_cmp(&b["utcSeconds"].as_f64().unwrap()));
        if self.signals.len()>8192 {self.signals.drain(..self.signals.len()-8192);}
        value["snapshot"]["rows"]=Value::Array(self.rows.clone());
        value["snapshot"]["signals"]=Value::Array(self.signals.clone());
        value["snapshot"]["pageNumber"]=Value::from(self.pages);
        value["snapshot"]["hasMore"]=Value::from(self.cursor.is_some()&&self.rows.len()<MAX_ROWS);
        if let Some(detail)=&self.detail {value["snapshot"]["roots"]=detail["roots"].clone();value["snapshot"]["workflowId"]=detail["workflowId"].clone();value["snapshot"]["revision"]=detail["revision"].clone();}
        if self.rows.len()==MAX_ROWS {value["snapshot"]["status"]=Value::from("Display row limit reached; start a narrower interval to inspect additional history.");}
        Ok(value)
    }
}
pub fn cursor_route(cursor:&Value)->Result<String,String> {
    let at=cursor["beforeAtUtc"].as_str().ok_or("Missing strategy cursor time.")?;
    let parsed=chrono::DateTime::parse_from_rfc3339(at).map_err(|_|"Invalid strategy cursor time.")?;
    if parsed.offset().local_minus_utc()!=0||!at.ends_with('Z'){return Err("Strategy cursor must retain its original UTC timestamp.".into());}
    let sequence=cursor["beforeSequence"].as_i64().filter(|value|*value>=0).ok_or("Invalid strategy cursor sequence.")?;
    let id=cursor["beforeWorkflowId"].as_str().ok_or("Missing native workflow cursor UUID.")?;
    let uuid=uuid::Uuid::parse_str(id).map_err(|_|"Invalid native workflow cursor UUID.")?;
    if uuid.hyphenated().to_string()!=id.to_ascii_lowercase(){return Err("Strategy cursor requires a canonical native UUID.".into());}
    Ok(format!("/api/backtesting/run/publications?beforeAt={}&beforeSequence={sequence}&beforeWorkflowId={id}",at.replace(':',"%3A")))
}

#[cfg(test)]
mod parity_regression_tests {
    use super::*;
    #[test]
    fn charts_convert_utc_to_eastern_with_dst_and_preserve_prices() {
        for (at,hours) in [("2026-11-04T14:30:00Z",5.0),("2026-07-01T13:30:00Z",4.0)] {
            let utc=chrono::DateTime::parse_from_rfc3339(at).unwrap().timestamp() as f64;
            let source=crate::market_charts::ChartSnapshot{start:utc,end:utc+60.0,series:vec![crate::market_charts::ChartSeries{name:"VX".into(),points:vec![[utc,18.25]],..Default::default()}],..Default::default()};
            let chart=shell_chart(&source).unwrap();assert_eq!(chart.series[0].points[0],[utc-hours*3600.0,18.25]);
            assert_eq!(source.start,utc);assert_eq!(chart.end-chart.start,60.0);
        }
    }
    #[test]
    fn no_trade_end_state_keeps_full_stage_explanation_without_duplicate_prefix() {
        let row=crate::strategy_workspace::WorkflowRow{end_state:"No Trade".into(),actors:vec![crate::strategy_workspace::WorkflowActor{name:"RD".into(),value:"Regime Discovery: The published parameter generation is not ready.".into(),state:"No Trade".into()}],..Default::default()};
        assert_eq!(crate::strategy_workspace::end_state_text(&row),"No Trade: Regime Discovery: The published parameter generation is not ready.");
    }
    #[test]
    fn outlook_http_contract_uses_normal_development_formatter() {
        let model:crate::models::trade_contracts::MarketOutlookReadModel=serde_json::from_value(serde_json::json!({"contractId":"ES20261218","valueDate":"2026-11-04","updatedAtUtc":"2026-11-04T14:30:00Z","marketDataAsOfUtc":"2026-11-04T14:30:00Z","vixFuturesPrice":"18.25","futuresEodData":{"closePrice":"6001.25","openPrice":"6000"}})).unwrap();
        let output=crate::services::outlook::project(&model,true,"2026-11-04T14:30:00Z".parse().unwrap()).unwrap();
        assert_eq!(output.cells["closePrice"].value,"6001.25");
    }
}
