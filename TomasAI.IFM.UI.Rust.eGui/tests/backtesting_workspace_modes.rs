//! Cross-language wire and presentation checks. Fixtures are explicitly synthetic serialization evidence.
use ifm_ui_egui::backtesting::{
    Workspace,
    execution_grid::{Column, cell},
    research::{
        Snapshot,
        transport::{Start, configuration, validate_root},
    },
    workspace_mode::{BacktestMode, application_dates},
};
use serde_json::{Value, json};
use std::path::{Path, PathBuf};
const FIXTURE: &[u8] =
    include_bytes!("../../test-support/ResearchBacktestingFixtures/snapshot-v1.json");
fn value() -> Value {
    serde_json::from_slice(FIXTURE).unwrap()
}
#[test]
fn actual_csharp_serialization_retains_simulated_partial_fills_and_scoped_metrics() {
    let snapshot = Snapshot::decode(FIXTURE).unwrap();
    assert_eq!(snapshot.mode, "Research");
    assert_eq!(snapshot.positions.len(), 2);
    assert_eq!(snapshot.positions[0].status, "PartiallyClosed");
    assert_eq!(snapshot.positions[0].fills.len(), 2);
    assert_eq!(snapshot.positions[1].outcome.as_deref(), Some("Win"));
    assert_eq!(snapshot.metrics["netUsd"].value.as_deref(), Some("226.30"));
    assert!(snapshot.period_metrics.contains_key("2026-11-04"));
    assert_eq!(snapshot.strategy_metrics.len(), 1);
    assert_eq!(
        snapshot.positions[0].context.as_ref().unwrap()["atDc"]["sourceIdentity"],
        "SyntheticFrozenDcBar"
    );
}
#[test]
fn actual_fixture_bytes_and_declared_csharp_contract_hashes_are_qualified() {
    use sha2::{Digest, Sha256};
    let provenance: Value = serde_json::from_str(include_str!(
        "../../test-support/ResearchBacktestingFixtures/provenance.json"
    ))
    .unwrap();
    assert_eq!(
        provenance["Files"][0]["Sha256"],
        format!("{:x}", Sha256::digest(FIXTURE))
    );
    let contracts =
        include_bytes!("../../test-support/ResearchBacktestingFixtures/contracts-source-v1.txt");
    assert_eq!(
        provenance["Files"][1]["Sha256"],
        format!("{:x}", Sha256::digest(contracts))
    );
    assert_eq!(provenance["NoApplicationIdsFabricated"], true);
}
#[test]
fn mode_switches_never_create_application_commands_or_modify_accepted_run() {
    let mut workspace = Workspace::default();
    assert_eq!(workspace.workspace_mode, BacktestMode::Research);
    workspace.status.current_run = Some(ifm_ui_egui::backtesting::RunReceipt {
        run_id: uuid::Uuid::new_v4().to_string(),
        generation: 2,
        stage: "Replaying".into(),
        ..Default::default()
    });
    let identity = workspace
        .status
        .current_run
        .as_ref()
        .unwrap()
        .run_id
        .clone();
    let context = eframe::egui::Context::default();
    let _ = context.run(Default::default(), |ctx| {
        eframe::egui::CentralPanel::default().show(ctx, |ui| assert!(workspace.draw(ui).is_none()));
    });
    workspace.workspace_mode = BacktestMode::Application;
    workspace.workspace_mode = BacktestMode::Research;
    assert!(!workspace.application_launch_requested);
    assert_eq!(
        workspace.status.current_run.as_ref().unwrap().run_id,
        identity
    );
    assert!(workspace.shell_status().starts_with("Research Backtest"));
}
#[test]
fn application_selects_exactly_one_canonical_day() {
    assert_eq!(
        application_dates("2026-11-04").unwrap(),
        ("2026-11-04".into(), "2026-11-04".into())
    );
    for value in ["2026-02-30", "2026-1-1", "2026-11-04/2026-11-05", ""] {
        assert!(application_dates(value).is_err(), "{value}");
    }
}
#[test]
fn application_or_foreign_generation_cannot_become_research_snapshot() {
    for mutation in [
        json!({"mode":"Application"}),
        json!({"version":2}),
        json!({"generation":2}),
        json!({"runId":"invalid"}),
        json!({"status":"Accepted"}),
    ] {
        let mut changed = value();
        for (key, v) in mutation.as_object().unwrap() {
            changed[key] = v.clone();
        }
        assert!(Snapshot::decode(&serde_json::to_vec(&changed).unwrap()).is_err());
    }
}
#[test]
fn research_snapshot_fences_future_points_fills_and_duplicate_positions() {
    for kind in ["price", "fill", "duplicate"] {
        let mut changed = value();
        let future = changed["throughNs"].as_i64().unwrap() + 1;
        match kind {
            "price" => changed["pricePoints"][0]["timeNs"] = future.into(),
            "fill" => changed["positions"][0]["fills"][0]["timeNs"] = future.into(),
            _ => {
                let duplicate = changed["positions"][0].clone();
                changed["positions"].as_array_mut().unwrap().push(duplicate);
            }
        }
        assert!(
            Snapshot::decode(&serde_json::to_vec(&changed).unwrap()).is_err(),
            "{kind}"
        );
    }
}
#[test]
fn research_same_sequence_and_engine_cannot_silently_change() {
    let mut workspace = ifm_ui_egui::backtesting::research::Workspace::default();
    workspace
        .apply_snapshot(Snapshot::decode(FIXTURE).unwrap())
        .unwrap();
    let mut changed = Snapshot::decode(FIXTURE).unwrap();
    changed.identity.engine_sha256 = "d".repeat(64);
    assert!(workspace.apply_snapshot(changed).is_err());
    let mut changed = Snapshot::decode(FIXTURE).unwrap();
    changed.metrics.clear();
    assert!(workspace.apply_snapshot(changed).is_err());
    let mut changed = Snapshot::decode(FIXTURE).unwrap();
    changed.sequence -= 1;
    changed.metrics.clear();
    workspace.apply_snapshot(changed).unwrap();
    assert!(!workspace.snapshot.unwrap().metrics.is_empty());
}
#[test]
fn research_terminal_status_does_not_resume() {
    let mut workspace = ifm_ui_egui::backtesting::research::Workspace::default();
    let mut snapshot = Snapshot::decode(FIXTURE).unwrap();
    snapshot.status = "Stopped".into();
    workspace.apply_snapshot(snapshot).unwrap();
    let mut replay = Snapshot::decode(FIXTURE).unwrap();
    replay.sequence += 1;
    assert!(workspace.apply_snapshot(replay).is_err());
}
struct Temporary(PathBuf);
impl Temporary {
    fn new() -> Self {
        let root = std::env::temp_dir().join(format!("ifm-research-ui-{}", uuid::Uuid::new_v4()));
        std::fs::create_dir(&root).unwrap();
        Self(root)
    }
}
impl Drop for Temporary {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}
#[test]
fn manifest_clone_preserves_every_unselected_field_and_exact_capital_without_source_writes() {
    let temp = Temporary::new();
    let original = json!({"version":1,"startDate":"2025-01-01","endDateInclusive":"2025-02-01","initialCapitalUsd":100000,"calibrationStartDate":"2024-06-01","contracts":1,"files":[{"path":"untouched","sha256":"a".repeat(64)}],"sourceLineage":"RawWithInitialBarCalibration.v1","slippageTicksPerSide":1});
    let bytes = serde_json::to_vec(&original).unwrap();
    let file = temp.0.join("base.json");
    std::fs::write(&file, &bytes).unwrap();
    let start = Start {
        request_id: uuid::Uuid::new_v4().to_string(),
        configuration: file.to_string_lossy().into(),
        first: "2026-11-04".into(),
        last: "2026-11-30".into(),
        capital: "50000.00000000000000000001".into(),
        no_charts: false,
    };
    let cloned = configuration(&start).unwrap();
    assert_eq!(cloned["startDate"], start.first);
    assert_eq!(cloned["initialCapitalUsd"].to_string(), start.capital);
    for (key, v) in original.as_object().unwrap() {
        if !["startDate", "endDateInclusive", "initialCapitalUsd"].contains(&key.as_str()) {
            assert_eq!(&cloned[key], v, "{key}");
        }
    }
    assert_eq!(std::fs::read(file).unwrap(), bytes);
    for capital in ["null", "false", "-1", "0", "\"50000\"", "NaN"] {
        let mut bad = start.clone();
        bad.capital = capital.into();
        assert!(configuration(&bad).is_err());
    }
}
#[test]
fn research_output_root_cannot_be_application_or_relative_parent_path() {
    let temp = Temporary::new();
    assert!(validate_root(&temp.0.join("research")).is_ok());
    for path in [
        Path::new("research").to_path_buf(),
        temp.0.join("control"),
        temp.0.join("research").join("..").join("research"),
    ] {
        assert!(validate_root(&path).is_err());
    }
}
#[test]
fn application_old_snapshot_displays_missing_frozen_context_instead_of_latest_indicators() {
    let page: ifm_ui_egui::backtesting::results::PositionPage = serde_json::from_str(include_str!(
        "../../test-support/BacktestingResultsFixtures/positions-v1.json"
    ))
    .unwrap();
    let position = &page.positions[0];
    assert!(position.execution_context.is_none());
    assert!(cell(position, Column::DcAtr).contains("not captured"));
    assert_eq!(cell(position, Column::EntryPrice), "Unavailable");
}

