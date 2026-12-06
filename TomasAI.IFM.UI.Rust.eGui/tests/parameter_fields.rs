use ifm_ui_egui::{
    backend::{codec, schema::Registry},
    services::parameter_fields::{self, ParameterField},
};
use serde_json::Value;


/// Reads parameter fields for parameter fields.
fn read(name: &str) -> Vec<u8> {
    std::fs::read(
        std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("tests/fixtures/backend")
            .join(name),
    )
    .unwrap()
}


/// Provides json for the parameter fields implementation.
fn json(name: &str) -> Value {
    serde_json::from_slice(&read(name)).unwrap()
}


/// Verifies that every typed parameter variant preserves backend fields and leaf edits.
#[test]
fn all_twelve_typed_parameter_variants_preserve_hybrid_fields_and_leaf_edits() {
    let registry = Registry::compiled().unwrap();
    let cases = json("parameter-fields-cases.json");
    assert_eq!(cases.as_array().unwrap().len(), 12);
    for case in cases.as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let wire = codec::decode(&read(&format!("{name}.msgpack"))).unwrap();
        assert_eq!(
            serde_json::to_value(parameter_fields::read(&registry, &wire, false).unwrap()).unwrap(),
            json(&format!("{name}-fields.json")),
            "{name}"
        );
        assert_eq!(
            serde_json::to_value(parameter_fields::read(&registry, &wire, true).unwrap()).unwrap(),
            json(&format!("{name}-all-fields.json")),
            "{name} include identity"
        );
        assert_eq!(
            Value::String(parameter_fields::display(&registry, &wire).unwrap()),
            json(&format!("{name}-display.json")),
            "{name} display"
        );
        assert_eq!(
            parameter_fields::apply(&registry, &wire, &[]).unwrap(),
            wire
        );
        if case["hasChange"] == true {
            let change: ParameterField =
                serde_json::from_slice(&read(&format!("{name}-change.json"))).unwrap();
            let changed =
                parameter_fields::apply(&registry, &wire, std::slice::from_ref(&change)).unwrap();
            assert_eq!(
                changed,
                codec::decode(&read(&format!("{name}-changed.msgpack"))).unwrap()
            );
            assert!(
                parameter_fields::apply(&registry, &wire, &[change.clone(), change.clone()])
                    .is_err()
            );
            let mut bad = change;
            bad.path = "/ParameterSetId".into();
            assert!(parameter_fields::apply(&registry, &wire, &[bad]).is_err());
        }
    }
}

#[test]
fn es_daily_parameter_variants_keep_the_backend_scope_and_one_contract_ceiling() {
    let registry = Registry::compiled().unwrap();
    for tag in 8..12 {
        let wire = codec::decode(&read(&format!("parameter-values-{tag}.msgpack"))).unwrap();
        let fields = parameter_fields::read(&registry, &wire, true).unwrap();
        for (path, expected) in [
            ("/Scope/Root", "ES"),
            ("/Scope/Horizon", "1"),
            ("/Scope/Family", "Future"),
            ("/Scope/Currency", "USD"),
            ("/Scope/TickSize", "0.25"),
            ("/Scope/Multiplier", "50"),
        ] {
            assert_eq!(fields.iter().find(|field| field.path == path).unwrap().value, expected);
        }
        if tag == 8 {
            assert_eq!(fields.iter().find(|field| field.path == "/MaximumContracts").unwrap().value, "1");
        }
        assert_eq!(parameter_fields::apply(&registry, &wire, &[]).unwrap(), wire);
    }
}

#[test]
fn retained_daily_entry_shapes_default_only_the_appended_optional_facts() {
    let registry = Registry::compiled().unwrap();
    let kind = "TomasAI.IFM.Domain.Trade.Shared.DailyFuturesEntryState";
    for length in [9, 12, 13] {
        let wire = codec::decode(&read(&format!("es-daily-legacy-entry-{length}.msgpack"))).unwrap();
        assert_eq!(wire.as_array().unwrap().len(), length);
        let document = ifm_ui_egui::services::parameters::document(&registry, kind, &wire, true).unwrap();
        assert!(document["EsDaily"].is_null());
        if length < 13 {
            assert!(document["Morning"].is_null());
        }
        assert_eq!(document["LifecycleVersion"], if length == 9 { 0 } else { 1 });
    }
    let mut invalid = codec::decode(&read("es-daily-legacy-entry-9.msgpack")).unwrap();
    if let rmpv::Value::Array(fields) = &mut invalid {
        fields.pop();
    }
    assert!(ifm_ui_egui::services::parameters::document(&registry, kind, &invalid, true).is_err());
}

#[test]
fn nullable_numeric_array_keeps_its_outer_collection_and_null_elements() {
    let registry = Registry::compiled().unwrap();
    let kind = "System.Nullable`1[System.Double][]";
    let value = serde_json::json!([1.5, null, -2.0]);
    let wire = registry.value_from_json(kind, &value).unwrap();
    assert_eq!(registry.project(kind, &wire).unwrap(), value);
    assert_eq!(ifm_ui_egui::services::parameters::document(&registry, kind, &wire, true).unwrap(), value);
}
