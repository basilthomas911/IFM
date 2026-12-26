using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace Ifm.FinancialPretradeInfrastructure;
public static class FinancialPretradePreparationEffects
{
 public const string CredentialEffectKind="Prepare";
 public static void RequireCredentialPhase(VersionedControlStore store,ControlStoreOwnerLease owner,ControlAttemptAddress originalPrepare)=>new ControllerEffectFence(store,owner).Require(originalPrepare,CredentialEffectKind);
}
