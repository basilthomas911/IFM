using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class PretradeAdmissionTests
{
 [Theory][InlineData(WorkerEpochEffect.AdmitFrame)][InlineData(WorkerEpochEffect.DispatchEstablished)][InlineData((WorkerEpochEffect)999)]
 public void Entry_order_and_unknown_effects_are_denied(WorkerEpochEffect effect)=>Assert.Throws<InvalidOperationException>(()=>FinancialPretradeAdmission.RequireSetupEffect(effect));
 [Theory][InlineData(WorkerEpochEffect.Startup)][InlineData(WorkerEpochEffect.ReadSource)][InlineData(WorkerEpochEffect.AdvanceClock)][InlineData(WorkerEpochEffect.PrepareHistory)][InlineData(WorkerEpochEffect.PublishReadiness)][InlineData(WorkerEpochEffect.ReconcileAtCut)][InlineData(WorkerEpochEffect.Shutdown)]
 public void Only_explicit_setup_effects_are_allowed(WorkerEpochEffect effect)=>FinancialPretradeAdmission.RequireSetupEffect(effect);
}
