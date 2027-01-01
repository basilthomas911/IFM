use ifm_ui_egui::backtesting::charts::{bound_page, ChartCache, ChartPage, History, SourceTick, MAX_SOURCE_POINTS};
use serde_json::json;

fn retained(ticks: Vec<SourceTick>) -> ChartPage {
    ChartPage { run_id:"full-rth-capacity".into(), generation:1, revision:1,
        value_date:"2025-12-23".into(), logical_utc:"2025-12-23T21:00:00Z".into(),
        metrics:json!({"sourceSeriesSemantics":"AuthoritativeConsumedSourceOrder","esSeriesSemantics":"NormalFifteenSecondBars"}),
        history:History { source_after_row:Some(0), source_next_row:Some(ticks.len()), source_total_rows:Some(ticks.len()), ..Default::default() },
        source_ticks:ticks, charts:[("ES".into(),ifm_ui_egui::market_charts::ChartSnapshot{series:vec![ifm_ui_egui::market_charts::ChartSeries{name:"ES Close".into(),color:"Yellow".into(),points:vec![]}],..Default::default()})].into(), ..Default::default() }
}

#[test]
fn full_rth_188929_typed_rows_fit_existing_memory_bound() {
    let count=188_929;
    let ticks=(0..count).map(|i| SourceTick {source_index:i,original_ordinal:i as i64,
        event_ns:(1_766_498_200_000_000_000i64+i as i64).to_string(),
        available_ns:(1_766_498_200_001_000_000i64+i as i64).to_string(),price:"6900.25".into()}).collect();
    let page=bound_page(retained(ticks)).unwrap();
    assert_eq!(page.source_ticks.len(),count);
    assert!(page.retention.exact_source_bytes<=64*1024*1024);
    assert_eq!(MAX_SOURCE_POINTS,1_000_000);
    println!("typed point header={} bytes; {} points retained={} bytes",std::mem::size_of::<SourceTick>(),count,page.retention.exact_source_bytes);
}

#[test]
fn page_admission_supports_finite_million_total_without_widening_page_size() {
    let page=json!({"runId":"full-rth-capacity","generation":1,"revision":1,"valueDate":"2025-12-23",
        "logicalUtc":"2025-12-23T14:30:00Z","charts":{"ES":{"series":[{"name":"ES Close","color":"Yellow","points":[]}]}},"metrics":{"sourceSeriesSemantics":"AuthoritativeConsumedSourceOrder","esSeriesSemantics":"NormalFifteenSecondBars"},
        "history":{"sourceAfterRow":0,"sourceNextRow":0,"sourceTotalRows":MAX_SOURCE_POINTS,"nextCursor":"unchanged-bounded-cursor"}});
    let mut cache=ChartCache::default();cache.bind("full-rth-capacity",1);cache.merge(page.clone()).unwrap();
    let mut excessive=page.clone();excessive["history"]["sourceTotalRows"]=json!(MAX_SOURCE_POINTS+1);
    assert!(cache.merge(excessive).unwrap_err().contains("bounded paging"));
    let mut excessive_page=page;excessive_page["history"]["sourceNextRow"]=json!(2049);
    assert!(cache.merge(excessive_page).unwrap_err().contains("bounded paging"));
}

#[test]
fn independent_typed_source_byte_budget_is_not_widened_by_row_ceiling() {
    let header=std::mem::size_of::<SourceTick>();
    let ticks=Vec::with_capacity((64*1024*1024)/header+1);
    assert!(bound_page(retained(ticks)).err().unwrap().contains("byte budget"));
}
