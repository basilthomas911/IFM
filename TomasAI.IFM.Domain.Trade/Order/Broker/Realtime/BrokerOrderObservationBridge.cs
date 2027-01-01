using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Order.Broker.Logging;
using TomasAI.IFM.Domain.Trade.Order.Broker.Event.Actor;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;

/// <summary>Owns the single application broker observation subscription and routes facts through actor mailboxes.</summary>
public sealed partial class BrokerOrderObservationBridge : IAsyncDisposable, IDisposable
{
    readonly IActorSupervisor supervisor;
    readonly ILogger<BrokerOrderObservationBridge> logger;
    readonly IBrokerOrderObservationRunAccessor? runContexts;
    public BrokerOrderObservationBridge(ITradeBroker broker, IActorSupervisor supervisor,
        ILogger<BrokerOrderObservationBridge> logger) : this(broker, supervisor, logger, null) { }
    BrokerOrderObservationBridge(ITradeBroker broker, IActorSupervisor supervisor,
        ILogger<BrokerOrderObservationBridge> logger, IBrokerOrderObservationRunAccessor? runContexts)
    { defaultState = new(broker); this.supervisor = supervisor; this.logger = logger; this.runContexts = runContexts; }
    /// <summary>Explicit resident composition keeps the sole normal public constructor compatible with existing DI.</summary>
    public static BrokerOrderObservationBridge CreateResident(ITradeBroker broker, IActorSupervisor supervisor,
        ILogger<BrokerOrderObservationBridge> logger, IBrokerOrderObservationRunAccessor runContexts)
        => new(broker, supervisor, logger, runContexts ?? throw new ArgumentNullException(nameof(runContexts)));

