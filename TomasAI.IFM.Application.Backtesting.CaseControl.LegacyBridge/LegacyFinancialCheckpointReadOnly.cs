using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
/// <summary>Offline unchanged normal typed checkpoint codec; creates no ledger engine/store or ownership file.</summary>
public static class LegacyFinancialCheckpointReadOnly
{
 public static JsonObject Inspect(byte[] original,Guid runId,long generation,string account,string expectedNormalHash)
 {
  if(original.Length is <2 or >16777216||runId==Guid.Empty||generation<1)throw new InvalidDataException("LEGACY.CHECKPOINT.INPUT_BOUND");
  using(var document=JsonDocument.Parse(original))RejectDuplicate(document.RootElement);
  var checkpoint=JsonSerializer.Deserialize<EmulatorLedgerCheckpoint>(original)??throw new InvalidDataException("LEGACY.CHECKPOINT.NULL");
  if(checkpoint.IsolationScope!=$"backtesting/{runId:N}/{generation}"||checkpoint.AccountAlias!=account)throw new InvalidDataException("LEGACY.CHECKPOINT.SUBJECT_MISMATCH");
  var hash=EmulatorCheckpointScope.Hash(checkpoint);
  return new JsonObject{["schema"]="IFM.Backtesting.LegacyNormalCheckpointReadOnly.v1",["runId"]=runId,["generation"]=generation,["accountAlias"]=account,["originalBytesSha256"]=Convert.ToHexStringLower(SHA256.HashData(original)),["normalTypedCheckpointSha256"]=hash.ToLowerInvariant(),["normalReconciliationHashMatches"]=string.Equals(hash,expectedNormalHash,StringComparison.OrdinalIgnoreCase),["cashUsd"]=checkpoint.Cash,["sequence"]=checkpoint.Sequence,["commitRevision"]=checkpoint.CommitRevision,["positionCount"]=checkpoint.Positions.Length,["orderCount"]=checkpoint.Orders.Length,["journalCount"]=checkpoint.Journal.Length,["observationCount"]=checkpoint.Observations.Length,["pendingReplayOperationCount"]=checkpoint.PendingReplayOperations?.Length??0,["submissionIdentityCount"]=checkpoint.SubmissionIdentities?.Length??0,["submissionRecoveryFenceCount"]=checkpoint.SubmissionRecoveryFences?.Length??0,["releasedSubmissionEpoch"]=checkpoint.ReleasedSubmissionEpoch,["submissionOwnerEpoch"]=checkpoint.SubmissionOwnerEpoch,["financialClosureGranted"]=false,["engineOrStoreCreated"]=false};
 }
 static void RejectDuplicate(JsonElement node){if(node.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in node.EnumerateObject()){if(!seen.Add(p.Name))throw new InvalidDataException("LEGACY.CHECKPOINT.DUPLICATE_PROPERTY");RejectDuplicate(p.Value);}}else if(node.ValueKind==JsonValueKind.Array)foreach(var c in node.EnumerateArray())RejectDuplicate(c);}
}
