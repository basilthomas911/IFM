//! Controlled test-data compiler using the same pinned DBN encoder as the provider SDK.
//! Every quote identity, price and original time comes from the input document; no strategy behavior is implemented here.
use databento::dbn::{MetadataBuilder,SType,SystemCode,SystemMsg,Mbp1Msg,SymbolMappingMsg,
    encode::dbn::{AsyncMetadataEncoder,AsyncRecordEncoder}};
use serde::Deserialize;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Document { dataset:String,subscription_count:u32,quotes:Vec<Quote>,quote_replay_completed_after:Option<usize> }
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Quote { instrument:u32,publisher:u16,event_ns:u64,receive_ns:u64,sequence:u32,bid:i64,ask:i64,bid_size:u32,ask_size:u32 }

#[tokio::main]
async fn main()->Result<(),Box<dyn std::error::Error>> {
    let marker_args=std::env::args().skip(1).collect::<Vec<_>>();
    if marker_args.first().is_some_and(|value|value=="--marker"){
        if marker_args.len()!=5{return Err("--marker nonce sequence cut_ns new-output required".into());}
        let nonce=&marker_args[1];if nonce.len()!=32||!nonce.bytes().all(|v|v.is_ascii_hexdigit()){return Err("32 hexadecimal nonce required".into());}
        let sequence=marker_args[2].parse::<u64>()?;let cut=marker_args[3].parse::<u64>()?;
        if sequence==0{return Err("Nonzero frame sequence required".into());}
        let message=format!("IFM.Replay.Frame.v1/{nonce}/{sequence}");
        let mut bytes=Vec::new();AsyncRecordEncoder::new(&mut bytes).encode(&SystemMsg::new(cut,Some(SystemCode::Heartbeat),&message)?).await?;
        let mut file=std::fs::OpenOptions::new().write(true).create_new(true).open(&marker_args[4])?;
        std::io::Write::write_all(&mut file,&bytes)?;file.sync_all()?;return Ok(());
    }
    let mut args=std::env::args().skip(1);let input=args.next().ok_or("input JSON required")?;let output=args.next().ok_or("new DBN output required")?;
    let document:Document=serde_json::from_slice(&std::fs::read(input)?)?;
    if document.dataset!="GLBX.MDP3"||!(1..=64).contains(&document.subscription_count)||document.quotes.is_empty()||document.quotes.len()>4096{return Err("Invalid bounded controlled source".into());}
    let mut bytes=Vec::new();
    AsyncMetadataEncoder::new(&mut bytes).encode(&MetadataBuilder::new().dataset(document.dataset).start(0).schema(None).stype_in(None).stype_out(SType::InstrumentId).build()).await?;
    let mut encoder=AsyncRecordEncoder::new(&mut bytes);
    for quote in &document.quotes {
        if quote.instrument==0||quote.publisher==0||quote.receive_ns<quote.event_ns{return Err("Invalid original quote identity/time".into());}
        let id=quote.instrument.to_string();
        encoder.encode(&SymbolMappingMsg::new(quote.instrument,quote.event_ns,SType::InstrumentId,&id,SType::InstrumentId,&id,0,u64::MAX)?).await?;
    }
    for id in 1..=document.subscription_count {encoder.encode(&SystemMsg::new(0,Some(SystemCode::SubscriptionAck),&format!("subscription_id={id}"))?).await?;}
    for (index,quote) in document.quotes.into_iter().enumerate() {
        let mut record=Mbp1Msg{ts_recv:quote.receive_ns,sequence:quote.sequence,action:b'A' as _,side:b'N' as _,..Default::default()};
        record.hd.instrument_id=quote.instrument;record.hd.publisher_id=quote.publisher;record.hd.ts_event=quote.event_ns;
        record.levels[0].bid_px=quote.bid;record.levels[0].ask_px=quote.ask;record.levels[0].bid_sz=quote.bid_size;record.levels[0].ask_sz=quote.ask_size;
        record.levels[0].bid_ct=1;record.levels[0].ask_ct=1;
        encoder.encode(&record).await?;
        if document.quote_replay_completed_after==Some(index+1) {
            encoder.encode(&SystemMsg::new(quote.receive_ns,Some(SystemCode::ReplayCompleted),"Finished mbp-1 replay")?).await?;
        }
    }
    let mut file=std::fs::OpenOptions::new().write(true).create_new(true).open(output)?;
    std::io::Write::write_all(&mut file,&bytes)?;file.sync_all()?;Ok(())
}
