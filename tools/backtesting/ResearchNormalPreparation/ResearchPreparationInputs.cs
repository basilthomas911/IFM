using Ifm.SnapshotPreparedHistoryNormalRoot;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.ResearchNormalPreparation;
public sealed record ResearchPreparationActualResult(NormalPreparedHistorySetupReceipt ActualImport,
 EsDailyAuthorizedSnapshotProjection? ActualProjection,long ActualPreparationNs,bool FinancialReady=false);
public static partial class ResearchPreparationInputs
{
 public static NormalPreparedHistorySetupInput Author(ResearchPreparationRecipe r,ResearchPreparationSubject s,IMarketSessionCalendar calendar)
 {
  Validate(r);if(s.RunId==Guid.Empty||s.ControlGeneration<=0||s.ClockGeneration==Guid.Empty||s.DeclaredNativeEpoch==Guid.Empty)throw new InvalidDataException("PREPARATION.ACTUAL_SUBJECT_REQUIRED");
  return NormalPreparedHistorySetupAuthoring.Author(s.RunId,s.ControlGeneration,s.ClockGeneration,s.DeclaredNativeEpoch,r.ManifestSha256,r.ValueDate,r.Contract,r.AccountAlias,r.PortfolioId,r.FundId,r.Rows,r.StopRiskPolicy,calendar);
 }
 /// <summary>Caller owns started root and held inputs. Nullable actual export remains absence.</summary>
 public static async Task<ResearchPreparationActualResult> RunAsync(PreparedHistoryRootFacade root,ResearchPreparationRecipe r,
  ResearchPreparationSubject s,IMarketSessionCalendar calendar,TimeProvider clock,CancellationToken token)
 {
  var input=Author(r,s,calendar);var now=checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  if(now!=r.PreparationNs)throw new InvalidDataException("PREPARATION.EXACT_DECLARED_CLOCK_REQUIRED");
  var imported=await root.ImportAndPublishAssignedAsync(input,token).ConfigureAwait(false);
  var actual=await root.ExportAssignedSnapshotInputsAsync(r.Contract,r.ValueDate,r.PreparationNs,token).ConfigureAwait(false);
  return new(imported,actual,now);
 }
}
