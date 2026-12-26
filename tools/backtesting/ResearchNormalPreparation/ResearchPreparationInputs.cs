using Ifm.SnapshotPreparedHistoryNormalRoot;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.ResearchNormalPreparation;
public sealed record ResearchPreparationActualResult(NormalPreparedHistorySetupReceipt ActualImport,
 EsDailyAuthorizedSnapshotProjection? ActualProjection,long ActualPreparationNs,bool FinancialReady=false);
public static class ResearchPreparationInputs
{
 public const string Nov3Research="Research.Nov3.Causal132.v1",Nov4Application="Application.Nov4.Original133.v1";
 public const string PriorSignalClock="SourceSignalCreatedMinusOneSecond.Ceil100ns.v1";
 public static long PreparationBeforeSignal(long ns)=>ns>1_000_000_000?checked(((ns-1_000_000_000+99)/100)*100):throw new InvalidDataException("PREPARATION.SIGNAL_CLOCK_REQUIRED");
 public static void Validate(ResearchPreparationRecipe r)
 {
  if(r.Version!=1||r.Contract!="ES20261218"||r.ManifestSha256.Length!=64||!r.ManifestSha256.All(char.IsAsciiHexDigitLower)||r.PreparationNs<=0||r.PreparationNs%100!=0||r.PreparationClockPolicy!=PriorSignalClock||r.PortfolioId<=0||r.FundId<=0||string.IsNullOrWhiteSpace(r.AccountAlias))throw new InvalidDataException("PREPARATION.EXPLICIT_RECIPE_REQUIRED");
  if(!((r.Scope==Nov3Research&&r.ValueDate==new DateOnly(2026,11,3)&&r.Rows.Length==132&&r.InstrumentCoverage=="Absent.HistoricalNov3")||(r.Scope==Nov4Application&&r.ValueDate==new DateOnly(2026,11,4)&&r.Rows.Length==133&&r.InstrumentCoverage=="HeldOriginalNov4.RequiresNormalImport"&&r.OriginalDefinition is not null&&r.PreparedDefinition is not null)))throw new InvalidDataException("PREPARATION.DATE_AND_SOURCE_SCOPE_REQUIRED");
  if(r.Rows.Any(x=>x.Date>=r.ValueDate||string.IsNullOrWhiteSpace(x.EntryKey)||string.IsNullOrWhiteSpace(x.Contract))||r.Rows.Select(x=>x.EntryKey).Distinct().Count()!=r.Rows.Length||r.Rows.Select(x=>x.Date).Distinct().Count()!=r.Rows.Length)throw new InvalidDataException("PREPARATION.COMPLETED_PRIOR_ONLY");
  foreach(var p in new[]{r.OriginalManifest,r.Fixture,r.Binding,r.ReadonlySourceRecipe,r.PreparedRootQualification,r.OriginalDefinition,r.PreparedDefinition}.OfType<PreparationFilePin>())if(!Path.IsPathFullyQualified(p.Path)||p.Bytes is <1 or >100_000_000||p.Sha256.Length!=64||!p.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("PREPARATION.FILE_PIN_REQUIRED");
  r.StopRiskPolicy.Validate();
 }
 public static IReadOnlyDictionary<string,string?> Configuration(ResearchPreparationRecipe r)
 {
  Validate(r);return new Dictionary<string,string?>{
   ["AppSettings:IntrinsicTimeStrategyWorkflow:FundId"]=r.FundId.ToString(System.Globalization.CultureInfo.InvariantCulture),
   ["AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId"]=r.PortfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture),
   ["TradeBroker:Emulator:AccountAlias"]=r.AccountAlias,["AppSettings:Fmp:Enabled"]="false",
   [TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile};
 }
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