    /// <summary>Starts exactly one order-observation reader.</summary>
    public async ValueTask StartAsync()
    {
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); applicationStopping = false; }
        finally { applicationLifecycle.Release(); }
        // Resident startup establishes the service only; it cannot select a Run.
        if (runContexts is null) await StartStateAsync(defaultState, null).ConfigureAwait(false);
    }

    /// <summary>Stops the observation reader and waits for a clean exit.</summary>
    public async ValueTask StopAsync()
    {
        RunState[] states;
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try { applicationStopping = true; states = knownStates.Keys.ToArray(); }
        finally { applicationLifecycle.Release(); }
        await Task.WhenAll(states.Select(state => StopStateAsync(state).AsTask())).ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var observation in broker.ObserveOrdersAsync(cancellationToken).ConfigureAwait(false))
        {
            // A failed or uncertain send retains the current fact. Never let a successor overtake it.
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using (broker.ReplayObservationContext?.EnterOrder(observation.ObservationId))
                    {
                    if (observation.Kind is not (BrokerObservationKind.AccountSnapshot or BrokerObservationKind.GateChanged or BrokerObservationKind.ConnectionChanged))
                    {
                        if (TryParse(observation.BrokerOrderId, out var id))
                            await RouteAsync(id, observation, cancellationToken).ConfigureAwait(false);
                        else
                            await VerifyRetainedSubmissionAsync(observation, cancellationToken).ConfigureAwait(false);
                    }
                    if (broker.HasRecoverableOrderObservations)
                        await broker.AcknowledgeOrderObservationAsync(observation.ObservationId, cancellationToken).ConfigureAwait(false);
                    }
                    broker.ReplayObservationContext?.ConfirmOrderPublished(observation.ObservationId);
                    logger.Routed(observation.Kind.ToString(), observation.BrokerOrderId, observation.ObservationId);
                    break;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception exception)
                {
                    logger.Failed(exception, "BrokerOrder.OBSERVATION.ROUTE_FAILED", observation.BrokerOrderId, observation.ObservationId);
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask RouteAsync(BrokerOrderId brokerOrderId, BrokerObservation observation,
        CancellationToken cancellationToken = default)
    {
        if (observation.Kind is BrokerObservationKind.AccountSnapshot or
            BrokerObservationKind.GateChanged or BrokerObservationKind.ConnectionChanged)
            return;

        var evidence = new BrokerOrderObservationEvidence
        {
            ObservationId = observation.ObservationId,
            Kind = observation.Kind switch
            {
                BrokerObservationKind.Acknowledged => BrokerOrderObservationKind.Acknowledged,
                BrokerObservationKind.Execution => BrokerOrderObservationKind.Execution,
                BrokerObservationKind.Commission => BrokerOrderObservationKind.Commission,
                BrokerObservationKind.Rejected => BrokerOrderObservationKind.Rejected,
                BrokerObservationKind.Cancelled => BrokerOrderObservationKind.Cancelled,
                BrokerObservationKind.OrderCompleted => BrokerOrderObservationKind.OrderCompleted,
                _ => BrokerOrderObservationKind.Unknown
            },
            AccountAlias = observation.AccountAlias,
            OperationId = observation.OperationId,
            ComponentId = observation.ComponentId,
            LegId = observation.LegId,
            ContractId = observation.ContractId,
            ExternalExecutionId = observation.ExternalExecutionId,
            SignedQuantity = observation.SignedQuantity,
            Price = observation.Price,
            Commission = observation.Commission,
            ModeledExecutionCostUsd = observation.ModeledExecutionCostUsd,
            ModeledExecutionCostProfile = observation.ModeledExecutionCostProfile,
            OrderRevision = observation.OrderRevision,
            SourceEpoch = observation.SourceEpoch,
            SourceSequence = observation.SourceSequence,
            OccurredAtUtc = observation.OccurredAtUtc,
            Category = observation.Category,
            Detail = observation.Detail,
            ContentHash = ContentHash(observation),
            ExecutionFinal = observation.ExecutionFinal
        };
        var eventId = DeterministicId("broker-observation", observation.ObservationId.ToString("N"));
        var domainEvent = new BrokerOrderObservationReceivedEvent
        {
            Id = eventId,
            CommandId = eventId,
            Subject = new(ActorType.Event, BrokerOrderEventActor.ActorName,
                BrokerOrderObservationReceivedEvent.Verb, brokerOrderId.Format()),
            EntityId = brokerOrderId,
            AggregateId = brokerOrderId.Format(),
            EventSource = nameof(BrokerOrderObservationBridge),
            ReceivedOn = observation.OccurredAtUtc,
            Observation = evidence
        };
        var producer = supervisor.GetJSProducer(new ActorMailboxId(ActorType.Event, BrokerOrderEventActor.ActorName));
        broker.ReplayObservationContext?.RestoreOrderPublicationOrigin(observation.ObservationId, domainEvent);
        await producer.SendAsync<BrokerOrderObservationReceivedEvent, BrokerOrderId>(
            domainEvent.Subject, domainEvent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches and republishes exact broker facts with the same identities as the live observation stream.</summary>
    public async ValueTask<BrokerObservation[]> ReconcileAsync(BrokerOrderDefinition order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var brokerOrderId = order.Id.Format();
        if (!string.Equals(broker.AccountAlias, order.Order.BrokerAccountAlias, StringComparison.Ordinal) ||
            (byte)broker.Environment != (byte)order.Order.BrokerEnvironment)
            throw new InvalidOperationException("BrokerOrder.RECONCILE_ACCOUNT_MISMATCH");

        var observations = await broker.ReconcileOrderAsync(brokerOrderId, cancellationToken).AsTask()
            .WaitAsync(cancellationToken).ConfigureAwait(false);
        var facts = observations.Where(static observation => observation.Kind is not
            (BrokerObservationKind.AccountSnapshot or BrokerObservationKind.GateChanged or BrokerObservationKind.ConnectionChanged)).ToArray();
        if (facts.Any(fact => !string.Equals(fact.BrokerOrderId, brokerOrderId, StringComparison.Ordinal) ||
            !string.Equals(fact.AccountAlias, broker.AccountAlias, StringComparison.Ordinal) || fact.ComponentId != order.Id.ComponentId))
            throw new InvalidOperationException("BrokerOrder.RECONCILE_IDENTITY_MISMATCH");

        foreach (var fact in facts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RouteAsync(order.Id, fact, cancellationToken).ConfigureAwait(false);
        }

        return facts;
    }

    // ESD facts belong to the fenced submission journal. Advancing the legacy cursor never removes them.
    private async Task VerifyRetainedSubmissionAsync(BrokerObservation fact, CancellationToken token)
    {
        if (broker.Environment != TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator ||
            !broker.SupportsAcknowledgedSubmissionRecovery || !fact.BrokerOrderId.StartsWith("ESD/",StringComparison.Ordinal) ||
            fact.AccountAlias != broker.AccountAlias)
            throw new InvalidOperationException("BrokerOrder.OBSERVATION.IDENTITY_INVALID");
        var owner = await broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
        var coverage = await broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,100000,token).ConfigureAwait(false);
        var order = coverage.Orders.Single(x => x.Request.BrokerOrderId == fact.BrokerOrderId);
        if (!owner.ExclusiveOwnerActive || coverage.AccountAlias != fact.AccountAlias ||
            order.Identity is not { } id || id.GrantId == Guid.Empty || id.OperationId != order.Request.OperationId ||
            fact.BrokerOrderId != $"ESD/{id.PortfolioId}/{id.FundId}/{id.OrderId}/{id.TradeId}" ||
            !coverage.Identities.Contains(id) || !coverage.Observations.Contains(fact))
            throw new InvalidOperationException("BrokerOrder.OBSERVATION.UNPROVEN_SUBMISSION");
    }

    private static bool TryParse(string value, out BrokerOrderId id)
    {
        id = default;
        var fields = value.Split('.');
        if (fields.Length != 5 || !int.TryParse(fields[0], System.Globalization.CultureInfo.InvariantCulture, out var portfolioId) ||
            !int.TryParse(fields[1], System.Globalization.CultureInfo.InvariantCulture, out var fundId) || !int.TryParse(fields[2], System.Globalization.CultureInfo.InvariantCulture, out var orderId) ||
            !Guid.TryParseExact(fields[3], "N", out var attempt) || !Guid.TryParseExact(fields[4], "N", out var component))
            return false;
        id = new(new(new(portfolioId, fundId, orderId), attempt), component);
        return id.IsValid;
    }

    private static Guid DeterministicId(params string[] parts) => new(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);

    internal static string ContentHash(BrokerObservation observation) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join('|', observation.Kind, observation.AccountAlias,
            observation.BrokerOrderId, observation.OperationId, observation.ComponentId,
            observation.LegId, observation.ContractId, observation.ExternalExecutionId,
            observation.SignedQuantity, observation.Price, observation.Commission,
            observation.OrderRevision, observation.SourceEpoch, observation.SourceSequence,
            observation.OccurredAtUtc.Ticks, observation.Category, observation.Detail) +
            (observation.ExecutionFinal ? "|execution-final" : string.Empty) +
            (observation.ModeledExecutionCostUsd != 0 || observation.ModeledExecutionCostProfile is not null
                ? "|modeled-execution-cost:" + observation.ModeledExecutionCostUsd.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + observation.ModeledExecutionCostProfile
                : string.Empty))));

    /// <summary>Stops and releases the bridge.</summary>
    public async ValueTask DisposeAsync() { Interlocked.Exchange(ref disposed, 1); await StopAsync().ConfigureAwait(false); }

    /// <summary>Stops the order observation bridge during synchronous container disposal.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
