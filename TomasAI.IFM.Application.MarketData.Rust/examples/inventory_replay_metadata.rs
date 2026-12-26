//! Read-only retained-source discovery. Header claims are not row coverage or acquisition-time proof.
use databento::dbn::{decode::DbnMetadata, VersionUpgradePolicy};
use tokio::io::AsyncReadExt;

async fn header(path: &str) -> Result<serde_json::Value, Box<dyn std::error::Error>> {
    let file = tokio::fs::File::open(path).await?;
    let mut input = databento::dbn::decode::AsyncDynReader::new_inferred(file).await?;
    let mut prefix = [0u8; 8];
    input.read_exact(&mut prefix).await?;
    let length = u32::from_le_bytes(prefix[4..8].try_into()?) as usize;
    if &prefix[..3] != b"DBN" || !(1..=3).contains(&prefix[3]) || !(96..=16*1024*1024).contains(&length) {
        return Err("Bounded DBN metadata required".into());
    }
    let decoder = databento::dbn::decode::dbn::AsyncDecoder::with_upgrade_policy(
        std::io::Cursor::new(prefix).chain(input), VersionUpgradePolicy::AsIs).await?;
    let metadata = decoder.metadata();
    Ok(serde_json::json!({"Path":path,"Dataset":metadata.dataset,"Schema":metadata.schema.map(|s|s.to_string()),
        "StartNs":metadata.start,"EndNs":metadata.end.map(|v|v.get()),"Symbology":metadata.stype_in.map(|s|s.to_string()),
        "Symbols":metadata.symbols,"HeaderOnly":true,"Qualified":false}))
}

#[tokio::main(flavor="current_thread")]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let path = std::env::args().nth(1).ok_or("Usage: inventory_replay_metadata <newline-separated-paths>")?;
    for file in std::fs::read_to_string(path)?.lines().filter(|s|!s.is_empty()) {
        let result = match tokio::time::timeout(std::time::Duration::from_secs(3),header(file)).await {
            Ok(Ok(metadata))=>metadata,
            Ok(Err(error))=>serde_json::json!({"Path":file,"Error":error.to_string(),"Qualified":false}),
            Err(_)=>serde_json::json!({"Path":file,"Error":"metadata watchdog expired","Qualified":false})
        };
        println!("{result}");
    }
    Ok(())
}
