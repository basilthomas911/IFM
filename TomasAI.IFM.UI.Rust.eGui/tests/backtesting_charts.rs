use ifm_ui_egui::backtesting::{charts::{ChartCache,route,MAX_POINTS},delivery::{NonblockingPublications,PollCadence,POLL_INTERVAL},Publication,ControlStatus};
use std::{sync::mpsc,time::{Duration,Instant}};
fn page(run:&str,revision:i64,date:&str,points:serde_json::Value)->serde_json::Value{
    serde_json::json!({"runId":run,"generation":1,"revision":revision,"valueDate":date,"logicalUtc":"2026-11-04T15:00:00Z",
        "charts":{"ES":{"start":1,"end":100000,"series":[{"name":"Original ES","color":"Yellow","points":points}]}},
        "financial":{"cashUsd":"50000.12","drawdownUsd":"125.25"},"calendar":[],"noCoverage":{"VX":"archive unavailable"},
        "history":{"nextCursor":"opaque+/=","hasMore":true}})
}
fn observer_page(revision:i64,attempts:u64,failure:bool,points:serde_json::Value)->serde_json::Value{
    let mut value=page("run",revision,"2026-11-04",points);
    value["workerGeneration"]=serde_json::json!("worker-a");value["sessionEpoch"]=serde_json::json!("session-a");
    value["metrics"]=serde_json::json!({"attempts":attempts,"publishedRevisions":revision,"readFailures":699,
        "sourceRows":0,"historyPointCount":0,"reading":true,"lastFailureCode":if failure{Some("BACKTEST.CHARTS.READ_FAILED.PostgresException")}else{None}});
    if failure{value["noCoverage"]["observerRead"]=serde_json::json!("BACKTEST.CHARTS.READ_FAILED.PostgresException");}
    value
}
#[test]
fn revision_zero_actual_shape_failure_is_visible_before_any_points_and_clears_on_healthy_read(){
    use egui_kittest::{Harness,kittest::Queryable};
    let mut cache=ChartCache::default();cache.bind("run",1);
    let mut failure=observer_page(0,700,true,serde_json::json!([]));failure["charts"]=serde_json::json!({});
    cache.merge(failure).unwrap();assert_eq!(cache.page.as_ref().unwrap().observer_failures(),699);
    let mut harness=Harness::new_state(|ctx,state:&mut ChartCache|{eframe::egui::CentralPanel::default().show(ctx,|ui|{state.draw(ui);});},cache);
    harness.set_size(eframe::egui::vec2(1100.,1000.));harness.run();
    assert!(harness.query_by_label("Chart observer read failed: BACKTEST.CHARTS.READ_FAILED.PostgresException. Replay continues independently; last-good chart points are retained.").is_some());
    harness.state_mut().merge(observer_page(1,701,false,serde_json::json!([[1,7400.25]]))).unwrap();harness.run();
    assert!(harness.state().page.as_ref().unwrap().observer_failure().is_none());
    assert!(harness.query_by_label("Observer reads: 701 attempts • 699 historical failures").is_some());
    assert!(harness.query_by_label("Chart observer read failed: BACKTEST.CHARTS.READ_FAILED.PostgresException. Replay continues independently; last-good chart points are retained.").is_none());
}
#[test]
fn metadata_only_failure_and_recovery_preserve_good_points_but_fence_old_attempts_and_epochs(){
    let mut cache=ChartCache::default();cache.bind("run",1);
    cache.merge(observer_page(9,1,false,serde_json::json!([[1,7400.25]]))).unwrap();
    let mut failure=observer_page(0,2,true,serde_json::json!([]));failure["charts"]=serde_json::json!({});cache.merge(failure.clone()).unwrap();
    assert_eq!(cache.page.as_ref().unwrap().revision,9);assert!(cache.page.as_ref().unwrap().observer_failure().is_some());
    assert_eq!(cache.page.as_ref().unwrap().charts["ES"].series[0].points,vec![[1.,7400.25]]);
    let mut healthy=observer_page(0,3,false,serde_json::json!([]));healthy["charts"]=serde_json::json!({});cache.merge(healthy).unwrap();
    assert!(cache.page.as_ref().unwrap().observer_failure().is_none());assert_eq!(cache.page.as_ref().unwrap().observer_failures(),699);
    cache.merge(failure.clone()).unwrap();assert!(cache.page.as_ref().unwrap().observer_failure().is_none());
    failure["sessionEpoch"]=serde_json::json!("retired-session");assert!(cache.merge(failure).is_err());
    cache.bind("new",2);assert!(cache.page.is_none());
}
#[test]
fn chart_errors_and_pending_pages_are_scoped_to_current_run_and_requested_date(){
    use ifm_ui_egui::backtesting::{RunReceipt,Workspace};
    let mut workspace=Workspace::default();workspace.apply(Publication::Status(1,ControlStatus{mode:"Backtesting".into(),current_run:Some(RunReceipt{run_id:"run".into(),generation:1,..Default::default()}),..Default::default()}));
    workspace.apply(Publication::ChartError("old".into(),1,None,"old error".into()));assert!(workspace.chart_error.is_empty());
    workspace.apply(Publication::ChartError("run".into(),1,None,"current error".into()));assert_eq!(workspace.chart_error,"current error");
    workspace.charts.selected_date="2026-11-05".into();
    workspace.apply(Publication::ChartError("run".into(),1,None,"old latest-date request".into()));assert_eq!(workspace.chart_error,"current error");
    let snapshot=std::sync::Arc::new(ifm_ui_egui::backtesting::charts::bound_page(serde_json::from_value(observer_page(0,700,true,serde_json::json!([]))).unwrap()).unwrap());
    workspace.apply(Publication::Charts("run".into(),1,None,snapshot));assert!(workspace.charts.page.is_none());
    workspace.apply(Publication::ChartError("run".into(),2,Some("2026-11-05".into()),"foreign generation".into()));assert_eq!(workspace.chart_error,"current error");
    workspace.apply(Publication::Status(2,ControlStatus{mode:"Backtesting".into(),current_run:Some(RunReceipt{run_id:"new".into(),generation:2,..Default::default()}),..Default::default()}));assert!(workspace.chart_error.is_empty());
}
#[test]
fn financial_observation_caption_preserves_its_independent_actual_timestamp_and_market_cutoff(){
    use egui_kittest::{Harness,kittest::Queryable};
    let mut cache=ChartCache::default();cache.bind("run",1);cache.selected_tab=2;
    let mut value=page("run",1,"2026-11-04",serde_json::json!([]));
    value["financial"]=serde_json::json!({"asOfUtc":"2026-11-04T15:00:01.1234567Z","revision":12,
        "marketHistoryThroughUtc":"2026-11-04T15:00:00Z","cashUsd":50000.12,"netPnlUsd":0,
        "currentSession":{"runId":"run","generation":1,"valueDate":"2026-11-04","logicalUtc":"2026-11-04T15:00:01.1234567Z"}});
    cache.merge(value).unwrap();
    let mut harness=Harness::new_state(|ctx,state:&mut ChartCache|{eframe::egui::CentralPanel::default().show(ctx,|ui|{state.draw(ui);});},cache);
    harness.set_size(eframe::egui::vec2(1200.,1100.));harness.run();
    let caption="Financial observed 2026-11-04T15:00:01.1234567Z, ledger revision 12; market history through 2026-11-04T15:00:00Z. Independent observations.";
    assert!(harness.query_by_label(caption).is_some());
    assert_eq!(harness.state().page.as_ref().unwrap().financial.as_ref().unwrap()["cashUsd"],50000.12);
    harness.get_by_label("Positions / reserves").click();harness.run();assert!(harness.query_by_label(caption).is_some());
}
#[test]
fn latest_delivery_never_blocks_a_paused_ui_and_coalesces_snapshots(){
    let(sender,receiver)=mpsc::sync_channel(1);let mut display=NonblockingPublications::new(sender);
    let started=Instant::now();
    for sequence in 1..=10000{display.send(Publication::Status(sequence,ControlStatus::default())).unwrap();}
    assert!(started.elapsed()<Duration::from_secs(1));assert_eq!(display.pending_count(),1);
    assert!(matches!(receiver.recv().unwrap(),Publication::Status(1,_)));
    display.flush().unwrap();assert!(matches!(receiver.recv().unwrap(),Publication::Status(10000,_)));
    drop(receiver);assert!(display.send(Publication::Error("disconnected".into())).is_err());
}
#[test]
fn commands_cannot_shorten_the_one_second_physical_poll_interval(){
    let now=Instant::now();let mut cadence=PollCadence::new(now);assert!(cadence.take(now));
    for ms in 0..1000{assert!(!cadence.take(now+Duration::from_millis(ms)));}
    assert!(cadence.take(now+POLL_INTERVAL));assert!(!cadence.take(now+POLL_INTERVAL));
    assert_eq!(cadence.remaining(now+POLL_INTERVAL),POLL_INTERVAL);
}
#[test]
fn actual_loopback_observer_with_paused_ui_and_command_burst_stays_at_one_second(){
    use std::{io::{Read,Write},net::TcpListener,sync::{Arc,atomic::{AtomicBool,Ordering}}};
    use ifm_ui_egui::backtesting::{ControlClient,Command,run_control_worker};
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();listener.set_nonblocking(true).unwrap();let address=listener.local_addr().unwrap();
    let stopped=Arc::new(AtomicBool::new(false));let end=stopped.clone();
    let server=std::thread::spawn(move||{let mut observations=Vec::new();while !end.load(Ordering::Relaxed){
        match listener.accept(){Ok((mut stream,_))=>{stream.set_read_timeout(Some(Duration::from_secs(2))).unwrap();let mut bytes=[0;4096];let count=stream.read(&mut bytes).unwrap();
            assert!(String::from_utf8_lossy(&bytes[..count]).starts_with("GET /api/backtesting/status "));observations.push(Instant::now());
            let body=r#"{"mode":"Backtesting","bootstrapReady":false}"#;write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",body.len(),body).unwrap();},
            Err(error)if error.kind()==std::io::ErrorKind::WouldBlock=>std::thread::sleep(Duration::from_millis(2)),Err(error)=>panic!("{error}")}}
        observations});
    let(command_tx,commands)=mpsc::sync_channel(64);let(publications,paused_ui)=mpsc::sync_channel(1);
    let worker=std::thread::spawn(move||run_control_worker(ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap(),commands,publications,||{}));
    for _ in 0..40{command_tx.send(Command::MoreStrategy).unwrap();}
    std::thread::sleep(Duration::from_millis(2250));command_tx.send(Command::Shutdown).unwrap();worker.join().unwrap();
    stopped.store(true,Ordering::Relaxed);let times=server.join().unwrap();drop(paused_ui);
    assert!((2..=3).contains(&times.len()),"{} polls",times.len());
    assert!(times.windows(2).all(|pair|pair[1].duration_since(pair[0])>=Duration::from_millis(900)));
}
#[test]
fn fast_status_cannot_starve_revision_zero_chart_diagnostics_in_the_one_slot_display(){
    use std::{io::{Read,Write},net::TcpListener,sync::{Arc,atomic::{AtomicBool,Ordering}}};
    use ifm_ui_egui::backtesting::{ControlClient,Command,run_control_worker};
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();listener.set_nonblocking(true).unwrap();let address=listener.local_addr().unwrap();
    let run=uuid::Uuid::new_v4().to_string();let token=std::env::temp_dir().join(format!("ifm-chart-diagnostic-{}.token",uuid::Uuid::new_v4()));std::fs::write(&token,"a".repeat(64)).unwrap();
    let stopped=Arc::new(AtomicBool::new(false));let end=stopped.clone();let endpoint=format!("http://localhost:{}",address.port());
    let mut failure=observer_page(0,700,true,serde_json::json!([]));failure["runId"]=serde_json::json!(run);failure["charts"]=serde_json::json!({});
    let server=std::thread::spawn(move||{let mut charts=Vec::new();while !end.load(Ordering::Relaxed){match listener.accept(){
        Ok((mut stream,_))=>{stream.set_read_timeout(Some(Duration::from_secs(2))).unwrap();let mut bytes=[0;4096];let count=stream.read(&mut bytes).unwrap();let request=String::from_utf8_lossy(&bytes[..count]);
            let route=request.split_whitespace().nth(1).unwrap();let body=if route=="/api/backtesting/status"{serde_json::json!({"mode":"Backtesting","bootstrapReady":true,"currentRun":{"runId":run,"generation":1,"revision":1,"stage":"Replaying"},"worker":{"runId":run,"generation":1,"baseUrl":endpoint,"capabilityFile":token}})}
            else if route=="/api/backtesting/inputs"{serde_json::json!([])}
            else if route.starts_with("/api/backtesting/run/charts?"){charts.push(Instant::now());failure.clone()}
            else if route.split('?').next()==Some("/api/backtesting/run/publications"){serde_json::json!({"runId":run,"generation":1,"snapshot":{"rows":[],"signals":[]}})}
            else{serde_json::json!({"run":{"runId":run,"generation":1}})};
            let body=body.to_string();write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",body.len(),body).unwrap();},
        Err(error)if error.kind()==std::io::ErrorKind::WouldBlock=>std::thread::sleep(Duration::from_millis(1)),Err(error)=>panic!("{error}")}}
        std::fs::remove_file(token).unwrap();charts});
    let(command_tx,commands)=mpsc::sync_channel(4);let(publications,display)=mpsc::sync_channel(1);
    let worker=std::thread::spawn(move||run_control_worker(ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap(),commands,publications,||{}));
    let started=Instant::now();let mut first_chart=None;let mut readonly=false;
    while started.elapsed()<Duration::from_millis(2250){while let Ok(publication)=display.try_recv(){match publication{
        Publication::Charts(_,_,_,page)=>{if first_chart.is_none(){first_chart=Some(started.elapsed());}assert!(page.observer_failure().is_some());assert_eq!(page.revision,0);},
        Publication::Readonly(_,_,_)=>readonly=true,_=>{}}}
        std::thread::sleep(Duration::from_millis(16));}
    command_tx.send(Command::Shutdown).unwrap();worker.join().unwrap();stopped.store(true,Ordering::Relaxed);let times=server.join().unwrap();
    assert!(first_chart.is_some_and(|elapsed|elapsed<Duration::from_millis(900)),"chart diagnostics starved: {first_chart:?}");
    assert!(readonly,"localhost discovery must also deliver the normal read-only publication");
    assert!((2..=3).contains(&times.len()));assert!(times.windows(2).all(|pair|pair[1].duration_since(pair[0])>=Duration::from_millis(900)));
}
#[test]
fn charts_preserve_original_values_revision_fences_and_session_separation(){
    let mut cache=ChartCache::default();cache.bind("run",1);
    cache.merge(page("run",1,"2026-11-04",serde_json::json!([[1,7400.25],[2,7401.0]]))).unwrap();
    cache.merge(page("run",2,"2026-11-04",serde_json::json!([[2,7401.25],[3,7402.0]]))).unwrap();
    assert_eq!(cache.page.as_ref().unwrap().charts["ES"].series[0].points,vec![[1.,7400.25],[2.,7401.25],[3.,7402.]]);
    cache.merge(page("run",1,"2026-11-04",serde_json::json!([[4,1]]))).unwrap();
    assert_eq!(cache.page.as_ref().unwrap().revision,2);
    assert!(cache.merge(page("foreign",99,"2026-11-04",serde_json::json!([]))).is_err());
    cache.merge(page("run",3,"2026-11-05",serde_json::json!([[5,7410.0]]))).unwrap();
    assert_eq!(cache.page.as_ref().unwrap().charts["ES"].series[0].points,vec![[5.,7410.]]);
    cache.bind("new",2);assert!(cache.page.is_none());
}
#[test]
fn historical_cache_is_bounded_and_cursor_is_encoded_without_invented_data(){
    let mut cache=ChartCache::default();cache.bind("run",1);
    for revision in 0..6{
        let points:Vec<_>=(revision*4096..(revision+1)*4096).map(|index|[index as f64,7400.25]).collect();
        cache.merge(page("run",revision,"2026-11-04",serde_json::to_value(points).unwrap())).unwrap();
    }
    assert_eq!(cache.page.as_ref().unwrap().charts["ES"].series[0].points.len(),MAX_POINTS);assert!(cache.truncated);
    assert_eq!(route(cache.cursor(),Some("2026-11-04")).unwrap(),"/api/backtesting/run/charts?limit=2048&after=opaque%2B%2F%3D&valueDate=2026-11-04");
    assert!(route(None,Some("2026-99-04")).is_err());
    assert!(route(Some(&"a".repeat(2049)),None).is_err());
}
#[test]
fn actual_egui_frames_render_published_charts_and_report_display_cost(){
    let mut cache=ChartCache::default();cache.bind("run",1);
    let points:Vec<_>=(0..2048).map(|index|[1793800000.+index as f64,7400.+(index%17)as f64*0.25]).collect();
    let mut published=page("run",1,"2026-11-04",serde_json::to_value(points).unwrap());
    published["charts"]["ES"]["start"]=serde_json::json!(1793800000.);published["charts"]["ES"]["end"]=serde_json::json!(1793802048.);
    cache.merge(published).unwrap();
    let context=eframe::egui::Context::default();
    for _ in 0..50{let input=eframe::egui::RawInput{screen_rect:Some(eframe::egui::Rect::from_min_size(eframe::egui::Pos2::ZERO,eframe::egui::vec2(1200.,900.))),..Default::default()};
        let output=context.run(input,|ctx|{eframe::egui::CentralPanel::default().show(ctx,|ui|{assert!(cache.draw(ui).is_none());});});assert!(!output.shapes.is_empty());}
    assert_eq!(cache.render_frames,50);
    println!("CHART_RENDER_FIXTURE frames={} points=2048 total_us={} max_us={} source=synthetic_display_fixture_no_historical_claim",cache.render_frames,cache.render_total_micros,cache.render_max_micros);
}
#[test]
fn read_only_tabs_render_backend_indicators_financials_and_calendar_without_an_intent(){
    use egui_kittest::{Harness,kittest::Queryable};
    let mut cache=ChartCache::default();cache.bind("run",1);let mut value=page("run",1,"2026-11-04",serde_json::json!([[1,7400.25]]));
    value["charts"]["atr"]=serde_json::json!({"status":"Original ATR projection","start":1,"end":2,"series":[{"name":"ATR14","color":"#61afef","points":[[1,17.41]]}]});
    value["calendar"]=serde_json::json!([{"event":"Recorded calendar fixture","actual":"2.5"}]);
    value["financial"]["heldReserve"]=serde_json::json!(1200.50);cache.merge(value).unwrap();
    let mut harness=Harness::new_state(|ctx,state:&mut ChartCache|{eframe::egui::CentralPanel::default().show(ctx,|ui|{assert!(state.draw(ui).is_none());});},cache);
    harness.set_size(eframe::egui::vec2(1100.,900.));harness.run();
    harness.get_by_label("Indicators").click();harness.run();assert_eq!(harness.state().selected_tab,1);
    assert!(harness.query_by_label("Original ATR projection").is_some());
    harness.get_by_label("Positions / reserves").click();harness.run();assert!(harness.query_by_label("heldReserve").is_some());
    harness.get_by_label("Calendar").click();harness.run();assert!(harness.query_by_label("Recorded calendar fixture").is_some());
}
#[test]
fn terminal_history_uses_controller_capability_and_exact_generation_without_a_worker(){
    use std::{io::{Read,Write},net::TcpListener};
    use ifm_ui_egui::backtesting::{ControlClient,RunReceipt,Workspace,charts::retained_route};
    let id="5cba2af3-03c3-4fde-933d-879e747c57b1";
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();let address=listener.local_addr().unwrap();
    let server=std::thread::spawn(move||{let(mut stream,_)=listener.accept().unwrap();stream.set_read_timeout(Some(Duration::from_secs(2))).unwrap();
        let mut bytes=[0;4096];let count=stream.read(&mut bytes).unwrap();let headers=String::from_utf8_lossy(&bytes[..count]);
        assert!(headers.starts_with(&format!("GET /api/backtesting/runs/{id}/charts?limit=2048&valueDate=2026-11-04 ")));
        assert!(headers.contains(&format!("X-IFM-Backtesting-Run: {id}\r\n")));assert!(headers.contains("X-IFM-Backtesting-Generation: 1\r\n"));
        let value=page(id,9,"2026-11-04",serde_json::json!([[1,7400.25]]));let body=value.to_string();
        write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",body.len(),body).unwrap();});
    let scoped=ControlClient::new(&format!("http://{address}"),"a".repeat(64)).unwrap().for_retained(id,1).unwrap();
    assert!(scoped.request("POST","/api/backtesting/start",None).is_err());
    assert!(scoped.request("GET","/api/backtesting/runs/foreign/charts",None).is_err());
    let value=scoped.request("GET",&retained_route(id,None,Some("2026-11-04")).unwrap(),None).unwrap();server.join().unwrap();
    let mut workspace=Workspace::default();workspace.apply(Publication::Status(1,ControlStatus{mode:"Backtesting".into(),current_run:Some(RunReceipt{run_id:id.into(),generation:1,is_terminal:true,stage:"Completed".into(),..Default::default()}),..Default::default()}));
    let snapshot=std::sync::Arc::new(ifm_ui_egui::backtesting::charts::bound_page(serde_json::from_value(value).unwrap()).unwrap());
    workspace.apply(Publication::ChartError(id.into(),1,None,"Earlier unavailable archive".into()));workspace.apply(Publication::Charts(id.into(),1,None,snapshot));
    assert!(workspace.status.worker.is_none());assert!(workspace.charts.page.is_some());assert!(workspace.chart_error.is_empty());
    workspace.apply(Publication::Status(2,workspace.status.clone()));assert!(workspace.charts.page.is_some());
}
#[test]
fn merged_chart_keys_series_and_points_remain_globally_bounded_and_fair(){
    use ifm_ui_egui::backtesting::charts::{MAX_CHARTS,MAX_SERIES,MAX_TOTAL_POINTS,MAX_PLOT_BYTES};
    let mut cache=ChartCache::default();cache.bind("run",1);
    for revision in 0..3{
        let mut value=page("run",revision,"2026-11-04",serde_json::json!([]));
        let charts:serde_json::Map<_,_>=(0..16).map(|i|(format!("price-{}",revision*16+i),serde_json::json!({"series":[{"name":"Original","points":[[1,7400.25]]}]}))).collect();
        value["charts"]=serde_json::Value::Object(charts);cache.merge(value).unwrap();
        let page=cache.page.as_ref().unwrap();assert!(page.charts.len()<=MAX_CHARTS);assert!(page.retention.retained_series<=MAX_SERIES);
        assert!(page.retention.retained_points<=MAX_TOTAL_POINTS);assert!(page.retention.plot_bytes<=MAX_PLOT_BYTES);
    }
    assert!(cache.page.as_ref().unwrap().retention.omitted_charts>0);
    let mut value=page("run",4,"2026-11-04",serde_json::json!([]));let mut charts=serde_json::Map::new();
    for(name,count)in[("price",1),("iti",3),("vwap",2),("ema",4),("atr",1),("adx",3),("cash",1),("pnl",3)]{
        let series:Vec<_>=(0..count).map(|i|serde_json::json!({"name":format!("Original {i}"),"points":(0..MAX_POINTS).map(|x|[x as f64,7400.25]).collect::<Vec<_>>()})).collect();
        charts.insert(name.into(),serde_json::json!({"series":series}));
    }
    value["charts"]=serde_json::Value::Object(charts);cache.merge(value).unwrap();let retained=cache.page.as_ref().unwrap();
    for name in ["price","iti","vwap","ema","atr","adx","cash","pnl"]{assert!(retained.charts.contains_key(name));assert!(retained.charts[name].series.iter().all(|s|!s.points.is_empty()));}
    assert_eq!(retained.charts["ema"].series.len(),4);assert!(retained.retention.retained_points<=MAX_TOTAL_POINTS);assert!(retained.retention.omitted_plot_points>0);
    let old=cache.page.clone();let mut invalid=page("run",5,"2026-11-04",serde_json::json!([]));invalid["outlook"]=serde_json::json!("x".repeat(300000));
    assert!(cache.merge(invalid).is_err());assert!(std::sync::Arc::ptr_eq(old.as_ref().unwrap(),cache.page.as_ref().unwrap()));
}
#[test]
fn large_paused_display_retains_one_shared_pending_snapshot_and_reset_fences_it(){
    use ifm_ui_egui::backtesting::{charts::bound_page,delivery::DISPLAY_QUEUE_CAPACITY};use std::sync::Arc;
    let page:ifm_ui_egui::backtesting::charts::ChartPage=serde_json::from_value(page("run",1,"2026-11-04",serde_json::to_value((0..MAX_POINTS).map(|x|[x as f64,7400.25]).collect::<Vec<_>>()).unwrap())).unwrap();
    let first=Arc::new(bound_page(page.clone()).unwrap());let mut next=page.clone();next.revision=2;let second=Arc::new(bound_page(next).unwrap());
    let mut last=page;last.revision=3;let latest=Arc::new(bound_page(last).unwrap());let(sender,receiver)=mpsc::sync_channel(DISPLAY_QUEUE_CAPACITY);let mut delivery=NonblockingPublications::new(sender);
    delivery.send(Publication::Charts("run".into(),1,None,first.clone())).unwrap();delivery.send(Publication::Charts("run".into(),1,None,second.clone())).unwrap();delivery.send(Publication::Charts("run".into(),1,None,latest.clone())).unwrap();
    assert_eq!(delivery.pending_count(),1);let Publication::Charts(_,_,_,queued)=receiver.recv().unwrap()else{panic!()};assert!(Arc::ptr_eq(&queued,&first));
    delivery.flush().unwrap();let Publication::Charts(_,_,_,pending)=receiver.recv().unwrap()else{panic!()};assert!(Arc::ptr_eq(&pending,&latest));assert!(receiver.try_recv().is_err());
    let mut display=ChartCache::default();display.bind("run",1);display.apply_snapshot(pending.clone()).unwrap();assert!(Arc::ptr_eq(display.page.as_ref().unwrap(),&latest));
    display.bind("fresh",2);assert!(display.page.is_none());assert!(display.apply_snapshot(pending).is_err());
}
