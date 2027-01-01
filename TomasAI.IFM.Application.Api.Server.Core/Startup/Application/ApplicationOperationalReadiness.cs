using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

public interface IApplicationOperationalReadiness
{
    Task WaitAsync(CancellationToken token);
}

/// <summary>Positive qualification of actual feed generations, every required indicator and causal ITI input before releasing business execution.</summary>
public sealed class ApplicationOperationalReadiness(IMarketDataApi market, IIndicatorHealthReader indicators,
    IFuturesMarketSessionAuthority sessions, ApplicationStartupOptions options, TimeProvider clock,
    ILogger<ApplicationOperationalReadiness> logger, TradeFeedRecoveryStartupService? tradeFeeds = null,
    RequiredFuturesContractSet? requiredContracts = null, TomasAI.IFM.Shared.Time.PhysicalTime? physicalTime = null,
    TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null) : IApplicationOperationalReadiness
{
    readonly TimeProvider physicalClock = PhysicalClock(physicalTime);
    static TimeProvider PhysicalClock(TomasAI.IFM.Shared.Time.PhysicalTime? time)
    {
        var result = time?.Provider ?? TimeProvider.System;
        if (result is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
            throw new ArgumentException("Operational readiness supervision requires an independent physical clock.", nameof(time));
        return result;
    }
    public async Task WaitAsync(CancellationToken token)
    {
        var session = sessions.Current;
        if (session.ActiveValueDate is null)
        {
            logger.LogInformation("Operational startup is scheduled stopped; live-feed prerequisites are inactive.");
            return;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var replay = clock is TomasAI.IFM.Shared.Time.IMessageClockIdentity;
        if (replay) deadline.CancelAfter(options.ParticipantTimeout);
        string[] missing = ["No readiness observations"];
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                MarketDataBackendStatus backend;
                IndicatorHealthEntry[] rows;
                try
                {
                    using var probe = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                    probe.CancelAfter(options.ParticipantTimeout);
                    backend = await market.GetBackendStatusAsync(probe.Token).WaitAsync(probe.Token).ConfigureAwait(false);
                    rows = await indicators.ReadAsync(session.ActiveValueDate.Value, probe.Token).WaitAsync(probe.Token).ConfigureAwait(false);
                }
                catch (Exception error) when (!replay && !token.IsCancellationRequested &&
                    error is OperationCanceledException or TimeoutException or IOException)
                {
                    logger.LogWarning("Operational startup read unavailable ({Type}); qualification will retry.",error.GetType().Name);
                    await Task.Delay(TimeSpan.FromSeconds(1),physicalClock,token).ConfigureAwait(false);
                    continue;
                }
                if (requiredContracts?.IsReplayEsDaily == true && clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
                    throw new InvalidOperationException("REPLAY.CONTRACT_SCOPE.REQUIRES_FRAME_CLOCK");
                missing = Missing(backend, rows, session.ActiveValueDate.Value, FuturesItiOrderedIngress.AllowsEntries, requiredContracts,workload);
                var restored = tradeFeeds?.Current;
                if (tradeFeeds is not null && (restored is null || !restored.Restored || restored.ValueDate != session.ActiveValueDate.Value))
                    missing = [.. missing, "Saved trade feed subscriptions not restored"];
                if (sessions.Current.Revision != session.Revision)
                    throw new InvalidOperationException("Session authority changed during operational qualification; startup must retry.");
                if (missing.Length == 0)
                {
                    logger.LogInformation("Operational readiness verified: feeds={Feeds}; requiredIndicators={Indicators}; ordered ITI input ready. Business processing may now start.",
                        backend.Datasets.Select(item => item.Role + "/" + item.Dataset).ToArray(), rows.Length);
                    return;
                }
                logger.LogInformation("Operational startup waiting for prerequisites; business processing remains blocked: {Missing}", missing);
                await Task.Delay(TimeSpan.FromSeconds(1), physicalClock, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"Operational startup prerequisites did not qualify within {options.ParticipantTimeout}: {string.Join("; ", missing)}");
        }
    }

    internal static string[] Missing(MarketDataBackendStatus backend, IndicatorHealthEntry[] indicators, DateOnly date, bool orderedReady,
        RequiredFuturesContractSet? requiredContracts = null,TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null)
    {
        var missing = new List<string>();
        if (!backend.Ready || backend.ValueDate != date) missing.Add("MarketData Host/session");
        var policy=workload??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full;
        var esOnly = requiredContracts?.IsEsOnly == true || !policy.IncludesVx;
        if (requiredContracts?.IsReplayEsDaily == true && backend.RecoveryOwnership != MarketDataRecoveryOwnership.FileReplay)
            missing.Add("ES/Daily historical scope requires FileReplay ownership");
        var includesOptions=policy.IncludesOptions && !esOnly;
        if(!includesOptions&&backend.Datasets.Any(item=>item.Role=="Options"&&item.Running))missing.Add("Options owner is outside the explicit Daily futures workload");
        if(esOnly&&backend.Datasets.Any(item=>item.Dataset=="XCBF.PITCH"&&item.Running))missing.Add("VX owner is outside the explicit ES-only workload");
        var datasets = esOnly ? new[] { ("Futures", "GLBX.MDP3") }
            : !includesOptions ? new[] {("Futures","GLBX.MDP3"),("Futures","XCBF.PITCH")}
            : new[] { ("Futures", "GLBX.MDP3"), ("Futures", "XCBF.PITCH"), ("Options", "GLBX.MDP3") };
        foreach (var (role, dataset) in datasets)
            if (!backend.Datasets.Any(item => item.Role == role && item.Dataset == dataset && item.Running && item.Healthy && item.ValueDate == date))
                missing.Add(role + "/" + dataset);
        foreach (var dataset in backend.Datasets.Where(item => (item.Running || item.Role == "Futures" && (!esOnly || item.Dataset == "GLBX.MDP3")) && !item.Healthy))
            missing.Add($"{dataset.Role}/{dataset.Dataset}: {dataset.Error ?? dataset.Lifecycle}");
        // The runtime audit can exempt one horizon from global health. At initial
        // activation every configured horizon must have its own seed ready.
        var required = indicators;
        if (required.Length == 0) missing.Add("Required indicator observations absent");
        missing.AddRange(required.Where(item => !item.Ready).Select(item => $"{item.ContractId}/{item.TimeFrame}/{item.Indicator}: {item.Reason}"));
        if (!orderedReady) missing.Add("First current committed ITI input/causal ATR: " + FuturesItiOrderedIngress.StatusReason);
        return missing.ToArray();
    }
}
