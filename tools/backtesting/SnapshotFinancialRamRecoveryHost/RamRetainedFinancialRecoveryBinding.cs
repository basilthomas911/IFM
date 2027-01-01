using System.Diagnostics;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialRamRecoveryHost;
public sealed record RamRetainedFinancialRecoveryBinding(Guid OriginalRunId,int PortfolioId,int FundId,int BookId,string Account,string Contract,
 Guid GrantId,Guid OwnerGeneration,string Lane,long OriginalBrokerOwnerEpoch,long MinimumBrokerCommitRevision,
 Guid OpeningOperationId,Guid OpeningDecisionId,int OpeningOrderId,int TradeId,Guid RecoveryOperationId,Guid CloseDecisionId,Guid RetirementOperationId,
 DateTime RecoveryBusinessUtc,EsDailyRamSourceIdentity Source,WorkerPinnedFile OriginalLedger,WorkerPinnedFile OriginalGrant,WorkerPinnedFile OriginalProfile,
 WorkerPinnedFile OriginalReservation,WorkerPinnedFile PhysicalExclusion,WorkerProcessIdentity[] ExcludedOriginalSubmitters,
 WorkerPinnedFile OriginalCheckpoint,WorkerPinnedFile OriginalPendingClose)
{
 public void RequireIdentity(EsDailyExecutionGrant grant,EsDailySingleActorExecutionProfile profile)
 {
  RequirePreparedSource(Source,OriginalRunId,Contract);
  if(OriginalRunId==Guid.Empty||PortfolioId<=0||FundId<=0||BookId<=0||GrantId==Guid.Empty||OwnerGeneration==Guid.Empty||
   RecoveryOperationId==Guid.Empty||CloseDecisionId==Guid.Empty||RetirementOperationId==Guid.Empty||OpeningOperationId==Guid.Empty||OpeningDecisionId==Guid.Empty||
   OpeningOrderId<=0||TradeId<=0||OriginalBrokerOwnerEpoch<=0||MinimumBrokerCommitRevision<=0||RecoveryBusinessUtc.Kind!=DateTimeKind.Utc||
   Lane!=$"Emulator/{Uri.EscapeDataString(Account)}/ES/Daily"||grant.GrantId!=GrantId||grant.OwnerGeneration!=OwnerGeneration||grant.PortfolioId!=PortfolioId||
   grant.FundId!=FundId||grant.BookId!=BookId||grant.AccountAlias!=Account||grant.ExactContract!=Contract||grant.Lane!=Lane||grant.CommittedEventId<=0||
   !profile.Enabled||profile.GrantId!=GrantId||profile.OwnerGeneration!=OwnerGeneration||profile.ExactContract!=Contract||profile.PolicyManifestHash!=grant.PolicyHash)
   throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_BINDING_REQUIRED");
 }
 public static void RequirePreparedSource(EsDailyRamSourceIdentity source,Guid runId,string contract)
 {
  source?.Validate();
  if(source is null||source.Kind!=EsDailyRamSourceKind.PreparedHistorical||runId==Guid.Empty||source.RunId!=runId||source.SourceEpoch==Guid.Empty||source.Session.Contract!=contract||source.Session.ScopeId!=runId)
   throw new InvalidDataException("RECOVERY.RAM.EXACT_PREPARED_SOURCE_REQUIRED");
 }
 public static void RequireExclusionDeclaration(RamOriginalSubmitterExclusion? proof,Guid runId,WorkerProcessIdentity[] originals)
 {
  if(proof is not{Contract:"RAM.OriginalSubmittersExcluded.v1",PhysicalExclusionComplete:true}||proof.OriginalRunId!=runId||runId==Guid.Empty||
   originals is not{Length:>0}||proof.Originals is null||originals.Any(x=>x.ProcessId<=0||x.ProcessStartedUtcTicks<=0||string.IsNullOrWhiteSpace(x.ExecutablePath)||x.ExecutableSha256.Length!=64)||
   originals.Distinct().Count()!=originals.Length||!proof.Originals.OrderBy(x=>x.ProcessId).SequenceEqual(originals.OrderBy(x=>x.ProcessId)))
   throw new InvalidDataException("RECOVERY.RAM.EXACT_OLD_OWNER_EXCLUSION_REQUIRED");
 }
 public void RequireOriginalPinsAndPhysicalExclusion()
 {
  foreach(var pin in new[]{OriginalLedger,OriginalGrant,OriginalProfile,OriginalReservation,OriginalCheckpoint,OriginalPendingClose,PhysicalExclusion})RamRecoveryFiles.Verify(pin);
  var proof=Read(PhysicalExclusion).Deserialize<RamOriginalSubmitterExclusion>(WorkerV2Files.Json);
  RequireExclusionDeclaration(proof,OriginalRunId,ExcludedOriginalSubmitters);
  foreach(var original in ExcludedOriginalSubmitters)
  {
   try{using var process=Process.GetProcessById(original.ProcessId);if(!process.HasExited&&process.StartTime.ToUniversalTime().Ticks==original.ProcessStartedUtcTicks)
    throw new InvalidOperationException("RECOVERY.RAM.ORIGINAL_SUBMITTER_STILL_LIVE");}
   catch(ArgumentException){} // Access errors never prove absence.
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
  var protection=EsDailySnapshotProtectionInput.Read(proposal);var signal=protection.RequireRamSignal();
  if(signal.Identity!=Source||protection.Envelope.Protection!.GrantId!=GrantId||protection.Envelope.Protection.FinancialOwnerGeneration!=OwnerGeneration)
   throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_PROTECTION_REQUIRED");
  var ledger=Read(OriginalLedger);
  if(ledger.GetProperty("AccountAlias").GetString()!=Account||
   ledger.GetProperty("SubmissionOwnerEpoch").GetInt64()!=OriginalBrokerOwnerEpoch||ledger.GetProperty("CommitRevision").GetInt64()!=MinimumBrokerCommitRevision||
   ledger.GetProperty("Quarantines").ValueKind is not JsonValueKind.Null&&ledger.GetProperty("Quarantines").GetArrayLength()!=0)
   throw new InvalidDataException("RECOVERY.PINNED_ORIGINAL_LEDGER_REQUIRED");
 }
 static JsonElement Read(WorkerPinnedFile pin){RamRecoveryFiles.Verify(pin);using var document=JsonDocument.Parse(RamRecoveryFiles.Read(pin.Path,33554432));return document.RootElement.Clone();}
}

public sealed record RamOriginalSubmitterExclusion(string Contract,Guid OriginalRunId,bool PhysicalExclusionComplete,WorkerProcessIdentity[] Originals);
