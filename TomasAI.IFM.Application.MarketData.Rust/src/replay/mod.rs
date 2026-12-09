//! File-fed native market state. Reuses the live book and publication mapping
//! without creating a gateway, provider client, reconnect loop or background task.
use crate::{
    dataset::{
        book::Book,
        live::{Output, OutputSource},
        records::{Header, Observation, Quote, Trade},
        transport::Lane,
    },
    ffi::publication::NativePublication,
    latest::{Asset, Contract},
    pricing::Values,
    runtime::clock::Clock,
};
use std::{
    collections::{BTreeMap, BTreeSet},
    sync::Arc,
};
use time::Date;

/// One original source record; MBP-10 can contain both book and trade facts.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Input {
    /// Frozen manifest source identity, positive and bounded by registration.
    pub source: u32,
    /// Original DBN ordinal, strictly increasing per source, not exchange sequence.
    pub ordinal: u64,
    /// Causal availability in original nanoseconds.
    pub available_ns: i64,
    /// Exact optional BBO contribution, including unavailable-book flags.
    pub quote: Option<Quote>,
    /// Exact optional original execution contribution.
    pub trade: Option<Trade>,
}

/// Successful admission retains its immutable source-time publications until ack.
#[derive(Clone, Copy)]
pub struct Admission {
    /// True only when this exact input was previously acknowledged.
    pub already_committed: bool,
    /// Quote then trade, frozen before a later input can enter; warmup emits none.
    pub publications: [Option<NativePublication>; 2],
}

struct Source {
    instruments: BTreeSet<u32>,
    ordinal: u64,
}
#[derive(Clone, Copy)]
struct Pending {
    sequence: u64,
    input: Input,
    warmup: bool,
    admission: Admission,
}
#[derive(Clone, PartialEq, Eq)]
struct Registration {
    contract: String,
    publisher: u16,
    tick: i64,
    vwap: bool,
}

/// One explicit date/worker epoch. Frame acknowledgement is not inferred from an
/// empty output buffer: the application acknowledges only after its causal work
/// and durable effects finish. There is no automatic replay/resume after failure.
pub struct Epoch {
    generation: u128,
    session: u128,
    session_bound: bool,
    lane: Lane,
    clock: Clock,
    book: Book<Values>,
    registrations: BTreeMap<u32, Registration>,
    sources: BTreeMap<u32, Source>,
    complete_history: BTreeSet<u32>,
    pending: Option<Pending>,
    committed: Option<Pending>,
    retired: bool,
    admission_stopped: bool,
    failed: bool,
}

impl Epoch {
    /// Creates empty clock/book state only. No source or business work starts.
    pub fn new(
        date: Date,
        generation: u128,
        lane: Lane,
        initial_ticks: i64,
        capacity: usize,
    ) -> Result<Self, String> {
        if generation == 0 || capacity == 0 || capacity > 4160 || lane == Lane::OptionsGlbx {
            return Err("REPLAY.INVALID_FUTURES_CONFIGURATION".into());
        }
        Ok(Self {
            generation,
            session: generation,
            session_bound: false,
            lane,
            clock: Clock::new(initial_ticks, false).map_err(|e| format!("{e:?}"))?,
            book: Book::new(date, generation, capacity).map_err(|e| format!("{e:?}"))?,
            registrations: BTreeMap::new(),
            sources: BTreeMap::new(),
            complete_history: BTreeSet::new(),
            pending: None,
            committed: None,
            retired: false,
            admission_stopped: false,
            failed: false,
        })
    }

    fn require(&self, generation: u128) -> Result<(), String> {
        if generation != self.generation || self.retired || self.failed {
            Err("REPLAY.GENERATION_FENCED".into())
        } else {
            Ok(())
        }
    }

