use super::*;
use crate::services::es_daily_snapshot as snapshots;
impl StrategyController {
 pub(super) async fn refresh_snapshots(&mut self,backend:&Backend,registry:&Registry,page_only:bool)->Result<(),String>{
  let context=BusinessContext::load(backend).await?;
  let contract=match &self.snapshot_recorded_contract{Some(selected)=>market_history::recorded_contract(backend,registry,selected).await?,None=>market_history::current_contract(backend,registry,&self.symbol).await?};
  if contract.is_empty(){return Err("No current ES contract for snapshot presentation".into());}
  if self.context.as_ref().is_some_and(|c|c.value_date!=context.value_date)||self.contract!=contract {
   self.reset_queue();self.snapshot_page=None;self.snapshot_detail=None;self.snapshot_source_json=None;self.snapshot_source_requested=false;
  }
  self.context=Some(context.clone());self.contract=contract;
  let scope=match &self.snapshot_scope{Some(s)=>s.clone(),None=>snapshots::capabilities(backend,registry).await?};
  let after=if page_only{self.snapshot_page.as_ref().and_then(|p|p.next_evaluation_id.as_deref()).ok_or("No snapshot history cursor observed")?}else{""};
  if page_only&&self.snapshot_page.as_ref().is_some_and(|p|p.evaluations.len()>=100){return Err("Snapshot history display bound reached (100 rows); refresh to return to latest".into());}
  let history=snapshots::page(backend,registry,&scope,&self.contract,context.value_date,after);
  let signals=async {if page_only{None}else{Some(api::signal_history(backend,registry,&self.symbol,&context,"Daily",tokio::time::Instant::now()+backend.default_timeout()).await)}};
  let (page,signals)=tokio::join!(history,signals);let mut page=page?;
  if page_only{if let Some(old)=self.snapshot_page.take(){let mut joined=old.evaluations;for row in page.evaluations{if !joined.iter().any(|x|x.evaluation_id==row.evaluation_id){joined.push(row);}}page.evaluations=joined;}}
  self.tokens.retain(|id,_|!id.starts_with("esdaily.eval.v1:")||page.evaluations.iter().any(|e|&e.evaluation_id==id));
  for row in &page.evaluations {if !self.tokens.contains_key(&row.evaluation_id){let action=self.next_token;self.next_token=self.next_token.checked_add(1).ok_or("Snapshot action capacity")?;self.tokens.insert(row.evaluation_id.clone(),action);}}
  if self.selected.as_ref().is_none_or(|id|!page.evaluations.iter().any(|e|&e.evaluation_id==id)){self.selected=page.evaluations.first().map(|e|e.evaluation_id.clone());self.snapshot_detail=None;self.snapshot_source_json=None;}
  let mut signal_error=None;
  if let Some(signals)=signals{match signals{Ok(rows)=>for row in rows{self.apply_signal(registry,row,true)?;},Err(error)=>signal_error=Some(error)}}
  self.status=if let Some(error)=signal_error{format!("Snapshot decisions observed; independent ITI chart source: {error}")}else if page.evaluations.is_empty(){"No recorded ES/Daily snapshot evaluations for this source scope and session".into()}else{"Listening for ES/Daily snapshot decisions and independent ITI chart updates".into()};
  self.snapshot_scope=Some(scope);self.snapshot_page=Some(page);Ok(())
 }
 pub(super) async fn load_snapshot_detail(&mut self,backend:&Backend,registry:&Registry)->Result<bool,String>{
  let Some(row)=self.snapshot_page.as_ref().and_then(|p|p.evaluations.iter().find(|e|Some(&e.evaluation_id)==self.selected.as_ref()))else{self.snapshot_source_requested=false;return Ok(false)};
  if self.snapshot_source_requested{
   self.snapshot_source_requested=false;
   self.snapshot_source_json=Some(snapshots::source(backend,registry,self.snapshot_scope.as_ref().ok_or("Snapshot capability unavailable")?,row).await?);return Ok(true);
  }
  if self.snapshot_detail.as_ref().is_some_and(|d|crate::models::es_daily_snapshot::detail_matches_summary(d,row)){return Ok(false);}
  self.snapshot_detail=Some(snapshots::detail(backend,registry,self.snapshot_scope.as_ref().ok_or("Snapshot capability unavailable")?,row).await?);Ok(true)
 }
 pub(super) fn snapshot_presentation(&self,result:&mut Snapshot){
  if self.symbol!="ES"||self.frame!=0{return;}
  result.rows.clear();result.workflows.clear();result.roots.clear();result.summary.clear();result.workflow_id.clear();
  result.snapshot_query_state=Some(self.snapshot_page.as_ref().map(|p|p.query_state.clone()).unwrap_or_else(||"Snapshot query unavailable; legacy ES/Daily rows are not substituted".into()));
  if let Some(page)=&self.snapshot_page{
   result.snapshot_evaluations=page.evaluations.clone();result.has_more=page.has_more;result.total_rows=page.evaluations.len();result.page_count=page.evaluations.len().div_ceil(20).max(1);result.page_number=result.page_count;
   result.snapshot_actions=page.evaluations.iter().filter_map(|e|self.tokens.get(&e.evaluation_id).map(|a|(e.evaluation_id.clone(),*a))).collect();
  }
  result.snapshot_detail=self.snapshot_detail.clone();result.header="ES Daily — immutable strategy decisions".into();
  result.snapshot_source_json=self.snapshot_source_json.clone();
 }
}
