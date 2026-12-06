using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

public sealed class EsDailySessionCommandState : BaseEventSourceActorState<EsDailySessionCommandState>
{
    public override ActorThreadId Id { get; set; } = default!;
    EsDailySessionDefinition? definition;
    public EsDailySessionDefinition? Definition => definition is null ? null : Copy(definition);
    protected override bool Apply(IEvent fact)
    {
        if (fact is EsDailyFramesObservedEvent frames)
            return definition is not null && frames.EntityId == definition.Id && frames.SessionRevision == definition.Revision
                && frames.SourceEpoch == definition.Activation.SourceEpoch && frames.Frames is { Length: > 0 and <= 4096 }
                && frames.Frames[0].Ordinal == frames.PreviousOrdinal + 1 && frames.Frames[^1].Ordinal == definition.LastOrdinal
                && frames.Frames[^1].EventNs == definition.LastEventNs;
        if (fact is EsDailySessionHistoryCompletedEvent completion)
            return definition is { Completed: true } && definition.Id == completion.EntityId;
        if (fact is not EsDailySessionStateSnapshottedEvent snapshot || !IsComplete(snapshot)) return false;
        if (definition is not null)
        {
            var incoming = snapshot.Definition;
            var ids = incoming.Operations.Select(value => value.CommandId).ToHashSet();
            var retained = definition.Operations.Where(value => ids.Contains(value.CommandId)).ToArray();
            var removed = definition.Operations.Where(value => !ids.Contains(value.CommandId)).ToArray();
            if (snapshot.EntityId != definition.Id || incoming.Revision <= definition.Revision
                || incoming.NativeOperationsPruned < definition.NativeOperationsPruned || removed.Any(value => !value.NativeSource)
                || removed.Length > incoming.NativeOperationsPruned - definition.NativeOperationsPruned
                || !incoming.Operations.Take(retained.Length).SequenceEqual(retained))
                throw new InvalidDataException("ES_DAILY.SESSION_REPLAY_REVISION_GAP");
        }
        definition = Copy(snapshot.Definition); return true;
    }
    public static bool IsComplete(EsDailySessionStateSnapshottedEvent fact) => fact.Definition is { Revision: > 0 } value
        && value.Id == fact.EntityId && value.NativeOperationsPruned >= 0
        && value.Operations.Length + value.NativeOperationsPruned == value.Revision && value.Activation is not null
        && (value.NativeOperationsPruned == 0 || value.NativeCursor is not null && value.Operations.Count(operation => operation.NativeSource) == 512)
        && value.Operations.Select(operation => operation.CommandId).Distinct().Count() == value.Operations.Length;
    internal static T Copy<T>(T value) => MessagePackSerializer.Deserialize<T>(MessagePackSerializer.Serialize(value));
}
