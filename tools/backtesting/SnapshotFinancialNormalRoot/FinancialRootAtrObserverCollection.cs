using SimpleInjector;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Selected ATR projector collection bridge to the existing Microsoft singleton; no replacement observer.</summary>
public static class FinancialRootAtrObserverCollection
{
 public static void Install(Container original,Func<IFuturesAtrSourceObserver> existingObserver)
 {
  ArgumentNullException.ThrowIfNull(original);ArgumentNullException.ThrowIfNull(existingObserver);
  original.Collection.Register<IFuturesAtrSourceObserver>(new[]{Lifestyle.Singleton.CreateRegistration<IFuturesAtrSourceObserver>(existingObserver,original)});
 }
}
