using System.Collections.Immutable;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

namespace Ifm.SnapshotFeedPublicationBridge;

public sealed record FeedPublicationBinding(string Contract,DateOnly ValueDate,Guid OriginalSourceEpoch,ushort PublisherId,uint InstrumentId,string MarketGeneration,
    long FirstFrameSequence,int MaximumFrames=1024,int MaximumSourceCommands=256,int MaximumMarketPublications=64,
    int MaximumCompletions=4,int MaximumFrameBytes=1_048_576,int PhysicalTimeoutMilliseconds=2000);
public sealed record AcceptedFeedPublications(ImmutableArray<GenerateFuturesItiSignalCommand> OrderedNativeInputs,
    ImmutableArray<FuturesMarketSourceObservation> MarketPublications,ImmutableArray<FuturesItiSignalGeneratedCompleteEvent> GenuineCompletions);
public sealed record FeedPublicationReceipt(string Scope,long FrameSequence,string ContentSha256,string Disposition,
    ImmutableArray<string> OriginalInputSha256,ImmutableArray<string> ActualMarketPublicationSha256,
    ImmutableArray<string> ActualCompletionSha256,ImmutableArray<EsDailySnapshotIngressReceipt> CompletionReceipts,
    bool OwnedPublicationStagesJoined,string NativeApplyProof="NotObserved",string NativeAcknowledgement="NotObserved",
    string FinancialMutationProof="NotObserved");
