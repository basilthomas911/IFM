using System.Buffers.Binary;
using TomasAI.IFM.Application.Backtesting.Control;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Publication;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
namespace Ifm.SnapshotFinancialNativePublication;
public sealed record FinancialNativePublicationLimits(int MaximumAssembledEvents,long MaximumAssembledEncodedBytes,int MaximumFailureCharacters)
{
 public void Require(){if(MaximumAssembledEvents is <1 or >65536||MaximumAssembledEncodedBytes is <1 or >134217728||MaximumFailureCharacters is <1 or >4096)throw new InvalidDataException("FINANCIAL.PUBLICATION.EXPLICIT_BOUNDS_REQUIRED");}
}
public sealed record FinancialNativePublicationFailure(Guid ActualFrameId,string FailureType,string BoundedFailure,bool OriginalFrameLeaseRetained,int ActualMaterialCount,long ActualMaterialBytes);
/// <summary>Source-only genuine normal assembler and ordered durable facts producer. The full feed/indicator graph is not started.</summary>
public sealed class FinancialNativeFramePublicationSink:IFinancialNativeFramePublicationSink,IAsyncDisposable
{
 readonly FinancialRootFacade root;readonly FinancialNativeSourceOwners sources;readonly BacktestingFileReplayProcess native;readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry work;readonly AttemptSupervisor owner;
 readonly NativeFuturesPublication assembler;readonly TickQuoteBufferPool pool;readonly FinancialNativeMaterialPublisher materials;readonly FinancialNativePublicationLimits limits;readonly string evidenceRoot;
 public const int MaximumDrainedArtifactBytes=8388608;
 FinancialRootFrameLease? active;Guid? activeFrame;bool failed,disposed,drained;long rawOrdinal;ulong expectedAcknowledgement;int publications,firstMaterial,firstCommand;
 readonly List<FinancialActualQuoteReceipt> actualQuoteReceipts=[];
 public FinancialNativePublicationFailure? FailedFrame{get;private set;}
 public FinancialRootFrameLease? RetainedFailedFrameLease=>failed?active:null;
 public void MarkOriginalFailedFrameCleanupCompleted(FinancialCausalBarrier.Work original,FinancialRootFrameLease originalLease)
 {
  if(!failed||FailedFrame?.ActualFrameId!=original.FrameId||activeFrame!=original.FrameId||!ReferenceEquals(active,originalLease)||originalLease.ActualFrameId!=original.FrameId||!originalLease.JoinedAndReleased)
   throw new InvalidOperationException("FINANCIAL.PUBLICATION.ORIGINAL_FAILED_FRAME_NOT_JOINED");
  // Clearing ownership after the genuine drain never acknowledges or completes the failed native input.
  active=null;activeFrame=null;
 }
 public bool MemoryReceiptMode{get;private set;}
 public FinancialSourceMemoryReceipt? LastCompletedMemoryReceipt{get;private set;}
 public void UseBoundedMemoryReceipts(){if(active is not null||rawOrdinal!=0||MemoryReceiptMode)throw new InvalidOperationException("FINANCIAL.PUBLICATION.MEMORY_MODE_BEFORE_FIRST_FRAME_REQUIRED");MemoryReceiptMode=true;}
 public NativeAssembledEventMaterial[] OriginalMaterials=>materials.OriginalMaterials.ToArray();
 public long OriginalMaterialBytes=>materials.OriginalBytes;
 FinancialNativeFramePublicationSink(FinancialRootFacade root,FinancialNativeSourceOwners sources,BacktestingFileReplayProcess native,SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,AttemptSupervisor owner,NativeFuturesPublication assembler,TickQuoteBufferPool pool,FinancialNativeMaterialPublisher materials,FinancialNativePublicationLimits limits,string evidenceRoot)
 {this.root=root;this.sources=sources;this.native=native;this.clock=clock;this.work=work;this.owner=owner;this.assembler=assembler;this.pool=pool;this.materials=materials;this.limits=limits;this.evidenceRoot=evidenceRoot;}
 public static async ValueTask<FinancialNativeFramePublicationSink> CreateAsync(FinancialRootFacade actualRoot,FinancialNativeSourceOwners actualSources,BacktestingFileReplayProcess actualNative,SnapshotFinancialClock actualClock,FinancialCausalWorkRegistry originalWork,AttemptSupervisor originalOwner,IMarketDataApi actualNativeContractApi,FuturesContractV3ReadModel actualNativeDefinition,string ownedMutableRoot,string evidenceDirectory,FinancialNativePublicationLimits limits,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();limits.Require();originalOwner.RequireAdmission();originalWork.RequireOriginalOwner(actualClock,originalOwner);actualSources.RequireActualClock(actualClock);actualSources.RequireActualNativeOwner(actualNative);
  var b=actualSources.SourceBinding;if(!actualNative.IsProcessRunning||actualNativeDefinition.ContractId!=b.Session.Contract||actualNativeDefinition.InstrumentId!=b.Instrument||actualNativeDefinition.PublisherId!=b.Publisher||actualNativeDefinition.Dataset!="GLBX.MDP3")throw new InvalidDataException("FINANCIAL.PUBLICATION.ACTUAL_NATIVE_DEFINITION_REQUIRED");
  WorkerV2Files.Within(ownedMutableRoot,evidenceDirectory);if(Directory.Exists(evidenceDirectory))throw new IOException("FINANCIAL.PUBLICATION.FRESH_EVIDENCE_DIRECTORY_REQUIRED");Directory.CreateDirectory(evidenceDirectory);
  var producer=actualRoot.CreateOriginalCommandProducer(actualNativeContractApi,actualSources,b.MaximumFrames);var materials=new FinancialNativeMaterialPublisher(actualClock,producer,limits.MaximumAssembledEvents,limits.MaximumAssembledEncodedBytes);await materials.StartAsync();
  var pool=new TickQuoteBufferPool([(1,4)]);var router=new TickLiveRouter(materials);router.Activate(b.Session.Contract);
  try{
   var mapping=new TickContractMapping("GLBX.MDP3",b.Session.Date,b.Publisher,b.Instrument,b.Session.Contract,AssetTypeId.Futures);
   var assembler=new NativeFuturesPublication(materials,pool,b.Session.Date,b.WorkerGeneration,[(MarketDataLane.FuturesGlbx,mapping)],1,(lane,epoch)=>actualNative.IsProcessRunning&&lane==MarketDataLane.FuturesGlbx&&epoch==b.WorkerGeneration,router,_=>b.WorkerGeneration);
   return new(actualRoot,actualSources,actualNative,actualClock,originalWork,originalOwner,assembler,pool,materials,limits,evidenceDirectory);
  }catch{pool.Dispose();await materials.DisposeAsync();throw;}
 }
 void Require(FinancialCausalBarrier.Work frame)
 {
  ObjectDisposedException.ThrowIf(disposed,this);owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();sources.RequireActualClock(clock);sources.RequireActualNativeOwner(native);
  if(failed||!native.IsProcessRunning||active is null||activeFrame!=frame.FrameId||active.ActualFrameId!=frame.FrameId||work.RequireCurrentRootFrame(clock,owner)!=frame.FrameId)throw new InvalidOperationException("FINANCIAL.PUBLICATION.ACTUAL_ORIGINAL_FRAME_REQUIRED");
 }
 public async ValueTask BeginActualFrameAsync(ReplayScheduledInput<TomasAI.IFM.Application.MarketData.Rust.Replay.ReplayMarketFrame> original,FinancialCausalBarrier.Work frame,CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();ObjectDisposedException.ThrowIf(disposed,this);if(failed||active is not null||work.RequireCurrentRootFrame(clock,owner)!=frame.FrameId)throw new InvalidOperationException("FINANCIAL.PUBLICATION.FRAME_BUSY_OR_FOREIGN");
  // This exact database/causal lease precedes AdvanceAndDrainAsync and its actual timer callbacks.
  firstMaterial=materials.OriginalMaterialCount;firstCommand=materials.OriginalCommandCount;actualQuoteReceipts.Clear();active=await root.BindActualFinancialFrameAsync(cancellation).ConfigureAwait(false);activeFrame=frame.FrameId;rawOrdinal=original.SourceOrdinal;expectedAcknowledgement=checked(sources.ObservedEpoch.LastObservedAcknowledgedSequence+1);publications=0;drained=false;Require(frame);
 }
 public async ValueTask DispatchActualAsync(ReplayScheduledInput<TomasAI.IFM.Application.MarketData.Rust.Replay.ReplayMarketFrame> original,LivePublication actual,FinancialCausalBarrier.Work frame,CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();Require(frame);if(drained)throw new InvalidOperationException("FINANCIAL.PUBLICATION.DISPATCH_AFTER_DRAIN");var b=sources.SourceBinding;Span<byte> epoch=stackalloc byte[16];b.WorkerGeneration.TryWriteBytes(epoch);
  if(original.SourceOrdinal!=rawOrdinal||original.Payload.Ordinal!=(ulong)rawOrdinal||original.Payload.Instrument!=b.Instrument||original.Payload.Publisher!=b.Publisher||original.Payload.Source!=b.Source||clock.GetTimestamp()!=original.AvailabilityNs||actual.Size!=656||actual.Source.Size!=128||actual.Source.Lane!=MarketDataLane.FuturesGlbx||actual.Source.Instrument!=b.Instrument||actual.Source.GenerationLow!=BinaryPrimitives.ReadUInt64LittleEndian(epoch)||actual.Source.GenerationHigh!=BinaryPrimitives.ReadUInt64LittleEndian(epoch[8..])||actual.ObservedAtUtc!=clock.GetUtcNow()||++publications>2)throw new InvalidDataException("FINANCIAL.PUBLICATION.ACTUAL_NATIVE_FRAME_IDENTITY");
  var executionQuote=await root.ApplyActualNativeQuoteAsync(actual,sources,frame,cancellation).ConfigureAwait(false);if(executionQuote is not null)actualQuoteReceipts.Add(executionQuote);
  await assembler.ProcessAsync(actual,cancellation).ConfigureAwait(false);Require(frame);
 }
 public async ValueTask DrainActualFrameAsync(FinancialCausalBarrier.Work frame,CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();Require(frame);if(drained)throw new InvalidOperationException("FINANCIAL.PUBLICATION.FRAME_ALREADY_DRAINED");if(assembler.PendingQuoteCount!=0)await assembler.FlushAsync(QuoteEmissionReason.TradeObserved,clock.GetUtcNow(),cancellation).ConfigureAwait(false);
  // Independent strategy audit drains at entry/group/final barriers, not before
  // the next quote's native ACK. Financial callbacks still join below.
  Require(frame);
  await active!.JoinBeforeNativeAcknowledgementAsync(cancellation).ConfigureAwait(false);if(active.JoinedAndReleased)throw new InvalidOperationException("FINANCIAL.PUBLICATION.LEASE_RELEASED_BEFORE_NATIVE_ACK");drained=true;
  if(MemoryReceiptMode)return;
  var originalMaterials=materials.OriginalMaterials.Skip(firstMaterial).ToArray();var originalCommands=materials.OriginalCommandReceipts.Skip(firstCommand).ToArray();
  var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Contract="FinancialNativeSourceFrameDrained.v3",ActualFrameId=frame.FrameId,OriginalRawOrdinal=rawOrdinal,OriginalClockNanoseconds=clock.GetTimestamp(),NativeTradeEpoch=sources.SourceBinding.NativeTradeEpoch,JournalEpoch=sources.SourceBinding.JournalEpoch,ActualFinancialFrameJoined=true,StrategyAuditDrained=false,StrategyAuditBoundary="ApprovedEntry.BeforeNextGroup.FinalObservationAndStop",InputAcknowledgementObserved=false,OriginalMaterials=originalMaterials,OriginalSourceCommands=originalCommands,ActualExecutionQuotes=actualQuoteReceipts.ToArray(),FinancialReadinessInferred=false,Scope="SourceOnly.NoFullFeedOrIndicatorGraph"},WorkerV2Files.Json);
  if(bytes.Length>MaximumDrainedArtifactBytes)throw new InvalidDataException("FINANCIAL.PUBLICATION.DRAIN_ARTIFACT_BYTE_BOUND");owner.Check();var path=Path.Combine(evidenceRoot,"actual-drained-source-frame-"+frame.FrameId.ToString("N")+".json");using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,FileOptions.WriteThrough)){file.Write(bytes);file.Flush(true);}owner.Check();
  // Driver joins its remaining children then acknowledges the genuine native INPUT.
 }
 public async ValueTask CompleteAcknowledgedFrameAsync(FinancialCausalBarrier.Work frame,Ifm.SnapshotFinancialNativeJournal.NativeAcknowledgedJournalFrame actualAcknowledgement,CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();Require(frame);var actual=sources.ObservedEpoch.LastAcknowledged;
  RequireActualAcknowledgement(drained,actual,actualAcknowledgement,frame.FrameId,(ulong)rawOrdinal,expectedAcknowledgement,sources.ObservedEpoch.LastObservedAcknowledgedSequence,sources.ObservedEpoch.HasUnconfirmedFrame,materials.OriginalCommandCount-firstCommand);
  await active!.DrainAndReleaseAsync(cancellation).ConfigureAwait(false);if(!active.JoinedAndReleased)throw new InvalidOperationException("FINANCIAL.PUBLICATION.FRAME_NOT_JOINED");
  LastCompletedMemoryReceipt=new(frame.FrameId,rawOrdinal,actual!.ActualApplySequence,materials.OriginalCommandCount-firstCommand,true,true);
  if(!MemoryReceiptMode)WorkerV2Files.WriteImmutable(Path.Combine(evidenceRoot,"actual-completed-source-frame-"+frame.FrameId.ToString("N")+".json"),new{Version=3,ActualFrameId=frame.FrameId,OriginalRawOrdinal=rawOrdinal,ActualNativeAcknowledgement=actual,SourceFrameIdDeclared=actual!.ActualSourceReplayFrameId.HasValue,ActualJournalSourceCommands=materials.OriginalCommandCount-firstCommand,InputAcknowledgementObserved=true,OriginalFrameLeaseReleased=true,FinancialReadinessInferred=false});
  active=null;activeFrame=null;
 }
 internal static void RequireActualAcknowledgement(bool drained,Ifm.SnapshotFinancialNativeJournal.NativeAcknowledgedJournalFrame? latest,Ifm.SnapshotFinancialNativeJournal.NativeAcknowledgedJournalFrame offered,Guid frame,ulong rawOrdinal,ulong expectedSequence,ulong actualLastSequence,bool unconfirmed,int actualSourceCommands)
 {
  if(!drained||latest is null||!ReferenceEquals(latest,offered)||(latest.ActualSourceReplayFrameId is{} sourceFrame&&sourceFrame!=frame)||latest.OriginalRawOrdinal!=rawOrdinal||latest.ActualApplySequence!=expectedSequence||latest.ActualApplySequence!=actualLastSequence||unconfirmed||actualSourceCommands<0||((actualSourceCommands>0||!latest.OriginalAssociations.IsEmpty)&&latest.ActualSourceReplayFrameId is null))throw new InvalidDataException("FINANCIAL.PUBLICATION.ACTUAL_NATIVE_ACK_BEFORE_RELEASE_REQUIRED");
 }
 public ValueTask RetainFailedActualFrameAsync(FinancialCausalBarrier.Work frame,Exception originalFailure,CancellationToken cancellation)
 {
  failed=true;var message=originalFailure.ToString();FailedFrame=new(frame.FrameId,originalFailure.GetType().FullName!,message[..Math.Min(message.Length,limits.MaximumFailureCharacters)],active is{JoinedAndReleased:false},materials.OriginalMaterials.Length,materials.OriginalBytes);
  WorkerV2Files.WriteImmutable(Path.Combine(evidenceRoot,"actual-failed-financial-source-frame.json"),FailedFrame);return ValueTask.CompletedTask;
 }
 public async ValueTask DisposeAsync(){if(disposed)return;if(active is not null)throw new InvalidOperationException("FINANCIAL.PUBLICATION.UNJOINED_FRAME_RETAINED");disposed=true;assembler.Dispose();pool.Dispose();await materials.DisposeAsync();}
}


public sealed record FinancialSourceMemoryReceipt(Guid ActualFrameId,long OriginalRawOrdinal,ulong ActualApplySequence,int ActualJournalSourceCommands,bool InputAcknowledgementObserved,bool OriginalFrameLeaseReleased);
