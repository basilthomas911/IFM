using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.MarketData.Databento.Resiliency;

/// <summary>Reconciles workload-selected PostgreSQL roles from the read-only source catalog.</summary>
public sealed class DatabentoContractAuthority(
    IMarketDataServiceStore store,
    ICurrentFuturesContractCatalog sourceCatalog,
    IDatabentoContractRegistrationRegistry registrations,
    TimeProvider timeProvider,
    ICurrentFuturesContractDiscovery? discovery = null,
    TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null) : IDatabentoContractAuthority, IDisposable
{
    readonly SemaphoreSlim _reconcileGate = new(1, 1);

    public async Task<IReadOnlyList<FuturesRolloverContractAssignment>> ReconcileAsync(
        DateOnly valueDate, string changedBy, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(valueDate, default);
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);
        await _reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await ReconcileCoreAsync(valueDate, changedBy, cancellationToken).ConfigureAwait(false); }
        finally { _reconcileGate.Release(); }
    }

    async Task<IReadOnlyList<FuturesRolloverContractAssignment>> ReconcileCoreAsync(
        DateOnly valueDate, string changedBy, CancellationToken cancellationToken)
    {
        var persisted = await store.ListAssignmentsAsync(cancellationToken).ConfigureAwait(false);
        if (workload?.IsEsOnly == true)
            return await ReconcileEsOnlyAsync(persisted, valueDate, changedBy, cancellationToken).ConfigureAwait(false);
        if (CanReuse(persisted, valueDate))
        {
            var storedEs = await sourceCatalog.GetFuturesContractsBySymbolAsync("ES", cancellationToken).ConfigureAwait(false);
            var storedVx = await sourceCatalog.GetFuturesContractsBySymbolAsync("VX", cancellationToken).ConfigureAwait(false);
            var sources = storedEs.Concat(storedVx).ToArray();
            var refreshed = await RefreshSourceMetadataAsync(persisted, sources, changedBy, cancellationToken).ConfigureAwait(false);
            PublishRegistrations(refreshed, sources);
            return refreshed;
        }

        var esSources = Eligible(await sourceCatalog.GetFuturesContractsBySymbolAsync("ES", cancellationToken).ConfigureAwait(false), valueDate)
            .Where(value => value.LastTradeDate.Month is 3 or 6 or 9 or 12).ToArray();
        var vxSources = Eligible(await sourceCatalog.GetFuturesContractsBySymbolAsync("VX", cancellationToken).ConfigureAwait(false), valueDate);
        if (vxSources.Length < 2 && discovery is not null)
        {
            await discovery.EnsureEligibleAsync("VX", valueDate, 2, cancellationToken).ConfigureAwait(false);
            vxSources = Eligible(await sourceCatalog.GetFuturesContractsBySymbolAsync("VX", cancellationToken).ConfigureAwait(false), valueDate);
        }
        if (esSources.Length == 0 || vxSources.Length < 2)
            throw new InvalidOperationException("The source catalog must contain one eligible ES and two ordered VX contracts.");

        var existing = persisted.ToDictionary(value => value.ContractRole);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var es = Copy(DatabentoContractRole.EsQuarterly, esSources[0], existing, now, changedBy);
        var front = Copy(DatabentoContractRole.VxFrontMonth, vxSources[0], existing, now, changedBy);
        var second = Copy(DatabentoContractRole.VxSecondMonth, vxSources[1], existing, now, changedBy);

        if (!Equivalent(existing.GetValueOrDefault(DatabentoContractRole.EsQuarterly), es))
            es = await store.UpsertAssignmentAsync(es,
                existing.GetValueOrDefault(DatabentoContractRole.EsQuarterly)?.RowVersion ?? 0, cancellationToken).ConfigureAwait(false);
        else es = existing[DatabentoContractRole.EsQuarterly];

        if (!Equivalent(existing.GetValueOrDefault(DatabentoContractRole.VxFrontMonth), front)
            || !Equivalent(existing.GetValueOrDefault(DatabentoContractRole.VxSecondMonth), second))
        {
            var pair = await store.ReplaceVxAssignmentsAsync(front, second,
                existing.GetValueOrDefault(DatabentoContractRole.VxFrontMonth)?.RowVersion ?? 0,
                existing.GetValueOrDefault(DatabentoContractRole.VxSecondMonth)?.RowVersion ?? 0,
                cancellationToken).ConfigureAwait(false);
            front = pair.Single(value => value.ContractRole == DatabentoContractRole.VxFrontMonth);
            second = pair.Single(value => value.ContractRole == DatabentoContractRole.VxSecondMonth);
        }
        else
        {
            front = existing[DatabentoContractRole.VxFrontMonth];
            second = existing[DatabentoContractRole.VxSecondMonth];
        }

        FuturesRolloverContractAssignment[] reconciled = [es, front, second];
        PublishRegistrations(reconciled, esSources.Concat(vxSources));
        return reconciled;
    }

    async Task<IReadOnlyList<FuturesRolloverContractAssignment>> ReconcileEsOnlyAsync(
        IReadOnlyList<FuturesRolloverContractAssignment> persisted, DateOnly date, string changedBy, CancellationToken token)
    {
        // VX assignments remain stored for a later full workload, but neither their
        // expiry nor their provider metadata may trigger ES-only discovery.
        var prior = persisted.SingleOrDefault(value => value.ContractRole == DatabentoContractRole.EsQuarterly);
        var sources = (await sourceCatalog.GetFuturesContractsBySymbolAsync("ES", token).ConfigureAwait(false)).ToArray();
        var reusable = prior is { RootSymbol: "ES" }
            && prior.NextRolloverDate > date && prior.LastTradeDate > date
            && !string.IsNullOrWhiteSpace(prior.ContractId) && !string.IsNullOrWhiteSpace(prior.LocalSymbol);
        FuturesContractV3ReadModel? source = reusable
            ? sources.SingleOrDefault(value => value.ContractId == prior!.ContractId && value.IsValid
                && HasConsistentProviderIdentity(value) && value.LastTradeDate == prior.LastTradeDate
                && value.LocalSymbol == prior.LocalSymbol)
            : Eligible(sources, date).FirstOrDefault(value => value.LastTradeDate.Month is 3 or 6 or 9 or 12);
        if (!reusable && source is null && discovery is not null)
        {
            await discovery.EnsureEligibleAsync("ES", date, 1, token).ConfigureAwait(false);
            sources = (await sourceCatalog.GetFuturesContractsBySymbolAsync("ES", token).ConfigureAwait(false)).ToArray();
            source = Eligible(sources, date).FirstOrDefault(value => value.LastTradeDate.Month is 3 or 6 or 9 or 12);
        }
        if (!reusable && source is null)
            throw new InvalidOperationException("The ES-only source catalog must contain one eligible quarterly ES contract.");
        var existing = persisted.ToDictionary(value => value.ContractRole);
        var next = source is not null
            ? Copy(DatabentoContractRole.EsQuarterly, source, existing, timeProvider.GetUtcNow().UtcDateTime, changedBy)
            : prior!;
        if (reusable) next = next with { NextRolloverDate = prior!.NextRolloverDate };
        if (!Equivalent(prior, next))
            next = await store.UpsertAssignmentAsync(next, prior?.RowVersion ?? 0, token).ConfigureAwait(false);
        else next = prior!;
        var restored = source is not null && Hash(source) == next.SourceContractHash
            ? source with { OnTheRun = true, Rollover = true } : ToContract(next, true);
        registrations.ReplaceFuturesRolloverSet("ES", [restored]);
        return [next];
    }

    /// <summary>Releases the cold-path reconciliation gate.</summary>
    public void Dispose()
    {
        _reconcileGate.Dispose();
        GC.SuppressFinalize(this);
    }

    static bool CanReuse(IReadOnlyList<FuturesRolloverContractAssignment> assignments, DateOnly valueDate)
        => assignments.Count == 3
            && assignments.Select(value => value.ContractRole).Distinct().Count() == 3
            && assignments.All(value => value.NextRolloverDate > valueDate
                && value.LastTradeDate > valueDate
                && !string.IsNullOrWhiteSpace(value.ContractId)
                && !string.IsNullOrWhiteSpace(value.LocalSymbol))
            && string.Equals(assignments.Single(value => value.ContractRole == DatabentoContractRole.EsQuarterly).RootSymbol,"ES",StringComparison.Ordinal)
            && assignments.Where(value => value.ContractRole is DatabentoContractRole.VxFrontMonth
                    or DatabentoContractRole.VxSecondMonth)
                .All(value => string.Equals(value.RootSymbol,"VX",StringComparison.Ordinal));

    async Task<IReadOnlyList<FuturesRolloverContractAssignment>> RefreshSourceMetadataAsync(
        IReadOnlyList<FuturesRolloverContractAssignment> assignments, FuturesContractV3ReadModel[] sources,
        string changedBy, CancellationToken token)
    {
        var existing = assignments.ToDictionary(value => value.ContractRole);
        var refreshed = new Dictionary<DatabentoContractRole, FuturesRolloverContractAssignment>(existing);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var assignment in assignments)
        {
            var matches = sources.Where(source => source.ContractId == assignment.ContractId
                && source.Symbol == assignment.RootSymbol && source.LastTradeDate == assignment.LastTradeDate
                && source.LocalSymbol == assignment.LocalSymbol && source.IsValid && HasConsistentProviderIdentity(source)).ToArray();
            if (matches.Length == 1 && Hash(matches[0]) != assignment.SourceContractHash)
                refreshed[assignment.ContractRole] = Copy(assignment.ContractRole, matches[0], existing, now, changedBy)
                    with { NextRolloverDate = assignment.NextRolloverDate };
        }
        var es = refreshed[DatabentoContractRole.EsQuarterly];
        var front = refreshed[DatabentoContractRole.VxFrontMonth];
        var second = refreshed[DatabentoContractRole.VxSecondMonth];
        if (!Equivalent(existing[es.ContractRole], es))
            es = await store.UpsertAssignmentAsync(es, existing[es.ContractRole].RowVersion, token).ConfigureAwait(false);
        if (!Equivalent(existing[front.ContractRole], front) || !Equivalent(existing[second.ContractRole], second))
        {
            var pair = await store.ReplaceVxAssignmentsAsync(front, second, existing[front.ContractRole].RowVersion,
                existing[second.ContractRole].RowVersion, token).ConfigureAwait(false);
            front = pair.Single(value => value.ContractRole == DatabentoContractRole.VxFrontMonth);
            second = pair.Single(value => value.ContractRole == DatabentoContractRole.VxSecondMonth);
        }
        return [es, front, second];
    }

    void PublishRegistrations(IReadOnlyCollection<FuturesRolloverContractAssignment> assignments,
        IEnumerable<FuturesContractV3ReadModel> sourceContracts)
    {
        var es = assignments.Single(value => value.ContractRole == DatabentoContractRole.EsQuarterly);
        var front = assignments.Single(value => value.ContractRole == DatabentoContractRole.VxFrontMonth);
        var second = assignments.Single(value => value.ContractRole == DatabentoContractRole.VxSecondMonth);
        var sources = sourceContracts.ToArray();
        registrations.ReplaceFuturesRolloverSet("ES", [Restore(es, true)]);
        registrations.ReplaceFuturesRolloverSet("VX", [Restore(front, true), Restore(second, false)]);

        FuturesContractV3ReadModel Restore(FuturesRolloverContractAssignment assignment, bool onTheRun)
        {
            // The compact role row does not contain provider provenance, tick size
            // or last-trading time. Restore the exact committed source payload on
            // both cold startup and rollover, without manufacturing those facts.
            var matches = sources.Where(source => source.ContractId == assignment.ContractId
                && source.Symbol == assignment.RootSymbol && source.LastTradeDate == assignment.LastTradeDate
                && Hash(source) == assignment.SourceContractHash).ToArray();
            return matches.Length == 1 ? matches[0] with { OnTheRun = onTheRun, Rollover = true }
                : ToContract(assignment, onTheRun);
        }
    }

    static FuturesContractV3ReadModel ToContract(FuturesRolloverContractAssignment value, bool onTheRun)
        => new(value.ContractId, value.Description, value.RootSymbol, value.LocalSymbol,
            value.SecurityType, value.Currency, value.Exchange, value.Multiplier,
            value.LastTradeDate, onTheRun, true);

    internal static FuturesContractV3ReadModel[] Eligible(IEnumerable<FuturesContractV3ReadModel> values, DateOnly valueDate)
        => [.. values.Where(value => value.IsValid
                && value.LastTradeDate > valueDate
                && HasConsistentProviderIdentity(value))
            .OrderBy(value => value.LastTradeDate).ThenBy(value => value.ContractId, StringComparer.Ordinal)];

    static bool HasConsistentProviderIdentity(FuturesContractV3ReadModel contract)
    {
        try
        {
            var identity = new FuturesContractIdParser(contract.ContractId);
            return string.Equals(identity.Symbol, contract.Symbol, StringComparison.Ordinal)
                && identity.MaturityDate == contract.LastTradeDate
                && contract.LocalSymbol.StartsWith(contract.Symbol, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static FuturesRolloverContractAssignment Copy(DatabentoContractRole role, FuturesContractV3ReadModel source,
        IReadOnlyDictionary<DatabentoContractRole, FuturesRolloverContractAssignment> existing,
        DateTime now, string changedBy)
    {
        var prior = existing.GetValueOrDefault(role);
        return new()
        {
            ContractRole = role,
            RootSymbol = source.Symbol,
            ContractId = source.ContractId,
            Description = source.Description,
            LocalSymbol = source.LocalSymbol,
            SecurityType = source.SecurityType,
            Currency = source.Currency,
            Exchange = source.Exchange,
            Multiplier = source.Multiplier,
            LastTradeDate = source.LastTradeDate,
            NextRolloverDate = source.LastTradeDate,
            SourceContractHash = Hash(source),
            RowVersion = prior?.RowVersion ?? 0,
            CreatedOnUtc = prior?.CreatedOnUtc ?? now,
            CreatedBy = prior?.CreatedBy ?? changedBy,
            UpdatedOnUtc = now,
            UpdatedBy = changedBy
        };
    }

    static bool Equivalent(FuturesRolloverContractAssignment? left, FuturesRolloverContractAssignment right)
        => left is not null && string.Equals(left.ContractId,right.ContractId,StringComparison.Ordinal)
            && string.Equals(left.SourceContractHash,right.SourceContractHash,StringComparison.Ordinal) && left.NextRolloverDate == right.NextRolloverDate;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1308", Justification = "Lowercase digest text is a persisted content identity, not a case-insensitive comparison key.")]
    public static string Hash(FuturesContractV3ReadModel source)
        
    {
        ArgumentNullException.ThrowIfNull(source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f",
            source.ContractId, source.Description, source.Symbol, source.LocalSymbol, source.SecurityType,
            source.Currency, source.Exchange, source.Multiplier, source.LastTradeDate)))).ToLowerInvariant();
    }
}
