//! Actual normal C# web-JSON Market Outlook, including acronym properties.
use ifm_ui_egui::{models::trade_contracts::{MarketOutlookReadModel,FuturesRsiSignalReadModel,FuturesTdiSignalReadModel,FuturesTradeSignalV2ReadModel},services::outlook};
use serde_json::json;

#[test]
fn genuine_csharp_web_outlook_keeps_rsi_and_tdi_values_through_normal_projector() {
    let source:MarketOutlookReadModel=serde_json::from_str(include_str!("fixtures/research_nov09_complete_outlook_web.json")).unwrap();
    assert_eq!(source.futures_rsi_signal.as_ref().unwrap().rsi,Some(56.63710989049946));
    assert!(source.futures_tdi_signal.as_ref().unwrap().tdi.is_some());
    assert!(source.futures_tdi_signal.as_ref().unwrap().tdi_strength.is_some());
    let projected=outlook::project(&source,false,chrono::Utc::now()).unwrap();
    assert_eq!(projected.cells["rsi"].value,"56.64");
    for key in ["tdiDirection","tdiStrength","tdiMarketState","tdiCross","tdiDivergence"] {
        let value=&projected.cells[key].value;
        assert!(!value.is_empty()&&value!="N/A"&&value!="Warming","{key}: {value}");
    }
}

#[test]
fn rsi_acronym_http_spellings_and_legacy_spellings_remain_compatible() {
    for key in ["rsi","rSI","RSI"] {
        let source:FuturesRsiSignalReadModel=serde_json::from_value(json!({key:57.25})).unwrap();
        assert_eq!(source.rsi,Some(57.25),"{key}");
    }
}

#[test]
fn tdi_acronym_http_spellings_and_legacy_spellings_remain_compatible() {
    for (direction,strength) in [("tdi","tdiStrength"),("tDI","tDIStrength"),("TDI","TDIStrength")] {
        let source:FuturesTdiSignalReadModel=serde_json::from_value(json!({direction:"UpTrending",strength:"High"})).unwrap();
        assert!(source.tdi.is_some(),"{direction}");
        assert!(source.tdi_strength.is_some(),"{strength}");
    }
}

#[test]
fn trade_signal_acronyms_accept_web_json_without_changing_legacy_output_names() {
    let source:FuturesTradeSignalV2ReadModel=serde_json::from_value(json!({"rsi":57.25,"rsiSlope":0.5,"mdi":42.0,"tdi":"UpTrending","tdiStrength":"High"})).unwrap();
    assert_eq!(source.rsi,Some(57.25));assert_eq!(source.rsi_slope,Some(0.5));assert_eq!(source.mdi,Some(42.0));assert!(source.tdi.is_some());assert!(source.tdi_strength.is_some());
    let output=serde_json::to_value(&source).unwrap();assert!(output.get("rSI").is_some());assert!(output.get("rsi").is_none());
    for (rsi,tdi,strength) in [("rSI","tDI","tDIStrength"),("RSI","TDI","TDIStrength")] {
        let old:FuturesTradeSignalV2ReadModel=serde_json::from_value(json!({rsi:57.25,tdi:"UpTrending",strength:"High"})).unwrap();
        assert_eq!(old.rsi,source.rsi);assert_eq!(old.tdi,source.tdi);assert_eq!(old.tdi_strength,source.tdi_strength);
    }
}
