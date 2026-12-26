using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Actual immutable readback header, never a caller supplied readiness flag.</summary>
public sealed record FinancialReconciliationReadbackHeader(string Contract,FinancialOwnedSubject Subject,FinancialSealedSourceCut EntrySeal,FinancialNativeDrainBoundary ActualDrainBoundary,decimal? RemainingPosition,bool FlatObserved,string[] PendingObligations,long UnconfirmedBrokerWrites,bool FinancialWritersJoined);
public static class FinancialReconciliationReadbackRules
{
 public const long MaximumBytes=33554432;
 public static void Require(FinancialOwnedSubject subject,Guid actualProducerEpoch,FinancialSealedSourceCut seal,FinancialCutReconciliation actual)
 {
  if(actual.ActualDrainBoundary is not {} boundary||seal.Cut is null)throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_DRAIN_BOUNDARY_REQUIRED");
  FinancialNativeDrainRules.Require(subject,actualProducerEpoch,seal.Cut,boundary);
  if(boundary.EntrySeal.ActualSealReceipt!=seal.ActualSealReceipt)throw new InvalidDataException("FINANCIAL.OWNED.ORIGINAL_ENTRY_SEAL_CHANGED");
  WorkerV2Files.Verify(seal.ActualSealReceipt);
  if(actual.ActualFinancialReadback.Bytes is <1 or >MaximumBytes)throw new InvalidDataException("FINANCIAL.OWNED.READBACK_BYTE_BOUND");
  var original=WorkerV2Files.Read(actual.ActualFinancialReadback.Path,MaximumBytes);if(original.LongLength!=actual.ActualFinancialReadback.Bytes||WorkerV2Files.Hash(original)!=actual.ActualFinancialReadback.Sha256)throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_READBACK_ORIGINAL_PIN_CHANGED");WorkerV2Files.RejectDuplicateProperties(original);using var document=JsonDocument.Parse(original,new JsonDocumentOptions{MaxDepth=128});
  var root=document.RootElement;var inputs=root.GetProperty("Inputs");var assessed=root.GetProperty("Assessment");
  if(root.GetProperty("Contract").GetString()!="FinancialActualCutReadback.v2"||inputs.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=subject||inputs.GetProperty("Cut").Deserialize<WorkerV2FinalCut>(WorkerV2Files.Json) is not {} inputCut||!FinancialNativeDrainRules.SameCut(inputCut,seal.Cut)||!JsonSerializer.SerializeToUtf8Bytes(inputs.GetProperty("ActualDrainBoundary").Deserialize<FinancialNativeDrainBoundary>(WorkerV2Files.Json),WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(boundary,WorkerV2Files.Json))||assessed.GetProperty("RemainingPosition").GetDecimal()!=0||!assessed.GetProperty("FlatObserved").GetBoolean()||assessed.GetProperty("PendingObligations").GetArrayLength()!=0||assessed.GetProperty("UnconfirmedBrokerWrites").GetInt64()!=0||!assessed.GetProperty("FinancialWritersJoined").GetBoolean())throw new InvalidDataException("FINANCIAL.OWNED.ORIGINAL_READBACK_INPUTS_AND_ASSESSMENT_REQUIRED");
  var header=document.RootElement.GetProperty("Header").Deserialize<FinancialReconciliationReadbackHeader>(WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_READBACK_HEADER_REQUIRED");
  if(header.Contract!="FinancialReconciliationReadbackHeader.v2"||header.Subject!=subject||header.EntrySeal.Subject!=subject||header.EntrySeal.ActualSealReceipt!=seal.ActualSealReceipt||header.EntrySeal.Cut is not {} hcut||!FinancialNativeDrainRules.SameCut(hcut,seal.Cut)||
   !JsonSerializer.SerializeToUtf8Bytes(header.ActualDrainBoundary,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(boundary,WorkerV2Files.Json))||header.RemainingPosition is not 0||!header.FlatObserved||header.PendingObligations.Length!=0||header.UnconfirmedBrokerWrites!=0||!header.FinancialWritersJoined)
   throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_READBACK_TWO_CUT_PROOF_REQUIRED");
 }
}

