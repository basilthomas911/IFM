using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 sealed record DetailProperty(string Name,string Value);
 sealed record DetailNode(string Id,string Label,DetailProperty[] Properties,DetailNode[] Children);
 static DetailNode[] DetailsRoots(EsDailyStrategySnapshot snapshot,DisplayRow row)
 {
  var id=snapshot.Identity.SnapshotId;var trigger=snapshot.Trigger.Value;var cut=snapshot.ObservationCut.Value;var indicators=snapshot.DcIndicators.Status==EsDailyFieldStatus.Present?snapshot.DcIndicators.Value:null;
  var currentIndicators=snapshot.Market.Status==EsDailyFieldStatus.Present&&snapshot.Market.Value?.CurrentIndicators.Status==EsDailyFieldStatus.Present?snapshot.Market.Value.CurrentIndicators.Value:null;
  var wave=snapshot.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>snapshot.MorningBull.Value?.Wave,EsDailyStrategyCode.MorningBear=>snapshot.MorningBear.Value?.Wave,EsDailyStrategyCode.AfternoonBullFade=>snapshot.AfternoonBullFade.Value?.Wave,_=>snapshot.AfternoonBearExtension.Value?.Wave};
  string Text(EsDailyField<string>? field)=>field is{Status:EsDailyFieldStatus.Present,Value:not null}?field.Value:"Not captured";
  string Numeric(EsDailyField<EsDailyNumber>? field)=>field is{Status:EsDailyFieldStatus.Present,Value:{ExactText:not null}}?field.Value.ExactText:Number(field)?.ToString("G17",System.Globalization.CultureInfo.InvariantCulture)??"Not captured";
  string Time(EsDailyField<EsDailyNumber>? field)=>Utc(field)??"Not captured";
  var kind=Text(trigger?.PublicationKind);var iti=kind is "FuturesItiSignalGeneratedCompleteEvent" or "Prepared.ExistingAsymmetricIti.v1";
  string[] paths=["regime-discovery","market-condition","trade-selection","order-composition","risk-management"];
  string[] titles=["Regime Discovery","Market Condition","Trade Selection","Order Composition","Risk Management"];
  return [new(id+"/workflow","Workflow",[new("Strategy",snapshot.Identity.StrategyCode.ToString()),new("Contract",Text(snapshot.InstrumentSession.Value?.Contract)),new("Timeframe",snapshot.Identity.Horizon),new("Evaluation Id",snapshot.Identity.EvaluationId),new("Snapshot Id",id),new("Trigger Id",snapshot.Identity.OriginalTriggerId.ToString("D")),new("Generated UTC",row.TimeUtc??"Not captured"),new("End State",TerminalLabel(row.TerminalState)),new("Explanation",row.TerminalExplanation)],[]),
   new(id+"/signal",iti?"ITI Signal":"Strategy Event",[new("Publication Kind",kind),new("Mode",Text(trigger?.Mode)),new("Trend",Text(trigger?.Trend)),new("Price",Numeric(trigger?.Price)),new("Generated UTC",Time(cut?.GeneratedNs)),new("Source Event UTC",Time(cut?.ExchangeEventNs)),new("Source Ordinal",Numeric(cut?.SourceOrdinal)),new("Current 5-minute ATR14",Numeric(currentIndicators?.Atr14)),new("Current ATR Cohort",Text(currentIndicators?.CohortId)),new("Current ATR Bar End UTC",Time(currentIndicators?.BarEndNs)),new("Current ATR Available UTC",Time(currentIndicators?.AvailableNs)),new("DC 5-minute ATR14",Numeric(indicators?.Atr14)),new("ATR Cohort",Text(indicators?.CohortId)),new("ATR Interval Nanoseconds",Numeric(indicators?.IntervalNs)),new("ATR Bar End UTC",Time(indicators?.BarEndNs)),new("ATR Available UTC",Time(indicators?.AvailableNs)),new("Locked Entry Threshold",Numeric(wave is{Status:EsDailyFieldStatus.Present}?wave.Value?.LockedThreshold:null)),new("Locked Threshold Rule",snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull?"max(DC 5-minute ATR14, 10 points), locked at native DC":"Captured native DC threshold; no rule inferred"),new("Locked Threshold Ticks",wave is{Status:EsDailyFieldStatus.Present}&&Number(wave.Value?.LockedThreshold) is{} threshold&&Number(snapshot.InstrumentSession.Value?.TickSize) is{} tick&&tick>0?(threshold/tick).ToString("G17",System.Globalization.CultureInfo.InvariantCulture):"Not captured")],[]),
   new(id+"/pipeline","Workflow Pipeline",[],VisibleOperators(row.Operators).Select((stage,index)=>new DetailNode(id+"/pipeline/"+paths[index],titles[index],[new("Execution Status",stage.ExecutionStatus),new("Decision",stage.BusinessDecision??"Not captured"),new("Reason Code",stage.ReasonCode),new("Explanation",stage.Explanation)],[])).ToArray())];
 }
}
