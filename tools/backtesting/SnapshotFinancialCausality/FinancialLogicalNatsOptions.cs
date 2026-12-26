using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
namespace Ifm.SnapshotFinancialCausality;

/// <summary>Exact logical message origin/causal ownership, with the original independent physical
/// supervision owner. Reusing audit-only physical-clock options would lose source-frame descendants.</summary>
public sealed class FinancialLogicalNatsOptions:INatsProducerOptions,INatsConsumerOptions,INatsJetStreamProducerOptions,INatsJetStreamConsumerOptions,INatsRuntimeBinding
{
 readonly string endpoint;
 public FinancialLogicalNatsOptions(string endpoint,NatsConnectionManager connections,TimeProvider physical,TimeProvider business,
  FinancialCausalWorkRegistry replay,FinancialCausalTransportLimits limits,SupervisionProfile resources,string queue)
  :this(endpoint,connections,physical,business,replay,limits,resources,queue,null){}
 public FinancialLogicalNatsOptions(string endpoint,NatsConnectionManager connections,TimeProvider physical,TimeProvider business,
  FinancialCausalWorkRegistry replay,FinancialCausalTransportLimits limits,SupervisionProfile resources,string queue,RuntimeBindingRequest? ownedEndpoints)
 {
  limits.Validate(resources);
  if(!EndpointAllowed(endpoint,ownedEndpoints,(business as TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)?.RunId)||physical is TomasAI.IFM.Shared.Time.IMessageClockIdentity||business is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity||
   replay is not IReplayClockBinding binding||!ReferenceEquals(binding.BusinessClock,business)||string.IsNullOrWhiteSpace(queue)||queue.Length>128)
   throw new InvalidDataException("NORMAL.SOURCE.EXACT_LOGICAL_TRANSPORT_AND_PHYSICAL_OWNER_REQUIRED");
  this.endpoint=endpoint;ConnectionManager=connections;BusinessClock=business;PhysicalClock=physical;ReplayWork=replay;QueueGroup=queue;
  DispatcherCount=limits.DispatcherCount;DispatcherCapacity=limits.DispatcherCapacity;SubscriptionCapacity=limits.SubscriptionCapacity;
  MaxAckPending=limits.MaxAckPending;MaxMessages=limits.MaxMessages;ThresholdMessages=limits.ThresholdMessages;
 }
 internal static bool EndpointAllowed(string endpoint,RuntimeBindingRequest? request,Guid? businessRun)
 {
  if(request is null)return endpoint==DailyFileReplayEnvironmentProfile.NatsUrl;
  DailyFileReplayEnvironmentProfile.Require(request);
  return endpoint==request.NatsUrl&&businessRun==request.RunId;
 }
 public NatsConnectionManager ConnectionManager{get;}
 public TimeProvider BusinessClock{get;}
 public TimeProvider PhysicalClock{get;}
 public IReplayCausalMessageTracker ReplayWork{get;}
 public string Url{get=>endpoint;set{if(value!=endpoint)throw new InvalidOperationException("NORMAL.SOURCE.ENDPOINT_IMMUTABLE");}}
 public string QueueGroup{get;set;}
 public JsonSerializerOptions JsonSerializerOptions{get;set;}=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
 public string SubjectPrefix{get;set;}=string.Empty;public string StreamName{get;set;}=string.Empty;public string DurableConsumerName{get;set;}=string.Empty;public string FilterSubject{get;set;}=string.Empty;
 public int DispatcherCount{get;set;}public int DispatcherCapacity{get;set;}public int SubscriptionCapacity{get;set;}public int MaxAckPending{get;set;}public int MaxMessages{get;set;}public int ThresholdMessages{get;set;}
 public bool UseOwnedCommandPayloads{get;set;}=true;public bool UseOwnedQueryPayloads{get;set;}=true;public bool UseOwnedRealtimePayloads{get;set;}=true;public bool UseOwnedEventPayloads{get;set;}=true;
 public Dictionary<ActorType,CoreNatsTrafficClass> FireAndForgetTraffic{get;set;}=new(){[ActorType.Command]=CoreNatsTrafficClass.RequestReplyOnly,[ActorType.Query]=CoreNatsTrafficClass.RequestReplyOnly,[ActorType.Function]=CoreNatsTrafficClass.RequestReplyOnly,[ActorType.Notify]=CoreNatsTrafficClass.Optional,[ActorType.Realtime]=CoreNatsTrafficClass.RequiredNonDurable};
}