    /// Binds an explicit book/VWAP session identity before any source or contract
    /// registration. Legacy callers retain their original generation identity.
    pub fn bind_session(&mut self, generation: u128, session: u128) -> Result<(), String> {
        self.require(generation)?;
        if session == 0 || self.session_bound || !self.registrations.is_empty() || !self.sources.is_empty()
            || self.pending.is_some() || self.committed.is_some() || self.admission_stopped {
            return Err("REPLAY.SESSION_BINDING_NOT_EMPTY".into());
        }
        self.session = session; self.session_bound = true; Ok(())
    }

    /// The child cannot certify application effects, but it can independently
    /// require their exact native ACK and controlled UTC before book retirement.
    pub fn require_session_handoff(&self, generation: u128, last_sequence: u64, utc_ticks: i64) -> Result<(), String> {
        self.require(generation)?;
        if self.admission_stopped || self.pending.is_some() || self.committed.map_or(0, |frame| frame.sequence) != last_sequence
            || self.clock.utc_ticks().map_err(|error| format!("{error:?}"))? != utc_ticks {
            return Err("REPLAY.SESSION_HANDOFF_NOT_QUIESCENT".into());
        }
        Ok(())
    }

    /// Registers an application-qualified exact definition, never guessing a symbol.
    /// Existing identical registrations are idempotent, including during handoff.
    pub fn register(
        &mut self,
        generation: u128,
        instrument: u32,
        publisher: u16,
        contract: &str,
        tick: i64,
        vwap: bool,
    ) -> Result<(), String> {
        self.require(generation)?;
        if instrument == 0
            || publisher == 0
            || tick <= 0
            || contract.trim().is_empty()
            || contract.len() > 256
        {
            return Err("REPLAY.DEFINITION_INVALID".into());
        }
        let next = Registration {
            contract: contract.into(),
            publisher,
            tick,
            vwap,
        };
        if let Some(existing) = self.registrations.get(&instrument) {
            return if existing == &next {
                Ok(())
            } else {
                Err("REPLAY.DEFINITION_IDENTITY_CONFLICT".into())
            };
        }
        if self.pending.is_some() || self.admission_stopped {
            return Err("REPLAY.REGISTRATION_NOT_QUIESCENT".into());
        }
        self.book
            .register_with_policy(instrument, contract, Asset::Futures, 8, Some(tick), vwap)
            .map_err(|e| format!("{e:?}"))?;
        self.registrations.insert(instrument, next);
        Ok(())
    }

    /// Freezes allowed instrument membership for a file source before admission.
    pub fn allow_source(
        &mut self,
        generation: u128,
        source: u32,
        instruments: &[u32],
    ) -> Result<(), String> {
        self.require(generation)?;
        if instruments.len() > 4160 {
            return Err("REPLAY.SOURCE_CAPACITY_OR_PENDING_WORK".into());
        }
        let allowed = instruments.iter().copied().collect::<BTreeSet<_>>();
        if source == 0
            || allowed.is_empty()
            || allowed
                .iter()
                .any(|id| !self.registrations.contains_key(id))
        {
            return Err("REPLAY.SOURCE_BINDING_INVALID".into());
        }
        if let Some(existing) = self.sources.get(&source) {
            return if existing.instruments == allowed {
                Ok(())
            } else {
                Err("REPLAY.SOURCE_BINDING_CHANGED".into())
            };
        }
        if self.admission_stopped
            || self.pending.is_some()
            || self.sources.len() >= 128
            || allowed.len()
                + self
                    .sources
                    .values()
                    .map(|s| s.instruments.len())
                    .sum::<usize>()
                > 8192
        {
            return Err("REPLAY.SOURCE_CAPACITY_OR_PENDING_WORK".into());
        }
        self.sources.insert(
            source,
            Source {
                instruments: allowed,
                ordinal: 0,
            },
        );
        Ok(())
    }

