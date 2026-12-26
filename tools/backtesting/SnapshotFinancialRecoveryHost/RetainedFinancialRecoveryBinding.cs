using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialRecoveryHost;
public sealed record RetainedFinancialRecoveryBinding(Guid OriginalRunId,int PortfolioId,int FundId,int BookId,string Account,string Contract,
 Guid GrantId,Guid OwnerGeneration,string Lane,long OriginalBrokerOwnerEpoch,long MinimumBrokerCommitRevision,
 Guid OpeningOperationId,Guid OpeningDecisionId,int OpeningOrderId,int TradeId,Guid RecoveryOperationId,Guid CloseDecisionId,Guid RetirementOperationId,
 DateTime RecoveryBusinessUtc,long QuoteSourceOrdinal,long LastAcknowledgedRawOrdinal,WorkerPinnedFile OriginalLedger,WorkerPinnedFile OriginalGrant,WorkerPinnedFile OriginalProfile,
 WorkerPinnedFile OriginalReservation,WorkerPinnedFile PhysicalExclusion,WorkerProcessIdentity[] ExcludedOriginalSubmitters,
 WorkerPinnedFile OriginalWorkerOwnership,WorkerPinnedFile OriginalUnresolvedOriginals,WorkerPinnedFile OriginalControllerRetention,WorkerPinnedFile OriginalNativeExecutable,WorkerPinnedFile OriginalCheckpoint,WorkerPinnedFile? OriginalPendingClose=null,WorkerPinnedFile? PriorRecoveryFailure=null,WorkerPinnedFile? PriorRecoveryPacket=null,WorkerProcessIdentity? PriorRecoveryOwner=null)
{
 public void RequireIdentity(EsDailyExecutionGrant grant,EsDailySingleActorExecutionProfile profile)
 {
  if(OriginalRunId==Guid.Empty||PortfolioId<=0||FundId<=0||BookId<=0||GrantId==Guid.Empty||OwnerGeneration==Guid.Empty||
   RecoveryOperationId==Guid.Empty||CloseDecisionId==Guid.Empty||RetirementOperationId==Guid.Empty||OpeningOperationId==Guid.Empty||OpeningDecisionId==Guid.Empty||
   OpeningOrderId<=0||TradeId<=0||OriginalBrokerOwnerEpoch<=0||MinimumBrokerCommitRevision<=0||QuoteSourceOrdinal<=LastAcknowledgedRawOrdinal||LastAcknowledgedRawOrdinal<=0||RecoveryBusinessUtc.Kind!=DateTimeKind.Utc||
   Lane!=$"Emulator/{Uri.EscapeDataString(Account)}/ES/Daily"||grant.GrantId!=GrantId||grant.OwnerGeneration!=OwnerGeneration||grant.PortfolioId!=PortfolioId||
   grant.FundId!=FundId||grant.BookId!=BookId||grant.AccountAlias!=Account||grant.ExactContract!=Contract||grant.Lane!=Lane||grant.CommittedEventId<=0||
   !profile.Enabled||profile.GrantId!=GrantId||profile.OwnerGeneration!=OwnerGeneration||profile.ExactContract!=Contract||profile.PolicyManifestHash!=grant.PolicyHash)
   throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_BINDING_REQUIRED");
 }
 public void RequireOriginalPinsAndPhysicalExclusion()=>RequireOriginalPinsAndPhysicalExclusion(true);
 public void RequireOriginalPinsAndPhysicalExclusion(bool requireActualExclusion)
 {
  var liveLedger=Path.Combine(Path.GetDirectoryName(OriginalUnresolvedOriginals.Path)!,"broker","emulator-ledger.json");
  if(string.Equals(Path.GetFullPath(OriginalLedger.Path),Path.GetFullPath(liveLedger),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("RECOVERY.IMMUTABLE_ORIGINAL_LEDGER_COPY_REQUIRED");
  foreach(var pin in new[]{OriginalLedger,OriginalGrant,OriginalProfile,OriginalReservation,OriginalWorkerOwnership,OriginalUnresolvedOriginals,OriginalControllerRetention,OriginalNativeExecutable,OriginalCheckpoint})WorkerV2Files.Verify(pin);
  if(OriginalPendingClose is{} pending)WorkerV2Files.Verify(pending);
  if(PriorRecoveryFailure is{} failed){
   if(OriginalPendingClose is null||PriorRecoveryPacket is null||PriorRecoveryOwner is null)throw new InvalidDataException("RECOVERY.EXACT_PRIOR_FAILED_OWNER_REQUIRED");
   WorkerV2Files.Verify(failed);WorkerV2Files.Verify(PriorRecoveryPacket);var failure=Read(failed);var packet=Read(PriorRecoveryPacket);var priorBinding=Read(packet.GetProperty("Binding").Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)!);
   if(!failure.GetProperty("FinancialStartEntered").GetBoolean()||!failure.GetProperty("ResourcesRetained").GetBoolean()||!failure.GetProperty("Failure").GetString()!.Contains("GrantOrRecoveryNotReady",StringComparison.Ordinal)||packet.GetProperty("Contract").GetString()!="IM.IsolatedPendingCloseRecovery.v1"||packet.GetProperty("StrategyReplayAllowed").GetBoolean()||priorBinding.GetProperty("OriginalRunId").GetGuid()!=OriginalRunId||priorBinding.GetProperty("OriginalBrokerOwnerEpoch").GetInt64()>=OriginalBrokerOwnerEpoch||Path.GetFullPath(packet.GetProperty("OutputDirectory").GetString()!)!=Path.GetDirectoryName(Path.GetFullPath(failed.Path)))throw new InvalidDataException("RECOVERY.EXACT_PRIOR_FAILED_OWNER_REQUIRED");
   var image=new FileInfo(PriorRecoveryOwner.ExecutablePath);WorkerV2Files.Verify(new(PriorRecoveryOwner.ExecutablePath,image.Length,PriorRecoveryOwner.ExecutableSha256));
  }else if(PriorRecoveryPacket is not null||PriorRecoveryOwner is not null)throw new InvalidDataException("RECOVERY.INCOMPLETE_PRIOR_FAILED_OWNER_BINDING");
  if(!requireActualExclusion){if(OriginalPendingClose is null)throw new InvalidDataException("RECOVERY.PREEXCLUSION_PENDING_CLOSE_ONLY");return;}
  WorkerV2Files.Verify(PhysicalExclusion);
  var worker=Read(OriginalWorkerOwnership);var unresolved=Read(OriginalUnresolvedOriginals);var retained=Read(OriginalControllerRetention);var exclusion=Read(PhysicalExclusion);
  if(worker.GetProperty("Subject").GetProperty("RunId").GetGuid()!=OriginalRunId||unresolved.GetProperty("Subject").GetProperty("RunId").GetGuid()!=OriginalRunId||
   exclusion.GetProperty("Contract").GetString()!=(OriginalPendingClose is null?"B4.V23OriginalSubmittersExcluded.v1":"IM.RetainedOriginalSubmittersExcluded.v1")||exclusion.GetProperty("OriginalRunId").GetGuid()!=OriginalRunId||
   !exclusion.GetProperty("PhysicalExclusionComplete").GetBoolean()||!exclusion.GetProperty("OriginalLedgerUnchanged").GetBoolean()||
   exclusion.GetProperty("OriginalLedgerAfter").GetProperty("Sha256").GetString()!=OriginalLedger.Sha256)
   throw new InvalidDataException("RECOVERY.ORIGINAL_EXCLUSION_PROOF_REQUIRED");
  var native=unresolved.GetProperty("ActualNative");
  if(native.GetProperty("ExecutablePath").GetString()!=OriginalNativeExecutable.Path)throw new InvalidDataException("RECOVERY.ORIGINAL_NATIVE_IMAGE_REQUIRED");
  WorkerProcessIdentity[] expected=[worker.GetProperty("Actual").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!,
   new(native.GetProperty("ProcessId").GetInt32(),native.GetProperty("StartedUtcTicks").GetInt64(),OriginalNativeExecutable.Path,OriginalNativeExecutable.Sha256),
   retained.GetProperty("OriginalController").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!];
  if(PriorRecoveryOwner is{} previous)expected=[..expected,previous];
  var rows=exclusion.GetProperty("ExcludedOriginalSubmitters").EnumerateArray().ToArray();
  if(rows.Any(x=>!x.GetProperty("OriginalAbsent").GetBoolean()))throw new InvalidDataException("RECOVERY.ORIGINAL_PHYSICAL_EXCLUSION_REQUIRED");
  var declared=rows.Select(x=>x.GetProperty("Original").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!).ToArray();
  if(ExcludedOriginalSubmitters is null||ExcludedOriginalSubmitters.Length!=expected.Length||declared.Length!=expected.Length||!expected.OrderBy(x=>x.ProcessId).SequenceEqual(ExcludedOriginalSubmitters.OrderBy(x=>x.ProcessId))||
   !expected.OrderBy(x=>x.ProcessId).SequenceEqual(declared.OrderBy(x=>x.ProcessId)))throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_SUBMITTER_SET_REQUIRED");
  foreach(var original in ExcludedOriginalSubmitters)
  {
   try{using var process=Process.GetProcessById(original.ProcessId);if(!process.HasExited&&process.StartTime.ToUniversalTime().Ticks==original.ProcessStartedUtcTicks)
    throw new InvalidOperationException("RECOVERY.ORIGINAL_SUBMITTER_STILL_LIVE");}
   catch(ArgumentException){} // The original OS identity is absent. Access errors are never treated as exclusion.
  }
 }
 public void RequireDeclaredOriginals(EsDailyExecutionGrant grant,EsDailySingleActorExecutionProfile profile,EsDailyExecutionProposal proposal)
 {
  var originalGrant=Read(OriginalGrant).Deserialize<EsDailyExecutionGrant>(WorkerV2Files.Json);
  var originalProfile=Read(OriginalProfile).Deserialize<EsDailySingleActorExecutionProfile>(WorkerV2Files.Json);
  var originalProposal=Read(OriginalReservation).Deserialize<EsDailyExecutionProposal>(WorkerV2Files.Json);
  if(originalGrant is null||originalProfile is null||originalProposal is null||FinancialCanonicalHash.Compute(originalGrant)!=FinancialCanonicalHash.Compute(grant)||
   FinancialCanonicalHash.Compute(originalProfile)!=FinancialCanonicalHash.Compute(profile)||FinancialCanonicalHash.Compute(originalProposal)!=FinancialCanonicalHash.Compute(proposal))
   throw new InvalidDataException("RECOVERY.PINNED_NORMAL_ORIGINALS_REQUIRED");
  var ledger=Read(OriginalLedger);
  if(ledger.GetProperty("AccountAlias").GetString()!=Account||ledger.GetProperty("IsolationScope").GetString()!=$"backtesting/{OriginalRunId:N}/1"||
   ledger.GetProperty("SubmissionOwnerEpoch").GetInt64()!=OriginalBrokerOwnerEpoch||ledger.GetProperty("CommitRevision").GetInt64()!=MinimumBrokerCommitRevision||
   ledger.GetProperty("Quarantines").ValueKind is not JsonValueKind.Null&&ledger.GetProperty("Quarantines").GetArrayLength()!=0)
   throw new InvalidDataException("RECOVERY.PINNED_ORIGINAL_LEDGER_REQUIRED");
 }
 public decimal ReadOriginalRecordedCloseLimit(int originalSignedQuantity)
 {
  if(originalSignedQuantity is not(-1 or 1))throw new InvalidDataException("RECOVERY.MATCHED_POSITION_REQUIRED");
  var quotes=Read(OriginalLedger).GetProperty("LatestQuotes").EnumerateArray().ToArray();
  if(quotes.Length!=1||quotes[0].GetProperty("ContractId").GetString()!=Contract||quotes[0].GetProperty("MarketTimeUtc").GetDateTime()>RecoveryBusinessUtc)
   throw new InvalidDataException("RECOVERY.ORIGINAL_RECORDED_LIMIT_REQUIRED");
  var price=quotes[0].GetProperty(originalSignedQuantity>0?"Bid":"Ask").GetDecimal();
  if(price<=0||price%.25m!=0)throw new InvalidDataException("RECOVERY.ORIGINAL_RECORDED_LIMIT_REQUIRED");
  return price; // Limit provenance only; this stale quote is NEVER republished or used as a fill.
 }
 static JsonElement Read(WorkerPinnedFile pin){WorkerV2Files.Verify(pin);return JsonDocument.Parse(WorkerV2Files.Read(pin.Path,33554432)).RootElement.Clone();}
}
