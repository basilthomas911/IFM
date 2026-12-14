//! Fund routing is part of the signed financial intent, including journal recovery.
use ifm_ui_egui::{backend::{codec, schema::Registry}, services::{business_context::BusinessContext,
    order_submission::{Operation, request_hash}, order_submission_store, parameters}};
use rmpv::Value;
use serde_json::{json, Value as Json};
use sha2::{Digest, Sha256};

const CANDIDATE: &str = "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.PortfolioOrderCandidate";

fn slots(value: &mut Value) -> &mut Vec<Value> {
    match value { Value::Array(values) => values, _ => panic!("expected keyed array") }
}

fn operation(registry: &Registry, assigned: Option<i32>) -> Operation {
    let context = BusinessContext { value_date: chrono::NaiveDate::from_ymd_opt(2026, 11, 27).unwrap(),
        active_value_date: Some(chrono::NaiveDate::from_ymd_opt(2026, 11, 27).unwrap()),
        as_of_utc: "2026-11-27T14:00:00Z".parse().unwrap(), revision: 1, market_state: 2,
        allow_development_emulator: true };
    let candidate = parameters::from_document(registry, CANDIDATE, &json!({
        "CompositionId":"11111111-1111-1111-1111-111111111111",
        "WorkflowId":"22222222-2222-2222-2222-222222222222", "DecisionHorizon":"Monthly",
        "StrategyKind":"FuturesOutright", "ValueDate":"2026-11-27", "ValidUntilUtc":"2026-11-27T14:05:00Z",
        "Origin":"DesktopTradeOrder", "ProductSymbol":"ES", "ProductExchange":"CME", "ProductCurrency":"USD",
        "PositionType":"Opening", "SetupTrade":{"OrderId":4401,"TradeId":4701,"FundId":703},
        "AssignedFundId": assigned
    })).unwrap();
    Operation::prepare(registry, &context, 101,
        "33333333-3333-3333-3333-333333333333".parse().unwrap(), candidate).unwrap()
}

fn journal(operation: &Operation, legacy: bool) -> Json {
    let mut body = operation.body.clone();
    if legacy { slots(&mut slots(&mut body)[14]).truncate(35); }
    let bytes = codec::encode(&body).unwrap();
    json!({"Schema":1,"Request":{"OperationId":operation.id.to_string(),"PortfolioId":101,"InputSha256":operation.hash},
        "WireSha256":format!("{:x}",Sha256::digest(&bytes)),"CommandWire":bytes,"Phase":2,
        "AcceptedOrders":[],"Completion":null,"Dispatched":0,"Channel":"Manual","Confirmed":true})
}

#[test]
fn fresh_candidate_round_trips_an_explicit_or_nullable_assigned_fund() {
    let registry = Registry::compiled().unwrap();
    for fund in [None, Some(703), Some(704)] {
        let op = operation(&registry, fund);
        let candidate = &op.body.as_array().unwrap()[14];
        assert_eq!(candidate.as_array().unwrap().len(), 36);
        assert_eq!(parameters::document(&registry,CANDIDATE,candidate,true).unwrap()["AssignedFundId"], json!(fund));
        assert_eq!(request_hash(&registry,&op.body).unwrap(), op.hash);
    }
}

#[test]
fn legacy_candidate_has_no_assignment_and_preserves_its_original_request_hash_and_bytes() {
    let registry = Registry::compiled().unwrap();
    let op = operation(&registry, None);
    let saved = journal(&op, true);
    let before = saved.clone();
    let wire = codec::decode(&saved["CommandWire"].as_array().unwrap().iter().map(|v|v.as_u64().unwrap() as u8).collect::<Vec<_>>()).unwrap();
    let candidate = &wire.as_array().unwrap()[14];
    assert!(parameters::document(&registry,CANDIDATE,candidate,true).unwrap()["AssignedFundId"].is_null());
    let recovered = order_submission_store::restore(&registry, &saved).unwrap();
    assert_eq!(recovered.hash, op.hash);
    assert_eq!(recovered.body, wire);
    assert_eq!(saved, before);
}

#[test]
fn assignment_changes_the_financial_hash_and_cannot_be_tampered_with_in_a_journal() {
    let registry = Registry::compiled().unwrap();
    let unassigned = operation(&registry,None);
    let assigned = operation(&registry,Some(703));
    let other = operation(&registry,Some(704));
    assert_ne!(assigned.hash, unassigned.hash);
    assert_ne!(assigned.hash, other.hash);
    let mut saved = journal(&assigned,false);
    let mut body = assigned.body.clone();
    slots(&mut slots(&mut body)[14])[35]=Value::from(704);
    let bytes=codec::encode(&body).unwrap();
    saved["CommandWire"]=json!(bytes);
    saved["WireSha256"]=format!("{:x}",Sha256::digest(&bytes)).into();
    assert!(order_submission_store::restore(&registry,&saved).is_err());
}

