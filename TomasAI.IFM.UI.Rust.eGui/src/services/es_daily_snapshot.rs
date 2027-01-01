//! Versioned readonly actor boundary. No legacy workflow hydration or financial command.
use crate::backend::{contracts::*,schema::Registry,transport::Backend};
use crate::models::es_daily_snapshot::{self as model,Page};
use crate::services::strategy::member;
use rmpv::Value;
use serde::Deserialize;
use sha2::{Digest,Sha256};
use std::collections::BTreeMap;
const PREFIX:&str="TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation";
#[derive(Clone,Debug,Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
pub struct Capabilities {pub schema:String,pub payload_kind:String,pub namespace:String,pub evaluation_scope_id:String,pub root:String,pub horizon:String,pub maximum_page:usize,pub maximum_grid_bytes:usize,pub maximum_detail_bytes:usize}
pub fn envelope(registry:&Registry,wire:&Value,kind:&str)->Result<Vec<u8>,String>{
 let name=format!("{PREFIX}.EsDailyPresentationEnvelope");
 let schema=member(registry,&name,wire,"Schema")?;let payload=member(registry,&name,wire,"PayloadKind")?;
 if schema.as_str()!=Some(model::VERSION)||payload.as_str()!=Some(kind){return Err("Unsupported snapshot presentation envelope".into());}
 let body=member(registry,&name,wire,"BodyUtf8")?;let Value::Binary(bytes)=body else{return Err("Snapshot presentation requires exact binary JSON".into());};
 let maximum=if kind=="SummaryPage"{256*1024}else{768*1024};
 if bytes.is_empty()||bytes.len()>maximum{return Err("Snapshot presentation body bound".into());}
 let hash=member(registry,&name,wire,"BodySha256")?;
 if hash.as_str()!=Some(format!("{:x}",Sha256::digest(&bytes)).as_str()){return Err("Snapshot presentation body hash conflict".into());}Ok(bytes)
}
pub struct Query<'a>{pub kind:i32,pub scope:Option<&'a Capabilities>,pub contract:&'a str,pub value_date:chrono::NaiveDate,pub after:&'a str,pub evaluation:Option<&'a model::Evaluation>}
pub fn encode(registry:&Registry,q:&Query<'_>)->Result<(ActorSubject,Value),String>{
 let subject=ActorSubject::query("EsDailySnapshotQuery","GetPresentation","none");
 let mut fields=BTreeMap::from([("Subject".into(),subject.wire()),("EntityId".into(),Value::Nil),("Kind".into(),q.kind.into()),("Contract".into(),q.contract.into()),("ValueDate".into(),date_only_wire(q.value_date)),("AfterEvaluationId".into(),q.after.into()),("Limit".into(),20.into())]);
 if let Some(scope)=q.scope{fields.insert("Namespace".into(),scope.namespace.clone().into());fields.insert("EvaluationScopeId".into(),scope.evaluation_scope_id.clone().into());}
 if let Some(e)=q.evaluation{fields.insert("OriginalTriggerId".into(),e.original_trigger_id.clone().into());fields.insert("EvaluationId".into(),e.evaluation_id.clone().into());}
 Ok((subject,registry.encode(&format!("{PREFIX}.GetEsDailyPresentationQuery"),&fields)?))
}
async fn request(backend:&Backend,registry:&Registry,q:Query<'_>,kind:&str)->Result<Vec<u8>,String>{
 let (subject,body)=encode(registry,&q)?;let reply=backend.request_until(&subject,&body,tokio::time::Instant::now()+backend.default_timeout(),None).await?;
 envelope(registry,service_result(&reply)?,kind)
}
pub async fn capabilities(backend:&Backend,registry:&Registry)->Result<Capabilities,String>{
 let bytes=request(backend,registry,Query{kind:3,scope:None,contract:"",value_date:chrono::NaiveDate::from_ymd_opt(1,1,1).unwrap(),after:"",evaluation:None},"Capabilities").await?;
 let value:Capabilities=serde_json::from_slice(&bytes).map_err(|e|e.to_string())?;
 if value.schema!=model::VERSION||value.payload_kind!="Capabilities"||value.root!="ES"||value.horizon!="Daily"||value.namespace.is_empty()||value.namespace.len()>256||value.evaluation_scope_id.is_empty()||value.evaluation_scope_id.len()>256||value.maximum_page!=20||value.maximum_grid_bytes!=256*1024||value.maximum_detail_bytes!=768*1024{return Err("Snapshot presentation capability mismatch".into());}Ok(value)
}
pub async fn page(backend:&Backend,registry:&Registry,scope:&Capabilities,contract:&str,date:chrono::NaiveDate,after:&str)->Result<Page,String>{
 model::decode(&request(backend,registry,Query{kind:0,scope:Some(scope),contract,value_date:date,after,evaluation:None},"SummaryPage").await?)
}
pub async fn detail(backend:&Backend,registry:&Registry,scope:&Capabilities,e:&model::Evaluation)->Result<model::Evaluation,String>{
 let date=chrono::NaiveDate::parse_from_str(e.value_date.as_deref().ok_or("Missing source session")?,"%Y-%m-%d").map_err(|e|e.to_string())?;
 let page=model::decode(&request(backend,registry,Query{kind:1,scope:Some(scope),contract:e.contract.as_deref().ok_or("Missing source contract")?,value_date:date,after:"",evaluation:Some(e)},"EvaluationDetail").await?)?;
 if page.evaluations.len()!=1||page.evaluations[0].evaluation_id!=e.evaluation_id||page.evaluations[0].snapshot_hash!=e.snapshot_hash{return Err("Snapshot detail source identity conflict".into());}Ok(page.evaluations.into_iter().next().unwrap())
}
pub fn source_json(bytes:&[u8],e:&model::Evaluation)->Result<String,String>{
 if bytes.len()>768*1024{return Err("Readonly snapshot byte bound".into());}
 let v:serde_json::Value=serde_json::from_slice(bytes).map_err(|e|e.to_string())?;
 if v["schema"].as_str()!=Some(model::VERSION)||v["payloadKind"].as_str()!=Some("ReadonlySnapshot")||v["evaluationId"].as_str()!=Some(&e.evaluation_id)||v["snapshotId"].as_str()!=Some(&e.snapshot_id)||v["snapshotHash"].as_str()!=Some(&e.snapshot_hash)||v["readonlySnapshot"]["identity"]["evaluationId"].as_str()!=Some(&e.evaluation_id)||v["readonlySnapshot"]["snapshotHash"].as_str()!=Some(&e.snapshot_hash){return Err("Readonly snapshot identity conflict".into());}
 // Retain exact received JSON, including all original numeric encodings; never reserialize it through floating point.
 String::from_utf8(bytes.to_vec()).map_err(|e|e.to_string())
}
pub async fn source(backend:&Backend,registry:&Registry,scope:&Capabilities,e:&model::Evaluation)->Result<String,String>{
 let date=chrono::NaiveDate::parse_from_str(e.value_date.as_deref().ok_or("Missing source session")?,"%Y-%m-%d").map_err(|e|e.to_string())?;
 source_json(&request(backend,registry,Query{kind:2,scope:Some(scope),contract:e.contract.as_deref().ok_or("Missing source contract")?,value_date:date,after:"",evaluation:Some(e)},"ReadonlySnapshot").await?,e)
}
