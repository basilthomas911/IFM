using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Runtime qualification only: it must never be a circular prerequisite for Application activation.</summary>
public sealed class EsDailyNativeIntakeHealthCheck(EsDailyNativeIntake intake) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(Result(intake.Failure, intake.RecoveryFailure, intake.CurrentSessionDate, intake.HistoricalSessionDate));

    internal static HealthCheckResult Result(string? currentFailure, string? historicalFailure, string? currentDate, string? historicalDate)
    {
        var data = new Dictionary<string, object> {
            ["currentSessionDate"] = currentDate ?? "Not yet observed",
            ["historicalSessionDate"] = historicalDate ?? "Not yet observed",
            ["historicalRecovery"] = historicalFailure ?? "No reported failure" };
        return currentFailure is { } failure ? HealthCheckResult.Unhealthy(failure, data: data)
            : historicalFailure is { } recovery ? HealthCheckResult.Degraded(
                "Current-session intake is independent; historical recovery requires attention: " + recovery,
                data: data)
            : HealthCheckResult.Healthy(data: data);
    }
}
