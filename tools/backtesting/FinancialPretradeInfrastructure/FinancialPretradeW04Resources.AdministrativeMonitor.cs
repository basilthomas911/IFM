using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseControl;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed partial class FinancialPretradeW04Resources
{
 IControlSupervision? administrativeSupervision;readonly List<FinancialPretradeAdministrativeMonitor> administrativeMonitors=[];
 public void BindAdministrativeMonitoring(IControlSupervision supervision){ArgumentNullException.ThrowIfNull(supervision);if(Interlocked.CompareExchange(ref administrativeSupervision,supervision,null)is not null)throw new InvalidOperationException("NORMAL.ADMIN.BUDGET_BINDING_ALREADY_SET");}
 FinancialPretradeAdministrativeMonitor BeginAdministrativeMonitoring(ControlAttemptAddress address)
 {
  var source=administrativeSupervision??throw new InvalidDataException("NORMAL.ADMIN.BUDGET_BINDING_REQUIRED");var monitor=FinancialPretradeAdministrativeMonitor.Start(source,address,()=>Observe(address,"ResetFresh"));lock(administrativeMonitors){if(administrativeMonitors.Count>=16){monitor.Dispose();throw new InvalidDataException("NORMAL.ADMIN.MONITOR_BOUND");}administrativeMonitors.Add(monitor);}return monitor;
 }
 public object[] AdministrativeMonitoringEvidence{get{lock(administrativeMonitors)return administrativeMonitors.Select(m=>m.Evidence).ToArray();}}
}