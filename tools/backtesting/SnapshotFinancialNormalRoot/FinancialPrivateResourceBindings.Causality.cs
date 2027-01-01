using Ifm.SnapshotFinancialCausality;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Ifm.SnapshotNormalQualification;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialPrivateResourceBindings
{
 internal void InstallFinancialCausality(IServiceCollection services,SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialCausalWorkRegistry causal,NormalAuditTransportLimits limits)
 {
  causal.RequireOriginalOwner(clock,owner);limits.Validate(Resources);services.AddSingleton(causal);
  services.RemoveAll<FinancialLogicalNatsOptions>();services.AddSingleton(p=>new FinancialLogicalNatsOptions(Request.NatsUrl,p.GetRequiredService<NatsConnectionManager>(),owner.PhysicalTime,clock,causal,new(limits.DispatcherCount,limits.DispatcherCapacity,limits.SubscriptionCapacity,limits.MaxAckPending,limits.MaxMessages,limits.ThresholdMessages),Resources,"ifm-financial-causal-"+Request.RunId.ToString("N")+"-"+Request.Generation,Request));
  services.RemoveAll<INatsProducerOptions>();services.AddSingleton<INatsProducerOptions>(p=>p.GetRequiredService<FinancialLogicalNatsOptions>());
  services.RemoveAll<INatsConsumerOptions>();services.AddSingleton<INatsConsumerOptions>(p=>p.GetRequiredService<FinancialLogicalNatsOptions>());
  services.RemoveAll<INatsJetStreamProducerOptions>();services.AddSingleton<INatsJetStreamProducerOptions>(p=>p.GetRequiredService<FinancialLogicalNatsOptions>());
  services.RemoveAll<INatsJetStreamConsumerOptions>();services.AddSingleton<INatsJetStreamConsumerOptions>(p=>p.GetRequiredService<FinancialLogicalNatsOptions>());
  services.RemoveAll<IReplayCausalMessageTracker>();services.AddSingleton<IReplayCausalMessageTracker>(causal);
  services.RemoveAll<IReplayDurableEffectTracker>();services.AddSingleton<IReplayDurableEffectTracker>(causal);
  services.RemoveAll<IReplayDeferredWorkTracker>();services.AddSingleton<IReplayDeferredWorkTracker>(causal);
  services.RemoveAll<IActorMessageOriginScope>();services.AddSingleton<IActorMessageOriginScope>(causal);
  services.RemoveAll<IActorMessageCompletionObserver>();services.AddSingleton<IActorMessageCompletionObserver>(causal);
 }
}
