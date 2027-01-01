using System.Collections.Immutable;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public static class EsDailyRuntimeRoster
{
 public static ImmutableArray<EsDailyStrategyCode> Strategies {get;}=[EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear,EsDailyStrategyCode.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension];
 public static ImmutableArray<EsDailyOperator> Operators {get;}=[EsDailyOperator.RegimeDiscovery,EsDailyOperator.MarketCondition,EsDailyOperator.TradeSelection,EsDailyOperator.OrderComposition,EsDailyOperator.RiskManagement];
}
