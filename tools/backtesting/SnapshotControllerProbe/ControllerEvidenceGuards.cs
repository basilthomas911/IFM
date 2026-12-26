using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe;
internal static class ControllerEvidenceGuards
{
 public static long ExpectedAttemptRevision(CaseControlState state)=>state.Current?.Revision??0;
 public static EsDailyCanonicalLimits DeclaredTransportLimits(SnapshotRuntimeProfileManifest manifest)
 {
  var transport=manifest.TransportLimits??throw new InvalidDataException("SNAPSHOT.CONTROLLER.DECLARED_TRANSPORT_REQUIRED");
  return new(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount);
 }
 public static void RequireFreshBaseline(PrivateSnapshotObservationResult baseline,string database,string owner)
 {
  if(baseline.Database!=database||baseline.DatabaseOwner!=owner||!baseline.ObservedAllTables||!baseline.NoFinancialMutation||baseline.HasFinancialEffects||baseline.HasUnclassifiedRows||baseline.OwnershipMarker is null)
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.FRESH_FINANCIAL_BASELINE_UNQUALIFIED");
 }
 public static void RequirePhysicalIdentity(JsonObject physical,string profileSha256,string packageSha256)
 {
  if(physical["Version"]?.GetValue<int>()!=1||physical["ProfileSha256"]?.GetValue<string>()!=profileSha256||physical["PackageSha256"]?.GetValue<string>()!=packageSha256)
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.PHYSICAL_EVIDENCE_IDENTITY");
 }
 public static CancellationTokenSource CreateAdministrativeCleanupScope(double seconds)
 {
  if(!double.IsFinite(seconds)||seconds<=0||seconds>86400)throw new ArgumentOutOfRangeException(nameof(seconds));
  return new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
 }
 public static void RequireOriginalRole(string role)
 {
  if(role is not("StrategyAuditSource" or "StrategyReadModels" or "EffectAudit" or "WorkerFinalization"))
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.UNKNOWN_ORIGINAL_ROLE");
 }
 public static byte[] SerializeOriginal(string role,object value,long maximumBytes=32*1024*1024)
 {
  RequireOriginalRole(role);
  if(maximumBytes<=0||maximumBytes>268435456)throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_BYTES");
  using var stream=new ControllerBoundedJsonStream(role=="EffectAudit"?Math.Min(65536,maximumBytes):maximumBytes);
  JsonSerializer.Serialize(stream,value,role=="EffectAudit"?WorkerBridgeFiles.Json:EsDailySnapshotJson.CreateOptions());
  return stream.ToArray();
 }
 public static byte[] ReadPreparedOriginal(string path,long maximumBytes)
 {
  WorkerBridgeFiles.RequireNoLinks(path);
  var name=Path.GetFileName(path);
  if(name.Length!=81||!name.StartsWith("prepared-",StringComparison.Ordinal)||!name.EndsWith(".risk-v1",StringComparison.Ordinal))
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.PREPARED_ORIGINAL_NAME");
  var expected=name.Substring(9,64);
  if(!expected.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.CONTROLLER.PREPARED_ORIGINAL_NAME");
  var bytes=TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.Read(path,maximumBytes);
  if(TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.Hash(bytes)!=expected)
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.PREPARED_ORIGINAL_HASH");
  return bytes;
 }
}
