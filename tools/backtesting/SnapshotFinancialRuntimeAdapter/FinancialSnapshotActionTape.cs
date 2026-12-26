using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialRuntimeAdapter;
/// <summary>Explicit snapshot case actions, not invented native ITI events or expected outcomes.</summary>
public sealed record FinancialSnapshotCaseAction(Guid ActionId,long OriginalRawOrdinal,long SourceAvailableNs,int ActionSequence,string GroupId,string TriggerKind);
public sealed record FinancialSnapshotActionTape(int Version,string Contract,string Classification,FinancialOwnedSubject Subject,WorkerPinnedFile SnapshotCase,WorkerPinnedFile OriginalRawSource,ImmutableArray<FinancialSnapshotCaseAction> Actions);
public sealed record FinancialSnapshotAction(FinancialSnapshotCaseAction Source,ImmutableArray<EsDailyStrategySnapshot> Snapshots);
/// <summary>Only source inputs escape into the producer; no case assertions or oracle/completion fields.</summary>
public sealed partial class FinancialSnapshotActionPlan
{
 public const int MaximumActions=4096,MaximumTapeBytes=4194304,MaximumCaseBytes=33554432;
 readonly ImmutableDictionary<long,ImmutableArray<FinancialSnapshotAction>> byRaw;
 public FinancialOwnedSubject Subject{get;}
 public ImmutableArray<FinancialSnapshotAction> Actions{get;}
 FinancialSnapshotActionPlan(FinancialOwnedSubject subject,ImmutableArray<FinancialSnapshotAction> actions)
 {Subject=subject;Actions=actions;byRaw=actions.GroupBy(a=>a.Source.OriginalRawOrdinal).ToImmutableDictionary(g=>g.Key,g=>g.OrderBy(a=>a.Source.ActionSequence).ToImmutableArray());}
 public ImmutableArray<FinancialSnapshotAction> AtActuallyAppliedSource(long originalRawOrdinal,long actualAvailableNs)
 {
  if(originalRawOrdinal<=0||actualAvailableNs<=0)throw new InvalidDataException("FINANCIAL.TAPE.ACTUAL_SOURCE_COORDINATES_REQUIRED");
  if(!byRaw.TryGetValue(originalRawOrdinal,out var actions))return [];
  if(actions.Any(a=>a.Source.SourceAvailableNs!=actualAvailableNs))throw new InvalidDataException("FINANCIAL.TAPE.SOURCE_TIME_MISMATCH");
  return actions;
 }
 public static FinancialSnapshotActionPlan Read(FinancialOwnedInvocationEnvelope envelope,FinancialProtectionNativeRecipe native)
 {
  if(native.Subject!=envelope.Subject||native.ClockAndCausalTape!=envelope.ClockAndCausalTape)throw new InvalidDataException("FINANCIAL.TAPE.EXACT_ADMITTED_RESOURCE_BINDING_REQUIRED");
  var pin=envelope.ClockAndCausalTape;WorkerV2Files.Within(envelope.Worker.MutableDirectory,pin.Path);
  var tape=JsonSerializer.Deserialize<FinancialSnapshotActionTape>(ReadPinnedBytes(pin,MaximumTapeBytes),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.TAPE.INPUT_REQUIRED");
  var input=JsonSerializer.Deserialize<EsDailySnapshotCase>(ReadPinnedBytes(envelope.Worker.Case,MaximumCaseBytes),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.TAPE.SNAPSHOT_CASE_REQUIRED");
  return Validate(tape,envelope.Subject,envelope.Worker.Case,native.OriginalRawSource,native.MaximumRawFrames,input.Snapshots);
 }
 static byte[] ReadPinnedBytes(WorkerPinnedFile pin,int maximum)
 {
  if(pin.Bytes is <1||pin.Bytes>maximum)throw new InvalidDataException("FINANCIAL.TAPE.PIN_BYTE_BOUND");
  var bytes=WorkerV2Files.Read(pin.Path,maximum);
  if(bytes.Length!=pin.Bytes||WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("FINANCIAL.TAPE.PIN_CHANGED");
  WorkerV2Files.RejectDuplicateProperties(bytes);return bytes;
 }
}
