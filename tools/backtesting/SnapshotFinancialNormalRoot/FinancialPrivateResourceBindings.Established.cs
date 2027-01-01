using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Time;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialPrivateResourceBindings
{
 /// <summary>One actual normal raw source/settings/pool. Paired admission verification cannot be supplied by a caller.</summary>
 public Task<FinancialEstablishedPostgres> CreateEstablishedPostgresAsync(AttemptSupervisor originalOwner,IWorkerEpochProtocol actualControl,TimeProvider actualBusinessClock,CancellationToken token)
 {
  if(originalOwner.Identity.RunId!=Request.RunId||originalOwner.Identity.Generation!=Request.Generation||originalOwner.Identity.SubmittedRequestSha256!=Request.RequestSha256||originalOwner.Profile.Sha256!=Resources.Sha256)
   throw new InvalidDataException("FINANCIAL.ROOT.ORIGINAL_DATABASE_OWNER_REQUIRED");
  if(actualControl is null||!ReferenceEquals(WorkerEpochProtocolScope.Current,actualControl)||actualControl.RunId!=Request.RunId||actualControl.Generation!=Request.Generation||actualBusinessClock is not IMessageFrameClockIdentity identity||identity.RunId!=Request.RunId||identity.Generation is null||identity.Generation==Guid.Empty)
   throw new InvalidDataException("FINANCIAL.ROOT.EXACT_CONTROL_CLOCK_BEFORE_DATABASE_CONSTRUCTION_REQUIRED");
  var actual=new PostgresEventTransaction(settings,timeProvider:actualBusinessClock,defaultQueryTimeout:new PostgresQueryTimeout(TimeSpan.FromSeconds(Resources.IoSeconds)));
  return FinancialEstablishedPostgres.CreateVerifiedAsync(actual,originalOwner,Request,actualControl,actualBusinessClock,token);
 }
 public void Install(IServiceCollection services,FinancialEstablishedPostgres actual,AttemptSupervisor originalOwner,NormalAuditTransportLimits transport)
 {
  ArgumentNullException.ThrowIfNull(actual);actual.RequireOwnerBinding(originalOwner,Request);
  Install(services,actual.AdmissionVerificationSource,originalOwner,transport);
  services.RemoveAll<IPostgresEventTransaction>();services.AddSingleton<IPostgresEventTransaction>(actual);
 }
}
