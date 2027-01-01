using System.Text.Json.Serialization;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using Ifm.SnapshotNormalQualification;
namespace Ifm.SnapshotFinancialOwnedComposition;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialCompositionRecipe(int Version,string Contract,string Classification,FinancialOwnedSubject Subject,
 WorkerPinnedFile Provisioning,WorkerPinnedFile InitialObservationScope,WorkerPinnedFile AccessPolicy,WorkerPinnedFile PreparationRecipe,
 WorkerPinnedFile RawSourceIndex,WorkerPinnedFile EmulatorRecipe,WorkerPinnedFile CaseSetupBlueprint,
 string OriginalPreparedOwnerRoot,string AllowedOriginalInputRoot,long InitialOriginalNanoseconds,
 long PreparationLastRawOrdinal,long FirstActionRawOrdinal,long FinalDeclaredRawOrdinal,
 Guid OpeningOperationId,Guid OpeningSourceEventId,Guid QualificationOperationId,Guid StandingGrantId,Guid FinancialOwnerGeneration,
 EsDailyJournalReadLimits JournalLimits,NormalAuditTransportLimits Transport,int MaximumActorConcurrency,
 int MaximumCausalMessages,int MaximumCausalDestinations,int MaximumClockTimers,int MaximumClockCallbacks,
 int MaximumAssembledEvents,long MaximumAssembledBytes,int MaximumFailureCharacters,int MaximumCalibrationBytes,int MaximumCalibrationRows,
 bool FinancialReadinessGranted=false,bool DevelopmentResources=false,bool FullFeedIntegration=false);
public sealed record FinancialOriginalRawRow(long OriginalRawOrdinal,long EventNs,long ReceiveNs,long AvailableNs,string OriginalRecordSha256);
public sealed record FinancialOriginalRawIndex(int Version,string Contract,string SourceSha256,FinancialOriginalRawRow[] Rows);
public static class FinancialCompositionRecipeRules
{
 public static void Validate(FinancialCompositionRecipe r,FinancialOwnedSubject subject)
 {
  if(r.Version!=1||r.Contract!="FinancialOwnedComposition.v1"||r.Classification!="SyntheticControlled"||r.Subject!=subject||r.InitialOriginalNanoseconds<=0||r.PreparationLastRawOrdinal<1||r.PreparationLastRawOrdinal>=4096||r.FirstActionRawOrdinal!=r.PreparationLastRawOrdinal+1||r.FinalDeclaredRawOrdinal<r.FirstActionRawOrdinal||r.FinalDeclaredRawOrdinal>4096||r.OpeningOperationId==Guid.Empty||r.OpeningSourceEventId==Guid.Empty||r.QualificationOperationId==Guid.Empty||r.StandingGrantId==Guid.Empty||r.FinancialOwnerGeneration==Guid.Empty||r.FinancialReadinessGranted||r.DevelopmentResources||r.FullFeedIntegration||r.MaximumActorConcurrency is <1 or >8||r.MaximumCausalMessages is <1 or >100000||r.MaximumCausalDestinations is <1 or >4096||r.MaximumClockTimers is <1 or >65536||r.MaximumClockCallbacks is <1 or >65536||r.MaximumAssembledEvents is <1 or >65536||r.MaximumAssembledBytes is <1 or >134217728||r.MaximumFailureCharacters is <1 or >4096||r.MaximumCalibrationBytes is <1 or >1048576||r.MaximumCalibrationRows is <1 or >4096||!Path.IsPathFullyQualified(r.OriginalPreparedOwnerRoot)||!Path.IsPathFullyQualified(r.AllowedOriginalInputRoot))throw new InvalidDataException("FINANCIAL.COMPOSITION.EXPLICIT_CLOSED_FALSE_RECIPE_REQUIRED");
  r.JournalLimits.Validate();if(r.JournalLimits.MaximumFrames<r.FinalDeclaredRawOrdinal)throw new InvalidDataException("FINANCIAL.COMPOSITION.DECLARED_SOURCE_EXCEEDS_JOURNAL_POLICY");
 }
 public static void RequireOriginalSourceIndex(FinancialCompositionRecipe r,FinancialOriginalRawIndex index)
 {
  if(index.Version!=1||index.Contract!="FinancialOriginalRawIndex.v1"||index.SourceSha256 is not{Length:64}||index.Rows.Length!=r.FinalDeclaredRawOrdinal||index.Rows[0].OriginalRawOrdinal!=1||index.Rows[0].AvailableNs!=r.InitialOriginalNanoseconds||index.Rows.Select(x=>x.OriginalRawOrdinal).Where((n,i)=>n!=i+1).Any()||index.Rows.Any(x=>x.AvailableNs<Math.Max(x.EventNs,x.ReceiveNs))||index.Rows.Zip(index.Rows.Skip(1)).Any(x=>x.First.AvailableNs>x.Second.AvailableNs))throw new InvalidDataException("FINANCIAL.COMPOSITION.FIRST_RAW_AND_DECLARED_CONTIGUOUS_SOURCE_REQUIRED");
 }
}
