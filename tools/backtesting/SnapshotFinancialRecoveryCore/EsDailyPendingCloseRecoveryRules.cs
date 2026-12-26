using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Admission to the explicit existing-close observer path, never an Arm grant.</summary>
public static class EsDailyPendingCloseRecoveryRules
{
 public static void RequireDeclaredCheckpoint(bool closingRecoveryOnly,EsDailyExecutionGrant grant,
  EsDailyTradeExecutionCheckpointEvent? checkpoint,EsDailyExecutionHold pending)
 {
  if(!closingRecoveryOnly||checkpoint is null||checkpoint.SourceRevision<=0||
   checkpoint.Grant is null||FinancialCanonicalHash.Compute(checkpoint.Grant)!=FinancialCanonicalHash.Compute(grant)||
   checkpoint.OwnerGeneration!=grant.OwnerGeneration||checkpoint.BrokerOwnerEpoch<=0||
   checkpoint.Holds.Length!=1||checkpoint.Holds[0]!=pending)
   throw new InvalidDataException("ES_DAILY.EXISTING_CLOSE.EXACT_CHECKPOINT_REQUIRED");
  RequireHold(grant,pending,checkpoint.Exposure,checkpoint.Consumed);
 }
 public static void RequireAdopted(EsDailyTradeExecutionCommandState state,EsDailyExecutionGrant grant,
  EsDailySubmissionRecoveryEvidence evidence,EsDailyExecutionHold pending)
 {
  if(state.Armed||state.Grant is null||FinancialCanonicalHash.Compute(state.Grant)!=FinancialCanonicalHash.Compute(grant)||
   state.OwnerGeneration!=grant.OwnerGeneration||state.BrokerOwnerEpoch!=evidence.BrokerOwnerEpoch||
   !evidence.CompleteHistoryAndOldOwnerExcluded||evidence.RecoveryOperationId==Guid.Empty||
   FinancialCanonicalHash.Compute(evidence.Grant)!=FinancialCanonicalHash.Compute(grant)||
   state.Holds.Count!=1||!state.Holds.TryGetValue(pending.IntentId,out var actual)||actual!=pending||
   evidence.Intents.Count(i=>i.PendingHold is not null)!=1||
   !evidence.Intents.Any(i=>i.IntentId==pending.IntentId&&i.PendingHold==pending&&i.HasOriginalPayloadHash&&
    i.PayloadHash==pending.PayloadHash&&i.ConsumptionKey==pending.ConsumptionKey&&i.Origin==EsDailyRecoveredIntentOrigin.BrokerOrder)||
   state.Exposure is not{CoverageComplete:true} exposure||exposure.BrokerOwnerEpoch!=evidence.BrokerOwnerEpoch||
   exposure.SnapshotRevision!=evidence.BrokerCommitRevision)
   throw new InvalidDataException("ES_DAILY.EXISTING_CLOSE.EXACT_ADOPTED_PENDING_HOLD_REQUIRED");
  RequireHold(grant,pending,state.Exposure,state.Consumed);
 }
 static void RequireHold(EsDailyExecutionGrant grant,EsDailyExecutionHold pending,EsDailyExposureEvidence? exposure,
  IReadOnlyDictionary<string,string> consumed)
 {
  if(!pending.IsClosing||pending.Disposition!=EsDailySubmissionDisposition.Accepted||pending.IntentId==Guid.Empty||
   pending.DecisionId==Guid.Empty||pending.OrderId<=0||pending.TradeId<=0||pending.PayloadHash.Length!=64||
   !consumed.TryGetValue(pending.ConsumptionKey,out var hash)||hash!=pending.PayloadHash||
   exposure is not{CoverageComplete:true}||exposure.SignedPosition is not(-1 or 1)||
   pending.SignedQuantity!=-exposure.SignedPosition||pending.TradeId!=exposure.TradeId||exposure.Contract!=grant.ExactContract)
   throw new InvalidDataException("ES_DAILY.EXISTING_CLOSE.MATCHED_ACCEPTED_CLOSE_REQUIRED");
 }
}
