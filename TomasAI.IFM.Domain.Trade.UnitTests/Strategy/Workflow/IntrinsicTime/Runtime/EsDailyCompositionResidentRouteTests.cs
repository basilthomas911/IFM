using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;
using TomasAI.IFM.Framework.Serialization;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class EsDailyCompositionResidentRouteTests
{
    [Theory]
    [InlineData("ready", null)]
    [InlineData("stale", "StaleData")]
    [InlineData("missing", "QuoteUnavailable")]
    [InlineData("foreign-generation", "Recovering")]
    public async Task Native_ES_Daily_zero_runtime_version_uses_existing_resident_capture_and_full_acceptance_wire(string scenario, string? failure)
    {
        // Controlled routing fixture with a normal validated selector result;
        // this does not manufacture historical strategy/financial evidence.
        var at = new DateTime(2026, 11, 4, 14, 33, 0, DateTimeKind.Utc);
        var baseline = await CompositionFixture.Command(atUtc: at, contractId: "ES20261218");
        var view = baseline.WorkflowView with
        {
            DecisionRuntimeVersion = 0, CompositionDispatch = null, CompositionExecution = null,
            DailyFuturesEntry = new() { EsDaily = new() }
        };
        var clock = new Clock(at);
        var market = Substitute.For<IMarketDataApi>();
        var routes = Substitute.For<ICompositionRoutePlanStore>();
        var admission = new DatasetWorkerAdmission("GLBX.MDP3", DateOnly.FromDateTime(at), Guid.NewGuid(), Guid.NewGuid(), 1);
        var admissions = new DatasetWorkerAdmissionRegistry(); admissions.Admit(admission);
        var definition = new FuturesContractV3ReadModel
        {
            SchemaVersion = 1, ContractId = "ES20261218", Symbol = "ES", LocalSymbol = "ESZ6", Dataset = "GLBX.MDP3", Exchange = "CME", Currency = "USD",
            LastTradeDate = new(2026, 12, 18), LastTradingUtc = new DateTimeOffset(2026, 12, 18, 14, 30, 0, TimeSpan.Zero),
            MultiplierValue = 50, TickSize = .25m, DefinitionDigest = new string('a', 64)
        };
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => { call[1] = definition; return true; });
        var quotedAt = new DateTimeOffset(scenario == "stale" ? at.AddSeconds(-2) : at);
        var quote = new FuturesMarketQuoteSnapshot(6002.25m, 10, 6002.5m, 10, 1, 1, 501, quotedAt, quotedAt)
        { LocalReceivedAtUtc = quotedAt };
        market.TryGetLastTickPrice("ES20261218", out Arg.Any<FuturesMarketPriceSnapshot>()).Returns(call =>
        { call[1] = new FuturesMarketPriceSnapshot("ES20261218", 10252, 1, AssetTypeId.Futures, admission.ValueDate, quote, null); return scenario != "missing"; });
        var sourceGeneration = scenario == "foreign-generation" ? Guid.NewGuid() : admission.GenerationId;
        market.GetFuturesMarketHealth("ES20261218").Returns(new FuturesMarketHealthSnapshot(true, true,
            $"{admission.Dataset}|{admission.WorkerInstanceId:N}|{sourceGeneration:N}|1", admission.ValueDate, new(at), 501));
        var inputs = new WorkflowCompositionInputCache(market, routes, admissions, clock);
        await inputs.PrepareAsync(view.SelectionBinding!, default);
        market.ClearReceivedCalls(); routes.ClearReceivedCalls();
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.TimeProvider.Returns(clock); context.CompositionInputs.Returns(inputs);
        var dates = Substitute.For<IValueDateProvider>(); dates.ValueDate.Returns(admission.ValueDate); context.ValueDateProvider.Returns(dates);
        var source = new WorkflowStrategyStateUpdatedEvent { Id = Guid.NewGuid(), State = view, EntityId = view.EntityId,
            WorkflowId = view.WorkflowId, WorkflowRevision = view.WorkflowRevision };
        await ExecuteOrderComposition.ExecuteAsync(source, context);
        var commands = context.ReceivedCalls().SelectMany(call => call.GetArguments()).ToArray();
        if (failure is not null)
        {
            var rejected = Assert.Single(commands.OfType<FailOrderCompositionCommand>());
            Assert.Equal(failure, rejected.Failure.ErrorMessage);
            Assert.Empty(commands.OfType<AcceptOrderCompositionPreparationCommand>());
        }
        else
        {
            var acceptance = Assert.Single(commands.OfType<AcceptOrderCompositionPreparationCommand>());
            var wire = MessagePackBinarySerializer.Shared.Deserialize<AcceptOrderCompositionPreparationCommand>(MessagePackBinarySerializer.Shared.Serialize(acceptance))!;
            var preparation = MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(wire.PreparedMarketPayload!.Value)!;
            CompositionPreparationService.Validate(preparation);
            Assert.Equal(CompositionPreparationAcceptance.Key(view), preparation.Key);
            var captured = Assert.Single(preparation.Snapshot.Instruments).Instrument;
            Assert.Equal("ES20261218", captured.FutureDefinition!.ContractId);
            Assert.Equal(50m, captured.FutureDefinition.Multiplier); Assert.Equal(.25m, captured.FutureDefinition.TickSize);
            Assert.Equal(quotedAt, captured.Quote.EventAtUtc); Assert.Equal(admission.GenerationId, captured.Quote.GenerationId);
            Assert.Empty(commands.OfType<FailOrderCompositionCommand>());
        }
        Assert.Empty(routes.ReceivedCalls());
        Assert.DoesNotContain(market.ReceivedCalls(), call => call.GetMethodInfo().Name is "PrepareSessionAsync" or "PrepareCompositionAsync"
            || call.GetMethodInfo().Name.StartsWith("Start", StringComparison.Ordinal));
        Assert.Equal(0, view.DecisionRuntimeVersion);
    }
    sealed class Clock(DateTime at) : TimeProvider { public override DateTimeOffset GetUtcNow() => new(at); }
}
