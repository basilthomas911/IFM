using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
internal static class PreparedLogicalPrivateTransport
{
 public static void Install(IServiceCollection services,FinancialPrivateResourceBindings resources,AttemptSupervisor owner,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,NormalAuditTransportLimits transport)
 {
  causal.RequireBinding(clock,barrier);
  services.AddSingleton(p=>new PreparedLogicalNatsOptions(resources.Request.NatsUrl,p.GetRequiredService<NatsConnectionManager>(),owner.PhysicalTime,clock,causal,transport,resources.Resources,"ifm-prepared-"+resources.Request.RunId.ToString("N")+"-"+resources.Request.Generation));
  services.RemoveAll<INatsProducerOptions>();services.AddSingleton<INatsProducerOptions>(p=>p.GetRequiredService<PreparedLogicalNatsOptions>());
  services.RemoveAll<INatsConsumerOptions>();services.AddSingleton<INatsConsumerOptions>(p=>p.GetRequiredService<PreparedLogicalNatsOptions>());
  services.RemoveAll<INatsJetStreamProducerOptions>();services.AddSingleton<INatsJetStreamProducerOptions>(p=>p.GetRequiredService<PreparedLogicalNatsOptions>());
  services.RemoveAll<INatsJetStreamConsumerOptions>();services.AddSingleton<INatsJetStreamConsumerOptions>(p=>p.GetRequiredService<PreparedLogicalNatsOptions>());
  services.RemoveAll<IReplayCausalMessageTracker>();services.AddSingleton<IReplayCausalMessageTracker>(causal);
  services.RemoveAll<IReplayDurableEffectTracker>();services.AddSingleton<IReplayDurableEffectTracker>(causal);
  services.RemoveAll<IReplayDeferredWorkTracker>();services.AddSingleton<IReplayDeferredWorkTracker>(causal);
  services.RemoveAll<IActorMessageOriginScope>();services.AddSingleton<IActorMessageOriginScope>(causal);
  services.RemoveAll<IActorMessageCompletionObserver>();services.AddSingleton<IActorMessageCompletionObserver>(causal);
 }
}
