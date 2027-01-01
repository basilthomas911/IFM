using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayWorkflowProfileTests
{
    static HarnessCase Case()
    {
        var start = DateTimeOffset.Parse("2026-11-04T14:30:00Z");
        return new(1, "authored", new string('a', 64), start, start.AddHours(7),
            new(50000, 25000, 50000, 1, .02m, 1000),
            new("policy.v1", HarnessEntryEvidence.MorningBull, HarnessPnlSign.Profit, "exit.v1", 1, false), [], [],
            [new("workflow", [], [], [], [], [])], ["workflow"],
            [new(101, 701, "Daily", "Future", "ES", "Daily", Guid.NewGuid(), 2, 1, start.AddDays(-1), null)]);
    }

    [Fact]
    public void Assignment_enforcement_uses_explicit_data_without_granting_opening_permission()
    {
        var c = Case(); var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, EsDailyOnly = true, PublishAnalysisUpdates = true };
        ReplayWorkflowProfile.ApplyAssignments(options, c, c.StartUtc);
        Assert.True(options.RequiresAssignment);
        var route = options.ResolveAssignment(new("ES20261218", new(2026, 11, 4), TimeFrameType.Daily), c.StartUtc.UtcDateTime);
        Assert.NotNull(route); Assert.Equal(701, route.FundId); Assert.Equal(c.WorkflowAssignments![0].DeploymentId, route.Deployment.Id);
        Assert.False(options.OpeningExecutionsEnabled);
        Assert.True(options.PublishAnalysisUpdates); Assert.True(options.EsDailyOnly);
        Assert.Null(options.ResolveAssignment(new("VX20261216", new(2026, 11, 4), TimeFrameType.Daily), c.StartUtc.UtcDateTime));
    }

    [Theory]
    [InlineData("missing")][InlineData("duplicate")][InlineData("future")]
    public void Invalid_or_unavailable_routes_do_not_partially_modify_workflow_options(string fault)
    {
        var c = Case();
        c = c with { WorkflowAssignments = fault switch {
            "missing" => null, "duplicate" => [c.WorkflowAssignments![0], c.WorkflowAssignments[0]],
            "future" => [c.WorkflowAssignments![0] with { EffectiveFromUtc = c.StartUtc.AddHours(1) }],
            _ => throw new InvalidOperationException() } };
        var options = new IntrinsicTimeStrategyWorkflowOptions();
        Assert.Throws<InvalidDataException>(() => ReplayWorkflowProfile.ApplyAssignments(options, c, c.StartUtc));
        Assert.False(options.RequiresAssignment); Assert.Empty(options.Assignments);
    }
}
