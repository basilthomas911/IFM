using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotPreflightArtifacts(WorkerPinnedFile Case,WorkerPinnedFile Profile,WorkerPinnedFile EffectPolicy,WorkerPinnedFile Clock,WorkerPinnedFile Package,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] System.Collections.Immutable.ImmutableArray<WorkerPinnedFile> SourceArtifacts=default);
/// <summary>Actual CaseController preflight seam. Backend selects frozen artifacts; authored data never chooses executables.</summary>
public sealed class SnapshotCasePreflight(Func<JsonObject,CancellationToken,Task<SnapshotPreflightArtifacts>> select,EsDailyCanonicalLimits limits):ICaseControlPreflight
{
 public async Task<QualifiedControlCase> VerifyAsync(JsonObject submittedInputs,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();var artifacts=await select((JsonObject)submittedInputs.DeepClone(),token);token.ThrowIfCancellationRequested();var identity=SnapshotArtifactAdmission.ValidateAndIdentify(artifacts);
  var json=EsDailySnapshotJson.CreateOptions();var value=JsonSerializer.Deserialize<EsDailySnapshotCase>(WorkerV2Files.Read(artifacts.Case.Path),json)??throw new InvalidDataException("SNAPSHOT.PREFLIGHT.CASE_NULL");
  var policy=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(artifacts.EffectPolicy.Path),json)??throw new InvalidDataException("SNAPSHOT.PREFLIGHT.POLICY_NULL");
  var binding=SnapshotRuntimeProfiles.Resolve(artifacts.Profile,value.Profile,policy,limits);SnapshotRuntimeProfiles.RequireRuntimeReadiness(binding);
  if(binding.Manifest.Recipe.RequiresNativeMarketData||binding.Manifest.Recipe.RequiresNats)throw new NotSupportedException("SNAPSHOT.PREFLIGHT.FEED_DRIVER_NOT_QUALIFIED");
  using var package=new SnapshotConsumedPackage(artifacts.Package,binding.Manifest.ProfileId,"BootstrapReady");
  _=SnapshotProfileEffects.Resolve(value.Profile,value.EffectPolicy,binding.Manifest.EffectPolicySha256,limits);
  var mapping=JsonSerializer.Deserialize<EsDailyClockMapping>(WorkerV2Files.Read(artifacts.Clock.Path),json)??throw new InvalidDataException("SNAPSHOT.PREFLIGHT.CLOCK_NULL");if(mapping!=value.Clock)throw new InvalidDataException("SNAPSHOT.PREFLIGHT.CLOCK_CONFLICT");var clock=SnapshotRuntimeProfiles.BindClock(binding,mapping);
  if(value.Schema.Name!="EsDailySnapshotCase"||value.Schema.Major!=1||value.Scenario.IsDefaultOrEmpty||value.Scenario.Length>binding.Manifest.Selection.MaximumGroups||value.Snapshots.Length>binding.Manifest.Selection.MaximumGroups*4||artifacts.Case.Bytes>binding.Manifest.TransportLimits!.MaximumCaseBytes)throw new InvalidDataException("SNAPSHOT.PREFLIGHT.CASE_BOUNDS_OR_SCHEMA");
  var ordered=value.Scenario.OrderBy(x=>Number(x.EventNs,"ns")).ThenBy(x=>x.Priority).ThenBy(x=>Number(x.SourceSequence,"ordinal")).ThenBy(x=>x.ItemId,StringComparer.Ordinal).ToArray();DateTimeOffset? start=null;long sequence=0;
  foreach(var item in ordered){token.ThrowIfCancellationRequested();EsDailyStrategySnapshot[] peers;if(value.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison&&item.Kind=="EvaluateSnapshotGroup"&&item.Input is EsDailyCanonicalValue.String group&&item.ReleaseAfterBarrier is null)peers=value.Snapshots.Where(s=>s.Identity.GroupId==group.Value).ToArray();else if(item.Kind==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research.EsDailyHistoricalScenarioCodec.ScenarioKind)peers=SnapshotHistoricalGroupBinding.Resolve(value,binding,item,reference=>{var pins=artifacts.SourceArtifacts.IsDefault?[]:artifacts.SourceArtifacts.Where(p=>p.Sha256==reference.ContentSha256).ToArray();if(pins.Length!=1)throw new InvalidDataException("SNAPSHOT.PREFLIGHT.EXACT_SOURCE_ARTIFACT_REQUIRED");return WorkerV2Files.Read(pins[0].Path,1048576);},limits).Snapshots.ToArray();else throw new NotSupportedException("SNAPSHOT.PREFLIGHT.EFFECT_BARRIER_OR_ITEM_NOT_QUALIFIED");if(peers.Length!=4||!peers.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order()))throw new InvalidDataException("SNAPSHOT.PREFLIGHT.GROUP_ROSTER");foreach(var peer in peers)_=SnapshotSuppliedCommandEncoding.Encode(peer,value.Clock,item.ItemId,limits);clock.Advance(Number(item.EventNs,"ns"),++sequence);start??=clock.GetUtcNow();}
  return new(artifacts.Case.Sha256,identity,start!.Value,clock.GetUtcNow().AddTicks(1));
 }
 static long Number(EsDailyNumber value,string unit)=>value.NumericType==EsDailyNumericType.Int64&&value.Unit==unit&&long.TryParse(value.ExactText,System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out var n)?n:throw new InvalidDataException("SNAPSHOT.PREFLIGHT.NUMERIC_UNIT");
}
