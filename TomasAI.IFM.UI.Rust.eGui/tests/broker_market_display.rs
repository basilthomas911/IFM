use ifm_ui_egui::{
    backend::{codec, contracts::ExactDecimal, schema::Registry},
    services::{broker_market_display, broker_preview, option_draft::Selected},
    wire,
};
use serde_json::Value as Json;

#[test]
fn populated_chain_summary_retains_backend_decimal_scale_and_days() {
    use ifm_ui_egui::models::{trade_contracts::EvaluatedOptionChainReadModel, wire_types::DecimalText};
    let row=EvaluatedOptionChainReadModel {
        contracts:Some(vec![]),
        atm_implied_volatility:Some(DecimalText("0.22100".into())),
        daily_price_change:Some(DecimalText("-12.50".into())),
        daily_price_change_fraction:Some(DecimalText("-0.00200".into())),
        days_to_expiry:Some(35),
        ..Default::default()
    };
    let display=serde_json::to_value(broker_market_display::market(&row).unwrap()).unwrap();
    assert_eq!(display["atmImpliedVolatility"],"0.22100");
    assert_eq!(display["dailyPriceChange"],"-12.50");
    assert_eq!(display["dailyPriceChangeFraction"],"-0.00200");
    assert_eq!(display["daysToExpiry"],35);
}


/// Verifies that copied grid documents match hybrid decimal text offsets and fields.
#[test]
fn copied_grid_documents_match_hybrid_decimal_text_offsets_and_fields() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/fixtures/backend");
    let r = Registry::compiled().unwrap();
    let read = |name: &str| std::fs::read(root.join(format!("{name}.msgpack"))).unwrap();
    let market = ifm_ui_egui::services::parameters::document(
        &r,
        "TomasAI.IFM.Domain.MarketData.Shared.ViewModels.EvaluatedOptionChainReadModel",
        &codec::decode(&read("broker-market-input")).unwrap(),
        true,
    )
    .unwrap();
    let expected: Json = wire::decode(&read("broker-market-display")).unwrap();
    assert_eq!(
        serde_json::to_value(
            broker_market_display::market(&serde_json::from_value(market).unwrap()).unwrap()
        )
        .unwrap(),
        expected
    );
    let row: Json =
        serde_json::from_slice(&std::fs::read(root.join("broker-market-leg-input.json")).unwrap())
            .unwrap();
    let decimal = |key: &str| {
        if row[key].is_null() {
            None
        } else {
            Some(ExactDecimal::parse(&row[key].to_string()).unwrap())
        }
    };
    let leg = Selected {
        quote: broker_preview::Leg {
            contract: row["ContractId"].as_str().unwrap().into(),
            side: row["Sign"].as_i64().unwrap() as i32,
            strike: decimal("Strike"),
            is_call: row["IsCall"].as_bool().unwrap(),
            is_future: row["IsFuture"].as_bool().unwrap(),
            bid: decimal("Bid"),
            ask: decimal("Ask"),
            delta: row["Delta"].as_f64(),
            vega: row["Vega"].as_f64(),
            multiplier: decimal("Multiplier"),
        },
        role: row["Role"].as_str().unwrap().into(),
        quote_at: serde_json::from_value(row["QuoteAtUtc"].clone()).unwrap(),
        frozen: row["Frozen"].as_bool().unwrap(),
    };
    let expected: Json = wire::decode(&read("broker-market-leg-display")).unwrap();
    assert_eq!(
        serde_json::to_value(broker_market_display::leg(&leg).unwrap()).unwrap(),
        expected
    );
    assert_eq!(
        broker_market_display::quote_inputs(&[leg]).unwrap(),
        serde_json::to_string(&serde_json::json!([expected])).unwrap()
    );
}


/// Verifies that quote age uses only api instants and never the workstation clock.
#[test]
fn quote_age_uses_only_api_instants_and_never_the_workstation_clock() {
    assert_eq!(
        broker_market_display::quote_age("2026-10-26T08:30:01-04:00", "2026-10-26T12:30:00Z"),
        "1s"
    );
    assert_eq!(
        broker_market_display::quote_age("2026-10-26T12:30:00Z", "2026-10-26T12:30:01Z"),
        "0s"
    );
    assert_eq!(
        broker_market_display::quote_age("", "2026-10-26T12:30:01Z"),
        "Unavailable"
    );
}
