using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Explicit application-owned preparation after infrastructure bootstrap
/// and initialization-actor activation, before ordinary trading is released.</summary>
public interface IApplicationStartupPreparation
{
    Task PrepareAsync(ApplicationStartupContext context, CancellationToken token);
}
