using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Xunit.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
/// <summary>Cold validation/export of actual dated financial facts; no broker/database effects.</summary>
public sealed class EsDailyDateOnlyStructuralRegressionTests(ITestOutputHelper output)
{
 const long ValidationBytes=16L*1024*1024,MaterializationBytes=128L*1024*1024;
 static EsDailyStrategySnapshot Facts()
 {
  var s=SnapshotSemanticFixture.Inputs().Single(x=>x.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);var b=s.MorningBull.Value!;var h=b.History.Value!;
  return s with{SnapshotHash=null,MorningBull=s.MorningBull with{Value=b with{History=b.History with{Value=h with{Qualified=SnapshotAdapterFixture.P(new EsDailyFlag(true)),PriorSessions=SnapshotAdapterFixture.N(h.EligibleSessions.Value!.Items.Length,"sessions")}}}}};
 }
 static EsDailyWaveFinancialInput Financial(EsDailyStrategySnapshot s,DateOnly date)=>new(){TradingValueDate=date,PositionState=EsDailyWavePositionState.Flat,AdmissionState=EsDailyStrategyAdmissionState.Normal,FinancialRevision=1,AdmissionRevision=1,RuntimeId=s.Identity.EvaluationScopeId,OwnerGeneration=Guid.Parse("018b8244-a818-4974-9070-4a18af82e8e0"),Broker="Emulator",Account="Paper.Synthetic",Contract=s.InstrumentSession.Value!.Contract.Value,SignedQuantity=0m};
 static async Task<(T Value,long Bytes,TimeSpan Elapsed)> Measure<T>(Func<T> action)=>await Task.Run(()=>{var before=GC.GetAllocatedBytesForCurrentThread();var start=Stopwatch.GetTimestamp();var value=action();return(value,GC.GetAllocatedBytesForCurrentThread()-before,Stopwatch.GetElapsedTime(start));}).WaitAsync(TimeSpan.FromSeconds(10));
 [Theory][InlineData("2026-11-04")][InlineData("0001-01-01")][InlineData("9999-12-31")]
 public async Task ValidateSnapshot_treats_real_financial_DateOnly_and_decimal_as_atomic(string text)
 {
  var s=Facts();var date=DateOnly.ParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture);s=s with{WaveFinancialInput=Financial(s,date)};var r=await Measure(()=>EsDailyContractStructure.ValidateSnapshot(s,SnapshotAdapterFixture.Limits));
  output.WriteLine($"ValidateSnapshot {text}: {r.Elapsed.TotalMilliseconds:F3} ms, {r.Bytes:N0} allocated bytes.");
  Assert.Empty(r.Value);Assert.True(r.Elapsed<TimeSpan.FromSeconds(5),$"Validation took {r.Elapsed}.");Assert.True(r.Bytes<ValidationBytes,$"Validation allocated {r.Bytes:N0} bytes.");Assert.Equal(date,s.WaveFinancialInput!.TradingValueDate);
 }
 [Fact]
 public async Task Actual_RiskApproved_group_materializes_dated_financial_snapshot_with_bounded_time_and_allocation()
 {
  var s=Facts();var c=s.ObservationCut.Value!;long Int(EsDailyField<EsDailyNumber> n)=>long.Parse(n.Value!.ExactText!,CultureInfo.InvariantCulture);var date=DateOnly.Parse(s.InstrumentSession.Value!.ValueDate.Value!,CultureInfo.InvariantCulture);var f=Financial(s,date);
  var t=new EsDailySnapshotCaptureTrigger(s.Identity.Namespace,s.Identity.EvaluationScopeId,Guid.NewGuid(),c.SourceEpoch.Value,Int(c.SourceOrdinal),Int(c.ExchangeEventNs),SnapshotAdapterFixture.At,SnapshotAdapterFixture.At,SnapshotAdapterFixture.At,InstrumentFacts:s.InstrumentSession,SignalCreatedNs:SnapshotAdapterFixture.At,OriginalCreatedOnNs:SnapshotAdapterFixture.At,GeneratedNs:SnapshotAdapterFixture.At,ClockDomain:"StructuralRegression");
  var prepared=new EsDailyRuntimePreparedContext(new[]{s});prepared=prepared.WithConfigurations(new[]{s});Assert.NotEmpty(prepared.Numbers);var policies=new EsDailyRuntimePreparedPolicies(prepared);var session=new EsDailyTypedWorkflowSession(prepared,policies,()=>SnapshotAdapterFixture.At);
  var inputs=new EsDailyTypedSnapshotInputs(new(t.SourceEpoch!,t.SourceOrdinal!.Value,SnapshotAdapterFixture.At,ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>.Empty.Add(EsDailyStrategyCode.MorningBull,s)),[]){WaveFinancialInput=f,EnabledStrategies=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyEnabledStrategies.MorningBull};
  var runtime=session.Evaluate(t,inputs,refreshFinancialAuthority:true).Runtime;Assert.Equal(5,runtime.DecisionCount);Assert.Equal(EsDailyBusinessDecision.RiskApproved,runtime.Decisions[^1].BusinessDecision);Assert.Same(f,runtime.Group.Snapshots.Single().Facts.WaveFinancialInput);
  var r=await Measure(()=>EsDailyRuntimeWireMaterializer.Materialize(runtime,SnapshotAdapterFixture.Limits,new EsDailyRuntimePayloadMaterializer()));Assert.Single(r.Value.Snapshots);Assert.Equal(5,r.Value.Decisions.Length);Assert.Equal(EsDailyBusinessDecision.RiskApproved,r.Value.Decisions[^1].BusinessDecision);Assert.Equal(date,r.Value.Snapshots.Single().WaveFinancialInput!.TradingValueDate);Assert.Equal(f.SignedQuantity,r.Value.Snapshots.Single().WaveFinancialInput!.SignedQuantity);Assert.Empty(EsDailyContractStructure.ValidateSnapshot(r.Value.Snapshots.Single(),SnapshotAdapterFixture.Limits));
  output.WriteLine($"RiskApproved materialization: {r.Elapsed.TotalMilliseconds:F3} ms, {r.Bytes:N0} allocated bytes.");
  Assert.True(r.Elapsed<TimeSpan.FromSeconds(5),$"Materialization took {r.Elapsed}.");Assert.True(r.Bytes<MaterializationBytes,$"Materialization allocated {r.Bytes:N0} bytes.");
 }
 [Fact]
 public async Task Atomic_scalars_do_not_bypass_invalid_EsDailyNumber_rejection()
 {
  var s=Facts();s=s with{WaveFinancialInput=Financial(s,new(2026,11,4)),Trigger=EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"points","StructuralRegression",ExactText:"9223372036854775808"))})};var r=await Measure(()=>EsDailyContractStructure.ValidateSnapshot(s,SnapshotAdapterFixture.Limits));Assert.Contains(r.Value,e=>e.Contains("invalid-numeric-representation",StringComparison.Ordinal));Assert.DoesNotContain(r.Value,e=>e.Contains("structural-depth-limit",StringComparison.Ordinal));Assert.True(r.Bytes<ValidationBytes);Assert.True(r.Elapsed<TimeSpan.FromSeconds(5));
 }
}
