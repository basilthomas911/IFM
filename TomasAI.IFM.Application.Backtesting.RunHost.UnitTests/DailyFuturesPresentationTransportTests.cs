using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.Application.Event;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Ordinary producer/channel/cache, production observer routes and actual native Rust client/draw.
/// Storage/actor boundaries are controlled committed projections; no application startup or financial lifecycle.</summary>
public sealed class DailyFuturesPresentationTransportTests
{
    sealed class NativePresentationFactAttribute:FactAttribute
    {public NativePresentationFactAttribute(){if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_PRESENTATION_PROBE")))Skip="Requires isolated native UI presentation probe.";}}
    [NativePresentationFact]
    public async Task Ordinary_Outlook_and_ES_BB_VX_survive_actual_HTTP_native_caches_formatting_and_egui_draw()
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-daily-presentation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var owner=new HarnessRunScope(clock.Identity.RunId,clock.Identity.Generation,root);
        var consoleHistory=new HarnessPublicationHistory<StatusConsoleLoggedEvent>(owner,8192);
        var market=(IMarketDataDbContext)BacktestingShellChartProjectionTests.Store();var databases=Substitute.For<IDbContextFactory>();databases.MarketDataDb.Returns(market);
        var persisted=0;MarketOutlookReadModel? committed=null;
        market.UpsertMarketOutlookSnapshotAsync(Arg.Any<MarketOutlookReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>()).Returns(call=>
        {committed=call.Arg<MarketOutlookReadModel>();Interlocked.Increment(ref persisted);return Task.CompletedTask;});
        market.GetMarketOutlookSnapshotAsync(Arg.Any<string>(),Arg.Any<DateOnly>(),Arg.Any<CancellationToken>()).Returns(_=>committed);
        var actorProducer=Substitute.For<IActorProducer>();var supervisor=Substitute.For<IActorSupervisor>();supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(actorProducer);
        var console=Substitute.For<IStatusConsoleEventProducer>();console.IsRunning.Returns(true);
        console.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call=>{var value=call.Arg<StatusConsoleLoggedEvent>();consoleHistory.Append(owner,value.Id,value);return ValueTask.CompletedTask;});
        var metrics=new MarketOutlookProcessorMetrics();var channel=new MarketOutlookUpdateChannel(metrics,replay:registry,replayBinding:registry);
        var cache=new MarketOutlookHotCache();
        using var latest=new LatestMarketOutlookSnapshotPublisher(databases,supervisor,new(MarketOutlookSnapshotSource.DatabentoLive),NullLogger<LatestMarketOutlookSnapshotPublisher>.Instance,replayBinding:registry,replayEffects:registry);
        using var decorated=new MarketOutlookConsolePublisher(latest,console,clock,NullLogger<MarketOutlookConsolePublisher>.Instance,registry);
        using var processor=new MarketOutlookUpdateProcessor(channel,channel,cache,cache,decorated,metrics,NullLogger<MarketOutlookUpdateProcessor>.Instance,timeProvider:clock);
        using var container=new SimpleInjector.Container();container.RegisterInstance<IMarketOutlookHotCache>(cache);
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=[],EnvironmentName="Backtesting"});builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(databases);builder.Services.AddSingleton(container);builder.Services.AddSingleton(owner);builder.Services.AddSingleton(consoleHistory);
        builder.Services.AddSingleton<IApplicationStartupStatusStore>(new ApplicationStartupStatusStore());
        await using var app=builder.Build();var token=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var context=new BacktestingChartReadContext(clock.Identity.RunId,1,clock.WorkerGenerationId,Guid.NewGuid(),"ES20261218",new(2026,11,4),clock.GetUtcNow());
        var chartReader=new BacktestingMarketChartProjectionReader(market,vxContracts:_=>Task.FromResult(BacktestingShellChartProjectionTests.Contracts()),
            dailyBands:(read,_)=>Task.FromResult(BacktestingBollingerHistoryTests.History(read.ValueDate)),
            marketOpen:_=>new TomasAI.IFM.Domain.MarketData.Query.FuturesMarketSessionAuthority(clock).Current.IsMarketOpen);
        var charts=new BacktestingChartPublisher(clock.Identity.RunId,1,clock.WorkerGenerationId,()=>[context],chartReader,Path.Combine(root,"charts"));
        app.MapBacktestingReadonlySource(()=>new(app.Services,clock,()=>new MarketDataFeedRuntimeStatusReadModel{ActiveValueDate=context.ValueDate,ObservedAtUtc=clock.GetUtcNow(),IsRunning=true}),clock.Identity.RunId,1,context.Contract,new(token));
        app.MapBacktestingReadonlyCharts(()=>charts,clock.Identity.RunId,1,new(token));
        await latest.StartAsync(default);await decorated.StartAsync(default);await processor.StartAsync(default);
        try
        {
            async Task Publish(MarketOutlookUpdate update,long sequence)
            {
                var frame=barrier.BeginFrame(clock.Identity,sequence);using(registry.EnterRoot(frame))channel.Submit(update);frame.CompleteAfterDurableEffectsRegistered();
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));await barrier.WaitForQuiescenceAsync(deadline.Token);
            }
            var at=clock.GetUtcNow().UtcDateTime;
            await Publish(new EodMarketOutlookUpdate{UpdateId=Guid.NewGuid(),EntityId=new(context.Contract,context.ValueDate),ReceivedAtUtc=at,MarketDataAsOfUtc=at,
                Eod=new(context.Contract,context.ValueDate,"ES",6000m,6002m,5999m,6001.25m,1000)},1);
            await Publish(new VixPriceMarketOutlookUpdate{UpdateId=Guid.NewGuid(),EntityId=new(context.Contract,context.ValueDate),ReceivedAtUtc=at,MarketDataAsOfUtc=at,Price=18.25m},2);
            Assert.True(cache.TryGetCurrent(new(context.Contract,context.ValueDate),out var outlook));Assert.Equal(18.25m,outlook.VixFuturesPrice);
            await Publish(new BollingerBandMarketOutlookUpdate{UpdateId=Guid.NewGuid(),EntityId=new(context.Contract,context.ValueDate),ReceivedAtUtc=at,MarketDataAsOfUtc=at,
                Signal=BacktestingBollingerHistoryTests.Preview(clock)},3);
            Assert.Equal(3,persisted);await charts.PollOnceAsync(default);await app.StartAsync();
            var capability=Path.Combine(root,"observer.cap");await File.WriteAllTextAsync(capability,token);
            var descriptor=Path.Combine(root,"endpoint.json");await File.WriteAllBytesAsync(descriptor,JsonSerializer.SerializeToUtf8Bytes(new{
                runId=clock.Identity.RunId,generation=1,baseUrl=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single(),capabilityFile=capability}));
            var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_PRESENTATION_PROBE")!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add(descriptor);
            using var job=new BacktestingChildProcessJob();using var child=Process.Start(start)!;job.Assign(child);
            var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
            try{await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));}
            catch{await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(5));throw;}
            var result=await stdout;var errors=await stderr;Assert.True(child.ExitCode==0,$"Native presentation probe failed: {errors}");
            using var proof=JsonDocument.Parse(result);Assert.True(proof.RootElement.GetProperty("NativeEguiDraw").GetBoolean());
            Assert.Equal(3,persisted);Assert.Equal(0,barrier.OutstandingCount);Assert.Equal(2,consoleHistory.Read(owner,0,128).Items.Length);
            if(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_PRESENTATION_EVIDENCE") is {} evidence)await File.WriteAllTextAsync(evidence,result);
        }
        finally
        {
            await app.StopAsync();await processor.StopAsync(default);await decorated.StopAsync(default);await latest.StopAsync(default);
            Directory.Delete(root,true);
        }
    }
}
