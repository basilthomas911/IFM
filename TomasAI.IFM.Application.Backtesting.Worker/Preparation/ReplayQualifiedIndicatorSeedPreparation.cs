using MessagePack;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Shared;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Stages authenticated original seed observations into the ordinary qualified store.
/// Normal startup readers and indicator actors retain their validation and calculation ownership.</summary>
public sealed class ReplayQualifiedIndicatorSeedPreparation(Func<ReplaySeedHostServices> source, IMarketDataApi market,
    IMarketDataDbContext database, ReplayTimeProvider clock, ReplayCausalBarrier barrier, string contractId, DateTimeOffset? seedAsOfUtc = null, string? availabilityContract = null) : IApplicationStartupPreparation
{
    public static IReadOnlyList<TimeFrameType> Frames { get; } = Array.AsReadOnly(new[] { TimeFrameType.FifteenSeconds, TimeFrameType.OneMinute,
        TimeFrameType.FiveMinutes, TimeFrameType.FifteenMinutes, TimeFrameType.OneHour, TimeFrameType.FourHours, TimeFrameType.Daily });
    public object? Receipt { get; private set; }
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("REPLAY.QUALIFIED_SEED.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var cut = clock.GetUtcNow();
        var snapshot = seedAsOfUtc ?? cut;
        if (snapshot.Offset != TimeSpan.Zero || snapshot > cut
            || seedAsOfUtc.HasValue && availabilityContract != "ControlledBarIntervalEnd.v1")
            throw new InvalidDataException("REPLAY.QUALIFIED_SEED.SNAPSHOT_AVAILABILITY_REQUIRED");
        var contract = await market.GetFuturesContractAsync(contractId).WaitAsync(token).ConfigureAwait(false);
        if (contract is not { Symbol: "ES", Dataset: "GLBX.MDP3", SchemaVersion: >= 1, DefinitionDigest.Length: 64, LocalSymbol.Length: > 0 }
            || contract.ContractId != contractId || contract.DefinitionTimestampUtc is not { } defined || defined > cut)
            throw new InvalidDataException("REPLAY.QUALIFIED_SEED.GENUINE_SOURCE_REQUIRED");
        var version = DatabentoIndicatorSeedSourceVersion.Create(contract.LocalSymbol, contract.Dataset);
        var series = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
        var prepared = Frames.Select(timeFrame => source().ReadPreparedIndicatorSeedsAt(contractId, timeFrame, snapshot)
            .Select(bar => bar with { MarketSeriesIdentity = series,
                ObservationId = FuturesTradeSessionBarId.Create(series, timeFrame, bar.IntervalEndUtc, bar.LastSourceSequence) }).ToArray()).ToArray();
        // An earlier authored snapshot must cover the exact windows the unchanged current-clock reader asks for.
        // Recalculate through the ordinary source owner for comparison; never rewrite calculated-at metadata.
        for (var index = 0; index < Frames.Count; index++)
        {
            var expected = source().ReadPreparedIndicatorSeedsAt(contractId, Frames[index], cut);
            if (prepared[index].Length != 48 || !prepared[index].Select(bar => (bar.IntervalStartUtc, bar.IntervalEndUtc))
                .SequenceEqual(expected.Select(bar => (bar.IntervalStartUtc, bar.IntervalEndUtc)))
                || prepared[index].Any(bar => bar.CalculatedAtUtc != snapshot || !bar.IsComplete || !bar.IsValid || bar.IntervalEndUtc > snapshot))
                throw new InvalidDataException("REPLAY.QUALIFIED_SEED.SNAPSHOT_WINDOW_MISMATCH");
        }
        foreach (var bars in prepared)
        foreach (var group in bars.GroupBy(bar => bar.ValueDate))
        {
            var batch = group.ToArray();
            IndicatorSeedRequestQualification.RequireBatch(version, batch);
            await database.StoreQualifiedIndicatorSeedBarsAsync(version, batch, token).ConfigureAwait(false);
            var retained = await database.GetQualifiedIndicatorSeedBarsAsync(contractId, batch[0].TimeFrame, group.Key,
                batch.Select(bar => bar.IntervalEndUtc).ToArray(), version, token, series).ConfigureAwait(false);
            if (!MessagePackSerializer.Serialize(batch.OrderBy(bar => bar.IntervalEndUtc).ToArray()).AsSpan()
                .SequenceEqual(MessagePackSerializer.Serialize(retained.OrderBy(bar => bar.IntervalEndUtc).ToArray())))
                throw new InvalidDataException("REPLAY.QUALIFIED_SEED.READBACK_MISMATCH");
        }
        Receipt = new { clock.Identity.RunId, clock.Identity.Generation, Contract = contractId, SourceVersion = version,
            CutUtc = cut, LogicalAdmissionCutUtc = cut, OriginalSnapshotAsOfUtc = snapshot,
            SnapshotAvailabilityContract = availabilityContract ?? "CurrentLogicalCut.v1", HasCapturedReceiveTimestamp = false,
            SourceDefinitionSha256 = contract.DefinitionDigest,
            OriginalInputs = source().PreparedIndicatorSeedSources(contractId),
            Frames = prepared.Select(bars => new { Frame = bars[0].TimeFrame, Count = bars.Length,
                First = bars[0].IntervalStartUtc, Last = bars[^1].IntervalEndUtc,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(bars))) }).ToArray() };
    }
}
