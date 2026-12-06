using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public sealed class EsDailyDeploymentState : BaseEventSourceActorState<EsDailyDeploymentState>
{
    public override ActorThreadId Id { get; set; } = default!;
    EsDailyDeploymentDefinition? definition;
    public EsDailyDeploymentDefinition? Definition => definition is null ? null : Copy(definition);
    public static T Copy<T>(T value) => MessagePackSerializer.Deserialize<T>(MessagePackSerializer.Serialize(value));
    public static bool IsComplete(EsDailyDeploymentStateSnapshottedEvent fact) => fact.EntityId.Value != Guid.Empty
        && fact.Definition is { Revision: > 0 } d && d.Id == fact.EntityId && d.Operations.Length == d.Revision
        && d.Operations.Select(value => value.CommandId).Distinct().Count() == d.Operations.Length;
    protected override bool Apply(IEvent source)
    {
        if (source is not EsDailyDeploymentStateSnapshottedEvent fact || !IsComplete(fact)) return false;
        if (definition is not null && (fact.EntityId != definition.Id || fact.Definition.Revision <= definition.Revision
            || !fact.Definition.Operations.Take(definition.Operations.Length).SequenceEqual(definition.Operations)))
            throw new InvalidDataException("ES_DAILY.DEPLOYMENT_CHECKPOINT_CONFLICT");
        definition = Copy(fact.Definition); return true;
    }
}
