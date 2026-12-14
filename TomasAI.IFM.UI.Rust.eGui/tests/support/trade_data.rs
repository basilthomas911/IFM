use super::*;
use ifm_ui_egui::{backend::schema::Registry, state::trade_data::TradeData};
use serde_json::json;


/// Provides mode for the trade data implementation.
async fn mode(backend: &Backend, name: &str) {
    service_result(
        &backend
            .request(
                &ActorSubject::query("NativeCompatibility", "TradeWorkspaceMode", "none"),
                &name.into(),
                None,
                None,
            )
            .await
            .unwrap(),
    )
    .unwrap();
}

#[tokio::test]
#[ignore = "Requires isolated C# compatibility responder"]
async fn manual_trades_backend_owned_actions_follow_selection_and_fail_closed() {
    let backend = Backend::connect(Settings { url:std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap(),
        credentials_file:None,token:None,request_timeout:Duration::from_secs(3) }).await.unwrap();
    let registry=Registry::compiled().unwrap();
    for (fixture, completed, enabled) in [("CancelledNoFills",true,true),("ActionDenied",true,false),
        ("ActionReadUnavailable",false,false),("WrongActionScope",false,false),("WrongActionRevision",false,false)] {
        mode(&backend,fixture).await;
        let mut controller=ifm_ui_egui::state::trades::TradeController::default();
        let request=json!({"schema":1,"requestId":uuid::Uuid::new_v4().to_string(),"view":"trade-orders",
            "intent":"load","expectedGeneration":0,"originalId":null,"fields":{}});
        let result=controller.execute(&backend,&registry,&request).await.unwrap();
        assert_eq!(result.outcomes[0].state=="Completed",completed,"{fixture}: {}",result.status);
        assert_eq!(result.result.context["canRemoveTrade"]=="True",enabled,"{fixture}");
        if fixture=="CancelledNoFills" { assert_eq!(result.result.context["tradeState"],"OrderCancelled"); }
        if !enabled { assert!(!result.result.context["canRemoveTradeReason"].is_empty()); }
    }
}


/// Verifies that trade workspace reads keep atomic scope and current fund mandates.
#[tokio::test]
#[ignore = "Requires isolated C# compatibility responder"]
async fn trade_workspace_reads_keep_atomic_scope_and_current_fund_mandates() {
    let backend = Backend::connect(Settings {
        url: std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap(),
        credentials_file: None,
        token: None,
        request_timeout: Duration::from_secs(2),
    })
    .await
    .unwrap();
    let registry = Registry::compiled().unwrap();
    let mut state = TradeData::default();
    mode(&backend, "Normal").await;
    state
        .load(
            &backend,
            &registry,
            tokio::time::Instant::now() + Duration::from_secs(10),
        )
        .await
        .unwrap();
    assert_eq!(
        (state.portfolio, state.fund, state.order, state.trade),
        (Some(1), Some(2), Some(123), Some(456))
    );
    assert_eq!(
        state.context.as_ref().unwrap().value_date.to_string(),
        "2026-10-26"
    );
    assert_eq!(state.from.unwrap().to_string(), "2026-09-01");
    assert_eq!(state.through.unwrap().to_string(), "2026-10-31");
    assert_eq!(state.orders.len(), 1);
    assert_eq!(state.trades.len(), 1);
    // Changing Fund (and refreshing its orders) implicitly selects the first
    // order. Its existing opening trade must not disappear from Add Trade's view.
    state.select_fund(&backend, &registry, 2,
        tokio::time::Instant::now() + Duration::from_secs(10)).await.unwrap();
    assert_eq!((state.order, state.trade), (Some(123), Some(456)));
    assert_eq!(state.trades.len(), 1);
    state.load_orders(&backend, &registry,
        tokio::time::Instant::now() + Duration::from_secs(10)).await.unwrap();
    assert_eq!((state.order, state.trade), (Some(123), Some(456)));
    assert_eq!(state.trades.len(), 1);
    let original = state.clone();
    for failure in [
        "RejectOrders",
        "WrongScope",
        "WrongTradeScope",
        "Duplicate",
        "RepeatCursor",
    ] {
        mode(&backend, failure).await;
        assert!(
            state
                .load(
                    &backend,
                    &registry,
                    tokio::time::Instant::now() + Duration::from_secs(10)
                )
                .await
                .is_err(),
            "{failure}"
        );
        assert_eq!(state.orders, original.orders, "{failure}");
        assert_eq!(state.trades, original.trades, "{failure}");
        assert_eq!(
            (state.portfolio, state.fund, state.order, state.trade),
            (Some(1), Some(2), Some(123), Some(456)),
            "{failure}"
        );
    }
    mode(&backend, "LatestInactive").await;
    state
        .load(
            &backend,
            &registry,
            tokio::time::Instant::now() + Duration::from_secs(10),
        )
        .await
        .unwrap();
    assert!(
        state.funds.is_empty(),
        "An older Active mandate must not revive a newer Paused mandate"
    );
    assert_eq!((state.fund, state.order, state.trade), (None, None, None));
    mode(&backend, "Normal").await;
    state
        .load(
            &backend,
            &registry,
            tokio::time::Instant::now() + Duration::from_secs(10),
        )
        .await
        .unwrap();
    assert!(
        state
            .select_portfolio(
                &backend,
                &registry,
                999,
                tokio::time::Instant::now() + Duration::from_secs(2)
            )
            .await
            .is_err()
    );
    assert!(
        state
            .select_fund(
                &backend,
                &registry,
                999,
                tokio::time::Instant::now() + Duration::from_secs(2)
            )
            .await
            .is_err()
    );
    assert!(
        state
            .select_order(
                &backend,
                &registry,
                999,
                tokio::time::Instant::now() + Duration::from_secs(2)
            )
            .await
            .is_err()
    );
    mode(&backend, "Disabled").await;
}


