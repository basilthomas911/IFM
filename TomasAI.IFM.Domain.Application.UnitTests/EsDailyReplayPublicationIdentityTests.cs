using System.Reflection;
using System.Security.Cryptography;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Workflow;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Actual selected position production sends are checked by the unchanged replay registry with serialized wire hashes. No broker/database/live activity.</summary>
public sealed class EsDailyReplayPublicationIdentityTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
    sealed class Fixture
    {
        public ReplayTimeProvider Clock = new(At, new(Guid.NewGuid(), 1));
        public ReplayCausalBarrier Barrier; public ReplayCausalWorkRegistry Registry; public ReplayCausalBarrier.Work Root;
        public Fixture() { Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Registry.RequireFrames(); Root = Barrier.BeginFrame(Clock.Identity, 1); }
        public string Register<T>(T message, ActorSubject subject) where T : class
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(message)));
            var origin = MessageOrigins.Get(message)!;
            Registry.PreparePublication(origin, subject, hash)!.ConfirmPublished();
            Registry.AdmitPublication(origin, subject, hash, [])!.ConfirmAdmitted();
            return hash;
        }
    }
    static FuturesPositionChangedEvent Source() => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(),
        EntityId = StrategyPositionId.Create(new(101, 701, 1, 1), TradeStrategyKind.FuturesOutright),
        State = new() { Id = StrategyPositionId.Create(new(101, 701, 1, 1), TradeStrategyKind.FuturesOutright), IsOpen = true,
            StrategyKind = TradeStrategyKind.FuturesOutright, AsOfUtc = At.UtcDateTime, RouteGeneration = 1, PositionSequence = 1,
            DailyFuturesEntry = new() { DcTriggerId = Guid.NewGuid(), ContractId = "ES20261218", ValueDate = new(2026, 11, 4), DcAtUtc = At.UtcDateTime, DcPrice = 6000, Threshold = 10 } },
        Subject = new(ActorType.Event, "FuturesTradePositionEvent", "PositionChanged", "controlled-position")
    };

    [Fact]
    public async Task Actual_position_projection_send_has_new_stable_identity_and_wire_drift_still_fails()
    {
        var f = new Fixture(); var source = Source();
        using (f.Registry.EnterRoot(f.Root))
        {
            var original = MessageOrigins.Capture(source, f.Clock); f.Register(source, source.Subject);
            var oldForward = MessageOrigins.Copy(source, source with { Subject = new(ActorType.Realtime, "FuturesTradePositionRealtime", source.Subject.Verb, source.EntityId.Format()) });
            Assert.Contains("REPLAY.PUBLICATION_IDENTITY_CHANGED", Assert.Throws<InvalidOperationException>(() => f.Register(oldForward, oldForward.Subject)).Message);
            var context = Substitute.For<ICommandActorContext>(); var sent = new List<FuturesPositionChangedEvent>();
            context.SendAsync<FuturesPositionChangedEvent, StrategyPositionId>(Arg.Any<FuturesPositionChangedEvent>()).Returns(call =>
            { var value = call.Arg<FuturesPositionChangedEvent>(); sent.Add(value); f.Register(value, value.Subject); return ValueTask.CompletedTask; });
            var type = typeof(FuturesPositionChanged).Assembly.GetType("TomasAI.IFM.Domain.Trade.Futures.Position.Model.PositionProjectionActions")!;
            var method = type.GetMethod("PublishTradePlanUpdateAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            await (ValueTask)method.Invoke(null, [context, source, "FuturesTradePositionRealtime"])!;
            await (ValueTask)method.Invoke(null, [context, source, "FuturesTradePositionRealtime"])!;
            Assert.Equal(2, sent.Count); Assert.NotEqual(original.ReplayMessageId, MessageOrigins.Get(sent[0])!.ReplayMessageId);
            Assert.Equal(original.ReplayFrameId, MessageOrigins.Get(sent[0])!.ReplayFrameId);
            Assert.Equal(MessageOrigins.Get(sent[0]), MessageOrigins.Get(sent[1]));
            var changed = MessageOrigins.Copy(sent[0], sent[0] with { State = sent[0].State with { PositionSequence = 99 } });
            Assert.Throws<InvalidOperationException>(() => f.Register(changed, changed.Subject));
        }
        f.Root.CompleteAfterDurableEffectsRegistered(); await f.Barrier.WaitForQuiescenceAsync(default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Actual_daily_position_plan_and_durable_exit_dispatch_preserve_replay_or_legacy_origins(bool replay)
    {
        var f = new Fixture(); var source = Source(); var context = Substitute.For<IFuturesTradePositionRealtimeContext>();
        context.TimeProvider.Returns(f.Clock); context.Parameters.Returns(new TradePlanParameters());
        using var exits = new DailyFuturesExitIntents(); context.ExitIntents.Returns(exits);
        UpdateFuturesTradePlanCommand? plan = null; StartFuturesExitPositionWorkflowCommand? exit = null;
        context.RequestFunctionAsync<UpdateFuturesTradePlanCommand, FuturesTradePlanId, FunctionResult<FuturesTradePlanUpdatedEvent, TradePlanFailedEvent<FuturesTradePlanId>>>(Arg.Any<UpdateFuturesTradePlanCommand>())
            .Returns(call =>
            {
                plan = call.Arg<UpdateFuturesTradePlanCommand>(); if (replay) f.Register(plan, plan.Subject);
                var completed = new FuturesTradePlanUpdatedEvent { Id = plan.CommandId, CommandId = plan.CommandId, EntityId = plan.EntityId,
                    SourceEventId = plan.SourceEventId, RequestFingerprint = plan.Fingerprint(), Plan = new() { Position = plan.Position,
                        ValueDate = plan.EntityId.ValueDate, State = TradePlanState.ExitRequired, Action = TradePlanAction.ExitAtMarket,
                        RequiresExit = true, ReasonCode = "controlled", CalculatedAtUtc = plan.RequestedAtUtc } };
                return ValueTask.FromResult<ServiceResult<FunctionResult<FuturesTradePlanUpdatedEvent, TradePlanFailedEvent<FuturesTradePlanId>>>>(
                    new ServiceOk<FunctionResult<FuturesTradePlanUpdatedEvent, TradePlanFailedEvent<FuturesTradePlanId>>>(FunctionResult<FuturesTradePlanUpdatedEvent, TradePlanFailedEvent<FuturesTradePlanId>>.Complete(completed)));
            });
        context.RequestAsync<StartFuturesExitPositionWorkflowCommand, ExitPositionWorkflowId>(Arg.Any<StartFuturesExitPositionWorkflowCommand>()).Returns(call =>
        { exit = call.Arg<StartFuturesExitPositionWorkflowCommand>(); if (replay) f.Register(exit, exit.Subject); return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceOk<GuidResult>(new(exit.CommandId))); });
        using (f.Registry.EnterRoot(f.Root))
        {
            var original = replay ? MessageOrigins.Capture(source, f.Clock) : new MessageOrigin(At, "system");
            if (replay) f.Register(source, source.Subject); else MessageOrigins.Restore(source, original);
            await source.ExecuteAsync(context);
            Assert.NotNull(plan); Assert.NotNull(exit);
            Assert.Equal(original.ReplayFrameId, MessageOrigins.Get(plan!)!.ReplayFrameId);
            Assert.Equal(original.ReplayFrameId, MessageOrigins.Get(exit!)!.ReplayFrameId);
            if (replay)
            {
                Assert.Equal(original.ReplayMessageId, MessageOrigins.Get(plan!)!.CausationId);
                Assert.Equal(MessageOrigins.Get(plan!)!.ReplayMessageId, MessageOrigins.Get(exit!)!.CausationId);
                Assert.NotEqual(original.ReplayMessageId, MessageOrigins.Get(plan!)!.ReplayMessageId);
                Assert.NotEqual(MessageOrigins.Get(plan!)!.ReplayMessageId, MessageOrigins.Get(exit!)!.ReplayMessageId);
            }
            else
            {
                Assert.Equal(new MessageOrigin(At, "system", null, null, source.Id), MessageOrigins.Get(plan!));
                Assert.Equal(new MessageOrigin(At, "system", null, null, plan!.CommandId), MessageOrigins.Get(exit!));
            }
            Assert.Equal(original.OriginatedAtUtc, MessageOrigins.Get(exit!)!.OriginatedAtUtc);
            Assert.Equal(MessageOrigins.Get(exit!), MessageOrigins.Get(exits.Find(source.State)!.Command));
        }
        f.Root.CompleteAfterDurableEffectsRegistered(); await f.Barrier.WaitForQuiescenceAsync(default);
    }
}
