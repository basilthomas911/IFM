using System.Globalization;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Model;

internal static class PositionPublicationIdentity
{
    /// <summary>Copies legacy committed facts for publication without changing their stored payload or source object.</summary>
    internal static PositionChangedEvent ForProjection(PositionChangedEvent source)
    {
        if (source.Id != Guid.Empty) return source;
        if (source.EventId <= 0)
            throw new InvalidDataException("A legacy position publication requires authoritative committed event metadata.");
        return source with { Id = TradeHandoffIdentity.Create("Position.LegacyPublication.v1",
            source.GetType().FullName!, source.AggregateId, source.EntityId.Format(),
            source.EventId.ToString(CultureInfo.InvariantCulture), source.CommandId.ToString("N")) };
    }
}
