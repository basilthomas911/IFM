using System.Text.Json;
using System.Collections.Immutable;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Xunit;
public sealed class GenuineSourcePrefixTests(Xunit.Abstractions.ITestOutputHelper output)
{
 sealed class CapturedMilestone:TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.IEsDailyRealtimeSnapshotIngress
 {
  public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailySnapshotIngressRequest? Request;
  public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailySnapshotIngressReceipt Enqueue(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailySnapshotIngressRequest request,CancellationToken token=default){Request=request;return new("Captured",0,0);}
  public ValueTask<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailySnapshotIngressReceipt> ReceiveAsync(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailySnapshotIngressRequest request,CancellationToken token=default)=>ValueTask.FromResult(Enqueue(request,token));
 }
 static string PayloadPath => Environment.GetEnvironmentVariable("IFM_IN04_PAYLOAD") ?? throw new InvalidOperationException("Explicit pinned qualification payload required.");
 static string PrefixPath => Environment.GetEnvironmentVariable("IFM_IN04_PREFIX") ?? throw new InvalidOperationException("Explicit pinned original prefix required.");
 static readonly Lazy<PreparedCaseFeed> Prepared = new(() => new(JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(PayloadPath), BacktestingPreparedConfigurationValidation.Json)!,32768,PrefixPath));
 [Fact] public void Raw_clock_allows_equal_and_increasing_raw_time_within_rounded_bucket_and_rejects_real_regression()
 {
  var c=new CaseFeedClock();const long t=1794234600000000037;c.Advance(t);c.Advance(t);c.Advance(t+1);Assert.Equal(t+63,c.Nanoseconds);Assert.Throws<InvalidDataException>(()=>c.Advance(t));
 }
 [Fact] public void Genuine_prefix_is_contiguous_and_does_not_overlap_selected_window()
 {
  var p=Prepared.Value;Assert.Equal(180279,p.WarmupRows.Length);Assert.Equal(32768,p.Rows.Length);Assert.Equal(1,p.WarmupRows[0].Trade.OriginalSourceOrdinal);Assert.True(p.WarmupRows[0].Command.VerifiedEpochStart);Assert.Equal(p.Rows[0].Trade.OriginalSourceOrdinal-1,p.WarmupRows[^1].Trade.OriginalSourceOrdinal);
  Assert.True(p.WarmupRows[^1].Trade.EventNs<p.Rows[0].Trade.EventNs);Assert.All(p.Rows,r=>Assert.False(r.Command.VerifiedEpochStart));
  for(var i=1;i<p.WarmupRows.Length;i++)Assert.Equal(p.WarmupRows[i-1].Trade.OriginalSourceOrdinal+1,p.WarmupRows[i].Trade.OriginalSourceOrdinal);
 }
 [Fact] public void Every_bound_cohort_is_available_before_its_source_observation_including_warmup()
 {
  var p=Prepared.Value;foreach(var r in p.WarmupRows.Concat(p.Rows))if(r.Command.DailyAtr is {} atr){Assert.True(atr.IsUsableAt(r.Command.ContractId,r.Command.Timestamp));Assert.True(r.Indicators.PublishedNs<=r.Trade.EventNs);Assert.True(r.Indicators.BarEndNs<r.Trade.EventNs);}
 }
 [Fact] public void Historical_model_ids_bind_commands_to_explicit_cold_EMA_publications_with_preserved_flags()
 {
  var p=Prepared.Value;var byId=p.ModeledEmaPublications.ToDictionary(x=>x.Signal.Metadata.ObservationId.Value);
  foreach(var r in p.WarmupRows.Concat(p.Rows))if(r.Command.DailyAtr is not null){var id=r.Command.EsDailyInputs!.Observation.EmaObservationId;Assert.True(byId.TryGetValue(id,out var publication));Assert.Contains("HistoricalModeled",publication!.Signal.Metadata.CalculationVersion);Assert.True(publication.AvailableAtUtc.UtcDateTime<=r.Command.Timestamp);}
  foreach(var publication in p.ModeledEmaPublications){var original=p.Source.Cohorts.Single(x=>x.Value?.AvailableNs.Value?.ExactText==((publication.AvailableAtUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100).ToString(System.Globalization.CultureInfo.InvariantCulture)).Value!;Assert.Equal(original.Warm.Value?.Value==true,publication.Signal.IsWarm);Assert.Equal(original.Valid.Value?.Value==true,publication.Signal.Metadata.IsValid);}
 }
 [Fact] public void Changed_original_archive_is_rejected_without_importing_seed_or_substituting_source()
 {
  var path=Path.GetTempFileName();try{File.WriteAllText(path,"changed");Assert.Throws<InvalidDataException>(()=>new PreparedCaseFeed(Prepared.Value.Payload,1,path));}finally{File.Delete(path);}
 }
 [Fact] public void Missing_cohort_flags_do_not_generate_modeled_validity_or_warmup_claims()
 {
  var p=Prepared.Value;var source=p.Source with { Cohorts=p.Source.Cohorts.Select(c=>c with{Value=c.Value! with{Warm=new(),Valid=new()}}).ToImmutableArray() };
  var unknown=new PreparedCaseFeed(p.Payload with{CausalSource=source},1);Assert.Empty(unknown.ModeledEmaPublications);
 }
 [Fact] public void Current_source_keeps_original_policy_declarations_unchanged()
 {
  var p=Prepared.Value;foreach(var original in p.Payload.StrategyTemplates){var strategy=Enum.Parse<EsDailyStrategyCode>(original.Strategy);Assert.Same(original.PolicyDeclarations!.MarketCalculation,p.Templates.Single(t=>t.Identity.StrategyCode==strategy).Extensions["ES.Daily.ResolvedMarketCalculationPolicy.v1"]);}
 }
 [Fact] public void Implementation_compatibility_rejects_wrong_current_package_bytes()
 {
  var p=Prepared.Value;var module=typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimePreparedPolicies).Assembly;
  using var file=File.OpenRead(module.Location);var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));
  var binding=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimeImplementationCompatibility(module.Location,hash,module.ManifestModule.ModuleVersionId,new string('0',64),module.ManifestModule.ModuleVersionId,"IN04.Test.RejectChangedBytes");
  Assert.Throws<InvalidDataException>(()=>p.CreateResident(new CaseFeedClock(),binding));
 }
 [Theory][InlineData("InputUnavailable")][InlineData("ConfigurationUnavailable")][InlineData("NoDecision")]
 public void Evaluated_status_does_not_mask_semantic_errors(string decision)=>Assert.True(QualificationOutcomeSemantics.IsError(new("MarketCondition","Evaluated",decision,"MC.TEST","Test error")));
 [Theory][InlineData("Eligible")][InlineData("NotEligible")][InlineData("NotApplicable")][InlineData("Selected")][InlineData("Composed")][InlineData("RiskApproved")]
 public void Ordinary_evaluated_decisions_are_not_errors(string decision)=>Assert.False(QualificationOutcomeSemantics.IsError(new("MarketCondition","Evaluated",decision,"MC.TEST","Test decision")));
 [Fact] public void Resident_market_projection_retains_actual_quote_clock_and_original_trade_receipt_at_exact_cut()
 {
  var p=Prepared.Value;var row=p.Rows[^1].MarketRow;Assert.NotNull(row.QuoteObservation);
  var view=new BacktestingPreparedMarketProjection(new(p.Scope,p.Scope,1,p.Payload.SessionDate,"Pinned.Test.Payload",p.Payload,1),p.Rows[0].MarketRow);
  var trigger=new EsDailySnapshotCaptureTrigger(p.Namespace,p.EvaluationScope,Guid.NewGuid(),p.Epoch.ToString("D"),row.OriginalSequence,row.EventNs,row.AvailableNs);
  var publication=view.Read(trigger,row);var market=publication.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;
  Assert.Equal(row.EventNs.ToString(),market.TradeReceipt.Value!.EventNs.Value!.ExactText);Assert.Equal(row.OriginalSequence.ToString(),market.TradeReceipt.Value.SourceOrdinal.Value!.ExactText);
  Assert.Equal(row.QuoteObservation!.EventNs.ToString(),market.QuoteReceipt.Value!.EventNs.Value!.ExactText);Assert.Equal(row.QuoteObservation.AvailableNs.ToString(),market.QuoteReceipt.Value.AvailableNs.Value!.ExactText);
  Assert.True(long.Parse(market.CurrentIndicators.Value!.AvailableNs.Value!.ExactText!)<=row.EventNs);
  Assert.Throws<InvalidOperationException>(()=>view.Read(trigger with{KnowledgeCutNs=row.AvailableNs+100},row));
  Assert.Throws<InvalidOperationException>(()=>view.Read(trigger with{SourceOrdinal=row.OriginalSequence+1},row));
 }
 [Fact] public async Task Actual_genuine_MorningBull_first_entry_has_complete_economic_inputs()
 {
  var p=Prepared.Value;var clock=new CaseFeedClock();var memory=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeMemory();
  var owner=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeIntake(memory,new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar(),clock,typedRuntime:true);
  foreach(var row in p.WarmupRows.Concat(p.Rows).TakeWhile(r=>r.Trade.OriginalSourceOrdinal<=192674)){clock.Advance(row.Trade.AvailableNs);await owner.ConsumeAsync([row.Command],default);}
  Assert.Equal(0,owner.SourceFailures);var entry=p.Rows.Single(r=>r.Trade.OriginalSourceOrdinal==192674);
  Assert.True(memory.TryRead(p.Epoch,192674,out var entryPublication));var sink=new CapturedMilestone();
  new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyLivePriceObservationIngress(sink,clock,p.Namespace,p.EvaluationScope).Enqueue(entry.Command,entryPublication!);
  var trigger=sink.Request!.Trigger with{InstrumentFacts=p.Templates[0].InstrumentSession};
  var ema=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyEmaProvenanceMemory();foreach(var publication in p.ModeledEmaPublications)ema.Observe(publication);
  var source=memory.ReadRuntime(trigger,ema)!;Assert.Null(source.Targets[EsDailyStrategyCode.MorningBull].PriorContext.Value);
  var projection=new BacktestingPreparedMarketProjection(new(p.Scope,p.Scope,1,p.Payload.SessionDate,"Pinned.Test.Payload",p.Payload,1),p.Rows[0].MarketRow);
  var market=projection.Read(trigger,entry.MarketRow);
  var inputs=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyTypedSnapshotInputs(source,[p.Auxiliary,market]){FinancialExecutionDisabled=true};
  var module=typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimePreparedPolicies).Assembly;
  using var bytes=File.OpenRead(module.Location);var currentHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
  var captured=Environment.GetEnvironmentVariable("IFM_IN04_CAPTURED_MODULE")??throw new InvalidOperationException("Explicit pinned captured module required.");
  var compatibility=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimeImplementationCompatibility(captured,"0ced6c7a948141cd449a2f1bf06981586ed2b2a6b74432d9619b4f8b8034530b",Guid.Parse("77fa86fd-f94e-4bf9-a7f9-a191d7c7dfc2"),currentHash,module.ManifestModule.ModuleVersionId,"IN04.Focused.ActualEntry.Compatibility",true);
  var session=p.CreateResident(clock,compatibility);var first=session.Evaluate(trigger,inputs).Runtime;
  output.WriteLine(string.Join("\n",first.Decisions.Select(d=>d.Operator+": "+d.BusinessDecision+"; "+d.ReasonCode+"; "+d.Explanation)));
  Assert.True(first.Decisions.Any(d=>d.Operator==EsDailyOperator.TradeSelection),(first.Group.Routing?.Code+": "+first.Group.Routing?.Description)+string.Join("; ",first.Decisions.Select(d=>d.ReasonCode+": "+d.Explanation)));
  var selected=Assert.Single(first.Decisions.Where(d=>d.Operator==EsDailyOperator.TradeSelection));Assert.Equal(EsDailyBusinessDecision.Selected,selected.BusinessDecision);
  Assert.False(first.Group.Snapshots[0].Facts.PriorContext.Value!.KnownConsumed.Value!.Value);
  var repeated=session.Evaluate(trigger with{OriginalTriggerId=Guid.NewGuid()},inputs).Runtime;
  Assert.True(repeated.Group.Snapshots[0].Facts.PriorContext.Value!.KnownConsumed.Value!.Value);
  var denied=Assert.Single(repeated.Decisions.Where(d=>d.Operator==EsDailyOperator.TradeSelection));Assert.Equal("TS.OPPORTUNITY_CONSUMED",denied.ReasonCode);Assert.Equal(EsDailyBusinessDecision.NotEligible,denied.BusinessDecision);
  var fresh=p.CreateResident(clock,compatibility).Evaluate(trigger with{OriginalTriggerId=Guid.NewGuid()},inputs).Runtime;
  Assert.False(fresh.Group.Snapshots[0].Facts.PriorContext.Value!.KnownConsumed.Value!.Value);Assert.Equal(EsDailyBusinessDecision.Selected,Assert.Single(fresh.Decisions.Where(d=>d.Operator==EsDailyOperator.TradeSelection)).BusinessDecision);
  Assert.Null(source.Targets[EsDailyStrategyCode.MorningBull].PriorContext.Value);
  var external=source with{Targets=source.Targets.SetItem(EsDailyStrategyCode.MorningBull,source.Targets[EsDailyStrategyCode.MorningBull] with{PriorContext=EsDailyField<EsDailyPriorContext>.Present(new(){KnownConsumed=EsDailyField<EsDailyFlag>.Present(new(true))})})};
  var externalBlocked=p.CreateResident(clock,compatibility).Evaluate(trigger with{OriginalTriggerId=Guid.NewGuid()},inputs with{Source=external}).Runtime;
  Assert.Equal("TS.OPPORTUNITY_CONSUMED",Assert.Single(externalBlocked.Decisions.Where(d=>d.Operator==EsDailyOperator.TradeSelection)).ReasonCode);
 }
}



