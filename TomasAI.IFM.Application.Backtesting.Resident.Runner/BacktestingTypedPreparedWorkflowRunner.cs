using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingPreparedWorkflowRunner;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
/// <summary>Cold preparation, fresh single-pass typed evaluation, no financial handoff capability.</summary>
public sealed partial class BacktestingTypedPreparedWorkflowRunner:IBacktestingResidentRunner
{
 readonly BacktestingPreparedResidentContext prepared;readonly ResidentPreparedSourceView sourceBindings;
 readonly EsDailyRuntimePreparedContext context;readonly EsDailyRuntimePreparedPolicies policies;
 readonly ImmutableArray<DecodedRow> rows;readonly ImmutableArray<DecodedIndicator> cohorts;
 // Hash scope is exactly the UTF-8 declared availability-model text. Implementation provenance
 // remains the separately prepared CausalSource.PreparationProducerSha256.
 readonly ImmutableDictionary<string,string> availabilityModelHashes;
 internal ImmutableDictionary<string,string> AvailabilityModelDeclarationHashes=>availabilityModelHashes;
 readonly string contract;readonly DateTime open,flatten;
 readonly record struct DecodedRow(BacktestingPreparedReplayRecord? Legacy,BacktestingPreparedCompactTrade? Compact,BacktestingPreparedCausalSource? Header,long Ordinal,decimal Price)
 {
  public BacktestingPreparedQuotePublication? Quote{get;init;}
  public bool QuoteChannelBound{get;init;}
  public long OriginalSequence=>Legacy?.OriginalSequence??Compact!.OriginalSourceOrdinal;
  public long EventNs=>Legacy?.EventNs??Compact!.EventNs;
  public long ReceiveNs=>Legacy?.ReceiveNs??Compact!.ReceiveNs;
  public long AvailableNs=>Legacy?.AvailableNs??Compact!.AvailableNs;
  public BacktestingPreparedReplayKind Kind=>Legacy?.Kind??BacktestingPreparedReplayKind.Trade;
  public long? TradeQuantity=>Legacy?.TradeQuantity??Compact!.Quantity;
  public BacktestingPreparedProvenance Provenance=>Legacy?.Provenance??Header!.Provenance;
  public string? OriginalRowSha256=>Legacy?.OriginalRowSha256??Compact!.OriginalRowSha256;
  public BacktestingPreparedReplayRecord Materialize()=>Legacy??new(Ordinal,OriginalSequence,EventNs,ReceiveNs,AvailableNs,Header!.InstrumentId,Kind,new(EsDailyNumericType.Decimal,"points",Provenance.ProducerVersion,ExactText:Price.ToString(System.Globalization.CultureInfo.InvariantCulture)),TradeQuantity,[],[],Provenance,Compact!.ProviderSequence,OriginalRowSha256,Compact.PublisherId){QuoteObservation=Quote,QuoteChannelBound=QuoteChannelBound};
 }
 sealed record DecodedIndicator(long AvailableNs,EsDailyIndicatorEvidence Evidence,HistoricalIndicatorPresence Presence);
 public BacktestingTypedPreparedWorkflowRunner(BacktestingPreparedResidentContext prepared,EsDailyRuntimeImplementationCompatibility? compatibility=null)
 {
  // Supported-source checks happen once at load; this legacy object never evaluates.
  var p=prepared.Payload;
  if(p.CausalSource is null)_=new BacktestingPreparedWorkflowRunner(prepared);
  else if(prepared.Definition is null||p.Version!=2||p.Classification!=BacktestingPreparedSourceClassification.IndependentHistoricalDerivation||p.CausalSource.Kind!=BacktestingPreparedCausalSource.SupportedKind||p.CausalSource.Trades.IsDefaultOrEmpty||p.CausalSource.Cohorts.IsDefaultOrEmpty||!p.ReplayRecords.IsEmpty||!p.FaultInputs.IsEmpty)throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.EXPLICIT_CAUSAL_PREPARATION_REQUIRED");
  this.prepared=prepared;
  rows=DecodeRows(p).ToImmutableArray();
  var modelDeclarations=p.CausalSource is{} causalSource?new[]{causalSource.Provenance.AvailabilityModel}:p.ReplayRecords.Select(r=>r.Provenance.AvailabilityModel);
  availabilityModelHashes=modelDeclarations.Distinct(StringComparer.Ordinal).ToImmutableDictionary(model=>model,model=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(model))),StringComparer.Ordinal);
  sourceBindings=new(prepared,null!,BacktestingPreparedConfigurationValidation.Strategies,rows[0].Materialize());
  context=new(sourceBindings.PreparedFacts());policies=new(context,compatibility);
  var facts=p.CausalSource is{} source?source.Cohorts:ImmutableArray.Create(p.InitialSeed.DcIndicators!);
  cohorts=facts.Select(f=>{var i=f.Value!;return new DecodedIndicator(Long(i.AvailableNs),new(){Atr14=Number(i.Atr14),Ema20=Number(i.Ema20),Ema50=Number(i.Ema50),Ema200=Number(i.Ema200),BarEndNs=MaybeLong(i.BarEndNs),PublishedNs=MaybeLong(i.PublishedNs)},new(Present(i.Ema20),Present(i.Ema50),Present(i.Ema200),Present(i.Atr14)));}).ToImmutableArray();
  contract=p.Instruments.Single(x=>x.Root=="ES").Contract;open=Utc(p.Calendar.SessionOpenNs).UtcDateTime;flatten=Utc(Long(p.Calendar.FlattenNs!)).UtcDateTime;
 }
 static IEnumerable<DecodedRow> DecodeRows(BacktestingPreparedSessionPayload p)
 {
  if(p.CausalSource is not{} source)return p.ReplayRecords.Select(r=>new DecodedRow(r,null,null,r.Ordinal,r.TradePrice is{} price?Decimal(price):0));
  var quotes=new BacktestingPreparedQuoteCursor(p.QuoteSource);
  return source.Trades.Select((t,index)=>new DecodedRow(null,t,source,index+1,t.Price){Quote=quotes.At(t.AvailableNs),QuoteChannelBound=p.QuoteSource is not null});
 }
 static long PhysicalNs()=>checked((DateTimeOffset.UtcNow.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 /// <summary>Reuse immutable preparation/history; each financial Run owns its authority cache and claims.</summary>
 public EsDailyTypedWorkflowSession CreateFinancialSession(Func<long> physicalNow,string physicalClockDomain)
  =>new(context,new EsDailyRuntimePreparedPolicies(context,policies.Compatibility),physicalNow,physicalClockDomain);
 public EsDailyTypedWorkflowSession CreateFinancialSession(Func<long> physicalNow,string physicalClockDomain,
  string snapshotNamespace,string evaluationScope,IReadOnlyList<EsDailySnapshotAuxiliaryPublication> runtimeConfigurations)
 {
  if(runtimeConfigurations.Count==0)return CreateFinancialSession(physicalNow,physicalClockDomain);
  // This prepares frozen configuration, not an executable observation; actual capture still enforces each original cut/window.
  var preparation=new EsDailySnapshotCaptureTrigger(snapshotNamespace,evaluationScope,Guid.Empty,EventNs:long.MaxValue,
   KnowledgeCutNs:long.MaxValue,InstrumentFacts:context.Bindings.Values.First().Facts.InstrumentSession);
  var current=context.WithConfigurations(context.Bindings.Values.Select(b=>EsDailySnapshotAuxiliaryCapture.Apply(b.Facts,preparation,runtimeConfigurations)));
  return new(current,new EsDailyRuntimePreparedPolicies(current,policies.Compatibility),physicalNow,physicalClockDomain);
 }
}
