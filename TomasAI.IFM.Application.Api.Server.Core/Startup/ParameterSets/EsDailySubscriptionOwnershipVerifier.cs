using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Releases workflow ownership only after its original accepted execution and committed grant authenticate the receiving owner.</summary>
public sealed class EsDailySubscriptionOwnershipVerifier(IDbContextFactory databases) : IEsDailyExecutionSubscriptionOwner
{
    public async Task<bool> VerifyAsync(WorkflowStrategyStateUpdatedEvent workflow,CancellationToken token)
    {
        var events=databases.ActorEventSourceDb;var state=workflow.State;
        var entry=state.DailyFuturesEntry?.EsDaily;var account=state.OpeningExecutionRoute?.AccountAlias;
        if(entry is null || state.ExecutionGrantId==Guid.Empty || string.IsNullOrWhiteSpace(account) || state.RiskManagement.SourceEventId==Guid.Empty)
            throw new InvalidDataException("ES_DAILY.SUBSCRIPTION.OWNER_BINDING_MISSING");
        var lane=$"Emulator/{Uri.EscapeDataString(account)}/ES/Daily";
        var sources=await EsDailyExecutionEventStore.ReadOriginalSourcesAsync(events,lane,100000,token).ConfigureAwait(false);
        var reserved=sources.SingleOrDefault(x => x.Transition==EsDailyExecutionTransition.Reserved && x.CommandId==state.RiskManagement.SourceEventId);
        var accepted=reserved?.Hold is not {} reservation ? null : sources.SingleOrDefault(x => x.Transition==EsDailyExecutionTransition.Accepted && x.IntentId==reservation.IntentId);
        if(reserved?.Proposal is not {} proposal || accepted is null)
            throw new InvalidOperationException("ES_DAILY.SUBSCRIPTION.ACCEPTANCE_NOT_COMMITTED");
        var grant=sources.Where(x => x.Revision<reserved.Revision && x.Grant?.GrantId==state.ExecutionGrantId).LastOrDefault()?.Grant;
        var original=grant is null ? null : await events.GetEventLogByEventIdAsync(grant.CommittedEventId,token).ConfigureAwait(false);
        var calculation=MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput);
        if(grant is null || original?.ToDomainEvent() is not EsDailyStandingGrantIssuedEvent issued ||
            FinancialCanonicalHash.Compute((issued with { EventId=grant.CommittedEventId }).ToCommittedGrant())!=FinancialCanonicalHash.Compute(grant) ||
            grant.Lane!=lane || grant.AccountAlias!=account || grant.OwnerGeneration!=reserved.OwnerGeneration ||
            accepted.OwnerGeneration!=grant.OwnerGeneration || reserved.Hold is not { IsClosing:false } hold ||
            hold.IntentId!=proposal.IntentId || hold.PayloadHash!=proposal.PayloadHash ||
            accepted.BrokerOrderId!=$"ESD/{grant.PortfolioId}/{grant.FundId}/{hold.OrderId}/{hold.TradeId}" ||
            proposal.DecisionId!=entry.Decision.Id || calculation.WorkflowId.Value!=workflow.WorkflowId.Value ||
            !MessagePackSerializer.Serialize(calculation.EsDailyStopEvidence).SequenceEqual(MessagePackSerializer.Serialize(entry)) ||
            proposal.Contract!=entry.SessionId.Contract || proposal.PayloadHash!=EsDailyExecutionPayloadHash.Compute(proposal))
            throw new InvalidDataException("ES_DAILY.SUBSCRIPTION.ORIGINAL_ACCEPTANCE_MISMATCH");
        return true;
    }
}