#[test]
fn application_execution_times_are_dst_aware_and_keep_exact_utc_in_tooltips() {
    let page: ifm_ui_egui::backtesting::results::PositionPage = serde_json::from_str(include_str!(
        "../../test-support/BacktestingResultsFixtures/positions-v1.json"
    ))
    .unwrap();
    for (utc, expected) in [
        (
            "2026-11-04T14:30:00.1234567+00:00",
            "2026-11-04 09:30:00.123 EST",
        ),
        (
            "2026-06-01T13:30:00.7654321+00:00",
            "2026-06-01 09:30:00.765 EDT",
        ),
        (
            "2026-11-04T02:00:00.0000001+00:00",
            "2026-11-03 21:00:00.000 EST",
        ),
    ] {
        let mut position = page.positions[0].clone();
        position.execution_context =
            Some(ifm_ui_egui::backtesting::execution_grid::ExecutionContext {
                version: 1,
                first_entry_at_utc: Some(utc.into()),
                ..Default::default()
            });
        assert_eq!(cell(&position, Column::EntryTime), expected);
        assert_eq!(
            ifm_ui_egui::backtesting::execution_grid::tooltip(&position, Column::EntryTime),
            utc
        );
    }
}
#[test]
fn explicit_application_launch_keeps_paths_separate_and_selects_external_ui_only() {
    use ifm_ui_egui::backtesting::application_launcher::application_command;
    let temp = Temporary::new();
    let launcher = temp.0.join("Launcher.exe");
    let config = temp.0.join("config with & spaces.json");
    let dotnet = temp.0.join("dotnet.exe");
    let command = application_command(&launcher, &config, &dotnet, 42).unwrap();
    let args: Vec<_> = command.get_args().collect();
    assert_eq!(args.len(), 5);
    assert_eq!(args[0], "--start");
    assert_eq!(args[1], config.as_os_str());
    assert_eq!(args[2], dotnet.as_os_str());
    assert_eq!(args[3], "--no-build");
    assert_eq!(args[4], "--external-ui");
    assert!(
        command
            .get_envs()
            .any(|(name, value)| name == "IFM_BACKTEST_EXTERNAL_UI_PID"
                && value == Some(std::ffi::OsStr::new("42")))
    );
    assert!(application_command(Path::new("relative.exe"), &config, &dotnet, 42).is_err());
    assert!(application_command(&launcher, &config, &dotnet, 0).is_err());
}
#[test]
fn final_report_scope_and_simulated_positions_are_retained_without_financial_recalculation() {
    use ifm_ui_egui::backtesting::research::FinalResult;
    let mut snapshot = Snapshot::decode(FIXTURE).unwrap();
    snapshot.status = "Completed".into();
    let report = json!({"version":1,"mode":"Research","identity":snapshot.identity,"status":"Completed","startDate":snapshot.requested_start,"endDateInclusive":snapshot.requested_end,"metrics":snapshot.metrics,"trades":snapshot.positions,"dailyEquity":snapshot.daily_equity,"coverage":snapshot.coverage,"paidData":false,"liveOrders":false,"applicationAcceptance":false});
    let decoded = FinalResult::decode(&serde_json::to_vec(&report).unwrap(), &snapshot).unwrap();
    assert_eq!(decoded.trades.len(), 2);
    assert_eq!(decoded.metrics["netUsd"].value.as_deref(), Some("226.30"));
    for (key, v) in [
        ("status", json!("Stopped")),
        ("mode", json!("Application")),
        ("applicationAcceptance", json!(true)),
    ] {
        let mut changed = report.clone();
        changed[key] = v;
        assert!(FinalResult::decode(&serde_json::to_vec(&changed).unwrap(), &snapshot).is_err());
    }
}
#[test]
fn native_dc_marker_does_not_need_a_simulated_position_or_fabricate_one() {
    let mut changed = value();
    let through = changed["throughNs"].clone();
    changed["markers"].as_array_mut().unwrap().push(json!({"timeNs":through,"price":6000,"kind":"Bull.DC.UpTrend","positionId":"","policy":"ES.ITI.OriginalAsymmetric.v1"}));
    let snapshot = Snapshot::decode(&serde_json::to_vec(&changed).unwrap()).unwrap();
    assert_eq!(snapshot.positions.len(), 2);
    assert!(
        snapshot
            .markers
            .iter()
            .any(|marker| marker.position_id.is_empty())
    );
}

