use super::*;
const STAGES:[&str;5]=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
pub(super) fn valid_row(row:&Row)->bool {
 row.row_id.len()<=256&&row.operators.len()==5&&STAGES.iter().all(|name|row.operators.iter().filter(|o|o.operator==*name).count()==1)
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
 pub fn draw(&mut self,ui:&mut egui::Ui)->Option<(String,String,i64)>{
  self.draw_evaluation(ui);let mut requested=None;
  egui::ComboBox::from_id_salt("resident-workflow-selection").selected_text(self.selected.as_ref().map(|s|format!("{} • {}",s.1,s.0)).unwrap_or_else(||"Select a workflow for captured details".into())).show_ui(ui,|ui|{
   for row in self.rows.values(){if ui.selectable_label(self.selected.as_ref().is_some_and(|s|s.0==row.row_id),format!("{} • {} • {}",display_time(&row.time_utc),row.strategy,row.row_id)).clicked(){requested=Some((row.row_id.clone(),row.strategy.clone(),self.page.as_ref().map_or(0,|p|p.revision)));}}
  });
  if let Some((id,strategy,revision))=&requested{self.select(id,strategy,*revision);}
  if let Some((id,_,_))=&self.selected {if let Some(row)=self.rows.values().find(|r|&r.row_id==id){ui.strong(format!("Workflow end state: {}",if row.terminal_state.is_empty(){"Not published"}else{&row.terminal_state}));ui.label(&row.terminal_explanation);ui.label(format!("Financial effects: {} • {}",row.financial_effects.status,row.financial_effects.evidence_scope));ui.label(&row.financial_effects.explanation);if !row.financial_effects.receipts.is_empty(){egui::CollapsingHeader::new("Linked actual financial receipts").show(ui,|ui|{for receipt in &row.financial_effects.receipts{ui.monospace(serde_json::to_string_pretty(receipt).unwrap_or_default());}});}}}
  self.draw_detail(ui);requested
 }
 pub fn select(&mut self,id:&str,strategy:&str,revision:i64){if self.selected.as_ref().is_none_or(|old|old.0!=id||old.1!=strategy){self.detail=None;}self.selected=Some((id.into(),strategy.into(),revision));}
 pub fn merge_detail(&mut self,value:serde_json::Value)->Result<(),String>{
  let Some((run,generation))=&self.identity else{return Err("No resident run is selected.".into());};let Some((id,strategy,min_revision))=&self.selected else{return Err("No resident workflow is selected.".into());};
  if value["runId"].as_str()!=Some(run)||value["generation"].as_i64()!=Some(*generation)||value["workflowId"].as_str()!=Some(id)||value["strategy"].as_str()!=Some(strategy)
   ||value["revision"].as_i64().is_none_or(|r|r<*min_revision)||self.page.as_ref().is_none_or(|p|value["sourceEpoch"].as_str()!=Some(&p.source_epoch)) {return Err("Workflow detail does not match the selected run, source, strategy or revision.".into());}
  if self.detail.as_ref().is_some_and(|old|old["revision"].as_i64()>value["revision"].as_i64()){return Ok(());}
  if serde_json::to_vec(&value).map_err(|_|"Invalid workflow detail")?.len()>2*1024*1024{return Err("Workflow detail exceeds its display budget.".into());}self.detail=Some(value);Ok(())
 }
 pub(super) fn draw_detail(&self,ui:&mut egui::Ui){
  if self.selected.is_none(){return;}egui::CollapsingHeader::new("Selected workflow • read-only captured evidence").default_open(true).show(ui,|ui|{
   if let Some(value)=&self.detail {for key in ["workflowId","originalTriggerId","strategy","projectionState","terminalState","terminalExplanation"]{if let Some(v)=value.get(key){ui.label(format!("{key}: {}",v.as_str().unwrap_or("Not published")));}}
    egui::CollapsingHeader::new("Snapshot and exact decisions").show(ui,|ui|{ui.monospace(serde_json::to_string_pretty(value).unwrap_or_default());});
   }else{ui.label("Waiting for the selected workflow's captured detail; no strategy is rerun.");}
  });
 }
}
pub fn detail_route(id:&str,strategy:&str)->Result<String,String>{if uuid::Uuid::parse_str(id).is_err()||!matches!(strategy,"MorningBull"|"MorningBear"|"AfternoonBullFade"|"AfternoonBearExtension"){return Err("Invalid workflow identity/strategy.".into());}Ok(format!("/api/backtesting/run/workflows/{id}?strategy={strategy}"))}
pub(super) fn color(o:&Operator,unavailable:bool,failed:bool)->egui::Color32 {
 if matches!(o.execution_status.as_str(),"Failed"|"Interrupted"|"TimedOut")||o.business_decision=="BlockedByUpstream"&&failed{return egui::Color32::LIGHT_RED;}
 match o.business_decision.as_str(){"RiskApproved"=>egui::Color32::LIGHT_BLUE,"Eligible"|"Selected"|"Composed"=>egui::Color32::LIGHT_GREEN,"InputUnavailable"|"ConfigurationUnavailable"=>egui::Color32::YELLOW,"BlockedByUpstream" if unavailable=>egui::Color32::YELLOW,_ if pending(o)=>egui::Color32::YELLOW,_=>egui::Color32::LIGHT_GRAY}
}

