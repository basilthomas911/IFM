//! Synthetic CPU/memory stress only; no GPU, broker, database or historical
//! strategy-performance claim. A separate test executable isolates allocator counts.
use std::{alloc::{GlobalAlloc,Layout,System},collections::BTreeMap,sync::{atomic::{AtomicUsize,Ordering},mpsc},time::Instant};
use ifm_ui_egui::{backtesting::{charts::{ChartCache,ChartPage,MAX_POINTS,bound_page},delivery::{NonblockingPublications,DISPLAY_QUEUE_CAPACITY},Publication,ControlStatus},market_charts::{ChartSnapshot,ChartSeries}};
static LIVE:AtomicUsize=AtomicUsize::new(0);
static PEAK:AtomicUsize=AtomicUsize::new(0);
static ALLOCS:AtomicUsize=AtomicUsize::new(0);
struct Counting;
fn add(bytes:usize){let now=LIVE.fetch_add(bytes,Ordering::Relaxed)+bytes;PEAK.fetch_max(now,Ordering::Relaxed);ALLOCS.fetch_add(1,Ordering::Relaxed);}
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self,layout:Layout)->*mut u8{let p=unsafe{System.alloc(layout)};if !p.is_null(){add(layout.size());}p}
    unsafe fn alloc_zeroed(&self,layout:Layout)->*mut u8{let p=unsafe{System.alloc_zeroed(layout)};if !p.is_null(){add(layout.size());}p}
    unsafe fn dealloc(&self,p:*mut u8,layout:Layout){LIVE.fetch_sub(layout.size(),Ordering::Relaxed);unsafe{System.dealloc(p,layout)}}
    unsafe fn realloc(&self,p:*mut u8,layout:Layout,size:usize)->*mut u8{let next=unsafe{System.realloc(p,layout,size)};if !next.is_null(){LIVE.fetch_sub(layout.size(),Ordering::Relaxed);add(size);}next}
}
#[global_allocator] static ALLOCATOR:Counting=Counting;
fn cache(inventory:&[(String,usize)])->ChartCache {
    let charts=inventory.iter().map(|(name,count)|{let series=(0..*count).map(|series|ChartSeries{
        name:format!("Published {name} {series}"),color:"#61afef".into(),
        points:(0..MAX_POINTS).map(|index|[1793800000.+index as f64,7400.+(index%97)as f64*0.25+series as f64]).collect()}).collect();
        (name.clone(),ChartSnapshot{start:1793800000.,end:1793800000.+MAX_POINTS as f64,series,..Default::default()})}).collect::<BTreeMap<_,_>>();
    let mut cache=ChartCache::default();cache.page=Some(std::sync::Arc::new(bound_page(ChartPage{run_id:"synthetic-display-bound".into(),generation:1,revision:1,value_date:"2026-11-04".into(),
        logical_utc:"2026-11-04T15:00:00Z".into(),charts,..Default::default()}).unwrap()));cache
}
fn frame(ctx:&eframe::egui::Context,cache:&mut ChartCache)->u128 {
    let start=Instant::now();let output=ctx.run(eframe::egui::RawInput{
        screen_rect:Some(eframe::egui::Rect::from_min_size(eframe::egui::Pos2::ZERO,eframe::egui::vec2(1400.,6000.))),..Default::default()},|ctx|{
        eframe::egui::CentralPanel::default().show(ctx,|ui|{assert!(cache.draw(ui).is_none());});});
    assert!(!output.shapes.is_empty());start.elapsed().as_micros()
}
#[test]
fn configured_history_bound_cpu_memory_and_coalescing_measurement(){
    let actual:Vec<_>=[("price",1),("iti",3),("vwap",2),("ema",4),("atr",1),("adx",3),("cash",1),("pnl",3)]
        .into_iter().map(|(name,n)|(name.to_owned(),n)).collect();
    let nominal:Vec<_>=(0..16).map(|i|(format!("{}-{i}",if i<4{"price"}else if i<10{"ema"}else{"pnl"}),16)).collect();
    let mut scenarios=Vec::new();
    for (label,inventory) in [("current_backend_series_at_history_limit",actual),("nominal_contract_maximum",nominal)] {
        let baseline=LIVE.load(Ordering::Relaxed);PEAK.store(baseline,Ordering::Relaxed);let mut cache=cache(&inventory);
        let retained=LIVE.load(Ordering::Relaxed)-baseline;let retained_info=cache.page.as_ref().unwrap().retention.clone();let series=retained_info.retained_series;
        let context=eframe::egui::Context::default();let mut tabs=Vec::new();
        for (tab,title) in [(0,"price_iti_vwap"),(1,"ema_atr_adx"),(2,"cash_pnl")] {
            cache.selected_tab=tab;for _ in 0..3{frame(&context,&mut cache);}
            let allocation_start=ALLOCS.load(Ordering::Relaxed);let live_before=LIVE.load(Ordering::Relaxed);PEAK.store(live_before,Ordering::Relaxed);
            let mut times:Vec<_>=(0..30).map(|_|frame(&context,&mut cache)).collect();times.sort_unstable();
            tabs.push(serde_json::json!({"tab":title,"frames":times.len(),"mean_us":times.iter().sum::<u128>()as f64/times.len()as f64,
                "p95_us":times[(times.len()*95).div_ceil(100)-1],"max_us":times.last(),"allocation_calls":ALLOCS.load(Ordering::Relaxed)-allocation_start,
                "peak_extra_allocator_bytes":PEAK.load(Ordering::Relaxed).saturating_sub(live_before)}));
        }
        let live_before=LIVE.load(Ordering::Relaxed);PEAK.store(live_before,Ordering::Relaxed);let serialization=Instant::now();
        let envelope=serde_json::to_value(cache.page.as_deref()).unwrap();let serialization_us=serialization.elapsed().as_micros();
        let envelope_bytes=LIVE.load(Ordering::Relaxed).saturating_sub(live_before);let serialization_peak=PEAK.load(Ordering::Relaxed).saturating_sub(live_before);drop(envelope);
        let shared_before=LIVE.load(Ordering::Relaxed);let shared_start=Instant::now();let cloned=cache.page.as_ref().unwrap().clone();
        let shared_clone_us=shared_start.elapsed().as_micros();let shared_extra=LIVE.load(Ordering::Relaxed).saturating_sub(shared_before);assert!(std::sync::Arc::ptr_eq(&cloned,cache.page.as_ref().unwrap()));drop(cloned);
        scenarios.push(serde_json::json!({"fixture":label,"input_charts":inventory.len(),"retained_charts":retained_info.retained_charts,"series":series,"requested_points_per_series":MAX_POINTS,"retained_points":retained_info.retained_points,
            "raw_xy_bytes":retained_info.retained_points*std::mem::size_of::<[f64;2]>(),"bounded_plot_bytes":retained_info.plot_bytes,"allocator_retained_cache_bytes":retained,"tabs":tabs,
            "diagnostic_json_value_allocator_bytes":envelope_bytes,"diagnostic_serialization_peak_extra_bytes":serialization_peak,"diagnostic_serialization_us":serialization_us,
            "actual_typed_snapshot_arc_clone_extra_allocator_bytes":shared_extra,"actual_typed_snapshot_arc_clone_us":shared_clone_us,
            "delivery_note":"Production publishes shared typed Arc snapshots; diagnostic JSON Value expansion above is no longer on delivery path. One queued plus one pending chart snapshot."}));
    }
    let mut probe=ChartCache::default();probe.bind("probe",1);
    for revision in 0..3{let charts:BTreeMap<_,_>=(0..16).map(|i|(format!("price-{}",revision*16+i),serde_json::json!({"series":[{"name":"Published","points":[[1,7400.25]]}]}))).collect();
        probe.merge(serde_json::json!({"runId":"probe","generation":1,"revision":revision,"valueDate":"2026-11-04","charts":charts})).unwrap();}
    let merged_chart_keys=probe.page.as_ref().unwrap().charts.len();
    let(sender,receiver)=mpsc::sync_channel(DISPLAY_QUEUE_CAPACITY);let mut delivery=NonblockingPublications::new(sender);let start=Instant::now();
    for revision in 1..=10000{delivery.send(Publication::Status(revision,ControlStatus::default())).unwrap();}
    let pending=delivery.pending_count();let queued=receiver.try_iter().count();delivery.flush().unwrap();let delivered=queued+receiver.try_iter().count();
    assert_eq!(queued,1);assert_eq!(pending,1);assert_eq!(delivered,2);assert!(merged_chart_keys<=16);
    let result=serde_json::json!({"version":1,"synthetic_display_fixture":true,"gpu_or_full_product_measured":false,
        "allocator_instrumented":true,"viewport":[1400,6000],"notes":["CPU includes egui frame/layout/shape generation with allocator-counter overhead; no GPU tessellation/presentation",
        "Cache built from backend-shaped raw arrays; fixture construction bypasses JSON paging and measures rendering at the accumulated history limit",
        "Merged chart/series/point/text/metadata quotas apply across pages; fixed backend chart keys receive priority and series receive fair latest-point quotas"],
        "scenarios":scenarios,"chart_key_retention_probe":{"incoming_pages":3,"keys_per_page":16,"retained_distinct_keys":merged_chart_keys,"aggregate_16_key_cap_enforced":merged_chart_keys<=16},
        "coalescing":{"scope":"metadata-only status messages; separate from full-envelope memory measurement","sent":10000,"queued":queued,"pending_latest":pending,"delivered_after_resume":delivered,"coalesced":10000-delivered,"elapsed_us":start.elapsed().as_micros()}});
    println!("BACKTESTING_CHART_BOUND_MEASUREMENT={result}");
    if let Some(path)=std::env::var_os("IFM_CHART_BOUND_MEASUREMENT"){std::fs::write(path,serde_json::to_vec_pretty(&result).unwrap()).unwrap();}
}
