use ifm_ui_egui::{backend::{codec,schema::Registry},models::es_daily_snapshot as model,services::es_daily_snapshot as api};
const SUMMARY:&[u8]=include_bytes!("fixtures/backend/snapshot-summary.json");
const DETAIL:&[u8]=include_bytes!("fixtures/backend/snapshot-detail.json");
#[test]fn genuine_csharp_scalar_summary_has_twenty_real_stages_without_check_payloads(){
 let p=model::decode(SUMMARY).unwrap();assert_eq!(p.evaluations.len(),4);
 for e in &p.evaluations{assert_eq!(e.operators.len(),5);assert!(e.operators.iter().all(|s|s.checks_projection=="NotFetched"&&s.checks.is_empty()));assert_eq!(e.financial.actual_receipt_count,0);assert_eq!(e.recording.integrity_scope,"ProjectedColumns");}
 let bull=p.evaluations.iter().find(|e|e.strategy==model::Strategy::MorningBull).unwrap();assert_eq!(model::end_state(bull),"Pending: Risk Management: waiting for actual submission acceptance");
}
#[test]fn genuine_csharp_detail_preserves_full_prior_chain_and_explanations(){
 let p=model::decode(DETAIL).unwrap();let e=&p.evaluations[0];assert_eq!(e.recording.integrity_scope,"CanonicalReadModelVerified");
 for (i,s) in e.operators.iter().enumerate(){assert_eq!(s.previous_results.len(),i);assert_eq!(s.checks_projection,"Observed");assert!(!s.explanation.as_ref().unwrap().is_empty());}
}
#[test]fn finalized_processed_prefix_keeps_every_actual_decision_and_honest_not_run_slots(){
 let mut value:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();let evaluation=&mut value["evaluations"][0];
 evaluation["operators"][0]["businessDecision"]="Eligible".into();evaluation["operators"][0]["executionStatus"]="Evaluated".into();
 evaluation["operators"][1]["businessDecision"]="NotEligible".into();evaluation["operators"][1]["reasonCode"]="MC.ACTUAL_NO_TRADE".into();evaluation["operators"][1]["explanation"]="The actual market condition did not qualify.".into();
 let stages=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
 for i in 2..5 {evaluation["operators"][i]=serde_json::json!({"ordinal":i+1,"operator":stages[i],"projectionState":"NotRun","decisionId":null,"contentSha256":null,"executionStatus":null,"businessDecision":null,"reasonCode":null,"explanation":null,"checksProjection":"NotObserved","previousResults":[],"checks":[]});}
 evaluation["riskApproved"]=false.into();evaluation["recording"]["fiveOperatorRowsObserved"]=false.into();evaluation["recording"]["processedDecisionPrefixComplete"]=true.into();evaluation["recording"]["processedOperatorCount"]=2.into();
 let decoded=model::decode(&serde_json::to_vec(&value).unwrap()).unwrap();let e=&decoded.evaluations[0];assert_eq!(e.operators.iter().filter(|o|o.decision_id.is_some()).count(),2);assert_eq!(model::end_state(e),"No Trade: Market Condition: The actual market condition did not qualify.");
 let mut malformed=value.clone();malformed["evaluations"][0]["recording"]["processedOperatorCount"]=3.into();assert!(model::decode(&serde_json::to_vec(&malformed).unwrap()).is_err());
 let mut missing=value.clone();missing["evaluations"][0]["operators"][2]["projectionState"]="NotObserved".into();assert!(model::decode(&serde_json::to_vec(&missing).unwrap()).is_err());
 value["evaluations"][0]["operators"][0]["businessDecision"]="NotEligible".into();assert!(model::decode(&serde_json::to_vec(&value).unwrap()).is_err());
}
#[test]fn actual_csharp_messagepack_envelope_and_checksum_decode(){
 let registry=Registry::compiled().unwrap();let wire=codec::decode(include_bytes!("fixtures/backend/snapshot-summary.envelope.msgpack")).unwrap();
 assert_eq!(api::envelope(&registry,&wire,"SummaryPage").unwrap(),SUMMARY);
 assert!(api::envelope(&registry,&wire,"EvaluationDetail").is_err());
}
#[test]fn native_query_fields_match_actual_compiled_csharp_messagepack(){
 let registry=Registry::compiled().unwrap();let p=model::decode(DETAIL).unwrap();let e=&p.evaluations[0];
 let scope=api::Capabilities{schema:model::VERSION.into(),payload_kind:"Capabilities".into(),namespace:"ignored".into(),evaluation_scope_id:"ignored".into(),root:"ES".into(),horizon:"Daily".into(),maximum_page:20,maximum_grid_bytes:262144,maximum_detail_bytes:786432};
 let csharp=codec::decode(include_bytes!("fixtures/backend/snapshot-detail.query.msgpack")).unwrap();let original=csharp.as_array().unwrap();
 let mut scope=scope;scope.namespace=original[3].as_str().unwrap().into();scope.evaluation_scope_id=original[4].as_str().unwrap().into();
 let (_,native)=api::encode(&registry,&api::Query{kind:1,scope:Some(&scope),contract:e.contract.as_deref().unwrap(),value_date:chrono::NaiveDate::parse_from_str(e.value_date.as_deref().unwrap(),"%Y-%m-%d").unwrap(),after:"",evaluation:Some(e)}).unwrap();
 assert_eq!(&native.as_array().unwrap()[2..],&original[2..]);
}
#[test]fn malformed_fifth_stage_and_false_submission_are_rejected(){
 let mut value:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();value["evaluations"][0]["operators"][4]["ordinal"]=4.into();assert!(model::decode(&serde_json::to_vec(&value).unwrap()).is_err());
 let mut value:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();value["evaluations"][0]["financial"]["observationState"]="RecordedReceipts".into();assert!(model::decode(&serde_json::to_vec(&value).unwrap()).is_err());
}
#[test]fn capability_discovery_uses_valid_csharp_minimum_date_not_chrono_minimum(){
 let r=Registry::compiled().unwrap();let (_,body)=api::encode(&r,&api::Query{kind:3,scope:None,contract:"",value_date:chrono::NaiveDate::from_ymd_opt(1,1,1).unwrap(),after:"",evaluation:None}).unwrap();
 assert_eq!(body.as_array().unwrap()[6].as_i64(),Some(0));
}
#[test]fn original_timestamp_preserves_sub_microsecond_digits_and_missing_time_is_blank(){
 let mut e=model::decode(DETAIL).unwrap().evaluations.remove(0);e.original_signal_time.exact_nanoseconds=Some("1793802780000000001".into());e.original_signal_time.encoding="UnixNanoseconds.v1".into();
 assert!(model::original_datetime(&e,chrono_tz::UTC).unwrap().contains(".000000001"));e.original_signal_time.status="NotCaptured".into();assert!(model::original_datetime(&e,chrono_tz::UTC).is_none());
}
#[test]fn corrupted_envelope_bytes_do_not_produce_grid_rows(){
 let r=Registry::compiled().unwrap();let mut wire=codec::decode(include_bytes!("fixtures/backend/snapshot-summary.envelope.msgpack")).unwrap();
 let rmpv::Value::Array(fields)=&mut wire else{panic!("compiled array contract")};let rmpv::Value::Binary(bytes)=&mut fields[2]else{panic!("compiled bytes")};bytes[0]^=1;
 assert!(api::envelope(&r,&wire,"SummaryPage").is_err());
}
#[test]fn cheap_summary_cannot_smuggle_full_check_payloads(){
 let mut v:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();let detail:serde_json::Value=serde_json::from_slice(DETAIL).unwrap();
 v["evaluations"][0]["operators"][4]["previousResults"]=detail["evaluations"][0]["operators"][4]["previousResults"].clone();assert!(model::decode(&serde_json::to_vec(&v).unwrap()).is_err());
}
#[test]fn canonical_detail_rejects_duplicate_prior_roster(){
 let mut v:serde_json::Value=serde_json::from_slice(DETAIL).unwrap();v["evaluations"][0]["operators"][2]["previousResults"][1]=v["evaluations"][0]["operators"][2]["previousResults"][0].clone();assert!(model::decode(&serde_json::to_vec(&v).unwrap()).is_err());
}
#[test]fn unfetched_receipt_projection_cannot_claim_full_receipt_bodies(){
 let mut v:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();v["evaluations"][0]["financial"]["actualReceiptJson"]=serde_json::json!(["{}"]).into();assert!(model::decode(&serde_json::to_vec(&v).unwrap()).is_err());
}
#[test]fn actual_csharp_full_snapshot_is_loaded_separately_and_kept_as_exact_json(){
 let r=Registry::compiled().unwrap();let e=model::decode(DETAIL).unwrap().evaluations.remove(0);
 let wire=codec::decode(include_bytes!("fixtures/backend/snapshot-source.envelope.msgpack")).unwrap();let bytes=api::envelope(&r,&wire,"ReadonlySnapshot").unwrap();
 let raw=api::source_json(&bytes,&e).unwrap();assert_eq!(raw.as_bytes(),include_bytes!("fixtures/backend/snapshot-source.json"));
 let mut wrong=e.clone();wrong.snapshot_hash="0".repeat(64);assert!(api::source_json(&bytes,&wrong).is_err());
}
#[test]fn normal_workspace_renders_new_rows_even_with_empty_legacy_grid(){
 use ifm_ui_egui::{Catalog,DetailsView,Snapshot,strategy_workspace::StrategyWorkspace};
 let p=model::decode(SUMMARY).unwrap();let mut s=Snapshot::default();s.schema=1;s.mode="Live".into();s.snapshot_query_state=Some(p.query_state);s.snapshot_evaluations=p.evaluations;s.snapshot_detail=Some(model::decode(DETAIL).unwrap().evaluations.remove(0));
 let catalog:Catalog=serde_json::from_str(include_str!("../catalog/strings.en.json")).unwrap();let mut w=StrategyWorkspace::for_shell();let mut details=DetailsView::default();let ctx=eframe::egui::Context::default();
 let _=ctx.run(Default::default(),|ctx|{w.draw(ctx,&s,&catalog,&mut details);});assert_eq!(w.drawn_rows,4);assert!(s.rows.is_empty());assert!(s.signals.is_empty());
}

