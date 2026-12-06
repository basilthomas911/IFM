using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

public sealed class EsMorningSessionOwnerTests
{
    static readonly DateTime Open = new(2026, 10, 1, 13, 30, 0, DateTimeKind.Utc);
    static readonly DateOnly Day = new(2026, 10, 1);
    const string Contract = "ES20261218";
    readonly Guid epoch = Guid.NewGuid();
    GenerateFuturesItiSignalCommand Input(long ordinal, decimal price, int direction = 1, long size = 1)
    {
        var at = Open.AddSeconds(ordinal - 1);
        var end = EsMorningPolicy.AvailableBarEnd(at);
        return new(Contract, Day, TimeFrameType.Daily, at, (double)price, 0)
        {
            CommandId = Guid.NewGuid(), InputsFrozen = true, VerifiedEpochStart = true,
            SourceCursor = new("fixture", 1, 2, epoch, ordinal, ordinal, at, at),
            DailyAtr = new(Contract, 8, end.AddTicks(-1), end, ordinal),
            MorningObservation = new() { SourceId = Guid.NewGuid(), EventTimestampNanoseconds = checked((at.Ticks - DateTime.UnixEpoch.Ticks) * 100),
                Size = size, EmaBarEndUtc = end, EmaPublishedAtUtc = end, Ema20 = 100 + direction,
                Ema50 = 100, Ema200 = 100 - direction, EmaObservationId = Guid.NewGuid(), ContractVerified = true, TradeUsable = true }
        };
    }
    static EsMorningRiskModel Model()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "EsMorning", "2026-10-risk-model.json"));
        return EsMorningRiskModel.Read(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    static string Root() => Path.Combine(Path.GetTempPath(), "ifm-morning-owner-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Genuine_native_DC_and_raw_crossing_commit_one_decision_and_reservation_before_dispatch(int sign)
    {
        var root = Root();var scope = Guid.NewGuid();
        try
        {
            GenerateFuturesItiSignalCommand crossing;
            Guid reservation;
            using (var owner = new EsMorningSessionOwner(root, scope, "isolated-test", Contract, Day, new EsMorningDetectorFactory()))
            {
                if (sign > 0)
                {
                    Assert.Empty(owner.Observe(Input(1, 110, size: 200), Model(), true));
                    Assert.Empty(owner.Observe(Input(2, 90), Model(), true));
                    Assert.Empty(owner.Observe(Input(3, 100), Model(), true));
                    crossing = Input(4, 102.5m);
                }
                else
                {
                    Assert.Empty(owner.Observe(Input(1, 100, -1), null, true));
                    Assert.Empty(owner.Observe(Input(2, 85, -1), null, true));
                    crossing = Input(3, 77.5m, -1);
                }
                var decision = Assert.Single(owner.Observe(crossing, sign > 0 ? Model() : null, true));
                Assert.True(decision.Accepted, decision.Reason);
                var state = owner.Snapshot();
                Assert.Equal(sign > 0 ? EsMorningPolicy.Bullish : EsMorningPolicy.Bearish, decision.PolicyId);
                Assert.Equal(decision.Crossing.SourceId, state.Reservation!.CrossingId);
                reservation = state.Reservation.Id;
                Assert.Single(state.PendingOpeningFrames);Assert.Single(state.Decisions);
                var entry = EsMorningEntryStateFactory.Create(decision,
                    sign > 0 ? state.PendingOpeningFrames[0].BullStreamId : state.PendingOpeningFrames[0].BearStreamId,
                    Contract, Day, Open.Date.AddHours(19).AddMinutes(55), "pinned-fixture-v1");
                var restoredEntry = MessagePack.MessagePackSerializer.Deserialize<Shared.DailyFuturesEntryState>(MessagePack.MessagePackSerializer.Serialize(entry));
                Assert.Equal(entry.Policy, restoredEntry.Policy);Assert.Equal(decision.Target, restoredEntry.Morning!.ProjectedExtension);
                Assert.Equal(entry.Morning!.ModelSha256, restoredEntry.Morning.ModelSha256);
                Assert.Equal(entry.Morning.Features, restoredEntry.Morning.Features);
                Assert.Throws<ArgumentException>(() => EsMorningEntryStateFactory.Create(decision with { Accepted = false },
                    state.PendingOpeningFrames[0].BullStreamId, Contract, Day, Open.AddHours(3), "pinned-fixture-v1"));
                Assert.Throws<IOException>(() => new EsMorningSessionOwner(root, scope, "isolated-test", Contract, Day, new EsMorningDetectorFactory()));
            }
            using (var restarted = new EsMorningSessionOwner(root, scope, "isolated-test", Contract, Day, new EsMorningDetectorFactory()))
            {
                var decision = Assert.Single(restarted.Observe(crossing, null, true));
                Assert.True(decision.Accepted);Assert.Equal(reservation, restarted.Snapshot().Reservation!.Id);
                Assert.Single(restarted.Snapshot().Decisions);Assert.Single(restarted.Snapshot().PendingOpeningFrames);
                Assert.Throws<InvalidDataException>(() => restarted.Observe(crossing with { MorningObservation = crossing.MorningObservation! with { Size = 99 } }, null, true));
                Assert.Empty(restarted.Observe(Input(crossing.SourceCursor!.Ordinal + 1, sign > 0 ? 103 : 77, sign), null, true));
                Assert.Equal(2, restarted.Snapshot().PendingOpeningFrames.Length);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Invalid_continuity_does_not_commit_and_corrupt_checkpoint_is_not_silently_reset()
    {
        var root = Root();var scope = Guid.NewGuid();
        try
        {
            using (var owner = new EsMorningSessionOwner(root, scope, "isolated-test", Contract, Day, new EsMorningDetectorFactory()))
            {
                var first = Input(1, 100);
                Assert.Throws<InvalidDataException>(() => owner.Observe(first with { VerifiedEpochStart = false }, Model(), true));
                Assert.Equal(0, owner.Snapshot().BullDetector.Sequence);
                owner.Observe(first, Model(), true);
                Assert.Throws<InvalidDataException>(() => owner.Observe(Input(3, 101), Model(), true));
                Assert.Equal(1, owner.Snapshot().BullDetector.Sequence);
            }
            var path = Path.Combine(root, "session.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace("Sha256\":\"", "Sha256\":\"corrupted"));
            Assert.Throws<InvalidDataException>(() => new EsMorningSessionOwner(root, scope, "isolated-test", Contract, Day, new EsMorningDetectorFactory()));
        }
        finally { Directory.Delete(root, true); }
    }
}
