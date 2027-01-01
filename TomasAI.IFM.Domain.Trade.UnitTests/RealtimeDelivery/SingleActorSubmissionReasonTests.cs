using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.TestSupport;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class SingleActorSubmissionReasonTests
{
    [Fact]
    public void Persisted_generic_risk_sentence_cannot_override_original_submission_evidence_in_grid()
    {
        var original = WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative: true).State;
        var receipt = Guid.NewGuid();
        var view = original with { Status = WorkflowStrategyMachineStatus.Completed, ExecutionGrantId = Guid.NewGuid(), Outcome = StrategyWorkflowOutcome.Completed,
            RiskManagement = original.RiskManagement with { ProcessingStatus = StrategyActorProcessingStatus.Completed,
                ContinuationRuleSetId = "EsDailySubmission", ContinuationRuleSetVersion = 1, ContinuationDecision = StrategyWorkflowContinuationDecision.Stop,
                ContinuationReasonCodes = ["ES_DAILY.SUBMISSION.Accepted"], SourceEventId = receipt,
                ReasonSentence = "Risk Management accepted the evidence." } };
        var row = IntrinsicTimeStrategyUpdatesGridRow.FromView(view);
        Assert.Contains("accepted the order submission", row.Stages[4].ReasonSentence);
        Assert.Contains(receipt.ToString("D"), row.Stages[4].ReasonSentence);
        Assert.Equal("Submission accepted", row.EndState);
        Assert.Equal("Risk Management accepted the evidence.", view.RiskManagement.ReasonSentence);
    }
    [Theory]
    [InlineData("Accepted", StrategyWorkflowOutcome.Completed, "accepted the order submission")]
    [InlineData("Refused", StrategyWorkflowOutcome.NoTrade, "refused the order submission")]
    [InlineData("Unresolved", StrategyWorkflowOutcome.NoTrade, "outcome for")]
    public void Receipt_outcomes_have_distinct_common_descriptions(string outcome, StrategyWorkflowOutcome workflowOutcome, string expected)
    {
        var original = WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative: true).State;
        var receipt = Guid.NewGuid();
        var view = original with { Status = WorkflowStrategyMachineStatus.Completed, ExecutionGrantId = Guid.NewGuid(), Outcome = workflowOutcome,
            RiskManagement = original.RiskManagement with { ProcessingStatus = StrategyActorProcessingStatus.Completed,
                ContinuationRuleSetId = "EsDailySubmission", ContinuationRuleSetVersion = 1, ContinuationDecision = StrategyWorkflowContinuationDecision.Stop,
                ContinuationReasonCodes = ["ES_DAILY.SUBMISSION." + outcome], SourceEventId = receipt } };
        var description = StrategyWorkflowStageReasons.Record(view).RiskManagement.ReasonSentence;
        Assert.Contains(expected, description);
        Assert.Contains(receipt.ToString("D"), description);
        Assert.DoesNotContain("accepted the evidence", description);
        if (outcome == "Accepted") Assert.Contains("Fill confirmation is separate", description);
        else Assert.DoesNotContain("accepted the order submission", description);
        Assert.Equal(view.Outcome, StrategyWorkflowStageReasons.Record(view).Outcome);
        Assert.Equal(outcome switch { "Accepted" => "Submission accepted", "Refused" => "Submission refused", _ => "Submission unconfirmed" },
            StrategyWorkflowEndState.Describe(view));
    }

    [Theory]
    [InlineData("receipt")][InlineData("grant")][InlineData("version")][InlineData("outcome")][InlineData("continuation")][InlineData("workflow-status")]
    public void Incomplete_or_inconsistent_evidence_never_claims_submission_acceptance(string fault)
    {
        var original = WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative: true).State;
        var view = original with { Status = fault == "workflow-status" ? WorkflowStrategyMachineStatus.Started : WorkflowStrategyMachineStatus.Completed,
            ExecutionGrantId = fault == "grant" ? Guid.Empty : Guid.NewGuid(),
            Outcome = fault == "outcome" ? StrategyWorkflowOutcome.NoTrade : StrategyWorkflowOutcome.Completed,
            RiskManagement = original.RiskManagement with { ProcessingStatus = StrategyActorProcessingStatus.Completed,
                ContinuationRuleSetId = "EsDailySubmission", ContinuationRuleSetVersion = fault == "version" ? 2 : 1,
                ContinuationDecision = fault == "continuation" ? StrategyWorkflowContinuationDecision.Proceed : StrategyWorkflowContinuationDecision.Stop,
                ContinuationReasonCodes = ["ES_DAILY.SUBMISSION.Accepted"], SourceEventId = fault == "receipt" ? Guid.Empty : Guid.NewGuid() } };
        var description = StrategyWorkflowStageReasons.Record(view).RiskManagement.ReasonSentence;
        Assert.Contains("unconfirmed", description);
        Assert.DoesNotContain("accepted the order submission", description);
        Assert.Equal(fault == "workflow-status" ? "In Progress" : "Submission unconfirmed", StrategyWorkflowEndState.Describe(view));
    }
    [Fact]
    public void Workflow_completion_without_an_original_receipt_is_not_displayed_as_an_accepted_order()
    {
        var view = WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative: true).State with
        { Status = WorkflowStrategyMachineStatus.Completed, Outcome = StrategyWorkflowOutcome.Completed };
        Assert.Equal("Completed (submission unconfirmed)", StrategyWorkflowEndState.Describe(view));
        var row = IntrinsicTimeStrategyUpdatesGridRow.FromView(view);
        var restored = MessagePack.MessagePackSerializer.Deserialize<IntrinsicTimeStrategyUpdatesGridRow>(MessagePack.MessagePackSerializer.Serialize(row));
        Assert.Equal(row.EndState, restored.EndState);
    }
}
