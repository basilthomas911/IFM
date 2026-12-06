using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Routes committed journal receipts to actual open positions. Late fills catch up during the opening handoff.</summary>
public sealed class EsDailyPositionMonitorDispatch(IDbContextFactory databases, IActorService actors)
{
    public async Task DispatchAsync(EsDailyFramesObservedEvent source, ProjectionExecutionContext execution)
    {
        StrategyPositionId? after = null;
        do
        {
            var page = await databases.TradeDb.GetOpenPositionsForEndOfDayAsync(after, 64, execution.CancellationToken).ConfigureAwait(false);
            foreach (var position in page.Where(value => value.IsOpen && value.DailyFuturesEntry?.EsDaily?.SessionId == source.EntityId))
            {
                var command = new AdvanceEsDailyPositionMonitoringCommand
                {
                    CommandId = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-monitor-source", source.Id.ToString("N"), position.Id.Format()),
                    EntityId = position.Id, SourceEventLogId = execution.EventId, SourceStreamVersion = execution.StreamVersion, SourceEventId = source.Id,
                    Subject = new(ActorType.Command, FuturesPositionActorNames.Command, AdvanceEsDailyPositionMonitoringCommand.Verb, position.Id.Format())
                };
                var reply = await actors.RequestAsync<AdvanceEsDailyPositionMonitoringCommand, StrategyPositionId>(command, execution.CancellationToken).ConfigureAwait(false);
                if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.POSITION_SOURCE_HANDOFF_PENDING: {reply.ErrorMessage}");
            }
            if (page.Length < 64) break;
            after = page[^1].Id;
        } while (!execution.CancellationToken.IsCancellationRequested);
    }
}
