using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingRunTargetsTests
{
    static readonly string StateRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "IFM-BacktestingTargets"));
    static BacktestingRunTargets Targets(Guid id, long generation = 1, string? instance = null) =>
        new(new(id, generation), instance ?? new string('a', 32), StateRoot);

    [Fact]
    public void SameIdentityProducesSameBoundedSafeTargets()
    {
        var id = Guid.NewGuid();
        var first = Targets(id, long.MaxValue);
        var second = Targets(id, long.MaxValue);
        Assert.Equal(first.PostgresDatabase, second.PostgresDatabase);
        Assert.Equal(first.ScyllaKeyspace, second.ScyllaKeyspace);
        Assert.Equal(first.MutableDirectory, second.MutableDirectory);
        Assert.Matches("^[a-z][a-z0-9_]{0,47}$", first.ScyllaKeyspace);
        Assert.Matches("^[a-z][a-z0-9_]{0,62}$", first.PostgresDatabase);
        first.RequirePostgresTarget(first.PostgresDatabase);
        first.RequireScyllaTarget(first.ScyllaKeyspace);
        first.RequireNatsTarget(first.NatsAccount);
    }

    [Fact]
    public void DifferentGenerationRunAndInfrastructureNeverReuseNames()
    {
        var id = Guid.NewGuid();
        var targets = new[] { Targets(id), Targets(id, 2), Targets(Guid.NewGuid()), Targets(id, instance: new string('b', 32)) };
        Assert.Equal(4, targets.Select(value => value.PostgresDatabase).Distinct().Count());
        Assert.Equal(4, targets.Select(value => value.ScyllaKeyspace).Distinct().Count());
        Assert.Equal(4, targets.Select(value => value.NatsAccount).Distinct().Count());
        Assert.Equal(4, targets.Select(value => value.MutableDirectory).Distinct().Count());
    }

    [Theory]
    [InlineData("ifm_application_development")]
    [InlineData("ifm_backtest_control")]
    [InlineData("ifm_backtest_permission_probe")]
    [InlineData("ifm_backtest_arbitrary")]
    [InlineData("postgres")]
    public void DatabasePrefixAloneNeverAuthorizesReset(string target) =>
        Assert.Throws<InvalidOperationException>(() => Targets(Guid.NewGuid()).RequirePostgresTarget(target));

    [Theory]
    [InlineData("ifm_ticks_development")]
    [InlineData("ifm_ticks_bt_arbitrary")]
    [InlineData("system_auth")]
    public void OtherKeyspacesCannotEnterReset(string target) =>
        Assert.Throws<InvalidOperationException>(() => Targets(Guid.NewGuid()).RequireScyllaTarget(target));

    [Fact]
    public void ControlNatsAccountAndAnotherRunAreExcluded()
    {
        var first = Targets(Guid.NewGuid());
        var second = Targets(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => first.RequireNatsTarget("BACKTEST_CONTROL"));
        Assert.Throws<InvalidOperationException>(() => first.RequireNatsTarget(second.NatsAccount));
        Assert.Throws<InvalidOperationException>(() => first.RequireScyllaTarget(second.ScyllaKeyspace));
        Assert.Throws<InvalidOperationException>(() => first.RequirePostgresTarget(second.PostgresDatabase));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa;")]
    public void InvalidInfrastructureIdentityRejected(string instance) =>
        Assert.Throws<ArgumentException>(() => Targets(Guid.NewGuid(), instance: instance));

    [Fact]
    public void RelativeStateRootRejected() => Assert.Throws<ArgumentException>(() =>
        new BacktestingRunTargets(new(Guid.NewGuid(), 1), new string('a', 32), "relative-state"));
}
