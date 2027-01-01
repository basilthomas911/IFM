//! Offline trades/MBP-1/MBP-10 normalization. Preserves source precision and does not open a
//! provider session. One MBP record owns its BBO and optional trade contribution;
//! a second trades archive must not be merged for the same instrument/interval.
use crate::dataset::records::{Header, Quote, Trade};
use crate::{
    historical::{Failure, Summary},
    runtime::Deadline,
};
use databento::dbn::{BidAskPair, FlagSet, Mbp1Msg, Mbp10Msg, RecordHeader, Schema, TradeMsg, UNDEF_PRICE};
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
    deadline.run(token, read_mbp_inner(reader, dataset, Some(Schema::Mbp10), token, None, process))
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
    read_mbp_inner(reader, dataset, Some(Schema::Mbp10), token, Some(io_budget), process).await
}

/// Reads a trades, MBP-1 or MBP-10 archive using source-exact normalized frames.
/// Existing MBP-10-only entry points retain their strict schema contract.
pub async fn read_mbp<R, P, F>(reader: R, dataset: &str, token: &CancellationToken,
    deadline: Deadline, process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    deadline.run(token, read_mbp_inner(reader, dataset, None, token, None, process))
        .await.map_err(Failure::Interrupted)?
}

/// Reads one explicitly selected trades/MBP schema, rejecting a different archive even when empty.
pub async fn read_mbp_schema<R, P, F>(reader: R, dataset: &str, schema: Schema,
    token: &CancellationToken, deadline: Deadline, process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    if !matches!(schema, Schema::Trades | Schema::Mbp1 | Schema::Mbp10) {
        return Err(Failure::Input("Unsupported offline MBP schema"));
    }
    deadline.run(token, read_mbp_inner(reader, dataset, Some(schema), token, None, process))
        .await.map_err(Failure::Interrupted)?
}

/// Reads supported MBP archives with a per-I/O budget, excluding consumer backpressure.
pub async fn read_mbp_io_budget<R, P, F>(reader: R, dataset: &str,
    token: &CancellationToken, io_budget: std::time::Duration, process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    if io_budget.is_zero() || io_budget > std::time::Duration::from_secs(1800) {
        return Err(Failure::Input("Invalid offline I/O budget"));
    }
    read_mbp_inner(reader, dataset, None, token, Some(io_budget), process).await
}

/// Reads one explicit DBN schema with the file I/O budget (1 MBP-1, 2 MBP-10, 4 trades).
pub async fn read_mbp_schema_io_budget<R, P, F>(reader: R, dataset: &str, expected_schema: u16,
    token: &CancellationToken, io_budget: std::time::Duration, process: P) -> Result<Summary, Failure>
where R: AsyncRead + Unpin, P: FnMut(Frame) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    let schema = match expected_schema { 1 => Schema::Mbp1, 2 => Schema::Mbp10, 4 => Schema::Trades,
        _ => return Err(Failure::Input("Unsupported offline MBP schema")) };
    if io_budget.is_zero() || io_budget > std::time::Duration::from_secs(1800) {
        return Err(Failure::Input("Invalid offline I/O budget"));
    }
    read_mbp_inner(reader, dataset, Some(schema), token, Some(io_budget), process).await
}

async fn replay_io<T, F>(token: &CancellationToken, budget: Option<std::time::Duration>, operation: F)
    -> Result<T, Failure>
where F: std::future::Future<Output = Result<T, Failure>>,
{
    if let Some(budget) = budget {
        Deadline::operation(budget).run(token, operation).await.map_err(Failure::Interrupted)?
    } else { operation.await }
}

async fn read_mbp_inner<R, P, F>(reader: R, dataset: &str, expected_schema: Option<Schema>, token: &CancellationToken,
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
    let schema = decoder.metadata().schema;
    if !matches!(schema, Some(Schema::Trades | Schema::Mbp1 | Schema::Mbp10))
        || expected_schema.is_some_and(|expected| schema != Some(expected))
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
        let normalized = match schema {
            Some(Schema::Trades) => record.get::<TradeMsg>().map(|message| trade(message, records)),
            Some(Schema::Mbp1) => record.get::<Mbp1Msg>().map(|message| mbp1(message, records)),
            Some(Schema::Mbp10) => record.get::<Mbp10Msg>().map(|message| mbp10(message, records)),
            _ => unreachable!("schema was validated before record decoding"),
        };
        if let Some(frame) = normalized {
            let mut frame = frame.map_err(Failure::Input)?;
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
            return Err(Failure::Input("Unexpected record in replay MBP source"));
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
    normalize(MbpInput { hd: &source.hd, ts_recv: source.ts_recv, flags: source.flags,
        sequence: source.sequence, level: &source.levels[0], price: source.price, size: source.size,
        action: source.action as u8, side: source.side as u8, depth: source.depth,
        ts_in_delta: source.ts_in_delta, schema: Schema::Mbp10 }, ordinal)
}

/// Normalizes an original MBP-1 record without manufacturing trades from book updates.
pub fn mbp1(source: &Mbp1Msg, ordinal: u64) -> Result<Frame, &'static str> {
    normalize(MbpInput { hd: &source.hd, ts_recv: source.ts_recv, flags: source.flags,
        sequence: source.sequence, level: &source.levels[0], price: source.price, size: source.size,
        action: source.action as u8, side: source.side as u8, depth: source.depth,
        ts_in_delta: source.ts_in_delta, schema: Schema::Mbp1 }, ordinal)
}

