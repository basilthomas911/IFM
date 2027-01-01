using System.Collections.Immutable;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace IFM.Qualification.EsDailyLiveSource;

public sealed record LiveCurrentFactsCapture(LiveCurrentInstrumentReference Reference,Guid OriginalEpoch,
 ImmutableArray<LivePrefixTrade> Prefix,ImmutableArray<LivePrefixCohort> Cohorts,
 ImmutableArray<FuturesEmaSourceObservation> Ema,ImmutableArray<FuturesAtrSourceObservation> Atr,EsDailyFrozenInputs LatestInputs)
 {public LiveOwnerBootstrapProvenance? Bootstrap{get;init;}}
public sealed record LiveOwnerBootstrapProvenance(string Model,long ReplayStartNs,long NativeOwnerStartNs,Guid OriginalSdkEpoch,string Scope);
/// <summary>Explicit owning export, not an implementation that substitutes test/historical data. Missing owner means not ready.</summary>
public interface ILiveCurrentFactsCapture
{Task<LiveCurrentFactsCapture> ReadAsync(string currentContract,DateOnly session,CancellationToken cancellationToken);}
public sealed record LivePreparationCaptureReceipt(string ManifestPath,string ManifestSha256,string Contract,DateOnly SessionDate,long CapturedAtNs,long ValidUntilNs);

