using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public sealed record EsDailyRuntimeNativeEntry(long Ordinal,decimal Price,decimal? EntryFraction,decimal? LogicalTarget,int WaveDirection,int OrderDirection);
public sealed record EsDailyRuntimeSelectionPayload(string PolicyId,bool Selected,bool Consumed,long? ValidUntilNs,EsDailyRuntimeNativeEntry? Entry,string OutcomeCode,EsDailyRuntimeSelectionGroup Evidence):IEsDailyRuntimeDecisionPayload;
public sealed record EsDailyRuntimeParticipation(EsDailyRuntimeSnapshotHandle Snapshot,EsDailyParticipation Participation,string ReasonCode,string Explanation,ImmutableArray<EsDailyRuntimeCheck> Checks,ImmutableArray<EsDailyRuntimeDecision> Upstream,EsDailyRuntimeDecision? ExclusionProof,EsDailyRuntimeNativeEntry? NativeEntry=null);
public sealed record EsDailyRuntimeConsumption(EsDailyStrategyCode Strategy,string Disposition,EsDailyRuntimeOpportunityKey Key,Guid ReceiptId,long AvailableNs,EsDailySnapshotCaptureTrigger? OwnerTrigger=null);
public sealed record EsDailyRuntimeSelectionGroup(EsDailyRuntimeGroup Group,ImmutableArray<EsDailyRuntimeParticipation> Assessments,ImmutableArray<EsDailyStrategyCode> Eligible,ImmutableArray<EsDailyStrategyCode> Unknown,EsDailyStrategyCode? ProposedWinner,ImmutableArray<EsDailyRuntimeConsumption> Consumption,ImmutableArray<EsDailyStrategyCode> Selected,string OutcomeCode,long DeadlineNs);
public readonly record struct EsDailyRuntimeOpportunityKey(string Namespace,string Scope,EsDailyStrategyCode Strategy,string Contract,string ValueDate,string Epoch,string Clock,string Direction,long DcOrdinal);
public sealed record EsDailyCandidateValues(string Contract,string ConfigurationHash,int OrderDirection,int MaximumUnits,decimal Multiplier,decimal Tick,decimal SignedLimit,decimal SignedWorst,decimal OneSideEstimatedCost,decimal Notional,decimal PlannedLoss,decimal StressLoss,EsDailySnapshotProtectionKind ProtectionKind,decimal TrailDistance,decimal? DrawdownUsd,decimal? LogicalTarget,decimal? ExecutableTarget,decimal? ActualFillTargetOffset,long ValidUntilNs,string NativeExitRule)
{
 public decimal BrokerLegLimitPrice=>OrderDirection*SignedLimit;
 public string? ExitPolicyVersion{get;init;}
 public decimal? DeclaredRoundTripCostUsd{get;init;}
 public string? CostModelId{get;init;}
 public string? CostPriceBasis{get;init;}
 public static EsDailyCandidateValues FromWire(EsDailyComposedSnapshotCandidate c)=>new(c.Contract,c.ConfigurationHash,c.OrderDirection,c.MaximumUnits,c.Multiplier,c.Tick,c.SignedLimit,c.SignedWorst,c.OneSideEstimatedCost,c.Notional,c.PlannedLoss,c.StressLoss,c.ProtectionKind,c.TrailDistance,c.DrawdownUsd,c.LogicalTarget,c.ExecutableTarget,c.ActualFillTargetOffset,c.ValidUntilNs,c.NativeExitRule){ExitPolicyVersion=c.ExitPolicyVersion,DeclaredRoundTripCostUsd=c.DeclaredRoundTripCostUsd,CostModelId=c.CostModelId,CostPriceBasis=c.CostPriceBasis};
 public EsDailyComposedSnapshotCandidate ToWire(string candidateId,string snapshotHash,string selectionDecisionId)=>new(candidateId,Contract,snapshotHash,selectionDecisionId,ConfigurationHash,OrderDirection,MaximumUnits,Multiplier,Tick,SignedLimit,SignedWorst,OneSideEstimatedCost,Notional,PlannedLoss,StressLoss,ProtectionKind,TrailDistance,DrawdownUsd,LogicalTarget,ExecutableTarget,ActualFillTargetOffset,ValidUntilNs,NativeExitRule){ExitPolicyVersion=ExitPolicyVersion,DeclaredRoundTripCostUsd=DeclaredRoundTripCostUsd,CostModelId=CostModelId,CostPriceBasis=CostPriceBasis};
}
public sealed record EsDailyRuntimeCandidate(EsDailyRuntimeSnapshotHandle Snapshot,Guid CandidateToken,EsDailyRuntimeDecision SelectionDecision,EsDailyCandidateValues Values):IEsDailyRuntimeDecisionPayload
{public EsDailyProtectionConstructionRecipe? Recipe{get;init;}}
public sealed record EsDailyRuntimeValidity(long ValidUntilNs,string Explanation);
public sealed record EsDailyRuntimeRiskProposal(EsDailyRuntimeSnapshotHandle Snapshot,EsDailyRuntimeDecision Composition,EsDailyRuntimeCandidate Candidate,EsDailyCapturedRiskAuthority Captured,string ConfigurationHash,string FundingRecipeId,string FundingRecipeHash,decimal RequiredAllocationCapital,RiskUnitResult Unit,RuntimeRiskSizing Sizing,RuntimeRiskFunding Funding,string Environment,string AccountAlias):IEsDailyRuntimeDecisionPayload
{public required RiskParameterSet Policy{get;init;}}

