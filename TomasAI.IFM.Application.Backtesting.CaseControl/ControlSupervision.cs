using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.CaseControl;

/// <summary>Backend-selected physical budget; submitted data never chooses a new deadline.</summary>
public interface IControlSupervision
{
 ControlBudget BeginValidation(Guid operationId,string submittedSha256,JsonObject input,DateTimeOffset validationEntryUtc);
 void BindRun(ControlBudget budget,Guid runId,long generation);
 ControlBudget? Find(Guid runId,long generation);
 ControlBudget BeginAdministrativeReset(Guid operationId,string mutationSha256,Guid runId,long generation);
 ControlBudget? FindAdministrativeReset(Guid operationId);
}
public sealed class ControlBudget(AttemptSupervisor supervisor,Action<SupervisionSnapshot> retain):IDisposable
{
 readonly object validationGate=new();Task<QualifiedControlCase>? validation;
 public AttemptSupervisor Owner{get;}=supervisor;
 public AttemptBudgetIdentity Identity=>Owner.Identity;
 public void Bind(Guid run,long generation)=>Owner.BindRun(run,generation);
 public SupervisionSnapshot Snapshot()=>Owner.Snapshot();
 public Task<QualifiedControlCase> ValidateOnce(Func<CancellationToken,Task<QualifiedControlCase>> validate)
 {lock(validationGate){if(validation is not null)return validation;Owner.RequireAdmission();validation=Task.Run(()=>validate(Owner.AdmissionToken),CancellationToken.None);Owner.TrackEstablishedEffect(validation);return validation;}}
 readonly List<IDisposable> monitors=[];
 public void RegisterMonitor(IDisposable monitor){lock(validationGate){if(monitors.Count>=16)throw new SupervisionException("SUPERVISION.MONITOR_BOUND");monitors.Add(monitor);}}
 public void StopMonitors(){lock(validationGate){foreach(var monitor in monitors)monitor.Dispose();monitors.Clear();}}
 public void Retain()=>retain(Snapshot());
 public void Dispose(){try{StopMonitors();Retain();}finally{Owner.Dispose();}}
}
