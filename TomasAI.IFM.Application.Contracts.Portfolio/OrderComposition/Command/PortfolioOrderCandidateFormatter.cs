using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.OptionVolatility;

using MessagePack.Formatters;

namespace TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;


/// <summary>Retains the exact 36-field historical representation when versioned stop risk is absent.</summary>
public sealed class PortfolioOrderCandidateFormatter : IMessagePackFormatter<PortfolioOrderCandidate?>
{
    public void Serialize(ref MessagePackWriter writer, PortfolioOrderCandidate? value, MessagePackSerializerOptions options)
    {
        if (value is null) { writer.WriteNil(); return; }
        writer.WriteArrayHeader(value.FuturesFunding is not null ? 38 : value.FuturesStopRisk is null ? 36 : 37);
        options.Resolver.GetFormatterWithVerify<Guid>().Serialize(ref writer, value.CompositionId, options);
        options.Resolver.GetFormatterWithVerify<Guid>().Serialize(ref writer, value.WorkflowId, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.DecisionHorizon, options);
        options.Resolver.GetFormatterWithVerify<PortfolioExecutionStrategyKind>().Serialize(ref writer, value.StrategyKind, options);
        options.Resolver.GetFormatterWithVerify<DateOnly>().Serialize(ref writer, value.ValueDate, options);
        options.Resolver.GetFormatterWithVerify<DateTime>().Serialize(ref writer, value.ValidUntilUtc, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.Origin, options);
        options.Resolver.GetFormatterWithVerify<PortfolioExecutionComponent[]>().Serialize(ref writer, value.Components, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.RequiredCapital, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.EvidenceHash, options);
        options.Resolver.GetFormatterWithVerify<CatalogKey>().Serialize(ref writer, value.DeploymentKey, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.MaximumLoss, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.StressLoss, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.Notional, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.ProductSymbol, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.ProductExchange, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.ProductCurrency, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.Delta, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.Gamma, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.Vega, options);
        options.Resolver.GetFormatterWithVerify<PortfolioExecutionPositionType>().Serialize(ref writer, value.PositionType, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.BrokerAccountAlias, options);
        options.Resolver.GetFormatterWithVerify<PortfolioBrokerEnvironment>().Serialize(ref writer, value.BrokerEnvironment, options);
        options.Resolver.GetFormatterWithVerify<Guid>().Serialize(ref writer, value.PortfolioApprovalId, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.MicroExecutionProfileId, options);
        options.Resolver.GetFormatterWithVerify<int>().Serialize(ref writer, value.MicroExecutionProfileVersion, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.MicroExecutionProfileHash, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.AccountPromotionApprovalReference, options);
        options.Resolver.GetFormatterWithVerify<PortfolioBrokerOrderType>().Serialize(ref writer, value.BrokerOrderType, options);
        options.Resolver.GetFormatterWithVerify<PortfolioBrokerAlgorithm>().Serialize(ref writer, value.BrokerAlgorithm, options);
        options.Resolver.GetFormatterWithVerify<VolatilityWorkflowInput?>().Serialize(ref writer, value.VolatilityEvidence, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.TimeInForce, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.AlgorithmPace, options);
        options.Resolver.GetFormatterWithVerify<TomasAI.IFM.Domain.MarketData.Analytics.Shared.MarketDecisionEvidence?>().Serialize(ref writer, value.DecisionEvidence, options);
        options.Resolver.GetFormatterWithVerify<TomasAI.IFM.Domain.Portfolio.Shared.Contracts.FundTradeSetupReference?>().Serialize(ref writer, value.SetupTrade, options);
        options.Resolver.GetFormatterWithVerify<int?>().Serialize(ref writer, value.AssignedFundId, options);
        if (value.FuturesStopRisk is not null || value.FuturesFunding is not null)
            options.Resolver.GetFormatterWithVerify<PortfolioFuturesStopRisk?>().Serialize(ref writer, value.FuturesStopRisk, options);
        if (value.FuturesFunding is not null)
            options.Resolver.GetFormatterWithVerify<PortfolioFuturesFunding?>().Serialize(ref writer, value.FuturesFunding, options);
    }

