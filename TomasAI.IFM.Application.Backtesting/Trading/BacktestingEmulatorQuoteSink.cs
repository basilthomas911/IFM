using System.Buffers.Binary;
using System.Globalization;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Trading;

/// <summary>Forwards only the frozen ES native book into its exact run ledger.
/// Invalid books withdraw prior liquidity. Real broker observation delivery must
/// retain its own causal tickets; a quote match alone does not certify that work.</summary>
public sealed class BacktestingEmulatorQuoteSink : IReplayPublicationSink
{
    readonly BacktestingEmulatorClock clock;
    readonly ReplayCausalBarrier barrier;
    readonly EmulatorLedger ledger;
    readonly ReplayContractBinding binding;
    readonly DateOnly valueDate;
    readonly IReplayPublicationSink next;
    readonly ulong low, high;

    public BacktestingEmulatorQuoteSink(BacktestingEmulatorClock clock, ReplayCausalBarrier barrier, EmulatorLedger ledger,
        ReplayContractBinding binding, DateOnly valueDate, IReplayPublicationSink next)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        this.binding = binding ?? throw new ArgumentNullException(nameof(binding));
        this.next = next ?? throw new ArgumentNullException(nameof(next));
        if (barrier.Identity != clock.ReplayClock.Identity || valueDate == default || binding.Instrument == 0 || binding.Publisher == 0 ||
            binding.Lane != MarketDataLane.FuturesGlbx || binding.ContractId is not { Length: 10 } ||
            !binding.ContractId.StartsWith("ES", StringComparison.Ordinal) ||
            !DateOnly.TryParseExact(binding.ContractId.AsSpan(2), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new ArgumentException("A frozen ES futures replay binding is required.", nameof(binding));
        ledger.VerifyBacktestingClock(clock); this.valueDate = valueDate;
        Span<byte> bytes = stackalloc byte[16]; clock.ReplayClock.WorkerGenerationId.TryWriteBytes(bytes);
        low = BinaryPrimitives.ReadUInt64LittleEndian(bytes); high = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
    }

    public async ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        physicalCancellation.ThrowIfCancellationRequested(); frame.RequireOwner(barrier);
        if (generation != clock.ReplayClock.Identity || clock.ReplayClock.ReplayFrameId != frame.FrameId ||
            publication.Size != 656 || publication.Reserved != 0 || publication.Source.Size != 128 ||
            publication.Source.GenerationLow != low || publication.Source.GenerationHigh != high ||
            publication.Source.Kind is not (1 or 2)) throw new InvalidDataException("REPLAY.EMULATOR_QUOTE_IDENTITY_MISMATCH");
        if (publication.Source.Kind == 1 && publication.Source.Lane == binding.Lane && publication.Source.Instrument == binding.Instrument)
        {
            if (!publication.TryGetMarketPrice(binding.ContractId, AssetTypeId.Futures, out var market) ||
                market.PublisherId != binding.Publisher || market.ValueDate != valueDate ||
                !publication.TryGetLastQuote(binding.ContractId, valueDate, out var quote))
                throw new InvalidDataException("REPLAY.EMULATOR_QUOTE_SOURCE_MISMATCH");
            var source = string.Create(CultureInfo.InvariantCulture,
                $"{clock.IsolationScope}/Databento/GLBX.MDP3/{binding.Publisher}/{binding.Instrument}/replay/{frame.FrameId:N}/{quote.SourceSequence}");
            if (quote.BidPrice is { } bid && quote.AskPrice is { } ask && bid > 0 && ask >= bid && quote.BidSize > 0 && quote.AskSize > 0)
                ledger.PublishBacktestingQuote(clock, new(binding.ContractId, bid, ask,
                    checked((int)quote.BidSize), checked((int)quote.AskSize), quote.EventTimestamp.UtcDateTime,
                    generation.Generation, frame.FrameSequence, source));
            else ledger.WithdrawBacktestingQuote(clock, binding.ContractId, quote.EventTimestamp.UtcDateTime, generation.Generation, frame.FrameSequence, source);
        }
        await next.DispatchAsync(publication, generation, frame, physicalCancellation).ConfigureAwait(false);
    }
}
