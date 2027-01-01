use ifm_ui_egui::{backend::{codec, schema::Registry}, models::strategy::WorkflowHeader};
use rmpv::Value;

fn receipt(outcome: &str) -> Value {
    let mut wire=codec::decode(include_bytes!("fixtures/backend/strategy-view.msgpack")).unwrap();
    let Value::Array(rows)=&mut wire else {panic!("Expected workflow array")};rows.resize(rows.len().max(47),Value::Nil);
    rows[6]=2.into();rows[22]=if outcome=="Accepted" {1.into()} else {7.into()};
    rows[46]="bba2fd2d-b326-4fa3-a070-37f343b1a54c".into();
    let Value::Array(risk)=&mut rows[17] else {panic!("Expected stage array")};risk.resize(risk.len().max(17),Value::Nil);
    risk[0]=2.into();risk[1]=2.into();risk[6]="EsDailySubmission".into();risk[7]=1.into();
    risk[8]=Value::Array(vec![format!("ES_DAILY.SUBMISSION.{outcome}").into()]);
    risk[15]="dff1f91c-3545-46e9-bda3-555683cc328a".into();
    risk[16]="This old tooltip says accepted; it cannot establish acceptance.".into();
    wire
}

#[test]
fn committed_submission_end_states_require_original_receipt_evidence() {
    let registry=Registry::compiled().unwrap();
    for (outcome,expected) in [("Accepted","Submission accepted"),("Refused","Submission refused"),("Unresolved","Submission unconfirmed")] {
        let wire=receipt(outcome);
        let view=WorkflowHeader::from_backend(&registry,&wire).unwrap();
        assert_eq!(view.status,"Completed");
        assert_eq!(view.stages[4].processing,"Completed");assert_eq!(view.stages[4].continuation,"Stop");
        let risk=&wire.as_array().unwrap()[17];
        let stage=ifm_ui_egui::models::strategy::STAGE;
        assert_eq!(view.row(1).unwrap().end_state,expected,"outcome={}; grant={:?}; source={:?}; version={:?}; reasons={:?}",view.outcome,
            registry.wire_field(ifm_ui_egui::models::strategy::VIEW,"ExecutionGrantId",&wire),
            registry.wire_field(stage,"SourceEventId",risk),registry.wire_field(stage,"ContinuationRuleSetVersion",risk),registry.wire_field(stage,"ContinuationReasonCodes",risk));
        let row=view.row(1).unwrap();let risk=row.actors.iter().find(|actor|actor.name=="RM").unwrap();
        assert_eq!(risk.state,if outcome=="Accepted" {"Continued"}else if outcome=="Refused" {"No Trade"}else {"Stopped"});
    }
}

#[test]
fn missing_grant_receipt_or_matching_rule_version_never_claims_acceptance() {
    let registry=Registry::compiled().unwrap();
    for fault in ["grant","receipt","version","outcome"] {
        let mut wire=receipt("Accepted");let Value::Array(rows)=&mut wire else {panic!("Expected workflow array")};
        match fault {
            "grant"=>rows[46]=Value::Nil,
            "receipt"=>array(&mut rows[17])[15]=Value::Nil,
            "version"=>array(&mut rows[17])[7]=2.into(),
            _=>rows[22]=7.into(),
        }
        let view=WorkflowHeader::from_backend(&registry,&wire).unwrap();
        assert_eq!(view.row(1).unwrap().end_state,"Submission unconfirmed");
        assert_eq!(view.row(1).unwrap().actors.iter().find(|actor|actor.name=="RM").unwrap().state,"Stopped");
    }
}

fn array(value: &mut Value) -> &mut Vec<Value> { match value {Value::Array(rows)=>rows,_=>panic!("Expected array")} }
