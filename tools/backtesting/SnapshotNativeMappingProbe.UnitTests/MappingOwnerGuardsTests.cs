using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeMappingProbe;
using System.Security.Cryptography;
using Ifm.SnapshotNativeFeedDriver;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace Ifm.SnapshotNativeFeedOwner.UnitTests;
public sealed class MappingOwnerGuardsTests
{
 [Fact]public void False_admitted_recipe_rejects_before_any_native_archive_or_process_effect()
 {using var f=new Fixture();var error=Assert.Throws<InvalidDataException>(()=>f.Check(f.Request,f.Admission with{RootAdmitted=false}));Assert.Contains("NOT_ADMITTED",error.Message);Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Fact]public void Financial_permission_cannot_be_mapped_to_nonfinancial_feed_owner()
 {using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Check(f.Request,f.Admission with{FinancialExecutionPermitted=true}));Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Fact]public void Actual_original_owner_identity_is_preserved_without_renewing_deadline()
 {using var f=new Fixture();var before=f.Owner.Identity;f.Check(f.Request,f.Admission);Assert.Equal(before,f.Owner.Identity);Assert.Equal(f.Request.RunId,f.Owner.Identity.RunId);Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Theory][InlineData("Run")][InlineData("Generation")][InlineData("Controller")][InlineData("NativeEpoch")][InlineData("Submitted")][InlineData("Case")]
 public void Foreign_scope_rejects_before_source_effect(string dimension)
 {using var f=new Fixture();var r=dimension switch{"Run"=>f.Request with{RunId=Guid.NewGuid()},"Generation"=>f.Request with{Generation=2},"Controller"=>f.Request with{ControllerEpoch=2},"NativeEpoch"=>f.Request with{NativeEpoch=Guid.NewGuid()},"Submitted"=>f.Request with{SubmittedRequestSha256=new('b',64)},_=>f.Request with{CaseSha256=new('b',64)}};var error=Assert.Throws<InvalidDataException>(()=>f.Check(r,f.For(r)));Assert.Contains("ORIGINAL_IDENTITY",error.Message);Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Theory][InlineData("Capacity")][InlineData("Window")][InlineData("Source")][InlineData("Executable")]
 public void Invalid_source_recipe_rejects_without_native_apply_or_archive_read(string dimension)
 {using var f=new Fixture();var r=dimension switch{"Capacity"=>f.Request with{MaximumPrefixFrames=4097},"Window"=>f.Request with{BusinessStartUtc=f.Request.InitialUtc},"Source"=>f.Request with{Source=f.Request.Source with{Instrument=0}},_=>f.Request with{Executable=f.Request.Executable with{Bytes=134217729}}};var error=Assert.Throws<InvalidDataException>(()=>f.Check(r,f.For(r)));Assert.DoesNotContain("NOT_ADMITTED",error.Message);Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Theory][InlineData("SourceHash")][InlineData("PreparedSize")][InlineData("Provider")]
 public void Definition_lineage_cannot_be_filled_from_unpinned_or_guessed_metadata(string dimension)
 {using var f=new Fixture();var r=dimension switch{"SourceHash"=>f.Request with{PreparedDefinitions=f.Request.PreparedDefinitions with{SourceSha256=new('b',64)}},"PreparedSize"=>f.Request with{PreparedDefinitions=f.Request.PreparedDefinitions with{PreparedLength=67108865}},_=>f.Request with{ProviderSymbol=""}};var error=Assert.Throws<InvalidDataException>(()=>f.Check(r,f.For(r)));Assert.Contains("DEFINITION_BINDING",error.Message);Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Fact]public void Admission_cannot_substitute_a_different_request_hash()
 {using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Check(f.Request,f.Admission with{RequestSha256=new('b',64)}));Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 [Fact]public void Closed_original_owner_cannot_be_replaced_with_fresh_profile_time()
 {using var f=new Fixture();var before=f.Owner.Identity;f.Owner.SealAdmission("TEST.ORIGINAL_ATTEMPT_CLOSED");Assert.Throws<SupervisionException>(()=>f.Check(f.Request,f.Admission));Assert.Equal(before,f.Owner.Identity);}
 [Fact]public async Task Existing_archive_owner_checks_exact_bytes_and_retains_original_immutable_handle()
 {var directory=Path.Combine(Path.GetTempPath(),"ifm-sp16-archive-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);var path=Path.Combine(directory,"source.dbn");var bytes=new byte[]{1,2,3,4,5,6,7,8};await File.WriteAllBytesAsync(path,bytes);try
  {var sha=Convert.ToHexStringLower(SHA256.HashData(bytes));await using(var held=await VerifiedReplayArchive.OpenAsync(path,bytes.Length,sha,default)){Assert.Equal(sha,held.Sha256);Assert.Equal(bytes.Length,held.Length);Assert.Equal(0,held.Input.Position);if(OperatingSystem.IsWindows())Assert.Throws<IOException>(()=>File.Open(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite));}
   await Assert.ThrowsAsync<InvalidDataException>(()=>VerifiedReplayArchive.OpenAsync(path,bytes.Length,new('a',64),default));}
  finally{File.Delete(path);Directory.Delete(directory);}}
 [Fact]public void Unspecified_native_history_phase_is_rejected_before_any_source_effect()
 {using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Check(f.Request,f.Admission with{NativeHistoryInitialization="Unspecified"}));Assert.Empty(f.Access.Snapshot().OriginalReceipts);}
 internal sealed class Fixture:IDisposable
 {
  static readonly string Sha=new('a',64);const long MiB=1048576;public readonly AttemptSupervisor Owner;public readonly CaseAccessSession Access;
  public readonly ReplayTimeProvider Clock;public readonly ReplayCausalBarrier Barrier;public readonly NativeFeedOwnedRequest Request;public readonly NativeMappingAdmission Admission;
  readonly string root=Path.Combine(Path.GetTempPath(),"ifm-sp16-owner-"+Guid.NewGuid().ToString("N"));
  public Fixture(){Directory.CreateDirectory(root);var run=Guid.NewGuid();var generation=new ReplayGeneration(run,1);var start=new DateTimeOffset(2026,11,4,14,29,0,TimeSpan.Zero);Clock=new(start,generation,32);Barrier=new(generation,32);
   var p=new SupervisionProfile(Sha,"SP16.Guards",600,60,100,300,120,180,30,15,10000,64*MiB,64,4096*MiB,64,10240*MiB,5120*MiB,2048*MiB,1024*MiB,500,4*MiB,100,new(1,1,100,1000,1,1,100,100,100,100),10000,10000);
   Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),Sha,DateTimeOffset.UtcNow,p).BindRun(run,1),_=>{});
   Access=new(new(1,new(run,1,1,Sha,Sha),[new("owned-file","read",root,true)]),()=>Owner.RequireAdmission());
   Request=new(run,1,1,Clock.WorkerGenerationId,Sha,Sha,new(Path.Combine(root,"native.exe"),8,Sha),new(Path.Combine(root,"source.dbn"),8,Sha),"GLBX.MDP3",root,new NativeFeedSourceBinding("ES.MBP10",1,1234,1,"ES20261218",new(2026,11,4),250000000),start,start.AddMinutes(1),start.AddMinutes(2),1024,100,100,"ESZ6",new(Path.Combine(root,"definitions.dbn"),8,Sha),new("GLBX.MDP3",Sha,Path.Combine(root,"definitions.jsonl"),8,Sha),TimeSpan.FromSeconds(5).Ticks);
   Admission=new("IFM.SP16.NativeMappingAdmission.v2",true,true,"NativeMappingOnly",OwnedNativeMappingSession.RequestSha256(Request),false,OwnedNativeMappingSession.EmptyHistoryMode);
  }
  public NativeMappingAdmission For(NativeFeedOwnedRequest request)=>Admission with{RequestSha256=OwnedNativeMappingSession.RequestSha256(request)};
  public void Check(NativeFeedOwnedRequest request,NativeMappingAdmission admission)=>NativeMappingOwnerGuards.Require(request,Owner,Access,Clock,Barrier,admission,OwnedNativeMappingSession.RequestSha256(request));
  public void Dispose(){Access.Dispose();Owner.Dispose();foreach(var path in new[]{Request.Executable.Path,Request.Archive.Path,Request.OriginalDefinitions.Path,Request.PreparedDefinitions.PreparedPath,Path.Combine(root,"admission.json")})if(File.Exists(path))File.Delete(path);Directory.Delete(root);}
 }
}

