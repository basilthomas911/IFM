use super::*;
use databento::dbn::Mbp10Msg;

const START: i64 = 1_793_802_600_000_000_000;

#[test]
fn explicit_session_requires_actual_ack_and_has_separate_vwap_stream_identity() {
    let mut e=Epoch::new(Date::from_calendar_date(2026,time::Month::November,4).unwrap(),9,Lane::FuturesGlbx,START/100,4).unwrap();
    e.bind_session(9,99).unwrap();
    assert!(e.bind_session(9,100).is_err());
    e.register(9,42,1,"ES20261218",250_000_000,true).unwrap();e.allow_source(9,1,&[42]).unwrap();e.complete_warmup(9,42).unwrap();
    let first=input(1,7_400_000_000_000,2);advance(&e,first);let output=e.apply(9,1,first,false).unwrap();
    let publication=output.publications[1].unwrap();assert_eq!(publication.source.generation_low,9);assert_eq!(publication.fields[33],99);
    let now=(first.available_ns+99)/100;
    assert!(e.require_session_handoff(9,1,now).is_err());e.acknowledge(9,1).unwrap();
    assert!(e.require_session_handoff(9,0,now).is_err());assert!(e.require_session_handoff(9,1,now-1).is_err());
    e.require_session_handoff(9,1,now).unwrap();e.stop_admission(9).unwrap();assert!(e.require_session_handoff(9,1,now).is_err());
}

fn epoch(complete: bool) -> Epoch {
    let mut value = Epoch::new(
        Date::from_calendar_date(2026, time::Month::November, 4).unwrap(),
        9,
        Lane::FuturesGlbx,
        START / 100,
        4,
    )
    .unwrap();
    value
        .register(9, 42, 1, "ES20261218", 250_000_000, true)
        .unwrap();
    value.allow_source(9, 1, &[42]).unwrap();
    if complete {
        value.complete_warmup(9, 42).unwrap();
    }
    value
}
fn input(ordinal: u64, price: i64, size: u32) -> Input {
    let mut record = Mbp10Msg {
        ts_recv: START as u64 + ordinal * 1_000_000_000 + 1,
        sequence: ordinal as u32,
        price,
        size,
        action: b'T' as _,
        side: b'B' as _,
        ..Default::default()
    };
    record.hd.instrument_id = 42;
    record.hd.publisher_id = 1;
    record.hd.ts_event = START as u64 + ordinal * 1_000_000_000;
    record.levels[0].bid_px = price - 250_000_000;
    record.levels[0].ask_px = price;
    record.levels[0].bid_sz = 5;
    record.levels[0].ask_sz = 7;
    let frame = crate::historical::replay::mbp10(&record, ordinal).unwrap();
    Input {
        source: 1,
        ordinal,
        available_ns: frame.available_ns,
        quote: Some(frame.quote),
        trade: frame.trade,
    }
}
fn advance(epoch: &Epoch, input: Input) {
    epoch
        .advance_clock(
            9,
            input.available_ns / 100 + i64::from(input.available_ns % 100 != 0),
        )
        .unwrap();
}

#[test]
fn pending_and_committed_retries_cannot_double_volume_or_emit_again() {
    let mut e = epoch(true);
    let first = input(1, 7_400_000_000_000, 2);
    advance(&e, first);
    let output = e.apply(9, 1, first, false).unwrap();
    assert!(output.publications.iter().all(Option::is_some));
    assert_eq!(e.book.vwap(42).unwrap().volume, 2);
    assert!(!e.apply(9, 1, first, false).unwrap().already_committed);
    assert_eq!(e.book.vwap(42).unwrap().volume, 2);
    assert!(
        e.apply(9, 2, input(2, 7_401_000_000_000, 3), false)
            .is_err()
    );
    assert!(
        e.advance_clock(9, (first.available_ns + 1000) / 100)
            .is_err()
    );
    assert!(e.acknowledge(9, 2).is_err());
    e.acknowledge(9, 1).unwrap();
    e.acknowledge(9, 1).unwrap();
    let duplicate = e.apply(9, 1, first, false).unwrap();
    assert!(duplicate.already_committed && duplicate.publications.iter().all(Option::is_none));
    assert_eq!(e.book.vwap(42).unwrap().volume, 2);
}

