//! Offline definition and warmup-bar conversion. The pinned DBN SDK retains original integer
//! prices and nanosecond stamps; the ordinary native catalog parses its JSON.
use super::{Failure, Summary};
use crate::runtime::Deadline;
use databento::dbn::{
    Record, Schema, VersionUpgradePolicy, decode::DbnMetadata, encode::EncodeRecordRef,
};
use tokio::io::{AsyncRead, AsyncReadExt};
use tokio_util::sync::CancellationToken;

/// One source reference record, before as-of selection or seed/catalog publication.
#[derive(Debug, Clone)]
pub struct Definition {
    /// Original physical record ordinal, including skipped system messages.
    pub ordinal: u64,
    /// Pinned SDK JSON with raw integer prices and timestamps.
    pub json: String,
}

/// Converts only a manifest-matching definition archive. Metadata allocation,
/// individual JSON lines and callback backpressure are bounded. No provider
/// configuration, filesystem path or network client is accepted.
pub async fn read<R, P, F>(
    reader: R,
    dataset: &str,
    token: &CancellationToken,
    deadline: Deadline,
    process: P,
) -> Result<Summary, Failure>
where
    R: AsyncRead + Unpin,
    P: FnMut(Definition) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    read_json(
        reader,
        dataset,
        Schema::Definition,
        token,
        deadline,
        process,
    )
    .await
}

/// Converts original one-second, one-minute or daily OHLCV to SDK raw JSON for offline seed
/// preparation. These rows are history, never executable quotes or trade ticks.
pub async fn read_bars<R, P, F>(
    reader: R,
    dataset: &str,
    schema: Schema,
    token: &CancellationToken,
    deadline: Deadline,
    process: P,
) -> Result<Summary, Failure>
where
    R: AsyncRead + Unpin,
    P: FnMut(Definition) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    if !matches!(schema, Schema::Ohlcv1S | Schema::Ohlcv1M | Schema::Ohlcv1D) {
        return Err(Failure::Input(
            "Only original second/minute/daily warmup bars are supported",
        ));
    }
    read_json(reader, dataset, schema, token, deadline, process).await
}

async fn read_json<R, P, F>(
    reader: R,
    dataset: &str,
    schema: Schema,
    token: &CancellationToken,
    deadline: Deadline,
    mut process: P,
) -> Result<Summary, Failure>
where
    R: AsyncRead + Unpin,
    P: FnMut(Definition) -> F,
    F: std::future::Future<Output = Result<(), String>>,
{
    deadline
        .run(token, async {
            let mut input = databento::dbn::decode::AsyncDynReader::new_inferred(reader)
                .await
                .map_err(|e| Failure::Provider(e.to_string()))?;
            let mut prefix = [0u8; 8];
            input
                .read_exact(&mut prefix)
                .await
                .map_err(|e| Failure::Provider(e.to_string()))?;
            let length =
                u32::from_le_bytes(prefix[4..8].try_into().expect("fixed prefix")) as usize;
            if &prefix[..3] != b"DBN"
                || !(1..=3).contains(&prefix[3])
                || !(96..=super::replay::MAX_METADATA_BYTES).contains(&length)
            {
                return Err(Failure::Input(
                    "Offline definition metadata exceeds supported format/capacity",
                ));
            }
            let mut decoder = databento::dbn::decode::dbn::AsyncDecoder::with_upgrade_policy(
                std::io::Cursor::new(prefix).chain(input),
                VersionUpgradePolicy::AsIs,
            )
            .await
            .map_err(|e| Failure::Provider(e.to_string()))?;
            if decoder.metadata().schema != Some(schema) || decoder.metadata().dataset != dataset {
                return Err(Failure::Input(
                    "Offline reference dataset/schema differs from frozen manifest",
                ));
            }
            let expected_rtype = match schema {
                Schema::Definition => databento::dbn::rtype::INSTRUMENT_DEF,
                Schema::Ohlcv1S => databento::dbn::rtype::OHLCV_1S,
                Schema::Ohlcv1M => databento::dbn::rtype::OHLCV_1M,
                Schema::Ohlcv1D => databento::dbn::rtype::OHLCV_1D,
                _ => return Err(Failure::Input("Unsupported offline reference schema")),
            };
            let mut records = 0u64;
            while let Some(record) = decoder
                .decode_record_ref()
                .await
                .map_err(|e| Failure::Provider(e.to_string()))?
            {
                records = records
                    .checked_add(1)
                    .ok_or(Failure::Input("Definition ordinal overflow"))?;
                match record.header().rtype {
                    kind if kind == expected_rtype => {
                        let mut bytes = Vec::with_capacity(4096);
                        databento::dbn::encode::json::Encoder::new(&mut bytes, false, false, false)
                            .encode_record_ref(record)
                            .map_err(|e| Failure::Provider(e.to_string()))?;
                        if bytes.len() > 65_536 {
                            return Err(Failure::Input("Definition JSON exceeds catalog capacity"));
                        }
                        let json = String::from_utf8(bytes)
                            .map_err(|_| Failure::Input("Definition JSON is not UTF-8"))?;
                        process(Definition {
                            ordinal: records,
                            json,
                        })
                        .await
                        .map_err(Failure::Processing)?;
                    }
                    _ if record.get::<databento::dbn::SystemMsg>().is_some()
                        || record.get::<databento::dbn::SymbolMappingMsg>().is_some() => {}
                    _ => {
                        return Err(Failure::Input(
                            "Unexpected record in offline reference archive",
                        ));
                    }
                }
                if records % 1024 == 0 {
                    tokio::task::yield_now().await;
                }
            }
            let (metadata, _) = decoder.into_parts();
            Ok(Summary { metadata, records })
        })
        .await
        .map_err(Failure::Interrupted)?
}

