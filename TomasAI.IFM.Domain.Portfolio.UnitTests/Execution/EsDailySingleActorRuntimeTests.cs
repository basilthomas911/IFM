using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

/// <summary>Isolated component tests: synthetic standing grant and broker callbacks, not full financial qualification.</summary>
public sealed partial class EsDailySingleActorRuntimeTests
{
    [Fact]
    public async Task MatchingClaimsWithStaleCanonicalHashRejectBeforeIdentifierAllocation()
    {
        var calculator = Substitute.For<TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.IEsDailyPortfolioRiskEvaluator>();
        calculator.Calculate(Arg.Any<EsDailyExecutionGrant>(), Arg.Any<EsDailyExecutionProposal>(), Arg.Any<DateTime>())
            .Returns(call =>
            {
                var original = call.Arg<EsDailyExecutionProposal>().Requirements;
                // Both hashes agree with the request, but the returned vector has changed.
                var value = original with { FeeReserve = original.FeeReserve - .01m, VariationReserve = original.VariationReserve + .01m };
                return new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyPortfolioRiskEvaluation(true,
                    "approved", value, new(Guid.NewGuid(), 2, new('a', 64), 1, original.ContentHash));
            });
        await using var fixture = await RuntimeFixture.Create(riskEvaluator: calculator);
        var revision = fixture.Actor.StateRevision;
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        Assert.Equal(revision, fixture.Actor.StateRevision);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        Assert.Equal(0, fixture.OpeningIds.Consumed);
        Assert.Equal(0, fixture.TradeIds.Consumed);
        await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwningPortfolioRiskRejectionOrConflictingCalculationCannotConsumeIdsOrSubmit(bool mismatch)
    {
        var calculator = Substitute.For<TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.IEsDailyPortfolioRiskEvaluator>();
        calculator.Calculate(Arg.Any<EsDailyExecutionGrant>(), Arg.Any<EsDailyExecutionProposal>(), Arg.Any<DateTime>())
            .Returns(call =>
            {
                var value = call.Arg<EsDailyExecutionProposal>().Requirements with { LossCharge = 1001m, ContentHash = "" };
                value = value with { ContentHash = TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model.CapacityAdmissionModel.Hash(value) };
                return new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyPortfolioRiskEvaluation(mismatch, "OwningPolicyRejected", value,
                    new(Guid.Parse("11000000-0000-0000-0000-000000000001"), 2, new('a', 64), 1, value.ContentHash));
            });
        await using var fixture = await RuntimeFixture.Create(riskEvaluator: calculator);
        var revision = fixture.Actor.StateRevision;
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        Assert.Equal(revision, fixture.Actor.StateRevision);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        Assert.Equal(0, fixture.OpeningIds.Consumed); Assert.Equal(0, fixture.TradeIds.Consumed);
        await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }
    [Fact]
    public async Task ShutdownRetainsOwnershipUntilAnAlreadyAdmittedDecoderFinishesAndNeverDispatchesIt()
    {
        await using var fixture = await RuntimeFixture.Create();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var input = new Input(fixture.Open()) { BeforeParse = () =>
        { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Decoder was not released."); } };
        var pending = Task.Run(async () => await fixture.Actor.HandleMessageAsync(input, input.Subject.ThreadId, default));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            var stopping = fixture.Actor.DisposeAsync().AsTask();
            await Task.Delay(25);
            Assert.False(stopping.IsCompleted);
            Assert.Equal("BusyDropped", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
            release.Set();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await stopping.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(fixture.Actor.IsPrepared);
            Assert.False(fixture.Actor.IsBusy);
            await fixture.Actor.DisposeAsync();
            await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
        }
        finally { release.Set(); await pending; }
    }

    [Fact]
    public async Task NoOpeningIsAdmittedWithoutAnAvailableProtectedClosingIdentifier()
    {
        await using var fixture = await RuntimeFixture.Create();
        fixture.ClosingIds.Exhausted = true;
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        Assert.Equal(0, fixture.OpeningIds.Consumed);
        Assert.Equal(0, fixture.TradeIds.Consumed);
        await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task LocalCallerCannotMutateGrantOrProposalArrayEvidenceWhileTheBrokerIsBlocked()
    {
        var stored = new System.Collections.Concurrent.ConcurrentQueue<EsDailyTradeExecutionChangedEvent>();
        await using var fixture = await RuntimeFixture.Create(commit: (events, _) =>
        { foreach (var value in events) stored.Enqueue(value); return Task.CompletedTask; });
        var acknowledged = new TaskCompletionSource<BrokerAcknowledgedSubmissionReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<BrokerOrderRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(call => { entered.TrySetResult(call.Arg<BrokerOrderRequest>()); return new(acknowledged.Task); });
        var command = fixture.Open();
        var origin = new MessageOrigin(new DateTimeOffset(EsDailyExecutionStateTests.Fixture.Now), "single-actor-test",
            Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(), Guid.NewGuid());
        MessageOrigins.Restore(command, origin);
        var pending = fixture.Actor.TryExecute(command);
        var request = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        command.Proposal!.Requirements.Exposures[0] = command.Proposal.Requirements.Exposures[0] with { Amount = 99999 };
        Assert.Equal(1m, fixture.Actor.OwnedState.Grant!.Envelope.Exposures[0].Amount);
        acknowledged.SetResult(new(true, request.OperationId, request.BrokerOrderId, 1, "accepted", EsDailyExecutionStateTests.Fixture.Now));
        Assert.Equal("Accepted", (await pending).Outcome);
        await WaitFor(() => stored.Any(x => x.Transition == EsDailyExecutionTransition.Reserved));
        Assert.Equal(1m, stored.Single(x => x.Transition == EsDailyExecutionTransition.Reserved).Proposal!.Requirements.Exposures[0].Amount);
        var sourceOrigin = MessageOrigins.Get(stored.Single(x => x.Transition == EsDailyExecutionTransition.Reserved));
        Assert.NotNull(sourceOrigin);
        Assert.Equal(origin.OriginatedAtUtc, sourceOrigin.OriginatedAtUtc);
        Assert.Equal(origin.ClockDomainId, sourceOrigin.ClockDomainId);
        Assert.Equal(origin.ReplayMessageId, sourceOrigin.CausationId);
    }

    [Fact]
    public async Task AReplacementActorRestoresItsOwnHistoryButCannotReplayAnOpeningOrArmFromTheCheckpoint()
    {
        var values = new EsDailyExecutionStateTests.Fixture();
        EsDailyTradeExecutionCheckpointEvent checkpoint;
        await using (var original = await RuntimeFixture.Create(suppliedValues: values))
        {
            original.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
                .Returns(call => ValueTask.FromResult(new BrokerAcknowledgedSubmissionReceipt(true,
                    call.Arg<BrokerOrderRequest>().OperationId, call.Arg<BrokerOrderRequest>().BrokerOrderId,
                    call.Arg<BrokerSubmissionIdentity>().OwnerEpoch, "accepted", EsDailyExecutionStateTests.Fixture.Now)));
            Assert.Equal("Accepted", (await original.Actor.TryExecute(original.Open())).Outcome);
            checkpoint = original.Actor.OwnedState.CaptureCheckpoint(
                EsDailyTradeExecutionCommandState.SourceStream(EsDailyExecutionStateTests.Fixture.Lane), EsDailyExecutionStateTests.Fixture.Now);
        }
        await using var replacement = await RuntimeFixture.Create(suppliedValues: values, recovered: checkpoint);
        Assert.Equal(checkpoint.SourceRevision, replacement.Actor.StateRevision);
        Assert.Single(replacement.Actor.OwnedState.Holds);
        Assert.False(replacement.Actor.IsPrepared);
        Assert.Equal("Rejected", (await replacement.Actor.TryExecute(replacement.Open())).Outcome);
        await replacement.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task WriterOutageBlocksOpeningsButPreservesFreshEvidenceAndOneClosingSubmission()
    {
        var failWrites = 0;
        await using var fixture = await RuntimeFixture.Create(commit: (_, _) =>
            Volatile.Read(ref failWrites) != 0 ? Task.FromException(new IOException("Injected writer outage")) : Task.CompletedTask);
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(call => ValueTask.FromResult(new BrokerAcknowledgedSubmissionReceipt(true,
                call.Arg<BrokerOrderRequest>().OperationId, call.Arg<BrokerOrderRequest>().BrokerOrderId,
                call.Arg<BrokerSubmissionIdentity>().OwnerEpoch, "accepted", EsDailyExecutionStateTests.Fixture.Now)));
        await WaitFor(() => fixture.sources.DurableRevision == fixture.Actor.StateRevision);
        Volatile.Write(ref failWrites, 1);
        var opening = fixture.Open();
        Assert.Equal("Accepted", (await fixture.Actor.TryExecute(opening)).Outcome);
        await WaitFor(() => fixture.sources.LastFailure is not null);
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        var hold = Assert.Single(fixture.Actor.OwnedState.Holds.Values);
        var positionGeneration = Guid.NewGuid();
        var normalized = fixture.Values.Exposure(2, [opening.Proposal!.IntentId]);
        normalized = normalized with { Evidence = normalized.Evidence! with { SignedPosition = 1, TradeId = hold.TradeId,
            PositionGeneration = positionGeneration, Contract = "ES-test" } };
        Assert.True(fixture.Actor.ApplyPreparedControl(normalized, fixture.permit).Success);
        var proposal = fixture.Values.Proposal() with { SignedQuantity = -1, ExistingTradeId = hold.TradeId,
            PositionGeneration = positionGeneration, SnapshotRevision = 2 };
        var close = new SubmitEsDailyClosingCommand { CommandId = Guid.NewGuid(), EntityId = opening.EntityId,
            Subject = opening.Subject with { Verb = SubmitEsDailyClosingCommand.Verb },
            OwnerGeneration = opening.OwnerGeneration, Proposal = proposal };
        // An invalid close must not consume the protected ticket.
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(close with { Proposal = proposal with { SignedQuantity = 1 } })).Outcome);
        Assert.Equal(0, fixture.ClosingIds.Consumed);
        Assert.Equal("Accepted", (await fixture.Actor.TryExecute(close)).Outcome);
        Assert.Equal(1, fixture.ClosingIds.Consumed);
        await fixture.Broker.Received(2).SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
        Assert.False(fixture.sources.IsHealthy);
        Assert.True(fixture.Actor.OwnedState.Holds[proposal.IntentId].IsClosing);
        Volatile.Write(ref failWrites, 0);
        await WaitFor(() => fixture.sources.IsHealthy && fixture.sources.DurableRevision == fixture.Actor.StateRevision);
    }

    [Theory]
    [InlineData(EsDailyExecutionPolicy.MorningBull)]
    [InlineData(EsDailyExecutionPolicy.MorningBear)]
    [InlineData(EsDailyExecutionPolicy.AfternoonBullFade)]
    [InlineData(EsDailyExecutionPolicy.AfternoonBearExtension)]
    public async Task SuppliedOpeningAndClosingIntentsUseAcknowledgedEmulatorCallsAndReachFlat(EsDailyExecutionPolicy policy)
    {
        var ledger = new EmulatorLedger(new("test", "USD", 1_000_000m, .65m, TimeSpan.FromSeconds(2)), new Clock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await broker.CaptureSubmissionRecoveryAsync(new("test", 0, 0, 1000));
        await using var fixture = await RuntimeFixture.Create(actualBroker: broker, initialAccountCash: 1_000_000m);
        var direction = policy == EsDailyExecutionPolicy.MorningBull ? 1 : -1;
        var opening = fixture.Open();
        opening = opening with { Proposal = opening.Proposal! with { Strategy = policy, SignedQuantity = direction } };
        var opened = await fixture.Actor.TryExecute(opening);
        Assert.Equal("Accepted", opened.Outcome);
        Assert.True(ledger.TryMatch(opened.BrokerOrderId,
            [new("ES-test", 100m, 100m, 10, 10, EsDailyExecutionStateTests.Fixture.Now, 1, 1)]));
        var account = await broker.GetAccountSnapshotAsync();
        Assert.Equal(direction, Assert.Single(account.Positions).SignedQuantity);
        var hold = Assert.Single(fixture.Actor.OwnedState.Holds.Values);
        var generation = Guid.NewGuid();
        var observed = fixture.Values.Exposure(account.SourceSequence, [opening.Proposal!.IntentId]);
        observed = observed with { Evidence = observed.Evidence! with { SignedPosition = direction, TradeId = hold.TradeId,
            PositionGeneration = generation, Contract = "ES-test", ConfirmedCash = account.CashBalance } };
        Assert.True(fixture.Actor.ApplyPreparedControl(observed, fixture.permit).Success);
        var exitPrice = 100m + direction;
        var proposal = fixture.Values.Proposal() with { Strategy = policy, SignedQuantity = -direction,
            ExistingTradeId = hold.TradeId, PositionGeneration = generation, SnapshotRevision = account.SourceSequence,
            LimitPrice = exitPrice };
        var close = new SubmitEsDailyClosingCommand { CommandId = Guid.NewGuid(), EntityId = opening.EntityId,
            Subject = opening.Subject with { Verb = SubmitEsDailyClosingCommand.Verb }, OwnerGeneration = opening.OwnerGeneration,
            Proposal = proposal };
        var closed = await fixture.Actor.TryExecute(close);
        Assert.Equal("Accepted", closed.Outcome);
        Assert.True(ledger.TryMatch(closed.BrokerOrderId,
            [new("ES-test", exitPrice, exitPrice, 10, 10, EsDailyExecutionStateTests.Fixture.Now, 1, 2)]));
        var flat = await broker.GetAccountSnapshotAsync();
        Assert.Empty(flat.Positions);
        Assert.Equal(1_000_048.70m, flat.CashBalance);
        var terminal = fixture.Values.Exposure(flat.SourceSequence, [proposal.IntentId]);
        terminal = terminal with { Evidence = terminal.Evidence! with { ConfirmedCash = flat.CashBalance } };
        Assert.True(fixture.Actor.ApplyPreparedControl(terminal, fixture.permit).Success);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        var recovered = await broker.CaptureSubmissionRecoveryAsync(new("test", 1, 0, 1000));
        Assert.Equal(2, recovered.Orders.Length);
        Assert.All(recovered.Orders, order => Assert.True(order.Filled));
        Assert.Equal(2, ledger.Journal.Count(entry => entry.Kind == "Place"));
    }
    [Fact]
    [Trait("Category", "PerformanceQualification")]
    public async Task ReportsEarlyWarmedApprovedSubmissionLatencyAcrossAllFourPolicies()
    {
        var starts = new Dictionary<Guid, long>();
        var samples = new List<double>();
        var countingBroker = new CountingBroker((request, entered) =>
            {
                samples.Add(Stopwatch.GetElapsedTime(starts[request.OperationId], entered).TotalMicroseconds);
            });
        await using var fixture = await RuntimeFixture.Create(40_000, countingBroker);
        long revision = 1;
        for (var round = 0; round < 5500; round++)
        {
            if (round == 500) samples.Clear();
            await WaitFor(() => fixture.sources.AvailableSlots >= 6 && fixture.sources.IsHealthy);
            var strategy = (EsDailyExecutionPolicy)(round % 4);
            var direction = strategy == EsDailyExecutionPolicy.MorningBull ? 1 : -1;
            var opening = fixture.Open();
            opening = opening with { Proposal = opening.Proposal! with { Strategy = strategy, SignedQuantity = direction, SnapshotRevision = revision } };
            starts[opening.Proposal!.IntentId] = Stopwatch.GetTimestamp();
            Assert.Equal("Accepted", (await fixture.Actor.TryExecute(opening)).Outcome);
            starts.Remove(opening.Proposal.IntentId);
            var hold = Assert.Single(fixture.Actor.OwnedState.Holds.Values);
            var position = Guid.NewGuid();
            await WaitFor(() => fixture.sources.AvailableSlots >= 1);
            var observed = fixture.Values.Exposure(++revision, [opening.Proposal.IntentId]);
            observed = observed with { Evidence = observed.Evidence! with { SignedPosition = direction,
                TradeId = hold.TradeId, PositionGeneration = position, Contract = "ES-test" } };
            Assert.True(fixture.Actor.ApplyPreparedControl(observed, fixture.permit).Success);
            await WaitFor(() => fixture.sources.AvailableSlots >= 3);
            var proposal = fixture.Values.Proposal() with { Strategy = strategy, SignedQuantity = -direction,
                ExistingTradeId = hold.TradeId, PositionGeneration = position, SnapshotRevision = revision };
            var closing = new SubmitEsDailyClosingCommand { CommandId = Guid.NewGuid(), EntityId = opening.EntityId,
                Subject = opening.Subject with { Verb = SubmitEsDailyClosingCommand.Verb }, OwnerGeneration = opening.OwnerGeneration,
                Proposal = proposal };
            starts[proposal.IntentId] = Stopwatch.GetTimestamp();
            Assert.Equal("Accepted", (await fixture.Actor.TryExecute(closing)).Outcome);
            starts.Remove(proposal.IntentId);
            await WaitFor(() => fixture.sources.AvailableSlots >= 1);
            Assert.True(fixture.Actor.ApplyPreparedControl(fixture.Values.Exposure(++revision, [proposal.IntentId]), fixture.permit).Success);
        }
        Assert.Equal(10_000, samples.Count);
        var sorted = samples.Order().ToArray();
        var result = new { Scope = "Early single-actor component only; synthetic grant/broker/writer; no financial or P10 qualification",
            Count = sorted.Length, MedianMicroseconds = sorted[sorted.Length / 2], P95Microseconds = sorted[(int)(sorted.Length * .95)],
            P99Microseconds = sorted[(int)(sorted.Length * .99)], MaximumMicroseconds = sorted[^1], TargetP99Microseconds = 250,
            TargetMet = sorted[(int)(sorted.Length * .99)] <= 250, fixture.Actor.BusyDropped,
            MethodEntry = "First statement of handwritten counting broker; excludes mock-dispatch interception" };
        var root = Environment.GetEnvironmentVariable("IFM_ES_DAILY_PROBE_DIRECTORY")
            ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.test-results/es-daily-single-actor-implementation"));
        Directory.CreateDirectory(root);
#if DEBUG
        const string configuration = "debug";
#else
        const string configuration = "release";
#endif
        await File.WriteAllTextAsync(Path.Combine(root, $"early-core-latency-{configuration}.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        await File.WriteAllLinesAsync(Path.Combine(root, $"early-core-latency-{configuration}.csv"), samples.Select(value => value.ToString("F3", CultureInfo.InvariantCulture)));
        Assert.Equal(0, fixture.Actor.BusyDropped);
    }
    [Fact]
    public async Task AsynchronousBrokerAcknowledgmentKeepsOneCellBusyAndDropsAllCompetitors()
    {
        await using var fixture = await RuntimeFixture.Create();
        var completion = new TaskCompletionSource<BrokerAcknowledgedSubmissionReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        BrokerOrderRequest? request = null;
        BrokerSubmissionIdentity? identity = null;
        using var entered = new ManualResetEventSlim();
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(call => { request = call.Arg<BrokerOrderRequest>(); identity = call.Arg<BrokerSubmissionIdentity>(); entered.Set(); return new(completion.Task); });
        var first = fixture.Actor.TryExecute(fixture.Open());
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        for (var index = 0; index < 100; index++)
        {
            var dropped = fixture.Actor.TryExecute(fixture.Open());
            Assert.True(dropped.IsCompletedSuccessfully);
            Assert.Equal("BusyDropped", (await dropped).Outcome);
        }
        Assert.False(first.IsCompleted);
        Assert.True(fixture.Actor.IsBusy);
        completion.SetResult(new(true, request!.OperationId, request.BrokerOrderId, identity!.OwnerEpoch, "test-ack", EsDailyExecutionStateTests.Fixture.Now));
        Assert.Equal("Accepted", (await first.AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        Assert.Equal(100, fixture.Actor.BusyDropped);
        Assert.Single(fixture.Actor.OwnedState.Holds);
        await fixture.Broker.Received(1).SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
        Assert.Equal(1, fixture.OpeningIds.Consumed);
        Assert.Equal(1, fixture.TradeIds.Consumed);
        Assert.Equal(0, fixture.ClosingIds.Consumed);
    }

    [Fact]
    public async Task SynchronouslyBlockingBrokerCannotBlockTheIngressCallbackOrQueueCompetitors()
    {
        await using var fixture = await RuntimeFixture.Create();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(call =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test did not release synchronous broker.");
                var request = call.Arg<BrokerOrderRequest>(); var identity = call.Arg<BrokerSubmissionIdentity>();
                return ValueTask.FromResult(new BrokerAcknowledgedSubmissionReceipt(true, request.OperationId, request.BrokerOrderId,
                    identity.OwnerEpoch, "test-ack", EsDailyExecutionStateTests.Fixture.Now));
            });
        try
        {
            var first = new Input(fixture.Open());
            Assert.True(fixture.Actor.HandleMessageAsync(first, first.Subject.ThreadId, default).IsCompletedSuccessfully);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            for (var index = 0; index < 50; index++)
            {
                var message = new Input(fixture.Open());
                Assert.True(fixture.Actor.HandleMessageAsync(message, message.Subject.ThreadId, default).IsCompletedSuccessfully);
                Assert.True(message.Released);
                Assert.Equal(0, message.Parses);
            }
            Assert.Equal(50, fixture.Actor.BusyDropped);
        }
        finally { release.Set(); }
        await WaitFor(() => !fixture.Actor.IsBusy);
        Assert.Single(fixture.Actor.OwnedState.Holds);
        await fixture.Broker.Received(1).SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task LostAcknowledgmentRetainsRiskAndCannotBeRetriedWithNewIdentities()
    {
        await using var fixture = await RuntimeFixture.Create();
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(ValueTask.FromException<BrokerAcknowledgedSubmissionReceipt>(new IOException("lost reply")));
        Assert.Equal("Unresolved", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        Assert.False(fixture.Actor.IsPrepared);
        Assert.Single(fixture.Actor.OwnedState.Holds);
        Assert.Equal("Rejected", (await fixture.Actor.TryExecute(fixture.Open())).Outcome);
        await fixture.Broker.Received(1).SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task FakeOutcomeAndWrongHostPermitCannotForgeAcceptance()
    {
        await using var fixture = await RuntimeFixture.Create();
        var forged = fixture.Values.Outcome(Guid.NewGuid(), EsDailySubmissionDisposition.Accepted);
        Assert.Throws<InvalidOperationException>(() => fixture.Actor.HandleMessageAsync(new Input(forged), forged.Subject.ThreadId, default));
        Assert.False(fixture.Actor.ApplyPreparedControl(fixture.Values.Exposure(2, []), new()).Success);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task CacheOnlyIdentifierExhaustionRejectsWithoutCallingRefillOrBroker()
    {
        await using var fixture = await RuntimeFixture.Create();
        fixture.OpeningIds.Exhausted = true;
        var result = await fixture.Actor.TryExecute(fixture.Open());
        Assert.Equal("IdentifierCapacityUnavailable", result.Category);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        await fixture.Broker.DidNotReceive().SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default);
    }

    [Fact]
    public async Task DeadlineDoesNotReleaseBusyWhilePhysicalInvocationStillRuns()
    {
        await using var fixture = await RuntimeFixture.Create();
        var completion = new TaskCompletionSource<BrokerAcknowledgedSubmissionReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        BrokerOrderRequest? request = null; BrokerSubmissionIdentity? identity = null;
        fixture.Broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
            .Returns(call => { request = call.Arg<BrokerOrderRequest>(); identity = call.Arg<BrokerSubmissionIdentity>(); return new(completion.Task); });
        var first = fixture.Actor.TryExecute(fixture.Open());
        await WaitFor(() => !fixture.Actor.IsPrepared);
        Assert.True(fixture.Actor.IsBusy);
        Assert.False(first.IsCompleted);
        completion.SetResult(new(true, request!.OperationId, request.BrokerOrderId, identity!.OwnerEpoch, "late-ack", EsDailyExecutionStateTests.Fixture.Now));
        Assert.Equal("Accepted", (await first).Outcome);
        Assert.False(fixture.Actor.IsPrepared);
    }

    static async Task WaitFor(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!predicate()) await Task.Delay(5, timeout.Token);
    }

    sealed class RuntimeFixture : IAsyncDisposable
    {
        internal readonly EsDailyExecutionStateTests.Fixture Values;
        RuntimeFixture(EsDailyExecutionStateTests.Fixture? suppliedValues) => Values = suppliedValues ?? new();
        internal ITradeBroker Broker = Substitute.For<ITradeBroker>();
        internal readonly Pool OpeningIds = new(SequenceName.Trade_OrderId);
        internal readonly Pool ClosingIds = new(SequenceName.Trade_OrderId, 1_000_000);
        internal readonly Pool TradeIds = new(SequenceName.Trade_TradeId);
        internal readonly EsDailyExecutionSourceBuffer sources = new(64);
        internal readonly EsDailyExecutionHostPermit permit = new();
        readonly CancellationTokenSource stop = new();
        readonly ICommandActorContext<EsDailyTradeExecutionCommandActor> context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        Task writer = null!;
        internal EsDailyTradeExecutionCommandActor Actor = null!;
        internal static async Task<RuntimeFixture> Create(int maximumConsumed = 1000, ITradeBroker? actualBroker = null,
            decimal initialAccountCash = 10_000m,
            Func<IReadOnlyList<EsDailyTradeExecutionChangedEvent>, CancellationToken, Task>? commit = null,
            EsDailyExecutionStateTests.Fixture? suppliedValues = null, EsDailyTradeExecutionCheckpointEvent? recovered = null,
            TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.IEsDailyPortfolioRiskEvaluator? riskEvaluator = null)
        {
            var fixture = new RuntimeFixture(suppliedValues);
            if (actualBroker is null)
            {
                fixture.Broker.Environment.Returns(BrokerEnvironment.Emulator);
                fixture.Broker.AccountAlias.Returns("test");
                fixture.Broker.SupportsAcknowledgedSubmissionRecovery.Returns(true);
            }
            else fixture.Broker = actualBroker;
            fixture.context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
            var bootstrap = new ActorSystemBootstrap();
            bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
            if (recovered is not null) fixture.sources.InitializeCommittedRevision(recovered.SourceRevision);
            fixture.writer = fixture.sources.RunWriterAsync(commit ?? ((_, _) => Task.CompletedTask), fixture.stop.Token);
            fixture.Actor = new(fixture.context, fixture.Broker, fixture.OpeningIds, fixture.ClosingIds, fixture.TradeIds,
                fixture.sources, new(true, EsDailyExecutionStateTests.Fixture.Lane, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)),
                fixture.permit, bootstrap, riskEvaluator ?? new SuppliedVectorRiskEvaluator(), NullLogger<EsDailyTradeExecutionCommandActor>.Instance, new Clock());
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)fixture.Actor).OnStartup(fixture.context);
            if (recovered is not null)
            {
                Assert.True(fixture.Actor.RestorePreparedHistory(recovered, [], recovered.SourceRevision, fixture.permit).Success);
                return fixture;
            }
            var arm = new ArmEsDailyExecutionCommand
            {
                CommandId = Guid.NewGuid(), EntityId = new(EsDailyExecutionStateTests.Fixture.Lane), OwnerGeneration = fixture.Values.Generation,
                Subject = new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, EsDailyExecutionStateTests.Fixture.Lane),
                Grant = fixture.Values.Grant with { MaximumConsumedIntents = maximumConsumed, InitialAccountCash = initialAccountCash }, BrokerOwnerEpoch = 1, RecoveryCommitRevision = 1
            };
            Assert.True(fixture.Actor.ApplyPreparedControl(arm, fixture.permit).Success);
            var initial = fixture.Values.Exposure(1, []);
            initial = initial with { Evidence = initial.Evidence! with { ConfirmedCash = initialAccountCash } };
            Assert.True(fixture.Actor.ApplyPreparedControl(initial, fixture.permit).Success);
            return fixture;
        }
        internal SubmitEsDailyOpeningCommand Open() => Values.Opening(Values.Proposal()) with { OrderId = 0, TradeId = 0 };
        public async ValueTask DisposeAsync()
        {
            await Actor.DisposeAsync();
            stop.Cancel();
            try { await writer; } catch (OperationCanceledException) { }
            stop.Dispose();
        }
    }
    // This fixture deliberately supplies policy vectors; genuine published-policy parity is a separate integration gate.
    sealed class SuppliedVectorRiskEvaluator : TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.IEsDailyPortfolioRiskEvaluator
    {
        public TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyPortfolioRiskEvaluation Calculate(
            EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal, DateTime atUtc) => new(true, "supplied-component-vector", proposal.IndependentlyDerivedRequirements,
                new(Guid.Parse("11000000-0000-0000-0000-000000000001"), 1, grant.PolicyHash, 1, proposal.IndependentlyDerivedRequirements.ContentHash));
    }
    sealed class Pool(SequenceName sequence, long start = 0) : ICachedSequenceIdPool
    {
        long current = start;
        internal bool Exhausted;
        internal int Consumed;
        public string Owner => "isolated-test";
        public SequenceName Sequence => sequence;
        public int Available => Exhausted ? 0 : 1000;
        public bool TryGetNext(out long identifier)
        {
            identifier = 0;
            if (Exhausted) return false;
            Interlocked.Increment(ref Consumed);
            identifier = Interlocked.Increment(ref current);
            return true;
        }
        public ValueTask ReplenishAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Database/refill access prohibited in submission.");
    }
    sealed class Clock : TimeProvider, IEmulatorClock
    {
        public DateTime UtcNow => EsDailyExecutionStateTests.Fixture.Now;
        public override DateTimeOffset GetUtcNow() => new(UtcNow);
    }
    sealed class CountingBroker(Action<BrokerOrderRequest, long> entered) : ITradeBroker
    {
        public BrokerEnvironment Environment => BrokerEnvironment.Emulator;
        public string AccountAlias => "test";
        public long Generation => 1;
        public bool SupportsAcknowledgedSubmissionRecovery => true;
        public BrokerCapabilities Capabilities => BrokerCapabilities.Emulator(AccountAlias);
        public ValueTask<BrokerAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(BrokerOrderRequest request,
            BrokerSubmissionIdentity identity, CancellationToken cancellationToken = default)
        {
            var timestamp = Stopwatch.GetTimestamp();
            entered(request, timestamp);
            return ValueTask.FromResult(new BrokerAcknowledgedSubmissionReceipt(true, request.OperationId, request.BrokerOrderId,
                identity.OwnerEpoch, "synthetic-ack", EsDailyExecutionStateTests.Fixture.Now));
        }
        public ValueTask<BrokerDispatchReceipt> PlaceAsync(BrokerOrderRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Legacy Place prohibited.");
        public ValueTask<BrokerDispatchReceipt> ModifyLimitAsync(BrokerLimitUpdate request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Modify prohibited.");
        public ValueTask<BrokerDispatchReceipt> CancelAsync(BrokerCancelRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Cancel prohibited.");
        public ValueTask<BrokerObservation[]> ReconcileOrderAsync(string brokerOrderId, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Hot-path reconciliation prohibited.");
        public ValueTask<BrokerAccountSnapshot> GetAccountSnapshotAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("Hot-path account query prohibited.");
        public ValueTask<BrokerAccountSnapshot> ResynchronizeAccountAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("Hot-path resynchronization prohibited.");
        public ValueTask<int> PublishMarketQuoteAsync(BrokerMarketQuote quote, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No quote producer.");
        public IAsyncEnumerable<BrokerObservation> ObserveOrdersAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("No hot observation consumer.");
        public IAsyncEnumerable<BrokerObservation> ObserveAccountAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("No hot account consumer.");
    }
    sealed class Input(IEsDailyExecutionCommand command) : IActorMessage
    {
        public bool Released;
        public int Parses;
        public Action? BeforeParse;
        public ActorSubject Subject => command.Subject;
        public ActorSubject ReplySubject { get; set; }
        public T? AsCommand<T>() where T : class, ICommand { Parses++; BeforeParse?.Invoke(); return command as T; }
        public T? AsEvent<T>() where T : class, IEvent => null;
        public T? AsQuery<T, TResult>() where T : class, IQuery<TResult> where TResult : class => null;
        public ValueTask ReplyAsync<T>(T result) where T : class => throw new InvalidOperationException("No generic Guid reply is allowed.");
        public void ReleasePayload() => Released = true;
        public void Dispose() { }
    }
}
