using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
/// <summary>Capture actual execution/source cut before persistence; publish it only after
/// normal durable commit. The quote identity authenticates liquidity, not execution time.</summary>
public sealed class BacktestingPreparedRamExecutionTracker : IEmulatorObservationCommitTracker
{
 readonly EsDailyRamSource source;readonly ReplayTimeProvider clock;readonly Action changed;
 readonly (long Sequence,long Epoch)[] quotes;readonly HashSet<Guid> pending=[];readonly object sync=new();
 public BacktestingPreparedRamExecutionTracker(EsDailyRamSource source,ReplayTimeProvider clock,int maximumQuotes,Action changed)
 {
  ArgumentNullException.ThrowIfNull(source);ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(changed);
  if(source.Identity.Kind!=EsDailyRamSourceKind.PreparedHistorical||source.Identity.RunId!=clock.Identity.RunId||maximumQuotes is <1 or >1000000)
   throw new ArgumentException("Exact prepared source and bounded quote mapping required.");
  this.source=source;this.clock=clock;this.changed=changed;quotes=new(long,long)[Math.Min(maximumQuotes,source.Capacity)];
 }
 public void RecordQuote(long sequence,long epoch)
 {
  if(sequence<=0||epoch!=clock.Identity.Generation)throw new InvalidDataException("BACKTEST.RAM_SOURCE.QUOTE_SCOPE");
  lock(sync)quotes[(int)(sequence%quotes.Length)]=(sequence,epoch);
 }
 public void VerifyOwner(IBacktestingEmulatorClock expected,string accountAlias)
 {
  if(expected.RunId!=clock.Identity.RunId||expected.RunGeneration!=clock.Identity.Generation||
     expected.IsolationScope!=clock.ClockDomainId||string.IsNullOrWhiteSpace(accountAlias))
   throw new InvalidOperationException("BACKTEST.RAM_SOURCE.EXECUTION_OWNER_MISMATCH");
 }
 public IEmulatorObservationCommit? Prepare(IReadOnlyList<FrameworkBrokerObservation> facts,long generation,long revision)
 {
  ArgumentNullException.ThrowIfNull(facts);if(facts.Count==0)return null;
  var cuts=new List<(Guid Decision,Guid Execution,long Sequence,long Ns)>();
  lock(sync){foreach(var fact in facts){
   if(fact.Kind!=FrameworkObservationKind.Execution||!source.TryResolveBrokerOperation(fact.OperationId,out var decision))continue;
   if(fact.ContractId!=source.Identity.Session.Contract||fact.ObservationId==Guid.Empty||fact.SourceSequence<=0||
      quotes[(int)(fact.SourceSequence%quotes.Length)]!=(fact.SourceSequence,fact.SourceEpoch)||fact.OccurredAtUtc!=clock.GetUtcNow().UtcDateTime)
    throw new InvalidDataException("BACKTEST.RAM_SOURCE.ACTUAL_EXECUTION_QUOTE_MAPPING_REQUIRED");
   var current=source.Current;var ns=checked((fact.OccurredAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100);
   if(current is not null&&current.Frame.EventNs>ns)throw new InvalidDataException("BACKTEST.RAM_SOURCE.EXECUTION_CUT_AMBIGUOUS");
   cuts.Add((decision,fact.ObservationId,current?.Sequence??0,ns));
  }}
  return new Commit(this,cuts.ToArray());
 }
 public void SourceAdvanced()
 {
  var ready=false;
  lock(sync){foreach(var id in pending.ToArray())if(!source.IsPendingExecution(id)){pending.Remove(id);ready=true;}}
  if(ready)changed();
 }
 sealed class Commit(BacktestingPreparedRamExecutionTracker owner,(Guid Decision,Guid Execution,long Sequence,long Ns)[] cuts):IEmulatorObservationCommit
 {
  bool committed,rejected;
  public void ConfirmCommitted()
  {
   lock(owner.sync){
    if(rejected)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.EXECUTION_COMMIT_REJECTED");if(committed)return;committed=true;
    foreach(var cut in cuts){
     owner.source.RecordPendingExecutionCut(cut.Decision,cut.Execution,cut.Sequence,cut.Ns);
     if(owner.source.IsPendingExecution(cut.Execution))owner.pending.Add(cut.Execution);
    }
   }
   owner.changed();
  }
  public void ConfirmNotCommitted(){lock(owner.sync){if(committed)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.EXECUTION_ALREADY_COMMITTED");rejected=true;}}
 }
}
