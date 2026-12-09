//! Offline replay ABI. Handles belong to a separate registry: they cannot open
//! providers, live lanes or HTTP history clients through the live runtime ABI.
use super::publication::NativePublication;
use super::runtime::{Status, boundary, valid};
use crate::{
    dataset::{
        records::{Header, Quote, Trade},
        transport::Lane,
    },
    replay::{Epoch, Input},
};
use std::{
    collections::BTreeMap,
    sync::{Arc, Mutex, OnceLock},
};

/// Frozen configuration, 48 bytes. UTC is in Unix 100 ns ticks.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Configuration {
    /// Exact DTO size in bytes.
    pub size: u32,
    /// Explicit application ValueDate as YYYYMMDD.
    pub date: u32,
    /// Controlled UTC ticks since the Unix epoch.
    pub utc_ticks: i64,
    /// Opaque worker generation low 64 bits.
    pub generation_low: u64,
    /// Opaque worker generation high 64 bits.
    pub generation_high: u64,
    /// Bounded contract capacity, 1..4160.
    pub capacity: u32,
    /// 1 GLBX futures or 2 XCBF futures; options are rejected.
    pub lane: u32,
    /// Reserved and required to be zero.
    pub reserved: u64,
}
/// Exact source facts, 136 bytes. Presence bit 0 is quote, bit 1 is trade.
/// All timestamps retain nanoseconds; only controlled UTC uses 100 ns ticks.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Frame {
    /// Exact DTO size in bytes.
    pub size: u32,
    /// Manifest source identity.
    pub source: u32,
    /// Application frame sequence, starting at one.
    pub sequence: u64,
    /// Original source record ordinal.
    pub ordinal: u64,
    /// Causal availability in Unix nanoseconds.
    pub available_ns: i64,
    /// Original provider event nanoseconds.
    pub event_ns: i64,
    /// Original provider receive nanoseconds.
    pub receive_ns: i64,
    /// Opaque worker generation low 64 bits.
    pub generation_low: u64,
    /// Opaque worker generation high 64 bits.
    pub generation_high: u64,
    /// Qualified provider instrument identity.
    pub instrument: u32,
    /// Original provider sequence, independent of frame sequence.
    pub provider_sequence: u32,
    /// Qualified provider publisher identity.
    pub publisher: u16,
    /// Original DBN schema numeric identity.
    pub schema: u16,
    /// Normalized quote flags, preserving undefined-book state.
    pub flags: u8,
    /// Quote bit 0 and trade bit 1; at least one required.
    pub presence: u8,
    /// One for consumed initial history, zero for normal publication.
    pub warmup: u8,
    /// Independent normalized trade flags; zero for absent trades.
    pub trade_flags: u8,
    /// Exact bid in nanounits.
    pub bid: i64,
    /// Exact ask in nanounits.
    pub ask: i64,
    /// Original execution price in nanounits.
    pub price: i64,
    /// Bid contract quantity.
    pub bid_size: u32,
    /// Ask contract quantity.
    pub ask_size: u32,
    /// Bid order count.
    pub bid_count: u32,
    /// Ask order count.
    pub ask_count: u32,
    /// Original execution contract quantity.
    pub trade_size: u32,
    /// Original receive-event timing delta in nanoseconds.
    pub delta_ns: i32,
    /// Original provider execution action byte.
    pub action: u8,
    /// Original provider aggressor side byte.
    pub side: u8,
    /// Original DBN execution condition flags.
    pub dbn_flags: u8,
    /// Original provider book depth.
    pub depth: u8,
    /// Reserved and required to be zero.
    pub reserved_tail: u32,
}
/// Frozen publications, 1336 bytes; quote precedes trade. An acknowledged retry
/// has already_committed=1 and count=0. Unused publication slots are all zero.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct ResultFrame {
    /// Exact DTO size in bytes.
    pub size: u32,
    /// Number of populated publications, zero through two.
    pub count: u32,
    /// Application frame sequence, starting at one.
    pub sequence: u64,
    /// One for an exact acknowledged retry, otherwise zero.
    pub already_committed: u32,
    /// Reserved and required to be zero.
    pub reserved: u32,
    /// Frozen source plus derived-state publications, quote then trade.
    pub publications: [NativePublication; 2],
}
struct Registry {
    next: u64,
    epochs: BTreeMap<u64, Arc<Mutex<Epoch>>>,
}
static REGISTRY: OnceLock<Mutex<Registry>> = OnceLock::new();
fn registry() -> &'static Mutex<Registry> {
    REGISTRY.get_or_init(|| {
        Mutex::new(Registry {
            next: 1 << 63,
            epochs: BTreeMap::new(),
        })
    })
}
fn epoch(handle: u64) -> Result<Arc<Mutex<Epoch>>, Status> {
    registry()
        .lock()
        .map_err(|_| Status::InternalFailure)?
        .epochs
        .get(&handle)
        .cloned()
        .ok_or(Status::InvalidHandle)
}
fn identity(low: u64, high: u64) -> u128 {
    u128::from(low) | (u128::from(high) << 64)
}
fn execute(handle: u64, call: impl FnOnce(&mut Epoch) -> Result<(), String>) -> Result<(), Status> {
    let epoch = epoch(handle)?;
    let mut epoch = epoch.lock().map_err(|_| Status::InternalFailure)?;
    call(&mut epoch).map_err(|_| Status::InvalidInput)
}

