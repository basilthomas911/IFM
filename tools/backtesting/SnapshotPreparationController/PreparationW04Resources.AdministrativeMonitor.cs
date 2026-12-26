using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseControl;
namespace Ifm.SnapshotPreparationController;
public sealed partial class PreparationW04Resources
{
 IControlSupervision? administrativeSupervision;readonly List<PreparationAdministrativeMonitor> administrativeMonitors=[];
 public void BindAdministrativeMonitoring(IControlSupervision supervision){ArgumentNullException.ThrowIfNull(supervision);if(Interlocked.CompareExchange(ref administrativeSupervision,supervision,null)is not null)throw new InvalidOperationException("NORMAL.ADMIN.BUDGET_BINDING_ALREADY_SET");}
 PreparationAdministrativeMonitor BeginAdministrativeMonitoring(ControlAttemptAddress address)
 {
  var source=administrativeSupervision??throw new InvalidDataException("NORMAL.ADMIN.BUDGET_BINDING_REQUIRED");var monitor=PreparationAdministrativeMonitor.Start(source,address,()=>Observe(address,"ResetFresh"));lock(administrativeMonitors){if(administrativeMonitors.Count>=16){monitor.Dispose();throw new InvalidDataException("NORMAL.ADMIN.MONITOR_BOUND");}administrativeMonitors.Add(monitor);}return monitor;
 }
 public object[] AdministrativeMonitoringEvidence{get{lock(administrativeMonitors)return administrativeMonitors.Select(m=>m.Evidence).ToArray();}}
}