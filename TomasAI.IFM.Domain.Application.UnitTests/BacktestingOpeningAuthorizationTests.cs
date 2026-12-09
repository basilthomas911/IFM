using Microsoft.Extensions.Configuration;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingOpeningAuthorizationTests
{
    [Fact]
    public void OnlyTheTrustedRunHostCanAuthorizeEmulatorOpeningsWithoutMasqueradingAsDevelopment()
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [nameof(options.ExecuteBacktestingOpenings)] = "true" }).Build();
        configuration.Bind(options);
        Assert.False(options.ExecuteBacktestingOpenings); Assert.False(options.OpeningExecutionsEnabled);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var broker = Substitute.For<ITradeBroker>(); broker.AccountAlias.Returns("Synthetic isolated Backtesting account");
        broker.Environment.Returns(BrokerEnvironment.Emulator);
        Assert.Throws<InvalidOperationException>(() => options.AuthorizeBacktestingOpenings(TimeProvider.System, broker));
        Assert.False(options.OpeningExecutionsEnabled);
        options.AuthorizeBacktestingOpenings(clock, broker);
        Assert.True(options.ExecuteBacktestingOpenings); Assert.True(options.OpeningExecutionsEnabled);
        Assert.False(options.ExecuteDevelopmentOpenings);
    }

    [Theory]
    [InlineData(BrokerEnvironment.Unknown)]
    [InlineData(BrokerEnvironment.Paper)]
    [InlineData(BrokerEnvironment.Live)]
    public void AReplayClockCannotAuthorizeANonEmulatorBroker(BrokerEnvironment environment)
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var broker = Substitute.For<ITradeBroker>(); broker.Environment.Returns(environment); broker.AccountAlias.Returns("Synthetic rejected account");
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true };
        Assert.Throws<InvalidOperationException>(() => options.AuthorizeBacktestingOpenings(clock, broker));
        Assert.False(options.ExecuteBacktestingOpenings); Assert.False(options.OpeningExecutionsEnabled);
    }
}
