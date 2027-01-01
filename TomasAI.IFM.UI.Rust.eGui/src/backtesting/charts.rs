//! Read-only bounded chart history. All points, financial values and signals are
//! backend projections; this module performs only display ordering/deduplication.
use crate::market_charts::ChartSnapshot;
use eframe::egui;
use serde::{Deserialize,Serialize};
use serde_json::Value;
use std::{collections::BTreeMap,sync::Arc};
pub const MAX_POINTS:usize=16384;
pub const MAX_CHARTS:usize=16;
pub const MAX_SERIES:usize=64;
pub const MAX_TOTAL_POINTS:usize=65536;
pub const MAX_PLOT_BYTES:usize=2*1024*1024;
// Matches the finite prepared/financial source row ceiling. Retained typed
// source memory is independently limited below; a row ceiling is not a memory waiver.
pub const MAX_SOURCE_POINTS:usize=1_000_000;
const MAX_SOURCE_PAGE:usize=2048;
const MAX_EXACT_SOURCE_BYTES:usize=64*1024*1024;
const MAX_METADATA_BYTES:usize=256*1024;
#[derive(Clone,Default,Deserialize,Serialize)]
#[serde(default,rename_all="camelCase")]
pub struct Retention {
    pub retained_charts:usize,pub retained_series:usize,pub retained_points:usize,pub plot_bytes:usize,
    pub metadata_bytes:usize,pub omitted_charts:u64,pub omitted_series:u64,pub omitted_plot_points:u64,
    pub exact_source_bytes:usize,
}
#[derive(Clone,Default,Deserialize,Serialize)]
#[serde(default,rename_all="camelCase")]
pub struct ChartPage {
    pub run_id:String,pub generation:i64,pub revision:i64,pub logical_utc:String,
    pub worker_generation:String,pub session_epoch:String,pub value_date:String,
    pub charts:BTreeMap<String,ChartSnapshot>,pub financial:Option<Value>,pub calendar:Vec<Value>,
    pub outlook:Option<Value>,pub no_coverage:BTreeMap<String,String>,pub history:History,pub metrics:Value,
    pub bollinger_history:Option<Value>,
    pub es_bar_history:Option<Value>,
    pub available_value_dates:Vec<String>,
    pub display_truncated:bool,
    pub retention:Retention,
    pub source_ticks:Vec<SourceTick>,
}
#[derive(Clone,Debug,Default,Deserialize,Serialize,PartialEq,Eq)]
#[serde(rename_all="camelCase")]
pub struct SourceTick {pub source_index:usize,pub original_ordinal:i64,pub event_ns:String,pub available_ns:String,pub price:String}
#[derive(Clone,Default,Deserialize,Serialize)]
#[serde(default,rename_all="camelCase")]
pub struct History {pub next_cursor:Option<String>,pub has_more:bool,pub complete_through_utc:Option<String>,pub complete:bool,pub consistency:String,
    pub source_after_row:Option<usize>,pub source_next_row:Option<usize>,pub source_total_rows:Option<usize>}
