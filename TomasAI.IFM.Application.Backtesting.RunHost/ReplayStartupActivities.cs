using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Joins already activated normal due-now data preparation before the ordinary warm-up activity reads it.</summary>
public sealed class ReplayStartupActivities(IApplicationStartupActivities inner,Func<CancellationToken,Task> beforeHistoricalWarmup):IApplicationStartupActivities
{
    public IApplicationStartupActivities Inner=>inner;
    public ValueTask<ApplicationStartupActivityOutcome> ApplyParameterSetsAsync(ApplicationStartupContext context,CancellationToken token)=>inner.ApplyParameterSetsAsync(context,token);
    public ValueTask<ApplicationStartupActivityOutcome> ResolveAuthorityAsync(ApplicationStartupContext context,CancellationToken token)=>inner.ResolveAuthorityAsync(context,token);
    public ValueTask<ApplicationStartupActivityOutcome> ReconcileReferenceDataAsync(ApplicationStartupContext context,CancellationToken token)=>inner.ReconcileReferenceDataAsync(context,token);
    public ValueTask<ApplicationStartupActivityOutcome> ReconcileCurrentContractsAsync(ApplicationStartupContext context,CancellationToken token)=>inner.ReconcileCurrentContractsAsync(context,token);
    public ValueTask<ApplicationStartupActivityOutcome> StartMarketDataAsync(ApplicationStartupContext context,CancellationToken token)=>inner.StartMarketDataAsync(context,token);
    public async ValueTask<ApplicationStartupActivityOutcome> WarmHistoricalAnalyticsAsync(ApplicationStartupContext context,CancellationToken token)
    {await beforeHistoricalWarmup(token).ConfigureAwait(false);return await inner.WarmHistoricalAnalyticsAsync(context,token).ConfigureAwait(false);}
    public ValueTask<ApplicationStartupActivityOutcome> StartRealtimeAnalyticsAsync(ApplicationStartupContext context,CancellationToken token)=>inner.StartRealtimeAnalyticsAsync(context,token);
    public ValueTask<ApplicationStartupActivityOutcome> QualifyOperationalStateAsync(ApplicationStartupContext context,CancellationToken token)=>inner.QualifyOperationalStateAsync(context,token);
}
