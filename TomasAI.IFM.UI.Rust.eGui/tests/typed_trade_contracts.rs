#[allow(dead_code)]
#[path = "support/monitor_display_baseline.rs"]
mod monitor_display;
use ifm_ui_egui::{
    backend::{codec, schema::Registry},
    models::{trade_contracts::*, trade_presentation::DisplayRecord, wire_types::FromBackend},
    wire,
};
use serde::Serialize;

#[test]
fn nullable_feature_array_preserves_missing_values_and_appended_monitoring_is_typed() {
    let mut fields = vec![rmpv::Value::Nil; 19];
    fields[17] = rmpv::Value::Array(vec![1.5.into(), rmpv::Value::Nil, 2.5.into()]);
    let evidence = EsMorningEntryEvidence::from_backend(&rmpv::Value::Array(fields)).unwrap();
    assert_eq!(evidence.features, Some(vec![Some(1.5), None, Some(2.5)]));
    let legacy = StrategyPositionSnapshot::from_backend(&rmpv::Value::Array(vec![rmpv::Value::Nil; 26])).unwrap();
    assert!(legacy.morning_monitoring.is_none());
    assert!(legacy.es_daily_monitoring.is_none());
    let current = StrategyPositionSnapshot { es_daily_monitoring: Some(EsDailyPositionMonitoring {
        policy: Some("ES.Daily.MorningBull.GuardedEntry.v1".into()), ..Default::default()
    }), ..legacy };
    let document = serde_json::to_value(&current).unwrap();
    assert_eq!(document["esDailyMonitoring"]["policy"], "ES.Daily.MorningBull.GuardedEntry.v1");
}


/// Server-owned workflow lineage can be appended without changing existing order fields.
#[test]
fn appended_strategy_workflow_identity_preserves_trade_order_decoding() {
    let mut fields = vec![rmpv::Value::Nil; 30];
    fields[0] = 1u16.into();
    fields[2] = 7i32.into();
    fields[6] = "StrategyWorkflow".into();
    let previous = TradeOrderDefinition::from_backend(&rmpv::Value::Array(fields.clone())).unwrap();
    fields.push("01a1c348-260f-728e-9d02-d2c5061908ef".into());
    let mut current = TradeOrderDefinition::from_backend(&rmpv::Value::Array(fields)).unwrap();
    assert_eq!(
        current.strategy_workflow_id.as_deref(),
        Some("01a1c348-260f-728e-9d02-d2c5061908ef")
    );
    current.strategy_workflow_id = None;
    assert_eq!(current, previous);
    assert_eq!(current.revision, Some(7));
    assert_eq!(current.origin.as_deref(), Some("StrategyWorkflow"));
}

/// The appended futures watermark preserves older saved plans and their existing fields.
#[test]
fn futures_trailing_watermark_decodes_with_and_without_the_appended_slot() {
    let mut fields = vec![rmpv::Value::Nil; 20];
    fields[0] = 1i32.into();
    let previous = StrategyTradePlanSnapshot::from_backend(&rmpv::Value::Array(fields.clone())).unwrap();
    assert!(previous.futures_trailing_extreme_price.is_none());
    let registry = Registry::compiled().unwrap();
    let legacy = ifm_ui_egui::services::parameters::document(
        &registry, StrategyTradePlanSnapshot::KIND, &rmpv::Value::Array(fields.clone()), true,
    ).unwrap();
    assert!(legacy["FuturesTrailingExtremePrice"].is_null());
    assert!(ifm_ui_egui::services::parameters::document(
        &registry, StrategyTradePlanSnapshot::KIND, &rmpv::Value::Array(fields[..19].to_vec()), true,
    ).is_err());
    fields.push("5012.25".into());
    let mut current = StrategyTradePlanSnapshot::from_backend(&rmpv::Value::Array(fields)).unwrap();
    assert!(current.futures_trailing_extreme_price.is_some());
    current.futures_trailing_extreme_price = None;
    assert_eq!(current, previous);
}

