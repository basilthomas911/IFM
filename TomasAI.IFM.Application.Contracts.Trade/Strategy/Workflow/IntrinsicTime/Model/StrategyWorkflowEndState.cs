namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;

/// <summary>Presentation of committed evidence. Completion alone does not establish order acceptance or a fill.</summary>
public static class StrategyWorkflowEndState
{
    public static string Describe(IntrinsicTimeStrategyWorkflowView view)
    {
        if (view.Status == WorkflowStrategyMachineStatus.Started) return "In Progress";
        var risk = view.RiskManagement;
        if (risk.ContinuationRuleSetId == "EsDailySubmission")
        {
            var receipt = view.Status == WorkflowStrategyMachineStatus.Completed && view.ExecutionGrantId != Guid.Empty
                && risk.SourceEventId != Guid.Empty && risk.ContinuationRuleSetVersion == 1
                && risk.ProcessingStatus == StrategyActorProcessingStatus.Completed
                && risk.ContinuationDecision == StrategyWorkflowContinuationDecision.Stop;
            if (receipt && view.Outcome == StrategyWorkflowOutcome.Completed
                && risk.ContinuationReasonCodes is ["ES_DAILY.SUBMISSION.Accepted"]) return "Submission accepted";
            if (receipt && view.Outcome == StrategyWorkflowOutcome.NoTrade
                && risk.ContinuationReasonCodes is ["ES_DAILY.SUBMISSION.Refused"]) return "Submission refused";
            if (view.Status == WorkflowStrategyMachineStatus.Completed) return "Submission unconfirmed";
        }
        var outcome = view.Outcome != StrategyWorkflowOutcome.None ? view.Outcome : view.Status switch
        {
            WorkflowStrategyMachineStatus.Failed => StrategyWorkflowOutcome.PipelineFailed,
            WorkflowStrategyMachineStatus.TimedOut => StrategyWorkflowOutcome.TimedOut,
            WorkflowStrategyMachineStatus.Cancelled => StrategyWorkflowOutcome.Cancelled,
            _ => StrategyWorkflowOutcome.None
        };
        return outcome switch
        {
            StrategyWorkflowOutcome.Completed => view.EntryCommit?.Phase switch
            {
                WorkflowEntryCommitPhase.Committed => "Entry committed",
                WorkflowEntryCommitPhase.Approved => "Entry commitment pending",
                WorkflowEntryCommitPhase.OutcomeUnknown => "Entry commitment unconfirmed",
                _ => "Completed (submission unconfirmed)"
            },
            StrategyWorkflowOutcome.NoTrade => "No Trade",
            StrategyWorkflowOutcome.PipelineFailed => "Pipeline Failed",
            StrategyWorkflowOutcome.InvalidResult => "Invalid Result",
            StrategyWorkflowOutcome.TimedOut => "Timed Out",
            StrategyWorkflowOutcome.Cancelled => "Cancelled",
            StrategyWorkflowOutcome.ConsistencyFault => "Consistency Fault",
            _ => "Unknown"
        };
    }
}
