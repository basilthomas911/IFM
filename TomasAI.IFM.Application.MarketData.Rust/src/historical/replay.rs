//! Offline MBP-10 normalization. Preserves source precision and does not open a
//! provider session. One MBP-10 record owns its BBO and optional trade contribution;
//! a second trades archive must not be merged for the same instrument/interval.
use crate::dataset::records::{Header, Quote, Trade};
use crate::{
    historical::{Failure, Summary},
    runtime::Deadline,
};
use databento::dbn::{Mbp10Msg, Schema, UNDEF_PRICE};
use databento::dbn::{VersionUpgradePolicy, decode::DbnMetadata};
use tokio::io::{AsyncRead, AsyncReadExt};
use tokio_util::sync::CancellationToken;

/// Maximum decompressed metadata bytes accepted before SDK allocation.
pub const MAX_METADATA_BYTES: usize = 16 * 1024 * 1024;

/// Bounded, backpressured DBN/DBN-Zstd input from managed storage. Rejects a
/// mismatched dataset/schema before any record reaches the consumer. Ordinary
/// mapping/system messages retain their source ordinal but do not become prices.
pub async fn read_mbp10<R, P, F>(
    reader: R,
    dataset: &str,
    token: &CancellationToken,
    deadline: Deadline,
    process: P,
) -> Result<Summary, Failure>
where
    R: AsyncRead + Unpin,
    P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    deadline.run(token, read_mbp10_inner(reader, dataset, token, None, process))
        .await.map_err(Failure::Interrupted)?
}

/// File-backed process decoding bounds each actual I/O operation. Time spent
/// waiting for the parent to finish an admitted business frame is not I/O time.
/// The caller still owns overall run cancellation and must join this decoder.
pub async fn read_mbp10_io_budget<R, P, F>(reader: R, dataset: &str,
    token: &CancellationToken, io_budget: std::time::Duration, process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    if io_budget.is_zero() || io_budget > std::time::Duration::from_secs(1800) {
        return Err(Failure::Input("Invalid offline I/O budget"));
    }
    read_mbp10_inner(reader, dataset, token, Some(io_budget), process).await
}

async fn replay_io<T, F>(token: &CancellationToken, budget: Option<std::time::Duration>, operation: F)
    -> Result<T, Failure>
where F: std::future::Future<Output = Result<T, Failure>>,
{
    if let Some(budget) = budget {
        Deadline::operation(budget).run(token, operation).await.map_err(Failure::Interrupted)?
    } else { operation.await }
}

async fn read_mbp10_inner<R, P, F>(reader: R, dataset: &str, token: &CancellationToken,
    io_budget: Option<std::time::Duration>, mut process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    let mut input = replay_io(token, io_budget, async {
        databento::dbn::decode::AsyncDynReader::new_inferred(reader).await
            .map_err(|error| Failure::Provider(error.to_string()))
    }).await?;
    let mut prefix = [0u8; 8];
    replay_io(token, io_budget, async { input.read_exact(&mut prefix).await
        .map_err(|error| Failure::Provider(error.to_string())) }).await?;
    let length = u32::from_le_bytes(prefix[4..8].try_into().expect("fixed metadata prefix"))
        as usize;
    if &prefix[..3] != b"DBN"
        || !(1..=3).contains(&prefix[3])
        || !(96..=MAX_METADATA_BYTES).contains(&length)
    {
        return Err(Failure::Input(
            "Replay DBN metadata format/length is unsupported",
        ));
    }
    let source = std::io::Cursor::new(prefix).chain(input);
    let mut decoder = replay_io(token, io_budget, async {
        databento::dbn::decode::dbn::AsyncDecoder::with_upgrade_policy(source, VersionUpgradePolicy::AsIs).await
            .map_err(|error| Failure::Provider(error.to_string()))
    }).await?;
    if decoder.metadata().schema != Some(Schema::Mbp10)
        || decoder.metadata().dataset != dataset
    {
        return Err(Failure::Input(
            "Replay dataset/schema differs from the frozen manifest",
        ));
    }
    let mut records = 0u64;
    let mut previous_available = 0;
    while let Some(record) = replay_io(token, io_budget, async { decoder.decode_record_ref().await
        .map_err(|error| Failure::Provider(error.to_string())) }).await?
    {
        records = records
            .checked_add(1)
            .ok_or(Failure::Input("Replay ordinal overflow"))?;
        if let Some(message) = record.get::<Mbp10Msg>() {
            let mut frame = mbp10(message, records).map_err(Failure::Input)?;
            // Causal delivery follows file order even when exchange/receive
            // stamps are corrected backwards. Original stamps stay intact.
            frame.available_ns = frame.available_ns.max(previous_available);
            previous_available = frame.available_ns;
            tokio::select! {
                biased;
                () = token.cancelled() => return Err(Failure::Interrupted(crate::runtime::Interrupted::Cancelled)),
                result = process(frame) => result.map_err(Failure::Processing)?,
            }
        } else if record.get::<databento::dbn::SymbolMappingMsg>().is_none()
            && record.get::<databento::dbn::SystemMsg>().is_none()
        {
            return Err(Failure::Input("Unexpected record in replay MBP-10 source"));
        }
        // Bound synchronous work without scheduling a Tokio handoff for
        // every book update. Awaited consumer backpressure still yields
        // immediately, and physical cancellation is polled every batch.
        if records % 1024 == 0 {
            tokio::task::yield_now().await;
        }
    }
    let (metadata, _) = decoder.into_parts();
    Ok(Summary { metadata, records })
}

