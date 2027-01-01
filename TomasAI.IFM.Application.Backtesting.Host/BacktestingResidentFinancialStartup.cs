using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Prepares the clean financial starting state once, before the UI is enabled.
/// Starts the reusable financial application once. Runs receive isolated mutable snapshots,
/// while the same physical actors and transport owners remain alive.</summary>
internal sealed class BacktestingResidentFinancialStartup(
    BacktestingPreparedFinancialHostSetup setup, bool released, BacktestingResidentFinancialResources resources) : IAsyncDisposable
{
    BacktestingPreparedRamNormalGraphCreator? ready;
    BacktestingPreparedRamNormalGraphCreator? owned;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    bool attempted, stopping, disposed;

    public async Task PrepareAsync(BacktestingPreparedResidentContext prepared, CancellationToken token)
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
        ObjectDisposedException.ThrowIf(stopping || disposed, this);
        if (ready is not null) return;
        if (attempted) throw new InvalidOperationException("BACKTEST.RESIDENT.STARTUP_RETAINED_RECOVERY_PENDING");
        RequireSupportedResidentProjectors(setup.ConfigurationTemplates);
        await BacktestingPreparedFinancialAdmission.RequireAsync(setup, released, token).ConfigureAwait(false);
        attempted = true;
        var key = FinancialSeedKey.Compute(setup);
        var seed = await resources.ReadFinancialSeedAsync(key, token).ConfigureAwait(false);
        if (seed is null)
        {
            var id = Guid.NewGuid();
            var run = new BacktestingResidentRunContext(id, 1, prepared.PreparedSessionId, prepared.Revision,
                BacktestingPreparedConfigurationValidation.Strategies.ToImmutableArray(), new(Guid.NewGuid(), prepared.SessionDate, prepared.SessionDate,
                    setup.FinancialSettings.InitialCapitalUsd, key, key));
            await resources.BeginFinancialSeedAsync(key, id, token).ConfigureAwait(false);
            var preparer = new BacktestingPreparedRamNormalGraphCreator(setup, released, resources.PrepareAsync);
            seed = await preparer.PrepareFinancialSeedAsync(prepared, run,
                new(true, setup.FinancialSettings, Host: setup), token).ConfigureAwait(false);
            await resources.SealFinancialSeedAsync(key, id, seed, token).ConfigureAwait(false);
        }
        seed.Require(setup);
        resources.UseFinancialSeed(seed);
        var infrastructure = await resources.PrepareResidentInfrastructureAsync(token).ConfigureAwait(false);
        var creator = new BacktestingPreparedRamNormalGraphCreator(setup, released, resources.PrepareRunSnapshotAsync, seed);
        owned = creator; // Retain the exact owner even if a partial startup fails.
        await creator.StartResidentAsync(prepared, infrastructure, token).ConfigureAwait(false);
        Volatile.Write(ref ready, creator);
        }
        finally { lifecycle.Release(); }
    }

    public ValueTask<BacktestingResidentFinancialGraph> CreateAsync(BacktestingPreparedResidentContext prepared,
        BacktestingResidentRunContext run, BacktestingResidentFinancialSetup financial, CancellationToken token)
    {
        if (Volatile.Read(ref stopping)) throw new BacktestingControlFailure(503, "BACKTEST.RESIDENT.APPLICATION_STOPPING");
        return (Volatile.Read(ref ready) ?? throw new BacktestingControlFailure(503,
            "BACKTEST.FINANCIAL.STARTUP_PREPARATION_REQUIRED")).CreateAsync(prepared, run, financial, token);
    }

    public async ValueTask DisposeAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed) return;
            Volatile.Write(ref stopping, true); Volatile.Write(ref ready, null);
            if (owned is not null) await owned.DisposeAsync().ConfigureAwait(false);
            owned = null; disposed = true;
        }
        finally { lifecycle.Release(); }
    }

    /// <summary>The current minimal resident profile supports the normal durable queue path.
    /// Global background outbox/metric pollers do not yet select private Run targets.
    /// Reject that different profile; never silently turn off requested financial durability.</summary>
    internal static void RequireSupportedResidentProjectors(IReadOnlyDictionary<string, string?> configuration)
    {
        foreach (var name in new[] { "TransactionalOutboxEnabled", "BacklogMetricsPollingEnabled" })
        {
            var key = "EventProjectorReliability:" + name;
            if (!configuration.TryGetValue(key, out var text) || text is null) continue; // Existing option defaults are false.
            if (!bool.TryParse(text, out var enabled)) throw new InvalidDataException("BACKTEST.RESIDENT.PROJECTOR_PROFILE_FLAG_INVALID:" + name);
            if (enabled) throw new InvalidOperationException("BACKTEST.RESIDENT.GLOBAL_PROJECTOR_BACKGROUND_SCOPE_UNSUPPORTED:" + name);
        }
    }
}
