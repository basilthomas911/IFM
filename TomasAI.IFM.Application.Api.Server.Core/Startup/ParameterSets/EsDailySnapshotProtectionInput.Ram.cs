using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial record EsDailySnapshotProtectionInput
{
 public EsDailyRamObservation RequireRamSignal()
 {
  var p=Envelope.Protection;
  if(p is not{Schema:"EsDailySnapshotProtectionProof.Ram.v2",Signal:null,RamSignal:{} s}||s.Identity.Session.Contract!=Candidate.Contract||s.Identity.Session.Date!=Date||s.Identity.SourceEpoch.ToString()!=NativeEpoch||s.CalculationSourceOrdinal!=NativeOrdinal||s.Frame.EventNs!=SignalNs)
   throw new InvalidDataException("ES_DAILY.RAM_PROTECTION.SIGNAL_BINDING");
  return s;
 }
 public EsDailyFrozenEntryThresholdExitFacts FreezeRamEntryThreshold(long actualFillNs,Guid executionId)
 {
  var s=RequireRamSignal();
  if(!EsDailyExitPolicyVersions.IsEntryThresholdDual(Candidate.ExitPolicyVersion)||actualFillNs<SignalNs||executionId==Guid.Empty)
   throw new InvalidDataException("ES_DAILY.RAM_PROTECTION.ENTRY_THRESHOLD_VERSION");
  return new(actualFillNs,executionId,Envelope.TechnicalDecisionId,Threshold,EsDailyCalculations.ExecutableTrailDistance(Threshold),Guid.Empty,s.Sequence,SignalNs,Guid.Empty,0,
   Envelope.Snapshot.SnapshotHash??throw new InvalidDataException("Snapshot hash required"),Candidate.DeclaredRoundTripCostUsd??throw new InvalidDataException("Cost required"),
   Candidate.CostModelId??throw new InvalidDataException("Cost model required"),Candidate.CostPriceBasis??throw new InvalidDataException("Cost basis required"))
   {RamSource=new(s.Identity.Kind.ToString(),s.Identity.SourceEpoch,s.Sequence)};
 }
 public EsDailyFillProtectionInput BindRam(EsDailyFrozenFillExitFacts? fillFacts,EsDailyFrozenEntryThresholdExitFacts? entryFacts)
 {
  var s=RequireRamSignal();
  if(EsDailyExitPolicyVersions.IsEntryThresholdDual(Candidate.ExitPolicyVersion))
  {
   var f=entryFacts;
   if(f is null||f.RamSource!=new EsDailyRamEntryThresholdProvenance(s.Identity.Kind.ToString(),s.Identity.SourceEpoch,s.Sequence)||f.JournalEpoch!=Guid.Empty||f.NativeEpoch!=Guid.Empty||f.NativeOrdinal!=0||
    f.DecisionId!=Envelope.TechnicalDecisionId||f.SignalNs!=SignalNs||f.SignalOrdinal!=s.Sequence||f.SnapshotHash!=Envelope.Snapshot.SnapshotHash||
    BitConverter.DoubleToInt64Bits(f.LockedThreshold)!=BitConverter.DoubleToInt64Bits(Threshold)||f.RoundedDistance!=Candidate.TrailDistance||f.RoundTripCostUsd!=Candidate.DeclaredRoundTripCostUsd||f.CostModelId!=Candidate.CostModelId||f.CostPriceBasis!=Candidate.CostPriceBasis)
    throw new InvalidDataException("ES_DAILY.RAM_PROTECTION.FROZEN_ENTRY_CHANGED");
  }
  else if(entryFacts is not null)throw new InvalidDataException("ES_DAILY.RAM_PROTECTION.UNEXPECTED_ENTRY_FACTS");
  if(Candidate.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual ? fillFacts is null||fillFacts.ActualFillNs<SignalNs||fillFacts.RoundTripCostUsd!=Candidate.DeclaredRoundTripCostUsd||fillFacts.CostModelId!=Candidate.CostModelId||fillFacts.CostPriceBasis!=Candidate.CostPriceBasis : fillFacts is not null)
   throw new InvalidDataException("ES_DAILY.RAM_PROTECTION.FILL_FACTS");
  return new(Envelope.TechnicalDecisionId,Policy,Candidate.Contract,Date,s.Identity.SourceEpoch,Candidate.OrderDirection,s.Sequence,SignalNs,Threshold,Candidate.TrailDistance,
   EsDailyExitPolicyVersions.IsMorningBullDual(Candidate.ExitPolicyVersion)?null:Candidate.LogicalTarget,DateTime.UnixEpoch.AddTicks(Candidate.ValidUntilNs/100),FlattenUtc,Candidate.DrawdownUsd,
   Candidate.ProtectionKind==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailySnapshotProtectionKind.FullTTrailNativeUp)
   {ExitPolicyVersion=Candidate.ExitPolicyVersion,FrozenFillExitFacts=fillFacts,FrozenEntryThresholdExitFacts=entryFacts};
 }
}
