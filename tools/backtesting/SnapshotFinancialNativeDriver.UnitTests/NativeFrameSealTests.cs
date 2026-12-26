using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class NativeClockOwnerTests
{
 static WorkerPinnedFile ControlledReceipt(Fixture f,string name)
 {var p=Path.Combine(f.Root,name);File.WriteAllText(p,"Controlled component receipt only; no runtime readiness or financial proof");var b=File.ReadAllBytes(p);return new(p,b.Length,WorkerV2Files.Hash(b));}
 static WorkerPinnedFile ControlledDualCutReadback(Fixture f,FinancialNativeDrainBoundary drain)
 {
  var header=new FinancialReconciliationReadbackHeader("FinancialReconciliationReadbackHeader.v2",drain.EntrySeal.Subject,drain.EntrySeal,drain,0,true,[],0,true);
  var original=new{Contract="FinancialActualCutReadback.v2",Classification="SyntheticControlled.ComponentOnly.NotFinancialProof",Inputs=new{Subject=drain.EntrySeal.Subject,Cut=drain.EntrySeal.Cut,ActualDrainBoundary=drain},Assessment=new{RemainingPosition=0m,FlatObserved=true,PendingObligations=Array.Empty<string>(),UnconfirmedBrokerWrites=0L,FinancialWritersJoined=true},Header=header};
  var path=Path.Combine(f.Root,"controlled-dual-cut-readback.json");var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(original,WorkerV2Files.Json);File.WriteAllBytes(path,bytes);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));
 }
 static FinancialSealedSourceCut Seal(Fixture f)=>new(new(f.Binding.RunId,3,f.Binding.WorkerGeneration,f.Binding.JournalEpoch,f.Binding.Session.CommandStream,"ControlledPortfolio","ControlledFund","ControlledAccount",f.Binding.Session.Contract),new(f.Clock.GetUtcNow(),f.Work.ReadQuiescentFrameSequence(),"Original.ES",1,1,"NativeSource",[new("Original.ES",1)]),ControlledReceipt(f,"controlled-seal.txt"));
 [Fact]public async Task Atomic_entry_seal_keeps_genuine_exit_feed_running_without_more_entry_callbacks()
 {
  await using var f=new Fixture(true);using var sources=f.Create();var entries=new ControlledEntries(f);var driver=Driver(f,sources,entries);await driver.ProcessOriginalAsync(Input(),default);entries.Seal=Seal(f);var cut=await driver.SealEntryProducerAndReadActualCutAsync(default);
  await driver.ProcessOriginalAsync(Input(2,1300),default);Assert.Equal(1,entries.Calls);Assert.Equal(2,f.Native.InputAcks);Assert.True(driver.CaptureState().EntryProducerSealed);Assert.False(f.Native.Stopped);Assert.Same(cut,await driver.SealEntryProducerAndReadActualCutAsync(default));
  var readback=ControlledReceipt(f,"controlled-readback.txt");var reconciliation=new FinancialCutReconciliation(cut.Subject,cut.Cut! with{Sources=cut.Cut!.Sources.ToArray()},1,[],0,true,readback);await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.StopNativeAfterReconciliationAsync(reconciliation,default).AsTask());Assert.False(f.Native.Stopped);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.StopNativeAfterReconciliationAsync(reconciliation with{RemainingPosition=0},default).AsTask());var drain=await driver.CaptureActualFinancialDrainBoundaryAsync(default);Assert.Equal((ulong)2,drain.LastAcknowledgedApplySequence);Assert.Equal((ulong)2,drain.LastAcknowledgedOriginalRawOrdinal);Assert.Equal((ulong)1,drain.EntrySeal.Cut!.NativeAcknowledgedSequence);var actualReadback=ControlledDualCutReadback(f,drain);await driver.StopNativeAfterReconciliationAsync(reconciliation with{RemainingPosition=0,ActualDrainBoundary=drain,ActualFinancialReadback=actualReadback},drain,default);Assert.True(f.Native.Stopped);
  await driver.RequireActuallyStoppedNativeOwnerAsync(f.Native,drain,default);
  using var foreignNative=new Native(f.Native.Generation);await Assert.ThrowsAsync<InvalidDataException>(()=>driver.RequireActuallyStoppedNativeOwnerAsync(foreignNative,drain,default).AsTask());
  await Assert.ThrowsAsync<InvalidDataException>(()=>driver.RequireActuallyStoppedNativeOwnerAsync(f.Native,drain with{OriginalClockNanoseconds=drain.OriginalClockNanoseconds+1},default).AsTask());
 }
 [Theory][InlineData("foreign")][InlineData("unacknowledged")][InlineData("sourcecut")]
 public async Task Foreign_or_unobserved_seal_cannot_replace_actual_cut(string kind)
 {
  await using var f=new Fixture(true);using var sources=f.Create();var entries=new ControlledEntries(f);var driver=Driver(f,sources,entries);await driver.ProcessOriginalAsync(Input(),default);var seal=Seal(f);entries.Seal=kind switch{"foreign"=>seal with{Subject=seal.Subject with{RunId=Guid.NewGuid()}},"unacknowledged"=>seal with{Cut=seal.Cut! with{NativeAcknowledgedSequence=2}},_=>seal with{Cut=seal.Cut! with{LastSourceOrdinal=2}}};await Assert.ThrowsAsync<InvalidDataException>(()=>driver.SealEntryProducerAndReadActualCutAsync(default));Assert.True(driver.CaptureState().EntryProducerSealed);Assert.False(f.Native.Stopped);Assert.Equal(1,f.Native.InputAcks);
 }
 [Fact]public async Task Actual_successful_driver_stop_is_required_even_if_native_has_been_stopped_directly(){await using var f=new Fixture(true);using var sources=f.Create();var entries=new ControlledEntries(f);var driver=Driver(f,sources,entries);await driver.ProcessOriginalAsync(Input(),default);entries.Seal=Seal(f);await driver.SealEntryProducerAndReadActualCutAsync(default);var drain=await driver.CaptureActualFinancialDrainBoundaryAsync(default);f.Native.StopAdmission();Assert.True(f.Native.Stopped);await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.RequireActuallyStoppedNativeOwnerAsync(f.Native,drain,default).AsTask());}
}
