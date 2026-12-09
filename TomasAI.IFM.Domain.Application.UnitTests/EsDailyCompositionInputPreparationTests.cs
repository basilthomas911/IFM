using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyCompositionInputPreparationTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 33, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public async Task Published_schema1_future_binding_prepares_existing_exact_contract_route_without_reauthoring_policy(EsDailyStrategyKind kind)
    {
        var binding = await EsDailySelectionPublishedSchemaTests.ResolveAsync(kind);
        binding = MessagePackSerializer.Deserialize<TradeSelectionBinding>(MessagePackSerializer.Serialize(binding));
        TradeSelectionContracts.ValidateBinding(binding);
        var construction = SelectionConstructionPolicy.Read(binding.PipelinePolicies.Single(value =>
            value.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.OrderComposition).PayloadJson);
        Assert.Equal(1, construction.SchemaVersion); Assert.Null(construction.MarketData); Assert.Null(construction.OptionChainCache);
        var market = Substitute.For<IMarketDataApi>();
        var definition = Definition();
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => { call[1] = definition; return true; });
        var routes = Substitute.For<ICompositionRoutePlanStore>();
        var saved = new List<CompositionRoutePlan>();
        routes.SaveAsync(Arg.Any<CompositionRoutePlan>(), Arg.Any<CancellationToken>()).Returns(call => { saved.Add(call.Arg<CompositionRoutePlan>()); return Task.CompletedTask; });
        var inputs = new WorkflowCompositionInputCache(market, routes, new DatasetWorkerAdmissionRegistry(), new Clock());
        await inputs.PrepareAsync(binding, default);
        var route = Assert.Single(saved); route.Validate();
        var future = Assert.Single(route.Futures);
        Assert.Equal("ES20261218", future.ContractId); Assert.Equal(50m, future.Multiplier); Assert.Equal(.25m, future.TickSize);
        Assert.Equal(definition.DefinitionDigest, future.DefinitionDigest);
        Assert.DoesNotContain(market.ReceivedCalls(), call => call.GetMethodInfo().Name is "PrepareSessionAsync" or "TryGetLastTickPrice"
            || call.GetMethodInfo().Name.StartsWith("Start", StringComparison.Ordinal));
        Assert.Equal(binding.PayloadSha256, TradeSelectionContracts.BindingHash(binding));
        Assert.Null(SelectionConstructionPolicy.Read(binding.PipelinePolicies.Single(value =>
            value.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.OrderComposition).PayloadJson).MarketData);
    }

    internal static FuturesContractV3ReadModel Definition() => new()
    {
        SchemaVersion = 1, ContractId = "ES20261218", Symbol = "ES", LocalSymbol = "ESZ6", Dataset = "GLBX.MDP3", Exchange = "CME", Currency = "USD",
        LastTradeDate = new(2026, 12, 18), LastTradingUtc = new DateTimeOffset(2026, 12, 18, 14, 30, 0, TimeSpan.Zero),
        MultiplierValue = 50, TickSize = .25m, DefinitionDigest = new string('a', 64)
    };
    sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(At); }
}
