using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayEsSessionPreparationTests
{
    static readonly DateOnly Date = new(2026, 11, 4);
    static ReplayTimeProvider Clock() => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
    // Explicit synthetic metadata: these tests qualify commit/publication ordering,
    // not the historical correctness of a provider definition.
    static FuturesContractV3ReadModel Contract() => new("ES20261218", "ES December", "ES", "ESZ6", "FUT", "USD", "CME", "50", new(2026, 12, 18), false, false)
        { SchemaVersion = 1, MultiplierValue = 50, TickSize = .25m, Dataset = "GLBX.MDP3", EvidenceId = "synthetic-source", DefinitionDigest = new('a', 64) };

    [Fact]
    public async Task AssignmentCommitsBeforeRegistryPublicationAndRestartDoesNotRewriteIt()
    {
        var clock = Clock(); var store = new InMemoryMarketDataServiceStore();
        var registry = Substitute.For<IDatabentoContractRegistrationRegistry>();
        using (var preparation = new ReplayEsSessionPreparation(clock, Date, Contract(), store, registry))
        {
            var result = await preparation.PrepareAsync(Date, default);
            Assert.Equal(Contract() with { OnTheRun = true, Rollover = true }, Assert.Single(result));
        }
        var before = Assert.Single(await store.ListAssignmentsAsync());
        Assert.Equal(1, before.RowVersion); Assert.Equal(clock.GetUtcNow().UtcDateTime, before.CreatedOnUtc);
        using var restart = new ReplayEsSessionPreparation(clock, Date, Contract(), store, registry);
        await restart.PrepareAsync(Date, default);
        Assert.Equal(before, Assert.Single(await store.ListAssignmentsAsync()));
        registry.Received(2).ReplaceFuturesRolloverSet("ES", Arg.Any<IReadOnlyCollection<FuturesContractV3ReadModel>>());
    }

    [Fact]
    public async Task UncommittedOrForeignAssignmentNeverEnablesTheRegistry()
    {
        var store = Substitute.For<IMarketDataServiceStore>();
        var registry = Substitute.For<IDatabentoContractRegistrationRegistry>();
        store.UpsertAssignmentAsync(Arg.Any<FuturesRolloverContractAssignment>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<Task<FuturesRolloverContractAssignment>>(_ => throw new IOException("Controlled commit failure"));
        using var preparation = new ReplayEsSessionPreparation(Clock(), Date, Contract(), store, registry);
        await Assert.ThrowsAsync<IOException>(() => preparation.PrepareAsync(Date, default));
        registry.DidNotReceiveWithAnyArgs().ReplaceFuturesRolloverSet(default!, default!);
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => preparation.PrepareAsync(Date.AddDays(1), default));
    }

    [Theory]
    [InlineData(1, .25)] [InlineData(50, 1)]
    public void IncorrectEconomicsCannotBePrepared(int multiplier, double tick)
    {
        Assert.Throws<ReplayNoCoverageException>(() => new ReplayEsSessionPreparation(Clock(), Date,
            Contract() with { MultiplierValue = multiplier, TickSize = (decimal)tick }, new InMemoryMarketDataServiceStore(),
            Substitute.For<IDatabentoContractRegistrationRegistry>()));
    }

    [Fact]
    public void ReplayEsScopeCannotRelaxDevelopmentRequirementsOrUseAPhysicalClock()
    {
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.EsAndVx.Require([Contract()], TimeProvider.System));
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.ReplayEsDaily.Require([Contract()], TimeProvider.System));
        RequiredFuturesContractSet.ReplayEsDaily.Require([Contract()], Clock());
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.ReplayEsDaily.Require([Contract(), Contract()], Clock()));
    }
}