#[test]
fn actual_application_grid_wire_preserves_fill_accounting_dc_context_and_missing_entry_context() {
    use ifm_ui_egui::backtesting::results::{Detail, PositionPage};
    let page: PositionPage = serde_json::from_slice(include_bytes!(
        "../../test-support/ApplicationBacktestingGridFixtures/position-page-v1.json"
    ))
    .unwrap();
    let detail: Detail = serde_json::from_slice(include_bytes!(
        "../../test-support/ApplicationBacktestingGridFixtures/position-detail-v1.json"
    ))
    .unwrap();
    assert_eq!(page.scope, detail.scope);
    let position = &page.positions[0];
    let context = position.execution_context.as_ref().unwrap();
    assert!(context.valid());
    for (column, expected) in [
        (Column::EntryPrice, "6002.25"),
        (Column::ExitPrice, "6009.75"),
        (Column::Gross, "375"),
        (Column::Fees, "2"),
        (Column::Net, "373"),
    ] {
        assert_eq!(cell(position, column), expected);
    }
    assert_eq!(context.at_dc.as_ref().unwrap().availability, "Available");
    assert!(cell(position, Column::EntryEma).contains("Unavailable"));
    assert!(cell(position, Column::EntryAtr).contains("not captured"));
    assert_eq!(detail.fills.len(), 2);
    assert_eq!(detail.fills[0].price, "6002.25");
    assert_eq!(detail.fills[1].price, "6009.75");
    assert_eq!(Column::ExitReason.label(), "Committed exit intent");
}
#[test]
fn application_grid_wire_fixture_preserves_original_contract_and_old_wire_is_unchanged() {
    use sha2::{Digest, Sha256};
    let proof: Value = serde_json::from_slice(include_bytes!(
        "../../test-support/ApplicationBacktestingGridFixtures/provenance.json"
    ))
    .unwrap();
    let source = include_str!(
        "../../test-support/ApplicationBacktestingGridFixtures/contracts-source-v1.txt"
    );
    assert_eq!(
        proof["NormalizedLfContractSha256"],
        format!(
            "{:x}",
            Sha256::digest(
                source
                    .trim_start_matches('\u{feff}')
                    .replace("\r\n", "\n")
                    .as_bytes()
            )
        )
    );
    for (name, bytes) in [
        (
            "position-page.json",
            include_bytes!(
                "../../test-support/ApplicationBacktestingGridFixtures/position-page-v1.json"
            )
            .as_slice(),
        ),
        (
            "position-detail.json",
            include_bytes!(
                "../../test-support/ApplicationBacktestingGridFixtures/position-detail-v1.json"
            )
            .as_slice(),
        ),
    ] {
        let reference = proof["Files"]
            .as_array()
            .unwrap()
            .iter()
            .find(|entry| entry["Path"].as_str().unwrap().ends_with(name))
            .unwrap();
        assert_eq!(reference["Sha256"], format!("{:x}", Sha256::digest(bytes)));
    }
    let old: Value = serde_json::from_slice(include_bytes!(
        "../../test-support/BacktestingResultsFixtures/positions-v1.json"
    ))
    .unwrap();
    let decoded: ifm_ui_egui::backtesting::results::PositionPage =
        serde_json::from_value(old.clone()).unwrap();
    assert_eq!(serde_json::to_value(decoded).unwrap(), old);
}

