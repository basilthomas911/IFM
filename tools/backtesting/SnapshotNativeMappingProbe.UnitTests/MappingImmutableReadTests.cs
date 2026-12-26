using Ifm.SnapshotNativeMappingProbe;
using Ifm.SnapshotNativeFeedOwner.UnitTests;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Security.Cryptography;
public sealed class MappingImmutableReadTests
{
 [Fact]public async Task Actual_access_files_reads_exact_admission_archive_definitions_and_image_with_pins()
 {
  using var f=new MappingOwnerGuardsTests.Fixture();var (request,admission)=Materialize(f);
  using var access=new CaseAccessSession(NativeMappingAccess.Policy(request,admission),()=>f.Owner.RequireAdmission());
  foreach(var (cap,path) in new[]{("owned-file",admission.Path),("owned-file",request.OriginalDefinitions.Path),("owned-file",request.PreparedDefinitions.PreparedPath),("native-process",request.Executable.Path),("native-archive",request.Archive.Path)}){
   await using var file=await new CaseAccessFiles(access).OpenImmutableReadAsync(cap,path);Assert.Equal(8,file.Length);var bytes=new byte[8];await file.ReadExactlyAsync(bytes);Assert.Equal(new byte[]{1,2,3,4,5,6,7,8},bytes);
  }
  Assert.False(access.Snapshot().Faulted);
 }
 [Fact]public async Task Old_unpinned_admission_rule_fails_actual_immutable_actuator_before_native_start()
 {
  using var f=new MappingOwnerGuardsTests.Fixture();var (request,admission)=Materialize(f);var policy=NativeMappingAccess.Policy(request,admission);
  policy=policy with{Rules=policy.Rules.Select(r=>r.Destination==admission.Path?r with{Bytes=null,Sha256=null}:r).ToArray()};using var access=new CaseAccessSession(policy,()=>f.Owner.RequireAdmission());
  var error=await Assert.ThrowsAsync<CaseAccessException>(()=>new CaseAccessFiles(access).OpenImmutableReadAsync("owned-file",admission.Path));Assert.Equal("ACCESS.FILE.IMMUTABLE_PIN_REQUIRED",error.Code);Assert.True(access.Snapshot().Faulted);
 }
 static (Ifm.SnapshotNativeFeedOwner.NativeFeedOwnedRequest,WorkerPinnedFile) Materialize(MappingOwnerGuardsTests.Fixture f)
 {
  byte[] bytes=[1,2,3,4,5,6,7,8];var h=Convert.ToHexStringLower(SHA256.HashData(bytes));var r=f.Request;
  foreach(var path in new[]{r.Executable.Path,r.Archive.Path,r.OriginalDefinitions.Path,r.PreparedDefinitions.PreparedPath})File.WriteAllBytes(path,bytes);
  var a=Path.Combine(r.MutableDirectory,"admission.json");File.WriteAllBytes(a,bytes);
  return (r with{Executable=r.Executable with{Sha256=h},Archive=r.Archive with{Sha256=h},OriginalDefinitions=r.OriginalDefinitions with{Sha256=h},PreparedDefinitions=r.PreparedDefinitions with{PreparedSha256=h,SourceSha256=h}},new(a,8,h));
 }
}
