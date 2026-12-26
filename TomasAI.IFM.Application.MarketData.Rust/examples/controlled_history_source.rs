//! Explicitly controlled original OHLCV source compiler. No strategy/indicator values are generated.
use databento::dbn::{MetadataBuilder,Schema,SType,OhlcvMsg,RecordHeader,rtype,encode::dbn::{AsyncMetadataEncoder,AsyncRecordEncoder}};
use tokio::io::AsyncBufReadExt;
#[tokio::main(flavor="current_thread")]
async fn main()->Result<(),Box<dyn std::error::Error>>{
 let args=std::env::args().collect::<Vec<_>>();if args.len()!=5{return Err("dataset raw-jsonl new-dbn bar-seconds required".into());}
 if args[4]=="mbp10" {
  let file=tokio::fs::OpenOptions::new().write(true).create_new(true).open(&args[3]).await?;let mut output=tokio::io::BufWriter::new(file);
  AsyncMetadataEncoder::new(&mut output).encode(&MetadataBuilder::new().dataset(args[1].clone()).schema(Some(Schema::Mbp10)).stype_in(Some(SType::RawSymbol)).stype_out(SType::InstrumentId).start(0).build()).await?;
  let mut encoder=AsyncRecordEncoder::new(&mut output);let mut lines=tokio::io::BufReader::new(tokio::fs::File::open(&args[2]).await?).lines();
  while let Some(line)=lines.next_line().await? {
   let row:serde_json::Value=serde_json::from_str(&line)?;let mut record=databento::dbn::Mbp10Msg::default();
   record.hd.instrument_id=row["instrument"].as_u64().ok_or("instrument")?.try_into()?;record.hd.publisher_id=row["publisher"].as_u64().ok_or("publisher")?.try_into()?;
   record.hd.ts_event=row["event_ns"].as_u64().ok_or("time")?;record.ts_recv=row["receive_ns"].as_u64().ok_or("receive")?;record.sequence=row["sequence"].as_u64().ok_or("sequence")?.try_into()?;
   record.price=row["ask"].as_i64().ok_or("price")?;record.size=1;record.action=b'T' as _;record.side=b'B' as _;record.flags=databento::dbn::FlagSet::default().set_last();
   record.levels[0].bid_px=row["bid"].as_i64().ok_or("bid")?;record.levels[0].ask_px=record.price;record.levels[0].bid_sz=10;record.levels[0].ask_sz=10;record.levels[0].bid_ct=1;record.levels[0].ask_ct=1;
   encoder.encode(&record).await?;
  }
  drop(encoder);tokio::io::AsyncWriteExt::flush(&mut output).await?;output.get_ref().sync_all().await?;return Ok(());
 }
 let step=args[4].parse::<u32>()?;let (schema,kind)=match step{1=>(Schema::Ohlcv1S,rtype::OHLCV_1S),60=>(Schema::Ohlcv1M,rtype::OHLCV_1M),_=>return Err("Only original second/minute bars supported".into())};
 let file=tokio::fs::OpenOptions::new().write(true).create_new(true).open(&args[3]).await?;
 let mut output=tokio::io::BufWriter::new(file);
 AsyncMetadataEncoder::new(&mut output).encode(&MetadataBuilder::new().dataset(args[1].clone()).schema(Some(schema)).stype_in(Some(SType::RawSymbol)).stype_out(SType::InstrumentId).start(0).build()).await?;
 let mut encoder=AsyncRecordEncoder::new(&mut output);let mut lines=tokio::io::BufReader::new(tokio::fs::File::open(&args[2]).await?).lines();
 while let Some(line)=lines.next_line().await?{
  if line.len()>4096{return Err("Source line bound exceeded".into());}
  let row:serde_json::Value=serde_json::from_str(&line)?;let h=&row["hd"];
  let record=OhlcvMsg{hd:RecordHeader::new::<OhlcvMsg>(kind,h["publisher_id"].as_u64().ok_or("publisher")?.try_into()?,h["instrument_id"].as_u64().ok_or("instrument")?.try_into()?,h["ts_event"].as_u64().ok_or("timestamp")?),open:row["open"].as_i64().ok_or("open")?,high:row["high"].as_i64().ok_or("high")?,low:row["low"].as_i64().ok_or("low")?,close:row["close"].as_i64().ok_or("close")?,volume:row["volume"].as_u64().ok_or("volume")?};
  encoder.encode(&record).await?;
 }
 drop(encoder);tokio::io::AsyncWriteExt::flush(&mut output).await?;output.get_ref().sync_all().await?;Ok(())
}
