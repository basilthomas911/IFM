use super::*;
const STAGES:[&str;5]=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
pub(super) fn valid_row(row:&Row)->bool {
 row.row_id.len()<=256&&(1..=5).contains(&row.operators.len())&&row.operators.iter().enumerate().all(|(i,o)|o.operator==STAGES[i])
 &&row.operators.iter().all(|o|o.explanation.len()<=8192)&&row.terminal_explanation.len()<=8192
 &&row.financial_effects.receipts.len()<=64&&serde_json::to_vec(&row.financial_effects.receipts).is_ok_and(|v|v.len()<=256*1024)
}
fn pending(o:&Operator)->bool{o.business_decision.is_empty()&&(matches!(o.execution_status.as_str(),""|"Waiting"|"Pending"|"Running"|"NotStarted"|"NotProjected"|"ProjectionUnavailable")||o.reason_code=="PROJECTION.OPERATOR_UNAVAILABLE")}
pub(super) fn compatible(old:&Row,new:&Row)->bool {
 old.row_id==new.row_id&&old.group_id==new.group_id&&old.strategy==new.strategy
 &&(old.time_utc.is_empty()||old.time_utc==new.time_utc)
 &&(old.original_trigger_id.is_empty()||old.original_trigger_id==new.original_trigger_id)
 &&old.operators.iter().all(|prior|new.operators.iter().any(|next|next.operator==prior.operator&&(prior==next||pending(prior))))
}
impl Cache {
 pub fn select(&mut self,id:&str,strategy:&str,revision:i64){if self.selected.as_ref().is_none_or(|old|old.0!=id||old.1!=strategy){self.detail=None;if let Some(snapshot)=&mut self.shared_snapshot{snapshot.workflow_id=id.into();snapshot.roots.clear();self.shared_sequence+=1;snapshot.generation=self.shared_sequence;}}self.selected=Some((id.into(),strategy.into(),revision));}
 pub fn merge_detail(&mut self,value:serde_json::Value)->Result<(),String>{
  let Some((run,generation))=&self.identity else{return Err("No resident run is selected.".into());};let Some((id,strategy,min_revision))=&self.selected else{return Err("No resident workflow is selected.".into());};
  if value["runId"].as_str()!=Some(run)||value["generation"].as_i64()!=Some(*generation)||value["workflowId"].as_str()!=Some(id)||value["strategy"].as_str()!=Some(strategy)
   ||value["revision"].as_i64().is_none_or(|r|r<*min_revision)||self.page.as_ref().is_none_or(|p|value["sourceEpoch"].as_str()!=Some(&p.source_epoch)) {return Err("Workflow detail does not match the selected run, source, strategy or revision.".into());}
  if self.detail.as_ref().is_some_and(|old|old["revision"].as_i64()>value["revision"].as_i64()){return Ok(());}
  if serde_json::to_vec(&value).map_err(|_|"Invalid workflow detail")?.len()>2*1024*1024{return Err("Workflow detail exceeds its display budget.".into());}if let Some(snapshot)=&mut self.shared_snapshot {
   snapshot.workflow_id=id.clone();snapshot.revision=value["revision"].as_u64().unwrap_or_default();
   snapshot.roots=serde_json::from_value(value.get("roots").ok_or("Normal workflow Details roots are unavailable; no harness tree was substituted.")?.clone()).map_err(|e|format!("Normal workflow Details tree: {e}"))?;
   self.shared_sequence+=1;snapshot.generation=self.shared_sequence;
  }
  self.detail=Some(value);Ok(())
 }
}

pub fn detail_route(id:&str,strategy:&str)->Result<String,String>{if uuid::Uuid::parse_str(id).is_err()||!matches!(strategy,"MorningBull"|"MorningBear"|"AfternoonBullFade"|"AfternoonBearExtension"){return Err("Invalid workflow identity/strategy.".into());}Ok(format!("/api/backtesting/run/workflows/{id}?strategy={strategy}"))}
