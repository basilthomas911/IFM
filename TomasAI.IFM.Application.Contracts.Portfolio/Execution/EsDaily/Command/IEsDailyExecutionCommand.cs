using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Shared routing metadata; business intent remains a concrete command per operation.</summary>
public interface IEsDailyExecutionCommand : ICommand<ActorEntityId>
{
    Guid OwnerGeneration { get; }
}
