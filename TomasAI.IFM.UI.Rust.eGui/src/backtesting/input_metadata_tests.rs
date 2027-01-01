//! Display metadata refresh uses configuration identity, never a source-row poll.
use super::*;
use std::{net::TcpListener,sync::{Arc,atomic::{AtomicBool,Ordering}},time::Instant};

#[test]
fn external_selection_refreshes_same_revision_new_session_once_and_preserves_user_capital_and_exact_hashes(){
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();let address=listener.local_addr().unwrap();listener.set_nonblocking(true).unwrap();
    let stopped=Arc::new(AtomicBool::new(false));let stop=stopped.clone();let first=uuid::Uuid::new_v4().to_string();let second=uuid::Uuid::new_v4().to_string();
    let server=std::thread::spawn(move||{
        let(mut polls,mut input_reads,mut editor_reads)=(0,0,0);
        while !stop.load(Ordering::Relaxed){
            let(mut stream,_)=match listener.accept(){Ok(v)=>v,Err(e)if e.kind()==std::io::ErrorKind::WouldBlock=>{std::thread::sleep(Duration::from_millis(2));continue},Err(e)=>panic!("{e}")};
            stream.set_read_timeout(Some(Duration::from_secs(2))).unwrap();let mut bytes=Vec::new();let mut chunk=[0u8;2048];
            while !bytes.windows(4).any(|v|v==b"\r\n\r\n"){let count=stream.read(&mut chunk).unwrap();assert!(count>0);bytes.extend_from_slice(&chunk[..count]);assert!(bytes.len()<16384);}
            let text=String::from_utf8(bytes).unwrap();let route=text.split_whitespace().nth(1).unwrap();assert!(text.starts_with("GET "),"metadata observation must not mutate configuration");
            let value=match route{
                "/api/backtesting/status"=>{polls+=1;serde_json::json!({"mode":"Backtesting","executionProfile":"ResidentInMemory","bootstrapReady":true,"canStart":true,"preparedSessionId":if polls==1{&first}else{&second},"configurationRevision":if polls<4{1}else{2}})},
                "/api/backtesting/inputs"=>{input_reads+=1;let phase=if polls==1{1}else if polls<4{2}else{3};let hash=match phase{1=>"a",2=>"b",_=>"c"}.repeat(64);serde_json::json!([{"name":format!("Actual selected case {phase}"),"sourceManifestSha256":hash.clone(),"strategyPresetSha256":hash,"firstDate":"2026-11-04","lastDate":"2026-11-04"}])},
                "/api/backtesting/configuration/editor"=>{editor_reads+=1;serde_json::json!({"profiles":[],"trustedInputs":[],"fields":[],"canCreate":false})},
                "/api/backtesting/prepared-session"=>serde_json::json!({"selectedStrategies":[if polls==1{"MorningBull"}else{"AfternoonBullFade"}]}),
                _=>panic!("unexpected metadata route: {route}"),
            };
            let body=serde_json::to_vec(&value).unwrap();write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",body.len()).unwrap();stream.write_all(&body).unwrap();
        }
        (polls,input_reads,editor_reads)
    });
    let(send,commands)=mpsc::sync_channel(8);let(publications,receive)=mpsc::sync_channel(16);
    let worker=std::thread::spawn(move||run_control_worker(ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap(),commands,publications,||{}));
    let mut ui=Workspace::default();ui.initial_capital="123456.7800".into();let deadline=Instant::now()+Duration::from_secs(8);let mut statuses=0;let mut catalogues=0;
    while Instant::now()<deadline{
        if let Ok(publication)=receive.recv_timeout(Duration::from_millis(100)){
            match &publication{Publication::Status(..)=>statuses+=1,Publication::Inputs(..)=>catalogues+=1,_=>{}}
            ui.apply(publication);
            if statuses>=5&&catalogues==3{break;}
        }
    }
    send.send(Command::Shutdown).unwrap();worker.join().unwrap();stopped.store(true,Ordering::Relaxed);let(polls,input_reads,editor_reads)=server.join().unwrap();
    assert!(polls>=5);assert_eq!(input_reads,3,"startup, changed prepared session at same revision, and changed revision only; unchanged polls must not refetch");
    assert_eq!(editor_reads,3);assert_eq!(ui.editor.run_strategies,vec!["AfternoonBullFade"]);
    assert_eq!(ui.choices[0].name,"Actual selected case 3");assert_eq!(ui.choices[0].source_manifest_sha256,"c".repeat(64));assert_eq!(ui.choices[0].strategy_preset_sha256,"c".repeat(64));assert_eq!(ui.initial_capital,"123456.7800");
}

#[test]
fn resident_run_capital_uses_only_same_run_source_financial_observation_without_changing_draft(){
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.initial_capital="75000.00".into();ui.status.current_run=Some(RunReceipt{run_id:id.clone(),generation:2,..Default::default()});
    ui.resident.page=Some(resident::Page{run_id:id.clone(),generation:2,source_epoch:"epoch".into(),financial_view:Some(serde_json::json!({"runId":id,"sourceEpoch":"epoch","currency":"USD","initialCash":100000})),..Default::default()});
    assert_eq!(ui.resident_run_capital().unwrap(),&serde_json::json!(100000));assert_eq!(ui.initial_capital,"75000.00");
    ui.resident.page.as_mut().unwrap().financial_view.as_mut().unwrap()["runId"]=serde_json::json!(uuid::Uuid::new_v4().to_string());assert!(ui.resident_run_capital().is_none());
    ui.resident.page.as_mut().unwrap().financial_view.as_mut().unwrap()["runId"]=serde_json::json!(id);ui.resident.page.as_mut().unwrap().generation=1;assert!(ui.resident_run_capital().is_none());
}
