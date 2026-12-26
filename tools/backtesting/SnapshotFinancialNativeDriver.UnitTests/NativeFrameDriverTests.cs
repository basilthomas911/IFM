using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Shared.EventModelActor;
public sealed partial class NativeClockOwnerTests
{
 sealed class ControlledPublications:IFinancialNativeFramePublicationSink
 {
  public FinancialCausalBarrier.Work? FailedWork;
  public int Begins,Drains,Retained,Calls,Completions;public Func<ValueTask>? OnBegin{get;set;}public Func<ValueTask>? OnDrain{get;set;}public Func<Exception,ValueTask>? OnRetain{get;set;}public Func<FinancialCausalBarrier.Work,Ifm.SnapshotFinancialNativeJournal.NativeAcknowledgedJournalFrame,ValueTask>? OnComplete{get;set;}
  public ValueTask BeginActualFrameAsync(ReplayScheduledInput<ReplayMarketFrame> o,FinancialCausalBarrier.Work r,CancellationToken ct){Begins++;return OnBegin?.Invoke()??ValueTask.CompletedTask;}
  public ValueTask DrainActualFrameAsync(FinancialCausalBarrier.Work r,CancellationToken ct){Drains++;return OnDrain?.Invoke()??ValueTask.CompletedTask;}
  public ValueTask CompleteAcknowledgedFrameAsync(FinancialCausalBarrier.Work r,Ifm.SnapshotFinancialNativeJournal.NativeAcknowledgedJournalFrame ack,CancellationToken ct){Completions++;return OnComplete?.Invoke(r,ack)??ValueTask.CompletedTask;}
  public ValueTask RetainFailedActualFrameAsync(FinancialCausalBarrier.Work r,Exception e,CancellationToken ct){FailedWork=r;Retained++;return OnRetain?.Invoke(e)??ValueTask.CompletedTask;}
  public ValueTask DispatchActualAsync(ReplayScheduledInput<ReplayMarketFrame> o,LivePublication p,FinancialCausalBarrier.Work r,CancellationToken ct){Calls++;return ValueTask.CompletedTask;}
 }
 sealed class ControlledEntries(Fixture f):IFinancialNativeEntryProducer
 {
  public int Calls;public Func<FinancialOriginalSourceFrame,CancellationToken,ValueTask>? Action;public FinancialSealedSourceCut? Seal{get;set;}
  public ValueTask OnActualSourceFrameAsync(FinancialOriginalSourceFrame a,CancellationToken ct){Assert.Equal(Calls,f.Native.InputAcks);Calls++;Assert.Equal(a.ActualCausalFrameId,f.Clock.ReplayFrameId);return Action?.Invoke(a,ct)??ValueTask.CompletedTask;}
  public Task<FinancialSealedSourceCut> SealAndReadActualCutAsync(CancellationToken ct)=>Task.FromResult(Seal??throw new InvalidOperationException("Controlled seal absent"));
 }
 static ReplayScheduledInput<ReplayMarketFrame> Input(ulong ordinal=1,long available=1200)=>new(available,1100,1150,"Original.ES",checked((long)ordinal),ReplayInputPriority.MarketData,new(){Source=1,Sequence=0,Ordinal=ordinal,Instrument=123,Publisher=1,Schema=2,ProviderSequence=17,EventNs=1100,ReceiveNs=1150,AvailableNs=available,Price=6000000000000,TradeSize=1});
 static FinancialNativeFrameDriver Driver(Fixture f,Ifm.SnapshotFinancialComposition.FinancialNativeSourceOwners source,ControlledEntries entries)=>new(f.Clock,f.Work,source,f.Native,f.Owner,new ControlledPhysicalEffects(),new ControlledPublications(),entries,new("Original.ES",32,1312));
 [Fact]public async Task Frame_uses_actual_next_causal_sequence_then_real_clock_apply_action_drain_and_ack()
 {
  await using var f=new Fixture(true);using var sources=f.Create();var prior=f.Work.BeginFrame(1);using(f.Work.EnterRoot(prior))await f.Work.CompleteCurrentFrameAsync(default);
  var entries=new ControlledEntries(f);var driver=Driver(f,sources,entries);var receipt=await driver.ProcessOriginalAsync(Input(),default);
  Assert.Equal((ulong)1,receipt.ActualApplySequence);Assert.Equal((ulong)1,receipt.OriginalRawOrdinal);Assert.Equal(1,f.Native.InputAcks);Assert.Equal(1,entries.Calls);Assert.Equal(2,f.Work.ReadQuiescentFrameSequence());Assert.Equal(0,f.Reader.Reads);Assert.Equal(0,f.Work.CaptureUsage().CurrentPendingCausalWork);Assert.False(driver.CaptureState().Failed);
 }
 [Fact]public async Task Current_causal_child_holds_input_ack_until_its_actual_completion()
 {
  await using var f=new Fixture(true);using var sources=f.Create();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayDeferredWork? child=null;
  var entries=new ControlledEntries(f){Action=(_,_)=>{child=f.Work.RegisterDeferredWork(MessageOrigins.Capture(new object(),f.Clock),"ControlledActualCurrentCallback");child!.ConfirmAdmitted();entered.SetResult();return ValueTask.CompletedTask;}};
  var driver=Driver(f,sources,entries);var processing=driver.ProcessOriginalAsync(Input(),default).AsTask();await entered.Task;Assert.False(processing.IsCompleted);Assert.Equal(0,f.Native.InputAcks);Assert.True(sources.ObservedEpoch.HasUnconfirmedFrame);child!.ConfirmCompleted();await processing;Assert.Equal(1,f.Native.InputAcks);
 }
 [Fact]public async Task Entry_action_failure_retains_pending_native_input_and_poisons_later_delivery()
 {
  await using var f=new Fixture(true);f.PreserveFailedSourceRoot=true;var sources=f.Create();var entries=new ControlledEntries(f){Action=(_,_)=>ValueTask.FromException(new InvalidDataException("actual-entry-action-failed"))};var publications=new ControlledPublications();var driver=new FinancialNativeFrameDriver(f.Clock,f.Work,sources,f.Native,f.Owner,new ControlledPhysicalEffects(),publications,entries,new("Original.ES",32,1312));
  await Assert.ThrowsAsync<InvalidDataException>(()=>driver.ProcessOriginalAsync(Input(),default).AsTask());Assert.Equal(0,f.Native.InputAcks);Assert.True(driver.CaptureState().Failed);Assert.True(sources.ObservedEpoch.HasUnconfirmedFrame);await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.ProcessOriginalAsync(Input(2,1300),default).AsTask());Assert.Equal(1,f.Native.Applies);
  var retained=Assert.IsType<FinancialCausalBarrier.Work>(driver.RetainedFailedFrame);Assert.Same(publications.FailedWork,retained);Assert.Equal(1,retained.FrameSequence);
  Assert.Throws<InvalidOperationException>(()=>driver.MarkOriginalFailedFrameCleanupCompleted(retained));Assert.Same(retained,driver.RetainedFailedFrame);Assert.Equal(0,f.Native.InputAcks);
  // Controlled zero-publication teardown only; no trade/journal obligation exists in this fixture.
  sources.NativeEpoch.Acknowledge(1);sources.Dispose();f.PreserveFailedSourceRoot=false;
 }
 [Fact]public async Task Foreign_input_is_rejected_before_native_clock_apply_or_entry_action()
 {
  await using var f=new Fixture(true);using var sources=f.Create();var entries=new ControlledEntries(f);var driver=Driver(f,sources,entries);var bad=Input() with{SourceId="foreign"};await Assert.ThrowsAsync<InvalidDataException>(()=>driver.ProcessOriginalAsync(bad,default).AsTask());Assert.Empty(f.Native.Clocks);Assert.Equal(0,f.Native.Applies);Assert.Equal(0,entries.Calls);Assert.Equal(0,f.Native.InputAcks);
 }
}
