using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Plan.Model;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class IronCondorMonitoringInputReaderTests
{
    [Fact]
    public async Task Recorded_monitoring_source_suppresses_only_the_observer_while_capture_still_refreshes()
    {
        using var lifetime = new CancellationTokenSource();
        var reads = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<EstablishedTradeDefinition?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var databases = Substitute.For<IDbContextFactory>(); var trades = Substitute.For<ITradeDbContext>(); databases.TradeDb.Returns(trades);
        var tradeId = new TradeEntityId(1, 2, 3, 4);
        var count = 0;
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref count) == 2) reads.TrySetResult();
            return pending.Task;
        });
        var live = new ObserverClock(false); var replay = new ObserverClock(true);
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor) };
        var now = new DateTime(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);
        foreach (var clock in new[] { live, replay })
        {
            var reader = new IronCondorMonitoringInputReader(databases, Substitute.For<ILogger>(), stoppingToken: lifetime.Token,
                publishInputChange: (_, _, _, _) => Task.CompletedTask, timeProvider: clock);
            Assert.Null(reader.Capture(position, new(2026, 10, 7), now));
        }
        await reads.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await live.Observed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(replay.Observed.Task.IsCompleted);
        Assert.Equal(2, Volatile.Read(ref count));
        lifetime.Cancel(); pending.TrySetResult(null);
    }

    sealed class ObserverClock(bool recorded) : TimeProvider, TomasAI.IFM.Shared.Time.IRecordedRealtimeSourceReplay
    {
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool UsesRecordedSource(string actor, string verb) => recorded && actor == "IronCondorTradePositionRealtime" && verb == "IronCondorMonitoringInputsChanged";
        public override DateTimeOffset GetUtcNow() { Observed.TrySetResult(); return new(2026, 10, 7, 12, 0, 0, TimeSpan.Zero); }
    }

    [Fact]
    public async Task Hung_storage_read_does_not_block_ticks_or_create_parallel_refreshes()
    {
        var databases = Substitute.For<IDbContextFactory>();
        var trades = Substitute.For<ITradeDbContext>();
        databases.TradeDb.Returns(trades);
        var pending = new TaskCompletionSource<EstablishedTradeDefinition?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tradeId = new TradeEntityId(1, 2, 3, 4);
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            readStarted.TrySetResult();
            return pending.Task;
        });
        var reader = new IronCondorMonitoringInputReader(databases, Substitute.For<ILogger>());
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor) };
        var timer = Stopwatch.StartNew();
        for (var index = 0; index < 10; index++) reader.Capture(position, new DateOnly(2026, 10, 7), DateTime.UtcNow).Should().BeNull();
        timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        _ = trades.Received(1).GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>());
        pending.TrySetResult(null);
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(-1927.50)]
    public async Task Reference_capture_loads_persisted_currency_loss_limit_without_using_price_point_limit(double maximumLoss)
    {
        var databases = Substitute.For<IDbContextFactory>();
        var trades = Substitute.For<ITradeDbContext>();
        databases.TradeDb.Returns(trades);
        var tradeId = new TradeEntityId(101,701,1901,1501);
        var date = new DateOnly(2026,10,20);
        var now = new DateTime(2026,10,20,15,0,0,DateTimeKind.Utc);
        var legs = Legs(1).Select((leg,index) => leg with { ContractId = $"option-{index}", Expiry = date.AddMonths(1) }).ToArray();
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(new EstablishedTradeDefinition {
            Id = tradeId, StrategyKind = TradeStrategyKind.IronCondor, Legs = legs, EstablishedAtUtc = now.AddDays(-4) });
        var limits = new TomasAI.IFM.Domain.Trade.Shared.ViewModels.TradeLimitReadModel {
            TradeId = 1501, MaxLoss = (decimal)maximumLoss, MaxLossLimit = 22.90m };
        trades.GetTradeLimitAsync(1501, Arg.Any<CancellationToken>()).Returns(limits);
        using var lifetime = new CancellationTokenSource();
        var reader = new IronCondorMonitoringInputReader(databases, Substitute.For<ILogger>(), stoppingToken: lifetime.Token);
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor) };
        TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan.IronCondorTradePlanInputs? captured = null;
        var deadline = Stopwatch.StartNew();
        while ((captured = reader.Capture(position,date,now)) is null && deadline.Elapsed < TimeSpan.FromSeconds(3))
            await Task.Delay(10);
        captured.Should().NotBeNull();
        captured!.TradeLimits.Should().BeSameAs(limits);
        captured.TradeLimits!.MaxLoss.Should().Be((decimal)maximumLoss);
        _ = trades.Received(1).GetTradeLimitAsync(1501, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, TradeType.ShortIronCondor)]
    [InlineData(-1, TradeType.LongIronCondor)]
    public void Strategy_direction_comes_from_leg_strikes_and_actions(int direction, TradeType expected)
        => IronCondorMonitoringInputReader.IdentifyTradeType(Legs(direction)).Should().Be(expected);

    [Fact]
    public void Unequal_leg_quantities_are_rejected()
    {
        var legs = Legs(1);
        legs[0] = legs[0] with { SignedQuantity = -2 };
        FluentActions.Invoking(() => IronCondorMonitoringInputReader.IdentifyTradeType(legs)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Daily_risk_capture_does_not_read_retired_ema_or_plan_history()
    {
        var databases = Substitute.For<IDbContextFactory>();
        var trades = Substitute.For<ITradeDbContext>();
        var market = Substitute.For<TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbContext>();
        var securities = Substitute.For<TomasAI.IFM.Application.Storage.SecuritiesDb.ISecuritiesDbContext>();
        databases.TradeDb.Returns(trades); databases.MarketDataDb.Returns(market); databases.SecuritiesDb.Returns(securities);
        var tradeId = new TradeEntityId(1, 2, 3, 4);
        var date = new DateOnly(2026, 10, 7);
        var now = new DateTime(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);
        var legs = Legs(1).Select((leg, index) => leg with { ContractId = $"option-{index}", Expiry = date.AddDays(10) }).ToArray();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            started.TrySetResult();
            return Task.FromResult<EstablishedTradeDefinition?>(new EstablishedTradeDefinition
                { Id = tradeId, StrategyKind = TradeStrategyKind.IronCondor, Legs = legs, EstablishedAtUtc = now.AddDays(-1) });
        });
        securities.GetFuturesOptionContractAsync(legs[0].ContractId, Arg.Any<CancellationToken>()).Returns(
            new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesOptionContractReadModel { UnderlyingContractId = "ESZ6" });
        securities.GetFuturesContractAsync("ESZ6", Arg.Any<CancellationToken>()).Returns(
            new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel { ContractId = "ESZ6", Symbol = "ES" });
        trades.GetTradePlanForwardLossRatiosAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>()).Returns(
            Array.Empty<TomasAI.IFM.Domain.Trade.Shared.ViewModels.TradePlanForwardLossRatioReadModel>());
        market.GetFuturesEodClosingPricesAsync("ESZ6", "ES", date.AddDays(-120), date.AddDays(-1), 60).Returns(
            Enumerable.Range(0, 7).Select(index => new TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels.FuturesEodClosingPriceReadModel
                { Symbol = "ES", ValueDate = date.AddDays(-index), ClosingPrice = index == 0 ? 99999 : (7-index)*10m }).ToArray());
        // A legacy stop/history query can hang; the current stop comes only from the function's latest source snapshot.
        var legacyStop = new TaskCompletionSource<TomasAI.IFM.Domain.Trade.Shared.ViewModels.TradePlanStopLossLimitReadModel?>();
        trades.GetTradePlanStopLossLimitAsync(3, 4).Returns(legacyStop.Task);
        var reader = new IronCondorMonitoringInputReader(databases, Substitute.For<ILogger>());
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor) };
        TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan.IronCondorTradePlanInputs? captured = null;
        reader.Capture(position, date, now);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var deadline = Stopwatch.StartNew();
        while ((captured = reader.Capture(position, date, now)) is null && deadline.Elapsed < TimeSpan.FromSeconds(3))
            await Task.Delay(10);
        captured.Should().NotBeNull();
        captured!.FiveDayXMA.Should().BeNull();
        _ = trades.DidNotReceive().GetTradePlanStopLossLimitAsync(Arg.Any<int>(), Arg.Any<int>());
        reader.Capture(position, date, now.AddSeconds(6));
        await Task.Delay(30);
        _ = market.DidNotReceive().GetFuturesEodClosingPricesAsync("ESZ6", "ES", date.AddDays(-120), date.AddDays(-1), 60);
    }

    [Fact]
    public void Forward_delta_matches_exact_contracts_even_when_provider_scopes_arrive_in_a_different_order()
    {
        var now = DateTimeOffset.UtcNow;
        var legs = Legs(10).Select((leg, index) => leg with { ContractId = $"option-{index}" }).ToArray();
        double[] delta = [0.20, 0.09, -0.22, -0.07];
        var risk = legs.Select((leg, index) => new TomasAI.IFM.Application.MarketData.Pricing.MarketCompositionSnapshot(
            1, Guid.NewGuid(), leg.ContractId, "qualified", "Daily", Guid.NewGuid(), now, now.AddSeconds(5),
            [new(new(leg.ContractId, null, null, leg.Strike, leg.PutCall == 1, null),
                new(0.2, delta[index], 0.001, 0, 0, 0, 1, 0.1, "pricing-context"))], "digest")).Reverse().ToArray();
        IronCondorMonitoringInputReader.ForwardDelta(legs, risk).Should().BeApproximately(0.04, 1e-12);
        IronCondorMonitoringInputReader.ForwardDelta(legs, risk[..3]).Should().BeNull();
    }

    [Theory]
    [InlineData(2026, 9, 8)]
    [InlineData(2026, 12, 10)]
    public async Task Daily_risk_pricing_never_submits_legacy_distribution_history(int year, int month, int day)
    {
        var databases = Substitute.For<IDbContextFactory>();
        var trades = Substitute.For<ITradeDbContext>();
        var securities = Substitute.For<TomasAI.IFM.Application.Storage.SecuritiesDb.ISecuritiesDbContext>();
        databases.TradeDb.Returns(trades); databases.SecuritiesDb.Returns(securities);
        var clock = new PricingClock(new(year, month, day, 16, 0, 0, TimeSpan.Zero));
        var (legs, risk) = IronCondorOptionCalculatorTests.Evidence(atUtc: clock.GetUtcNow());
        var now = risk[0].EvaluatedAtUtc.UtcDateTime;
        var date = DateOnly.FromDateTime(now);
        var tradeId = new TradeEntityId(1,2,3,4);
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(new EstablishedTradeDefinition
            { Id = tradeId, StrategyKind = TradeStrategyKind.IronCondor, EstablishedAtUtc = now.AddDays(-7), Legs = legs });
        securities.GetFuturesOptionContractAsync(legs[0].ContractId, Arg.Any<CancellationToken>()).Returns(
            new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesOptionContractReadModel { UnderlyingContractId = "ES-future" });
        trades.GetTradeLimitAsync(4, Arg.Any<CancellationToken>()).Returns(new TomasAI.IFM.Domain.Trade.Shared.ViewModels.TradeLimitReadModel
            { TradeId = 4, TradeType = TradeType.ShortIronCondor, MaxLoss = -2000, MaxProfit = 1300 });
        var pricingCalls = 0;
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(LogLevel.Error).Returns(true);
        using var lifetime = new CancellationTokenSource();
        var reader = new IronCondorMonitoringInputReader(databases, logger,
            captureOptionRisk: (_, _, _) => { Interlocked.Increment(ref pricingCalls); return Task.FromResult(risk); }, stoppingToken: lifetime.Token,
            timeProvider: clock);
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor),
            Legs = legs.Select(leg => new StrategyPositionLeg { ContractId = leg.ContractId, SignedQuantity = leg.SignedQuantity, PutCall = leg.PutCall }).ToArray() };
        TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan.IronCondorTradePlanInputs? captured = null;
        var elapsed = Stopwatch.StartNew();
        while ((captured = reader.Capture(position, date, now))?.CalculatedSpreadPrices is null && elapsed.Elapsed < TimeSpan.FromSeconds(3))
            await Task.Delay(10);
        captured!.CalculatedSpreadPrices.Should().NotBeNull(string.Join("; ", logger.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<Exception>().Select(error => error.ToString())));
        var first = captured.CalculatedSpreadPrices!.CalculatedAtUtc;
        clock.Advance(TimeSpan.FromSeconds(1.1));
        elapsed.Restart();
        while ((captured = reader.Capture(position, date, now.AddSeconds(1.1)))?.CalculatedSpreadPrices?.CalculatedAtUtc <= first
            && elapsed.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(10);
        captured!.CalculatedSpreadPrices!.CalculatedAtUtc.Should().BeAfter(first);
        pricingCalls.Should().Be(2);
        _ = trades.Received(1).GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>());
        lifetime.Cancel();
        FluentActions.Invoking(() => reader.Capture(position, date, now)).Should().Throw<OperationCanceledException>();
    }

    sealed class PricingClock(DateTimeOffset at) : TimeProvider
    {
        long ticks = at.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);
        public void Advance(TimeSpan elapsed) => Interlocked.Add(ref ticks, elapsed.Ticks);
    }

    [Fact]
    public async Task Daily_risk_capture_does_not_initialize_legacy_cash_based_limits()
    {
        var databases = Substitute.For<IDbContextFactory>();
        var trades = Substitute.For<ITradeDbContext>();
        var market = Substitute.For<TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbContext>();
        var securities = Substitute.For<TomasAI.IFM.Application.Storage.SecuritiesDb.ISecuritiesDbContext>();
        var financial = Substitute.For<TomasAI.IFM.Domain.Portfolio.Financial.Repository.IFinancialQueryStore>();
        databases.TradeDb.Returns(trades); databases.MarketDataDb.Returns(market);
        databases.SecuritiesDb.Returns(securities);
        var (legs, _) = IronCondorOptionCalculatorTests.Evidence(atUtc: DateTimeOffset.UtcNow);
        var tradeId = new TradeEntityId(1, 2, 3, 4);
        var component = Guid.NewGuid();
        var now = DateTime.UtcNow.AddSeconds(-1);
        var date = DateOnly.FromDateTime(now);
        var trade = new EstablishedTradeDefinition { Id = tradeId, SourceComponentId = component,
            StrategyKind = TradeStrategyKind.IronCondor, Legs = legs, EstablishedAtUtc = now.AddDays(-1) };
        trades.GetEstablishedTradeAsync(tradeId, Arg.Any<CancellationToken>()).Returns(trade);
        trades.GetTradeOrderAsync(new(1, 2, 3), Arg.Any<CancellationToken>()).Returns(new TradeOrderDefinition
            { Revision = 1, RequiredCapital = 5000, Components = [new() { ComponentId = component }] });
        securities.GetFuturesOptionContractAsync(legs[0].ContractId, Arg.Any<CancellationToken>()).Returns(
            new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesOptionContractReadModel { UnderlyingContractId = "ES-future" });
        trades.GetTradePlanForwardLossRatiosAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>()).Returns(
            Array.Empty<TomasAI.IFM.Domain.Trade.Shared.ViewModels.TradePlanForwardLossRatioReadModel>());
        financial.ReadAsync(Arg.Any<TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialReadScope>(),
            Arg.Any<TomasAI.IFM.Domain.Portfolio.Shared.Financial.GetAccountBalancesRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialRead<TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialBalanceSnapshot>(
                TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialReadStatus.Found,
                new(1, "Active", [], 0, 100000, true), 7, DateTime.UtcNow)));
        var captured = new System.Collections.Concurrent.ConcurrentQueue<TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position.InitializeIronCondorMonitoringCommand>();
        using var lifetime = new CancellationTokenSource();
        var reader = new IronCondorMonitoringInputReader(databases, Substitute.For<ILogger>(), financial,
            initializeMonitoring: (command, _) => { captured.Enqueue(command); return Task.CompletedTask; }, stoppingToken: lifetime.Token);
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(tradeId, TradeStrategyKind.IronCondor),
            Legs = legs.Select(leg => new StrategyPositionLeg { TradeLegId = leg.TradeLegId, ContractId = leg.ContractId,
                PutCall = leg.PutCall, Strike = leg.Strike, SignedQuantity = leg.SignedQuantity,
                OpeningPrice = leg.SignedQuantity > 0 ? 2 : 8 }).ToArray() };
        reader.Capture(position, date, now);
        await Task.Delay(50);
        captured.Should().BeEmpty();
        lifetime.Cancel();
    }

    static TradeLegDefinition[] Legs(int direction) =>
    [
        new() { PutCall = 1, Strike = 6000, SignedQuantity = -direction },
        new() { PutCall = 1, Strike = 6100, SignedQuantity = direction },
        new() { PutCall = 2, Strike = 5600, SignedQuantity = -direction },
        new() { PutCall = 2, Strike = 5500, SignedQuantity = direction }
    ];
}
