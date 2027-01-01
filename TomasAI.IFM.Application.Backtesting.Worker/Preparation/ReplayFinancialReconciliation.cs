using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record ReplayFinancialReconciliationReport(bool Reconciled, string[] Differences, long FinancialRevision,
    decimal LedgerCashUsd, decimal EmulatorCashUsd, decimal GrossPnlUsd, decimal CommissionsUsd, decimal NetPnlUsd,
    int BrokerFills, int EstablishedTrades, int ClosedTrades, int OpenPositions, int HeldCapacityRows,
    int WorkingCapacityRows, int PositionCapacityRows, string EmulatorLedgerSha256,
    decimal? UnrealizedPnlUsd = null, decimal? MarginHeldUsd = null,
    ReplayStrategyTradeEvidence[]? StrategyTrades = null, ReplayCapitalJournalAuditResult? CapitalAudit = null,
    decimal? CashFundingReservedUsd = null, decimal? FundingAboveMarginUsd = null, decimal? FinancialMarginReservedUsd = null)
{ public decimal ModeledExecutionCostsUsd {get;init;} }

/// <summary>Actual persisted strategy identity and accepted fills, retained so
/// a total closed-trade count cannot be mistaken for three-policy coverage.</summary>
public sealed record ReplayStrategyTradeEvidence(string TradeId, string Policy, Guid? OpeningWorkflowId,
    Guid DecisionId, DateOnly ValueDate, string DetectorPolicy, string Status,
    DateTime EstablishedAtUtc, DateTime? ClosedAtUtc,
    ExecutionFillEvidence[] OpeningFills, ExecutionFillEvidence[] ClosingFills);

