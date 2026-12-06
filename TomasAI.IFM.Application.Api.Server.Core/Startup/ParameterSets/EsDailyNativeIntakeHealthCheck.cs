using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Runtime qualification only: it must never be a circular prerequisite for Application activation.</summary>
public sealed class EsDailyNativeIntakeHealthCheck(EsDailyNativeIntake intake) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(intake.Failure is { } failure ? HealthCheckResult.Unhealthy(failure) : HealthCheckResult.Healthy());
}
