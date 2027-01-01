using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Uses public normal workflow options; never impersonates Development or runs its provisioner.</summary>
public static class ReplayWorkflowProfile
{
    public static void ApplyAssignments(IntrinsicTimeStrategyWorkflowOptions options, HarnessCase authored, DateTimeOffset cut)
    {
        HarnessCaseReader.Validate(authored);
        if (cut.Offset != TimeSpan.Zero || cut != authored.StartUtc || authored.WorkflowAssignments is not { Length: > 0 and <= 3 })
            throw new InvalidDataException("HARNESS.WORKFLOW.EXPLICIT_ASSIGNMENTS_REQUIRED");
        var routes = authored.WorkflowAssignments.Select(row =>
        {
            if (row.PortfolioId <= 0 || row.FundId <= 0 || string.IsNullOrWhiteSpace(row.FundName)
                || row.Family != "Future" || row.InstrumentRoot != "ES"
                || row.DeploymentId == Guid.Empty || row.DeploymentVersion <= 0 || row.MandateVersion <= 0
                || row.EffectiveFromUtc.Offset != TimeSpan.Zero || row.EffectiveFromUtc > cut
                || row.EffectiveUntilUtc is {} until && (until.Offset != TimeSpan.Zero || until <= cut)
                || !Enum.TryParse<TimeFrameType>(row.Horizon, out var horizon)
                || horizon is not (TimeFrameType.Daily or TimeFrameType.Weekly or TimeFrameType.Monthly))
                throw new InvalidDataException("HARNESS.WORKFLOW.INVALID_ASSIGNMENT");
            return new IntrinsicTimeFundAssignment(row.PortfolioId, row.FundId, row.FundName, row.Family, row.InstrumentRoot,
                horizon, new(StrategyCatalogKind.Deployment, row.DeploymentId, row.DeploymentVersion), row.MandateVersion,
                row.EffectiveFromUtc.UtcDateTime, row.EffectiveUntilUtc?.UtcDateTime);
        }).ToArray();
        if (routes.Select(row => row.Timeframe).Distinct().Count() != routes.Length)
            throw new InvalidDataException("HARNESS.WORKFLOW.DUPLICATE_HORIZON");
        options.RequiresAssignment = true;
        options.ConfigureAssignments(routes);
        // Opening permission continues to be granted only by AuthorizeBacktestingOpenings and normal financial guards.
    }
}
