using MessagePack;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed partial class ReplayFuturesApplicationServices
{
    /// <summary>Read-only projection of genuine native books for the ordinary receiver. CurrentValues hydrate its cache;
    /// they are not source executions, submission receipts, or input acknowledgements and must not be republished as ticks.</summary>
    public MarketDataReadSnapshot CaptureBackendReadSnapshot()
    {
        lock(sync)
        {
            var status=CaptureBackendStatus();
            // Retirement remains observable after the native books have been disposed.
            if(lifecycle==2)return new(status,[],[],[]);
            var cut=market.CaptureReadCut();
            if(cut.ValueDate!=date)throw new InvalidDataException("REPLAY.SNAPSHOT.VALUE_DATE_FENCED");
            var manifests=new List<DatasetSubscriptionManifest>();var values=new List<DatasetPublicationEnvelope>();
            foreach(var group in contracts.Values.GroupBy(contract=>contract.Dataset!,StringComparer.Ordinal))
            {
                if(!admissions.TryGetValue(group.Key,out var owner)||admissionRegistry is null
                    ||!admissionRegistry.TryGet(group.Key,out var admitted)||admitted!=owner)
                {
                    if(lifecycle==1)throw new ReplayNoCoverageException("AdmittedReadSnapshotDataset:"+group.Key);
                    continue;
                }
                manifests.Add(new(group.Key,date,owner.ManifestRevision,group.Select(contract=>new DatasetSubscriptionContract {
                    DomainContractId=contract.ContractId,ProviderContractName=contract.LocalSymbol,RootSymbol=contract.Symbol,
                    Dataset=group.Key,AssetTypeId=AssetTypeId.Futures,OnTheRun=contract.OnTheRun,Rollover=contract.Rollover}).ToArray()));
            }
            foreach(var item in cut.Values)
            {
                var contract=contracts[item.Contract.ContractId];
                if(!manifests.Any(manifest=>manifest.Dataset==contract.Dataset))continue;
                var publication=item.Publication;
                if(!publication.TryGetMarketPrice(contract.ContractId,AssetTypeId.Futures,out var price))
                    throw new ReplayNoCoverageException("NativeReadSnapshotPrice:"+contract.ContractId);
                // These are typed query copies. Empty event IDs deliberately make no claim to original actor-event identity.
                var entity=new TickDataEntityId(contract.ContractId,date,AssetTypeId.Futures);
                Add(contract.Dataset!,checked(item.Revision*2-1),DatasetPublicationKind.MarketPrice,
                    MessagePackSerializer.Serialize(new FuturesMarketPriceUpdatedRealtimeEvent {
                        Subject=new(ActorType.Realtime,FuturesMarketPriceUpdatedRealtimeEvent.Actor,FuturesMarketPriceUpdatedRealtimeEvent.Verb,entity.Format()),
                        EntityId=entity,AggregateId=entity.Format(),EventSource="FileReplay.NativeReadSnapshot",ReceivedOn=publication.ObservedAtUtc.UtcDateTime,
                        Price=price,UpdateSource=FuturesMarketPriceUpdateSource.Unknown }));
                if(publication.TryGetSessionStatistics(contract.ContractId,out var statistics))
                    Add(contract.Dataset!,checked(item.Revision*2),DatasetPublicationKind.SessionStatistics,
                        MessagePackSerializer.Serialize(new FuturesSessionStatisticsUpdatedRealtimeEvent {
                            EntityId=new(contract.ContractId,date),EventSource="FileReplay.NativeReadSnapshot",ReceivedOn=publication.ObservedAtUtc.UtcDateTime,Statistics=statistics }));
            }
            return new(status with {Revision=cut.Revision},manifests.ToArray(),contracts.Values.OrderBy(contract=>contract.ContractId,StringComparer.Ordinal).ToArray(),
                values.OrderBy(value=>value.PublicationSequence).ToArray());
            void Add(string dataset,long sequence,DatasetPublicationKind kind,byte[] payload)
            {
                var owner=admissions[dataset];values.Add(new(){Dataset=dataset,ValueDate=date,WorkerInstanceId=owner.WorkerInstanceId,
                    GenerationId=owner.GenerationId,ManifestRevision=owner.ManifestRevision,PublicationSequence=sequence,Kind=kind,Payload=payload});
            }
        }
    }
}
