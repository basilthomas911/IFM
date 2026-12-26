using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.Time;

namespace Ifm.SnapshotPreparedHistoryOwner;
public sealed record PreparedHistoryInputBinding(string Sha256,long Bytes,string BoundPath);

/// <summary>Rebinds only verified input locators. Original manifest identity, feature/cache keys and normal fixture calculation ownership remain unchanged.</summary>
public sealed class PinnedOriginalPreparedArchiveReader:IEsDailyArchiveImportReader
{
    public void RequireReadOnlyRoute(TimeProvider clock,PreparedReadOnlySourceScope sources,Guid runId,Guid clockGeneration)
    {
        if(route is null)throw new UnauthorizedAccessException("PREPARED.ROUTE.BROKER_FREE_READER_OVERLOAD_REQUIRED");
        route.RequireCurrent(clock,sources,runId,clockGeneration);
    }
    public string VerifyActualImported(EsDailyHistoryDefinition actualHistory)=>fixture.VerifyImported(actualHistory);
    readonly PinnedOriginalPreparedOwner fixture;readonly string manifestSha;readonly IReadOnlyDictionary<string,JsonElement> entries;
    readonly IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings;readonly string ownedRoot;readonly IMarketSessionCalendar calendar;
    readonly PreparedHistoryReadOnlyRoute? route;readonly PreparedReadOnlySourceScope heldSources;readonly long maximumFileBytes;readonly TimeProvider clock;readonly IHostEnvironment environment;readonly ITradeBroker? broker;readonly Guid runId,generation;
    public PinnedOriginalPreparedArchiveReader(PinnedOriginalPreparedOwner fixture,ReadOnlyMemory<byte> originalManifest,string manifestSha,
        IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings,string ownedRoot,IMarketSessionCalendar calendar,TimeProvider clock,
        IHostEnvironment environment,ITradeBroker broker,Guid runId,Guid generation,long maximumFileBytes,PreparedReadOnlySourceScope heldSources)
        :this(fixture,originalManifest,manifestSha,bindings,ownedRoot,calendar,clock,environment,broker,runId,generation,maximumFileBytes,heldSources,null){}
    public PinnedOriginalPreparedArchiveReader(PinnedOriginalPreparedOwner fixture,ReadOnlyMemory<byte> originalManifest,string manifestSha,
        IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings,string ownedRoot,IMarketSessionCalendar calendar,TimeProvider clock,
        IHostEnvironment environment,PreparedHistoryReadOnlyRoute route,Guid runId,Guid generation,long maximumFileBytes,PreparedReadOnlySourceScope heldSources)
        :this(fixture,originalManifest,manifestSha,bindings,ownedRoot,calendar,clock,environment,null,runId,generation,maximumFileBytes,heldSources,route){}
    private PinnedOriginalPreparedArchiveReader(PinnedOriginalPreparedOwner fixture,ReadOnlyMemory<byte> originalManifest,string manifestSha,
        IReadOnlyDictionary<string,PreparedHistoryInputBinding> bindings,string ownedRoot,IMarketSessionCalendar calendar,TimeProvider clock,
        IHostEnvironment environment,ITradeBroker? broker,Guid runId,Guid generation,long maximumFileBytes,PreparedReadOnlySourceScope heldSources,PreparedHistoryReadOnlyRoute? route)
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
        if(maximumFileBytes is <1 or >536870912)throw new InvalidDataException("PINNED.HISTORY.FILE_BUDGET_REQUIRED");this.maximumFileBytes=maximumFileBytes;this.heldSources=heldSources;heldSources.RequireCurrent();
        if(fixture.Binding.ManifestSha256!=manifestSha)throw new InvalidDataException("PINNED.HISTORY.ORIGINAL_MANIFEST_MISMATCH");
        this.route=route;this.ownedRoot=Path.GetFullPath(ownedRoot);this.calendar=calendar;this.clock=clock;this.environment=environment;this.broker=broker;this.runId=runId;this.generation=generation;
        if(runId==Guid.Empty||generation==Guid.Empty)throw new InvalidDataException("PORTABLE.HISTORY.RUN_IDENTITY");
        foreach(var row in rows)foreach(var prefix in new[]{"Trades","Warmup","OriginalProof"})
            if(!bindings.ContainsKey(row.GetProperty(prefix+"Sha256").GetString()!))throw new InvalidDataException("PORTABLE.HISTORY.UNBOUND_RAW_DEPENDENCY");
    }
    public async Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command,CancellationToken token)
    {
        heldSources.RequireCurrent();token.ThrowIfCancellationRequested();
        if(route is not null)route.RequireCurrent(clock,heldSources,runId,generation);
        if(!environment.IsEnvironment("Backtesting")||(route is null&&broker?.Environment!=BrokerEnvironment.Emulator)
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
            if(binding.Sha256!=sha||binding.Bytes<=0||binding.Bytes>maximumFileBytes)throw new InvalidDataException("PORTABLE.HISTORY.BINDING_IDENTITY");
            var path=Path.GetFullPath(binding.BoundPath);heldSources.RequireBoundFile(path,binding.Bytes,sha);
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
        heldSources.RequireCurrent();heldSources.RequireCurrent();token.ThrowIfCancellationRequested();var result=fixture.Read(command,remapped.RootElement,calendar);token.ThrowIfCancellationRequested();heldSources.RequireCurrent();return result;
    }
}
