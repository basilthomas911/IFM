using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class NormalAuditAsyncCleanupTests
{
 static AttemptSupervisor Owner(){var p=NormalTransportGuardTests.Resources();var time=TimeProvider.System;return new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),time.GetUtcNow(),p,time),_=>{},time);}
 static IntrinsicTimeStrategyWorkflowEventProjector ActualProjector()
 {
  var context=Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();context.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
  return new(context,Substitute.For<IWorkflowRiskProjection>(),Substitute.For<ICommittedCompositionSubscriptionProjector>());
 }
 [Fact] public async Task ActualAsyncOnlyProjectorIsResolvedAndDisposedByItsRealSimpleInjectorOwner()
 {
  using var owner=Owner();var container=new Container();container.Options.EnableAutoVerification=false;container.RegisterSingleton(ActualProjector);var actual=container.GetInstance<IntrinsicTimeStrategyWorkflowEventProjector>();
  Assert.IsAssignableFrom<IAsyncDisposable>(actual);Assert.False((object)actual is IDisposable);
  Assert.Null(await NormalAuditAsyncCleanup.CompleteAsync(owner,null,container));Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
 sealed class CleanupFault:IAsyncDisposable{public bool Called;public ValueTask DisposeAsync(){Called=true;return ValueTask.FromException(new InvalidOperationException("controlled cleanup fault"));}}
 sealed class CleanupPass:IAsyncDisposable{public bool Called;public ValueTask DisposeAsync(){Called=true;return ValueTask.CompletedTask;}}
 [Fact] public async Task PrimaryFailureSurvivesCleanupFailureAndLaterResourcesAreStillDisposed()
 {
  using var owner=Owner();var fail=new CleanupFault();var next=new CleanupPass();var result=await NormalAuditAsyncCleanup.CompleteAsync(owner,"controlled original failure",fail,next);Assert.StartsWith("controlled original failure",result);Assert.Contains("controlled cleanup fault",result);Assert.True(fail.Called);Assert.True(next.Called);Assert.True(await owner.JoinAsync());Assert.False(NormalAuditInvocationRunner.CleanTermination(owner.Snapshot(),true));
 }
}
