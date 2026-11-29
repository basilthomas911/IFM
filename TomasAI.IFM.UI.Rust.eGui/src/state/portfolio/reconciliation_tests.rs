//! Consumes typed C# payloads produced by the isolated PostgreSQL/NATS/emulator integration test.
use super::*;
use crate::models::{trade_contracts::{BrokerAccountSnapshotEvidence,EstablishedTradeDefinition,StrategyPositionSnapshot},wire_types::{DecimalText,FromBackend}};
use crate::portfolio::PortfolioManager;
use egui_kittest::{Harness,kittest::Queryable};

fn root()->std::path::PathBuf {
    std::env::var_os("IFM_RECONCILIATION_FIXTURES").map(std::path::PathBuf::from)
        .unwrap_or_else(||std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/fixtures/reconciliation"))
}
fn bytes(name:&str)->Vec<u8>{std::fs::read(root().join(format!("{name}.msgpack"))).unwrap()}
fn value(name:&str)->Value{crate::backend::codec::decode(&bytes(name)).unwrap()}
fn json(name:&str)->Json {
    let document:Json=serde_json::from_slice(&std::fs::read(root().join(format!("{name}.json"))).unwrap()).unwrap();
    if name=="expected" {
        let canonical:Json=serde_json::from_slice(&std::fs::read(std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../test-support/financial-reconciliation/scenario.json")).unwrap()).unwrap();
        assert_eq!(document,canonical,"Reconciliation contract fixtures must come from the current passing integration scenario");
    }
    document
}
// Exact arithmetic belongs only in this independent assertion oracle; the UI displays backend values.
fn units(raw:&str)->i128 {
    let negative=raw.starts_with('-');let raw=raw.trim_start_matches('-');let(whole,fraction)=raw.split_once('.').unwrap_or((raw,""));
    assert!(fraction.len()<=4 || fraction[4..].chars().all(|c|c=='0'));
    let mut fraction=fraction.chars().take(4).collect::<String>();while fraction.len()<4{fraction.push('0');}
    let number=whole.parse::<i128>().unwrap()*10000+fraction.parse::<i128>().unwrap();if negative{-number}else{number}
}
fn decimal(value:&Option<DecimalText>)->i128{units(value.as_ref().expect("required currency evidence").as_str())}
fn read(name:&str)->financial::Read {
    financial::Read{status:1,value:Some(value(name)),financial_revision:json("metadata")["financialRevision"].as_i64().unwrap(),
        observed_at:chrono::DateTime::parse_from_rfc3339("2026-11-27T15:00:00Z").unwrap().to_utc()}
}
fn controller()->PortfolioController {
    let mut c=PortfolioController::default();c.data.portfolio=Some(value("portfolio"));c.data.portfolios=vec![value("portfolio")];
    c.data.funds=[701,702,703].into_iter().map(|id|value(&format!("fund-{id}"))).collect();c.inline_fund_view=Some("financials".into());c
}
fn select(c:&mut PortfolioController,id:i32) {
    c.data.fund=Some(value(&format!("fund-{id}")));c.metrics=Some(value(&format!("metrics-{id}")));
    c.ledger_data=Some(financial_data::LedgerData{portfolio:json("metadata")["portfolioId"].as_i64().unwrap() as i32,fund:id,
        balances:Some(read(&format!("balances-{id}"))),transactions:Some(read(&format!("transactions-{id}"))),reservations:Some(read(&format!("reservations-{id}"))),
        journal:None,message:"Independent reconciliation fixture; committed backend financial reads.".into()});
    c.update_financial_dialog(&Registry::compiled().unwrap()).unwrap();
}

#[test]
fn account_reconciliation_renders_all_funds_cash_realized_pnl_fees_and_empty_reserves_after_switching() {
    struct State{manager:PortfolioManager,publication:ContractPublication}
    let registry=Registry::compiled().unwrap();let mut c=controller();select(&mut c,701);
    let mut manager=PortfolioManager::default();manager.open();
    let mut h=Harness::builder().with_size(eframe::egui::vec2(1800.,1200.)).build_state(
        |ctx,s:&mut State|{crate::presentation::apply(ctx);s.manager.draw(ctx,&s.publication,true);},
        State{manager,publication:ContractPublication{generation:1,result:c.result(&registry).unwrap(),..Default::default()}});
    crate::apply_winforms_typography(&h.ctx).unwrap();h.run();h.get_by_label("Funds").click();h.run();
    for(id,cash,pnl,fee)in[(701,"338,193.23 USD","-275.00","35.10"),(703,"333,150.64 USD","-177.50","5.20"),(702,"333,333.33 USD","0.00","0.00"),(701,"338,193.23 USD","-275.00","35.10")] {
        select(&mut c,id);h.state_mut().publication.generation+=1;h.state_mut().publication.result=c.result(&registry).unwrap();h.run_steps(3);
        assert!(h.query_by_label(cash).is_some(),"Fund {id} cash not rendered");
        let context=&h.state().publication.result.context;assert_eq!(context["metric6"],pnl);assert_eq!(context["metric8"],fee);
        assert!(h.query_all_by_value(pnl).next().is_some(),"Fund {id} realized P&L is not displayed");
        assert!(h.query_all_by_value(fee).next().is_some(),"Fund {id} commissions are not displayed");
        // Assert the actual text widgets are present, rather than accepting a correct but undisplayed DTO.
        let output=serde_json::to_value(&c.dialogs).unwrap();let dialogs=output.as_array().unwrap();
        let dialog=dialogs.iter().find(|d|d["key"]=="financials").unwrap();
        assert!(dialog["grids"].as_array().unwrap().iter().find(|g|g["key"]=="reservations").unwrap()["rows"].as_array().unwrap().is_empty());
        assert!(h.state().manager.controls.contains_key("metric-value:6"));assert!(h.state().manager.controls.contains_key("metric-value:8"));
        h.get_by_label("Reservations").click();h.run();assert!(h.state().manager.controls.contains_key("grid-reservations"));
        assert!(h.query_by_label(cash).is_some());
    }
}

#[test]
fn account_reconciliation_refuses_mixed_fund_panels_and_does_not_turn_missing_balance_into_zero() {
    let registry=Registry::compiled().unwrap();let mut c=controller();select(&mut c,701);
    c.data.fund=Some(value("fund-703"));
    assert!(c.update_financial_dialog(&registry).unwrap_err().contains("different Fund"));
    select(&mut c,703);c.ledger_data.as_mut().unwrap().balances=None;c.update_financial_dialog(&registry).unwrap();
    let dialog=c.dialogs.iter().find(|d|d.key=="financials").unwrap();
    assert_eq!(dialog.fields.iter().find(|f|f.key=="cash").unwrap().value,"unavailable");
}

#[test]
fn account_reconciliation_typed_positions_match_emulator_and_include_currency_multiplier_and_commissions_once() {
    let expected=json("expected");
    let broker=BrokerAccountSnapshotEvidence::from_backend(&value("broker")).unwrap();
    let positions=Vec::<StrategyPositionSnapshot>::from_backend(&value("positions")).unwrap();
    let trades=Vec::<EstablishedTradeDefinition>::from_backend(&value("trades")).unwrap();
    assert_eq!(positions.len(),11);assert_eq!(trades.len(),11);
    assert_eq!(decimal(&broker.cash_balance),units(expected["cash"].as_str().unwrap()));
    assert_eq!(decimal(&broker.available_funds),decimal(&broker.cash_balance),"a stale reserve must not survive");
    let mut quantities=BTreeMap::new();let mut market=0;let mut unrealized=0;let mut realized=0;let mut net=0;
    for p in &positions {
        assert_eq!(decimal(&p.contract_cash_multiplier),50*10000);
        let valuation=p.history_valuation.as_ref().unwrap();net+=decimal(&valuation.net_pnl);realized+=decimal(&p.realized_pnl)*50;
        for leg in p.legs.as_ref().unwrap(){assert_eq!(decimal(&leg.cash_multiplier),50*10000);}
        if p.is_open==Some(true) {
            unrealized+=decimal(&p.unrealized_pnl)*50;
            for leg in p.legs.as_ref().unwrap(){let quantity=leg.signed_quantity.unwrap();*quantities.entry(leg.contract_id.clone().unwrap()).or_insert(0)+=quantity;
                market+=i128::from(quantity)*decimal(&leg.current_price)*50;}
        }
    }
    quantities.retain(|_,q|*q!=0);
    let actual=broker.positions.as_ref().unwrap().iter().map(|p|(p.contract_id.clone().unwrap(),p.signed_quantity.unwrap())).collect::<BTreeMap<_,_>>();
    assert_eq!(quantities,actual);assert_eq!(actual.len(),15);
    assert_eq!(positions.iter().filter(|p|p.is_open==Some(true)).count(),6);
    for t in &trades {for leg in t.legs.as_ref().unwrap(){assert_eq!(decimal(&leg.cash_multiplier),50*10000);}}
    assert_eq!(realized,units(expected["grossRealized"].as_str().unwrap()));assert_eq!(unrealized,units(expected["unrealized"].as_str().unwrap()));
    assert_eq!(market,units(expected["marketValue"].as_str().unwrap()));assert_eq!(net,units(expected["netPnl"].as_str().unwrap()));
    assert_eq!(decimal(&broker.cash_balance)+market,units(expected["netValue"].as_str().unwrap()));
}
