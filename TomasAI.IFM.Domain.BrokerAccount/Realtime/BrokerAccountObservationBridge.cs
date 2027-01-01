using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Event.Actor;
using TomasAI.IFM.Domain.BrokerAccount.Logging;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.BrokerAccount.Realtime;

/// <summary>Consumes the single account callback stream and routes snapshots through the command mailbox.</summary>
public sealed partial class BrokerAccountObservationBridge : IAsyncDisposable,IDisposable
{
    readonly IActorSupervisor supervisor;
    readonly ILogger<BrokerAccountObservationBridge> logger;
    readonly TimeSpan interval;
    public BrokerAccountObservationBridge(ITradeBroker broker,IActorSupervisor supervisor,ILogger<BrokerAccountObservationBridge> logger)
        :this(broker,supervisor,logger,TimeSpan.FromSeconds(1)){}
    BrokerAccountObservationBridge(ITradeBroker broker,IActorSupervisor supervisor,ILogger<BrokerAccountObservationBridge> logger,
        IBrokerAccountObservationRunAccessor? runContexts)
        :this(broker,supervisor,logger,TimeSpan.FromSeconds(1),runContexts){}
    /// <summary>Explicit resident composition; the existing normal public constructor remains unambiguous.</summary>
    public static BrokerAccountObservationBridge CreateResident(ITradeBroker broker,IActorSupervisor supervisor,
        ILogger<BrokerAccountObservationBridge> logger,IBrokerAccountObservationRunAccessor runContexts)
        =>new(broker,supervisor,logger,runContexts??throw new ArgumentNullException(nameof(runContexts)));
    internal BrokerAccountObservationBridge(ITradeBroker broker,IActorSupervisor supervisor,ILogger<BrokerAccountObservationBridge> logger,TimeSpan pollInterval)
        :this(broker,supervisor,logger,pollInterval,null){}
    internal BrokerAccountObservationBridge(ITradeBroker broker,IActorSupervisor supervisor,ILogger<BrokerAccountObservationBridge> logger,TimeSpan pollInterval,
        IBrokerAccountObservationRunAccessor? runContexts)
    {
        defaultState=new(broker);this.runContexts=runContexts;this.supervisor=supervisor;this.logger=logger;
        interval=pollInterval>TimeSpan.Zero?pollInterval:throw new ArgumentOutOfRangeException(nameof(pollInterval));
    }
    public bool IsHealthy=>Volatile.Read(ref converged)==1 && Volatile.Read(ref readerActive)==1 && _run?.IsFaulted!=true;
    public string? LastFailure=>Volatile.Read(ref publicationError)??Volatile.Read(ref readerError);
    public long ConfirmedSnapshots=>Interlocked.Read(ref confirmed);