#[test]
fn saved_day_chart_is_separate_bounded_and_fenced_to_actual_research_identity() {
    use ifm_ui_egui::backtesting::research::DayChart;
    let snapshot = Snapshot::decode(FIXTURE).unwrap();
    let chart = json!({"version":1,"mode":"Research","identity":snapshot.identity,"valueDate":"2026-11-04","pricePoints":snapshot.price_points,"equityPoints":snapshot.equity_points,"markers":snapshot.markers,"coverage":["DisplayExtremaReduced;NotAllTicks"]});
    let decoded = DayChart::decode(
        &serde_json::to_vec(&chart).unwrap(),
        &snapshot.identity,
        "2026-11-04",
        snapshot.through_ns,
    )
    .unwrap();
    assert_eq!(decoded.value_date, "2026-11-04");
    assert!(!decoded.coverage.is_empty());
    for (key, replacement) in [
        ("mode", json!("Application")),
        ("valueDate", json!("2026-11-05")),
    ] {
        let mut changed = chart.clone();
        changed[key] = replacement;
        assert!(
            DayChart::decode(
                &serde_json::to_vec(&changed).unwrap(),
                &snapshot.identity,
                "2026-11-04",
                snapshot.through_ns
            )
            .is_err()
        );
    }
    let mut foreign = snapshot.identity.clone();
    foreign.generation += 1;
    assert!(
        DayChart::decode(
            &serde_json::to_vec(&chart).unwrap(),
            &foreign,
            "2026-11-04",
            snapshot.through_ns
        )
        .is_err()
    );
}

