namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Versioned names of the actual Observe BullNative(ATR floor10) and BearNative(fixed15) branches. Not a contract-symbol alias.</summary>
public static class EsDailyNativeClockIdentity
{
 public const string Version="ES.Daily.NativeClockBranches.v1";
 public const string Bull=nameof(EsDailyHistoryClock.Bull);
 public const string Bear=nameof(EsDailyHistoryClock.Bear);
 public const string SessionIdentityVersion="ES.Daily.SessionFromCommittedCompletion.v1";
 public static string FromHistoryClock(EsDailyHistoryClock clock)=>clock switch{EsDailyHistoryClock.Bull=>Bull,EsDailyHistoryClock.Bear=>Bear,_=>throw new ArgumentOutOfRangeException(nameof(clock))};
}
