using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.InMemoryCSharp;
public sealed record CampaignCase(string Name,string Kind,FaultScript Script,string ExpectedExecutionOutcome,int ExpectedHandoffCalls);
public sealed record CampaignCatalog(string Schema,string Scope,bool FinancialExecutionEnabled,ImmutableArray<CampaignCase> Cases);
public sealed record CampaignInputManifest(string Schema,string Scope,InputPin Case,InputPin FutureTape,InputPin Raw,InputPin Calibration,InputPin Publications,InputPin PreparationRecipe,InputPin FundingRecipe,InputPin Catalog,InputPin MalformedCase);
public sealed record CampaignLoadFaultEvidence(string Name,string Boundary,bool Requested,bool Reached,bool Fired,string ObservedClass,string Verdict);
public sealed record CampaignCaseResult(string CaseName,Guid RunId,string ExecutionOutcome,string TestVerdict,string Scope,bool FinancialExecutionEnabled,
 int HandoffCalls,int FinancialAdapterCalls,string? HandoffDisposition,ImmutableArray<EsDailyStrategySnapshot> Snapshots,ImmutableArray<EsDailyOperatorResult> Decisions,
 ImmutableArray<EsDailySnapshotObserverFailure> ObserverFailures,ImmutableArray<FaultEvidence> Faults,CampaignLoadFaultEvidence? LoadFault,string? DispatchDisposition,string? OriginalError,
 double WallMilliseconds,long AllocatedBytes);
