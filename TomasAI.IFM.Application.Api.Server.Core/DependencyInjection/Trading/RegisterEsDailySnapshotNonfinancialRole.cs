using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

/// <summary>Explicit nonfinancial normal-role binding; never silently overrides another role.</summary>
public static class EsDailySnapshotNonfinancialRoleRegistration
{
    public static IServiceCollection AddEsDailySnapshotNonfinancialRole(this IServiceCollection services,
        EsDailySnapshotNonfinancialRoleOptions options, TimeProvider physicalTime,
        Action<EsDailySnapshotOpeningReceipt> observe)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(physicalTime);
        ArgumentNullException.ThrowIfNull(observe);
        options.Validate(physicalTime.GetUtcNow());
        _ = EsDailySnapshotPhysicalClock.IdentityMapping(options.PhysicalClockDomain);
        var owned = new[] { typeof(EsDailySnapshotNonfinancialRole), typeof(IEsDailySnapshotSelectionBinding),
            typeof(IEsDailySnapshotPostDecisionHandoff), typeof(IEsDailySnapshotPhysicalClock), typeof(IEsDailySnapshotCommandConsumer),
            typeof(IEsDailySnapshotOpeningPreparation), typeof(EsDailyHandoffCapability) };
        if (services.Any(s => owned.Contains(s.ServiceType)))
            throw new InvalidOperationException("ES_DAILY.NORMAL_ROLE.CONFLICTING_REGISTRATION");
        services.AddSingleton(p => new EsDailySnapshotNonfinancialRole(options, physicalTime,
            p.GetRequiredService<EsDailyCanonicalLimits>(), observe));
        services.AddSingleton<IEsDailySnapshotSelectionBinding>(p => p.GetRequiredService<EsDailySnapshotNonfinancialRole>());
        services.AddSingleton<IEsDailySnapshotPostDecisionHandoff>(p => p.GetRequiredService<EsDailySnapshotNonfinancialRole>());
        services.AddSingleton<IEsDailySnapshotPhysicalClock>(p => p.GetRequiredService<EsDailySnapshotNonfinancialRole>());
        services.AddSingleton<IEsDailySnapshotOpeningPreparation>(p => p.GetRequiredService<EsDailySnapshotNonfinancialRole>().Preparation);
        services.AddSingleton<EsDailyHandoffCapability>(p => p.GetRequiredService<EsDailySnapshotNonfinancialRole>().Capability);
        // Actual normal AddEsDailySnapshotWorkflow remains the consumer construction owner.
        return services;
    }
}
