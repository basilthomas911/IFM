//! Offline source decoder using the existing bounded byte/completion transport.
//! No file path, credentials or provider configuration enters this operation.
use super::*;
use crate::ffi::replay::Frame;

impl Frame {
    /// Copies a decoded source before the SDK may reuse its record buffer.
    /// Application sequence/generation remain zero until the coordinator admits it.
    pub fn from_archive(value: crate::historical::replay::Frame, source: u32) -> Self {
        let q = value.quote;
        let mut result = Self {
            size: 136,
            source,
            ordinal: value.ordinal,
            available_ns: value.available_ns,
            event_ns: q.header.event_ns,
            receive_ns: q.header.received_ns,
            instrument: q.header.instrument,
            provider_sequence: q.header.sequence,
            publisher: q.header.publisher,
            schema: q.header.schema,
            flags: q.header.flags,
            presence: u8::from(q.header.schema != databento::dbn::Schema::Trades as u16),
            bid: q.bid,
            ask: q.ask,
            bid_size: q.bid_size,
            ask_size: q.ask_size,
            bid_count: q.bid_count,
            ask_count: q.ask_count,
            ..Default::default()
        };
        if let Some(t) = value.trade {
            result.presence |= 2;
            result.trade_flags = t.header.flags;
            result.price = t.price;
            result.trade_size = t.size;
            result.action = t.action;
            result.side = t.side;
            result.dbn_flags = t.dbn_flags;
            result.depth = t.depth;
            result.delta_ns = t.delta_ns;
        }
        result
    }
}

/// Opens a bounded MBP byte decoder. Query contains dataset, positive source and
/// optional expected_schema (4 trades, 1 MBP-1, 2 MBP-10; absent retains legacy 2).
/// Shares four reader slots and file_push input transport with history readers.
/// # Safety
/// input is readable for length bytes (1..1024), copied during this call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_file_open_v1(
    handle: u64,
    operation: u64,
    input: *const u8,
    length: u32,
    capacity: u32,
    budget_ms: u64,
) -> i32 {
    let deadline = Deadline::operation(Duration::from_millis(budget_ms));
    boundary(|| {
        if input.is_null()
            || !(1..=1024).contains(&length)
            || !(1..=4096).contains(&capacity)
            || budget_ms == 0
            || budget_ms > 1_800_000
        {
            return Err(Status::InvalidInput);
        }
        // SAFETY: Caller supplies bounded readable query storage, copied here.
        let query: serde_json::Value =
            serde_json::from_slice(unsafe { std::slice::from_raw_parts(input, length as usize) })
                .map_err(|_| Status::InvalidInput)?;
        let dataset = query["dataset"]
            .as_str()
            .filter(|v| matches!(*v, "GLBX.MDP3" | "XCBF.PITCH"))
            .ok_or(Status::InvalidInput)?
            .to_owned();
        let source = query["source"]
            .as_u64()
            .and_then(|v| u32::try_from(v).ok())
            .filter(|v| *v > 0)
            .ok_or(Status::InvalidInput)?;
        let schema = match query.get("expected_schema") {
            None => databento::dbn::Schema::Mbp10,
            Some(value) => match value.as_u64() {
                Some(4) => databento::dbn::Schema::Trades,
                Some(1) => databento::dbn::Schema::Mbp1,
                Some(2) => databento::dbn::Schema::Mbp10,
                _ => return Err(Status::InvalidInput),
            },
        };
        let instance = instance(handle)?;
        let mut readers = instance
            .history_readers
            .lock()
            .map_err(|_| Status::InternalFailure)?;
        if readers.len() >= 4 || readers.contains_key(&operation) {
            return Err(Status::Capacity);
        }
        let mut reservation = instance.reserve_control(operation)?;
        let (sender, receiver) = mpsc::channel(capacity as usize);
        let (input_sender, input_receiver) = mpsc::channel(4);
        let queue = Arc::new(Queue {
            receiver: None,
            replay: Some(Mutex::new(receiver)),
            bytes: None,
            owner: instance.owner.clone(),
            input: Mutex::new(Some(input_sender)),
            is_file: true,
        });
        readers.insert(operation, queue.clone());
        drop(readers);
        let signal = Signal(queue.clone());
        let work = async move {
            let owner = queue.owner.clone();
            let stream = futures_util::stream::unfold(
                (input_receiver, owner),
                |(mut input, owner)| async move {
                    input.recv().await.map(|bytes| {
                        let result = owner
                            .signal(1 << 6)
                            .map(|()| bytes)
                            .map_err(|_| std::io::Error::other("Replay byte owner interrupted"));
                        (result, (input, owner))
                    })
                },
            );
            let reader = tokio_util::io::StreamReader::new(Box::pin(stream));
            let result = crate::historical::replay::read_mbp_schema(
                reader,
                &dataset,
                schema,
                &CancellationToken::new(),
                deadline,
                move |frame| {
                    let frame = Frame::from_archive(frame, source);
                    let sender = sender.clone();
                    let queue = queue.clone();
                    async move {
                        sender
                            .send(frame)
                            .await
                            .map_err(|_| "Replay output closed".to_owned())?;
                        queue
                            .owner
                            .signal(1 << 5)
                            .map_err(|_| "Replay delivery owner interrupted".to_owned())?;
                        Ok(())
                    }
                },
            )
            .await;
            reservation.result = super::super::live::NativeControlResult::finished(
                result
                    .map(|_| ())
                    .map_err(|e| format!("Offline replay decoder failed: {e:?}")),
            );
            drop(reservation);
            drop(signal);
            if deadline.remaining().is_zero() {
                Err(Outcome::DeadlineExpired)
            } else {
                Ok(0.0)
            }
        };
        if let Err(error) = instance.submit(operation, deadline, work) {
            instance
                .history_readers
                .lock()
                .map_err(|_| Status::InternalFailure)?
                .remove(&operation);
            instance
                .control
                .lock()
                .map_err(|_| Status::InternalFailure)?
                .remove(&operation);
            return Err(error);
        }
        Ok(())
    })
}

