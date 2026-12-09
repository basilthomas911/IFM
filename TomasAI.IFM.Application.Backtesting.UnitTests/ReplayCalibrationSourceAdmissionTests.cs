using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayCalibrationSourceAdmissionTests
{
    [Theory]
    [InlineData(14)]
    [InlineData(17)]
    public void Exact_initialization_sources_are_not_inferred_from_Rth_or_exchange_time(int hour)
    {
        var start = new DateTimeOffset(2026, 11, 4, hour, 55, 0, TimeSpan.Zero).AddMilliseconds(100);
        var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(start, identity); var barrier = new ReplayCausalBarrier(identity);
        var admission = new ReplayCalibrationSourceAdmission(clock, barrier);
        var root = barrier.BeginFrame(identity, 1);
        var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 10252, clock.WorkerGenerationId,
            1, 1, start.AddMilliseconds(-100).UtcDateTime, start.AddMilliseconds(-100).UtcDateTime);
        var command = new GenerateFuturesItiSignalCommand("ES20261218", new(2026, 11, 4),
            TimeFrameType.Daily, cursor.EventAtUtc, 6000, 0) { SourceCursor = cursor };
        using (clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, root.FrameId))
        {
            admission.Register(root, command.ContractId, command.ValueDate, cursor, start.AddMilliseconds(-100), start);
            MessageOrigins.ForPublication(command, clock);
        }
        Assert.True(admission.IsCalibration(command));
        foreach (var changed in new[] { cursor with { Ordinal = 2 }, cursor with { Epoch = Guid.NewGuid() },
            cursor with { ReceivedAtUtc = start.UtcDateTime }, cursor with { SourceSequence = 2 },
            cursor with { InstrumentId = 1 }, cursor with { PublisherId = 2 } })
        {
            var other = MessageOrigins.Copy(command, command with { SourceCursor = changed });
            Assert.False(admission.IsCalibration(other));
        }
        root.CompleteAfterDurableEffectsRegistered();
        var businessRoot = barrier.BeginFrame(identity, 2);
        var delayed = command with { SourceCursor = cursor }; // Same exchange time is insufficient.
        using (clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, businessRoot.FrameId))
            MessageOrigins.ForPublication(delayed, clock);
        Assert.False(admission.IsCalibration(delayed));
        Assert.False(admission.IsCalibration(command with { SourceCursor = cursor })); // Unknown origin.
        businessRoot.CompleteAfterDurableEffectsRegistered();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Equal_or_after_business_availability_cannot_be_registered(int ticks)
    {
        var start = new DateTimeOffset(2026, 11, 4, 17, 55, 0, TimeSpan.Zero);
        var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(start, identity); var barrier = new ReplayCausalBarrier(identity);
        var root = barrier.BeginFrame(identity, 1); var admission = new ReplayCalibrationSourceAdmission(clock, barrier);
        using (clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, root.FrameId))
            Assert.Throws<InvalidDataException>(() => admission.Register(root, "ES20261218", new(2026, 11, 4),
                new("GLBX.MDP3", 1, 10252, clock.WorkerGenerationId, 1, 1, start.UtcDateTime, start.UtcDateTime),
                start.AddTicks(ticks), start));
        root.CompleteAfterDurableEffectsRegistered();
    }

    [Fact]
    public void Dated_epoch_rotation_retires_previous_calibration_and_disposal_fails_closed()
    {
        var start = new DateTimeOffset(2026, 11, 4, 17, 55, 0, TimeSpan.Zero);
        var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(start, identity); var barrier = new ReplayCausalBarrier(identity);
        var admission = new ReplayCalibrationSourceAdmission(clock, barrier);
        GenerateFuturesItiSignalCommand Register(long sequence, Guid epoch)
        {
            var at = clock.GetUtcNow(); var root = barrier.BeginFrame(identity, sequence);
            var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 10252, epoch, 1, 1,
                at.AddMilliseconds(-10).UtcDateTime, at.AddMilliseconds(-10).UtcDateTime);
            var command = new GenerateFuturesItiSignalCommand("ES20261218", DateOnly.FromDateTime(at.UtcDateTime),
                TimeFrameType.Daily, cursor.EventAtUtc, 6000, 0) { SourceCursor = cursor };
            using (clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, root.FrameId))
            {
                admission.Register(root, command.ContractId, command.ValueDate, cursor, at.AddMilliseconds(-10), at);
                admission.Register(root, command.ContractId, command.ValueDate, cursor, at.AddMilliseconds(-10), at);
                MessageOrigins.ForPublication(command, clock);
            }
            root.CompleteAfterDurableEffectsRegistered(); return command;
        }
        var first = Register(1, clock.WorkerGenerationId); Assert.True(admission.IsCalibration(first));
        clock.AdvanceClockTo(start.AddDays(1)); var next = Register(2, Guid.NewGuid());
        Assert.False(admission.IsCalibration(first)); Assert.True(admission.IsCalibration(next));
        admission.Dispose(); Assert.Throws<ObjectDisposedException>(() => admission.IsCalibration(next));
    }
}
