using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using static SnapshotAdapterFixture;
/// <summary>Same-C# semantic qualification only. NOT an SP10 supervised worker/profile or financial lifecycle claim.</summary>
public sealed class SuppliedSnapshotSemanticQualificationTests
{
 static EsDailyStrategySnapshot[] Inputs()=>SnapshotSemanticFixture.Inputs().Select(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull?s with{
  MorningBull=P(s.MorningBull.Value! with{History=P(s.MorningBull.Value!.History.Value! with{Qualified=P(new EsDailyFlag(true)),PriorSessions=N(5,"sessions")})})}:s).Select(s=>s with{SnapshotHash=EsDailySnapshotWire.Hash(s with{SnapshotHash=null},Limits)}).ToArray();
 sealed class Sink:IEsDailySnapshotDecisionSink
 {
  public ConcurrentQueue<EsDailyOperatorResult> Results{get;}=new();
  public ConcurrentQueue<EsDailyStrategySnapshot> Snapshots{get;}=new();
  public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken cancellationToken){Snapshots.Enqueue(snapshot);return ValueTask.CompletedTask;}
  public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken cancellationToken){Results.Enqueue(result);return ValueTask.CompletedTask;}
 }
 sealed class SuppliedView(EsDailyStrategySnapshot[] snapshots):IEsDailySnapshotSourceViewReader
 {
  public EsDailySnapshotSourceView Read(EsDailySnapshotCaptureTrigger trigger)=>new(trigger.SourceEpoch!,trigger.SourceOrdinal!.Value,At,snapshots.ToImmutableDictionary(s=>s.Identity.StrategyCode));
 }
 sealed class SharedConsumerDispatcher(IEsDailySnapshotCommandConsumer consumer):IEsDailySnapshotCommandDispatcher
 {
  public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token)=>consumer.EvaluateAsync(command,token);
 }
 [Fact]public async Task FourSuppliedSnapshotsRetainOnlyProcessedPrefixesWithActualRiskAndNoFinancialOwner()
 {
  var inputs=Inputs();var sink=new Sink();var deadline=DateTimeOffset.UtcNow.AddSeconds(10);
  using var coordinator=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>deadline,Limits,8,32);
  long physical=1;
  var workflow=new EsDailySnapshotWorkflow(sink,()=>Interlocked.Increment(ref physical),Limits,"SyntheticPhysicalDiagnostic",
   new EsDailySnapshotMarketPolicy(),coordinator,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits));
  var zero=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled.SemanticFixture",ExactText:At.ToString(System.Globalization.CultureInfo.InvariantCulture));
  var one=zero with{ExactText="1",Unit="ratio"};
  var mapping=new EsDailyClockMapping("ComponentOnly_NotSupervised","1","RecordedSyntheticSource","SnapshotSourceDomain","SyntheticPhysicalDiagnostic",zero,zero,one,one);
  var sourceCut=inputs[0].ObservationCut.Value!;long Number(EsDailyField<EsDailyNumber> f)=>long.Parse(f.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);
  var trigger=new EsDailySnapshotCaptureTrigger(inputs[0].Identity.Namespace,inputs[0].Identity.EvaluationScopeId,inputs[0].Identity.OriginalTriggerId,
   sourceCut.SourceEpoch.Value,Number(sourceCut.SourceOrdinal),Number(sourceCut.ExchangeEventNs),At,At,At,
   SignalCreatedNs:At,OriginalCreatedOnNs:At,ClockDomain:"SnapshotSourceDomain");
  var ingress=new EsDailySnapshotIngress(new SuppliedView(inputs),new SharedConsumerDispatcher(workflow),_=>mapping,Limits,16);
  var delivery=await ingress.ReceiveAsync(new(trigger,EsDailyDeliveryKind.SuppliedSnapshot));
  Assert.Equal("Dispatched",delivery.Disposition);Assert.Equal(4,delivery.DispatchAttempts);Assert.Equal(4,delivery.SnapshotCount);
  Assert.Equal(4,sink.Snapshots.Count);Assert.Equal(8,sink.Results.Count);
  Assert.All(sink.Results,r=>Assert.Empty(EsDailyContractStructure.ValidateTerminalResult(r,Limits)));
  Assert.DoesNotContain(sink.Results,r=>r.ExecutionStatus!=EsDailyExecutionStatus.Evaluated);
  var primary=sink.Results.Where(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).OrderBy(r=>r.Operator).ToArray();
  Assert.Equal(new[]{EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Selected,EsDailyBusinessDecision.Composed,EsDailyBusinessDecision.RiskApproved},primary.Select(r=>r.BusinessDecision!.Value));
  using var oracle=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.expected.json")));
  Assert.False(oracle.RootElement.GetProperty("observedFinancialOutputsRead").GetBoolean());
  var expected=oracle.RootElement.GetProperty("expected");var candidate=EsDailyComposedCandidateCodec.Read(primary[3]);
  Assert.Equal(decimal.Parse(expected.GetProperty("OpeningLimitPrice").GetString()!,System.Globalization.CultureInfo.InvariantCulture),candidate.BrokerLegLimitPrice);
  Assert.Equal(expected.GetProperty("Contract").GetString(),candidate.Contract);
  var risk=EsDailySnapshotRiskProposalCodec.Read(primary[4]);Assert.False(risk.SuppliesFinancialAuthority);Assert.Equal(1,risk.Sizing.StrategyUnits);
  foreach(var target in inputs.Select(s=>s.Identity.StrategyCode))Assert.Equal(target==EsDailyStrategyCode.MorningBull?5:1,sink.Results.Count(r=>r.Identity.StrategyCode==target));
  Assert.DoesNotContain(sink.Results,r=>r.BusinessDecision==EsDailyBusinessDecision.BlockedByUpstream);
  Assert.DoesNotContain(sink.Results.Where(r=>r.Identity.StrategyCode!=EsDailyStrategyCode.MorningBull),r=>r.BusinessDecision==EsDailyBusinessDecision.RiskApproved);
  Assert.Equal(0,workflow.AuditFailureCount);
  // No IPortfolioEntryCommitApi, reservation, broker or fake Risk binding was constructed.
 }
}

