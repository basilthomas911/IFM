using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyPaperOwner
{
 internal sealed class RamPosition(EsDailyExecutionProposal proposal,Guid executionId,EsDailyPositionMonitoring state)
 {
  public EsDailyExecutionProposal Proposal{get;}=proposal;
  public Guid ExecutionId{get;}=executionId;
  public EsDailyPositionMonitoring State=state;
  public Task? Close;
  public EsDailyBufferedPositionPolicy? BufferedPolicy;
  public int SignedQuantity;
  public decimal ConfirmedCash;
  public decimal FillPrice;
  public DateTime FlattenUtc;
  public bool BrokerClosePending;
  public long CoverageRevision;
  public long SubmittedAtCoverage;
  public bool ReductionInFlight;
  public int ReductionQuantity;
  public Guid ReductionIntentId;
  public bool RetryPreparation;
  public DateTime RetryAfterUtc;
 }
 public EsDailyPositionMonitoring? ReadRamProtection(){lock(ramMonitorGate)return ramPosition?.State??lastRamProtection;}
 public bool HasRamFinancialWork{get{lock(ramMonitorGate)return ramPosition is not null||Volatile.Read(ref ramFinancialDirty)!=0||replay?.RamSource?.OpeningCount>0;}}
 public void NotifyRamFinancialChange()=>Interlocked.Exchange(ref ramFinancialDirty,1);
 /// <summary>Replay's material boundary only: joins actual close admission/commit, never a future fill.</summary>
 public Task JoinRamCloseAdmissionAsync(CancellationToken token)
 {
  Task? pending;lock(ramMonitorGate)pending=ramPosition?.Close;
  return pending is null?Task.CompletedTask:pending.WaitAsync(token);
 }
 public async Task ReconcileRamFinancialChangesAsync(CancellationToken token)
 {
  if(replay?.RamSource is null)throw new InvalidOperationException("RAM source binding required.");
  if(Volatile.Read(ref ramFinancialDirty)==0||!await ramReconciliation.WaitAsync(0,token).ConfigureAwait(false))return;
  try{if(Interlocked.Exchange(ref ramFinancialDirty,0)!=0)await RunOnceAsync(token).ConfigureAwait(false);}
  catch{NotifyRamFinancialChange();throw;}
  finally{ramReconciliation.Release();}
 }
 public ValueTask ObserveOrderedRamFrameAsync(EsDailyRamObservation observation,CancellationToken materialToken)
 {
  materialToken.ThrowIfCancellationRequested();
  var source=replay?.RamSource??throw new InvalidOperationException("RAM source binding required.");
  try
  {
   source.Publish(observation);
   lock(ramMonitorGate)if(ramPosition is{} position)
   {
    source.Consume(position.Proposal.DecisionId,row=>{if(position.State.ExitReason is null)position.State=EsDailyMonitoring.ObserveOwned(position.State,row.Frame);});
    ApplyRamClock(position);
    StartRamReduction(position,observation,materialToken);
    StartRamClose(position,materialToken);
   }
   return ValueTask.CompletedTask;
  }
  catch(Exception error){Failure=error.Message;workflow.SubmissionRoute=null;throw;}
 }
 public void ObserveRamClock(CancellationToken materialToken)
 {
  lock(ramMonitorGate)if(ramPosition is{} position)
  {ApplyRamClock(position);StartRamClose(position,materialToken);}
 }
 void ApplyRamClock(RamPosition position)
 {
  var now=clock.GetUtcNow().UtcDateTime;
  position.State=EsDailyMonitoring.OnClock(position.State,now);
  if(position.BufferedPolicy is not null && position.State.ExitReason is null && now>=position.FlattenUtc.AddSeconds(-1))
   position.State=position.State with{ExitReason="RISK.SESSION_FLATTEN_RELEASE",ExitOrdinal=null,ExitNs=checked((now.Ticks-DateTime.UnixEpoch.Ticks)*100)};
 }
 void StartRamClose(RamPosition position,CancellationToken materialToken)
 {
  if(position.State.ExitReason is null||running is not{} active||position.BrokerClosePending||position.ReductionInFlight)return;
  if(position.Close is not null&&!(position.Close.IsCompleted&&position.RetryPreparation&&clock.GetUtcNow().UtcDateTime>=position.RetryAfterUtc))return;
  position.RetryPreparation=false;
  position.Close=RunOwnedFinancialCallback(()=>CloseRamAsync(active,position,materialToken));
 }
 async Task CloseRamAsync(Active active,RamPosition position,CancellationToken materialToken)
 {
  try
  {
   using var materialScope=replay!.EnterMaterialScope();
   replayExitReason=position.State.ExitReason;
   var current=replay!.RamSource!.Current;
   var result=await active.Session.SubmitClosingAsync(position.Proposal.DecisionId,position.Proposal.Strategy,
    Math.Max(position.State.LastOrdinal,position.State.ExitOrdinal??0),current?.Frame.Price??position.State.LastPrice,
    position.State.ExitNs is{} exitNs?
     new EsDailyExecutionExitEvidence(position.State.ExitReason!,exitNs,position.State.ExitOrdinal):null).ConfigureAwait(false);
   if(EsDailyClosePreparationRetry.IsKnownNoEffect(result))
   {
    // No financial intent was admitted. Keep the detected stop latched and
    // retry only this local preparation after the normal owner refresh; never retry an unknown broker effect.
    lock(ramMonitorGate){position.RetryPreparation=true;position.RetryAfterUtc=clock.GetUtcNow().UtcDateTime.AddMilliseconds(250);}
    return;
   }
   await active.Session.DrainCommittedAsync(materialToken).ConfigureAwait(false);
   if(result.Outcome is "Rejected" or "Refused" or "Unresolved")throw new InvalidOperationException("ES_DAILY.RAM_CLOSE.RETAINED:"+result.Outcome);
  }
  catch(Exception error){Failure=error.Message;workflow.SubmissionRoute=null;}
  finally{NotifyRamFinancialChange();}
 }
 async Task InitializeRamMonitorAsync(Active active,EsDailyExecutionProposal proposal,BrokerRecoveredSubmission order,BrokerObservation fill,BrokerObservation fee,decimal confirmedCash,CancellationToken token)
 {
  var source=replay!.RamSource!;
  var input=EsDailySnapshotProtectionInput.Read(proposal);input.ValidateActualFill(order.Request,fill,fee);
  var signal=input.RequireRamSignal();
  if(signal.Identity!=source.Identity||input.Envelope.Protection!.GrantId!=active.Grant.GrantId||input.Envelope.Protection.FinancialOwnerGeneration!=active.Grant.OwnerGeneration)
   throw new InvalidDataException("ES_DAILY.RAM_MONITOR.OWNER_BINDING");
  if(!source.TryGetExecutionCut(fill.ObservationId,out var cut)||cut is null)
  {if(source.IsPendingExecution(fill.ObservationId))return;throw new InvalidDataException("ES_DAILY.RAM_MONITOR.EXACT_FILL_CUT_UNKNOWN");}
  var ns=checked((fill.OccurredAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100);
  if(cut.OperationId!=proposal.DecisionId||cut.ExecutionNs!=ns)throw new InvalidDataException("ES_DAILY.RAM_MONITOR.FILL_CUT_CHANGED");
  EsDailyFrozenFillExitFacts? fillFacts=null;
  if(input.Candidate.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual)
  {
   var atr=await services.GetRequiredService<EsDailyIndicatorReceiptReader>().ReadFillAtrAsync(input.Candidate.Contract,input.Date,ns,token).ConfigureAwait(false);
   fillFacts=new(ns,atr,input.Candidate.DeclaredRoundTripCostUsd!.Value,input.Candidate.CostModelId!,input.Candidate.CostPriceBasis!,EsDailyExitPolicyVersions.FillAtrTimeframe);
  }
  var entryFacts=EsDailyExitPolicyVersions.IsEntryThresholdDual(input.Candidate.ExitPolicyVersion)?input.FreezeRamEntryThreshold(ns,fill.ObservationId):null;
  var typed=input.BindRam(fillFacts,entryFacts);
  lock(ramMonitorGate)
  {
   if(ramPosition is{} old)
   {if(old.ExecutionId!=fill.ObservationId||old.Proposal.DecisionId!=proposal.DecisionId)throw new InvalidDataException("ES_DAILY.RAM_MONITOR.POSITION_CONFLICT");return;}
   source.BindFill(proposal.DecisionId,fill.ObservationId,cut.ExecutionSequence,cut.ExecutionNs,cut.FirstEligibleSequence);
   var monitor=EsDailyMonitoring.Start(typed,fill.ObservationId,fill.Price,ns,cut.FirstEligibleSequence,order.Request.MaximumLoss/(50m*Math.Abs(fill.SignedQuantity)),true,order.Request.ValidUntilUtc,(fee.Commission+fee.ModeledExecutionCostUsd)/Math.Abs(fill.SignedQuantity))
    with{SourceAvailabilityBasis=source.Identity.Kind==EsDailyRamSourceKind.PreparedHistorical?EsDailyExitPolicyVersions.PreparedSourceAvailability:null};
   var position=new RamPosition(proposal,fill.ObservationId,monitor){BufferedPolicy=active.Grant.CapitalPolicy is{} capital?new(capital):null,
    SignedQuantity=fill.SignedQuantity,FillPrice=fill.Price,ConfirmedCash=confirmedCash,FlattenUtc=input.FlattenUtc};ramPosition=position;replayExitReason=null;
   source.Consume(proposal.DecisionId,row=>{if(position.State.ExitReason is null)position.State=EsDailyMonitoring.ObserveOwned(position.State,row.Frame);});
   ApplyRamClock(position);StartRamClose(position,token);
  }
 }
 // Filled cash/quantity are refreshed only at material broker boundaries, never by a market tick.
 void UpdateRamFinancialCut(BrokerSubmissionRecovery coverage)
 {
  lock(ramMonitorGate)if(ramPosition is{} p && coverage.CommitRevision>=p.CoverageRevision)
  {
   p.CoverageRevision=coverage.CommitRevision;p.ConfirmedCash=coverage.Account.CashBalance;
   p.SignedQuantity=coverage.Account.Positions.SingleOrDefault()?.SignedQuantity??0;
   p.BrokerClosePending=coverage.Orders.Any(x=>x.Request.IsClosing&&!x.Filled&&!x.Cancelled);
   if(p.ReductionInFlight && p.Close?.IsCompleted==true && coverage.CommitRevision>p.SubmittedAtCoverage &&
      coverage.Orders.Any(x=>x.Request.IsClosing&&x.Request.OperationId==p.ReductionIntentId))
    {p.ReductionInFlight=p.BrokerClosePending;if(!p.ReductionInFlight)p.Close=null;}
  }
 }
 void StartRamReduction(RamPosition p,EsDailyRamObservation row,CancellationToken token)
 {
  if(p.BufferedPolicy is null||running is not{} active||p.SignedQuantity==0)return;
  var equity=p.ConfirmedCash+p.SignedQuantity*(row.Frame.Price-p.FillPrice)*50m;
  var close=p.BufferedPolicy.Observe(equity,Math.Abs(p.SignedQuantity),p.BrokerClosePending||p.ReductionInFlight||p.Close is{IsCompleted:false},row.Sequence,clock.GetUtcNow().UtcDateTime,p.FlattenUtc);
  if(close==0||p.State.ExitReason is not null||p.RetryPreparation&&clock.GetUtcNow().UtcDateTime<p.RetryAfterUtc)return;
  p.RetryPreparation=false;
  var reductionEvidence=p.BufferedPolicy.LatchedReductionEvidence;
  p.ReductionInFlight=true;p.ReductionQuantity=-Math.Sign(p.SignedQuantity)*close;p.SubmittedAtCoverage=p.CoverageRevision;p.ReductionIntentId=Guid.Empty;
  p.Close=RunOwnedFinancialCallback(async()=>{
   try{
    using var scope=replay!.EnterMaterialScope();
    var result=await active.Session.SubmitReductionAsync(p.Proposal.DecisionId,p.Proposal.Strategy,row.Sequence,row.Frame.Price,close,reductionEvidence).ConfigureAwait(false);
    lock(ramMonitorGate)p.ReductionIntentId=result.IntentId;
    if(EsDailyClosePreparationRetry.IsKnownNoEffect(result))
    {lock(ramMonitorGate){p.ReductionInFlight=false;p.RetryPreparation=true;p.RetryAfterUtc=clock.GetUtcNow().UtcDateTime.AddMilliseconds(250);}return;}
    await active.Session.DrainCommittedAsync(token).ConfigureAwait(false);
    if(result.Outcome is "Rejected" or "Refused" or "Unresolved")throw new InvalidOperationException("ES_DAILY.RAM_REDUCTION.RETAINED:"+result.Outcome);
   }catch(Exception e){Failure=e.Message;workflow.SubmissionRoute=null;}
   finally{NotifyRamFinancialChange();}
  });
 }
 void ReleaseRamClosedPosition(Active active,BrokerSubmissionRecovery coverage)
 {
  var source=replay?.RamSource;if(source is null)return;
  var released=false;
  lock(ramMonitorGate)if(ramPosition is{} position&&EsDailyRamPositionClosure.CanRelease(coverage,active.Grant.GrantId,position.Proposal.IntentId,position.Close is null||position.Close.IsCompleted))
  {
   lastRamProtection=position.State;
   source.ReleaseAfterFinancialClosure(position.Proposal.DecisionId);
   openingProposals.TryRemove(position.Proposal.IntentId,out _);
   ramPosition=null;released=true;
  }
  if(released)PublishRamFinancialStateChanged();
 }

}
