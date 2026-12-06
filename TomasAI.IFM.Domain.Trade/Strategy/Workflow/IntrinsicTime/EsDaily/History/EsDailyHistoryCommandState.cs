using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Actor-private source state. All authoritative changes are applied from snapshot facts.</summary>
public sealed class EsDailyHistoryCommandState : BaseEventSourceActorState<EsDailyHistoryCommandState>
{
    public override ActorThreadId Id { get; set; } = default!;
    EsDailyHistoryDefinition? definition;
    public EsDailyHistoryDefinition? Definition => definition is null ? null : Copy(definition);

    protected override bool Apply(IEvent source)
    {
        if (source is EsDailyGuardCalibratedEvent calculation)
            return definition?.Calibrations.Any(value => value.Id == calculation.Id) == true;
        if (source is not EsDailyHistoryStateSnapshottedEvent fact || !IsComplete(fact)) return false;
        if (definition is not null && (definition.Id != fact.EntityId || fact.Definition.Revision <= definition.Revision
            || !fact.Definition.Operations.Take(definition.Operations.Length).SequenceEqual(definition.Operations)))
            throw new InvalidDataException("ES_DAILY.HISTORY_REPLAY_REVISION_GAP");
        definition = Copy(fact.Definition);
        return true;
    }

    public static bool IsComplete(EsDailyHistoryStateSnapshottedEvent fact) => fact.EntityId.IsValid
        && fact.Definition is { Revision: > 0, Sessions: not null, Operations: not null } d && d.Id == fact.EntityId
        && d.Operations.Length == d.Revision && d.Operations.Select(x => x.CommandId).Distinct().Count() == d.Operations.Length
        && d.Operations.All(x => x.CommandId != Guid.Empty && x.RequestHash is { Length: 64 })
        && d.Sessions.Select(x => x.Date).Distinct().Count() == d.Sessions.Length;

    internal static T Copy<T>(T value) => MessagePackSerializer.Deserialize<T>(MessagePackSerializer.Serialize(value));
}
