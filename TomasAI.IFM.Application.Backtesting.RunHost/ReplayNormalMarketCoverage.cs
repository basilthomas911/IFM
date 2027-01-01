using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Rejects an incomplete concrete market owner before any normal startup is attempted.</summary>
public static class ReplayNormalMarketCoverage
{
    public static void RequireDataset(HarnessCase data, ReplayEsDataset dataset)
    {
        if (dataset.Version != 2 || dataset.CompanionFutures is not {Count:2})
            throw new ReplayNoCoverageException("VersionTwoNormalUniverseOwner");
        var inputs = new[] {new ReplayCompanionFuture(dataset.OriginalDefinitions,dataset.Definitions,dataset.OriginalWarmup,
            dataset.Warmup,dataset.MarketArchives,dataset.Contract,dataset.ProviderSymbol,dataset.Instrument,dataset.Publisher,dataset.AdditionalWarmup)}
            .Concat(dataset.CompanionFutures).ToArray();
        Require(data, inputs.Select(input=>input.Contract).ToArray());
        foreach (var input in inputs)
        {
            Pinned(input.Contract,HarnessSourceKind.Definitions,input.OriginalDefinitions);
            Pinned(input.Contract,HarnessSourceKind.SeedBars,input.OriginalWarmup);
            foreach(var extra in input.AdditionalWarmup ?? []) Pinned(input.Contract,HarnessSourceKind.SeedBars,extra.Original);
            if(input.MarketArchives.Count==0) throw new ReplayNoCoverageException("AuthoredMarketArchives:"+input.Contract);
            foreach(var archive in input.MarketArchives) Pinned(input.Contract,HarnessSourceKind.MarketEvents,new(archive.Path,archive.Bytes,archive.Sha256));
        }
        void Pinned(string contract,HarnessSourceKind kind,ReplayLocalFile file)
        {
            if (!data.Sources.Any(source=>source.Kind==kind&&source.Sha256==file.Sha256&&source.Bytes==file.Bytes
                &&source.Contracts.Contains(contract,StringComparer.Ordinal)))
                throw new ReplayNoCoverageException("AuthoredOwnerSourceHash:"+contract+":"+kind);
        }
    }
    public static void Require(HarnessCase data, IReadOnlyCollection<string> ownerContracts)
    {
        var required = data.Sources.Where(source => source.Kind == HarnessSourceKind.Definitions)
            .SelectMany(source => source.Contracts).Distinct(StringComparer.Ordinal).ToArray();
        if (required.Length != 3 || required.Count(contract => Contract(contract, "ES")) != 1
            || required.Count(contract => Contract(contract, "VX")) != 2)
            throw new ReplayNoCoverageException("AuthoredNormalEsAndVxDefinitions");
        if (!required.ToHashSet(StringComparer.Ordinal).SetEquals(ownerContracts) || ownerContracts.Count!=3)
            throw new ReplayNoCoverageException("ConcreteNormalEsAndVxMarketOwner");
    }

    static bool Contract(string contract, string root) => contract is { Length: 10 }
        && contract.StartsWith(root, StringComparison.Ordinal) && DateOnly.TryParseExact(contract[2..], "yyyyMMdd", out _);
}