/// <summary>One explicit cold capture using the normal preparation owner and actual read-only source APIs.
/// Never starts its BackgroundService, a broker, transport, financial owner or Development application.</summary>
public static class LiveSessionPreparationCapture
{
 public static async Task<LivePreparationCaptureReceipt> CaptureAsync(IServiceCollection readOnlyServices,IConfiguration configuration,
   IMarketSessionCalendar calendar,TimeProvider clock,string outputDirectory,CancellationToken token=default)
 {
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(readOnlyServices);
  _=await LiveReadOnlyPreparationSources.VerifyReadOnlySessionsAsync(readOnlyServices,token).ConfigureAwait(false);
  return await CaptureVerifiedAsync(readOnlyServices,configuration,calendar,clock,outputDirectory,token).ConfigureAwait(false);
 }
 internal static async Task<LivePreparationCaptureReceipt> CaptureVerifiedAsync(IServiceCollection readOnlyServices,IConfiguration configuration,
   IMarketSessionCalendar calendar,TimeProvider clock,string outputDirectory,CancellationToken token=default)
 {
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(readOnlyServices);
  if(!Path.IsPathFullyQualified(outputDirectory)||Directory.Exists(outputDirectory)||File.Exists(outputDirectory))throw new InvalidDataException("A fresh absolute cold-capture directory is required.");
  var exchangeCalendar=LivePreparationBindings.ReadCalendar(configuration);
  using var services=readOnlyServices.BuildServiceProvider();
  var source=services.GetService<ILiveCurrentFactsCapture>();
  var market=services.GetRequiredService<IMarketDataQueryApi>();
  var current=await market.GetOnTheRunFuturesContractAsync("ES").WaitAsync(token).ConfigureAwait(false);
  if(!current.Success||current.Value is not{} front)throw new InvalidDataException("IN04.LIVE.CURRENT_CONTRACT_UNAVAILABLE");
  var date=calendar.GetValueDate(clock.GetUtcNow());var memory=new EsDailySnapshotPreparationMemory();
  using var owner=new EsDailySnapshotPreparationOwner(services,configuration,calendar,clock,NullLogger<EsDailySnapshotPreparationOwner>.Instance,memory);
  var now=Ns(clock.GetUtcNow());
  if(source is null){
   if(!front.OnTheRun||!front.IsValid||front.Dataset!="GLBX.MDP3"||front.PublisherId is not{} publisher||publisher==0||front.InstrumentId is not{} instrument||instrument==0||string.IsNullOrWhiteSpace(front.RawSymbol)||string.IsNullOrWhiteSpace(front.RawDefinitionReference))throw new InvalidDataException("IN04.LIVE.OWNING_CURRENT_REFERENCE_UNAVAILABLE");
   var currentReference=new LiveCurrentInstrumentReference(front.ContractId,front.RawSymbol,publisher,instrument,date,now,"Normal.IMarketDataQueryApi.GetOnTheRunFuturesContractAsync",front.RawDefinitionReference);
   var replayStart=Ns(clock.GetUtcNow().AddHours(-23)); replayStart=replayStart/(300L*1_000_000_000)*(300L*1_000_000_000);
   var seed=LiveBootstrapBarSeed.Read(configuration,currentReference,replayStart,calendar,clock);
   source=new NativeReplayLiveCurrentFactsCapture(currentReference,calendar,clock,replayStart,ct=>LivePreparationReplaySource.ReadAsync(currentReference,replayStart,120000,ct,calendar),seed);
  }
  var raw=await source.ReadAsync(front.ContractId,date,token).ConfigureAwait(false);
  var barEnd=raw.LatestInputs.Observation.EmaBarEndUtc??throw new InvalidDataException("IN04.LIVE.CURRENT_COHORT_UNAVAILABLE");
  var expiry=Ns(new DateTimeOffset(barEnd.AddMinutes(5),TimeSpan.Zero));
  await owner.RefreshUntilAsync(front.ContractId,date,barEnd.AddMinutes(5),token).ConfigureAwait(false);
  now=Ns(clock.GetUtcNow());
  var projection=memory.Read(front.ContractId,date,now)??throw new InvalidDataException("IN04.LIVE.AUTHORIZED_PREPARATION_UNAVAILABLE");
  if(projection.WorkflowTargets is null||projection.InstrumentSession?.Value?.Contract.Value!=front.ContractId||projection.Session!=date)
   throw new InvalidDataException("IN04.LIVE.AUTHORIZED_PREPARATION_INCOMPLETE");
  var scope=Guid.NewGuid();var ns="IN04.Live."+scope.ToString("N");const string evaluation="IN04.Live.Nonfinancial.v1";
  var trigger=new EsDailySnapshotCaptureTrigger(ns,evaluation,Guid.NewGuid(),EventNs:now,KnowledgeCutNs:now,InstrumentFacts:projection.InstrumentSession,SignalCreatedNs:now,GeneratedNs:now);
  var independent=EsDailySnapshotPreparationProjection.CreateIndependent(projection,trigger);
  var calendarFacts=services.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionCalendarFactsCache>();
  var calendarPublication=EsDailySnapshotCalendarPublication.ReadRuntime(calendarFacts,trigger,front.ContractId,date,independent)
   ??throw new InvalidDataException("IN04.LIVE.ACTUAL_CALENDAR_COVERAGE_UNAVAILABLE");
  independent=independent.Add(calendarPublication);
  var templates=Enum.GetValues<EsDailyStrategyCode>().Select(strategy=>EsDailySnapshotAuxiliaryCapture.Apply(
    TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeCaptureOwner.MissingFacts(trigger,strategy,"No live source cut captured during cold preparation."),trigger,independent)).ToImmutableArray();
  if(raw.Bootstrap is{} model){
   var provenance=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"model",new EsDailyCanonicalValue.String(model.Model)},{"scope",new EsDailyCanonicalValue.String(model.Scope)},{"originalSdkEpoch",new EsDailyCanonicalValue.String(model.OriginalSdkEpoch.ToString("D"))},{"isolatedNativeOwnerEpoch",new EsDailyCanonicalValue.String(raw.OriginalEpoch.ToString("D"))},{"nativeOwnerStartNs",new EsDailyCanonicalValue.Integer(model.NativeOwnerStartNs.ToString(System.Globalization.CultureInfo.InvariantCulture))},{"sourceReplayStartNs",new EsDailyCanonicalValue.Integer(model.ReplayStartNs.ToString(System.Globalization.CultureInfo.InvariantCulture))}}.ToImmutableArray());
   templates=templates.Select(t=>t with{Extensions=t.Extensions.SetItem("IN04.LiveBootstrap.Provenance.v1",provenance)}).ToImmutableArray();
  }
  var auxiliary=new EsDailySnapshotAuxiliaryPublication(ns,evaluation,front.ContractId,date.ToString("yyyy-MM-dd"),"NormalOwningPreparationCapture/"+projection.AuthorityHash,now,0,
   templates.ToImmutableDictionary(t=>t.Identity.StrategyCode,t=>new EsDailySnapshotAuxiliaryTarget{InstrumentSession=t.InstrumentSession,Configuration=t.Configuration,Catalog=t.Catalog,Preparation=t.Preparation,MorningBullGuard=t.MorningBull.Value?.Guard,History=t.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>t.MorningBull.Value?.History,EsDailyStrategyCode.AfternoonBullFade=>t.AfternoonBullFade.Value?.History,EsDailyStrategyCode.AfternoonBearExtension=>t.AfternoonBearExtension.Value?.History,_=>null},Market=t.Market,Extensions=t.Extensions}));
  // All exports are immutable measured owner facts. A manifest and SHA never authenticate future live continuity.
  Directory.CreateDirectory(outputDirectory);
  var origin=raw.Bootstrap is null?"ActualNormalOwnerColdCapture.v1":"NormalReadOwners+IsolatedSdkDerivedBootstrap.v1/"+raw.Bootstrap.Model;
  LivePreparationArtifact Save<T>(string name,T value,string identity){var bytes=EsDailyBinaryAuditCodec.Encode(value);var path=Path.Combine(outputDirectory,name+".mpk");File.WriteAllBytes(path,bytes);return new(path,Convert.ToHexStringLower(SHA256.HashData(bytes)),origin,identity);}
  var chunks=raw.Prefix.Chunk(4096).Select((c,i)=>Save("prefix-"+i,c.ToImmutableArray(),raw.OriginalEpoch.ToString("D"))).ToImmutableArray();
  var manifest=new LiveSessionPreparationManifest(LivePreparedSession.Version,front.ContractId,raw.Reference.RawSymbol,raw.Reference.PublisherId,raw.Reference.InstrumentId,date,raw.OriginalEpoch,scope,ns,evaluation,now,expiry,
   Save("current-reference",raw.Reference,raw.Reference.OriginalIdentity),templates.Select((t,i)=>Save("template-"+i,t,projection.AuthorityHash)).ToImmutableArray(),Save("auxiliary",auxiliary,projection.AuthorityHash),chunks,
   raw.Ema.Select((p,i)=>Save("ema-"+i,p,p.OriginalEventId.ToString("D"))).ToImmutableArray(),raw.Atr.Select((p,i)=>Save("atr-"+i,p,p.OriginalEventId.ToString("D"))).ToImmutableArray(),Save("frozen",raw.LatestInputs,raw.LatestInputs.Observation.EmaObservationId.ToString("D")),Save("prefix-cohorts",raw.Cohorts,raw.OriginalEpoch.ToString("D")))
   {Bootstrap=raw.Bootstrap is{} proof?Save("bootstrap-provenance",proof,proof.OriginalSdkEpoch.ToString("D")):null,
    ExchangeCalendar=Save("exchange-calendar",exchangeCalendar.Input,exchangeCalendar.Sha256) with{OwningSource="ExplicitPinnedExchangeCalendar.v1"}};
  var result=Save("manifest",manifest,scope.ToString("D"));_ = LivePreparedSession.Load(result.Path,clock,result.Sha256);
  return new(result.Path,result.Sha256,front.ContractId,date,now,expiry);
 }
 static long Ns(DateTimeOffset value)=>checked((value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
}



