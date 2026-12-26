using Ifm.SnapshotFinancialComposition;
using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 readonly object nativeLifetimeGate=new();Task<FinancialNativeEstablishedLifetime>? nativeLifetimeAttachment;Ifm.SnapshotFinancialComposition.FinancialNativeSourceOwners? nativeLifetimeSource;
 /// <summary>After actual startup/ACK/protection and control BusinessAdmissionEstablished, before entry seal.
 /// Returns only the actual retained native exit task. This never starts a native child or grants trade permission.</summary>
 public async Task<FinancialNativeEstablishedLifetime> AttachActualNativeSourceLifetimeAsync(BacktestingFileReplayProcess actual,
  FinancialNativeSourceOwners source,FinancialProtectionNativeRecipe selected,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  source.RequireActualClock(clock);source.RequireActualNativeOwner(actual);
  if(establishedPostgres is null||paper?.Ready!=true||!monitorStarted||actors?.IsReady!=true||orderObservations is null||accountObservations?.IsHealthy!=true||selected.Subject!=invocation.Subject||source.ObservedEpoch.HasUnconfirmedFrame||!source.ObservedEpoch.Acknowledged.Any(x=>x.OriginalAssociations.Length>0))
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_STARTED_OWNERS_REQUIRED_BEFORE_NATIVE_LIFETIME_BINDING");
  lock(nativeLifetimeGate)
  {
   if(nativeLifetimeAttachment is not null)throw new InvalidOperationException("FINANCIAL.ROOT.NATIVE_LIFETIME_ONE_SHOT");
   nativeLifetimeSource=source;nativeLifetimeAttachment=FinancialNativeEstablishedLifetime.AttachAsync(actual,source,selected,owner,establishedPostgres,originalResourceRequest,token);
  }
  return await nativeLifetimeAttachment.ConfigureAwait(false);
 }
}
