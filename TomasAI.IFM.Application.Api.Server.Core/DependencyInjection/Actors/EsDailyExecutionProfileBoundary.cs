using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

/// <summary>These actors and contexts require an explicitly prepared execution profile, never assembly-wide discovery.</summary>
public static class EsDailyExecutionProfileBoundary
{
    public static void DemandLegacySubmissionRoute(TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPortfolioParameterSet root)
    {
        if (root.SingleActorExecution is { Enabled: true })
            throw new InvalidOperationException("ES_DAILY.SINGLE_ACTOR_LEGACY_FALLBACK_FORBIDDEN");
    }

    public static bool RequiresExplicitProfile(Type type) =>
        type == typeof(EsDailyTradeExecutionCommandActor) || type == typeof(EsDailyTradeExecutionCommandContext) ||
        type == typeof(EsDailyStandingGrantCommandActor) || type == typeof(EsDailyStandingGrantCommandContext);
}
