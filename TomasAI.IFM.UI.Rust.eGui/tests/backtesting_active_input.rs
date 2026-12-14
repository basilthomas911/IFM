//! Presentation-only current-run evidence, separate from the user's next-run draft.
use egui_kittest::{Harness, kittest::Queryable};
use ifm_ui_egui::backtesting::{ControlStatus, InputChoice, Publication, RunReceipt, Workspace};
use serde_json::{Value, json};

fn run(generation: i64) -> RunReceipt {
    RunReceipt {
        run_id: "0fd74183-d5f3-409e-5f82-7250224bc7c8".into(),
        generation,
        stage: "Replaying".into(),
        ..Default::default()
    }
}
fn output(generation: i64) -> Value {
    json!({"run":{"runId":run(generation).run_id,"generation":generation},
    "effectiveInput":{"startDate":"2026-11-04","endDateInclusive":"2026-11-04","initialCapitalUsd":50000.0,
        "sourceManifestSha256":"d".repeat(64),"strategyPresetSha256":"b".repeat(64)},
    "effectiveSettings":{"Policy":"active-controller-policy"}})
}
fn workspace() -> Workspace {
    let mut state = Workspace {
        workspace_mode: ifm_ui_egui::backtesting::workspace_mode::BacktestMode::Application,
        selected: 0,
        start_date: "2026-12-01".into(),
        end_date: "2026-12-02".into(),
        initial_capital: String::new(),
        choices: vec![
            InputChoice {
                name: "Next-run morning draft".into(),
                source_manifest_sha256: "a".repeat(64),
                strategy_preset_sha256: "b".repeat(64),
                ..Default::default()
            },
            InputChoice {
                name: "Active afternoon BullFade".into(),
                source_manifest_sha256: "d".repeat(64),
                strategy_preset_sha256: "b".repeat(64),
                ..Default::default()
            },
        ],
        ..Default::default()
    };
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(run(1)),
            active_run: Some(run(1)),
            can_stop: true,
            ..Default::default()
        },
    ));
    state.apply(Publication::Output(run(1).run_id, 1, output(1)));
    state
}
#[test]
fn externally_started_run_displays_controller_configuration_without_overwriting_the_draft() {
    let state = workspace();
    let active = state.active_run_input().unwrap();
    assert_eq!(active.choice_name, Some("Active afternoon BullFade"));
    assert_eq!(active.initial_capital_usd, &json!(50000.0));
    assert_eq!(active.start_date, "2026-11-04");
    assert_eq!(
        active.effective_settings["Policy"],
        "active-controller-policy"
    );
    assert_eq!(state.selected, 0);
    assert_eq!(state.start_date, "2026-12-01");
    assert_eq!(state.end_date, "2026-12-02");
    assert!(state.initial_capital.is_empty());
}
#[test]
fn exact_hash_pair_resolves_after_catalog_reorder_and_unknown_pair_has_no_draft_fallback() {
    let mut state = workspace();
    state.choices.reverse();
    assert_eq!(
        state.active_run_input().unwrap().choice_name,
        Some("Active afternoon BullFade")
    );
    state.choices[0].strategy_preset_sha256 = "c".repeat(64);
    let active = state.active_run_input().unwrap();
    assert!(active.choice_name.is_none());
    assert_eq!(active.source_manifest_sha256, "d".repeat(64));
    assert_eq!(active.strategy_preset_sha256, "b".repeat(64));
}
#[test]
fn missing_foreign_or_malformed_active_evidence_never_uses_local_draft_values() {
    let mut state = workspace();
    state.result = None;
    assert!(state.active_run_input().is_none());
    state.apply(Publication::Output(run(1).run_id, 2, output(2)));
    assert!(state.result.is_none());
    let mut foreign = output(1);
    foreign["run"]["runId"] = json!("foreign");
    state.apply(Publication::Output(run(1).run_id, 1, foreign));
    assert!(state.result.is_none());
    for (field, value) in [
        ("initialCapitalUsd", Value::Null),
        ("initialCapitalUsd", json!("50000")),
        ("sourceManifestSha256", json!("invalid")),
        ("startDate", json!("2026-11-05")),
    ] {
        let mut invalid = output(1);
        invalid["effectiveInput"][field] = value;
        state.result = Some(invalid);
        assert!(state.active_run_input().is_none(), "{field}");
    }
    state.result = Some(output(1));
    state.status.active_run = Some(run(2));
    assert!(state.active_run_input().is_none());
}
#[test]
fn terminal_and_successor_runs_do_not_relabel_or_mutate_the_next_run_draft() {
    let mut state = workspace();
    let mut terminal = run(1);
    terminal.is_terminal = true;
    terminal.stage = "Completed".into();
    state.apply(Publication::Status(
        2,
        ControlStatus {
            current_run: Some(terminal),
            can_start: true,
            ..Default::default()
        },
    ));
    assert!(!state.active());
    assert!(state.active_run_input().is_none());
    assert!(state.initial_capital.is_empty());
    assert_eq!(state.start_date, "2026-12-01");
    state.apply(Publication::Status(
        3,
        ControlStatus {
            current_run: Some(run(2)),
            active_run: Some(run(2)),
            ..Default::default()
        },
    ));
    assert!(state.result.is_none());
    assert!(state.active_run_input().is_none());
    assert_eq!(state.selected, 0);
}
#[test]
fn actual_input_pane_renders_active_values_instead_of_disabled_morning_and_blank_capital() {
    let mut harness = Harness::new_state(
        |ctx, state: &mut Workspace| {
            eframe::egui::CentralPanel::default().show(ctx, |ui| {
                assert!(state.draw(ui).is_none());
            });
        },
        workspace(),
    );
    harness.set_size(eframe::egui::vec2(1400., 900.));
    harness.run();
    harness.get_by_label("Current run configuration • read-only controller evidence");
    harness.get_by_label("Active afternoon BullFade");
    harness.get_by_label("CME 2026-11-04 • starting capital USD 50000.0 • generation 1");
    harness.get_by_label("Start");
    harness.get_by_label("Stop");
    assert!(harness.query_by_label("Next-run morning draft").is_none());
    assert!(harness.query_by_label("Next run draft").is_none());
}

