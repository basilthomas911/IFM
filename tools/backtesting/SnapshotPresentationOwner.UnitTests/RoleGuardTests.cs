using Ifm.SnapshotPresentationOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Text.Json;
namespace SnapshotPresentationOwner.UnitTests;
public class RoleGuardTests
{
 static string Root(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(!File.Exists(Path.Combine(d.FullName,".artifacts","sp11b","actual-normal-restored-shared-offline-verification-v2.json")))d=d.Parent??throw new DirectoryNotFoundException();return d.FullName;}
 static WorkerPinnedFile Pin(string p){var b=File.ReadAllBytes(p);return new(Path.GetFullPath(p),b.Length,WorkerV2Files.Hash(b));}
 [Fact]public void ActualAcceptedArchiveHasIndependentOriginalPinAndExact28_4_20_4()
 {
  var path=Path.Combine(Root(),".artifacts/sp11b/actual-normal-restored-shared-offline-verification-v2.json");using var v=JsonDocument.Parse(File.ReadAllBytes(path));var a=v.RootElement.GetProperty("Inputs").EnumerateArray().Single(x=>x.GetProperty("Path").GetString()!.EndsWith("complete-postgres-original.dump"));var pin=new WorkerPinnedFile(a.GetProperty("Path").GetString()!,a.GetProperty("Bytes").GetInt64(),a.GetProperty("Sha256").GetString()!);WorkerV2Files.Verify(pin);PresentationComponentProfile.ValidateRecordedArchive(pin,Pin(path));
 }
 [Theory][InlineData(0)][InlineData(33554433)]public void ArchiveLengthBoundRejectsBeforeReading(long length)=>Assert.Throws<InvalidDataException>(()=>PresentationComponentProfile.ValidateRecordedArchive(new("missing.dump",length,new('a',64)),new("missing.json",1,new('b',64))));
 [Theory][InlineData(0)][InlineData(134217729)]public void NativeImageLengthBoundRejectsBeforeReading(long length)=>Assert.Throws<InvalidDataException>(()=>PresentationComponentProfile.ValidateNativeInput(new("missing.exe",length,new('a',64)),new("missing.json",1,new('b',64))));
 [Fact]public void MissingJoinedOrActualNativeResultCannotBeSuccess(){var e=new PresentationInvocationEvidence("NormalPresentationInvocationEvidence.v1","PresentationComplete",null,false,null,true,true,10,0,null,true,false,false);Assert.False(PresentationInvocationRunner.Successful(e));}
 [Fact]public void OldAuditResultIsNotInterchangeableWithQueryUiResult(){var e=new PresentationInvocationEvidence("NormalAuditInvocationEvidence.v1","PresentationComplete",null,true,null,true,true,10,0,new("missing",1,new('a',64)),true,false,false);Assert.False(PresentationInvocationRunner.Successful(e));}
 [Fact]public void FinancialPermissionAndAnyWriteAttemptRemainFailure(){var e=new PresentationInvocationEvidence("NormalPresentationInvocationEvidence.v1","PresentationComplete",null,true,null,true,true,10,1,new("missing",1,new('a',64)),true,false,true);Assert.False(PresentationInvocationRunner.Successful(e));}
 [Fact]public void ActualExecuteAndStaticValidationShareExactAdmissionPredicate()
 {
  var path=Path.Combine(Root(),".artifacts/sp17/owned-presentation-component-v4-20261220T081137274703Z/root-admission-DRAFT.json");var a=PresentationComponentValidation.ReadAdmission(Pin(path),false);
  Assert.Throws<InvalidDataException>(()=>PresentationComponentValidation.RequireAdmission(a,true));
  PresentationComponentValidation.RequireAdmission(a with{RootAdmitted=true},true); // Controlled in-memory predicate only; no TRUE admission artifact or execution.
  Assert.Throws<InvalidDataException>(()=>PresentationComponentValidation.RequireAdmission(a with{RootAdmitted=true,Contract="PresentationOwnerAdmission.v1"},true));
  Assert.Throws<InvalidDataException>(()=>PresentationComponentValidation.RequireAdmission(a with{RootAdmitted=true,NormalEnvironment="Development"},true));
 }
}
