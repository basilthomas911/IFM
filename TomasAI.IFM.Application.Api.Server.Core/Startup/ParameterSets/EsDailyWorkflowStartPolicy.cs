using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit new-policy assignment owns automatic ES/Daily routing, including when new entries are disabled.</summary>
public sealed class EsDailyWorkflowStartPolicy(IntrinsicTimeStrategyWorkflowOptions options, IParameterSetsApi parameters,
    Func<string?> emulatorAccountAlias, bool esDailyOnly = false) : IIntrinsicTimeWorkflowStartPolicy, IEsDailyLegacyTriggerSuppression
{
    // This policy controls only the legacy Generate-completion bridge. The resident
    // ES/Daily intake and explicitly prepared opening commands retain options.Enabled.
    public bool Enabled => options.Enabled && (!esDailyOnly || options.PublishAnalysisUpdates);
    public bool RequiresAssignment => options.RequiresAssignment;
    public IntrinsicTimeFundAssignment? ResolveAssignment(FuturesItiSignalEntityId signal, DateTime now) => options.ResolveAssignment(signal, now);

    public async ValueTask<bool> SuppressLegacyTriggerAsync(FuturesItiSignalEntityId signal, DateTime now, CancellationToken token = default)
    {
        if (esDailyOnly) return true;
        if (signal.TimePeriod != TimeFrameType.Daily || !signal.ContractId.StartsWith("ES", StringComparison.Ordinal)) return false;
        var account = emulatorAccountAlias();
        if (string.IsNullOrWhiteSpace(account)) return false;
        var mandate = options.ResolveAssignment(signal, now);
        var scope = EsDailyParameterScopeModel.Create(account, mandate?.FundId ?? options.FundId, mandate?.PortfolioId ?? options.PortfolioId);
        var result = await parameters.AssignmentAsync(scope, token).ConfigureAwait(false);
        if (!result.Success || result.Value is null || result.Value.Scope != scope)
            throw new InvalidOperationException("ES_DAILY.LEGACY_ROUTE_ASSIGNMENT_UNAVAILABLE");
        // Disabling/retiring the selected new policy must not silently start an
        // older strategy. Existing accepted executions retain their own exit owner.
        if (result.Value.Assignment is not { } assignment) return false;
        if (assignment.Scope != scope || assignment.Reference.ComponentCode != "strategy-workflow.es-daily-portfolio")
            throw new InvalidOperationException("ES_DAILY.LEGACY_ROUTE_ASSIGNMENT_INVALID");
        return true;
    }
}
