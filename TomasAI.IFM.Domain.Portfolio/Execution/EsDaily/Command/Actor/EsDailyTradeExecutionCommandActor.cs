using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MessagePack;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Validation;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Operations;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

/// <summary>Opt-in resident CommandActor. Its supervised single worker, not the default SQL command pipeline, owns execution.</summary>
public sealed class EsDailyTradeExecutionCommandActor : BaseEventSourceCommandActor<EsDailyTradeExecutionCommandActor>, IAsyncDisposable
{
    public const string ActorName = ArmEsDailyExecutionCommand.Actor;
    readonly EsDailyExecutionActorRunState? legacyRun;
    readonly IEsDailyExecutionActorRunAccessor? runAccessor;
    readonly EsDailyExecutionRuntimeOptions physicalOptions;
    readonly System.Collections.Concurrent.ConcurrentDictionary<EsDailyExecutionActorRunState, byte> residentRuns = new();
    readonly object residentRunGate = new();
    EsDailyExecutionActorRunState Run
    {
        get
        {
            var run = legacyRun ?? runAccessor!.RequireCurrent();
            if (run.Retired || legacyRun is null && !residentRuns.ContainsKey(run))
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RUN_NOT_ATTACHED_OR_RETIRED");
            return run;
        }
    }
    EsDailyTradeExecutionCommandState state => Run.State;
    ITradeBroker broker => Run.Broker;
    IEsDailyPortfolioRiskEvaluator riskEvaluator => Run.RiskEvaluator;
    ICachedSequenceIdPool openingIds => Run.OpeningIds;
    ICachedSequenceIdPool closingIds => Run.ClosingIds;
    ICachedSequenceIdPool tradeIds => Run.TradeIds;
    EsDailyExecutionSourceBuffer sources => Run.Sources;
    EsDailyExecutionRuntimeOptions options => Run.Options;
    EsDailyExecutionHostPermit hostPermit => Run.Permit;
    readonly ActorSystemBootstrap bootstrap;
    TimeProvider clock => Run.Clock;
    readonly AutoResetEvent wake = new(false);
    Thread? worker;
    Timer? watchdog;
    FileStream? ownerLock;
    Cell? active;
    ref EsDailyExecutionSourceBuffer.Reservation? closingOutput => ref Run.ClosingOutput;
    ref EsDailyExecutionSourceBuffer.Reservation? exposureOutput => ref Run.ExposureOutput;
    ref int prepared => ref Run.Prepared;
    ref int freshRecovery => ref Run.FreshRecovery;
    int busy, stopping;
    int callbacks;
    readonly object disposal = new();
    Task? disposeTask;
    int wakeDisposed;
    long dropped;
    ref int stalled => ref Run.Stalled;

    public EsDailyTradeExecutionCommandActor(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        ITradeBroker broker, ICachedSequenceIdPool openingIds, ICachedSequenceIdPool closingIds,
        ICachedSequenceIdPool tradeIds, EsDailyExecutionSourceBuffer sources, EsDailyExecutionRuntimeOptions options,
        EsDailyExecutionHostPermit hostPermit, ActorSystemBootstrap bootstrap, IEsDailyPortfolioRiskEvaluator riskEvaluator,
        ILogger<EsDailyTradeExecutionCommandActor> logger,
        TimeProvider? clock = null) : base(context, logger)
    {
        physicalOptions = options; this.bootstrap = bootstrap;
        legacyRun = new(broker, openingIds, closingIds, tradeIds, sources, options, hostPermit,
            riskEvaluator, clock ?? TimeProvider.System);
    }

    /// <summary>One physical actor for the resident application, independent of Run state.</summary>
    public static EsDailyTradeExecutionCommandActor CreateResident(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        EsDailyExecutionRuntimeOptions physicalOptions, ActorSystemBootstrap bootstrap,
        IEsDailyExecutionActorRunAccessor runAccessor, ILogger<EsDailyTradeExecutionCommandActor> logger)
        => new(context, physicalOptions, bootstrap, runAccessor, logger);

    EsDailyTradeExecutionCommandActor(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        EsDailyExecutionRuntimeOptions physicalOptions, ActorSystemBootstrap bootstrap,
        IEsDailyExecutionActorRunAccessor runAccessor, ILogger<EsDailyTradeExecutionCommandActor> logger)
        : base(context, logger)
    {
        ArgumentNullException.ThrowIfNull(physicalOptions); ArgumentNullException.ThrowIfNull(bootstrap);
        ArgumentNullException.ThrowIfNull(runAccessor);
        if (physicalOptions.ShutdownDeadline <= TimeSpan.Zero ||
            !physicalOptions.Lane.StartsWith("Emulator/", StringComparison.Ordinal) ||
            !physicalOptions.Lane.EndsWith("/ES/Daily", StringComparison.Ordinal))
            throw new ArgumentException("A resident ES/Daily physical owner is required.", nameof(physicalOptions));
        this.physicalOptions = physicalOptions; this.bootstrap = bootstrap; this.runAccessor = runAccessor;
    }

    public void AttachResidentRun(EsDailyExecutionActorRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        lock (residentRunGate)
        {
            if (runAccessor is null || run.Retired || run.Options != physicalOptions ||
                !ReferenceEquals(runAccessor.RequireCurrent(), run) || worker is null || Volatile.Read(ref stopping) != 0)
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_BINDING_INVALID");
            if (!residentRuns.IsEmpty || !residentRuns.TryAdd(run, 0))
                throw new InvalidOperationException("ES_DAILY.EXECUTION.PREVIOUS_RUN_STILL_ATTACHED");
        }
    }

