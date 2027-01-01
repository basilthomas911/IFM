use eframe::egui;
use serde_json::Value;
pub fn validate_financial_catalog(value:&Value)->Result<(),String>{
 if value["schema"]!="Backtesting.QualifiedFinancialReferences.v1"||value["evidenceScope"]!="QualifiedHistoricalSP13Reference"||value["currentRunFinancialEffects"]!="NotEstablishedByHistoricalReferences"||value["financialExecutionEnabled"]!=false{return Err("Financial references have an invalid historical/read-only scope.".into());}
 if value["references"].as_array().is_none_or(|r|r.len()>32)||serde_json::to_vec(value).map_err(|_|"Invalid financial references")?.len()>2*1024*1024{return Err("Financial references exceed their display bounds.".into());}Ok(())
}
fn text<'a>(v:&'a Value,key:&str)->&'a str{v[key].as_str().unwrap_or("Not published")}
pub fn draw_financial_catalog(ui:&mut egui::Ui,value:&Value,selected:&mut usize){
 ui.strong("Recorded financial receipts • SP13");ui.label("Historical qualified evidence only. These references do not establish submission, fills or closure for the current run.");
 let Some(rows)=value["references"].as_array()else{ui.label("No financial references were published.");return;};if rows.is_empty(){ui.label("No qualified historical references are registered.");return;}*selected=(*selected).min(rows.len()-1);
 egui::ComboBox::from_id_salt("historical-financial-reference").selected_text(text(&rows[*selected],"referenceId")).show_ui(ui,|ui|{for(i,row)in rows.iter().enumerate(){ui.selectable_value(selected,i,text(row,"referenceId"));}});
 let case=&rows[*selected]["evidence"];ui.label(format!("{} • {} • {}",text(case,"strategy"),text(case,"contract"),text(case,"status")));ui.label(text(case,"statusBasis"));ui.small(format!("Original run {} • source epoch {} • generation {}",text(case,"sourceRunId"),text(case,"sourceEpoch"),case["controlGeneration"]));
 egui::Grid::new("recorded-financial-values").striped(true).show(ui,|ui|{for(label,key)in[("Cash (USD)","cashUsd"),("Gross realized P&L (USD)","grossRealizedPnlUsd"),("Fees (USD)","feesUsd"),("Net realized P&L (USD)","netRealizedPnlUsd")]{ui.label(label);ui.monospace(case["financial"][key].as_number().map(ToString::to_string).unwrap_or_else(||"Not published".into()));ui.end_row();}});
 if let Some(receipts)=case["receipts"].as_array(){egui::Grid::new("recorded-financial-receipts").striped(true).show(ui,|ui|{for label in["Actual effect","Receipt ID","Parent receipt"]{ui.strong(label);}ui.end_row();for receipt in receipts{ui.label(text(receipt,"effect"));ui.monospace(text(receipt,"receiptId"));ui.monospace(text(receipt,"parentReceiptId"));ui.end_row();}});}
 egui::CollapsingHeader::new("Original receipts, closure and source pins").show(ui,|ui|{ui.monospace(serde_json::to_string_pretty(case).unwrap_or_default());});
}
