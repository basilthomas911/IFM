using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayPortfolioFinancialBaselineTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
    internal static ReplayPortfolioFinancialInput Input(bool four = false)
    {
        var deployments = (four ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds.ToArray())
            .Select(kind => EsDailyExecutionCatalog.Create(kind, 42).Definitions.Single(value => value.Key.Kind == StrategyCatalogKind.Deployment))
            .Select(definition => new StoredStrategyCatalogDefinition(definition, new('b', 64), CatalogLifecycleStatus.Published,
                At, "synthetic test", At, "synthetic test", null, null)).ToArray();
        var baseline = ReplayPortfolioFinancialBaselineBuilder.Create(new("8adcbb72-ec4b-4788-a111-9920455e2cd6"),
            101, 701, 102, 201, "synthetic-run-account", 50_000, new(0, 1_000, 5_000, 24_000, 500_000, 10_000, 1, 1),
            new(301, 302, 303, 304, 305, 306), new(2026, 11, 4), new(2026, 11, 4), At, At.AddDays(1), deployments,includeMorningBear:four);
        return new(1, new('a', 64), FinancialCanonicalHash.Compute(baseline), baseline, new(2026, 11, 4), 50_000,
            new("6cb75a21-59b1-4089-a38b-18c3d8ef7445"), new("b74edce7-eacf-4a4f-9381-abef215ae31e"), new("35a6ffcd-297c-4663-91ca-dc803161b9c4"));
    }

    [Fact]
    public void FrozenBaselineContainsOnlyTheThreeExactEsDailyDeploymentsAndNoSpendingExemption()
    {
        var input = Input(); ReplayPortfolioFinancialPreparation.Validate(input);
        Assert.Equal(input.BaselineSha256, Input().BaselineSha256);
        Assert.Equal(3, input.Baseline.Assignments.Length);
        Assert.False(input.Baseline.Ledger.Book!.MigrationQualified);
        Assert.All(input.Baseline.Ledger.Book.Funds, fund => Assert.False(fund.CanSpend));
        Assert.False(input.Baseline.Ledger.Book.DevelopmentQualificationsExempt);
        Assert.Equal(50_000, ReplayPortfolioFinancialPreparation.CreateGrant(input).Amount);
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(input with { InitialCapitalUsd = 0 }));
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(input with { InitialCapitalUsd = 40_000 }));
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(input with
            { Baseline = input.Baseline with { Fund = input.Baseline.Fund with { DecisionHorizon = "Weekly" } } }));
    }

    [Fact]
    public async Task PreparationDoesNoBusinessWorkBeforeTheBootstrapAndBusinessFrameAreReady()
    {
        var input = Input(); var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var portfolios = Substitute.For<IPortfolioCommandApi>(); var funds = Substitute.For<IPortfolioFundCommandApi>();
        var service = new ReplayPortfolioFinancialPreparation(clock, barrier, () => false, portfolios, funds,
            Substitute.For<IPortfolioFinancialPolicyCommandApi>(), Substitute.For<IPortfolioFinancialApi>(),
            Substitute.For<IPortfolioEventStore>(), Substitute.For<IPortfolioDbReadContext>(),
            new(clock, barrier, ReplayPortfolioFinancialPreparation.CreateGrant(input)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PrepareAsync(input, default));
        Assert.Empty(portfolios.ReceivedCalls()); Assert.Empty(funds.ReceivedCalls());
    }

    [Fact]
    public void RunQualificationRequiresExactCommittedOpeningFactsAndCurrentOrigin()
    {
        var input = Input(); var grant = ReplayPortfolioFinancialPreparation.CreateGrant(input);
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); var policy = new ReplayOpeningCapitalAuthority(clock, barrier, grant);
        var request = new ConfigureLedgerCommand { PortfolioId = grant.PortfolioId, OperationId = grant.QualificationOperationId,
            Body = new() { Action = LedgerConfigurationAction.QualifyBacktestingBook, SourceCut = policy.SourceCut } };
        var posting = new LedgerPostingRequest { BookId = grant.BookId, FundId = grant.FundId, TransactionKind = LedgerTransactionKind.OpeningBalance,
            Currency = "USD", Amount = grant.Amount, AccountingDate = grant.ValueDate, ValueDate = grant.ValueDate,
            Source = new() { System = ReplayOpeningCapitalAuthority.SourceSystem, SourceEventId = grant.SourceEventId,
                SourceContentHash = grant.FrozenInputSha256, SourceEntityId = $"{clock.Identity.RunId:N}/{clock.Identity.Generation}" } };
        var opening = new LedgerPostingCompletedEvent { OperationId = grant.OperationId, PortfolioId = grant.PortfolioId,
            Receipt = new() { JournalId = 1, FundId = grant.FundId, BookId = grant.BookId, Source = posting.Source },
            ProjectionFacts = new() { Items = [new() { Request = posting }] } };
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root))
        {
            Assert.False(policy.AllowsQualification(request, input.Baseline.Ledger.Book!, opening));
            MessageOrigins.ForPublication(request, clock);
            Assert.True(policy.AllowsQualification(request, input.Baseline.Ledger.Book!, opening));
            Assert.False(policy.AllowsQualification(request, input.Baseline.Ledger.Book!, opening with { ProjectionFacts = null }));
            Assert.False(policy.AllowsQualification(request, input.Baseline.Ledger.Book!, opening with
                { ProjectionFacts = new() { Items = [new() { Request = posting with { Amount = 1 } }] } }));
            Assert.False(policy.AllowsQualification(request with { Body = request.Body with { SourceCut = "foreign source" } }, input.Baseline.Ledger.Book!, opening));
        }
        root.CompleteAfterDurableEffectsRegistered();
    }
}
