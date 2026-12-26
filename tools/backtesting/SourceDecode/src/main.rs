use dbn::{decode::{DynDecoder,DbnMetadata,DecodeRecordRef},VersionUpgradePolicy,Schema,Mbp10Msg,Mbp1Msg,OhlcvMsg,InstrumentDefMsg,Record};
use serde_json::json;
use dbn::encode::EncodeRecord;
use sha2::{Sha256,Digest};
use std::collections::{BTreeSet,BTreeMap};
fn main(){if let Err(e)=run(){eprintln!("{}",json!({"status":"Rejected","error":e.to_string()}));std::process::exit(2);}}
fn run()->Result<(),Box<dyn std::error::Error>>{
 let a=std::env::args().collect::<Vec<_>>();if a.len()!=3&&a.len()!=5{return Err("path expected-codec [from-ns until-ns] required".into())}let expected=&a[2];let from=if a.len()==5{a[3].parse::<u64>()?}else{0};let until=if a.len()==5{a[4].parse::<u64>()?}else{u64::MAX};if until<=from{return Err("Invalid digest range".into())}
 let mut d=DynDecoder::from_file(&a[1],VersionUpgradePolicy::AsIs)?;let m=d.metadata().clone();
 let wanted=match expected.as_str(){"DBN.Mbp10.v3"=>Schema::Mbp10,"DBN.Mbp1.v3"=>Schema::Mbp1,"DBN.Ohlcv1m.v3"=>Schema::Ohlcv1M,"DBN.Ohlcv1s.v3"=>Schema::Ohlcv1S,"DBN.InstrumentDef.v3"=>Schema::Definition,_=>return Err("Unknown codec".into())};
 if m.version!=3||m.schema!=Some(wanted){return Err(format!("Declared codec differs: version={}, schema={:?}",m.version,m.schema).into())}
 if !matches!(m.dataset.as_str(),"GLBX.MDP3"|"XCBF.PITCH"){return Err("Unsupported dataset".into())}
 let mut count=0u64;let mut trades=0u64;let mut quotes=0u64;let mut lo=u64::MAX;let mut hi=0;let mut alo=u64::MAX;let mut ahi=0;let mut instruments=BTreeSet::new();let mut publishers=BTreeSet::new();let mut rt=BTreeMap::new();let mut segments:Vec<(u64,u64)>=Vec::new();let mut definitions=Vec::new();let mut price_lo=i64::MAX;let mut price_hi=0i64;let mut received_backwards=0u64;let mut last_receive=0;let mut last_bar=0;let mut record_digest=Sha256::new();let mut digest_count=0u64;let mut minute_bars:BTreeMap<u64,(i64,i64,i64,i64,u64)>=BTreeMap::new();
 while let Some(r)=d.decode_record_ref()?{
  count+=1;if count>100_000_000{return Err("Record bound exceeded".into())}let h=r.header();*rt.entry(h.rtype).or_insert(0u64)+=1;
  if h.instrument_id==0||h.publisher_id==0||h.ts_event==0||h.ts_event>i64::MAX as u64{return Err("Invalid record identity or UTC".into())}
  instruments.insert(h.instrument_id);publishers.insert(h.publisher_id);lo=lo.min(h.ts_event);hi=hi.max(h.ts_event);
  let mut available=h.ts_event;
  if wanted==Schema::Mbp10||wanted==Schema::Mbp1{
   let (recv,bid,ask,price,size,action)=if wanted==Schema::Mbp10{let x=r.get::<Mbp10Msg>().ok_or("Foreign record in MBP10 source")?;(x.ts_recv,x.levels[0].bid_px,x.levels[0].ask_px,x.price,x.size,x.action as u8)}else{let x=r.get::<Mbp1Msg>().ok_or("Foreign record in MBP1 source")?;(x.ts_recv,x.levels[0].bid_px,x.levels[0].ask_px,x.price,x.size,x.action as u8)};
   if recv==0||recv>i64::MAX as u64{return Err("Invalid captured receive UTC".into())}if recv<last_receive{received_backwards+=1}last_receive=recv;available=available.max(recv);
   if bid!=dbn::UNDEF_PRICE&&ask!=dbn::UNDEF_PRICE{if bid<=0||ask<=0||bid>ask{return Err("Invalid or crossed executable BBO".into())}quotes+=1;}
   if action==b'T'&&price!=dbn::UNDEF_PRICE{if price<=0||size==0{return Err("Invalid genuine trade".into())}trades+=1;price_lo=price_lo.min(price);price_hi=price_hi.max(price);
    let minute=h.ts_event/60_000_000_000*60_000_000_000;let x=minute_bars.entry(minute).or_insert((price,price,price,price,0));x.1=x.1.max(price);x.2=x.2.min(price);x.3=price;x.4=x.4.checked_add(size as u64).ok_or("Minute volume overflow")?;
    if minute_bars.len()>100_000{return Err("Minute aggregation bound exceeded".into())}}
  }else if wanted==Schema::Ohlcv1M||wanted==Schema::Ohlcv1S{
   let x=r.get::<OhlcvMsg>().ok_or("Foreign record in OHLCV source")?;let step=if wanted==Schema::Ohlcv1M{60_000_000_000}else{1_000_000_000};
   if h.ts_event%step!=0||h.ts_event<=last_bar||x.low<=0||x.open<x.low||x.close<x.low||x.open>x.high||x.close>x.high||x.low>x.high||[x.open,x.high,x.low,x.close].contains(&dbn::UNDEF_PRICE){return Err("Invalid, duplicate or unordered original OHLCV".into())}
   if h.ts_event>=from&&h.ts_event<until{record_digest.update(h.ts_event.to_le_bytes());record_digest.update(h.instrument_id.to_le_bytes());record_digest.update(h.publisher_id.to_le_bytes());for price in [x.open,x.high,x.low,x.close]{record_digest.update(price.to_le_bytes());}record_digest.update(x.volume.to_le_bytes());digest_count+=1;}
   last_bar=h.ts_event;available=h.ts_event.checked_add(step).ok_or("UTC overflow")?;
   if let Some(last)=segments.last_mut(){if last.1==h.ts_event{last.1=available}else{segments.push((h.ts_event,available));}}else{segments.push((h.ts_event,available));}
   if segments.len()>4096{return Err("Coverage segment bound exceeded".into())}price_lo=price_lo.min(x.low);price_hi=price_hi.max(x.high);
  }else{
   let x=r.get::<InstrumentDefMsg>().ok_or("Foreign definition record")?;available=available.max(x.ts_recv);
   let symbol=x.raw_symbol()?;if symbol.is_empty()||x.min_price_increment<=0||x.min_price_increment==dbn::UNDEF_PRICE{return Err("Invalid definition tick/symbol".into())}
   let mut raw=Vec::new();{let mut encoder=dbn::encode::json::Encoder::new(&mut raw,false,false,false);encoder.encode_record(x)?;}let raw_json=String::from_utf8(raw)?;
   if definitions.len()>=4096{return Err("Definition bound exceeded".into())}definitions.push(json!({"instrument":h.instrument_id,"publisher":h.publisher_id,"rawSymbol":symbol,"sourceJson":raw_json.trim(),"tickNanounits":x.min_price_increment,"tickValueNanounits":x.min_price_increment_amount,"unitOfMeasureQtyNanounits":x.unit_of_measure_qty,"displayFactorNanounits":x.display_factor,"eventNs":h.ts_event,"receiveNs":x.ts_recv}));
  }
  alo=alo.min(available);ahi=ahi.max(available);
 }
 if count==0{return Err("Empty source has no coverage proof".into())}
 println!("{}",json!({"version":1,"decoder":"dbn-sdk-0.66.0-vendored","codec":expected,"ohlcvRecordDigest":format!("{:x}",record_digest.finalize()),"ohlcvDigestRecordCount":digest_count,"digestFromNs":from,"digestUntilNsExclusive":until,"dataset":m.dataset,"dbnVersion":m.version,"records":count,"trades":trades,"quotes":quotes,"instruments":instruments,"publishers":publishers,"recordTypes":rt,"firstEventNs":lo,"lastEventNs":hi,"firstAvailableNs":alo,"lastAvailableNs":ahi,"receiveCorrections":received_backwards,"minimumPriceNanounits":if price_lo==i64::MAX{None}else{Some(price_lo)},"maximumPriceNanounits":if price_hi==0{None}else{Some(price_hi)},"segments":segments,"definitions":definitions,"tradeMinuteBars":minute_bars.iter().map(|(at,x)|json!({"eventNs":at,"open":x.0,"high":x.1,"low":x.2,"close":x.3,"volume":x.4})).collect::<Vec<_>>() }));Ok(())
}
