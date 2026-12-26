using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace Ifm.ResearchNormalPreparation;
public sealed record PreparationFilePin(string Path,long Bytes,string Sha256);
public sealed record ResearchPreparationSubject(Guid RunId,long ControlGeneration,Guid ClockGeneration,Guid DeclaredNativeEpoch);
/// <summary>Data/provenance only; no publication, assignment, readiness or effect authority.</summary>
public sealed record ResearchPreparationRecipe(int Version,string Scope,DateOnly ValueDate,string Contract,
 string ManifestSha256,PreparationFilePin OriginalManifest,PreparationFilePin Fixture,PreparationFilePin Binding,
 PreparationFilePin ReadonlySourceRecipe,PreparationFilePin PreparedRootQualification,
 PreparedHistorySetupRow[] Rows,string AccountAlias,int PortfolioId,int FundId,
 EsDailyStopRiskPolicy StopRiskPolicy,long PreparationNs,string PreparationClockPolicy,
 string InstrumentCoverage,PreparationFilePin? OriginalDefinition,PreparationFilePin? PreparedDefinition);
