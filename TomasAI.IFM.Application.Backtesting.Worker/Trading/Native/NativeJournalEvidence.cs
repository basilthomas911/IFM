using System.Collections.Immutable;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;

public sealed record NativeJournalBinding(Guid RunId,long ControlGeneration,Guid WorkerGeneration,Guid NativeTradeEpoch,
 EsDailySessionEntityId Session,Guid JournalEpoch,uint Source,uint Instrument,ushort Publisher,
 ulong InitialAcknowledgedSequence,ulong InitialRawOrdinal,int MaximumFrames,int MaximumCommandsPerFrame);
public sealed record OriginalNativeJournalAssociation(Guid CommandId,string CommandSha256,Guid NativeEpoch,long NativeOrdinal,
 long OriginalEventNs,EsDailyCommittedExitFrame Committed);
public sealed record NativeAcknowledgedJournalFrame(ulong ActualApplySequence,ulong OriginalRawOrdinal,uint ProviderSequence,
 long EventNs,long ReceiveNs,long AvailableNs,string OriginalPublicFieldsSha256,ImmutableArray<string> ActualPublicationSha256,
 ImmutableArray<OriginalNativeJournalAssociation> OriginalAssociations,Guid? ActualSourceReplayFrameId);
/// <summary>Composition must call actual source ingress then locate its original committed event; a declaration is not a receipt.</summary>
public interface IOriginalNativeJournalWriter
{
 ValueTask<IReadOnlyList<EsDailyCommittedExitFrame>> AppendAndLocateAsync(ReplayMarketFrame actualAppliedInput,IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token);
}
