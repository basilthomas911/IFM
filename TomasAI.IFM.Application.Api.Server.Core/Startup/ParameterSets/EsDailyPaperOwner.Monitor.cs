using MessagePack;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
    public EsDailySingleActorEvidence? ReplayEvidence => Volatile.Read(ref replayEvidence);
    public long AccountingReconciliations => accountingCheckpoint.CompletedCuts;
    public long AccountingUnchangedChecks => accountingCheckpoint.UnchangedChecks;
    public long ExitJournalQueries => (exitFrameCursor?.Reads ?? 0)+(snapshotExitFrameCursor?.Reads??0);
    public long ExitJournalSourceRows => (exitFrameCursor?.SourceRowsRead ?? 0)+(snapshotExitFrameCursor?.SourceRowsRead??0);
    public long ExitJournalFrames => snapshotExitFrameCursor?.FramesRead??exitFrameCursor?.FramesRead??0;

    /// <summary>Joins the just-committed native exit frame before later executable quotes are admitted.</summary>
    public Task ObserveCommittedReplayFramesAsync(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionEntityId id,CancellationToken token)
        => replay is not null && running?.Id==id ? RunOnceAsync(token) : Task.CompletedTask;

    /// <summary>Posts retained fills before a replay authority check compares broker cash with the ledger.</summary>
    public async Task ReconcileReplayFillsAsync(CancellationToken token)
    {
        if (replay is null) throw new InvalidOperationException("BACKTEST.EXECUTION.REPLAY_BINDING_REQUIRED");
        if (running is not {} active) return;
        await active.Session.DrainCommittedAsync(token);
        var coverage=await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,token);
        await new EsDailyFillAccounting(tx,new(identifiers),clock,services.GetRequiredService<FuturesCashAccountingPolicy>(),services.GetRequiredService<IPortfolioFinancialApi>()).ReconcileAsync(active.Grant,coverage,token);
    }

    async Task CaptureReplayEvidenceAsync(Active active, BrokerSubmissionRecovery coverage, CancellationToken token)
    {
        if (replay is null) return;
        await active.Session.DrainCommittedAsync(token);
        var sources=await new EsDailyExecutionEventStore(databases.ActorEventSourceDb,tx)
            .ReadSourcesAsync(active.Grant.Lane,100000,token);
        EsDailyExitSourceFrame[] frames;
        if(replay.RamSource is not null)frames=[]; // Explicit RAM provenance, not a native journal.
        else if(replay.SnapshotSource is{} bounded)
        {
            bounded.Require(active.Id,bounded.JournalEpoch,bounded.Limits);
            if(snapshotExitFrameCursor is null||snapshotExitFrameCursor.Session!=active.Id||snapshotExitFrameCursor.Epoch!=bounded.JournalEpoch)
            {
                snapshotExitFrameCursor?.Dispose();snapshotExitFrameCursor=new(OriginalSnapshotJournal(bounded.Limits),active.Id,bounded.JournalEpoch);
            }
            frames=(await snapshotExitFrameCursor.ReadAsync(token)).ToArray();
        }
        else
        {
            var definition=await services.GetRequiredService<EsDailySourceReadStore>().SessionAsync(active.Id,token)
                ?? throw new InvalidOperationException("BACKTEST.EXECUTION.SESSION_EVIDENCE_MISSING");
            frames=await services.GetRequiredService<EsDailySourceReadStore>().ExitFramesAsync(active.Id,definition.Activation.SourceEpoch,token);
        }
        Volatile.Write(ref replayEvidence,new(active.Grant,active.Id,active.Publication,sources,coverage,frames,replayExitReason,false){RamSource=replay.RamSource?.Identity,RamProtection=ReadRamProtection()});
    }

    public async Task CompleteReplayAsync(CancellationToken token)
    {
        // A full session can continue delivering source/audit after normal cutoff retirement.
        // Only the evidence published after actual grant/owner readback makes that join idempotent.
        if (replay is { Plan: { } completedPlan } completedReplay && running is null &&
            completedReplay.RunId != Guid.Empty && completedPlan.GrantId != Guid.Empty &&
            ReplayEvidence is { Retired: true } completed && completed.Session.ScopeId == completedReplay.RunId &&
            completed.Session.Contract == completedPlan.Contract && completed.Grant.GrantId == completedPlan.GrantId)
            return;
        if (replay is null || running is not {} active) throw new InvalidOperationException("BACKTEST.EXECUTION.OWNER_MISSING");
        var coverage=await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,token);
        if (coverage.Account.Positions.Length != 0 || coverage.Orders.Any(x => !x.Filled && !x.Cancelled))
            throw new InvalidOperationException("BACKTEST.EXECUTION.POSITION_NOT_CLOSED");
        await new EsDailyFillAccounting(tx,new(identifiers),clock,services.GetRequiredService<FuturesCashAccountingPolicy>(),services.GetRequiredService<IPortfolioFinancialApi>()).ReconcileAsync(active.Grant,coverage,token);
        // The close can fill between refreshes; flush that coverage before retiring the resident actor.
        await active.Session.SynchronizeFlatForRetirementAsync(token).ConfigureAwait(false);
        await CaptureReplayEvidenceAsync(active,coverage,token);
        if(replay.RamSource is not null)lock(ramMonitorGate)
            if(ramPosition?.Close is {IsCompleted:false})throw new InvalidOperationException("ES_DAILY.RAM_CLOSE.NOT_JOINED");
        workflow.SubmissionRoute=null;
        await active.Session.DisposeAsync();
        await RetireAsync(active,token);
        if (await new EsDailyStandingGrantStore(tx).FindActiveAsync(active.Grant.PortfolioId,active.Grant.GrantId,token) is not null ||
            (await broker.ReadSubmissionOwnershipAsync(token)).ExclusiveOwnerActive)
            throw new InvalidOperationException("BACKTEST.EXECUTION.GRANT_NOT_RETIRED");
        if(replay.RamSource is{} ram)lock(ramMonitorGate)
        {
            if(ramPosition is{} position){ram.ReleaseAfterFinancialClosure(position.Proposal.DecisionId);ramPosition=null;}
        }
        running=null;
        Volatile.Write(ref replayEvidence,replayEvidence! with { Retired=true });
        ReleasePreparedOpeningCallback();
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (runContexts is not null)
        {
            // One resident service lifetime. Logical monitors are Run-owned leases;
            // startup never selects or captures a first Run's scheduler/account.
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        try
        {
            if (replay is not null)
            {
                using var scheduled = replay.Scheduler.Schedule("EsDailyExecution.Monitor", TimeSpan.Zero,
                    TimeSpan.FromMilliseconds(250), ct => new ValueTask(RunObservedSnapshotMonitorOnceAsync(ct)));
                Volatile.Write(ref snapshotMonitorInstalled,1);
                try{await Task.Delay(Timeout.InfiniteTimeSpan,stoppingToken).ConfigureAwait(false);}
                finally{Volatile.Write(ref snapshotMonitorInstalled,0);}
            }
            else
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
                while (await timer.WaitForNextTickAsync(stoppingToken)) await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            exitFrameCursor?.Dispose();
            snapshotExitFrameCursor?.Dispose();
            if (running is { } active)
            {
                workflow.SubmissionRoute = null;
                if(replay?.RamSource is not null)
                    Failure="ES_DAILY.RAM_OWNER.RETAINED_ON_STOP";
                else await active.Session.DisposeAsync();
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken stoppingToken)
    {
                var accounting = new EsDailyFillAccounting(tx,new(identifiers),clock,services.GetRequiredService<FuturesCashAccountingPolicy>(),services.GetRequiredService<IPortfolioFinancialApi>());
                if (running is not { } active) return;
                var waveRevision = wavePosition.Read().AdmissionRevision;
                try
                {
                    var coverage = await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,stoppingToken);
                    if(environment.IsDevelopment()&&replay is null)
                    {
                        try{services.GetService<EsDailyWorkflowConsoleObserver>()?.ObserveFinancialCoverage(coverage);}
                        catch(Exception error){logger.LogWarning(error,"Snapshot opening console acceptance could not be observed");}
                    }
                    // An expired limit order cannot be resolved by a flat snapshot. Refence and adopt full retained history.
                    var cancelled = coverage.Orders.Where(order => order.Identity?.GrantId == active.Grant.GrantId &&
                        order.Cancelled && !order.Filled && !recoveredCancellations.Contains(order.Request.OperationId)).ToArray();
                    if (cancelled.Length != 0)
                    {
                        workflow.SubmissionRoute = null;
                        var previousOwnerEpoch=active.Session.OwnerEpoch;
                        await active.Session.DisposeAsync();
                        var replacement = await active.Start(stoppingToken);
                        active.Route.Adopt(replacement);
                        running = active with { Session = replacement };
                        BrokerSubmissionRecovery? recoveredCoverage = null;
                        if(replay?.RamSource is{} ram)
                        {
                            // Start above performs the existing durable/full-history refence and recovery.
                            // Re-read under that actual new owner; a prior flat/cancel callback is insufficient.
                            var owner=await broker.ReadSubmissionOwnershipAsync(stoppingToken);
                            var recovered=await broker.ReadSubmissionCoverageAsync(replacement.OwnerEpoch,100000,stoppingToken);
                            recoveredCoverage = recovered;
                            var released=false;
                            foreach(var order in cancelled.Where(o=>!o.Request.IsClosing&&o.Identity is not null))
                            {
                                var decision=order.Identity!.DecisionId;
                                if(ram.TryReleaseCancelledOpening(decision,order.Request.OperationId,previousOwnerEpoch,active.Grant.GrantId,recovered,owner,
                                    replacement.IsReady&&owner.OwnerEpoch==replacement.OwnerEpoch))
                                {openingProposals.TryRemove(order.Request.OperationId,out _);released=true;}
                            }
                            if(released)PublishRamFinancialStateChanged();
                        }
                        foreach (var order in cancelled) recoveredCancellations.Add(order.Request.OperationId);
                        if (running is {} current && recoveredCoverage is {} actualCoverage) PublishWaveCoverage(current, actualCoverage, waveRevision);
                        return;
                    }
                    UpdateRamFinancialCut(coverage);
                    if (coverage.Account.Positions.Length != 0) await MonitorAsync(active,coverage,stoppingToken);
                    UpdateRamFinancialCut(coverage);
                    await accountingCheckpoint.ReconcileAsync(active.Grant.GrantId,active.Grant.OwnerGeneration,coverage,async () =>
                    {
                        await accounting.ReconcileAsync(active.Grant,coverage,stoppingToken);
                        await CaptureReplayEvidenceAsync(active,coverage,stoppingToken);
                    });
                    PublishReconciledBrokerCash(active,coverage);
                    ReleaseRamClosedPosition(active,coverage); // Accounting above has reconciled this exact broker cut.
                    PublishWaveCoverage(active, coverage, waveRevision);
                    if (replay is not null && replay.RamSource is null && replayExitReason is not null && coverage.Account.Positions.Length == 0 &&
                        coverage.Orders.Any(x => !x.Request.IsClosing && x.Filled) &&
                        coverage.Orders.Any(x => x.Request.IsClosing && x.Filled) && coverage.Orders.All(x => x.Filled || x.Cancelled))
                    {
                        await CompleteReplayAsync(stoppingToken);
                        return;
                    }
                    if (coverage.Account.Positions.Length == 0 && coverage.Orders.All(x => x.Cancelled || x.Filled) &&
                        clock.GetUtcNow().UtcDateTime >= active.Flatten)
                    {
                        if (replay is not null) await CompleteReplayAsync(stoppingToken);
                        else
                        {
                            workflow.SubmissionRoute = null;
                            await active.Session.DisposeAsync();
                            await RetireAsync(active,stoppingToken);
                            running = null;
                        }
                    }
                    if (!selectedProtectionFailure && running == active && clock.GetUtcNow().UtcDateTime < active.Flatten && active.Session.IsReady)
                        workflow.SubmissionRoute = active.Route;
                    if (!selectedProtectionFailure) Failure = null;
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    workflow.SubmissionRoute = null;
                    if (Failure == null) logger.LogError(error,"ES paper reconciliation failed, entries suspended");
                    Failure = error.GetType().Name;
                    if (replay is not null) throw;
                }    }

    async Task MonitorAsync(Active active,BrokerSubmissionRecovery coverage,CancellationToken token)
    {
        var orders = coverage.Orders.Where(x => x.Identity?.GrantId == active.Grant.GrantId).ToArray();
        if (orders.Any(x => x.Request.IsClosing && !x.Filled && !x.Cancelled)) return;
        var order = orders.Single(x => x.Filled && !x.Request.IsClosing &&
            x.Request.Legs[0].SignedQuantity + orders.Where(c => c.Request.IsClosing && c.Identity!.TradeId == x.Identity!.TradeId).Sum(c => Math.Sign(c.Request.Legs[0].SignedQuantity)*c.FilledUnits) != 0);
        BrokerObservation fill,fee;
        if(replay?.RamSource is not null)
        {
            if(!EsDailyRamFillFacts.TryRead(coverage.Observations,order.Request.BrokerOrderId,out var facts)||facts is null)return;
            fill=facts.Execution;fee=facts.Commission;
        }
        else
        {
            fill=coverage.Observations.Single(x=>x.BrokerOrderId==order.Request.BrokerOrderId&&x.Kind==BrokerObservationKind.Execution);
            fee=coverage.Observations.Single(x=>x.BrokerOrderId==order.Request.BrokerOrderId&&x.Kind==BrokerObservationKind.Commission);
        }
        if (!openingProposals.TryGetValue(order.Request.OperationId,out var proposal))
        {
            var reservation = await EsDailyExecutionEventStore.FindReservationAsync(databases.ActorEventSourceDb,
                active.Grant.Lane, Guid.Empty, order.Request.OperationId, token);
            proposal = reservation?.Proposal;
            if (proposal is not null) openingProposals.TryAdd(order.Request.OperationId,proposal);
        }
        if (proposal == null) return; // Wait for the off-path writer.
        if(replay?.RamSource is not null){await InitializeRamMonitorAsync(active,proposal,order,fill,fee,coverage.Account.CashBalance,token).ConfigureAwait(false);return;}
        var source = services.GetRequiredService<EsDailySourceReadStore>();
        var snapshotInput=EsDailySnapshotRiskInputCodec.IsSnapshot(proposal.RiskCalculationInput)?EsDailySnapshotProtectionInput.Read(proposal):null;
        snapshotInput?.ValidateActualFill(order.Request,fill,fee);
        var evidence=snapshotInput is null?MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput).EsDailyStopEvidence:null;
        if (proposal.DecisionId != order.Identity!.DecisionId || evidence is not null && (evidence.SessionId != active.Id || evidence.Decision.Id != order.Identity.DecisionId))
            throw new InvalidOperationException("ES_DAILY.FILL_MISMATCH");
        if(snapshotInput is not null && (snapshotInput.Envelope.Protection is not{} protection||protection.Signal.Session!=active.Id||protection.GrantId!=active.Grant.GrantId||protection.FinancialOwnerGeneration!=active.Grant.OwnerGeneration))
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.ORIGINAL_OWNER_BINDING");
        if(snapshotInput is not null)
        {
            var sourceBinding=replay?.SnapshotSource??throw new InvalidOperationException("BACKTEST.EXECUTION.EXPLICIT_BOUNDED_SNAPSHOT_SOURCE_REQUIRED");
            sourceBinding.Require(active.Id,snapshotInput.Envelope.Protection!.Signal.JournalEpoch,snapshotInput.Envelope.Protection.JournalReadLimits!);
        }
        var journalEpoch=evidence?.SourceEpoch??snapshotInput!.Envelope.Protection!.Signal.JournalEpoch;
        if(snapshotInput is null && (exitFrameCursor is null || exitFrameCursor.Session!=active.Id || exitFrameCursor.Epoch!=journalEpoch))
        {
            exitFrameCursor?.Dispose();
            exitFrameCursor=new(databases.ActorEventSourceDb,active.Id,journalEpoch);
        }
        if(snapshotInput is not null && (snapshotExitFrameCursor is null||snapshotExitFrameCursor.Session!=active.Id||snapshotExitFrameCursor.Epoch!=journalEpoch))
        {
            snapshotExitFrameCursor?.Dispose();var limits=snapshotInput.Envelope.Protection!.JournalReadLimits??throw new InvalidDataException("Explicit bounded protection source recipe required.");
            snapshotExitFrameCursor=new(OriginalSnapshotJournal(limits),active.Id,journalEpoch);
        }
        var frames = snapshotInput is null?await exitFrameCursor!.ReadAsync(token):await snapshotExitFrameCursor!.ReadAsync(token);
        EsDailyFrozenFillExitFacts? frozenFillFacts=null;
        if(snapshotInput?.Candidate.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual)
        {
            var candidate=snapshotInput.Candidate;
            var fillNs=(fill.OccurredAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100;
            if(!snapshotFillExitFacts.TryGetValue(fill.ObservationId,out frozenFillFacts))
            {
                var atr=await ReadSelectedFillAtrOrRequestCloseAsync(
                    ct=>services.GetRequiredService<EsDailyIndicatorReceiptReader>().ReadFillAtrAsync(candidate.Contract,snapshotInput.Date,fillNs,ct),
                    async(reason,ct)=>
                    {
                        selectedProtectionFailure=true;workflow.SubmissionRoute=null;Failure=reason;
                        if(replay is not null)replayExitReason=reason;
                        logger.LogError("Selected ES fill protection is unavailable; requesting the normal matched protective close ({Reason})",reason);
                        var cancelledClose=orders.Where(x=>x.Request.IsClosing&&x.Cancelled&&x.Identity!.TradeId==order.Identity!.TradeId).OrderBy(x=>x.Identity!.OrderId).LastOrDefault();
                        var lastCommitted=frames.LastOrDefault();
                        var close=await active.Session.SubmitClosingAsync(cancelledClose?.Request.OperationId??proposal.DecisionId,proposal.Strategy,
                            lastCommitted?.Ordinal??proposal.SourceOrdinal,lastCommitted?.Price??fill.Price,
                            new EsDailyExecutionExitEvidence(reason,checked((clock.GetUtcNow().UtcDateTime.Ticks-DateTime.UnixEpoch.Ticks)*100),null));
                        await active.Session.DrainCommittedAsync(ct);
                        if(close.Outcome is "Unresolved" or "Rejected")throw new InvalidOperationException("ES_DAILY.SELECTED_EXIT.PROTECTIVE_CLOSE_NOT_CONFIRMED");
                    },token);
                if(atr is null)return;                frozenFillFacts=new(fillNs,atr,candidate.DeclaredRoundTripCostUsd??throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.COST_REQUIRED"),
                    candidate.CostModelId??throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.COST_MODEL_REQUIRED"),
                    candidate.CostPriceBasis??throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.COST_BASIS_REQUIRED"),EsDailyExitPolicyVersions.FillAtrTimeframe);
                snapshotFillExitFacts.Add(fill.ObservationId,frozenFillFacts);
            }
            if(frozenFillFacts.ActualFillNs!=fillNs||frozenFillFacts.RoundTripCostUsd!=candidate.DeclaredRoundTripCostUsd||
                frozenFillFacts.CostModelId!=candidate.CostModelId||frozenFillFacts.CostPriceBasis!=candidate.CostPriceBasis)
                throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.FROZEN_FILL_CHANGED");
        }
        var originalSignal=snapshotInput is null?null:Guid.TryParse(snapshotInput.NativeEpoch,out var nativeEpoch)?
            snapshotExitFrameCursor!.FindOriginalNative(nativeEpoch,snapshotInput.NativeOrdinal,snapshotInput.SignalNs)??throw new InvalidOperationException("ES_DAILY.SNAPSHOT_PROTECTION.NATIVE_ANCHOR_UNAVAILABLE"):
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.NATIVE_EPOCH_INVALID");
        EsDailyFrozenEntryThresholdExitFacts? entryThresholdFacts=null;
        if(snapshotInput is not null&&EsDailyExitPolicyVersions.IsEntryThresholdDual(snapshotInput.Candidate.ExitPolicyVersion))
        {
            var expected=snapshotInput.FreezeEntryThreshold(originalSignal!,checked((fill.OccurredAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100),fill.ObservationId);
            if(snapshotEntryThresholdExitFacts.TryGetValue(fill.ObservationId,out entryThresholdFacts))
            {if(entryThresholdFacts!=expected)throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.FROZEN_ENTRY_THRESHOLD_CHANGED");}
            else{entryThresholdFacts=expected;snapshotEntryThresholdExitFacts.Add(fill.ObservationId,expected);}
        }
        var typed=snapshotInput?.Bind(originalSignal!,frozenFillFacts,entryThresholdFacts);
        var ns = (fill.OccurredAtUtc.Ticks - DateTime.UnixEpoch.Ticks)*100;
        // The cursor proves ordinal 1..Count, so do not scan the pre-entry day
        // again on every poll. Each returned view remains immutable.
        var signal=typed?.SignalOrdinal??evidence!.Decision.SignalOrdinal;
        var afterSignal=(int)Math.Clamp(signal,0L,frames.Count);
        var eligible = Enumerable.Range(afterSignal,frames.Count-afterSignal).Select(index=>frames[index]).Where(x=>x.EventNs>=ns).ToArray();
        var anchor = signal>0 && signal<=frames.Count && frames[(int)signal-1].EventNs==(typed?.SignalNs??evidence!.Decision.SignalNs);
        var first = eligible.FirstOrDefault()?.Ordinal ?? (frames.LastOrDefault()?.Ordinal ?? signal)+1;
        var monitor = typed is null?EsDailyMonitoring.Start(evidence!,fill.ObservationId,fill.Price,ns,first,order.Request.MaximumLoss/(50m*Math.Abs(fill.SignedQuantity)),
            anchor,order.Request.ValidUntilUtc,(fee.Commission+fee.ModeledExecutionCostUsd)/Math.Abs(fill.SignedQuantity)):EsDailyMonitoring.Start(typed,fill.ObservationId,fill.Price,ns,first,order.Request.MaximumLoss/(50m*Math.Abs(fill.SignedQuantity)),
            anchor,order.Request.ValidUntilUtc,(fee.Commission+fee.ModeledExecutionCostUsd)/Math.Abs(fill.SignedQuantity));
        foreach (var frame in eligible)
        {
            if (monitor.ExitReason != null) break;
            monitor = EsDailyMonitoring.Observe(monitor,new(journalEpoch,active.Id.Contract,active.Id.Date,frame.Ordinal,frame.EventNs,frame.Price,frame.Size,frame.BullExtension,frame.BullDirection,frame.BearExtension,frame.BearDirection,frame.SourceUnqualified) { TrendExtremeField=frame.TrendExtremeField, ObservationAvailableNs=frame.ObservationAvailableNs, TrendExtremeCoverage=frame.TrendExtremeCoverage });
        }
        if (monitor.ExitReason == null && clock.GetUtcNow().UtcDateTime < active.Flatten &&
            (snapshotInput is not null||(await source.SessionAsync(active.Id,token))?.SourceInputsIncomplete == false)) return;
        if(monitor.ExitReason is null)
        {
            var cutoff=clock.GetUtcNow().UtcDateTime;
            monitor=monitor with{ExitReason=cutoff>=active.Flatten?"RISK.SESSION_FLATTEN_RELEASE":"ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE",
                ExitNs=checked((cutoff.Ticks-DateTime.UnixEpoch.Ticks)*100)};
        }
        if (replay is not null) replayExitReason=monitor.ExitReason;
        var cancelled = orders.Where(x => x.Request.IsClosing && x.Cancelled && x.Identity!.TradeId == order.Identity.TradeId)
            .OrderBy(x => x.Identity!.OrderId).LastOrDefault();
        var exitDecision = cancelled?.Request.OperationId ?? proposal.DecisionId;
        var exit = await active.Session.SubmitClosingAsync(exitDecision,proposal.Strategy,
            Math.Max(first,monitor.LastOrdinal),eligible.LastOrDefault()?.Price ?? fill.Price,
            monitor.ExitReason is{} actualReason&&monitor.ExitNs is{} actualNs?
             new EsDailyExecutionExitEvidence(actualReason,actualNs,monitor.ExitOrdinal):null);
        await active.Session.DrainCommittedAsync(token);
        if (exit.Outcome == "Unresolved") throw new InvalidOperationException("ES_DAILY.EXIT_UNRESOLVED");
    }

    // Invoked only after the normal actual fill/owner/proposal checks. The callback retains the normal matched-close authority.
    internal static async Task<EsDailyIndicatorEvidence?> ReadSelectedFillAtrOrRequestCloseAsync(
        Func<CancellationToken,Task<EsDailyIndicatorEvidence>> read,Func<string,CancellationToken,Task> requestNormalClose,CancellationToken token)
    {
        try{return await read(token).ConfigureAwait(false);}
        catch(InvalidOperationException error) when(error.Message=="ES_DAILY.FILL_ATR.COMPLETED_RECEIPT_UNAVAILABLE")
        {
            await requestNormalClose("ENTRY.PROTECTION.SELECTED_FILL_ATR_UNAVAILABLE",token).ConfigureAwait(false);
            return null; // A close was requested; completion/flatness still comes from normal broker and accounting readbacks.
        }
    }
    async Task RetireAsync(Active active,CancellationToken token)
    {
        var grant = active.Grant;
        var snapshot = await financial.ReadAsync(grant.PortfolioId,token);
        var entity = new FinancialExecutionId(grant.PortfolioId,grant.OwnerGeneration);
        var now = clock.GetUtcNow().UtcDateTime;
        var request = new RetireEsDailyStandingGrantCommand { CommandId = Guid.NewGuid(), OperationId = grant.OwnerGeneration,
            PortfolioId = grant.PortfolioId, EntityId = entity, CorrelationId = Guid.NewGuid(), CausationId = Guid.NewGuid(),
            Subject = new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),
            ExpectedFinancialRevision = snapshot.Revision,RequestedAtUtc = now,ExpiresAtUtc = now.AddMinutes(2),
            Access = new("EsDailyPaper",["PortfolioAdministrator"]),Body = new() { GrantId = grant.GrantId,
                ExpectedBrokerOwnerEpoch = active.Session.OwnerEpoch,MaximumRecoveryRecords = 100000,Reason = "ES paper session flattened" } };
        await new EsDailyStandingGrantRetirement(tx,broker).RetireAsync(request with { InputSha256 = FinancialCanonicalHash.Request(request) },token);
    }
}
