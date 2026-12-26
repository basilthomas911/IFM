using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyPreparedHistoryEntry(string Key,EsDailyArchiveImportResult Result);
public sealed record EsDailyPreparedHistoryData(int Version,string Key,string HistoricalManifestSha256,
    string ImplementationSha256,DateOnly ValueDate,string FeaturesSha256,EsDailyPreparedHistoryEntry[] Entries,
    long OriginalRows,int Calculations,double PreparationMilliseconds);
public sealed record EsDailyPreparedHistoryFile(string Path,long Bytes,string Sha256,string Key,int Sessions,
    int Calculations,double PreparationMilliseconds);
public sealed record EsDailyPreparedHistoryUsage(string Key,string FixtureSha256,string FeaturesSha256,
    int ExpectedSessions,int CacheHits,int HistoricalCalculations,bool OriginalFilesVerified,
    double ColdPreparationMilliseconds,double HistoricalImportMilliseconds);

/// <summary>Immutable run-neutral historical features. Workers only read; explicit offline preparation owns creation.</summary>
public sealed class EsDailyPreparedHistoryFixture
{
    public const int Version=1;
    public const long MaximumBytes=32*1024*1024;
    static readonly JsonSerializerOptions Json=new() { UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true };
    static readonly Guid NeutralScope=Guid.Parse("6bb8c671-cb2a-41e3-bdab-df58b814d8b0");
    readonly EsDailyPreparedHistoryData data;
    readonly string fixtureSha;
    readonly Dictionary<string,EsDailyPreparedHistoryEntry> entries;
    readonly HashSet<string> hits=new(StringComparer.Ordinal);
    readonly Stopwatch importWatch=new();
    EsDailyPreparedHistoryFixture(EsDailyPreparedHistoryData data,string sha)
    {this.data=data;fixtureSha=sha;entries=data.Entries.ToDictionary(x=>x.Key,StringComparer.Ordinal);}
    public DateOnly ValueDate=>data.ValueDate;
    public EsDailyPreparedHistoryUsage Usage { get { lock(hits)return new(data.Key,fixtureSha,data.FeaturesSha256,
        entries.Count,hits.Count,0,true,data.PreparationMilliseconds,importWatch.Elapsed.TotalMilliseconds); } }

    public static string ImplementationSha256()
    {
        var assemblies=new[] {typeof(EsDailyArchiveReplay).Assembly,typeof(EsDailySessionCalculation).Assembly,
            typeof(FuturesEmaAccumulator).Assembly,typeof(CmeFuturesMarketSessionCalendar).Assembly,
            typeof(EsDailyHistorySession).Assembly,typeof(IMarketSessionCalendar).Assembly};
        var identities=assemblies.Distinct().OrderBy(x=>x.GetName().Name,StringComparer.Ordinal)
            .Select(x=>new {Name=x.GetName().Name,Sha256=Hash(File.ReadAllBytes(x.Location))}).ToArray();
        return Hash(JsonSerializer.SerializeToUtf8Bytes(new {Version,Runtime=Environment.Version.ToString(),
            Calculation=EsDailyArchiveReplay.Version,Assemblies=identities}));
    }
    static string Key(string manifest,string implementation,DateOnly valueDate)=>Hash(JsonSerializer.SerializeToUtf8Bytes(
        new {Version,Manifest=manifest,Implementation=implementation,ValueDate=valueDate,Lineage="RawWithInitialBarCalibration.v1"}));
    static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
    static string Features(EsDailyPreparedHistoryEntry[] value)=>Hash(JsonSerializer.SerializeToUtf8Bytes(value));

    public string VerifyImported(EsDailyHistoryDefinition history)
    {
        if(history.Id.ScopeId==Guid.Empty || history.Sessions.Length!=entries.Count || Usage.CacheHits!=entries.Count ||
            history.Sessions.Any(x=>x.CompletionEventId==Guid.Empty || x.CompletionEventLogId<=0 || x.CompletionStreamVersion<=0) ||
            history.Sessions.Select(x=>x.CompletionEventId).Distinct().Count()!=entries.Count)
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_IMPORT_INCOMPLETE");
        var actual=history.Sessions.OrderBy(x=>x.Date).Select(x=>x with {CompletionEventId=Guid.Empty,CompletionEventLogId=0,CompletionStreamVersion=0}).ToArray();
        var expected=data.Entries.Select(x=>x.Result.Summary).OrderBy(x=>x.Date).ToArray();
        var digest=Hash(JsonSerializer.SerializeToUtf8Bytes(expected));
        if(Hash(JsonSerializer.SerializeToUtf8Bytes(actual))!=digest)
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_IMPORTED_FEATURES_DIFFER");
        lock(hits)importWatch.Stop();
        return digest;
    }