#[test]
fn application_primary_day_and_capital_have_visible_paint_on_initial_wide_draft_view() {
    let mut state = workspace();
    state.status.current_run = None;
    state.status.active_run = None;
    state.status.can_start = true;
    state.status.bootstrap_ready = true;
    state.status.can_stop = false;
    state.result = None;
    state.application_view_initialized = true;
    state.results_tab = false;
    state.start_date = "2026-11-04".into();
    state.initial_capital = "50000".into();
    let ctx = eframe::egui::Context::default();
    for frame in 0..3 {
        let output = ctx.run(eframe::egui::RawInput { screen_rect: Some(eframe::egui::Rect::from_min_size(eframe::egui::Pos2::ZERO, eframe::egui::vec2(2500.0,900.0))), ..Default::default() }, |ctx| {
            eframe::egui::CentralPanel::default().show(ctx, |ui| {
                ui.style_mut().spacing.text_edit_width = 40.0;
                assert!(state.draw(ui).is_none());
            });
        });
        for expected in ["2026-11-04", "50000", "Start", "Stop"] {
            let visible: Vec<_> = output.shapes.iter().filter_map(|shape| match &shape.shape {
                eframe::egui::Shape::Text(text) if text.galley.text() == expected => {
                    let rectangle = text.galley.rect.translate(text.pos.to_vec2());
                    Some((shape.clip_rect.contains_rect(rectangle), shape.clip_rect, rectangle))
                },
                _ => None,
            }).collect();
            assert!(visible.iter().any(|row| row.0), "frame{frame}: primary {expected} is not fully painted: {visible:?}");
        }
    }
}
