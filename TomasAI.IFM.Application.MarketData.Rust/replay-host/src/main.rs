//! Provider-free child process. Only exact file/epoch commands are exposed;
//! no live runtime, HTTP client, provider credential or network listener exists.
use base64::{Engine, engine::general_purpose::STANDARD as B64};
use ifm_market_data_native::{catalog, ffi::{replay as abi, publication::NativePublication}};
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::{collections::BTreeMap, io::{BufRead, Write}, time::Duration};
use tokio::{io::{AsyncReadExt, AsyncSeekExt}, sync::mpsc, task::JoinHandle};
use tokio_util::sync::CancellationToken;
mod archive_window;
use archive_window::{ArchiveWindow, WindowDecision};

const MAXIMUM: usize = 1_048_576;
struct Reader { rows: mpsc::Receiver<abi::Frame>, task: JoinHandle<Result<(), String>>, stop: CancellationToken }
struct Server { run: String, low: u64, high: u64, session_low: u64, session_high: u64, date: u32, lane: u32, operation: u64, epoch: u64, readers: BTreeMap<u64, Reader> }
impl Server {
    fn new() -> Self { Self { run: String::new(), low: 0, high: 0, session_low:0, session_high:0, date:0, lane:1, operation: 0, epoch: 0, readers: BTreeMap::new() } }
    async fn handle(&mut self, request: &Value) -> Result<Value, String> {
        let op = u64field(request, "Operation")?;
        if request["Version"] != 1 || op != self.operation.checked_add(1).ok_or("REPLAY.PROCESS.OP_OVERFLOW")? { return Err("REPLAY.PROCESS.OP_FENCED".into()); }
        self.operation = op;
        let kind = text(request, "Kind")?; let p = &request["Payload"];
        if kind == "Create" {
            if self.epoch != 0 || !self.run.is_empty() { return Err("REPLAY.PROCESS.ALREADY_CREATED".into()); }
            self.run = text(request, "RunId")?.to_owned(); self.low = u64field(request, "GenerationLow")?; self.high = u64field(request, "GenerationHigh")?;
            if self.run.len() != 32 || !self.run.bytes().all(|v| v.is_ascii_hexdigit()) || (self.low == 0 && self.high == 0) { return Err("REPLAY.PROCESS.IDENTITY_REQUIRED".into()); }
            self.lane = if p.get("Lane").is_some() { number(p,"Lane")? } else { 1 };
            if !matches!(self.lane,1|2) { return Err("REPLAY.PROCESS.DATASET_LANE_INVALID".into()); }
            let config = abi::Configuration { size: 48, date: number(p,"Date")?, utc_ticks: i64field(p,"UtcTicks")?, generation_low:self.low, generation_high:self.high, capacity:2048, lane:self.lane, reserved:0 };
            // SAFETY: Fully initialized aligned local DTO and exclusive writable handle; neither is retained.
            check(unsafe { abi::ifm_market_data_replay_create_v1(&config, &mut self.epoch) })?;
            self.date=config.date; self.session_low=p["SessionLow"].as_u64().unwrap_or(self.low); self.session_high=p["SessionHigh"].as_u64().unwrap_or(self.high);
            check(abi::ifm_market_data_replay_session_bind_v1(self.epoch,self.low,self.high,self.session_low,self.session_high))?;
            return Ok(json!({"ProcessId":std::process::id(),"FrameBytes":136,"PublicationBytes":656,"ProviderFree":true,
                "SessionHandoffVersion":1,"ArchiveWindowVersion":1,"SessionLow":self.session_low,"SessionHigh":self.session_high,"Lane":self.lane}));
        }
        if self.epoch == 0 || text(request,"RunId")? != self.run || u64field(request,"GenerationLow")? != self.low || u64field(request,"GenerationHigh")? != self.high { return Err("REPLAY.PROCESS.GENERATION_FENCED".into()); }
        if u64field(request,"SessionLow")? != self.session_low || u64field(request,"SessionHigh")? != self.session_high { return Err("REPLAY.PROCESS.SESSION_FENCED".into()); }
        match kind {
            "Register" => { let contract=text(p,"Contract")?; if contract.len()>256{return Err("REPLAY.PROCESS.CONTRACT_BOUND".into());}
                // SAFETY: Bounded UTF-8 borrow remains live for this synchronous copy-only call.
                check(unsafe{abi::ifm_market_data_replay_register_v1(self.epoch,self.low,self.high,number(p,"Instrument")?,number(p,"Publisher")?,i64field(p,"Tick")?,u32::from(p["Vwap"]==true),contract.as_ptr(),contract.len() as u32)})?; Ok(Value::Null) }
            "Source" => { let ids=p["Instruments"].as_array().ok_or("REPLAY.PROCESS.SOURCE_INVALID")?.iter().map(|v|v.as_u64().and_then(|n|u32::try_from(n).ok()).ok_or("REPLAY.PROCESS.SOURCE_INVALID")).collect::<Result<Vec<_>,_>>()?;
                if ids.is_empty()||ids.len()>4160{return Err("REPLAY.PROCESS.SOURCE_BOUND".into());}
                // SAFETY: Nonempty bounded aligned borrowed u32 slice; ABI copies it before return.
                check(unsafe{abi::ifm_market_data_replay_source_v1(self.epoch,self.low,self.high,number(p,"Source")?,ids.as_ptr(),ids.len() as u32)})?; Ok(Value::Null) }
            "Clock" => { check(abi::ifm_market_data_replay_clock_v1(self.epoch,self.low,self.high,i64field(p,"UtcTicks")?))?; Ok(Value::Null) }
            "Warmup" => { check(abi::ifm_market_data_replay_warmup_complete_v1(self.epoch,self.low,self.high,number(p,"Instrument")?))?; Ok(Value::Null) }
            "Apply" => { let bytes=B64.decode(text(p,"Bytes")?).map_err(|_|"REPLAY.PROCESS.FRAME_INVALID")?;
                if bytes.len()!=136{return Err("REPLAY.PROCESS.FRAME_BOUND".into());}
                // SAFETY: repr(C) Frame contains only integers; all136 bytes are initialized, no references/invalid bit patterns.
                let frame=unsafe{std::ptr::read_unaligned(bytes.as_ptr().cast::<abi::Frame>())};
                let empty=NativePublication { source:Default::default(),size:0,flags:0,update:0,reserved:0,fields:[0;64] };
                let mut result=abi::ResultFrame{size:0,count:0,sequence:0,already_committed:0,reserved:0,publications:[empty;2]};
                // SAFETY: Independent aligned owned input/output DTOs remain valid for the synchronous call.
                check(unsafe{abi::ifm_market_data_replay_apply_v1(self.epoch,&frame,&mut result)})?;
                Ok(json!({"Bytes":B64.encode(encode_result(&result))})) }
            "Ack" => { check(abi::ifm_market_data_replay_ack_v1(self.epoch,self.low,self.high,u64field(p,"Sequence")?))?; Ok(Value::Null) }
            "Stop" => { check(abi::ifm_market_data_replay_stop_v1(self.epoch,self.low,self.high))?; Ok(Value::Null) }
            "Definition" => { if text(p,"Json")?.len()>65536{return Err("REPLAY.PROCESS.DEFINITION_BOUND".into());}let row=catalog::Definition::parse(text(p,"Dataset")?,text(p,"Json")?).map_err(|_|"REPLAY.PROCESS.DEFINITION_INVALID")?;
                Ok(json!({"Bytes":B64.encode(catalog::queries::project(&row).map_err(|_|"REPLAY.PROCESS.DEFINITION_INVALID")?)})) }
            "Future" => { let row=catalog::Definition::parse(text(p,"Dataset")?,text(p,"Json")?).map_err(|_|"REPLAY.PROCESS.DEFINITION_INVALID")?;
                let model=catalog::option_models::future(&row,text(p,"Contract")?,p["Fallback"].as_str(),p["OnTheRun"]==true,p["Rollover"]==true).map_err(|_|"REPLAY.PROCESS.FUTURE_MAPPING_INVALID")?;
                let value=rmpv::Value::Array(vec![rmpv::Value::Array(vec![model]),rmpv::Value::Nil,rmpv::Value::Nil]); let mut bytes=Vec::new();
                rmpv::encode::write_value(&mut bytes,&value).map_err(|_|"REPLAY.PROCESS.FUTURE_MAPPING_INVALID")?; Ok(json!({"Bytes":B64.encode(bytes)})) }
            "Open" => self.open(p).await,
            "Handoff" => self.handoff(p).await,
            "Read" => { let id=u64field(p,"Reader")?; let reader=self.readers.get_mut(&id).ok_or("REPLAY.PROCESS.READER_MISSING")?;
                let mut output=Vec::new(); if let Some(first)=reader.rows.recv().await { encode_frame(&first,&mut output); while output.len()/136<512 { match reader.rows.try_recv(){Ok(row)=>encode_frame(&row,&mut output),Err(_)=>break} } }
                let ended=output.is_empty(); if ended { let reader=self.readers.remove(&id).expect("owned reader"); reader.task.await.map_err(|_|"REPLAY.PROCESS.READER_TASK_FAILED")??; }
                Ok(json!({"Bytes":B64.encode(output),"Ended":ended})) }
            "Close" => { if let Some(reader)=self.readers.remove(&u64field(p,"Reader")?) { reader.stop.cancel(); drop(reader.rows); let _=reader.task.await.map_err(|_|"REPLAY.PROCESS.READER_TASK_FAILED")?; } Ok(Value::Null) }
            "Release" => { self.shutdown().await?; Ok(Value::Null) }
            _ => Err("REPLAY.PROCESS.COMMAND_UNSUPPORTED".into())
        }
    }
    async fn handoff(&mut self,p:&Value)->Result<Value,String>{
        let old_low=u64field(p,"ExpectedSessionLow")?;let old_high=u64field(p,"ExpectedSessionHigh")?;
        let next_low=u64field(p,"NextSessionLow")?;let next_high=u64field(p,"NextSessionHigh")?;
        let sequence=u64field(p,"LastAcknowledgedSequence")?;let ticks=i64field(p,"AcknowledgedTicks")?;let next_ticks=i64field(p,"NextTicks")?;
        let date=number::<u32>(p,"NextDate")?;
        if old_low!=self.session_low||old_high!=self.session_high||(next_low==old_low&&next_high==old_high)||(next_low==0&&next_high==0)||date<=self.date||next_ticks!=ticks{return Err("REPLAY.PROCESS.SESSION_HANDOFF_IDENTITY_INVALID".into());}
        check(abi::ifm_market_data_replay_handoff_ready_v1(self.epoch,self.low,self.high,sequence,ticks))?;
        let contracts=p["Contracts"].as_array().filter(|v|!v.is_empty()&&v.len()<=16).ok_or("REPLAY.PROCESS.SESSION_CONTRACT_BOUND")?;
        let sources=p["Sources"].as_array().filter(|v|!v.is_empty()&&v.len()<=128).ok_or("REPLAY.PROCESS.SESSION_SOURCE_BOUND")?;
        let config=abi::Configuration{size:48,date,utc_ticks:next_ticks,generation_low:self.low,generation_high:self.high,capacity:2048,lane:self.lane,reserved:0};let mut candidate=0;
        // SAFETY: Initialized aligned local configuration and exclusive output; no caller storage is retained.
        check(unsafe{abi::ifm_market_data_replay_create_v1(&config,&mut candidate)})?;
        let prepared=(||->Result<(),String>{
            check(abi::ifm_market_data_replay_session_bind_v1(candidate,self.low,self.high,next_low,next_high))?;
            let mut registered=std::collections::BTreeSet::new();
            for contract in contracts{let id=number::<u32>(contract,"Instrument")?;if !registered.insert(id){return Err("REPLAY.PROCESS.SESSION_CONTRACT_DUPLICATE".into());}let name=text(contract,"Contract")?;if name.is_empty()||name.len()>256{return Err("REPLAY.PROCESS.SESSION_CONTRACT_INVALID".into());}
                // SAFETY: Bounded UTF-8 string remains valid for this synchronous copy-only call.
                check(unsafe{abi::ifm_market_data_replay_register_v1(candidate,self.low,self.high,id,number(contract,"Publisher")?,i64field(contract,"TickNanounits")?,u32::from(contract["SessionVwap"]==true),name.as_ptr(),name.len() as u32)})?;}
            let mut registered=std::collections::BTreeSet::new();for source in sources{let id=number::<u32>(source,"Source")?;if !registered.insert(id){return Err("REPLAY.PROCESS.SESSION_SOURCE_DUPLICATE".into());}let ids=source["Instruments"].as_array().filter(|v|!v.is_empty()&&v.len()<=16).ok_or("REPLAY.PROCESS.SESSION_SOURCE_INVALID")?.iter().map(|v|v.as_u64().and_then(|v|u32::try_from(v).ok()).ok_or("REPLAY.PROCESS.SESSION_SOURCE_INVALID")).collect::<Result<Vec<_>,_>>()?;
                // SAFETY: Nonempty bounded aligned owned integer slice remains live through the synchronous copy.
                check(unsafe{abi::ifm_market_data_replay_source_v1(candidate,self.low,self.high,id,ids.as_ptr(),ids.len() as u32)})?;}
            Ok(())})();
        if let Err(error)=prepared{let _=abi::ifm_market_data_replay_release_v1(candidate,self.low,self.high);return Err(error);}
        let readers=std::mem::take(&mut self.readers);let joined=readers.len();for(_,reader)in readers{reader.stop.cancel();drop(reader.rows);if reader.task.await.is_err(){let _=abi::ifm_market_data_replay_release_v1(candidate,self.low,self.high);return Err("REPLAY.PROCESS.SESSION_READER_JOIN_FAILED".into());}}
        check(abi::ifm_market_data_replay_release_v1(self.epoch,self.low,self.high))?;self.epoch=candidate;self.date=date;self.session_low=next_low;self.session_high=next_high;
        Ok(json!({"SessionLow":next_low,"SessionHigh":next_high,"Date":date,"UtcTicks":next_ticks,"PreviousLastAcknowledgedSequence":sequence,"ClosedReaders":joined,"ReadersJoined":true,"WarmupComplete":false}))
    }
    async fn open(&mut self,p:&Value)->Result<Value,String>{
        let window=ArchiveWindow::parse(p)?;
        let expected_schema=window.map_or(2,ArchiveWindow::schema);
        let id=u64field(p,"Reader")?; if self.readers.len()>=4||self.readers.contains_key(&id)||id==0{return Err("REPLAY.PROCESS.READER_BOUND".into());}
        let path=std::path::Path::new(text(p,"Path")?); if !path.is_absolute()||path.to_string_lossy().starts_with("\\\\"){return Err("REPLAY.PROCESS.LOCAL_FILE_REQUIRED".into());}
        let mut options=std::fs::OpenOptions::new(); options.read(true);
        #[cfg(windows)] {use std::os::windows::fs::OpenOptionsExt; options.share_mode(1);}
        let file=options.open(path).map_err(|_|"REPLAY.PROCESS.ARCHIVE_OPEN_FAILED")?;
        if file.metadata().map_err(|_|"REPLAY.PROCESS.ARCHIVE_METADATA_FAILED")?.len()!=u64field(p,"Length")?{return Err("REPLAY.PROCESS.ARCHIVE_LENGTH_CHANGED".into());}
        let mut file=tokio::fs::File::from_std(file); let mut hash=Sha256::new(); let mut buffer=vec![0;65536];
        loop {let count=file.read(&mut buffer).await.map_err(|_|"REPLAY.PROCESS.ARCHIVE_READ_FAILED")?;if count==0{break}hash.update(&buffer[..count]);}
        let actual=format!("{:x}",hash.finalize()); if actual!=text(p,"Sha256")?{return Err("REPLAY.PROCESS.ARCHIVE_HASH_CHANGED".into());}
        file.rewind().await.map_err(|_|"REPLAY.PROCESS.ARCHIVE_SEEK_FAILED")?;
        let dataset=text(p,"Dataset")?.to_owned(); if !matches!(dataset.as_str(),"GLBX.MDP3"|"XCBF.PITCH"){return Err("REPLAY.PROCESS.DATASET_UNSUPPORTED".into());}
        let source=number::<u32>(p,"Source")?; let ms=u64field(p,"BudgetMs")?;if source==0||ms==0||ms>1_800_000{return Err("REPLAY.PROCESS.READER_BUDGET_INVALID".into());}
        let (sender,rows)=mpsc::channel(64); let stop=CancellationToken::new();let token=stop.clone();
        let task=tokio::spawn(async move {
            let result=ifm_market_data_native::historical::replay::read_mbp_schema_io_budget(file,&dataset,expected_schema,&token,Duration::from_millis(ms),move|frame|{
                let sender=sender.clone();
                let decision=window.map_or(Ok(WindowDecision::Emit),|window|window.classify(&frame));
                async move {match decision? {
                    WindowDecision::Skip=>Ok(()),
                    WindowDecision::End=>Err(archive_window::WINDOW_END.to_owned()),
                    WindowDecision::Emit=>sender.send(abi::Frame::from_archive(frame,source)).await.map_err(|_|"REPLAY.PROCESS.READER_CLOSED".to_owned()),
                }}
            }).await;
            archive_window::complete(result)
        });
        self.readers.insert(id,Reader{rows,task,stop});Ok(Value::Null)
    }
    async fn shutdown(&mut self)->Result<(),String>{for (_,reader) in std::mem::take(&mut self.readers){reader.stop.cancel();drop(reader.rows);let _=reader.task.await.map_err(|_|"REPLAY.PROCESS.READER_TASK_FAILED")?;}if self.epoch!=0{check(abi::ifm_market_data_replay_release_v1(self.epoch,self.low,self.high))?;self.epoch=0;}Ok(())}
}
fn text<'a>(v:&'a Value,key:&str)->Result<&'a str,String>{v[key].as_str().filter(|s|s.len()<=262144).ok_or_else(||"REPLAY.PROCESS.TEXT_INVALID".into())}
fn u64field(v:&Value,key:&str)->Result<u64,String>{v[key].as_u64().ok_or_else(||"REPLAY.PROCESS.INTEGER_INVALID".into())}
fn i64field(v:&Value,key:&str)->Result<i64,String>{v[key].as_i64().ok_or_else(||"REPLAY.PROCESS.INTEGER_INVALID".into())}
fn number<T:TryFrom<u64>>(v:&Value,key:&str)->Result<T,String>{T::try_from(u64field(v,key)?).map_err(|_|"REPLAY.PROCESS.INTEGER_INVALID".into())}
fn check(code:i32)->Result<(),String>{if code==0{Ok(())}else{Err(format!("REPLAY.PROCESS.NATIVE_REJECTED_{code}"))}}
// Explicit little-endian encoders avoid transmitting struct padding or process memory.
fn encode_publication(p:&NativePublication,out:&mut Vec<u8>){let s=&p.source;for n in [s.size,s.lane,s.kind,s.instrument]{out.extend(n.to_le_bytes());}for n in [s.generation_low,s.generation_high]{out.extend(n.to_le_bytes());}for n in s.fields{out.extend(n.to_le_bytes());}for n in [p.size,p.flags,p.update,p.reserved]{out.extend(n.to_le_bytes());}for n in p.fields{out.extend(n.to_le_bytes());}}
fn encode_result(r:&abi::ResultFrame)->Vec<u8>{let mut out=Vec::with_capacity(1336);out.extend(r.size.to_le_bytes());out.extend(r.count.to_le_bytes());out.extend(r.sequence.to_le_bytes());out.extend(r.already_committed.to_le_bytes());out.extend(r.reserved.to_le_bytes());for p in &r.publications{encode_publication(p,&mut out);}out}
fn encode_frame(f:&abi::Frame,out:&mut Vec<u8>){for n in [f.size,f.source]{out.extend(n.to_le_bytes());}for n in [f.sequence,f.ordinal]{out.extend(n.to_le_bytes());}for n in [f.available_ns,f.event_ns,f.receive_ns]{out.extend(n.to_le_bytes());}for n in [f.generation_low,f.generation_high]{out.extend(n.to_le_bytes());}for n in [f.instrument,f.provider_sequence]{out.extend(n.to_le_bytes());}for n in [f.publisher,f.schema]{out.extend(n.to_le_bytes());}out.extend([f.flags,f.presence,f.warmup,f.trade_flags]);for n in [f.bid,f.ask,f.price]{out.extend(n.to_le_bytes());}for n in [f.bid_size,f.ask_size,f.bid_count,f.ask_count,f.trade_size]{out.extend(n.to_le_bytes());}out.extend(f.delta_ns.to_le_bytes());out.extend([f.action,f.side,f.dbn_flags,f.depth]);out.extend(f.reserved_tail.to_le_bytes());}
fn read_line(input:&mut impl BufRead)->std::io::Result<Option<Vec<u8>>>{let mut out=Vec::new();loop{let part=input.fill_buf()?;if part.is_empty(){return if out.is_empty(){Ok(None)}else{Err(std::io::Error::other("Truncated command"))};}let count=part.iter().position(|v|*v==b'\n').map(|n|n+1).unwrap_or(part.len());if out.len()+count>MAXIMUM{return Err(std::io::Error::other("Command bound"));}let done=part[count-1]==b'\n';out.extend_from_slice(&part[..count]);input.consume(count);if done{return Ok(Some(out));}}}
fn main(){if std::env::args().collect::<Vec<_>>()!=[std::env::args().next().unwrap_or_default(),"--backtesting-file-replay".into()]{std::process::exit(2);}assert!(cfg!(target_endian="little"));assert_eq!(std::mem::size_of::<abi::Frame>(),136);let runtime=tokio::runtime::Builder::new_multi_thread().worker_threads(2).enable_all().build().expect("offline runtime");let mut server=Server::new();let stdin=std::io::stdin();let mut input=stdin.lock();let stdout=std::io::stdout();let mut output=stdout.lock();while let Ok(Some(bytes))=read_line(&mut input){let request:Value=match serde_json::from_slice(&bytes){Ok(v)=>v,Err(_)=>break};let result=runtime.block_on(server.handle(&request));let response=json!({"Version":1,"RunId":server.run,"GenerationLow":server.low,"GenerationHigh":server.high,"SessionLow":server.session_low,"SessionHigh":server.session_high,"Operation":request["Operation"],"Payload":result.as_ref().ok(),"Error":result.err()});let bytes=serde_json::to_vec(&response).expect("bounded response");if bytes.len()>MAXIMUM||output.write_all(&bytes).and_then(|_|output.write_all(b"\n")).and_then(|_|output.flush()).is_err(){break;}if request["Kind"]=="Release"{break;}}let _=runtime.block_on(server.shutdown());}

#[cfg(test)] mod tests {use super::*;#[test]fn encoding_is_exact_and_bounded(){let f=abi::Frame::default();let mut b=Vec::new();encode_frame(&f,&mut b);assert_eq!(b.len(),136);let p=NativePublication{source:Default::default(),size:656,flags:0,update:0,reserved:0,fields:[0;64]};let r=abi::ResultFrame{size:1336,count:0,sequence:1,already_committed:0,reserved:0,publications:[p;2]};assert_eq!(encode_result(&r).len(),1336);}#[test]fn input_cannot_allocate_beyond_bound(){let mut input=std::io::Cursor::new(vec![b'x';MAXIMUM+1]);assert!(read_line(&mut input).is_err());}}
