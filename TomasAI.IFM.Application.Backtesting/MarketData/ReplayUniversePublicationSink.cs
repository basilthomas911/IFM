using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public interface IReplayApplicationPublicationSink : IReplayPublicationSink, IReplayProjectionBoundary, IDisposable
{
    ValueTask DispatchInitializationAsync(LivePublication value, ReplayGeneration generation, ReplayCausalBarrier.Work frame,
        Func<bool> initializationReady, CancellationToken physicalCancellation);
}
public sealed record ReplayUniversePublicationRoute(ReplayContractBinding Contract, ReplayFuturesPublicationSink Publication, IReplayPublicationSink Business);

/// <summary>Routes each frozen native publication to its exact application assembler and optional ES execution sink.</summary>
public sealed class ReplayUniversePublicationSink : IReplayApplicationPublicationSink
{
    readonly Dictionary<(MarketDataLane, uint), ReplayUniversePublicationRoute> routes;
    public ReplayUniversePublicationSink(IReadOnlyList<ReplayUniversePublicationRoute> routes)
    {
        if (routes.Count is < 1 or > 16) throw new ArgumentException("Bounded publication routes required.");
        this.routes = routes.ToDictionary(route => (route.Contract.Lane, route.Contract.Instrument));
    }
    ReplayUniversePublicationRoute Require(LivePublication value) => routes.TryGetValue((value.Source.Lane, value.Source.Instrument), out var route)
        ? route : throw new InvalidDataException("REPLAY.UNIVERSE.PUBLICATION_ROUTE_MISSING");
    public ValueTask DispatchAsync(LivePublication value, ReplayGeneration generation, ReplayCausalBarrier.Work frame, CancellationToken token)
        => Require(value).Business.DispatchAsync(value, generation, frame, token);
    public ValueTask DispatchInitializationAsync(LivePublication value, ReplayGeneration generation, ReplayCausalBarrier.Work frame, Func<bool> ready, CancellationToken token)
        => Require(value).Publication.DispatchInitializationAsync(value, generation, frame, ready, token);
    public bool HasPendingProjection => routes.Values.Any(route => route.Publication.HasPendingProjection);
    public async ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame, CancellationToken token)
    { foreach (var route in routes.Values) await route.Publication.FlushProjectionAsync(frame, token).ConfigureAwait(false); }
    public void Dispose() { foreach (var route in routes.Values) route.Publication.Dispose(); }
}
