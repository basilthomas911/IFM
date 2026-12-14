//! Real loopback lifecycle races and scoped UI diagnostics; no Application stores/orders are used.
use super::*;
use std::{net::TcpListener, sync::{Arc, atomic::{AtomicBool, Ordering}}, time::Instant};
fn receipt(id: &str, terminal: bool) -> RunReceipt {
    RunReceipt { run_id:id.into(), generation:1, revision:if terminal {2}else{1}, stage:if terminal {"Completed"}else{"Replaying"}.into(), is_terminal:terminal, ..Default::default() }
}
fn status(id: &str, terminal: bool) -> ControlStatus {
    ControlStatus { mode:"Backtesting".into(), bootstrap_ready:true, can_start:terminal, can_stop:!terminal,
        current_run:Some(receipt(id,terminal)), active_run:(!terminal).then(||receipt(id,false)),
        worker:(!terminal).then(||WorkerEndpoint {run_id:id.into(),generation:1,base_url:"http://127.0.0.1:1".into(),capability_file:"unused-model-path".into()}), ..Default::default() }
}
fn connection(id: &str, generation: i64, source: ProjectionSource) -> ProjectionFailure {
    ProjectionFailure::request(id.into(),generation,source,ControlRequestError::ConnectionUnavailable {worker:source==ProjectionSource::LiveWorker})
}
fn output(id: &str) -> serde_json::Value { serde_json::json!({"run":{"runId":id,"generation":1}}) }
#[test]
fn terminal_transition_retires_only_obsolete_live_connection_and_keeps_historical_diagnostic() {
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();
    ui.apply(Publication::Status(1,status(&id,false)));
    ui.apply(Publication::ProjectionError(connection(&id,1,ProjectionSource::LiveWorker)));
    assert!(ui.projection_error.contains("run worker endpoint"));assert!(!ui.transport_error);
    ui.apply(Publication::Status(2,status(&id,true)));
    assert!(ui.projection_error.is_empty());assert!(ui.retired_worker_warning.is_some());
    assert!(ui.status.can_start);assert!(!ui.transport_error);
}
#[test]
fn late_live_connection_cannot_clear_or_replace_current_retained_output_failure() {
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.apply(Publication::Status(1,status(&id,true)));
    ui.apply(Publication::ProjectionError(ProjectionFailure::read(id.clone(),1,ProjectionSource::ControllerOutput,"HTTP 500: retained output unavailable".into())));
    ui.apply(Publication::ProjectionError(connection(&id,1,ProjectionSource::LiveWorker)));
    assert!(ui.projection_error.contains("retained output unavailable"));assert!(!ui.projection_error.contains("run worker endpoint"));
    assert_eq!(ui.projection_failures.len(),1);assert!(ui.retired_worker_warning.is_some());
    ui.apply(Publication::Output(id.clone(),1,output(&id)));assert!(ui.projection_error.is_empty());
}
#[test]
fn sql_and_auth_observer_failures_are_not_retired_as_expected_connections() {
    for error in ["HTTP 500: PostgresException","HTTP 401: capability rejected"] {
        let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.apply(Publication::Status(1,status(&id,false)));
        ui.apply(Publication::ProjectionError(ProjectionFailure::read(id.clone(),1,ProjectionSource::LiveWorker,error.into())));
        ui.apply(Publication::Status(2,status(&id,true)));ui.apply(Publication::Output(id.clone(),1,output(&id)));
        assert!(ui.projection_error.contains(error));assert!(ui.retired_worker_warning.is_none());
        // A queued former live success cannot erase it after the terminal state is known.
        ui.apply(Publication::Readonly(id.clone(),1,serde_json::json!({"runId":id,"generation":1})));
        assert!(ui.projection_error.contains(error));
    }
}
#[test]
fn healthy_live_read_clears_only_live_error_and_not_output_failure() {
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.apply(Publication::Status(1,status(&id,false)));
    ui.apply(Publication::ProjectionError(ProjectionFailure::read(id.clone(),1,ProjectionSource::ControllerOutput,"Output read failed".into())));
    ui.apply(Publication::ProjectionError(ProjectionFailure::read(id.clone(),1,ProjectionSource::LiveWorker,"SQL read failed".into())));
    ui.apply(Publication::Readonly(id.clone(),1,serde_json::json!({"runId":id,"generation":1})));
    assert!(ui.projection_error.contains("Output read failed"));assert!(!ui.projection_error.contains("SQL read failed"));
}
#[test]
fn obsolete_or_future_run_and_generation_failures_do_not_poison_current_view() {
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.apply(Publication::Status(1,status(&id,false)));
    ui.apply(Publication::ProjectionError(ProjectionFailure::read(id.clone(),1,ProjectionSource::ControllerOutput,"Current output issue".into())));
    ui.apply(Publication::ProjectionError(connection(&uuid::Uuid::new_v4().to_string(),1,ProjectionSource::LiveWorker)));
    ui.apply(Publication::ProjectionError(connection(&id,2,ProjectionSource::ControllerOutput)));
    assert_eq!(ui.projection_failures.len(),1);assert!(ui.projection_error.contains("Current output issue"));assert!(ui.retired_worker_warning.is_none());
}
#[test]
fn observer_retirement_does_not_clear_current_controller_failure_or_relax_start_guard() {
    let id=uuid::Uuid::new_v4().to_string();let mut ui=Workspace::default();ui.apply(Publication::Status(1,status(&id,true)));
    ui.apply(Publication::Error("Current controller connection failed".into()));
    ui.apply(Publication::ProjectionError(connection(&id,1,ProjectionSource::LiveWorker)));
    assert!(ui.transport_error);assert_eq!(ui.error,"Current controller connection failed");assert!(!ui.status.can_start);
    ui.apply(Publication::Status(2,status(&id,true)));assert!(!ui.transport_error);assert!(ui.status.can_start);
    assert!(ui.initial_capital.is_empty(),"Recovery never inserts or defaults user capital");
}
#[test]
fn bounded_pending_display_keeps_both_projection_source_categories() {
    let (send,receive)=mpsc::sync_channel(1);let mut publish=delivery::NonblockingPublications::new(send);
    publish.send(Publication::Error("occupy display slot".into())).unwrap();
    publish.send(Publication::ProjectionError(ProjectionFailure::read("r".into(),1,ProjectionSource::ControllerOutput,"output".into()))).unwrap();
    publish.send(Publication::ProjectionError(ProjectionFailure::read("r".into(),1,ProjectionSource::LiveWorker,"worker".into()))).unwrap();
    assert_eq!(publish.pending_count(),2);receive.recv().unwrap();publish.flush().unwrap();
    assert!(matches!(receive.recv().unwrap(),Publication::ProjectionError(f) if f.source==ProjectionSource::ControllerOutput));
    publish.flush().unwrap();assert!(matches!(receive.recv().unwrap(),Publication::ProjectionError(f) if f.source==ProjectionSource::LiveWorker));
}
fn serve(listener: TcpListener, id: String, endpoint: Option<WorkerEndpoint>, stopped: Arc<AtomicBool>) -> std::thread::JoinHandle<Vec<String>> {
    listener.set_nonblocking(true).unwrap();std::thread::spawn(move||{
        let mut routes=Vec::new();let mut polls=0;
        while !stopped.load(Ordering::Relaxed) {
            let (mut stream,_)=match listener.accept(){Ok(value)=>value,Err(error) if error.kind()==std::io::ErrorKind::WouldBlock=>{std::thread::sleep(Duration::from_millis(2));continue},Err(error)=>panic!("{error}")};
            stream.set_read_timeout(Some(Duration::from_secs(2))).unwrap();let mut bytes=Vec::new();let mut chunk=[0;2048];
            while !bytes.windows(4).any(|part|part==b"\r\n\r\n"){let count=stream.read(&mut chunk).unwrap();assert!(count>0);bytes.extend_from_slice(&chunk[..count]);assert!(bytes.len()<16384);}
            let request=String::from_utf8(bytes).unwrap();let route=request.split_whitespace().nth(1).unwrap().to_owned();routes.push(route.clone());
            let (code,body)=if route=="/api/backtesting/status" {
                polls+=1;let terminal=endpoint.is_none()||polls>1;
                let worker=if polls<=2 {endpoint.as_ref().map(|e|serde_json::json!({"runId":e.run_id,"generation":1,"baseUrl":e.base_url,"capabilityFile":e.capability_file}))}else{None};
                (200,serde_json::json!({"mode":"Backtesting","bootstrapReady":true,"canStart":terminal,"canStop":!terminal,"currentRun":{"runId":id,"generation":1,"revision":if terminal{2}else{1},"stage":if terminal{"Completed"}else{"Replaying"},"isTerminal":terminal},"activeRun":if terminal{serde_json::Value::Null}else{serde_json::json!({"runId":id,"generation":1,"stage":"Replaying"})},"worker":worker}))
            }else if route=="/api/backtesting/inputs" {
                (200,serde_json::json!([{"name":"Qualified offline test input","sourceManifestSha256":"a".repeat(64),"strategyPresetSha256":"b".repeat(64),"firstDate":"2026-11-04","lastDate":"2026-11-04"}]))
            }else if route.ends_with("/output") {(200,output(&id))}
            else {(503,serde_json::json!({"code":"BACKTEST.CHARTS.NO_COVERAGE"}))};
            let body=serde_json::to_vec(&body).unwrap();write!(stream,"HTTP/1.1 {code} Result\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",body.len()).unwrap();stream.write_all(&body).unwrap();
        }
        routes
    })
}
#[test]
fn real_loopback_worker_exit_race_recovers_terminal_ready_without_controller_outage() {
    let id=uuid::Uuid::new_v4().to_string();let worker_listener=TcpListener::bind("127.0.0.1:0").unwrap();let dead=worker_listener.local_addr().unwrap();drop(worker_listener);
    let token=std::env::temp_dir().join(format!("ifm-observer-race-{}.token",uuid::Uuid::new_v4()));std::fs::write(&token,"a".repeat(64)).unwrap();
    let endpoint=WorkerEndpoint{run_id:id.clone(),generation:1,base_url:format!("http://{dead}"),capability_file:token.to_string_lossy().into()};
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();let address=listener.local_addr().unwrap();let stopped=Arc::new(AtomicBool::new(false));let server=serve(listener,id.clone(),Some(endpoint),stopped.clone());
    let (send,commands)=mpsc::sync_channel(8);let (publications,receive)=mpsc::sync_channel(1);
    let worker=std::thread::spawn(move||run_control_worker(ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap(),commands,publications,||{}));
    let mut ui=Workspace::default();ui.start_date="2026-11-04".into();ui.initial_capital="50000".into();let mut faults=0;let deadline=Instant::now()+Duration::from_secs(6);
    while Instant::now()<deadline {
        if let Ok(publication)=receive.recv_timeout(Duration::from_millis(30)) {
            if let Publication::ProjectionError(failure)=&publication {if failure.source==ProjectionSource::LiveWorker {faults+=1;assert_eq!(failure.kind,ProjectionFailureKind::ConnectionUnavailable);}}
            ui.apply(publication);
            if ui.status.can_start&&ui.status.worker.is_none()&&ui.retired_worker_warning.is_some(){break;}
        }
    }
    send.send(Command::Shutdown).unwrap();worker.join().unwrap();stopped.store(true,Ordering::Relaxed);let routes=server.join().unwrap();std::fs::remove_file(token).unwrap();
    assert!(ui.status.can_start);assert!(ui.status.current_run.as_ref().unwrap().is_terminal);assert!(!ui.transport_error);assert!(ui.error.is_empty());assert!(ui.projection_error.is_empty());assert!(ui.retired_worker_warning.is_some());
    assert_eq!(faults,1,"Known terminal status with a stale worker descriptor must use retained reads");assert_eq!(ui.initial_capital,"50000");assert!(!ui.choices.is_empty());assert!(routes.iter().any(|route|route.contains("/charts")));
}
#[test]
fn same_frozen_controller_client_recovers_after_real_tcp_unavailability() {
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();let address=listener.local_addr().unwrap();drop(listener);
    let (send,commands)=mpsc::sync_channel(8);let (publications,receive)=mpsc::sync_channel(1);
    let worker=std::thread::spawn(move||run_control_worker(ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap(),commands,publications,||{}));
    let mut ui=Workspace::default();let initial=receive.recv_timeout(Duration::from_secs(3)).unwrap();assert!(matches!(initial,Publication::Error(_)));ui.apply(initial);assert!(ui.transport_error);assert!(!ui.status.can_start);
    let stopped=Arc::new(AtomicBool::new(false));let server=serve(TcpListener::bind(address).unwrap(),uuid::Uuid::new_v4().to_string(),None,stopped.clone());let deadline=Instant::now()+Duration::from_secs(4);
    while Instant::now()<deadline {if let Ok(value)=receive.recv_timeout(Duration::from_millis(30)){ui.apply(value);if ui.status.can_start&&!ui.transport_error{break;}}}
    send.send(Command::Shutdown).unwrap();worker.join().unwrap();stopped.store(true,Ordering::Relaxed);server.join().unwrap();
    assert!(ui.status.can_start);assert!(!ui.transport_error);assert!(ui.error.is_empty());
}