/// Binds a fresh offline epoch to its explicit session/VWAP stream identity.
/// Existing ABI callers that do not bind retain their original behavior.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_session_bind_v1(handle: u64, low: u64, high: u64, session_low: u64, session_high: u64) -> i32 {
    boundary(|| execute(handle, |epoch| epoch.bind_session(identity(low, high), identity(session_low, session_high))))
}

/// Proves exact native ACK and frozen clock before a process-local session handoff.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_handoff_ready_v1(handle: u64, low: u64, high: u64, sequence: u64, utc_ticks: i64) -> i32 {
    boundary(|| execute(handle, |epoch| epoch.require_session_handoff(identity(low, high), sequence, utc_ticks)))
}

/// Creates only an empty offline epoch, without tasks or network clients.
/// # Safety
/// config is aligned readable storage, output is independent aligned writable
/// storage. Neither pointer is retained. Errors preserve output.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_create_v1(
    config: *const Configuration,
    output: *mut u64,
) -> i32 {
    boundary(|| {
        if !valid(config.cast_mut()) || !valid(output) {
            return Err(Status::InvalidInput);
        }
        // SAFETY: Alignment was checked; caller guarantees readable DTO storage.
        let config = unsafe { config.read() };
        if config.size as usize != std::mem::size_of::<Configuration>() {
            return Err(Status::AbiMismatch);
        }
        if config.reserved != 0 {
            return Err(Status::InvalidInput);
        }
        let date = time::Date::from_calendar_date(
            (config.date / 10000) as i32,
            (((config.date / 100) % 100) as u8)
                .try_into()
                .map_err(|_| Status::InvalidInput)?,
            (config.date % 100) as u8,
        )
        .map_err(|_| Status::InvalidInput)?;
        let lane = match config.lane {
            1 => Lane::FuturesGlbx,
            2 => Lane::FuturesXcbf,
            _ => return Err(Status::InvalidInput),
        };
        let value = Epoch::new(
            date,
            identity(config.generation_low, config.generation_high),
            lane,
            config.utc_ticks,
            config.capacity as usize,
        )
        .map_err(|_| Status::InvalidInput)?;
        let mut registry = registry().lock().map_err(|_| Status::InternalFailure)?;
        if registry.epochs.len() >= 4 {
            return Err(Status::Capacity);
        }
        let handle = registry.next.checked_add(1).ok_or(Status::Capacity)?;
        registry.next = handle;
        registry.epochs.insert(handle, Arc::new(Mutex::new(value)));
        // SAFETY: Caller guarantees aligned exclusive output storage, checked above.
        unsafe {
            output.write(handle);
        }
        Ok(())
    })
}

