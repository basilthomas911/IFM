using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotHistoricalResolvedGroup(EsDailyHistoricalSnapshotGroup Input,EsDailyHistoricalProducerManifest Producer,
 ImmutableArray<EsDailyStrategySnapshot> Snapshots,bool ObservedMarketAndFinancialParityQualified=false);
/// <summary>Technical immutable artifact binding only. Actual worker owns profile admission, held files and PostgreSQL audit.</summary>
public static class SnapshotHistoricalGroupBinding
{
 public static SnapshotHistoricalResolvedGroup Resolve(EsDailySnapshotCase value,SnapshotRuntimeProfileBinding binding,
  EsDailyScenarioOrder item,Func<EsDailyManifestReference,ReadOnlyMemory<byte>> readOwnedArtifact,EsDailyCanonicalLimits limits)
 {
  if(value.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison||binding.Manifest.Profile!=value.Profile||binding.Capability.AllowFinancialCommit||!binding.Capability.AllowStrategyAudit
   ||!binding.Manifest.Recipe.RequiresPostgres||binding.Manifest.Recipe.RequiresNativeMarketData||binding.Manifest.Recipe.RequiresNats||binding.Manifest.Recipe.BrokerRoute!="NonExecuting")throw new InvalidDataException("RESEARCH.SCENARIO.OWNED_NONFINANCIAL_PROFILE_REQUIRED");
  if(item.Kind!=EsDailyHistoricalScenarioCodec.ScenarioKind||item.ReleaseAfterBarrier is not null)throw new InvalidDataException("RESEARCH.SCENARIO.UNSUPPORTED_KIND_OR_BARRIER");
  var input=EsDailyHistoricalScenarioCodec.Read(item.Input);var references=value.CausalSourceManifests.Where(r=>r.Kind==EsDailyHistoricalScenarioCodec.ProducerReferenceKind&&r.Id==input.ProducerId&&r.ContentSha256==input.ProducerDescriptorSha256).ToArray();
  if(references.Length!=1)throw new InvalidDataException("RESEARCH.SCENARIO.EXACT_PRODUCER_REFERENCE_REQUIRED");
  var bytes=readOwnedArtifact(references[0]);if(bytes.Length is <1||bytes.Length>limits.MaxBytes||Convert.ToHexStringLower(SHA256.HashData(bytes.Span))!=input.ProducerDescriptorSha256)throw new InvalidDataException("RESEARCH.SCENARIO.PRODUCER_BYTES_OR_HASH_CONFLICT");
  WorkerV2Files.RejectDuplicateProperties(bytes.ToArray());var producer=JsonSerializer.Deserialize<EsDailyHistoricalProducerManifest>(bytes.Span,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("RESEARCH.SCENARIO.PRODUCER_NULL");EsDailyHistoricalScenarioCodec.ValidateManifest(producer);
  if(producer.ProducerId!=input.ProducerId||!producer.SnapshotGroups.TryGetValue(input.GroupId,out var declared)||declared!=input.SnapshotGroupSha256)throw new InvalidDataException("RESEARCH.SCENARIO.PRODUCER_GROUP_CONFLICT");
  var snapshots=value.Snapshots.Where(s=>s.Identity.GroupId==input.GroupId).OrderBy(s=>s.Identity.StrategyCode).ToImmutableArray();
  if(snapshots.Length!=4||!snapshots.Select(s=>s.Identity.StrategyCode).SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||snapshots.Select(s=>(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.OriginalTriggerId)).Distinct().Count()!=1)throw new InvalidDataException("RESEARCH.SCENARIO.EXACT_FOUR_TARGETS_REQUIRED");
  foreach(var snapshot in snapshots){var errors=EsDailyContractStructure.ValidateSnapshot(snapshot,limits);if(!errors.IsEmpty||snapshot.SnapshotHash!=EsDailySnapshotWire.Hash(snapshot,limits))throw new InvalidDataException("RESEARCH.SCENARIO.SNAPSHOT_IDENTITY_OR_HASH_CONFLICT");}
  if(EsDailyHistoricalScenarioCodec.GroupHash(snapshots,limits)!=input.SnapshotGroupSha256)throw new InvalidDataException("RESEARCH.SCENARIO.ACTUAL_GROUP_HASH_CONFLICT");
  return new(input,producer,snapshots);
 }
}
