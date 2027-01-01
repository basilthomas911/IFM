//! Offline acquisition validator using the existing DBN SDK. No provider, database or runtime host.
use databento::dbn::{
    decode::{DbnMetadata, DecodeRecordRef, DynReader, dbn::Decoder},
    InstrumentDefMsg, Mbp10Msg, Mbp1Msg, OhlcvMsg, RType, Record, Schema, TradeMsg, VersionUpgradePolicy,
};
use sha2::{Digest, Sha256};
use std::{collections::BTreeSet, fs::OpenOptions, io::{self, Read, Seek, Write}, path::Path};

// The SDK treats an incomplete final record as EOF. Count original decompressed
// bytes to reject that tail, and preserve truncated compression as an error.
struct Counted<R> { inner: R, bytes: u64, prefix: [u8; 8] }
impl<R: Read> Read for Counted<R> {
    fn read(&mut self, output: &mut [u8]) -> io::Result<usize> {
        let size = self.inner.read(output).map_err(|error| if error.kind() == io::ErrorKind::UnexpectedEof {
            io::Error::new(io::ErrorKind::InvalidData, "Truncated compressed archive")
        } else { error })?;
        if self.bytes < 8 { let take = size.min(8 - self.bytes as usize); self.prefix[self.bytes as usize..self.bytes as usize + take].copy_from_slice(&output[..take]); }
        self.bytes += size as u64;
        Ok(size)
    }
}

fn inspect(path: &Path) -> Result<serde_json::Value, Box<dyn std::error::Error>> {
    let mut options = OpenOptions::new(); options.read(true);
    #[cfg(windows)]
    { use std::os::windows::fs::OpenOptionsExt; options.share_mode(1); }
    let file = options.open(path)?;
    let bytes = file.metadata()?.len();
    let source = Counted { inner: DynReader::new_inferred(file)?, bytes: 0, prefix: [0; 8] };
    let mut decoder = Decoder::with_upgrade_policy(source, VersionUpgradePolicy::AsIs)?;
    let metadata = decoder.metadata().clone();
    let schema = metadata.schema.ok_or("An explicit archive schema is required")?;
    let expected = match schema {
        Schema::Mbp1 => RType::Mbp1, Schema::Mbp10 => RType::Mbp10,
        Schema::Trades => RType::Mbp0, Schema::Definition => RType::InstrumentDef,
        _ => return Err("Only ES trade, MBP-1/10 or definition archives are supported".into()),
    };
    let mut count = 0u64;
    let mut controls = 0u64;
    let mut record_bytes = 0u64;
    let mut instruments = BTreeSet::new();
    let mut publishers = BTreeSet::new();
    let mut definitions = BTreeSet::new();
    while let Some(record) = decoder.decode_record_ref()? {
        let header = record.header();
        record_bytes += record.record_size() as u64 + if metadata.ts_out { 8 } else { 0 };
        let kind = RType::try_from(header.rtype)?;
        if matches!(kind, RType::SymbolMapping | RType::System) { controls += 1; continue; }
        if kind != expected { return Err("Archive record type differs from its schema or contains an error record".into()); }
        match schema {
            Schema::Mbp1 => { record.try_get::<Mbp1Msg>()?; }
            Schema::Mbp10 => { record.try_get::<Mbp10Msg>()?; }
            Schema::Trades => { record.try_get::<TradeMsg>()?; }
            Schema::Definition => match metadata.version {
                1 => { let definition = record.try_get::<databento::dbn::v1::InstrumentDefMsg>()?;
                    definitions.insert((header.instrument_id, header.publisher_id, definition.raw_symbol()?.to_owned(), definition.expiration)); }
                2 => { let definition = record.try_get::<databento::dbn::v2::InstrumentDefMsg>()?;
                    definitions.insert((header.instrument_id, header.publisher_id, definition.raw_symbol()?.to_owned(), definition.expiration)); }
                _ => { let definition = record.try_get::<InstrumentDefMsg>()?;
                    definitions.insert((header.instrument_id, header.publisher_id, definition.raw_symbol()?.to_owned(), definition.expiration)); }
            },
            _ => unreachable!(),
        }
        if header.instrument_id == 0 || header.publisher_id == 0 { return Err("Archive data record has no instrument/publisher identity".into()); }
        instruments.insert(header.instrument_id); publishers.insert(header.publisher_id);
        if instruments.len() > 64 || publishers.len() > 64 || definitions.len() > 256 { return Err("Select a bounded exact-symbol ES archive".into()); }
        count = count.checked_add(1).ok_or("Archive record count overflow")?;
    }
    let consumed = decoder.get_ref();
    let expected_bytes = 8 + u64::from(u32::from_le_bytes(consumed.prefix[4..8].try_into()?)) + record_bytes;
    if consumed.bytes != expected_bytes { return Err("Archive ends with an incomplete record".into()); }
    let mappings: Vec<_> = metadata.mappings.iter().map(|mapping| serde_json::json!({
        "Symbol": mapping.raw_symbol,
        "Intervals": mapping.intervals.iter().map(|interval| serde_json::json!({
            "StartDate": interval.start_date.to_string(), "EndDate": interval.end_date.to_string(), "Symbol": interval.symbol
        })).collect::<Vec<_>>()
    })).collect();
    Ok(serde_json::json!({
        "Dataset": metadata.dataset, "Schema": schema.to_string(),
        "StartNs": metadata.start, "EndNs": metadata.end.map(|value|value.get()),
        "Symbols": metadata.symbols, "Partial": metadata.partial, "NotFound": metadata.not_found,
        "Limit": metadata.limit.map(|value|value.get()), "Version": metadata.version,
        "Records": count, "ControlRecords": controls, "Bytes": bytes,
        "InstrumentIds": instruments, "PublisherIds": publishers, "Mappings": mappings,
        "InstrumentDefinitions": definitions.iter().map(|(instrument, publisher, symbol, expiration)| serde_json::json!({
            "InstrumentId":instrument,"PublisherId":publisher,"RawSymbol":symbol,"ExpirationNs":expiration
        })).collect::<Vec<_>>(),
        "Validation": "CompleteSdkDecode.v1", "NetworkAccess": false
    }))
}