/// Preserves a trades-only record; the Trades schema marks its quote fields as absent.
pub fn trade(source: &TradeMsg, ordinal: u64) -> Result<Frame, &'static str> {
    if source.action as u8 != b'T' { return Err("Non-trade action in trades archive"); }
    let level = BidAskPair { bid_px: UNDEF_PRICE, ask_px: UNDEF_PRICE, ..Default::default() };
    normalize(MbpInput { hd: &source.hd, ts_recv: source.ts_recv, flags: source.flags,
        sequence: source.sequence, level: &level, price: source.price, size: source.size,
        action: source.action as u8, side: source.side as u8, depth: source.depth,
        ts_in_delta: source.ts_in_delta, schema: Schema::Trades }, ordinal)
}

struct MbpInput<'a> {
    hd: &'a RecordHeader, ts_recv: u64, flags: FlagSet, sequence: u32,
    level: &'a BidAskPair, price: i64, size: u32, action: u8, side: u8,
    depth: u8, ts_in_delta: i32, schema: Schema,
}

fn normalize(source: MbpInput<'_>, ordinal: u64) -> Result<Frame, &'static str> {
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
        schema: source.schema as u16,
    };
    let level = source.level;
    let price = |value: i64, header: &mut Header| {
        if value == UNDEF_PRICE {
            header.flags |= 4;
            0
        } else {
            value
        }
    };
    let reset = source.action == b'R';
    // A clear-book action withdraws the quote even if a feed retains old level bytes.
    let bid = price(if reset { UNDEF_PRICE } else { level.bid_px }, &mut header);
    let ask = price(if reset { UNDEF_PRICE } else { level.ask_px }, &mut header);
    let quote = Quote {
        header,
        bid,
        ask,
        bid_size: if reset { 0 } else { level.bid_sz },
        ask_size: if reset { 0 } else { level.ask_sz },
        bid_count: if reset { 0 } else { level.bid_ct },
        ask_count: if reset { 0 } else { level.ask_ct },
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

    fn record1() -> Mbp1Msg {
        let original = record();
        let mut value = Mbp1Msg {
            price: original.price, size: original.size, action: original.action, side: original.side,
            flags: original.flags, depth: original.depth, ts_recv: original.ts_recv,
            ts_in_delta: original.ts_in_delta, sequence: original.sequence,
            levels: [original.levels[0].clone()], ..Default::default()
        };
        value.hd.instrument_id = original.hd.instrument_id;
        value.hd.publisher_id = original.hd.publisher_id;
        value.hd.ts_event = original.hd.ts_event;
        value
    }

    #[test]
    fn mbp1_preserves_exact_first_level_and_trade_fields_without_conflating_schema() {
        let mut one = record1();
        let actual = mbp1(&one, 7).unwrap();
        let mut expected = mbp10(&record(), 7).unwrap();
        expected.quote.header.schema = Schema::Mbp1 as u16;
        expected.trade.as_mut().unwrap().header.schema = Schema::Mbp1 as u16;
        assert_eq!(actual, expected);
        one.action = b'R' as _;
        let cleared = mbp1(&one, 8).unwrap();
        assert_eq!((cleared.quote.bid, cleared.quote.ask, cleared.quote.bid_size, cleared.quote.ask_size), (0,0,0,0));
        assert_eq!((cleared.quote.bid_count,cleared.quote.ask_count,cleared.quote.header.flags & 4), (0,0,4));
        assert!(cleared.trade.is_none());
        one.levels[0].bid_px = 1;
        assert_ne!(actual.quote.bid, one.levels[0].bid_px);
        one.action = b'R' as _; one.levels[0].bid_px = UNDEF_PRICE;
        let reset = mbp1(&one, 8).unwrap();
        assert!(reset.trade.is_none()); assert_eq!(reset.quote.header.flags & 4, 4);
        one.action = b'T' as _;
        assert_eq!(mbp1(&one, 9).unwrap().trade.unwrap().header.flags & 4, 0);
        assert!(mbp1(&one, 0).is_err()); one.ts_recv = u64::MAX;
        assert!(mbp1(&one, 1).is_err());
    }

    async fn encoded<R: databento::dbn::encode::DbnEncodable>(schema: Schema, rows: &[R]) -> Vec<u8> {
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
    async fn compressed_mbp1_keeps_identical_trades_and_clamps_only_availability() {
        let first = record1(); let duplicate = record1(); let mut late = record1();
        late.hd.ts_event = 900; late.ts_recv = 901; late.action = b'C' as _;
        let bytes = encoded(Schema::Mbp1, &[first, duplicate, late]).await;
        let compressed = zstd::stream::encode_all(bytes.as_slice(), 1).unwrap();
        let mut frames = Vec::new();
        let result = read_mbp(std::io::Cursor::new(compressed), "GLBX.MDP3", &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_secs(2)), |frame| {
                frames.push(frame); async { Ok(()) }
            }).await.unwrap();
        assert_eq!(result.records, 3); assert_eq!(frames.len(), 3);
        assert!(frames[0].trade.is_some() && frames[1].trade.is_some() && frames[2].trade.is_none());
        assert_eq!((frames[1].ordinal, frames[2].ordinal), (2, 3));
        assert_eq!((frames[2].available_ns, frames[2].quote.header.event_ns, frames[2].quote.header.received_ns), (1002,900,901));
        assert!(frames.iter().all(|frame| frame.quote.header.schema == Schema::Mbp1 as u16));
    }

    #[tokio::test]
    async fn explicit_schema_rejects_wrong_empty_archive_and_mixed_record_types() {
        let empty = encoded::<Mbp1Msg>(Schema::Mbp1, &[]).await;
        let result = read_mbp10(std::io::Cursor::new(empty), "GLBX.MDP3", &CancellationToken::new(),
            Deadline::operation(std::time::Duration::from_secs(2)), |_| async { panic!("No wrong schema admission") }).await;
        assert!(matches!(result, Err(Failure::Input(_))));
        let wrong_record = encoded(Schema::Mbp1, &[record()]).await;
        let result = read_mbp_schema(std::io::Cursor::new(wrong_record), "GLBX.MDP3", Schema::Mbp1,
            &CancellationToken::new(), Deadline::operation(std::time::Duration::from_secs(2)),
            |_| async { panic!("No mixed record admission") }).await;
        assert!(matches!(result, Err(Failure::Input(_))));
    }

    #[tokio::test]
    async fn trades_archive_retains_original_timestamps_without_quote_presence() {
        let original = record();
        let mut row = TradeMsg {
            price: original.price, size: original.size, action: original.action, side: original.side,
            flags: original.flags, depth: original.depth, ts_recv: original.ts_recv,
            ts_in_delta: original.ts_in_delta, sequence: original.sequence, ..Default::default()
        };
        row.hd.instrument_id = original.hd.instrument_id; row.hd.publisher_id = original.hd.publisher_id;
        row.hd.ts_event = original.hd.ts_event;
        let bytes = encoded(Schema::Trades, &[row.clone(), row]).await;
        let mut frames = Vec::new();
        read_mbp_schema(std::io::Cursor::new(bytes), "GLBX.MDP3", Schema::Trades,
            &CancellationToken::new(), Deadline::operation(std::time::Duration::from_secs(2)), |frame| {
                frames.push(frame); async { Ok(()) }
            }).await.unwrap();
        assert_eq!(frames.len(), 2);
        for frame in frames {
            assert_eq!(frame.trade.unwrap().price, original.price);
            let wire = crate::ffi::replay::Frame::from_archive(frame, 5);
            assert_eq!((wire.schema, wire.presence, wire.event_ns, wire.receive_ns), (Schema::Trades as u16,2,1000,1002));
            assert_eq!((wire.bid,wire.ask,wire.bid_size,wire.ask_size),(0,0,0,0));
        }
    }

    #[tokio::test]
    async fn explicit_mbp1_stream_rejects_wrong_dataset_and_unsupported_schema() {
        let bytes = encoded(Schema::Mbp1, &[record1()]).await;
        let result = read_mbp_schema(std::io::Cursor::new(bytes), "XCBF.PITCH", Schema::Mbp1,
            &CancellationToken::new(), Deadline::operation(std::time::Duration::from_secs(2)),
            |_| async { panic!("No foreign dataset admission") }).await;
        assert!(matches!(result, Err(Failure::Input(_))));
        let result = read_mbp_schema(std::io::Cursor::new(Vec::<u8>::new()), "GLBX.MDP3", Schema::Mbo,
            &CancellationToken::new(), Deadline::operation(std::time::Duration::from_secs(2)),
            |_| async { panic!("No unsupported schema admission") }).await;
        assert!(matches!(result, Err(Failure::Input(_))));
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
