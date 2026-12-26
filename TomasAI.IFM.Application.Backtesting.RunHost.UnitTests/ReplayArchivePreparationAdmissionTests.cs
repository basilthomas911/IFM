using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayArchivePreparationAdmissionTests
{
    sealed class CaseFactAttribute:FactAttribute
    {public CaseFactAttribute(){if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY")))Skip="Requires pinned authored case/cache; starts no host or lifecycle.";}}

    [CaseFact]
    public async Task Ordinary_reader_consumes_pinned_cache_with_private_admission_without_scoping_normal_analytics()
    {
        var root=Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY")!;
        var json=new JsonSerializerOptions{Converters={new HarnessCaseConverter()}};
        var preset=JsonSerializer.Deserialize<ReplayApplicationPreset>(File.ReadAllBytes(Path.Combine(root,"preset.json")),json)!;
        var source=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Path.Combine(root,"source.json")))!;
        var clock=new ReplayTimeProvider(source.BusinessStartUtc,new(Guid.NewGuid(),1));
        var services=new ServiceCollection();ReplayAnalyticsComposition.Apply(services,clock,ordinaryAnalytics:true);
        Assert.DoesNotContain(services,row=>row.ServiceType==typeof(ApplicationAnalyticsScope));
        Assert.Empty(ReplayAnalyticsComposition.InactiveServices(true));
        Assert.Contains("EmaRegimeWarmupService/Daily",ReplayAnalyticsComposition.RequiredTimerOwners(true));
        var file=preset.PreparedHistoryFixture!;
        var fixture=EsDailyPreparedHistoryFixture.Load(file.Path,file.Bytes,file.Sha256,preset.HistoricalManifest.Sha256,source.ValueDate);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["EsDailyArchiveBootstrap:Enabled"]="true",["EsDailyArchiveBootstrap:ManifestPath"]=preset.HistoricalManifest.Path,
            ["EsDailyArchiveBootstrap:ManifestSha256"]=preset.HistoricalManifest.Sha256 }).Build();
        var env=Substitute.For<IHostEnvironment>();env.EnvironmentName.Returns("Backtesting");
        var broker=Substitute.For<ITradeBroker>();broker.Environment.Returns(BrokerEnvironment.Emulator);
        var calendar=new CmeFuturesMarketSessionCalendar();
        using var normalContainer=new SimpleInjector.Container();normalContainer.RegisterInstance<ITradeBroker>(broker);
        services.AddSingleton(normalContainer);services.AddSingleton<IConfiguration>(config);services.AddSingleton(env);services.AddSingleton<IMarketSessionCalendar>(calendar);services.AddSingleton(fixture);
        new ReplayArchivePreparationAdmission(clock).Apply(services);
        using var provider=services.BuildServiceProvider();
        Assert.Null(provider.GetService<ITradeBroker>()); // The normal broker belongs to SimpleInjector, not Microsoft DI.
        var reader=provider.GetRequiredService<IEsDailyArchiveImportReader>();
        using var manifest=JsonDocument.Parse(File.ReadAllBytes(preset.HistoricalManifest.Path));
        var entry=manifest.RootElement.GetProperty("Entries")[0];
        var command=new ImportEsDailyArchiveSessionCommand{EntityId=new(clock.Identity.RunId,DateOnly.Parse(entry.GetProperty("Date").GetString()!),entry.GetProperty("Contract").GetString()!,"RawWithInitialBarCalibration.v1"),
            ManifestSha256=preset.HistoricalManifest.Sha256,EntryKey=entry.GetProperty("Key").GetString()!,CommandId=Guid.NewGuid()};
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(command,default));
        using var frame=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,Guid.NewGuid());
        var result=await reader.ReadAsync(command,default);
        Assert.Equal(command.EntityId.Date,result.Summary.Date);Assert.Equal(command.ManifestSha256,result.Provenance.ManifestSha256);
        Assert.Equal(1,fixture.Usage.CacheHits);Assert.Equal(0,fixture.Usage.HistoricalCalculations);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(command with {ManifestSha256=new string('0',64)},default));
        Assert.Null(provider.GetService<ApplicationAnalyticsScope>());
    }

    [Fact]
    public async Task Preparation_admits_only_explicit_archive_verbs_while_trading_stays_blocked()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:25:00Z"),new(Guid.NewGuid(),1));
        Assert.Equal(GetEsDailySessionQuery.Actor,GetEsDailyHistoryQuery.Actor);
        var bootstrap=ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();new ReplayArchivePreparationAdmission(clock).Configure(bootstrap);bootstrap.Complete();
        await bootstrap.ActivateStartupAsync(default);
        bootstrap.DemandPreparationCommand(ActivateEsDailySessionCommand.Actor,ImportEsDailyArchiveSessionCommand.Verb);
        Assert.Throws<InvalidOperationException>(()=>bootstrap.DemandPreparationCommand(ActivateEsDailySessionCommand.Actor,ObserveEsDailyFramesCommand.Verb));
        Assert.False(bootstrap.BusinessIsActive);
    }
}
