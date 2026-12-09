use super::*;
use std::sync::Mutex;
static TEST_LOCK: Mutex<()> = Mutex::new(());
const START: i64 = 1_793_802_600_000_000_000;
struct Handle(u64);
impl Drop for Handle {
    fn drop(&mut self) {
        assert_eq!(ifm_market_data_replay_release_v1(self.0, 9, 0), 0);
    }
}
fn create() -> Handle {
    let config = Configuration {
        size: 48,
        date: 20261104,
        utc_ticks: START / 100,
        generation_low: 9,
        capacity: 4,
        lane: 1,
        ..Default::default()
    };
    let mut handle = 0;
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_create_v1(&config, &mut handle) },
        0
    );
    assert_ne!(handle & (1 << 63), 0);
    let name = b"ES20261218";
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe {
            ifm_market_data_replay_register_v1(
                handle,
                9,
                0,
                42,
                1,
                250_000_000,
                1,
                name.as_ptr(),
                name.len() as u32,
            )
        },
        0
    );
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_source_v1(handle, 9, 0, 1, &42, 1) },
        0
    );
    Handle(handle)
}
fn frame(warmup: bool) -> Frame {
    Frame {
        size: 136,
        source: 1,
        sequence: 1,
        ordinal: 17,
        available_ns: START + 1,
        event_ns: START,
        receive_ns: START + 1,
        generation_low: 9,
        instrument: 42,
        provider_sequence: 87,
        publisher: 1,
        schema: databento::dbn::Schema::Mbp10 as u16,
        presence: 3,
        warmup: u8::from(warmup),
        bid: 7_399_750_000_000,
        ask: 7_400_000_000_000,
        price: 7_400_000_000_000,
        bid_size: 5,
        ask_size: 7,
        bid_count: 2,
        ask_count: 3,
        trade_size: 2,
        action: b'T',
        side: b'B',
        dbn_flags: 128,
        depth: 0,
        delta_ns: -7,
        ..Default::default()
    }
}
fn empty() -> ResultFrame {
    // SAFETY: All-zero integer DTO fields have valid representations.
    unsafe { std::mem::zeroed() }
}

#[test]
fn fixed_abi_layout_and_invalid_inputs_preserve_outputs() {
    let _lock = TEST_LOCK.lock().unwrap();
    assert_eq!(std::mem::size_of::<Configuration>(), 48);
    assert_eq!(std::mem::size_of::<Frame>(), 136);
    assert_eq!(std::mem::size_of::<ResultFrame>(), 1336);
    assert_eq!(std::mem::offset_of!(Frame, bid), 80);
    assert_eq!(std::mem::offset_of!(ResultFrame, publications), 24);
    let mut handle = 123;
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_create_v1(std::ptr::null(), &mut handle) },
        1
    );
    assert_eq!(handle, 123);
    let h = create();
    let mut output = empty();
    output.sequence = 123;
    let mut input = frame(false);
    input.size = 0;
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        3
    );
    input.size = 136;
    input.presence = 4;
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        1
    );
    assert_eq!(output.sequence, 123);
    assert_eq!(
        super::super::runtime::instance(h.0).err(),
        Some(Status::InvalidHandle)
    );
    assert_eq!(ifm_market_data_replay_clock_v1(1, 9, 0, START / 100), 6);
}

#[test]
fn abi_preserves_exact_source_and_requires_ack_before_advancing() {
    let _lock = TEST_LOCK.lock().unwrap();
    let h = create();
    assert_eq!(ifm_market_data_replay_warmup_complete_v1(h.0, 9, 0, 42), 0);
    let input = frame(false);
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 1),
        0
    );
    let mut output = empty();
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        0
    );
    assert_eq!(
        (output.count, output.already_committed, output.sequence),
        (2, 0, 1)
    );
    assert_eq!(output.publications[0].source.kind, 1);
    assert_eq!(output.publications[1].source.kind, 2);
    assert_eq!(output.publications[0].source.fields[1], START);
    assert_eq!(output.publications[0].source.fields[2], START + 1);
    assert_eq!(output.publications[1].source.fields[5], input.price);
    assert_eq!(output.publications[1].source.fields[9], 128);
    assert_eq!(output.publications[1].source.fields[11], -7);
    assert_eq!(output.publications[1].fields[41], 2); // Exact VWAP volume.
    assert_eq!(output.publications[1].fields[63], START / 100 + 1);
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 2),
        1
    );
    assert_eq!(ifm_market_data_replay_ack_v1(h.0, 8, 0, 1), 1);
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        0
    );
    assert_eq!(output.publications[1].fields[41], 2);
    assert_eq!(ifm_market_data_replay_ack_v1(h.0, 9, 0, 1), 0);
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        0
    );
    assert_eq!((output.count, output.already_committed), (0, 1));
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 2),
        0
    );
}

#[test]
fn warmup_is_quiet_and_stop_drains_without_admitting_new_frames() {
    let _lock = TEST_LOCK.lock().unwrap();
    let h = create();
    let mut input = frame(true);
    let mut output = empty();
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 1),
        0
    );
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        0
    );
    assert_eq!(output.count, 0);
    assert_eq!(ifm_market_data_replay_warmup_complete_v1(h.0, 9, 0, 42), 1);
    assert_eq!(ifm_market_data_replay_stop_v1(h.0, 9, 0), 0);
    assert_eq!(ifm_market_data_replay_ack_v1(h.0, 9, 0, 1), 0);
    input.sequence = 2;
    input.ordinal += 1;
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        1
    );
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 2),
        1
    );
}

#[test]
fn undefined_book_flags_remain_distinct_from_trade_flags() {
    let _lock = TEST_LOCK.lock().unwrap();
    let h = create();
    assert_eq!(ifm_market_data_replay_warmup_complete_v1(h.0, 9, 0, 42), 0);
    let mut input = frame(false);
    input.flags = 4;
    input.bid = 0;
    input.bid_size = 0;
    let mut output = empty();
    assert_eq!(
        ifm_market_data_replay_clock_v1(h.0, 9, 0, START / 100 + 1),
        0
    );
    assert_eq!(
        // SAFETY: Test-owned inputs and disjoint outputs outlive the call; null is tested only on the validated rejection path.
        unsafe { ifm_market_data_replay_apply_v1(h.0, &input, &mut output) },
        0
    );
    assert_eq!((output.publications[0].source.fields[4] >> 16) & 255, 4);
    assert_eq!((output.publications[1].source.fields[4] >> 16) & 255, 0);
    assert_eq!(ifm_market_data_replay_ack_v1(h.0, 9, 0, 1), 0);
    assert_eq!(ifm_market_data_replay_release_v1(h.0, 8, 0), 1);
}

#[test]
fn explicit_retirement_fences_readers_and_handles_without_claiming_pending_completion() {
    let _lock = TEST_LOCK.lock().unwrap();
    let h = create();
    let handle = h.0;
    let reader = epoch(handle)
        .unwrap()
        .lock()
        .unwrap()
        .reader("ES20261218")
        .unwrap()
        .unwrap();
    assert_eq!(ifm_market_data_replay_release_v1(handle, 9, 0), 0);
    std::mem::forget(h);
    assert!(reader.quote().unwrap().is_none());
    assert_eq!(ifm_market_data_replay_ack_v1(handle, 9, 0, 1), 6);
    let next = create();
    assert_ne!(next.0, handle);
}
