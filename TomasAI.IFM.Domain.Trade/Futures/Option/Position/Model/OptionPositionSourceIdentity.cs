using System.Globalization;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Option.Position.Model;

/// <summary>Identifies newly created option-position facts; replay never changes stored identities.</summary>
internal static class OptionPositionSourceIdentity
{
    internal static Guid Create(ICommand<StrategyPositionId> command, StrategyPositionSnapshot snapshot)
        => TradeHandoffIdentity.Create("FuturesOptionPosition.Source.v1", snapshot.StrategyKind.ToString(),
            command.CommandName, command.CommandId.ToString("N"), command.EntityId.Format(),
            snapshot.PositionSequence.ToString(CultureInfo.InvariantCulture));
}
