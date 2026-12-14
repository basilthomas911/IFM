using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

public sealed partial class EsDailyStandingGrantIntegrationTests
{
    [Fact]
    public async Task AcknowledgedSubmissionHasZeroProviderSqlWhileItsSeparateSourceWriterReallyCommits()
    {
        var observations = new ConcurrentDictionary<ActivitySpanId, SqlBoundarySpan>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Npgsql" || source.Name == PostgresTelemetry.SourceName ||
                source.Name.StartsWith("TomasAI", StringComparison.Ordinal) || source.Name.StartsWith("IFM", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = value => observations[value.SpanId] = new(value.TraceId, value.ParentSpanId, value.Source.Name,
                value.OperationName, value.GetTagItem("ifm.execution.role") as string)
        };
        ActivitySource.AddActivityListener(listener);
        using var root = new ActivitySource("IFM.EsDaily.SqlQualification");
        ActivityTraceId negativeTrace;
        using (var negative = root.StartActivity("intentional_sql_negative_control")!)
        {
            negativeTrace = negative.TraceId;
            // Use the fixture-owned connection/credentials through the actual repository provider.
            await Transactions().ExecuteOnceAsync((db, token) => db.ScalarAsync(
                TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbSql.Financial_EsDailyStandingGrant_BookCash,
                [0], token));
        }
        Assert.Contains(observations.Values, value => value.Trace == negativeTrace && value.Source == "Npgsql");
        Assert.Contains(observations.Values, value => value.Trace == negativeTrace && value.Operation.Contains("transaction.commit", StringComparison.Ordinal));

        var book = await Book();
        var issue = Issue(book);
        var grant = (await new EsDailyStandingGrantStore(Transactions()).IssueAsync(issue, issue.Body.Envelope)).ToCommittedGrant();
        var ledger = new EmulatorLedger(new(book.ExecutionAccountReference, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await using var network = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyingress");
        await network.StartBrokerOnlyAsync();
        await using var transport = new NatsClient(network.NatsUrl);
        await transport.ConnectAsync();
        var recovery = await new EsDailySubmissionRecoveryStore(Transactions(), broker).CaptureAsync(grant, 0, 0, 1000);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var acknowledged = new TaskCompletionSource<BrokerAcknowledgedSubmissionReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var port = Substitute.For<ITradeBroker>();
        port.Environment.Returns(BrokerEnvironment.Emulator);
        port.AccountAlias.Returns(broker.AccountAlias);
        port.SupportsAcknowledgedSubmissionRecovery.Returns(true);
        port.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask<BrokerAcknowledgedSubmissionReceipt>(Submit(call.Arg<BrokerOrderRequest>(), call.Arg<BrokerSubmissionIdentity>())));
        async Task<BrokerAcknowledgedSubmissionReceipt> Submit(BrokerOrderRequest request, BrokerSubmissionIdentity identity)
        {
            var receipt = await broker.SubmitAcknowledgedAsync(request, identity);
            acknowledged.TrySetResult(receipt);
            entered.TrySetResult(); await release.Task; return receipt;
        }
        var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
        var bootstrap = new ActorSystemBootstrap();
        bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
        var permit = new EsDailyExecutionHostPermit();
        var buffer = new EsDailyExecutionSourceBuffer(64);
        var store = new EsDailyExecutionEventStore(fixture.EventSourceDb, Transactions());
        using var stop = new CancellationTokenSource();
        var writer = buffer.RunWriterAsync((events, token) => store.CommitAsync(grant.Lane, events,
            static (_, _) => Task.CompletedTask, token), stop.Token);
        await using var actor = new EsDailyTradeExecutionCommandActor(context, port,
            new SqlForbiddenPool(SequenceName.Trade_OrderId, 100), new SqlForbiddenPool(SequenceName.Trade_OrderId, 200),
            new SqlForbiddenPool(SequenceName.Trade_TradeId, 300), buffer,
            new(true, grant.Lane, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), permit, bootstrap,
            new SuppliedSqlBoundaryRiskEvaluator(),
            NullLogger<EsDailyTradeExecutionCommandActor>.Instance);
        try
        {
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)actor).OnStartup(context);
            await using var subscription = await EsDailyExecutionNatsSubscription.StartAsync(transport.Connection, actor, grant.Lane);
            var entity = new ActorEntityId(grant.Lane);
            Assert.True(actor.ApplyPreparedControl(new ArmEsDailyExecutionCommand { CommandId = Guid.NewGuid(), EntityId = entity,
                Subject = new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, grant.Lane),
                OwnerGeneration = grant.OwnerGeneration, Grant = grant, BrokerOwnerEpoch = recovery.BrokerOwnerEpoch,
                RecoveryCommitRevision = recovery.BrokerCommitRevision }, permit).Success);
            Assert.True(actor.ApplyPreparedControl(new AdoptEsDailyExposureEvidenceCommand { CommandId = Guid.NewGuid(), EntityId = entity,
                Subject = new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, AdoptEsDailyExposureEvidenceCommand.Verb, grant.Lane),
                OwnerGeneration = grant.OwnerGeneration, Evidence = recovery.Exposure }, permit).Success);
            ActivityTraceId submissionTrace;
            using (var candidate = root.StartActivity("candidate_receipt")!)
            {
                submissionTrace = candidate.TraceId;
                var now = DateTime.UtcNow;
                var opening = new SubmitEsDailyOpeningCommand { CommandId = Guid.NewGuid(), EntityId = entity,
                    Subject = new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, SubmitEsDailyOpeningCommand.Verb, grant.Lane),
                    OwnerGeneration = grant.OwnerGeneration, Proposal = new() { IntentId = Guid.NewGuid(), DecisionId = Guid.NewGuid(),
                        ConsumptionKey = "sql-boundary", Contract = grant.ExactContract, RootSymbol = "ES", Horizon = "Daily",
                        Strategy = EsDailyExecutionPolicy.MorningBull, SignedQuantity = 1, LimitPrice = 100,
                        PolicyHash = grant.PolicyHash, BrokerOwnerEpoch = recovery.BrokerOwnerEpoch,
                        SnapshotRevision = recovery.Exposure.SnapshotRevision, EvidenceAtUtc = now, ValidUntilUtc = now.AddSeconds(2),
                        Requirements = grant.Envelope, IndependentlyDerivedRequirements = grant.Envelope,
                        PayloadHash = new('c', 64), SourceOrdinal = 1 } };
                var subject = opening.Subject.ToString();
                await transport.Connection.PublishAsync(subject, opening,
                    headers: TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Headers(),
                    serializer: NatsMessagePackSerializer<SubmitEsDailyOpeningCommand>.Default);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                for (var index = 0; index < 1000; index++)
                    await transport.Connection.PublishAsync(subject, new byte[] { 0xc1 }, serializer: new NatsByteArrayMessageSerializer());
                using var receivedDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (subscription.Received < 1001) await Task.Delay(5, receivedDeadline.Token);
                Assert.Equal(1000, actor.BusyDropped);
                Assert.Equal(0, subscription.Malformed); // Invalid payloads were dropped before decoding, directly on socket arrival.
                release.TrySetResult();
                while (actor.IsBusy) await Task.Delay(1, receivedDeadline.Token);
                Assert.True((await acknowledged.Task).AcceptedForProcessing);
                await transport.Connection.PublishAsync(subject, new byte[] { 0xc1 }, serializer: new NatsByteArrayMessageSerializer());
                while (subscription.Malformed == 0) await Task.Delay(5, receivedDeadline.Token);
                Assert.Equal(1, subscription.Malformed); // Negative control proves this same payload fails decoding while idle.
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (buffer.DurableRevision < actor.StateRevision) await Task.Delay(5, deadline.Token);
                while (!observations.Values.Any(value => value.Trace == submissionTrace && value.Role == "background_persistence"))
                    await Task.Delay(1, deadline.Token);
            }
            bool InRole(SqlBoundarySpan span, string role)
            {
                for (var current = span; ;)
                {
                    if (current.Role == role) return true;
                    if (!observations.TryGetValue(current.Parent, out current!)) return false;
                }
            }
            var providers = observations.Values.Where(value => value.Trace == submissionTrace &&
                (value.Source == "Npgsql" || value.Source == PostgresTelemetry.SourceName)).ToArray();
            Assert.NotEmpty(providers);
            Assert.All(providers, value => Assert.True(InRole(value, "background_persistence"),
                $"Provider operation {value.Source}/{value.Operation} escaped into direct submission."));
            Assert.Contains(providers, value => value.Operation.Contains("transaction.commit", StringComparison.Ordinal));
            var committed = await store.LoadAsync(grant.Lane);
            Assert.Equal(actor.StateRevision, committed.Revision);
            Assert.Equal(EsDailySubmissionDisposition.Accepted, Assert.Single(committed.Holds.Values).Disposition);
            Assert.Single(ledger.Journal.Where(value => value.Kind == "Place"));
        }
        finally
        {
            release.TrySetResult();
            await actor.DisposeAsync();
            stop.Cancel();
            try { await writer; } catch (OperationCanceledException) { }
        }
    }

    sealed record SqlBoundarySpan(ActivityTraceId Trace, ActivitySpanId Parent, string Source, string Operation, string? Role);
    sealed class SuppliedSqlBoundaryRiskEvaluator : TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.IEsDailyPortfolioRiskEvaluator
    {
        public TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyPortfolioRiskEvaluation Calculate(
            EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal, DateTime atUtc) => new(true, "supplied-sql-boundary-vector", proposal.Requirements,
                new(Guid.Parse("11000000-0000-0000-0000-000000000001"), 1, grant.PolicyHash, 1, proposal.Requirements.ContentHash));
    }
    sealed class SqlForbiddenPool(SequenceName sequence, int first) : ICachedSequenceIdPool
    {
        int next = first;
        public string Owner => "isolated-sql-boundary";
        public SequenceName Sequence => sequence;
        public int Available => 100;
        public bool TryGetNext(out long identifier) { identifier = Interlocked.Increment(ref next); return true; }
        public ValueTask ReplenishAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Refill is forbidden in direct submission.");
    }
}
