using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Clearly synthetic scope/fixture tests. No database, broker, order or profitability evidence.</summary>
public sealed class EsDailyPreparedHistoryFixtureTests
{
    [Fact]
    public async Task One_cold_fixture_reuses_identical_features_for_distinct_scopes_and_checks_original_bytes()
    {
        using var f=new Fixture();var file=await f.Prepare();
        var a=EsDailyPreparedHistoryFixture.Load(file.Path,file.Bytes,file.Sha256,f.ManifestSha,f.ValueDate);
        var b=EsDailyPreparedHistoryFixture.Load(file.Path,file.Bytes,file.Sha256,f.ManifestSha,f.ValueDate);
        var left=new List<EsDailyHistorySession>();var right=new List<EsDailyHistorySession>();
        foreach(var entry in f.Entries)
        {
            var x=a.Read(f.Command(entry,Guid.NewGuid()),entry,f.Calendar);
            var y=b.Read(f.Command(entry,Guid.NewGuid()),entry,f.Calendar);
            Assert.Equal(JsonSerializer.Serialize(x),JsonSerializer.Serialize(y));Assert.Equal(Guid.Empty,x.Summary.CompletionEventId);
            left.Add(x.Summary with {CompletionEventId=Guid.NewGuid(),CompletionStreamVersion=1,CompletionEventLogId=left.Count+1});
            right.Add(y.Summary with {CompletionEventId=Guid.NewGuid(),CompletionStreamVersion=1,CompletionEventLogId=right.Count+1});
        }
        Assert.Equal(a.VerifyImported(new(new(Guid.NewGuid(),"RawWithInitialBarCalibration.v1"),1,left.ToArray(),[])),
            b.VerifyImported(new(new(Guid.NewGuid(),"RawWithInitialBarCalibration.v1"),1,right.ToArray(),[])));
        Assert.Equal(file.Sessions,a.Usage.CacheHits);Assert.Equal(0,a.Usage.HistoricalCalculations);
        Assert.Empty(left.Select(x=>x.CompletionEventId).Intersect(right.Select(x=>x.CompletionEventId)));
        await Assert.ThrowsAsync<IOException>(()=>f.Prepare());
    }

    [Theory][InlineData("manifest")][InlineData("implementation")][InlineData("schema")][InlineData("date")][InlineData("corrupt")]
    public async Task Changed_inputs_code_schema_or_corrupt_derived_data_cannot_be_reused(string change)
    {
        using var f=new Fixture();var file=await f.Prepare();var sha=file.Sha256;var bytes=file.Bytes;var manifest=f.ManifestSha;var date=f.ValueDate;
        if(change=="manifest")manifest=new('a',64);
        else if(change=="date")date=date.AddDays(1);
        else if(change=="corrupt")await File.AppendAllTextAsync(file.Path," ");
        else
        {
            var data=JsonSerializer.Deserialize<EsDailyPreparedHistoryData>(await File.ReadAllBytesAsync(file.Path))!;
            data=change=="schema"?data with {Version=2}:data with {ImplementationSha256=new('0',64)};
            await File.WriteAllBytesAsync(file.Path,JsonSerializer.SerializeToUtf8Bytes(data));
            bytes=new FileInfo(file.Path).Length;sha=Fixture.Hash(file.Path);
        }
        Assert.Throws<InvalidDataException>(()=>EsDailyPreparedHistoryFixture.Load(file.Path,bytes,sha,manifest,date));
    }

    [Theory][InlineData("trades")][InlineData("warmup")][InlineData("contract")][InlineData("entry")]
    public async Task Cache_hit_still_rejects_changed_originals_or_wrong_session_before_recording_a_hit(string change)
    {
        using var f=new Fixture();var file=await f.Prepare();var cache=EsDailyPreparedHistoryFixture.Load(file.Path,file.Bytes,file.Sha256,f.ManifestSha,f.ValueDate);
        var entry=f.Entries[0];var command=f.Command(entry,Guid.NewGuid());
        if(change=="trades")await File.AppendAllTextAsync(entry.GetProperty("TradesPath").GetString()!,"changed");
        if(change=="warmup")await File.AppendAllTextAsync(entry.GetProperty("WarmupPath").GetString()!,"changed");
        if(change=="contract")command=command with {EntityId=command.EntityId with {Contract="NQ20261218"}};
        if(change=="entry")command=command with {EntryKey="missing"};
        Assert.Throws<InvalidDataException>(()=>cache.Read(command,entry,f.Calendar));Assert.Equal(0,cache.Usage.CacheHits);
    }

