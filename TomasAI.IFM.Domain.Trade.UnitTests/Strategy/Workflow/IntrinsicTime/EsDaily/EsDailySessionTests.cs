using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailySessionTests
{
    [Fact]
    public void Sp03_native_command_publishes_usable_original_ordinal_view_without_indicator_or_entry_readiness()
    {
        var state = Start(); var epoch = Guid.NewGuid();
        var frame = Frame(1, 9, 30, 6000) with { Indicators = new() };
        var command = Batch(state, frame) with { ExpectedRevision = 0,
            NativeCursor = new("GLBX.MDP3", 1, 123, epoch, 1, 1, [Guid.NewGuid()]) { EntryAllowed = false, IndicatorsUnavailable = true } };
        var facts = new EsDailySourceFactStore(8);
        Assert.True(command.Execute(state, new EsDailyOriginalAsymmetricDetector(), facts).Success);
        Assert.True(facts.TryGet(epoch, 1, out var view));
        Assert.Equal(1, view!.Frame.OriginalSourceOrdinal);
        var trigger = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCaptureTrigger(
            "component-test", "scope", Guid.NewGuid(), epoch.ToString("D"), 1, frame.EventNs, view.AvailableNs);
        Assert.NotNull(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailyRetainedFactsSnapshotAdapter.TryCreate(view, trigger, new(128, 4 * 1024 * 1024, 100000)));
        Assert.Empty(state.Definition!.Decisions);
    }
    [Fact]
    public void Proven_previous_cohort_during_publication_delay_keeps_wave_state_without_authorizing_entry_or_clearing_a_gap()
    {
        var detector=new EsDailyOriginalAsymmetricDetector();
        var first=Frame(1,9,34,6000);
        first=first with {Indicators=first.Indicators with {BarEndNs=Ns(Utc(9,30)),PublishedNs=Ns(Utc(9,30))}};
        var ready=EsDailySessionCalculation.Observe(Start().Definition!,first,detector,true,true,true);
        var delayed=first with {Ordinal=2,EventNs=Ns(Utc(9,35).AddSeconds(2)),Price=6001};
        var next=EsDailySessionCalculation.Observe(ready,delayed,detector,true,true,true);
        Assert.False(next.SourceInputsIncomplete);Assert.Null(next.InputRecovery);Assert.NotNull(next.BullNative);
        Assert.Empty(next.Decisions);
        var blocked=EsDailySessionCalculation.ObserveUnavailable(Start().Definition!,first,true);
        var stillBlocked=EsDailySessionCalculation.Observe(blocked,delayed,detector,true,true,true);
        Assert.True(stillBlocked.SourceInputsIncomplete);Assert.Equal(0,stillBlocked.InputRecovery!.VerifiedAtNs);
    }

    [Fact]
    public void Live_recovery_preserves_prices_and_capacity_and_requires_a_fresh_verified_cohort()
    {
        var detector=new EsDailyOriginalAsymmetricDetector();var original=Start().Definition!;
        var capacity=Guid.NewGuid();original=original with {CapacityDecisionId=capacity};
        var missing=Frame(1,9,30,6000) with {Indicators=new()};
        var blocked=EsDailySessionCalculation.ObserveUnavailable(original,missing,true);
        Assert.True(blocked.SourceInputsIncomplete);Assert.Equal(6000,blocked.RthFirstPrice);Assert.Equal(10,blocked.RthVolume);
        Assert.Equal(capacity,blocked.CapacityDecisionId);Assert.True(blocked.InputRecovery!.HadRthUnavailable);
        EsDailySourceFrame Current(EsDailySourceFrame frame) => frame with {Indicators=frame.Indicators with {
            BarEndNs=frame.EventNs/300_000_000_000*300_000_000_000,PublishedNs=frame.EventNs/300_000_000_000*300_000_000_000}};
        var warming=EsDailySessionCalculation.Observe(blocked,Current(Frame(2,9,31,6001)),detector,true,false,true);
        Assert.True(warming.SourceInputsIncomplete);Assert.Equal(0,warming.InputRecovery!.VerifiedAtNs);Assert.Empty(warming.Decisions);
        var verified=EsDailySessionCalculation.Observe(warming,Current(Frame(3,9,32,6002)),detector,true,true,true);
        Assert.False(verified.SourceInputsIncomplete);Assert.Equal(Ns(Utc(9,32)),verified.InputRecovery!.VerifiedAtNs);
        Assert.Equal(6000,verified.RthFirstPrice);Assert.Equal(30,verified.RthVolume);
        Assert.Equal(6000*10+6001*10+6002*10,verified.RthPriceVolume);
        Assert.Equal(capacity,verified.CapacityDecisionId);Assert.Empty(verified.Decisions);
        var restored=MessagePackSerializer.Deserialize<EsDailySessionDefinition>(MessagePackSerializer.Serialize(verified));
        Assert.Equal(verified.InputRecovery,restored.InputRecovery);
        var nextGap=EsDailySessionCalculation.ObserveUnavailable(verified,Frame(4,9,33,6003),true);
        Assert.True(nextGap.SourceInputsIncomplete);Assert.Null(nextGap.BullNative);Assert.Null(nextGap.BearNative);
        Assert.Equal(2,nextGap.InputRecovery!.Episode);Assert.Equal(capacity,nextGap.CapacityDecisionId);
        // Replay/legacy callers retain strict qualification, with no implicit flag reset.
        Assert.True(EsDailySessionCalculation.Observe(blocked,Current(Frame(2,9,31,6001)),detector,true,true).SourceInputsIncomplete);
    }

    [Fact]
    public void Unavailable_price_frames_retain_protection_and_recovery_does_not_erase_prior_operations()
    {
        var state=Start();var epoch=Guid.NewGuid();
        var frame=Frame(1,9,30,6000) with {Indicators=new()};
        var command=Batch(state,frame) with {ExpectedRevision=0,AllowInputRecovery=true,
            NativeCursor=new("GLBX.MDP3",1,123,epoch,1,1,[Guid.NewGuid()]) {EntryAllowed=false,IndicatorsUnavailable=true}};
        var activation=state.Definition!.Operations[0];
        Assert.True(command.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
        var observed=Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>());
        Assert.True(Assert.Single(observed.Frames).SourceUnqualified);
        Assert.Equal(activation,state.Definition!.Operations[0]);
        var count=state.Events.Count;Assert.True(command.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
        Assert.Equal(count,state.Events.Count);
        Assert.Equal(EsDailySessionCommands.SourceFingerprint(command),EsDailySessionCommands.SourceFingerprint(command with {AllowInputRecovery=false}));
    }
    [Theory]
    [InlineData(true, 1, 123, true)]
    [InlineData(false, 1, 123, false)]
    [InlineData(true, 2, 123, false)]
    [InlineData(true, 1, 124, false)]
    public void Native_restart_preserves_session_state_only_at_a_verified_same_instrument_epoch_start(bool verified, long ordinal, uint instrument, bool accepted)
    {
        var state = Start(); var detector = new EsDailyOriginalAsymmetricDetector();
        EsDailySourceFrame Current(EsDailySourceFrame frame) => frame with { Indicators = frame.Indicators with {
            BarEndNs = frame.EventNs / 300_000_000_000 * 300_000_000_000,
            PublishedNs = frame.EventNs / 300_000_000_000 * 300_000_000_000 } };
        var first = Batch(state, Current(Frame(7, 9, 30, 6000))) with { ExpectedRevision = 0,
            NativeCursor = new("GLBX.MDP3", 1, 123, Guid.NewGuid(), 7, 7, [Guid.NewGuid()]) { EntryAllowed = false } };
        Assert.True(first.Execute(state, detector).Success);
        var before = state.Definition!;
        var next = Batch(state, Current(Frame(ordinal, 9, 31, 6001))) with { ExpectedRevision = 0, VerifiedEpochStart = verified,
            NativeCursor = first.NativeCursor! with { Epoch = Guid.NewGuid(), InstrumentId = instrument,
                FirstOrdinal = ordinal, LastOrdinal = ordinal, SourceIds = [Guid.NewGuid()] } };
        if (!accepted) { Assert.Throws<InvalidOperationException>(() => next.Execute(state, detector));
            Assert.Equal(MessagePackSerializer.Serialize(before), MessagePackSerializer.Serialize(state.Definition)); return; }
        var transported = MessagePackSerializer.Deserialize<ObserveEsDailyFramesCommand>(MessagePackSerializer.Serialize(next));
        Assert.True(transported.VerifiedEpochStart);
        Assert.True(transported.Execute(state, detector).Success);
        Assert.Equal(before.LastOrdinal + 1, state.Definition!.LastOrdinal);
        Assert.Equal(before.Revision + 1, state.Definition.Revision);
        Assert.Equal(next.NativeCursor.Epoch, state.Definition.NativeCursor!.Epoch);
        Assert.Null(state.Definition.CapacityDecisionId);
        Assert.Equal(EsDailySessionCommands.SourceFingerprint(next), EsDailySessionCommands.SourceFingerprint(next with { VerifiedEpochStart = false }));
    }
    [Fact]
    public void Business_cursor_can_start_after_calibration_but_subsequent_omissions_remain_rejected()
    {
        var state = Start(); var detector = new EsDailyOriginalAsymmetricDetector(); var epoch = Guid.NewGuid();
        ObserveEsDailyFramesCommand Input(long ordinal)
        {
            var frame = Frame(ordinal, 9, 30, 6000);
            var end = frame.EventNs / 300_000_000_000 * 300_000_000_000;
            frame = frame with { Indicators = frame.Indicators with { BarEndNs = end, PublishedNs = end } };
            return Batch(state, frame) with { ExpectedRevision = 0,
                NativeCursor = new("GLBX.MDP3", 1, 123, epoch, ordinal, ordinal, [Guid.NewGuid()]) };
        }
        Assert.True(Input(3).Execute(state, detector).Success);
        Assert.Equal(3, state.Definition!.NativeCursor!.LastOrdinal);
        Assert.False(state.Definition.SourceInputsIncomplete);
        Assert.True(Input(4).Execute(state, detector).Success);
        var before = MessagePackSerializer.Serialize(state.Definition);
        Assert.Throws<InvalidOperationException>(() => Input(6).Execute(state, detector));
        Assert.Equal(before, MessagePackSerializer.Serialize(state.Definition));
    }

    [Fact]
    public void Unavailable_original_indicators_preserve_ordered_price_protection_but_block_entries_and_history_eligibility()
    {
        var state = Start(); var detector = new EsDailyOriginalAsymmetricDetector(); var epoch = Guid.NewGuid();
        var frame = Frame(1, 9, 30, 6000) with { Indicators = new() };
        var missing = Batch(state, frame) with { ExpectedRevision = 0,
            NativeCursor = new("GLBX.MDP3", 1, 123, epoch, 1, 1, [Guid.NewGuid()]) { EntryAllowed = false, IndicatorsUnavailable = true } };
        Assert.True(missing.Execute(state, detector).Success);
        Assert.True(state.Definition!.SourceInputsIncomplete); Assert.Null(state.Definition.BullNative);
        Assert.True(Assert.Single(Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>()).Frames).SourceUnqualified);
        Assert.Empty(state.Definition.Decisions); Assert.Null(state.Definition.CapacityDecisionId);
        var finish = Frame(2, 15, 55, 6001);
        var complete = Batch(state, finish) with { ExpectedRevision = 0, NativeCursor = missing.NativeCursor with {
            FirstOrdinal = 2, LastOrdinal = 2, SourceIds = [Guid.NewGuid()] } };
        Assert.True(complete.Execute(state, detector).Success);
        var summary = Assert.Single(state.Events.OfType<EsDailySessionHistoryCompletedEvent>()).Summary;
        Assert.False(summary.Eligible); Assert.Equal("UnqualifiedOriginalIndicatorInputs", summary.EligibilityReason);
    }

    [Fact]
    public void Native_retry_window_is_bounded_while_control_receipts_and_original_commit_proofs_are_preserved()
    {
        var state = Start(); var detector = new EsDailyOriginalAsymmetricDetector(); var epoch = Guid.NewGuid();
        var activation = state.Definition!.Operations.Single().CommandId;
        EsDailySessionStateSnapshottedEvent? original = null;
        ObserveEsDailyFramesCommand? first = null;
        for (var ordinal = 1; ordinal <= 520; ordinal++)
        {
            var frame = Frame(ordinal, 9, 30, 6000);
            var end = frame.EventNs / 300_000_000_000 * 300_000_000_000;
            frame = frame with { Indicators = frame.Indicators with { BarEndNs = end, PublishedNs = end } };
            var command = Batch(state, frame) with { ExpectedRevision = 0, NativeCursor = new("GLBX.MDP3", 1, 123, epoch,
                ordinal, ordinal, [Guid.NewGuid()]) };
            Assert.True(command.Execute(state, detector).Success);
            if (ordinal == 1) { first = command; original = state.Events.OfType<EsDailySessionStateSnapshottedEvent>().Last(); }
            state.Events.Clear();
        }
        Assert.Equal(512, state.Definition!.Operations.Count(value => value.NativeSource));
        Assert.Contains(state.Definition.Operations, value => value.CommandId == activation && !value.NativeSource);
        Assert.DoesNotContain(state.Definition.Operations, value => value.CommandId == first!.CommandId);
        Assert.Equal(EsDailySessionCommands.SourceFingerprint(first!), original!.Definition.Operations.Single(value => value.CommandId == first!.CommandId).RequestHash);
    }
    [Fact]
    public void Bearish_first_extension_retains_qualified_completed_second_pressure_after_a_small_rebound()
    {
        var state = Start(); var frames = new List<EsDailySourceFrame>();
        void Add(decimal price, int hour, int minute, int second = 0, long size = 1)
        {
            var frame = Frame(frames.Count + 1, hour, minute, price);
            frames.Add(frame with { EventNs = frame.EventNs + second * 1_000_000_000L, Size = size,
                Indicators = frame.Indicators with { Ema20 = 5900, Ema50 = 6000, Ema200 = 6100 } });
        }
        for (var minute = 0; minute < 30; minute++) { Add(6000, 9, minute); Add(6000, 9, minute, 30); }
        for (var minute = 30; minute < 60; minute++) { Add(6000, 12, minute); Add(6000, 12, minute, 30); }
        var prices = new[] { 6000m, 5985, 5982, 5979, 5976, 5973, 5970, 5969.75m };
        for (var index = 0; index < prices.Length; index++) Add(prices[index], 13, index);
        for (var minute = 8; minute < 30; minute++) { Add(5969.75m, 13, minute); Add(5969.75m, 13, minute, 30); }
        for (var second = 35; second < 60; second++) Add(second % 2 == 1 ? 5970.75m : 5969.75m, 13, 29, second, 1000);
        Add(5967, 13, 30);
        Assert.True(Batch(state, frames.ToArray()).Execute(state, new EsDailyOriginalAsymmetricDetector()).Success);
        var candidate = Assert.Single(state.Definition!.Decisions, value => value.Policy == EsDailyPolicyIds.BearExtension);
        Assert.True(candidate.Pressure.Qualified, System.Text.Json.JsonSerializer.Serialize(candidate));
    }

    [Fact]
    public void Authentic_stale_native_replay_updates_wave_history_without_opening_historical_entries_or_retrying_them_later()
    {
        var state = Start(); var epoch = Guid.NewGuid();
        var frames = new[] { Frame(11, 9, 30, 6000), Frame(12, 9, 31, 5985), Frame(13, 9, 32, 6000), Frame(14, 9, 33, 6002.5m) }
            .Select(frame => frame with { Indicators = frame.Indicators with {
                BarEndNs = frame.EventNs / 300_000_000_000 * 300_000_000_000,
                PublishedNs = frame.EventNs / 300_000_000_000 * 300_000_000_000 } }).ToArray();
        var command = Batch(state, frames) with { ExpectedRevision = 0,
            NativeCursor = new("GLBX.MDP3", 1, 123, epoch, 11, 14, frames.Select(_ => Guid.NewGuid()).ToArray()) { EntryAllowed = false } };
        var detector = new EsDailyOriginalAsymmetricDetector();
        Assert.True(command.Execute(state, detector).Success);
        Assert.Null(state.Definition!.CapacityDecisionId);
        Assert.True(state.Definition.BullWave!.StrongEmaAtDc);
        var rejected = Assert.Single(state.Definition.Decisions);
        Assert.False(rejected.Accepted); Assert.Equal("ES_DAILY.ENTRY_SOURCE_NOT_LIVE", rejected.Reason);
        var revision = state.Definition.Revision;
        Assert.True((command with { NativeCursor = command.NativeCursor! with { EntryAllowed = true } }).Execute(state, detector).Success);
        Assert.Equal(revision, state.Definition.Revision); Assert.Null(state.Definition.CapacityDecisionId);
    }

    [Fact]
    public void Native_cursor_retries_keep_original_source_identity_after_other_commits_and_checkpoint_recovery()
    {
        var state = Start();
        var epoch = Guid.NewGuid();
        EsDailySourceFrame Native(long ordinal, int minute, decimal price)
        {
            var frame = Frame(ordinal, 9, minute, price);
            var end = frame.EventNs / 300_000_000_000 * 300_000_000_000;
            return frame with { Indicators = frame.Indicators with { BarEndNs = end, PublishedNs = end } };
        }
        ObserveEsDailyFramesCommand Source(EsDailySessionCommandState owner, params EsDailySourceFrame[] frames)
            => Batch(owner, frames) with { ExpectedRevision = 0,
                NativeCursor = new("GLBX.MDP3", 1, 123, epoch, frames[0].Ordinal, frames[^1].Ordinal,
                    frames.Select(_ => Guid.NewGuid()).ToArray()) };
        var first = Source(state, Native(101, 30, 6000), Native(102, 31, 5985), Native(103, 32, 6000));
        var detector = new EsDailyOriginalAsymmetricDetector();
        Assert.True(first.Execute(state, detector).Success);
        Assert.Equal(3, state.Definition!.LastOrdinal);
        Assert.Equal(103, state.Definition.NativeCursor!.LastOrdinal);
        Assert.Equal([1L, 2L, 3L], Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>()).Frames.Select(frame => frame.Ordinal));
        var checkpoint = state.Events.OfType<EsDailySessionStateSnapshottedEvent>().Last();
        var restored = new EsDailySessionCommandState();
        Assert.True(restored.Update(MessagePackSerializer.Deserialize<EsDailySessionStateSnapshottedEvent>(MessagePackSerializer.Serialize(checkpoint)), first));
        var second = Source(state, Native(104, 33, 6001.5m));
        Assert.True(second.Execute(state, detector).Success);
        Assert.True(second.Execute(restored, detector).Success);
        Assert.Equal(state.Definition, restored.Definition, EsDailyDefinitionComparer.Instance);
        Assert.Single(state.Definition.Decisions, decision => decision.Accepted);
        var revision = state.Definition.Revision;
        Assert.True(first.Execute(restored, detector).Success);
        Assert.Equal(revision, restored.Definition!.Revision);
        Assert.Throws<InvalidOperationException>(() => (first with { Frames = [Native(101, 30, 6000.25m), first.Frames[1], first.Frames[2]] }).Execute(restored, detector));
        Assert.Throws<InvalidOperationException>(() => Source(state, Native(106, 34, 6002)).Execute(state, detector));
        Assert.Throws<InvalidOperationException>(() => Batch(state, Frame(5, 9, 34, 6002)).Execute(state, detector));
        var fork = Source(state, Native(105, 34, 6002));
        Assert.Throws<InvalidOperationException>(() => (fork with { NativeCursor = fork.NativeCursor! with { Epoch = Guid.NewGuid() } }).Execute(state, detector));
    }

    [Fact]
    public void Native_monitor_journal_retains_prices_when_a_causal_indicator_cohort_is_old_without_admitting_entries()
    {
        var state = Start();
        var frames = new[] { Frame(11, 9, 30, 6000), Frame(12, 9, 31, 5985), Frame(13, 9, 32, 6000), Frame(14, 9, 33, 6002.5m) };
        var command = Batch(state, frames) with { ExpectedRevision = 0,
            NativeCursor = new("GLBX.MDP3", 1, 123, Guid.NewGuid(), 11, 14, frames.Select(_ => Guid.NewGuid()).ToArray()) };
        Assert.True(command.Execute(state, new EsDailyOriginalAsymmetricDetector()).Success);
        Assert.Empty(state.Definition!.Decisions);
        Assert.False(state.Definition.BullWave!.StrongEmaAtDc);
        Assert.Equal(frames.Select(frame => frame.Price), Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>()).Frames.Select(frame => frame.Price));
    }
    static readonly DateOnly Date = new(2026, 11, 2);
    static readonly EsDailySessionEntityId Id = new(Guid.NewGuid(), Date, "ES20261218", "RawWithInitialBarCalibration.v1");
    static readonly Guid Epoch = Guid.NewGuid();
    static DateTime Utc(int hour, int minute = 0) => new(2026, 11, 2, hour + 5, minute, 0, DateTimeKind.Utc);
    static long Ns(DateTime time) => (time.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    static EsDailySessionCommandState Start(bool captureOnly = false)
    {
        var command = new ActivateEsDailySessionCommand
        {
            CommandId = Guid.NewGuid(), EntityId = Id,
            Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, Id.Format()),
            Activation = new()
            {
                SourceEpoch = Epoch, Portfolio = new(Guid.NewGuid(), 1, ParameterSchemaRegistry.EsDailyPortfolioComponent, new('a', 64)),
                Guard = new() { ForecastMonth = new(2026, 11, 1), CalculationEventId = Guid.NewGuid(),
                    AtrQ40 = .5, EfficiencyQ40 = .1, VwapQ80 = 100, RthReturnQ80 = 100, DownsideQ60 = .5 },
                History = new(Id.HistoryId, 0, [], []), RthOpenUtc = Utc(9, 30), FlattenUtc = Utc(15, 55),
                CalendarVersion = "Isolated-NY-RTH.v1", CaptureOnly = captureOnly, AccountAlias = "IsolatedES", FundId = 101, PortfolioId = 7
            }
        };
        var state = new EsDailySessionCommandState(); Assert.True(command.Execute(state).Success); return state;
    }
    static EsDailySourceFrame Frame(long ordinal, int hour, int minute, decimal price, bool bullish = true, double atr = 10) => new(
        ordinal, Ns(Utc(hour, minute)), price, 10, new()
        {
            EmaEventId = Guid.NewGuid(), AtrEventId = Guid.NewGuid(), BarEndNs = Ns(Utc(hour, minute).AddMinutes(-1)),
            PublishedNs = Ns(Utc(hour, minute).AddSeconds(-1)), Ema20 = bullish ? 6002 : 5998, Ema50 = 6000,
            Ema200 = bullish ? 5998 : 6002, Atr14 = atr
        });
    static ObserveEsDailyFramesCommand Batch(EsDailySessionCommandState state, params EsDailySourceFrame[] frames) => new()
    {
        CommandId = Guid.NewGuid(), EntityId = Id, SourceEpoch = Epoch, ExpectedRevision = state.Definition!.Revision,
        Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, Id.Format()), Frames = frames
    };
    static void Observe(EsDailySessionCommandState state, params EsDailySourceFrame[] frames)
        => Assert.True(Batch(state, frames).Execute(state, new EsDailyOriginalAsymmetricDetector()).Success);

    [Fact]
    public void Genuine_up_DC_enters_at_inclusive_fifteen_percent_and_retains_DC_EMA_after_it_changes()
    {
        var state = Start();
        Observe(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000), Frame(4, 9, 33, 6001.5m, false));
        var decision = Assert.Single(state.Definition!.Decisions);
        Assert.Equal(EsDailyPolicyIds.Morning, decision.Policy); Assert.True(decision.Accepted);
        Assert.Equal(.15m, decision.EntryFraction); Assert.Equal(3, decision.DcOrdinal);
        Assert.Equal(1, decision.TradeDirection); Assert.Equal(10m, decision.TrailDistance);
        Assert.True(decision.DcIndicators.Ema20 > decision.DcIndicators.Ema50);
        Assert.Equal("BaselineFallbackUnqualifiedPV", decision.Reason);
        Assert.NotNull(state.Definition.CapacityDecisionId);
    }

    [Fact]
    public void Bullish_wave_first_extension_opens_short_in_afternoon_with_a_frozen_half_tick_midpoint()
    {
        var state = Start();
        Observe(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000), Frame(4, 13, 30, 6010.25m, false));
        var decision = Assert.Single(state.Definition!.Decisions);
        Assert.Equal(EsDailyPolicyIds.BullFade, decision.Policy); Assert.True(decision.Accepted);
        Assert.Equal(1, decision.WaveDirection); Assert.Equal(-1, decision.TradeDirection);
        Assert.Equal(6005.125m, decision.SignalTarget); Assert.Equal(10m, decision.TrailDistance);
        Assert.True(decision.DcIndicators.Ema20 > decision.DcIndicators.Ema50);
    }

    [Theory]
    [InlineData(13, 30)]
    [InlineData(15, 10)]
    public void Bearish_first_extension_uses_its_own_native_clock_in_both_afternoon_windows(int hour, int minute)
    {
        var state = Start();
        var prices = new[] { 6000m, 5985, 5982, 5979, 5976, 5973, 5970, 5969.75m, 5967 };
        var frames = prices.Select((price, index) => Frame(index + 1, index == prices.Length - 1 ? hour : 13,
            index == prices.Length - 1 ? minute : index, price, false)).ToArray();
        Observe(state, frames);
        var decision = Assert.Single(state.Definition!.Decisions);
        Assert.True(decision.Accepted); Assert.Equal(EsDailyPolicyIds.BearExtension, decision.Policy);
        Assert.Equal(-1, decision.TradeDirection); Assert.Equal(15m, decision.TrailDistance);
        Assert.Null(decision.SignalTarget); // Target is calculated from the subsequent actual fill.
    }

    [Fact]
    public void An_extension_before_the_afternoon_window_is_consumed_without_a_later_retry()
    {
        var state = Start();
        Observe(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000),
            Frame(4, 12, 0, 6010.25m), Frame(5, 13, 30, 6013));
        Assert.Empty(state.Definition!.Decisions); Assert.True(state.Definition.BullWave!.FirstExtensionObserved);
    }

    [Fact]
    public void Capture_only_generates_market_history_without_capacity_or_trade_decisions()
    {
        var state = Start(captureOnly: true);
        Observe(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000),
            Frame(4, 9, 33, 6002), Frame(5, 13, 30, 6010.25m), Frame(6, 15, 55, 6011));
        Assert.True(state.Definition!.Completed); Assert.Empty(state.Definition.Decisions); Assert.Null(state.Definition.CapacityDecisionId);
        var summary = Assert.Single(state.Events.OfType<EsDailySessionHistoryCompletedEvent>());
        Assert.Contains(summary.Summary.Waves, wave => wave.Clock == EsDailyHistoryClock.Bull && wave.Direction == 1 && wave.ReachedExtension && wave.Resolved);
        Assert.Single(summary.Summary.MorningRows);
    }

    [Fact]
    public void Settlement_releases_only_its_owner_and_replay_cannot_release_a_later_afternoon_opportunity()
    {
        var state = Start();
        Observe(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000), Frame(4, 9, 33, 6001.5m));
        var morning = state.Definition!.CapacityDecisionId!.Value;
        var receipt = new EsDailyCapacitySettlement(morning, 91, 3, Guid.NewGuid());
        var settlement = new SettleEsDailyCapacityCommand { CommandId = Guid.NewGuid(), EntityId = Id,
            ExpectedRevision = state.Definition.Revision, Settlement = receipt,
            Subject = new(ActorType.Command, SettleEsDailyCapacityCommand.Actor, SettleEsDailyCapacityCommand.Verb, Id.Format()) };
        Assert.Throws<InvalidOperationException>(() => (settlement with { Settlement = receipt with { DecisionId = Guid.NewGuid() } }).Execute(state));
        Assert.Equal(morning, state.Definition.CapacityDecisionId);
        Assert.True(settlement.Execute(state).Success); Assert.Null(state.Definition.CapacityDecisionId);
        Observe(state, Frame(5, 13, 35, 6010.25m));
        var afternoon = state.Definition.CapacityDecisionId;
        Assert.NotNull(afternoon); Assert.NotEqual(morning, afternoon);
        Assert.True(settlement.Execute(state).Success); Assert.Equal(afternoon, state.Definition.CapacityDecisionId);
        Assert.True((settlement with { CommandId = Guid.NewGuid(), ExpectedRevision = state.Definition.Revision }).Execute(state).Success);
        Assert.Equal(afternoon, state.Definition.CapacityDecisionId);
        Assert.Throws<InvalidOperationException>(() => (settlement with { CommandId = Guid.NewGuid(),
            Settlement = receipt with { SourceEventLogId = 92 } }).Execute(state));
    }

    [Fact]
    public void Batch_checkpoint_replay_duplicates_and_source_gaps_preserve_the_committed_decision()
    {
        var state = Start(); var first = Batch(state, Frame(1, 9, 30, 6000), Frame(2, 9, 31, 5985), Frame(3, 9, 32, 6000));
        first.Execute(state, new EsDailyOriginalAsymmetricDetector());
        var checkpoint = state.Events.OfType<EsDailySessionStateSnapshottedEvent>().Last();
        var journal = Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>());
        Assert.Equal([1L, 2L, 3L], journal.Frames.Select(value => value.Ordinal));
        Assert.Equal(0, journal.PreviousOrdinal); Assert.Equal(state.Definition!.Revision, journal.SessionRevision);
        var restored = new EsDailySessionCommandState();
        restored.Update(MessagePackSerializer.Deserialize<EsDailySessionStateSnapshottedEvent>(MessagePackSerializer.Serialize(checkpoint)), first);
        var second = Batch(state, Frame(4, 9, 33, 6001.5m));
        second.Execute(state, new EsDailyOriginalAsymmetricDetector()); second.Execute(restored, new EsDailyOriginalAsymmetricDetector());
        Assert.Equal(state.Definition, restored.Definition, EsDailyDefinitionComparer.Instance);
        var eventCount = state.Events.Count; second.Execute(state, new EsDailyOriginalAsymmetricDetector()); Assert.Equal(eventCount, state.Events.Count);
        Assert.Throws<InvalidOperationException>(() => (second with { SourceEpoch = Guid.NewGuid() }).Execute(state, new EsDailyOriginalAsymmetricDetector()));
        Assert.Throws<ArgumentException>(() => Batch(state, Frame(6, 9, 34, 6002)).Execute(state, new EsDailyOriginalAsymmetricDetector()));
        Assert.Equal(4, state.Definition!.LastOrdinal);
    }

    sealed class EsDailyDefinitionComparer : IEqualityComparer<EsDailySessionDefinition?>
    {
        internal static readonly EsDailyDefinitionComparer Instance = new();
        public bool Equals(EsDailySessionDefinition? x, EsDailySessionDefinition? y) => MessagePackSerializer.Serialize(x).SequenceEqual(MessagePackSerializer.Serialize(y));
        public int GetHashCode(EsDailySessionDefinition? value) => 0;
    }
}
