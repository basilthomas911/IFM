using MessagePack;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
    readonly EsDailyAccountingCheckpoint accountingCheckpoint = new();
    readonly HashSet<Guid> recoveredCancellations = [];
    readonly Dictionary<Guid,EsDailyExecutionProposal> openingProposals = [];
    EsDailySingleActorEvidence? replayEvidence;
    string? replayExitReason;
    public EsDailySingleActorEvidence? ReplayEvidence => Volatile.Read(ref replayEvidence);
    public long AccountingReconciliations => accountingCheckpoint.CompletedCuts;
    public long AccountingUnchangedChecks => accountingCheckpoint.UnchangedChecks;
    EsDailyExitFrameCursor? exitFrameCursor;
    public long ExitJournalQueries => exitFrameCursor?.Reads ?? 0;
    public long ExitJournalSourceRows => exitFrameCursor?.SourceRowsRead ?? 0;
    public long ExitJournalFrames => exitFrameCursor?.FramesRead ?? 0;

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
        var definition=await services.GetRequiredService<EsDailySourceReadStore>().SessionAsync(active.Id,token)
            ?? throw new InvalidOperationException("BACKTEST.EXECUTION.SESSION_EVIDENCE_MISSING");
        var frames=await services.GetRequiredService<EsDailySourceReadStore>().ExitFramesAsync(active.Id,definition.Activation.SourceEpoch,token);
        Volatile.Write(ref replayEvidence,new(active.Grant,active.Id,active.Publication,sources,coverage,frames,replayExitReason,false));
    }

    public async Task CompleteReplayAsync(CancellationToken token)
    {
        if (replay is null || running is not {} active) throw new InvalidOperationException("BACKTEST.EXECUTION.OWNER_MISSING");
        var coverage=await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,token);
        if (coverage.Account.Positions.Length != 0 || coverage.Orders.Any(x => !x.Filled && !x.Cancelled))
            throw new InvalidOperationException("BACKTEST.EXECUTION.POSITION_NOT_CLOSED");
        await new EsDailyFillAccounting(tx,new(identifiers),clock,services.GetRequiredService<FuturesCashAccountingPolicy>(),services.GetRequiredService<IPortfolioFinancialApi>()).ReconcileAsync(active.Grant,coverage,token);
        await CaptureReplayEvidenceAsync(active,coverage,token);
        workflow.SubmissionRoute=null;
        await active.Session.DisposeAsync();
        await RetireAsync(active,token);
        if (await new EsDailyStandingGrantStore(tx).FindActiveAsync(active.Grant.PortfolioId,active.Grant.GrantId,token) is not null ||
            (await broker.ReadSubmissionOwnershipAsync(token)).ExclusiveOwnerActive)
            throw new InvalidOperationException("BACKTEST.EXECUTION.GRANT_NOT_RETIRED");
        running=null;
        Volatile.Write(ref replayEvidence,replayEvidence! with { Retired=true });
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (replay is not null)
            {
                using var scheduled = replay.Scheduler.Schedule("EsDailyExecution.Monitor", TimeSpan.Zero,
                    TimeSpan.FromMilliseconds(250), ct => new ValueTask(RunOnceAsync(ct)));
                await Task.Delay(Timeout.InfiniteTimeSpan,stoppingToken).ConfigureAwait(false);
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
            if (running is { } active)
            {
                workflow.SubmissionRoute = null;
                await active.Session.DisposeAsync();
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken stoppingToken)
    {
                var accounting = new EsDailyFillAccounting(tx,new(identifiers),clock,services.GetRequiredService<FuturesCashAccountingPolicy>(),services.GetRequiredService<IPortfolioFinancialApi>());
                if (running is not { } active) return;
                try
                {
                    var coverage = await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,stoppingToken);
                    // An expired limit order cannot be resolved by a flat snapshot. Refence and adopt full retained history.
                    var cancelled = coverage.Orders.Where(order => order.Identity?.GrantId == active.Grant.GrantId &&
                        order.Cancelled && !order.Filled && !recoveredCancellations.Contains(order.Request.OperationId)).ToArray();
                    if (cancelled.Length != 0)
                    {
                        workflow.SubmissionRoute = null;
                        await active.Session.DisposeAsync();
                        var replacement = await active.Start(stoppingToken);
                        active.Route.Adopt(replacement);
                        running = active with { Session = replacement };
                        foreach (var order in cancelled) recoveredCancellations.Add(order.Request.OperationId);
                        return;
                    }
                    if (coverage.Account.Positions.Length != 0) await MonitorAsync(active,coverage,stoppingToken);
                    await accountingCheckpoint.ReconcileAsync(active.Grant.GrantId,active.Grant.OwnerGeneration,coverage,async () =>
                    {
                        await accounting.ReconcileAsync(active.Grant,coverage,stoppingToken);
                        await CaptureReplayEvidenceAsync(active,coverage,stoppingToken);
                    });
                    if (replay is not null && replayExitReason is not null && coverage.Account.Positions.Length == 0 &&
                        coverage.Orders.Any(x => !x.Request.IsClosing && x.Filled) &&
                        coverage.Orders.Any(x => x.Request.IsClosing && x.Filled) && coverage.Orders.All(x => x.Filled || x.Cancelled))
                    {
                        await CompleteReplayAsync(stoppingToken);
                        return;
                    }
                    if (coverage.Account.Positions.Length == 0 && coverage.Orders.All(x => x.Cancelled || x.Filled) &&
                        clock.GetUtcNow().UtcDateTime >= active.Flatten)
                    {
                        workflow.SubmissionRoute = null;
                        await active.Session.DisposeAsync();
                        await RetireAsync(active,stoppingToken);
                        running = null;
                    }
                    if (running == active && clock.GetUtcNow().UtcDateTime < active.Flatten && active.Session.IsReady)
                        workflow.SubmissionRoute = active.Route;
                    Failure = null;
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
            !orders.Any(c => c.Request.IsClosing && c.Filled && c.Identity!.TradeId == x.Identity!.TradeId));
        var fill = coverage.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Execution);
        var fee = coverage.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Commission);
        if (!openingProposals.TryGetValue(order.Request.OperationId,out var proposal))
        {
            var history = await new EsDailyExecutionEventStore(databases.ActorEventSourceDb,tx)
                .ReadSourcesAsync(active.Grant.Lane,100000,token);
            proposal=history.Select(x => x.Proposal).FirstOrDefault(x => x?.IntentId == order.Request.OperationId);
            if (proposal is not null) openingProposals.Add(order.Request.OperationId,proposal);
        }
        if (proposal == null) return; // Wait for the off-path writer.
        var evidence = MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput).EsDailyStopEvidence!;
        if (evidence.SessionId != active.Id || evidence.Decision.Id != order.Identity!.DecisionId)
            throw new InvalidOperationException("ES_DAILY.FILL_MISMATCH");
        var source = services.GetRequiredService<EsDailySourceReadStore>();
        if(exitFrameCursor is null || exitFrameCursor.Session!=active.Id || exitFrameCursor.Epoch!=evidence.SourceEpoch)
        {
            exitFrameCursor?.Dispose();
            exitFrameCursor=new(databases.ActorEventSourceDb,active.Id,evidence.SourceEpoch);
        }
        var frames = await exitFrameCursor.ReadAsync(token);
        var ns = (fill.OccurredAtUtc.Ticks - DateTime.UnixEpoch.Ticks)*100;
        // The cursor proves ordinal 1..Count, so do not scan the pre-entry day
        // again on every poll. Each returned view remains immutable.
        var signal=evidence.Decision.SignalOrdinal;
        var afterSignal=(int)Math.Clamp(signal,0L,frames.Count);
        var eligible = Enumerable.Range(afterSignal,frames.Count-afterSignal).Select(index=>frames[index]).Where(x=>x.EventNs>=ns).ToArray();
        var anchor = signal>0 && signal<=frames.Count && frames[(int)signal-1].EventNs==evidence.Decision.SignalNs;
        var first = eligible.FirstOrDefault()?.Ordinal ?? (frames.LastOrDefault()?.Ordinal ?? evidence.Decision.SignalOrdinal)+1;
        var monitor = EsDailyMonitoring.Start(evidence,fill.ObservationId,fill.Price,ns,first,order.Request.MaximumLoss/50m,
            anchor,order.Request.ValidUntilUtc,fee.Commission);
        foreach (var frame in eligible)
        {
            if (monitor.ExitReason != null) break;
            monitor = EsDailyMonitoring.Observe(monitor,EsDailyOpeningMonitorHandoff.Frame(evidence,frame));
        }
        if (monitor.ExitReason == null && clock.GetUtcNow().UtcDateTime < active.Flatten &&
            (await source.SessionAsync(active.Id,token))?.SourceInputsIncomplete == false) return;
        if (replay is not null) replayExitReason=monitor.ExitReason;
        var cancelled = orders.Where(x => x.Request.IsClosing && x.Cancelled && x.Identity!.TradeId == order.Identity.TradeId)
            .OrderBy(x => x.Identity!.OrderId).LastOrDefault();
        var exitDecision = cancelled?.Request.OperationId ?? evidence.Decision.Id;
        var exit = await active.Session.SubmitClosingAsync(exitDecision,proposal.Strategy,
            Math.Max(first,monitor.LastOrdinal),eligible.LastOrDefault()?.Price ?? fill.Price);
        await active.Session.DrainCommittedAsync(token);
        if (exit.Outcome == "Unresolved") throw new InvalidOperationException("ES_DAILY.EXIT_UNRESOLVED");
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
