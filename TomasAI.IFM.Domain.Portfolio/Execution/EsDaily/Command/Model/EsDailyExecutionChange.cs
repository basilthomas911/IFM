using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Pure business calculation. A rejection creates no event and changes no state.</summary>
public sealed record EsDailyExecutionChange(bool Accepted, string Reason,
    EsDailyExecutionTransition Transition, EsDailyExecutionHold? Hold = null,
    EsDailyExecutionGrant? Grant = null, EsDailyExposureEvidence? Exposure = null,
    Guid IntentId = default, long BrokerOwnerEpoch = 0, string BrokerOrderId = "",
    EsDailyExecutionProposal? Proposal = null, EsDailySubmissionRecoveryEvidence? Recovery = null, long PreparedRevision = -1,
    EsDailyStandingGrantRetiredEvent? Retirement = null);
