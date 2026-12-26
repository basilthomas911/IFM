using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseControl;
namespace Ifm.FinancialPretradeController;
public sealed record PretradeOsJoin(string Contract,WorkerProcessIdentity Actual,int ExitCode,bool Joined);
public sealed record FinancialPretradeQualificationReceipt(int Version,string Contract,Guid RunId,long Generation,WorkerPinnedFile Package,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,WorkerPinnedFile Clock,WorkerPinnedFile ActualChildResult,WorkerPinnedFile ActualNoExposure,WorkerPinnedFile ActualOsJoin,WorkerPinnedFile ActualLaunch);
/// <summary>Verifies retained actual pretrade evidence. It does not grant lifecycle execution or replace fresh account checks.</summary>
public static class FinancialPretradeQualification
{
 public static FinancialPretradeQualificationReceipt Require(WorkerPinnedFile receiptPin,ControlAttemptAddress expected,WorkerPinnedFile package,WorkerPinnedFile profile,WorkerPinnedFile casePin,WorkerPinnedFile effects,WorkerPinnedFile clock,string evidenceRoot)
 {
  WorkerV2Files.Within(evidenceRoot,receiptPin.Path);WorkerV2Files.Verify(receiptPin);var r=WorkerV2Files.ReadJson<FinancialPretradeQualificationReceipt>(receiptPin.Path,1048576);
  if(r.Version!=1||r.Contract!="FinancialPretradeQualificationReceipt.v1"||r.RunId!=expected.RunId||r.Generation!=expected.Generation||r.Package!=package||r.Profile!=profile||r.Case!=casePin||r.EffectPolicy!=effects||r.Clock!=clock)throw new InvalidDataException("PRETRADE.QUALIFICATION.EXACT_RUNTIME_AND_SUBJECT_REQUIRED");
  foreach(var pin in new[]{package,profile,casePin,effects,clock})WorkerV2Files.Verify(pin);
  foreach(var pin in new[]{r.ActualChildResult,r.ActualNoExposure,r.ActualOsJoin,r.ActualLaunch}){WorkerV2Files.Within(evidenceRoot,pin.Path);WorkerV2Files.Verify(pin);}
  var actual=WorkerV2Files.ReadJson<PretradeChildResult>(r.ActualChildResult.Path,1048576);if(actual.Version!=1||actual.Contract!="FinancialPretradeResult.v1"||actual.RunId!=expected.RunId||actual.Generation!=expected.Generation||actual.WorkerToken==Guid.Empty)throw new InvalidDataException("PRETRADE.QUALIFICATION.ACTUAL_RESULT_REQUIRED");
  foreach(var p in new[]{actual.ActualStartupObservation,actual.ActualFinancialReadback,actual.ActualJoinedOwners}){WorkerV2Files.Within(evidenceRoot,p.Path);WorkerV2Files.Verify(p);}
  FinancialPretradeBoundary.RequireNoExposure(expected,WorkerV2Files.ReadJson<PretradeNoExposure>(r.ActualNoExposure.Path,65536));
  var launch=WorkerV2Files.ReadJson<WorkerProcessIdentity>(r.ActualLaunch.Path,65536);var joined=WorkerV2Files.ReadJson<PretradeOsJoin>(r.ActualOsJoin.Path,65536);if(joined.Contract!="FinancialPretradeOsJoin.v1"||joined.Actual!=launch||!joined.Joined||joined.ExitCode!=0||WorkerV2Files.IsAlive(launch))throw new InvalidDataException("PRETRADE.QUALIFICATION.ACTUAL_SUCCESSFUL_OS_JOIN_REQUIRED");
  return r;
 }
}
