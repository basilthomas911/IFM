using System.Text.Json;
using Ifm.SnapshotNativeMappingProbe;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
public sealed class AuthoredNativeMappingGuardTests
{
 [Fact]public void Exact_authored_v3_packet_has_UTC_offsets_and_passes_actual_structure_guard_without_source_effects()
 {
  var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../.artifacts/sp16/native-mapping-owned-recipe-v3"));
  var json=new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
  var packet=JsonSerializer.Deserialize<NativeMappingInvocation>(File.ReadAllBytes(Path.Combine(root,"invocation.json")),json)!;
  var admission=JsonSerializer.Deserialize<NativeMappingAdmission>(File.ReadAllBytes(Path.Combine(root,"root-admission-DRAFT.json")),json)!;var request=packet.Request;
  Assert.Equal(TimeSpan.Zero,request.InitialUtc.Offset);Assert.Equal(TimeSpan.Zero,request.BusinessStartUtc.Offset);Assert.Equal(TimeSpan.Zero,request.EndExclusiveUtc.Offset);
  Assert.Equal(new DateTimeOffset(2026,11,3,23,0,0,TimeSpan.Zero),request.InitialUtc);Assert.False(admission.RootAdmitted);
  var profile=SupervisionProfile.Read(File.ReadAllBytes(packet.PhysicalProfile.Path),packet.PhysicalProfile.Sha256);
  using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),request.SubmittedRequestSha256,DateTimeOffset.UtcNow,profile).BindRun(request.RunId,request.Generation),_=>{});
  var clock=new ReplayTimeProvider(request.InitialUtc,new(request.RunId,request.Generation),64);var barrier=new ReplayCausalBarrier(clock.Identity,4096);
  using var access=new CaseAccessSession(new(1,new(request.RunId,request.Generation,request.ControllerEpoch,request.SubmittedRequestSha256,request.CaseSha256),[new("owned-file","read",root,true)]),()=>owner.RequireAdmission());
  var falseError=Assert.Throws<InvalidDataException>(()=>NativeMappingOwnerGuards.Require(request,owner,access,clock,barrier,admission,OwnedNativeMappingSession.RequestSha256(request)));Assert.Contains("NOT_ADMITTED",falseError.Message);
  // Positive structural control only: no session/driver/native/archive actuator is constructed or called.
  NativeMappingOwnerGuards.Require(request,owner,access,clock,barrier,admission with{Schema="IFM.SP16.NativeMappingAdmission.v2",RootAdmitted=true,NativeHistoryInitialization=OwnedNativeMappingSession.EmptyHistoryMode},OwnedNativeMappingSession.RequestSha256(request));
  Assert.Empty(access.Snapshot().OriginalReceipts);Assert.False(admission.RootAdmitted);
 }
}

