using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Actual execution ownership on the run's native ES feed, distinct from legacy order/position lease owners.</summary>
public sealed record ReplaySingleActorSubscriptionCoverage(int Version,string Route,bool Reconciled,string[] Differences,
    ReplayNativeSessionCoverage Native,string ExactContract,Guid GrantId,long GrantSourceEventId,string ActorLane,long OwnerEpoch,
    int ActualOpeningOrders,int ActualClosingOrders,int ClosedPositions,long[] OriginalActorSourceEventIds,
    Guid[] OpeningWorkflowIds,string[] PositionIds)
{
    public static ReplaySingleActorSubscriptionCoverage Capture(ReplayNativeSessionCoverage native,EsDailySingleActorEvidence proof,
        ResultTradeFact[] authenticatedTrades,int establishedTrades,int closedTrades)
    {
        var differences=new List<string>();var grant=proof.Grant;
        if (!native.Completed || native.RunId != proof.Session.ScopeId || native.Generation <= 0 || native.WorkerGenerationId==Guid.Empty ||
            native.InputFrames <= 0 || native.Contract != grant.ExactContract || native.StartUtc >= native.EndExclusiveUtc ||
            native.DefinitionSha256.Length != 64 || !native.DefinitionSha256.All(char.IsAsciiHexDigitLower))
            differences.Add("The actual native session does not cover this execution owner.");
        var openings=proof.Broker.Orders.Where(x => !x.Request.IsClosing).ToArray();
        var closings=proof.Broker.Orders.Where(x => x.Request.IsClosing).ToArray();
        var accepted=proof.Sources.Where(x => x.Transition==EsDailyExecutionTransition.Accepted).ToArray();
        if (!proof.Retired || grant.CommittedEventId <= 0 || grant.GrantId==Guid.Empty || string.IsNullOrWhiteSpace(grant.Lane) ||
            proof.Broker.AccountAlias != grant.AccountAlias || !proof.Broker.Account.Complete || proof.Broker.OwnerEpoch <= 0 ||
            proof.Broker.Account.Positions.Length != 0 || proof.Broker.Orders.Any(x => !x.Filled || x.Cancelled) ||
            openings.Length != establishedTrades || closings.Length != closedTrades || establishedTrades <= 0 || establishedTrades != closedTrades ||
            authenticatedTrades.Length != establishedTrades || authenticatedTrades.Select(x => x.PositionId).Distinct().Count()!=establishedTrades)
            differences.Add("The single actor has not proved complete flat execution ownership and retirement.");
        if (proof.Broker.Orders.Any(x => !accepted.Any(s => s.EventId > 0 && s.IntentId==x.Request.OperationId && s.BrokerOrderId==x.Request.BrokerOrderId)) ||
            accepted.Select(x => x.EventId).Distinct().Count()!=accepted.Length)
            differences.Add("Original accepted actor sources do not cover the broker orders.");
        foreach(var trade in authenticatedTrades)
            if (trade.ContractId != native.Contract || trade.OpeningWorkflowId==Guid.Empty || trade.OpeningFills.Length!=1 || trade.ClosingFills.Length!=1 ||
                trade.OpeningFills.Concat(trade.ClosingFills).Any(x => x.ContractId != native.Contract || x.FilledAtUtc < native.StartUtc || x.FilledAtUtc >= native.EndExclusiveUtc) ||
                trade.OpeningFills.Concat(trade.ClosingFills).Sum(x => x.SignedQuantity)!=0 ||
                trade.ExecutionContext?.Evidence?.GetValueOrDefault("submissionRoute")!="SingleActor" || trade.ExecutionContext?.ExitReason is null)
                differences.Add("Authenticated trade fills or normal exit are outside the native session.");
        return new(1,"SingleActorNativeSession.v1",differences.Count==0,differences.ToArray(),native,grant.ExactContract,grant.GrantId,
            grant.CommittedEventId,grant.Lane,proof.Broker.OwnerEpoch,openings.Length,closings.Length,closedTrades,
            accepted.Select(x => x.EventId).ToArray(),authenticatedTrades.Select(x => x.OpeningWorkflowId).Distinct().ToArray(),
            authenticatedTrades.Select(x => x.PositionId).ToArray());
    }
}
