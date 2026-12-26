using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
namespace Ifm.SnapshotFinancialCaseSetup;
public sealed record FinancialCaseSetupSubject(Guid RunId,long ControlGeneration,Guid ClockGeneration,string ResourceScopeSha256)
{
 public void Validate(){if(RunId==Guid.Empty||ControlGeneration<1||ClockGeneration==Guid.Empty||ResourceScopeSha256 is not{Length:64}||ResourceScopeSha256.Any(c=>!char.IsAsciiHexDigitLower(c)))throw new ArgumentException("FINANCIAL.SETUP.OWNED_SUBJECT_REQUIRED");}
 public void RequireCurrent(TimeProvider clock){Validate();if(clock is not IMessageFrameClockIdentity identity||identity.RunId!=RunId||identity.Generation!=ClockGeneration||identity.ReplayFrameId is null||identity.ReplayFrameId==Guid.Empty)throw new InvalidOperationException("FINANCIAL.SETUP.CURRENT_OWNED_CLOCK_FRAME_REQUIRED");}
}
public sealed record FinancialCaseParameterInput(string StepId,ParameterSetVersion Version);
public sealed record FinancialCaseParameterReceipt(string StepId,Guid CreateCommandId,Guid PublishCommandId,ParameterVersionRef Reference,long ActualCatalogRevision);
public sealed record FinancialCaseCatalogPin(CatalogKey Key,string ContentHash);
public sealed record FinancialCaseSetupReceipt(FinancialCaseSetupSubject Subject,FinancialCaseCommittedOpening Opening,
 FinancialCaseParameterReceipt[] Publications,bool PaperOwnerReady,string[] RemainingNormalOwnershipRequirements);
