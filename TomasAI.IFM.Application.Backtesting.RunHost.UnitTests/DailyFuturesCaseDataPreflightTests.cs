using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class DailyFuturesCaseDataPreflightTests
{
    sealed class AuthoredCaseFactAttribute:FactAttribute
    {public AuthoredCaseFactAttribute(){if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY")))Skip="Requires an independently materialized authored Daily futures case; no development or lifecycle starts.";}}
    static (ReplayApplicationPreset Preset,ReplayEsDataset Source) Read()
    {
        var directory=Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY")!;
        var json=new JsonSerializerOptions{Converters={new HarnessCaseConverter()}};
        return(JsonSerializer.Deserialize<ReplayApplicationPreset>(File.ReadAllBytes(Path.Combine(directory,"preset.json")),json)!,
            JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Path.Combine(directory,"source.json")),json)!);
    }
    [AuthoredCaseFact]
    public async Task Actual_current_session_has_48_strict_completed_five_minute_seed_bars_without_quiet_minute_fill()
    {
        var (_,source)=Read();var clock=new ReplayTimeProvider(source.BusinessStartUtc,new(Guid.NewGuid(),1));
        var archives=new List<ReplayWarmupBarArchive>();
        foreach(var input in new[]{source.Warmup}.Concat((source.AdditionalWarmup??[]).Select(row=>row.Prepared)))
            archives.Add(await ReplayWarmupBarArchive.OpenAsync(input,clock,default));
        var archive=ReplayWarmupBarArchive.Merge(archives,clock);var calendar=new CmeFuturesMarketSessionCalendar();
        var cut=source.BusinessStartUtc.AddSeconds(-30);
        var bars=archive.ReadSeed(source.Contract,TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.FiveMinutes,48,false,calendar,cut);
        Assert.Equal(48,bars.Length);
        Assert.All(bars,bar=>{Assert.True(bar.IsComplete&&bar.IsValid);Assert.True(bar.IntervalEndUtc<=cut);Assert.Equal(source.ValueDate,bar.ValueDate);});
        Assert.All(bars.Zip(bars.Skip(1)),pair=>Assert.Equal(pair.First.IntervalEndUtc,pair.Second.IntervalStartUtc));
    }
    [AuthoredCaseFact]
    public async Task All_file_bound_startup_loaders_pass_before_any_infrastructure_is_admitted()
    {
        var (preset,source)=Read();
        await ReplayCaseFilePreflight.ValidateAsync(source,preset);
    }
    [AuthoredCaseFact]
    public void Actual_authored_case_has_normal_three_contract_sources_published_scope_and_independent_financial_oracle()
    {
        var (preset,source)=Read();Assert.Equal("DailyFutures.v1",preset.WorkloadProfile);Assert.Equal(2,preset.Version);
        HarnessCaseReader.Validate(preset.CaseData!);ReplayNormalMarketCoverage.RequireDataset(preset.CaseData!,source);
        var archive=new ReplayParameterImportArchive(File.ReadAllBytes(preset.ParameterImport!.Path),preset.ParameterImport.Sha256);
        ReplayParameterStartupPreparation.RequirePinnedPublications(preset.CaseData!,archive);
        Assert.Single(preset.CaseData!.WorkflowAssignments!);Assert.NotNull(preset.PreparedHistoryFixture);
        Assert.Equal(1,preset.CaseData.Lifecycle.SignedQuantity);Assert.Equal(HarnessPnlSign.Profit,preset.CaseData.Lifecycle.PnlSign);
    }
    [AuthoredCaseFact]
    public async Task Cold_reference_archives_preserve_causal_identity_and_original_availability()
    {
        var (_,source)=Read();var reference=new ReplayReferenceData(source.ReferenceData!,new(source.BusinessStartUtc,new(Guid.NewGuid(),1)));
        _=await reference.GetAsync(source.ValueDate,source.ValueDate,new HashSet<string>{"US"});
        Assert.NotNull(await reference.GetLatestAsync(source.ValueDate));
    }
    [AuthoredCaseFact]
    public async Task Normal_daily_history_loader_materializes_actual_case_continuation_EOD_without_duplicate_writes()
    {
        var (_,source)=Read();var package=source.Historical!;
        var root=Path.Combine(Path.GetTempPath(),"ifm-case-data-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var clock=new ReplayTimeProvider(source.BusinessStartUtc,new(Guid.NewGuid(),1));var owner=new HarnessRunScope(clock.Identity.RunId,1,root);
            var calendar=new CmeFuturesMarketSessionCalendar();var options=new DatabentoHistoricalOptions{SeriesProfiles=package.Profiles,StagingRoot=Path.Combine(root,"staging")};
            var provider=new ReplayHistoricalProvider(package.PackageRoot,package.Inputs,clock,owner);
            var api=new DatabentoHistoricalApi(provider,new ConfiguredHistoricalSeriesRequestResolver(options,calendar),calendar,options,clock);
            var states=Substitute.For<IHistoricalDataLoaderStore>();var observations=Substitute.For<IHistoricalObservationStore>();var replay=Substitute.For<IHistoricalReplayPublisher>();
            HistoricalDataLoaderState? saved=null;var daily=new List<FuturesEodObservationReadModel>();
            states.GetAsync(Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(call=>ValueTask.FromResult(saved?.DataLoadAttemptId==call.Arg<Guid>()?saved:null));
            states.GetCompletedByRequestHashAsync(Arg.Any<string>(),Arg.Any<CancellationToken>()).Returns(call=>ValueTask.FromResult(saved?.Status==HistoricalDataLoaderStatus.Completed&&saved.RequestSha256==call.Arg<string>()?saved:null));
            states.SaveAsync(Arg.Any<HistoricalDataLoaderState>(),Arg.Any<CancellationToken>()).Returns(call=>{saved=call.Arg<HistoricalDataLoaderState>();return ValueTask.CompletedTask;});
            observations.TryWriteObservationAsync(Arg.Any<FuturesTradeSessionBarReadModel>(),Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(true));
            observations.TryWriteRawEodAsync(Arg.Any<FuturesEodObservationReadModel>(),Arg.Any<CancellationToken>()).Returns(call=>{daily.Add(call.Arg<FuturesEodObservationReadModel>());return ValueTask.FromResult(true);});
            var series=MarketSeriesIdentity.ForFuturesSeries(new FuturesSeriesId("ES","calendar-front","unadjusted",1));
            var request=new MarketDataHistoricalRequest{DataLoadAttemptId=Guid.NewGuid(),Series=[new(){SeriesIdentity=series,Schema=HistoricalDataSchema.OhlcvDaily}],
                StartDate=source.ValueDate.AddYears(-1),EndDate=source.ValueDate.AddDays(-1),MaximumCostUsd=10,MaximumBytes=64*1024*1024,NormalizationVersion="historical-daily-v1",RequestedBy="DailyCaseDataQualification"};
            var loader=new HistoricalDataLoader(api,states,observations,replay,calendar,clock);var result=await loader.ExecuteAsync(request,default);
            Assert.Equal(HistoricalDataLoaderStatus.Completed,result.Status);Assert.Empty(result.Audit!.Gaps);Assert.True(daily.Count>=200);
            Assert.All(daily,bar=>{Assert.Equal(series,bar.MarketSeriesIdentity);Assert.True(bar.IsComplete&&bar.IsValid);Assert.True(bar.SessionEndUtc<=clock.GetUtcNow());
                var bounds=RsiHistoricalSeedWindowModel.GetSession(calendar,bar.ValueDate);Assert.Equal(bounds.StartUtc,bar.SessionStartUtc);Assert.Equal(bounds.EndUtc,bar.SessionEndUtc);});
            var expected=Enumerable.Range(0,source.ValueDate.DayNumber-request.StartDate.DayNumber).Select(offset=>request.StartDate.AddDays(offset)).Where(calendar.IsTradingDate).ToArray();
            Assert.Equal(expected,daily.Select(row=>row.ValueDate).Order().ToArray());
            var queryStart=source.ValueDate.AddDays(-365);var queryRows=daily.Where(row=>row.ValueDate>=queryStart&&row.ValueDate<source.ValueDate).ToArray();
            Assert.True(queryRows.Length>=239);
            var bb=TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Query.Model.FuturesBollingerBandHistoryCalculator.Calculate(queryRows,source.ValueDate,40);
            Assert.Equal(40,bb.Length);Assert.All(bb,row=>{Assert.True(row.Metadata.IsValid);Assert.True(row.Metadata.ValueDate<source.ValueDate);});
            Assert.Equal(source.ValueDate.AddDays(-1),daily.Max(row=>row.ValueDate));
            var count=daily.Count;Assert.Same(result,await loader.ExecuteAsync(request with{DataLoadAttemptId=Guid.NewGuid()},default));Assert.Equal(count,daily.Count);
        }
        finally{Directory.Delete(root,true);}
    }
}
