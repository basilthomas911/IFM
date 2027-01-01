//! Optional offline child-only wire reduction. The shared decoder still owns
//! metadata validation, original ordinals and monotonic causal availability.
use ifm_market_data_native::historical::{Failure, Summary, replay::Frame};
use serde_json::Value;

pub const WINDOW_END: &str = "REPLAY.PROCESS.ARCHIVE_WINDOW_END";
const INVALID: &str = "REPLAY.PROCESS.ARCHIVE_WINDOW_INVALID";
const MAPPING: &str = "REPLAY.PROCESS.ARCHIVE_WINDOW_MAPPING_CHANGED";
const FIELDS: [&str; 5] = ["FromAvailableNs", "ToAvailableNsExclusive", "ExpectedInstrument", "ExpectedPublisher", "ExpectedSchema"];

#[derive(Clone, Copy, Debug)]
pub struct ArchiveWindow { from: i64, to: i64, instrument: u32, publisher: u16, schema: u16 }
#[derive(Debug, PartialEq, Eq)]
pub enum WindowDecision { Skip, Emit, End }

impl ArchiveWindow {
    pub fn schema(self) -> u16 { self.schema }
    pub fn parse(payload: &Value) -> Result<Option<Self>, String> {
        if !FIELDS.iter().any(|key| payload.get(key).is_some()) { return Ok(None); }
        let integer=|key: &str|payload[key].as_u64().ok_or_else(||INVALID.to_owned());
        let from=payload[FIELDS[0]].as_i64().ok_or(INVALID)?;
        let to=payload[FIELDS[1]].as_i64().ok_or(INVALID)?;
        let instrument=u32::try_from(integer(FIELDS[2])?).map_err(|_|INVALID)?;
        let publisher=u16::try_from(integer(FIELDS[3])?).map_err(|_|INVALID)?;
        let schema=u16::try_from(integer(FIELDS[4])?).map_err(|_|INVALID)?;
        if from<=0 || to<=from || instrument==0 || publisher==0 || !matches!(schema,4|1|2) {return Err(INVALID.into());}
        Ok(Some(Self {from,to,instrument,publisher,schema}))
    }
    pub fn classify(self, frame: &Frame) -> Result<WindowDecision,String> {
        let header=&frame.quote.header;
        // Validate even discarded prefix and the first excluded suffix record.
        // Never let selecting a range conceal a foreign mapping/schema.
        if header.instrument!=self.instrument || header.publisher!=self.publisher || header.schema!=self.schema {
            return Err(MAPPING.into());
        }
        Ok(if frame.available_ns<self.from {WindowDecision::Skip}
           else if frame.available_ns>=self.to {WindowDecision::End}
           else {WindowDecision::Emit})
    }
}

pub fn complete(result: Result<Summary,Failure>) -> Result<(),String> {
    match result {
        Ok(_)=>Ok(()),
        // This exact private value can only come from our classified end branch;
        // I/O, cancellation, malformed records and mapping errors remain errors.
        Err(Failure::Processing(code)) if code==WINDOW_END=>Ok(()),
        Err(_)=>Err("REPLAY.PROCESS.ARCHIVE_DECODE_FAILED".into()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ifm_market_data_native::dataset::records::{Header,Quote};
    use serde_json::json;
    fn payload()->Value {json!({"FromAvailableNs":100,"ToAvailableNsExclusive":200,"ExpectedInstrument":42,"ExpectedPublisher":1,"ExpectedSchema":2})}
    fn frame(at:i64)->Frame {Frame {ordinal:27,available_ns:at,quote:Quote {header:Header {instrument:42,publisher:1,flags:0,event_ns:90,received_ns:91,sequence:9,schema:2},bid:10,ask:11,bid_size:1,ask_size:2,bid_count:3,ask_count:4},trade:None,dbn_flags:0}}
    #[test]fn legacy_open_has_no_window(){assert!(ArchiveWindow::parse(&json!({"Reader":1})).unwrap().is_none());}
    #[test]fn range_is_inclusive_start_exclusive_end_without_rewriting_source(){
        let window=ArchiveWindow::parse(&payload()).unwrap().unwrap();
        for (at,expected) in [(99,WindowDecision::Skip),(100,WindowDecision::Emit),(199,WindowDecision::Emit),(200,WindowDecision::End),(201,WindowDecision::End)] {
            let original=frame(at);let before=original;
            assert_eq!(window.classify(&original).unwrap(),expected);assert_eq!(original,before);
            assert_eq!((original.ordinal,original.quote.header.event_ns,original.quote.header.received_ns),(27,90,91));
        }
    }
    #[test]fn every_partial_or_null_range_fails_closed(){
        for key in FIELDS {let mut value=payload();value.as_object_mut().unwrap().remove(key);assert!(ArchiveWindow::parse(&value).is_err());
            let mut value=payload();value[key]=Value::Null;assert!(ArchiveWindow::parse(&value).is_err());}
    }
    #[test]fn invalid_and_overflowing_bounds_or_mapping_fail_closed(){
        for (key,value) in [("FromAvailableNs",json!(0)),("FromAvailableNs",json!(-1)),("ToAvailableNsExclusive",json!(100)),("ToAvailableNsExclusive",json!(u64::MAX)),("ExpectedInstrument",json!(u64::MAX)),("ExpectedInstrument",json!(0)),("ExpectedPublisher",json!(65536)),("ExpectedPublisher",json!(0)),("ExpectedSchema",json!(0)),("ExpectedSchema",json!(3)),("FromAvailableNs",json!("100"))] {
            let mut input=payload();input[key]=value;assert!(ArchiveWindow::parse(&input).is_err(),"{key}");
        }
    }
    #[test]fn foreign_mapping_is_rejected_before_prefix_or_end_discard(){
        let window=ArchiveWindow::parse(&payload()).unwrap().unwrap();
        for at in [99,100,200] {for field in 0..3 {let mut value=frame(at);match field {0=>value.quote.header.instrument+=1,1=>value.quote.header.publisher+=1,_=>value.quote.header.schema+=1};assert_eq!(window.classify(&value).unwrap_err(),MAPPING);}}
    }
    #[test]fn mbp1_window_accepts_only_its_exact_schema_and_preserves_frame(){
        let mut input=payload();input["ExpectedSchema"]=json!(1);let window=ArchiveWindow::parse(&input).unwrap().unwrap();
        let mut value=frame(100);assert_eq!(window.classify(&value).unwrap_err(),MAPPING);
        value.quote.header.schema=1;let original=value;assert_eq!(window.classify(&value).unwrap(),WindowDecision::Emit);assert_eq!(value,original);
    }
    #[test]fn trades_window_accepts_schema_four_without_relabeling_the_frame(){
        let mut input=payload();input["ExpectedSchema"]=json!(4);let window=ArchiveWindow::parse(&input).unwrap().unwrap();
        let mut value=frame(100);value.quote.header.schema=4;let original=value;
        assert_eq!(window.classify(&value).unwrap(),WindowDecision::Emit);assert_eq!(value,original);
    }
    #[test]fn only_private_end_is_success_and_decode_errors_are_not_masked(){
        assert!(complete(Err(Failure::Processing(WINDOW_END.into()))).is_ok());
        for failure in [Failure::Input("bad metadata"),Failure::Provider("truncated".into()),Failure::Processing(MAPPING.into()),Failure::Processing("REPLAY.PROCESS.READER_CLOSED".into()),Failure::Interrupted(ifm_market_data_native::runtime::Interrupted::Cancelled)] {assert!(complete(Err(failure)).is_err());}
    }
}