/// Copies decoded exact frames. Ended means the producer dropped its sender and
/// its queue is empty; the caller must also observe successful control completion.
/// # Safety
/// output holds capacity aligned writable Frames. count/ended are independent
/// aligned writable scalars; storage must not overlap or be accessed concurrently.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ifm_market_data_replay_file_records_v1(
    handle: u64,
    operation: u64,
    output: *mut Frame,
    capacity: u32,
    count: *mut u32,
    ended: *mut u32,
) -> i32 {
    boundary(|| {
        if !valid(output) || !valid(count) || !valid(ended) || !(1..=4096).contains(&capacity) {
            return Err(Status::InvalidInput);
        }
        let instance = instance(handle)?;
        let queue = instance
            .history_readers
            .lock()
            .map_err(|_| Status::InternalFailure)?
            .get(&operation)
            .cloned()
            .ok_or(Status::InvalidInput)?;
        let mut receiver = queue
            .replay
            .as_ref()
            .ok_or(Status::InvalidInput)?
            .lock()
            .map_err(|_| Status::InternalFailure)?;
        let mut copied = 0;
        while copied < capacity {
            match receiver.try_recv() {
                Ok(row) => {
                    // SAFETY: Caller supplies aligned exclusive capacity; copied is bounded.
                    unsafe {
                        output.add(copied as usize).write(row);
                    }
                    copied += 1;
                }
                Err(mpsc::error::TryRecvError::Empty | mpsc::error::TryRecvError::Disconnected) => {
                    break;
                }
            }
        }
        let done = receiver.is_closed() && receiver.is_empty();
        // SAFETY: Validated scalar pointers address disjoint exclusive storage.
        unsafe {
            count.write(copied);
            ended.write(u32::from(done));
        }
        Ok(())
    })
}
