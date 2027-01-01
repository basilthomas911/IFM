using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.Storage.BacktestingDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Bootstraps administrative actors only. It cannot activate a trading application or replay worker.</summary>
public sealed class BacktestingControlRuntime(IActorSupervisor supervisor, EventSourceSchemaDb eventSchema,
    SequenceIdSchemaDb sequenceSchema, BacktestingSchemaDb controlSchema, ILogger<BacktestingControlRuntime> logger) : IAsyncDisposable, IBacktestingControlReadiness
{
    readonly SemaphoreSlim lifecycle = new(1, 1);
    FileStream? endpointLease;
    bool stopped;
    int running;

    public async Task StartAsync(CancellationToken physicalCancellation)
    {
        await lifecycle.WaitAsync(physicalCancellation).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            if (endpointLease is not null) throw new InvalidOperationException("BACKTEST.CONTROL.ALREADY_STARTED");
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "Backtesting");
            Directory.CreateDirectory(directory);
            try { endpointLease = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(Path.Combine(directory, "control-endpoint-v1.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) { throw new InvalidOperationException("BACKTEST.CONTROL.ENDPOINT_ALREADY_OWNED", error); }
            // Resolve the strictly fenced control schema before any other schema is touched.
            await controlSchema.CreateAsync(controlSchema.ManagedObjects, physicalCancellation).ConfigureAwait(false);
            await sequenceSchema.CreateAsync(sequenceSchema.ManagedObjects, physicalCancellation).ConfigureAwait(false);
            await eventSchema.CreateAsync(eventSchema.ManagedObjects, physicalCancellation).ConfigureAwait(false);
            var bootstrap = ActorSystemBootstrap.For(supervisor);
            bootstrap.RequireCoordinatedStartup();
            bootstrap.ConfigureStartupActors([SystemAdminBacktestingRunCommandActor.Actor, SystemAdminBacktestingRunQueryActor.Actor]);
            await ActorRuntimeStartup.StartAsync(supervisor, logger, physicalCancellation).ConfigureAwait(false);
            bootstrap.Complete();
            await bootstrap.ActivateStartupAsync(physicalCancellation).ConfigureAwait(false);
            Volatile.Write(ref running, 1);
        }
        finally { lifecycle.Release(); }
    }

    public async ValueTask StopAsync(CancellationToken physicalCancellation)
    {
        await lifecycle.WaitAsync(physicalCancellation).ConfigureAwait(false);
        try
        {
            if (stopped) return;
            Volatile.Write(ref running, 0);
            await supervisor.ShutdownAsync(physicalCancellation).ConfigureAwait(false);
            endpointLease?.Dispose();
            endpointLease = null;
            stopped = true;
        }
        finally { lifecycle.Release(); }
    }
    public ValueTask DisposeAsync() => StopAsync(CancellationToken.None);
    public bool IsReady => Volatile.Read(ref running) != 0 && supervisor.IsReady && ActorSystemBootstrap.For(supervisor).IsComplete;
    public bool TradingBusinessActivated => ActorSystemBootstrap.For(supervisor).BusinessIsActive;
}
