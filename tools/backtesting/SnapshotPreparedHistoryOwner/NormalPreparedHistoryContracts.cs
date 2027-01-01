using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace Ifm.SnapshotPreparedHistoryOwner;
public sealed record PreparedHistorySetupRow(DateOnly Date,string Contract,string EntryKey);
public sealed record NormalPreparedHistorySetupInput(int Version,Guid RunId,long ControlGeneration,Guid ClockGeneration,
 string ManifestSha256,DateOnly ValueDate,PreparedHistorySetupRow[] Rows,BeginEsDailyDeploymentCommand DeploymentTemplate);
public sealed record NormalPreparedHistorySetupReceipt(Guid RunId,long ControlGeneration,EsDailyHistoryDefinition ActualHistory,
 EsDailyDeploymentDefinition ActualAssignedDeployment,string ActualOriginalImportedFeaturesSha256,int OriginalCalculations,bool FinancialReady);
/// <summary>Explicit leaf installed in the actual normal root. This gate can only defer activation;
/// it grants no assignment, catalog, financial, source or strategy authority.</summary>
public sealed class PreparedHistoryAssignedOnlyGate(Guid runId):IEsDailyDeploymentActivationGate
{
 public bool DeferActivation(EsDailyDeploymentDefinition current)=>runId!=Guid.Empty&&current.Request.SessionId.ScopeId==runId;
}
/// <summary>Normal history import and deployment commands only. Constructor has no effects.
/// The supervised caller must already own actual PG/NATS and install the declared original input reader.</summary>
