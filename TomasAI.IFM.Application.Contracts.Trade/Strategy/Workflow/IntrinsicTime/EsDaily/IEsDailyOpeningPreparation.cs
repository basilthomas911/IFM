using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Published selection activation and deployment pinned by each strategy parameter version.</summary>
[MessagePackObject]
public sealed record EsDailyWorkflowPolicyReference(
    [property: Key(0)] Guid ActivationId, [property: Key(1)] int ActivationVersion,
    [property: Key(2)] string ActivationSha256, [property: Key(3)] CatalogKey Deployment);

public interface IEsDailyOpeningPreparation
{
    Task<ExecuteIntrinsicTimeStrategyWorkflowCommand> PrepareAsync(EsDailySessionStateSnapshottedEvent source,
        EsDailyEntryEvidence evidence, CancellationToken token);
}
