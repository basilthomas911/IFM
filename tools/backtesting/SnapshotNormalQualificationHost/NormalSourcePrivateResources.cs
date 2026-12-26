using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNormalQualification;

public sealed record NormalSourceResourceInspection(Guid RunId,long Generation,string Database,string Principal,
 int NatsProcessId,long NatsStartedUtcTicks,string NatsServerId,string NormalEnvironment);

/// <summary>Reuses the genuine normal W04 resource adapter. No credentials are returned, no connection
/// is opened, no actor starts, and no role/financial permission is inferred from construction.</summary>
public static class NormalSourcePrivateResources
{
 public static NormalSourceResourceInspection Install(IServiceCollection services,NormalAuditPrivateBindings bindings,
  NormalAuditTransportLimits transport,SnapshotBoundPostgres verifiedPostgres,string normalEnvironment,TimeProvider physicalTime,TimeProvider businessClock,IReplayCausalMessageTracker causal)
 {
  var r=bindings.Request;var p=bindings.Provisioning;
  if(bindings.NormalEnvironment!=normalEnvironment||verifiedPostgres.VerifiedIdentity is not{} verified||
   verifiedPostgres.RunId!=r.RunId||verifiedPostgres.Generation!=r.Generation||verified.Database!=p.PostgresDatabase||verified.Principal!=p.RuntimePrincipal||
   p.NatsProcessIdentity is not{ProcessId:>0,StartedUtcTicks:>0} nats||string.IsNullOrWhiteSpace(nats.ServerId))
   throw new InvalidDataException("NORMAL.SOURCE.VERIFIED_OWNED_RESOURCE_SCOPE_REQUIRED");
  transport.Validate(bindings.Resources);
  services.RemoveAll<IDbConnectionSettings>();services.AddSingleton(bindings.Settings);
  services.RemoveAll<IPostgresEventTransaction>();services.AddSingleton<IPostgresEventTransaction>(verifiedPostgres);
  services.RemoveAll<PostgresQueryTimeout>();services.AddSingleton(new PostgresQueryTimeout(TimeSpan.FromSeconds(bindings.Resources.IoSeconds)));
  services.RemoveAll<NatsConnectionManager>();services.AddSingleton(_=>bindings.CreateConnectionManager());
  services.RemoveAll<NormalSourceNatsOptions>();services.AddSingleton(p=>new NormalSourceNatsOptions(r.NatsUrl,p.GetRequiredService<NatsConnectionManager>(),physicalTime,businessClock,causal,transport,bindings.Resources,"ifm-normal-source-"+r.RunId.ToString("N")+"-"+r.Generation));
  services.RemoveAll<INatsProducerOptions>();services.RemoveAll<INatsConsumerOptions>();
  services.RemoveAll<INatsJetStreamProducerOptions>();services.RemoveAll<INatsJetStreamConsumerOptions>();
  services.AddSingleton<INatsProducerOptions>(p=>p.GetRequiredService<NormalSourceNatsOptions>());
  services.AddSingleton<INatsConsumerOptions>(p=>p.GetRequiredService<NormalSourceNatsOptions>());
  services.AddSingleton<INatsJetStreamProducerOptions>(p=>p.GetRequiredService<NormalSourceNatsOptions>());
  services.AddSingleton<INatsJetStreamConsumerOptions>(p=>p.GetRequiredService<NormalSourceNatsOptions>());
  return new(r.RunId,r.Generation,p.PostgresDatabase,p.RuntimePrincipal,nats.ProcessId,nats.StartedUtcTicks,nats.ServerId,normalEnvironment);
 }
}
