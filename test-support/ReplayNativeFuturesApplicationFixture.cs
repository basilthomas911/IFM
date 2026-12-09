using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace TomasAI.IFM.TestSupport;

/// <summary>Explicitly synthetic native book fixture, never historical trading proof.</summary>
internal sealed class ReplayNativeFuturesApplicationFixture : IAsyncDisposable
    {
    internal static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
    internal static readonly DateOnly Date = new(2026, 11, 4);
    static readonly ulong Ns = (ulong)(Start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    static string Definition(int quantity = 50) => JsonSerializer.Serialize(new {
        hd = new { rtype = 19, publisher_id = 1, instrument_id = 42, ts_event = (Ns - 100).ToString() },
        ts_recv = (Ns - 100).ToString(), raw_symbol = "ESZ6", asset = "ES", instrument_class = "F",
        security_update_action = "A", underlying_id = 0, currency = "USD", exchange = "XCME", unit_of_measure = "IPNT",
        min_price_increment = "250000000", min_price_increment_amount = "125000000", display_factor = "10000000",
        unit_of_measure_qty = ((long)quantity * 1_000_000_000).ToString(), expiration = "1797604200000000000",
        contract_multiplier = int.MaxValue, security_type = "FUT" });
    sealed class EndSink : IReplayPublicationSink
    {
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
            ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation) => ValueTask.CompletedTask;
    }

        internal readonly ReplayTimeProvider Clock = new(Start, new(Guid.NewGuid(), 1));
        internal readonly NativeMarketDataRuntime Parser;
        internal readonly NativeReplayEpoch Epoch;
        internal readonly ReplayMarketState Market;
        internal readonly ReplayCausalBarrier Barrier;
        internal NativeContractCatalog Catalog = null!;
        long sequence;
        internal ReplayNativeFuturesApplicationFixture()
        {
            var path = Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
            Parser = new(path);
            Epoch = new(path, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), Clock.WorkerGenerationId, Date, Start);
            Epoch.Register(42, 1, "ES20261218", 250_000_000, true); Epoch.RegisterSource(1, [42]); Epoch.CompleteWarmup(42);
            Barrier = new(Clock.Identity);
            Market = new(Clock, Barrier, Date, [new("ES20261218", 42, 1, MarketDataLane.FuturesGlbx)], new EndSink());
        }
        internal async Task PrepareAsync(int quantity = 50)
        {
            Parser.ConfigureCatalog(64, 1_048_576);
            await Parser.HydrateCatalogAsync(Lines());
            Catalog = new(Parser, new() { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                Contracts = [new DatabentoContractRegistration { DomainContractId = "ES20261218", ProviderContractName = "ESZ6",
                    AssetTypeId = AssetTypeId.Futures, Dataset = "GLBX.MDP3", OnTheRun = true }] }, Clock);
            async IAsyncEnumerable<CatalogSourceLine> Lines() { yield return new("GLBX.MDP3", Definition(quantity)); await Task.CompletedTask; }
        }
        internal async Task PublishAsync(bool invalid = false)
        {
            var root = Barrier.BeginFrame(Clock.Identity, ++sequence);
            using var scope = Clock.EnterReplayFrame(Clock.Identity.RunId, Clock.WorkerGenerationId, root.FrameId);
            var frame = new ReplayMarketFrame { Source = 1, Ordinal = (ulong)sequence, Sequence = (ulong)sequence,
                AvailableNs = (long)Ns, EventNs = (long)Ns, ReceiveNs = (long)Ns, Instrument = 42, Publisher = 1,
                ProviderSequence = (uint)sequence, Schema = 2, Presence = 3, Bid = 7_399_750_000_000,
                Ask = invalid ? 0 : 7_400_000_000_000, AskSize = invalid ? 0u : 5u, BidSize = 5,
                QuoteFlags = invalid ? (byte)4 : (byte)0, Price = 7_400_000_000_000, TradeSize = 1, Action = (byte)'T' };
            var result = Epoch.Apply(frame);
            if (result.Count > 0) await Market.DispatchAsync(result.First, Clock.Identity, root, CancellationToken.None);
            if (result.Count > 1) await Market.DispatchAsync(result.Second, Clock.Identity, root, CancellationToken.None);
            root.CompleteAfterDurableEffectsRegistered(); Epoch.Acknowledge((ulong)sequence);
        }
        public async ValueTask DisposeAsync() { Market.Dispose(); Epoch.Dispose(); await Parser.DisposeAsync(); }
    }

