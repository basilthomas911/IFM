using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Host-owned explicit financial recipe; no authored Run/owner/grant identity is reused by a later Run.</summary>
public sealed record BacktestingResidentFinancialSetup(bool Enabled = false,
    BacktestingNormalFinancialSettings? Settings = null, ReplayPortfolioFinancialBaseline? Baseline = null,
    BacktestingResidentFinancialSourceProfile SourceProfile = BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam,
    BacktestingPreparedFinancialHostSetup? Host = null);

public enum BacktestingResidentFinancialSourceProfile { PreparedHistoricalRam = 1, LegacyNativeJournal = 2 }

/// <summary>Profile selection is explicit; no legacy journal fallback may masquerade as prepared RAM.</summary>
public static class BacktestingResidentFinancialSourceSelection
{
    public static void Require(BacktestingResidentFinancialSourceProfile profile,IBacktestingResidentFinancialSourceOwner source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(!Enum.IsDefined(profile))throw new InvalidDataException("BACKTEST.FINANCIAL.UNKNOWN_SOURCE_PROFILE");
        if(profile==BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam)
        {
            var ram=source.RamSource??throw new InvalidDataException("BACKTEST.FINANCIAL.PREPARED_RAM_SOURCE_REQUIRED");
            ram.RequireHealthy();
            if(ram.Identity.Kind!=EsDailyRamSourceKind.PreparedHistorical||ram.Identity.RunId!=source.RunId||ram.Identity.SourceEpoch!=source.SourceEpoch)
                throw new InvalidDataException("BACKTEST.FINANCIAL.PREPARED_RAM_SOURCE_SCOPE_CHANGED");
        }
        else if(source.RamSource is not null)throw new InvalidDataException("BACKTEST.FINANCIAL.LEGACY_PROFILE_SOURCE_MISMATCH");
    }
}

/// <summary>Initialized actual graph output. The creator owns partial allocations and must surface them as
/// BacktestingResidentFinancialScopeCreationFailure rather than discard them on cancellation/fault.</summary>
public sealed record BacktestingResidentFinancialGraph(EsDailyTypedNormalFinancialComposition Financial,
    IBacktestingResidentFinancialSourceOwner Source, IAsyncDisposable Owner, EsDailyCanonicalLimits Limits);

/// <summary>Saved immutable preparation is reused; every enabled creation requests a fresh actual normal graph.
/// The default path installs only the ordinary nonfinancial runner. Construction never resolves/starts a graph.</summary>
public sealed class BacktestingResidentFinancialScopeFactory : IBacktestingPreparedResidentRunnerFactory
{
    readonly BacktestingResidentFinancialSetup setup;
    readonly bool executionReleased;
    readonly Func<BacktestingPreparedResidentContext, BacktestingResidentRunContext, BacktestingResidentFinancialSetup,
        CancellationToken, ValueTask<BacktestingResidentFinancialGraph>>? createNormalGraph;

    public BacktestingResidentFinancialScopeFactory(BacktestingResidentFinancialSetup? setup = null, bool executionReleased = false,
        Func<BacktestingPreparedResidentContext, BacktestingResidentRunContext, BacktestingResidentFinancialSetup,
            CancellationToken, ValueTask<BacktestingResidentFinancialGraph>>? createNormalGraph = null)
    {
        this.setup = setup ?? new(); this.executionReleased = executionReleased; this.createNormalGraph = createNormalGraph;
        if(!Enum.IsDefined(this.setup.SourceProfile))throw new ArgumentException("Explicit supported source profile required.");
        if (this.setup.Enabled && (this.setup.Settings is null || this.setup.Baseline is null&&this.setup.Host is null))
            throw new ArgumentException("Explicit normal financial settings and baseline are required.");
        if (executionReleased && (!this.setup.Enabled || createNormalGraph is null))
            throw new ArgumentException("A released financial profile requires its actual normal graph creator.");
    }