#[test]
fn owner_pnl_fields_drive_chart_without_subtracting_capital_and_old_equity_stays_explicit() {
    use ifm_ui_egui::backtesting::research::equity_display_series;
    let snapshot = Snapshot::decode(FIXTURE).unwrap();
    let legacy = equity_display_series(&snapshot.equity_points);
    assert!(legacy.iter().all(|(name, _)| name.contains("equity")));
    let mut points = snapshot.equity_points;
    points[0].closed_pnl_usd = Some(json!(-12.5));
    points[0].marked_pnl_usd = Some(json!(-15.75));
    points[0].closed_equity_usd = json!(999999);
    let pnl = equity_display_series(&points);
    assert_eq!(pnl[0].1[0][1], -12.5);
    assert_eq!(pnl[1].1[0][1], -15.75);
    assert!(pnl.iter().all(|(name, _)| name.contains("P&L")));
}

#[test]
fn authoritative_dc_ema_state_is_rendered_verbatim_without_rust_classification() {
    let bytes = include_bytes!("../../test-support/ApplicationBacktestingGridDcEmaFixtures/position-page.json");
    let page: ifm_ui_egui::backtesting::results::PositionPage = serde_json::from_slice(bytes).unwrap();
    let mut position = page.positions[0].clone();
    assert_eq!(position.execution_context.as_ref().unwrap().evidence["emaStateAtDc"], "StronglyBullish");
    for state in ["StronglyBullish", "StronglyBearish", "RangeBound", "Unavailable", "FutureOwnerDefinedState"] {
        position.execution_context.as_mut().unwrap().evidence.insert("emaStateAtDc".into(), state.into());
        let rendered = cell(&position, Column::DcEma);
        assert!(rendered.starts_with(&format!("State: {state} • ")));
        assert!(rendered.contains("20:"));
        assert!(rendered.contains("50:"));
        assert!(rendered.contains("200:"));
    }
}
#[test]
fn legacy_numeric_stack_does_not_invent_a_categorical_ema_state() {
    let page: ifm_ui_egui::backtesting::results::PositionPage = serde_json::from_slice(include_bytes!("../../test-support/ApplicationBacktestingGridFixtures/position-page-v1.json")).unwrap();
    let position = &page.positions[0];
    assert!(!position.execution_context.as_ref().unwrap().evidence.contains_key("emaStateAtDc"));
    let rendered = cell(position, Column::DcEma);
    assert!(rendered.starts_with("State: Unavailable • "));
    assert!(!rendered.contains("StronglyBullish"));
    assert!(rendered.contains("20:"));
}

#[test]
fn selected_interval_current_wire_binds_current_contract_without_restamping_original_grid_fixture() {
    use sha2::{Digest,Sha256};
    let proof:Value=serde_json::from_slice(include_bytes!("../../test-support/ApplicationSelectedDayIntervalFixtures/fixture-source-receipt.json")).unwrap();
    let archive=include_bytes!("../../test-support/ApplicationSelectedDayIntervalFixtures/contracts-source-v5.txt");
    let current=include_bytes!("../../TomasAI.IFM.Application.Backtesting/Results/BacktestingResultsContracts.cs");
    assert_eq!(archive.as_slice(),current.as_slice());
    assert_eq!(proof["ContractRawSha256"],format!("{:x}",Sha256::digest(current)));
    let text=std::str::from_utf8(current).unwrap().trim_start_matches('\u{feff}').replace("\r\n","\n");
    assert_eq!(proof["ContractNormalizedLfUtf8Sha256"],format!("{:x}",Sha256::digest(text.as_bytes())));
}