/// <summary>Per-target typed diagnostics and calculation state. No serialization, hashing or financial port.</summary>
internal sealed class EsDailyRuntimeBusinessContext(EsDailyRuntimeSnapshotHandle snapshot,EsDailyRuntimePreparedPolicies policies)
{
 public EsDailyRuntimeSnapshotHandle Snapshot{get;}=snapshot;
 public EsDailyRuntimePreparedPolicies Policies{get;}=policies;
 public EsDailyRuntimeNativeEntry? NativeEntry{get;set;}
 public EsDailyRuntimeDecision? Selection{get;set;}
 public EsDailyRuntimeDecision? Composition{get;set;}
 public EsDailyRuntimeCandidate? Candidate{get;set;}
 public EsDailyRuntimeRiskProposal? Risk{get;set;}
 readonly Dictionary<string,EsDailyRuntimeCheck> typedChecks=new(StringComparer.Ordinal);
 public void AddCheck(string code,string state,string explanation,object? actual,object? required,ImmutableArray<string> missing)=>typedChecks[code]=new(code,state,explanation,actual,required,missing);
 public ImmutableArray<EsDailyRuntimeCheck> Checks(ImmutableArray<EsDailyCheck> checks)
 {
  var result=ImmutableArray.CreateBuilder<EsDailyRuntimeCheck>(checks.Length);
  foreach(var check in checks)result.Add(typedChecks.TryGetValue(check.RuleCode,out var typed)?typed:new(check.RuleCode,check.State,check.Explanation,check.Actual,check.Required,check.MissingFields));
  return result.MoveToImmutable();
 }
 public void ClearChecks()=>typedChecks.Clear();
 public long Integer(EsDailyField<EsDailyNumber> field,string path,bool configuration=false)
 {var original=EsDailySnapshotRead.Need(field,path,configuration);var value=Snapshot.Numbers.Read(original);return value.Parsed&&value.Type==EsDailyNumericType.Int64?value.Int64:throw new EsDailySnapshotRead.Unavailable(path,configuration);}
 public decimal Exact(EsDailyField<EsDailyNumber> field,string path,bool configuration=false)
 {var original=EsDailySnapshotRead.Need(field,path,configuration);var value=Snapshot.Numbers.Read(original);return value.Parsed&&value.Type is EsDailyNumericType.Int64 or EsDailyNumericType.Decimal?value.Decimal:throw new EsDailySnapshotRead.Unavailable(path,configuration);}
 public double Float(EsDailyField<EsDailyNumber> field,string path)
 {var original=EsDailySnapshotRead.Need(field,path);var value=Snapshot.Numbers.Read(original);if(!value.Parsed||value.Type!=EsDailyNumericType.Float64)throw new EsDailySnapshotRead.Unavailable(path);return double.IsFinite(value.Float64)?value.Float64:throw new EsDailySnapshotRead.Unavailable(path+".Finite");}
 public long Duration(EsDailyField<EsDailyNumber> field,string path)
 {var original=EsDailySnapshotRead.Need(field,path,true);var value=Exact(field,path,true);var multiplier=original.Unit switch{"seconds"=>1_000_000_000m,"milliseconds"=>1_000_000m,"nanoseconds"=>1m,_=>throw new EsDailySnapshotRead.Unavailable(path+".DeclaredTimeUnit",true)};var ns=value*multiplier;if(ns<0||ns>long.MaxValue||ns!=decimal.Truncate(ns))throw new EsDailySnapshotRead.Unavailable(path+".NonnegativeExactDuration",true);return(long)ns;}
 public long EconomicInt(EsDailyField<EsDailyNumber> field,string path)
 {var original=EsDailySnapshotEconomicRules.Read(field,path);var value=Snapshot.Numbers.Read(original);return value.Parsed&&value.Type==EsDailyNumericType.Int64?value.Int64:throw new EsDailySnapshotEconomicRules.Missing(path);}
 public decimal EconomicDecimal(EsDailyField<EsDailyNumber> field,string path)
 {var original=EsDailySnapshotEconomicRules.Read(field,path);var value=Snapshot.Numbers.Read(original);return value.Parsed&&value.Type==EsDailyNumericType.Decimal?value.Decimal:throw new EsDailySnapshotEconomicRules.Missing(path);}
 public double EconomicFloat(EsDailyField<EsDailyNumber> field,string path)
 {var original=EsDailySnapshotEconomicRules.Read(field,path);var value=Snapshot.Numbers.Read(original);return value.Parsed&&value.Type==EsDailyNumericType.Float64&&double.IsFinite(value.Float64)?value.Float64:throw new EsDailySnapshotEconomicRules.Missing(path);}
}