    public IBacktestingResidentRunner Create(BacktestingPreparedResidentContext prepared)
    {
        var typed = new BacktestingTypedPreparedWorkflowRunner(prepared);
        return setup.Enabled ? new FinancialRunner(this, prepared, typed) : typed;
    }

    async ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingPreparedResidentContext prepared,
        BacktestingResidentRunContext run, BacktestingTypedPreparedWorkflowRunner runner, CancellationToken admission)
    {
        admission.ThrowIfCancellationRequested();
        if (!executionReleased || createNormalGraph is null)
            throw new BacktestingControlFailure(503, "BACKTEST.FINANCIAL.EXECUTION_NOT_RELEASED");
        if (run.RunId == Guid.Empty || run.SourceEpoch == Guid.Empty || run.PreparedSessionId != prepared.PreparedSessionId ||
            run.ConfigurationRevision != prepared.Revision) throw new InvalidDataException("BACKTEST.FINANCIAL.FRESH_RUN_IDENTITY_REQUIRED");
        // The real creator performs normal isolated provisioning/startup only after the explicit release check.
        var graph = await createNormalGraph(prepared, run, setup, admission).ConfigureAwait(false);
        // From here cancellation cannot discard the allocated financial owner. Control must receive or retain it.
        BacktestingResidentFinancialScope scope;
        try { BacktestingResidentFinancialSourceSelection.Require(setup.SourceProfile,graph.Source);
            scope = new(run, runner, graph.Financial, graph.Source, graph.Owner, graph.Limits); }
        catch (Exception error)
        {
            // Never dispose a potentially material allocation merely because its returned binding is inconsistent.
            throw new BacktestingResidentFinancialScopeCreationFailure("BACKTEST.FINANCIAL.ALLOCATED_SCOPE_BINDING_FAILED",
                new RejectedAllocation(run, graph, error.GetType().Name));
        }
        if (admission.IsCancellationRequested)
            throw new BacktestingResidentFinancialScopeCreationFailure("BACKTEST.FINANCIAL.ADMISSION_CANCELLED_AFTER_ALLOCATION", scope);
        return scope;
    }

    sealed class FinancialRunner(BacktestingResidentFinancialScopeFactory factory, BacktestingPreparedResidentContext prepared,
        BacktestingTypedPreparedWorkflowRunner runner) : IBacktestingResidentFinancialRunner
    {
        public ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingResidentRunContext run, CancellationToken admissionToken)
            => factory.CreateScopeAsync(prepared, run, runner, admissionToken);
        public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext context, CancellationToken cancellationToken)
            => throw new InvalidOperationException("BACKTEST.FINANCIAL.OWNED_SCOPE_REQUIRED");
    }

    sealed class RejectedAllocation(BacktestingResidentRunContext run, BacktestingResidentFinancialGraph graph, string reason)
        : IBacktestingResidentFinancialScope
    {
        public Guid RunId => run.RunId;
        public Guid SourceEpoch => run.SourceEpoch;
        public BacktestingResidentFinancialStatus FinancialStatus => new(RunId, SourceEpoch, "Retained",
            graph.Financial.Binding.RequiresFinancialJoin, graph.Financial.ObservedFinancialClosure,
            false, false, "Allocated normal graph binding failed: " + reason, graph.Source.EvidencePath);
        public Task<BacktestingResidentRunResult> RunAsync(CancellationToken admissionToken)
            => Task.FromException<BacktestingResidentRunResult>(new InvalidOperationException("BACKTEST.FINANCIAL.STRATEGY_REPLAY_FORBIDDEN"));
        public Task CompleteAsync(CancellationToken materialToken)
            => Task.FromException(new InvalidOperationException("BACKTEST.FINANCIAL.MISMATCHED_ALLOCATION_REQUIRES_OWNED_RECOVERY"));
        public ValueTask DisposeAsync()
            => ValueTask.FromException(new InvalidOperationException("BACKTEST.FINANCIAL.UNJOINED_ALLOCATION_RETAINED"));
    }
}
