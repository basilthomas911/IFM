using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Portfolio;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
/// <summary>Maps a portfolio-neutral composed opportunity into the Portfolio's atomic decision contract.</summary>
public static class PortfolioOrderCompositionMapper
{
    static (PortfolioFuturesStopRisk? Stop, PortfolioFuturesFunding? Funding) FreezeFuturesRisk(IntrinsicTimeStrategyWorkflowView view,
        OrderCompositionResult result, CompositionCandidate candidate, DateTime requestedAtUtc)
    {
        var binding = view.SelectionBinding!;
        var definition = binding.CatalogDefinitions.SingleOrDefault(value => value.Key == candidate.DeploymentKey);
        var reference = definition?.PipelineParameters.SingleOrDefault(value => value.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement);
        if (reference is null) return (null,null);
        var snapshot = binding.PipelinePolicies.Single(value => value.Kind == reference.Kind && value.Id == reference.Id && value.Version == reference.Version);
        RiskUnitModel.Require(snapshot.PayloadSha256 == reference.Hash, "RM.CONFIG.INVALID");
        var policy = RiskParameterSet.Read(snapshot.PayloadJson);
        RiskUnitModel.Require(policy.Hash() == snapshot.PayloadSha256, "RM.CONFIG.INVALID");
        if (policy.FuturesLossBasis is null) return (null,null);
        var evidence = view.DailyFuturesEntry?.EsDaily ?? throw new RiskCalculationException("RM.ES_DAILY.STOP_EVIDENCE_REQUIRED");
        var kind = evidence.Decision.Policy switch {
            TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.MorningBear => TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.MorningBear,
                TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.Morning => TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.MorningBull,
            TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.BullFade => TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.AfternoonBullFade,
            TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.BearExtension => TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.AfternoonBearExtension,
            _ => throw new RiskCalculationException("RM.ES_DAILY.STOP_POLICY_INVALID") };
        RiskUnitModel.Require(TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.IsExecutionDeployment(kind, candidate.DeploymentKey)
            && candidate.TargetHorizon == TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily
            && candidate.Product.Symbol == "ES" && candidate.Product.Currency == "USD"
            && evidence.SessionId.Date == result.DecisionContext.ValueDate,
            "RM.ES_DAILY.STOP_LINEAGE_INVALID");
        var market = view.CompositionExecution?.MarketSnapshot ?? throw new RiskCalculationException("RM.INPUT.NO_SNAPSHOT");
        var legs = RiskUnitModel.ReadLegs(candidate, market, requestedAtUtc, policy.Environment);
        var entryFees = result.ResolvedParameters.Values.FeePerContract * legs.Sum(value => Math.Abs(value.SignedRatio));
        var unit = EsDailyStopRiskModel.Calculate(legs, candidate.Pricing.WorstDebit, candidate.Pricing.CostReserve,
            entryFees, policy.IncrementalLossReserve, candidate.RiskEvidence.PlannedLoss, candidate.RiskEvidence.StressLoss,
            policy.Sizing(), evidence);
        var stop = new PortfolioFuturesStopRisk(EsDailyStopRiskPolicy.Basis, unit.InitialTrailingStopDistance!.Value, 50,
            unit.RoundTripCommissionUsd!.Value, unit.ExecutionAllowanceUsd!.Value, policy.IncrementalLossReserve,
            policy.ParameterSetId, policy.Version, policy.Hash());
        var account=view.OpeningExecutionRoute?.AccountAlias??throw new RiskCalculationException("RM.MARGIN.ACCOUNT_REQUIRED");
        var quote=EmulatorMarginModel.Quote(policy,candidate,account,policy.Environment,requestedAtUtc,candidate.ValidUntilUtc).Single();
        var funding=new PortfolioFuturesFunding(PortfolioFuturesFunding.Version,quote.StrategyUnits,
            RiskUnitModel.CeilingMoney(unit.SettlementCash),RiskUnitModel.CeilingMoney(quote.MarginRequirement),
            RiskUnitModel.CeilingMoney(quote.MarginFunding),RiskUnitModel.CeilingMoney(quote.EntryFees),RiskUnitModel.CeilingMoney(quote.VariationReserve),
            policy.ParameterSetId,policy.Version,policy.Hash(),candidate.CandidateHash,account,quote.Evidence,"").Seal();
        RiskUnitModel.Require(funding.IsValid,"RM.MARGIN.FUNDING_INVALID");
        return (stop,funding);
    }
    public static EvaluatePortfolioOrderCompositionCommand CreateRequest(IntrinsicTimeStrategyWorkflowView view, int portfolioId, DateTime requestedAtUtc) =>
        CreateRequest(view, portfolioId, requestedAtUtc, 0);