    /// Acknowledges controlled UTC before any corresponding input is released.
    pub fn advance_clock(&self, generation: u128, ticks: i64) -> Result<(), String> {
        self.require(generation)?;
        let current = self.clock.utc_ticks().map_err(|e| format!("{e:?}"))?;
        if ticks < current {
            return Err("REPLAY.CLOCK_REGRESSION".into());
        }
        if ticks == current {
            return Ok(());
        }
        if self.admission_stopped {
            return Err("REPLAY.ADMISSION_STOPPED".into());
        }
        if self.pending.is_some() {
            return Err("REPLAY.CAUSAL_WORK_PENDING".into());
        }
        self.clock
            .update(ticks, false)
            .map_err(|e| format!("{e:?}"))
    }

    /// Marks the actual consumed initial history boundary. The application must
    /// verify manifest coverage and finish all seed work before this control call.
    pub fn complete_warmup(&mut self, generation: u128, instrument: u32) -> Result<(), String> {
        self.require(generation)?;
        if self.pending.is_some() || !self.registrations.contains_key(&instrument) {
            return Err("REPLAY.WARMUP_NOT_QUIESCENT".into());
        }
        if self.complete_history.contains(&instrument) {
            return Ok(());
        }
        self.book
            .complete_replay(generation, instrument, self.session)
            .map_err(|e| format!("{e:?}"))?;
        self.complete_history.insert(instrument);
        Ok(())
    }

    /// Applies one input with live book calculations and no downstream callbacks.
    /// A duplicate pending request returns the same frozen output; it cannot add volume.
    pub fn apply(
        &mut self,
        generation: u128,
        sequence: u64,
        input: Input,
        warmup: bool,
    ) -> Result<Admission, String> {
        self.require(generation)?;
        if let Some(pending) = self.pending {
            return if pending.sequence == sequence
                && pending.input == input
                && pending.warmup == warmup
            {
                Ok(pending.admission)
            } else {
                Err("REPLAY.CAUSAL_WORK_PENDING".into())
            };
        }
        if let Some(last) = self.committed
            && last.sequence == sequence
        {
            return if last.input == input && last.warmup == warmup {
                Ok(Admission {
                    already_committed: true,
                    publications: [None, None],
                })
            } else {
                Err("REPLAY.FRAME_IDENTITY_CONFLICT".into())
            };
        }
        if self.admission_stopped {
            return Err("REPLAY.ADMISSION_STOPPED".into());
        }
        let prior = self.committed.map_or(0, |p| p.sequence);
        if sequence
            != prior
                .checked_add(1)
                .ok_or("REPLAY.FRAME_SEQUENCE_OVERFLOW")?
        {
            return Err("REPLAY.FRAME_OUT_OF_ORDER".into());
        }
        let header = input
            .quote
            .map(|q| q.header)
            .or(input.trade.map(|t| t.header))
            .ok_or("REPLAY.INPUT_EMPTY")?;
        let source = self
            .sources
            .get(&input.source)
            .ok_or("REPLAY.SOURCE_NOT_REGISTERED")?;
        let registration = self
            .registrations
            .get(&header.instrument)
            .ok_or("REPLAY.INSTRUMENT_NOT_REGISTERED")?;
        let ticks = self.clock.utc_ticks().map_err(|e| format!("{e:?}"))?;
        if input.ordinal <= source.ordinal || !source.instruments.contains(&header.instrument) || header.publisher != registration.publisher ||
            header.event_ns <= 0 || header.received_ns <= 0 || input.available_ns < header.event_ns.max(header.received_ns) ||
            i128::from(input.available_ns) > i128::from(ticks) * 100 || !matching_header(input.quote.map(|q| q.header), input.trade.map(|t| t.header)) ||
            input.trade.is_some_and(|t| t.action != b'T' || !matches!(t.header.schema, value if value == databento::dbn::Schema::Trades as u16 || value == databento::dbn::Schema::Mbp10 as u16)) ||
            input.quote.is_some_and(|q| q.header.schema != databento::dbn::Schema::Mbp1 as u16 && q.header.schema != databento::dbn::Schema::Mbp10 as u16) {
            return Err("REPLAY.SOURCE_IDENTITY_OR_AVAILABILITY_INVALID".into());
        }
        if warmup == self.complete_history.contains(&header.instrument) {
            return Err("REPLAY.WARMUP_PHASE_MISMATCH".into());
        }
        let result = (|| {
            let mut publications = [None, None];
            for (index, observation) in [
                input.quote.map(Observation::Quote),
                input.trade.map(Observation::Trade),
            ]
            .into_iter()
            .enumerate()
            {
                if let Some(mut observation) = observation {
                    if warmup {
                        match &mut observation {
                            Observation::Quote(q) => q.header.flags |= 2,
                            Observation::Trade(t) => t.header.flags |= 2,
                            _ => unreachable!(),
                        }
                    }
                    let update = self
                        .book
                        .apply_ordered_replay(generation, observation, ticks)
                        .map_err(|e| format!("{e:?}"))?;
                    if !warmup {
                        publications[index] = Some(NativePublication::from_output(&Output {
                            capture_serial: 0,
                            observed: ticks,
                            lane: self.lane,
                            generation,
                            source: OutputSource::Observation(observation),
                            state: self.book.publication_state(header.instrument, update),
                            trade: None,
                            raw: None,
                        }));
                    }
                }
            }
            Ok::<_, String>(Admission {
                already_committed: false,
                publications,
            })
        })();
        match result {
            Ok(admission) => {
                self.pending = Some(Pending {
                    sequence,
                    input,
                    warmup,
                    admission,
                });
                Ok(admission)
            }
            Err(error) => {
                self.failed = true;
                let _ = self.book.retire();
                Err(error)
            }
        }
    }