/// Verifies that trade workspace publication matches hybrid and fences stale choices.
#[tokio::test]
#[ignore = "Requires isolated C# compatibility responder"]
async fn trade_workspace_publication_matches_hybrid_and_fences_stale_choices() {
    let backend = Backend::connect(Settings {
        url: std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap(),
        credentials_file: None,
        token: None,
        request_timeout: Duration::from_secs(3),
    })
    .await
    .unwrap();
    mode(&backend, "Normal").await;
    let registry = Registry::compiled().unwrap();
    let mut state = ifm_ui_egui::state::trades::TradeController::default();
    let request = |generation: u64, action: &str, fields: serde_json::Value| json!({"schema":1,"requestId":uuid::Uuid::new_v4().to_string(),"view":"trade-orders","intent":action,"expectedGeneration":generation,"originalId":null,"fields":fields});
    let load = request(0, "load", json!({}));
    let first = state.execute(&backend, &registry, &load).await.unwrap();
    assert_eq!(first.outcomes[0].state, "Completed", "{}", first.status);
    let fixture = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("tests/fixtures/backend/trade-workspace-session.msgpack");
    let managed: ifm_ui_egui::contract_editor::ContractResult =
        rmp_serde::from_slice(&std::fs::read(fixture).unwrap()).unwrap();
    assert_eq!(first.result.choices, managed.choices);
    let mut context = first.result.context.clone();
    assert_eq!(
        context.remove("asOfUtc"),
        Some("2026-10-26T12:30:00.0000000Z".into())
    );
    // The legacy managed workspace predates the optional draft tab-label field.
    // Its absent value is equivalent to the native empty label before Add Trade.
    let mut managed_context = managed.context.clone();
    managed_context.entry("preparedTradeLabel".into()).or_default();
    // The managed fixture enabled Add Trade even though its sole primary is
    // still NewTrade. The native editor now waits until that opening is placed.
    managed_context.insert("canAddTrade".into(), "False".into());
    // Selected-order actions now come from the owning backend policy, not the
    // legacy hybrid controller. Assert them explicitly before comparing display data.
    for (key, enabled) in [("canCreateOrder",true),("canRemoveOrder",true),("canAddTrade",false),
        ("canChangeTrade",true),("canRemoveTrade",true),("canLoadTrade",false)] {
        assert_eq!(context.remove(key),Some(if enabled {"True"}else{"False"}.into()));
        context.remove(&format!("{key}Reason")); managed_context.remove(key);
    }
    // Submission now belongs to the backend-qualified blotter. The legacy
    // workspace's local canSubmit flag is not a native workspace capability.
    assert_eq!(managed_context.remove("canSubmit"),Some("True".into()));
    assert!(!context.contains_key("canSubmit"));
    // The native Change Trade dialog publishes its selected draft explicitly.
    // Check those new fields exactly before comparing the shared display contract.
    for (key, value) in [("changeBaseContract","ESZ6"),("changeEffectiveDate","2026-10-26"),
        ("changeTradeClosing","false"),("changeTradeReference",""),("changeTradeType","ShortIronCondor")] {
        assert_eq!(context.remove(key),Some(value.into()));
    }
    assert_eq!(context, managed_context);
    assert_eq!(first.result.rows.len(), managed.rows.len());
    for (native, source) in first.result.rows.iter().zip(&managed.rows) {
        assert_eq!(native.id, source.id);
        assert_eq!(native.fields, source.fields);
        let native_data = ifm_ui_egui::wire::decode::<serde_json::Value>(native.data.as_ref().unwrap()).unwrap();
        let mut managed_data = ifm_ui_egui::wire::decode::<serde_json::Value>(source.data.as_ref().unwrap()).unwrap();
        // These additive native fields default to empty when an older managed row omits them.
        // Populated native values must still match managed evidence exactly.
        if let Some(row) = managed_data.as_object_mut() {
            for key in ["tradeStatus", "tradeReference", "instructionReference"] {
                if native_data.get(key).is_some() {
                    row.entry(key).or_insert_with(|| serde_json::Value::String(String::new()));
                }
            }
        }
        assert_eq!(native_data, managed_data);
    }
    let stale = state
        .execute(
            &backend,
            &registry,
            &request(0, "fund", json!({"index":"0"})),
        )
        .await
        .unwrap();
    assert_eq!(stale.outcomes[0].state, "Failed");
    assert_eq!(state.data.order, Some(123));
    let repeated = state.execute(&backend, &registry, &load).await.unwrap();
    assert_eq!(
        repeated.outcomes[0].request_id,
        first.outcomes[0].request_id
    );
    assert_eq!(repeated.outcomes[0].state, first.outcomes[0].state);
    assert_eq!(repeated.outcomes[0].message, first.outcomes[0].message);
    let mut collision = load.clone();
    collision["fields"] = json!({"index":"1"});
    assert!(
        state
            .execute(&backend, &registry, &collision)
            .await
            .is_err()
    );
    mode(&backend, "Disabled").await;
}