    public static EsDailyPreparedHistoryFixture Load(string path,long bytes,string sha,string manifest,DateOnly date)
    {
        if(bytes is <1 or >MaximumBytes || new FileInfo(path).Length!=bytes)
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_LENGTH_INVALID");
        using var file=EsDailyArchiveImportReader.Open(path,sha);
        var value=JsonSerializer.Deserialize<EsDailyPreparedHistoryData>(file,Json)
            ?? throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_MISSING");
        var implementation=ImplementationSha256();
        if(value.Version!=Version || value.ValueDate!=date || value.HistoricalManifestSha256!=manifest ||
            value.ImplementationSha256!=implementation || value.Key!=Key(manifest,implementation,date) ||
            value.Entries.Length is <1 or >250 || value.Entries.Select(x=>x.Key).Distinct().Count()!=value.Entries.Length ||
            value.Entries.Select(x=>x.Result.Summary.Date).Distinct().Count()!=value.Entries.Length ||
            value.Calculations!=value.Entries.Length || value.FeaturesSha256!=Features(value.Entries) ||
            value.OriginalRows!=value.Entries.Sum(x=>x.Result.Summary.SourceOrdinal))
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_IDENTITY_MISMATCH");
        foreach(var row in value.Entries)
        {
            var s=row.Result.Summary;
            if(s.CompletionEventId!=Guid.Empty || s.CompletionEventLogId!=0 || s.CompletionStreamVersion!=0 ||
                s.Date>=date || s.SourceOrdinal<=0 || s.SourceLineage!="RawWithInitialBarCalibration.v1" ||
                s.SourceResolution!="RawTrades.v1" || row.Result.Provenance.ManifestSha256!=manifest ||
                row.Result.Provenance.EntryKey!=row.Key || row.Result.Provenance.CalculationVersion!=EsDailyArchiveReplay.Version)
                throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_CONTAINS_OWNED_OR_INVALID_STATE");
        }
        return new(value,sha);
    }

