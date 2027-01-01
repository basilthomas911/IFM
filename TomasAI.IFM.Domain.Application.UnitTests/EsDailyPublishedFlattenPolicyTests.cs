using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Application.UnitTests;
public sealed class EsDailyPublishedFlattenPolicyTests
{
 static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
 sealed class Calendar(bool shortened=false):IMarketSessionCalendar
 {
  readonly CmeFuturesMarketSessionCalendar basis=new();
  public DateOnly GetValueDate(DateTimeOffset at)=>basis.GetValueDate(at);
  public bool IsTradingDate(DateOnly date)=>basis.IsTradingDate(date);
  public MarketSessionBounds GetSession(DateOnly date)=>basis.GetSession(date) with{EndUtc=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(shortened?13:16,0)),Eastern))};
 }
 static EsDailyStrategyParameterSet[] Policies(int minute=945)=>Enum.GetValues<EsDailyStrategyKind>().Select(k=>EsDailyStrategyParameterSet.Create(k) with{ParameterSetId=Guid.NewGuid(),Version=1,FlattenMinute=minute,Workflow=EsDailyExecutionCatalog.Workflow(k)}).ToArray();
 [Theory][InlineData("2026-01-15",20)][InlineData("2026-07-15",19)][InlineData("2026-03-06",20)][InlineData("2026-03-09",19)][InlineData("2026-11-02",20)]
 public void Published_1545_cutoff_uses_Eastern_time_across_DST(string day,int hour)
 {
  var date=DateOnly.Parse(day);Assert.Equal(new DateTime(date.Year,date.Month,date.Day,hour,45,0,DateTimeKind.Utc),EsDailySessionCoordinator.FlattenAt(new Calendar(),date,Policies()));
  Assert.All(Enum.GetValues<EsDailyStrategyKind>(),k=>Assert.Equal(945,EsDailyStrategyParameterSet.Create(k).FlattenMinute));
 }
 [Fact]public void Shortened_1245_and_historical_1555_remain_compatible()
 {
  Assert.Equal(new DateTime(2026,11,27,17,45,0,DateTimeKind.Utc),EsDailySessionCoordinator.FlattenAt(new Calendar(true),new(2026,11,27),Policies()));
  var old=Policies(955);Assert.Equal(new DateTime(2026,1,15,20,55,0,DateTimeKind.Utc),EsDailySessionCoordinator.FlattenAt(new Calendar(),new(2026,1,15),old));
  foreach(var p in old){var restored=MessagePackSerializer.Deserialize<EsDailyStrategyParameterSet>(MessagePackSerializer.Serialize(p));Assert.Equal(955,restored.FlattenMinute);Assert.Empty(new EsDailyParameterModel(ParameterSchemaRegistry.EsDailyStrategyComponent).ValidateTyped(ParameterSetValue.From(restored),1));}
  foreach(var p in Policies())Assert.Empty(new EsDailyParameterModel(ParameterSchemaRegistry.EsDailyStrategyComponent).ValidateTyped(ParameterSetValue.From(p),1));
 }
 [Fact]public void Mixed_or_unknown_cutoffs_reject_and_entry_windows_stay_unchanged()
 {
  var p=Policies();p[0]=p[0] with{FlattenMinute=955};Assert.Throws<InvalidOperationException>(()=>EsDailyFlattenPolicy.RequireRegularMinute(p));Assert.Throws<InvalidOperationException>(()=>EsDailyFlattenPolicy.RequireRegularMinute(Policies(950)));
  Assert.Equal(new[]{new EsDailyWindow(570,660)},EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBull).EntryWindows);Assert.Equal(new[]{new EsDailyWindow(810,945)},EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBearExtension).EntryWindows);Assert.Equal(new[]{new EsDailyWindow(810,900),new EsDailyWindow(900,945)},EsDailyStrategyParameterSet.CreateHistoricalSplit(EsDailyStrategyKind.AfternoonBearExtension).EntryWindows);
 }
 [Theory][InlineData(EsDailyStrategyKind.MorningBull)][InlineData(EsDailyStrategyKind.MorningBear)][InlineData(EsDailyStrategyKind.AfternoonBullFade)][InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
 public void Independent_clock_exits_latest_strategy_at_1545_without_ITI_or_price_event(EsDailyStrategyKind strategy)
 {
  var date=new DateOnly(2026,11,9);var morning=strategy is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear;var fillAt=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(morning?10:14,0)),Eastern);var flat=EsDailySessionCoordinator.FlattenAt(new Calendar(),date,Policies());var ns=(fillAt.Ticks-DateTime.UnixEpoch.Ticks)*100;var decision=Guid.NewGuid();var execution=Guid.NewGuid();var epoch=Guid.NewGuid();var bear=strategy==EsDailyStrategyKind.MorningBear;var threshold=strategy is EsDailyStrategyKind.MorningBear or EsDailyStrategyKind.AfternoonBearExtension?15:10;
  var input=new EsDailyFillProtectionInput(decision,EsDailyPolicyIds.For(strategy),"ES20261218",date,epoch,strategy==EsDailyStrategyKind.MorningBull?1:-1,1,ns-100,threshold,bear?35:threshold,strategy==EsDailyStrategyKind.AfternoonBullFade?90:null,fillAt.AddMinutes(30),flat,bear?1750:null);
  if(bear)input=input with{ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBear1750};
  if(strategy==EsDailyStrategyKind.MorningBull)input=input with{ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050,FrozenEntryThresholdExitFacts=new(ns,execution,decision,10,10,Guid.Empty,1,ns-100,Guid.Empty,0,new('a',64),29.48m,"Research.IBKR.LegacyDateFees.OneTickPerSide.SeparateCost.v1","ActualFillPerOneES.SeparateModeledExecutionCost"){RamSource=new("PreparedHistorical",epoch,1)}};
  var state=EsDailyMonitoring.Start(input,execution,100,ns,2,bear?35:threshold,true,flat,14.74m);Assert.Null(state.ExitReason);Assert.Null(EsDailyMonitoring.OnClock(state,flat.AddTicks(-1)).ExitReason);
  var closed=EsDailyMonitoring.OnClock(state,flat);Assert.Equal("PLAN.ES_DAILY.SESSION_FLATTEN",closed.ExitReason);Assert.Equal((flat.Ticks-DateTime.UnixEpoch.Ticks)*100,closed.ExitNs);Assert.Equal(state.LastOrdinal,closed.LastOrdinal);Assert.Equal(state.LastNs,closed.LastNs);
 }
}
