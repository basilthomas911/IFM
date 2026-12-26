//! Cross-process presentation qualification against a run-owned HTTP observer.
//! Uses the ordinary capability client, display caches, Development formatter and egui draw functions.
use eframe::egui;
use ifm_ui_egui::{backtesting::{ControlClient,WorkerEndpoint,observation::{ObservationCache,decode_shell_publication,shell_chart},charts::ChartCache},market_charts,market_outlook};

fn main()->Result<(),Box<dyn std::error::Error>> {
    let descriptor=std::env::args().nth(1).ok_or("Worker endpoint descriptor required")?;
    let endpoint:WorkerEndpoint=serde_json::from_slice(&std::fs::read(descriptor)?)?;
    let client=ControlClient::for_run(&endpoint)?;
    let mut observations=ObservationCache::default();observations.bind(&endpoint.run_id,endpoint.generation);
    let initial=client.request("GET","/api/backtesting/run/publications",None)?;
    let page=observations.merge(initial,false)?;
    let (_,mut dashboard,sidebar)=decode_shell_publication(&page)?;
    if dashboard.outlook_cells.get("closePrice").is_none_or(|cell|cell.value!="6001.25") {
        return Err("Ordinary Market Outlook formatter did not receive the produced ES close".into());
    }
    let console_count=sidebar.status_rows.len();
    if console_count<2{return Err("Appended normal status transitions are missing".into());}
    let route=observations.console_route("/api/backtesting/run/publications");
    let again=observations.merge(client.request("GET",&route,None)?,false)?;
    let (_,_,follow)=decode_shell_publication(&again)?;
    if follow.status_rows.len()!=console_count{return Err("Console polling duplicated or lost original transitions".into());}
    let mut charts=ChartCache::default();charts.bind(&endpoint.run_id,endpoint.generation);
    charts.merge(client.request("GET","/api/backtesting/run/charts",None)?)?;
    let published=charts.page.as_ref().ok_or("No chart publication")?;
    for (key,tab) in [("price","ES"),("bollinger","ES-BB"),("vx","VX")] {
        let source=published.charts.get(key).ok_or(format!("Missing actual {tab} chart series"))?;
        if source.series.is_empty(){return Err(format!("Empty {tab} chart series").into());}
        dashboard.market_charts.insert(tab.into(),shell_chart(source)?);
    }
    let vx=&dashboard.market_charts["VX"];
    let bb=&published.charts["bollinger"];
    for (line,(name,color)) in bb.series.iter().zip([("ES Close","Yellow"),("20 EMA","Blue"),("Upper Band","Green"),("Lower Band","Red")]) {
        if line.name!=name||line.color!=color||line.points.len()!=40{return Err("DailyBB history does not match ordinary Development names/colors/latest40dates".into());}
        if line.points.iter().any(|point|point[0]%86400.0!=0.0){return Err("DailyBB dates must use ordinary UTC-midnight coordinates".into());}
    }
    if bb.series.len()!=4||bb.series[0].points.last().is_none_or(|point|point[1]!=6001.25){return Err("Actual provisionalDailyclose did not survive ordinary bands formatter".into());}
    if vx.series.len()!=2||!vx.series.iter().any(|line|line.name=="Front month · VX20261118"&&line.points.iter().any(|p|p[1]==18.25))
        ||!vx.series.iter().any(|line|line.name=="Back month · VX20261216"&&line.points.iter().any(|p|p[1]==19.5)) {
        return Err("Authoritative front/back VX prices did not survive the HTTP/native display path".into());
    }
    let context=egui::Context::default();let mut shape_counts=Vec::new();
    for mut selected in 0..3 {
        let output=context.run(egui::RawInput{screen_rect:Some(egui::Rect::from_min_size(egui::Pos2::ZERO,egui::vec2(1100.0,900.0))),..Default::default()},|ctx|{
            egui::CentralPanel::default().show(ctx,|ui|{
                market_outlook::draw(ui,&dashboard);
                market_charts::draw(ui,&dashboard.market_charts,&mut selected);
            });
        });
        if output.shapes.is_empty(){return Err("The ordinary native egui draw path emitted no display geometry".into());}
        shape_counts.push(output.shapes.len());
    }
    if client.request("POST","/api/backtesting/run/publications",Some(&serde_json::json!({}))).is_ok(){return Err("Read-only UI capability accepted mutation".into());}
    let mut wrong=endpoint.clone();wrong.generation+=1;
    if ControlClient::for_run(&wrong)?.request("GET","/api/backtesting/run/charts",None).is_ok(){return Err("Chart generation fence failed".into());}
    println!("{}",serde_json::json!({"RunId":endpoint.run_id,"Generation":endpoint.generation,
        "OrdinaryCapabilityHttpClient":true,"OrdinaryOutlookFormatter":true,"NativeEguiDraw":true,
        "Charts":["ES","ES-BB","VX"],"VxContracts":["VX20261118","VX20261216"],"ConsoleMessages":console_count,
        "ConsoleFollowDeduplicated":true,"ReadOnlyAndGenerationFences":true,"ShapeCounts":shape_counts,
        "DevelopmentStarted":false,"FinancialLifecycleStarted":false}));
    Ok(())
}
