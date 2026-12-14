using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhysicalSessionRestoresCommittedHistoryBeforeFencingAndDrainsBeforeReleasingLane(bool roundTrip)
    {
        var book = await Book(fourPolicies: true);
        var command = Issue(book);
        var deployments = book.Funds[0].Deployments;
        var common = command.Body.Envelope;
        var scopes = deployments.SelectMany(deployment => common.Exposures.Where(value => value.ScopeKind == CapacityScopeKind.Fund)
            .Select(value => value with { ScopeKind = CapacityScopeKind.Deployment,
                ScopeKey = FinancialScopeKeys.Deployment(deployment.Reference.DeploymentKey),
                Amount = value.Measure == CapacityMeasure.LossCharge ? deployment.MaximumRiskPerTrade : value.Amount })).ToArray();
        var envelope = common with { Exposures = [.. common.Exposures, .. scopes], ContentHash = "" };
        envelope = envelope with { ContentHash = CapacityAdmissionModel.Hash(envelope) };
        command = command with { Body = command.Body with { Envelope = envelope,
            DeploymentAuthorities = deployments.Select(value => value.Reference).ToArray() } };
        command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
        EsDailyDevelopmentAccountBinding? binding = null;
        if (roundTrip)
        {
            var alias = $"isolated-paper-{Guid.NewGuid():N}";
            command = command with { Body = command.Body with { AccountAlias = alias } };
            command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
            binding = new(book.PortfolioId, book.BookId, command.Body.FundId, book.ExecutionAccountReference,
                alias, command.Body.GrantId, command.Body.OwnerGeneration, command.Body.PolicyHash, command.Body.ExactContract);
            await Assert.ThrowsAsync<FinancialOperationException>(() =>
                new EsDailyStandingGrantStore(Transactions()).IssueAsync(command, envelope));
            await Assert.ThrowsAsync<FinancialOperationException>(() =>
                new EsDailyStandingGrantStore(Transactions(), binding with { FundId = -1 }).IssueAsync(command, envelope));
        }
        var grants = new EsDailyStandingGrantStore(Transactions(), binding);
        var grant = (await grants.IssueAsync(command, envelope)).ToCommittedGrant();
        Assert.Equal(grant.AccountAlias, (await grants.ReadActiveAsync(book.PortfolioId, grant.GrantId, default)).AccountAlias);
        var memory = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(new(grant.AccountAlias, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock(),memory);
        var wrapper = new TomasAI.IFM.Application.Api.Server.Core.Trading.Emulation.FrozenEmulatorOrderExecutionBroker(
            new EmulatedOrderExecutionBroker(ledger), Substitute.For<TomasAI.IFM.Domain.MarketData.Shared.IFuturesMarketSessionAuthority>(),
            new SystemEmulatorClock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(wrapper, new EmulatedBrokerAccount(ledger));
        var profile = new EsDailySingleActorExecutionProfile
        {
            Enabled = true, GrantId = grant.GrantId, OwnerGeneration = grant.OwnerGeneration,
            MinimumGrantRevision = grant.GrantRevision, ExactContract = grant.ExactContract,
            PolicyManifestHash = grant.PolicyHash, PublishedPolicySourceEventId = 1
        };
        var bootstrap = new ActorSystemBootstrap();
        bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
        var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
        var store = new EsDailyExecutionEventStore(fixture.EventSourceDb, Transactions());
        await using var network = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyowner");
        await network.StartBrokerOnlyAsync();
        await using var transport = new NatsClient(network.NatsUrl);
        await transport.ConnectAsync();
        var published = new List<long>();
        var allocator = Substitute.For<TomasAI.IFM.Shared.Identity.ISequenceIdDbContext>();
        var blocks = 0;
        allocator.GetSequenceAllocationSizeAsync(Arg.Any<SequenceName>(), Arg.Any<CancellationToken>()).Returns(100L);
        allocator.GetNextSequenceIdAsync(Arg.Any<SequenceName>(), Arg.Any<CancellationToken>())
            .Returns(_ => (Interlocked.Increment(ref blocks) - 1) * 100L + 1);
        using var generator = new TomasAI.IFM.Framework.SequenceId.Postgres.PostgresSequenceIdGenerator(allocator);
        var identifiers = new TomasAI.IFM.Application.Identity.SequenceIdApi(generator);
        Task<EsDailyExecutionSession> Start(EsDailySingleActorExecutionProfile settings) =>
            EsDailyExecutionSession.StartAsync(settings, grant, Guid.NewGuid(), context, bootstrap, broker,
                identifiers, new SuppliedSqlBoundaryRiskEvaluator(),
                NullLogger<EsDailyTradeExecutionCommandActor>.Instance, store, new(Transactions(), broker),
                transport.Connection, (events, _) => { published.AddRange(events.Select(e => e.Revision)); return Task.CompletedTask; }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(profile with { Enabled = false }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(profile with { OwnerGeneration = Guid.NewGuid() }));
        Assert.Equal(0, blocks);
        await using (var first = await Start(profile))
        {
            Assert.True(first.IsReady);
            Assert.Equal(1, first.OwnerEpoch);
            await Assert.ThrowsAsync<IOException>(() => Start(profile));
            Assert.Equal(3 * profile.IdentifierBlocksPerPool, blocks);
            Assert.Null(first.RefillFailure);
            var head = (await broker.ReadSubmissionOwnershipAsync()).CommitRevision;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (first.DurableRevision < 4 && first.Failure is null) await Task.Delay(20, deadline.Token);
            Assert.Null(first.Failure);
            Assert.True(first.IsReady);
            Assert.Equal(head, (await broker.ReadSubmissionOwnershipAsync()).CommitRevision);
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await broker.ReadSubmissionCoverageAsync(first.OwnerEpoch + 1, 1000));
            if (roundTrip)
            {
                var now = DateTime.UtcNow;
                var opening = new SubmitEsDailyOpeningCommand { CommandId = Guid.NewGuid(), EntityId = new(grant.Lane),
                    Subject = new(ActorType.Command, SubmitEsDailyOpeningCommand.Actor, SubmitEsDailyOpeningCommand.Verb, grant.Lane),
                    OwnerGeneration = grant.OwnerGeneration, Proposal = new() { IntentId = Guid.NewGuid(), DecisionId = Guid.NewGuid(),
                        ConsumptionKey = "physical-session", Contract = grant.ExactContract, RootSymbol = "ES", Horizon = "Daily",
                        Strategy = EsDailyExecutionPolicy.MorningBull, SignedQuantity = 1, LimitPrice = 10,
                        PolicyHash = grant.PolicyHash, BrokerOwnerEpoch = first.OwnerEpoch,
                        SnapshotRevision = head, EvidenceAtUtc = now, ValidUntilUtc = now.AddSeconds(2),
                        Requirements = grant.Envelope, IndependentlyDerivedRequirements = grant.Envelope,
                        PayloadHash = new('c', 64), SourceOrdinal = 1 } };
                async Task Fill(int count, decimal price)
                {
                    BrokerSubmissionRecovery coverage;
                    do
                    {
                        await Task.Delay(10, deadline.Token);
                        coverage = await broker.ReadSubmissionCoverageAsync(first.OwnerEpoch, 1000, deadline.Token);
                    } while (coverage.Orders.Length < count);
                    var request = Assert.Single(coverage.Orders, x => !x.Filled).Request;
                    Assert.True(ledger.TryMatch(request.BrokerOrderId,
                        [new(grant.ExactContract, price, price, 10, 10, DateTime.UtcNow, 1, count)]));
                }
                await transport.Connection.PublishAsync(opening.Subject.ToString(), opening,
                    serializer: NatsMessagePackSerializer<SubmitEsDailyOpeningCommand>.Default);
                await Fill(1, 10);
                var held = await broker.GetAccountSnapshotAsync();
                while ((await store.LoadAsync(grant.Lane, deadline.Token)).Exposure?.SnapshotRevision != held.SourceSequence)
                {
                    Assert.Null(first.Failure);
                    await Task.Delay(40, deadline.Token);
                }
                var closing = await first.SubmitClosingAsync(Guid.NewGuid(), EsDailyExecutionPolicy.MorningBull, 2, 11);
                Assert.Equal("Accepted", closing.Outcome);
                Assert.NotEmpty(closing.BrokerOrderId);
                await Fill(2, 11);
                var flat = await broker.GetAccountSnapshotAsync();
                Assert.Empty(flat.Positions);
                Assert.Equal(1048.70m, flat.CashBalance);
                var ledgerIds = Substitute.For<TomasAI.IFM.Application.Identity.ISequenceIdApi>();
                ledgerIds.GetSequenceIdAsync(Arg.Any<SequenceName>(),Arg.Any<CancellationToken>())
                    .Returns(_ => Random.Shared.NextInt64(100000,long.MaxValue));
                var accounting = new EsDailyFillAccounting(Transactions(),new(ledgerIds));
                var history = await broker.ReadSubmissionCoverageAsync(first.OwnerEpoch,1000);
                Assert.Equal(2,await accounting.ReconcileAsync(grant,history,deadline.Token));
                Assert.Equal(0,await accounting.ReconcileAsync(grant,history,deadline.Token));
                Assert.Equal(flat.CashBalance,await Cash(book));
                await using var bridge = new BrokerOrderObservationBridge(broker,Substitute.For<IActorSupervisor>(),
                    NullLogger<BrokerOrderObservationBridge>.Instance);
                await bridge.StartAsync();
                var last = Array.FindLastIndex(history.Observations,x => x.Kind != BrokerObservationKind.AccountSnapshot);
                while (memory.Load()!.PublishedOrderObservationCount <= last) await Task.Delay(10,deadline.Token);
                await bridge.StopAsync();
                flat = await broker.GetAccountSnapshotAsync();
                Assert.Equal(0,await accounting.ReconcileAsync(grant,await broker.ReadSubmissionCoverageAsync(first.OwnerEpoch,1000),deadline.Token));
                while ((await store.LoadAsync(grant.Lane, deadline.Token)).Exposure?.SnapshotRevision != flat.SourceSequence)
                {
                    Assert.Null(first.Failure);
                    await Task.Delay(40, deadline.Token);
                }
            }
        }
        Assert.False((await store.LoadAsync(grant.Lane)).Armed);
        var previous = published.Last();
        await using (var next = await Start(profile))
        {
            Assert.True(next.IsReady);
            Assert.Equal(2, next.OwnerEpoch);
            Assert.True(next.DurableRevision >= previous + 2);
        }
        Assert.Equal(Enumerable.Range(1, published.Count).Select(i => (long)i), published);
        Assert.False((await store.LoadAsync(grant.Lane)).Armed);
        Assert.Equal(3 * profile.IdentifierBlocksPerPool, blocks);
        Assert.Equal(roundTrip ? 2 : 0, ledger.Journal.Count(operation => operation.Kind == "Place"));
        Assert.Empty((await store.LoadAsync(grant.Lane)).Holds);
        var retirement = Retire(book,grant.GrantId);
        retirement = retirement with { ExpectedFinancialRevision = roundTrip ? 4 : 2,
            Body = retirement.Body with { ExpectedBrokerOwnerEpoch = 2 } };
        retirement = retirement with { InputSha256 = FinancialCanonicalHash.Request(retirement) };
        await new EsDailyStandingGrantRetirement(Transactions(),broker).RetireAsync(retirement);
        Assert.Null(await grants.FindActiveAsync(book.PortfolioId,grant.GrantId,default));
        Assert.False((await broker.ReadSubmissionOwnershipAsync()).ExclusiveOwnerActive);
    }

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
                Assert.Contains(observations.Values, value => value.Trace == submissionTrace && value.Role == "background_persistence");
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