    public PortfolioOrderCandidate? Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        if (reader.TryReadNil()) return null;
        options.Security.DepthStep(ref reader);
        try
        {
            int count = reader.ReadArrayHeader(); var value = new PortfolioOrderCandidate();
            for (int index = 0; index < count; index++) value = index switch
            {
                0 => value with { CompositionId = options.Resolver.GetFormatterWithVerify<Guid>().Deserialize(ref reader, options) },
                1 => value with { WorkflowId = options.Resolver.GetFormatterWithVerify<Guid>().Deserialize(ref reader, options) },
                2 => value with { DecisionHorizon = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                3 => value with { StrategyKind = options.Resolver.GetFormatterWithVerify<PortfolioExecutionStrategyKind>().Deserialize(ref reader, options) },
                4 => value with { ValueDate = options.Resolver.GetFormatterWithVerify<DateOnly>().Deserialize(ref reader, options) },
                5 => value with { ValidUntilUtc = options.Resolver.GetFormatterWithVerify<DateTime>().Deserialize(ref reader, options) },
                6 => value with { Origin = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                7 => value with { Components = options.Resolver.GetFormatterWithVerify<PortfolioExecutionComponent[]>().Deserialize(ref reader, options) },
                8 => value with { RequiredCapital = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                9 => value with { EvidenceHash = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                10 => value with { DeploymentKey = options.Resolver.GetFormatterWithVerify<CatalogKey>().Deserialize(ref reader, options) },
                11 => value with { MaximumLoss = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                12 => value with { StressLoss = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                13 => value with { Notional = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                14 => value with { ProductSymbol = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                15 => value with { ProductExchange = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                16 => value with { ProductCurrency = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                17 => value with { Delta = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                18 => value with { Gamma = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                19 => value with { Vega = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                20 => value with { PositionType = options.Resolver.GetFormatterWithVerify<PortfolioExecutionPositionType>().Deserialize(ref reader, options) },
                21 => value with { BrokerAccountAlias = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                22 => value with { BrokerEnvironment = options.Resolver.GetFormatterWithVerify<PortfolioBrokerEnvironment>().Deserialize(ref reader, options) },
                23 => value with { PortfolioApprovalId = options.Resolver.GetFormatterWithVerify<Guid>().Deserialize(ref reader, options) },
                24 => value with { MicroExecutionProfileId = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                25 => value with { MicroExecutionProfileVersion = options.Resolver.GetFormatterWithVerify<int>().Deserialize(ref reader, options) },
                26 => value with { MicroExecutionProfileHash = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                27 => value with { AccountPromotionApprovalReference = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                28 => value with { BrokerOrderType = options.Resolver.GetFormatterWithVerify<PortfolioBrokerOrderType>().Deserialize(ref reader, options) },
                29 => value with { BrokerAlgorithm = options.Resolver.GetFormatterWithVerify<PortfolioBrokerAlgorithm>().Deserialize(ref reader, options) },
                30 => value with { VolatilityEvidence = options.Resolver.GetFormatterWithVerify<VolatilityWorkflowInput?>().Deserialize(ref reader, options) },
                31 => value with { TimeInForce = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                32 => value with { AlgorithmPace = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                33 => value with { DecisionEvidence = options.Resolver.GetFormatterWithVerify<TomasAI.IFM.Domain.MarketData.Analytics.Shared.MarketDecisionEvidence?>().Deserialize(ref reader, options) },
                34 => value with { SetupTrade = options.Resolver.GetFormatterWithVerify<TomasAI.IFM.Domain.Portfolio.Shared.Contracts.FundTradeSetupReference?>().Deserialize(ref reader, options) },
                35 => value with { AssignedFundId = options.Resolver.GetFormatterWithVerify<int?>().Deserialize(ref reader, options) },
                36 => value with { FuturesStopRisk = options.Resolver.GetFormatterWithVerify<PortfolioFuturesStopRisk?>().Deserialize(ref reader, options) },
                37 => value with { FuturesFunding = options.Resolver.GetFormatterWithVerify<PortfolioFuturesFunding?>().Deserialize(ref reader, options) },
                _ => Skip(ref reader, value)
            };
            return value;
        }
        finally { reader.Depth--; }
    }
    static PortfolioOrderCandidate Skip(ref MessagePackReader reader, PortfolioOrderCandidate value) { reader.Skip(); return value; }
}
