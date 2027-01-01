using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStorePostgresTests
{
 [PrivatePreparedPostgresFact] public async Task Actual_transactions_reuse_payloads_and_preserve_selection_on_failure()
 {
  await using var ds=Source();await BacktestingPreparedStoreSchema.InstallAsync(ds);await VerifyCounts(ds,0,0);
  var store=new BacktestingPreparedStore(ds);var d=Definition(ProfileA);var p1=Payload(d,Day);var p2=Payload(d,Day.AddDays(1));
  var c=new BacktestingPreparedSavedConfiguration(d,[Reference(p1),Reference(p2)],Day,["MorningBull"]);
  var first=await store.SaveCompletedAsync(0,c,[p1,p2]);Assert.Equal(1,first.SelectionVersion);await VerifyCounts(ds,1,2);
  var reopened=new BacktestingPreparedStore(ds);Assert.True(BacktestingPreparedStore.Same(c,(await reopened.LoadSelectedAsync())!.Configuration));Assert.Equal(BacktestingPreparedPayloadEncoding.Encode(p1),BacktestingPreparedPayloadEncoding.Encode(await reopened.LoadSessionAsync(ProfileA,1,Day)));
  var noOp=await store.SaveCompletedAsync(1,c,[]);Assert.Equal(1,noOp.SelectionVersion);await VerifyCounts(ds,1,2);
  var metadata=c with{Definition=d with{Name="Renamed"},SelectedStrategies=["MorningBear"]};
  var renamed=await store.SaveCompletedAsync(1,metadata,[]);Assert.Equal(2,renamed.SelectionVersion);await VerifyCounts(ds,1,2);
  var changed=p1 with{FaultInputs=[new("BeforeSource","ControlledMissing",1,"InputUnavailable")]};
  var next=metadata with{Definition=metadata.Definition with{Revision=2},Sessions=[Reference(changed),Reference(p2)]};
  var updated=await store.SaveCompletedAsync(2,next,[changed]);Assert.Equal(3,updated.SelectionVersion);await VerifyCounts(ds,2,3);
  Assert.Equal(c.Sessions[1].PayloadSha256,updated.Configuration.Sessions[1].PayloadSha256);
  // The first new payload is inserted, then the second missing reference fails. Both data and pointer must roll back.
  var abandoned=changed with{FaultInputs=[new("BeforeSource","ControlledMissingAgain",1,"InputUnavailable")]};
  var broken=next with{Definition=next.Definition with{Revision=3},Sessions=[Reference(abandoned),Reference(p2) with{PayloadSha256=new string('f',64)}]};
  var failed=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>store.SaveCompletedAsync(3,broken,[abandoned]));Assert.Equal("BACKTEST.SETUP.PREPARED_REFERENCE_UNAVAILABLE",failed.Message);
  await VerifyCounts(ds,2,3);Assert.Equal(3,(await reopened.LoadSelectedAsync())!.SelectionVersion);
  await Assert.ThrowsAsync<BacktestingControlFailure>(()=>store.SaveCompletedAsync(2,next,[]));await VerifyCounts(ds,2,3);
  var other=new BacktestingPreparedSavedConfiguration(Definition(ProfileB),[Reference(p1),Reference(p2)],Day,["MorningBull"]);
  var selectedB=await store.SaveCompletedAsync(3,other,[]);Assert.Equal(4,selectedB.SelectionVersion);
  var old=await store.SelectAsync(4,ProfileA,1,Day,["MorningBull"]);Assert.Equal(5,old.SelectionVersion);
  async Task<bool> Compete(Guid id,long revision)
  {try{await new BacktestingPreparedStore(ds).SelectAsync(5,id,revision,Day,["MorningBull"]);return true;}catch(BacktestingControlFailure e)when(e.Message=="BACKTEST.SETUP.SELECTION_REVISION_CONFLICT"){return false;}}
  var results=await Task.WhenAll(Compete(ProfileA,2),Compete(ProfileB,1));Assert.Single(results,x=>x);Assert.Equal(6,(await store.LoadSelectedAsync())!.SelectionVersion);
  var final=await store.SelectAsync(6,ProfileA,2,Day,["MorningBull"]);Assert.InRange(final.SelectionVersion,6,7);await VerifyCounts(ds,3,3);
  Assert.Equal(2,final.Configuration.Definition.Revision);Assert.Equal("Renamed",final.Configuration.Definition.Name);
 }
 [PrivatePreparedPostgresFact] public async Task Reopen_after_root_database_restart_reads_completed_selection_only()
 {
  await using var ds=Source();var store=new BacktestingPreparedStore(ds);var selected=await store.LoadSelectedAsync();Assert.NotNull(selected);
  Assert.Equal(ProfileA,selected!.Configuration.Definition.ProfileId);Assert.Equal(2,selected.Configuration.Definition.Revision);Assert.Equal("Renamed",selected.Configuration.Definition.Name);Assert.InRange(selected.SelectionVersion,6,7);
  var payload=await store.LoadSessionAsync(ProfileA,2,Day);Assert.Equal("ControlledMissing",Assert.Single(payload.FaultInputs).Mode);await VerifyCounts(ds,3,3);
 }
}
