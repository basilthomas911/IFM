using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Freezes the verified session opportunity, without applying the legacy DC arming algorithm.</summary>
public static class EsDailyWorkflowEntry
{
    public static Guid OpeningCommandId(Guid decisionId) => global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create(
        "es-daily-opening-workflow", decisionId.ToString("N"));
    public static DailyFuturesEntryState Create(EsDailyEntryEvidence evidence, Guid workflowId)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (workflowId == Guid.Empty || !evidence.Decision.Accepted || evidence.Decision.Id == Guid.Empty)
            throw new ArgumentException("ES_DAILY.WORKFLOW_OPPORTUNITY_INVALID");
        var decision = evidence.Decision;
        return new()
        {
            Policy = decision.Policy, DcTriggerId = decision.Id, ContractId = evidence.SessionId.Contract,
            ValueDate = evidence.SessionId.Date, DcAtUtc = DateTime.UnixEpoch.AddTicks(decision.DcNs / 100),
            DcPrice = decision.DcPrice, Threshold = (decimal)decision.Threshold, LifecycleVersion = 1,
            OpeningWorkflowId = workflowId, OpeningDcTriggerId = decision.Id, EsDaily = evidence
        };
    }
}
