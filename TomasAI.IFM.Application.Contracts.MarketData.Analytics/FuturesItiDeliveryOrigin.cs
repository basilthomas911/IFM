namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared;
/// <summary>Delivery permission, separate from immutable raw-input identity and business time.</summary>
public enum FuturesItiDeliveryOrigin { Unknown, LiveIntake, CaseFeedIntake, OperationalRecovery }
public static class FuturesItiDeliveryProvenance
{
 public static FuturesItiDeliveryOrigin ForIntake(object? businessClock)=>businessClock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity frame
  ?frame.RunId is { } run&&run!=Guid.Empty&&frame.Generation is { } generation&&generation!=Guid.Empty&&frame.ReplayFrameId is { } id&&id!=Guid.Empty?FuturesItiDeliveryOrigin.CaseFeedIntake:FuturesItiDeliveryOrigin.Unknown
  :businessClock is TomasAI.IFM.Shared.Time.IMessageClockIdentity {RunId:not null}?FuturesItiDeliveryOrigin.Unknown:FuturesItiDeliveryOrigin.LiveIntake;
}
