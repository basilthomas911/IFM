using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ifm.SnapshotNormalQualification;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotFinancialNormalRoot;
public enum PreparedPostgresPoolIdentity{NormalCompiledDefault120=1}
public sealed partial class FinancialPrivateResourceBindings
{
 readonly bool preparedPool;readonly System.Runtime.CompilerServices.ConditionalWeakTable<SnapshotBoundPostgres,AttemptSupervisor> preparedProofs=new();
 public FinancialPrivateResourceBindings(RuntimeBindingRequest request,CaseResourceBackendReceipt provisioning,SupervisionProfile resources,Func<string,string?> privateEnvironment,PreparedPostgresPoolIdentity selected):this(request,provisioning,resources,privateEnvironment)
 {
  if(selected!=PreparedPostgresPoolIdentity.NormalCompiledDefault120||PostgresQueryTimeout.Default.CommandTimeoutSeconds!=120)throw new InvalidDataException("PREPARATION.EXACT_NORMAL_COMPILED_POOL_IDENTITY_REQUIRED");
  var dsn=new NpgsqlConnectionStringBuilder(settings[EventSourceActorDbContext.EventSourceActorDbConnection].ConnectionString){CommandTimeout=120};settings=new ImmutableSettings(ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString));preparedPool=true;
 }
 public async Task<SnapshotBoundPostgres> VerifyPreparedPostgresAsync(AttemptSupervisor owner,CancellationToken token)
 {
  if(!preparedPool||owner.Identity.RunId!=Request.RunId||owner.Identity.Generation!=Request.Generation||owner.Identity.SubmittedRequestSha256!=Request.RequestSha256||owner.Profile.Sha256!=Resources.Sha256)throw new InvalidDataException("PREPARATION.ORIGINAL_CANONICAL_POOL_OWNER_REQUIRED");
  var bound=new SnapshotBoundPostgres(new PostgresEventTransaction(settings,defaultQueryTimeout:PostgresQueryTimeout.Default),owner,Request);await bound.VerifyAsync(token);preparedProofs.Add(bound,owner);return bound;
 }
 internal void InstallPreparedPool(IServiceCollection services,SnapshotBoundPostgres verified,AttemptSupervisor originalOwner)
 {if(!preparedProofs.TryGetValue(verified,out var paired)||!ReferenceEquals(paired,originalOwner))throw new InvalidDataException("PREPARATION.PAIRED_CANONICAL_POOL_REQUIRED");if(!preparedPool)throw new InvalidDataException("PREPARATION.CANONICAL_NORMAL_POOL_REQUIRED");services.RemoveAll<PostgresQueryTimeout>();services.AddSingleton(PostgresQueryTimeout.Default);}
}
