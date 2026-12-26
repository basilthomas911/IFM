using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using static SnapshotAdapterFixture;

/// <summary>Actual normal Core composition in process. Not a supervised SP10 host/package or financial lifecycle.</summary>
public sealed class SharedWorkflowCompositionQualificationTests
{
 sealed class Sink:IEsDailySnapshotDecisionSink
 {
  public ConcurrentQueue<EsDailyOperatorResult> Results{get;}=new();
  public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken t){Results.Enqueue(r);return ValueTask.CompletedTask;}
 }
 sealed class Source(EsDailyStrategySnapshot[] snapshots):IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView Read(EsDailySnapshotCaptureTrigger t)=>new(t.SourceEpoch!,t.SourceOrdinal!.Value,At,snapshots.ToImmutableDictionary(s=>s.Identity.StrategyCode));}
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddTicks(At/100);}
 [Fact]public async Task NormalCoreFactoryRunsFourActualTargetsThroughActualNonexecutingOpeningCollector()
 {
  var input=SnapshotSemanticFixture.Inputs();
  // No producer, committed grant, exposure observation or financial owner is constructed in this decision-profile component.
  var receipts=new ConcurrentQueue<EsDailySnapshotOpeningReceipt>();var handoff=new EsDailySnapshotOpeningHandoff(new EsDailySnapshotOpeningPreparation(),new("SnapshotDecision",true,false),1,2*1024*1024,receipts.Enqueue);
  var sink=new Sink();using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>DateTimeOffset.UtcNow.AddSeconds(10),Limits,8,32);
  var services=new ServiceCollection();services.AddSingleton<IEsDailySnapshotDecisionSink>(sink);services.AddSingleton(Limits);services.AddSingleton<IEsDailySnapshotSelectionBinding>(selection);services.AddSingleton<IEsDailySnapshotPostDecisionHandoff>(handoff);services.AddEsDailySnapshotWorkflow();
  using var provider=services.BuildServiceProvider();Assert.IsType<EsDailySnapshotWorkflow>(provider.GetRequiredService<IEsDailySnapshotCommandConsumer>());
  var dispatcher=new EsDailySnapshotWorkflowDispatcher(provider,NullLogger<EsDailySnapshotWorkflowDispatcher>.Instance);
  var zero=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","ControlledComponent.v1",ExactText:At.ToString());var one=zero with{ExactText="1",Unit="ratio"};var mapping=new EsDailyClockMapping("ComponentOnly_NotSupervised","1","RecordedSource","SnapshotSourceDomain","UTC.Physical",zero,zero,one,one);
  var cut=input[0].ObservationCut.Value!;long Number(EsDailyField<EsDailyNumber> n)=>long.Parse(n.Value!.ExactText!);
  var trigger=new EsDailySnapshotCaptureTrigger(input[0].Identity.Namespace,input[0].Identity.EvaluationScopeId,input[0].Identity.OriginalTriggerId,cut.SourceEpoch.Value,Number(cut.SourceOrdinal),Number(cut.ExchangeEventNs),At,At,At,SignalCreatedNs:At,OriginalCreatedOnNs:At,ClockDomain:"SnapshotSourceDomain");
  var ingress=new EsDailySnapshotIngress(new Source(input),dispatcher,_=>mapping,Limits,16);var result=await ingress.ReceiveAsync(new(trigger,EsDailyDeliveryKind.SuppliedSnapshot));Assert.Equal("Dispatched",result.Disposition);Assert.Equal(20,sink.Results.Count);
  var morning=sink.Results.Where(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).OrderBy(r=>r.Operator).ToArray();Assert.Equal(EsDailyBusinessDecision.RiskApproved,morning[4].BusinessDecision);Assert.All(sink.Results,r=>Assert.Empty(EsDailyContractStructure.ValidateTerminalResult(r,Limits)));
  var receipt=Assert.Single(receipts);Assert.Equal("NotDispatchedByProfile",receipt.Disposition);Assert.Null(receipt.OwnerReceipt);var envelope=EsDailySnapshotRiskInputCodec.Decode(receipt.PreparedRequest.ToArray());Assert.Equal(morning[4].Identity.EvaluationId,envelope.EvaluationId);Assert.Equal(5,envelope.ActualResults.Length);Assert.NotEqual(Guid.Empty,envelope.TechnicalDecisionId);
  using var oracle=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.expected.json")));Assert.Equal(decimal.Parse(oracle.RootElement.GetProperty("expected").GetProperty("OpeningLimitPrice").GetString()!),EsDailyComposedCandidateCodec.Read(morning[3]).BrokerLegLimitPrice);
 }
}
