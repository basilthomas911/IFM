using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class HeadPublicationTests
{
 sealed class Fixture:IDisposable
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-head-publication-"+Guid.NewGuid().ToString("N"));public string Head=>Path.Combine(Root,"head.json");public readonly LegacyControlInventory Inventory=LegacyControlInventory.Incomplete("component-no-business");public readonly VersionedControlStore Store;public readonly ControlStoreOwnerLease Owner;public Action? AtReplace;
  public Fixture(){Store=VersionedControlStore.Open(Root,Inventory,p=>{if(p==ControlStoreCrashPoint.BeforeHeadReplace)AtReplace?.Invoke();});Owner=Store.AcquireOwner(Guid.NewGuid(),0);}
  public StoredControlSnapshot Commit()=>Store.Commit(Owner,Store.Read().Revision,new JsonObject{["component"]=Guid.NewGuid().ToString("N")});
  public void Dispose(){Owner.Dispose();if(!Path.GetFullPath(Root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(Root).StartsWith("ifm-head-publication-",StringComparison.Ordinal))throw new InvalidOperationException("cleanup scope");Directory.Delete(Root,true);}
 }
 [Fact]public async Task HeldReaderReleasedWithinOriginalBudgetPublishesSameImmutableHeadExactlyOnce()
 {
  using var f=new Fixture();FileStream? reader=null;Task? release=null;f.AtReplace=()=>{reader=new(f.Head,FileMode.Open,FileAccess.Read,FileShare.Read);release=Task.Run(async()=>{await Task.Delay(80);reader.Dispose();});};var revision=f.Store.Read().Revision;var result=f.Commit();await release!;
  Assert.Equal(revision+1,result.Revision);Assert.Equal(result.Revision,f.Store.Read().Revision);var observed=f.Store.LastHeadPublication!;Assert.Equal("Published",observed.Outcome);Assert.True(observed.ContentionFailures>0);Assert.True(observed.Attempts>1);Assert.Equal(5,observed.Win32Code);Assert.False(File.Exists(observed.TemporaryPath));Assert.Equal(2000,observed.OriginalMutationBudgetMilliseconds);
 }
 [Fact]public void PermanentContentionRetainsOriginalHeadAndPendingEvidenceWithinOriginalBudget()
 {
  using var f=new Fixture();using var reader=new FileStream(f.Head,FileMode.Open,FileAccess.Read,FileShare.Read);var original=File.ReadAllBytes(f.Head);var timer=Stopwatch.StartNew();Assert.Throws<ControlStoreException>(()=>f.Commit());var elapsed=timer.Elapsed;var observation=f.Store.LastHeadPublication!;
  Assert.Equal(original,File.ReadAllBytes(f.Head));Assert.True(File.Exists(observation.TemporaryPath));Assert.Equal(5,observation.Win32Code);Assert.NotEqual("Published",observation.Outcome);Assert.InRange(elapsed.TotalSeconds,1.8,4);reader.Dispose();f.Commit();var retained=f.Store.HeadPublicationMeasurements;Assert.Equal("Published",retained.LastPublication!.Outcome);Assert.Equal(observation,retained.LastFailure);Assert.Equal(5,retained.LastContention!.Win32Code);Assert.Equal(1,retained.Failed);
 }
 [Theory][InlineData(true)][InlineData(false)]public void ChangedHeadOrTemporaryBytesCannotBePromoted(bool head)
 {
  using var f=new Fixture();var original=File.ReadAllBytes(f.Head);f.AtReplace=()=>File.WriteAllText(head?f.Head:Directory.GetFiles(f.Root,"head-*.tmp").Single(),"changed-original");var error=Assert.Throws<ControlStoreException>(()=>f.Commit());Assert.Equal(head?"CONTROL.STORE.HEAD_CHANGED_DURING_PUBLICATION":"CONTROL.STORE.PUBLICATION_CONTENT_CHANGED",error.Code);Assert.NotEqual("Published",f.Store.LastHeadPublication!.Outcome);if(!head)Assert.Equal(original,File.ReadAllBytes(f.Head));
 }
 [Fact]public void DisposedOwnerDuringContentionCannotPublishAfterReaderReleases()
 {
  using var f=new Fixture();var original=File.ReadAllBytes(f.Head);f.AtReplace=()=>f.Owner.Dispose();var error=Assert.Throws<ControlStoreException>(()=>f.Commit());Assert.Equal("CONTROL.OWNER.FENCED",error.Code);Assert.Equal(original,File.ReadAllBytes(f.Head));
 }
 [Fact]public void ReadOnlyDestinationIsNotRetriedOrMisreportedAsTransientSuccess()
 {
  using var f=new Fixture();var original=File.ReadAllBytes(f.Head);f.AtReplace=()=>File.SetAttributes(f.Head,File.GetAttributes(f.Head)|FileAttributes.ReadOnly);try{var error=Assert.Throws<ControlStoreException>(()=>f.Commit());Assert.Equal("CONTROL.STORE.HEAD_NOT_REPLACEABLE",error.Code);Assert.Equal(0,f.Store.LastHeadPublication!.Attempts);Assert.Equal(original,File.ReadAllBytes(f.Head));}finally{File.SetAttributes(f.Head,FileAttributes.Normal);}
 }
 [Fact]public async Task OwnerDisposalAfterAContentionAttemptStillFencesThePendingPublication()
 {
  using var f=new Fixture();var original=File.ReadAllBytes(f.Head);FileStream? reader=null;Task? change=null;f.AtReplace=()=>{reader=new(f.Head,FileMode.Open,FileAccess.Read,FileShare.Read);change=Task.Run(async()=>{await Task.Delay(50);f.Owner.Dispose();reader.Dispose();});};var error=Assert.Throws<ControlStoreException>(()=>f.Commit());await change!;Assert.Equal("CONTROL.OWNER.FENCED",error.Code);Assert.Equal(original,File.ReadAllBytes(f.Head));Assert.True(f.Store.LastHeadPublication!.ContentionFailures>0);
 }
 [Fact]public void StagedSnapshotCorruptionCannotBecomeAuthoritative()
 {
  using var f=new Fixture();var original=File.ReadAllBytes(f.Head);f.AtReplace=()=>{using var pending=JsonDocument.Parse(File.ReadAllBytes(Directory.GetFiles(f.Root,"head-*.tmp").Single()));var hash=pending.RootElement.GetProperty("Sha256").GetString();File.WriteAllText(Path.Combine(f.Root,"snapshots",hash+".json"),"corrupt-staged-snapshot");};var error=Assert.Throws<ControlStoreException>(()=>f.Commit());Assert.Equal("CONTROL.STORE.PUBLICATION_CONTENT_CHANGED",error.Code);Assert.Equal(original,File.ReadAllBytes(f.Head));
 }
 [Fact]public void DirectoryTargetIsNotRetriedOrOverwritten()
 {
  using var f=new Fixture();f.AtReplace=()=>{File.Move(f.Head,f.Head+".original");Directory.CreateDirectory(f.Head);};var error=Assert.Throws<ControlStoreException>(()=>f.Commit());Assert.Equal("CONTROL.STORE.HEAD_NOT_REPLACEABLE",error.Code);Assert.Equal(0,f.Store.LastHeadPublication!.Attempts);Assert.True(Directory.Exists(f.Head));
 }
 [Fact]public async Task ActualReadonlyWorkerFenceAndAtomicWriterObserveOnlyWholeMonotoneHeads()
 {
  using var f=new Fixture();var stop=new CancellationTokenSource();var ready=new TaskCompletionSource();var read=new WorkerReadOnlyControllerFence(new WorkerControllerFenceSubject(Guid.NewGuid(),1,Guid.NewGuid(),new('a',64),new('b',64),f.Root,f.Inventory.Sha256,f.Inventory.AdmissionPolicySha256));
  var reader=Task.Run(()=>{ready.SetResult();long last=-1;while(!stop.IsCancellationRequested){var value=read.ReadCurrent();var revision=value["Revision"]!.GetValue<long>();Assert.True(revision>=last);last=revision;}});await ready.Task;
  try{for(var n=0;n<40;n++)f.Commit();}finally{stop.Cancel();await reader;stop.Dispose();}Assert.Equal(41,f.Store.Read().Revision);
 }
}
