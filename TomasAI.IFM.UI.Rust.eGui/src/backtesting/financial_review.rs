//! Bounded presentation of published financial numbers. No fill/chart arithmetic,
//! inferred wins, cumulative-to-daily conversion or missing-value zero defaults.
use eframe::egui;
use serde_json::Value;

#[derive(Debug,PartialEq,Eq)]
pub struct ReviewMetric {pub label:&'static str,pub value:Option<String>}
#[derive(Debug,PartialEq,Eq)]
pub struct FinancialReview {pub scope:String,pub status:String,pub metrics:Vec<ReviewMetric>}

fn field<'a>(value:&'a Value,key:&str)->Option<&'a Value>{value.as_object()?.iter().find(|(name,_)|name.eq_ignore_ascii_case(key)).map(|(_,value)|value)}
fn number(value:&Value,keys:&[&str])->Option<String>{keys.iter().find_map(|key|field(value,key).filter(|v|v.is_number()).map(Value::to_string))}
fn text<'a>(value:&'a Value,key:&str)->Option<&'a str>{field(value,key)?.as_str()}
fn metrics(value:&Value)->Vec<ReviewMetric>{
    [
        ("Cash (USD)",&["LedgerCashUsd","CashUsd"][..]),
        ("Gross realized P&L (USD)",&["GrossPnlUsd"][..]),
        ("Commissions / fees (USD)",&["CommissionsUsd","FeesUsd"][..]),
        ("Net realized P&L (USD)",&["NetPnlUsd"][..]),
        ("Established trades",&["EstablishedTrades"][..]),
        ("Closed trades",&["ClosedTrades"][..]),
        ("Open positions",&["OpenPositions"][..]),
        ("Winning trades",&["WinningTrades"][..]),
        ("Losing trades",&["LosingTrades"][..]),
        ("Net win rate (%)",&["NetWinRatePercent"][..]),
        ("Ledger maximum drawdown (USD)",&["MaximumDrawdownUsd"][..]),
    ].into_iter().map(|(label,keys)|ReviewMetric {label,value:number(value,keys)}).collect()
}

pub fn terminal_review(output:&Value,run_id:&str,generation:i64)->Option<FinancialReview>{
    let run=field(output,"run")?;
    if text(run,"runId")?!=run_id || field(run,"generation")?.as_i64()?!=generation{return None;}
    let finance=field(field(output,"results")?,"Financial")?;
    if !finance.is_object(){return None;}
    let input=field(output,"effectiveInput");
    let first=input.and_then(|v|text(v,"startDate"));let last=input.and_then(|v|text(v,"endDateInclusive"));
    let scope=match (first,last){(Some(first),Some(last)) if first==last=>format!("Run total — {first}"),
        (Some(first),Some(last))=>format!("Run total — {first} through {last}; no per-day breakdown published"),
        _=>"Run total — date scope not published".into()};
    let status=match field(finance,"Reconciled").and_then(Value::as_bool){Some(true)=>"Final financial reconciliation passed",Some(false)=>"Financial reconciliation failed — inspect recorded differences",None=>"Financial reconciliation status not published"};
    Some(FinancialReview {scope,status:status.into(),metrics:metrics(finance)})
}

pub fn live_review(finance:&Value,value_date:&str)->FinancialReview{
    FinancialReview {scope:format!("Current run/fund observation — viewed market date {value_date}; cumulative values"),
        status:field(finance,"NoCoverage").and_then(Value::as_str).filter(|s|!s.is_empty()).unwrap_or("Observed projection; final reconciliation is separate").into(),metrics:metrics(finance)}
}

impl FinancialReview {
    pub fn draw(&self,ui:&mut egui::Ui,id:&str){
        ui.strong("Financial review");ui.label(&self.scope);ui.label(&self.status);
        egui::Grid::new(id).num_columns(2).spacing([20.0,4.0]).show(ui,|ui|{
            for metric in &self.metrics {ui.label(metric.label);ui.monospace(metric.value.as_deref().unwrap_or("Not published"));ui.end_row();}
        });
        ui.small("Numbers are published by the backend. Missing win/loss or drawdown statistics are not inferred from chart points or fills. Ledger drawdown is not a complete intratrade drawdown curve.");
    }
}
