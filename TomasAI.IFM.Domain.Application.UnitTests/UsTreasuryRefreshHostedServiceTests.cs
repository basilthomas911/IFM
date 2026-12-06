using TomasAI.IFM.Application.Api.Server.Core.MarketData.Treasury;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using System.Reflection;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class UsTreasuryRefreshHostedServiceTests
{
    public class PricingMarketData : DispatchProxy
    {
        public Func<Task<TreasuryPricingResult>> Warm = null!;
        protected override object? Invoke(MethodInfo? method,object?[]? args)
            => method?.Name==nameof(IMarketDataApi.WarmTreasuryPricingAsync)?Warm():throw new InvalidOperationException("Unexpected market-data operation");
    }
    sealed class WarmupClock : TimeProvider
    {
        public DateTimeOffset Now=new(2026,12,6,14,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    sealed class ImmediateImport : IFmpMarketDataImportCoordinator
    {
        public Task<FmpMarketDataImportResult> ImportAsync(FmpMarketDataImportRequest request,CancellationToken cancellationToken=default)
            =>Task.FromResult(new FmpMarketDataImportResult(request.FromInclusive,request.ToInclusive,1,1,0,0,false,[]));
    }
    sealed class WarmupLog : ILogger<UsTreasuryRefreshHostedService>
    {
        public ConcurrentQueue<LogLevel> Levels=new();
        public TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
        public bool IsEnabled(LogLevel level)=>true;
        public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> format)
        { Levels.Enqueue(level);if(format(state,error).StartsWith("Official Treasury pricing ready:",StringComparison.Ordinal))Ready.TrySetResult(); }
    }
    sealed class LaggingOfficialFeeds(WarmupClock clock) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var published=request.RequestUri!.AbsoluteUri==UsTreasuryCurve.PublishedEndpoint;
            if(published)clock.Now=clock.Now.AddSeconds(1); // Acquisition finishes after the first frozen valuation.
            var body=published
                ? "<QR_BC_CM><LIST_G_WEEK_OF_MONTH><G_WEEK_OF_MONTH><LIST_G_NEW_DATE><G_NEW_DATE><NEW_DATE>12-04-2026</NEW_DATE><LIST_G_BC_CAT><G_BC_CAT><BC_1MONTH>4.28</BC_1MONTH></G_BC_CAT></LIST_G_BC_CAT></G_NEW_DATE></LIST_G_NEW_DATE></G_WEEK_OF_MONTH></LIST_G_WEEK_OF_MONTH></QR_BC_CM>"
                : "<feed xmlns='http://www.w3.org/2005/Atom' xmlns:d='http://schemas.microsoft.com/ado/2007/08/dataservices' xmlns:m='http://schemas.microsoft.com/ado/2007/08/dataservices/metadata'><entry><content><m:properties><d:NEW_DATE>2026-12-03T00:00:00</d:NEW_DATE><d:BC_1MONTH>4.29</d:BC_1MONTH></m:properties></content></entry></feed>";
            // The latest request crosses November; return an empty valid month there.
            if(request.RequestUri.Query.EndsWith("202611",StringComparison.Ordinal))body="<feed xmlns='http://www.w3.org/2005/Atom'/>";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
        }
    }

    [Fact]
    public async Task Lagging_monthly_HTTP200_feed_warms_from_newer_official_publication_without_warning_or_lookahead()
    {
        var clock=new WarmupClock();using var handler=new LaggingOfficialFeeds(clock);using var http=new HttpClient(handler);
        using var source=new UsTreasuryCurve(http,clock);using var pricing=new TreasuryPricingProvider(source,clock);
        var backend=DispatchProxy.Create<IMarketDataApi,PricingMarketData>();var calls=0;
        ((PricingMarketData)(object)backend).Warm=()=>{calls++;return pricing.GetAsync(clock.Now,0,UsTreasuryPublicationCalendar.Default2026,UsTreasuryCurve.ConversionPolicy,default);};
        var log=new WarmupLog();
        using var service=new UsTreasuryRefreshHostedService(new Readiness(true),new ImmediateImport(),backend,UsTreasuryPublicationCalendar.Default2026,clock,log);
        await service.StartAsync(default);await log.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2,calls);Assert.DoesNotContain(log.Levels,level=>level>=LogLevel.Warning);
    }
    // Neither scenario may reach pricing: the import is pending or bootstrap is unhealthy.
    public class UnexpectedMarketDataCall : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => throw new InvalidOperationException($"Unexpected backend call before import completion: {method?.Name}");
    }
    static IMarketDataApi MarketData() => DispatchProxy.Create<IMarketDataApi, UnexpectedMarketDataCall>();

    sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);
    }
    sealed class Readiness(bool healthy) : IApplicationBootstrapReadiness
    {
        public TaskCompletionSource Checked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) { Checked.TrySetResult(); return Task.FromResult(healthy); }
    }
    sealed class Imports : IFmpMarketDataImportCoordinator
    {
        public TaskCompletionSource<FmpMarketDataImportRequest> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<FmpMarketDataImportResult> ImportAsync(FmpMarketDataImportRequest request, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult(request);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException();
        }
    }
    [Fact]
    public async Task Startup_does_not_wait_for_import_and_shutdown_cancels_pending_submission()
    {
        var clock = new Clock(); var imports = new Imports();
        using var service = new UsTreasuryRefreshHostedService(new Readiness(true), imports,
            MarketData(), UsTreasuryPublicationCalendar.Default2026,
            clock, NullLogger<UsTreasuryRefreshHostedService>.Instance);
        await service.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
        var request = await imports.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new DateOnly(2026, 9, 4), request.FromInclusive);
        Assert.Equal(request.FromInclusive, request.ToInclusive);
        Assert.True(request.IncludeTreasury); Assert.False(request.IncludeEconomicCalendar);
        await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
    }
    [Fact]
    public async Task No_import_is_submitted_before_actor_bootstrap_is_healthy()
    {
        var clock = new Clock(); var imports = new Imports(); var readiness = new Readiness(false);
        using var service = new UsTreasuryRefreshHostedService(readiness, imports,
            MarketData(), UsTreasuryPublicationCalendar.Default2026,
            clock, NullLogger<UsTreasuryRefreshHostedService>.Instance);
        await service.StartAsync(default);
        await readiness.Checked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(imports.Entered.Task.IsCompleted);
        await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
    }
}
