using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class StoredBandSeedOrderingTests
{
    [Fact]
    public async Task Both_acknowledgements_are_required_and_ema_cannot_start_before_bands_commit()
    {
        var actors = Substitute.For<IActorService>();
        var seed = Seed("FiveMinutes");
        var bands = new TaskCompletionSource<ServiceResult<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ema = new TaskCompletionSource<ServiceResult<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var emaStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SeedFuturesBbSignalsCommand? bandCommand = null;
        SeedFuturesEmaSignalsCommand? emaCommand = null;
        actors.RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => { bandCommand = call.Arg<SeedFuturesBbSignalsCommand>(); return new ValueTask<ServiceResult<Guid>>(bands.Task); });
        actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => { emaCommand = call.Arg<SeedFuturesEmaSignalsCommand>(); emaStarted.SetResult(); return new ValueTask<ServiceResult<Guid>>(ema.Task); });
        using var cancellation = new CancellationTokenSource();
        var work = StoredSessionIndicatorWarmup.SeedBandActorsAsync(actors, seed.EntityId, seed.Observations, cancellation.Token);
        Assert.NotNull(bandCommand);
        Assert.Null(emaCommand);
        Assert.False(work.IsCompleted);
        bands.SetResult(new ServiceOk<Guid>(bandCommand.CommandId));
        await emaStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(emaCommand);
        Assert.False(work.IsCompleted);
        Assert.Same(seed.Observations, bandCommand.Observations);
        Assert.Same(seed.Observations, emaCommand.Observations);
        Assert.Equal(seed.EntityId, emaCommand.EntityId);
        Assert.True(bandCommand.PostEvents && emaCommand.PostEvents);
        ema.SetResult(new ServiceOk<Guid>(emaCommand.CommandId));
        await work;
        await actors.Received(1).RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), cancellation.Token);
        await actors.Received(1).RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), cancellation.Token);
    }

    [Fact]
    public async Task Rejected_band_seed_prevents_ema_and_readiness_release()
    {
        var actors = Substitute.For<IActorService>(); var seed = Seed("FourHours");
        actors.RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceFailed<Guid>(91, "band seed rejected"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StoredSessionIndicatorWarmup.SeedBandActorsAsync(actors, seed.EntityId, seed.Observations, default));
        await actors.DidNotReceive().RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rejected_ema_seed_does_not_release_initialization()
    {
        var actors = Substitute.For<IActorService>(); var seed = Seed("FiveMinutes");
        actors.RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceOk<Guid>(Guid.NewGuid()));
        actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceFailed<Guid>(92, "ema seed rejected"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StoredSessionIndicatorWarmup.SeedBandActorsAsync(actors, seed.EntityId, seed.Observations, default));
    }

    [Theory]
    [InlineData("15528c13-d035-ab88-67d3-642717473e2e")]
    [InlineData("c4c3d472-5fa6-7513-1d6b-b9403752b917")]
    [InlineData("a050e1ab-8b8b-a4ac-4dc5-e40afb64a410")]
    public void Captured_historical_continuation_cannot_append_after_committed_full_checkpoint(string observation)
    {
        using var fixture = Fixture();
        var row = fixture.RootElement.GetProperty("Continuations").EnumerateArray().Single(x => x.GetProperty("ObservationId").GetString() == observation);
        var command = Decode<GenerateFuturesBbSignalCommand>(row);
        var seed = Seed(row.GetProperty("Period").GetString()!);
        var state = new FuturesBbSignalCommandState();
        Assert.True(seed.Execute(state).Success);
        Assert.Single(state.Events); // A genuine event-sourced full-history seed remains committed.
        Assert.True(state.FuturesBbSignal!.IsWarm);
        var before = MessagePackSerializer.Serialize(state.FuturesBbCheckpoint, MessagePackBinarySerializer.ContentOptions);
        var signal = MessagePackSerializer.Serialize(state.FuturesBbSignal, MessagePackBinarySerializer.ContentOptions);
        state.AcceptChanges();
        Assert.True(command.Execute(state).Success);
        Assert.True(command.Execute(state).Success);
        Assert.Empty(state.Events);
        Assert.Equal(before, MessagePackSerializer.Serialize(state.FuturesBbCheckpoint, MessagePackBinarySerializer.ContentOptions));
        Assert.Equal(signal, MessagePackSerializer.Serialize(state.FuturesBbSignal, MessagePackBinarySerializer.ContentOptions));
    }

    [Fact]
    public async Task Cold_replay_ema200_waits_for_exact_original_band_window_without_changing_either_calculation()
    {
        var actors = Substitute.For<IActorService>();
        var seed = Calibration(); var original = Seed("FiveMinutes");
        var acknowledgement = new TaskCompletionSource<ServiceResult<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        SeedFuturesBbSignalsCommand? captured = null; SeedFuturesEmaSignalsCommand? ema = null;
        actors.RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => { captured = call.Arg<SeedFuturesBbSignalsCommand>(); return new ValueTask<ServiceResult<Guid>>(acknowledgement.Task); });
        actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => { ema = call.Arg<SeedFuturesEmaSignalsCommand>(); return new ServiceOk<Guid>(ema.CommandId); });
        var work = EmaRegimeWarmupService.SeedEmaStateAsync(actors, seed.EntityId, seed.Observations, false, Scope(), default);
        Assert.NotNull(captured); Assert.Null(ema); Assert.False(work.IsCompleted);
        Assert.Equal(48, captured.Observations.Length);
        Assert.Equal(MessagePackSerializer.Serialize(original.Observations, MessagePackBinarySerializer.ContentOptions),
            MessagePackSerializer.Serialize(captured.Observations, MessagePackBinarySerializer.ContentOptions));
        var expected = new FuturesBbSignalCommandState(); var actual = new FuturesBbSignalCommandState();
        Assert.True(original.Execute(expected).Success); Assert.True(captured.Execute(actual).Success);
        Assert.Equal(MessagePackSerializer.Serialize(expected.FuturesBbSignal, MessagePackBinarySerializer.ContentOptions),
            MessagePackSerializer.Serialize(actual.FuturesBbSignal, MessagePackBinarySerializer.ContentOptions));
        Assert.Equal(MessagePackSerializer.Serialize(expected.FuturesBbCheckpoint, MessagePackBinarySerializer.ContentOptions),
            MessagePackSerializer.Serialize(actual.FuturesBbCheckpoint, MessagePackBinarySerializer.ContentOptions));
        acknowledgement.SetResult(new ServiceOk<Guid>(captured.CommandId)); await work;
        Assert.NotNull(ema); Assert.Same(seed.Observations, ema.Observations); Assert.Equal(300, ema.Observations.Length);
        Assert.True(ema.InitializeEma200 && ema.PostEvents);
    }

    [Fact]
    public async Task Cold_replay_band_rejection_prevents_ema200_initialization()
    {
        var actors = Substitute.For<IActorService>(); var seed = Calibration();
        actors.RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceFailed<Guid>(93, "full BB seed failed"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => EmaRegimeWarmupService.SeedEmaStateAsync(actors, seed.EntityId, seed.Observations, false, Scope(), default));
        await actors.DidNotReceive().RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public async Task Resume_live_and_nonoverlap_paths_preserve_the_existing_ema_only_contract(bool resume, bool replay, bool nonoverlap)
    {
        var actors = Substitute.For<IActorService>(); var seed = Calibration();
        var entity = nonoverlap ? new FuturesTradeSessionBarEntityId(seed.EntityId.MarketSeriesIdentity, TimeFrameType.Weekly) : seed.EntityId;
        SeedFuturesEmaSignalsCommand? captured = null;
        actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => { captured = call.Arg<SeedFuturesEmaSignalsCommand>(); return new ServiceOk<Guid>(captured.CommandId); });
        await EmaRegimeWarmupService.SeedEmaStateAsync(actors, entity, seed.Observations, resume, replay ? Scope() : null, default);
        await actors.DidNotReceive().RequestAsync<SeedFuturesBbSignalsCommand, FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesBbSignalsCommand>(), Arg.Any<CancellationToken>());
        Assert.NotNull(captured); Assert.Same(seed.Observations, captured.Observations); Assert.Equal(!resume, captured.InitializeEma200);
    }

    static ApplicationAnalyticsScope Scope()
    {
        var clock = new ReplayTimeProvider(new DateTimeOffset(2026, 11, 3, 23, 5, 2, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        return ApplicationAnalyticsScope.ForEsDailyReplay(clock);
    }
    static SeedFuturesEmaSignalsCommand Calibration()
    {
        using var fixture = Fixture();
        return Decode<SeedFuturesEmaSignalsCommand>(fixture.RootElement.GetProperty("EmaCalibrationSeeds")[0]);
    }

    static JsonDocument Fixture() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "captured-startup-bb-seed-race-v1.json")));
    static SeedFuturesBbSignalsCommand Seed(string period)
    {
        using var fixture = Fixture();
        return Decode<SeedFuturesBbSignalsCommand>(fixture.RootElement.GetProperty("Seeds").EnumerateArray().Single(x => x.GetProperty("Period").GetString() == period));
    }
    static T Decode<T>(JsonElement row)
    {
        var bytes = Convert.FromBase64String(row.GetProperty("PayloadBase64").GetString()!);
        Assert.Equal(row.GetProperty("PayloadBytes").GetInt32(), bytes.Length);
        Assert.Equal(row.GetProperty("PayloadSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return MessagePackSerializer.Deserialize<T>(bytes, MessagePackBinarySerializer.ContentOptions);
    }
}