/// <summary>Read-only final evidence from the actual owning stores. It never
/// submits actor queries, starts a new frame, refreshes an account or writes a
/// checkpoint, so it remains usable after EOF has fenced replay admission.</summary>
public sealed class ReplayFinancialReconciliation(IFinancialQueryStore financial, IPortfolioDbReadContext portfolio,
    ITradeDbReadContext trades, EmulatorLedger emulator, IEmulatorLedgerStore emulatorStore, ReplayTimeProvider clock,
    TomasAI.IFM.Application.Storage.IEventSourceActorDbContext? eventSource = null, IReplaySingleActorTradeSource? singleActor = null)
{
    public async Task<ReplayFinancialReconciliationReport> CaptureAndReconcileAsync(ReplayPortfolioFinancialInput input,
        bool requireFlat, CancellationToken token, decimal? expectedMarginPerContractUsd = null,
        decimal? expectedCommissionPerContractSideUsd = null, string? expectedFuturesCashPolicy = null)
    {
        ReplayPortfolioFinancialPreparation.Validate(input);
        TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyLegacyRouteAdmission.Require(null, input.Baseline.Envelope.MaximumContracts);
        var b = input.Baseline; var differences = new List<string>();
        var scope = new FinancialReadScope { PortfolioId = b.Portfolio.PortfolioId, FundId = b.Fund.FundId,
            Access = new("Backtesting final read-only reconciliation", ["PortfolioAdministrator"]) };
        var beforeHash = emulator.LedgerHash;
        var broker = emulator.Snapshot(); var persisted = emulatorStore.Load();
        if (persisted is null || !broker.Complete || emulator.HasPendingCommit || persisted.Cash != broker.CashBalance
            || persisted.AccountAlias != b.Ledger.Book!.ExecutionAccountReference || broker.AccountAlias != persisted.AccountAlias)
            differences.Add("Emulator committed file/account snapshot is unavailable, unsettled or inconsistent.");
        var balances = await financial.ReadAsync(scope, new GetAccountBalancesRequest(), token);
        var trial = await financial.ReadAsync(scope, new GetTrialBalanceRequest(), token);
        var capacity = await financial.ReadAsync(scope, new GetCapacityUsageRequest(), token);
        var through = TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(clock.GetUtcNow());
        var performance = await financial.ReadAsync(scope, new GetFundPerformanceMetricsRequest(input.ValueDate, through), token);
        if (balances.Value is null || trial.Value is null || capacity.Value is null || performance.Value is null)
            throw new InvalidDataException("BACKTEST.FINANCIAL.RECONCILIATION_SOURCE_MISSING");
        var opening = await portfolio.ReadOperationAsync<LedgerPostingCompletedEvent>(b.Portfolio.PortfolioId,
            input.OpeningOperationId, cancellationToken: token);
        if (opening is not { Receipt.JournalId: not null, ProjectionFacts.Items.Length: 1 }
            || opening.Receipt.Source.System != ReplayOpeningCapitalAuthority.SourceSystem
            || opening.Receipt.Source.SourceEventId != input.OpeningSourceEventId
            || opening.Receipt.Source.SourceContentHash != input.FrozenInputSha256
            || opening.ProjectionFacts.Items[0].Request.Amount != input.InitialCapitalUsd || !balances.Value.MigrationQualified)
            differences.Add("The exact qualified Backtesting opening-capital journal is missing or inconsistent.");
        if (new[] { balances.FinancialRevision, trial.FinancialRevision, capacity.FinancialRevision, performance.FinancialRevision }.Distinct().Count() != 1)
            differences.Add("Financial queries did not observe one drained authoritative revision.");
        if (!trial.Value.Balanced || trial.Value.TotalDebits != trial.Value.TotalCredits)
            differences.Add("Financial trial balance is not balanced.");
        var cashId = b.Ledger.Accounts.Single(value => value.Category == "Cash").AccountId;
        var cash = balances.Value.Accounts.Where(value => value.AccountId == cashId && value.FundId == b.Fund.FundId && value.Currency == "USD").Sum(value => value.Balance);
        if (cash != broker.CashBalance) differences.Add("Financial and emulator cash differ.");
        if (persisted?.PendingReplayOperations is { Length: > 0 })
            differences.Add("Broker operations remain pending at the final replay boundary.");
        var observations = persisted?.Observations ?? [];
        var fills = observations.Where(value => value.Kind == FrameworkObservationKind.Execution).ToArray();
        var commissions = observations.Where(value => value.Kind == FrameworkObservationKind.Commission).ToArray();
        if (!ReplayTradeRoundTripVerifier.HasSingleContractChronology(fills))
            differences.Add("Chronological broker executions exceeded one ES contract or lost causal ordering.");
        if (fills.Select(value => value.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count() != fills.Length
            || commissions.Select(value => value.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count() != commissions.Length)
            differences.Add("Broker execution/commission identities are duplicated.");
        if (fills.Any(value => !value.ContractId.StartsWith("ES", StringComparison.Ordinal) || value.Price <= 0 || value.SignedQuantity == 0)
            || persisted?.Orders.Any(value => value.Request.Shape != FrameworkOrderShape.FuturesOutright
                || value.Request.Legs.Length != 1 || value.Request.Legs[0].CashMultiplier != 50) == true)
            differences.Add("Broker execution contract or ES multiplier is inconsistent.");
        var netByContract = fills.GroupBy(value => value.ContractId).ToDictionary(group => group.Key, group => group.Sum(value => value.SignedQuantity));
        if (broker.Positions.Any(position => !netByContract.TryGetValue(position.ContractId, out var expected) || expected != position.SignedQuantity)
            || netByContract.Any(pair => pair.Value != broker.Positions.Where(value => value.ContractId == pair.Key).Sum(value => value.SignedQuantity)))
            differences.Add("Actual broker fills and account positions disagree.");
        var open = await trades.GetOpenPositionsForEndOfDayAsync(pageSize: 256, token: token);
        if (open.Length >= 256) differences.Add("Open-position evidence exceeded the explicit reconciliation bound.");
        var projectedQuantities = open.Where(position => position.IsOpen).SelectMany(position => position.Legs)
            .GroupBy(leg => leg.ContractId).ToDictionary(group => group.Key, group => group.Sum(leg => leg.SignedQuantity));
        if (projectedQuantities.Any(pair => pair.Value != broker.Positions.Where(position => position.ContractId == pair.Key).Sum(position => position.SignedQuantity))
            || broker.Positions.Any(position => position.SignedQuantity != projectedQuantities.GetValueOrDefault(position.ContractId)))
            differences.Add("Durable strategy-position projections and actual emulator exposure disagree.");
        var held = capacity.Value.Scopes.Count(value => value.Held != 0);
        var working = capacity.Value.Scopes.Count(value => value.Working != 0);
        var positionRows = capacity.Value.Scopes.Count(value => value.Position != 0);
        if (held != 0) differences.Add("Unconsumed held financial reservations remain at the final boundary.");
        var brokerWorking = (persisted?.Orders ?? []).Where(order => !order.Filled && !order.Cancelled && !order.Request.IsClosing
                && order.Request.ValidUntilUtc >= clock.GetUtcNow().UtcDateTime)
            .Sum(order => Math.Max(0, Math.Abs(order.Request.Legs[0].SignedQuantity) - order.FilledStrategyUnits));
        var financialWorking = capacity.Value.Scopes.Where(value => value.ScopeKind == CapacityScopeKind.Fund
            && value.Measure == CapacityMeasure.GrossContracts && value.Unit == CapacityUnit.Contracts).Sum(value => value.Working);
        if (brokerWorking != financialWorking) differences.Add("Working broker contracts and financial working capacity disagree.");
        // Margin and cash funding are separate capacity categories. Fees and the
        // published variation buffer are not broker margin or futures principal.
        var fundMargins=capacity.Value.Scopes.Where(value=>value.ScopeKind==CapacityScopeKind.Fund
            && value.Measure==CapacityMeasure.Margin && value.Unit==CapacityUnit.Usd).ToArray();
        var cashFunding=capacity.Value.Scopes.Where(value=>value.ScopeKind==CapacityScopeKind.Fund
            && value.Measure==CapacityMeasure.SettlementCash && value.Unit==CapacityUnit.Usd)
            .Sum(value=>value.Held+value.Working+value.Position);
        var reservedMargin=fundMargins.Sum(value=>value.Held+value.Working+value.Position);
        if (expectedMarginPerContractUsd is > 0)
        {
            var positionMargin=expectedMarginPerContractUsd.Value*broker.Positions.Sum(value=>Math.Abs(value.SignedQuantity));
            var workingMargin=expectedMarginPerContractUsd.Value*brokerWorking;
            if (fundMargins.Sum(value=>value.Working)!=workingMargin)
                differences.Add("Financial working margin differs from the frozen intraday requirement.");
            if (fundMargins.Sum(value=>value.Position)!=positionMargin)
                differences.Add("Financial position margin differs from the frozen intraday requirement.");
            var feeUnits=(persisted?.Orders??[]).Where(order=>!order.Filled&&!order.Cancelled
                &&order.Request.ValidUntilUtc>=clock.GetUtcNow().UtcDateTime)
                .Sum(order=>Math.Max(0,Math.Abs(order.Request.Legs[0].SignedQuantity)-order.FilledStrategyUnits));
            if(feeUnits>0&&expectedCommissionPerContractSideUsd is null)
                differences.Add("The frozen commission input was not supplied for working broker reserve reconciliation.");
            else if(held==0&&broker.CashBalance-broker.AvailableFunds!=workingMargin+positionMargin+feeUnits*((expectedCommissionPerContractSideUsd??0)+(persisted?.ModeledExecutionCostPerContractSideUsd??0)))
                differences.Add("Emulator cash reserve differs from actual margin plus unfilled-order commission requirements.");
            if (cashFunding<reservedMargin)
                differences.Add("Financial cash funding is below its separately reserved margin requirement.");
        }

        if (requireFlat && (broker.Positions.Any(value => value.SignedQuantity != 0) || open.Any(value => value.IsOpen)
            || held != 0 || working != 0 || positionRows != 0 || broker.AvailableFunds != broker.CashBalance))
            differences.Add("Expected full closing left positions, working orders, capacity or reserves.");
        var closed = 0; var established = new List<EstablishedTradeDefinition>();
        var verifiedOpeningWorkflows=new Dictionary<TradeEntityId,Guid>();
        var singleTrades=singleActor is null ? null : await singleActor.ReadAsync(clock.GetUtcNow(),token).ConfigureAwait(false);
        if (singleActor is null)
        for (var month = new DateOnly(input.ValueDate.Year, input.ValueDate.Month, 1); month <= through; month = month.AddMonths(1))
        {
            var orders = await portfolio.GetOrdersAsync(b.Portfolio.PortfolioId, b.Fund.FundId, month, DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc), 256, token);
            if (orders.Count >= 256) differences.Add("Order evidence exceeded the explicit monthly reconciliation bound.");
            foreach (var order in orders)
            foreach (var setup in await portfolio.GetOrderTradesAsync(order.OrderId, 100, token))
            {
                if (setup.ExecutionTradeId <= 0 || setup.ExecutionOrderId <= 0) continue;
                var trade = await trades.GetEstablishedTradeAsync(new(setup.PortfolioId, setup.FundId, setup.ExecutionOrderId, setup.ExecutionTradeId), token);
                if (trade is null) { differences.Add("A projected execution trade has no established-trade evidence."); continue; }
                established.Add(trade);
                if (!ReplayTradeRoundTripVerifier.HasValidFillShape(trade, expectedCommissionPerContractSideUsd))
                    differences.Add("Per-trade original/closing quantities, timestamps, identities or commissions are inconsistent.");
                var verifiedWorkflow=eventSource is null ? null : await new ReplayTradeRoundTripVerifier(eventSource,trades).ResolveOpeningWorkflowIdAsync(trade,token).ConfigureAwait(false);
                if(verifiedWorkflow is{} verified)verifiedOpeningWorkflows[trade.Id]=verified;
                else differences.Add("Established trade does not match its actual committed ES/Daily decision and opening workflow.");
                if (trade.Status == EstablishedTradeStatus.Closed && trade.ClosedAtUtc is not null
                    && trade.OriginalFills.Length > 0 && trade.ClosingFills.Length > 0) closed++;
                else if (requireFlat) differences.Add("An executed trade has not completed its ordinary closing lifecycle.");
                if (trade.AssetFamily != TradeAssetFamily.Futures || trade.Legs.Any(leg => leg.CashMultiplier != 50 || !leg.ContractId.StartsWith("ES", StringComparison.Ordinal)))
                    differences.Add("Established-trade ES metadata or multiplier differs.");
            }
        }
        ExecutionFillEvidence Fill(ResultFillFact fill) => new() { ExecutionFillId=fill.ExecutionFillId,
            ExecutionAttemptId=fill.ExecutionAttemptId,ComponentId=fill.ComponentId,TradeLegId=fill.TradeLegId,
            ExternalExecutionId=fill.ExternalExecutionId,ContractId=fill.ContractId,SignedQuantity=fill.SignedQuantity,
            Price=fill.Price,Commission=fill.CommissionUsd,FilledAtUtc=fill.FilledAtUtc.UtcDateTime };
        var tradeFills = singleTrades is null ? established.SelectMany(value => value.OriginalFills.Concat(value.ClosingFills)).ToArray()
            : singleTrades.SelectMany(x => x.OpeningFills.Concat(x.ClosingFills)).Select(Fill).ToArray();
        if (singleTrades is not null)
        {
            closed=singleTrades.Count(x => x.OpeningFills.Concat(x.ClosingFills).Sum(f => f.SignedQuantity)==0 && x.ClosingFills.Length>0);
            if (requireFlat && closed != singleTrades.Length) differences.Add("Single actor trade has not completed its closing lifecycle.");
            if (singleTrades.Any(x => x.CashMultiplier != 50 || !x.ContractId.StartsWith("ES",StringComparison.Ordinal)))
                differences.Add("Single actor ES contract metadata differs.");
        }
        if (tradeFills.Length != fills.Length || fills.Any(fill => !tradeFills.Any(value => value.ExternalExecutionId == fill.ExternalExecutionId
            && value.Price == fill.Price && value.SignedQuantity == fill.SignedQuantity && value.ContractId == fill.ContractId)))
            differences.Add("Established trades do not retain the exact broker opening and closing fills.");
        // Realized P&L is derived only when an execution offsets earlier actual
        // contracts. An open futures principal is never reported as a loss.
        var lots = new Dictionary<string, (int Quantity, decimal Average)>();
        decimal gross = 0;
        foreach (var fill in fills)
        {
            if (!lots.TryGetValue(fill.ContractId, out var lot)) lots.Add(fill.ContractId, (fill.SignedQuantity, fill.Price));
            else if (Math.Sign(lot.Quantity) == Math.Sign(fill.SignedQuantity))
                lots[fill.ContractId] = (lot.Quantity + fill.SignedQuantity,
                    (Math.Abs(lot.Quantity) * lot.Average + Math.Abs(fill.SignedQuantity) * fill.Price) / Math.Abs(lot.Quantity + fill.SignedQuantity));
            else
            {
                var quantity = Math.Min(Math.Abs(lot.Quantity), Math.Abs(fill.SignedQuantity));
                gross += (fill.Price - lot.Average) * quantity * Math.Sign(lot.Quantity) * 50m;
                var remaining = lot.Quantity + fill.SignedQuantity;
                if (remaining == 0) lots.Remove(fill.ContractId);
                else lots[fill.ContractId] = (remaining, Math.Sign(remaining) == Math.Sign(lot.Quantity) ? lot.Average : fill.Price);
            }
        }
        var fees = commissions.Sum(value => value.Commission);
        var modeledCosts = commissions.Sum(value => value.ModeledExecutionCostUsd);
        var net = gross - fees - modeledCosts;
        if (performance.Value.PnlAmount != gross || performance.Value.TradeCommission != fees || cash != input.InitialCapitalUsd + net)
            differences.Add("Actual-fill gross/net P&L, once-only commissions and financial cash do not reconcile.");
        decimal? unrealized = 0; decimal? margin = 0;
        if (broker.Positions.Any(position => position.SignedQuantity != 0))
        {
            if (!open.Any(position => position.IsOpen) || open.Any(position => position.IsOpen
                && (position.LastMarketObservationUtc == default || position.LastMarketObservationUtc > clock.GetUtcNow().UtcDateTime
                    || position.Legs.Any(leg => leg.CurrentPrice <= 0 || leg.CashMultiplier != 50 || leg.LastPriceAtUtc == default || leg.LastPriceAtUtc > clock.GetUtcNow().UtcDateTime))))
            { unrealized = null; differences.Add("Open-position valuation lacks an actual causal market observation."); }
            else unrealized = open.Where(position => position.IsOpen).Sum(position => position.UnrealizedPnl);
            var fundContracts = capacity.Value.Scopes.Where(value => value.ScopeKind == CapacityScopeKind.Fund
                && value.Measure == CapacityMeasure.GrossContracts && value.Unit == CapacityUnit.Contracts).ToArray();
            var quantity = broker.Positions.Sum(position => Math.Abs(position.SignedQuantity));
            if (fundContracts.Length != 1 || fundContracts[0].Position != quantity)
                differences.Add("Financial position contract capacity and actual emulator contracts differ.");
            if (expectedMarginPerContractUsd is not > 0)
            { margin = null; differences.Add("The frozen intraday margin input was not supplied for open-position reconciliation."); }
            else
            {
                margin = expectedMarginPerContractUsd.Value * quantity;
                var fundMargin = capacity.Value.Scopes.Where(value => value.ScopeKind == CapacityScopeKind.Fund
                    && value.Measure == CapacityMeasure.Margin && value.Unit == CapacityUnit.Usd).ToArray();
                if (fundMargin.Length != 1 || fundMargin[0].Position != margin)
                    differences.Add("Financial position margin differs from the frozen intraday requirement.");
                if (held == 0 && working == 0 && broker.CashBalance - broker.AvailableFunds != margin)
                    differences.Add("Emulator open-position margin reserve differs from the frozen requirement.");
            }
        }
        if (fills.Length > 0 && expectedFuturesCashPolicy is not
            (TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy.IntradayEsVariationMargin
            or TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy.LegacyPrincipal))
            differences.Add("The frozen futures cash policy is missing from actual-fill reconciliation.");
        var capitalAudit = await ReplayCapitalJournalAudit.ReadAsync(portfolio, input, clock.GetUtcNow().UtcDateTime, cash,
            expectedFuturesCashPolicy == TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy.IntradayEsVariationMargin,
            token).ConfigureAwait(false);
        differences.AddRange(capitalAudit.Differences);
        if (capitalAudit.SnapshotRevision > balances.FinancialRevision)
            differences.Add("Capital journal history advanced beyond the authoritative financial query revision.");
        if (beforeHash != emulator.LedgerHash) differences.Add("Emulator changed during final read-only capture.");
        return new(differences.Count == 0, differences.Distinct(StringComparer.Ordinal).ToArray(), balances.FinancialRevision,
            cash, broker.CashBalance, gross, fees, net, fills.Length, singleTrades?.Length ?? established.Count, closed,
            open.Count(value => value.IsOpen), held, working, positionRows, beforeHash, unrealized, margin,
            singleTrades is not null ? singleTrades.Select(x => new ReplayStrategyTradeEvidence(x.TradeId,x.Policy,x.OpeningWorkflowId,
                x.DecisionId,x.EntryValueDate,x.DetectorPolicy,x.ClosingFills.Length>0?"Closed":"Open",
                x.OpeningFills.Min(f=>f.FilledAtUtc).UtcDateTime,x.ClosingFills.Length>0?x.ClosingFills.Max(f=>f.FilledAtUtc).UtcDateTime:null,
                x.OpeningFills.Select(Fill).ToArray(),x.ClosingFills.Select(Fill).ToArray())).ToArray() : established.Select(trade => new ReplayStrategyTradeEvidence(trade.Id.Format(),
                trade.DailyFuturesEntry?.EsDaily?.Decision.Policy ?? "UnqualifiedPolicy",
                verifiedOpeningWorkflows.TryGetValue(trade.Id,out var workflow)?workflow:null,
                trade.DailyFuturesEntry?.EsDaily?.Decision.Id ?? Guid.Empty,
                trade.DailyFuturesEntry?.ValueDate ?? default,
                trade.DailyFuturesEntry?.EsDaily?.DetectorPolicy ?? "UnqualifiedDetector",
                trade.Status.ToString(), trade.EstablishedAtUtc, trade.ClosedAtUtc,
                trade.OriginalFills, trade.ClosingFills)).ToArray(), capitalAudit, cashFunding, cashFunding-reservedMargin, reservedMargin) { ModeledExecutionCostsUsd=modeledCosts };
    }
}
