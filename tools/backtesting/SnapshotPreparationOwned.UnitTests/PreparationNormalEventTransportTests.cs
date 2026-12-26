using Ifm.SnapshotNormalEventTransport;
using Ifm.SnapshotPreparedHistoryNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
public sealed class PreparationNormalEventTransportTests
{
 [Fact]public async Task Actual_normal_Event_consumer_resolves_as_one_genuine_object_without_starting_network()
 {
  var services=new ServiceCollection();services.AddSingleton<ILogger>(NullLogger.Instance);services.AddSingleton<INatsJetStreamConsumerOptions>(new NatsJetStreamConsumerOptions());OwnedNormalEventTransport.Install(services);
  await using var provider=services.BuildServiceProvider();var first=provider.GetRequiredService<IJSActorConsumer>();var second=provider.GetRequiredService<IJSActorConsumer>();Assert.Same(first,second);var actual=Assert.IsType<NatsJetStreamActorConsumer>(first);Assert.False(actual.IsRunning);await actual.StopAsync();Assert.False(actual.IsRunning);
 }
 [Fact]public void Actual_preparation_family_has_no_Event_business_actor_and_requires_real_fanout_owner()
 {Assert.False(OwnedNormalEventTransport.DeclaresEventActors(new PreparedHistoryActorRegistry()));}
 [Fact]public void Actual_financial_Event_actor_family_does_not_require_duplicate_consumer_registration()
 {Assert.True(OwnedNormalEventTransport.DeclaresEventActors(new FinancialEventRegistry()));}
 sealed class FinancialEventRegistry:IActorRegistry
 {public Type[] ActorTypes=>[typeof(IActor<TomasAI.IFM.Domain.BrokerAccount.Event.Actor.BrokerAccountEventActor>)];}
}
