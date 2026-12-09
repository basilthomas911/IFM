using System.Collections.Concurrent;
using MessagePack;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    /// <summary>Explicit controlled transport-loss fixture. All financial, actor and source owners remain real.</summary>
    sealed class OwnershipEnqueueFault
    {
        readonly ConcurrentQueue<byte[]> workflowBodies = new();
        readonly ConcurrentQueue<byte[]> orderBodies = new();
        int released;

        public void Release() => Volatile.Write(ref released, 1);

        public void Configure(IServiceCollection services)
        {
            services.RemoveAll<CanonicalSubscriptionOwnershipBridge>();
            services.AddSingleton(provider =>
            {
                var actual = provider.GetRequiredService<IActorSupervisor>();
                var supervisor = Substitute.For<IActorSupervisor>();
                var producers = new ConcurrentDictionary<ActorMailboxId, IActorProducer>();
                supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(call => producers.GetOrAdd(call.Arg<ActorMailboxId>(), actor =>
                {
                    var real = actual.GetProducer(actor);
                    var proxy = Substitute.For<IActorProducer>();
                    proxy.SendAsync(Arg.Any<ActorSubject>(), Arg.Any<TransferWorkflowSubscriptionOwnershipCommand>(), Arg.Any<IntrinsicTimeStrategyWorkflowEntityId>(), Arg.Any<CancellationToken>())
                        .Returns(call =>
                        {
                            var command = call.Arg<TransferWorkflowSubscriptionOwnershipCommand>();
                            workflowBodies.Enqueue(MessagePackSerializer.Serialize(command));
                            return Volatile.Read(ref released) == 0 ? ValueTask.CompletedTask :
                                real.SendAsync(call.Arg<ActorSubject>(), command, command.EntityId, call.Arg<CancellationToken>());
                        });
                    proxy.SendAsync(Arg.Any<ActorSubject>(), Arg.Any<TransferOrderSubscriptionOwnershipCommand>(), Arg.Any<OrderExecutionId>(), Arg.Any<CancellationToken>())
                        .Returns(call =>
                        {
                            var command = call.Arg<TransferOrderSubscriptionOwnershipCommand>();
                            orderBodies.Enqueue(MessagePackSerializer.Serialize(command));
                            return Volatile.Read(ref released) == 0 ? ValueTask.CompletedTask :
                                real.SendAsync(call.Arg<ActorSubject>(), command, command.EntityId, call.Arg<CancellationToken>());
                        });
                    return proxy;
                }));
                return ActivatorUtilities.CreateInstance<CanonicalSubscriptionOwnershipBridge>(provider, supervisor);
            });
        }

        public void AssertStableRetries()
        {
            Assert.True(workflowBodies.Count >= 2, "Lost original workflow enqueue must be retried from durable source evidence.");
            Assert.True(orderBodies.Count >= 2, "Lost original order enqueue must be retried after actual position close.");
            Assert.All(workflowBodies, bytes => Assert.Equal(workflowBodies.First(), bytes));
            Assert.All(orderBodies, bytes => Assert.Equal(orderBodies.First(), bytes));
        }
    }
}
