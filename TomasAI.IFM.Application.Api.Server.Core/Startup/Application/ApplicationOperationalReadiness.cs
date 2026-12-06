using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

public interface IApplicationOperationalReadiness
{
    Task WaitAsync(CancellationToken token);
}

/// <summary>Positive qualification of actual feed generations, every required indicator and causal ITI input before releasing business execution.</summary>
public sealed class ApplicationOperationalReadiness(IMarketDataApi market, IIndicatorHealthReader indicators,
    IFuturesMarketSessionAuthority sessions, ApplicationStartupOptions options, TimeProvider clock,
    ILogger<ApplicationOperationalReadiness> logger, TradeFeedRecoveryStartupService? tradeFeeds = null) : IApplicationOperationalReadiness
{
    public async Task WaitAsync(CancellationToken token)
    {
        var session = sessions.Current;
        if (session.ActiveValueDate is null)
        {
            logger.LogInformation("Operational startup is scheduled stopped; live-feed prerequisites are inactive.");
            return;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(options.ParticipantTimeout);
        string[] missing = ["No readiness observations"];
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var backend = await market.GetBackendStatusAsync(deadline.Token).ConfigureAwait(false);
                var rows = await indicators.ReadAsync(session.ActiveValueDate.Value, deadline.Token).ConfigureAwait(false);
                missing = Missing(backend, rows, session.ActiveValueDate.Value, FuturesItiOrderedIngress.AllowsEntries);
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
                await Task.Delay(TimeSpan.FromSeconds(1), clock, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"Operational startup prerequisites did not qualify within {options.ParticipantTimeout}: {string.Join("; ", missing)}");
        }
    }

    internal static string[] Missing(MarketDataBackendStatus backend, IndicatorHealthEntry[] indicators, DateOnly date, bool orderedReady)
    {
        var missing = new List<string>();
        if (!backend.Ready || backend.ValueDate != date) missing.Add("MarketData Host/session");
        foreach (var (role, dataset) in new[] { ("Futures", "GLBX.MDP3"), ("Futures", "XCBF.PITCH"), ("Options", "GLBX.MDP3") })
            if (!backend.Datasets.Any(item => item.Role == role && item.Dataset == dataset && item.Running && item.Healthy && item.ValueDate == date))
                missing.Add(role + "/" + dataset);
        foreach (var dataset in backend.Datasets.Where(item => (item.Role == "Futures" || item.Running) && !item.Healthy))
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
