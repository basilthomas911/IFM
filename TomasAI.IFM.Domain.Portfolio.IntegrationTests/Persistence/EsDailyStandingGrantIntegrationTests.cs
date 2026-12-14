using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;
using NSubstitute;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Real financial transactions with supplied policy vectors; published-policy preparation is separately required.</summary>
[Trait("Infrastructure", "SelfContained")]
[Collection("PortfolioFinancialDatabase")]
public sealed partial class EsDailyStandingGrantIntegrationTests(PortfolioEventStoreFixture fixture) : IClassFixture<PortfolioEventStoreFixture>
{
    [Fact]
    public async Task InspectedRecoveryContinuesAnExternalFenceAndRetriesItsExactPersistedAttemptAfterALostReply()
    {
        var book = await Book();
        var issue = Issue(book);
        var grant = (await new EsDailyStandingGrantStore(Transactions()).IssueAsync(issue, issue.Body.Envelope)).ToCommittedGrant();
        var ledger = new EmulatorLedger(new(book.ExecutionAccountReference, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock());
        ITradeBroker actual = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await actual.CaptureSubmissionRecoveryAsync(new(book.ExecutionAccountReference, 0, 0, 1000)); // Other qualified control operation.
        var port = Substitute.For<ITradeBroker>();
        port.Environment.Returns(BrokerEnvironment.Emulator); port.AccountAlias.Returns(actual.AccountAlias);
        port.SupportsAcknowledgedSubmissionRecovery.Returns(true); port.SupportsSubmissionOwnershipInspection.Returns(true);
        port.ReadSubmissionOwnershipAsync(Arg.Any<CancellationToken>()).Returns(call => actual.ReadSubmissionOwnershipAsync(call.Arg<CancellationToken>()));
        var requests = new List<BrokerSubmissionRecoveryRequest>();
        port.CaptureSubmissionRecoveryAsync(Arg.Any<BrokerSubmissionRecoveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask<BrokerSubmissionRecovery>(Capture(call.Arg<BrokerSubmissionRecoveryRequest>())));
        async Task<BrokerSubmissionRecovery> Capture(BrokerSubmissionRecoveryRequest request)
        {
            requests.Add(request);
            var result = await actual.CaptureSubmissionRecoveryAsync(request);
            if (requests.Count == 1) throw new IOException("Lost inspected fence reply.");
            return result;
        }
        var attempt = Guid.NewGuid();
        var store = new EsDailySubmissionRecoveryStore(Transactions(), port);
        await Assert.ThrowsAsync<IOException>(() => store.CaptureFromCurrentOwnerAsync(grant, attempt, 1000));
        var result = await new EsDailySubmissionRecoveryStore(Transactions(), port).CaptureFromCurrentOwnerAsync(grant, attempt, 1000);
        Assert.Equal(2, result.BrokerOwnerEpoch); Assert.Equal(requests[0], requests[1]);
        await port.Received(1).ReadSubmissionOwnershipAsync(Arg.Any<CancellationToken>());
        Assert.Equal(2, await store.ReadRecordedOwnerEpochAsync(grant));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CaptureFromCurrentOwnerAsync(grant, attempt, 999));
        var next = await store.CaptureFromCurrentOwnerAsync(grant, Guid.NewGuid(), 1000);
        Assert.Equal(3, next.BrokerOwnerEpoch); Assert.NotEqual(result.RecoveryOperationId, next.RecoveryOperationId);
        Assert.Empty(ledger.Journal.Where(value => value.Kind == "Place"));
    }
    [Fact]
    public async Task FourAssignedDeploymentEnvelopesShareOneCashHoldAndRespectTheirSeparateRiskCaps()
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
        var badEnvelope = envelope with { Exposures = envelope.Exposures.Select(value =>
            value.ScopeKind == CapacityScopeKind.Deployment && value.Measure == CapacityMeasure.LossCharge
                ? value with { Amount = 701 } : value).ToArray(), ContentHash = "" };
        badEnvelope = badEnvelope with { ContentHash = CapacityAdmissionModel.Hash(badEnvelope) };
        var bad = command with { Body = command.Body with { Envelope = badEnvelope } };
        bad = bad with { InputSha256 = FinancialCanonicalHash.Request(bad) };
        await Assert.ThrowsAsync<FinancialOperationException>(() => new EsDailyStandingGrantStore(Transactions()).IssueAsync(bad, badEnvelope));
        var issued = await new EsDailyStandingGrantStore(Transactions()).IssueAsync(command, envelope);
        Assert.Equal(4, issued.Grant.DeploymentAuthorities!.Length);
        Assert.Equal(35, issued.Grant.Envelope.Exposures.Length);
        var balances = await new FinancialQueryStore(Transactions()).ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = command.Access }, new GetAccountBalancesRequest());
        Assert.Equal(300m, balances.Value!.AvailableCash); // Four selectable strategies do not hold cash four times.
        Assert.Equal(2, balances.FinancialRevision);
    }
    [Fact]
    public async Task SubmissionRecoveryPersistsItsFenceBeforeTheBrokerAndResumesAfterBothLostReplies()
    {
        var book = await Book();
        var issue = Issue(book);
        var granted = await new EsDailyStandingGrantStore(Transactions()).IssueAsync(issue, issue.Body.Envelope);
        var grant = granted.ToCommittedGrant();
        var ledger = new EmulatorLedger(new(book.ExecutionAccountReference, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock());
        ITradeBroker actual = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        var port = Substitute.For<ITradeBroker>();
        port.Environment.Returns(BrokerEnvironment.Emulator);
        port.AccountAlias.Returns(book.ExecutionAccountReference);
        port.SupportsAcknowledgedSubmissionRecovery.Returns(true);
        var requests = new List<BrokerSubmissionRecoveryRequest>();
        port.CaptureSubmissionRecoveryAsync(Arg.Any<BrokerSubmissionRecoveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask<BrokerSubmissionRecovery>(Recover(call.Arg<BrokerSubmissionRecoveryRequest>())));
        async Task<BrokerSubmissionRecovery> Recover(BrokerSubmissionRecoveryRequest request)
        {
            var stream = $"EsDailySubmissionRecovery.{grant.PortfolioId}.{grant.GrantId:N}.{request.ExpectedOwnerEpoch}";
            var committed = await fixture.EventSourceDb.FindAggregateEventsAsync(stream, request.RecoveryOperationId, default);
            Assert.Single(committed); // Actual SQL commit, not a volatile outbox claim.
            requests.Add(request);
            var result = await actual.CaptureSubmissionRecoveryAsync(request);
            if (requests.Count == 1) throw new IOException("Lost broker fence reply after durable ownership change.");
            return result;
        }
        var lostSql = new LostRecoveryCommitReply(Transactions());
        var service = new EsDailySubmissionRecoveryStore(lostSql, port);
        await Assert.ThrowsAsync<IOException>(() => service.CaptureAsync(grant, 0, 0, 1000));
        Assert.Empty(requests); // SQL uncertainty prevents the broker call.
        await Assert.ThrowsAsync<IOException>(() => service.CaptureAsync(grant, 0, 0, 1000));
        var recovered = await new EsDailySubmissionRecoveryStore(Transactions(), port).CaptureAsync(grant, 0, 0, 1000);
        Assert.Equal(requests[0], requests[1]);
        Assert.Equal(1, recovered.BrokerOwnerEpoch);
        Assert.Equal(requests[0].RecoveryOperationId, recovered.RecoveryOperationId);
        Assert.Empty(recovered.Intents);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CaptureAsync(grant, 0, 0, 999));
        Assert.Equal(2, requests.Count);
        Assert.Empty(ledger.Journal.Where(x => x.Kind == "Place"));
        var restarted = new EsDailySubmissionRecoveryStore(Transactions(), port);
        Assert.Equal(1, await restarted.ReadRecordedOwnerEpochAsync(grant));
        // Even with no private submission tail, a new physical lifetime must advance beyond the previous owner.
        var next = await restarted.CaptureAsync(grant, await restarted.ReadRecordedOwnerEpochAsync(grant), 0, 1000);
        Assert.Equal(2, next.BrokerOwnerEpoch);
        Assert.Equal(2, await restarted.ReadRecordedOwnerEpochAsync(grant));
        Assert.NotEqual(recovered.RecoveryOperationId, next.RecoveryOperationId);
        var balances = await new FinancialQueryStore(Transactions()).ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = issue.Access }, new GetAccountBalancesRequest());
        Assert.Equal(300m, balances.Value!.AvailableCash); // Recovery never retires/reissues the grant.
    }

    sealed class LostRecoveryCommitReply(TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction inner)
        : TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction
    {
        int calls;
        public async Task<T> ExecuteOnceAsync<T>(Func<TomasAI.IFM.Application.Storage.EventSourceDb.EnlistedEventTransaction,
            CancellationToken, Task<T>> operation, CancellationToken token = default)
        {
            var result = await inner.ExecuteOnceAsync(operation, token);
            if (Interlocked.Increment(ref calls) == 1) throw new IOException("Lost recovery request SQL commit reply.");
            return result;
        }
        public Task<T> ExecuteAsync<T>(Func<TomasAI.IFM.Application.Storage.EventSourceDb.EnlistedEventTransaction,
            CancellationToken, Task<T>> operation, CancellationToken token = default)
            => throw new InvalidOperationException("Recovery must not replay a broker side effect within a SQL retry delegate.");
    }

    [Fact]
    public async Task LostBrokerFenceReplyResumesTheSameDurableRequestAndReleasesOnlyTheFlatReconciledGrant()
    {
        var book = await Book();
        var issue = Issue(book);
        var granted = await new EsDailyStandingGrantStore(Transactions()).IssueAsync(issue, issue.Body.Envelope);
        var ledger = new EmulatorLedger(new(book.ExecutionAccountReference, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock());
        ITradeBroker actual = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await actual.CaptureSubmissionRecoveryAsync(new(book.ExecutionAccountReference, 0, 0, 1000));
        var port = Substitute.For<ITradeBroker>();
        port.Environment.Returns(BrokerEnvironment.Emulator);
        port.AccountAlias.Returns(book.ExecutionAccountReference);
        port.SupportsAcknowledgedSubmissionRecovery.Returns(true);
        var requests = new List<BrokerSubmissionRecoveryRequest>();
        var epochs = new List<long>();
        port.CaptureSubmissionRecoveryAsync(Arg.Any<BrokerSubmissionRecoveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask<BrokerSubmissionRecovery>(Recover(call.Arg<BrokerSubmissionRecoveryRequest>(), call.Arg<CancellationToken>())));
        async Task<BrokerSubmissionRecovery> Recover(BrokerSubmissionRecoveryRequest request, CancellationToken token)
        {
            requests.Add(request);
            var recovered = await actual.CaptureSubmissionRecoveryAsync(request, token);
            epochs.Add(recovered.OwnerEpoch);
            if (requests.Count == 1) throw new IOException("Injected lost broker fence reply.");
            return recovered;
        }
        port.ReleaseSubmissionOwnershipAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => actual.ReleaseSubmissionOwnershipAsync(call.Arg<long>(), call.Arg<CancellationToken>()));
        var retirement = new EsDailyStandingGrantRetirement(Transactions(), port);
        var command = Retire(book, granted.Grant.GrantId);
        await Assert.ThrowsAsync<IOException>(() => retirement.RetireAsync(command));
        var completed = await retirement.RetireAsync(command);
        Assert.Equal(3, completed.FinancialRevision);
        Assert.Equal(2, completed.BrokerOwnerEpoch);
        Assert.Equal(requests[0], requests[1]);
        Assert.All(epochs, epoch => Assert.Equal(2, epoch));
        Assert.Equal(completed.Id, (await retirement.RetireAsync(command)).Id);
        Assert.Equal(2, requests.Count);
        var historical = new List<TomasAI.IFM.Shared.EventSourcing.IEvent>();
        await foreach (var source in new FinancialEventLogReader(Transactions()).ReadAsync(completed.EventId,
            new HashSet<int> { book.PortfolioId }, sourceWritesQuiesced: true)) historical.Add(source);
        Assert.Contains(historical, source => source is EsDailyStandingGrantIssuedEvent { Id: var id } && id == granted.Id);
        Assert.Contains(historical, source => source is EsDailyStandingGrantRetiredEvent { Id: var id } && id == completed.Id);
        var balances = await new FinancialQueryStore(Transactions()).ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = issue.Access }, new GetAccountBalancesRequest());
        Assert.Equal(1000m, balances.Value!.AvailableCash);
        // Applying the already recorded facts again must not release or charge capacity twice.
        await new EsDailyStandingGrantStore(Transactions()).ReplayAsync(completed);
    }

    [Fact]
    public async Task WorkingBrokerOrderPreventsGrantReleaseEvenThoughTheAccountHasNoFilledPosition()
    {
        var book = await Book();
        var issue = Issue(book);
        var granted = await new EsDailyStandingGrantStore(Transactions()).IssueAsync(issue, issue.Body.Envelope);
        var ledger = new EmulatorLedger(new(book.ExecutionAccountReference, "USD", 1000, .65m, TimeSpan.FromSeconds(2)), new SystemEmulatorClock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await broker.CaptureSubmissionRecoveryAsync(new(book.ExecutionAccountReference, 0, 0, 1000));
        var operation = Guid.NewGuid();
        var decision = Guid.NewGuid();
        var request = new BrokerOrderRequest(book.ExecutionAccountReference, BrokerEnvironment.Emulator, "pending", operation, decision,
            BrokerOrderShape.FuturesOutright, false, [new(decision, "ES-test", 1, null, null, null, 50)], 100, 100, 100, .25m,
            DateTime.UtcNow.AddMinutes(10), new('a', 64), new('b', 64), 100, 100);
        Assert.True((await broker.SubmitAcknowledgedAsync(request, new(operation, 1, granted.Grant.Lane, decision, "wave",
            book.PortfolioId, book.Funds[0].FundId, 1, 1, granted.Grant.GrantId, 2))).AcceptedForProcessing);
        var rejected = await Assert.ThrowsAsync<FinancialOperationException>(() =>
            new EsDailyStandingGrantRetirement(Transactions(), broker).RetireAsync(Retire(book, granted.Grant.GrantId)));
        Assert.Equal(FinancialReasons.InvalidLifecycle, rejected.Code);
        var balances = await new FinancialQueryStore(Transactions()).ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = issue.Access }, new GetAccountBalancesRequest());
        Assert.Equal(300m, balances.Value!.AvailableCash);
        Assert.DoesNotContain(ledger.Journal, entry => entry.Kind == "SubmissionOwnershipReleased");
    }

    static RetireEsDailyStandingGrantCommand Retire(FinancialBookConfiguration book, Guid grantId)
    {
        var operation = Guid.NewGuid();
        var entity = new FinancialExecutionId(book.PortfolioId, operation);
        var now = DateTime.UtcNow;
        var command = new RetireEsDailyStandingGrantCommand { CommandId = Guid.NewGuid(), OperationId = operation,
            PortfolioId = book.PortfolioId, EntityId = entity, CorrelationId = Guid.NewGuid(), CausationId = Guid.NewGuid(),
            Subject = new(ActorType.Command, RetireEsDailyStandingGrantCommand.Actor, RetireEsDailyStandingGrantCommand.Verb, entity.Format()),
            ExpectedFinancialRevision = 2, RequestedAtUtc = now, ExpiresAtUtc = now.AddMinutes(2),
            Access = new("integration", ["PortfolioAdministrator"]), Body = new() { GrantId = grantId,
                ExpectedBrokerOwnerEpoch = 1, MaximumRecoveryRecords = 1000, Reason = "isolated retirement test" } };
        return command with { InputSha256 = FinancialCanonicalHash.Request(command) };
    }

    [Fact]
    public async Task StandingEnvelopePreventsLegacyWithdrawalFromSpendingItsCashAndIsIdempotent()
    {
        var book = await Book();
        var command = Issue(book);
        var store = new EsDailyStandingGrantStore(Transactions());
        var issued = await store.IssueAsync(command, command.Body.Envelope);
        Assert.True(issued.EventId > 0);
        Assert.Equal(issued.EventId, issued.ToCommittedGrant().CommittedEventId);
        Assert.Equal(issued.Id, (await store.IssueAsync(command, command.Body.Envelope)).Id);
        var denied = await Assert.ThrowsAsync<FinancialOperationException>(() =>
            Post(Request(book, LedgerTransactionKind.WithdrawalRequested, 400, 2)));
        Assert.Equal(FinancialReasons.InsufficientCash, denied.Code);
        await Post(Request(book, LedgerTransactionKind.WithdrawalRequested, 300, 2));
        Assert.Equal(1000m, await Cash(book)); // A requested withdrawal encumbers cash until settlement.
        var query = new FinancialQueryStore(Transactions());
        var balances = await query.ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = command.Access }, new GetAccountBalancesRequest());
        Assert.Equal(0m, balances.Value!.AvailableCash);
        Assert.Equal(3, balances.FinancialRevision);
    }

    [Fact]
    public async Task CompetingStandingGrantsSerializeAndCannotDoubleChargeOrReplaceUnknownExposure()
    {
        var book = await Book();
        var first = Issue(book);
        var second = Issue(book);
        var store = new EsDailyStandingGrantStore(Transactions());
        async Task<bool> Attempt(IssueEsDailyStandingGrantCommand command)
        {
            try { await store.IssueAsync(command, command.Body.Envelope); return true; }
            catch (FinancialOperationException failure) when (failure.Code == FinancialReasons.RevisionConflict) { return false; }
        }
        var results = await Task.WhenAll(Attempt(first), Attempt(second));
        Assert.Single(results, x => x);
        var retry = (results[0] ? second : first) with { ExpectedFinancialRevision = 2 };
        retry = retry with { InputSha256 = FinancialCanonicalHash.Request(retry) };
        var denied = await Assert.ThrowsAsync<FinancialOperationException>(() => store.IssueAsync(retry, retry.Body.Envelope));
        Assert.Equal(FinancialReasons.InsufficientCapacity, denied.Code);
        var balances = await new FinancialQueryStore(Transactions()).ReadAsync(new FinancialReadScope { PortfolioId = book.PortfolioId,
            FundId = book.Funds[0].FundId, Access = first.Access }, new GetAccountBalancesRequest());
        Assert.Equal(300m, balances.Value!.AvailableCash);
    }

    static async Task<FinancialBookConfiguration> Book(bool fourPolicies = false)
    {
        var book = await CreateBook(b =>
        {
            var vector = Vector(b.PortfolioId, b.Funds[0].FundId);
            var prepared = b with { Environment = "Emulator", AuthorityEpoch = 1,
                Funds = [b.Funds[0] with { Reference = b.Funds[0].Reference with { AuthorityEpoch = 1 },
                    Limits = vector.Exposures.Select(x => new CapacityLimit(x.ScopeKind, x.ScopeKey, x.Measure, x.Unit,
                        x.Measure == CapacityMeasure.GrossContracts || x.Measure == CapacityMeasure.PositionSlots ? 1 : 1_000_000)).ToArray() }] };
            if (!fourPolicies) return prepared;
            var fund = prepared.Funds[0];
            var deployments = Enum.GetValues<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind>().Select((kind, index) =>
            {
                var reference = fund.Reference with { DeploymentKey = TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.ExecutionDeployment(kind) };
                var limits = vector.Exposures.Where(value => value.ScopeKind == CapacityScopeKind.Fund).Select(value =>
                    new CapacityLimit(CapacityScopeKind.Deployment, FinancialScopeKeys.Deployment(reference.DeploymentKey), value.Measure,
                        value.Unit, value.Measure is CapacityMeasure.GrossContracts or CapacityMeasure.PositionSlots ? 1 : 1_000_000)).ToArray();
                return new FinancialDeploymentAuthority(reference, limits, index == 0 ? 400 : 700);
            }).ToArray();
            return prepared with { Funds = [fund with { Deployments = deployments }] };
        });
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0));
        return book;
    }

    static IssueEsDailyStandingGrantCommand Issue(FinancialBookConfiguration book)
    {
        var operation = Guid.NewGuid();
        var entity = new FinancialExecutionId(book.PortfolioId, operation);
        var now = DateTime.UtcNow;
        var command = new IssueEsDailyStandingGrantCommand { CommandId = Guid.NewGuid(), OperationId = operation,
            PortfolioId = book.PortfolioId, EntityId = entity, CorrelationId = Guid.NewGuid(), CausationId = Guid.NewGuid(),
            Subject = new(ActorType.Command, IssueEsDailyStandingGrantCommand.Actor, IssueEsDailyStandingGrantCommand.Verb, entity.Format()),
            ExpectedFinancialRevision = 1, RequestedAtUtc = now, ExpiresAtUtc = now.AddMinutes(2),
            Access = new("integration", ["PortfolioAdministrator"]), Body = new() { GrantId = Guid.NewGuid(), BookId = book.BookId,
                FundId = book.Funds[0].FundId, OwnerGeneration = Guid.NewGuid(), AccountAlias = book.ExecutionAccountReference,
                ExactContract = "ES-test", PolicyHash = new('a', 64), ValidUntilUtc = now.AddMinutes(10), MaximumConsumedIntents = 1000,
                Envelope = Vector(book.PortfolioId, book.Funds[0].FundId), Authority = book.Funds[0].Reference, InitialAccountCash = 1000 } };
        return command with { InputSha256 = FinancialCanonicalHash.Request(command) };
    }

    static CapacityRequirements Vector(int portfolio, int fund)
    {
        var values = new[] { (CapacityMeasure.SettlementCash, CapacityUnit.Usd, 700m), (CapacityMeasure.LossCharge, CapacityUnit.Usd, 700m),
            (CapacityMeasure.Margin, CapacityUnit.Usd, 700m), (CapacityMeasure.GrossNotional, CapacityUnit.Usd, 100_000m),
            (CapacityMeasure.PositionSlots, CapacityUnit.Positions, 1m), (CapacityMeasure.GrossContracts, CapacityUnit.Contracts, 1m) };
        var vector = new CapacityRequirements { Currency = "USD", MarginFunding = 700, MarginRequirement = 700, LossCharge = 700,
            GrossNotional = 100_000, GrossContracts = 1, PositionSlots = 1, AccountingMethodVersion = 1,
            Exposures = new[] { (CapacityScopeKind.Portfolio, portfolio.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                (CapacityScopeKind.Fund, fund.ToString(System.Globalization.CultureInfo.InvariantCulture)) }
                .SelectMany(scope => values.Where(x => scope.Item1 != CapacityScopeKind.Portfolio || x.Item1 != CapacityMeasure.GrossContracts)
                    .Select(x => new CapacityExposure { ScopeKind = scope.Item1, ScopeKey = scope.Item2, Measure = x.Item1,
                        Unit = x.Item2, Amount = x.Item3, MethodVersion = 1 })).ToArray() };
        return vector with { ContentHash = CapacityAdmissionModel.Hash(vector) };
    }
}
