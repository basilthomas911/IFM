namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;

/// <summary>Shared Eastern-time entry horizons. Position continuation and independent exits do not acquire new-entry permission from these windows.</summary>
public static class EsDailyStrategyEntryWindows
{
 public const string PolicyVersion="ES.Daily.EntryWindows.BullFade1330-1500.BearExtension1330-1545.v1";
 public static readonly TimeSpan EvaluationStart=new(9,30,0);
 public static readonly TimeSpan MorningEnd=new(11,0,0);
 public static readonly TimeSpan AfternoonStart=new(13,30,0);
 public static readonly TimeSpan BullFadeEnd=new(15,0,0);
 public static readonly TimeSpan NormalFlatten=new(15,45,0);
 public static EsDailyEnabledStrategies At(TimeSpan time)
  =>time>=EvaluationStart&&time<MorningEnd?EsDailyEnabledStrategies.MorningBull|EsDailyEnabledStrategies.MorningBear:
    time>=AfternoonStart&&time<BullFadeEnd?EsDailyEnabledStrategies.AfternoonBullFade|EsDailyEnabledStrategies.AfternoonBearExtension:
    time>=BullFadeEnd&&time<NormalFlatten?EsDailyEnabledStrategies.AfternoonBearExtension:EsDailyEnabledStrategies.None;
 public static string Describe(EsDailyStrategyCode strategy)=>strategy switch
 {
  EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.MorningBear=>"[09:30, 11:00)",
  EsDailyStrategyCode.AfternoonBullFade=>"[13:30, 15:00)",
  EsDailyStrategyCode.AfternoonBearExtension=>"[13:30, 15:45)",
  _=>throw new ArgumentOutOfRangeException(nameof(strategy))
 };
}
