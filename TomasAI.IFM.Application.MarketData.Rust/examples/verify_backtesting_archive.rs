//! Read-only real-file decoder qualification. No API host, provider client or
//! strategy/order worker is started. This executable owns qualification file IO;
//! the reusable decoder accepts only an asynchronous byte stream.
use ifm_market_data_native::{historical::replay::read_mbp10, runtime::Deadline};
use sha2::{Digest, Sha256};
use std::{collections::BTreeSet, time::Duration};
use tokio::io::{AsyncReadExt, AsyncSeekExt};
use tokio_util::sync::CancellationToken;

#[tokio::main(flavor = "current_thread")]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args = std::env::args().collect::<Vec<_>>();
    if args.len() != 4 {
        return Err(
            "Usage: verify_backtesting_archive <archive> <expected-sha256> <dataset>".into(),
        );
    }
    let mut options = std::fs::OpenOptions::new();
    options.read(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        options.share_mode(1); // FILE_SHARE_READ: retain immutable source through decode.
    }
    let source = options.open(&args[1])?;
    let length = source.metadata()?.len();
    let mut file = tokio::fs::File::from_std(source);
    let mut hash = Sha256::new();
    let mut buffer = vec![0u8; 128 * 1024];
    loop {
        let count = file.read(&mut buffer).await?;
        if count == 0 {
            break;
        }
        hash.update(&buffer[..count]);
    }
    let actual = format!("{:x}", hash.finalize());
    if actual != args[2] {
        return Err("Archive SHA-256 differs from the frozen proof".into());
    }
    file.seek(std::io::SeekFrom::Start(0)).await?;
    let mut frames = 0u64;
    let mut trades = 0u64;
    let mut unavailable_books = 0u64;
    let mut first = None;
    let mut last = None;
    let mut instruments = BTreeSet::new();
    let summary = read_mbp10(
        tokio::io::BufReader::with_capacity(128 * 1024, file),
        &args[3],
        &CancellationToken::new(),
        Deadline::operation(Duration::from_secs(600)),
        |frame| {
            frames += 1;
            if frames % 1_000_000 == 0 {
                eprintln!(
                    "Decoded {frames} market frames; last source ordinal {}",
                    frame.ordinal
                );
            }
            trades += u64::from(frame.trade.is_some());
            let quote = frame.quote;
            unavailable_books += u64::from(
                quote.header.flags & 4 != 0
                    || quote.bid_size == 0
                    || quote.ask_size == 0
                    || quote.bid > quote.ask,
            );
            first.get_or_insert(frame.available_ns);
            last = Some(frame.available_ns);
            instruments.insert(quote.header.instrument);
            let result = if instruments.len() > 2048 {
                Err("Source instrument capacity exceeded".to_owned())
            } else {
                Ok(())
            };
            async move { result }
        },
    )
    .await
    .map_err(|error| format!("{error:?}"))?;
    println!(
        "{}",
        serde_json::json!({"Status":"Passed", "ArchiveSha256":actual,
        "CompressedBytes":length, "SourceRecords":summary.records, "MarketFrames":frames,
        "TradeContributions":trades,"UnavailableBookFrames":unavailable_books,"FirstAvailabilityNs":first,
        "LastAvailabilityNs":last,"InstrumentIds":instruments,"NativeDecoderOnly":true,
        "TradingWorkersStarted":false,"PaidData":false})
    );
    Ok(())
}
