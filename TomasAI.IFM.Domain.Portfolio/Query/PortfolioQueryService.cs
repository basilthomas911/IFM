using System.Globalization;
using System.Text;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.Validation;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Workflow;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Query;

/// <summary>
/// Side-effect-free handler used by Portfolio query actors. Portfolio values come from PortfolioDb projections.
/// </summary>
public sealed class PortfolioQueryService(
    IPortfolioDbReadContext db,
    PortfolioFundStrategyResolver resolver,
    TomasAI.IFM.Domain.Reference.Shared.ServiceApi.IReferenceQueryApi? catalogQueries = null, TimeProvider? clock = null,
    TomasAI.IFM.Domain.Portfolio.Operations.IPortfolioOperationalGuard? operationalGuard = null) : IPortfolioQueryApi
{
    readonly IPortfolioDbReadContext _db = db ?? throw new ArgumentNullException(nameof(db));
    readonly PortfolioFundStrategyResolver _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

    public async Task<ServiceResult<FundOrderTradeActionsReadModel>> GetOrderTradeActionsAsync(
        int portfolioId, int fundId, int orderId, int tradeId, TomasAI.IFM.Domain.Portfolio.Shared.Common.PortfolioAccessContext access,
        CancellationToken token = default)
    {
        if (portfolioId <= 0 || fundId <= 0 || orderId < 0 || tradeId < 0 || orderId == 0 && tradeId != 0)
            return Invalid<FundOrderTradeActionsReadModel>("Invalid action selection scope.");
        var fund = await _db.GetFundAsync(fundId, token).ConfigureAwait(false);
        if (fund is null || fund.PortfolioId != portfolioId) return NotFound<FundOrderTradeActionsReadModel>("Fund was not found in the Portfolio.");
        FundOrderProjectionReadModel? order = null;
        IReadOnlyList<FundOrderTradeProjectionReadModel> trades = [];
        if (orderId != 0)
        {
            order = await _db.GetOrderAsync(orderId, token).ConfigureAwait(false);
            if (order is null || order.PortfolioId != portfolioId || order.FundId != fundId)
                return NotFound<FundOrderTradeActionsReadModel>("Order was not found in the selected Fund.");
            // Manual compositions have at most two trades; read a third to reject
            // incomplete/corrupt membership rather than infer eligibility from a page.
            trades = await _db.GetOrderTradesAsync(orderId, 3, token).ConfigureAwait(false);
            var after = await _db.GetOrderAsync(orderId, token).ConfigureAwait(false);
            if (after?.AggregateVersion != order.AggregateVersion || trades.Count > 2 || trades.Any(x =>
                x.OrderId != orderId || x.FundId != fundId || x.PortfolioId != portfolioId || x.AggregateVersion > order.AggregateVersion))
                return Invalid<FundOrderTradeActionsReadModel>("Order projection is changing; refresh action eligibility.");
            if (tradeId != 0 && !trades.Any(x => x.TradeId == tradeId))
                return NotFound<FundOrderTradeActionsReadModel>("Trade was not found in the selected order.");
        }
        string? denied = null;
        try
        {
            if (operationalGuard is null) denied = "Portfolio mutation policy is unavailable.";
            else operationalGuard.Demand(Operations.PortfolioOperation.AdministerFund, access, mutation: true);
        }
        catch (Exception error) when (error is Operations.PortfolioAuthorizationException or Operations.PortfolioOperationalException)
        { denied = error.Message; }
        return new ServiceOk<FundOrderTradeActionsReadModel>(Fund.FundOrderActionPolicy.Evaluate(portfolioId, fundId, order, trades, tradeId, denied));
    }

    public async Task<ServiceResult<PortfolioReadModel>> GetPortfolioAsync(int portfolioId, long? version = null, CancellationToken cancellationToken = default)
    {
        var item = await _db.GetPortfolioAsync(Positive(portfolioId), cancellationToken).ConfigureAwait(false);
        return item is null || version is { } v && item.PortfolioVersion != v ? NotFound<PortfolioReadModel>("Portfolio/version was not found.") : new ServiceOk<PortfolioReadModel>(item);
    }

    public async Task<ServiceResult<PortfolioAggregateRevision>> GetPortfolioRevisionAsync(int portfolioId, CancellationToken cancellationToken = default)
    {
        var value = await _db.GetPortfolioRevisionAsync(Positive(portfolioId), cancellationToken).ConfigureAwait(false);
        return value is null ? NotFound<PortfolioAggregateRevision>("Portfolio revision was not found.") :
            new ServiceOk<PortfolioAggregateRevision>(new() { PortfolioId = value.PortfolioId, Revision = value.AggregateRevision, SourceEventId = value.SourceEventId });
    }

    public async Task<ServiceResult<PortfolioPage<PortfolioReadModel>>> GetPortfoliosAsync(PortfolioOperatingState? state, int pageSize, string? pageToken = null, CancellationToken cancellationToken = default)
    {
        if (state is null or PortfolioOperatingState.Unknown) return Invalid<PortfolioPage<PortfolioReadModel>>("OperatingState is required for a bounded Portfolio page.");
        try
        {
            var after = PortfolioPageToken.DecodeInteger(pageToken);
            var requestedPageSize = Page(pageSize);
            var projected = await _db.GetPortfoliosByStateAsync(state.Value, null, after, requestedPageSize + 1, cancellationToken)
                .ConfigureAwait(false);
            var items = projected.Take(requestedPageSize).ToArray();

            return new ServiceOk<PortfolioPage<PortfolioReadModel>>(new()
            {
                Items = items,
                PageSize = pageSize,
                NextPageToken = projected.Count > requestedPageSize
                    ? PortfolioPageToken.EncodeInteger(items[^1].PortfolioId)
                    : null,
            });
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException) { return Invalid<PortfolioPage<PortfolioReadModel>>(ex.Message); }
    }

    public async Task<ServiceResult<FundMandateReadModel>> GetFundAsync(int portfolioId, int fundId, long? version = null, CancellationToken cancellationToken = default)
    {
        var item = await _db.GetFundAsync(Positive(fundId), cancellationToken).ConfigureAwait(false);
        return item is null || item.PortfolioId != Positive(portfolioId) || version is { } v && item.FundMandateVersion != v ? NotFound<FundMandateReadModel>("Fund mandate/version was not found in the Portfolio.") : new ServiceOk<FundMandateReadModel>(item);
    }

    public async Task<ServiceResult<PortfolioAggregateRevision>> GetFundRevisionAsync(int portfolioId, int fundId, CancellationToken cancellationToken = default)
    {
        var value = await _db.GetFundRevisionAsync(Positive(fundId), cancellationToken).ConfigureAwait(false);
        return value is null || value.PortfolioId != Positive(portfolioId) ? NotFound<PortfolioAggregateRevision>("Fund revision was not found in the Portfolio.") :
            new ServiceOk<PortfolioAggregateRevision>(new() { PortfolioId = value.PortfolioId, FundId = value.FundId, Revision = value.AggregateRevision, SourceEventId = value.SourceEventId });
    }

    public async Task<ServiceResult<PortfolioPage<FundMandateReadModel>>> GetFundsAsync(int portfolioId, FundOperatingState? state, int pageSize, string? pageToken = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var after = PortfolioPageToken.DecodeInteger(pageToken);
            var items = await _db.GetFundsByPortfolioAsync(Positive(portfolioId), after, Page(pageSize), cancellationToken).ConfigureAwait(false);
            var filtered = state is null ? items : items.Where(x => x.OperatingState == state).ToArray();
            return new ServiceOk<PortfolioPage<FundMandateReadModel>>(new() { Items = [.. filtered], PageSize = pageSize, NextPageToken = items.Count == pageSize ? PortfolioPageToken.EncodeInteger(items[^1].FundId) : null });
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException) { return Invalid<PortfolioPage<FundMandateReadModel>>(ex.Message); }
    }

    public async Task<ServiceResult<FundRiskEnvelopeReadModel>> GetFundRiskEnvelopeAsync(int portfolioId, int fundId, DateTime asOfUtc, CancellationToken cancellationToken = default)
    {
        if (asOfUtc == default) asOfUtc = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        Utc(asOfUtc);
        var value = await _db.GetCurrentRiskEnvelopeAsync(Positive(portfolioId), Positive(fundId), cancellationToken).ConfigureAwait(false);
        return value is null || !(value.EffectiveFromUtc <= asOfUtc && asOfUtc < value.ExpiresAtUtc) ? NotFound<FundRiskEnvelopeReadModel>("A current Fund risk envelope was not found.") : new ServiceOk<FundRiskEnvelopeReadModel>(value);
    }

    public async Task<ServiceResult<FundAllocationReadModel>> GetFundAllocationAsync(int portfolioId, int fundId, CancellationToken cancellationToken = default)
    {
        var value = await _db.GetCurrentAllocationAsync(Positive(portfolioId), Positive(fundId), cancellationToken).ConfigureAwait(false);
        return value is null ? NotFound<FundAllocationReadModel>("A current Fund allocation was not found.") : new ServiceOk<FundAllocationReadModel>(value);
    }

    public async Task<ServiceResult<FundTradeTemplateAssignmentReadModel[]>> GetAssignmentsAsync(int portfolioId, int fundId, long mandateVersion, CancellationToken cancellationToken = default) =>
        new ServiceOk<FundTradeTemplateAssignmentReadModel[]>([.. await _db.GetAssignmentsAsync(Positive(portfolioId), Positive(fundId), Positive(mandateVersion), 200, cancellationToken).ConfigureAwait(false)]);

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S1994", Justification = "The explicit page == 50 throw bounds enumeration and rejects excess configuration; retain that rejection instead of silently terminating enumeration.")]
    public async Task<ServiceResult<PortfolioFundStrategySnapshot>> ResolveForSelectionAsync(int portfolioId, int? fundId, int tradingYear, string decisionHorizon, string underlyingRoot, DateTime asOfUtc, Guid workflowId, long workflowRevision, Guid correlationId, CancellationToken cancellationToken = default)
    {
        try
        {
            Utc(asOfUtc);
            var portfolio = await _db.GetPortfolioAsync(Positive(portfolioId), cancellationToken).ConfigureAwait(false)
                ?? throw new PortfolioResolutionException("PortfolioMissing", "Portfolio was not found.");
            var policy = await _db.GetActivePolicyAsync(portfolioId, cancellationToken).ConfigureAwait(false)
                ?? throw new PortfolioResolutionException("FinancialPolicyMissing", "The Portfolio has no Active financial policy.");
            FundMandateReadModel[] funds;
            if (fundId.HasValue)
            {
                var selected = await _db.GetFundAsync(Positive(fundId.Value), cancellationToken).ConfigureAwait(false)
                    ?? throw new PortfolioResolutionException("FundMissing", "The pinned Fund was not found.");
                funds = [selected];
            }
            else
            {
                // Inspect complete bounded pages before filtering; no asset class is selected here.
                var matching = new List<FundMandateReadModel>();
                var after = 0;
                for (var page = 0; ; page++)
                {
                    if (page == 50) throw new PortfolioResolutionException("FundResolutionLimit", "Fund enumeration exceeded the bounded resolution limit; pin a Fund explicitly.");
                    var rows = await _db.GetFundsByPortfolioAsync(portfolioId, after, 200, cancellationToken).ConfigureAwait(false);
                    matching.AddRange(rows.Where(x => x.TradingYear == tradingYear && string.Equals(x.DecisionHorizon,decisionHorizon,StringComparison.Ordinal)
                        && x.UnderlyingUniverse.Contains(underlyingRoot, StringComparer.OrdinalIgnoreCase)
                        && x.EffectiveFromUtc <= asOfUtc && (x.EffectiveUntilUtc is null || asOfUtc < x.EffectiveUntilUtc)));
                    if (matching.Count > 1) throw new PortfolioResolutionException("FundAmbiguous", "Pin the Fund when multiple effective mandates match.");
                    if (rows.Count < 200) break;
                    var next = rows.Max(x => x.FundId);
                    if (next <= after) throw new PortfolioResolutionException("FundPagingInvalid", "Fund paging made no progress.");
                    after = next;
                }
                funds = [.. matching];
            }
            var fund = funds.SingleOrDefault() ?? throw new PortfolioResolutionException("FundMissing", "No effective Fund matches the root and horizon.");
            if (fund.PortfolioId != portfolioId) throw new PortfolioResolutionException("FundMismatch", "Fund belongs to another Portfolio.");
            var allocation = await _db.GetCurrentAllocationAsync(portfolioId, fund.FundId, cancellationToken).ConfigureAwait(false);
            var envelope = await _db.GetCurrentRiskEnvelopeAsync(portfolioId, fund.FundId, cancellationToken).ConfigureAwait(false);
            // Read at most sixteen matching effective assignments plus an overflow sentinel, before asset filtering.
            var assignments = await _db.GetSelectionAssignmentsAsync(portfolioId, fund.FundId, fund.FundMandateVersion, decisionHorizon, underlyingRoot, asOfUtc, cancellationToken).ConfigureAwait(false);
            return new ServiceOk<PortfolioFundStrategySnapshot>(_resolver.ResolveForSelection(workflowId, workflowRevision, correlationId,
                portfolio, policy, funds, allocation is null ? [] : [allocation], envelope is null ? [] : [envelope],
                assignments, tradingYear, decisionHorizon, underlyingRoot, asOfUtc, fundId));
        }
        catch (PortfolioResolutionException ex)
        {
            return new ServiceFailed<PortfolioFundStrategySnapshot>(ex.ReasonCode.Contains("Ambiguous", StringComparison.Ordinal)
                ? PortfolioErrorCodes.ConfigurationAmbiguous : PortfolioErrorCodes.ConfigurationMissing, $"{ex.ReasonCode}: {ex.Message}");
        }
    }

    public async Task<ServiceResult<PortfolioFundStrategySnapshot>> GetStrategySnapshotAsync(int portfolioId, int tradingYear, string decisionHorizon, string underlyingRoot, string assetType, DateTime asOfUtc, Guid workflowId, long workflowRevision, Guid correlationId, CancellationToken cancellationToken = default)
    {
        try
        {
            var portfolio = await _db.GetPortfolioAsync(Positive(portfolioId), cancellationToken).ConfigureAwait(false) ?? throw new PortfolioResolutionException("PortfolioMissing", "Portfolio was not found.");
            var financialPolicy = await _db.GetActivePolicyAsync(portfolioId, cancellationToken).ConfigureAwait(false) ?? throw new PortfolioResolutionException("FinancialPolicyMissing", "The Portfolio has no projected Active financial policy.");
            var funds = await _db.GetActiveFundsAsync(portfolioId, tradingYear, decisionHorizon, asOfUtc, 2, cancellationToken).ConfigureAwait(false);
            var eligible = funds.Where(x => x.UnderlyingUniverse.Contains(underlyingRoot, StringComparer.OrdinalIgnoreCase) && x.EligibleAssetTypes.Contains(assetType, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (eligible.Length == 0) throw new PortfolioResolutionException("ActiveFundMissing", "No matching active Fund was found.");
            var fund = eligible[0];
            var allocation = await _db.GetCurrentAllocationAsync(portfolioId, fund.FundId, cancellationToken).ConfigureAwait(false);
            var envelope = await _db.GetCurrentRiskEnvelopeAsync(portfolioId, fund.FundId, cancellationToken).ConfigureAwait(false);
            var assignments = await _db.GetAssignmentsAsync(portfolioId, fund.FundId, fund.FundMandateVersion, 200, cancellationToken).ConfigureAwait(false);
            if (catalogQueries is not null)
                foreach (var assignment in assignments.Where(x => x.Enabled))
                {
                    var key = assignment.TradeStrategyFamily?.CatalogDeployment ?? throw new PortfolioResolutionException("LegacyAssignment", "Legacy strategy assignments must be migrated to ConfigurationDb before workflow use.");
                    try { await (TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogPermissionValidation.ValidateDeploymentAsync(catalogQueries, key, true, cancellationToken)).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { throw new PortfolioResolutionException("StrategyDeploymentUnavailable", ex.Message); }
                }
            return new ServiceOk<PortfolioFundStrategySnapshot>(_resolver.Resolve(workflowId, workflowRevision, correlationId, portfolio, financialPolicy, eligible, allocation is null ? [] : [allocation], envelope is null ? [] : [envelope], assignments, tradingYear, decisionHorizon, underlyingRoot, assetType, asOfUtc));
        }
        catch (PortfolioResolutionException ex)
        {
            var code = ex.ReasonCode.Contains("Ambiguous", StringComparison.Ordinal) ? PortfolioErrorCodes.ConfigurationAmbiguous : PortfolioErrorCodes.ConfigurationMissing;
            return new ServiceFailed<PortfolioFundStrategySnapshot>(code, $"{ex.ReasonCode}: {ex.Message}");
        }
    }

    public async Task<ServiceResult<FundOrderProjectionReadModel>> GetOrderAsync(int orderId, CancellationToken cancellationToken = default) =>
        await _db.GetOrderAsync(Positive(orderId), cancellationToken).ConfigureAwait(false) is { } value ? new ServiceOk<FundOrderProjectionReadModel>(value) : NotFound<FundOrderProjectionReadModel>("FundOrder was not found.");

    public async Task<ServiceResult<FundOrderTradeProjectionReadModel>> GetTradeAsync(int tradeId, CancellationToken cancellationToken = default) =>
        await _db.GetTradeAsync(Positive(tradeId), cancellationToken).ConfigureAwait(false) is { } value ? new ServiceOk<FundOrderTradeProjectionReadModel>(value) : NotFound<FundOrderTradeProjectionReadModel>("FundOrderTrade was not found.");

    public async Task<ServiceResult<FundCompositionWorkflowProjectionReadModel[]>> GetCompositionByWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) =>
        new ServiceOk<FundCompositionWorkflowProjectionReadModel[]>([.. await _db.GetCompositionsAsync(workflowId, 200, cancellationToken).ConfigureAwait(false)]);

    public async Task<ServiceResult<PortfolioPage<FundOrderProjectionReadModel>>> GetOrdersAsync(int portfolioId, int fundId, DateOnly orderMonth, int pageSize, string? pageToken = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var before = PortfolioPageToken.DecodeTimestamp(pageToken) ?? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
            var items = await _db.GetOrdersAsync(Positive(portfolioId), Positive(fundId), orderMonth, before, Page(pageSize), cancellationToken).ConfigureAwait(false);
            return new ServiceOk<PortfolioPage<FundOrderProjectionReadModel>>(new() { Items = [.. items], PageSize = pageSize, NextPageToken = items.Count == pageSize ? PortfolioPageToken.EncodeTimestamp(items[^1].CreatedOnUtc) : null });
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException) { return Invalid<PortfolioPage<FundOrderProjectionReadModel>>(ex.Message); }
    }

    public async Task<ServiceResult<PortfolioPage<FundOrderTradeProjectionReadModel>>> GetOrderTradesAsync(int orderId, int pageSize, string? pageToken = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (pageToken is not null) PortfolioPageToken.DecodeInteger(pageToken);
            var items = await _db.GetOrderTradesAsync(Positive(orderId), Page(pageSize), cancellationToken).ConfigureAwait(false);
            return new ServiceOk<PortfolioPage<FundOrderTradeProjectionReadModel>>(new() { Items = [.. items], PageSize = pageSize });
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException) { return Invalid<PortfolioPage<FundOrderTradeProjectionReadModel>>(ex.Message); }
    }

    public async Task<ServiceResult<PortfolioFundStrategyReferenceCombination[]>> GetStrategyReferenceCombinationsAsync(int portfolioId, DateTime asOfUtc, CancellationToken cancellationToken = default)
    {
        Utc(asOfUtc);
        var funds = await _db.GetFundsByPortfolioAsync(Positive(portfolioId), 0, 200, cancellationToken).ConfigureAwait(false);
        var rows = new List<PortfolioFundStrategyReferenceCombination>();
        foreach (var fund in funds.OrderBy(x => x.FundId))
            foreach (var assignment in await _db.GetAssignmentsAsync(portfolioId, fund.FundId, fund.FundMandateVersion, 200, cancellationToken).ConfigureAwait(false))
            {
                var eligible = assignment.TradeStrategyFamily?.CatalogDeployment is not null && fund.OperatingState == FundOperatingState.Active && assignment.IsEffectiveAt(asOfUtc);
                var reason = assignment.TradeStrategyFamily?.CatalogDeployment is null ? "LegacyAssignmentRequiresMigration" : "InactiveOrNotEffective";
                if (eligible)
                {
                    if (catalogQueries is null) { eligible = false; reason = "CatalogValidationUnavailable"; }
                    else try
                        {
                            await (TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogPermissionValidation.ValidateDeploymentAsync(catalogQueries, assignment.TradeStrategyFamily!.CatalogDeployment!, true, cancellationToken)).ConfigureAwait(false);
                            reason = "Eligible";
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException) { eligible = false; reason = "StrategyDeploymentUnavailable"; }
                }
                foreach (var root in assignment.UnderlyingUniverse.Order(StringComparer.Ordinal))
                    rows.Add(new()
                    {
                        PortfolioId = portfolioId,
                        PortfolioVersion = assignment.PortfolioVersion,
                        FundId = fund.FundId,
                        FundMandateVersion = fund.FundMandateVersion,
                        TradingYear = fund.TradingYear,
                        DecisionHorizon = fund.DecisionHorizon,
                        UnderlyingRoot = root,
                        AssetType = assignment.AssetType,
                        TradeFamily = assignment.TradeFamily,
                        TradeStrategyFamily = assignment.TradeStrategyFamily,
                        TradeTemplateId = assignment.TradeTemplateId,
                        TradeTemplateVersion = assignment.TradeTemplateVersion,
                        TradeSelectionHintProfileId = assignment.TradeSelectionHintProfileId,
                        TradeSelectionHintProfileVersion = assignment.TradeSelectionHintProfileVersion,
                        OrderCompositionProfileId = assignment.OrderCompositionProfileId,
                        OrderCompositionProfileVersion = assignment.OrderCompositionProfileVersion,
                        CurrentlyEligible = eligible,
                        ReasonCode = reason,
                    });
            }
        return new ServiceOk<PortfolioFundStrategyReferenceCombination[]>([.. rows]);
    }

    public async Task<ServiceResult<PortfolioFinancialPolicyReadModel>> GetPolicyAsync(int policyId, long? policyVersion = null, CancellationToken cancellationToken = default) =>
        await _db.GetPolicyAsync(Positive(policyId), policyVersion, cancellationToken).ConfigureAwait(false) is { } value
            ? new ServiceOk<PortfolioFinancialPolicyReadModel>(value)
            : NotFound<PortfolioFinancialPolicyReadModel>("Financial policy/version was not found.");

    public async Task<ServiceResult<PortfolioPage<PortfolioFinancialPolicyReadModel>>> GetPoliciesAsync(int portfolioId, int pageSize, CancellationToken cancellationToken = default)
    {
        var items = await _db.GetPoliciesAsync(Positive(portfolioId), Page(pageSize), cancellationToken).ConfigureAwait(false);
        return new ServiceOk<PortfolioPage<PortfolioFinancialPolicyReadModel>>(new() { Items = [.. items], PageSize = pageSize });
    }

    public async Task<ServiceResult<PortfolioFinancialPolicyReadModel>> GetActivePolicyAsync(int portfolioId, CancellationToken cancellationToken = default) =>
        await _db.GetActivePolicyAsync(Positive(portfolioId), cancellationToken).ConfigureAwait(false) is { } value
            ? new ServiceOk<PortfolioFinancialPolicyReadModel>(value)
            : NotFound<PortfolioFinancialPolicyReadModel>("Active financial policy was not found.");

    static ServiceFailed<T> NotFound<T>(string message) => new(PortfolioErrorCodes.NotFound, message);
    static ServiceFailed<T> Invalid<T>(string message) => new(PortfolioErrorCodes.ValidationFailed, message);
    static int Positive(int value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    static long Positive(long value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    static int Page(int value) => value is >= 1 and <= 200 ? value : throw new ArgumentOutOfRangeException(nameof(value), "Page size must be 1..200.");
    static void Utc(DateTime value) { if (value.Kind != DateTimeKind.Utc) throw new ArgumentException("Timestamp must be UTC.",nameof(value)); }
}
