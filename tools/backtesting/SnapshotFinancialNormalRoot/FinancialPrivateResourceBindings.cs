using System.Text.Json;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NATS.Client.Core;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.Storage;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Closed W04 private-resource binding. Construction neither connects nor provisions resources.
/// This checks existing owning receipts; it cannot grant financial execution permission.</summary>
public sealed partial class FinancialPrivateResourceBindings
{
 readonly string natsPassword;readonly IDbConnectionSettings settings;
 public RuntimeBindingRequest Request{get;}public CaseResourceBackendReceipt Provisioning{get;}
 public SupervisionProfile Resources{get;}
 public FinancialPrivateResourceBindings(RuntimeBindingRequest request,CaseResourceBackendReceipt provisioning,
  SupervisionProfile resources,Func<string,string?> privateEnvironment)
 {
  resources.Validate();var target=DailyFileReplayEnvironmentProfile.Require(request);var claim=provisioning.Claim;
  if(privateEnvironment("DOTNET_ENVIRONMENT")!="Backtesting"||privateEnvironment("ASPNETCORE_ENVIRONMENT")!="Backtesting"||
   provisioning.Version!=2||claim.Version!=2||claim.RunId!=request.RunId||claim.Generation!=request.Generation||
   claim.SubmittedRequestSha256!=request.RequestSha256||claim.InfrastructureInstance!=request.InfrastructureInstance||
   claim.NamespaceKey!=target.NamespaceKey||claim.PostgresDatabase!=target.PostgresDatabase||claim.RuntimePrincipal!=target.RuntimePrincipal||
   claim.NatsAccount!=target.NatsAccount||claim.MutableDirectory!=target.MutableDirectory||provisioning.PostgresDatabase!=target.PostgresDatabase||
   provisioning.RuntimePrincipal!=target.RuntimePrincipal||provisioning.NatsAccount!=target.NatsAccount||
   provisioning.NatsProcessIdentity is not{ProcessId:>0,StartedUtcTicks:>0} nats||string.IsNullOrWhiteSpace(nats.ServerId))
   throw new InvalidDataException("FINANCIAL.ROOT.EXACT_W04_PRIVATE_RESOURCE_BINDINGS_REQUIRED");
  string Secret(string name)
  {
   var raw=privateEnvironment(name);if(raw is null||raw.Length>4096)throw new InvalidDataException("FINANCIAL.ROOT.PRIVATE_CREDENTIAL_REQUIRED");
   using var doc=JsonDocument.Parse(raw);var fields=doc.RootElement.EnumerateObject().ToArray();
   if(fields.Length!=2||fields.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=2||doc.RootElement.GetProperty("userid").GetString()!=target.RuntimePrincipal)
    throw new InvalidDataException("FINANCIAL.ROOT.PRIVATE_PRINCIPAL_MISMATCH");
   var secret=doc.RootElement.GetProperty("password").GetString();if(secret is not{Length:64}||!secret.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("FINANCIAL.ROOT.PRIVATE_CREDENTIAL_SHAPE");return secret;
  }
  var postgres=Secret("POSTGRES_BACKTEST_KEY");natsPassword=Secret("NATS_FINANCIAL_OWNED_KEY");
  if(postgres==natsPassword)throw new InvalidDataException("FINANCIAL.ROOT.DISTINCT_CREDENTIAL_ROLES_REQUIRED");
  var dsn=new NpgsqlConnectionStringBuilder{Host=request.PostgresHost,Port=request.PostgresPort,Database=target.PostgresDatabase,Pooling=true,MinPoolSize=0,MaxPoolSize=resources.DatabaseConnections,Timeout=Math.Min(resources.IoSeconds,30),CommandTimeout=resources.IoSeconds,MaxAutoPrepare=16,AutoPrepareMinUsages=2,ApplicationName="IFM.SnapshotFinancial."+request.RunId.ToString("N")};
  // Normal repositories obtain their actual BACKTEST credentials through the existing credential resolver.
  // Retain no plaintext password in the portable connection settings.
  settings=new ImmutableSettings(ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString));Request=request;Provisioning=provisioning;Resources=resources;
 }
 public void Install(IServiceCollection services,SnapshotBoundPostgres postgres,AttemptSupervisor owner,NormalAuditTransportLimits transport)
 {
  var target=Request.Validate();var claim=Provisioning.Claim;
  if(owner.Identity.RunId!=Request.RunId||owner.Identity.Generation!=Request.Generation||owner.Profile.Sha256!=Resources.Sha256||
   owner.Identity.SubmittedRequestSha256!=Request.RequestSha256||postgres.VerifiedIdentity is not{} verified||postgres.RunId!=Request.RunId||
   postgres.Generation!=Request.Generation||verified.Database!=target.PostgresDatabase||verified.Principal!=target.RuntimePrincipal)
   throw new InvalidDataException("FINANCIAL.ROOT.VERIFIED_ORIGINAL_POSTGRES_OWNER_REQUIRED");
  transport.Validate(Resources);
  NatsAuditSocketProfile.Configure(Provisioning.NatsProcessIdentity!.ServerId,target.RuntimePrincipal,target.NatsAccount,"_INBOX.IFM_FINANCIAL."+Request.RunId.ToString("N")+"."+Request.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture),Request);
  NatsAuditSocketProfile.ConfigureFirstReadFaultObserver(Request,fault=>TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.WriteImmutable(Path.Combine(target.MutableDirectory,"nats-socket-first-read-fault.json"),new{Contract="FinancialNatsSocketFirstReadFault.v1",Request.RunId,Request.Generation,ObservedAtUtc=owner.PhysicalTime.GetUtcNow(),Fault=fault}));
  services.RemoveAll<IDbConnectionSettings>();services.AddSingleton(settings);services.RemoveAll<IPostgresEventTransaction>();services.AddSingleton<IPostgresEventTransaction>(postgres);
  services.RemoveAll<PostgresQueryTimeout>();services.AddSingleton(new PostgresQueryTimeout(TimeSpan.FromSeconds(Resources.IoSeconds)));
  services.RemoveAll<NatsConnectionManager>();services.AddSingleton(_=>new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=claim.RuntimePrincipal,Password=natsPassword}));
  services.AddSingleton(p=>new NormalAuditNatsOptions(Request.NatsUrl,p.GetRequiredService<NatsConnectionManager>(),owner.PhysicalTime,transport,Resources){QueueGroup="ifm-snapshot-financial-"+Request.RunId.ToString("N")+"-"+Request.Generation});
  services.RemoveAll<INatsProducerOptions>();services.RemoveAll<INatsConsumerOptions>();services.RemoveAll<INatsJetStreamProducerOptions>();services.RemoveAll<INatsJetStreamConsumerOptions>();
  services.AddSingleton<INatsProducerOptions>(p=>p.GetRequiredService<NormalAuditNatsOptions>());services.AddSingleton<INatsConsumerOptions>(p=>p.GetRequiredService<NormalAuditNatsOptions>());
  services.AddSingleton<INatsJetStreamProducerOptions>(p=>p.GetRequiredService<NormalAuditNatsOptions>());services.AddSingleton<INatsJetStreamConsumerOptions>(p=>p.GetRequiredService<NormalAuditNatsOptions>());
 }
 public override string ToString()=>"Owned snapshot financial resources (credentials redacted)";
 sealed class ImmutableSettings(IDbConnectionSettings source):IDbConnectionSettings
 {public IDbConnectionSetting this[string name]=>source[name];public int Count=>source.Count;public IDbConnectionSettings Add(string n,string c,string p)=>throw new InvalidOperationException("FINANCIAL.ROOT.SETTINGS_IMMUTABLE");}
}
