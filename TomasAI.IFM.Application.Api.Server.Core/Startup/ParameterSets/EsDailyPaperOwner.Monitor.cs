using MessagePack;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var accounting = new EsDailyFillAccounting(tx,new(identifiers));
        long settled = -1;
        var recoveredCancellations = new HashSet<Guid>();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (running is not { } active) continue;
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
                        continue;
                    }
                    if (coverage.Account.Positions.Length != 0) await MonitorAsync(active,coverage,stoppingToken);
                    if (coverage.CommitRevision != settled)
                    {
                        await accounting.ReconcileAsync(active.Grant,coverage,stoppingToken);
                        settled = coverage.CommitRevision;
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
                }
            }
        }
        finally
        {
            if (running is { } active)
            {
                workflow.SubmissionRoute = null;
                await active.Session.DisposeAsync();
            }
        }
    }

    async Task MonitorAsync(Active active,BrokerSubmissionRecovery coverage,CancellationToken token)
    {
        var orders = coverage.Orders.Where(x => x.Identity?.GrantId == active.Grant.GrantId).ToArray();
        if (orders.Any(x => x.Request.IsClosing && !x.Filled && !x.Cancelled)) return;
        var order = orders.Single(x => x.Filled && !x.Request.IsClosing &&
            !orders.Any(c => c.Request.IsClosing && c.Filled && c.Identity!.TradeId == x.Identity!.TradeId));
        var fill = coverage.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Execution);
        var fee = coverage.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Commission);
        var history = await databases.ActorEventSourceDb.FindAggregateEventsAsync(
            EsDailyTradeExecutionCommandState.SourceStream(active.Grant.Lane),null,token);
        var proposal = history.Select(x => x.ToDomainEvent()).OfType<EsDailyTradeExecutionChangedEvent>()
            .Select(x => x.Proposal).FirstOrDefault(x => x?.IntentId == order.Request.OperationId);
        if (proposal == null) return; // Wait for the off-path writer.
        var evidence = MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput).EsDailyStopEvidence!;
        if (evidence.SessionId != active.Id || evidence.Decision.Id != order.Identity!.DecisionId)
            throw new InvalidOperationException("ES_DAILY.FILL_MISMATCH");
        var source = services.GetRequiredService<EsDailySourceReadStore>();
        var frames = await source.ExitFramesAsync(active.Id,evidence.SourceEpoch,token);
        var ns = (fill.OccurredAtUtc.Ticks - DateTime.UnixEpoch.Ticks)*100;
        var eligible = frames.Where(x => x.Ordinal > evidence.Decision.SignalOrdinal && x.EventNs >= ns).ToArray();
        var anchor = frames.Any(x => x.Ordinal == evidence.Decision.SignalOrdinal && x.EventNs == evidence.Decision.SignalNs);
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
        var cancelled = orders.Where(x => x.Request.IsClosing && x.Cancelled && x.Identity!.TradeId == order.Identity.TradeId)
            .OrderBy(x => x.Identity!.OrderId).LastOrDefault();
        var exitDecision = cancelled?.Request.OperationId ?? evidence.Decision.Id;
        var exit = await active.Session.SubmitClosingAsync(exitDecision,proposal.Strategy,
            Math.Max(first,monitor.LastOrdinal),eligible.LastOrDefault()?.Price ?? fill.Price);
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
