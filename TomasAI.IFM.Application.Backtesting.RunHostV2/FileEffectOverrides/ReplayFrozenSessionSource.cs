using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Capital-independent local dated sources. The controller hashes this
/// envelope; every referenced dataset is independently verified before parsing.</summary>
public sealed record ReplaySessionSourceManifest(int Version,string Kind,ReplayLocalFile[] Sessions);

public sealed class ReplayFrozenSessionSource
{
    public const string Kind="ES.Daily.SessionRange.v1";
    public IReadOnlyList<ReplayEsDataset> Sessions { get; }
    public ReplayEsDataset First=>Sessions[0];
    public bool IsRange { get; }
    ReplayFrozenSessionSource(ReplayEsDataset[] sessions,bool isRange)
        =>(Sessions,IsRange)=(Array.AsReadOnly(sessions),isRange);
    static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};

    public static async Task<ReplayFrozenSessionSource> ReadAsync(string path,CancellationToken token)
    {
        await using var stream=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 or >1048576)throw new InvalidDataException("BACKTEST.SESSION_SOURCE.BOUNDED_MANIFEST_REQUIRED");
        using var document=await JsonDocument.ParseAsync(stream,cancellationToken:token).ConfigureAwait(false);
        if(!document.RootElement.TryGetProperty("Kind",out _))
            return new([document.RootElement.Deserialize<ReplayEsDataset>(Json)??throw new InvalidDataException("BACKTEST.SESSION_SOURCE.DATASET_REQUIRED")],false);
        var manifest=document.RootElement.Deserialize<ReplaySessionSourceManifest>(Json)
            ??throw new InvalidDataException("BACKTEST.SESSION_SOURCE.MANIFEST_REQUIRED");
        if(manifest.Version!=1||manifest.Kind!=Kind||manifest.Sessions is not{Length:>=2 and <=2048}
            ||manifest.Sessions.Any(file=>file is null||file.Bytes is <1 or >65536)
            ||manifest.Sessions.Select(file=>file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=manifest.Sessions.Length)
            throw new InvalidDataException("BACKTEST.SESSION_SOURCE.ORDERED_BOUNDED_DATASETS_REQUIRED");
        List<ReplayEsDataset> values=[];
        foreach(var file in manifest.Sessions)
        {
            await using var lease=await VerifiedReplayArchive.OpenAsync(file.Path,file.Bytes,file.Sha256,token).ConfigureAwait(false);
            var value=await JsonSerializer.DeserializeAsync<ReplayEsDataset>(lease.Input,Json,token).ConfigureAwait(false)
                ??throw new InvalidDataException("BACKTEST.SESSION_SOURCE.DATASET_REQUIRED");
            if(values.Count>0&&value.ValueDate<=values[^1].ValueDate)
                throw new InvalidDataException("BACKTEST.SESSION_SOURCE.DATES_MUST_INCREASE");
            values.Add(value);
        }
        return new(values.ToArray(),true);
    }
}
