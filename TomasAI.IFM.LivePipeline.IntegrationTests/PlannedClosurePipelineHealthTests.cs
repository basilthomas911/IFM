using Microsoft.Extensions.Diagnostics.HealthChecks;
using TomasAI.IFM.Application.Api.Server.Core.Development.Verification;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class PlannedClosurePipelineHealthTests
{
    [Theory]
    [InlineData(false,true,true,"Healthy")]
    [InlineData(true,true,true,"Unhealthy")]
    [InlineData(false,false,true,"Unhealthy")]
    [InlineData(false,true,false,"Unhealthy")]
    public void Outer_health_gate_accepts_only_freshly_verified_idle_closure(bool open,bool authority,bool waiting,string expected)
    {
        var now=DateTime.UtcNow;
        var snapshot=new LivePipelineHealthSnapshot(now,null,"Inactive",[
            new("Session authority","session","Healthy","Authoritative",now),
            new("ITI ordered intake","ES","Inactive","Awaiting first input",now)]);
        var session=new MarketSessionReadModel{OperationalValueDate=new(2026,11,27),ActiveValueDate=open?new DateOnly(2026,11,27):null,
            State=open?TomasAI.IFM.Domain.MarketData.Shared.FuturesMarketState.LiveTrading:TomasAI.IFM.Domain.MarketData.Shared.FuturesMarketState.Closed,
            Revision=1,SessionStartUtc=now.AddHours(-1),SessionEndUtc=now.AddHours(1),NextTransitionUtc=now.AddHours(2),AsOfUtc=now};
        Assert.Equal(expected,LivePipelineHealthCheck.EvaluateAvailability(snapshot,false,waiting?
            TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.AwaitingFirstInputReason:"Source fenced",
            authority?session:null).Status.ToString());
    }
    [Theory]
    [InlineData(26,18,0)] [InlineData(27,18,15)]
    public void Daily_initialization_refreshes_after_early_close_without_an_operational_date_change(int day,int hour,int minute)
    {
        var date=new DateOnly(2026,11,day);
        var close=new DateTimeOffset(2026,11,day,hour,minute,0,TimeSpan.Zero);
        var calendar=new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar();
        var before=TomasAI.IFM.Application.Api.Server.Core.MarketData.Initialization.HistoricalDailyAnalyticsInitializationService.RefreshKey(date,close.AddSeconds(-1),calendar);
        var after=TomasAI.IFM.Application.Api.Server.Core.MarketData.Initialization.HistoricalDailyAnalyticsInitializationService.RefreshKey(date,close.AddSeconds(1),calendar);
        Assert.Equal(before.Operational,after.Operational); Assert.NotEqual(before.Completed,after.Completed); Assert.Equal(date,after.Completed);
    }
    [Theory]
    [InlineData(false,0,0,true,"Inactive")]
    [InlineData(true,0,0,true,"Unhealthy")]
    [InlineData(false,1,0,true,"Unhealthy")]
    [InlineData(false,0,1,true,"Unhealthy")]
    [InlineData(false,0,0,false,"Unhealthy")]
    public void Closed_market_idle_intake_is_inactive_but_backlogs_and_faults_remain_unhealthy(bool open,long captured,long pending,bool waiting,string expected)
    {
        var now=DateTime.UtcNow;
        var session=new MarketSessionReadModel{OperationalValueDate=new(2026,11,27),ActiveValueDate=open?new DateOnly(2026,11,27):null,
            State=open?TomasAI.IFM.Domain.MarketData.Shared.FuturesMarketState.LiveTrading:TomasAI.IFM.Domain.MarketData.Shared.FuturesMarketState.Closed,
            Revision=1,SessionStartUtc=now.AddHours(-1),SessionEndUtc=now.AddHours(1),NextTransitionUtc=now.AddHours(2),AsOfUtc=now};
        Assert.Equal(expected,RemoteLivePipelineProbe.OrderedSourceStatus(session,false,captured,pending,waiting?
            TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation.FuturesItiOrderedIngress.AwaitingFirstInputReason:"Source fenced after a gap"));
    }
    [Theory]
    [InlineData("Healthy", null, "Healthy", HealthStatus.Healthy)]
    [InlineData("Inactive", null, "Healthy", HealthStatus.Healthy)]
    [InlineData("Inactive", null, "Inactive", HealthStatus.Healthy)]
    [InlineData("Inactive", null, "Degraded", HealthStatus.Degraded)]
    [InlineData("Inactive", null, "Unknown", HealthStatus.Degraded)]
    [InlineData("Inactive", null, "Unhealthy", HealthStatus.Degraded)]
    [InlineData("Unknown", null, "Healthy", HealthStatus.Degraded)]
    [InlineData("Inactive", "2026-11-20", "Healthy", HealthStatus.Degraded)]
    public void Planned_closure_requires_verified_components_and_no_active_session(string status,
        string? date, string componentStatus, HealthStatus expected)
    {
        var now = DateTime.UtcNow;
        var snapshot = new LivePipelineHealthSnapshot(now, date is null ? null : DateOnly.Parse(date), status,
            [new("Session authority", "session", "Healthy", "Authoritative session", now),
             new("MarketData dataset", "Futures", componentStatus, "Observed state", now)]);
        Assert.Equal(expected, LivePipelineHealthCheck.Evaluate(snapshot).Status);
    }

    [Fact]
    public void Missing_or_invalid_session_evidence_cannot_qualify_a_closed_pipeline()
    {
        Assert.Equal(HealthStatus.Degraded, LivePipelineHealthCheck.Evaluate(new(DateTime.UtcNow, null, "Inactive", [])).Status);
        Assert.Equal(HealthStatus.Degraded, LivePipelineHealthCheck.Evaluate(new(DateTime.UtcNow, null, "Inactive",
            [new("Session authority", "session", "Unhealthy", "Invalid session", DateTime.UtcNow)])).Status);
    }
}
