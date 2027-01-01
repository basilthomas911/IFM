//! Resident-profile display only. No strategy arithmetic, preparation or worker discovery.
use eframe::egui;
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap,HashMap};
const MAX_CONSOLE_IDENTITIES:usize=32768;
#[path="resident_detail.rs"] mod detail;
pub use detail::detail_route;
#[path="resident_financial.rs"] mod financial;
pub use financial::{draw_financial_catalog,validate_financial_catalog};
#[derive(Clone, Debug, Default, Deserialize, PartialEq)]
#[serde(default, rename_all="camelCase")]
pub struct Operator {pub operator:String,pub execution_status:String,#[serde(deserialize_with="nullable_text")]pub business_decision:String,pub reason_code:String,pub explanation:String}
#[derive(Clone, Debug, Default, Deserialize, PartialEq)]
#[serde(default, rename_all="camelCase")]
pub struct Row {pub row_sequence:i64,pub row_id:String,pub group_id:String,pub strategy:String,#[serde(deserialize_with="nullable_text")]pub time_utc:String,pub operators:Vec<Operator>,pub original_trigger_id:String,pub terminal_state:String,pub terminal_explanation:String,pub financial_effects:FinancialEffects}
#[derive(Clone,Debug,Default,Deserialize,PartialEq)]
#[serde(default,rename_all="camelCase")]
pub struct FinancialEffects {pub status:String,pub explanation:String,pub evidence_scope:String,pub receipts:Vec<serde_json::Value>}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all="camelCase")]
pub struct StatusLine {pub id:String,#[serde(alias="createdAtUtc")]pub time:String,pub phase:String,pub message:String}
#[derive(Clone,Debug,Default,Deserialize)]
#[serde(default,rename_all="camelCase")]
pub struct FinancialEvent {pub row_id:String,pub strategy:String,pub event_kind:String,pub event_label:String,pub time_utc:String,pub exit_observed_ns:i64,pub exit_source_ordinal:i64,pub exit_ordinal_coordinate:String,pub workflow_decision_id:String,pub receipt:serde_json::Value}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all="camelCase")]
pub struct Page {pub snapshot:Option<serde_json::Value>,pub schema:String,pub run_id:String,pub generation:i64,pub revision:i64,pub source_epoch:String,pub execution_outcome:String,pub save_state:String,pub save_error:Option<String>,pub export_state:String,pub export_error:Option<String>,pub export_artifact:Option<serde_json::Value>,pub financial_status:Option<serde_json::Value>,pub summary:serde_json::Value,pub measurements:serde_json::Value,pub audit_status:Option<serde_json::Value>,pub financial_view:Option<serde_json::Value>,pub financial_view_error:Option<String>,pub rows:Vec<Row>,pub financial_events:Vec<FinancialEvent>,pub status_rows:Vec<StatusLine>,pub next_after_row:Option<i64>,pub display_truncated:bool,pub projection_state:String,pub is_partial:bool,pub has_more:bool,pub complete:bool}
pub fn supports_file_export(page:Option<&Page>)->bool{page.and_then(|p|p.audit_status.as_ref()).and_then(|a|a.get("auditEncodingVersion")).and_then(serde_json::Value::as_str)!=Some("EsDaily.BinaryAudit.MessagePack.v1")}
fn nullable_text<'de,D:serde::Deserializer<'de>>(value:D)->Result<String,D::Error>{Option::<String>::deserialize(value).map(Option::unwrap_or_default)}
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all="camelCase")]
pub struct SaveInput {pub run_id:String,pub generation:i64,pub expected_revision:i64,pub operation_id:String}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]pub enum SaveAction {Save,Retry,Discard,Export,RetryExport}
impl SaveAction {pub fn suffix(self)->&'static str{match self{Self::Save=>"save",Self::Retry=>"retry-save",Self::Discard=>"discard",Self::Export=>"export",Self::RetryExport=>"retry-export"}}}
#[derive(Default)]pub struct Cache {pub shared_snapshot:Option<crate::Snapshot>,shared_source:Option<serde_json::Value>,shared_sequence:u64,identity:Option<(String,i64)>,pub page:Option<Page>,pub rows:BTreeMap<i64,Row>,pub financial_events:BTreeMap<String,FinancialEvent>,pub console:Vec<crate::sidebar::StatusRow>,console_versions:HashMap<(String,String),u64>,console_sequence:u64,console_delivered:u64,pub cursor:i64,pub selected:Option<(String,String,i64)>,pub detail:Option<serde_json::Value>}
impl Cache {
 pub fn bind(&mut self,id:&str,generation:i64){if self.identity.as_ref()!=Some(&(id.to_owned(),generation)){*self=Self{identity:Some((id.into(),generation)),..Default::default()};}}
 /// Deliver each source message once; viewport eviction must never make it new again.
 pub fn take_new_console_rows(&mut self)->Vec<crate::sidebar::StatusRow>{
  if self.console_delivered==self.console_sequence{return Vec::new();}
  let mut fresh=Vec::new();
  if let Some((run,generation))=&self.identity {for row in &self.console {
   if self.console_versions.get(&(row.id.clone(),row.message.clone())).is_some_and(|sequence|*sequence>self.console_delivered){
    let mut row=row.clone();row.id=format!("resident:{run}:{generation}:{}",row.id);fresh.push(row);
   }
  }}
  self.console_delivered=self.console_sequence;fresh
 }
 pub fn merge(&mut self,page:Page)->Result<(),String>{
  if page.schema!="Backtesting.ResidentDisplay.v1"||self.identity.as_ref()!=Some(&(page.run_id.clone(),page.generation)){return Err("Resident display belongs to another run/generation.".into());}
  if page.rows.len()>4096||page.status_rows.len()>crate::console_capacity::current().max(512)||page.rows.iter().any(|r|!detail::valid_row(r)){return Err("Resident display exceeds its bounded contract.".into());}
  if page.financial_events.len()>64||page.financial_events.iter().any(|e|uuid::Uuid::parse_str(&e.row_id).is_err()||e.event_kind!="StrategyExit"||!matches!(e.strategy.as_str(),"MorningBull"|"MorningBear"|"AfternoonBullFade"|"AfternoonBearExtension")||e.event_label!=format!("{}-Close",e.strategy)||e.exit_observed_ns<=0||e.exit_source_ordinal<=0||e.exit_ordinal_coordinate.is_empty()||uuid::Uuid::parse_str(&e.workflow_decision_id).is_err()||e.receipt["effect"].as_str()!=Some("ClosingOrderFilled")||e.receipt["operationId"].as_str()!=Some(&e.row_id)){return Err("Financial exit row lacks its actual closing operation/source evidence.".into());}
  let new_statuses=page.status_rows.iter().map(|s|(s.id.clone(),if s.phase.is_empty(){s.message.clone()}else{format!("{}: {}",s.phase,s.message)})).filter(|key|!self.console_versions.contains_key(key)).collect::<std::collections::HashSet<_>>();
  if self.console_versions.len()+new_statuses.len()>MAX_CONSOLE_IDENTITIES{return Err("Resident console identity limit reached; backend result remains retained.".into());}
  if let Some(old)=&self.page{if page.revision<old.revision{return Err("Stale resident display revision.".into());}if old.source_epoch!=page.source_epoch{return Err("Resident display source epoch changed.".into());}}
  if page.save_state=="Discarded"{self.rows.clear();self.financial_events.clear();self.cursor=0;self.selected=None;self.detail=None;self.shared_snapshot=None;self.shared_source=None;}
  let added=page.rows.iter().map(|r|r.row_sequence).collect::<std::collections::BTreeSet<_>>().iter().filter(|sequence|!self.rows.contains_key(sequence)).count();
  if self.rows.len()+added>4096{return Err("Resident display row limit reached; backend result remains retained.".into());}
  for row in &page.rows {if let Some(old)=self.rows.get(&row.row_sequence){if !detail::compatible(old,row){return Err("Immutable resident workflow row changed.".into());}}else if self.rows.len()>=4096{return Err("Resident display row limit reached; backend result remains retained.".into());}}
  for row in &page.rows{self.cursor=self.cursor.max(row.row_sequence);self.rows.insert(row.row_sequence,row.clone());}
  for event in &page.financial_events {self.financial_events.insert(event.row_id.clone(),event.clone());}
  for s in &page.status_rows {
   let message=if s.phase.is_empty(){s.message.clone()}else{format!("{}: {}",s.phase,s.message)};
   let key=(s.id.clone(),message.clone());
   if !self.console_versions.contains_key(&key){self.console_sequence+=1;self.console_versions.insert(key,self.console_sequence);self.console.push(crate::sidebar::StatusRow{id:s.id.clone(),time:display_time(&s.time),message});}
  }
  crate::console_capacity::trim_to(&mut self.console,crate::console_capacity::current().max(256));
  if page.save_state!="Discarded" {if let Some(source)=&page.snapshot {self.merge_shared(source,&page)?;}}
  self.page=Some(page);Ok(())
 }
 pub fn draw_evaluation(&mut self,ui:&mut egui::Ui){
  let Some(page)=&self.page else{ui.label("Waiting for this run's in-memory workflow observations.");return;};
  ui.horizontal_wrapped(|ui|{ui.strong(format!("Execution: {}",page.execution_outcome));ui.label(format!("Results: {}",page.save_state));ui.small("Stage approval and financial receipts are separate observations.");});
  if !page.projection_state.is_empty(){ui.label(format!("Projection: {}{}",page.projection_state,if page.is_partial{" • partial"}else{""}));}
  if let Some(error)=&page.save_error{ui.colored_label(egui::Color32::LIGHT_RED,error);}
  ui.label(if supports_file_export(Some(page)){format!("Optional file export: {}",if page.export_state.is_empty(){"Not requested"}else{&page.export_state})}else{"Optional file export is not supported for binary audit results. Database Save and saved-result viewing remain available.".into()});if let Some(error)=&page.export_error{ui.colored_label(egui::Color32::YELLOW,error);}
  ui.horizontal_wrapped(|ui|{for (label,key) in [("Startup","managedColdStartupMilliseconds"),("Data load","selectedDataLoadMilliseconds"),("First decision","runToFirstDecisionMilliseconds"),("Replay","replayMilliseconds"),("Join","joinedRunMilliseconds"),("Save","saveMilliseconds")]{if let Some(ms)=page.measurements.get(key).and_then(serde_json::Value::as_f64){ui.small(format!("{label}: {ms:.1} ms"));}}});
  if let Some(audit)=&page.audit_status {ui.label(format!("Audit: {} — {} events, {} finalized snapshots. Financial completion is independent.",audit.get("phase").and_then(serde_json::Value::as_str).unwrap_or("Unknown"),audit.get("committedEvents").and_then(serde_json::Value::as_i64).unwrap_or(0),audit.get("finalizedSnapshots").and_then(serde_json::Value::as_i64).unwrap_or(0)));}
  if let Some(error)=&page.financial_view_error{ui.colored_label(egui::Color32::YELLOW,error);}
  if let Some(financial)=&page.financial_view {
   ui.horizontal_wrapped(|ui|{ui.strong("Current-run financial owner");ui.label(format!("{} • cash {} {} • position {} ({}) • financial revision {}",financial["accountAlias"].as_str().unwrap_or("Unavailable"),financial["cashBalance"],financial["currency"].as_str().unwrap_or(""),financial["positionState"].as_str().unwrap_or("Unavailable"),financial["signedQuantity"],financial["financialRevision"]));});
   ui.small("Current financial facts update independently; captured wave inputs and strategy decisions remain unchanged.");
   if financial.get("transactionFeesUsd").is_some(){ui.horizontal_wrapped(|ui|{ui.label(format!("Gross realized PnL: {} • transaction fees: {} • modeled execution costs: {} • net realized PnL: {} {}",financial["grossRealizedPnlUsd"],financial["transactionFeesUsd"],financial["modeledExecutionCostUsd"],financial["netRealizedPnlUsd"],financial["currency"].as_str().unwrap_or("")));});}
  }
  ui.small("ITI signals, Strategy Updates and workflow details use the shared main-window controls.");
  if page.display_truncated{ui.colored_label(egui::Color32::YELLOW,"Display is bounded; the complete retained result is available through Save.");}
  // The shared eGui sidebar owns the status console for this run.
 }
}
impl Cache {
 fn merge_shared(&mut self,source:&serde_json::Value,page:&Page)->Result<(),String>{
  let mut value=serde_json::to_value(crate::Snapshot::default()).map_err(|e|e.to_string())?;
  let fields=source.as_object().ok_or("Resident shared strategy snapshot is invalid.")?;
  for (key,item) in fields {value[key]=item.clone();}
  let mut incoming:crate::Snapshot=serde_json::from_value(value).map_err(|e|format!("Resident shared strategy snapshot: {e}"))?;
  if incoming.epoch!=page.source_epoch {return Err("Resident shared snapshot source epoch mismatch.".into());}
  if incoming.rows.len()>4096||incoming.signals.len()>8192 {return Err("Resident shared snapshot exceeds display bounds.".into());}
  let mut rows=self.shared_snapshot.as_ref().map(|s|s.rows.clone()).unwrap_or_default();
  for row in incoming.rows {if row.id.is_empty(){return Err("Resident workflow identity is missing.".into());}if let Some(old)=rows.iter_mut().find(|r|r.id==row.id){*old=row;}else{rows.push(row);}}
  if rows.len()>4096{return Err("Resident shared workflow cache is full.".into());}
  for (index,row) in rows.iter_mut().enumerate(){row.action=super::observation::SELECT_ACTION_BASE+index as u32;}
  let mut signals=self.shared_snapshot.as_ref().map(|s|s.signals.clone()).unwrap_or_default();
  for signal in incoming.signals {if signal.identity.is_empty()||!signal.utc_seconds.is_finite()||!signal.price.is_finite()||signal.price<=0.0{return Err("Resident original ITI signal is invalid.".into());}if let Some(old)=signals.iter_mut().find(|s|s.identity==signal.identity){if old.utc_seconds!=signal.utc_seconds||old.price!=signal.price||old.direction!=signal.direction{return Err("Original resident ITI signal changed.".into());}*old=signal;}else{signals.push(signal);}}
  if signals.len()>8192{return Err("Resident shared signal cache is full.".into());}
  signals.sort_by(|a,b|a.utc_seconds.total_cmp(&b.utc_seconds));
  // Incremental polls may carry no new signals and a placeholder 0..1 window.
  // Bound the retained graph by its original observations, not that empty page.
  if let (Some(first),Some(last))=(signals.first(),signals.last()) {
   incoming.graph_start_utc=first.utc_seconds;
   incoming.graph_end_utc=last.utc_seconds+0.001;
  }
  incoming.rows=rows;incoming.signals=signals;incoming.has_more=false;
  incoming.total_rows=incoming.rows.len();incoming.page_number=1;incoming.page_count=1;
  if let Some(old)=&self.shared_snapshot {incoming.workflow_id=old.workflow_id.clone();incoming.roots=old.roots.clone();}
  for signal in &mut incoming.signals {signal.market_seconds=Some(super::observation::shell_market_seconds(signal.utc_seconds)?);}
  incoming.graph_start_market=Some(super::observation::shell_market_seconds(incoming.graph_start_utc)?);
  incoming.graph_end_market=Some(super::observation::shell_market_seconds(incoming.graph_end_utc)?);
  incoming.generation=0;
  let canonical=serde_json::to_value(&incoming).map_err(|e|e.to_string())?;
  if self.shared_source.as_ref()!=Some(&canonical){self.shared_sequence+=1;self.shared_source=Some(canonical);}
  incoming.generation=self.shared_sequence;self.shared_snapshot=Some(incoming);Ok(())
 }
 /// Resolve the ordinary grid's action to the current resident identity only.
 pub fn shared_selection(&mut self,action:u32)->Option<(String,String,i64)>{
  let index=action.checked_sub(super::observation::SELECT_ACTION_BASE)? as usize;
  let shared=self.shared_snapshot.as_ref()?.rows.get(index)?;
  let (row_id,strategy)=if let Some(row)=self.rows.values().find(|row|row.row_id==shared.id){(&row.row_id,&row.strategy)}else{let event=self.financial_events.get(&shared.id)?;(&event.row_id,&event.strategy)};
  let selected=(row_id.clone(),strategy.clone(),self.page.as_ref()?.revision);
  self.select(&selected.0,&selected.1,selected.2);Some(selected)
 }
}
pub fn display_time(value:&str)->String{if value.trim().is_empty()||value.eq_ignore_ascii_case("Unassigned"){return String::new();}chrono::DateTime::parse_from_rfc3339(value).map(|at|at.with_timezone(&chrono_tz::America::New_York).format("%Y-%m-%d %I:%M:%S%.3f %p").to_string()).unwrap_or_else(|_|value.into())}
// Re-read bounded display pages when financial receipts advance, even without new waves.
// This never evaluates a strategy; it refreshes mutable presentation around immutable rows.
pub fn next_poll_cursor(page:&Page,requested_after:i64,seen:&mut Option<u64>,retained:i64)->i64 {
 let sequence=page.financial_view.as_ref().and_then(|v|v["publicationSequence"].as_u64());
 let changed=sequence.is_some()&&sequence!=*seen;*seen=sequence;
 if changed&&requested_after>0{0}else{page.next_after_row.unwrap_or(retained)}
}
pub fn route(id:&str,after:i64)->Result<String,String>{if uuid::Uuid::parse_str(id).is_err()||after<0{return Err("Invalid resident display identity/cursor.".into());}Ok(format!("/api/backtesting/runs/{id}/display?afterRow={after}&limit=64"))}

#[cfg(test)]mod tests {
 use super::*;use crate::backtesting::{Workspace,ControlStatus,RunReceipt,Publication};
 #[test]fn console_delivery_stays_stable_across_eviction_polls_frames_resize_and_new_run(){
  let id=uuid::Uuid::new_v4().to_string();let mut cache=Cache::default();cache.bind(&id,1);
  let mut original=page(&id,1,"Source status");
  original.status_rows=(1..=512).map(|n|StatusLine{id:format!("event-{n}"),time:"2026-11-04T14:30:03Z".into(),phase:String::new(),message:format!("No Trade: actual source {n}")}).collect();
  cache.merge(original.clone()).unwrap();let mut history=Vec::new();
  super::super::observation::append_status_rows_bounded(&mut history,cache.take_new_console_rows(),40);
  assert_eq!(history.len(),40);assert_eq!(history.last().unwrap().message,"No Trade: actual source 512");
  let signature=|rows:&Vec<crate::sidebar::StatusRow>|rows.iter().map(|r|(r.id.clone(),r.time.clone(),r.message.clone())).collect::<Vec<_>>();
  let expected=signature(&history);
  for _ in 0..10 {cache.merge(original.clone()).unwrap();for _ in 0..10 {
   let fresh=cache.take_new_console_rows();assert!(fresh.is_empty());
   super::super::observation::append_status_rows_bounded(&mut history,fresh,40);assert_eq!(signature(&history),expected);
  }}
  crate::console_capacity::trim_to(&mut history,20);let resized=signature(&history);
  cache.merge(original.clone()).unwrap();assert!(cache.take_new_console_rows().is_empty());assert_eq!(signature(&history),resized);
  let mut next=original.clone();next.revision=2;next.status_rows=vec![StatusLine{id:"event-513".into(),time:"2026-11-04T14:30:04Z".into(),phase:String::new(),message:"Order Submitted: actual receipt".into()}];
  cache.merge(next.clone()).unwrap();let fresh=cache.take_new_console_rows();assert_eq!(fresh.len(),1);assert_eq!(fresh[0].time,"2026-11-04 09:30:04.000 AM");
  super::super::observation::append_status_rows_bounded(&mut history,fresh,40);let after=signature(&history);
  cache.merge(next).unwrap();assert!(cache.take_new_console_rows().is_empty());assert_eq!(signature(&history),after);
  cache.bind(&id,2);let mut new_run=page(&id,1,"Source status");new_run.generation=2;
  cache.merge(new_run).unwrap();let fresh=cache.take_new_console_rows();assert_eq!(fresh.len(),1);assert!(fresh[0].id.starts_with(&format!("resident:{id}:2:")));
  super::super::observation::append_status_rows_bounded(&mut history,fresh,40);assert_eq!(history.len(),22);assert_eq!(history[20].message,"Order Submitted: actual receipt");
  let second_id=uuid::Uuid::new_v4().to_string();cache.bind(&second_id,1);cache.merge(page(&second_id,1,"Source status")).unwrap();
  let fresh=cache.take_new_console_rows();assert_eq!(fresh.len(),1);assert!(fresh[0].id.starts_with(&format!("resident:{second_id}:1:")));
  super::super::observation::append_status_rows_bounded(&mut history,fresh,40);assert_eq!(history.len(),23);assert_eq!(history[20].message,"Order Submitted: actual receipt");
 }
 #[test]fn resident_shared_controls_accumulate_original_signals_and_rows_without_poll_cache_churn(){
  let id=uuid::Uuid::new_v4().to_string();let mut cache=Cache::default();cache.bind(&id,1);
  let shared_page=|sequence:i64|{let mut p=page(&id,sequence,"Source status");let at=1793802600.0+sequence as f64;
   p.snapshot=Some(serde_json::json!({"epoch":"source-one","rows":[{"id":format!("row-{sequence}"),"action":0,"triggerIdentity":format!("trigger-{sequence}"),"occurredOn":"09:30 AM","signal":"MorningBull","trend":"","futuresPrice":"6000.25","outcome":"NoTrade","endState":"NoTrade","actors":[{"name":"RD","value":"Actual explanation","state":"Evaluated"}]}],"signals":[{"identity":format!("trigger-{sequence}"),"utcSeconds":at,"price":6000.25,"direction":"Up","tooltip":"Original trigger"}],"graphStartUtc":at-60.0,"graphEndUtc":at+60.0}));p};
  cache.merge(shared_page(1)).unwrap();let first=cache.shared_snapshot.as_ref().unwrap().generation;
  cache.merge(shared_page(1)).unwrap();assert_eq!(cache.shared_snapshot.as_ref().unwrap().generation,first);
  cache.merge(shared_page(2)).unwrap();let snapshot=cache.shared_snapshot.as_ref().unwrap();assert_eq!(snapshot.rows.len(),2);assert_eq!(snapshot.signals.len(),2);assert!(snapshot.generation>first);assert_eq!(snapshot.signals[0].price,6000.25);assert!(snapshot.signals[0].market_seconds.unwrap()<snapshot.signals[0].utc_seconds);
  let mut empty=page(&id,2,"Source status");empty.rows.clear();empty.snapshot=Some(serde_json::json!({"epoch":"source-one","rows":[],"signals":[],"graphStartUtc":0.0,"graphEndUtc":1.0}));
  cache.merge(empty).unwrap();let retained=cache.shared_snapshot.as_ref().unwrap();assert_eq!(retained.signals.len(),2);assert_eq!(retained.graph_start_utc,1793802601.0);assert_eq!(retained.graph_end_utc,1793802602.001);assert!(retained.graph_end_market.unwrap()-retained.graph_start_market.unwrap()<2.0);
  assert_eq!(cache.shared_selection(super::super::observation::SELECT_ACTION_BASE),Some(("row-1".into(),"MorningBull".into(),2)));
  assert!(cache.shared_selection(13).is_none());assert!(cache.shared_selection(super::super::observation::SELECT_ACTION_BASE+2).is_none());
  let catalog:crate::Catalog=serde_json::from_str(include_str!("../../catalog/strings.en.json")).unwrap();
  let mut strategy=crate::strategy_workspace::StrategyWorkspace::for_shell();let mut details=crate::DetailsView::default();let ctx=egui::Context::default();
  let output=ctx.run(egui::RawInput{screen_rect:Some(egui::Rect::from_min_size(egui::Pos2::ZERO,egui::vec2(1400.0,1000.0))),..Default::default()},|ctx|{egui::CentralPanel::default().show(ctx,|ui|{strategy.draw_inside(ui,cache.shared_snapshot.as_ref().unwrap(),&catalog,&mut details);});});
  assert!(!output.shapes.is_empty());assert_eq!(strategy.drawn_rows,2);
  let mut source=serde_json::json!({"runId":id,"generation":1,"sourceEpoch":"source-one","workflowId":"row-1","strategy":"MorningBull","revision":2,"terminalState":"NoTrade","terminalExplanation":"Actual source reason","operators":[{"executionStatus":"Evaluated","businessDecision":"NoTrade"}]});
  source["roots"]=serde_json::json!([{ "id":"row-1/workflow","label":"Workflow","properties":[{"name":"Outcome","value":"Actual source reason"}],"children":[]},{"id":"row-1/signal","label":"ITI Signal","properties":[{"name":"Five-minute ATR14","value":"6.843272"}],"children":[]},{"id":"row-1/pipeline","label":"Workflow Pipeline","properties":[],"children":[]}]);
  cache.merge_detail(source.clone()).unwrap();let detail=cache.shared_snapshot.as_ref().unwrap();assert_eq!(detail.workflow_id,"row-1");assert!(detail.roots[0].properties.iter().any(|p|p.name=="Outcome"&&p.value=="Actual source reason"));
  assert_eq!(detail.roots[1].properties[0].value,"6.843272");
  let mut missing=source.clone();missing.as_object_mut().unwrap().remove("roots");assert!(cache.merge_detail(missing).is_err());assert_eq!(cache.shared_snapshot.as_ref().unwrap().roots[0].label,"Workflow");
  let mut foreign=source;foreign["generation"]=serde_json::json!(2);assert!(cache.merge_detail(foreign).is_err());
  cache.bind(&id,2);assert!(cache.shared_snapshot.is_none());assert!(cache.selected.is_none());
 }
 #[test]fn shared_snapshot_rejects_foreign_source_and_discard_clears_graph(){
  let id=uuid::Uuid::new_v4().to_string();let mut cache=Cache::default();cache.bind(&id,1);let mut p=page(&id,1,"Source status");p.snapshot=Some(serde_json::json!({"epoch":"foreign"}));assert!(cache.merge(p.clone()).is_err());p.snapshot=Some(serde_json::json!({"epoch":"source-one"}));cache.merge(p.clone()).unwrap();assert!(cache.shared_snapshot.is_some());p.save_state="Discarded".into();p.rows.clear();cache.merge(p).unwrap();assert!(cache.shared_snapshot.is_none());
 }
 #[test]fn financial_change_refreshes_old_display_rows_without_replaying_or_losing_page_cursor(){
  let id=uuid::Uuid::new_v4().to_string();let mut p=page(&id,1,"No new wave");p.next_after_row=Some(64);p.financial_view=Some(serde_json::json!({"publicationSequence":1}));let mut seen=None;
  assert_eq!(next_poll_cursor(&p,0,&mut seen,500),64);
  p.financial_view=Some(serde_json::json!({"publicationSequence":2}));assert_eq!(next_poll_cursor(&p,500,&mut seen,500),0);
  assert_eq!(next_poll_cursor(&p,0,&mut seen,500),64);p.next_after_row=None;assert_eq!(next_poll_cursor(&p,64,&mut seen,500),500);
 }
 fn page(id:&str,sequence:i64,message:&str)->Page{
  let operators=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"].iter().map(|o|serde_json::json!({"operator":o,"executionStatus":"Evaluated","businessDecision":if *o=="RiskManagement"{"InputUnavailable"}else{"Eligible"},"reasonCode":"actual.reason","explanation":"Actual policy explanation"})).collect::<Vec<_>>();
  serde_json::from_value(serde_json::json!({"schema":"Backtesting.ResidentDisplay.v1","runId":id,"generation":1,"revision":sequence,"sourceEpoch":"source-one","executionOutcome":"Completed","saveState":"NotRequested","rows":[{"rowSequence":sequence,"rowId":format!("row-{sequence}"),"groupId":format!("group-{sequence}"),"strategy":"MorningBull","timeUtc":"2026-11-04T14:30:03Z","operators":operators}],"statusRows":[{"id":format!("event-{sequence}"),"time":"2026-11-04T14:30:03Z","message":message}]})).unwrap()
 }
 fn workspace(id:&str)->Workspace{let mut w=Workspace::default();w.apply(Publication::Status(1,ControlStatus{mode:"Backtesting".into(),execution_profile:"ResidentInMemory".into(),bootstrap_ready:true,current_run:Some(RunReceipt{run_id:id.into(),generation:1,revision:1,stage:"Completed".into(),is_terminal:true,..Default::default()}),..Default::default()}));w}
 #[test]fn pages_append_rows_and_console_without_poll_duplicates(){let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);c.merge(page(&id,1,"Preparing")).unwrap();c.merge(page(&id,2,"Running")).unwrap();c.merge(page(&id,2,"Running")).unwrap();assert_eq!(c.rows.len(),2);assert_eq!(c.console.len(),2);assert_eq!(c.rows[&1].operators[4].business_decision,"InputUnavailable");}
 #[test]fn actual_terminal_prefixes_are_accepted_without_padding_and_stage_gaps_are_rejected(){
  for count in 1..=5 {let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);let mut p=page(&id,1,"No Trade: Actual terminal reason");p.rows[0].operators.truncate(count);p.rows[0].operators[count-1].business_decision="NotEligible".into();p.rows[0].terminal_state="NoTrade".into();c.merge(p.clone()).unwrap();assert_eq!(c.rows[&1].operators.len(),count);if count>1{p.rows[0].operators.remove(0);assert!(c.merge(p).is_err());}}
 }
 #[test]fn financial_acceptance_changes_pending_outcome_without_rewriting_processed_decisions(){
  let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);let mut pending=page(&id,1,"Pending");pending.rows[0].terminal_state="Pending".into();pending.rows[0].operators[4].business_decision="RiskApproved".into();c.merge(pending.clone()).unwrap();let mut accepted=pending;accepted.revision+=1;accepted.rows[0].terminal_state="OrderSubmitted".into();accepted.rows[0].terminal_explanation="Actual order accepted".into();accepted.rows[0].financial_effects.status="Submitted".into();c.merge(accepted).unwrap();assert_eq!(c.rows[&1].terminal_state,"OrderSubmitted");assert_eq!(c.rows[&1].operators.len(),5);
 }
 #[test]fn early_viewport_bootstrap_does_not_trim_six_phase_messages(){let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);let mut p=page(&id,1,"First");p.status_rows=(1..=6).map(|i|StatusLine{id:format!("phase-{i}"),time:"2026-11-04T14:30:03Z".into(),phase:"Replay".into(),message:format!("Actual phase {i}")}).collect();c.merge(p).unwrap();assert_eq!(c.console.len(),6);}
 #[test]fn wrong_generation_epoch_stale_and_changed_rows_do_not_replace_result(){let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);c.merge(page(&id,2,"Ready")).unwrap();assert!(c.merge(page(&id,1,"Old")).is_err());let mut p=page(&id,3,"Wrong");p.generation=2;assert!(c.merge(p).is_err());let mut p=page(&id,2,"Ready");p.rows[0].operators[0].explanation="Changed".into();assert!(c.merge(p).is_err());let mut p=page(&id,3,"Wrong");p.source_epoch="other".into();assert!(c.merge(p).is_err());assert_eq!(c.rows.len(),1);}
 #[test]fn failed_explicit_save_keeps_execution_and_terminal_polls_do_not_export(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.apply(Publication::Resident(page(&id,1,"Complete")));w.request_result_action(SaveAction::Save).unwrap();let op=w.pending.clone().unwrap();w.apply(Publication::SaveOutcome(op,Ok(serde_json::json!({"run":{"runId":id,"generation":1,"revision":2,"stage":"Completed","isTerminal":true},"executionOutcome":"Completed","saveState":"SaveFailed","saveError":"Disk unavailable"}))));assert_eq!(w.resident.page.as_ref().unwrap().execution_outcome,"Completed");assert_eq!(w.resident.page.as_ref().unwrap().save_state,"SaveFailed");w.queued_result_action=None;w.apply(Publication::Resident(page(&id,2,"Complete")));assert!(w.queued_result_action.is_none());assert!(!w.shell_status().contains("worker"));}
 #[test]fn stale_save_response_cannot_replace_current_generation(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.apply(Publication::Resident(page(&id,1,"Complete")));w.request_result_action(SaveAction::Save).unwrap();let op=w.pending.clone().unwrap();w.apply(Publication::SaveOutcome(op,Ok(serde_json::json!({"run":{"runId":id,"generation":2,"revision":9,"stage":"Completed","isTerminal":true},"saveState":"Saved"}))));assert_eq!(w.status.current_run.as_ref().unwrap().generation,1);assert!(w.error.contains("another"));}
 #[test]fn binary_audit_disables_file_export_without_blocking_database_save(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);let mut p=page(&id,1,"Complete");p.audit_status=Some(serde_json::json!({"auditEncodingVersion":"EsDaily.BinaryAudit.MessagePack.v1"}));w.apply(Publication::Resident(p));assert!(!supports_file_export(w.resident.page.as_ref()));w.resident.page.as_mut().unwrap().save_state="Saved".into();w.status.save_state="Saved".into();assert!(w.request_result_action(SaveAction::Export).is_err());assert!(w.request_result_action(SaveAction::RetryExport).is_err());assert!(w.queued_result_action.is_none());w.resident.page.as_mut().unwrap().save_state="NotRequested".into();w.status.save_state="NotRequested".into();assert!(w.request_result_action(SaveAction::Save).is_ok());}
 #[test]fn optional_export_failure_does_not_replace_database_save_or_execution(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.apply(Publication::Resident(page(&id,1,"Complete")));assert!(w.request_result_action(SaveAction::Export).is_err());w.resident.page.as_mut().unwrap().save_state="Saved".into();w.status.save_state="Saved".into();w.request_result_action(SaveAction::Export).unwrap();let op=w.pending.clone().unwrap();w.apply(Publication::SaveOutcome(op,Ok(serde_json::json!({"run":{"runId":id,"generation":1,"revision":2,"stage":"Completed","isTerminal":true},"executionOutcome":"Completed","saveState":"Saved","exportState":"ExportFailed","exportError":"File unavailable"}))));let p=w.resident.page.as_ref().unwrap();assert_eq!(p.save_state,"Saved");assert_eq!(p.export_state,"ExportFailed");assert_eq!(p.execution_outcome,"Completed");assert_eq!(SaveAction::Export.suffix(),"export");assert_eq!(SaveAction::RetryExport.suffix(),"retry-export");assert!(w.queued_result_action.is_none());}
 #[test]fn resident_results_pane_draws_summary_with_shared_controls_in_main_shell(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.workspace_mode=crate::backtesting::workspace_mode::BacktestMode::Application;w.apply(Publication::Resident(page(&id,1,"Workflow complete")));w.pending=None;w.queued_result_action=None;let ctx=egui::Context::default();let output=ctx.run(egui::RawInput{screen_rect:Some(egui::Rect::from_min_size(egui::Pos2::ZERO,egui::vec2(1400.0,1000.0))),..Default::default()},|ctx|{egui::CentralPanel::default().show(ctx,|ui|{let _=w.draw(ui);});});assert!(!output.shapes.is_empty());}
 #[test]fn null_source_time_and_null_failure_decision_remain_blank_and_technical(){let row:Row=serde_json::from_value(serde_json::json!({"rowSequence":1,"rowId":"failure","timeUtc":null,"operators":[{"operator":"RegimeDiscovery","executionStatus":"Failed","businessDecision":null,"reasonCode":"FAILED","explanation":"Actual failure"}]})).unwrap();assert_eq!(display_time(&row.time_utc),"");assert!(row.operators[0].business_decision.is_empty());assert_eq!(row.operators[0].execution_status,"Failed");}
 #[test]fn full_command_queue_preserves_exact_explicit_save_until_delivery(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.apply(Publication::Resident(page(&id,1,"Complete")));w.request_result_action(SaveAction::Save).unwrap();let operation=w.queued_result_action.as_ref().unwrap().0.operation_id.clone();let(tx,rx)=std::sync::mpsc::sync_channel(1);tx.send(crate::backtesting::Command::Refresh).unwrap();assert!(!w.flush_queued_result_action(Some(&tx)));assert_eq!(w.queued_result_action.as_ref().unwrap().0.operation_id,operation);rx.recv().unwrap();assert!(w.flush_queued_result_action(Some(&tx)));assert!(matches!(rx.recv().unwrap(),crate::backtesting::Command::ResultAction(input,SaveAction::Save) if input.operation_id==operation));assert!(!w.flush_queued_result_action(Some(&tx)));}
 #[test]fn discarded_rows_clear_but_console_and_outcome_remain_and_late_rows_are_rejected(){let id=uuid::Uuid::new_v4().to_string();let mut c=Cache::default();c.bind(&id,1);c.merge(page(&id,1,"Completed")).unwrap();let mut discarded=page(&id,2,"Discarded");discarded.save_state="Discarded".into();discarded.rows.clear();c.merge(discarded).unwrap();assert!(c.rows.is_empty());assert_eq!(c.cursor,0);assert_eq!(c.console.len(),2);assert_eq!(c.page.as_ref().unwrap().execution_outcome,"Completed");assert!(c.merge(page(&id,1,"Late old rows")).is_err());}
 #[test]fn discard_clears_chart_cache_and_rejects_queued_old_points(){let id=uuid::Uuid::new_v4().to_string();let mut w=workspace(&id);w.apply(Publication::Resident(page(&id,1,"Complete")));w.request_result_action(SaveAction::Save).unwrap();w.charts.bind(&id,1);w.charts.merge(serde_json::json!({"runId":id,"generation":1,"revision":1,"valueDate":"2026-11-04","charts":{"ES":{"start":0.0,"end":1.0,"series":[{"name":"ES","color":"Yellow","points":[[0.0,6000.0],[1.0,6001.0]]}]}}})).unwrap();let old=w.charts.page.clone().unwrap();let op=w.pending.clone().unwrap();w.apply(Publication::SaveOutcome(op,Ok(serde_json::json!({"run":{"runId":id,"generation":1,"revision":2,"stage":"Completed","isTerminal":true},"saveState":"Discarded"}))));assert!(w.resident.rows.is_empty());assert!(!w.resident.console.is_empty());assert!(w.charts.page.is_none());assert!(w.queued_result_action.is_none());w.apply(Publication::Charts(id,1,None,old));assert!(w.charts.page.is_none());}
 #[test]fn resident_polling_uses_compact_same_host_fenced_routes_without_worker_files(){
  use std::io::{Read,Write};use std::sync::{Arc,Mutex,mpsc};use std::time::Duration;
  let id=uuid::Uuid::new_v4().to_string();let server_id=id.clone();let listener=std::net::TcpListener::bind("127.0.0.1:0").unwrap();let address=listener.local_addr().unwrap();let requests=Arc::new(Mutex::new(Vec::new()));let recorded=requests.clone();
  let server=std::thread::spawn(move||{for _ in 0..6{let(mut stream,_)=listener.accept().unwrap();stream.set_read_timeout(Some(Duration::from_secs(3))).unwrap();let mut bytes=Vec::new();let mut part=[0u8;1024];while !bytes.windows(4).any(|v|v==b"\r\n\r\n"){let count=stream.read(&mut part).unwrap();if count==0{break;}bytes.extend_from_slice(&part[..count]);}let request=String::from_utf8(bytes).unwrap();let route=request.lines().next().unwrap().split_whitespace().nth(1).unwrap().to_owned();recorded.lock().unwrap().push(request);let body=if route.ends_with("/status"){serde_json::json!({"mode":"Backtesting","executionProfile":"ResidentInMemory","bootstrapReady":true,"currentRun":{"runId":server_id,"generation":1,"revision":1,"stage":"Completed","isTerminal":true},"worker":{"runId":server_id,"generation":1,"baseUrl":"http://127.0.0.1:1","capabilityFile":"C:\\never-read-resident-worker-secret"}})}else if route.ends_with("/inputs"){serde_json::json!([])}else if route.ends_with("/configuration/editor"){serde_json::json!({"profiles":[],"trustedInputs":[],"fields":[],"canCreate":false})}else if route.ends_with("/prepared-session"){serde_json::json!({"selectedStrategies":[]})}else if route.contains("/display?"){serde_json::json!({"schema":"Backtesting.ResidentDisplay.v1","runId":server_id,"generation":1,"revision":1,"sourceEpoch":"epoch","rows":[],"statusRows":[]})}else{serde_json::json!({"runId":server_id,"generation":1,"revision":1,"charts":{}})};let body=serde_json::to_vec(&body).unwrap();write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",body.len()).unwrap();stream.write_all(&body).unwrap();}});
  let client=crate::backtesting::ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap();let(tx,rx)=mpsc::channel();let(publish,receive)=mpsc::sync_channel(1);let worker=std::thread::spawn(move||crate::backtesting::run_control_worker(client,rx,publish,||{}));let mut found=false;for _ in 0..8{if matches!(receive.recv_timeout(Duration::from_secs(4)).unwrap(),Publication::Resident(_)){found=true;break;}}tx.send(crate::backtesting::Command::Shutdown).unwrap();worker.join().unwrap();server.join().unwrap();assert!(found);let requests=requests.lock().unwrap();assert!(requests.iter().any(|r|r.contains("/display?")));assert!(!requests.iter().any(|r|r.contains("/output")||r.contains("/publications")));for r in requests.iter().filter(|r|r.contains("/display?")||r.contains("/charts")){assert!(r.contains(&format!("X-IFM-Backtesting-Run: {id}")));assert!(r.contains("X-IFM-Backtesting-Generation: 1"));}
 }

 #[test]fn actual_close_selects_financial_details_without_creating_a_workflow_prefix(){
  let id=uuid::Uuid::new_v4().to_string();let op=uuid::Uuid::new_v4().to_string();let decision=uuid::Uuid::new_v4().to_string();let mut p=page(&id,1,"Actual independent exit");p.rows.clear();p.financial_events=serde_json::from_value(serde_json::json!([{"rowId":op,"strategy":"MorningBull","eventKind":"StrategyExit","eventLabel":"MorningBull-Close","exitObservedNs":1794234700000000000i64,"exitSourceOrdinal":42,"exitOrdinalCoordinate":"OwnerMonitorDeliveryOrdinal","workflowDecisionId":decision,"receipt":{"operationId":op,"effect":"ClosingOrderFilled"}}])).unwrap();p.snapshot=Some(serde_json::json!({"epoch":"source-one","rows":[{"id":op,"action":0,"occurredOn":"2026-11-09 09:31:40.000","signal":"MorningBull-Close","trend":"","futuresPrice":"7417.25","outcome":"Actual independent exit","endState":"Position Closed","actors":[]}]}));
  let mut c=Cache::default();c.bind(&id,1);c.merge(p.clone()).unwrap();assert!(c.rows.is_empty());assert_eq!(c.financial_events.len(),1);assert_eq!(c.shared_selection(super::super::observation::SELECT_ACTION_BASE).unwrap().0,op);assert!(detail_route(&op,"MorningBull").is_ok());
  p.financial_events[0].exit_observed_ns=0;assert!(c.merge(p).is_err());
 }
}





