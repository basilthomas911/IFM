using System.Globalization;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

public interface IReplaySingleActorTradeSource
{
    Task<ResultTradeFact[]> ReadAsync(DateTimeOffset cutoff,CancellationToken token);
}

/// <summary>Authenticates original actor sources and broker fills; never fabricates legacy execution records.</summary>
public sealed class ReplaySingleActorTradeSource(Func<EsDailySingleActorEvidence?> evidence,
    IEventSourceActorDbContext events,int portfolio,int fund,string account) : IReplaySingleActorTradeSource
{
    public IReplaySingleActorTradeSource WithEvents(IEventSourceActorDbContext source) => new ReplaySingleActorTradeSource(evidence,source,portfolio,fund,account);

    public async Task<ResultTradeFact[]> ReadAsync(DateTimeOffset cutoff,CancellationToken token)
    {
        if (evidence() is not {} proof) return [];
        var grant=proof.Grant;
        EsDailyLegacyRouteAdmission.Require(grant.CapitalPolicy?.Version, grant.Envelope.GrossContracts);
        if (grant.PortfolioId != portfolio || grant.FundId != fund || grant.AccountAlias != account || grant.CommittedEventId <= 0 ||
            proof.Broker.AccountAlias != account || proof.Broker.OwnerEpoch <= 0 || !proof.Broker.Account.Complete)
            throw new InvalidDataException("BACKTEST.EXECUTION.EVIDENCE_OWNER_MISMATCH");
        var grantSource=await events.GetEventLogByEventIdAsync(grant.CommittedEventId,token);
        if (grantSource?.ToDomainEvent() is not EsDailyStandingGrantIssuedEvent issued ||
            grantSource.Origin?.RunId != proof.Session.ScopeId || grantSource.Origin.ReplayFrameId is null ||
            FinancialCanonicalHash.Compute((issued with { EventId=grant.CommittedEventId }).ToCommittedGrant())!=FinancialCanonicalHash.Compute(grant))
            throw new InvalidDataException("BACKTEST.EXECUTION.GRANT_NOT_AUTHENTICATED");
        var accepted=new List<ResultTradeFact>();
        foreach (var opening in proof.Broker.Orders.Where(x => !x.Request.IsClosing && x.FilledUnits != 0))
        {
            var identity=opening.Identity ?? throw new InvalidDataException("BACKTEST.EXECUTION.IDENTITY_MISSING");
            var reserved=proof.Sources.Single(x => x.Transition == EsDailyExecutionTransition.Reserved && x.Hold?.IntentId == opening.Request.OperationId);
            var proposal=reserved.Proposal ?? throw new InvalidDataException("BACKTEST.EXECUTION.PROPOSAL_MISSING");
            var recorded=await events.GetEventLogByEventIdAsync(reserved.EventId,token);
            if (recorded?.ToDomainEvent() is not EsDailyTradeExecutionChangedEvent original ||
                recorded.Origin?.RunId != proof.Session.ScopeId || recorded.Origin.ReplayFrameId is null ||
                !MessagePackSerializer.Serialize(original with { EventId=reserved.EventId }).SequenceEqual(MessagePackSerializer.Serialize(reserved)) ||
                proposal.PayloadHash != EsDailyExecutionPayloadHash.Compute(proposal) ||
                identity.GrantId != grant.GrantId || identity.Lane != grant.Lane || reserved.OwnerGeneration != grant.OwnerGeneration ||
                identity.PortfolioId != portfolio || identity.FundId != fund || proposal.DecisionId != identity.DecisionId ||
                proposal.IntentId != opening.Request.OperationId || !opening.Filled || opening.FilledUnits != 1 ||
                reserved.Hold!.PayloadHash != proposal.PayloadHash ||
                !proof.Sources.Any(x => x.EventId > 0 && x.Transition == EsDailyExecutionTransition.Accepted &&
                    x.IntentId == proposal.IntentId && x.BrokerOrderId == opening.Request.BrokerOrderId))
                throw new InvalidDataException("BACKTEST.EXECUTION.SUBMISSION_NOT_AUTHENTICATED");
            var calculation=MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput);
            var entry=calculation.EsDailyStopEvidence ?? throw new InvalidDataException("BACKTEST.EXECUTION.DECISION_MISSING");
            if (entry.SessionId != proof.Session || entry.Decision.Id != proposal.DecisionId ||
                entry.Portfolio.SetId != proof.Publication.SetId || entry.Portfolio.Version != proof.Publication.Version ||
                entry.Portfolio.PayloadSha256 != proof.Publication.PayloadSha256 ||
                !await new EsDailyDecisionSourceVerifier(events).VerifyAsync(entry,token))
                throw new InvalidDataException("BACKTEST.EXECUTION.DECISION_NOT_AUTHENTICATED");
            ResultFillFact Fill(BrokerRecoveredSubmission order)
            {
                var fill=proof.Broker.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Execution);
                var fee=proof.Broker.Observations.Single(x => x.BrokerOrderId == order.Request.BrokerOrderId && x.Kind == BrokerObservationKind.Commission);
                if (fill.ContractId != grant.ExactContract || Math.Abs(fill.SignedQuantity) != 1 ||
                    fill.ExternalExecutionId != fee.ExternalExecutionId || fill.OccurredAtUtc > cutoff.UtcDateTime)
                    throw new InvalidDataException("BACKTEST.EXECUTION.FILL_MISMATCH");
                return new(fill.ObservationId,order.Request.OperationId,fill.ComponentId,fill.LegId,fill.ExternalExecutionId,
                    fill.ContractId,fill.SignedQuantity,fill.Price,fee.Commission,new(fill.OccurredAtUtc));
            }
            var first=Fill(opening);
            var closing=proof.Broker.Orders.Where(x => x.Request.IsClosing && x.Filled && x.Identity?.TradeId == identity.TradeId).ToArray();
            var closed=closing.Select(Fill).ToArray();
            if (closed.Length > 1 || closed.Any(x => x.SignedQuantity != -first.SignedQuantity || x.FilledAtUtc < first.FilledAtUtc) ||
                closing.Any(x => x.Identity!.GrantId != grant.GrantId || !proof.Sources.Any(s => s.EventId > 0 &&
                    s.Transition == EsDailyExecutionTransition.Accepted && s.IntentId == x.Request.OperationId && s.BrokerOrderId == x.Request.BrokerOrderId)))
                throw new InvalidDataException("BACKTEST.EXECUTION.CLOSING_MISMATCH");
            var ns=(first.FilledAtUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100;
            var frames=proof.ExitFrames.Where(x => x.Ordinal > entry.Decision.SignalOrdinal && x.EventNs >= ns &&
                DateTime.UnixEpoch.AddTicks(x.EventNs/100) <= cutoff.UtcDateTime).ToArray();
            var firstOrdinal=frames.FirstOrDefault()?.Ordinal ?? entry.Decision.SignalOrdinal+1;
            var monitor=EsDailyMonitoring.Start(entry,first.ExecutionFillId,first.Price,ns,firstOrdinal,
                opening.Request.MaximumLoss/50m,proof.ExitFrames.Any(x => x.Ordinal == entry.Decision.SignalOrdinal && x.EventNs == entry.Decision.SignalNs),
                opening.Request.ValidUntilUtc,first.CommissionUsd);
            foreach(var frame in frames)
            {
                if (monitor.ExitReason is not null) break;
                monitor=EsDailyMonitoring.Observe(monitor,EsDailyOpeningMonitorHandoff.Frame(entry,frame));
            }
            if (closed.Length != 0 && (monitor.ExitReason is null || monitor.ExitNs is not {} exitNs ||
                DateTimeOffset.UnixEpoch.AddTicks(exitNs/100) > closed[0].FilledAtUtc))
                throw new InvalidDataException("BACKTEST.EXECUTION.NORMAL_EXIT_NOT_PROVEN");
            var trade=new TradeEntityId(portfolio,fund,identity.OrderId,identity.TradeId);
            var position=StrategyPositionId.Create(trade,TradeStrategyKind.FuturesOutright);
            var d=entry.Decision;
            string Number(decimal x)=>x.ToString("G",CultureInfo.InvariantCulture);
            var indicators=d.DcIndicators;
            if (indicators.EmaEventLogId <= 0 || indicators.AtrEventLogId <= 0 || indicators.BarEndNs <= 0 ||
                indicators.PublishedNs < indicators.BarEndNs || indicators.PublishedNs > d.DcNs ||
                new[] { indicators.Ema20,indicators.Ema50,indicators.Ema200,indicators.Atr14 }.Any(x=>!double.IsFinite(x)||x<=0))
                throw new InvalidDataException("BACKTEST.EXECUTION.DC_INDICATORS_NOT_QUALIFIED");
            var context=new BacktestingResultExecutionContext {
                Basis="SingleActorCommittedSourcesAndAcceptedFills.v1",Verification="VerifiedAcceptedFillProvenance",
                DcAtUtc=DateTimeOffset.UnixEpoch.AddTicks(d.DcNs/100),DcPrice=Number(d.DcPrice),
                SignalAtUtc=DateTimeOffset.UnixEpoch.AddTicks(d.SignalNs/100),SignalPrice=Number(d.SignalPrice),
                LockedThreshold=d.Threshold.ToString("G17",CultureInfo.InvariantCulture),TrailDistance=Number(d.TrailDistance),
                ExitReason=monitor.ExitReason,ExitReasonAtUtc=monitor.ExitNs is {} at ? DateTimeOffset.UnixEpoch.AddTicks(at/100) : null,
                PositionObservedAtUtc=cutoff,CurrentStopPrice=Number(monitor.Stop),
                AtDc=new("Available",indicators.Ema20.ToString("G17",CultureInfo.InvariantCulture),
                    indicators.Ema50.ToString("G17",CultureInfo.InvariantCulture),indicators.Ema200.ToString("G17",CultureInfo.InvariantCulture),
                    indicators.Atr14.ToString("G17",CultureInfo.InvariantCulture),DateTimeOffset.UnixEpoch.AddTicks(indicators.BarEndNs/100),
                    DateTimeOffset.UnixEpoch.AddTicks(indicators.PublishedNs/100),indicators.EmaEventLogId,indicators.AtrEventLogId,
                    $"CommittedDecision/{entry.DecisionEventLogId}/{entry.DecisionStreamVersion}/{d.Id:N}",null),
                AtEntry=BacktestingResultExecutionAccounting.Unavailable("No separate entry indicator receipt captured."),
                Evidence=new Dictionary<string,string> { ["grantId"]=grant.GrantId.ToString("N"),["actorLane"]=grant.Lane,
                    ["ownerEpoch"]=proof.Broker.OwnerEpoch.ToString(CultureInfo.InvariantCulture),["sourceEventId"]=reserved.EventId.ToString(CultureInfo.InvariantCulture),
                    ["decisionEventLogId"]=entry.DecisionEventLogId.ToString(CultureInfo.InvariantCulture),["submissionRoute"]="SingleActor" },
                Coverage=new Dictionary<string,string> { ["decisionContext"]="Authenticated committed decision and original single actor source; no legacy approval substitution." }
            };
            accepted.Add(new(position.Format(),trade.Format(),first.ExecutionAttemptId,d.Policy,grant.ExactContract,50m,d.Id,
                calculation.WorkflowId.Value,entry.DetectorPolicy,entry.SessionId.Date,[first],closed) { ExecutionContext=context });
        }
        return accepted.ToArray();
    }
}
