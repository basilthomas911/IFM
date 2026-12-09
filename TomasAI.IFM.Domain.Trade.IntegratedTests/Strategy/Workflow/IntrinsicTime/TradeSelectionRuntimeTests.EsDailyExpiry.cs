using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    static void ConfigureSyntheticEsDailyCompositionMarket(IServiceCollection services, SimpleInjector.Container container,
        IMarketDataApi market, EsDailyExecutionClock clock, string contract, string rawSymbol, DateOnly expiry, Func<decimal> price)
    {
        // The existing host fixture already substitutes only the external market
        // worker. Supply that same labelled synthetic boundary to the normal
        // resident composition cache added by the production ES/Daily path.
        var admission = new DatasetWorkerAdmission("GLBX.MDP3", clock.SessionDate, Guid.NewGuid(), Guid.NewGuid(), 1);
        var admissions = new DatasetWorkerAdmissionRegistry(); admissions.Admit(admission);
        var definition = new FuturesContractV3ReadModel { SchemaVersion = 1, ContractId = contract, Symbol = "ES",
            LocalSymbol = rawSymbol, Dataset = "GLBX.MDP3", Exchange = "CME", Currency = "USD", LastTradeDate = expiry,
            LastTradingUtc = new DateTimeOffset(expiry.ToDateTime(new TimeOnly(14, 30), DateTimeKind.Utc)),
            MultiplierValue = 50, TickSize = .25m, DefinitionDigest = new string('a', 64) };
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call =>
        { call[1] = definition; return true; });
        market.TryGetLastTickPrice(contract, out Arg.Any<FuturesMarketPriceSnapshot>()).Returns(call =>
        {
            var quote = new FuturesMarketQuoteSnapshot(price(), 10, price(), 10, 1, 1, clock.Now.UtcTicks, clock.Now, clock.Now)
                { LocalReceivedAtUtc = clock.Now };
            call[1] = new FuturesMarketPriceSnapshot(contract, 123456, 1, AssetTypeId.Futures, clock.SessionDate, quote, null);
            return true;
        });
        market.GetFuturesMarketHealth(contract).Returns(_ => new FuturesMarketHealthSnapshot(true, true,
            $"{admission.Dataset}|{admission.WorkerInstanceId:N}|{admission.GenerationId:N}|1",
            admission.ValueDate, clock.Now, clock.Now.UtcTicks));
        container.RegisterInstance<IMarketDataApi>(market);
        container.RegisterInstance(admissions);
        container.RegisterSingleton(() => new WorkflowCompositionInputCache(market,
            container.GetInstance<ICompositionRoutePlanStore>(), admissions, clock));
        services.RemoveAll<IMarketDataApi>(); services.AddSingleton(market);
        services.RemoveAll<DatasetWorkerAdmissionRegistry>(); services.AddSingleton(admissions);
        services.RemoveAll<WorkflowCompositionInputCache>();
        services.AddSingleton(_ => container.GetInstance<WorkflowCompositionInputCache>());
    }

    [Fact, Trait("Category", "EsDailyUnfilledExpiry")]
    public Task EsDaily_unfilled_deadline_cancels_through_actual_broker_actors_and_releases_financial_capacity() =>
        EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract(
            TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.MorningBull,
            "UnfilledExpiry", false);

    async Task AssertUnfilledEsDailyExpiryAsync(IServiceProvider services, IntrinsicTimeStrategyWorkflowView view,
        EsDailyExecutionClock clock, FileEmulatorLedgerStore ledger, int owner, CancellationToken token)
    {
        var store = new StrategyExecutionHandoffReadStore(FinancialBoundaryTransactions());
        StrategyExecutionHandoffDefinition opening;
        while (true)
        {
            opening = (await store.ReadWorkflowAsync(view.WorkflowId.Value, token)).SingleOrDefault()!;
            if (opening?.Execution?.Status == OrderExecutionStatus.Submitted) break;
            await Task.Delay(50, token);
        }
        var broker = services.GetRequiredService<IContainerInstance>()
            .Resolve<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
        var working = Assert.Single(ledger.Load()!.Orders);
        Assert.False(working.Cancelled); Assert.False(working.Filled);
        Assert.DoesNotContain(ledger.Load()!.Observations, fact => fact.Kind == FrameworkObservationKind.Execution);
        var financial = services.GetRequiredService<IPortfolioFinancialApi>();
        var scope = new FinancialReadScope { PortfolioId = owner, FundId = owner,
            Access = new("UnfilledExpiryQualification", ["LedgerRead"], [owner]) };
        var before = await financial.GetCapacityUsageAsync(scope, new(), token);
        Assert.True(before.Success, before.ErrorMessage);
        Assert.Contains(before.Value!.Value!.Scopes, row => row.Working > 0);
        // An executable quote at the exact approved deadline must cancel, never
        // manufacture a fill. Normal broker/API actors settle the terminal fact.
        clock.Now = new DateTimeOffset(working.Request.ValidUntilUtc);
        var matched = await broker.PublishMarketQuoteAsync(new(working.Request.Legs.Single().ContractId,
            working.Limit, working.Limit, 10, 10, clock.Now.UtcDateTime, broker.Generation, clock.Now.UtcTicks), token);
        Assert.Equal(0, matched);
        while (true)
        {
            opening = (await store.ReadWorkflowAsync(view.WorkflowId.Value, token)).Single();
            var capacity = await financial.GetCapacityUsageAsync(scope, new(), token);
            Assert.True(capacity.Success, capacity.ErrorMessage);
            if (opening.Execution?.Status == OrderExecutionStatus.Cancelled
                && capacity.Value!.Value!.Scopes.All(row => row.Held == 0 && row.Working == 0 && row.Position == 0)) break;
            await Task.Delay(50, token);
        }
        var checkpoint = ledger.Load()!;
        Assert.True(Assert.Single(checkpoint.Orders).Cancelled);
        Assert.Single(checkpoint.Observations, fact => fact.Kind == FrameworkObservationKind.Cancelled
            && fact.ExecutionFinal && fact.Category == "EM.ORDER.EXPIRED");
        Assert.DoesNotContain(checkpoint.Observations, fact => fact.Kind == FrameworkObservationKind.Execution);
        Assert.Empty(checkpoint.Positions);
        Assert.Equal(EmulatorScenario.Development(broker.AccountAlias).StartingCash, checkpoint.Cash);
        Assert.Empty(opening.Execution!.Fills);
        var database = services.GetRequiredService<IDbContextFactory>().TradeDb;
        Assert.Null(await database.GetEstablishedTradeAsync(new(owner, owner, opening.Order.Id.OrderId,
            opening.Order.Components.Single().ReservedTradeId), token));
        await VerifyOpeningReplayAsync(services, view, opening, token);
    }
}
