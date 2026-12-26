using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinancialControlRuleTests
{
 [Theory][InlineData(WorkerEpochEffect.ReadSource,true)][InlineData(WorkerEpochEffect.AdvanceClock,true)][InlineData(WorkerEpochEffect.DispatchEstablished,true)][InlineData(WorkerEpochEffect.ReconcileAtCut,true)][InlineData(WorkerEpochEffect.Shutdown,true)][InlineData(WorkerEpochEffect.AdmitFrame,false)][InlineData(WorkerEpochEffect.PublishReadiness,false)][InlineData(WorkerEpochEffect.Startup,false)][InlineData(WorkerEpochEffect.PrepareHistory,false)]
 public void SealingEntriesPreservesOnlyExistingFinancialExitWork(WorkerEpochEffect effect,bool permitted)
 {Assert.Equal(permitted,FinancialWorkerCommandRules.IsEstablishedExitEffect(effect,true,true));Assert.False(FinancialWorkerCommandRules.IsEstablishedExitEffect(effect,false,true));Assert.False(FinancialWorkerCommandRules.IsEstablishedExitEffect(effect,true,false));}
 [Fact]public void UnknownEffectIsNeverAnEstablishedExitEffect()=>Assert.False(FinancialWorkerCommandRules.IsEstablishedExitEffect((WorkerEpochEffect)999,true,true));
}
