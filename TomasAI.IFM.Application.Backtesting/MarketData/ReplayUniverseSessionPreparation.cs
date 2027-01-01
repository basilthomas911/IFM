using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Runs the ordinary three-role authority against an immutable file-backed catalog and the run's actual state store.</summary>
public sealed class ReplayUniverseSessionPreparation : IReplaySessionPreparation
{
    readonly DatabentoContractAuthority authority;
    readonly FuturesContractV3ReadModel[] contracts;
    readonly DateOnly date;
    readonly Action<FuturesContractV3ReadModel[]>? committed;
    public TimeProvider BusinessClock { get; }
    public ReplayUniverseSessionPreparation(ReplayTimeProvider clock, DateOnly date, IReadOnlyList<FuturesContractV3ReadModel> contracts,
        IMarketDataServiceStateStore store, IDatabentoContractRegistrationRegistry registrations, Action<FuturesContractV3ReadModel[]>? committed = null)
    {
        RequiredFuturesContractSet.EsAndVx.Require(contracts, clock);
        if (contracts.Count != 3 || contracts.Any(contract => contract.LastTradeDate <= date || contract.Currency != "USD"
            || contract.ContractId != $"{contract.Symbol}{contract.LastTradeDate:yyyyMMdd}" || contract.SchemaVersion < 1
            || contract.DefinitionDigest is not { Length: 64 } || string.IsNullOrWhiteSpace(contract.EvidenceId)
            || contract.MultiplierValue is not > 0 || contract.TickSize is not > 0)
            || store is not IMarketDataServiceStore normalStore)
            throw new ReplayNoCoverageException("NormalUniverseReferenceAuthority");
        this.contracts = contracts.ToArray(); this.date = date; BusinessClock = clock;
        this.committed = committed;
        authority = new(normalStore, new FrozenCatalog(this.contracts), registrations, clock);
    }
    public async Task<FuturesContractV3ReadModel[]> PrepareAsync(DateOnly valueDate, CancellationToken token)
    {
        if (valueDate != date) throw new ReplayNoCoverageException("PreparedSessionValueDate");
        var roles = await authority.ReconcileAsync(date, nameof(ReplayUniverseSessionPreparation), token).ConfigureAwait(false);
        var result = roles.Select(role => contracts.Single(contract => contract.ContractId == role.ContractId
            && DatabentoContractAuthority.Hash(contract) == role.SourceContractHash) with {
                OnTheRun = role.ContractRole != DatabentoContractRole.VxSecondMonth, Rollover = true }).ToArray();
        RequiredFuturesContractSet.EsAndVx.Require(result, BusinessClock);
        committed?.Invoke(result);
        return result;
    }
    public void Dispose() => authority.Dispose();
    sealed class FrozenCatalog(FuturesContractV3ReadModel[] contracts) : ICurrentFuturesContractCatalog
    {
        public Task<ICollection<FuturesContractV3ReadModel>> GetFuturesContractsBySymbolAsync(string symbol, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<ICollection<FuturesContractV3ReadModel>>(contracts.Where(contract => contract.Symbol == symbol).ToArray()); }
    }
}
