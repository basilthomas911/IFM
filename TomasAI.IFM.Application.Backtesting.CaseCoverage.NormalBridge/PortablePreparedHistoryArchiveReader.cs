using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Backtesting.CaseCoverage.NormalBridge;

/// <summary>Rebinds only verified input locators. Original manifest identity, feature/cache keys and normal fixture calculation ownership remain unchanged.</summary>
public sealed class PortablePreparedHistoryArchiveReader:IEsDailyArchiveImportReader
{
    readonly EsDailyPreparedHistoryFixture fixture;readonly string manifestSha;readonly IReadOnlyDictionary<string,JsonElement> entries;
    readonly IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings;readonly string ownedRoot;readonly IMarketSessionCalendar calendar;
    readonly TimeProvider clock;readonly IHostEnvironment environment;readonly ITradeBroker broker;readonly Guid runId,generation;
    public PortablePreparedHistoryArchiveReader(EsDailyPreparedHistoryFixture fixture,ReadOnlyMemory<byte> originalManifest,string manifestSha,
        IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings,string ownedRoot,IMarketSessionCalendar calendar,TimeProvider clock,
        IHostEnvironment environment,ITradeBroker broker,Guid runId,Guid generation)
    {
        if(originalManifest.Length is <1 or >1048576||Convert.ToHexStringLower(SHA256.HashData(originalManifest.Span))!=manifestSha)
            throw new InvalidDataException("PORTABLE.HISTORY.ORIGINAL_MANIFEST_HASH");
        using var manifest=JsonDocument.Parse(originalManifest);
        var root=manifest.RootElement;
        if(root.GetProperty("Version").GetString()!="ES.Daily.LocalArchiveManifest.v1"||!root.GetProperty("HistoricalOnly").GetBoolean()||root.GetProperty("NetworkAccess").GetBoolean())
            throw new InvalidDataException("PORTABLE.HISTORY.OFFLINE_MANIFEST_REQUIRED");
        var rows=root.GetProperty("Entries").EnumerateArray().ToArray();
        if(rows.Length is <1 or >250||rows.Select(row=>row.GetProperty("Key").GetString()).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new InvalidDataException("PORTABLE.HISTORY.ROSTER_BOUND");
        this.entries=rows.ToDictionary(row=>row.GetProperty("Key").GetString()!,row=>row.Clone(),StringComparer.Ordinal);
        this.fixture=fixture;this.manifestSha=manifestSha;this.bindings=new Dictionary<string,PreparedHistoryInputBinding>(bindings,StringComparer.Ordinal);
        this.ownedRoot=Path.GetFullPath(ownedRoot);this.calendar=calendar;this.clock=clock;this.environment=environment;this.broker=broker;this.runId=runId;this.generation=generation;
        if(runId==Guid.Empty||generation==Guid.Empty)throw new InvalidDataException("PORTABLE.HISTORY.RUN_IDENTITY");
        foreach(var row in rows)foreach(var prefix in new[]{"Trades","Warmup","OriginalProof"})
            if(!bindings.ContainsKey(row.GetProperty(prefix+"Sha256").GetString()!))throw new InvalidDataException("PORTABLE.HISTORY.UNBOUND_RAW_DEPENDENCY");
    }
    public async Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!environment.IsEnvironment("Backtesting")||broker.Environment!=BrokerEnvironment.Emulator
            ||clock is not IMessageFrameClockIdentity {ReplayFrameId:not null} identity||identity.RunId!=runId||identity.Generation!=generation)
            throw new UnauthorizedAccessException("PORTABLE.HISTORY.AUTHORIZED_CAUSAL_OWNER_REQUIRED");
        if(command.ManifestSha256!=manifestSha||command.EntityId.ScopeId!=runId||command.EntityId.SourceLineage!="RawWithInitialBarCalibration.v1"
            ||!entries.TryGetValue(command.EntryKey,out var entry))throw new InvalidDataException("PORTABLE.HISTORY.COMMAND_SCOPE");
        var date=DateOnly.Parse(entry.GetProperty("Date").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
        if(command.EntityId.Date!=date||command.EntityId.Contract!=entry.GetProperty("Contract").GetString()||!calendar.IsTradingDate(date)
            ||date>=calendar.GetValueDate(clock.GetUtcNow())||calendar.GetSession(date).EndUtc>clock.GetUtcNow())
            throw new InvalidDataException("PORTABLE.HISTORY.COMPLETED_CAUSAL_SESSION_REQUIRED");
        var detached=JsonNode.Parse(entry.GetRawText())!.AsObject();
        foreach(var prefix in new[]{"Trades","Warmup","OriginalProof"})
        {
            var sha=entry.GetProperty(prefix+"Sha256").GetString()!;var binding=bindings[sha];
            if(binding.Sha256!=sha||binding.Bytes<=0)throw new InvalidDataException("PORTABLE.HISTORY.BINDING_IDENTITY");
            var path=Path.GetFullPath(binding.BoundPath);
            if(!path.StartsWith(ownedRoot.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("PORTABLE.HISTORY.BINDING_OUTSIDE_OWNED_ROOT");
            for(var node=new FileInfo(path) as FileSystemInfo;node is not null;node=node is FileInfo file?file.Directory:((DirectoryInfo)node).Parent)
            {if((node.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("PORTABLE.HISTORY.REPARSE_BINDING");if(node.FullName==ownedRoot)break;}
            await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
            if(input.Length!=binding.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(input,token).ConfigureAwait(false))!=sha)
                throw new InvalidDataException("PORTABLE.HISTORY.BOUND_BYTES_CHANGED");
            detached[prefix+"Path"]=path;
        }
        using var remapped=JsonDocument.Parse(detached.ToJsonString());
        return fixture.Read(command,remapped.RootElement,calendar);
    }
}
