using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayActorMessageOriginScopeTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Received_origin_restores_the_frame_for_new_descendants_without_restamping_the_received_message()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        var barrier = new ReplayCausalBarrier(generation); var work = barrier.BeginFrame(generation, 1);
        var scope = new ReplayActorMessageOriginScope(clock, barrier); scope.RequireFrames();
        var original = new MessageOrigin(At.AddHours(-1), clock.ClockDomainId, generation.RunId, clock.WorkerGenerationId,
            Guid.NewGuid(), work.FrameId, Guid.NewGuid());
        var received = new Message(original);
        using (scope.Enter(received))
        {
            await Task.Yield();
            var child = MessageOrigins.Capture(new object(), clock);
            Assert.Equal(original.ReplayFrameId, child.ReplayFrameId); Assert.Equal(At, child.OriginatedAtUtc);
            Assert.Same(original, received.Origin); Assert.Equal(At.AddHours(-1), received.Origin.OriginatedAtUtc);
        }
        Assert.Null(clock.ReplayFrameId);
    }

    [Fact]
    public void Unframed_bootstrap_is_allowed_only_before_required_business_origin_admission()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(At, generation); var scope = new ReplayActorMessageOriginScope(clock, new(generation));
        Assert.Null(scope.Enter(new Message(null)));
        scope.RequireFrames();
        Assert.Throws<InvalidDataException>(() => scope.Enter(new Message(null)));
        Assert.Throws<InvalidDataException>(() => scope.EnterBatch([new Message(null)]));
        Assert.Null(clock.ReplayFrameId);
    }

    [Fact]
    public void Batch_cannot_mix_frames_clock_domains_or_worker_generations()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        var barrier = new ReplayCausalBarrier(generation); var work = barrier.BeginFrame(generation, 1);
        var scope = new ReplayActorMessageOriginScope(clock, barrier); scope.RequireFrames();
        var frame = work.FrameId;
        var first = new MessageOrigin(At, clock.ClockDomainId, generation.RunId, clock.WorkerGenerationId, replayFrameId: frame, replayMessageId: Guid.NewGuid());
        var different = new MessageOrigin(At, clock.ClockDomainId, generation.RunId, clock.WorkerGenerationId, replayFrameId: Guid.NewGuid(), replayMessageId: Guid.NewGuid());
        Assert.Throws<InvalidDataException>(() => scope.EnterBatch([new Message(first), new Message(different)]));
        different = new(At, "another-clock", generation.RunId, clock.WorkerGenerationId, replayFrameId: frame, replayMessageId: Guid.NewGuid());
        Assert.Throws<InvalidDataException>(() => scope.EnterBatch([new Message(first), new Message(different)]));
        different = new(At, clock.ClockDomainId, generation.RunId, Guid.NewGuid(), replayFrameId: frame, replayMessageId: Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => scope.Enter(new Message(different)));
        Assert.Null(clock.ReplayFrameId);
        using (scope.EnterBatch([new Message(first), new Message(first)])) Assert.Equal(frame, clock.ReplayFrameId);
        Assert.Null(clock.ReplayFrameId);
        work.CompleteAfterDurableEffectsRegistered();
        Assert.Throws<InvalidOperationException>(() => scope.Enter(new Message(first)));
    }

    sealed class Message(MessageOrigin? origin) : IActorMessage
    {
        public MessageOrigin? Origin => origin;
        public ActorSubject Subject => new(ActorType.Event, "Scope", "Observe", "42");
        public ActorSubject ReplySubject { get; set; } = default!;
        public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => null;
        public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => null;
        public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => null;
        public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class => ValueTask.CompletedTask;
        public void ReleasePayload() { }
        public void Dispose() { }
    }
}
