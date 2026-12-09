using Microsoft.Extensions.Diagnostics.HealthChecks;
using TomasAI.IFM.Application.Api.Server.Core.Observability.HealthChecks;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
namespace TomasAI.IFM.Application.Api.Server.Core.Development.Verification;
/// <summary>Observes the independent backend and API actors without owning provider recovery.</summary>
public sealed class RemoteLivePipelineProbe(IMarketDataApi market, ActorRuntimeHealthCheck actors,
    IFuturesMarketSessionAuthority sessions, TimeProvider time, BackendDiagnosticReads? diagnostics = null,
    FuturesItiSignalRuntimeTelemetry? itiTelemetry = null,
    Startup.ParameterSets.EsDailyNativeIntake? esDailyIntake = null) : ILivePipelineProbe
{
    public async Task<LivePipelineHealthSnapshot> CheckAsync(CancellationToken token)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var session = sessions.Current;
        var checks = new List<LivePipelineCheck> { new("Session authority", "session", session.IsValid ? "Healthy" : "Unhealthy", "Authoritative exchange session.", now) };
        var backend = await (diagnostics?.StatusAsync(token) ?? market.GetBackendStatusAsync(token)).ConfigureAwait(false);
        checks.Add(new("MarketData Host", "control", backend.Ready ? "Healthy" : "Degraded", "Independent backend control response.", now));
        foreach (var dataset in backend.Datasets)
            checks.Add(new("MarketData dataset", dataset.Role + "/" + dataset.Dataset,
                dataset.Healthy ? "Healthy" : !dataset.Running && session.ActiveValueDate is null ? "Inactive" : "Degraded",
                dataset.Error ?? dataset.Lifecycle, now, Required: dataset.Role == "Futures") { RecoveryState = dataset.Lifecycle });
        var actorHealth = await actors.CheckHealthAsync(new HealthCheckContext(), token).ConfigureAwait(false);
        checks.Add(new("Actor routing", "API", actorHealth.Status == HealthStatus.Healthy ? "Healthy" : "Degraded", actorHealth.Description ?? "Actor runtime observation.", now));
        if (itiTelemetry?.GetSnapshot() is { OrderedIntakeEnabled: true } iti)
        {
            var source = TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.AllowsEntries;
            var status = OrderedSourceStatus(session, source, iti.OrderedCaptured, iti.OrderedPending,
                TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.StatusReason);
            checks.Add(new("ITI ordered intake", "ES", status,
                $"Captured={iti.OrderedCaptured}; processed={iti.OrderedProcessed}; pending={iti.OrderedPending}; batches={iti.OrderedBatches}; epoch={iti.SourceEpoch}; ordinal={iti.SourceOrdinal}; "
                    + TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.StatusReason,
                now, iti.LastCommandAcceptedUtc));
            checks.Add(new("ITI durable completion", "ES", "Healthy",
                $"Committed={iti.CommittedEvents}; projected={iti.ProjectionCompletions}; handled={iti.HandledCompletions}; workflows={iti.WorkflowRequests}; failures={iti.Failures}.",
                now, iti.LastCompletionHandledUtc, Required: false));
        }
        if (esDailyIntake is not null)
            checks.Add(NativeIntakeCheck(esDailyIntake.Failure, now, session.ActiveValueDate is not null));
        return new(now, session.ActiveValueDate, session.ActiveValueDate is null ? "Inactive" : checks.Where(x => x.Required).All(x => x.Status is "Healthy" or "Inactive") ? "Healthy" : "Degraded", checks);
    }
    internal static LivePipelineCheck NativeIntakeCheck(string? failure, DateTime now, bool required)
        => new("ES/Daily native intake", "ES", failure is null ? "Healthy" : "Unhealthy",
            failure ?? "Original ES/Daily inputs are being consumed without a reported failure.", now, Required: required);
    internal static string OrderedSourceStatus(MarketSessionReadModel session, bool allowsEntries, long captured, long pending, string reason)
        => allowsEntries ? "Healthy"
            : session.IsValid && session.ActiveValueDate is null && captured == 0 && pending == 0
                && reason == TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.AwaitingFirstInputReason
                ? "Inactive" : "Unhealthy";
    public Task HardResetAsync(LivePipelineHealthSnapshot snapshot, CancellationToken token)
        => Task.FromException(new InvalidOperationException("Dataset recovery belongs to MarketData Host."));
    public Task RecoverDownstreamAsync(LivePipelineCheck check, DateOnly date, CancellationToken token)
        => Task.FromException(new InvalidOperationException("Actor recovery belongs to its supervisor."));
}
