//! UTC source instants are immutable; only shell plot coordinates are Eastern wall time.
use ifm_ui_egui::backtesting::{charts::market_axis_label,observation::decode_shell_publication};
use serde_json::{json,Value};
const ORIGINAL:&str=include_str!("../../test-support/BacktestingUi/genuine-64c4-original-live-publications-v1.json");
#[test]
fn shell_and_center_label_the_same_utc_instant_in_eastern_across_dst_and_date_boundaries(){
    for (instant,expected) in [("2026-11-04T17:55:00Z","11-04 12:55"),("2026-07-01T17:55:00Z","07-01 13:55"),
        ("2026-11-04T02:30:00Z","11-03 21:30"),("2026-07-01T02:30:00Z","06-30 22:30"),
        ("2026-03-08T06:59:00Z","03-08 01:59"),("2026-03-08T07:01:00Z","03-08 03:01")] {
        let utc=chrono::DateTime::parse_from_rfc3339(instant).unwrap().to_utc();let seconds=utc.timestamp() as f64;
        let mut value:Value=serde_json::from_str(ORIGINAL).unwrap();
        value["snapshot"]["signals"]=json!([{"identity":"published-original","utcSeconds":seconds,"marketSeconds":seconds,
            "price":6000.25,"direction":"Up","tooltip":"original"}]);
        value["snapshot"]["graphStartUtc"]=json!(seconds);value["snapshot"]["graphEndUtc"]=json!(seconds+60.0);
        value["snapshot"]["graphStartMarket"]=json!(seconds);value["snapshot"]["graphEndMarket"]=json!(seconds+60.0);
        let original=value.clone();let (snapshot,_,_)=decode_shell_publication(&value).unwrap();
        assert_eq!(value,original);assert_eq!(snapshot.signals[0].utc_seconds,seconds);
        assert_eq!(snapshot.graph_start_utc,seconds);assert_eq!(snapshot.graph_end_utc,seconds+60.0);
        let wall=snapshot.signals[0].market_seconds.unwrap();
        assert_eq!(wall,ifm_ui_egui::services::market_history::market_seconds(utc));
        let left=chrono::DateTime::from_timestamp(wall as i64,0).unwrap().format("%m-%d %H:%M").to_string();
        assert_eq!(left,expected);assert_eq!(market_axis_label(seconds),left);
        assert_eq!(snapshot.graph_start_market,Some(wall));
    }
}
#[test]
fn original_genuine_publication_retains_source_ids_prices_and_utc_times(){
    let value:Value=serde_json::from_str(ORIGINAL).unwrap();let (snapshot,_,_)=decode_shell_publication(&value).unwrap();
    for (point,original) in snapshot.signals.iter().zip(value["snapshot"]["signals"].as_array().unwrap()){
        assert_eq!(point.utc_seconds,original["utcSeconds"].as_f64().unwrap());
        assert_eq!(point.price,original["price"].as_f64().unwrap());assert_eq!(point.identity,original["identity"].as_str().unwrap());
    }
}
