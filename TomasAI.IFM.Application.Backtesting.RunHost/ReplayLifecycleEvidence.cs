using System.Security.Cryptography;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Reads original actor facts against authored expectations; case names never select trading behavior.</summary>
public static class ReplayLifecycleEvidence
{
    public static object Capture(HarnessCase authored, EsDailySingleActorEvidence evidence)
    {
        HarnessCaseReader.Validate(authored);
        var opening = evidence.Broker.Orders.Single(x => !x.Request.IsClosing);
        var accepted = evidence.Sources.Single(x => x.Transition == EsDailyExecutionTransition.Accepted
            && x.IntentId == opening.Request.OperationId);
        var reserved = evidence.Sources.Single(x => x.Transition == EsDailyExecutionTransition.Reserved
            && x.Proposal?.IntentId == accepted.IntentId);
        var proposal = reserved.Proposal ?? throw new InvalidDataException("HARNESS.LIFECYCLE.PROPOSAL_MISSING");
        var command = MessagePackBinarySerializer.Shared.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput)
            ?? throw new InvalidDataException("HARNESS.LIFECYCLE.RISK_INPUT_MISSING");
        var frozen = command.EsDailyStopEvidence ?? throw new InvalidDataException("HARNESS.LIFECYCLE.DECISION_MISSING");
        var decision = frozen.Decision;
        if (reserved.EventId <= 0 || accepted.EventId <= reserved.EventId || !decision.Accepted
            || decision.Policy != authored.Lifecycle.StrategyPolicy || proposal.SignedQuantity != authored.Lifecycle.SignedQuantity
            || decision.TradeDirection != Math.Sign(authored.Lifecycle.SignedQuantity)
            || command.Policy.PerTradeRiskFraction != authored.Funding.PerTradeRiskFraction
            || proposal.Requirements.MarginRequirement != authored.Funding.ExchangeMarginPerContractUsd * Math.Abs(authored.Lifecycle.SignedQuantity)
            || decision.DcIndicators.BarEndNs > decision.DcNs || decision.DcIndicators.PublishedNs > decision.DcNs)
            throw new InvalidDataException("HARNESS.LIFECYCLE.ORIGINAL_ENTRY_MISMATCH");
        if (authored.Lifecycle.RequireQualifiedPressure && (!decision.Pressure.Qualified || !decision.Pressure.HistoryQualified
            || decision.Pressure.MaximumSourceNs > decision.SignalNs || decision.Pressure.CoverageSeconds <= 0))
            throw new InvalidDataException("HARNESS.LIFECYCLE.PRESSURE_NOT_QUALIFIED");
        return new { Version = 1, CaseId = authored.Id, CaseSha256 = HarnessCaseReader.Fingerprint(authored),
            accepted.EventId, accepted.IntentId, ProposalEventId = reserved.EventId,
            RiskCalculationInputSha256 = Convert.ToHexStringLower(SHA256.HashData(proposal.RiskCalculationInput)),
            FrozenEntryEvidence = frozen, command.Policy, proposal.Requirements, ReadOnly = true };
    }
}
