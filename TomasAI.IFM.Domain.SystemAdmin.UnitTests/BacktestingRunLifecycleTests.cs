using MessagePack;
using System.Buffers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.UnitTests;

public sealed class BacktestingRunLifecycleTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 6, 20, 0, 0, TimeSpan.Zero);
    static readonly string Hash = new('a', 64);
    static StartSystemAdminBacktestingRunCommand Start() => new()
    {
        CommandId = Guid.NewGuid(), EntityId = new(Guid.NewGuid()), OperationId = Guid.NewGuid(), Generation = 1,
        EvidenceSha256 = Hash, RequestSha256 = Hash, TargetRegistrySha256 = Hash,
        InfrastructureInstance = new('b', 32), RequestedAtUtc = Now
    };
    static BacktestingRun Accepted(StartSystemAdminBacktestingRunCommand? start = null) =>
        BacktestingRunComputation.Compute(start ?? Start(), null, Now).Run!;

    [Theory]
    [InlineData(BacktestingRunStage.Accepted)]
    [InlineData(BacktestingRunStage.Quiesced)]
    [InlineData(BacktestingRunStage.Reset)]
    [InlineData(BacktestingRunStage.Prepared)]
    [InlineData(BacktestingRunStage.Replaying)]
    [InlineData(BacktestingRunStage.Completed)]
    [InlineData(BacktestingRunStage.Failed)]
    public void DuplicateStartReturnsSameAttemptEvenAfterStageProgress(BacktestingRunStage stage)
    {
        var start = Start();
        var run = Accepted(start) with { Stage = stage, Revision = 5 };
        var duplicate = BacktestingRunComputation.Compute(start with { CommandId = Guid.NewGuid() }, run, Now.AddDays(1));
        Assert.True(duplicate.Accepted);
        Assert.True(duplicate.AlreadyApplied);
        Assert.Same(run, duplicate.Run);
    }

    [Fact]
    public void SameOperationCannotChangeRequestOrPhysicalTargets()
    {
        var start = Start();
        var run = Accepted(start);
        Assert.False(BacktestingRunComputation.Compute(start with { RequestSha256 = new('c', 64) }, run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(start with { TargetRegistrySha256 = new('c', 64) }, run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(start with { Generation = 2 }, run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(start with { OperationId = Guid.NewGuid() }, run, Now).Accepted);
    }

    [Fact]
    public void AcceptedStartRetainsItsExactPredecessorFenceAndRetriesCannotChangeIt()
    {
        var command = Start() with { PredecessorFenceRequired = true, PreviousRunId = Guid.NewGuid(), PreviousTargetSha256 = Hash };
        var run = Accepted(command);
        Assert.True(run.PredecessorFenceRequired); Assert.Equal(command.PreviousRunId, run.PreviousRunId);
        Assert.Equal(Hash, run.PreviousTargetSha256);
        Assert.True(BacktestingRunComputation.Compute(command, run, Now).AlreadyApplied);
        Assert.False(BacktestingRunComputation.Compute(command with { PreviousRunId = Guid.NewGuid() }, run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(command with { PreviousTargetSha256 = new('c', 64) }, run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(command with { PredecessorFenceRequired = false }, null, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(command with { PreviousRunId = command.EntityId.Value }, null, Now).Accepted);
        var first = command with { PreviousRunId = null, PreviousTargetSha256 = "" };
        Assert.True(BacktestingRunComputation.Compute(first, null, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(first with { PreviousTargetSha256 = Hash }, null, Now).Accepted);
    }

    [Fact]
    public void TailReplayCannotReplaceTheAcceptedPredecessorIdentity()
    {
        var accepted = Accepted(Start() with { PredecessorFenceRequired = true, PreviousRunId = Guid.NewGuid(), PreviousTargetSha256 = Hash });
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunAcceptedEvent
            { EntityId = accepted.Id, CommandId = accepted.LastCommandId, Run = accepted }, false));
        var next = accepted with { Revision = 2, Stage = BacktestingRunStage.Quiesced, PreviousRunId = Guid.NewGuid() };
        Assert.False(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunQuiescenceRecordedEvent
            { EntityId = accepted.Id, CommandId = next.LastCommandId, Run = next }, false));
        Assert.Equal(accepted, state.Run);
    }

    [Fact]
    public void HistoricalMessagePackShapesRemainReadableWithoutInventingAPredecessor()
    {
        static byte[] Prefix(byte[] bytes, int length)
        {
            var reader = new MessagePackReader(bytes); Assert.True(reader.ReadArrayHeader() >= length);
            var output = new System.Buffers.ArrayBufferWriter<byte>(); var writer = new MessagePackWriter(output);
            writer.WriteArrayHeader(length);
            for (var index = 0; index < length; index++) writer.WriteRaw(reader.ReadRaw().ToArray());
            writer.Flush(); return output.WrittenSpan.ToArray();
        }
        var start = Start(); var current = Accepted(start);
        var oldCommand = MessagePackSerializer.Deserialize<StartSystemAdminBacktestingRunCommand>(Prefix(MessagePackSerializer.Serialize(start), 12));
        var oldRun = MessagePackSerializer.Deserialize<BacktestingRun>(Prefix(MessagePackSerializer.Serialize(current), 13));
        Assert.False(oldRun.PredecessorFenceRequired); Assert.Null(oldRun.PreviousRunId);
        Assert.True(BacktestingRunComputation.Compute(oldCommand, oldRun, Now).AlreadyApplied);
        Assert.True(BacktestingRunComputation.Compute(oldCommand, null, Now).Accepted);
    }

    [Fact]
    public void ResetRequiresCommittedQuiescenceAndMatchingGenerationAndRevision()
    {
        var run = Accepted();
        RecordSystemAdminBacktestingRunResetCommand Reset(long revision, long generation) => new()
        {
            CommandId = Guid.NewGuid(), EntityId = run.Id, ExpectedRevision = revision, Generation = generation,
            EvidenceSha256 = Hash, RequestedAtUtc = Now
        };
        Assert.False(BacktestingRunComputation.Compute(Reset(1, 1), run, Now).Accepted);
        run = run with { Stage = BacktestingRunStage.Quiesced, Revision = 2 };
        Assert.False(BacktestingRunComputation.Compute(Reset(1, 1), run, Now).Accepted);
        Assert.False(BacktestingRunComputation.Compute(Reset(2, 2), run, Now).Accepted);
        var change = BacktestingRunComputation.Compute(Reset(2, 1), run, Now);
        Assert.True(change.Accepted);
        Assert.Equal(BacktestingRunStage.Reset, change.Run!.Stage);
        Assert.Equal(3, change.Run.Revision);
    }

    [Theory]
    [InlineData(BacktestingRunStage.Accepted, false)]
    [InlineData(BacktestingRunStage.Quiesced, false)]
    [InlineData(BacktestingRunStage.Reset, false)]
    [InlineData(BacktestingRunStage.Prepared, true)]
    [InlineData(BacktestingRunStage.Replaying, false)]
    [InlineData(BacktestingRunStage.Completed, false)]
    public void ReplayCannotStartBeforePreparationOrResumeAStartedRun(BacktestingRunStage stage, bool expected)
    {
        var run = Accepted() with { Stage = stage, Revision = 4 };
        var command = new BeginSystemAdminBacktestingReplayCommand
        {
            CommandId = Guid.NewGuid(), EntityId = run.Id, ExpectedRevision = 4, Generation = 1,
            EvidenceSha256 = Hash, RequestedAtUtc = Now
        };
        Assert.Equal(expected, BacktestingRunComputation.Compute(command, run, Now).Accepted);
    }

    [Theory]
    [InlineData(BacktestingRunStage.Accepted)]
    [InlineData(BacktestingRunStage.Quiesced)]
    [InlineData(BacktestingRunStage.Reset)]
    [InlineData(BacktestingRunStage.Prepared)]
    [InlineData(BacktestingRunStage.Replaying)]
    public void StopIsAvailableDuringPreparationAndReplay(BacktestingRunStage stage)
    {
        var run = Accepted() with { Stage = stage };
        var stop = new StopSystemAdminBacktestingRunCommand
        {
            CommandId = Guid.NewGuid(), EntityId = run.Id, ExpectedRevision = 1, Generation = 1,
            EvidenceSha256 = Hash, RequestedAtUtc = Now
        };
        var stopping = BacktestingRunComputation.Compute(stop, run, Now).Run!;
        Assert.Equal(BacktestingRunStage.Stopping, stopping.Stage);
        var stopped = new RecordSystemAdminBacktestingRunStoppedCommand
        {
            CommandId = Guid.NewGuid(), EntityId = run.Id, ExpectedRevision = 2, Generation = 1,
            EvidenceSha256 = Hash, RequestedAtUtc = Now
        };
        Assert.False(BacktestingRunComputation.Compute(stopped with { ExpectedRevision = 1 }, run, Now).Accepted);
        Assert.Equal(BacktestingRunStage.Stopped, BacktestingRunComputation.Compute(stopped, stopping, Now).Run!.Stage);
    }

    [Fact]
    public void StartHandlerAppliesOneEventAndDuplicateDoesNotAppendOrPerformIO()
    {
        var repository = Substitute.For<IEventSourceActorStateRepository<BacktestingRunCommandState>>();
        var projector = Substitute.For<IEventProjector<SystemAdminBacktestingRunCommandActor>>();
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(Now);
        var context = new SystemAdminBacktestingRunCommandContext(Substitute.For<IActorSupervisor>(), repository, projector,
            NullLogger<SystemAdminBacktestingRunCommandActor>.Instance, clock);
        var command = Start();
        var state = new BacktestingRunCommandState();
        command.Execute(context, state);
        var source = Assert.IsType<SystemAdminBacktestingRunAcceptedEvent>(Assert.Single(state.Events));
        Assert.Equal(Now, source.Run!.AcceptedAtUtc);
        Assert.Equal(command.OperationId, source.Run.OperationId);
        command.Execute(context, state);
        Assert.Single(state.Events);
        Assert.Empty(repository.ReceivedCalls());
        Assert.Empty(projector.ReceivedCalls());
        var roundTrip = MessagePackSerializer.Deserialize<SystemAdminBacktestingRunAcceptedEvent>(MessagePackSerializer.Serialize(source));
        var replayed = new BacktestingRunCommandState();
        replayed.ReplayEvents(new DomainEventCollection { roundTrip });
        Assert.Equal(state.Run, replayed.Run);
        Assert.Empty(replayed.Events);
    }

    [Fact]
    public void LatestSnapshotAndTailPreserveImmutableRunTargetsAndRevisionFences()
    {
        var run = Accepted() with { Revision = 4, Stage = BacktestingRunStage.Prepared };
        var commandId = Guid.NewGuid();
        var later = run with { Revision = 5, Stage = BacktestingRunStage.Replaying, LastCommandId = commandId };
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunPreparationRecordedEvent
            { EntityId = run.Id, CommandId = run.LastCommandId, Run = run }, true));
        var source = new SystemAdminBacktestingRunReplayStartedEvent { EntityId = run.Id, CommandId = commandId, Run = later };
        Assert.True(state.ApplyCheckpointEvent(source, false));
        Assert.False(state.ApplyCheckpointEvent(source, false));
        Assert.False(state.ApplyCheckpointEvent(source with { Run = later with { Revision = 6, Generation = 2 } }, false));
        Assert.False(state.ApplyCheckpointEvent(source with { Run = later with { Revision = 6, TargetRegistrySha256 = new('b', 64) } }, false));
        Assert.Equal(later, state.Run);
    }

    [Fact]
    public void CreationThenActualResetCheckpointCanRecoverAndAcceptNormalStopWithoutRewritingHistory()
    {
        var accepted = Accepted(Start() with { PredecessorFenceRequired = true, PreviousRunId = Guid.NewGuid(), PreviousTargetSha256 = Hash });
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunAcceptedEvent
            { EntityId = accepted.Id, CommandId = accepted.LastCommandId, Run = accepted }, false));
        var reset = accepted with { Stage = BacktestingRunStage.Reset, Revision = 3, LastCommandId = Guid.NewGuid(), UpdatedAtUtc = Now.AddSeconds(2) };
        var checkpoint = new SystemAdminBacktestingRunResetRecordedEvent { EntityId = reset.Id, CommandId = reset.LastCommandId, Run = reset };
        Assert.False(state.ApplyCheckpointEvent(checkpoint, false)); // A normal tail cannot skip Quiesced.
        Assert.True(state.ApplyCheckpointEvent(checkpoint, true)); // Actual repository path: creation v1 + complete latest v3.
        var stop = new StopSystemAdminBacktestingRunCommand { EntityId = reset.Id, CommandId = Guid.NewGuid(), Generation = reset.Generation,
            ExpectedRevision = reset.Revision, EvidenceSha256 = Hash, RequestedAtUtc = Now.AddSeconds(3) };
        var stopped = BacktestingRunComputation.Compute(stop, state.Run, stop.RequestedAtUtc);
        Assert.True(stopped.Accepted); Assert.Equal(BacktestingRunStage.Stopping, stopped.Run!.Stage); Assert.Equal(4, stopped.Run.Revision);
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunStopRequestedEvent
            { EntityId = stopped.Run.Id, CommandId = stopped.Run.LastCommandId, Run = stopped.Run }, false));
        Assert.Equal(accepted.OperationId, state.Run!.OperationId); Assert.Equal(accepted.TargetRegistrySha256, state.Run.TargetRegistrySha256);
    }

    [Theory]
    [InlineData("run")][InlineData("generation")][InlineData("operation")][InlineData("request")][InlineData("target")]
    [InlineData("instance")][InlineData("accepted")][InlineData("predecessor")]
    public void CreationCheckpointGapStillRejectsChangedImmutableIdentity(string mutation)
    {
        var accepted = Accepted(Start() with { PredecessorFenceRequired = true, PreviousRunId = Guid.NewGuid(), PreviousTargetSha256 = Hash });
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunAcceptedEvent
            { EntityId = accepted.Id, CommandId = accepted.LastCommandId, Run = accepted }, false));
        var reset = accepted with { Stage = BacktestingRunStage.Reset, Revision = 3, LastCommandId = Guid.NewGuid(), UpdatedAtUtc = Now.AddSeconds(2) };
        reset = mutation switch { "run" => reset with { Id = new(Guid.NewGuid()) }, "generation" => reset with { Generation = 2 },
            "operation" => reset with { OperationId = Guid.NewGuid() }, "request" => reset with { RequestSha256 = new('c', 64) },
            "target" => reset with { TargetRegistrySha256 = new('c', 64) }, "instance" => reset with { InfrastructureInstance = new('c', 32) },
            "accepted" => reset with { AcceptedAtUtc = Now.AddSeconds(1) }, _ => reset with { PreviousRunId = Guid.NewGuid() } };
        Assert.False(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunResetRecordedEvent
            { EntityId = reset.Id, CommandId = reset.LastCommandId, Run = reset }, true));
        Assert.Same(accepted, state.Run);
    }

    [Fact]
    public void CheckpointCannotReplaceAlreadyProgressedState()
    {
        var accepted = Accepted(); var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunAcceptedEvent
            { EntityId = accepted.Id, CommandId = accepted.LastCommandId, Run = accepted }, false));
        var quiesced = accepted with { Stage = BacktestingRunStage.Quiesced, Revision = 2 };
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunQuiescenceRecordedEvent
            { EntityId = accepted.Id, CommandId = quiesced.LastCommandId, Run = quiesced }, false));
        var later = accepted with { Stage = BacktestingRunStage.Prepared, Revision = 4 };
        Assert.False(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunPreparationRecordedEvent
            { EntityId = accepted.Id, CommandId = later.LastCommandId, Run = later }, true));
        Assert.Equal(quiesced, state.Run);
    }

    [Fact]
    public async Task ActualRepositoryCreationPlusVersionThreeCheckpointRestoresCommittedHeadAndCanFailInterruptedRun()
    {
        var accepted = Accepted(); var reset = accepted with { Stage = BacktestingRunStage.Reset, Revision = 3,
            LastCommandId = Guid.NewGuid(), UpdatedAtUtc = Now.AddSeconds(2) };
        IEvent creation = new SystemAdminBacktestingRunAcceptedEvent { EntityId = accepted.Id, CommandId = accepted.LastCommandId, Run = accepted };
        IEvent latest = new SystemAdminBacktestingRunResetRecordedEvent { EntityId = reset.Id, CommandId = reset.LastCommandId, Run = reset };
        EventStreamReadModel Row(IEvent value, long version) => new() { StreamVersion = version, EventVersion = version,
            EventTypeName = EventWriteIdentityRegistry.Default.GetIdentity(value.GetType()).EventTypeName,
            EventData = EventLogMessagePackCodec.Shared.Serialize(value) };
        var rows = new[] { Row(creation, 1), Row(latest, 3) };
        var source = Substitute.For<IEventSourceActorDbContext>();
        source.GetEventStreamIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(35L));
        source.MapReduceActorEventStreamFromCreationWithCheckpointsAsync<BacktestingRunCommandState>(35, Arg.Any<IReadOnlyList<Type>>(),
            Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(), Arg.Any<CancellationToken>()).Returns(call =>
        { call.Arg<Action<IEnumerable<EventStreamReadModel>>>()(rows); return ValueTask.CompletedTask; });
        var factory = Substitute.For<IEventSourceActorStateFactory>(); factory.CreateState<BacktestingRunCommandState>().Returns(_ => new BacktestingRunCommandState());
        var repository = new BacktestingRunStateRepository(factory, source, Substitute.For<IActorService>(),
            Substitute.For<IEventProjector<SystemAdminBacktestingRunCommandActor>>(), NullLogger<BacktestingRunStateRepository>.Instance,
            Substitute.For<IBacktestingDbWriteContext>(), Substitute.For<IPostgresEventTransaction>());
        var command = new FailSystemAdminBacktestingRunCommand { EntityId = reset.Id, CommandId = Guid.NewGuid(), Generation = reset.Generation,
            ExpectedRevision = 3, EvidenceSha256 = Hash, RequestedAtUtc = Now.AddSeconds(3), Detail = "Recovered interrupted worker after proven exit.",
            Subject = new(ActorType.Command, FailSystemAdminBacktestingRunCommand.Actor, FailSystemAdminBacktestingRunCommand.Verb, reset.Id.Format()) };
        var restored = await repository.LoadStateAsync(command);
        Assert.Equal(reset, restored.Run); Assert.Equal(3, restored.CommittedStreamVersion); Assert.Empty(restored.Events);
        var failed = BacktestingRunComputation.Compute(command, restored.Run, command.RequestedAtUtc);
        Assert.True(failed.Accepted); Assert.Equal(BacktestingRunStage.Failed, failed.Run!.Stage); Assert.Equal(4, failed.Run.Revision);
        Assert.Equal(new long[] { 1, 3 }, rows.Select(row => row.StreamVersion)); // Stored history is untouched.
    }

    [Fact]
    public void ControlActorIsOutsideDevelopmentAutoDiscoveryAssembly()
    {
        Assert.NotEqual(SystemAdminActorAssembly.Current, typeof(SystemAdminBacktestingRunCommandActor).Assembly);
        Assert.DoesNotContain(typeof(SystemAdminBacktestingRunCommandActor), SystemAdminActorAssembly.Current.GetTypes());
    }

    [Fact]
    public void TailReplayCannotSkipPreparationEvenWithConsecutiveRevision()
    {
        var run = Accepted();
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunAcceptedEvent
            { EntityId = run.Id, CommandId = run.LastCommandId, Run = run }, false));
        var skipped = run with { Revision = 2, Stage = BacktestingRunStage.Replaying };
        Assert.False(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunReplayStartedEvent
            { EntityId = run.Id, CommandId = run.LastCommandId, Run = skipped }, false));
        Assert.Equal(run, state.Run);
    }

    [Fact]
    public void CheckpointCannotOverwriteLoadedStateOrResurrectTerminalAttempt()
    {
        var terminal = Accepted() with { Revision = 2, Stage = BacktestingRunStage.Failed };
        var state = new BacktestingRunCommandState();
        Assert.True(state.ApplyCheckpointEvent(new SystemAdminBacktestingRunFailedEvent
            { EntityId = terminal.Id, CommandId = terminal.LastCommandId, Run = terminal }, true));
        var later = terminal with { Revision = 3, Stage = BacktestingRunStage.Quiesced };
        var source = new SystemAdminBacktestingRunQuiescenceRecordedEvent
            { EntityId = terminal.Id, CommandId = terminal.LastCommandId, Run = later };
        Assert.False(state.ApplyCheckpointEvent(source, false));
        Assert.False(state.ApplyCheckpointEvent(source, true));
        Assert.Equal(terminal, state.Run);
    }

    [Fact]
    public void ActorConstructionStartsNoBusinessProcessing()
    {
        var repository = Substitute.For<IEventSourceActorStateRepository<BacktestingRunCommandState>>();
        var projector = Substitute.For<IEventProjector<SystemAdminBacktestingRunCommandActor>>();
        var context = new SystemAdminBacktestingRunCommandContext(Substitute.For<IActorSupervisor>(), repository, projector,
            NullLogger<SystemAdminBacktestingRunCommandActor>.Instance, TimeProvider.System);
        _ = new SystemAdminBacktestingRunCommandActor(context);
        Assert.Empty(repository.ReceivedCalls());
        Assert.Empty(projector.ReceivedCalls());
        Assert.Equal(9, SystemAdminBacktestingRunCommandActor.SupportedCommandTypes.Count);
    }
}
