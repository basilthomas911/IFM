//! Bounded display cache for already committed, run-fenced read projections.
//! Pagination and selection here issue GET requests only; they never submit an
//! actor command or recalculate a strategy decision or financial result.
use serde_json::Value;
use std::collections::HashSet;

pub const SELECT_ACTION_BASE:u32=0xBA000000;
const MAX_ROWS:usize=4096;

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
    let dashboard=serde_json::from_value(value["dashboard"].clone()).map_err(|error|format!("Backtesting dashboard publication: {error}"))?;
    let sidebar=serde_json::from_value(value["sidebar"].clone()).map_err(|error|format!("Backtesting sidebar publication: {error}"))?;
    Ok((snapshot,dashboard,sidebar))
}

fn shell_market_seconds(seconds:f64)->Result<f64,String>{
    if !seconds.is_finite(){return Err("Backtesting chart UTC timestamp is invalid.".into());}
    let utc=chrono::DateTime::from_timestamp_millis((seconds*1000.0) as i64)
        .ok_or("Backtesting chart UTC timestamp is outside the display range.")?;
    Ok(crate::services::market_history::market_seconds(utc))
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
