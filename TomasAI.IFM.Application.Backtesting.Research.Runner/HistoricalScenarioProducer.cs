using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record HistoricalProducerArtifact(EsDailyHistoricalProducerManifest Manifest,ImmutableArray<byte> Bytes,string Sha256);
/// <summary>Data-only artifact producer. No legacy expected trade/assertion is accepted or inspected.</summary>
public static class HistoricalScenarioProducer
{
 public static HistoricalProducerArtifact Seal(string producerId,string producerImplementationSha256,string mode,
  EsDailyManifestReference sourceInventory,ImmutableArray<EsDailyManifestReference> inputs,ImmutableArray<EsDailyHistoricalFieldOrigin> fields,
  IReadOnlyList<EsDailyStrategySnapshot> snapshots,EsDailyCanonicalLimits limits)
 {
  var groups=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.Ordinal);
  foreach(var group in snapshots.GroupBy(s=>s.Identity.GroupId)){
   var peers=group.OrderBy(s=>s.Identity.StrategyCode).ToArray();if(peers.Length!=4||!peers.Select(s=>s.Identity.StrategyCode).SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order()))throw new InvalidDataException("RESEARCH.PRODUCER.EXACT_FOUR_TARGETS_REQUIRED");
   foreach(var snapshot in peers)if(!EsDailyContractStructure.ValidateSnapshot(snapshot,limits).IsEmpty||snapshot.SnapshotHash!=EsDailySnapshotWire.Hash(snapshot,limits))throw new InvalidDataException("RESEARCH.PRODUCER.SEALED_CAUSAL_INPUT_REQUIRED");
   groups.Add(group.Key,EsDailyHistoricalScenarioCodec.GroupHash(peers,limits));
  }
  var manifest=new EsDailyHistoricalProducerManifest(1,EsDailyHistoricalScenarioCodec.ProducerContract,producerId,producerImplementationSha256,mode,sourceInventory,inputs,fields,groups.ToImmutable());EsDailyHistoricalScenarioCodec.ValidateManifest(manifest);
  var bytes=JsonSerializer.SerializeToUtf8Bytes(manifest,EsDailySnapshotJson.CreateOptions());if(bytes.Length>limits.MaxBytes)throw new InvalidDataException("RESEARCH.PRODUCER.DESCRIPTOR_BYTE_LIMIT");return new(manifest,bytes.ToImmutableArray(),Convert.ToHexStringLower(SHA256.HashData(bytes)));
 }
 public static EsDailyManifestReference Reference(HistoricalProducerArtifact artifact,string ownedLocator)=>new(EsDailyHistoricalScenarioCodec.ProducerReferenceKind,artifact.Manifest.ProducerId,artifact.Sha256,ownedLocator);
 public static EsDailyScenarioOrder Scenario(HistoricalProducerArtifact artifact,string groupId,string itemId,EsDailyNumber eventNs,EsDailyNumber sourceSequence,int priority)
 {
  if(!artifact.Manifest.SnapshotGroups.TryGetValue(groupId,out var groupHash)||string.IsNullOrWhiteSpace(itemId)||eventNs.NumericType!=EsDailyNumericType.Int64||eventNs.Unit!="ns"||sourceSequence.NumericType!=EsDailyNumericType.Int64||sourceSequence.Unit!="ordinal")throw new InvalidDataException("RESEARCH.PRODUCER.EXACT_SCENARIO_OR_CLOCK_REQUIRED");
  return new(itemId,eventNs,sourceSequence,priority,EsDailyHistoricalScenarioCodec.ScenarioKind,EsDailyHistoricalScenarioCodec.Write(new(groupId,artifact.Manifest.ProducerId,artifact.Sha256,groupHash)));
 }
}
