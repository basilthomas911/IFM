using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Publishes the frozen native ES definition only after its normal
/// rollover assignment is committed. This is reference preparation, not strategy
/// activation. The run store supplies its existing optimistic concurrency fence.</summary>
public interface IReplaySessionPreparation : IReplayClockBinding, IDisposable
{
    Task<FuturesContractV3ReadModel[]> PrepareAsync(DateOnly valueDate, CancellationToken token);
}

public sealed class ReplayEsSessionPreparation : IReplaySessionPreparation
{
    readonly ReplayTimeProvider clock;
    readonly DateOnly date;
    readonly FuturesContractV3ReadModel contract;
    readonly IMarketDataServiceStateStore store;
    readonly IDatabentoContractRegistrationRegistry registrations;
    readonly SemaphoreSlim serial = new(1, 1);
    public TimeProvider BusinessClock => clock;

    public ReplayEsSessionPreparation(ReplayTimeProvider clock, DateOnly date, FuturesContractV3ReadModel contract,
        IMarketDataServiceStateStore store, IDatabentoContractRegistrationRegistry registrations)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.registrations = registrations ?? throw new ArgumentNullException(nameof(registrations));
        ArgumentNullException.ThrowIfNull(contract);
        if (date == default || contract.Symbol != "ES" || contract.ContractId != $"ES{contract.LastTradeDate:yyyyMMdd}"
            || contract.LastTradeDate <= date || contract.LastTradeDate.Month is not (3 or 6 or 9 or 12)
            || contract.Currency != "USD" || contract.MultiplierValue != 50 || contract.Multiplier != "50"
            || contract.TickSize != .25m || contract.Dataset != "GLBX.MDP3" || contract.SchemaVersion < 1
            || string.IsNullOrWhiteSpace(contract.EvidenceId) || contract.DefinitionDigest is not { Length: 64 })
            throw new ReplayNoCoverageException("SessionEsDefinition");
        this.date = date; this.contract = contract;
    }

    public async Task<FuturesContractV3ReadModel[]> PrepareAsync(DateOnly valueDate, CancellationToken token)
    {
        if (valueDate != date) throw new ReplayNoCoverageException("PreparedSessionValueDate");
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var prior = await store.GetAssignmentAsync(DatabentoContractRole.EsQuarterly, token).ConfigureAwait(false);
            var hash = DatabentoContractAuthority.Hash(contract);
            // Reconciliation after a lost acknowledgement reads the committed
            // source identity; it does not append another role revision.
            if (prior is null || prior.ContractId != contract.ContractId || prior.SourceContractHash != hash
                || prior.NextRolloverDate != contract.LastTradeDate)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                prior = await store.UpsertAssignmentAsync(new()
                {
                    ContractRole = DatabentoContractRole.EsQuarterly, RootSymbol = contract.Symbol,
                    ContractId = contract.ContractId, Description = contract.Description, LocalSymbol = contract.LocalSymbol,
                    SecurityType = contract.SecurityType, Currency = contract.Currency, Exchange = contract.Exchange,
                    Multiplier = contract.Multiplier, LastTradeDate = contract.LastTradeDate,
                    NextRolloverDate = contract.LastTradeDate, SourceContractHash = hash, RowVersion = prior?.RowVersion ?? 0,
                    CreatedOnUtc = prior?.CreatedOnUtc ?? now, CreatedBy = prior?.CreatedBy ?? nameof(ReplayEsSessionPreparation),
                    UpdatedOnUtc = now, UpdatedBy = nameof(ReplayEsSessionPreparation)
                }, prior?.RowVersion ?? 0, token).ConfigureAwait(false);
            }
            if (prior.ContractId != contract.ContractId || prior.SourceContractHash != hash || prior.RowVersion <= 0)
                throw new InvalidOperationException("REPLAY.SESSION.ASSIGNMENT_COMMIT_MISMATCH");
            token.ThrowIfCancellationRequested();
            var published = contract with { OnTheRun = true, Rollover = true };
            registrations.ReplaceFuturesRolloverSet("ES", [published]);
            return [published];
        }
        finally { serial.Release(); }
    }

    public void Dispose() => serial.Dispose();
}
