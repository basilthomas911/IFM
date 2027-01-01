using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage.NormalBridge;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Backtesting.CaseCoverage.UnitTests;

public sealed class PortableHistoryBridgeTests
{
    sealed class SnapshotFact:FactAttribute
    {public SnapshotFact(){if(Environment.GetEnvironmentVariable("IFM_TEST_HISTORY_SNAPSHOT") is not{Length:>0})Skip="Requires explicitly retained history snapshot; no app/startup/lifecycle.";}}
    [SnapshotFact]
    public async Task Exact_normal_fixture_reads_bound_originals_without_original_absolute_paths_or_recalculation()
    {
        using var setup=Setup.Create();var before=setup.Fixture.Usage;
        var result=await setup.Reader.ReadAsync(setup.Command,default);
        Assert.Equal(setup.Command.EntityId.Date,result.Summary.Date);Assert.Equal(setup.Command.ManifestSha256,result.Provenance.ManifestSha256);
        Assert.Equal(before.HistoricalCalculations,setup.Fixture.Usage.HistoricalCalculations);Assert.Equal(0,setup.Fixture.Usage.HistoricalCalculations);Assert.Equal(1,setup.Fixture.Usage.CacheHits);
        Assert.Equal(setup.OriginalSha,Convert.ToHexStringLower(SHA256.HashData(setup.Manifest)));
    }
    [SnapshotFact]
    public async Task Changed_bound_bytes_wrong_owner_and_unframed_reads_fail_without_cache_hits()
    {
        using var setup=Setup.Create();setup.Clock.HasFrame=false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>setup.Reader.ReadAsync(setup.Command,default));setup.Clock.HasFrame=true;
        await Assert.ThrowsAsync<InvalidDataException>(()=>setup.Reader.ReadAsync(setup.Command with{EntityId=setup.Command.EntityId with{ScopeId=Guid.NewGuid()}},default));
        File.AppendAllText(setup.TradesPath,"changed");await Assert.ThrowsAsync<InvalidDataException>(()=>setup.Reader.ReadAsync(setup.Command,default));
        Assert.Equal(0,setup.Fixture.Usage.CacheHits);
    }
    sealed class Clock:TimeProvider,IMessageFrameClockIdentity
    {
        public bool HasFrame=true;public Guid OwnerRun=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid();public string ClockDomainId=>"backtesting/portable-source-proof";
        public Guid? RunId=>OwnerRun;public Guid? Generation=>OwnerGeneration;public Guid? ReplayFrameId=>HasFrame?Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"):null;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");
        public IDisposable EnterReplayFrame(Guid runId,Guid generation,Guid frameId)=>throw new NotSupportedException();
    }
    sealed class Setup:IDisposable
    {
        public string Root="";public byte[] Manifest=[];public string OriginalSha="";public EsDailyPreparedHistoryFixture Fixture=null!;public Clock Clock=new();public PortablePreparedHistoryArchiveReader Reader=null!;public ImportEsDailyArchiveSessionCommand Command=new();public string TradesPath="";
        public static Setup Create()
        {
            var self=new Setup();var snapshot=Environment.GetEnvironmentVariable("IFM_TEST_HISTORY_SNAPSHOT")!;
            self.Root=Path.Combine(Path.GetTempPath(),"ifm-portable-history-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(self.Root);
            self.Manifest=File.ReadAllBytes(Path.Combine(snapshot,"original-manifest.json"));self.OriginalSha=Convert.ToHexStringLower(SHA256.HashData(self.Manifest));
            using var manifest=JsonDocument.Parse(self.Manifest);var first=manifest.RootElement.GetProperty("Entries")[0];
            using var index=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(snapshot,"history-bindings.json")));
            var bindings=index.RootElement.GetProperty("entries").EnumerateArray().ToDictionary(row=>row.GetProperty("sha256").GetString()!,row=>new PreparedHistoryInputBinding(row.GetProperty("sha256").GetString()!,row.GetProperty("bytes").GetInt64(),Path.Combine(self.Root,row.GetProperty("sha256").GetString()!)),StringComparer.Ordinal);
            foreach(var prefix in new[]{"Trades","Warmup","OriginalProof"})
            {
                var sha=first.GetProperty(prefix+"Sha256").GetString()!;var declared=index.RootElement.GetProperty("entries").EnumerateArray().Single(row=>row.GetProperty("sha256").GetString()==sha);
                var bundleHash=declared.GetProperty("bundleSha256").GetString();var bundle=index.RootElement.GetProperty("bundles").EnumerateArray().Single(row=>row.GetProperty("sha256").GetString()==bundleHash);
                var files=Directory.GetFiles(snapshot,"inputs-*.zip");var path=files.Single(file=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))==bundleHash);
                using var zip=ZipFile.OpenRead(path);using var input=zip.GetEntry(sha)!.Open();using(var output=File.Create(bindings[sha].BoundPath))input.CopyTo(output);
                if(prefix=="Trades")self.TradesPath=bindings[sha].BoundPath;
            }
            var descriptor=JsonDocument.Parse(File.ReadAllBytes(Environment.GetEnvironmentVariable("IFM_TEST_HISTORY_DESCRIPTOR")!));var file=descriptor.RootElement;
            self.Fixture=EsDailyPreparedHistoryFixture.Load(file.GetProperty("Path").GetString()!,file.GetProperty("Bytes").GetInt64(),file.GetProperty("Sha256").GetString()!,self.OriginalSha,new(2026,11,4));
            var environment=Substitute.For<IHostEnvironment>();environment.EnvironmentName.Returns("Backtesting");var broker=Substitute.For<ITradeBroker>();broker.Environment.Returns(BrokerEnvironment.Emulator);
            self.Reader=new(self.Fixture,self.Manifest,self.OriginalSha,bindings,self.Root,new CmeFuturesMarketSessionCalendar(),self.Clock,environment,broker,self.Clock.OwnerRun,self.Clock.OwnerGeneration);
            self.Command=new(){EntityId=new(self.Clock.OwnerRun,DateOnly.Parse(first.GetProperty("Date").GetString()!),first.GetProperty("Contract").GetString()!,"RawWithInitialBarCalibration.v1"),EntryKey=first.GetProperty("Key").GetString()!,ManifestSha256=self.OriginalSha,CommandId=Guid.NewGuid()};return self;
        }
        public void Dispose()=>Directory.Delete(Root,true);
    }
}
