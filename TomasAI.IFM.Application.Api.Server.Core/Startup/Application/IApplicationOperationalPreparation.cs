using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Run-owned initialization after feed start and indicator attachment,
/// still inside the application command and before operational/business release.</summary>
public interface IApplicationOperationalPreparation
{
    Task PrepareAsync(ApplicationStartupContext context, CancellationToken token);
}
