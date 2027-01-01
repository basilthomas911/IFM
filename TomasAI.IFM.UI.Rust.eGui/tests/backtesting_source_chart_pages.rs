use ifm_ui_egui::backtesting::charts::{ChartCache,MAX_SOURCE_POINTS};
use serde_json::{json,Value};
const TOTAL:usize=114371;
fn ns(index:usize)->i64{1793716200000000000+((index+1)/2)as i64*1000000}
fn page(after:usize,next:usize,total:usize)->Value{
 let ticks=(after..next).map(|i|json!({"sourceIndex":i,"originalOrdinal":190524+i,"eventNs":ns(i).to_string(),"availableNs":(ns(i)+1000).to_string(),"price":format!("{}",7580.0+(i%100)as f64*0.25)})).collect::<Vec<_>>();
 let points=(after..next).map(|i|json!([ns(i)as f64/1e9,7580.0+(i%100)as f64*0.25])).collect::<Vec<_>>();
 json!({"runId":"run","generation":7,"revision":1,"workerGeneration":"epoch","sessionEpoch":"epoch","valueDate":"2026-11-03","sourceTicks":ticks,
 "metrics":{"sourceSeriesSemantics":"AuthoritativeConsumedSourceOrder"},"charts":{"ES":{"status":"Available","start":1793716200.0,"end":1793721600.0,"series":[{"name":"ES","color":"Yellow","points":points}]}},
 "history":{"sourceAfterRow":after,"sourceNextRow":next,"sourceTotalRows":total,"nextCursor":format!("source:{next}"),"hasMore":next<total,"complete":next==total}})
}
#[test]fn all_114371_original_ticks_survive_bounded_pages_equal_timestamps_and_ui_delivery(){
 let mut cache=ChartCache::default();cache.bind("run",7);
 for after in (0..TOTAL).step_by(2048){cache.merge(page(after,(after+2048).min(TOTAL),TOTAL)).unwrap();}
 let published=cache.page.as_ref().unwrap();assert!(!published.display_truncated);assert_eq!(published.source_ticks.len(),TOTAL);assert_eq!(published.charts["ES"].series[0].points.len(),TOTAL);
 for(i,tick)in published.source_ticks.iter().enumerate(){assert_eq!(tick.source_index,i);assert_eq!(tick.original_ordinal,190524+i as i64);assert_eq!(tick.event_ns,ns(i).to_string());assert_eq!(tick.available_ns,(ns(i)+1000).to_string());}
 assert_eq!(published.source_ticks[2047].event_ns,published.source_ticks[2048].event_ns);assert!(published.history.complete);assert!(!published.history.has_more);assert_eq!(published.retention.omitted_plot_points,0);
 let old=published.clone();cache.merge(page(TOTAL,TOTAL,TOTAL)).unwrap();assert_eq!(cache.page.as_ref().unwrap().source_ticks,old.source_ticks);
 let mut ui=ChartCache::default();ui.bind("run",7);ui.apply_snapshot(cache.page.as_ref().unwrap().clone()).unwrap();assert_eq!(ui.page.unwrap().source_ticks.len(),TOTAL);
}
#[test]fn repeated_page_is_idempotent_but_gap_mutation_foreign_scope_and_excess_bound_are_rejected(){
 let mut cache=ChartCache::default();cache.bind("run",7);let first=page(0,2048,TOTAL);cache.merge(first.clone()).unwrap();cache.merge(first.clone()).unwrap();assert_eq!(cache.page.as_ref().unwrap().source_ticks.len(),2048);
 assert!(cache.merge(page(4096,6144,TOTAL)).is_err());
 let mut changed=first.clone();changed["sourceTicks"][0]["originalOrdinal"]=json!(1);assert!(cache.merge(changed).is_err());
 let mut changed=first.clone();changed["generation"]=json!(8);assert!(cache.merge(changed).is_err());
 let mut changed=first;changed["history"]["sourceTotalRows"]=json!(MAX_SOURCE_POINTS+1);assert!(cache.merge(changed).is_err());
 assert!(cache.merge(page(2048,4097,TOTAL)).is_err());assert_eq!(cache.page.as_ref().unwrap().source_ticks.len(),2048);
}
#[test]fn first_source_tick_replaces_empty_initial_axis_and_eof_preserves_last_actual_bounds(){
 let mut cache=ChartCache::default();cache.bind("run",7);let mut empty=page(0,0,0);empty["charts"]["ES"]["start"]=json!(0);empty["charts"]["ES"]["end"]=json!(1);cache.merge(empty).unwrap();
 cache.merge(page(0,1,1)).unwrap();assert_eq!(cache.page.as_ref().unwrap().charts["ES"].start,1793716200.0);
 let mut eof=page(1,1,1);eof["charts"]["ES"]["start"]=json!(0);eof["charts"]["ES"]["end"]=json!(1);cache.merge(eof).unwrap();assert_eq!(cache.page.as_ref().unwrap().charts["ES"].start,1793716200.0);assert_eq!(cache.page.as_ref().unwrap().source_ticks.len(),1);
}
#[test]
#[ignore="Requires explicit cold managed source-page fixture directory; never contacts a service."]
fn real_managed_pages_keep_all_original_nanosecond_ticks_without_float_or_cursor_loss(){
 let dir=std::path::PathBuf::from(std::env::var("IFM_SOURCE_CHART_MANAGED_PAGES").expect("Explicit managed page directory required"));
 let mut files=std::fs::read_dir(&dir).unwrap().map(|e|e.unwrap().path()).filter(|p|p.extension().is_some_and(|e|e=="json")).collect::<Vec<_>>();files.sort();assert_eq!(files.len(),56);
 let mut cache=ChartCache::default();cache.bind("11111111-2222-3333-4444-555555555555",7);
 for file in files{let bytes=std::fs::read(file).unwrap();assert!(bytes.len()<=1536*1024);cache.merge(serde_json::from_slice(&bytes).unwrap()).unwrap();}
 let page=cache.page.unwrap();assert_eq!(page.source_ticks.len(),114371);assert_eq!(page.charts["ES"].series[0].points.len(),114371);assert_eq!(page.source_ticks.first().unwrap().original_ordinal,190524);assert_eq!(page.source_ticks.last().unwrap().original_ordinal,304894);
 for(i,tick)in page.source_ticks.iter().enumerate(){assert_eq!(tick.source_index,i);assert_eq!(tick.original_ordinal,190524+i as i64);assert_eq!(tick.event_ns.len(),19);}
 assert!(!page.display_truncated);assert_eq!(page.retention.omitted_plot_points,0);assert!(page.history.complete);
}

