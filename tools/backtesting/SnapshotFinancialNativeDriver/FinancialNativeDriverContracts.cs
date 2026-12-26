using System.Collections.Immutable;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotFinancialNativeDriver;
public sealed record FinancialNativeFrameBinding(string SourceId,int MaximumFrames,int MaximumRetainedPublicationBytes);
public sealed record FinancialOriginalSourceFrame(ReplayScheduledInput<ReplayMarketFrame> Original,ulong ActualApplySequence,Guid ActualCausalFrameId,ImmutableArray<string> ActualPublicationHashes);
public sealed record FinancialNativeFrameState(ulong LastAcknowledgedSequence,ulong LastAcknowledgedOriginalRawOrdinal,int AcknowledgedFrames,bool EntryProducerSealed,bool NativeAdmissionStopped,bool Failed,bool HasUnconfirmedNativeInput);
public interface IFinancialNativePublicationSink
{
 ValueTask DispatchActualAsync(ReplayScheduledInput<ReplayMarketFrame> original,LivePublication actual,FinancialCausalBarrier.Work root,CancellationToken cancellation);
}
/// <summary>Actual established frame ownership covers timers and zero-publication frames too.</summary>
public interface IFinancialNativeFramePublicationSink:IFinancialNativePublicationSink
{
 ValueTask BeginActualFrameAsync(ReplayScheduledInput<ReplayMarketFrame> original,FinancialCausalBarrier.Work root,CancellationToken cancellation);
 ValueTask DrainActualFrameAsync(FinancialCausalBarrier.Work root,CancellationToken cancellation);
 ValueTask CompleteAcknowledgedFrameAsync(FinancialCausalBarrier.Work root,NativeAcknowledgedJournalFrame actualAcknowledgement,CancellationToken cancellation);
 ValueTask RetainFailedActualFrameAsync(FinancialCausalBarrier.Work root,Exception originalFailure,CancellationToken cancellation);
}
/// <summary>A named actual signal/case-action producer. This driver never generates ITIs from ticks.</summary>
public interface IFinancialNativeEntryProducer
{
 ValueTask OnActualSourceFrameAsync(FinancialOriginalSourceFrame actual,CancellationToken cancellation);
 Task<FinancialSealedSourceCut> SealAndReadActualCutAsync(CancellationToken cancellation);
}