#[cfg(test)]
mod tests {
    use super::*;
    use databento::dbn::{
        InstrumentDefMsg, Mbp10Msg, MetadataBuilder, SType,
        encode::dbn::{AsyncMetadataEncoder, AsyncRecordEncoder},
    };
    use std::time::Duration;
    async fn source(schema: Schema, wrong_record: bool) -> Vec<u8> {
        let mut bytes = Vec::new();
        let metadata = MetadataBuilder::new()
            .dataset("GLBX.MDP3")
            .schema(Some(schema))
            .stype_in(None)
            .stype_out(SType::InstrumentId)
            .start(1)
            .build();
        AsyncMetadataEncoder::new(&mut bytes)
            .encode(&metadata)
            .await
            .unwrap();
        let mut encoder = AsyncRecordEncoder::new(&mut bytes);
        if wrong_record {
            encoder.encode(&Mbp10Msg::default()).await.unwrap();
        } else {
            let mut row = InstrumentDefMsg {
                min_price_increment: 250_000_000,
                contract_multiplier: 50,
                ts_recv: 1_000_000_003,
                ..Default::default()
            };
            row.hd.instrument_id = 10252;
            row.hd.publisher_id = 1;
            row.hd.ts_event = 1_000_000_001;
            encoder.encode(&row).await.unwrap();
        }
        bytes
    }
    #[tokio::test]
    async fn sdk_json_preserves_exact_metadata_and_source_identity() {
        let source = source(Schema::Definition, false).await;
        let source = zstd::stream::encode_all(source.as_slice(), 1).unwrap();
        let mut rows = Vec::new();
        let result = read(
            std::io::Cursor::new(source),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(Duration::from_secs(2)),
            |row| {
                rows.push(row);
                async { Ok(()) }
            },
        )
        .await
        .unwrap();
        assert_eq!(result.records, 1);
        assert_eq!(rows[0].ordinal, 1);
        let json: serde_json::Value = serde_json::from_str(&rows[0].json).unwrap();
        assert_eq!(json["hd"]["instrument_id"], 10252);
        assert_eq!(json["hd"]["ts_event"].as_str(), Some("1000000001"));
        assert_eq!(json["ts_recv"].as_str(), Some("1000000003"));
        assert_eq!(json["min_price_increment"].as_str(), Some("250000000"));
        assert_eq!(json["contract_multiplier"], 50);
    }
    #[tokio::test]
    async fn schema_dataset_and_wrong_record_fail_before_admission() {
        for (schema, dataset, wrong_record) in [
            (Schema::Mbp10, "GLBX.MDP3", false),
            (Schema::Definition, "XCBF.PITCH", false),
            (Schema::Definition, "GLBX.MDP3", true),
        ] {
            let mut admitted = false;
            let result = read(
                std::io::Cursor::new(source(schema, wrong_record).await),
                dataset,
                &CancellationToken::new(),
                Deadline::operation(Duration::from_secs(2)),
                |_| {
                    admitted = true;
                    async { Ok(()) }
                },
            )
            .await;
            assert!(matches!(result, Err(Failure::Input(_))));
            assert!(!admitted);
        }
    }
    #[tokio::test]
    async fn oversize_metadata_is_rejected_without_allocation_or_callback() {
        let mut bytes = b"DBN\x03".to_vec();
        bytes.extend_from_slice(&u32::MAX.to_le_bytes());
        let result = read(
            std::io::Cursor::new(bytes),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(Duration::from_secs(2)),
            |_| async { panic!("must not admit") },
        )
        .await;
        assert!(matches!(result, Err(Failure::Input(_))));
    }
    #[tokio::test]
    async fn downstream_failure_and_cancellation_are_not_successful_eof() {
        let bytes = source(Schema::Definition, false).await;
        let result = read(
            std::io::Cursor::new(bytes.clone()),
            "GLBX.MDP3",
            &CancellationToken::new(),
            Deadline::operation(Duration::from_secs(2)),
            |_| async { Err("closed".into()) },
        )
        .await;
        assert!(matches!(result, Err(Failure::Processing(_))));
        let token = CancellationToken::new();
        token.cancel();
        let result = read(
            std::io::Cursor::new(bytes),
            "GLBX.MDP3",
            &token,
            Deadline::operation(Duration::from_secs(2)),
            |_| async { panic!("must not admit") },
        )
        .await;
        assert!(matches!(result, Err(Failure::Interrupted(_))));
    }

