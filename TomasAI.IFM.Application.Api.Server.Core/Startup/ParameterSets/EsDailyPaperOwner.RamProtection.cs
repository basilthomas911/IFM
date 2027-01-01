using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyPaperOwner
{
 internal sealed record RamProtectionScope(EsDailySessionEntityId Session,Guid GrantId,Guid OwnerGeneration,EsDailyRamSource Source);
 internal RamProtectionScope? RamProtection(IEsDailySnapshotFiniteTimerLease timer)
 {
  var active=running;
  return active is not null&&replay?.RamSource is{} source&&source.Identity.Session==active.Id&&Ready&&
   Volatile.Read(ref snapshotMonitorInstalled)==1&&ReferenceEquals(clock,timer.Clock)&&ReferenceEquals(replay.Scheduler,timer.Scheduler)
   ?new(active.Id,active.Grant.GrantId,active.Grant.OwnerGeneration,source):null;
 }
 internal void RequireRamProtection(RamProtectionScope scope,IEsDailySnapshotFiniteTimerLease timer)
 {timer.RequireCurrent();if(RamProtection(timer)!=scope)throw new InvalidOperationException("ES_DAILY.RAM_PROTECTION.OWNER_CHANGED");}
}
/// <summary>Actual RAM/timer/financial admission; no SQL journal receipt is manufactured.</summary>
public sealed class RamEsDailySnapshotProtectionAdmission(EsDailyRamSource source,EsDailyPaperOwner paper,
 Func<CancellationToken,ValueTask<IEsDailySnapshotFiniteTimerLease?>> acquireTimer):IEsDailySnapshotProtectionAdmission
{
 public async ValueTask<EsDailySnapshotProtectionAdmission> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
 {
  EsDailySnapshotRiskInputCodec.Validate(input);token.ThrowIfCancellationRequested();
  var timer=await acquireTimer(token).ConfigureAwait(false);if(timer is null)return new(false,"RamFiniteClockUnavailable",null);
  try
  {
   var scope=paper.RamProtection(timer);if(scope is null||!ReferenceEquals(scope.Source,source))return new(false,"RamFinancialOwnerUnavailable",null);
   paper.RequireRamProtection(scope,timer);var cut=input.Snapshot.ObservationCut.Value;
   if(cut?.SourceEpoch.Value!=source.Identity.SourceEpoch.ToString()||cut.SourceOrdinal.Value?.NumericType!=EsDailyNumericType.Int64||
    !long.TryParse(cut.SourceOrdinal.Value.ExactText,NumberStyles.None,CultureInfo.InvariantCulture,out var sequence)||!long.TryParse(cut.ExchangeEventNs.Value?.ExactText,NumberStyles.None,CultureInfo.InvariantCulture,out var eventNs)||!source.TryGetCalculation(sequence,eventNs,out var signal)||
    signal is null||signal.Frame.EventNs.ToString(CultureInfo.InvariantCulture)!=cut.ExchangeEventNs.Value?.ExactText||signal.Frame.SourceUnqualified)
    return new(false,"RamAuthenticSignalUnavailable",null);
   var candidate=EsDailyComposedCandidateCodec.Read(input.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
   if(EsDailyExitPolicyVersions.IsMorningBullDual(candidate.ExitPolicyVersion)&&signal.Frame.TrendExtremeCoverage!=(source.Identity.Kind==EsDailyRamSourceKind.PreparedHistorical?EsDailyExitPolicyVersions.CompletePreparedTrendExtremeCoverage:EsDailyExitPolicyVersions.CompleteTrendExtremeCoverage))
    return new(false,"RamSelectedExitCoverageUnavailable",null);
   var proof=new EsDailySnapshotProtectionProof(input.EvaluationId,input.Snapshot.SnapshotHash!,timer.ClockDomain,null,
    timer.MaximumRegistrations,timer.MaximumCallbacksPerAdvance,scope.GrantId,scope.OwnerGeneration){Schema="EsDailySnapshotProtectionProof.Ram.v2",RamSignal=signal};
   // Complete fallible input validation before retaining a never-dispatched opening.
   EsDailySnapshotRiskInputCodec.Validate(input with{Protection=proof});
   source.ArmOpening(input.TechnicalDecisionId);
   var lease=new Lease(paper,scope,timer,proof);timer=null;return new(true,"RamSourceAndOwnedProtectionReady",lease);
  }
  finally{timer?.Dispose();}
 }
 sealed class Lease(EsDailyPaperOwner paper,EsDailyPaperOwner.RamProtectionScope scope,IEsDailySnapshotFiniteTimerLease timer,EsDailySnapshotProtectionProof proof):IEsDailySnapshotProtectionLease
 {
  bool disposed;public EsDailySnapshotProtectionProof Proof=>proof;
  public void RequireCurrent(EsDailySnapshotRiskInputEnvelope input)
  {ObjectDisposedException.ThrowIf(disposed,this);if(input.EvaluationId!=proof.EvaluationId||input.Snapshot.SnapshotHash!=proof.SnapshotHash)throw new InvalidDataException("RAM protection input changed.");paper.RequireRamProtection(scope,timer);}
  public void Dispose(){if(disposed)return;disposed=true;timer.Dispose();}
 }
}