#[test]
fn genuine_book_pipeline_keeps_warmup_volume_and_exact_vwap_without_warmup_publications() {
    let mut e = epoch(false);
    let first = input(1, 7_400_000_000_000, 2);
    advance(&e, first);
    let warmed = e.apply(9, 1, first, true).unwrap();
    assert!(warmed.publications.iter().all(Option::is_none));
    assert!(!e.book.vwap(42).unwrap().replay_complete);
    assert!(e.complete_warmup(9, 42).is_err()); // Application must finish seed effects first.
    e.acknowledge(9, 1).unwrap();
    e.complete_warmup(9, 42).unwrap();
    let second = input(2, 7_401_000_000_000, 3);
    advance(&e, second);
    let output = e.apply(9, 2, second, false).unwrap();
    let vwap = e.book.vwap(42).unwrap();
    assert!(vwap.valid && vwap.replay_complete);
    assert_eq!(
        (
            vwap.volume,
            vwap.price_volume.coefficient,
            vwap.price_volume.scale
        ),
        (5, 37003, 0)
    );
    assert_eq!(
        e.book
            .statistics(
                42,
                Date::from_calendar_date(2026, time::Month::November, 4).unwrap()
            )
            .unwrap()
            .volume,
        5
    );
    let trade = output.publications[1].unwrap();
    assert_eq!(
        trade.source.fields[1],
        second.trade.unwrap().header.event_ns
    );
    assert_eq!(
        trade.source.fields[2],
        second.trade.unwrap().header.received_ns
    );
    assert_eq!(trade.source.fields[5], 7_401_000_000_000);
    assert_eq!(trade.fields[63], e.clock.utc_ticks().unwrap());
}

#[test]
fn future_input_wrong_publisher_or_unregistered_source_cannot_mutate_book() {
    let mut e = epoch(true);
    let first = input(1, 7_400_000_000_000, 2);
    assert!(e.apply(9, 1, first, false).is_err()); // Clock not acknowledged yet.
    advance(&e, first);
    assert!(e.apply(10, 1, first, false).is_err());
    assert!(e.apply(9, 1, Input { source: 2, ..first }, false).is_err());
    let mut wrong = first;
    wrong.quote.as_mut().unwrap().header.publisher = 2;
    assert!(e.apply(9, 1, wrong, false).is_err());
    assert!(
        e.reader("ES20261218")
            .unwrap()
            .unwrap()
            .quote()
            .unwrap()
            .is_none()
    );
    assert_eq!(e.book.vwap(42).unwrap().volume, 0);
}

#[test]
fn an_unavailable_book_withdraws_the_current_quote_without_manufacturing_a_price() {
    let mut e = epoch(true);
    let first = input(1, 7_400_000_000_000, 2);
    advance(&e, first);
    e.apply(9, 1, first, false).unwrap();
    e.acknowledge(9, 1).unwrap();
    let mut missing = input(2, 7_401_000_000_000, 0);
    missing.trade = None;
    let q = missing.quote.as_mut().unwrap();
    q.bid = 0;
    q.ask = 0;
    q.bid_size = 0;
    q.ask_size = 0;
    q.header.flags |= 4;
    advance(&e, missing);
    let value = e.apply(9, 2, missing, false).unwrap();
    let quote = e
        .reader("ES20261218")
        .unwrap()
        .unwrap()
        .quote()
        .unwrap()
        .unwrap()
        .value;
    assert_eq!(
        (quote.bid, quote.ask, quote.bid_size, quote.ask_size),
        (Some(0), Some(0), 0, 0)
    );
    assert_eq!(value.publications[0].unwrap().source.fields[4] >> 16 & 4, 4);
    assert!(value.publications[1].is_none());
    assert_eq!(e.book.vwap(42).unwrap().volume, 2);
}

