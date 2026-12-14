using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyExecutionStageTests
{
    [Fact]
    public void AutomaticActivationRequiresCurrentUnpinnedSessionAndExactContract()
    {
        var (plan,_,_) = Fixture();
        var id = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionEntityId(
            plan.SetId,plan.FirstSession,plan.Contract,"source");
        var open = plan.FirstSession.ToDateTime(new(14,30),DateTimeKind.Utc);
        var end = open.AddHours(6);
        Assert.False(plan.CanActivate(id,open,open,end,true,false));
        plan = plan with { Automatic = true, ExpectedAssignmentRevision = 2 };
        Assert.True(plan.CanActivate(id,open,open,end,true,false));
        Assert.False(plan.CanActivate(id,open,open,end,false,false));
        Assert.False(plan.CanActivate(id,open,open,end,true,true));
        Assert.False(plan.CanActivate(id,open.AddDays(-1),open,end,true,false));
        Assert.False(plan.CanActivate(id,end,open,end,true,false));
        Assert.False(plan.CanActivate(id with { Contract = "ES20270319" },open,open,end,true,false));
        Assert.False(plan.CanActivate(id with { Date = id.Date.AddDays(-1) },open.AddDays(-1),open.AddDays(-1),end.AddDays(-1),true,false));
        Assert.False(plan.CanActivate(id with { Date = id.Date.AddDays(4) },open.AddDays(4),open.AddDays(4),end.AddDays(4),true,false));
    }

    [Fact]
    public void DraftIsDetachedAndCannotChangeThePinnedPublicationOrRollToAnExpiredContract()
    {
        var (plan, root, reference) = Fixture();
        var draft = plan.Draft(root, reference);
        Assert.Null(root.SingleActorExecution);
        Assert.True(draft.Enabled);
        Assert.Equal(plan.PublishedEventId, draft.PublishedPolicySourceEventId);
        Assert.Equal(plan.Contract, draft.ExactContract);
        Assert.Equal(250, draft.GateToBrokerOptimizationTargetMicroseconds);
        foreach (var changed in new[] { plan with { GrantId = Guid.Empty }, plan with { Portfolio = 7 },
            plan with { Hash = new('d', 64) }, plan with { FirstSession = new(2026, 12, 19) },
            plan with { Contract = "ES" }, plan with { Policies = plan.Policies[..3] },
            plan with { Policies = [.. plan.Policies[..3], plan.Policies[0]] } })
            Assert.Throws<InvalidOperationException>(() => changed.Draft(root, reference));
        Assert.Throws<InvalidOperationException>(() => plan.Draft(root with { SingleActorExecution = draft }, reference));
    }

    [Fact]
    public void FinancialBookAndBrokerMustMatchIndependentTrustedDevelopmentSettings()
    {
        var (plan, root, reference) = Fixture();
        var draft = plan.Draft(root, reference);
        var options = new DevelopmentTradingPortfolioOptions { Enabled = true, ExecutionAccountReference = plan.FinancialReference };
        var book = new FinancialBookConfiguration { Environment = "Emulator", PortfolioId = plan.Portfolio,
            BookId = plan.Book, ExecutionAccountReference = plan.FinancialReference };
        var broker = Substitute.For<ITradeBroker>();
        broker.AccountAlias.Returns(plan.Account);
        broker.Environment.Returns(BrokerEnvironment.Emulator);
        Assert.Equal(plan.Account, plan.BindAccount(options, book, broker, draft).BrokerAlias);
        Assert.Throws<InvalidOperationException>(() => plan.BindAccount(options, book with { BookId = 3 }, broker, draft));
        options.ExecutionAccountReference = "wrong";
        Assert.Throws<InvalidOperationException>(() => plan.BindAccount(options, book, broker, draft));
        options.ExecutionAccountReference = plan.FinancialReference;
        broker.Environment.Returns(BrokerEnvironment.Live);
        Assert.Throws<InvalidOperationException>(() => plan.BindAccount(options, book, broker, draft));
        Assert.All(broker.ReceivedCalls(), call => Assert.True(call.GetMethodInfo().IsSpecialName));
    }

    static (EsDailyExecutionPlan, EsDailyPortfolioParameterSet, ParameterVersionRef) Fixture()
    {
        var pins = Enum.GetValues<EsDailyStrategyKind>().Select(kind =>
            new EsDailyRiskPin(kind, Guid.NewGuid(), 2, Guid.NewGuid(), 2, new('b', 64))).ToArray();
        var root = new EsDailyPortfolioParameterSet { ParameterSetId = Guid.NewGuid(), Version = 2, Enabled = true,
            PortfolioId = 101, FundId = 701, AccountAlias = "paper",
            Strategies = pins.Select(_ => new ParameterVersionRef(Guid.NewGuid(), 2, "strategy", new('a', 64))).ToArray() };
        var value = ParameterSetValue.From(root);
        var reference = new ParameterVersionRef(root.ParameterSetId, root.Version, value.ComponentCode, ParameterValueCodec.Hash(value));
        return (new(root.AccountAlias, 101, 701, reference.SetId, 2, reference.PayloadSha256, 321,
            new(2026, 12, 15), "ES20261218", pins, Guid.NewGuid(), Guid.NewGuid(), 1, "paper-financial"), root, reference);
    }
}
