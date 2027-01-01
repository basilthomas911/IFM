using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
namespace Ifm.SnapshotFinancialRecoveryComposition;
// Exact authenticated shared manager, finite normal queues; no implicit development connection.
sealed class RecoveryNatsOptions: NatsConsumerOptions,INatsProducerOptions,INatsJetStreamProducerOptions,INatsJetStreamConsumerOptions,INatsRuntimeBinding
{
 public RecoveryNatsOptions(string endpoint,NatsConnectionManager manager,SupervisionProfile resources,TimeProvider businessClock)
 {Url=endpoint;ConnectionManager=manager;BusinessClock=businessClock;DispatcherCount=1;DispatcherCapacity=Math.Min(resources.QueueItems,4096);SubscriptionCapacity=DispatcherCapacity;MaxAckPending=DispatcherCapacity;MaxMessages=1;ThresholdMessages=1;}
 public NatsConnectionManager ConnectionManager{get;}
 public TimeProvider BusinessClock{get;}
 public string QueueGroup{get;set;}="ifm-retained-financial-recovery";
 public string SubjectPrefix{get;set;}="";
 public string StreamName{get;set;}="";
 public string DurableConsumerName{get;set;}="";
 public string FilterSubject{get;set;}="";
 public int MaxAckPending{get;set;}
 public int MaxMessages{get;set;}
 public int ThresholdMessages{get;set;}
 public bool UseOwnedEventPayloads{get;set;}=true;
}
