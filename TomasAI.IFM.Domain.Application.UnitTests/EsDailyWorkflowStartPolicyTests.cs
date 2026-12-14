using System.Reflection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyWorkflowStartPolicyTests
{
    [Theory]
    [InlineData(TimeFrameType.Daily)]
    [InlineData(TimeFrameType.Weekly)]
    [InlineData(TimeFrameType.Monthly)]
    public async Task Selected_ES_execution_keeps_analysis_updates_visible_without_authorizing_legacy_orders(TimeFrameType horizon)
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, EsDailyOnly = true, PublishAnalysisUpdates = true,
            ExecuteDevelopmentOpenings = true };
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>();
        var policy = new EsDailyWorkflowStartPolicy(options, api, () => throw new InvalidOperationException("Analysis does not resolve a trading assignment."), esDailyOnly: true);
        Assert.True(policy.Enabled);
        // The completion bridge turns this suppression result into AnalysisOnly,
        // which clears opening evidence and is refused by the opening factory.
        Assert.True(await policy.SuppressLegacyTriggerAsync(new("ES20261218", new(2026,12,10), horizon), DateTime.UnixEpoch));
        Assert.Equal(0, ((AssignmentProxy)(object)api).Calls);
        Assert.True(options.EsDailyOnly); Assert.True(options.OpeningExecutionsEnabled);
        options.Enabled = false;
        Assert.False(policy.Enabled);
    }
    [Theory]
    [InlineData("ES20261218", TimeFrameType.Daily)]
    [InlineData("ES20261218", TimeFrameType.Weekly)]
    [InlineData("ES20261218", TimeFrameType.Monthly)]
    [InlineData("NQ20261218", TimeFrameType.Daily)]
    public async Task Explicit_ES_Daily_only_mode_never_falls_back_to_any_legacy_automatic_strategy(string contract,TimeFrameType horizon)
    {
        var api=DispatchProxy.Create<IParameterSetsApi,AssignmentProxy>();
        var policy=new EsDailyWorkflowStartPolicy(new() { Enabled=true },api,()=>throw new InvalidOperationException("No legacy route lookup expected."),esDailyOnly:true);
        Assert.False(policy.Enabled);
        Assert.True(await policy.SuppressLegacyTriggerAsync(new(contract,new(2026,12,7),horizon),DateTime.UnixEpoch));
        Assert.Equal(0,((AssignmentProxy)(object)api).Calls);
    }
    [Fact]
    public async Task Es_only_policy_blocks_real_legacy_completion_admission_without_disabling_resident_options()
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, EsDailyOnly = true };
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>();
        var policy = new EsDailyWorkflowStartPolicy(options, api, () => throw new InvalidOperationException("No lookup expected"), esDailyOnly: true);
        var context = NSubstitute.Substitute.For<TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor.IFuturesItiSignalEventContext>();
        NSubstitute.SubstituteExtensions.Returns(context.WorkflowStartPolicy, policy);
        var completion = new TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesItiSignalGeneratedCompleteEvent();
        var method = typeof(TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.FuturesItiSignalGeneratedComplete)
            .GetMethod("StartStrategyWorkflowAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        await (ValueTask)method.Invoke(null, [completion, context, null, null])!;
        Assert.Empty(NSubstitute.SubstituteExtensions.ReceivedCalls(context).SelectMany(call => call.GetArguments())
            .OfType<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands.ExecuteIntrinsicTimeStrategyWorkflowCommand>());
        Assert.True(options.Enabled); Assert.True(options.EsDailyOnly);
        Assert.Equal(0, ((AssignmentProxy)(object)api).Calls);
    }

    public class AssignmentProxy : DispatchProxy
    {
        public int Calls;
        public bool Fail;
        public ParameterAssignmentRevision? Assignment;
        public ParameterAssignmentScope? Scope;
        protected override object Invoke(MethodInfo? method, object?[]? args)
        {
            Assert.Equal(nameof(IParameterSetsApi.AssignmentAsync), method!.Name);
            Calls++;
            if (Fail) throw new IOException("Assignment owner unavailable");
            Scope = Assert.IsType<ParameterAssignmentScope>(args![0]);
            return Task.FromResult<ServiceResult<ParameterAssignmentSnapshot>>(new ServiceOk<ParameterAssignmentSnapshot>(
                new(new(Guid.NewGuid()), Scope, 1, Assignment)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Explicit_new_policy_assignment_suppresses_legacy_even_when_entries_are_disabled(bool enabled)
    {
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>(); var proxy = (AssignmentProxy)(object)api;
        var scope = EsDailyParameterScopeModel.Create("Isolated", 101, 7);
        proxy.Assignment = new(Guid.NewGuid(), scope, 1, new(Guid.NewGuid(), 1, "strategy-workflow.es-daily-portfolio", new('a', 64)),
            enabled, ParameterApplicationPolicy.NextOperation, DateTime.UnixEpoch, "test");
        var policy = new EsDailyWorkflowStartPolicy(new() { Enabled = true, FundId = 101, PortfolioId = 7 }, api, () => "Isolated");
        Assert.True(await policy.SuppressLegacyTriggerAsync(new("ES20261218", new(2026, 12, 7), TimeFrameType.Daily), DateTime.UnixEpoch));
        Assert.Equal(scope, proxy.Scope); Assert.Equal(1, proxy.Calls);
    }

    [Theory]
    [InlineData("NQ20261218", TimeFrameType.Daily)]
    [InlineData("MES20261218", TimeFrameType.Daily)]
    [InlineData("ES20261218", TimeFrameType.Weekly)]
    [InlineData("ES20261218", TimeFrameType.Monthly)]
    public async Task Unrelated_markets_and_horizons_do_not_query_or_change_legacy_routing(string contract, TimeFrameType horizon)
    {
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>(); var proxy = (AssignmentProxy)(object)api;
        var policy = new EsDailyWorkflowStartPolicy(new(), api, () => throw new InvalidOperationException("No account access expected"));
        Assert.False(await policy.SuppressLegacyTriggerAsync(new(contract, new(2026, 12, 7), horizon), DateTime.UnixEpoch));
        Assert.Equal(0, proxy.Calls);
    }

    [Fact]
    public async Task Non_emulator_broker_does_not_consult_emulator_assignments_or_change_legacy_routing()
    {
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>(); var proxy = (AssignmentProxy)(object)api;
        var policy = new EsDailyWorkflowStartPolicy(new(), api, () => null);
        Assert.False(await policy.SuppressLegacyTriggerAsync(new("ES20261218", new(2026, 12, 7), TimeFrameType.Daily), DateTime.UnixEpoch));
        Assert.Equal(0, proxy.Calls);
    }

    [Fact]
    public async Task No_new_assignment_preserves_legacy_but_owner_failure_cannot_enable_fallback()
    {
        var api = DispatchProxy.Create<IParameterSetsApi, AssignmentProxy>(); var proxy = (AssignmentProxy)(object)api;
        var policy = new EsDailyWorkflowStartPolicy(new() { FundId = 101, PortfolioId = 7 }, api, () => "Isolated");
        var signal = new FuturesItiSignalEntityId("ES20261218", new(2026, 12, 7), TimeFrameType.Daily);
        Assert.False(await policy.SuppressLegacyTriggerAsync(signal, DateTime.UnixEpoch));
        proxy.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => policy.SuppressLegacyTriggerAsync(signal, DateTime.UnixEpoch).AsTask());
    }
}
