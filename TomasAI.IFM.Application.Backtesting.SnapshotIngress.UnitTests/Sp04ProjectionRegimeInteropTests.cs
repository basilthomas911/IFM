using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed class Sp04ProjectionRegimeInteropTests
{
 [Fact] public void ActualWindowProducerAndPreparationProjectionAreConsumedByActualRegimeStage()
 {
  using var input=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.opening-group.json")));
  var original=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(input.RootElement.GetProperty("snapshots")[0],EsDailySnapshotJson.CreateOptions())!;
  var date=DateOnly.ParseExact(original.InstrumentSession.Value!.ValueDate.Value!,"yyyy-MM-dd",CultureInfo.InvariantCulture);
  var windows=EsDailySnapshotWorkflowConfiguration.Windows(EsDailyStrategyCode.MorningBull,date,[new(570,660)]);
  Assert.Equal("MorningBull.0",windows.Items.Single().WindowId.Value);
  var ns=long.Parse(original.ObservationCut.Value!.SignalCreatedNs.Value!.ExactText!,CultureInfo.InvariantCulture);
  var ordinal=long.Parse(original.ObservationCut.Value.SourceOrdinal.Value!.ExactText!,CultureInfo.InvariantCulture);
  var cut=long.Parse(original.ObservationCut.Value.KnowledgeCutNs.Value!.ExactText!,CultureInfo.InvariantCulture);
  var epoch=original.ObservationCut.Value.SourceEpoch.Value!;
  var trigger=new EsDailySnapshotCaptureTrigger(original.Identity.Namespace,original.Identity.EvaluationScopeId,original.Identity.OriginalTriggerId,epoch,ordinal,ns,cut,InstrumentFacts:original.InstrumentSession,SignalCreatedNs:ns);
  var projected=new EsDailyAuthorizedSnapshotProjection(original.InstrumentSession.Value.Contract.Value!,date,"SyntheticControlled.ProjectionInterop",ns-1,original.Configuration,null,"Explicit synthetic projection input",original.InstrumentSession,
   ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty.Add(EsDailyStrategyCode.MorningBull,new(){InstrumentSession=EsDailyField<EsDailyInstrumentSession>.Present(new(){Windows=EsDailyField<EsDailyWindowRoster>.Present(windows)})}));
  var auxiliary=EsDailySnapshotPreparationProjection.Create(projected,trigger);
  var native=new EsDailySnapshotSourceView(epoch,ordinal,ns-1,ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>.Empty.Add(EsDailyStrategyCode.MorningBull,original));
  var captured=EsDailySnapshotCapture.Capture(trigger,native,new(128,4*1024*1024,100000),[auxiliary]).Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  var decision=EsDailySnapshotStages.Regime(captured);
  Assert.Equal(EsDailyBusinessDecision.Eligible,decision.Decision);
 }
}
