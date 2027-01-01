using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public interface IEsDailyResidentExecutionHost
{
    EsDailyTradeExecutionCommandActor ExecutionActor { get; }
    EsDailyResidentIdentifierPools IdentifierPools => throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_IDENTIFIERS_NOT_PREPARED");
    IEsDailyExecutionActorRunLease CaptureCurrentRun() => throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_CAPTURE_UNAVAILABLE");
    void AttachRun(EsDailyExecutionActorRunState state);
    void ReleaseRun(EsDailyExecutionActorRunState state, EsDailyExecutionHostPermit permit);
}

/// <summary>Application-owned physical executor. Attaching Run data starts no actor/thread.</summary>
public sealed partial class EsDailyResidentExecutionHost : IEsDailyResidentExecutionHost, IAsyncDisposable
{
    readonly ICommandActorContext<EsDailyTradeExecutionCommandActor> context;
    readonly IEsDailyExecutionActorRunBinding runs;
    readonly SemaphoreSlim lifetime = new(1, 1);
    bool started, stopping, stopped;
    EsDailyExecutionActorRunState? attached;
    bool actorAttached;
    public EsDailyTradeExecutionCommandActor ExecutionActor { get; }
    public IEsDailyExecutionActorRunLease CaptureCurrentRun() => runs.CaptureCurrent();
    public EsDailyResidentExecutionHost(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        EsDailyExecutionRuntimeOptions options, ActorSystemBootstrap bootstrap,
        IEsDailyExecutionActorRunBinding runs, ILogger<EsDailyTradeExecutionCommandActor> logger)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(bootstrap); ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(logger);
        if (!options.Enabled) throw new ArgumentException("An enabled resident financial executor is required.", nameof(options));
        this.context = context; this.runs = runs;
        ExecutionActor = EsDailyTradeExecutionCommandActor.CreateResident(context, options, bootstrap, runs, logger);
    }
    public async Task StartAsync(CancellationToken token)
    {
        await lifetime.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(stopping || stopped, this);
            if (started) return;
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)ExecutionActor).OnStartup(context).ConfigureAwait(false);
            started = true;
        }
        finally { lifetime.Release(); }
    }
    public void AttachRun(EsDailyExecutionActorRunState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lifetime.Wait();
        try
        {
            if (!started || stopping || stopped)
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_STARTUP_REQUIRED");
            if (attached is not null)
                throw new InvalidOperationException("ES_DAILY.EXECUTION.PREVIOUS_RUN_STILL_ATTACHED");
            runs.BindCurrent(state);
            attached = state;
            try
            {
                ExecutionActor.AttachResidentRun(state);
                actorAttached = true;
            }
            catch (Exception primary)
            {
                // Session construction has not returned yet. A rejected actor binding must
                // not leave the context occupied, or be mistaken for an attached executor.
                try { runs.ReleaseCurrent(state); attached = null; }
                catch (Exception cleanup)
                {
                    // Retain the exact binding on this host; ReleaseRun can retry cleanup
                    // without attempting to retire an actor state that was never attached.
                    throw new AggregateException("ES_DAILY.EXECUTION.RESIDENT_ATTACH_CLEANUP_PENDING", primary, cleanup);
                }
                throw;
            }
        }
        finally { lifetime.Release(); }
    }
    public void ReleaseRun(EsDailyExecutionActorRunState state, EsDailyExecutionHostPermit permit)
    {
        ArgumentNullException.ThrowIfNull(state); ArgumentNullException.ThrowIfNull(permit);
        lifetime.Wait();
        try
        {
            if (!ReferenceEquals(attached, state) || !ReferenceEquals(permit, state.Permit))
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_NOT_OWNED");
            if (actorAttached)
            {
                ExecutionActor.RetireResidentRun(state, permit);
                actorAttached = false;
            }
            // A binding-release failure retains attached and can be retried without
            // attempting a second actor retirement or discarding original ownership.
            runs.ReleaseCurrent(state);
            attached = null;
        }
        finally { lifetime.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await lifetime.WaitAsync().ConfigureAwait(false);
        try
        {
            if (stopped) return;
            stopping = true;
            if (attached is not null)
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_STILL_ATTACHED");
            await ExecutionActor.DisposeAsync().ConfigureAwait(false); stopped = true;
        }
        finally { lifetime.Release(); }
    }
}
