using System.Text.Json;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
/// <summary>Readonly presentation borrows the existing private connection and finite transport
/// limits, while all message origins use the SAME recorded run clock. Physical watchdogs stay original.</summary>
internal sealed class PresentationRecordedNatsOptions:INatsProducerOptions,INatsConsumerOptions,INatsJetStreamProducerOptions,INatsJetStreamConsumerOptions,INatsRuntimeBinding
{
 readonly NormalAuditNatsOptions original;
 public PresentationRecordedNatsOptions(NormalAuditNatsOptions original,ReplayTimeProvider clock,AttemptSupervisor owner)
 {
  if(clock.Identity.RunId!=owner.Identity.RunId||clock.Identity.Generation!=owner.Identity.Generation||
   !ReferenceEquals(original.BusinessClock,owner.PhysicalTime)||original.Url!="nats://127.0.0.1:14222")
   throw new InvalidDataException("PRESENTATION.STREAM.EXACT_PRIVATE_TRANSPORT_CLOCK_OWNER_REQUIRED");
  this.original=original;BusinessClock=clock;PhysicalClock=owner.PhysicalTime;
 }
 public TimeProvider BusinessClock{get;}public TimeProvider PhysicalClock{get;}
 public NatsConnectionManager ConnectionManager=>original.ConnectionManager;
 public string Url{get=>original.Url;set=>original.Url=value;}
 public string QueueGroup{get=>original.QueueGroup;set=>original.QueueGroup=value;}
 public JsonSerializerOptions JsonSerializerOptions{get=>original.JsonSerializerOptions;set=>original.JsonSerializerOptions=value;}
 public string SubjectPrefix{get=>original.SubjectPrefix;set=>original.SubjectPrefix=value;}
 public string StreamName{get=>original.StreamName;set=>original.StreamName=value;}
 public string DurableConsumerName{get=>original.DurableConsumerName;set=>original.DurableConsumerName=value;}
 public string FilterSubject{get=>original.FilterSubject;set=>original.FilterSubject=value;}
 public int DispatcherCount{get=>original.DispatcherCount;set=>original.DispatcherCount=value;}
 public int DispatcherCapacity{get=>original.DispatcherCapacity;set=>original.DispatcherCapacity=value;}
 public int SubscriptionCapacity{get=>original.SubscriptionCapacity;set=>original.SubscriptionCapacity=value;}
 public int MaxAckPending{get=>original.MaxAckPending;set=>original.MaxAckPending=value;}
 public int MaxMessages{get=>original.MaxMessages;set=>original.MaxMessages=value;}
 public int ThresholdMessages{get=>original.ThresholdMessages;set=>original.ThresholdMessages=value;}
 public bool UseOwnedCommandPayloads{get=>original.UseOwnedCommandPayloads;set=>original.UseOwnedCommandPayloads=value;}
 public bool UseOwnedQueryPayloads{get=>original.UseOwnedQueryPayloads;set=>original.UseOwnedQueryPayloads=value;}
 public bool UseOwnedRealtimePayloads{get=>original.UseOwnedRealtimePayloads;set=>original.UseOwnedRealtimePayloads=value;}
 public bool UseOwnedEventPayloads{get=>original.UseOwnedEventPayloads;set=>original.UseOwnedEventPayloads=value;}
 public Dictionary<ActorType,CoreNatsTrafficClass> FireAndForgetTraffic{get=>original.FireAndForgetTraffic;set=>original.FireAndForgetTraffic=value;}
 internal static void Install(IServiceCollection services,ReplayTimeProvider clock,AttemptSupervisor owner)
 {
  services.AddSingleton(p=>new PresentationRecordedNatsOptions(p.GetRequiredService<NormalAuditNatsOptions>(),clock,owner));
  services.RemoveAll<INatsProducerOptions>();services.AddSingleton<INatsProducerOptions>(p=>p.GetRequiredService<PresentationRecordedNatsOptions>());
  services.RemoveAll<INatsConsumerOptions>();services.AddSingleton<INatsConsumerOptions>(p=>p.GetRequiredService<PresentationRecordedNatsOptions>());
  services.RemoveAll<INatsJetStreamProducerOptions>();services.AddSingleton<INatsJetStreamProducerOptions>(p=>p.GetRequiredService<PresentationRecordedNatsOptions>());
  services.RemoveAll<INatsJetStreamConsumerOptions>();services.AddSingleton<INatsJetStreamConsumerOptions>(p=>p.GetRequiredService<PresentationRecordedNatsOptions>());
 }
}
