using System.Collections.Immutable;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Shared.EventModelActor;

/// <summary>Read-only effective contracts of projectors registered in this supervisor runtime.</summary>
public sealed record SupervisorProjectionContract(
    string ActorName,
    string ProjectorName,
    Type SourceEventType,
    bool UseDurableReplay,
    EventProjectionIdempotencyStrategy IdempotencyStrategy,
    bool PublishTerminalEvent);

/// <summary>Unavailable names are explicit coverage gaps, never an empty successful plan.</summary>
public sealed record SupervisorProjectionContractPlan(
    ImmutableArray<SupervisorProjectionContract> Contracts,
    ImmutableArray<string> UnavailableProjectors);

/// <summary>Optional observer capability; collecting contracts cannot dispatch actor or projection work.</summary>
public interface ISupervisorProjectionContractSource
{
    ImmutableArray<SupervisorProjectionContract> CaptureProjectionContracts();
}
