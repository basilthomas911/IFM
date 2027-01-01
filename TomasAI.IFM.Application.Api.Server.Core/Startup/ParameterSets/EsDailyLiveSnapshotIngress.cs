using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Normal transient completion adapter. Projection SequenceId is never a native ordinal.</summary>
public sealed class EsDailyLiveSnapshotIngress(IEsDailySnapshotIngress ingress,TimeProvider clock,string environmentNamespace,string evaluationScopeId,EsDailyFactOnlyNativeMemory? nativeFacts):IEsDailyLiveCompletionIngress
{
    public EsDailyLiveSnapshotIngress(IEsDailySnapshotIngress ingress,TimeProvider clock,string environmentNamespace,string evaluationScopeId):this(ingress,clock,environmentNamespace,evaluationScopeId,null){}
    public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(FuturesItiSignalGeneratedCompleteEvent completion,CancellationToken cancellationToken=default)
    {
        var signal=completion.FuturesItiSignal;
        var cursor=completion.SourceCursor;
        var originalCursorNs=cursor is null?null:Ns(cursor.EventAtUtc);
        long? exactEventNs=originalCursorNs;
        var sourceEpoch=cursor?.Epoch.ToString("D");
        var sourceOrdinal=cursor?.Ordinal;
        var binding="CompletionDateTimeOnly.NoRetainedRawOwner";
        if(nativeFacts is not null){
            exactEventNs=null;sourceEpoch=null;sourceOrdinal=null;binding="RetainedOriginalSourceUnavailable";
            if(cursor is not null&&nativeFacts.TryRead(cursor.Epoch,cursor.Ordinal,out var retained)&&retained is not null){
                var frame=retained.Facts.Frame;
                var scopeMatches=retained.Facts.SourceEpoch==cursor.Epoch&&frame.OriginalSourceOrdinal==cursor.Ordinal&&retained.Contract==completion.EntityId.ContractId&&retained.Session==completion.EntityId.ValueDate;
                var clockMatches=frame.EventNs>0&&originalCursorNs is{} floor&&frame.EventNs/100==floor/100;
                // Reuse the original producer identity retained by the typed source owner. Signal
                // capture never serializes or content-hashes that original input again.
                var commandMatches=scopeMatches&&clockMatches&&(retained.OriginalSource is {} original
                    ? completion.CommandId==original.CommandId&&original.SourceCursor==cursor
                        &&original.ContractId==completion.EntityId.ContractId&&original.ValueDate==completion.EntityId.ValueDate
                    : completion.CommandId==TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyNativeCommandFactory.SourceIdentity(completion.EntityId.ContractId,completion.EntityId.ValueDate,cursor));
                if(scopeMatches&&clockMatches&&commandMatches){exactEventNs=frame.EventNs;sourceEpoch=cursor.Epoch.ToString("D");sourceOrdinal=cursor.Ordinal;binding="ES.Daily.AuthenticatedRetainedOriginalRawNs.v1";}
                else binding="RetainedOriginalSourceConflict";
            }
        }
        // Producer event/source identities already bind this observation. Never serialize/hash an ITI on the strategy hot path.
        string? fingerprint=null;
        var receipt=new EsDailySourceReceipt{SourceId=EsDailySnapshotCapture.Text(completion.EventSource),EventId=EsDailySnapshotCapture.Text(completion.Id.ToString("D")),AvailableNs=Time(completion.ReceivedOn),SourceVersion=EsDailySnapshotCapture.Text(binding),ClockDomain=EsDailySnapshotCapture.Text(binding=="ES.Daily.AuthenticatedRetainedOriginalRawNs.v1"?"UTC.NativeExchangeNanoseconds":"UTC.CompletionDateTime100ns"),SourceEpoch=EsDailySnapshotCapture.Text(cursor?.Epoch.ToString("D")),SourceOrdinal=EsDailySnapshotCapture.Number(cursor?.Ordinal,"recordOrdinal"),ObservedNs=EsDailySnapshotCapture.Number(originalCursorNs,"nanoseconds"),EventNs=EsDailySnapshotCapture.Number(exactEventNs,"nanoseconds")};
        var facts=new EsDailyTrigger
        {
            PublicationId=EsDailySnapshotCapture.Text(completion.Id.ToString("D")),PublicationKind=EsDailySnapshotCapture.Text(nameof(FuturesItiSignalGeneratedCompleteEvent)),
            CorrelationId=EsDailySnapshotCapture.Text(completion.CommandId.ToString("D")),CausationId=EsDailySnapshotCapture.Text(completion.Id.ToString("D")),
            Price=signal is null?new():EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points","Original.ITI.Completion.v1",BitsHex:BitConverter.DoubleToUInt64Bits(signal.IntrinsicPrice).ToString("x16",CultureInfo.InvariantCulture))),
            Mode=EsDailySnapshotCapture.Text(signal?.IntrinsicTimeMode.ToString()),Trend=EsDailySnapshotCapture.Text(signal?.IntrinsicTimeTrend.ToString()),SourceId=EsDailySnapshotCapture.Text(completion.EventSource),
            PayloadSha256=EsDailySnapshotCapture.Text(fingerprint),CheckpointReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)
        };
        var instrument=new EsDailyInstrumentSession{Contract=EsDailySnapshotCapture.Text(completion.EntityId.ContractId),ValueDate=EsDailySnapshotCapture.Text(completion.EntityId.ValueDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))};
        var captureNs=Ns(clock.GetUtcNow().UtcDateTime);
        var trigger=new EsDailySnapshotCaptureTrigger(environmentNamespace,evaluationScopeId,completion.CommandId,
            SourceEpoch:sourceEpoch,SourceOrdinal:sourceOrdinal,EventNs:exactEventNs,KnowledgeCutNs:captureNs,
            ReceivedNs:Ns(completion.ReceivedOn),CapturedNs:captureNs,PublicationKind:nameof(FuturesItiSignalGeneratedCompleteEvent),PayloadSha256:fingerprint,
            PublicationId:completion.Id.ToString("D"),TriggerFacts:EsDailyField<EsDailyTrigger>.Present(facts) with{RawDiagnostic=$"RawBinding={binding};RequestedSourceEpoch={cursor?.Epoch:D};RequestedSourceOrdinal={cursor?.Ordinal};OriginalCursorEventAt.Ticks={cursor?.EventAtUtc.Ticks};Kind={cursor?.EventAtUtc.Kind};OriginalIntrinsicTime.Ticks={signal?.IntrinsicTime.Ticks};Kind={signal?.IntrinsicTime.Kind};CreatedOn.Ticks={completion.CreatedOn.Ticks};Kind={completion.CreatedOn.Kind};ReceivedOn.Ticks={completion.ReceivedOn.Ticks};Kind={completion.ReceivedOn.Kind}"},InstrumentFacts:EsDailyField<EsDailyInstrumentSession>.Present(instrument),
            SignalCreatedNs:completion.GeneratedOnUtc is{} generated?Ns(generated):null,OriginalCreatedOnNs:Ns(completion.CreatedOn),GeneratedNs:completion.GeneratedOnUtc is{} generatedAt?Ns(generatedAt):null,ClockDomain:binding=="ES.Daily.AuthenticatedRetainedOriginalRawNs.v1"?"Original retained exchange event ns; explicit original producer GeneratedOnUtc; source creation/receive remain separate":"Explicit original producer GeneratedOnUtc; retained raw source binding unavailable");
        var delivery=completion.StrategyDelivery switch{
            TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiDeliveryOrigin.LiveIntake=>EsDailyDeliveryKind.LiveCompletion,
            TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiDeliveryOrigin.CaseFeedIntake=>EsDailyDeliveryKind.CaseFeedCompletion,
            TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiDeliveryOrigin.OperationalRecovery=>EsDailyDeliveryKind.Recovery,
            _=>EsDailyDeliveryKind.Unknown};
        return ingress.ReceiveAsync(new(trigger,delivery),cancellationToken);
    }
    static long? Ns(DateTime value){if(value==default||value.Kind!=DateTimeKind.Utc)return null;try{return checked((value.Ticks-DateTime.UnixEpoch.Ticks)*100);}catch(OverflowException){return null;}}
    static EsDailyField<EsDailyNumber> Time(DateTime value)=>Ns(value) is { } ns?EsDailySnapshotCapture.Number(ns,"nanoseconds"):
        new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason="Original DateTime has no explicit UTC interpretation.",RawDiagnostic=$"Ticks={value.Ticks};Kind={value.Kind}"};
}
