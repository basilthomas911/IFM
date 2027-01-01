using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LiveColdOwnersReadiness(string? Contract,DateOnly SessionDate,bool CurrentContractAvailable,bool RootAuthorityAvailable,
 int ConfiguredTargets,bool HistoryAvailable,int CalendarTargets,string Diagnostic,ImmutableArray<string> MissingConfigurationReasons)
 {public bool OwnerDataReady=>CurrentContractAvailable&&RootAuthorityAvailable&&ConfiguredTargets==4&&HistoryAvailable&&CalendarTargets==4;}
public static partial class LiveReadOnlyPreparationSources
{
 /// <summary>Bounded genuine normal reads only; no SDK feed or source/strategy replay starts.</summary>
 public static async Task<LiveColdOwnersReadiness> InspectAsync(IServiceCollection collection,IConfiguration config,TimeProvider clock,IMarketSessionCalendar calendar,CancellationToken token=default)
 {
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(collection);
  _=await VerifyReadOnlySessionsAsync(collection,token).ConfigureAwait(false);
  return await InspectVerifiedAsync(collection,config,clock,calendar,token).ConfigureAwait(false);
 }
 internal static async Task<LiveColdOwnersReadiness> InspectVerifiedAsync(IServiceCollection collection,IConfiguration config,TimeProvider clock,IMarketSessionCalendar calendar,CancellationToken token=default)
 {
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(collection);using var services=collection.BuildServiceProvider();
  var date=calendar.GetValueDate(clock.GetUtcNow());var result=await services.GetRequiredService<IMarketDataQueryApi>().GetOnTheRunFuturesContractAsync("ES").WaitAsync(token).ConfigureAwait(false);
  if(!result.Success||result.Value is not{} current)return new(null,date,false,false,0,false,0,"Current ES owning query unavailable.",[]);
  var memory=new EsDailySnapshotPreparationMemory();using var owner=new EsDailySnapshotPreparationOwner(services,config,calendar,clock,NullLogger<EsDailySnapshotPreparationOwner>.Instance,memory);
  await owner.RefreshAsync(current.ContractId,date,token).ConfigureAwait(false);var now=checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  var projection=memory.Read(current.ContractId,date,now);if(projection is null)return new(current.ContractId,date,true,false,0,false,0,"No authorized normal preparation projection.",[]);
  var trigger=new EsDailySnapshotCaptureTrigger("IN04.ColdOwners.Inspect","IN04.ColdOwners.Inspect",Guid.NewGuid(),EventNs:now,KnowledgeCutNs:now,InstrumentFacts:projection.InstrumentSession,SignalCreatedNs:now,GeneratedNs:now);
  var independent=EsDailySnapshotPreparationProjection.CreateIndependent(projection,trigger);
  var publication=EsDailySnapshotCalendarPublication.ReadRuntime(services.GetRequiredService<MarketConditionCalendarFactsCache>(),trigger,current.ContractId,date,independent);
  var targets=projection.WorkflowTargets??ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty;
  var reasons=targets.Where(p=>p.Value.Configuration?.Status!=EsDailyFieldStatus.Present).Select(p=>p.Key+": "+(p.Value.Configuration?.Reason??"Configuration missing.")).ToImmutableArray();
  var completeHistory=projection.History is{} history&&history.GuardSessionsComplete==true&&history.Targets.Any(t=>t.Target==EsDailyStrategyCode.MorningBull&&t.Guard is not null)&&history.Targets.Where(t=>t.Target!=EsDailyStrategyCode.MorningBear).All(t=>t.H2?.SourceSessionsComplete==true);
  return new(current.ContractId,date,true,projection.Configuration.Status==EsDailyFieldStatus.Present,targets.Count(p=>p.Value.Configuration?.Status==EsDailyFieldStatus.Present),completeHistory,
   publication?.Targets.Count(p=>p.Value.Market?.Value?.EventCoverageReceipt.Status==EsDailyFieldStatus.Present)??0,projection.Diagnostic,reasons);
 }
}