    async fn bar_source(rtype: u8) -> Vec<u8> {
        bar_source_for(Schema::Ohlcv1M, rtype).await
    }
    async fn bar_source_for(schema: Schema, rtype: u8) -> Vec<u8> {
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
        let mut row = databento::dbn::OhlcvMsg {
            open: 7_400_000_000_001,
            high: 7_401_000_000_001,
            low: 7_399_000_000_001,
            close: 7_400_250_000_001,
            volume: 9_007_199_254_740_993,
            ..databento::dbn::OhlcvMsg::default_for_schema(schema)
        };
        row.hd.rtype = rtype;
        row.hd.instrument_id = 10252;
        row.hd.publisher_id = 1;
        row.hd.ts_event = 1_793_802_540_000_000_001;
        AsyncRecordEncoder::new(&mut bytes)
            .encode(&row)
            .await
            .unwrap();
        bytes
    }

    #[tokio::test]
    async fn original_second_bars_keep_their_schema_and_exact_source_values() {
        let mut rows = Vec::new();
        read_bars(
            std::io::Cursor::new(
                bar_source_for(Schema::Ohlcv1S, databento::dbn::rtype::OHLCV_1S).await,
            ),
            "GLBX.MDP3",
            Schema::Ohlcv1S,
            &CancellationToken::new(),
            Deadline::operation(Duration::from_secs(2)),
            |row| {
                rows.push(row);
                async { Ok(()) }
            },
        )
        .await
        .unwrap();
        let row: serde_json::Value = serde_json::from_str(&rows[0].json).unwrap();
        assert_eq!(row["hd"]["rtype"], databento::dbn::rtype::OHLCV_1S);
        assert_eq!(row["close"].as_str(), Some("7400250000001"));
        assert!(row.get("bid_px").is_none());
        assert!(row.get("ts_recv").is_none());
    }

    #[tokio::test]
    async fn warmup_bars_preserve_original_integers_without_manufacturing_quotes() {
        let mut rows = Vec::new();
        let result = read_bars(
            std::io::Cursor::new(bar_source(databento::dbn::rtype::OHLCV_1M).await),
            "GLBX.MDP3",
            Schema::Ohlcv1M,
            &CancellationToken::new(),
            Deadline::operation(Duration::from_secs(2)),
            |row| {
                rows.push(row);
                async { Ok(()) }
            },
        )
        .await
        .unwrap();
        assert_eq!(result.records, 1);
        let row: serde_json::Value = serde_json::from_str(&rows[0].json).unwrap();
        assert_eq!(row["close"].as_str(), Some("7400250000001"));
        assert_eq!(row["hd"]["ts_event"].as_str(), Some("1793802540000000001"));
        assert_eq!(
            row["volume"]
                .to_string()
                .trim_matches('"')
                .parse::<u64>()
                .unwrap(),
            9_007_199_254_740_993
        );
        assert!(row.get("bid_px").is_none());
        assert!(row.get("ts_recv").is_none());
    }

    #[tokio::test]
    async fn warmup_schema_and_row_granularity_must_both_match() {
        for (schema, rtype) in [
            (Schema::Ohlcv1D, databento::dbn::rtype::OHLCV_1M),
            (Schema::Ohlcv1M, databento::dbn::rtype::OHLCV_1D),
            (Schema::Trades, databento::dbn::rtype::OHLCV_1M),
        ] {
            let result = read_bars(
                std::io::Cursor::new(bar_source(rtype).await),
                "GLBX.MDP3",
                schema,
                &CancellationToken::new(),
                Deadline::operation(Duration::from_secs(2)),
                |_| async { panic!("must reject before admission") },
            )
            .await;
            assert!(matches!(result, Err(Failure::Input(_))));
        }
    }

    #[tokio::test]
    async fn a_slow_warmup_consumer_keeps_the_original_physical_deadline() {
        let result = read_bars(
            std::io::Cursor::new(bar_source(databento::dbn::rtype::OHLCV_1M).await),
            "GLBX.MDP3",
            Schema::Ohlcv1M,
            &CancellationToken::new(),
            Deadline::operation(Duration::from_millis(20)),
            |_| async {
                tokio::time::sleep(Duration::from_secs(2)).await;
                Ok(())
            },
        )
        .await;
        assert!(matches!(result, Err(Failure::Interrupted(_))));
    }
}