#[test]
fn stop_blocks_new_admission_but_drains_the_current_frame_and_retirement_fences_readers() {
    let mut e = epoch(true);
    let first = input(1, 7_400_000_000_000, 2);
    advance(&e, first);
    let reader = e.reader("ES20261218").unwrap().unwrap();
    e.apply(9, 1, first, false).unwrap();
    e.stop_admission(9).unwrap();
    e.acknowledge(9, 1).unwrap();
    assert!(
        e.apply(9, 2, input(2, 7_401_000_000_000, 3), false)
            .is_err()
    );
    assert!(reader.quote().unwrap().is_some());
    e.retire().unwrap();
    assert!(reader.quote().unwrap().is_none());
    assert!(e.advance_clock(9, START / 100).is_err());
}

#[test]
fn registration_and_source_identity_cannot_change_after_qualification() {
    let mut e = epoch(true);
    e.register(9, 42, 1, "ES20261218", 250_000_000, true)
        .unwrap();
    assert!(
        e.register(9, 42, 1, "NQ20261218", 250_000_000, true)
            .is_err()
    );
    assert!(e.allow_source(9, 1, &[999]).is_err());
    assert!(e.allow_source(9, 2, &vec![42; 4161]).is_err());
    assert!(e.apply(9, 1, input(1, 7_400_000_000_000, 2), true).is_err());
    assert!(
        epoch(false)
            .apply(9, 1, input(1, 7_400_000_000_000, 2), false)
            .is_err()
    );
}

#[test]
fn distinct_file_records_with_identical_exchange_keys_keep_all_volume_and_original_fields() {
    let mut e = epoch(false);
    let first = input(1, 7_400_000_000_000, 2);
    advance(&e, first);
    e.apply(9, 1, first, true).unwrap();
    e.acknowledge(9, 1).unwrap();
    let mut second = input(2, 7_401_000_000_000, 3);
    second.available_ns = first.available_ns;
    second.quote.as_mut().unwrap().header = first.quote.unwrap().header;
    second.trade.as_mut().unwrap().header = first.trade.unwrap().header;
    e.apply(9, 2, second, true).unwrap();
    e.acknowledge(9, 2).unwrap();
    e.complete_warmup(9, 42).unwrap();
    let mut third = second;
    third.ordinal = 3;
    third.trade.as_mut().unwrap().size = 7;
    let output = e.apply(9, 3, third, false).unwrap();
    let trade = output.publications[1].unwrap();
    assert_eq!(trade.source.fields[0], 1); // Original exchange sequence, not synthetic ordinal.
    assert_eq!(trade.source.fields[1], first.trade.unwrap().header.event_ns);
    assert_eq!(trade.fields[41], 12); // 2 + 3 + 7, including tied history inputs.
    assert_eq!(trade.fields[31], 12); // Session volume agrees with VWAP volume.
    assert_eq!(trade.fields[35], 1); // First post-history execution ordinal.
    e.acknowledge(9, 3).unwrap();
    assert!(e.apply(9, 3, third, false).unwrap().already_committed);
    let mut fourth = third;
    fourth.ordinal = 4; // Even identical executions are distinct when original file ordinals differ.
    let output = e.apply(9, 4, fourth, false).unwrap();
    assert_eq!(output.publications[1].unwrap().fields[41], 19);
    assert_eq!(output.publications[1].unwrap().fields[31], 19);
    assert_eq!(e.reader("ES20261218").unwrap().unwrap().trade().unwrap().unwrap().value.price, 7_401_000_000_000);
    e.acknowledge(9, 4).unwrap();
}
