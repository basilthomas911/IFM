using System.Globalization;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;

/// <summary>Assigns identity only when the owning command creates a new canonical event. Stored legacy events are never rewritten.</summary>
internal static class FuturesPositionSourceIdentity
{
    internal static Guid Create(ICommand<StrategyPositionId> command, StrategyPositionSnapshot snapshot)
        => TradeHandoffIdentity.Create("FuturesPosition.Source.v1", command.CommandName, command.CommandId.ToString("N"),
            command.EntityId.Format(), snapshot.PositionSequence.ToString(CultureInfo.InvariantCulture));
}
