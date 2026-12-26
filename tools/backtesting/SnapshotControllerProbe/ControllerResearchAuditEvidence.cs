using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace Ifm.SnapshotControllerProbe;
public sealed record ControllerResearchAuditScope(Guid RunId,long Generation,string ProfileSha256,string PackageSha256);
public sealed record ControllerResearchAuditOriginal(string Name,byte[] Bytes,string Sha256);
/// <summary>Preserves original query evidence; neither complete counts nor this helper certify comparison success.</summary>
public static class ControllerResearchAuditEvidence
{
 public static ImmutableArray<ControllerResearchAuditOriginal> Read(string protocol,EsDailySnapshotCase value,
  ControllerResearchAuditScope scope,int maximumGroups,long maximumFileBytes,long maximumAggregateBytes,CancellationToken token)
 {
  bool Hash(string s)=>s.Length==64&&s.All(char.IsAsciiHexDigitLower);
  if(scope.RunId==Guid.Empty||scope.Generation<=0||!Hash(scope.ProfileSha256)||!Hash(scope.PackageSha256)||maximumGroups is <1 or >100000||maximumFileBytes is <1 or >67108864||maximumAggregateBytes<maximumFileBytes)throw new InvalidDataException("RESEARCH.ORIGINAL.EXPLICIT_SCOPE_AND_LIMITS");
  token.ThrowIfCancellationRequested();
  var expected=new Dictionary<string,EsDailyHistoricalSnapshotGroup>(StringComparer.Ordinal);
  if(value.Profile==EsDailyProfile.SnapshotWorkflowResearchComparison)foreach(var item in value.Scenario){if(item.Kind!=EsDailyHistoricalScenarioCodec.ScenarioKind)throw new InvalidDataException("RESEARCH.ORIGINAL.SCENARIO_KIND");var group=EsDailyHistoricalScenarioCodec.Read(item.Input);if(!Hash(group.SnapshotGroupSha256))throw new InvalidDataException("RESEARCH.ORIGINAL.EXACT_LOWERCASE_GROUP_HASH");if(expected.TryGetValue(group.SnapshotGroupSha256,out var prior)&&prior!=group)throw new InvalidDataException("RESEARCH.ORIGINAL.CONFLICTING_GROUP");expected[group.SnapshotGroupSha256]=group;}
  if(expected.Count>maximumGroups)throw new InvalidDataException("RESEARCH.ORIGINAL.GROUP_BOUND");
  var result=ImmutableArray.CreateBuilder<ControllerResearchAuditOriginal>();long total=0;var observed=new HashSet<string>(StringComparer.Ordinal);const string prefix="research-audit-";const string suffix=".json";
  foreach(var path in Directory.EnumerateFiles(protocol,prefix+"*",SearchOption.TopDirectoryOnly))
  {
   token.ThrowIfCancellationRequested();if(result.Count>=maximumGroups)throw new InvalidDataException("RESEARCH.ORIGINAL.COUNT_BOUND");var name=Path.GetFileName(path);if(name.Length!=prefix.Length+64+suffix.Length||!name.EndsWith(suffix,StringComparison.Ordinal))throw new InvalidDataException("RESEARCH.ORIGINAL.UNEXPECTED_FILENAME");var hash=name[prefix.Length..^suffix.Length];if(!Hash(hash)||!expected.TryGetValue(hash,out var group)||!observed.Add(hash))throw new InvalidDataException("RESEARCH.ORIGINAL.UNDECLARED_GROUP");
   WorkerV2Files.Within(protocol,path);WorkerBridgeFiles.RequireNoLinks(path);
   using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);if(file.Length<1||file.Length>maximumFileBytes||file.Length>maximumAggregateBytes-total)throw new InvalidDataException("RESEARCH.ORIGINAL.BYTE_BOUND");var bytes=new byte[checked((int)file.Length)];file.ReadExactly(bytes);total=checked(total+bytes.Length);WorkerV2Files.RejectDuplicateProperties(bytes);
   using var json=JsonDocument.Parse(bytes);var root=json.RootElement;
   if(root.GetProperty("version").GetInt32()!=1||root.GetProperty("contract").GetString()!="EsDailyHistoricalAuditReadback.v1"||root.GetProperty("runId").GetGuid()!=scope.RunId||root.GetProperty("generation").GetInt64()!=scope.Generation||root.GetProperty("groupId").GetString()!=group.GroupId||root.GetProperty("producerDescriptorSha256").GetString()!=group.ProducerDescriptorSha256||root.GetProperty("profileSha256").GetString()!=scope.ProfileSha256||root.GetProperty("packageSha256").GetString()!=scope.PackageSha256)throw new InvalidDataException("RESEARCH.ORIGINAL.ACTUAL_SUBJECT_CONFLICT");
   result.Add(new(name,bytes,Convert.ToHexStringLower(SHA256.HashData(bytes))));
  }
  // Missing files and incomplete readbacks are retained as absence/failure, never fabricated here.
  return result.ToImmutable();
 }
}