#[test]fn actual_after_observer_fault_is_workflow_error_without_manufacturing_operator_result(){
 let mut value:serde_json::Value=serde_json::from_slice(SUMMARY).unwrap();let e=&mut value["evaluations"][0];
 e["operators"][0]["businessDecision"]="Eligible".into();e["operators"][1]["businessDecision"]="Eligible".into();
 let stages=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
 for i in 2..5 {e["operators"][i]=serde_json::json!({"ordinal":i+1,"operator":stages[i],"projectionState":"NotRun","decisionId":null,"contentSha256":null,"executionStatus":null,"businessDecision":null,"reasonCode":null,"explanation":null,"checksProjection":"NotObserved","previousResults":[],"checks":[]});}
 e["riskApproved"]=false.into();e["recording"]["fiveOperatorRowsObserved"]=false.into();e["recording"]["processedDecisionPrefixComplete"]=true.into();e["recording"]["processedOperatorCount"]=2.into();
 e["recording"]["workflowFailure"]=serde_json::json!({"operator":"MarketCondition","boundary":"After","category":"ObserverFailure","explanation":"Actual observer failed after recorded positive result."});e["recording"]["workflowTerminalOutcome"]="StrategyError".into();
 let p=model::decode(&serde_json::to_vec(&value).unwrap()).unwrap();let e=&p.evaluations[0];assert_eq!(e.operators[1].business_decision,Some(model::Decision::Eligible));assert!(model::end_state(e).starts_with("Strategy Error: Market Condition After:"));
 value["evaluations"][0]["recording"]["workflowFailure"]["operator"]="TradeSelection".into();assert!(model::decode(&serde_json::to_vec(&value).unwrap()).is_err());
}
