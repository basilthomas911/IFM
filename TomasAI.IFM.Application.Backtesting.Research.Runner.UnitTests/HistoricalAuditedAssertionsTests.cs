using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
/// <summary>Controlled audit-shaped component data, never a claim of actual PostgreSQL persistence.</summary>
public sealed class HistoricalAuditedAssertionsTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);static readonly string Hash=new('a',64);
 static EsDailyField<EsDailyNumber> N(long n,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"ControlledReadbackData",ExactText:n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
 static async Task<(ResearchReadbackSubject,EsDailyHistoricalAuditReadback)> Data(){
  var snapshots=EsDailySnapshotCapture.Capture(new("ControlledReadback","NoActualDatabase",Guid.NewGuid()),null,Limits);var n=N(0,"nanoseconds").Value!;var one=n with{Unit="ratio",ExactText="1"};var clock=new EsDailyClockMapping("Controlled","1","Source","Scenario","UTC",n,n,one,one);
  using var evaluator=new HistoricalSnapshotWorkflowEvaluator(Limits,TimeProvider.System,TimeSpan.FromMilliseconds(100),4,16);var group=await evaluator.EvaluateGroupAsync(snapshots.Select(s=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),clock,s.Identity.EvaluationId)).ToArray());
  var subject=new ResearchReadbackSubject(Guid.NewGuid(),1,group.GroupId,Hash,Hash,Hash);var rows=group.Decisions.Select(r=>new EsDailyHistoricalRecordedDecision(r,new(){SourceId=EsDailyField<string>.Present("ControlledEventEnvelopeOnly"),EventId=EsDailyField<string>.Present(Guid.NewGuid().ToString("D")),StreamRevision=N(1,"revision"),PayloadSha256=EsDailyField<string>.Present(Hash)},snapshots.Single(s=>s.Identity==r.Identity),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits),Hash)).ToImmutableArray();
  return(subject,new(1,"EsDailyHistoricalAuditReadback.v1",subject.RunId,1,subject.GroupId,Hash,Hash,Hash,"SnapshotRuntime.SourceOwnedPostgres.v1","ControlledComponentQuery",new(){SourceId=EsDailyField<string>.Present("ControlledReadbackData"),ObservedNs=N(100,"nanoseconds"),AvailableNs=N(100,"nanoseconds")},rows,[]));
 }
 static ResearchAuditedFieldAssertion Assertion(string expected="InputUnavailable")=>new("independent-missing-input-rule","OperatorChecks",EsDailyStrategyCode.MorningBull,EsDailyOperator.RegimeDiscovery,false,"/businessDecision",new EsDailyCanonicalValue.String(expected),Hash,new(ResearchComparisonScope.DeclaredModelPipeline,true,true,Hash));
 [Fact]public async Task IndependentAssertionReadsActualResultAndKeepsEvidenceLinks(){var (subject,actual)=await Data();var report=HistoricalAuditedAssertions.Compare(subject,actual,[Assertion()],Limits);Assert.Equal(ResearchComparisonVerdict.ExactMatch,report.Verdict);Assert.False(report.ObservedMarketAndFinancialParityQualified);Assert.Contains("actual persisted event payload=",Assert.Single(report.Differences).Explanation);}
 [Fact]public async Task WrongDecisionRemainsMismatchAndMissingAuditCannotBecomeBusinessNoTrade(){var (subject,actual)=await Data();var mismatch=HistoricalAuditedAssertions.Compare(subject,actual,[Assertion("Eligible")],Limits);Assert.Equal(ResearchComparisonVerdict.UnexplainedMismatch,mismatch.Verdict);Assert.NotNull(mismatch.FirstUnexplainedMismatch);var missing=HistoricalAuditedAssertions.Compare(subject,actual with{MissingOrConflictingEvidence=["AppendUnconfirmed"]},[Assertion()],Limits);Assert.Equal(ResearchComparisonVerdict.NotQualifiedForScope,missing.Verdict);Assert.NotNull(missing.FirstUnavailableEvidence);}
 [Fact]public async Task WrongRunUnknownFieldAndObservedFinancialScopeCannotClaimParity(){var (subject,actual)=await Data();Assert.Equal(ResearchComparisonVerdict.NotQualifiedForScope,HistoricalAuditedAssertions.Compare(subject with{RunId=Guid.NewGuid()},actual,[Assertion()],Limits).Verdict);Assert.Equal(ResearchComparisonVerdict.NotQualifiedForScope,HistoricalAuditedAssertions.Compare(subject,actual,[Assertion() with{JsonPointer="/missingField"}],Limits).Verdict);Assert.Equal(ResearchComparisonVerdict.NotQualifiedForScope,HistoricalAuditedAssertions.Compare(subject,actual,[Assertion() with{Qualification=new(ResearchComparisonScope.ObservedMarketAndFinancial,true,false,Hash)}],Limits).Verdict);}
}
