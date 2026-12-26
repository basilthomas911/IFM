using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public interface IEsDailyNativePriceObservationIngress
{
 EsDailySnapshotIngressReceipt Enqueue(GenerateFuturesItiSignalCommand source,EsDailyFactOnlyNativePublication publication,CancellationToken token=default);
}
/// <summary>A native first-event observation is explicitly a price event, never an invented ITI completion.</summary>
public sealed class EsDailyLivePriceObservationIngress(EsDailySerializedSnapshotIngress ingress,TimeProvider clock,string environmentNamespace,string evaluationScopeId):IEsDailyNativePriceObservationIngress
{
 public EsDailySnapshotIngressReceipt Enqueue(GenerateFuturesItiSignalCommand source,EsDailyFactOnlyNativePublication publication,CancellationToken token=default)
 {
  var delivery=source.StrategyDelivery switch{FuturesItiDeliveryOrigin.LiveIntake=>EsDailyDeliveryKind.LivePriceObservation,FuturesItiDeliveryOrigin.CaseFeedIntake=>EsDailyDeliveryKind.CaseFeedPriceObservation,FuturesItiDeliveryOrigin.OperationalRecovery=>EsDailyDeliveryKind.Recovery,_=>EsDailyDeliveryKind.Unknown};
  if(delivery is EsDailyDeliveryKind.Recovery or EsDailyDeliveryKind.Unknown)return new("NonExecutableDelivery",0,0,[new("Delivery",delivery.ToString(),"No realtime source provenance; price intent is not replayed.")]);
  if(publication.MilestoneObservation is not {} observation)return new("NoPriceObservation",0,0);
  var facts=publication.Facts;var frame=facts.Frame;
  if(observation.SourceEpoch!=facts.SourceEpoch||observation.OriginalRow!=frame.OriginalSourceOrdinal||observation.EventNs!=frame.EventNs)throw new InvalidDataException("ES_DAILY.PRICE_OBSERVATION_SOURCE_CONFLICT");
  var capture=checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  var payload=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(observation)));
  var triggerFacts=new EsDailyTrigger{PublicationId=EsDailySnapshotCapture.Text(observation.TechnicalIdentity),PublicationKind=EsDailySnapshotCapture.Text(observation.SourceKind),SourceId=EsDailySnapshotCapture.Text(observation.SourceKind),PayloadSha256=EsDailySnapshotCapture.Text(payload),Price=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points",observation.SourceKind,frame.Price.ToString(CultureInfo.InvariantCulture)))};
  var instrument=new EsDailyInstrumentSession{Contract=EsDailySnapshotCapture.Text(publication.Contract),ValueDate=EsDailySnapshotCapture.Text(publication.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))};
  var trigger=new EsDailySnapshotCaptureTrigger(environmentNamespace,evaluationScopeId,observation.TriggerId,SourceEpoch:observation.SourceEpoch.ToString("D"),SourceOrdinal:observation.OriginalRow,EventNs:observation.EventNs,KnowledgeCutNs:capture,ReceivedNs:null,CapturedNs:capture,PublicationKind:observation.SourceKind,PayloadSha256:payload,PublicationId:observation.TechnicalIdentity,TriggerFacts:EsDailyField<EsDailyTrigger>.Present(triggerFacts),InstrumentFacts:EsDailyField<EsDailyInstrumentSession>.Present(instrument),SignalCreatedNs:observation.EventNs,OriginalCreatedOnNs:facts.AvailableNs>0?facts.AvailableNs:null,ClockDomain:"Native exchange event ns; derived native publication availability in local UTC");
  // CoveredByActualIti is shadow source evidence, not proof that a live ITI workflow completed.
  return ingress.Enqueue(new(trigger,delivery),token);
 }
}
