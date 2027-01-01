using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.MarketData.Rust.Host;

/// <summary>Cold-path workload admission before any disabled provider work is accepted.</summary>
public sealed class NativeWorkloadScope(TradingWorkloadPolicy policy)
{
    public TradingWorkloadPolicy Policy { get; } = policy;
    public bool OptionsEnabled => !Policy.IsEsOnly;
    public bool IncludesRoot(string root) => !Policy.IsEsOnly || StringComparer.OrdinalIgnoreCase.Equals(root, "ES");
    public bool IncludesDataset(string role,string dataset) => !Policy.IsEsOnly || role == "Futures" && dataset == "GLBX.MDP3";
    public void RequireBroadDefinitions()
    {
        if(Policy.IsEsOnly)throw new InvalidOperationException("WORKLOAD.DISABLED: Broad instrument-definition discovery is disabled; ES rollover owns exact current-contract discovery.");
    }
    public void RequireOptions()
    {
        if(!OptionsEnabled) throw new InvalidOperationException("WORKLOAD.DISABLED: Options are disabled by the ES-only workload.");
    }
    public void RequireRoot(string root)
    {
        if(!IncludesRoot(root)) throw new InvalidOperationException("WORKLOAD.DISABLED: Only ES futures are enabled by the ES-only workload.");
    }
    public void RequireContract(string contract)
    {
        if(!Policy.IsEsOnly)return;
        try{RequireRoot(new FuturesContractIdParser(contract).Symbol);}
        catch(Exception error)when(error is ArgumentException || error is InvalidOperationException && !error.Message.StartsWith("WORKLOAD.",StringComparison.Ordinal))
        {throw new InvalidOperationException("WORKLOAD.DISABLED: A canonical ES outright contract is required by the ES-only workload.",error);}
    }
    public void RequireDataset(string role,string dataset)
    {
        if(!IncludesDataset(role,dataset)) throw new InvalidOperationException("WORKLOAD.DISABLED: The requested dataset owner is disabled by the ES-only workload.");
    }
    public void RequireDemands(NativeOwnedFuturesDemand[] demands)
    {
        if(!Policy.IsEsOnly) return;
        if(demands.Length != 1 || demands[0].Lane != MarketDataLane.FuturesGlbx || demands[0].Roots.Length != 1
            || demands[0].Roots[0].Symbol != "ES" || demands[0].Roots[0].Count != 1)
            throw new InvalidOperationException("WORKLOAD.ES_ONLY_DEMAND: Exactly one current ES outright is required.");
    }
    public NativeOwnedFuturesDemand[] CreateDemands(IEnumerable<DatabentoContractRegistration> registrations,
        DatabentoMarketDataRuntimeOptions options,Func<MarketDataLane,NativeOwnerGateway> gateway)
        => registrations.Where(row=>row.AssetTypeId==TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures
                && IncludesRoot(row.RootSymbol??string.Empty))
            .GroupBy(row=>row.Dataset??options.FeedOptions.Dataset,StringComparer.Ordinal)
            .Select(dataset=>
            {
                var lane=dataset.Key switch{"GLBX.MDP3"=>MarketDataLane.FuturesGlbx,"XCBF.PITCH"=>MarketDataLane.FuturesXcbf,
                    _=>throw new InvalidOperationException("Unsupported native futures dataset: "+dataset.Key)};
                var roots=dataset.GroupBy(row=>row.RootSymbol,StringComparer.Ordinal).Select(root=>
                {
                    if(string.IsNullOrWhiteSpace(root.Key))throw new InvalidDataException("A native configured future requires its explicit root symbol.");
                    return new NativeOwnerFuturesRoot(root.Key,checked((uint)root.Count()),options.FuturesContractCurrencyFallbacks.GetValueOrDefault(root.Key),root.Key=="ES");
                }).ToArray();
                return new NativeOwnedFuturesDemand(lane,gateway(lane),roots);
            }).ToArray();
    public NativeWorkloadStartupPlan CreateStartupPlan(NativeOwnedFuturesDemand[] demands)
    {
        var snapshot=demands.Select(demand=>demand with{Roots=demand.Roots.ToArray()}).ToArray();
        RequireDemands(snapshot);
        return new(OptionsEnabled,snapshot);
    }
    public void RequireHistorical(MarketDataHistoricalRequest request)
    {
        if(!Policy.IsEsOnly) return;
        if(request.Series.Length==0)throw new InvalidOperationException("WORKLOAD.DISABLED: An explicit ES historical series is required.");
        foreach(var series in request.Series)
        {
            if(series.ContractId.Length > 0) RequireContract(series.ContractId);
            var identity=series.SeriesIdentity;
            if(identity.Kind==MarketSeriesIdentityKind.Contract) RequireContract(identity.ContractId);
            else if(identity.Kind==MarketSeriesIdentityKind.FuturesContinuation && identity.FuturesSeriesId is {} future) RequireRoot(future.RootSymbol);
            else throw new InvalidOperationException("WORKLOAD.DISABLED: Only ES futures history is enabled by the ES-only workload.");
        }
    }
    public MarketDataBackendStatus Project(MarketDataBackendStatus status)
    {
        if(!Policy.IsEsOnly) return status;
        return status with{Datasets=status.Datasets.Select(row=>
        {
            if(IncludesDataset(row.Role,row.Dataset)) return row;
            // Never make an accidentally active excluded provider look disabled.
            if(row.Running) throw new InvalidOperationException("WORKLOAD.EXCLUDED_OWNER_RUNNING: A disabled dataset owner is active.");
            return row with{Running=false,Healthy=true,Lifecycle="Disabled",Error=null};
        }).ToArray(),EnabledOptionTrades=[]};
    }
}

/// <summary>The startup sequence used by the real Host; fixture callbacks can prove exclusions without provider connections.</summary>
public sealed record NativeWorkloadStartupPlan(bool ConfigureOptionsBackground,NativeOwnedFuturesDemand[] Futures)
{
    public async Task ActivateAsync(Func<Task> reset,Action configureOptions,Func<NativeOwnedFuturesDemand[],Task> startFutures)
    {
        await reset().ConfigureAwait(false);
        if(ConfigureOptionsBackground)configureOptions();
        await startFutures(Futures).ConfigureAwait(false);
    }
}
