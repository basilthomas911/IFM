using System.Text;
using Ifm.ResearchNormalPreparation;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotPreparationController;
public sealed partial class PreparationW04Resources
{
 int metadataReads;
 public Task<PreparationAdministrativeObservation> InspectAsync(ControlAttemptAddress at,string effect,ResearchPreparationRecipe expected,EsDailyCanonicalLimits limits,CancellationToken token,WorkerProcessIdentity? actualJoinedChild=null)
 {
  var plan=Plan(at);using var scope=Enter(plan,effect);var receipt=receipts[(at.RunId,at.Generation)];
  PreparationAdministrativeObserver observer;
  if(Interlocked.Increment(ref metadataReads)>3)throw new InvalidDataException("PREPARATION.OBSERVER.ORIGINAL_READ_LIMIT");
  {
    var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);RequireAccess("owned-file",secret,"Read");
    var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database=plan.Validate().PostgresDatabase,Username=Text("Administrator"),Password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128)),Pooling=false,Timeout=Math.Min(30,component.Binding.Resources.IoSeconds),CommandTimeout=component.Binding.Resources.IoSeconds};
    observer=new(admin.ConnectionString,Text("Administrator"),Text("PostgresSystemIdentifier"),plan,receipt,(administrativeSupervision??throw new InvalidDataException("PREPARATION.ORIGINAL_SUPERVISION_REQUIRED")).Find(at.RunId,at.Generation)!.Owner,sessions[(at.RunId,at.Generation)],()=>new ControllerEffectFence(store,lease).Require(at,effect));
  }
  return actualJoinedChild is null ? observer.InspectAsync(at.RunId,at.Generation,component.Preparation.InputRecipe.Sha256,token) : observer.InspectAfterJoinedAsync(actualJoinedChild,at.RunId,at.Generation,component.Preparation.InputRecipe.Sha256,token);
 }
}
public static class PreparationFreshBaseline
{public static void Require(PreparationAdministrativeObservation value){if(!value.Complete||value.HasFinancialEffects||value.TotalRows!=0||value.Events.Length!=0)throw new InvalidDataException("PREPARATION.FRESH_EMPTY_BUSINESS_STATE_REQUIRED");}}