    [Fact]
    public async Task Import_requires_new_completion_receipts_and_equivalent_features()
    {
        using var f=new Fixture();var file=await f.Prepare();var cache=EsDailyPreparedHistoryFixture.Load(file.Path,file.Bytes,file.Sha256,f.ManifestSha,f.ValueDate);
        var sessions=f.Entries.Select(e=>cache.Read(f.Command(e,Guid.NewGuid()),e,f.Calendar).Summary).ToArray();
        var history=new EsDailyHistoryDefinition(new(Guid.NewGuid(),"RawWithInitialBarCalibration.v1"),1,sessions,[]);
        Assert.Throws<InvalidDataException>(()=>cache.VerifyImported(history));
        sessions=sessions.Select((s,i)=>s with {CompletionEventId=Guid.NewGuid(),CompletionStreamVersion=1,CompletionEventLogId=i+1}).ToArray();
        sessions[0]=sessions[0] with {SourceOrdinal=999};
        Assert.Throws<InvalidDataException>(()=>cache.VerifyImported(history with {Sessions=sessions}));
    }

    sealed class Fixture : IDisposable
    {
        readonly string directory=Path.Combine(Path.GetTempPath(),"ifm-history-fixture-"+Guid.NewGuid().ToString("N"));
        readonly string manifest;
        readonly JsonDocument document;
        public readonly DateOnly ValueDate=new(2026,11,4);
        public readonly CmeFuturesMarketSessionCalendar Calendar=new();
        public readonly JsonElement[] Entries;
        public string ManifestSha=>Hash(manifest);
        public static string Hash(string path)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        public Fixture()
        {
            Directory.CreateDirectory(directory);var first=new DateOnly(2026,5,1);var start=Calendar.GetSession(first).StartUtc;
            var warmup=Path.Combine(directory,"SYNTHETIC-warmup.csv");
            var bars=new System.Text.StringBuilder("start,end,open,high,low,close,volume,last\n");
            for(var i=200;i>0;i--){var a=start.AddMinutes(-5*i);var end=a.AddMinutes(5);bars.Append(CultureInfo.InvariantCulture,$"{a:O},{end:O},1000,1001,999,1000,1,{end.AddSeconds(-1):O}\n");}
            File.WriteAllText(warmup,bars.ToString());var rows=new List<object>();
            for(var date=first;date<ValueDate;date=date.AddDays(1))
            {
                if(!Calendar.IsTradingDate(date))continue;
                var raw=Path.Combine(directory,$"SYNTHETIC-{date:yyyyMMdd}.csv");
                File.WriteAllText(raw,"event_ns,price,size,instrument,action\n"+EsDailyArchiveReplay.Ns(Calendar.GetSession(date).StartUtc.AddMinutes(1).UtcDateTime)+",1000,1,10252,T\n");
                rows.Add(new {Key=date.ToString("yyyyMMdd"),Date=date.ToString("yyyy-MM-dd"),Contract="ES20261218",InstrumentId=10252,
                    TradesPath=raw,TradesSha256=Hash(raw),WarmupPath=warmup,WarmupSha256=Hash(warmup),FlattenMinute=955,
                    OriginalRows=1,Eligible=false,EligibilityReason="SyntheticScopeFixtureOnly",OriginalArchiveSha256s=new[]{new string('a',64)},
                    OriginalProofSha256=new string('b',64),SourceFormat="SyntheticScopeFixtureOnly"});
            }
            manifest=Path.Combine(directory,"manifest.json");File.WriteAllBytes(manifest,JsonSerializer.SerializeToUtf8Bytes(new {
                Version="ES.Daily.LocalArchiveManifest.v1",HistoricalOnly=true,NetworkAccess=false,
                GuardCalibrationStart=new DateTime(2026,5,1),GuardCalibrationEndExclusive=new DateTime(2026,11,1),Entries=rows}));
            document=JsonDocument.Parse(File.ReadAllBytes(manifest));Entries=document.RootElement.GetProperty("Entries").EnumerateArray().ToArray();
        }
        public Task<EsDailyPreparedHistoryFile> Prepare()=>EsDailyPreparedHistoryFixture.PrepareAsync(manifest,ManifestSha,ValueDate,Path.Combine(directory,"prepared"),null,default);
        public ImportEsDailyArchiveSessionCommand Command(JsonElement entry,Guid scope)=>new() {ManifestSha256=ManifestSha,
            EntryKey=entry.GetProperty("Key").GetString()!,EntityId=new(scope,DateOnly.Parse(entry.GetProperty("Date").GetString()!),"ES20261218","RawWithInitialBarCalibration.v1")};
        public void Dispose()
        {
            document.Dispose();var full=Path.GetFullPath(directory);
            if(!full.StartsWith(Path.GetFullPath(Path.GetTempPath())+"ifm-history-fixture-",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected fixture cleanup path");
            Directory.Delete(full,true);
        }
    }
}