    /// <summary>Starts the account stream and records one initial resynchronization snapshot.</summary>
    public async ValueTask StartAsync()
    {
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this); applicationStopping=false; }
        finally { applicationLifecycle.Release(); }
        if(runContexts is null)await StartStateAsync(defaultState,null).ConfigureAwait(false);
    }

    /// <summary>Stops the account stream and awaits a clean reader exit.</summary>
    public async ValueTask StopAsync()
    {
        RunState[] states;
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try { applicationStopping=true; states=knownStates.Keys.ToArray(); }
        finally { applicationLifecycle.Release(); }
        await Task.WhenAll(states.Select(state=>StopStateAsync(state).AsTask())).ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while(!supervisor.IsReady)await Task.Delay(TimeSpan.FromMilliseconds(10),cancellationToken).ConfigureAwait(false);
        if (broker.ReplayObservationContext is { ControlledAccountPublication: true } replay)
        {
            await PublishControlledAsync(replay, cancellationToken).ConfigureAwait(false);
            return;
        }
        await Task.WhenAll(ReadSupervisedAsync(cancellationToken),PublishLatestAsync(cancellationToken)).ConfigureAwait(false);
    }

    async Task PublishControlledAsync(IBrokerObservationReplayContext replay, CancellationToken token)
    {
        var initialized = false; var resynchronized = false;
        Volatile.Write(ref readerActive, 1);
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (initialized && !replay.HasPendingAccountSnapshots)
                {
                    await replay.WaitForAccountPublicationAsync(token).ConfigureAwait(false);
                    if (!replay.HasPendingAccountSnapshots) continue;
                }
                try
                {
                    await snapshotPublication.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        if (pendingAccount is null)
                        {
                            var snapshot = resynchronized ? await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false)
                                : await broker.ResynchronizeAccountAsync(token).ConfigureAwait(false);
                            if (!snapshot.Complete) throw new IOException("Replay broker account checkpoint is unresolved; retaining the causal frame for recovery.");
                            resynchronized = true; pendingAccount = BrokerAccountSnapshotEvidence.From(snapshot);
                        }
                        // The request is a committed financial callback or an
                        // explicit logical-clock refresh. Preserve the exact
                        // pending payload across uncertain publication replies.
                        await RecordAsync(pendingAccount, token).ConfigureAwait(false);
                        lastConfirmedAccount = pendingAccount; pendingAccount = null; initialized = true;
                        Interlocked.Increment(ref confirmed); Volatile.Write(ref publicationError, null); Volatile.Write(ref converged, 1);
                    }
                    finally { snapshotPublication.Release(); }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception error)
                {
                    Volatile.Write(ref converged, 0); Volatile.Write(ref publicationError, error.Message);
                    logger.AccountObservationFailed(error, broker.AccountAlias, Guid.Empty);
                    // Delivery retries remain physical while their causal work
                    // holds logical time. No physical polling creates new work.
                    await Task.Delay(interval, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { Volatile.Write(ref readerActive, 0); }
    }

    async Task ReadSupervisedAsync(CancellationToken token)
    {
        while(!token.IsCancellationRequested)
        {
            try
            {
                Volatile.Write(ref readerActive,1);
                await foreach(var observation in broker.ObserveAccountAsync(token).ConfigureAwait(false))
                {
                    if(observation.Kind is not (BrokerObservationKind.AccountSnapshot or BrokerObservationKind.GateChanged or BrokerObservationKind.ConnectionChanged))continue;
                    Volatile.Write(ref readerError,null);wakeups.Writer.TryWrite(true);
                }
                throw new IOException("Broker account callback reader ended before shutdown.");
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){return;}
            catch(Exception error)
            {
                Volatile.Write(ref readerActive,0);Volatile.Write(ref readerError,error.Message);
                logger.AccountObservationFailed(error,broker.AccountAlias,Guid.Empty);wakeups.Writer.TryWrite(true);
                await Task.Delay(interval,token).ConfigureAwait(false);
            }
        }
    }

    async Task PublishLatestAsync(CancellationToken token)
    {
        var resynchronized=false;
        while(!token.IsCancellationRequested)
        {
            try
            {
                await snapshotPublication.WaitAsync(token).ConfigureAwait(false);
                try
                {
                if(pendingAccount is null)
                {
                    var snapshot=resynchronized?await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false):await broker.ResynchronizeAccountAsync(token).ConfigureAwait(false);
                    resynchronized=true;var evidence=BrokerAccountSnapshotEvidence.From(snapshot);
                    if(lastConfirmedAccount is null || !SameState(lastConfirmedAccount,evidence))pendingAccount=evidence;
                }
                if(pendingAccount is not null)
                {
                    await RecordAsync(pendingAccount,token).ConfigureAwait(false);
                    lastConfirmedAccount=pendingAccount;pendingAccount=null;Interlocked.Increment(ref confirmed);
                }
                Volatile.Write(ref publicationError,null);Volatile.Write(ref converged,1);
                }
                finally{snapshotPublication.Release();}
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){return;}
            catch(Exception error)
            {
                // Keep the exact unconfirmed payload and retry even when no further callback arrives.
                Volatile.Write(ref converged,0);Volatile.Write(ref publicationError,error.Message);
                logger.AccountObservationFailed(error,broker.AccountAlias,Guid.Empty);
            }
            using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);wait.CancelAfter(interval);
            try{await wakeups.Reader.ReadAsync(wait.Token).ConfigureAwait(false);}
            catch(OperationCanceledException) when(!token.IsCancellationRequested){}
        }
    }

    static bool SameState(BrokerAccountSnapshotEvidence x,BrokerAccountSnapshotEvidence y)=>x.AccountAlias==y.AccountAlias && x.Currency==y.Currency
        && x.CashBalance==y.CashBalance && x.AvailableFunds==y.AvailableFunds && x.Complete==y.Complete && x.NewRiskAllowed==y.NewRiskAllowed
        && x.Generation==y.Generation && x.SourceSequence==y.SourceSequence && x.Positions.SequenceEqual(y.Positions);

    /// <summary>Publishes an immutable owner checkpoint through the same authoritative snapshot event route.</summary>
    public ValueTask PublishOwnerCheckpointAsync(BrokerAccountSnapshotEvidence evidence,CancellationToken cancellationToken=default)
        =>PublishOwnerCheckpointAsync(_=>ValueTask.FromResult(evidence),cancellationToken);
    /// <summary>Freezes and commits an administrative owner boundary before any same-revision polling snapshot can publish.</summary>
    public ValueTask PublishOwnerCheckpointAsync(Func<BrokerAccountSnapshotEvidence> freezeOwner,CancellationToken cancellationToken=default)
        =>PublishOwnerCheckpointAsync(_=>ValueTask.FromResult(freezeOwner()),cancellationToken);
    public async ValueTask PublishOwnerCheckpointAsync(Func<CancellationToken,ValueTask<BrokerAccountSnapshotEvidence>> freezeOwner,CancellationToken cancellationToken=default)
    {
        ArgumentNullException.ThrowIfNull(freezeOwner);
        await snapshotPublication.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if(pendingAccount is not null)throw new InvalidOperationException("An earlier account snapshot publication is unsettled; retry after it converges.");
            var evidence=await freezeOwner(cancellationToken).ConfigureAwait(false);ArgumentNullException.ThrowIfNull(evidence);
            if(evidence.AccountAlias!=broker.AccountAlias||evidence.SourceSequence<=0||!evidence.Complete)
                throw new ArgumentException("An exact complete committed account snapshot is required.",nameof(freezeOwner));
            pendingAccount=evidence;
            await RecordAsync(evidence,cancellationToken).ConfigureAwait(false);
            lastConfirmedAccount=evidence;pendingAccount=null;
        }
        finally{snapshotPublication.Release();}
    }
    private async ValueTask RecordAsync(BrokerAccountSnapshotEvidence evidence,
        CancellationToken cancellationToken)
    {
        var id = new BrokerAccountId(evidence.AccountAlias);
        var eventId = BrokerAccountSnapshotIdentity.Create(broker.Environment, evidence);
        var observed = new BrokerAccountSnapshotObservedEvent
        {
            Id = eventId,
            CommandId = eventId,
            Subject = new(ActorType.Event, BrokerAccountEventActor.ActorName,
                BrokerAccountSnapshotObservedEvent.Verb, id.Format()),
            EntityId = id,
            AggregateId = id.Format(),
            EventSource = nameof(BrokerAccountObservationBridge),
            ReceivedOn = evidence.AsOfUtc,
            Environment = broker.Environment,
            Snapshot = evidence
        };
        var producer = supervisor.GetJSProducer(new ActorMailboxId(ActorType.Event, BrokerAccountEventActor.ActorName));
        using (broker.ReplayObservationContext?.EnterAccountSnapshot(evidence.Generation, evidence.SourceSequence))
        {
        broker.ReplayObservationContext?.RestoreAccountPublicationOrigin(eventId, observed);
        await producer.SendAsync<BrokerAccountSnapshotObservedEvent, BrokerAccountId>(
            observed.Subject, observed, cancellationToken).ConfigureAwait(false);
        }
        broker.ReplayObservationContext?.ConfirmAccountSnapshotPublished(evidence.Generation, evidence.SourceSequence);
    }


    /// <summary>Stops and releases the account observation bridge.</summary>
    public async ValueTask DisposeAsync() {Interlocked.Exchange(ref disposed,1);await StopAsync().ConfigureAwait(false);}

    /// <summary>Stops the account observation bridge during synchronous container disposal.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