/// Overshoot modes preserve the numeric backend contract and expose their names in typed and schema views.
#[test]
fn iti_overshoot_modes_decode_and_display_without_changing_legacy_values() {
    let registry = Registry::compiled().unwrap();
    let names = [
        "Trending",
        "TrendExtremeChanged",
        "TrendDirectionChanged",
        "TrendReversalChanged",
        "PredictedIntervalChanged",
        "HoldTradeChanged",
        "InTradeChanged",
        "TrendOvershootExtended",
        "TrendOvershootReversal",
    ];
    for (number, name) in names.iter().enumerate() {
        let mode = IntrinsicTimeModeType::from_backend(&rmpv::Value::from(number as i64)).unwrap();
        assert_eq!(mode.label(), *name);
        assert_eq!(
            registry
                .enum_name(IntrinsicTimeModeType::KIND, number as i64)
                .unwrap(),
            *name
        );
        let text = serde_json::to_string(&mode).unwrap();
        assert_eq!(serde_json::from_str::<IntrinsicTimeModeType>(&text).unwrap(), mode);
        assert_eq!(
            serde_json::from_str::<IntrinsicTimeModeType>(&number.to_string()).unwrap(),
            mode
        );
    }
    assert_eq!(
        IntrinsicTimeModeType::from_backend(&rmpv::Value::from(99)).unwrap(),
        IntrinsicTimeModeType::Unrecognized(99)
    );
}


/// Provides assert parity for the typed trade contracts implementation.
fn assert_parity<T: FromBackend + Serialize>(name: &str, history: bool)
where
    T: ifm_ui_egui::models::trade_presentation::PresentationValue,
{
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join(format!("tests/fixtures/backend/{name}.msgpack"));
    let bytes = std::fs::read(path).unwrap();
    let backend = codec::decode(&bytes).unwrap();
    let registry = Registry::compiled().unwrap();
    let named = monitor_display::named(&registry, T::KIND, &backend).unwrap();
    let expected = if history {
        monitor_display::plan_history(&named)
    } else {
        monitor_display::document(&named)
    };
    let typed = T::from_backend(&backend).unwrap();
    let encoded = wire::encode(&DisplayRecord {
        value: &typed,
        history,
    })
    .unwrap();
    let actual: serde_json::Value = wire::decode(&encoded).unwrap();


    /// Provides differences for the typed trade contracts implementation.
    fn differences(
        path: &str,
        a: &serde_json::Value,
        b: &serde_json::Value,
        out: &mut Vec<String>,
    ) {
        if a == b {
            return;
        }
        match (a, b) {
            (serde_json::Value::Object(a), serde_json::Value::Object(b)) => {
                for key in a
                    .keys()
                    .chain(b.keys())
                    .collect::<std::collections::BTreeSet<_>>()
                {
                    differences(
                        &format!("{path}.{key}"),
                        a.get(key).unwrap_or(&serde_json::Value::Null),
                        b.get(key).unwrap_or(&serde_json::Value::Null),
                        out,
                    );
                    if a.contains_key(key) != b.contains_key(key) {
                        out.push(format!("{path}.{key}: key absent"));
                    }
                }
            }
            (serde_json::Value::Array(a), serde_json::Value::Array(b)) if a.len() == b.len() => {
                for (index, (a, b)) in a.iter().zip(b).enumerate() {
                    differences(&format!("{path}[{index}]"), a, b, out)
                }
            }
            _ => out.push(format!("{path}: typed={a}, expected={b}")),
        }
    }
    let mut differences_found = Vec::new();
    differences(name, &actual, &expected, &mut differences_found);
    assert!(
        differences_found.is_empty(),
        "{}",
        differences_found.join("\n")
    );
}


