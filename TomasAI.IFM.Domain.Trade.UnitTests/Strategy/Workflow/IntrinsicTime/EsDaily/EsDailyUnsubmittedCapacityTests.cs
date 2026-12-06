using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyUnsubmittedCapacityTests
{
    [Theory]
    [InlineData(WorkflowStrategyMachineStatus.Completed, StrategyWorkflowOutcome.NoTrade, true)]
    [InlineData(WorkflowStrategyMachineStatus.Failed, StrategyWorkflowOutcome.PipelineFailed, true)]
    [InlineData(WorkflowStrategyMachineStatus.Failed, StrategyWorkflowOutcome.InvalidResult, true)]
    [InlineData(WorkflowStrategyMachineStatus.TimedOut, StrategyWorkflowOutcome.TimedOut, true)]
    [InlineData(WorkflowStrategyMachineStatus.Cancelled, StrategyWorkflowOutcome.Cancelled, true)]
    [InlineData(WorkflowStrategyMachineStatus.Started, StrategyWorkflowOutcome.None, false)]
    [InlineData(WorkflowStrategyMachineStatus.Completed, StrategyWorkflowOutcome.Completed, false)]
    [InlineData(WorkflowStrategyMachineStatus.Failed, StrategyWorkflowOutcome.ConsistencyFault, false)]
    public void Only_definitively_unsubmitted_terminal_work_releases_opportunity_capacity(
        WorkflowStrategyMachineStatus status, StrategyWorkflowOutcome outcome, bool expected)
    {
        var view = new IntrinsicTimeStrategyWorkflowView { Status = status, Outcome = outcome,
            DailyFuturesEntry = new DailyFuturesEntryState { EsDaily = new() } };
        Assert.Equal(expected, EsDailyCapacitySettlementService.DefinitiveNoTrade(view));
        Assert.False(EsDailyCapacitySettlementService.DefinitiveNoTrade(view with { DailyFuturesEntry = null }));
        Assert.False(EsDailyCapacitySettlementService.DefinitiveNoTrade(view with { FinancialHandoff = new() }));
        if (status != WorkflowStrategyMachineStatus.Completed)
        {
            Assert.False(EsDailyCapacitySettlementService.DefinitiveNoTrade(view with { RiskManagement = new() { InputWorkflowRevision = 7 } }));
            Assert.False(EsDailyCapacitySettlementService.DefinitiveNoTrade(view with { RiskManagement = new() { StartedAtUtc = DateTime.UnixEpoch } }));
        }
    }
}
