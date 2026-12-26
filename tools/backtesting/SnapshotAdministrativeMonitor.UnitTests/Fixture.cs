using System.Text.Json.Nodes;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class AdministrativeMonitorTests
{
 sealed class Fixture:IDisposable
 {
  public readonly Guid Operation=Guid.NewGuid(),Run=Guid.NewGuid();public readonly ControlBudget Budget;public readonly ControlAttemptAddress Address;public readonly string Directory=Path.Combine(Path.GetTempPath(),"ifm-admin-observer-"+Guid.NewGuid().ToString("N"));
  public Fixture(){System.IO.Directory.CreateDirectory(Directory);var profile=SupervisionProfile.Read(WorkerV2Files.Read(Path.GetFullPath("../../../../../../.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z/worker/profiles/SnapshotDecision/resources.json",AppContext.BaseDirectory)),"ace75e74821a90dc206993c26c47bf6fe66710dc69928b36a933e5c42d4b143b");var identity=AttemptBudgetIdentity.Create(Operation,new('a',64),DateTimeOffset.UtcNow,profile,TimeProvider.System)with{RunId=Run,Generation=1};Budget=new(new AttemptSupervisor(profile,identity,_=>{},TimeProvider.System),_=>{});Budget.Owner.BeginCleanup();Address=new(Run,1,new('b',64),new('c',64),1,Operation);}
  public CaseOwnedResourceObservationScope Scope(){var p=WorkerV2Files.CurrentProcess();return new(Run,1,[new(p.ProcessId,p.ProcessStartedUtcTicks,p.ExecutablePath,p.ExecutableSha256)],[new(Directory,ResourceDiskKind.Mutable)],0);}
  public void Dispose(){Budget.Dispose();System.IO.Directory.Delete(Directory);}
 }
 sealed class Supervision(Guid expected,ControlBudget? value):IControlSupervision
 {public ControlBudget? FindAdministrativeReset(Guid id)=>id==expected?value:null;public ControlBudget BeginAdministrativeReset(Guid a,string b,Guid c,long d)=>throw new NotSupportedException();public ControlBudget BeginValidation(Guid a,string b,JsonObject c,DateTimeOffset d)=>throw new NotSupportedException();public void BindRun(ControlBudget a,Guid b,long c)=>throw new NotSupportedException();public ControlBudget? Find(Guid a,long b)=>throw new NotSupportedException();}
}