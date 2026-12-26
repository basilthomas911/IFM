using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class EmaRegimeWarmupRecoveryTests
{
 [Theory][InlineData("empty")][InlineData("gap")][InlineData("invalid")]
 public async Task Unusable_suffix_bootstraps_once_and_restart_reuses_committed_state(string reason)
 {
  using var f=new Fixture();var suffix=reason=="empty"?Array.Empty<FuturesTradeSessionBarReadModel>():f.Bars(48);
  if(reason=="invalid")suffix[0]=suffix[0] with{IsComplete=false};
  if(reason=="gap")f.Signal=f.Signal with{Metadata=f.Signal.Metadata with{MarketDataAsOfUtc=suffix[0].IntervalStartUtc.AddDays(-2)}};
  f.Market.ReadIndicatorSeedBarsAsync(f.Contract,TimeFrameType.FourHours,Arg.Any<CancellationToken>()).Returns(suffix);
  var bootstrap=f.Bars(300);f.Market.ReadEmaSeedBarsAsync(f.Contract,TimeFrameType.FourHours,300,Arg.Any<CancellationToken>()).Returns(bootstrap);
  f.Actors.RequestAsync<SeedFuturesEmaSignalsCommand,FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(),Arg.Any<CancellationToken>()).Returns(call=>{
   var command=call.Arg<SeedFuturesEmaSignalsCommand>();Assert.True(command.InitializeEma200);Assert.Equal(300,command.Observations.Length);Assert.All(command.Observations,b=>Assert.True(b.IsComplete&&b.IsValid));
   Assert.Equal(300,f.Db.MarketDataDb.ReceivedCalls().Count(c=>c.GetMethodInfo().Name=="TryWriteObservationAsync"));
   f.Signal=f.Signal with{Metadata=f.Signal.Metadata with{MarketDataAsOfUtc=bootstrap[^1].LastMarketEventUtc}};return new ServiceOk<Guid>(Guid.NewGuid());});
  using(var service=f.Create())Assert.True(await service.RestoreOrSeedAsync(f.Contract,TimeFrameType.Weekly,default));
  using(var restarted=f.Create())Assert.True(await restarted.RestoreOrSeedAsync(f.Contract,TimeFrameType.Weekly,default));
  await f.Market.Received(1).ReadEmaSeedBarsAsync(f.Contract,TimeFrameType.FourHours,300,Arg.Any<CancellationToken>());Assert.Single(f.Actors.ReceivedCalls());
 }
 [Theory][InlineData("empty")][InlineData("short")][InlineData("invalid")][InlineData("failure")]
 public async Task Failed_cold_recovery_keeps_existing_checkpoint_and_submits_no_seed(string reason)
 {
  using var f=new Fixture();var original=f.Signal;
  f.Market.ReadIndicatorSeedBarsAsync(f.Contract,TimeFrameType.FourHours,Arg.Any<CancellationToken>()).Returns(Array.Empty<FuturesTradeSessionBarReadModel>());
  var cold=reason=="empty"?Array.Empty<FuturesTradeSessionBarReadModel>():f.Bars(reason=="short"?199:300);if(reason=="invalid")cold[0]=cold[0] with{IsValid=false};
  if(reason=="failure")f.Market.ReadEmaSeedBarsAsync(f.Contract,TimeFrameType.FourHours,300,Arg.Any<CancellationToken>()).Returns(Task.FromException<FuturesTradeSessionBarReadModel[]>(new IOException("Qualified source unavailable")));
  else f.Market.ReadEmaSeedBarsAsync(f.Contract,TimeFrameType.FourHours,300,Arg.Any<CancellationToken>()).Returns(cold);
  using var service=f.Create();Assert.False(await service.RestoreOrSeedAsync(f.Contract,TimeFrameType.Weekly,default));Assert.Same(original,f.Signal);Assert.Empty(f.Actors.ReceivedCalls());
  Assert.DoesNotContain(f.Db.MarketDataDb.ReceivedCalls(),c=>c.GetMethodInfo().Name=="TryWriteObservationAsync"||c.GetMethodInfo().Name.StartsWith("Delete",StringComparison.Ordinal)||c.GetMethodInfo().Name.StartsWith("Clear",StringComparison.Ordinal));
  await f.Market.Received(1).ReadEmaSeedBarsAsync(f.Contract,TimeFrameType.FourHours,300,Arg.Any<CancellationToken>());
 }
 sealed class Fixture:IDisposable
 {
  readonly DateTimeOffset now=new(2026,11,19,16,31,0,TimeSpan.Zero);readonly CmeFuturesMarketSessionCalendar calendar=new();
  public string Contract{get;}="ES-RECOVERY-"+Guid.NewGuid().ToString("N");public IDbContextFactory Db{get;}=Substitute.For<IDbContextFactory>();public IMarketDataApi Market{get;}=Substitute.For<IMarketDataApi>();public IActorService Actors{get;}=Substitute.For<IActorService>();public FuturesEmaSignalReadModel Signal;
  public Fixture(){var series=MarketSeriesIdentity.ForContract(Contract);Signal=new(){Ema20=100,Ema50=99,Ema200=98,IsWarm=true,Metadata=new(){IsValid=true,ContractId=Contract,SignalKey=new(series,MarketAnalyticsSignalKind.Ema,TimeFrameType.FourHours,"ema"),MarketDataAsOfUtc=now.AddDays(-1)}};Db.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(series,calendar.GetValueDate(now),TimeFrameType.FourHours,Arg.Any<CancellationToken>()).Returns(_=>Signal);}
  public FuturesTradeSessionBarReadModel[] Bars(int count)=>RsiHistoricalSeedWindowModel.Create(TimeFrameType.FourHours,count,now,calendar).Select(w=>new FuturesTradeSessionBarReadModel{ContractId=Contract,TimeFrame=TimeFrameType.FourHours,MarketSeriesIdentity=MarketSeriesIdentity.ForContract(Contract),ValueDate=w.ValueDate,IntervalStartUtc=w.StartUtc,IntervalEndUtc=w.EndUtc,FirstMarketEventUtc=w.StartUtc,LastMarketEventUtc=w.EndUtc.AddMinutes(-1),Open=100,High=101,Low=99,Close=100,IsComplete=true,IsValid=true}).ToArray();
  public EmaRegimeWarmupService Create()=>new(Db,Market,Actors,calendar,new Clock(now),new RegimeDiscoveryExecutionOptions{CalculationPolicy=EmaStackRegimePolicy.Version},NullLogger<EmaRegimeWarmupService>.Instance,new TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal());
  public void Dispose(){}
 }
 sealed class Clock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
}
