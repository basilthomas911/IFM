use ifm_ui_egui::backtesting::charts::ChartCache;
#[test]
fn authoritative_source_replaces_prefix_without_losing_same_time_trades() {
 let id=uuid::Uuid::new_v4().to_string();let mut cache=ChartCache::default();cache.bind(&id,1);
 let page=|points:Vec<[f64;2]>|serde_json::json!({"runId":id,"generation":1,"revision":1,"valueDate":"2026-11-04","workerGeneration":"scope","sessionEpoch":"epoch","metrics":{"sourceSeriesSemantics":"AuthoritativeConsumedSourceOrder"},"charts":{"ES":{"status":"Available","start":1.0,"end":3.0,"series":[{"name":"ES","color":"Yellow","points":points}]}}});
 cache.merge(page(vec![[1.0,6000.0],[1.0,6000.25]])).unwrap();
 let expected=vec![[1.0,6000.0],[1.0,6000.25],[2.0,6001.0]];
 cache.merge(page(expected.clone())).unwrap();cache.merge(page(expected.clone())).unwrap();
 assert_eq!(cache.page.as_ref().unwrap().charts["ES"].series[0].points,expected);
}