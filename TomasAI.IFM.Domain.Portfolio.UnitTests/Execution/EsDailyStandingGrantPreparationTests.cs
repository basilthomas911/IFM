using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using Xunit;
using Fixture = TomasAI.IFM.Domain.Portfolio.UnitTests.Execution.EsDailyExecutionStateTests.Fixture;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyStandingGrantPreparationTests
{
    [Fact]
    public void MissingOrForeignPreparationCannotBecomeStandingRiskAuthority()
    {
        var permit = new EsDailyExecutionHostPermit();
        var preparation = new EsDailyStandingGrantPreparation(permit, new Clock());
        var fixture = new Fixture();
        var authority = new FinancialAuthorityReference();
        var request = new IssueEsDailyStandingGrantCommand { PortfolioId = 1, Body = new() { FundId = 1, AccountAlias = "test",
            ExactContract = "ES-test", OwnerGeneration = fixture.Generation, PolicyHash = fixture.Grant.PolicyHash,
            ValidUntilUtc = Fixture.Now.AddMinutes(10), Authority = authority, InitialAccountCash = 10_000 } };
        Assert.Throws<FinancialOperationException>(() => preparation.Require(request));
        var prepared = new EsDailyPreparedGrantEnvelope(1, 1, "test", "ES-test", fixture.Grant.PolicyHash,
            fixture.Generation, authority, fixture.Requirements, 10, Fixture.Now.AddHours(1), 10_000, Fixture.Now);
        Assert.Throws<InvalidOperationException>(() => preparation.Publish(prepared, new()));
        Assert.Throws<InvalidOperationException>(() => preparation.Publish(prepared with { PublishedSourceEventId = 0 }, permit));
        Assert.Throws<InvalidOperationException>(() => preparation.Publish(prepared with { AccountObservedAtUtc = Fixture.Now.AddSeconds(-3) }, permit));
        preparation.Publish(prepared, permit);
        var first = preparation.Require(request);
        first.Exposures[0] = first.Exposures[0] with { Amount = 100 };
        Assert.Equal(1m, preparation.Require(request).Exposures[0].Amount);
        Assert.Throws<FinancialOperationException>(() => preparation.Require(request with { Body = request.Body with { PolicyHash = new('b', 64) } }));
        Assert.Throws<FinancialOperationException>(() => preparation.Require(request with { Body = request.Body with { InitialAccountCash = 1 } }));
    }

    [Fact]
    public void IssuanceWireRoundTripPreservesFinancialIdentityAndDoesNotInventACommittedReceipt()
    {
        var request = new IssueEsDailyStandingGrantCommand { CommandId = Guid.NewGuid(), OperationId = Guid.NewGuid(),
            Body = new() { GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid() } };
        var restored = MessagePackSerializer.Deserialize<IssueEsDailyStandingGrantCommand>(MessagePackSerializer.Serialize(request));
        Assert.Equal(request.CommandId, restored.CommandId);
        Assert.Equal(request.OperationId, restored.OperationId);
        Assert.Equal(request.Body, restored.Body);
        Assert.Throws<InvalidOperationException>(() => new EsDailyStandingGrantIssuedEvent().ToCommittedGrant());
    }

    sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Fixture.Now);
    }
}