#[test]
fn missing_required_candidate_slots_still_fail_instead_of_defaulting_routing_facts() {
    let registry=Registry::compiled().unwrap();
    let op=operation(&registry,None);
    let mut candidate=op.body.as_array().unwrap()[14].clone();
    slots(&mut candidate).truncate(34);
    assert!(parameters::document(&registry,CANDIDATE,&candidate,true).is_err());
    let mut future=op.body.clone();
    slots(&mut slots(&mut future)[14]).resize(39,Value::Nil);
    assert!(request_hash(&registry,&future).is_err());
}

#[test]
fn csharp_wire_and_canonical_hashes_match_for_legacy_null_and_assigned_candidates() {
    let registry=Registry::compiled().unwrap();
    for name in ["legacy","null","703","704","risk","funding","invalid-risk","fractional-risk","large-risk"] {
        let bytes=std::fs::read(format!("{}/tests/fixtures/backend/assigned-fund-{name}.msgpack",env!("CARGO_MANIFEST_DIR"))).unwrap();
        let command=codec::decode(&bytes).unwrap();
        let expected=command.as_array().unwrap()[15].as_str().unwrap();
        assert_eq!(request_hash(&registry,&command).unwrap(),expected,"C# hash differs for {name}");
        let candidate=&command.as_array().unwrap()[14];
        let value=parameters::document(&registry,CANDIDATE,candidate,true).unwrap();
        assert_eq!(value["AssignedFundId"],name.parse::<i32>().map_or(Json::Null,Json::from));
    }
}

#[test]
fn appended_optional_facts_roundtrip_without_rewriting_signed_journals() {
    let registry=Registry::compiled().unwrap();
    for (name,length) in [("legacy",35),("null",36),("risk",37),("funding",38)] {
        let bytes=std::fs::read(format!("{}/tests/fixtures/backend/assigned-fund-{name}.msgpack",env!("CARGO_MANIFEST_DIR"))).unwrap();
        let wire=codec::decode(&bytes).unwrap();
        let hash=wire.as_array().unwrap()[15].as_str().unwrap();
        assert_eq!(wire.as_array().unwrap()[14].as_array().unwrap().len(),length);
        // The original C# fixtures freeze intent, not actor routing. Construct a
        // valid journal envelope while retaining the exact candidate and C# hash.
        let context=BusinessContext {value_date:chrono::NaiveDate::from_ymd_opt(2026,11,27).unwrap(),
            active_value_date:Some(chrono::NaiveDate::from_ymd_opt(2026,11,27).unwrap()),
            as_of_utc:"2026-11-27T14:00:00Z".parse().unwrap(),revision:1,market_state:2,allow_development_emulator:true};
        let candidate=wire.as_array().unwrap()[14].clone();
        let mut op=Operation::prepare(&registry,&context,101,"33333333-3333-3333-3333-333333333333".parse().unwrap(),candidate.clone()).unwrap();
        slots(&mut op.body)[16]=wire.as_array().unwrap()[16].clone();
        slots(&mut op.body)[15]=Value::from(hash);op.hash=hash.into();
        assert_eq!(request_hash(&registry,&op.body).unwrap(),hash);
        let saved=journal(&op,false);
        let before=saved.clone();
        let restored=order_submission_store::restore(&registry,&saved).unwrap();
        assert_eq!(restored.body,op.body); assert_eq!(restored.hash,hash); assert_eq!(saved,before);
        assert_eq!(restored.body.as_array().unwrap()[14],candidate);
        let doc=parameters::document(&registry,CANDIDATE,&candidate,true).unwrap();
        if length>=36 { assert_eq!(parameters::from_document(&registry,CANDIDATE,&doc).unwrap(),candidate); }
    }
}

#[test]
fn explicit_null_risk_tail_has_the_same_intent_but_retains_its_wire() {
    let registry=Registry::compiled().unwrap(); let op=operation(&registry,None);
    let mut saved=journal(&op,false); let mut body=op.body.clone();
    slots(&mut slots(&mut body)[14]).extend([Value::Nil,Value::Nil]);
    assert_eq!(request_hash(&registry,&body).unwrap(),op.hash);
    let bytes=codec::encode(&body).unwrap(); saved["CommandWire"]=json!(bytes);
    saved["WireSha256"]=format!("{:x}",Sha256::digest(&bytes)).into();
    assert_eq!(order_submission_store::restore(&registry,&saved).unwrap().body,body);
}

#[test]
fn risk_and_funding_tampering_cannot_be_hidden_by_rehashing_the_journal_bytes() {
    let registry=Registry::compiled().unwrap();
    for (name,index,member) in [("risk",36,1),("funding",37,3)] {
        let bytes=std::fs::read(format!("{}/tests/fixtures/backend/assigned-fund-{name}.msgpack",env!("CARGO_MANIFEST_DIR"))).unwrap();
        let mut body=codec::decode(&bytes).unwrap(); let original=body.as_array().unwrap()[15].as_str().unwrap().to_owned();
        slots(&mut slots(&mut slots(&mut body)[14])[index])[member]=Value::from("999");
        assert_ne!(request_hash(&registry,&body).unwrap(),original);
    }
}