/// Verifies that backend trade plan and realtime have exact display parity without json in
/// production.
#[test]
fn backend_trade_plan_and_realtime_have_exact_display_parity_without_json_in_production() {
    assert_parity::<EstablishedTradeDefinition>("monitor-trade", false);
    assert_parity::<StrategyTradePlanSnapshot>("monitor-plan", true);
    assert_parity::<TradeRealtimeSnapshot>("monitor-realtime", false);
}


/// Verifies that every generated field matches the compiled csharp slot and type.
#[test]
fn every_generated_field_matches_the_compiled_csharp_slot_and_type() {
    let schema: serde_json::Value =
        serde_json::from_str(include_str!("fixtures/backend/contracts.json")).unwrap();
    for &(kind, member, index, field_type) in CONTRACT_FIELDS {
        let shape = schema
            .as_array()
            .unwrap()
            .iter()
            .find(|shape| shape["type"] == kind)
            .unwrap();
        let field = shape["members"]
            .as_array()
            .unwrap()
            .iter()
            .find(|field| field["name"] == member)
            .unwrap();
        assert_eq!(field["index"], index, "{kind}.{member}");
        assert_eq!(field["type"], field_type, "{kind}.{member}");
    }
}


/// Verifies that retired plan slots are ignored and known fields keep their original positions.
#[test]
fn retired_plan_slots_are_ignored_and_known_fields_keep_their_original_positions() {
    let mut value = codec::decode(include_bytes!("fixtures/backend/monitor-plan.msgpack")).unwrap();
    let rmpv::Value::Array(root) = &mut value else {
        panic!("Expected plan array")
    };
    let detail = &mut root[19];
    let rmpv::Value::Array(fields) = detail else {
        panic!("Expected detail array")
    };
    let before =
        IronCondorTradePlanSnapshot::from_backend(&rmpv::Value::Array(fields.clone())).unwrap();
    for slot in [
        14, 15, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 35, 40, 41, 42, 43, 44, 45, 46, 47, 50,
    ] {
        if let Some(field) = fields.get_mut(slot) {
            *field = "retired slot must never become a live property".into();
        }
    }
    let after = IronCondorTradePlanSnapshot::from_backend(detail).unwrap();
    assert_eq!(before, after);
}


/// Verifies that unknown enum values retain their numeric label and malformed values fail.
#[test]
fn unknown_enum_values_retain_their_numeric_label_and_malformed_values_fail() {
    let unknown = TradeStrategyKind::from_backend(&999.into()).unwrap();
    assert_eq!(unknown.label(), "999");
    assert!(TradeStrategyKind::from_backend(&"IronCondor".into()).is_err());
    assert!(StrategyPositionSnapshot::from_backend(&rmpv::Value::Map(vec![])).is_err());
}


/// Verifies that typed records keep unchanged clr json only at protocol boundaries.
#[test]
fn typed_records_keep_unchanged_clr_json_only_at_protocol_boundaries() {
    use ifm_ui_egui::models::backend_document::BackendRecord;
    let registry = Registry::compiled().unwrap();


    /// Provides verify for the typed trade contracts implementation.
    fn verify<T: FromBackend + BackendRecord>(registry: &Registry, bytes: &[u8]) {
        let raw = ifm_ui_egui::backend::codec::decode(bytes).unwrap();
        let record = T::from_backend(&raw).unwrap();
        assert_eq!(
            ifm_ui_egui::models::backend_document::request_document(&record).unwrap(),
            ifm_ui_egui::services::parameters::document(registry, T::KIND, &raw, true).unwrap()
        );
    }
    verify::<StrategyTradePlanSnapshot>(
        &registry,
        include_bytes!("fixtures/backend/monitor-plan.msgpack"),
    );
    verify::<TradeRealtimeSnapshot>(
        &registry,
        include_bytes!("fixtures/backend/monitor-realtime.msgpack"),
    );
    verify::<EstablishedTradeDefinition>(
        &registry,
        include_bytes!("fixtures/backend/monitor-trade.msgpack"),
    );
    verify::<FundMandateReadModel>(
        &registry,
        include_bytes!("fixtures/backend/portfolio-fund.msgpack"),
    );
}


