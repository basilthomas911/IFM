using System.Text;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class HeldVerifiedReadTests:IDisposable
{
 readonly string root=Path.Combine(Path.GetTempPath(),"ifm-held-control-"+Guid.NewGuid().ToString("N"));
 LegacyControlInventory Inventory()=>LegacyControlInventory.Parse(Encoding.UTF8.GetBytes(VersionedControlStoreTests.Export().ToJsonString()));
 [Fact]public void Repeated_fences_reuse_only_locked_verified_files_and_leave_head_and_owner_fresh()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);var expected=store.ReadCurrent(owner);var before=store.CurrentReadMeasurements;
  for(var i=0;i<100;i++){var actual=store.ReadCurrent(owner);Assert.Equal(expected.Revision,actual.Revision);Assert.Equal(expected.Epoch,actual.Epoch);}
  Assert.Equal(100,store.CurrentReadMeasurements.Attempts-before.Attempts);if(OperatingSystem.IsWindows()){Assert.Equal(before.FullEnvelopeReads,store.CurrentReadMeasurements.FullEnvelopeReads);Assert.True(store.ImmutableReadReuseMeasurements.FilesHeld);Assert.True(store.ImmutableReadReuseMeasurements.Reuses>=100);}
  store.Commit(owner,expected.Revision,new JsonObject{["UserStopRequested"]=true});Assert.True(store.ReadCurrent(owner).State["UserStopRequested"]!.GetValue<bool>());Assert.True(store.CurrentReadMeasurements.FullEnvelopeReads>before.FullEnvelopeReads);
 }
 [Theory][InlineData("snapshots")][InlineData("inventories")]public void Held_proof_cannot_be_mutated_or_replaced_and_is_released_with_owner(string folder)
 {
  if(!OperatingSystem.IsWindows())return;var store=VersionedControlStore.Open(root,Inventory());var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);var head=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"head.json")))!;
  var path=folder=="snapshots"?Path.Combine(root,folder,head["Sha256"]!.GetValue<string>()+".json"):Directory.GetFiles(Path.Combine(root,folder)).Single();
  Assert.Throws<IOException>(()=>File.WriteAllText(path,"tamper"));Assert.Throws<IOException>(()=>File.Delete(path));owner.Dispose();Assert.False(store.ImmutableReadReuseMeasurements.FilesHeld);File.WriteAllText(path,"post-owner-test-only");
 }
 [Fact]public void Corrupt_fresh_head_is_rejected_even_when_immutable_content_was_cached()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);var path=Path.Combine(root,"head.json");var text=File.ReadAllText(path);File.WriteAllText(path,text.Insert(1,"\"Version\":999,"));Assert.Equal("CONTROL.STORE.DUPLICATE_JSON_FIELD",Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(owner)).Code);
 }
 [Fact]public void A_previous_verified_head_cannot_be_replayed_after_observing_new_stop_revision()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);var before=store.ReadCurrent(owner);var path=Path.Combine(root,"head.json");var old=File.ReadAllText(path);store.Commit(owner,before.Revision,new JsonObject{["Stop"]=true});Assert.True(store.ReadCurrent(owner).State["Stop"]!.GetValue<bool>());File.WriteAllText(path,old);Assert.Equal("CONTROL.STORE.OBSERVED_HEAD_REGRESSION",Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(owner)).Code);Assert.False(store.ImmutableReadReuseMeasurements.FilesHeld);
 }
 [Fact]public void Disposed_or_foreign_owner_cannot_create_or_reuse_a_positive_view()
 {
  var store=VersionedControlStore.Open(root,Inventory());var first=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(first);first.Dispose();Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(first));Assert.False(store.ImmutableReadReuseMeasurements.FilesHeld);using var next=store.AcquireOwner(Guid.NewGuid(),1);Assert.Equal(2,store.ReadCurrent(next).Epoch);Assert.Throws<ControlStoreException>(()=>store.RequireCurrent(first));
 }
 [Fact]public void Same_revision_different_hash_rejects_without_serving_previously_authorized_content()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);var path=Path.Combine(root,"head.json");var head=JsonNode.Parse(File.ReadAllText(path))!;head["Sha256"]=new string('b',64);File.WriteAllText(path,head.ToJsonString());Assert.Equal("CONTROL.STORE.OBSERVED_HEAD_REGRESSION",Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(owner)).Code);Assert.False(store.ImmutableReadReuseMeasurements.FilesHeld);
 }
 [Fact]public void Invalid_new_head_does_not_make_previous_permissive_revision_trusted_again()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);var path=Path.Combine(root,"head.json");var original=File.ReadAllText(path);var head=JsonNode.Parse(original)!;head["Revision"]=head["Revision"]!.GetValue<long>()+1;head["Sha256"]=new string('b',64);File.WriteAllText(path,head.ToJsonString());Assert.Throws<FileNotFoundException>(()=>store.ReadCurrent(owner));Assert.False(store.ImmutableReadReuseMeasurements.FilesHeld);File.WriteAllText(path,original);Assert.Equal("CONTROL.STORE.OBSERVED_HEAD_REGRESSION",Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(owner)).Code);
 }
 [Fact]public void Bounded_stage_measurements_record_every_real_head_and_owner_check_during_immutable_reuse()
 {
  var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);var before=store.ReadStageMeasurements.ToDictionary(s=>s.Stage);
  for(var i=0;i<5;i++)store.ReadCurrent(owner);
  var after=store.ReadStageMeasurements;Assert.Equal(8,after.Length);foreach(var actual in after){var prior=before[actual.Stage];Assert.Equal(5,actual.Calls-prior.Calls);Assert.True(actual.TotalElapsedNanoseconds>=prior.TotalElapsedNanoseconds);Assert.True(actual.MaximumElapsedNanoseconds>=prior.MaximumElapsedNanoseconds);}
 }
 [Fact]public void Owner_path_proof_pins_directory_identity_but_permits_normal_child_and_atomic_head_updates()
 {
  if(!OperatingSystem.IsWindows())return;var store=VersionedControlStore.Open(root,Inventory());var owner=store.AcquireOwner(Guid.NewGuid(),0);Assert.True(store.OwnerPathProofMeasurements.Held);Assert.InRange(store.OwnerPathProofMeasurements.AnchoredDirectories,1,64);
  var state=store.ReadCurrent(owner);File.WriteAllText(Path.Combine(root,"independent-child.txt"),"allowed child");store.Commit(owner,state.Revision,new JsonObject{["Stop"]=true});Assert.True(store.ReadCurrent(owner).State["Stop"]!.GetValue<bool>());
  Assert.Throws<IOException>(()=>Directory.Move(root,root+"-replacement"));Assert.True(store.OwnerPathProofMeasurements.FreshDirectLeafChecks>0);owner.Dispose();Assert.False(store.OwnerPathProofMeasurements.Held);Directory.Move(root,root+"-replacement");Directory.Move(root+"-replacement",root);
 }
 [Fact]public void Disappearing_mutation_lock_is_not_silently_recreated_under_an_active_path_proof()
 {
  if(!OperatingSystem.IsWindows())return;var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);Assert.True(store.OwnerPathProofMeasurements.Held);var path=Path.Combine(root,"mutation.lock");File.Delete(path);Assert.Throws<FileNotFoundException>(()=>store.ReadCurrent(owner));Assert.False(File.Exists(path));
 }
 [Fact]public void Owned_ancestor_directory_cannot_be_replaced_while_child_namespace_owner_is_active()
 {
  if(!OperatingSystem.IsWindows())return;var parent=Path.Combine(root,"owned-ancestor");var namespaceRoot=Path.Combine(parent,"namespace");var store=VersionedControlStore.Open(namespaceRoot,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);Assert.True(store.OwnerPathProofMeasurements.Held);store.ReadCurrent(owner);Assert.Throws<IOException>(()=>Directory.Move(parent,parent+"-replacement"));Assert.Equal(owner.Epoch,store.ReadCurrent(owner).Epoch);
 }
 [Fact]public void Newly_redirected_mutable_head_leaf_is_rejected_despite_held_ancestry_and_cached_state()
 {
  if(!OperatingSystem.IsWindows())return;var store=VersionedControlStore.Open(root,Inventory());using var owner=store.AcquireOwner(Guid.NewGuid(),0);store.ReadCurrent(owner);Assert.True(store.OwnerPathProofMeasurements.Held);var head=Path.Combine(root,"head.json");var original=File.ReadAllText(head);var target=Path.Combine(root,"owned-head-target");Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"marker.txt"),"untouched");File.Delete(head);
  var start=new System.Diagnostics.ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in new[]{"/c","mklink","/J",head,target})start.ArgumentList.Add(a);using var process=System.Diagnostics.Process.Start(start)!;Assert.True(process.WaitForExit(5000));Assert.Equal(0,process.ExitCode);
  try{Assert.Equal("CONTROL.STORE.REPARSE_POINT",Assert.Throws<ControlStoreException>(()=>store.ReadCurrent(owner)).Code);Assert.Equal("untouched",File.ReadAllText(Path.Combine(target,"marker.txt")));}
  finally{Directory.Delete(head);File.WriteAllText(head,original);}
 }
 public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
