using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.Trading;

/// <summary>Inactive, financial-disabled application port. Does not register a consumer or enable a financial binding.</summary>
public static class RegisterEsDailyTypedWorkflowPort
{
    public static IServiceCollection AddEsDailyTypedWorkflowPort(this IServiceCollection services)
    {
        services.TryAddScoped(provider =>
        {
            var clock = provider.GetRequiredService<IEsDailySnapshotPhysicalClock>();
            return new EsDailyTypedWorkflowSession(clock.PhysicalNowNs, physicalClockDomain: clock.PhysicalClockDomain);
        });
        // Deliberately do not resolve an optional financial binding from the container.
        services.TryAddScoped(provider => new EsDailyTypedFinancialAdapter(
            provider.GetRequiredService<EsDailyTypedWorkflowSession>(), provider.GetRequiredService<EsDailyCanonicalLimits>()));
        return services;
    }
}
