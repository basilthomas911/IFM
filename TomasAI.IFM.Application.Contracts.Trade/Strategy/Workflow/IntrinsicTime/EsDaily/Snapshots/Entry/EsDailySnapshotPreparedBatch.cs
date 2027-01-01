using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

public sealed record EsDailySnapshotSourceIdentity(string Namespace,string EvaluationScope,string? PublicationKind,string? PublicationId,Guid OriginalTriggerId);

/// <summary>Sealed facts for one trigger, captured before volatile queue admission. Never financial authority.</summary>
public sealed class EsDailySnapshotPreparedBatch
{
 internal object? Owner { get; }
 internal int DispatchClaim;
 internal int AdmissionClaim;
 public ImmutableArray<EvaluateEsDailyStrategySnapshotCommand> Commands { get; }
 public string FullSourceKey { get; }
 public EsDailySnapshotSourceIdentity? SourceIdentity {get;}
 public string? SuppliedSourceKey {get;}
 public string Fingerprint { get; }
 public long DeclaredBytes { get; }
 public ImmutableArray<EsDailySnapshotIngressFailure> CaptureFailures { get; }
 internal EsDailySnapshotPreparedBatch(ImmutableArray<EvaluateEsDailyStrategySnapshotCommand> commands,EsDailyCanonicalLimits limits,string fullSourceKey,object? owner,ImmutableArray<EsDailySnapshotIngressFailure> failures,EsDailySnapshotSourceIdentity? sourceIdentity=null)
 {
  if(commands.Length!=4||!commands.Select(c=>c.Snapshot.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||commands.Select(c=>(c.Snapshot.Identity.Namespace,c.Snapshot.Identity.EvaluationScopeId,c.Snapshot.Identity.OriginalTriggerId,c.Snapshot.Identity.GroupId)).Distinct().Count()!=1)throw new InvalidDataException("ES_DAILY.EXACT_FOUR_TARGET_GROUP_REQUIRED");
  if(string.IsNullOrWhiteSpace(fullSourceKey)||fullSourceKey.Length>4096)throw new InvalidDataException("ES_DAILY.BOUNDED_FULL_SOURCE_IDENTITY_REQUIRED");
  foreach(var command in commands)if(command.Snapshot.SnapshotHash is not {} hash||hash!=EsDailySnapshotWire.Hash(command.Snapshot,limits))throw new InvalidDataException("ES_DAILY.SEALED_SNAPSHOT_REQUIRED");
  Commands=commands;SourceIdentity=sourceIdentity;SuppliedSourceKey=sourceIdentity is null?fullSourceKey:null;
  // Typed canonical fields avoid delimiter ambiguity. Preserve the complete components alongside the full SHA-256 key.
  var identityValue=sourceIdentity is null?EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(new{Schema="EsDaily.SuppliedSourceIdentity.v1",Key=fullSourceKey})):EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(new{Schema="EsDaily.NormalSourceIdentity.v1",Identity=sourceIdentity}));
  FullSourceKey="EsDaily.Entry.SourceKey.v1/"+EsDailyCanonical.Hash(identityValue,limits);Owner=owner;CaptureFailures=failures;
  Fingerprint=string.Join("/",commands.OrderBy(c=>c.Snapshot.Identity.StrategyCode).Select(c=>c.Snapshot.SnapshotHash));
  DeclaredBytes=checked(4L*limits.MaxBytes+8192L);
 }
 public static EsDailySnapshotPreparedBatch CreateSupplied(IReadOnlyList<EvaluateEsDailyStrategySnapshotCommand> commands,EsDailyCanonicalLimits limits,string fullSourceKey)=>new(commands.ToImmutableArray(),limits,fullSourceKey,null,[]);
}
public sealed record EsDailySnapshotPreparation(EsDailySnapshotIngressReceipt Receipt,EsDailySnapshotPreparedBatch? Batch);
public interface IEsDailyPreparedSnapshotIngress
{
 EsDailySnapshotPreparation Prepare(EsDailySnapshotIngressRequest request);
 ValueTask<EsDailySnapshotIngressReceipt> DispatchPreparedAsync(EsDailySnapshotPreparedBatch batch,CancellationToken cancellationToken=default);
}
