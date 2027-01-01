//! Pure presentation of recorded facts into the same development tree/property control.
use crate::{Node,Property,models::es_daily_snapshot::{self as model,Evaluation,Strategy,Execution,Decision}};
use serde_json::Value;
#[derive(Default)]pub(super) struct Cache{key:Option<(String,String,usize,usize,bool)>,operators:usize,effect:Option<String>,handoff:Option<String>,pub roots:Vec<Node>}
impl Cache{
 pub fn update(&mut self,e:&Evaluation,source:Option<&str>){
  let size=source.map(str::len).unwrap_or(0);let operators=e.operators.iter().filter(|o|o.decision_id.is_some()).count();
  if self.key.as_ref().is_some_and(|k|k.0==e.evaluation_id&&k.1==e.snapshot_hash&&k.2==size&&k.3==e.financial.actual_receipt_count&&k.4==e.recording.finalization_observed&&self.operators==operators&&self.effect==e.financial.recorded_financial_effect&&self.handoff==e.financial.handoff_disposition){return;}
  self.roots=roots(e,source);self.operators=operators;self.effect=e.financial.recorded_financial_effect.clone();self.handoff=e.financial.handoff_disposition.clone();self.key=Some((e.evaluation_id.clone(),e.snapshot_hash.clone(),size,e.financial.actual_receipt_count,e.recording.finalization_observed));
 }
}
fn property(name:&str,value:impl Into<String>)->Property{Property{name:name.into(),value:value.into()}}
fn node(id:String,label:&str,properties:Vec<Property>,children:Vec<Node>)->Node{Node{id,label:label.into(),properties,children}}
fn member<'a>(v:&'a Value,key:&str)->Option<&'a Value>{v.as_object()?.iter().find(|(name,_)|name.eq_ignore_ascii_case(key)).map(|(_,v)|v)}
fn unwrap(v:&Value)->Option<&Value>{if let Some(status)=member(v,"status"){if !matches!(status.as_str(),Some("Present"))&&status.as_i64()!=Some(0){return None;}member(v,"value").filter(|x|!x.is_null())}else{Some(v)}}
fn field<'a>(v:&'a Value,path:&[&str])->Option<&'a Value>{let mut value=v;for key in path{value=member(unwrap(value)?,key)?;}unwrap(value)}
fn numeric(v:&Value)->Option<String>{
 if let Some(text)=member(v,"exactText").and_then(Value::as_str){return Some(text.into());}
 let kind=member(v,"numericType")?;let bits=member(v,"bitsHex")?.as_str()?;
 if kind.as_str()==Some("Float64")||kind.as_i64()==Some(3){let number=f64::from_bits(u64::from_str_radix(bits,16).ok()?);return number.is_finite().then(||number.to_string());}
 if kind.as_str()==Some("Float32")||kind.as_i64()==Some(2){let number=f32::from_bits(u32::from_str_radix(bits,16).ok()?);return number.is_finite().then(||number.to_string());}
 None
}
fn number(v:&Value,path:&[&str])->Option<String>{numeric(field(v,path)?)}
fn time(ns:&str)->Option<String>{let ns=ns.parse::<i64>().ok()?;let utc=chrono::DateTime::from_timestamp(ns.div_euclid(1_000_000_000),ns.rem_euclid(1_000_000_000)as u32)?;Some(utc.with_timezone(&chrono_tz::America::New_York).format("%Y-%m-%d %H:%M:%S%.3f ET").to_string())}
fn terminal(row:&model::OperatorRow)->bool{row.execution_status!=Some(Execution::Evaluated)||!matches!(row.business_decision,Some(Decision::Eligible|Decision::Selected|Decision::Composed|Decision::RiskApproved))}
fn roots(e:&Evaluation,source:Option<&str>)->Vec<Node>{
 let mut workflow=vec![property("Strategy",format!("{:?}",e.strategy)),property("Contract",e.contract.clone().unwrap_or_else(||"Unavailable".into())),property("Timeframe",&e.horizon),property("Outcome",model::end_state(e))];
 if let Some(time)=model::original_datetime(e,chrono_tz::America::New_York){workflow.push(property("Date Time",time));}
 let mut signal=Vec::new();if let Some(mode)=&e.signal_mode{signal.push(property("Mode",mode));}if let Some(trend)=&e.signal_trend{signal.push(property("Trend",trend));}
 let parsed=source.and_then(|s|serde_json::from_str::<Value>(s).ok());let mut iti=false;
 let source=parsed.as_ref().filter(|v|member(v,"snapshotHash").and_then(Value::as_str)==Some(e.snapshot_hash.as_str())).and_then(|v|member(v,"readonlySnapshot").or(Some(v)));
 if let Some(raw)=source{
  if let Some(kind)=field(raw,&["trigger","publicationKind"]).and_then(Value::as_str){iti=kind.contains("ItiSignal")||kind=="Prepared.ExistingAsymmetricIti.v1";signal.push(property("Strategy Event",kind));}
  if let Some(price)=number(raw,&["trigger","price"]){signal.push(property("Futures Price",price));}
  for(name,path)in [("Generated Time",vec!["observationCut","generatedNs"]),("Source Event Time",vec!["observationCut","exchangeEventNs"]),("Current ATR Cohort End",vec!["market","currentIndicators","barEndNs"]),("Current ATR Available",vec!["market","currentIndicators","availableNs"]),("DC ATR Cohort End",vec!["dcIndicators","barEndNs"]) ]{if let Some(text)=number(raw,&path).and_then(|ns|time(&ns)){signal.push(property(name,text));}}
  for(name,path)in [("Current 5-minute ATR14",vec!["market","currentIndicators","atr14"]),("DC 5-minute ATR14",vec!["dcIndicators","atr14"]) ]{if let Some(n)=number(raw,&path){signal.push(property(name,n));}}
  let strategy=match e.strategy{Strategy::MorningBull=>"morningBull",Strategy::MorningBear=>"morningBear",Strategy::AfternoonBullFade=>"afternoonBullFade",Strategy::AfternoonBearExtension=>"afternoonBearExtension"};
  if let Some(threshold)=number(raw,&[strategy,"wave","lockedThreshold"]){
   let display=match(threshold.parse::<f64>(),number(raw,&["instrumentSession","tickSize"]).and_then(|n|n.parse::<f64>().ok())){(Ok(t),Some(tick))if tick>0.0=>format!("{threshold} points ({} ticks)",t/tick),_=>format!("{threshold} points")};signal.push(property("Locked Threshold",display));
   if e.strategy==Strategy::MorningBull{signal.push(property("Threshold Rule","max(DC 5-minute ATR14, 10 points); locked at native DC"));}
  }
 }else{signal.push(property("Strategy Data","Select Load readonly strategy snapshot for recorded ATR and locked-threshold values."));}
 let mut pipeline=Vec::new();for row in &e.operators{if row.decision_id.is_none()||row.business_decision==Some(Decision::BlockedByUpstream){break;}
  let mut facts=vec![property("Execution Status",format!("{:?}",row.execution_status.unwrap())),property("Business Decision",format!("{:?}",row.business_decision.unwrap())),property("Reason Code",row.reason_code.as_deref().unwrap_or("Unavailable")),property("Explanation",row.explanation.as_deref().unwrap_or("Unavailable"))];
  if let Some(id)=&row.decision_id{facts.push(property("Decision Id",id));}
  pipeline.push(node(format!("{}/pipeline/{}",e.evaluation_id,row.ordinal),row.operator.label(),facts,vec![]));if terminal(row){break;}
 }
 vec![node(format!("{}/workflow",e.evaluation_id),"Workflow",workflow,vec![]),node(format!("{}/signal",e.evaluation_id),if iti{"ITI Signal"}else{"Strategy Event"},signal,vec![]),node(format!("{}/pipeline",e.evaluation_id),"Workflow Pipeline",vec![],pipeline)]
}
#[cfg(test)]mod tests{use super::*;
 #[test]fn typed_float_is_decoded_and_missing_is_not_zero(){let n=serde_json::json!({"numericType":"Float64","bitsHex":format!("{:016x}",6.843272f64.to_bits())});assert_eq!(numeric(&n),Some("6.843272".into()));assert!(field(&serde_json::json!({"atr":{"status":"NotCaptured","value":n}}),&["atr"]).is_none());assert_eq!(time("1794234600000000000").unwrap(),"2026-11-09 09:30:00.000 ET");}

 #[test]fn genuine_recorded_source_uses_shared_roots_and_numeric_atr_without_invented_stages(){
  let detail=include_bytes!("../../tests/fixtures/backend/snapshot-detail.json");let e=model::decode(detail).unwrap().evaluations.remove(0);let source=include_str!("../../tests/fixtures/backend/snapshot-source.json");let actual=roots(&e,Some(source));
  assert_eq!(actual.iter().map(|n|n.label.as_str()).collect::<Vec<_>>(),vec!["Workflow","Strategy Event","Workflow Pipeline"]);
  assert!(actual[1].properties.iter().any(|p|p.name=="DC 5-minute ATR14"&&!p.value.contains("bitsHex")&&p.value.parse::<f64>().is_ok()));assert!(actual[1].properties.iter().any(|p|p.name=="Locked Threshold"&&p.value.contains("points")));
  assert_eq!(actual[2].children.len(),e.operators.iter().filter(|o|o.decision_id.is_some()).count());
 }
}
