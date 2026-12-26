using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotControllerProbe;
/// <summary>Resolve only an existing exact owner. Ordinary effect IDs are not administrative-reset identities.</summary>
internal static class ControllerBudgetOwners
{
 public static AttemptSupervisor Resolve(SnapshotControlSupervision budgets,ControlAttemptAddress address)
 {
  ArgumentNullException.ThrowIfNull(budgets);ArgumentNullException.ThrowIfNull(address);
  if(address.EffectOperationId is{} operation&&budgets.FindAdministrativeReset(operation) is{} reset){
   if(reset.Identity.StartOperationId!=operation||reset.Identity.RunId!=address.RunId||reset.Identity.Generation!=address.Generation)
    throw new InvalidDataException("SNAPSHOT.CONTROLLER.ADMIN_BUDGET_SUBJECT_MISMATCH");
   return reset.Owner;
  }
  var original=budgets.Find(address.RunId,address.Generation)??throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_BUDGET_NOT_REGISTERED");
  if(original.Identity.RunId!=address.RunId||original.Identity.Generation!=address.Generation||original.Identity.SubmittedRequestSha256!=address.SubmittedRequestSha256)
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_BUDGET_SUBJECT_MISMATCH");
  return original.Owner;
 }
}
