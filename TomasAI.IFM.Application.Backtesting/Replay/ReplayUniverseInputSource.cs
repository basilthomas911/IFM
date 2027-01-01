using System.Collections.Frozen;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public interface IReplayMarketInputSource
{
    IReadOnlyDictionary<string, uint> SourceBindings { get; }
    IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadRange(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, TimeSpan originalPhysicalBudget);
}
public sealed record ReplayUniverseInputContract(ReplayContractBinding Contract, IReplayMarketArchiveDecoder Decoder,
    string Dataset, IReadOnlyList<ReplayMbp10Archive> Archives);

/// <summary>Merges original ES/VX source records by the existing availability/priority/source/ordinal contract.</summary>
public sealed class ReplayUniverseInputSource : IReplayMarketInputSource
{
    readonly (ReplayMbp10Archive Archive, ReplayMbp10ArchiveSource Source)[] sources;
    public IReadOnlyDictionary<string, uint> SourceBindings { get; }
    public IReadOnlyDictionary<uint, ReplayContractBinding> ContractsBySource { get; }
    public ReplayUniverseInputSource(IReadOnlyList<ReplayUniverseInputContract> contracts)
    {
        if (contracts.Count is < 1 or > 16) throw new ArgumentException("Bounded universe sources required.");
        // One canonical entry must own every archive of a domain contract. Splitting it into
        // multiple entries would bypass the per-contract contiguous-coverage validation below.
        if(contracts.Select(input=>input.Contract.ContractId).Distinct(StringComparer.Ordinal).Count()!=contracts.Count
            ||contracts.Any(input=>input.Dataset switch {
                "GLBX.MDP3"=>input.Contract.Lane!=MarketDataLane.FuturesGlbx,
                "XCBF.PITCH"=>input.Contract.Lane!=MarketDataLane.FuturesXcbf,
                _=>true }))
            throw new InvalidDataException("REPLAY.UNIVERSE.UNIQUE_FUTURES_SOURCE_AUTHORITY_REQUIRED");
        var entries = new List<(ReplayMbp10Archive, ReplayMbp10ArchiveSource)>();
        var bindings = new Dictionary<string, uint>(StringComparer.Ordinal); var owners = new Dictionary<uint, ReplayContractBinding>();
        foreach (var contract in contracts)
        {
            _ = new ReplayMbp10ArchiveSource(contract.Decoder, contract.Dataset, contract.Contract.Instrument, contract.Contract.Publisher, contract.Archives);
            foreach (var archive in contract.Archives)
            {
                bindings.Add(archive.SourceId, archive.NativeSource); owners.Add(archive.NativeSource, contract.Contract);
                entries.Add((archive, new(contract.Decoder, contract.Dataset, contract.Contract.Instrument, contract.Contract.Publisher, [archive])));
            }
        }
        sources = entries.ToArray(); SourceBindings = bindings.ToFrozenDictionary(StringComparer.Ordinal); ContractsBySource = owners.ToFrozenDictionary();
    }
    public IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadRange(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, TimeSpan originalPhysicalBudget)
        => ReadRangeCore(null,fromInclusive,toExclusive,originalPhysicalBudget);
    public IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadContractRange(string contract,DateTimeOffset fromInclusive,
        DateTimeOffset toExclusive,TimeSpan originalPhysicalBudget)
        => ReadRangeCore(contract,fromInclusive,toExclusive,originalPhysicalBudget);
    IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadRangeCore(string? selectedContract,DateTimeOffset fromInclusive,
        DateTimeOffset toExclusive,TimeSpan originalPhysicalBudget)
    {
        if(selectedContract is not null&&!ContractsBySource.Values.Any(contract=>contract.ContractId==selectedContract))
            throw new InvalidDataException("REPLAY.UNIVERSE.CONTRACT_SOURCE_MISSING");
        if (fromInclusive.Offset != TimeSpan.Zero || toExclusive.Offset != TimeSpan.Zero || fromInclusive >= toExclusive)
            throw new ArgumentException("A bounded UTC universe interval is required.");
        foreach (var contract in ContractsBySource.Values.Distinct().Where(contract=>selectedContract is null||contract.ContractId==selectedContract))
        {
            var coverage = sources.Where(entry => ContractsBySource[entry.Archive.NativeSource] == contract).Select(entry => entry.Archive).ToArray();
            if (fromInclusive < coverage.Min(a => a.CoverageStartUtc) || toExclusive > coverage.Max(a => a.CoverageExclusiveEndUtc))
                throw new InvalidDataException("REPLAY.UNIVERSE.SOURCE_COVERAGE_MISSING:" + contract.ContractId);
        }
        var streams = sources.Where(entry => entry.Archive.CoverageStartUtc < toExclusive && entry.Archive.CoverageExclusiveEndUtc > fromInclusive
            &&(selectedContract is null||ContractsBySource[entry.Archive.NativeSource].ContractId==selectedContract))
            .ToDictionary(entry => entry.Archive.SourceId, entry => entry.Source.ReadRange(
                fromInclusive > entry.Archive.CoverageStartUtc ? fromInclusive : entry.Archive.CoverageStartUtc,
                toExclusive < entry.Archive.CoverageExclusiveEndUtc ? toExclusive : entry.Archive.CoverageExclusiveEndUtc, originalPhysicalBudget), StringComparer.Ordinal);
        return ReplayInputMerge.MergeAsync(streams, 64);
    }
}