/// Verifies that unnamed enum labels remain strings in monitor publications recursively.
#[test]
fn unnamed_enum_labels_remain_strings_in_monitor_publications_recursively() {
    let registry = Registry::compiled().unwrap();
    let mut raw = codec::decode(include_bytes!("fixtures/backend/monitor-plan.msgpack")).unwrap();
    let slot = |kind: &str, name: &str| {
        registry
            .describe(kind)
            .unwrap()
            .members
            .into_iter()
            .find(|m| m.0 == name)
            .unwrap()
            .1
    };
    let rmpv::Value::Array(fields) = &mut raw else {
        panic!("Expected plan")
    };
    fields[slot(StrategyTradePlanSnapshot::KIND, "State")] = 999.into();
    let position_slot = slot(StrategyTradePlanSnapshot::KIND, "Position");
    let rmpv::Value::Array(position) = &mut fields[position_slot] else {
        panic!("Expected position")
    };
    position[slot(StrategyPositionSnapshot::KIND, "StrategyKind")] = 998.into();
    let named = monitor_display::named(&registry, StrategyTradePlanSnapshot::KIND, &raw).unwrap();
    let typed = StrategyTradePlanSnapshot::from_backend(&raw).unwrap();
    for history in [false, true] {
        let before = if history {
            monitor_display::plan_history(&named)
        } else {
            monitor_display::document(&named)
        };
        let after: serde_json::Value = wire::decode(
            &wire::encode(&DisplayRecord {
                value: &typed,
                history,
            })
            .unwrap(),
        )
        .unwrap();
        assert_eq!(after, before);
        assert_eq!(after["state"], "999");
        if !history {
            assert_eq!(after["position"]["strategyKind"], "998");
        }
    }
    // The same declared enum retains its original numeric broker representation.
    assert_eq!(
        serde_json::to_value(TradeStrategyKind::Unrecognized(999)).unwrap(),
        999
    );
}

/// Morning bearish appends evidence and cash high-water state without changing old positions.
#[test]
fn morning_bear_entry_and_drawdown_decode_with_legacy_slots_preserved() {
    let legacy_decision = EsDailyEntryDecision::from_backend(&rmpv::Value::Array(vec![rmpv::Value::Nil; 19])).unwrap();
    assert!(legacy_decision.morning_bear.is_none());
    let mut fields = vec![rmpv::Value::Nil; 19];
    fields.push(rmpv::Value::Array(vec![
        rmpv::Value::Array(vec![rmpv::Value::Nil; 10]),
        rmpv::Value::Array(vec!["10".into(), "2000".into()]),
    ]));
    let decision = EsDailyEntryDecision::from_backend(&rmpv::Value::Array(fields)).unwrap();
    let policy = decision.morning_bear.unwrap().policy.unwrap();
    assert_eq!(policy.minimum_signal_atr.unwrap().0, "10");
    assert_eq!(policy.trailing_drawdown_usd.unwrap().0, "2000");

    let legacy = EsDailyPositionMonitoring::from_backend(&rmpv::Value::Array(vec![rmpv::Value::Nil; 21])).unwrap();
    assert!(legacy.cash_drawdown.is_none());
    let mut fields = vec![rmpv::Value::Nil; 21];
    fields.push(rmpv::Value::Array(vec!["2000".into(), "2.60".into(), "500".into()]));
    let current = EsDailyPositionMonitoring::from_backend(&rmpv::Value::Array(fields)).unwrap();
    let cash = current.cash_drawdown.unwrap();
    assert_eq!(cash.maximum_usd.unwrap().0, "2000");
    assert_eq!(cash.opening_costs_usd.unwrap().0, "2.60");
    assert_eq!(cash.peak_marked_pnl.unwrap().0, "500");
}