    public void RetireResidentRun(EsDailyExecutionActorRunState run, EsDailyExecutionHostPermit permit)
    {
        ArgumentNullException.ThrowIfNull(run);
        lock (residentRunGate)
        {
            if (runAccessor is null || !ReferenceEquals(runAccessor.RequireCurrent(), run) ||
                !ReferenceEquals(permit, run.Permit) || !residentRuns.ContainsKey(run) ||
                Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_STILL_OWNED");
            try
            {
                if (Volatile.Read(ref callbacks) != 0 || run.Prepared != 0 || run.State.Holds.Count != 0 ||
                    run.State.AdmissionView.PendingSubmissions != 0 || run.State.AdmissionView.SignedPosition != 0)
                    throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_RUN_STILL_OWNED");
                ReleaseRunOutputs(run); run.Retired = true; residentRuns.TryRemove(run, out _);
            }
            finally { ReleaseBusy(); }
        }
    }

    public bool IsBusy => Volatile.Read(ref busy) != 0;
    /// <summary>Advisory immutable RAM view. ComputeAdmission remains the serialized final authority.</summary>
    public string? OpeningBlockReason
    {
        get
        {
            if (IsBusy) return "TradeSubmissionPending";
            var value = state.AdmissionView;
            if (value.PendingSubmissions != 0) return "PendingOrUnresolvedSubmission";
            if (!value.ExposureComplete || !value.Armed) return "ExposureNotReady";
            return value.SignedPosition != 0 ? "PositionAlreadyOpen" : null;
        }
    }
    public long BusyDropped => Interlocked.Read(ref dropped);
    public long StateRevision => state.Revision;
    public bool IsPrepared => Volatile.Read(ref prepared) != 0;
    public bool IsStalled => Volatile.Read(ref stalled) != 0;
    internal EsDailyTradeExecutionCommandState OwnedState => state;

    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap =
        new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
        {
            [PrepareEsDailyExecutionGrantCommand.Verb] = static message => message.AsCommand<PrepareEsDailyExecutionGrantCommand>()!,
            [ArmEsDailyExecutionCommand.Verb] = static message => message.AsCommand<ArmEsDailyExecutionCommand>()!,
            [SubmitEsDailyOpeningCommand.Verb] = static message => message.AsCommand<SubmitEsDailyOpeningCommand>()!,
            [SubmitEsDailyClosingCommand.Verb] = static message => message.AsCommand<SubmitEsDailyClosingCommand>()!,
            [RecordEsDailySubmissionOutcomeCommand.Verb] = static message => message.AsCommand<RecordEsDailySubmissionOutcomeCommand>()!,
            [AbortEsDailySubmissionCommand.Verb] = static message => message.AsCommand<AbortEsDailySubmissionCommand>()!,
            [AdoptEsDailyExposureEvidenceCommand.Verb] = static message => message.AsCommand<AdoptEsDailyExposureEvidenceCommand>()!,
            [AdoptEsDailySubmissionRecoveryCommand.Verb] = static message => message.AsCommand<AdoptEsDailySubmissionRecoveryCommand>()!,
            [DisarmEsDailyExecutionCommand.Verb] = static message => message.AsCommand<DisarmEsDailyExecutionCommand>()!,
        };
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap =
        new Dictionary<Type, Func<ICommand, List<ValidationError>>>
        {
            [typeof(PrepareEsDailyExecutionGrantCommand)] = static command => EsDailyExecutionCommandValidation.Validate((PrepareEsDailyExecutionGrantCommand)command, PrepareEsDailyExecutionGrantCommand.Verb),
            [typeof(ArmEsDailyExecutionCommand)] = static command => EsDailyExecutionCommandValidation.Validate((ArmEsDailyExecutionCommand)command, ArmEsDailyExecutionCommand.Verb),
            [typeof(SubmitEsDailyOpeningCommand)] = static command => EsDailyExecutionCommandValidation.Validate((SubmitEsDailyOpeningCommand)command, SubmitEsDailyOpeningCommand.Verb),
            [typeof(SubmitEsDailyClosingCommand)] = static command => EsDailyExecutionCommandValidation.Validate((SubmitEsDailyClosingCommand)command, SubmitEsDailyClosingCommand.Verb),
            [typeof(RecordEsDailySubmissionOutcomeCommand)] = static command => EsDailyExecutionCommandValidation.Validate((RecordEsDailySubmissionOutcomeCommand)command, RecordEsDailySubmissionOutcomeCommand.Verb),
            [typeof(AbortEsDailySubmissionCommand)] = static command => EsDailyExecutionCommandValidation.Validate((AbortEsDailySubmissionCommand)command, AbortEsDailySubmissionCommand.Verb),
            [typeof(AdoptEsDailyExposureEvidenceCommand)] = static command => EsDailyExecutionCommandValidation.Validate((AdoptEsDailyExposureEvidenceCommand)command, AdoptEsDailyExposureEvidenceCommand.Verb),
            [typeof(AdoptEsDailySubmissionRecoveryCommand)] = static command => EsDailyExecutionCommandValidation.Validate((AdoptEsDailySubmissionRecoveryCommand)command, AdoptEsDailySubmissionRecoveryCommand.Verb),
            [typeof(DisarmEsDailyExecutionCommand)] = static command => EsDailyExecutionCommandValidation.Validate((DisarmEsDailyExecutionCommand)command, DisarmEsDailyExecutionCommand.Verb),
        };
    static readonly IReadOnlyDictionary<Type, Func<ICommand, EsDailyTradeExecutionCommandState, DateTime, TimeSpan, EsDailyExecutionChange?, ServiceResult<GuidResult>>> _receiveMap =
        new Dictionary<Type, Func<ICommand, EsDailyTradeExecutionCommandState, DateTime, TimeSpan, EsDailyExecutionChange?, ServiceResult<GuidResult>>>
        {
            [typeof(PrepareEsDailyExecutionGrantCommand)] = static (command, state, now, age, _) => ((PrepareEsDailyExecutionGrantCommand)command).Execute(state, now, age),
            [typeof(ArmEsDailyExecutionCommand)] = static (command, state, now, age, _) => ((ArmEsDailyExecutionCommand)command).Execute(state, now, age),
            [typeof(SubmitEsDailyOpeningCommand)] = static (command, state, now, age, prepared) => ((SubmitEsDailyOpeningCommand)command).Execute(state, now, age, prepared),
            [typeof(SubmitEsDailyClosingCommand)] = static (command, state, now, age, prepared) => ((SubmitEsDailyClosingCommand)command).Execute(state, now, age, prepared),
            [typeof(RecordEsDailySubmissionOutcomeCommand)] = static (command, state, now, age, _) => ((RecordEsDailySubmissionOutcomeCommand)command).Execute(state, now, age),
            [typeof(AbortEsDailySubmissionCommand)] = static (command, state, now, age, _) => ((AbortEsDailySubmissionCommand)command).Execute(state, now, age),
            [typeof(AdoptEsDailyExposureEvidenceCommand)] = static (command, state, now, age, _) => ((AdoptEsDailyExposureEvidenceCommand)command).Execute(state, now, age),
            [typeof(AdoptEsDailySubmissionRecoveryCommand)] = static (command, state, now, age, _) => ((AdoptEsDailySubmissionRecoveryCommand)command).Execute(state, now, age),
            [typeof(DisarmEsDailyExecutionCommand)] = static (command, state, now, age, _) => ((DisarmEsDailyExecutionCommand)command).Execute(state, now, age),
        };

    protected override ICommand ParseMessage(ICommandActorContext<EsDailyTradeExecutionCommandActor> context, IActorMessage message)
        => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask OnValidateAsync(ICommandActorContext<EsDailyTradeExecutionCommandActor> context, ActorThreadId threadId, ICommand command)
    {
        ValidateMappedCommand(command, _validationMap);
        return ValueTask.CompletedTask;
    }
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        IActorState ignored, ICommand command)
        => ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(34900, "ActiveCellDispatchRequired"));
    protected override ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        ActorThreadId threadId, ICommand command) => ValueTask.FromResult<IActorState>(state);
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        ActorThreadId threadId, ICommand command, Exception exception)
    {
        Volatile.Write(ref prepared, 0);
        EsDailyExecutionDiagnosticLog.Failed(Logger, exception, command.CommandId, Guid.Empty, "CommandFailure");
        return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(34900, "CommandFailure"));
    }

    protected override ValueTask OnStartup(ICommandActorContext<EsDailyTradeExecutionCommandActor> context)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref wakeDisposed) != 0, this);
        if (!physicalOptions.Enabled || worker is not null) return ValueTask.CompletedTask;
        var directory = Path.Combine(Path.GetTempPath(), "ifm-es-daily-execution-owner");
        Directory.CreateDirectory(directory);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(physicalOptions.Lane)));
        ownerLock = new FileStream(Path.Combine(directory, key + ".lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        Volatile.Write(ref stopping, 0);
        Volatile.Write(ref callbacks, 0);
        if (legacyRun is not null) Volatile.Write(ref legacyRun.Prepared, 0);
        worker = new Thread(Work) { IsBackground = true, Name = "EsDailyExecution" };
        worker.Start();
        watchdog = new Timer(_ => CheckDeadline(), null, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));
        return ValueTask.CompletedTask;
    }
    protected override async ValueTask OnShutdown(ICommandActorContext<EsDailyTradeExecutionCommandActor> context)
    {
        if (Volatile.Read(ref wakeDisposed) != 0) return;
        if (legacyRun is not null) Volatile.Write(ref legacyRun.Prepared, 0);
        foreach (var run in residentRuns.Keys) Volatile.Write(ref run.Prepared, 0);
        Interlocked.Or(ref callbacks, int.MinValue);
        Volatile.Write(ref stopping, 1);
        wake.Set();
        var ownedWorker = worker;
        var joined = await Task.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            if (ownedWorker is not null && !ownedWorker.Join(physicalOptions.ShutdownDeadline)) return false;
            var remaining = physicalOptions.ShutdownDeadline - Stopwatch.GetElapsedTime(started);
            return SpinWait.SpinUntil(() => (Volatile.Read(ref callbacks) & int.MaxValue) == 0,
                remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        }).ConfigureAwait(false);
        if (!joined) throw new TimeoutException("Execution owner remains physically active; ownership has not been released.");
        worker = null;
        if (legacyRun is not null) ReleaseRunOutputs(legacyRun);
        foreach (var run in residentRuns.Keys) ReleaseRunOutputs(run);
        watchdog?.Dispose();
        watchdog = null;
        ownerLock?.Dispose();
        ownerLock = null;
    }
    static void ReleaseRunOutputs(EsDailyExecutionActorRunState run)
    {
        Volatile.Write(ref run.Prepared, 0);
        run.ClosingOutput?.Dispose(); run.ClosingOutput = null;
        run.ExposureOutput?.Dispose(); run.ExposureOutput = null;
    }
    public ValueTask DisposeAsync()
    {
        lock (disposal)
        {
            if (disposeTask is null || disposeTask.IsFaulted) disposeTask = DisposeCoreAsync();
            return new(disposeTask);
        }
    }
    async Task DisposeCoreAsync()
    {
        await OnShutdown(Context).ConfigureAwait(false);
        Volatile.Write(ref wakeDisposed, 1);
        wake.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Control preparation is explicitly host-owned and cannot be forged over serialized ingress.</summary>
    public ServiceResult<GuidResult> RestorePreparedHistory(EsDailyTradeExecutionCheckpointEvent? checkpoint,
        IReadOnlyList<EsDailyTradeExecutionChangedEvent> tail, long head, EsDailyExecutionHostPermit permit)
    {
        if (!EnterCallback()) return new ServiceFailed<GuidResult>(34900, "Stopping");
        try { return RestorePreparedHistoryCore(checkpoint, tail, head, permit); }
        finally { ExitCallback(); }
    }
    ServiceResult<GuidResult> RestorePreparedHistoryCore(EsDailyTradeExecutionCheckpointEvent? checkpoint,
        IReadOnlyList<EsDailyTradeExecutionChangedEvent> tail, long head, EsDailyExecutionHostPermit permit)
    {
        if (!ReferenceEquals(permit, hostPermit) || !bootstrap.IsComplete || !bootstrap.BusinessIsActive ||
            worker is null || Volatile.Read(ref stopping) != 0 || state.Revision != 0 ||
            sources.DurableRevision != head || !sources.IsHealthy)
            return new ServiceFailed<GuidResult>(34900, "HistoryRecoveryPreparationInvalid");
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            return new ServiceFailed<GuidResult>(34900, "BusyDropped");
        try
        {
            Volatile.Write(ref prepared, 0);
            Volatile.Write(ref freshRecovery, 0);
            state.RestoreCommitted(EsDailyTradeExecutionCommandState.SourceStream(options.Lane), checkpoint, tail, head);
            if (!PrepareClosingOutput()) return new ServiceFailed<GuidResult>(34900, "ClosingHistoryCapacityUnavailable");
            // Replaying armed history never arms the physical owner. Broker fencing and fresh evidence are separate preparation.
            return new ServiceOk<GuidResult>(new(checkpoint?.CommandId ?? Guid.Empty));
        }
        finally { ReleaseBusy(); }
    }

    /// <summary>Control preparation is explicitly host-owned and cannot be forged over serialized ingress.</summary>
    public ServiceResult<GuidResult> ApplyPreparedControl(IEsDailyExecutionCommand command, EsDailyExecutionHostPermit permit)
    {
        if (!EnterCallback()) return new ServiceFailed<GuidResult>(34900, "Stopping");
        try { return ApplyPreparedControlCore(command, permit); }
        finally { ExitCallback(); }
    }
    ServiceResult<GuidResult> ApplyPreparedControlCore(IEsDailyExecutionCommand command, EsDailyExecutionHostPermit permit)
    {
        if (!ReferenceEquals(permit, hostPermit) || !bootstrap.IsComplete || !bootstrap.BusinessIsActive ||
            worker is null || Volatile.Read(ref stopping) != 0 || command.EntityId.Format() != options.Lane ||
            command is SubmitEsDailyOpeningCommand or SubmitEsDailyClosingCommand or RecordEsDailySubmissionOutcomeCommand or AbortEsDailySubmissionCommand)
            return new ServiceFailed<GuidResult>(34900, "ControlCapabilityOrBootstrapInvalid");
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return new ServiceFailed<GuidResult>(34900, "BusyDropped");
        try
        {
            var payload = MessagePackSerializer.Serialize(command.GetType(), command);
            if (payload.Length > EsDailyExecutionSourceBuffer.MaximumEventBytes)
                return new ServiceFailed<GuidResult>(34900, "PreparationPayloadTooLarge");
            command = MessageOrigins.Copy(command, (IEsDailyExecutionCommand)MessagePackSerializer.Deserialize(command.GetType(), payload)!);
            if (command is ArmEsDailyExecutionCommand { Grant.DeploymentAuthorities.Length: 4 } && Volatile.Read(ref freshRecovery) == 0)
                return new ServiceFailed<GuidResult>(34900, "FreshBrokerRecoveryRequired");
            if (command is ArmEsDailyExecutionCommand arm &&
                (!broker.SupportsAcknowledgedSubmissionRecovery || arm.Grant?.AccountAlias != broker.AccountAlias ||
                 openingIds.Available == 0 || closingIds.Available == 0 || tradeIds.Available == 0))
                return new ServiceFailed<GuidResult>(34900, "PreparationResourcesUnavailable");
            if (command is ArmEsDailyExecutionCommand or AdoptEsDailySubmissionRecoveryCommand && !PrepareClosingOutput())
                return new ServiceFailed<GuidResult>(34900, "ClosingHistoryCapacityUnavailable");
            if (!sources.TryReserve(1, out var reservation))
            {
                // A pre-reserved normalized exposure fact is needed to validate a close during a writer outage.
                // Host capability, owner generation and exact coverage still pass the ordinary mapped validation.
                if (command is not AdoptEsDailyExposureEvidenceCommand || exposureOutput is null)
                    return new ServiceFailed<GuidResult>(34900, "HistoryCapacityUnavailable");
                reservation = exposureOutput;
                exposureOutput = null;
            }
            using (reservation)
            {
                var result = Dispatch(command);
                if (result.Success)
                {
                    reservation!.Publish(state.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>().ToArray());
                    if (command is ArmEsDailyExecutionCommand)
                    { Volatile.Write(ref stalled, 0); Volatile.Write(ref prepared, 1); }
                    if (command is DisarmEsDailyExecutionCommand or PrepareEsDailyExecutionGrantCommand) Volatile.Write(ref prepared, 0);
                    if (command is PrepareEsDailyExecutionGrantCommand) Volatile.Write(ref freshRecovery, 0);
                    if (command is AdoptEsDailySubmissionRecoveryCommand)
                    { Volatile.Write(ref prepared, 0); Volatile.Write(ref freshRecovery, 1); }
                    if (command is AdoptEsDailyExposureEvidenceCommand && state.Holds.Count == 0)
                        _ = PrepareClosingOutput();
                }
                return result;
            }
        }
        finally { ReleaseBusy(); }
    }

    public ValueTask<EsDailySubmissionResult> TryExecute(SubmitEsDailyOpeningCommand command) => TryAdmit(command);
    public ValueTask<EsDailySubmissionResult> TryExecute(SubmitEsDailyClosingCommand command) => TryAdmit(command);

    // Called only under the same active-cell gate, after bootstrap. Never refills or waits for persistence.
    bool PrepareClosingOutput()
    {
        if (closingOutput is null && !sources.TryReserve(3, out closingOutput)) return false;
        if (exposureOutput is null && !sources.TryReserve(1, out exposureOutput)) return false;
        return true;
    }

    ValueTask<EsDailySubmissionResult> TryAdmit(IEsDailyExecutionCommand command)
    {
        if (!EnterCallback())
        {
            if (Volatile.Read(ref busy) != 0)
            {
                Interlocked.Increment(ref dropped);
                return ValueTask.FromResult(new EsDailySubmissionResult(command.CommandId, Guid.Empty, "BusyDropped", "BusyDropped"));
            }
            return ValueTask.FromResult(new EsDailySubmissionResult(command.CommandId, Guid.Empty, "Rejected", "Stopping"));
        }
        try { return TryAdmitCore(command); }
        finally { ExitCallback(); }
    }
    ValueTask<EsDailySubmissionResult> TryAdmitCore(IEsDailyExecutionCommand command)
    {
        var received = Stopwatch.GetTimestamp();
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
        {
            Interlocked.Increment(ref dropped);
            return ValueTask.FromResult(new EsDailySubmissionResult(command.CommandId, Guid.Empty, "BusyDropped", "BusyDropped"));
        }
        var admitted = Stopwatch.GetTimestamp();
        return AdmitOwned(command, received, admitted);
    }

    ValueTask<EsDailySubmissionResult> AdmitOwned(IEsDailyExecutionCommand command, long received, long admitted, ActivityContext? transportParent = null)
    {
        var closing = command is SubmitEsDailyClosingCommand;
        if (!options.Enabled || worker is null || Volatile.Read(ref stopping) != 0 || !bootstrap.BusinessIsActive ||
            (!closing && (Volatile.Read(ref prepared) == 0 || !sources.IsHealthy || closingOutput is null || exposureOutput is null || closingIds.Available == 0)) ||
            closing && closingOutput is null)
        {
            ReleaseBusy();
            return ValueTask.FromResult(new EsDailySubmissionResult(command.CommandId, Guid.Empty, "Rejected", "NotReady"));
        }
        var proposal = (command as SubmitEsDailyOpeningCommand)?.Proposal ?? (command as SubmitEsDailyClosingCommand)?.Proposal;
        if (!EsDailySubmissionInputSnapshot.TryFreeze(proposal, out var frozen))
        {
            ReleaseBusy();
            return ValueTask.FromResult(new EsDailySubmissionResult(command.CommandId, proposal?.IntentId ?? Guid.Empty, "Rejected", "InvalidEvidenceBounds"));
        }
        command = MessageOrigins.Copy(command, command is SubmitEsDailyOpeningCommand opening
            ? (IEsDailyExecutionCommand)(opening with { Proposal = frozen }) : ((SubmitEsDailyClosingCommand)command) with { Proposal = frozen });
        var cell = new Cell(command, received, admitted, Stopwatch.GetTimestamp(), transportParent ?? Activity.Current?.Context ?? default,
            clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity ? ExecutionContext.Capture() : null,
            Run, runAccessor?.CaptureCurrent());
        Volatile.Write(ref active, cell);
        wake.Set();
        return new(cell.Completion.Task);
    }

    // Core NATS ingress is pub/sub for this opt-in profile. It never awaits the broker or a worker mailbox.
    // Request/reply is intentionally refused here; local callers use the typed completion handle above.
    public override ValueTask HandleMessageAsync(IActorMessage message, ActorThreadId threadId, CancellationToken token)
    {
        if (!EnterCallback())
        {
            if (Volatile.Read(ref busy) != 0) Interlocked.Increment(ref dropped);
            message.ReleasePayload();
            return ValueTask.CompletedTask;
        }
        try { return HandleIngressOwned(message, token); }
        finally { ExitCallback(); }
    }
    ValueTask HandleIngressOwned(IActorMessage message, CancellationToken token)
    {
        var received = Stopwatch.GetTimestamp();
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
        {
            Interlocked.Increment(ref dropped);
            message.ReleasePayload();
            return ValueTask.CompletedTask;
        }
        var admitted = Stopwatch.GetTimestamp();
        try
        {
            token.ThrowIfCancellationRequested();
            if (message.CanReply) throw new NotSupportedException("Use cache-only typed execution or non-redelivering candidate publication.");
            if (message.AdmissionSizeBytes > 1_048_576) throw new InvalidDataException("Submission ingress exceeds its 1 MiB bound.");
            var command = ParseMessage(Context, message);
            if (command is not (SubmitEsDailyOpeningCommand or SubmitEsDailyClosingCommand))
                throw new InvalidOperationException("Host-only execution continuation/control command rejected at ingress.");
            var trace = message.TraceContext;
            _ = AdmitOwned((IEsDailyExecutionCommand)command, received, admitted, trace == default ? null : trace);
            return ValueTask.CompletedTask;
        }
        catch
        {
            ReleaseBusy();
            throw;
        }
        finally { message.ReleasePayload(); }
    }

    bool EnterCallback()
    {
        while (true)
        {
            var current = Volatile.Read(ref callbacks);
            if (current < 0 || current == int.MaxValue) return false;
            if (Interlocked.CompareExchange(ref callbacks, current + 1, current) == current) return true;
        }
    }
    void ExitCallback() => Interlocked.Decrement(ref callbacks);
    void ReleaseBusy()
    {
        Volatile.Write(ref busy, 0);
        if (Volatile.Read(ref stopping) != 0) wake.Set();
    }

    ServiceResult<GuidResult> Dispatch(IEsDailyExecutionCommand command, EsDailyExecutionChange? admission = null)
    {
        if (command.EntityId.Format() != options.Lane || !_validationMap.TryGetValue(command.GetType(), out var validate))
            return new ServiceFailed<GuidResult>(34900, "UnsupportedOwnerOrType");
        var errors = validate(command);
        if (errors.Count != 0) return new ServiceFailed<GuidResult>(34900, string.Join(';', errors.Select(error => error.ErrorMessage)));
        return ResolveMappedCommandHandler(command, _receiveMap)(command, state, clock.GetUtcNow().UtcDateTime, options.MaximumEvidenceAge, admission);
    }

    void Work()
    {
        while (true)
        {
            wake.WaitOne();
            var cell = Volatile.Read(ref active);
            if (cell is null)
            {
                if (Volatile.Read(ref stopping) != 0 && Volatile.Read(ref busy) == 0) return;
                continue;
            }
            EsDailySubmissionResult result=default!;
            try
            {
                if (cell.ReplayContext is null) result=ProcessOwned(cell);
                else ExecutionContext.Run(cell.ReplayContext,_ => result=ProcessOwned(cell),null);
            }
            catch (Exception exception)
            {
                Volatile.Write(ref cell.Run.Prepared, 0);
                EsDailyExecutionDiagnosticLog.Failed(Logger, exception, cell.Command.CommandId, Guid.Empty, "WorkerInvariantFailure");
                result = new(cell.Command.CommandId, cell.KnownReceipt?.OperationId ?? Guid.Empty,
                    cell.KnownReceipt is { } known ? known.AcceptedForProcessing ? "Accepted" : "Refused" :
                    cell.BrokerStarted == 0 ? "Rejected" : "Unresolved", "WorkerInvariantFailure", cell.KnownReceipt?.BrokerOrderId ?? string.Empty);
            }
            Volatile.Write(ref active, null);
            Volatile.Write(ref busy, 0);
            cell.RunLease?.Dispose();
            cell.Completion.TrySetResult(result);
            if (Volatile.Read(ref stopping) != 0) return;
        }
    }

    EsDailySubmissionResult ProcessOwned(Cell cell)
    {
        using var scope = cell.RunLease?.Enter();
        if (!ReferenceEquals(Run, cell.Run)) throw new InvalidOperationException("ES_DAILY.EXECUTION.WORKER_RUN_MISMATCH");
        return Process(cell);
    }

    EsDailySubmissionResult Process(Cell cell)
    {
        using var processing = PortfolioTelemetry.ActivitySource.StartActivity("portfolio.es_daily.execution", ActivityKind.Internal, cell.Parent);
        processing?.SetTag("ifm.execution.role", "submission");
        processing?.SetTag("ifm.execution.worker_wait_us", Stopwatch.GetElapsedTime(cell.Published).TotalMicroseconds);
        processing?.SetTag("ifm.execution.freeze_us", Stopwatch.GetElapsedTime(cell.Admitted, cell.Published).TotalMicroseconds);
        processing?.SetTag("command.id", cell.Command.CommandId.ToString("N"));
        var opening = cell.Command as SubmitEsDailyOpeningCommand;
        var closing = cell.Command as SubmitEsDailyClosingCommand;
        var proposal = opening?.Proposal ?? closing?.Proposal;
        if (proposal is null || state.Grant is null || Volatile.Read(ref stopping) != 0)
            return new(cell.Command.CommandId, Guid.Empty, "Rejected", "NotReady");
        if (cell.Command.EntityId.Format() != options.Lane || proposal.ConsumptionKey.Length > 512 ||
            proposal.Contract.Length > 256 || proposal.Requirements.Exposures.Length > 256 ||
            proposal.IndependentlyDerivedRequirements.Exposures.Length > 256 ||
            proposal.Requirements.Exposures.Any(value => value.ScopeKey.Length > 512) ||
            proposal.IndependentlyDerivedRequirements.Exposures.Any(value => value.ScopeKey.Length > 512))
            return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "InvalidEvidenceBounds");
        // Risk is computed once under the active-cell gate before consuming protected identifiers.
        // The mapped handler binds actual IDs to that exact state revision, then applies the source fact.
        var ingressErrors = EsDailyExecutionCommandValidation.Validate(cell.Command);
        if (ingressErrors.Count != 0)
            return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "InvalidCommand");
        EsDailyExecutionSourceBuffer.Reservation? reservation;
        if (closing is not null)
        {
            reservation = closingOutput;
            if (reservation is null) return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "ClosingHistoryCapacityUnavailable");
        }
        else if (!sources.TryReserve(3, out reservation))
            return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "HistoryCapacityUnavailable");
        using (closing is null ? reservation : null)
        {
            var riskStarted = Stopwatch.GetTimestamp();
            if (closing is null)
            {
                var calculated = riskEvaluator.Calculate(state.Grant, proposal, clock.GetUtcNow().UtcDateTime);
                if (!calculated.Approved || calculated.Requirements is null ||
                    calculated.Evidence is not { PolicyId: var policyId, PolicyVersion: > 0, PublishedSourceEventId: > 0 } proof ||
                    policyId == Guid.Empty || proof.PolicyPayloadHash.Length != 64 || proof.RequirementsHash != calculated.Requirements.ContentHash ||
                    proposal.Requirements.ContentHash.Length != 0 && calculated.Requirements.ContentHash != proposal.Requirements.ContentHash)
                    return new(cell.Command.CommandId, proposal.IntentId, "Rejected", calculated.Approved ? "CalculatedRiskMismatch" : calculated.Reason);
                // ComputeAdmission calls ValidateEnvelope on this exact vector, including its canonical
                // hash, before allocation. Only the owner's calculated requirements can confer permission.
                proposal = proposal with { Requirements = calculated.Requirements, IndependentlyDerivedRequirements = calculated.Requirements,
                    CalculatedRiskEvidence = calculated.Evidence };
                opening = MessageOrigins.Copy(opening!, opening! with { Proposal = proposal });
            }
            var decision = EsDailyExecutionModel.ComputeAdmission(state, proposal, cell.Command.OwnerGeneration,
                closing is not null, clock.GetUtcNow().UtcDateTime, options.MaximumEvidenceAge);
            processing?.SetTag("ifm.execution.risk_us", Stopwatch.GetElapsedTime(riskStarted).TotalMicroseconds);
            if (!decision.Accepted) return new(cell.Command.CommandId, proposal.IntentId, "Rejected", decision.Reason);
            var identifiersStarted = Stopwatch.GetTimestamp();
            var orders = closing is null ? openingIds : closingIds;
            long allocatedTradeId = proposal.ExistingTradeId;
            if (!orders.TryGetNext(out var orderId) || (closing is null && !tradeIds.TryGetNext(out allocatedTradeId)))
                return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "IdentifierCapacityUnavailable");
            // Order/trade pools are exclusive; a partial acquisition is burned, never returned.
            var tradeId = checked((int)allocatedTradeId);
            IEsDailyExecutionCommand allocated = opening is not null
                ? opening with { OrderId = checked((int)orderId), TradeId = tradeId }
                : closing! with { OrderId = checked((int)orderId), TradeId = tradeId };
            allocated = MessageOrigins.Copy(cell.Command, allocated);
            processing?.SetTag("ifm.execution.identifiers_us", Stopwatch.GetElapsedTime(identifiersStarted).TotalMicroseconds);
            var admission = Dispatch(allocated, decision);
            if (!admission.Success) return new(cell.Command.CommandId, proposal.IntentId, "Rejected", admission.ErrorMessage);
            var enteredBroker = false;
            BrokerAcknowledgedSubmissionReceipt? receipt = null;
            try
            {
                var factoryStarted = Stopwatch.GetTimestamp();
                var hold = state.Holds[proposal.IntentId];
                var request = CachedAuthorizedBrokerRequestFactory.Create(state.Grant, proposal, hold);
                processing?.SetTag("ifm.execution.factory_us", Stopwatch.GetElapsedTime(factoryStarted).TotalMicroseconds);
                var grant = state.Grant;
                var correlation = new BrokerSubmissionIdentity(proposal.IntentId, state.BrokerOwnerEpoch, options.Lane,
                    proposal.DecisionId, proposal.ConsumptionKey, grant.PortfolioId, grant.FundId, hold.OrderId, hold.TradeId,
                    grant.GrantId, grant.GrantRevision);
                using var brokerCall = PortfolioTelemetry.ActivitySource.StartActivity("portfolio.es_daily.broker_acknowledgment");
                brokerCall?.SetTag("ifm.execution.role", "broker_owned_submission");
                var fenceNow = clock.GetUtcNow().UtcDateTime;
                if (Volatile.Read(ref stopping) != 0 || closing is null && (Volatile.Read(ref prepared) == 0 || !sources.IsHealthy) ||
                    fenceNow >= proposal.ValidUntilUtc || fenceNow - proposal.EvidenceAtUtc > options.MaximumEvidenceAge ||
                    proposal.EvidenceAtUtc > fenceNow || state.Exposure is null || state.Exposure.ObservedAtUtc > fenceNow ||
                    fenceNow - state.Exposure.ObservedAtUtc > options.MaximumEvidenceAge ||
                    closing is null && fenceNow >= state.Grant.ValidUntilUtc)
                {
                    var abort = new AbortEsDailySubmissionCommand { CommandId = Guid.NewGuid(), EntityId = allocated.EntityId,
                        Subject = allocated.Subject with { Verb = AbortEsDailySubmissionCommand.Verb }, OwnerGeneration = allocated.OwnerGeneration,
                        IntentId = proposal.IntentId, Reason = "PreDispatchFence" };
                    MessageOrigins.DerivePublication(allocated, abort, "es-daily-submission-abort/v1", proposal.IntentId.ToString("N"));
                    if (!Dispatch(abort).Success) throw new InvalidOperationException("Unable to apply pre-dispatch abort.");
                    return new(cell.Command.CommandId, proposal.IntentId, "Rejected", "PreDispatchFence");
                }
                enteredBroker = true;
                var brokerEntered = Stopwatch.GetTimestamp();
                Volatile.Write(ref cell.BrokerStarted, brokerEntered);
                receipt = broker.SubmitAcknowledgedAsync(request, correlation).AsTask().GetAwaiter().GetResult();
                var brokerReturned = Stopwatch.GetTimestamp();
                Volatile.Write(ref cell.BrokerReturned, 1);
                if (receipt.OperationId != proposal.IntentId || receipt.BrokerOrderId != request.BrokerOrderId ||
                    receipt.OwnerEpoch != state.BrokerOwnerEpoch)
                    throw new InvalidDataException("Broker acknowledgment correlation mismatch.");
                cell.KnownReceipt = receipt;
                processing?.SetTag("ifm.execution.candidate_to_broker_us", Stopwatch.GetElapsedTime(cell.Received, brokerEntered).TotalMicroseconds);
                processing?.SetTag("ifm.execution.gate_to_broker_us", Stopwatch.GetElapsedTime(cell.Admitted, brokerEntered).TotalMicroseconds);
                brokerCall?.SetTag("ifm.execution.acknowledgment_us", Stopwatch.GetElapsedTime(brokerEntered, brokerReturned).TotalMicroseconds);
                brokerCall?.SetTag("ifm.broker.accepted_for_processing", receipt.AcceptedForProcessing);
                // Core finalization belongs to the submission role, not the broker-owned I/O attribution.
                brokerCall?.Stop();
                ApplyOutcome(allocated, proposal.IntentId, receipt.AcceptedForProcessing ? EsDailySubmissionDisposition.Accepted : EsDailySubmissionDisposition.Refused,
                    receipt.BrokerOrderId, receipt.Category);
                return new(cell.Command.CommandId, proposal.IntentId, receipt.AcceptedForProcessing ? "Accepted" : "Refused", receipt.Category, receipt.BrokerOrderId);
            }
            catch (Exception exception)
            {
                Volatile.Write(ref prepared, 0);
                if (enteredBroker) ApplyOutcome(allocated, proposal.IntentId, EsDailySubmissionDisposition.Unresolved,
                    receipt?.BrokerOrderId ?? string.Empty, "SubmissionUnresolved");
                else
                {
                    var abort = new AbortEsDailySubmissionCommand { CommandId = Guid.NewGuid(), EntityId = allocated.EntityId,
                        Subject = allocated.Subject with { Verb = AbortEsDailySubmissionCommand.Verb }, OwnerGeneration = allocated.OwnerGeneration,
                        IntentId = proposal.IntentId, Reason = "PreparationFailure" };
                    MessageOrigins.DerivePublication(allocated, abort, "es-daily-submission-abort/v1", proposal.IntentId.ToString("N"));
                    _ = Dispatch(abort);
                }
                EsDailyExecutionDiagnosticLog.Failed(Logger, exception, allocated.CommandId, proposal.IntentId, "SubmissionUnresolved");
                return new(cell.Command.CommandId, proposal.IntentId,
                    cell.KnownReceipt is { } known ? known.AcceptedForProcessing ? "Accepted" : "Refused" : enteredBroker ? "Unresolved" : "Rejected",
                    exception.GetType().Name, cell.KnownReceipt?.BrokerOrderId ?? string.Empty);
            }
            finally
            {
                Volatile.Write(ref cell.BrokerReturned, 1);
                var pending = state.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>().ToArray();
                if (pending.Length != 0)
                {
                    if (closing is not null) closingOutput = null;
                    reservation!.Publish(pending);
                }
            }
        }
    }

    void ApplyOutcome(IEsDailyExecutionCommand original, Guid intent, EsDailySubmissionDisposition disposition,
        string brokerOrderId, string category)
    {
        var outcome = new RecordEsDailySubmissionOutcomeCommand { CommandId = Guid.NewGuid(), EntityId = original.EntityId,
            Subject = original.Subject with { Verb = RecordEsDailySubmissionOutcomeCommand.Verb }, OwnerGeneration = original.OwnerGeneration,
            IntentId = intent, Disposition = disposition, BrokerOrderId = brokerOrderId, Category = category };
        MessageOrigins.DerivePublication(original, outcome, "es-daily-submission-outcome/v1", intent.ToString("N"));
        if (!Dispatch(outcome).Success) throw new InvalidOperationException("Unable to finalize submission outcome.");
    }
    void CheckDeadline()
    {
        var cell = Volatile.Read(ref active);
        if (cell is null || Volatile.Read(ref cell.BrokerReturned) != 0) return;
        var started = Interlocked.Read(ref cell.BrokerStarted);
        if (started == 0) return;
        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed >= cell.Run.Options.DispatchSoftDeadline) Volatile.Write(ref cell.Run.Prepared, 0);
        if (elapsed >= cell.Run.Options.OwnerStallDeadline) Volatile.Write(ref cell.Run.Stalled, 1);
    }
    sealed class Cell(IEsDailyExecutionCommand command, long received, long admitted, long published, ActivityContext parent,
        ExecutionContext? replayContext, EsDailyExecutionActorRunState run, IEsDailyExecutionActorRunLease? runLease)
    {
        public EsDailyExecutionActorRunState Run { get; } = run;
        public IEsDailyExecutionActorRunLease? RunLease { get; } = runLease;
        public IEsDailyExecutionCommand Command { get; } = command;
        public long Received { get; } = received;
        public long Admitted { get; } = admitted;
        public long Published { get; } = published;
        public ActivityContext Parent { get; } = parent;
        public ExecutionContext? ReplayContext { get; } = replayContext;
        public long BrokerStarted;
        public int BrokerReturned;
        public BrokerAcknowledgedSubmissionReceipt? KnownReceipt;
        public TaskCompletionSource<EsDailySubmissionResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