#[test]fn full_nov9_165501_tick_window_is_retained_without_source_capacity_error(){
 let total=165501;let mut cache=ChartCache::default();cache.bind("run",7);
 for after in (0..total).step_by(2048){cache.merge(page(after,(after+2048).min(total),total)).unwrap();}
 let actual=cache.page.unwrap();assert_eq!(actual.source_ticks.len(),total);assert_eq!(actual.charts["ES"].series[0].points.len(),total);assert_eq!(actual.source_ticks.last().unwrap().source_index,total-1);assert_eq!(actual.retention.omitted_plot_points,0);assert!(!actual.display_truncated);assert!(actual.history.complete);
}

#[test]fn ordinary_es_bars_use_normal_six_hour_recipe_while_exact_ticks_remain_independent(){
 let mut value=page(0,2,2);value["logicalUtc"]=json!("2026-11-09T15:00:00Z");value["metrics"]["esSeriesSemantics"]=json!("NormalFifteenSecondBars");
 value["esBarHistory"]=json!([
  {"ContractId":"ES20261218","Symbol":"ES","ValueDate":"2026-11-09","BarRateType":"FifteenSeconds","BarDate":"2026-11-09T08:59:45Z","BarValue":"7500","UpTrendTrigger":7510,"DownTrendTrigger":7490},
  {"ContractId":"ES20261218","Symbol":"ES","ValueDate":"2026-11-09","BarRateType":"FifteenSeconds","BarDate":"2026-11-09T14:59:45Z","BarValue":"7600","UpTrendTrigger":7610,"DownTrendTrigger":7590},
  {"ContractId":"ES20261218","Symbol":"ES","ValueDate":"2026-11-09","BarRateType":"FifteenSeconds","BarDate":"2026-11-09T15:00:15Z","BarValue":"7700","UpTrendTrigger":7710,"DownTrendTrigger":7690}
 ]);
 let mut cache=ChartCache::default();cache.bind("run",7);cache.merge(value).unwrap();let p=cache.page.unwrap();let chart=&p.charts["ES"];
 assert_eq!(p.source_ticks.len(),2);assert_eq!(chart.series.iter().map(|s|s.name.as_str()).collect::<Vec<_>>(),vec!["ES Close","Upper Trigger","Lower Trigger"]);
 assert_eq!(chart.end-chart.start,21600.0);assert_eq!(chart.minimum,Some(7585.0));assert_eq!(chart.maximum,Some(7615.0));
 assert!(chart.series[0].points.iter().all(|point|point[1]==7600.0));assert!(chart.series[1].points.iter().all(|point|point[1]==7610.0));assert!(chart.series[2].points.iter().all(|point|point[1]==7590.0));
 assert_eq!(chart.series[0].color,"Yellow");assert_eq!(chart.series[1].color,"Lime");assert_eq!(chart.series[2].color,"Red");assert_eq!(p.retention.omitted_plot_points,0);
 let shared=ifm_ui_egui::backtesting::observation::resident_shell_chart(&p,"ES",chart).unwrap();assert_eq!(shared.start,chart.start);assert_eq!(shared.series[0].points,chart.series[0].points);
}


