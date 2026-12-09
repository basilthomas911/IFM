//! Offline preparation tool. Converts a frozen local archive into source-exact
//! SDK JSON lines for the native catalog; never constructs a provider client.
use databento::dbn::Schema;
use ifm_market_data_native::{historical::replay_definitions, runtime::Deadline};
use sha2::{Digest, Sha256};
use std::{io::Write, time::Duration};
use tokio::io::{AsyncReadExt, AsyncSeekExt};
use tokio_util::sync::CancellationToken;

#[tokio::main(flavor = "current_thread")]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args = std::env::args().collect::<Vec<_>>();
    if !matches!(args.len(), 5 | 6 | 8) {
        return Err("Usage: prepare_backtesting_definitions <archive> <sha256> <dataset> <new-jsonl-output> [definition|ohlcv-1s|ohlcv-1m|ohlcv-1d] [from_ns exclusive_end_ns]".into());
    }
    let schema = match args.get(5).map(String::as_str).unwrap_or("definition") {
        "definition" => Schema::Definition,
        "ohlcv-1s" => Schema::Ohlcv1S,
        "ohlcv-1m" => Schema::Ohlcv1M,
        "ohlcv-1d" => Schema::Ohlcv1D,
        _ => return Err("Unsupported offline preparation schema".into()),
    };
    let selection = if args.len() == 8 {
        let from = args[6].parse::<u64>()?;
        let to = args[7].parse::<u64>()?;
        if schema != Schema::Ohlcv1S
            || from == 0
            || from >= to
            || from % 60_000_000_000 != 0
            || to % 60_000_000_000 != 0
        {
            return Err("A second-bar subset requires complete minute-aligned UTC bounds".into());
        }
        Some((from, to))
    } else {
        None
    };
    if args[2].len() != 64
        || !args[2]
            .bytes()
            .all(|v| v.is_ascii_digit() || (b'a'..=b'f').contains(&v))
        || !matches!(args[3].as_str(), "GLBX.MDP3" | "XCBF.PITCH")
    {
        return Err("Invalid frozen source identity".into());
    }
    let mut options = std::fs::OpenOptions::new();
    options.read(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        options.share_mode(1);
    }
    let source = options.open(&args[1])?;
    let compressed_bytes = source.metadata()?.len();
    let mut file = tokio::fs::File::from_std(source);
    let mut hash = Sha256::new();
    let mut buffer = vec![0; 131072];
    loop {
        let n = file.read(&mut buffer).await?;
        if n == 0 {
            break;
        }
        hash.update(&buffer[..n]);
    }
    if format!("{:x}", hash.finalize()) != args[2] {
        return Err("Source archive hash changed".into());
    }
    file.seek(std::io::SeekFrom::Start(0)).await?;
    // Create-new retains failed attempts visibly and cannot replace another run's
    // prepared source. Only a successful report authorizes consumption of this file.
    let mut output = std::fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&args[4])?;
    let mut output_hash = Sha256::new();
    let mut rows = 0u64;
    let process = |row: replay_definitions::Definition| {
        let result = (|| -> Result<(), String> {
            if let Some((from, to)) = selection {
                let json: serde_json::Value =
                    serde_json::from_str(&row.json).map_err(|e| e.to_string())?;
                let raw = &json["hd"]["ts_event"];
                let at = raw
                    .as_str()
                    .and_then(|v| v.parse::<u64>().ok())
                    .or_else(|| raw.as_u64())
                    .ok_or("Original bar timestamp is invalid")?;
                if at < from || at >= to {
                    return Ok(());
                }
            }
            rows += 1;
            let line = serde_json::to_vec(&serde_json::json!({"Version":1,"Dataset":args[3],
                    "SourceSha256":args[2],"Ordinal":row.ordinal,"Json":row.json.trim_end()}))
            .map_err(|e| e.to_string())?;
            output
                .write_all(&line)
                .and_then(|_| output.write_all(b"\n"))
                .map_err(|e| e.to_string())?;
            output_hash.update(&line);
            output_hash.update(b"\n");
            Ok(())
        })();
        async move { result }
    };
    let token = CancellationToken::new();
    let deadline = Deadline::operation(Duration::from_secs(120));
    let summary = if schema == Schema::Definition {
        replay_definitions::read(file, &args[3], &token, deadline, process).await
    } else {
        replay_definitions::read_bars(file, &args[3], schema, &token, deadline, process).await
    }
    .map_err(|e| format!("{e:?}"))?;
    if let Some((from, to)) = selection {
        if from < summary.metadata.start || summary.metadata.end.is_none_or(|end| to > end.get()) {
            return Err("Prepared subset exceeds the original archive coverage".into());
        }
    }
    output.sync_all()?;
    println!(
        "{}",
        serde_json::json!({"Status":"Passed","Transformation":if schema == Schema::Definition {
        "IFM.DBN.Definitions.RawJson.v1" } else { "IFM.DBN.WarmupBars.RawJson.v1" }, "Schema": schema.as_str(),
        "SourceSha256":args[2],"SourceCompressedBytes":compressed_bytes,"Dataset":args[3],
        "ArchiveStartNs":summary.metadata.start,"ArchiveExclusiveEndNs":summary.metadata.end.map(|v| v.get()),
        "PreparedCoverageStartNs":selection.map(|v| v.0).unwrap_or(summary.metadata.start),
        "PreparedCoverageExclusiveEndNs":selection.map(|v| v.1).or(summary.metadata.end.map(|v| v.get())),
        "SourceRecords":summary.records,"Definitions":(schema == Schema::Definition).then_some(rows),
        "WarmupBars":(schema != Schema::Definition).then_some(rows),"PreparedSha256":format!("{:x}",output_hash.finalize()),
        "PreparedBytes":output.metadata()?.len(),"TradingWorkersStarted":false,"PaidData":false})
    );
    Ok(())
}
