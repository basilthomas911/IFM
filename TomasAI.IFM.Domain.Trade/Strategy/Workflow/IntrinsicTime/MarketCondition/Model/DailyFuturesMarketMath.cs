namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
/// <summary>Shared v3 quote/metadata arithmetic. Time arguments must use one declared unit.</summary>
public static class DailyFuturesMarketMath
{
 public static bool DataQualityUsable(bool available,bool marketOnly,bool reportsUnhealthy)=>available&&!(marketOnly&&reportsUnhealthy);
 public static bool QuoteValid(decimal bid,decimal ask,decimal tick)=>bid>0&&ask>0&&ask>=bid&&bid%tick==0&&ask%tick==0;
 public static bool MetadataTrustworthy(decimal observed,decimal received,decimal at,decimal skew,long sequence)=>sequence>=0&&observed<=at+skew&&received<=at+skew&&received>=observed-skew;
}