    /// Called only after the application registered/delivered all durable effects.
    pub fn acknowledge(&mut self, generation: u128, sequence: u64) -> Result<(), String> {
        self.require(generation)?;
        if let Some(pending) = self.pending {
            if pending.sequence != sequence {
                return Err("REPLAY.ACK_OUT_OF_ORDER".into());
            }
            self.sources
                .get_mut(&pending.input.source)
                .ok_or("REPLAY.SOURCE_NOT_REGISTERED")?
                .ordinal = pending.input.ordinal;
            self.committed = self.pending.take();
            return Ok(());
        }
        if self.committed.is_some_and(|p| p.sequence == sequence) {
            Ok(())
        } else {
            Err("REPLAY.ACK_NOT_ADMITTED".into())
        }
    }

    /// Resolves the exact epoch's reader. Retirement invalidates retained handles.
    pub fn reader(&self, contract: &str) -> Result<Option<Arc<Contract<Values>>>, String> {
        self.book.reader(contract).map_err(|e| format!("{e:?}"))
    }
    /// Stops new inputs while retaining the already-admitted frame for drain/ack.
    pub fn stop_admission(&mut self, generation: u128) -> Result<(), String> {
        self.require(generation)?;
        self.admission_stopped = true;
        Ok(())
    }
    /// Fences further inputs and retires every price reader; never guesses pending work complete.
    pub fn retire(&mut self) -> Result<(), String> {
        self.retired = true;
        self.book.retire().map_err(|e| format!("{e:?}"))
    }

    /// Teardown accepts a failed epoch but never a foreign generation.
    pub fn retire_generation(&mut self, generation: u128) -> Result<(), String> {
        if generation != self.generation {
            return Err("REPLAY.GENERATION_FENCED".into());
        }
        self.retire()
    }
}

fn matching_header(quote: Option<Header>, trade: Option<Header>) -> bool {
    let valid = |h: Header| h.flags & !5 == 0;
    if quote.is_some_and(|h| !valid(h)) || trade.is_some_and(|h| !valid(h)) {
        return false;
    }
    match (quote, trade) {
        (Some(q), Some(t)) => {
            q.instrument == t.instrument
                && q.publisher == t.publisher
                && q.event_ns == t.event_ns
                && q.received_ns == t.received_ns
                && q.sequence == t.sequence
                && q.schema == t.schema
                && q.flags & 1 == t.flags & 1
        }
        _ => true,
    }
}

#[cfg(test)]
mod tests;
