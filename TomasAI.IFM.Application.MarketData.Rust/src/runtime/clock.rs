//! Explicit application-supplied business time, independent of recovery timers.
//! No local date, time zone, SystemTime or ValueDate inference occurs here.
use std::{sync::RwLock, time::Instant};
const MIN: i64 = -621355968000000000;
const MAX: i64 = 2534023007999999999;
/// Invalid timestamp or interrupted clock-writer invariant.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Failure {
    /// The source is outside the existing DateTimeOffset UTC range.
    OutOfRange,
    /// A previous panic interrupted the short clock update.
    InterruptedWriter,
}

#[cfg(test)]
mod controlled_schedule_tests{
    use super::*;
    use std::sync::Arc;
    use tokio_util::sync::CancellationToken;
    #[tokio::test]
    async fn controlled_deadline_waits_for_business_time_not_wall_time(){
        let clock=Arc::new(Clock::new(100,false).unwrap());let token=CancellationToken::new();
        let source=clock.clone();let stop=token.clone();
        let task=tokio::spawn(async move{source.controlled_deadline(200,&stop).await});
        tokio::time::sleep(std::time::Duration::from_millis(20)).await;assert!(!task.is_finished());
        clock.update(199,false).unwrap();tokio::task::yield_now().await;assert!(!task.is_finished());
        clock.update(200,false).unwrap();assert_eq!(task.await.unwrap(),Ok(()));
    }
    #[tokio::test]
    async fn controlled_deadline_cancellation_joins_without_advancing_time(){
        let clock=Arc::new(Clock::new(100,false).unwrap());let token=CancellationToken::new();
        let source=clock.clone();let stop=token.clone();let task=tokio::spawn(async move{source.controlled_deadline(200,&stop).await});
        token.cancel();assert_eq!(task.await.unwrap(),Err("Controlled pricing cancelled"));assert_eq!(clock.utc_ticks().unwrap(),100);
    }
    #[tokio::test]
    async fn controlled_deadline_refuses_switch_to_advancing_owner(){
        let clock=Clock::new(100,true).unwrap();
        assert_eq!(clock.controlled_deadline(200,&CancellationToken::new()).await,Err("Controlled pricing owner clock mode changed"));
    }
}
struct State {
    ticks: i64,
    anchor: Option<Instant>,
}
/// A captured UTC anchor, or an explicitly controlled source. The application can
/// replace either mode without changing business dates inside dataset owners.
pub struct Clock {
    state: RwLock<State>,
    changes: tokio::sync::watch::Sender<u64>,
}
impl Clock {
    /// Whether this owner extrapolates elapsed time. Controlled owners require explicit logical scheduling.
    pub fn advancing(&self) -> Result<bool, Failure> {
        Ok(self.state.read().map_err(|_|Failure::InterruptedWriter)?.anchor.is_some())
    }
    /// Waits for an explicit logical deadline without running a physical business timer.
    pub async fn controlled_deadline(&self, deadline:i64, token:&tokio_util::sync::CancellationToken)->Result<(), &'static str>{
        let mut changes=self.changes();
        let start=self.utc_ticks().map_err(|_|"API clock writer failed")?;
        loop{
            if self.advancing().map_err(|_|"API clock writer failed")?{return Err("Controlled pricing owner clock mode changed");}
            let now=self.utc_ticks().map_err(|_|"API clock writer failed")?;
            if now<start{return Err("Controlled pricing owner requires replacement after seek");}
            if now>=deadline{return Ok(());}
            tokio::select!{biased;()=token.cancelled()=>return Err("Controlled pricing cancelled"),
                changed=changes.changed()=>{changed.map_err(|_|"API clock observation closed")?;}}
        }
    }
    pub(crate) fn checkpoint(&self)->Result<rmpv::Value,String>{
        let state=self.state.read().map_err(|_|"Checkpoint clock owner interrupted")?;
        let elapsed=i64::try_from(state.anchor.map_or(0,|anchor|anchor.elapsed().as_nanos()/100)).map_err(|_|"Checkpoint clock elapsed overflow")?;
        let ticks=state.ticks.checked_add(elapsed).filter(|value|(MIN..=MAX).contains(value)).ok_or("Checkpoint clock out of range")?;
        Ok(rmpv::Value::Array(vec![1.into(),ticks.into(),state.anchor.is_some().into(),(*self.changes.borrow()).into()]))
    }
    pub(crate) fn restore_checkpoint_controlled(&self,value:&rmpv::Value)->Result<(),String>{
        let f=crate::checkpoint::fields(value,4)?;if crate::checkpoint::unsigned(&f[0])?!=1{return Err("Unknown checkpoint clock".into());}
        let ticks=crate::checkpoint::number(&f[1])?;crate::checkpoint::boolean(&f[2])?;let version=crate::checkpoint::unsigned(&f[3])?;
        if !(MIN..=MAX).contains(&ticks){return Err("Checkpoint original clock out of range".into());}
        *self.state.write().map_err(|_|"Checkpoint clock owner interrupted")?=State{ticks,anchor:None};self.changes.send_replace(version);Ok(())
    }
    /// Captures API UTC ticks since Unix epoch. Advancing mode extrapolates only
    /// elapsed time; controlled mode changes solely through explicit update calls.
    pub fn new(ticks: i64, advancing: bool) -> Result<Self, Failure> {
        if !(MIN..=MAX).contains(&ticks) {
            return Err(Failure::OutOfRange);
        }
        Ok(Self {
            changes: tokio::sync::watch::channel(0).0,
            state: RwLock::new(State {
                ticks,
                anchor: advancing.then(Instant::now),
            }),
        })
    }
    /// Replaces the API anchor, including deliberate simulated-clock movements.
    /// Callers reset active epochs when a replay seek invalidates source ordering.
    pub fn update(&self, ticks: i64, advancing: bool) -> Result<(), Failure> {
        let _checkpoint=crate::checkpoint::transaction().map_err(|_|Failure::InterruptedWriter)?;
        if !(MIN..=MAX).contains(&ticks) {
            return Err(Failure::OutOfRange);
        }
        *self.state.write().map_err(|_| Failure::InterruptedWriter)? = State {
            ticks,
            anchor: advancing.then(Instant::now),
        };
        self.changes
            .send_modify(|version| *version = version.saturating_add(1));
        Ok(())
    }
    /// Observes explicit API clock updates without a polling loop.
    pub fn changes(&self) -> tokio::sync::watch::Receiver<u64> {
        self.changes.subscribe()
    }
    /// Reads an exact controlled timestamp or its advancing elapsed-time value.
    /// Overflow is explicit; the clock never clamps to a plausible-looking date.
    pub fn utc_ticks(&self) -> Result<i64, Failure> {
        let state = self.state.read().map_err(|_| Failure::InterruptedWriter)?;
        let elapsed = state.anchor.map_or(0, |a| a.elapsed().as_nanos() / 100);
        let elapsed = i64::try_from(elapsed).map_err(|_| Failure::OutOfRange)?;
        state
            .ticks
            .checked_add(elapsed)
            .filter(|v| (MIN..=MAX).contains(v))
            .ok_or(Failure::OutOfRange)
    }
}
