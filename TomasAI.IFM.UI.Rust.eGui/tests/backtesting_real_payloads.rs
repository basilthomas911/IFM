//! Original complete v11 read-only responses, not synthetic market fixtures.
use ifm_ui_egui::backtesting::{charts::{ChartCache,ChartPage,MAX_SERIES,MAX_TOTAL_POINTS},observation::{ObservationCache,decode_shell_publication},ControlClient,WorkerEndpoint};
use serde_json::Value;
const PUBLICATIONS:&str=include_str!("../../test-support/BacktestingUi/genuine-64c4-original-live-publications-v1.json");
const CHARTS:&str=include_str!("../../test-support/BacktestingUi/genuine-64c4-original-live-charts-v1.json");
const RETAINED_D866:[&str;2]=[
    include_str!("../../test-support/BacktestingUi/genuine-d866-retained-charts-page-001-v1.json"),
    include_str!("../../test-support/BacktestingUi/genuine-d866-retained-charts-page-002-v1.json")];

#[test]
fn original_retained_pages_decode_merge_and_render_numeric_financial_enums_without_losing_values(){
    let mut cache=ChartCache::default();cache.bind("d86644b9-c780-ccf6-74dc-deb0396a7632",1);
    let mut total=0;
    for (index,raw) in RETAINED_D866.iter().enumerate(){
        let value:Value=serde_json::from_str(raw).unwrap();
        let page:ChartPage=serde_json::from_str(raw).unwrap();
        assert_eq!(page.run_id,"d86644b9-c780-ccf6-74dc-deb0396a7632");
        assert_eq!(page.worker_generation,"e748b7ed-5754-83fa-904a-dbe9c23981d8");
        assert_eq!(page.value_date,"2026-11-04");assert_eq!(page.revision,428);
        let count:usize=page.charts.values().flat_map(|chart|&chart.series).map(|series|series.points.len()).sum();
        assert_eq!(count,[2048,1441][index]);total+=count;
        let financial=page.financial.as_ref().unwrap();
        assert_eq!(financial["capacityScopes"][0]["scopeKind"],3);
        assert_eq!(financial["capacityScopes"][0]["measure"],1);
        assert_eq!(financial["capacityScopes"][0]["unit"],1);
        assert_eq!(financial["cashUsd"],50373.0);assert_eq!(financial["netPnlUsd"],373.0);
        assert_eq!(financial["feesUsd"],2.0);assert_eq!(financial["openPositions"],0);
        assert_eq!(serde_json::to_value(&page).unwrap()["financial"],value["financial"]);
        cache.merge(value).unwrap();
    }
    let page=cache.page.as_ref().unwrap();assert_eq!(total,3489);assert_eq!(page.retention.retained_points,3489);
    assert_eq!(page.charts.len(),8);assert!(!page.display_truncated);assert!(page.history.complete);assert!(!page.history.has_more);
    assert!(page.observer_failure().is_none());
    // Exercise the actual chart cache renderer for every panel using the complete
    // retained DTO, including the generic financial JSON display on tabs 2/3.
    for tab in 0..6 {
        cache.selected_tab=tab;let ctx=eframe::egui::Context::default();
        let output=ctx.run(Default::default(),|ctx|{eframe::egui::CentralPanel::default().show(ctx,|ui|{cache.draw(ui);});});
        assert!(!output.shapes.is_empty());
    }
    let mut foreign:Value=serde_json::from_str(RETAINED_D866[1]).unwrap();foreign["runId"]=serde_json::json!("foreign");
    assert!(cache.merge(foreign).is_err());assert_eq!(cache.page.as_ref().unwrap().run_id,"d86644b9-c780-ccf6-74dc-deb0396a7632");
}

#[test]
fn complete_genuine_publication_decodes_and_roundtrips_without_hiding_the_failed_workflow(){
    let value:Value=serde_json::from_str(PUBLICATIONS).unwrap();
    let mut observer=ObservationCache::default();observer.bind(value["runId"].as_str().unwrap(),1);
    let merged=observer.merge(value,false).unwrap();let(snapshot,dashboard,sidebar)=decode_shell_publication(&merged).unwrap();
    assert_eq!(snapshot.contract_id,"ES20261218");assert_eq!(snapshot.time_frame,"Daily");assert_eq!(snapshot.rows.len(),1);
    let row=&snapshot.rows[0];assert_eq!(row.id,"01a1a3a8-ab3c-706e-aadf-8de50dd585c5");assert_eq!(row.outcome,"PipelineFailed");
    assert_eq!(row.end_state,"Pipeline Failed");assert_eq!(row.futures_price,"7614.75");assert!(row.legacy_unassigned);
    assert_eq!(row.trigger_identity,"ES20261218/20261104/Daily/0");assert_eq!(row.actors[0].state,"Failed");
    assert!(row.actors[0].value.contains("published parameter generation is not ready"));
    assert_eq!(snapshot.signals.len(),2);assert!(snapshot.signals.iter().all(|signal|signal.price==7614.75));
    assert_eq!(dashboard.feed_running,Some(true));assert_eq!(sidebar.status_rows.len(),1);
    let encoded=serde_json::to_value(&snapshot).unwrap();assert!(encoded["rows"][0].get("occurredOn").is_some());
    assert!(encoded["rows"][0].get("occurred_on").is_none());
    let roundtrip:ifm_ui_egui::Snapshot=serde_json::from_value(encoded).unwrap();
    assert_eq!(roundtrip.rows[0].occurred_on,row.occurred_on);assert_eq!(roundtrip.rows[0].actors[0].value,row.actors[0].value);
}

