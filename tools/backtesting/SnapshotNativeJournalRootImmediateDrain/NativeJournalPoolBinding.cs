using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Storage;
using System.Runtime.CompilerServices;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>One exact finite normal runtime pool, including the normal actor's internally
/// constructed aggregate-checkpoint transaction (which uses the existing normal default timeout).</summary>
public static class NativeJournalPoolBinding
{
 sealed record VerifiedPool(NormalAuditPrivateBindings Resources,AttemptSupervisor OriginalOwner);
 static readonly ConditionalWeakTable<SnapshotBoundPostgres,VerifiedPool> Proofs=new();
 public static IDbConnectionSettings CreateSettings(NormalAuditPrivateBindings resources)
 {
  var r=resources.Request;var p=resources.Provisioning;var target=r.Validate();
  if(r.RunId!=p.Claim.RunId||r.Generation!=p.Claim.Generation||r.RequestSha256!=p.Claim.SubmittedRequestSha256||target.PostgresDatabase!=p.PostgresDatabase||target.RuntimePrincipal!=p.RuntimePrincipal||resources.Resources.DatabaseConnections!=4||resources.Resources.IoSeconds!=60||resources.Resources.TotalSeconds!=240||resources.Resources.CleanupReserveSeconds!=60||resources.Resources.CleanupSeconds!=40||PostgresQueryTimeout.Default.CommandTimeoutSeconds!=120)throw new InvalidDataException("NATIVE.JOURNAL.EXACT_FOUR_POOL_WITHIN_ORIGINAL_IO_REQUIRED");
  var dsn=new NpgsqlConnectionStringBuilder{Host=r.PostgresHost,Port=r.PostgresPort,Database=target.PostgresDatabase,Pooling=true,MinPoolSize=0,MaxPoolSize=4,Timeout=Math.Min(resources.Resources.IoSeconds,30),CommandTimeout=PostgresQueryTimeout.Default.CommandTimeoutSeconds,ApplicationName="IFM.NormalAudit."+r.RunId.ToString("N")};
  return new ReadonlySettings(ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString));
 }
 public static async Task<SnapshotBoundPostgres> VerifyOwnedPostgresAsync(NormalAuditPrivateBindings resources,AttemptSupervisor owner,CancellationToken token)
 {
  owner.RequireAdmission();
  if(owner.Identity.RunId!=resources.Request.RunId||owner.Identity.Generation!=resources.Request.Generation||owner.Identity.SubmittedRequestSha256!=resources.Request.RequestSha256||owner.Profile.Sha256!=resources.Resources.Sha256)throw new InvalidDataException("NATIVE.JOURNAL.EXACT_ORIGINAL_POSTGRES_OWNER_REQUIRED");
  var normal=new PostgresEventTransaction(CreateSettings(resources),defaultQueryTimeout:PostgresQueryTimeout.Default);
  var verified=new SnapshotBoundPostgres(normal,owner,resources.Request);await verified.VerifyAsync(token).ConfigureAwait(false);Proofs.Add(verified,new(resources,owner));return verified;
 }
 public static void RequirePairedProof(SnapshotBoundPostgres verified,NormalAuditPrivateBindings resources,AttemptSupervisor owner)
 {if(!Proofs.TryGetValue(verified,out var p)||!ReferenceEquals(p.Resources,resources)||!ReferenceEquals(p.OriginalOwner,owner))throw new InvalidDataException("NATIVE.JOURNAL.PAIRED_COMMON_POOL_VERIFICATION_REQUIRED");}
 public static void Install(IServiceCollection services,NormalAuditPrivateBindings resources)
 {
  services.RemoveAll<IDbConnectionSettings>();services.AddSingleton(CreateSettings(resources));
  services.RemoveAll<PostgresQueryTimeout>();services.AddSingleton(PostgresQueryTimeout.Default);
 }
 sealed class ReadonlySettings(IDbConnectionSettings actual):IDbConnectionSettings
 {public IDbConnectionSetting this[string name]=>actual[name];public int Count=>actual.Count;public IDbConnectionSettings Add(string name,string connection,string provider)=>throw new InvalidOperationException("NATIVE.JOURNAL.IMMUTABLE_COMMON_POOL_SETTINGS");}
}
