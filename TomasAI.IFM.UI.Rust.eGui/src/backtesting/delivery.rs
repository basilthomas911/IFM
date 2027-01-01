//! Bounded nonblocking display delivery. The observer never waits for a UI
//! acknowledgement, and commands cannot accelerate its physical poll cadence.
use super::Publication;
use std::{collections::VecDeque,sync::mpsc,time::{Duration,Instant}};
pub const POLL_INTERVAL:Duration=Duration::from_secs(1);
pub const DISPLAY_QUEUE_CAPACITY:usize=1;
pub const DISPLAY_FLUSH_INTERVAL:Duration=Duration::from_millis(16);
pub struct PollCadence {next:Instant}
impl PollCadence {
    pub fn new(now:Instant)->Self {Self{next:now}}
    pub fn remaining(&self,now:Instant)->Duration {self.next.saturating_duration_since(now)}
    pub fn take(&mut self,now:Instant)->bool {
        if now<self.next{return false;}self.next=now+POLL_INTERVAL;true
    }
}
pub struct NonblockingPublications {sender:mpsc::SyncSender<Publication>,pending:VecDeque<Publication>}
impl NonblockingPublications {
    pub fn new(sender:mpsc::SyncSender<Publication>)->Self {Self{sender,pending:VecDeque::with_capacity(16)}}
    pub fn flush(&mut self)->Result<(),()> {
        while let Some(value)=self.pending.pop_front(){match self.sender.try_send(value){
            Ok(())=>{},Err(mpsc::TrySendError::Full(value))=>{self.pending.push_front(value);break;},Err(mpsc::TrySendError::Disconnected(_))=>return Err(())}}
        Ok(())
    }
    pub fn send(&mut self,value:Publication)->Result<(),()> {
        self.flush()?;
        let category=key(&value);
        if let Some(index)=self.pending.iter().position(|old|key(old)==category){self.pending.remove(index);}
        match self.sender.try_send(value){
            Ok(())=>Ok(()),Err(mpsc::TrySendError::Disconnected(_))=>Err(()),Err(mpsc::TrySendError::Full(value))=>{
                // One pending user operation at a time is enforced by Workspace.
                // Snapshot categories each retain only their newest publication.
                if self.pending.len()>=16 {return Err(());}self.pending.push_back(value);Ok(())}}
    }
    pub fn pending_count(&self)->usize {self.pending.len()}
}
fn key(value:&Publication)->u8 {match value {
    Publication::Status(..)=>0,Publication::Inputs(..)=>1,Publication::Outcome(..)=>2,
    Publication::Output(..)=>3,Publication::Resident(..)=>10,Publication::ResidentDetail(..)=>13,Publication::FinancialEvidence(..)=>14,Publication::SaveOutcome(..)=>2,Publication::SavedResult(..)=>15,Publication::EditorCatalog(..)=>11,Publication::EditorOutcome(..)=>12,Publication::Readonly(..)=>4,Publication::ProjectionError(failure)=>match failure.source {super::ProjectionSource::ControllerOutput=>5,super::ProjectionSource::LiveWorker=>9},Publication::Error(..)=>6,Publication::Charts(..)=>7,Publication::ChartError(..)=>8,
}}
