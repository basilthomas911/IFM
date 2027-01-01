using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Explicit authored setup inputs; this is never opening authority or Ready.</summary>
public sealed record FinancialCaseSetupInstallBinding(WorkerPinnedFile Blueprint,Guid OpeningOperationId,Guid OpeningSourceEventId,Guid QualificationOperationId)
{
 public void Validate(){if(Blueprint.Bytes is <1 or >1048576||!Path.IsPathFullyQualified(Blueprint.Path)||OpeningOperationId==Guid.Empty||OpeningSourceEventId==Guid.Empty||QualificationOperationId==Guid.Empty||new[]{OpeningOperationId,OpeningSourceEventId,QualificationOperationId}.Distinct().Count()!=3)throw new InvalidDataException("FINANCIAL.SETUP.EXPLICIT_DISTINCT_OPERATIONS_AND_PIN_REQUIRED");}
}
