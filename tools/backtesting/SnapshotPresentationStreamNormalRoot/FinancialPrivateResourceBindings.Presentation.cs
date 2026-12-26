using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using Ifm.SnapshotPresentationStreamNormalRoot;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialPrivateResourceBindings
{
 public async Task<PresentationVerifiedSource> CreatePresentationReadOnlySourceAsync(AttemptSupervisor owner,CancellationToken token)
 {
  if(owner.Identity.RunId!=Request.RunId||owner.Identity.Generation!=Request.Generation||owner.Identity.SubmittedRequestSha256!=Request.RequestSha256||owner.Profile.Sha256!=Resources.Sha256)throw new UnauthorizedAccessException("PRESENTATION.STORAGE.EXACT_ORIGINAL_OWNER_REQUIRED");
  var role=new PresentationReadOnlyPostgres(new PostgresEventTransaction(settings,defaultQueryTimeout:new(TimeSpan.FromSeconds(Resources.IoSeconds))));
  var actual=new SnapshotBoundPostgres(role,owner,Request);var identity=await actual.VerifyAsync(token).ConfigureAwait(false);return new(actual,role,identity);
 }
}
public sealed record PresentationVerifiedSource(SnapshotBoundPostgres Actual,PresentationReadOnlyPostgres ReadOnlyRole,SnapshotPostgresIdentity ActualIdentity);
