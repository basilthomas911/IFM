using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotFinancialNativeDriver;
/// <summary>Real native input -> actual normal publication/journal -> explicit case action -> child drain -> INPUT ACK.
/// Launch/readiness/definitions and broker authority are separate original owners.</summary>
public sealed partial class FinancialNativeFrameDriver
{
 readonly SemaphoreSlim serial=new(1,1);readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry work;
 readonly FinancialNativeSourceOwners sources;readonly IFinancialNativePhysicalEffects physical;readonly IFinancialNativeFramePublicationSink publication;
 readonly IFinancialNativeEntryProducer entries;readonly FinancialNativeFrameBinding binding;readonly AttemptSupervisor owner;
 ulong lastRaw,lastAck;long lastAvailable;Guid? lastActualSourceFrame;public string? FailedFrameRetentionDiagnostic{get;private set;}int frames;bool sealedEntry,stopped,failed;FinancialSealedSourceCut? cut;
 public Guid LastCompletedSourceFrameId=>lastActualSourceFrame??throw new InvalidOperationException("FINANCIAL.NATIVE.NO_COMPLETED_SOURCE_FRAME");
 public FinancialCausalBarrier.Work? RetainedFailedFrame{get;private set;}
 public void MarkOriginalFailedFrameCleanupCompleted(FinancialCausalBarrier.Work original)
 {if(!failed||!ReferenceEquals(original,RetainedFailedFrame)||work.ReadQuiescentFrameSequence()!=original.FrameSequence)throw new InvalidOperationException("FINANCIAL.NATIVE.ORIGINAL_FAILED_FRAME_REQUIRED");RetainedFailedFrame=null;}
 public FinancialNativeClockObserver NativeClockObserver{get;}
 public FinancialNativeFrameDriver(SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,FinancialNativeSourceOwners sources,
  IReplayMarketEpoch actualNative,AttemptSupervisor originalOwner,IFinancialNativePhysicalEffects physical,
  IFinancialNativeFramePublicationSink publication,IFinancialNativeEntryProducer entries,FinancialNativeFrameBinding binding)
  :this(clock,work,sources,actualNative,originalOwner,physical,publication,entries,binding,null){}
 public FinancialNativeFrameDriver(SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,FinancialNativeSourceOwners sources,
  IReplayMarketEpoch actualNative,AttemptSupervisor originalOwner,IFinancialNativePhysicalEffects physical,
  IFinancialNativeFramePublicationSink publication,IFinancialNativeEntryProducer entries,FinancialNativeFrameBinding binding,FinancialNativeClockObserver? originalEarlyObserver)
 {
  if(string.IsNullOrWhiteSpace(binding.SourceId)||binding.SourceId.Length>128||binding.MaximumFrames is <1 or >4096||binding.MaximumRetainedPublicationBytes is <1312 or >1048576||binding.MaximumFrames>sources.SourceBinding.MaximumFrames)
   throw new InvalidDataException("FINANCIAL.NATIVE.EXPLICIT_FINITE_FRAME_BINDING_REQUIRED");
  work.RequireOriginalOwner(clock,originalOwner);sources.RequireActualClock(clock);sources.RequireActualNativeOwner(actualNative);
  if(sources.ObservedEpoch.HasUnconfirmedFrame)throw new InvalidDataException("FINANCIAL.NATIVE.UNCONFIRMED_BOOTSTRAP_INPUT");
  this.clock=clock;this.work=work;this.sources=sources;this.physical=physical;this.publication=publication;this.entries=entries;this.binding=binding;owner=originalOwner;
  lastAck=sources.ObservedEpoch.LastObservedAcknowledgedSequence;var prior=sources.ObservedEpoch.LastAcknowledged;lastRaw=prior?.OriginalRawOrdinal??sources.SourceBinding.InitialRawOrdinal;lastAvailable=prior?.AvailableNs??clock.GetTimestamp();
  if(originalEarlyObserver is null){NativeClockObserver=new(clock,sources,actualNative,physical);clock.BindOriginalNativeClockObserver(NativeClockObserver);}
  else {if(!ReferenceEquals(originalEarlyObserver.OriginalClock,clock))throw new InvalidDataException("FINANCIAL.NATIVE.EARLY_OBSERVER_CLOCK_REPLACED");originalEarlyObserver.RequireLaterSourceBinding(sources,actualNative,originalOwner,physical);NativeClockObserver=originalEarlyObserver;}
 }
 public async ValueTask<NativeAcknowledgedJournalFrame> ProcessOriginalAsync(ReplayScheduledInput<ReplayMarketFrame> input,CancellationToken cancellation)
 {
  if(!await serial.WaitAsync(0,cancellation).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.NATIVE.FRAME_OR_SEAL_BUSY");
  try
  {
   if(stopped||failed)throw new InvalidOperationException("FINANCIAL.NATIVE.SOURCE_STOPPED_OR_FAILED");
   cancellation.ThrowIfCancellationRequested();work.RequireOriginalOwner(clock,owner);var raw=input.Payload;var scope=sources.SourceBinding;
   if(frames>=binding.MaximumFrames||input.SourceId!=binding.SourceId||input.Priority!=ReplayInputPriority.MarketData||input.SourceOrdinal<=0||(ulong)input.SourceOrdinal!=raw.Ordinal||raw.Sequence!=0||raw.Ordinal<=lastRaw||raw.Source!=scope.Source||raw.Instrument!=scope.Instrument||raw.Publisher!=scope.Publisher||raw.Schema!=2||input.AvailabilityNs!=raw.AvailableNs||input.EventNs!=raw.EventNs||input.ReceiveNs!=raw.ReceiveNs||raw.AvailableNs<lastAvailable||raw.AvailableNs<clock.GetTimestamp()||sources.ObservedEpoch.HasUnconfirmedFrame)
    throw new InvalidDataException("FINANCIAL.NATIVE.ORIGINAL_INPUT_SCOPE_ORDER_OR_BOUND");
   var root=work.BeginFrame(checked(work.ReadQuiescentFrameSequence()+1));
   using(work.EnterRoot(root))
   {
    try
    {
    await publication.BeginActualFrameAsync(input,root,cancellation).ConfigureAwait(false);
    await clock.AdvanceAndDrainAsync(raw.AvailableNs,checked((long)raw.Ordinal),cancellation).ConfigureAwait(false);
    raw.Sequence=checked(lastAck+1);
    var output=await physical.RunNativeRpcAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();return sources.NativeEpoch.Apply(raw);},ct),cancellation).ConfigureAwait(false);
    if(output.AlreadyCommitted||output.Count>2)throw new InvalidDataException("FINANCIAL.NATIVE.UNEXPECTED_COMMITTED_OR_PUBLICATION_COUNT");
    var hashes=ImmutableArray.CreateBuilder<string>();
    foreach(var actual in output.Count switch{0=>Array.Empty<TomasAI.IFM.Application.MarketData.Rust.Delivery.LivePublication>(),1=>new[]{output.First},_=>new[]{output.First,output.Second}})
    {
     if(actual.Size!=656)throw new InvalidDataException("FINANCIAL.NATIVE.PUBLICATION_ABI");
     var copy=actual;var bytes=MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref copy,1)).ToArray();if(bytes.Length>binding.MaximumRetainedPublicationBytes)throw new InvalidDataException("FINANCIAL.NATIVE.PUBLICATION_BYTE_BOUND");
     hashes.Add(Convert.ToHexStringLower(SHA256.HashData(bytes)));
     await publication.DispatchActualAsync(input,actual,root,cancellation).ConfigureAwait(false);
    }
    if(!sealedEntry)await entries.OnActualSourceFrameAsync(new(input,raw.Sequence,root.FrameId,hashes.ToImmutable()),cancellation).ConfigureAwait(false);
    await publication.DrainActualFrameAsync(root,cancellation).ConfigureAwait(false);
    await work.JoinCurrentFrameChildrenAsync(cancellation).ConfigureAwait(false);
    await physical.RunNativeRpcAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();sources.NativeEpoch.Acknowledge(raw.Sequence);return true;},ct),cancellation).ConfigureAwait(false);
    var acknowledged=sources.ObservedEpoch.LastAcknowledged!;
    if(acknowledged.ActualApplySequence!=raw.Sequence||acknowledged.OriginalRawOrdinal!=raw.Ordinal||acknowledged.ActualSourceReplayFrameId is{} sourceFrame&&sourceFrame!=root.FrameId)throw new InvalidDataException("FINANCIAL.NATIVE.ORIGINAL_ACK_RECEIPT_MISMATCH");
    await publication.CompleteAcknowledgedFrameAsync(root,acknowledged,cancellation).ConfigureAwait(false);
    await work.CompleteCurrentFrameAsync(cancellation).ConfigureAwait(false);
    }
    catch(Exception primary)
    {
     RetainedFailedFrame=root;
     try{await publication.RetainFailedActualFrameAsync(root,primary,owner.CleanupToken).ConfigureAwait(false);}
     catch(Exception secondary){FailedFrameRetentionDiagnostic=secondary.GetType().Name+":"+(secondary.Message.Length>512?secondary.Message[..512]:secondary.Message);}
     throw;
    }
   }
   var receipt=sources.ObservedEpoch.LastAcknowledged!;if(receipt.ActualApplySequence!=raw.Sequence||receipt.OriginalRawOrdinal!=raw.Ordinal)throw new InvalidDataException("FINANCIAL.NATIVE.ORIGINAL_ACK_RECEIPT_MISMATCH");
   lastActualSourceFrame=root.FrameId;lastAck=raw.Sequence;lastRaw=raw.Ordinal;lastAvailable=raw.AvailableNs;frames++;return receipt;
  }
  catch{failed=true;throw;}
  finally{serial.Release();}
 }
}
