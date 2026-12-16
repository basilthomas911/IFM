using System.Security.Cryptography;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Reads the actual accepted actor proposal; supplies no replacement trading evidence.</summary>
public static class ReplayMorningBearQualification
{
    public static void ValidateFunding(decimal capital,decimal margin,int contracts,decimal fraction,decimal lossBudget)
    {
        ReplaySingleActorQualification.ValidateFunding(capital,margin,contracts,fraction,lossBudget);
    }

    public static object Capture(EsDailySingleActorEvidence evidence)
    {
        var opening=evidence.Broker.Orders.Single(x=>!x.Request.IsClosing);
        var source=evidence.Sources.Single(x=>x.Transition==EsDailyExecutionTransition.Accepted && x.IntentId==opening.Request.OperationId);
        var reserved=evidence.Sources.Single(x=>x.Transition==EsDailyExecutionTransition.Reserved && x.Proposal?.IntentId==source.IntentId);
        var proposal=reserved.Proposal ?? throw new InvalidDataException("BACKTEST.MORNING_BEAR.PROPOSAL_MISSING");
        var command=MessagePackBinarySerializer.Shared.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput)
            ?? throw new InvalidDataException("BACKTEST.MORNING_BEAR.RISK_INPUT_MISSING");
        var frozen=command.EsDailyStopEvidence ?? throw new InvalidDataException("BACKTEST.MORNING_BEAR.DECISION_MISSING");
        var decision=frozen.Decision;
        if (source.EventId<=0 || proposal.SignedQuantity!=-1 || !decision.Accepted || decision.Policy!=EsDailyPolicyIds.MorningBear
            || decision.TradeDirection!=-1 || decision.Threshold!=15 || decision.EntryFraction!=.5m || decision.TrailDistance!=40
            || decision.MorningBear is not { Policy.IsResearchedPolicy:true,SignalIndicators.Atr14:>=10 }
            || !(decision.DcIndicators.Ema20<decision.DcIndicators.Ema50 && decision.DcIndicators.Ema50<decision.DcIndicators.Ema200)
            || decision.MorningBear.SignalIndicators.BarEndNs>decision.SignalNs
            || decision.MorningBear.SignalIndicators.PublishedNs>decision.SignalNs
            || command.Policy.PerTradeRiskFraction!=.05m || proposal.Requirements.MarginRequirement!=25000
            || proposal.Requirements.LossCharge!=2027)
            throw new InvalidDataException("BACKTEST.MORNING_BEAR.ORIGINAL_ENTRY_NOT_QUALIFIED");
        return new { Version=1,source.EventId,source.IntentId,ProposalEventId=reserved.EventId,
            RiskCalculationInputSha256=Convert.ToHexStringLower(SHA256.HashData(proposal.RiskCalculationInput)),
            FrozenEntryEvidence=frozen,command.Policy,proposal.Requirements,ReadOnly=true };
    }
}