    public EsDailyArchiveImportResult Read(ImportEsDailyArchiveSessionCommand command,JsonElement original,IMarketSessionCalendar calendar)
    {
        // Physical diagnostic duration only; never used for session, guard or financial decisions.
        lock(hits)if(!importWatch.IsRunning && hits.Count==0)importWatch.Start();
        if(command.EntityId.ScopeId==Guid.Empty || command.ManifestSha256!=data.HistoricalManifestSha256 ||
            !entries.TryGetValue(command.EntryKey,out var cached))
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_ENTRY_MISSING");
        var result=cached.Result;var s=result.Summary;var p=result.Provenance;
        string Text(string key)=>original.GetProperty(key).GetString()!;
        var date=DateOnly.ParseExact(Text("Date"),"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var flatten=original.GetProperty("FlattenMinute").GetInt32();
        if(flatten is not (765 or 955) || !calendar.IsTradingDate(date) || command.EntityId.Date!=date ||
            command.EntityId.Contract!=s.Contract || command.EntityId.SourceLineage!=s.SourceLineage ||
            s.Date!=date || s.Contract!=Text("Contract") || p.TradesSha256!=Text("TradesSha256") ||
            p.WarmupSha256!=Text("WarmupSha256") || p.OriginalRows!=s.SourceOrdinal || s.SourceOrdinal!=original.GetProperty("OriginalRows").GetInt64() ||
            p.WarmupBars<200 || p.OriginalProofSha256!=Text("OriginalProofSha256") || p.SourceFormat!=Text("SourceFormat") ||
            !p.OriginalArchiveSha256s.SequenceEqual(original.GetProperty("OriginalArchiveSha256s").EnumerateArray().Select(x=>x.GetString()!)) ||
            result.RthOpenUtc!=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(9,30)),eastern) ||
            result.FlattenUtc!=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(flatten/60,flatten%60)),eastern) ||
            s.CompletedThroughNs>=EsDailyArchiveReplay.Ns(calendar.GetSession(date).EndUtc.UtcDateTime))
            throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_ENTRY_SCOPE_MISMATCH");
        // Verify original input bytes on every hit, without parsing trades, rebuilding indicators or calculating waves.
        using(var raw=EsDailyArchiveImportReader.Open(Text("TradesPath"),p.TradesSha256)) { }
        using(var seed=EsDailyArchiveImportReader.Open(Text("WarmupPath"),p.WarmupSha256)) { }
        lock(hits)hits.Add(command.EntryKey);
        return result with { Summary=s with {Waves=s.Waves.ToArray(),MorningRows=s.MorningRows.ToArray()},
            Provenance=p with {OriginalArchiveSha256s=p.OriginalArchiveSha256s.ToArray()} };
    }

    public static async Task<EsDailyPreparedHistoryFile> PrepareAsync(string manifestPath,string manifestSha,DateOnly valueDate,
        string outputDirectory,Action<int,int>? progress,CancellationToken token)
    {
        // Physical preparation timing only; it cannot enter a business decision or a replay clock.
        var watch=Stopwatch.StartNew();
        using var file=EsDailyArchiveImportReader.Open(manifestPath,manifestSha);
        if(file.Length>1024*1024)throw new InvalidDataException("BACKTEST.HISTORY.MANIFEST_TOO_LARGE");
        using var document=await JsonDocument.ParseAsync(file,cancellationToken:token);
        var root=document.RootElement;var month=new DateOnly(valueDate.Year,valueDate.Month,1);var first=month.AddMonths(-6);
        if(root.GetProperty("Version").GetString()!="ES.Daily.LocalArchiveManifest.v1" || !root.GetProperty("HistoricalOnly").GetBoolean() ||
            root.GetProperty("NetworkAccess").GetBoolean() || DateOnly.FromDateTime(root.GetProperty("GuardCalibrationStart").GetDateTime())!=first ||
            DateOnly.FromDateTime(root.GetProperty("GuardCalibrationEndExclusive").GetDateTime())!=month)
            throw new InvalidDataException("BACKTEST.HISTORY.PREPARATION_MANIFEST_INVALID");
        var calendar=new CmeFuturesMarketSessionCalendar();
        var rows=root.GetProperty("Entries").EnumerateArray().OrderBy(x=>x.GetProperty("Date").GetString(),StringComparer.Ordinal).ToArray();
        var dates=rows.Select(x=>DateOnly.ParseExact(x.GetProperty("Date").GetString()!,"yyyy-MM-dd",CultureInfo.InvariantCulture)).ToArray();
        var expected=Enumerable.Range(0,valueDate.DayNumber-first.DayNumber).Select(first.AddDays).Where(calendar.IsTradingDate).ToArray();
        if(rows.Length is <1 or >250 || dates.Distinct().Count()!=rows.Length ||
            rows.Select(x=>x.GetProperty("Key").GetString()).Distinct().Count()!=rows.Length ||
            dates.Any(x=>x<first || x>=valueDate) || expected.Any(x=>!dates.Contains(x)))
            throw new InvalidDataException("BACKTEST.HISTORY.PREPARATION_ROSTER_INVALID");
        var implementation=ImplementationSha256();var key=Key(manifestSha,implementation,valueDate);
        var directory=Path.GetFullPath(outputDirectory);Directory.CreateDirectory(directory);
        var path=Path.Combine(directory,key+".json");
        if(File.Exists(path))throw new IOException("BACKTEST.HISTORY.FIXTURE_ALREADY_PREPARED");
        var entries=new List<EsDailyPreparedHistoryEntry>();
        foreach(var row in rows)
        {
            token.ThrowIfCancellationRequested();var date=dates[entries.Count];
            var id=new EsDailySessionEntityId(NeutralScope,date,row.GetProperty("Contract").GetString()!,"RawWithInitialBarCalibration.v1");
            var result=await EsDailyArchiveImportReader.CalculateEntryAsync(row,id,manifestSha,calendar,token).ConfigureAwait(false);
            entries.Add(new(row.GetProperty("Key").GetString()!,result));progress?.Invoke(entries.Count,rows.Length);
        }
        var values=entries.ToArray();var data=new EsDailyPreparedHistoryData(Version,key,manifestSha,implementation,valueDate,
            Features(values),values,values.Sum(x=>x.Result.Summary.SourceOrdinal),values.Length,watch.Elapsed.TotalMilliseconds);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(data);if(bytes.Length>MaximumBytes)throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_TOO_LARGE");
        var temporary=Path.Combine(directory,key+"."+Guid.NewGuid().ToString("N")+".partial");
        try { await File.WriteAllBytesAsync(temporary,bytes,token);File.Move(temporary,path,false); }
        finally { if(File.Exists(temporary))File.Delete(temporary); }
        var sha=Hash(bytes);_=Load(path,bytes.Length,sha,manifestSha,valueDate);
        return new(path,bytes.Length,sha,key,values.Length,values.Length,data.PreparationMilliseconds);
    }
}