    public static EvaluatePortfolioOrderCompositionCommand CreateRequest(IntrinsicTimeStrategyWorkflowView view, int portfolioId,
        DateTime requestedAtUtc, long expectedFinancialRevision)
    {
        ArgumentNullException.ThrowIfNull(view);
        var assignment = view.EntityId.Assignment;
        portfolioId = assignment?.PortfolioId ?? portfolioId;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(portfolioId);
        var result = view.OrderComposition.Result?.ReadCompositionResult() ?? throw new InvalidOperationException("RiskManager requires a committed Order Composition result.");
        var candidate = result.Candidate ?? throw new InvalidOperationException("RiskManager cannot evaluate an absent composition candidate.");
        if (view.SelectionBinding?.SchemaVersion != 2 || candidate.PortfolioId != 0 || candidate.FundId != 0 || candidate.OrderId != 0 || candidate.PrimaryTradeId != 0)
            throw new InvalidOperationException("RM.PORTFOLIO.PREMATURE_OWNERSHIP");
        var strategy = StrategyKind(view.CompositionExecution?.CompositionBinding.BuilderCode);
        var componentId = StableId(candidate.CandidateId, "component");
        var legs = candidate.Legs.Select((leg, ordinal) => new TradeLegDefinition { TradeLegId = StableId(candidate.CandidateId, $"leg/{ordinal}"), ContractId = leg.InstrumentId, ContractKey = leg.InstrumentId, CashMultiplier = leg.Multiplier, AssetFamily = string.Equals(leg.InstrumentClass, "Futures", StringComparison.Ordinal) ? TradeAssetFamily.Futures : TradeAssetFamily.FuturesOption, SignedQuantity = checked((string.Equals(leg.Side, "Buy", StringComparison.Ordinal) ? 1 : -1) * leg.Ratio * candidate.UnitQuantity), Expiry = leg.ExpirationUtc == default ? null : DateOnly.FromDateTime(leg.ExpirationUtc), Strike = leg.Strike, PutCall = ((leg.Right is true) switch
        {
            true => (byte)1,
            _ => leg.Right is false ? (byte)2 : null
        }) }).ToArray();
        var requiredCapital = new decimal? []
        {
            candidate.RiskEvidence.MaximumLoss,
            candidate.RiskEvidence.StressLoss,
            candidate.RiskEvidence.PlannedLoss
        }.Where(value => value is >= 0).Select(value => value!.Value).DefaultIfEmpty(0).Max();
        var futures=FreezeFuturesRisk(view,result,candidate,requestedAtUtc);
        var body = new PortfolioOrderCandidate
        {
            CompositionId = result.ResultId,
            WorkflowId = view.WorkflowId.Value,
            AssignedFundId = assignment?.FundId,
            FuturesStopRisk = futures.Stop,
            FuturesFunding = futures.Funding,
            DecisionHorizon = candidate.TargetHorizon.ToString(),
            StrategyKind = (PortfolioExecutionStrategyKind)strategy,
            ValueDate = result.DecisionContext.ValueDate,
            ValidUntilUtc = candidate.ValidUntilUtc,
            Origin = "IntrinsicTimeStrategyWorkflow",
            Components = [new TradeOrderComponentDefinition
            {
                ComponentId = componentId,
                StrategyKind = strategy,
                Legs = legs,
                PermitBalancedPartialAcceptance = false,
                SignedNetDebitLimit = candidate.ExecutionEnvelope.ProposedSignedDebit,
                MinimumSignedNetDebitLimit = Math.Min(candidate.ExecutionEnvelope.ProposedSignedDebit, candidate.ExecutionEnvelope.WorstSignedDebit),
                MaximumSignedNetDebitLimit = Math.Max(candidate.ExecutionEnvelope.ProposedSignedDebit, candidate.ExecutionEnvelope.WorstSignedDebit),
                TickIncrement = candidate.ExecutionEnvelope.Tick
            }.ToPortfolioComponent()],
            RequiredCapital = futures.Funding?.TotalCashFundingUsd ?? requiredCapital,
            EvidenceHash = candidate.CandidateHash,
            DeploymentKey = candidate.DeploymentKey,
            MaximumLoss = candidate.RiskEvidence.MaximumLoss ?? 0,
            StressLoss = candidate.RiskEvidence.StressLoss ?? candidate.RiskEvidence.PlannedLoss ?? 0,
            Notional = candidate.RiskEvidence.Notional ?? 0,
            ProductSymbol = candidate.Product.Symbol,
            ProductExchange = candidate.Product.Exchange,
            ProductCurrency = candidate.Product.Currency,
            Delta = candidate.Greeks.Delta,
            Gamma = candidate.Greeks.Gamma,
            Vega = candidate.Greeks.Vega,
            PositionType = PortfolioExecutionPositionType.Opening,
            DecisionEvidence = candidate.DecisionEvidence,
            VolatilityEvidence = result.DecisionContext.VolatilityEvidence,
            BrokerAccountAlias = view.OpeningExecutionRoute?.AccountAlias ?? string.Empty,
            BrokerEnvironment = view.OpeningExecutionRoute is { } route ? (PortfolioBrokerEnvironment)route.Environment : PortfolioBrokerEnvironment.Unknown,
            MicroExecutionProfileId = view.OpeningExecutionRoute?.PolicyId ?? string.Empty,
            MicroExecutionProfileVersion = view.OpeningExecutionRoute is null ? 0 : 1,
            MicroExecutionProfileHash = view.OpeningExecutionRoute?.PolicyHash ?? string.Empty
        };
        var operationId = StableId(view.WorkflowId.Value, $"portfolio-order-composition/{view.WorkflowRevision}");
        var entityId = new FinancialExecutionId(portfolioId, operationId);
        var request = new EvaluatePortfolioOrderCompositionCommand
        {
            CommandId = operationId,
            Subject = new ActorSubject(ActorType.Function, EvaluatePortfolioOrderCompositionCommand.Actor, EvaluatePortfolioOrderCompositionCommand.Verb, entityId.Format()),
            EntityId = entityId,
            OperationId = operationId,
            PortfolioId = portfolioId,
            CorrelationId = view.CorrelationId,
            CausationId = view.OrderComposition.SourceEventId,
            RequestedAtUtc = requestedAtUtc,
            ExpiresAtUtc = new[]
            {
                view.DecisionRuntimeVersion > 0 ? Runtime.WorkflowCalculationRuntime.EffectiveDeadline(view) : view.ExpiresAtUtc,
                candidate.ValidUntilUtc
            }.Min(),
            ExpectedFinancialRevision = expectedFinancialRevision,
            Body = body,
            Access = new FinancialAccess("IntrinsicTimeStrategyWorkflow", ["OrderCompositionEvaluate"], [portfolioId])
        };
        return global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(request, request with
        {
            InputSha256 = FinancialCanonicalHash.Request(request)
        });
    }

