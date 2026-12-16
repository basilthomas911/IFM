using System.Security.Cryptography;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Checks the committed original afternoon proposal after the actual full lifecycle.</summary>
public static class ReplayAfternoonQualification
{
    public static object Capture(string name,EsDailySingleActorEvidence evidence)
    {
        var opening=evidence.Broker.Orders.Single(x=>!x.Request.IsClosing);
        var source=evidence.Sources.Single(x=>x.Transition==EsDailyExecutionTransition.Accepted && x.IntentId==opening.Request.OperationId);
        var reserved=evidence.Sources.Single(x=>x.Transition==EsDailyExecutionTransition.Reserved && x.Proposal?.IntentId==source.IntentId);
        var proposal=reserved.Proposal!;
        var command=MessagePackBinarySerializer.Shared.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput)
            ?? throw new InvalidDataException("BACKTEST.AFTERNOON.ORIGINAL_RISK_INPUT_MISSING");
        var frozen=command.EsDailyStopEvidence ?? throw new InvalidDataException("BACKTEST.AFTERNOON.ORIGINAL_DECISION_MISSING");
        var d=frozen.Decision;var bullish=d.Policy==EsDailyPolicyIds.BullFade;
        var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var signal=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UnixEpoch.AddTicks(d.SignalNs/100),eastern);
        var dc=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UnixEpoch.AddTicks(d.DcNs/100),eastern);
        if(ReplaySingleActorQualification.RequiresQualifiedPressure(name) && (!d.Pressure.Qualified || !d.Pressure.HistoryQualified
            || d.Pressure.CoverageSeconds<1800 || d.Pressure.MaximumSourceNs>d.SignalNs
            || d.Pressure.Activity is not {} activity || !double.IsFinite(activity) || activity<1
            || !double.IsFinite(d.Pressure.Efficiency) || d.Pressure.GapVolumeShare is not <=.05
            || d.Pressure.FailureSeverity is not {} severity || !double.IsFinite(severity)
            || d.Reason.StartsWith("BaselineFallback",StringComparison.Ordinal)
            || (bullish ? d.Reason!="BaselineOutsideFailureState" : d.Reason!="BaselinePressureCompatible")))
            throw new InvalidDataException("BACKTEST.AFTERNOON.FULL_PRESSURE_HISTORY_NOT_QUALIFIED");
        if(!ReplaySingleActorQualification.IsAfternoon(name) || source.EventId<=reserved.EventId || reserved.EventId<=0
            || d.Policy!=ReplaySingleActorQualification.ExpectedPolicy(name) || !d.Accepted || proposal.SignedQuantity!=-1 || d.TradeDirection!=-1
            || d.WaveDirection!=(bullish?1:-1) || d.SignalOrdinal<=d.DcOrdinal || d.SignalNs<=d.DcNs
            || signal.TimeOfDay<TimeSpan.FromMinutes(810) || signal.TimeOfDay>=TimeSpan.FromMinutes(bullish?900:945)
            || dc.Date!=signal.Date || dc.TimeOfDay<TimeSpan.FromMinutes(570) || dc>signal
            || d.DcIndicators.BarEndNs>d.DcNs || d.DcIndicators.PublishedNs>d.DcNs
            || (bullish ? !(d.DcIndicators.Ema20>d.DcIndicators.Ema50 && d.DcIndicators.Ema50>d.DcIndicators.Ema200)
                || d.SignalTarget!=(d.DcPrice+d.SignalPrice)/2 || d.Threshold!=10
                : !(d.DcIndicators.Ema20<d.DcIndicators.Ema50 && d.DcIndicators.Ema50<d.DcIndicators.Ema200)
                || d.Threshold!=15 || d.SignalTarget is not null)
            || d.TrailDistance!=(bullish?10:15) || command.Policy.PerTradeRiskFraction!=.05m
            || proposal.Requirements.MarginRequirement!=25000 || proposal.Requirements.LossCharge!=(bullish?527:777))
            throw new InvalidDataException("BACKTEST.AFTERNOON.ORIGINAL_ENTRY_NOT_QUALIFIED");
        return new { Version=1,Case=name,RequiresQualifiedPressure=ReplaySingleActorQualification.RequiresQualifiedPressure(name),source.EventId,source.IntentId,ProposalEventId=reserved.EventId,
            RiskCalculationInputSha256=Convert.ToHexStringLower(SHA256.HashData(proposal.RiskCalculationInput)),
            FrozenEntryEvidence=frozen,command.Policy,proposal.Requirements,ReadOnly=true };
    }
}