/// One owned source contribution, independent of the decoder's borrowed buffer.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Frame {
    /// Original DBN ordinal, not the provider sequence (which can repeat).
    pub ordinal: u64,
    /// Earliest admitted instant: max(exchange event, provider receive), in ns.
    pub available_ns: i64,
    /// Source-exact top of book. Invalid prices withdraw executable eligibility.
    pub quote: Quote,
    /// A trade is emitted only for the source T action, preserving its flags.
    pub trade: Option<Trade>,
    /// Original DBN flags, independent of normalized quote flags.
    pub dbn_flags: u8,
}

/// Reject invalid timestamp/ordinal identities rather than wrapping unsigned UTC.
/// Undefined BBO is delivered with the existing native undefined-price flag; it
/// must not be replaced by the last trade, midpoint or an older executable quote.
pub fn mbp10(source: &Mbp10Msg, ordinal: u64) -> Result<Frame, &'static str> {
    let event = i64::try_from(source.hd.ts_event).map_err(|_| "Invalid replay event UTC")?;
    let received = i64::try_from(source.ts_recv).map_err(|_| "Invalid replay receive UTC")?;
    if event <= 0 || received <= 0 || ordinal == 0 || source.hd.instrument_id == 0 {
        return Err("Invalid replay record identity");
    }
    let mut header = Header {
        instrument: source.hd.instrument_id,
        publisher: source.hd.publisher_id,
        flags: u8::from(source.flags.is_snapshot()),
        event_ns: event,
        received_ns: received,
        sequence: source.sequence,
        schema: Schema::Mbp10 as u16,
    };
    let level = &source.levels[0];
    let price = |value: i64, header: &mut Header| {
        if value == UNDEF_PRICE {
            header.flags |= 4;
            0
        } else {
            value
        }
    };
    let bid = price(level.bid_px, &mut header);
    let ask = price(level.ask_px, &mut header);
    let quote = Quote {
        header,
        bid,
        ask,
        bid_size: level.bid_sz,
        ask_size: level.ask_sz,
        bid_count: level.bid_ct,
        ask_count: level.ask_ct,
    };
    // The trade and book have independent undefined-price flags. An undefined
    // ask cannot invalidate an otherwise valid original execution contribution.
    let trade = if source.action as u8 == b'T' {
        let mut trade_header = Header {
            flags: u8::from(source.flags.is_snapshot()),
            ..header
        };
        Some(Trade {
            price: price(source.price, &mut trade_header),
            header: trade_header,
            size: source.size,
            action: source.action as u8,
            side: source.side as u8,
            dbn_flags: source.flags.raw(),
            depth: source.depth,
            delta_ns: source.ts_in_delta,
        })
    } else {
        None
    };
    Ok(Frame {
        ordinal,
        available_ns: event.max(received),
        quote,
        trade,
        dbn_flags: source.flags.raw(),
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use databento::dbn::FlagSet;

    fn record() -> Mbp10Msg {
        let mut value = Mbp10Msg {
            sequence: 7,
            ts_recv: 1002,
            price: 7600250000000,
            size: 3,
            action: b'T' as _,
            side: b'B' as _,
            flags: FlagSet::new(128),
            ts_in_delta: -2,
            ..Default::default()
        };
        value.hd.instrument_id = 42;
        value.hd.publisher_id = 1;
        value.hd.ts_event = 1000;
        value.levels[0].bid_px = 7600000000000;
        value.levels[0].ask_px = 7600250000000;
        value.levels[0].bid_sz = 11;
        value.levels[0].ask_sz = 13;
        value.levels[0].bid_ct = 5;
        value.levels[0].ask_ct = 6;
        value
    }

    #[test]
    fn source_times_prices_and_trade_action_survive_decoder_buffer_reuse() {
        let mut source = record();
        let frame = mbp10(&source, 23).unwrap();
        source.levels[0].bid_px = 1;
        assert_eq!(source.levels[0].bid_px, 1);
        assert_eq!((frame.ordinal, frame.available_ns), (23, 1002));
        assert_eq!(
            (frame.quote.header.event_ns, frame.quote.header.received_ns),
            (1000, 1002)
        );
        assert_eq!(
            (
                frame.quote.bid,
                frame.quote.ask,
                frame.quote.bid_size,
                frame.quote.ask_size
            ),
            (7600000000000, 7600250000000, 11, 13)
        );
        let trade = frame.trade.unwrap();
        assert_eq!(
            (
                trade.price,
                trade.size,
                trade.action,
                trade.side,
                trade.delta_ns
            ),
            (7600250000000, 3, b'T', b'B', -2)
        );
        assert_eq!(trade.dbn_flags, 128);
        assert_eq!(trade.header.flags & 2, 0); // Not historical seed replay suppression.
    }

    #[test]
    fn book_changes_do_not_manufacture_trades_and_invalid_bbo_remains_visible() {
        let mut source = record();
        source.action = b'C' as _;
        source.levels[0].ask_px = UNDEF_PRICE;
        let frame = mbp10(&source, 1).unwrap();
        assert!(frame.trade.is_none());
        assert_eq!(frame.quote.ask, 0);
        assert_eq!(frame.quote.header.flags & 4, 4);
        source.action = b'T' as _;
        let frame = mbp10(&source, 2).unwrap();
        assert_eq!(frame.trade.unwrap().header.flags & 4, 0);
    }

    #[test]
    fn availability_waits_for_event_when_event_follows_receive() {
        let mut source = record();
        source.hd.ts_event = 1003;
        assert_eq!(mbp10(&source, 1).unwrap().available_ns, 1003);
        source.ts_recv = u64::MAX;
        assert!(mbp10(&source, 1).is_err());
        assert!(mbp10(&record(), 0).is_err());
    }

    async fn encoded(schema: Schema, rows: &[Mbp10Msg]) -> Vec<u8> {
        use databento::dbn::{
            MetadataBuilder, SType,
            encode::dbn::{AsyncMetadataEncoder, AsyncRecordEncoder},
        };
        let metadata = MetadataBuilder::new()
            .dataset("GLBX.MDP3")
            .schema(Some(schema))
            .stype_in(None)
            .stype_out(SType::InstrumentId)
            .start(1)
            .build();
        let mut bytes = Vec::new();
        AsyncMetadataEncoder::new(&mut bytes)
            .encode(&metadata)
            .await
            .unwrap();
        let mut encoder = AsyncRecordEncoder::new(&mut bytes);
        for row in rows {
            encoder.encode(row).await.unwrap();
        }
        bytes
    }

    #[tokio::test]
    async fn compressed_decoder_preserves_backwards_source_stamps_and_serializes_availability() {
        let first = record();
        let mut second = record();
        second.hd.ts_event = 900;
        second.ts_recv = 901;
        let bytes = encoded(Schema::Mbp10, &[first, second]).await;
        let compressed = zstd::stream::encode_all(bytes.as_slice(), 1).unwrap();
        let mut frames = Vec::new();
        let result = read_mbp10(
            std::io::Cursor::new(compressed),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_secs(2)),
            |frame| {
                frames.push(frame);
                async { Ok(()) }
            },
        )
        .await
        .unwrap();
        assert_eq!(result.records, 2);
        assert_eq!(frames.len(), 2);
        assert_eq!((frames[1].ordinal, frames[1].available_ns), (2, 1002));
        assert_eq!(
            (
                frames[1].quote.header.event_ns,
                frames[1].quote.header.received_ns
            ),
            (900, 901)
        );
    }

    #[tokio::test]
    async fn metadata_identity_and_allocation_budget_are_checked_before_admission() {
        let bytes = encoded(Schema::Mbp10, &[record()]).await;
        let mut admitted = 0;
        let result = read_mbp10(
            std::io::Cursor::new(bytes),
            "WRONG.DATASET",
            &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_secs(2)),
            |_| {
                admitted += 1;
                async { Ok(()) }
            },
        )
        .await;
        assert!(matches!(result, Err(Failure::Input(_))));
        assert_eq!(admitted, 0);
        let mut prefix = b"DBN\x03".to_vec();
        prefix.extend_from_slice(&((MAX_METADATA_BYTES + 1) as u32).to_le_bytes());
        let result = read_mbp10(
            std::io::Cursor::new(prefix),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_secs(2)),
            |_| async { panic!("No oversized metadata admission") },
        )
        .await;
        assert!(matches!(result, Err(Failure::Input(_))));
    }

    #[tokio::test]
    async fn blocked_downstream_is_cancelled_by_the_original_physical_deadline() {
        let bytes = encoded(Schema::Mbp10, &[record(), record()]).await;
        let mut admitted = 0;
        let result = read_mbp10(
            std::io::Cursor::new(bytes),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_millis(30)),
            |_| {
                admitted += 1;
                std::future::pending::<Result<(), String>>()
            },
        )
        .await;
        assert!(matches!(result, Err(Failure::Interrupted(_))));
        assert_eq!(admitted, 1);
    }

    #[tokio::test]
    async fn file_io_budget_does_not_count_parent_business_backpressure() {
        let bytes = encoded(Schema::Mbp10, &[record(), record()]).await;
        let mut admitted = 0;
        let result = read_mbp10_io_budget(std::io::Cursor::new(bytes), "GLBX.MDP3",
            &CancellationToken::new(), std::time::Duration::from_millis(20), |_| {
                admitted += 1;
                async { tokio::time::sleep(std::time::Duration::from_millis(80)).await; Ok(()) }
            }).await.unwrap();
        assert_eq!(admitted, 2);
        assert_eq!(result.records, 2);
    }

    #[tokio::test]
    async fn file_io_budget_still_rejects_a_stalled_read() {
        let (reader, _held_writer) = tokio::io::duplex(1024);
        let result = read_mbp10_io_budget(reader, "GLBX.MDP3", &CancellationToken::new(),
            std::time::Duration::from_millis(20), |_| async { Ok(()) }).await;
        assert!(matches!(result, Err(Failure::Interrupted(crate::runtime::Interrupted::DeadlineExpired))));
    }

    #[tokio::test]
    async fn file_parent_backpressure_remains_cancelable_and_joined() {
        let bytes = encoded(Schema::Mbp10, &[record()]).await;
        let token = CancellationToken::new();
        let cancel = token.clone();
        let task = tokio::spawn(async move { read_mbp10_io_budget(std::io::Cursor::new(bytes),
            "GLBX.MDP3", &token, std::time::Duration::from_millis(20), |_| {
                cancel.cancel(); std::future::pending::<Result<(), String>>()
            }).await });
        assert!(matches!(task.await.unwrap(), Err(Failure::Interrupted(crate::runtime::Interrupted::Cancelled))));
    }
}