    public static void ValidateReceipt(IntrinsicTimeStrategyWorkflowView view, PortfolioOrderCompositionReceipt receipt, int expectedPortfolioId)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(view);
        var composition = view.OrderComposition.Result?.ReadCompositionResult() ?? throw new InvalidOperationException("Committed composition is missing.");
        if (receipt.CompositionId != composition.ResultId || receipt.WorkflowId != view.WorkflowId.Value || receipt.PortfolioId != expectedPortfolioId || expectedPortfolioId <= 0 || receipt.FinancialRevision <= 0)
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_IDENTITY");
        if (receipt.VolatilityEvidence != composition.DecisionContext.VolatilityEvidence)
            throw new InvalidOperationException("RM.PORTFOLIO.VOLATILITY_EVIDENCE");
        if (receipt.Status == PortfolioOrderCompositionStatus.ExecuteTradeOrders && receipt.TradeOrders.Length == 0 || receipt.Status == PortfolioOrderCompositionStatus.NoTradeOrders && receipt.TradeOrders.Length != 0)
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_STATUS");
        var candidate = composition.Candidate!;
        var expectedLegs = candidate.Legs.Select((leg, ordinal) => new { LegId = StableId(candidate.CandidateId, $"leg/{ordinal}"), ContractId = leg.InstrumentId }).ToArray();
        if (receipt.FundDecisions.Select(value => value.FundId).Distinct().Count() != receipt.FundDecisions.Length || receipt.TradeOrders.Select(order => order.Id.FundId).Distinct().Count() != receipt.TradeOrders.Length || receipt.CapacityEffects.Select(effect => effect.FundId).Distinct().Count() != receipt.CapacityEffects.Length || receipt.CapacityEffects.Length != receipt.TradeOrders.Length || receipt.TradeOrders.Any(order => !order.Id.IsValid || order.Id.PortfolioId != expectedPortfolioId || order.Revision != 1 || order.Status != PortfolioExecutionOrderStatus.Approved || order.PositionType != PortfolioExecutionPositionType.Opening || order.DecisionEvidence != composition.Candidate!.DecisionEvidence || order.VolatilityEvidence != composition.DecisionContext.VolatilityEvidence || !string.Equals(order.DefinitionHash, candidate.CandidateHash, StringComparison.Ordinal) || order.Components.Length != 1 || order.Components[0].ReservedTradeId <= 0 || !order.Components[0].Legs.Select(leg => new { LegId = leg.TradeLegId, leg.ContractId }).SequenceEqual(expectedLegs)) || receipt.FundDecisions.Count(value => value.Accepted) != receipt.TradeOrders.Length || receipt.FundDecisions.Where(value => value.Accepted).Any(value => value.OrderId is null || !receipt.TradeOrders.Any(order => order.Id.FundId == value.FundId && order.Id.OrderId == value.OrderId)))
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_ORDER");
        if (receipt.CapacityEffects.Any(effect => effect.PortfolioId != expectedPortfolioId || effect.FundId <= 0 || effect.OrderId <= 0 || string.IsNullOrWhiteSpace(effect.UnderlyingScopeKey) || effect.RequiredCash < 0 || effect.Exposures.Length == 0 || !receipt.TradeOrders.Any(order => order.Id.FundId == effect.FundId && order.Id.OrderId == effect.OrderId)))
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_CAPACITY");
    }

    public static void ValidateCompletion(IntrinsicTimeStrategyWorkflowView view, EvaluatePortfolioOrderCompositionCommand request, PortfolioOrderCompositionCompletedEvent completed)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(completed);
        if (completed.Id == Guid.Empty || completed.CommandId != request.CommandId || completed.OperationId != request.OperationId || completed.PortfolioId != request.PortfolioId || completed.EntityId != request.EntityId || !string.Equals(completed.InputHash, request.InputSha256, StringComparison.Ordinal) || completed.CorrelationId != request.CorrelationId || completed.CausationId != request.CausationId || !string.Equals(completed.AggregateId, request.EntityId.Format(), StringComparison.Ordinal) || completed.CommittedAtUtc.Kind != DateTimeKind.Utc)
            throw new InvalidOperationException("RM.PORTFOLIO.COMPLETION_IDENTITY");
        ValidateReceipt(view, completed.Receipt, request.PortfolioId);
    }

    public static PortfolioRiskDecision ToDecision(PortfolioOrderCompositionReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new()
        {
            CompositionId = receipt.CompositionId,
            WorkflowId = receipt.WorkflowId,
            Status = receipt.Status == PortfolioOrderCompositionStatus.ExecuteTradeOrders ? PortfolioRiskDecisionStatus.ExecuteTradeOrders : PortfolioRiskDecisionStatus.NoTradeOrders,
            TradeOrders = [..receipt.TradeOrders.Select(PortfolioExecutionContractMapper.ToTradeOrder)],
            FinancialRevision = receipt.FinancialRevision,
            AcceptedFundCount = receipt.FundDecisions.Count(value => value.Accepted),
            RejectedFundCount = receipt.FundDecisions.Count(value => !value.Accepted),
            PortfolioId = receipt.PortfolioId,
            VolatilityEvidence = receipt.VolatilityEvidence
        };
    }

    public static void ValidateDecision(IntrinsicTimeStrategyWorkflowView view, PortfolioRiskDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(view);
        var composition = view.OrderComposition.Result?.ReadCompositionResult() ?? throw new InvalidOperationException("Committed composition is missing.");
        if (decision.CompositionId != composition.ResultId || decision.WorkflowId != view.WorkflowId.Value || decision.PortfolioId <= 0 || decision.FinancialRevision <= 0 || decision.AcceptedFundCount < 0 || decision.RejectedFundCount < 0)
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_IDENTITY");
        if (decision.VolatilityEvidence != composition.DecisionContext.VolatilityEvidence)
            throw new InvalidOperationException("RM.PORTFOLIO.VOLATILITY_EVIDENCE");
        if (decision.Status == PortfolioRiskDecisionStatus.ExecuteTradeOrders && decision.TradeOrders.Length == 0 || decision.Status == PortfolioRiskDecisionStatus.NoTradeOrders && decision.TradeOrders.Length != 0)
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_STATUS");
        if (decision.TradeOrders.Any(order => !order.Id.IsValid || order.Id.PortfolioId != decision.PortfolioId || order.Components.Length == 0 || order.Components.SelectMany(component => component.Legs).Any(leg => string.IsNullOrWhiteSpace(leg.ContractId))))
            throw new InvalidOperationException("RM.PORTFOLIO.RECEIPT_ORDER");
    }

    static TradeStrategyKind StrategyKind(string? builderCode) => builderCode switch
    {
        "Future" => TradeStrategyKind.FuturesOutright,
        "CallVertical" or "PutVertical" => TradeStrategyKind.VerticalSpread,
        "IronCondor" => TradeStrategyKind.IronCondor,
        _ => throw new InvalidOperationException("RM.PORTFOLIO.STRATEGY_UNSUPPORTED")};
    public static Guid StableId(Guid seed, string purpose) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{seed:N}|{purpose}")).AsSpan(0, 16));
}
