using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialRetainedReview;
internal static class FinancialRetainedResultLinks
{
 internal static void Require(JsonElement result,FinancialOwnedSubject subject,Guid workerToken,WorkerPinnedFile startup,WorkerPinnedFile after,WorkerPinnedFile joined,JsonElement startupObservation,WorkerProcessIdentity actualChild,WorkerProcessIdentity originalController,WorkerProcessIdentity actualParent)
 {
  if(result.GetProperty("Version").GetInt32()!=1||result.GetProperty("Contract").GetString()!="FinancialPretradeResult.v1"||result.GetProperty("RunId").GetGuid()!=subject.RunId||result.GetProperty("Generation").GetInt64()!=subject.ControlGeneration||workerToken==Guid.Empty||result.GetProperty("WorkerToken").GetGuid()!=workerToken)throw new InvalidDataException("REVIEW.RESULT.SUBJECT_OR_TOKEN_MISMATCH");
  foreach(var pair in new[]{(Role:"ActualStartupObservation",Expected:startup),(Role:"ActualFinancialReadback",Expected:after),(Role:"ActualJoinedOwners",Expected:joined)})
  {var pin=result.GetProperty(pair.Role).Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)??throw new InvalidDataException("REVIEW.RESULT.PIN_REQUIRED");if(pin!=pair.Expected)throw new InvalidDataException("REVIEW.RESULT.EXACT_PIN_MISMATCH:"+pair.Role);WorkerV2Files.Verify(pin);}
  if(startupObservation.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=subject||startupObservation.GetProperty("Actual").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!=actualChild)throw new InvalidDataException("REVIEW.RESULT.STARTUP_CHILD_IDENTITY_MISMATCH");
  if(originalController!=actualParent)throw new InvalidDataException("REVIEW.RESULT.ORIGINAL_CONTROLLER_IDENTITY_MISMATCH");
 }
}