#[test]
fn complete_genuine_chart_page_keeps_all_eighteen_adx_series_and_exact_original_points(){
    let value:Value=serde_json::from_str(CHARTS).unwrap();let source:ChartPage=serde_json::from_value(value.clone()).unwrap();
    assert_eq!(source.charts["adx"].series.len(),18);
    let original:usize=source.charts.values().flat_map(|chart|&chart.series).map(|series|series.points.len()).sum();
    let mut cache=ChartCache::default();cache.bind(&source.run_id,source.generation);cache.merge(value).unwrap();
    let retained=cache.page.as_ref().unwrap();assert_eq!(retained.charts.len(),8);assert_eq!(retained.charts["adx"].series.len(),18);
    assert_eq!(retained.retention.retained_points,original);assert!(retained.retention.retained_points<=MAX_TOTAL_POINTS);
    assert!(retained.retention.retained_series<=MAX_SERIES);assert!(!retained.display_truncated);assert!(retained.observer_failure().is_none());
    for(key,chart)in &source.charts{for(index,series)in chart.series.iter().enumerate(){assert_eq!(retained.charts[key].series[index].name,series.name);assert_eq!(retained.charts[key].series[index].points,series.points);}}
    let roundtrip:ChartPage=serde_json::from_value(serde_json::to_value(&**retained).unwrap()).unwrap();
    assert_eq!(roundtrip.logical_utc,source.logical_utc);assert_eq!(roundtrip.charts["adx"].series[17].points,source.charts["adx"].series[17].points);
    // Exercise actual plot construction against the full genuine DTO as well.
    let ctx=eframe::egui::Context::default();cache.selected_tab=1;
    let output=ctx.run(Default::default(),|ctx|{eframe::egui::CentralPanel::default().show(ctx,|ui|{cache.draw(ui);});});assert!(!output.shapes.is_empty());
}

#[test]
fn enlarged_incoming_series_allowance_still_rejects_more_than_sixty_four(){
    let mut value:Value=serde_json::from_str(CHARTS).unwrap();let series=value["charts"]["adx"]["series"].as_array().unwrap().clone();
    value["charts"]["adx"]["series"]=Value::Array(series.into_iter().cycle().take(MAX_SERIES+1).collect());
    let mut cache=ChartCache::default();cache.bind(value["runId"].as_str().unwrap(),1);
    assert!(cache.merge(value).is_err());assert!(cache.page.is_none());
}

#[test]
fn localhost_endpoint_delivers_both_full_original_responses_with_run_and_generation_fences(){
    use std::{io::{Read,Write},net::TcpListener,time::Duration};
    let chart:Value=serde_json::from_str(CHARTS).unwrap();let run=chart["runId"].as_str().unwrap().to_owned();
    let listener=TcpListener::bind("127.0.0.1:0").unwrap();let port=listener.local_addr().unwrap().port();let expected=run.clone();
    let token=std::env::temp_dir().join(format!("ifm-genuine-dto-{}.token",uuid::Uuid::new_v4()));std::fs::write(&token,"a".repeat(64)).unwrap();
    let server=std::thread::spawn(move||{for(route,body)in[("/api/backtesting/run/publications",PUBLICATIONS),("/api/backtesting/run/charts?limit=2048",CHARTS)]{
        let(mut stream,_)=listener.accept().unwrap();stream.set_read_timeout(Some(Duration::from_secs(5))).unwrap();let mut bytes=Vec::new();let mut byte=[0];
        while !bytes.ends_with(b"\r\n\r\n"){stream.read_exact(&mut byte).unwrap();bytes.push(byte[0]);assert!(bytes.len()<4096);}
        let request=String::from_utf8(bytes).unwrap();assert!(request.starts_with(&format!("GET {route} HTTP/1.1\r\n")));
        assert!(request.contains(&format!("X-IFM-Backtesting-Run: {expected}\r\n")));assert!(request.contains("X-IFM-Backtesting-Generation: 1\r\n"));
        write!(stream,"HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",body.len(),body).unwrap();}});
    let endpoint=WorkerEndpoint{run_id:run.clone(),generation:1,base_url:format!("http://localhost:{port}"),capability_file:token.to_string_lossy().into()};let client=ControlClient::for_run(&endpoint).unwrap();
    let publication=client.request("GET","/api/backtesting/run/publications",None).unwrap();assert!(decode_shell_publication(&publication).is_ok());
    let mut cache=ChartCache::default();cache.bind(&run,1);cache.merge(client.request("GET","/api/backtesting/run/charts?limit=2048",None).unwrap()).unwrap();
    assert_eq!(cache.page.as_ref().unwrap().charts["adx"].series.len(),18);assert!(client.request("POST","/api/backtesting/start",None).is_err());
    server.join().unwrap();std::fs::remove_file(token).unwrap();
}