/// Registers an application-qualified exact definition. UTF-8 is copied before return.
/// # Safety
/// contract addresses length readable bytes, 1..256. No pointer is retained.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_register_v1(
    handle: u64,
    low: u64,
    high: u64,
    instrument: u32,
    publisher: u16,
    tick: i64,
    vwap: u32,
    contract: *const u8,
    length: u32,
) -> i32 {
    boundary(|| {
        if contract.is_null() || !(1..=256).contains(&length) || vwap > 1 {
            return Err(Status::InvalidInput);
        }
        // SAFETY: Non-null input and bounded length were checked; caller guarantees readable bytes.
        let name =
            std::str::from_utf8(unsafe { std::slice::from_raw_parts(contract, length as usize) })
                .map_err(|_| Status::InvalidInput)?;
        execute(handle, |epoch| {
            epoch.register(
                identity(low, high),
                instrument,
                publisher,
                name,
                tick,
                vwap == 1,
            )
        })
    })
}
/// Freezes exact instrument membership for one source.
/// # Safety
/// instruments holds length aligned readable u32 values, 1..4160.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_source_v1(
    handle: u64,
    low: u64,
    high: u64,
    source: u32,
    instruments: *const u32,
    length: u32,
) -> i32 {
    boundary(|| {
        if !valid(instruments.cast_mut()) || !(1..=4160).contains(&length) {
            return Err(Status::InvalidInput);
        }
        // SAFETY: Alignment and bounded length were checked; caller guarantees readable IDs.
        let instruments = unsafe { std::slice::from_raw_parts(instruments, length as usize) };
        execute(handle, |epoch| {
            epoch.allow_source(identity(low, high), source, instruments)
        })
    })
}
/// Advances controlled UTC only after the preceding frame has been acknowledged.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_clock_v1(
    handle: u64,
    low: u64,
    high: u64,
    ticks: i64,
) -> i32 {
    boundary(|| {
        execute(handle, |epoch| {
            epoch.advance_clock(identity(low, high), ticks)
        })
    })
}
/// Signals a genuine consumed history boundary, after application seed effects drain.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_warmup_complete_v1(
    handle: u64,
    low: u64,
    high: u64,
    instrument: u32,
) -> i32 {
    boundary(|| {
        execute(handle, |epoch| {
            epoch.complete_warmup(identity(low, high), instrument)
        })
    })
}
/// Applies one frame without retaining caller memory. Output is untouched on error.
/// # Safety
/// input is aligned readable Frame storage; output is independent aligned writable
/// ResultFrame storage. They must not alias, including concurrent calls.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_apply_v1(
    handle: u64,
    input: *const Frame,
    output: *mut ResultFrame,
) -> i32 {
    boundary(|| {
        if !valid(input.cast_mut()) || !valid(output) {
            return Err(Status::InvalidInput);
        }
        // SAFETY: Alignment was checked; caller guarantees one readable frame.
        let frame = unsafe { input.read() };
        if frame.size as usize != std::mem::size_of::<Frame>() {
            return Err(Status::AbiMismatch);
        }
        if frame.reserved_tail != 0 || frame.warmup > 1 || !(1..=3).contains(&frame.presence) {
            return Err(Status::InvalidInput);
        }
        // Absent fields must be canonical, so ignored facts cannot alter retry identity.
        if (frame.presence & 1 == 0
            && (frame.bid != 0
                || frame.ask != 0
                || frame.bid_size != 0
                || frame.ask_size != 0
                || frame.bid_count != 0
                || frame.ask_count != 0))
            || (frame.presence & 2 == 0
                && (frame.trade_flags != 0
                    || frame.price != 0
                    || frame.trade_size != 0
                    || frame.delta_ns != 0
                    || frame.action != 0
                    || frame.side != 0
                    || frame.dbn_flags != 0
                    || frame.depth != 0))
        {
            return Err(Status::InvalidInput);
        }
        let header = Header {
            instrument: frame.instrument,
            publisher: frame.publisher,
            flags: frame.flags,
            event_ns: frame.event_ns,
            received_ns: frame.receive_ns,
            sequence: frame.provider_sequence,
            schema: frame.schema,
        };
        let input = Input {
            source: frame.source,
            ordinal: frame.ordinal,
            available_ns: frame.available_ns,
            quote: (frame.presence & 1 != 0).then_some(Quote {
                header,
                bid: frame.bid,
                ask: frame.ask,
                bid_size: frame.bid_size,
                ask_size: frame.ask_size,
                bid_count: frame.bid_count,
                ask_count: frame.ask_count,
            }),
            trade: (frame.presence & 2 != 0).then_some(Trade {
                header: Header {
                    flags: frame.trade_flags,
                    ..header
                },
                price: frame.price,
                size: frame.trade_size,
                action: frame.action,
                side: frame.side,
                dbn_flags: frame.dbn_flags,
                depth: frame.depth,
                delta_ns: frame.delta_ns,
            }),
        };
        execute(handle, |epoch| {
            let admitted = epoch.apply(
                identity(frame.generation_low, frame.generation_high),
                frame.sequence,
                input,
                frame.warmup == 1,
            )?;
            // NativePublication consists exclusively of integer fields; all-zero
            // unused slots have a valid representation and carry no presence.
            let mut result = ResultFrame {
                size: std::mem::size_of::<ResultFrame>() as u32,
                count: 0,
                sequence: frame.sequence,
                already_committed: u32::from(admitted.already_committed),
                reserved: 0,
                // SAFETY: This DTO contains only integers; zero is valid for every field.
                publications: unsafe { std::mem::zeroed() },
            };
            for value in admitted.publications.into_iter().flatten() {
                result.publications[result.count as usize] = value;
                result.count += 1;
            }
            // SAFETY: Caller guarantees one aligned exclusive output, checked above.
            unsafe {
                output.write(result);
            }
            Ok(())
        })
    })
}
/// Acknowledges durable application effects; never inferred from drained outputs.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_ack_v1(
    handle: u64,
    low: u64,
    high: u64,
    sequence: u64,
) -> i32 {
    boundary(|| {
        execute(handle, |epoch| {
            epoch.acknowledge(identity(low, high), sequence)
        })
    })
}
/// Stops new admission while allowing the outstanding frame to drain.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_stop_v1(handle: u64, low: u64, high: u64) -> i32 {
    boundary(|| execute(handle, |epoch| epoch.stop_admission(identity(low, high))))
}
/// Explicitly retires an epoch, invalidating readers and dropping pending work.
/// This is cancellation/teardown, never evidence that a frame/run completed.
/// Concurrent calls return Busy; removed handle identities are never reused.
#[unsafe(no_mangle)]
pub extern "C" fn ifm_market_data_replay_release_v1(handle: u64, low: u64, high: u64) -> i32 {
    boundary(|| {
        let mut registry = registry().lock().map_err(|_| Status::InternalFailure)?;
        let epoch = registry.epochs.get(&handle).ok_or(Status::InvalidHandle)?;
        if Arc::strong_count(epoch) != 1 {
            return Err(Status::Busy);
        }
        let mut value = epoch.lock().map_err(|_| Status::InternalFailure)?;
        value
            .retire_generation(identity(low, high))
            .map_err(|_| Status::InvalidInput)?;
        drop(value);
        registry.epochs.remove(&handle);
        Ok(())
    })
}

#[cfg(test)]
mod tests;
