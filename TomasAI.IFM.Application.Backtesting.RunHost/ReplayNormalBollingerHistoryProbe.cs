using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Queries;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Invokes the existing normal query actor and calculator; never supplies a chart result.</summary>
public sealed class ReplayNormalBollingerHistoryProbe(IActorService actors)
{
    public async Task<FuturesBbSignalReadModel[]> QueryAsync(DateOnly valueDate,CancellationToken token)
    {
        var query=new GetFuturesBollingerBandHistoryQuery("ES",valueDate,40);
        query=query with{Subject=new(ActorType.Query,GetFuturesBollingerBandHistoryQuery.Actor,GetFuturesBollingerBandHistoryQuery.Verb,query.EntityId.Format())};
        var result=await actors.RequestAsync<FuturesBbSignalReadModel[],GetFuturesBollingerBandHistoryQuery>(query,token).ConfigureAwait(false);
        if(!result.Success||result.Value is not{Length:40} rows||rows.Any(row=>!row.Metadata.IsValid||row.Metadata.ValueDate>=valueDate))
            throw new InvalidOperationException("HARNESS.RUNTIME.NORMAL_BB_HISTORY_NOT_QUALIFIED");
        return rows;
    }
}
