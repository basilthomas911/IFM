using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public sealed record ReplayVxPoint(DateTime AtUtc,decimal Price);
public sealed record ReplayVxRecording(int Version,string EvidenceKind,string Contract,DateOnly ValueDate,decimal SessionOpenPrice,ReplayVxPoint[] Points);

/// <summary>Frozen auxiliary VX observations, admitted through the normal Outlook writer at causal replay times.</summary>
public static class ReplayVxMarketHistory
{
    public const string Owner="ReplayVxMarketHistory";
    public static ReplayVxRecording Load(ReplayLocalFile file,DateOnly date)
    {
        if(file.Bytes is <1 or >1048576 || new FileInfo(file.Path).Length!=file.Bytes)
            throw new InvalidDataException("BACKTEST.VX.RECORDING_LENGTH_INVALID");
        using var stream=File.OpenRead(file.Path);var bytes=new byte[checked((int)file.Bytes)];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1 || Convert.ToHexStringLower(SHA256.HashData(bytes))!=file.Sha256)
            throw new InvalidDataException("BACKTEST.VX.RECORDING_HASH_MISMATCH");
        var value=JsonSerializer.Deserialize<ReplayVxRecording>(bytes) ?? throw new InvalidDataException("BACKTEST.VX.RECORDING_MISSING");
        if(value.Version!=1 || value.EvidenceKind is not ("SyntheticControlled" or "Recorded") ||
            value.Contract is not {Length:10} || !value.Contract.StartsWith("VX",StringComparison.Ordinal) ||
            value.ValueDate!=date || value.SessionOpenPrice<=0 || value.Points is not { Length: >=1 and <=2880 } ||
            value.Points.Any(x=>x.AtUtc.Kind!=DateTimeKind.Utc || x.Price<=0 || DateOnly.FromDateTime(x.AtUtc)!=date) ||
            value.Points.Zip(value.Points.Skip(1)).Any(pair=>pair.First.AtUtc>=pair.Second.AtUtc))
            throw new InvalidDataException("BACKTEST.VX.RECORDING_INVALID");
        return value;
    }
    public static IDisposable Start(ReplayApplicationSession session,ReplayLocalFile file,DateOnly date,string esContract)
    {
        var recording=Load(file,date);var index=-1;
        var writer=session.Services.GetRequiredService<SimpleInjector.Container>().GetInstance<IMarketOutlookUpdateWriter>();
        return session.Market.BusinessSchedule.Schedule(Owner,TimeSpan.Zero,TimeSpan.FromSeconds(1),token=> {
            token.ThrowIfCancellationRequested();var now=session.Clock.GetUtcNow().UtcDateTime;var selected=index;
            while(selected+1<recording.Points.Length && recording.Points[selected+1].AtUtc<=now)selected++;
            if(selected==index)return ValueTask.CompletedTask;
            var point=recording.Points[selected];
            var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{session.Clock.Identity.RunId}/{file.Sha256}/{selected}")).AsSpan(0,16));
            writer.Submit(new VixPriceMarketOutlookUpdate { UpdateId=id,CommandId=id,EntityId=new(esContract,date),
                ReceivedAtUtc=now,MarketDataAsOfUtc=point.AtUtc,Price=point.Price,SessionOpenPrice=recording.SessionOpenPrice,
                EventSource=$"Backtesting.VX.{recording.EvidenceKind}/{recording.Contract}",AggregateId=recording.Contract,
                SourceSequence=selected+1,StreamOrdinal=selected+1,StreamEpochId=session.Clock.WorkerGenerationId });
            index=selected;return ValueTask.CompletedTask;
        });
    }
}
