using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using NSubstitute;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayHistoricalProviderTests
{
    internal sealed class Fixture : IDisposable
    {
        public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-history-provider-"+Guid.NewGuid().ToString("N"));
        public readonly ReplayTimeProvider Clock=new(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        public readonly CmeFuturesMarketSessionCalendar Calendar=new();
        public readonly MarketDataHistoricalRequest Request;
        public readonly DatabentoHistoricalOptions Options;
        public readonly HistoricalProviderRequest ProviderRequest;
        public readonly ReplayHistoricalProviderInput Input;
        public readonly HarnessRunScope Owner;
        public Fixture()
        {
            Directory.CreateDirectory(Root);Owner=new(Clock.Identity.RunId,1,Path.Combine(Root,"run"));Directory.CreateDirectory(Owner.MutableRoot);
            var series=MarketSeriesIdentity.ForContract("ES20261218");
            Request=new(){DataLoadAttemptId=Guid.NewGuid(),Series=[new(){SeriesIdentity=series,ContractId="ES20261218",Schema=HistoricalDataSchema.OhlcvOneMinute}],
                StartDate=new(2026,11,3),EndDate=new(2026,11,3),MaximumCostUsd=0,MaximumBytes=1_000_000,NormalizationVersion="controlled-provider.v1",RequestedBy="focused-test"};
            Options=new(){StagingRoot=Path.Combine(Owner.MutableRoot,"staging"),MaximumBatchRecords=1,SeriesProfiles=[new(){MarketSeriesIdentity=series.Format(),
                Dataset="GLBX.MDP3",Symbols=["ESZ6"],ContractId="ES20261218"}]};
            ProviderRequest=new ConfiguredHistoricalSeriesRequestResolver(Options,Calendar).Resolve(Request,Request.Series[0]);
            var records=Enumerable.Range(0,2).Select(index=>new HarnessObservation<HistoricalProviderRecord>("ES20261218",HistoricalDataSchema.OhlcvOneMinute.ToString(),index+1,
                ProviderRequest.StartUtc.AddMinutes(index),ProviderRequest.StartUtc.AddMinutes(index+1),1,"original-provider.v1",
                new(){Kind=HistoricalProviderRecordKind.Ohlcv,Symbol="ESZ6",InstrumentId="42",PublisherId="1",EventTimestampUtc=ProviderRequest.StartUtc.AddMinutes(index),
                    SourceSequence=index+1,Open=6000,High=6001,Low=5999,CloseOrPrice=6000.25m+index*.25m,VolumeOrSize=17})).ToArray();
            var bytes=JsonSerializer.SerializeToUtf8Bytes(records);File.WriteAllBytes(Path.Combine(Root,"records.json"),bytes);
            var source=new HarnessSource("original-history",HarnessSourceKind.HistoricalProviderRecords,"records.json",bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)),
                "HistoricalProviderRecord.v1","original-provider.v1",["ES20261218"],ProviderRequest.StartUtc,ProviderRequest.EndUtc,ProviderRequest.StartUtc.AddMinutes(1));
            Input=new(source,ProviderRequest,ProviderRequest.EndUtc);
        }
        public ReplayHistoricalProvider Provider()=>new(Root,[Input],Clock,Owner);
        public void Dispose()=>Directory.Delete(Root,true);
    }
    sealed class Sink : IHistoricalObservationSink
    {
        public readonly List<NormalizedHistoricalBatch> Batches=[];
        public ValueTask AcceptAsync(NormalizedHistoricalBatch batch,CancellationToken token){Batches.Add(batch);return ValueTask.CompletedTask;}
    }
    [Fact]
    public async Task Ordinary_loader_writes_original_observations_and_reuses_its_completed_request()
    {
        using var f=new Fixture();var api=new DatabentoHistoricalApi(f.Provider(),
            new ConfiguredHistoricalSeriesRequestResolver(f.Options,f.Calendar),f.Calendar,f.Options,f.Clock);
        var states=Substitute.For<IHistoricalDataLoaderStore>();
        var observations=Substitute.For<IHistoricalObservationStore>();var replay=Substitute.For<IHistoricalReplayPublisher>();
        HistoricalDataLoaderState? saved=null; var original=new List<FuturesTradeSessionBarReadModel>();
        states.GetAsync(Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(call=>
            ValueTask.FromResult(saved?.DataLoadAttemptId==call.Arg<Guid>()?saved:null));
        states.GetCompletedByRequestHashAsync(Arg.Any<string>(),Arg.Any<CancellationToken>()).Returns(call=>
            ValueTask.FromResult(saved?.Status==HistoricalDataLoaderStatus.Completed && saved.RequestSha256==call.Arg<string>()?saved:null));
        states.SaveAsync(Arg.Any<HistoricalDataLoaderState>(),Arg.Any<CancellationToken>()).Returns(call=>
            {saved=call.Arg<HistoricalDataLoaderState>();return ValueTask.CompletedTask;});
        observations.TryWriteObservationAsync(Arg.Any<FuturesTradeSessionBarReadModel>(),Arg.Any<CancellationToken>()).Returns(call=>
            {original.Add(call.Arg<FuturesTradeSessionBarReadModel>());return ValueTask.FromResult(true);});
        var loader=new HistoricalDataLoader(api,states,observations,replay,f.Calendar,f.Clock);
        var completed=await loader.ExecuteAsync(f.Request,default);
        Assert.Equal(HistoricalDataLoaderStatus.Completed,completed.Status);Assert.Empty(completed.Audit!.Gaps);
        Assert.Equal(new[]{6000.25m,6000.5m},original.Select(row=>row.Close));
        Assert.Same(completed,await loader.ExecuteAsync(f.Request with {DataLoadAttemptId=Guid.NewGuid()},default));
        Assert.Equal(2,original.Count);
        await replay.Received(2).PublishAsync(Arg.Any<NormalizedHistoricalBatch>(),Arg.Any<CancellationToken>());
        await observations.Received(1).TryWriteRawEodAsync(Arg.Any<FuturesEodObservationReadModel>(),Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task File_provider_uses_ordinary_acquisition_normalization_and_verified_staging()
    {
        using var f=new Fixture();var provider=f.Provider();var api=new DatabentoHistoricalApi(provider,
            new ConfiguredHistoricalSeriesRequestResolver(f.Options,f.Calendar),f.Calendar,f.Options,f.Clock);
        var estimate=await api.EstimateAsync(f.Request,default);Assert.Equal(0,estimate.EstimatedCostUsd);Assert.Equal(2,estimate.EstimatedRecords);
        Assert.Equal(f.ProviderRequest.EndUtc,await api.GetAvailableEndAsync(f.Request,default));
        var sink=new Sink();var result=await api.AcquireAsync(f.Request,new(){DataLoadAttemptId=f.Request.DataLoadAttemptId},sink,default);
        Assert.Equal(2,result.ObservationCount);Assert.Equal(2,sink.Batches.Count);Assert.All(sink.Batches,batch=>Assert.Single(batch.Observations));
        Assert.Equal(new[]{6000.25m,6000.5m},sink.Batches.SelectMany(batch=>batch.Observations).Select(row=>row.Close));
        Assert.All(sink.Batches.SelectMany(batch=>batch.Observations),row=>Assert.Equal("ES20261218",row.ContractId));
        Assert.StartsWith("file-replay:",result.ProviderJobId);
    }
    [Fact]
    public async Task Prepared_file_job_survives_provider_reconstruction_with_the_same_run_ownership()
    {
        using var f=new Fixture();var first=f.Provider();var accepted=await first.SubmitBatchAsync(f.ProviderRequest,default);
        var next=f.Provider();Assert.Equal(accepted,await next.GetBatchJobAsync(accepted.ProviderJobId,default));
        var file=Assert.Single(await next.ListBatchFilesAsync(accepted.ProviderJobId,default));
        var path=f.Owner.ResolveMutableFile("resumed/file.json");await next.DownloadBatchFileAsync(accepted.ProviderJobId,file,path,default);
        await using var reader=await next.OpenFileAsync(path,file.Schema,1,default);
        Assert.Single((await reader.ReadNextAsync(default))!.Records);Assert.Single((await reader.ReadNextAsync(default))!.Records);
        Assert.Null(await reader.ReadNextAsync(default));
    }
    [Fact]
    public async Task Persisted_job_cannot_be_restored_before_its_preparation_cut_or_with_modified_records()
    {
        using var f=new Fixture();var provider=f.Provider();var job=await provider.SubmitBatchAsync(f.ProviderRequest,default);
        var earlier=new ReplayTimeProvider(f.Clock.GetUtcNow().AddMinutes(-1),f.Clock.Identity);
        var rewind=new ReplayHistoricalProvider(f.Root,[f.Input],earlier,f.Owner);
        await Assert.ThrowsAsync<InvalidDataException>(()=>rewind.GetBatchJobAsync(job.ProviderJobId,default).AsTask());
        var path=Directory.GetFiles(f.Owner.ResolveMutableFile("historical-provider-jobs"),"*.json").Single();
        var node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        node["Job"]!["RecordCount"]=900;
        File.WriteAllText(path,node.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Provider().GetBatchJobAsync(job.ProviderJobId,default).AsTask());
    }
    [Fact]
    public async Task Foreign_requests_truncation_and_staging_escape_never_fall_back_to_a_live_provider()
    {
        using var f=new Fixture();var provider=f.Provider();
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>provider.EstimateAsync(f.ProviderRequest with {Dataset="XCBF.PITCH"},default).AsTask());
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>provider.EstimateAsync(f.ProviderRequest with {RecordLimit=1},default).AsTask());
        var job=await provider.SubmitBatchAsync(f.ProviderRequest,default);var file=Assert.Single(await provider.ListBatchFilesAsync(job.ProviderJobId,default));
        await Assert.ThrowsAsync<InvalidDataException>(()=>provider.DownloadBatchFileAsync(job.ProviderJobId,file,Path.Combine(f.Root,"outside.json"),default).AsTask());
        Assert.False(File.Exists(Path.Combine(f.Root,"outside.json")));
    }
}
