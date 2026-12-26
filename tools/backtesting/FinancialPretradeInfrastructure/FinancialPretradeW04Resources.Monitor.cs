using Ifm.SnapshotNormalQualification;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed partial class FinancialPretradeW04Resources
{
 public CaseOwnedResourceObservationScope MonitoringScope(ControlAttemptAddress at)
 {
  void Fence(){store.RequireCurrent(lease);var state=store.Read().State.Deserialize<CaseControlState>(TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge.WorkerBridgeFiles.Json);if(state?.Current is not{} current||current.RunId!=at.RunId||current.Generation!=at.Generation)throw new InvalidDataException("NORMAL.OWNER.MONITOR_SUBJECT_CHANGED");}
  Fence();if(receipts.ContainsKey((at.RunId,at.Generation)))return backend.GetOwnedObservationScope(Plan(at),Fence);
  var pg=new CaseOwnedProcessIdentity(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256"));CaseOwnedProcessIdentity[] helpers;lock(infrastructure)helpers=infrastructure.ToArray();
  return new(at.RunId,at.Generation,[pg,..helpers],[new(root,ResourceDiskKind.Staging)],2147483648L,true);
 }
}
