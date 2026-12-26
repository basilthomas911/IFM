using Ifm.SnapshotFinancialCausality;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialCausalAuditRegistration
{
 internal static void Install(IServiceCollection services,SnapshotRuntimeProfileBinding profile,SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialCausalWorkRegistry messages)
 {
  var a=profile.Manifest.Audit??throw new InvalidDataException("FINANCIAL.AUDIT.EXACT_PUBLISHED_ROLE_LIMITS_REQUIRED");
  var options=new EsDailyAuditSinkOptions(a.MaximumItems,a.MaximumBytes,a.MaximumEvaluations,a.MaximumTrackingBytes,a.MaximumDiagnostics,TimeSpan.FromMilliseconds(a.AppendTimeoutMilliseconds),TimeSpan.FromMilliseconds(a.AppendJoinTimeoutMilliseconds),TimeSpan.FromMilliseconds(a.ShutdownTimeoutMilliseconds));options.Validate();
  services.AddSingleton(p=>new FinancialCausalAuditSink(messages,clock,owner,options,p.GetRequiredService<EsDailyCanonicalLimits>(),profile.Manifest.Selection.MaximumGroups,a.MaximumEvaluations,(source,token)=>throw new InvalidOperationException("FINANCIAL.AUDIT.INDEPENDENT_PERMIT_NOT_BOUND")));
  services.RemoveAll<IEsDailySnapshotDecisionSink>();services.AddSingleton<IEsDailySnapshotDecisionSink>(p=>p.GetRequiredService<FinancialCausalAuditSink>());
 }
}
