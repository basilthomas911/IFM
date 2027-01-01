//! Original read-only Case01 chart publication, not a reconstructed market fixture.
//! Exercises the normal HTTP read boundary and ordinary chart/Outlook projectors.
use ifm_ui_egui::{backtesting::{charts::ChartPage, observation::resident_outlook}, models::{trade_contracts::{FuturesBbSignalReadModel,MarketOutlookReadModel},wire_types::DecimalText}};

#[test]
fn published_numeric_decimals_reach_ordinary_bands_and_outlook() {
    let raw:serde_json::Value=serde_json::from_str(include_str!("fixtures/research_nov09_published_market_display.json")).unwrap();
    let rows:Vec<FuturesBbSignalReadModel>=serde_json::from_value(raw["bollingerHistory"].clone()).unwrap();
    assert_eq!(rows.len(),40);
    let day=chrono::NaiveDate::parse_from_str(raw["valueDate"].as_str().unwrap(),"%Y-%m-%d").unwrap();
    let bands=ifm_ui_egui::services::market_history::bands(day,&rows).unwrap();
    assert!(!bands.series.is_empty());
    assert!(bands.series.iter().any(|series|!series.points.is_empty()));
    let outlook:MarketOutlookReadModel=serde_json::from_value(raw["outlook"].clone()).unwrap();
    assert_eq!(outlook.value_date.unwrap().as_str(),"2026-11-09");
    let page:ChartPage=serde_json::from_value(raw).unwrap();
    let mut dashboard=ifm_ui_egui::shell::Dashboard::default();
    resident_outlook(&mut dashboard,&page).unwrap();
    assert!(!dashboard.outlook_cells.is_empty());
    assert!(dashboard.outlook_cells.values().any(|cell|!cell.value.is_empty()&&cell.value!="N/A"));
}

#[test]
fn decimal_boundary_keeps_numeric_and_string_precision_and_rejects_other_types() {
    let text="12345678901234567890.12345678";
    for json in [text.to_owned(),format!("\"{text}\"")] {
        let actual:DecimalText=serde_json::from_str(&json).unwrap();
        assert_eq!(actual.as_str(),text);
        assert_eq!(serde_json::to_string(&actual).unwrap(),format!("\"{text}\""));
    }
    for json in ["true","[]","{}","null","\"not a decimal\""] {
        assert!(serde_json::from_str::<DecimalText>(json).is_err());
    }
}
