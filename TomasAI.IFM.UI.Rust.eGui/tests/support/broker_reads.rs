use ifm_ui_egui::models::cells::Cells;
use super::*;
use ifm_ui_egui::{backend::schema::Registry, services::broker_reads::*};


/// Provides mode for the broker reads implementation.
async fn mode(b: &Backend, name: &str) {
    service_result(
        &b.request(
            &ActorSubject::query("NativeCompatibility", "BrokerReadMode", "none"),
            &name.into(),
            None,
            None,
        )
        .await
        .unwrap(),
    )
    .unwrap();
}


/// Verifies that broker reads keep account order and execution evidence scoped.
#[tokio::test]
#[ignore = "Requires isolated C# compatibility responder"]
async fn broker_reads_keep_account_order_and_execution_evidence_scoped() {
    let b = Backend::connect(Settings {
        url: std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap(),
        credentials_file: None,
        token: None,
        request_timeout: Duration::from_secs(2),
    })
    .await
    .unwrap();
    let r = Registry::compiled().unwrap();
    let scope = Scope {
        portfolio: 1,
        fund: 2,
        order: 123,
    };
    let deadline = || tokio::time::Instant::now() + Duration::from_secs(1);
    mode(&b, "Normal").await;
    let a = account(&b, &r, "IFM-EMULATOR-PAPER", deadline())
        .await
        .unwrap()
        .unwrap();
    assert_eq!(a.cell("Gate").text(), "Open");
    assert_eq!(a.cell("DevelopmentQualificationsExempt").text(), "true");
    let proof = evidence(&b, &r, &[scope, scope], deadline()).await.unwrap();
    assert_eq!(proof.orders.len(), 2);
    assert_eq!(proof.executions.len(), 1);
    assert_eq!(
        proof.executions[0].cell("CumulativeFilledQuantity").text(),
        "1"
    );
    let count = b
        .request(
            &ActorSubject::query("NativeCompatibility", "BrokerReadCount", "none"),
            &Value::Nil,
            None,
            None,
        )
        .await
        .unwrap();
    assert_eq!(
        service_result(&count).unwrap().as_array().unwrap()[0],
        Value::from(1)
    );
    for fault in ["WrongScope", "Duplicate", "WrongAttempt", "Unavailable"] {
        mode(&b, fault).await;
        assert!(
            evidence(&b, &r, &[scope], deadline()).await.is_err(),
            "{fault}"
        );
    }
    mode(&b, "WrongAccount").await;
    assert!(
        account(&b, &r, "IFM-EMULATOR-PAPER", deadline())
            .await
            .is_err()
    );
    mode(&b, "MissingExecution").await;
    let proof = evidence(&b, &r, &[scope], deadline()).await.unwrap();
    assert_eq!(proof.orders.len(), 2);
    assert!(proof.executions.is_empty());
    mode(&b, "Normal").await;
}

#[tokio::test]
#[ignore = "Requires isolated C# compatibility responder"]
async fn composer_broker_action_flags_cross_nats_independently() {
    let b = Backend::connect(Settings { url: std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap(),
        credentials_file: None, token: None, request_timeout: Duration::from_secs(2) }).await.unwrap();
    let r=Registry::compiled().unwrap();
    for (name, update, cancel) in [("UpdateOnly",true,false),("CancelOnly",false,true)] {
        mode(&b,name).await;
        let rows=orders(&b,&r,Scope{portfolio:1,fund:2,order:123},tokio::time::Instant::now()+Duration::from_secs(2)).await.unwrap();
        let publication=ifm_ui_egui::services::broker_order_ui::mutation(&rows[0],None,false).unwrap();
        assert_eq!(publication.can_update,update);
        assert_eq!(publication.can_cancel,cancel);
    }
    mode(&b,"Normal").await;
}
