using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeFeedOwner;
public sealed partial class NativeFeedNormalSourceComposition
{
 readonly object apiGate=new();RustMarketDataApi? marketApi;
 /// <summary>Bind the existing normal typed API to the SAME native application and original seed owner
 /// before initialization. This composition retains sole disposal ownership; DI must borrow it.</summary>
 public IMarketDataApi BindReadOnlyHistory(NativeReadOnlySeedHost history)
 {
  ArgumentNullException.ThrowIfNull(history);
  lock(apiGate)
  {
  if(Volatile.Read(ref initialized)!=0||Volatile.Read(ref disposed)!=0||marketApi is not null||
   !ReferenceEquals(((IReplayClockBinding)history).BusinessClock,context.Clock))
   throw new InvalidOperationException("FEED.NORMAL.HISTORY_API_ONE_SHOT_BEFORE_INITIALIZATION");
  return marketApi=new RustMarketDataApi(Application,history,MarketDataRecoveryOwnership.FileReplay);
  }
 }
}
