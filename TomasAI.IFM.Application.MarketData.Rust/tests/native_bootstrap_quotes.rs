//! Exact quote qualification at the setup-only boundary; no execution IV.
use ifm_market_data_native::{
    dataset::bootstrap_quotes::midpoint,
    latest::{QuoteValue, Tick},
    reference::decimal,
};
fn quote(bid: Option<i64>, ask: Option<i64>, at: i64) -> Tick<QuoteValue> {
    Tick {
        sequence: 1,
        event_ticks: at,
        receive_ticks: at,
        value: QuoteValue {
            bid,
            ask,
            bid_size: 0,
            ask_size: 0,
            bid_count: 0,
            ask_count: 0,
            local_received_ticks: at,
        },
    }
}
#[test]
fn exact_midpoint_handles_nanounits_and_largest_provider_prices_without_overflow() {
    for (bid, ask, expected) in [
        (1, 1, "0.000000001"),
        (1, 2, "0.0000000015"),
        (6_000_000_000_000, 6_000_250_000_000, "6000.125"),
        (i64::MAX, i64::MAX, "9223372036.854775807"),
    ] {
        let actual = midpoint(quote(Some(bid), Some(ask), 100), 100).unwrap();
        assert_eq!(
            actual.compare(decimal::parse(expected).unwrap()),
            Some(std::cmp::Ordering::Equal)
        );
    }
}
#[test]
fn missing_crossed_nonpositive_future_and_stale_quotes_are_never_bootstrap_prices() {
    for (bid, ask) in [
        (None, Some(2)),
        (Some(1), None),
        (Some(0), Some(1)),
        (Some(-1), Some(2)),
        (Some(3), Some(2)),
    ] {
        assert!(midpoint(quote(bid, ask, 100), 100).is_none());
    }
    assert!(midpoint(quote(Some(1), Some(2), 101), 100).is_none());
    assert!(midpoint(quote(Some(1), Some(2), 100), 9_000_000_100).is_some());
    assert!(midpoint(quote(Some(1), Some(2), 100), 9_000_000_101).is_none());
    assert!(midpoint(quote(Some(1), Some(2), i64::MIN), i64::MAX).is_none());
}

#[test]
fn bootstrap_midpoint_matches_every_actual_clr_decimal_bit_pattern() {
    let rows: serde_json::Value =
        serde_json::from_str(include_str!("../baseline/bootstrap-midpoints.json")).unwrap();
    assert_eq!(rows.as_array().unwrap().len(), 105);
    for row in rows.as_array().unwrap() {
        let bid = row["bid"].as_i64().unwrap();
        let ask = row["ask"].as_i64().unwrap();
        let actual = midpoint(quote(Some(bid), Some(ask), 100), 100).unwrap();
        let expected: Vec<u32> = row["bits"]
            .as_array()
            .unwrap()
            .iter()
            .map(|n| n.as_u64().unwrap() as u32)
            .collect();
        assert_eq!(
            actual.bits.as_slice(),
            expected.as_slice(),
            "bid={bid}; ask={ask}"
        );
    }
}

#[test]
fn reviewed_clock_lead_is_bounded_and_does_not_extend_staleness(){
 use ifm_market_data_native::dataset::bootstrap_quotes::midpoint_with_lead;
 let now=10_000_000_000;
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now+20_000_000),now,2000).is_some());
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now+20_000_001),now,2000).is_none());
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now+1),now,0).is_none());
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now-9_000_000_001),now,2000).is_none());
 assert!(midpoint_with_lead(quote(Some(3),Some(2),now),now,2000).is_none());
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now),now,2001).is_none());
 assert!(midpoint_with_lead(quote(Some(1),Some(2),now),now,-1).is_none());
}

#[test]
fn canonical_mark_respects_reviewed_lead_without_masking_stale_or_crossed_quotes(){
 use ifm_market_data_native::{dataset::live::RawPrices,latest::price_policy::{calculate,calculate_with_lead}};
 let now=10_000_000_000;let raw=|at|RawPrices{generation:1,trade:None,quote:Some(quote(Some(1000000000),Some(2000000000),at))};
 assert!(calculate(raw(now+1),false,now,1_000_000).unwrap().is_none());
 assert!(calculate_with_lead(raw(now+20_000_000),false,now,1_000_000,2000).unwrap().is_some());
 assert!(calculate_with_lead(raw(now+20_000_001),false,now,1_000_000,2000).unwrap().is_none());
 assert!(calculate_with_lead(raw(now-1_000_001),false,now,1_000_000,2000).unwrap().is_none());
 let crossed=RawPrices{generation:1,trade:None,quote:Some(quote(Some(3),Some(2),now))};
 assert_eq!(calculate_with_lead(crossed,true,now,1_000_000,2000),Err("InvalidFuturesOptionQuote"));
}