// Cold original-minute conversion only. This format contains no executable trade/quote fields.
fn minutes_binary(path: &Path, output: &Path, expected_sha256: &str) -> Result<serde_json::Value, Box<dyn std::error::Error>> {
    if output.exists() || expected_sha256.len() != 64 || !expected_sha256.bytes().all(|b| b.is_ascii_hexdigit()) {
        return Err("A new output path and original publication SHA-256 are required".into());
    }
    let mut options = OpenOptions::new(); options.read(true);
    #[cfg(windows)]
    { use std::os::windows::fs::OpenOptionsExt; options.share_mode(1); }
    let mut file = options.open(path)?; let source_bytes = file.metadata()?.len();
    let mut hash = Sha256::new(); let mut block = [0u8; 65536];
    loop { let count = file.read(&mut block)?; if count == 0 { break; } hash.update(&block[..count]); }
    let actual_hash = format!("{:x}", hash.finalize());
    if !actual_hash.eq_ignore_ascii_case(expected_sha256) { return Err("Original minute archive differs from its publication SHA-256".into()); }
    file.rewind()?;
    let source = Counted { inner: DynReader::new_inferred(file)?, bytes: 0, prefix: [0; 8] };
    let mut decoder = Decoder::with_upgrade_policy(source, VersionUpgradePolicy::AsIs)?;
    let metadata = decoder.metadata().clone();
    if metadata.dataset != "GLBX.MDP3" || metadata.schema != Some(Schema::Ohlcv1M)
        || metadata.end.is_none() || metadata.limit.is_some() || !metadata.partial.is_empty() || !metadata.not_found.is_empty() {
        return Err("Complete GLBX.MDP3 original one-minute OHLCV coverage is required".into());
    }
    let pending = output.with_file_name(format!("{}.{}.pending", output.file_name().ok_or("Output filename required")?.to_string_lossy(), rand::random::<u128>()));
    let mut destination = std::io::BufWriter::new(OpenOptions::new().write(true).create_new(true).open(&pending)?);
    destination.write_all(b"IFMOHL01")?;
    let mut output_hash = Sha256::new(); output_hash.update(b"IFMOHL01");
    let mut records = 0u64; let mut controls = 0u64; let mut record_bytes = 0u64;
    let mut instruments = BTreeSet::new(); let mut publishers = BTreeSet::new();
    while let Some(record) = decoder.decode_record_ref()? {
        record_bytes += record.record_size() as u64 + if metadata.ts_out { 8 } else { 0 };
        let kind = RType::try_from(record.header().rtype)?;
        if matches!(kind, RType::SymbolMapping | RType::System) { controls += 1; continue; }
        if kind != RType::Ohlcv1M { return Err("One-minute archive contains another record type or error record".into()); }
        let minute = record.try_get::<OhlcvMsg>()?;
        let event_ns = i64::try_from(minute.hd.ts_event)?;
        let volume = i64::try_from(minute.volume)?;
        if minute.hd.instrument_id == 0 || minute.hd.publisher_id == 0 || event_ns <= 0
            || minute.hd.ts_event < metadata.start || minute.hd.ts_event >= metadata.end.unwrap().get()
            || minute.hd.ts_event % 60_000_000_000 != 0 || minute.open <= 0 || minute.low <= 0
            || minute.close <= 0 || minute.high < minute.open.max(minute.close)
            || minute.low > minute.open.min(minute.close) || minute.high == i64::MAX {
            return Err("Invalid original one-minute OHLCV record".into());
        }
        let mut binary = [0u8; 56];
        binary[..4].copy_from_slice(&minute.hd.instrument_id.to_le_bytes());
        binary[4..6].copy_from_slice(&minute.hd.publisher_id.to_le_bytes());
        for (offset, value) in [(8,event_ns),(16,minute.open),(24,minute.high),(32,minute.low),(40,minute.close),(48,volume)] {
            binary[offset..offset+8].copy_from_slice(&value.to_le_bytes());
        }
        destination.write_all(&binary)?; output_hash.update(binary);
        records += 1; instruments.insert(minute.hd.instrument_id); publishers.insert(minute.hd.publisher_id);
        if records > 20_000_000 || instruments.len() > 64 || publishers.len() > 64 { return Err("Original minute conversion exceeds its bounded scope".into()); }
    }
    let consumed = decoder.get_ref();
    let expected_bytes = 8 + u64::from(u32::from_le_bytes(consumed.prefix[4..8].try_into()?)) + record_bytes;
    if consumed.bytes != expected_bytes { return Err("Minute archive ends with an incomplete record".into()); }
    destination.flush()?; destination.get_ref().sync_all()?; drop(destination);
    // Hard-link publication is atomic and refuses an existing destination on Windows and Unix.
    // The private pending name is removed only after the complete immutable target exists.
    std::fs::hard_link(&pending, output)?; std::fs::remove_file(&pending)?;
    Ok(serde_json::json!({"Version":"IFM.OriginalMinuteBinary.v1","Format":"IFMOHL01","RecordBytes":56,
        "SourcePath":path,"SourceBytes":source_bytes,"SourceSha256":actual_hash,
        "Path":output,"Bytes":8+records*56,"Sha256":format!("{:x}", output_hash.finalize()),
        "Dataset":metadata.dataset,"Schema":"ohlcv-1m","StartNs":metadata.start,"EndNs":metadata.end.map(|v|v.get()),
        "Symbols":metadata.symbols,"InstrumentIds":instruments,"PublisherIds":publishers,"Records":records,
        "ControlRecords":controls,"NetworkAccess":false,"TradesInvented":false,"Validation":"CompleteSdkDecode.v1"}))
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<_> = std::env::args_os().collect();
    if args.len() == 5 && args[1] == "--minutes-binary" {
        println!("{}", minutes_binary(Path::new(&args[2]),Path::new(&args[3]),args[4].to_str().ok_or("Original SHA-256 is not UTF8")?)?);
        return Ok(());
    }
    if args.len() != 2 { return Err("Usage: inspect_es_archive <original.dbn[.zst]>".into()); }
    if args[1] == "--capabilities" {
        println!("{}", serde_json::json!({"Protocol":"IFM.ES.ArchiveValidator.v1",
            "Schemas":["mbp-1","mbp-10","trades","definition"],"Offline":true}));
        return Ok(());
    }
    println!("{}", inspect(Path::new(&args[1]))?);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use databento::dbn::{encode::{dbn::Encoder, EncodeRecord}, Metadata, SType};
    fn fixture(truncated: bool) -> std::path::PathBuf {
        let path = std::env::temp_dir().join(format!("ifm-sf04-{}.dbn", rand::random::<u128>()));
        let file = std::fs::File::create(&path).unwrap();
        let metadata = Metadata::builder().dataset("GLBX.MDP3").schema(Some(Schema::Mbp1))
            .start(100).end(std::num::NonZeroU64::new(200)).stype_in(Some(SType::RawSymbol))
            .stype_out(SType::InstrumentId).symbols(vec!["ESH6".into()]).build();
        let mut encoder = Encoder::new(file, &metadata).unwrap();
        let mut record = Mbp1Msg::default(); record.hd.instrument_id = 42; record.hd.publisher_id = 1;
        encoder.encode_record(&record).unwrap(); drop(encoder);
        if truncated { let file = OpenOptions::new().write(true).open(&path).unwrap(); let length = file.metadata().unwrap().len(); file.set_len(length - 1).unwrap(); }
        path
    }
    #[test]
    fn validates_original_record_and_reports_actual_schema_without_network() {
        let path = fixture(false); let result = inspect(&path).unwrap(); std::fs::remove_file(path).unwrap();
        assert_eq!(result["Schema"], "mbp-1"); assert_eq!(result["Records"], 1);
        assert_eq!(result["InstrumentIds"][0], 42); assert_eq!(result["NetworkAccess"], false);
    }
    #[test]
    fn truncated_record_never_becomes_verified_empty_coverage() {
        let path = fixture(true); let result = inspect(&path); std::fs::remove_file(path).unwrap(); assert!(result.is_err());
    }
    #[test]
    fn compressed_archive_is_valid_but_a_truncated_frame_is_not() {
        let path = fixture(false); let original = std::fs::read(&path).unwrap();
        let encoded = zstd::stream::encode_all(&original[..], 1).unwrap();
        std::fs::write(&path, &encoded).unwrap(); assert_eq!(inspect(&path).unwrap()["Records"], 1);
        std::fs::write(&path, &encoded[..encoded.len() - 1]).unwrap();
        let result = inspect(&path); std::fs::remove_file(path).unwrap(); assert!(result.is_err());
    }
    #[test]
    fn a_different_record_type_cannot_be_published_under_mbp1_metadata() {
        let path = fixture(false); let bytes = std::fs::read(&path).unwrap();
        let metadata_end = 8 + u32::from_le_bytes(bytes[4..8].try_into().unwrap()) as usize;
        let mut bad = bytes; bad[metadata_end + 1] = RType::Mbo as u8;
        std::fs::write(&path, bad).unwrap(); let result = inspect(&path); std::fs::remove_file(path).unwrap(); assert!(result.is_err());
    }
    #[test]
    fn reports_definition_expiry_and_raw_symbol_from_the_record() {
        let path = std::env::temp_dir().join(format!("ifm-sf05-definition-{}.dbn", rand::random::<u128>()));
        let metadata = Metadata::builder().dataset("GLBX.MDP3").schema(Some(Schema::Definition))
            .start(100).end(std::num::NonZeroU64::new(200)).stype_in(Some(SType::RawSymbol))
            .stype_out(SType::InstrumentId).symbols(vec!["ESH6".into()]).build();
        let mut encoder = Encoder::new(std::fs::File::create(&path).unwrap(), &metadata).unwrap();
        let mut record = InstrumentDefMsg::default(); record.hd.instrument_id = 42; record.hd.publisher_id = 1;
        record.expiration = 1_000_000_000; record.raw_symbol[..4].copy_from_slice(&[69,83,72,54]);
        encoder.encode_record(&record).unwrap(); drop(encoder);
        let result = inspect(&path).unwrap(); std::fs::remove_file(path).unwrap();
        assert_eq!(result["InstrumentDefinitions"][0]["RawSymbol"], "ESH6");
        assert_eq!(result["InstrumentDefinitions"][0]["ExpirationNs"], 1_000_000_000u64);
        assert_eq!(result["InstrumentDefinitions"][0]["InstrumentId"], 42);
    }
    #[test]
    fn minute_binary_preserves_values_and_rejects_truncation_hash_change_and_overwrite() {
        let path = std::env::temp_dir().join(format!("ifm-sf06-minute-{}.dbn", rand::random::<u128>()));
        let output = path.with_extension("minute"); let bad_output = path.with_extension("truncated.minute");
        let metadata = Metadata::builder().dataset("GLBX.MDP3").schema(Some(Schema::Ohlcv1M))
            .start(60_000_000_000).end(std::num::NonZeroU64::new(120_000_000_000)).stype_in(Some(SType::RawSymbol))
            .stype_out(SType::InstrumentId).symbols(vec!["ESH7".into()]).build();
        let mut encoder = Encoder::new(std::fs::File::create(&path).unwrap(), &metadata).unwrap();
        let mut minute = OhlcvMsg::default_for_schema(Schema::Ohlcv1M);
        minute.hd.instrument_id = 42; minute.hd.publisher_id = 1; minute.hd.ts_event = 60_000_000_000;
        minute.open = 7_400_000_000_000; minute.high = minute.open+250_000_000; minute.low = minute.open-250_000_000;
        minute.close = minute.high; minute.volume = 123;
        encoder.encode_record(&minute).unwrap(); drop(encoder);
        let original = std::fs::read(&path).unwrap(); let hash = format!("{:x}", Sha256::digest(&original));
        let report = minutes_binary(&path,&output,&hash).unwrap(); let bytes = std::fs::read(&output).unwrap();
        assert_eq!(report["Records"], 1); assert_eq!(bytes.len(),64); assert_eq!(&bytes[..8],b"IFMOHL01");
        assert_eq!(u32::from_le_bytes(bytes[8..12].try_into().unwrap()),42);
        assert_eq!(i64::from_le_bytes(bytes[16..24].try_into().unwrap()),60_000_000_000);
        assert_eq!(i64::from_le_bytes(bytes[24..32].try_into().unwrap()),minute.open);
        assert_eq!(i64::from_le_bytes(bytes[56..64].try_into().unwrap()),123);
        assert!(minutes_binary(&path,&output,&hash).is_err());
        assert!(minutes_binary(&path,&bad_output,&"0".repeat(64)).is_err()); assert!(!bad_output.exists());
        std::fs::write(&path,&original[..original.len()-1]).unwrap();
        let truncated_hash = format!("{:x}",Sha256::digest(std::fs::read(&path).unwrap()));
        assert!(minutes_binary(&path,&bad_output,&truncated_hash).is_err()); assert!(!bad_output.exists());
        std::fs::remove_file(path).unwrap(); std::fs::remove_file(output).unwrap();
    }
}