impl ChartPage {
    /// Failure totals are historical; only the current failure code/coverage
    /// marks an unhealthy read. A subsequent healthy read clears the banner.
    pub fn observer_failure(&self)->Option<&str>{
        self.no_coverage.iter().find(|(key,value)|key.eq_ignore_ascii_case("observerRead")&&!value.is_empty()).map(|(_,value)|value.as_str())
            .or_else(||metric(&self.metrics,"lastFailureCode").and_then(Value::as_str).filter(|code|!code.is_empty()))
    }
    pub fn observer_attempts(&self)->u64{metric(&self.metrics,"attempts").and_then(Value::as_u64).unwrap_or(0)}
    pub fn observer_failures(&self)->u64{metric(&self.metrics,"readFailures").and_then(Value::as_u64).unwrap_or(0)}
}
fn metric<'a>(value:&'a Value,key:&str)->Option<&'a Value>{value.as_object()?.iter().find(|(name,_)|name.eq_ignore_ascii_case(key)).map(|(_,value)|value)}
fn same_epoch(left:&ChartPage,right:&ChartPage)->bool{left.value_date==right.value_date&&left.worker_generation==right.worker_generation&&left.session_epoch==right.session_epoch}
fn source_paged(page:&ChartPage)->bool{page.history.source_after_row.is_some()&&page.metrics["sourceSeriesSemantics"].as_str()==Some("AuthoritativeConsumedSourceOrder")}
fn normal_es(page:&ChartPage)->bool{page.metrics["esSeriesSemantics"].as_str()==Some("NormalFifteenSecondBars")}
fn source_series(page:&ChartPage)->Result<&crate::market_charts::ChartSeries,String>{
    let chart=page.charts.get("ES").ok_or("Source page lacks ES chart.")?;
    if chart.series.len()!=1{return Err("Source page must have one ordered ES series.".into());}
    Ok(&chart.series[0])
}
fn merge_source_page(page:&mut ChartPage,old:Option<&ChartPage>)->Result<(),String>{
    let after=page.history.source_after_row.ok_or("Source page lacks range start.")?;
    let next=page.history.source_next_row.ok_or("Source page lacks range end.")?;
    let total=page.history.source_total_rows.ok_or("Source page lacks total rows.")?;
    if after>next||next>total||total>MAX_SOURCE_POINTS||next-after>MAX_SOURCE_PAGE||page.source_ticks.len()>MAX_SOURCE_PAGE{return Err("Source chart range exceeds bounded paging contract.".into());}
    if page.history.next_cursor.as_ref().is_none_or(|c|c.is_empty()||c.len()>256){return Err("Source page lacks its bounded continuation cursor.".into());}
    if normal_es(page){
        let mut previous=None;
        for tick in &page.source_ticks{
            if tick.source_index<after||tick.source_index>=next||previous.is_some_and(|p|p>=tick.source_index)||tick.original_ordinal<0||tick.event_ns.len()>32||tick.available_ns.len()>32||tick.price.len()>64{return Err("Invalid exact source tick identity/order.".into());}
            let event=tick.event_ns.parse::<i64>().map_err(|_|"Invalid source event timestamp.")?;let available=tick.available_ns.parse::<i64>().map_err(|_|"Invalid source availability timestamp.")?;
            let price=tick.price.parse::<f64>().map_err(|_|"Invalid source price.")?;if event<=0||available<event||!price.is_finite()||price<=0.0{return Err("Invalid exact source tick values.".into());}previous=Some(tick.source_index);
        }
        if let Some(old)=old.filter(|old|same_epoch(old,page)&&source_paged(old)){
            let end=old.history.source_next_row.ok_or("Retained source range missing.")?;if after>end{return Err("Source cursor skipped original rows.".into());}
            for tick in page.source_ticks.iter().filter(|t|t.source_index<end){if old.source_ticks.binary_search_by_key(&tick.source_index,|t|t.source_index).ok().and_then(|i|old.source_ticks.get(i))!=Some(tick){return Err("Repeated original source tick changed.".into());}}
            let keep=page.source_ticks.iter().position(|t|t.source_index>=end).unwrap_or(page.source_ticks.len());let mut ticks=old.source_ticks.clone();ticks.extend_from_slice(&page.source_ticks[keep..]);page.source_ticks=ticks;
            if next<end{page.history.next_cursor=old.history.next_cursor.clone();}page.history.source_next_row=Some(next.max(end));page.history.source_total_rows=Some(total.max(old.history.source_total_rows.unwrap_or(0)));page.history.has_more=page.history.source_next_row<page.history.source_total_rows;page.history.complete|=old.history.complete;
        }else if after!=0{return Err("First source page must start at original row zero.".into());}
        return Ok(());
    }
    let incoming=source_series(page)?.points.clone();
    if incoming.len()!=page.source_ticks.len(){return Err("Source exact tick/plot count mismatch.".into());}
    let mut previous=None;
    for(tick,point)in page.source_ticks.iter().zip(&incoming){
        if tick.source_index<after||tick.source_index>=next||previous.is_some_and(|p|p>=tick.source_index)||tick.original_ordinal<0||tick.event_ns.len()>32||tick.available_ns.len()>32||tick.price.len()>64{return Err("Invalid exact source tick identity/order.".into());}
        let event=tick.event_ns.parse::<i64>().map_err(|_|"Invalid exact source event timestamp.")?;
        let _available=tick.available_ns.parse::<i64>().map_err(|_|"Invalid exact source availability timestamp.")?;
        let price=tick.price.parse::<f64>().map_err(|_|"Invalid exact source decimal price.")?;
        if point[0]!=(event as f64)/1_000_000_000.0||point[1]!=price||!price.is_finite(){return Err("Source plot does not match exact published tick.".into());}
        previous=Some(tick.source_index);
    }
    if let Some(old)=old.filter(|old|same_epoch(old,page)&&source_paged(old)){
        let end=old.history.source_next_row.ok_or("Retained source range missing.")?;
        if after>end{return Err("Source chart cursor skipped original rows.".into());}
        for tick in page.source_ticks.iter().filter(|t|t.source_index<end){
            let found=old.source_ticks.binary_search_by_key(&tick.source_index,|t|t.source_index).ok().and_then(|i|old.source_ticks.get(i));
            if found!=Some(tick){return Err("Source chart repeated row changed immutable tick.".into());}
        }
        let keep=page.source_ticks.iter().position(|t|t.source_index>=end).unwrap_or(page.source_ticks.len());
        let mut points=source_series(old)?.points.clone();let had_points=!points.is_empty();points.extend_from_slice(&incoming[keep..]);
        let mut ticks=old.source_ticks.clone();ticks.extend_from_slice(&page.source_ticks[keep..]);page.source_ticks=ticks;
        let previous=old.charts.get("ES").ok_or("Retained ES chart missing.")?;let chart=page.charts.get_mut("ES").unwrap();chart.series[0].points=points;
        if had_points{
            chart.start=previous.start.min(chart.start);chart.end=previous.end.max(chart.end);
            chart.minimum=match(previous.minimum,chart.minimum){(Some(a),Some(b))=>Some(a.min(b)),(a,b)=>a.or(b)};
            chart.maximum=match(previous.maximum,chart.maximum){(Some(a),Some(b))=>Some(a.max(b)),(a,b)=>a.or(b)};
            if incoming.is_empty(){chart.start=previous.start;chart.end=previous.end;chart.status=previous.status.clone();}
        }
        if page.logical_utc.is_empty(){page.logical_utc=old.logical_utc.clone();}
        if page.history.complete_through_utc.is_none(){page.history.complete_through_utc=old.history.complete_through_utc.clone();}
        if next<end{page.history.next_cursor=old.history.next_cursor.clone();}
        page.history.source_next_row=Some(next.max(end));page.history.source_total_rows=Some(total.max(old.history.source_total_rows.unwrap_or(0)));
        page.history.has_more=page.history.source_next_row<page.history.source_total_rows;
        page.history.complete=old.history.complete||page.history.complete;
    }else if after!=0{return Err("First source chart page must start at original row zero.".into());}
    Ok(())
}
#[derive(Default)]
pub struct ChartCache {
    identity:Option<(String,i64)>,pub page:Option<Arc<ChartPage>>,pub truncated:bool,
    pub selected_tab:usize,pub selected_chart:usize,pub selected_date:String,
    pub render_frames:u64,pub render_total_micros:u128,pub render_max_micros:u128,
}
impl ChartCache {
    pub fn bind(&mut self,id:&str,generation:i64) {
        if self.identity.as_ref()!=Some(&(id.into(),generation)){*self=Self{identity:Some((id.into(),generation)),..Default::default()};}
    }
    pub fn merge(&mut self,value:Value)->Result<(),String> {
        let mut page:ChartPage=serde_json::from_value(value).map_err(|_|"Invalid read-only chart page.")?;
        let has_daily_history=page.bollinger_history.is_some();
        if let Some(history)=page.es_bar_history.take(){
            let rows:Vec<crate::models::trade_contracts::FuturesBarDataReadModel>=serde_json::from_value(history).map_err(|_|"Invalid ordinary ES bar history contract.")?;
            if rows.len()>2048||!normal_es(&page){return Err("Ordinary ES history lacks its bounded declared contract.".into());}
            let end=chrono::DateTime::parse_from_rfc3339(&page.logical_utc).map_err(|_|"Invalid replay chart clock.")?.with_timezone(&chrono::Utc);
            let start=end.checked_sub_signed(chrono::Duration::hours(6)).ok_or("Replay chart clock underflow.")?;
            page.charts.insert("ES".into(),crate::services::market_history::bars("ES",start,end,&rows)?);
        }
        if let Some(history)=page.bollinger_history.as_ref(){
            let rows:Vec<crate::models::trade_contracts::FuturesBbSignalReadModel>=serde_json::from_value(history.clone()).map_err(|_|"Invalid ordinary Bollinger history contract.")?;
            if rows.len()>41{return Err("Ordinary Bollinger history exceeds bounded prior/current observations.".into());}
            let date=chrono::NaiveDate::parse_from_str(&page.value_date,"%Y-%m-%d").map_err(|_|"Invalid Bollinger chart value date.")?;
            let chart=crate::services::market_history::bands(date,&rows)?;
            page.charts.insert("bollinger".into(),chart);
            page.bollinger_history=None; // Retain the bounded ordinary chart, not a second copy of its source payload.
        }
        if self.identity.as_ref()!=Some(&(page.run_id.clone(),page.generation))||page.revision<0 {
            return Err("Chart publication belongs to another run/generation.".into());}
        if page.charts.len()>16||page.available_value_dates.len()>2048||page.calendar.len()>512||page.no_coverage.len()>128{
            return Err("Chart publication exceeds bounded display limits.".into());}
        for chart in page.charts.values() {
            if chart.series.len()>MAX_SERIES||!chart.start.is_finite()||!chart.end.is_finite()
                ||chart.minimum.is_some_and(|v|!v.is_finite())||chart.maximum.is_some_and(|v|!v.is_finite())
                ||chart.series.iter().any(|series|series.points.len()>MAX_POINTS||series.points.iter().any(|p|!p[0].is_finite()||!p[1].is_finite())){
                return Err("Chart series contain invalid or excessive published points.".into());}
        }
        if source_paged(&page){merge_source_page(&mut page,self.page.as_deref())?;}
        validate_metadata(&page)?;
        if let Some(old)=&self.page {
            if old.value_date==page.value_date&&!same_epoch(old,&page){return Err("Chart publication belongs to another worker/session epoch.".into());}
            if old.revision>page.revision {
                // Read failures can arrive before a first revision, or as a
                // metadata-only page. Keep last-good points/cursor/revision.
                if same_epoch(old,&page)&&page.observer_attempts()>old.observer_attempts(){
                    let mut updated=(**old).clone();updated.metrics=page.metrics;updated.no_coverage=page.no_coverage;
                    self.page=Some(Arc::new(bound_page(updated)?));
                }
                return Ok(());
            }
            if same_epoch(old,&page)&&page.observer_attempts()<old.observer_attempts(){
                page.metrics=old.metrics.clone();page.no_coverage=old.no_coverage.clone();
            }
        }
        let mut prior=Retention::default();
        if let Some(old)=&self.page {
            if old.value_date==page.value_date {
                prior=old.retention.clone();
                for (key,previous) in &old.charts {
                    // The consumed-source ES series is a complete ordered prefix, not
                    // a timestamp-keyed update. Equal timestamps can be distinct trades.
                    if key=="ES"&&page.metrics["sourceSeriesSemantics"].as_str()==Some("AuthoritativeConsumedSourceOrder"){continue;}
                    // Ordinary bands() already selects the authoritative latest40dates, including a provisionalcurrentdate.
                    if key=="bollinger"&&has_daily_history{continue;}
                    if let Some(current)=page.charts.get_mut(key) {
                        for series in &mut current.series {
                            if let Some(prior)=previous.series.iter().find(|prior|prior.name==series.name){
                                let mut points=prior.points.clone();points.extend_from_slice(&series.points);
                                points.sort_by(|a,b|a[0].total_cmp(&b[0]));
                                points.dedup_by(|a,b|if a[0]==b[0]{b[1]=a[1];true}else{false});
                                series.points=points;
                            }
                        }
                        for series in &previous.series {if !current.series.iter().any(|value|value.name==series.name){current.series.push(series.clone());}}
                    }else{page.charts.insert(key.clone(),previous.clone());}
                }
            }
        }
        page.retention=prior;let page=bound_page(page)?;
        self.truncated=page.display_truncated;self.page=Some(Arc::new(page));Ok(())
    }
    /// Display delivery shares the already bounded immutable snapshot. No JSON
    /// expansion, deep copy or second history merge occurs on the UI thread.
    pub fn apply_snapshot(&mut self,page:Arc<ChartPage>)->Result<(),String>{
        let extra=if source_paged(&page){MAX_SOURCE_POINTS}else{0};
        if self.identity.as_ref()!=Some(&(page.run_id.clone(),page.generation))||page.retention.retained_points>MAX_TOTAL_POINTS+extra
            ||page.retention.retained_charts>MAX_CHARTS||page.retention.retained_series>MAX_SERIES||page.retention.plot_bytes>MAX_PLOT_BYTES+extra*16
            ||page.source_ticks.len()>extra||page.retention.exact_source_bytes>MAX_EXACT_SOURCE_BYTES{
            return Err("Shared chart snapshot identity or aggregate bounds are invalid.".into());}
        if !self.selected_date.is_empty()&&page.value_date!=self.selected_date{return Err("Chart publication belongs to another selected date.".into());}
        if self.page.as_ref().is_some_and(|old|old.value_date==page.value_date&&!same_epoch(old,&page)){
            return Err("Chart publication belongs to another worker/session epoch.".into());}
        if self.page.as_ref().is_some_and(|old|old.revision>page.revision){return Ok(());}
        if self.page.as_ref().is_some_and(|old|same_epoch(old,&page)&&old.observer_attempts()>page.observer_attempts()){return Ok(());}
        self.truncated=page.display_truncated;self.page=Some(page);Ok(())
    }
    pub fn cursor(&self)->Option<&str>{self.page.as_ref().and_then(|p|p.history.next_cursor.as_deref())}
    pub fn draw(&mut self,ui:&mut egui::Ui)->Option<String> {
        let started=std::time::Instant::now();
        let previous=self.selected_date.clone();
        self.draw_inner(ui);
        let micros=started.elapsed().as_micros();self.render_frames+=1;self.render_total_micros+=micros;self.render_max_micros=self.render_max_micros.max(micros);
        if previous!=self.selected_date{self.page=None;self.truncated=false;Some(self.selected_date.clone())}else{None}
    }
    fn draw_inner(&mut self,ui:&mut egui::Ui) {
        ui.heading("Historical run charts");
        let Some(page)=&self.page else{ui.label("Waiting for this run's committed chart publications. No prices or indicators are synthesized.");return;};
        if let Some(code)=page.observer_failure(){ui.colored_label(egui::Color32::LIGHT_RED,format!("Chart observer read failed: {code}. Replay continues independently; last-good chart points are retained."));}
        ui.label(format!("Observer reads: {} attempts • {} historical failures",page.observer_attempts(),page.observer_failures()));
        ui.label(format!("Session {} • logical {} • revision {}",page.value_date,page.logical_utc,page.revision));
        egui::ComboBox::from_id_salt("backtesting-chart-session").selected_text(if self.selected_date.is_empty(){"Latest session"}else{&self.selected_date}).show_ui(ui,|ui|{
            ui.selectable_value(&mut self.selected_date,String::new(),"Latest session");for date in &page.available_value_dates{ui.selectable_value(&mut self.selected_date,date.clone(),date);}
        });
        ui.label("Display refresh: at most once per physical second. Replay never waits for this view.");
        if self.truncated{ui.colored_label(egui::Color32::YELLOW,format!("Bounded display: {} retained points; omitted {} plot points, {} series, {} charts. Complete backend history remains available by date/page.",
            page.retention.retained_points,page.retention.omitted_plot_points,page.retention.omitted_series,page.retention.omitted_charts));}
        if let Some(at)=&page.history.complete_through_utc{ui.label(format!("Recorded history through {at}"));}
        if !page.history.consistency.is_empty(){ui.label(&page.history.consistency);}
        ui.horizontal_wrapped(|ui|{for(index,title)in["Price / ITI","Indicators","Cash / P&L","Positions / reserves","Market Outlook","Calendar"].iter().enumerate(){ui.selectable_value(&mut self.selected_tab,index,*title);}});
        match self.selected_tab {
            3=>{show_financial(ui,page,"No committed positions/reserve projection is available.");},
            4=>{show_value(ui,page.outlook.as_ref(),"No committed Market Outlook projection is available.");},
            5=>{if page.calendar.is_empty(){ui.label("No recorded calendar rows are available for this session.");}for row in &page.calendar{show_value(ui,Some(row),"");}},
            _=>{
                let matching:Vec<_>=page.charts.iter().filter(|(key,_)|{
                    let key=key.to_ascii_lowercase();match self.selected_tab{
                        0=>key.contains("price")||key.contains("iti")||key.contains("vwap")||key.contains("bollinger")||key=="es"||key=="es-bb"||key=="vx",
                        1=>key.contains("ema")||key.contains("atr")||key.contains("adx")||key.contains("indicator"),
                        _=>key.contains("cash")||key.contains("pnl")||key.contains("equity")||key.contains("drawdown"),
                    }}).collect();
                if self.selected_tab==2{show_financial(ui,page,"No committed financial summary is available.");}
                if matching.is_empty(){ui.label("No committed chart series has been published for this view.");}
                for (name,chart) in matching{draw_chart(ui,name,chart);}
            }
        }
        if !page.no_coverage.is_empty(){egui::CollapsingHeader::new("Coverage and gaps").default_open(true).show(ui,|ui|{for(key,value)in &page.no_coverage{ui.label(format!("{key}: {value}"));}});}
        egui::CollapsingHeader::new("Read-only observation metrics").show(ui,|ui|{show_value(ui,Some(&page.metrics),"No observer metrics published.");});
    }
}
fn show_financial(ui:&mut egui::Ui,page:&ChartPage,missing:&str){
    if let Some(value)=page.financial.as_ref(){
        let observed=value.get("asOfUtc").and_then(Value::as_str).unwrap_or("not published");
        let revision=value.get("revision").filter(|value|value.is_number()).map(Value::to_string).unwrap_or_else(||"not published".into());
        let history=value.get("marketHistoryThroughUtc").and_then(Value::as_str).unwrap_or("not published");
        ui.label(format!("Financial observed {observed}, ledger revision {revision}; market history through {history}. Independent observations."));
        super::financial_review::live_review(value,&page.value_date).draw(ui,"backtesting-observed-financial-review");
    }
    show_value(ui,page.financial.as_ref(),missing);
}
fn validate_metadata(page:&ChartPage)->Result<usize,String>{
    let bytes=serde_json::to_vec(&(&page.financial,&page.calendar,&page.outlook,&page.no_coverage,&page.metrics,&page.available_value_dates,
        &page.history,&page.logical_utc,&page.worker_generation,&page.session_epoch)).map_err(|_|"Invalid chart metadata.")?.len();
    if bytes>MAX_METADATA_BYTES{return Err("Chart metadata exceeds its retained byte budget.".into());}Ok(bytes)
}
fn priority(key:&str)->usize{match key.to_ascii_lowercase().as_str(){"price"|"es"=>0,"iti"=>1,"vwap"=>2,"ema"=>3,"atr"=>4,"adx"=>5,"cash"=>6,"pnl"=>7,_=>8}}
/// Global bounds apply after merging, not only to a single incoming page.
/// Retain original latest points; no interpolation or indicator calculation.
pub fn bound_page(mut page:ChartPage)->Result<ChartPage,String>{
    let metadata=validate_metadata(&page)?;
    let source=source_paged(&page);
    let source_points=if source&&normal_es(&page){page.source_ticks.len()}else if source{source_series(&page)?.points.len()}else{0};
    if source_points>MAX_SOURCE_POINTS||page.source_ticks.len()!=source_points{return Err("Exact source retention count exceeds finite source bound.".into());}
    let exact_bytes=page.source_ticks.capacity()*std::mem::size_of::<SourceTick>()+page.source_ticks.iter().map(|t|t.event_ns.capacity()+t.available_ns.capacity()+t.price.capacity()).sum::<usize>();
    if exact_bytes>MAX_EXACT_SOURCE_BYTES{return Err("Exact source retention exceeds byte budget.".into());}
    let mut charts:Vec<_>=std::mem::take(&mut page.charts).into_iter().collect();
    charts.sort_by(|a,b|priority(&a.0).cmp(&priority(&b.0)).then(a.0.cmp(&b.0)));
    if charts.len()>MAX_CHARTS{
        for (_,chart) in charts.drain(MAX_CHARTS..){page.retention.omitted_charts+=1;page.retention.omitted_series+=chart.series.len()as u64;
            page.retention.omitted_plot_points+=chart.series.iter().map(|s|s.points.len()as u64).sum::<u64>();}
    }
    for (key,chart) in &charts {
        if key.len()>128||chart.status.len()>4096||chart.series.iter().any(|s|s.name.len()>128||s.color.len()>64){return Err("Chart text exceeds its byte budget.".into());}
    }
    // Round-robin series slots ensure high-volume VWAP/price cannot crowd out
    // ATR, ADX or the four EMA lines on the eight fixed backend charts.
    let mut allowed=vec![0;charts.len()];let mut remaining=MAX_SERIES;
    for round in 0..MAX_SERIES{for(index,(_,chart))in charts.iter().enumerate(){if remaining>0&&chart.series.len()>round{allowed[index]+=1;remaining-=1;}}}
    for(index,(_,chart))in charts.iter_mut().enumerate(){
        for series in chart.series.drain(allowed[index]..){page.retention.omitted_series+=1;page.retention.omitted_plot_points+=series.points.len()as u64;}
    }
    let series:usize=charts.iter().map(|(_,c)|c.series.len()).sum();let quota=MAX_POINTS.min(MAX_TOTAL_POINTS/(series-usize::from(source)).max(1));
    let mut text_bytes=0;let mut points=0;
    for (key,chart) in &mut charts {
        text_bytes+=key.len()+chart.status.len();
        for value in &mut chart.series {
            if !(source&&key=="ES")&&value.points.len()>quota{let omitted=value.points.len()-quota;value.points=value.points.split_off(omitted);page.retention.omitted_plot_points+=omitted as u64;}
            value.points.shrink_to_fit();value.name.shrink_to_fit();value.color.shrink_to_fit();
            points+=value.points.len();text_bytes+=value.name.len()+value.color.len();
        }
        chart.series.shrink_to_fit();chart.status.shrink_to_fit();
    }
    let bytes=metadata+text_bytes+points*std::mem::size_of::<[f64;2]>();
    if points>MAX_TOTAL_POINTS+source_points||bytes>MAX_PLOT_BYTES+source_points*16{return Err("Merged chart snapshot exceeds aggregate byte/point budgets.".into());}
    page.retention.retained_charts=charts.len();page.retention.retained_series=series;page.retention.retained_points=points;
    page.retention.plot_bytes=bytes;page.retention.metadata_bytes=metadata;
    page.retention.exact_source_bytes=exact_bytes;
    page.display_truncated|=page.retention.omitted_charts>0||page.retention.omitted_series>0||page.retention.omitted_plot_points>0;
    page.charts=charts.into_iter().collect();Ok(page)
}
fn text(value:&Value)->String {value.as_str().map(str::to_owned).unwrap_or_else(||value.to_string())}
fn show_value(ui:&mut egui::Ui,value:Option<&Value>,missing:&str){match value {
    Some(Value::Object(fields))=>{egui::Grid::new(ui.next_auto_id()).striped(true).show(ui,|ui|{for(key,value)in fields{ui.label(key);
        if value.is_array()||value.is_object(){egui::CollapsingHeader::new(format!("{key} details")).show(ui,|ui|show_value(ui,Some(value),missing));}else{ui.label(text(value));}ui.end_row();}});},
    Some(Value::Array(values))=>{for value in values{show_value(ui,Some(value),missing);}},
    Some(value) if !value.is_null()=>{ui.label(text(value));},_=>{ui.label(missing);}
}}
/// Center-chart UTC coordinates rendered in the market's DST-aware Eastern zone.
pub fn market_axis_label(utc_seconds:f64)->String {
    chrono::DateTime::from_timestamp(utc_seconds as i64,0)
        .map(|utc|utc.with_timezone(&chrono_tz::America::New_York).format("%m-%d %H:%M").to_string()).unwrap_or_default()
}
fn draw_chart(ui:&mut egui::Ui,name:&str,chart:&ChartSnapshot){
    ui.strong(name);if !chart.status.is_empty(){ui.label(&chart.status);}
    let mut plot=egui_plot::Plot::new(("backtesting-history-chart",name)).height(220.0)
        .legend(egui_plot::Legend::default()).x_axis_formatter(|mark,_|market_axis_label(mark.value));
    if chart.start<chart.end{plot=plot.include_x(chart.start).include_x(chart.end);}
    if let Some(min)=chart.minimum{plot=plot.include_y(min);}if let Some(max)=chart.maximum{plot=plot.include_y(max);}
    plot.show(ui,|plot|{for series in &chart.series{plot.line(egui_plot::Line::new(&series.name,egui_plot::PlotPoints::from(series.points.clone())).color(crate::market_charts::series_color(&series.color)));}});
}
pub fn route(cursor:Option<&str>,date:Option<&str>)->Result<String,String>{
    let mut route="/api/backtesting/run/charts?limit=2048".to_owned();
    if let Some(cursor)=cursor {if cursor.len()>2048{return Err("Chart history cursor exceeds its bounded limit.".into());}route.push_str("&after=");for byte in cursor.bytes(){if byte.is_ascii_alphanumeric()||b"-_.~".contains(&byte){route.push(byte as char);}else{route.push_str(&format!("%{byte:02X}"));}}}
    if let Some(date)=date {chrono::NaiveDate::parse_from_str(date,"%Y-%m-%d").map_err(|_|"Invalid historical chart date.")?;route.push_str("&valueDate=");route.push_str(date);}
    Ok(route)
}
pub fn retained_route(id:&str,cursor:Option<&str>,date:Option<&str>)->Result<String,String>{
    uuid::Uuid::parse_str(id).map_err(|_|"Invalid retained chart run UUID.")?;
    Ok(route(cursor,date)?.replacen("/api/backtesting/run/charts",&format!("/api/backtesting/runs/{id}/charts"),1))
}
