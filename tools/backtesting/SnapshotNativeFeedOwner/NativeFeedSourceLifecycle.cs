using Ifm.SnapshotNativeFeedDriver;
namespace Ifm.SnapshotNativeFeedOwner;
/// <summary>Closed normal source family, awaited after genuine quiet initialization and before business
/// input admission. Implementations must retain their own late work and use the original physical owner.</summary>
public interface INativeFeedSourceLifecycle:IAsyncDisposable
{Task InitializeSourcesAsync(NativeFeedPreparationReceipt originalPrimer,CancellationToken token);}

public sealed partial class NativeFeedNormalSourceComposition
{
 INativeFeedSourceLifecycle? sourceLifecycle;Task? pendingSourceInitialization;
 public void BindSourceLifecycle(INativeFeedSourceLifecycle source)
 {lock(apiGate){if(initialized!=0||disposed!=0||sourceLifecycle is not null)throw new InvalidOperationException("FEED.NORMAL.SOURCE_LIFECYCLE_ONE_SHOT_BEFORE_INITIALIZATION");sourceLifecycle=source??throw new ArgumentNullException(nameof(source));}}
 public Task InitializeSourceOwnersAsync(NativeFeedPreparationReceipt originalPrimer,CancellationToken token)
 {
  lock(apiGate)
  {
   if(initialized!=1||disposed!=0||pendingSourceInitialization is not null)throw new InvalidOperationException("FEED.NORMAL.SOURCE_OWNER_INITIALIZATION_PHASE");
   return pendingSourceInitialization=sourceLifecycle?.InitializeSourcesAsync(originalPrimer,token)??Task.CompletedTask;
  }
 }
 async ValueTask StopSourceOwnersAsync()
 {if(sourceLifecycle is{} lifecycle)await lifecycle.DisposeAsync().ConfigureAwait(false);}
}
