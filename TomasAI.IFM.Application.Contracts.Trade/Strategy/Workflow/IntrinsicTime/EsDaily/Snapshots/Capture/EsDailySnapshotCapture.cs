using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

public sealed record EsDailySnapshotCaptureTrigger(string Namespace,string EvaluationScopeId,Guid OriginalTriggerId,
    string? SourceEpoch=null,long? SourceOrdinal=null,long? EventNs=null,long? KnowledgeCutNs=null,
    long? ReceivedNs=null,long? CapturedNs=null,string? PublicationKind=null,string? PayloadSha256=null,
    string? PublicationId=null,EsDailyField<EsDailyTrigger>? TriggerFacts=null,
    EsDailyField<EsDailyInstrumentSession>? InstrumentFacts=null,long? SignalCreatedNs=null,long? OriginalCreatedOnNs=null,
    long? GeneratedNs=null,string? ClockDomain=null);

/// <summary>A pinned immutable source publication, never a request to read the latest mutable head.</summary>
public sealed record EsDailySnapshotSourceView(string SourceEpoch,long SourceOrdinal,long AvailableNs,
    ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot> Targets);

public static class EsDailySnapshotCapture
{
    public const string BuilderVersion="EsDailySnapshotCapture.v1";
    public static ImmutableArray<EsDailyStrategySnapshot> Capture(EsDailySnapshotCaptureTrigger trigger,
        EsDailySnapshotSourceView? source,EsDailyCanonicalLimits limits,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? auxiliary=null)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        if(string.IsNullOrEmpty(trigger.Namespace)||string.IsNullOrEmpty(trigger.EvaluationScopeId)||trigger.OriginalTriggerId==Guid.Empty)
            throw new ArgumentException("Generated technical routing identity is required.");
        var exact=source is not null&&trigger.SourceEpoch is not null&&trigger.SourceOrdinal.HasValue&&trigger.KnowledgeCutNs.HasValue&&
            source.SourceEpoch==trigger.SourceEpoch&&source.SourceOrdinal==trigger.SourceOrdinal.Value&&source.AvailableNs<=trigger.KnowledgeCutNs.Value;
        var reason=source is null?"Exact source view was not retained at capture.":"Source epoch/ordinal or availability does not match the original trigger cut.";
        var snapshots=ImmutableArray.CreateBuilder<EsDailyStrategySnapshot>(4);
        foreach(var target in Enum.GetValues<EsDailyStrategyCode>())
        {
            var id=new EsDailyIdentity(new("EsDailyStrategySnapshot"),trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId,
                EsDailyCanonicalIdentity.EvaluationId(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId,target.ToString(),limits),
                EsDailyCanonicalIdentity.SnapshotId(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId,target.ToString(),limits),
                EsDailyCanonicalIdentity.GroupId(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId,limits),target,"Daily",BuilderVersion);
            var snapshot=exact&&source!.Targets.TryGetValue(target,out var captured)?captured with{Identity=id,SnapshotHash=null}:
                new EsDailyStrategySnapshot{Identity=id,Market=Unavailable<EsDailyMarketFacts>(reason),Configuration=Unavailable<EsDailyResolvedConfiguration>(reason),
                    InstrumentSession=Unavailable<EsDailyInstrumentSession>(reason),Catalog=Unavailable<EsDailyCatalogAssignment>(reason),Preparation=Unavailable<EsDailyPreparationManifest>(reason),
                    FinancialObservation=Unavailable<EsDailyFinancialObservation>(reason),DcIndicators=Unavailable<EsDailyIndicatorFacts>(reason)};
            snapshot=snapshot with
            {
                ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){SignalCreatedNs=Number(trigger.SignalCreatedNs,"nanoseconds"),ExchangeEventNs=Number(trigger.EventNs,"nanoseconds"),
                    OriginalCreatedOnNs=Number(trigger.OriginalCreatedOnNs,"nanoseconds"),GeneratedNs=Number(trigger.GeneratedNs,"nanoseconds"),ClockDomain=Text(trigger.ClockDomain),
                    ReceivedNs=Number(trigger.ReceivedNs,"nanoseconds"),CapturedNs=Number(trigger.CapturedNs,"nanoseconds"),KnowledgeCutNs=Number(trigger.KnowledgeCutNs,"nanoseconds"),
                    SourceEpoch=Text(trigger.SourceEpoch),SourceOrdinal=Number(trigger.SourceOrdinal,"recordOrdinal")}),
                Trigger=MergeTrigger(snapshot.Trigger,trigger),
                InstrumentSession=trigger.InstrumentFacts??snapshot.InstrumentSession
            };
            // Hashing is technical encoding only: no window, configuration, indicator or funding admission.
            snapshot=EsDailySnapshotAuxiliaryCapture.Apply(snapshot,trigger,auxiliary);
            snapshots.Add(snapshot with{SnapshotHash=EsDailySnapshotWire.Hash(snapshot,limits)});
        }
        return snapshots.ToImmutable();
    }
    internal static EsDailyField<EsDailyTrigger> MergeTrigger(EsDailyField<EsDailyTrigger> original,EsDailySnapshotCaptureTrigger trigger)
    {
        var basis=original.Value??new();var metadata=trigger.TriggerFacts?.Value;
        if(metadata is not null)basis=basis with{Price=Choose(metadata.Price,basis.Price),Size=Choose(metadata.Size,basis.Size),Mode=Choose(metadata.Mode,basis.Mode),Trend=Choose(metadata.Trend,basis.Trend),SourceId=Choose(metadata.SourceId,basis.SourceId),DatasetId=Choose(metadata.DatasetId,basis.DatasetId),PublisherId=Choose(metadata.PublisherId,basis.PublisherId),CorrelationId=Choose(metadata.CorrelationId,basis.CorrelationId),CausationId=Choose(metadata.CausationId,basis.CausationId),CheckpointReceipt=Choose(metadata.CheckpointReceipt,basis.CheckpointReceipt),PublicationId=Choose(metadata.PublicationId,basis.PublicationId),PublicationKind=Choose(metadata.PublicationKind,basis.PublicationKind),PayloadSha256=Choose(metadata.PayloadSha256,basis.PayloadSha256)};
        var envelope=trigger.TriggerFacts??original;
        return envelope with{Status=trigger.TriggerFacts?.Status??EsDailyFieldStatus.Present,Value=basis with{PublicationId=trigger.PublicationId is null?basis.PublicationId:Text(trigger.PublicationId),PublicationKind=trigger.PublicationKind is null?basis.PublicationKind:Text(trigger.PublicationKind),PayloadSha256=trigger.PayloadSha256 is null?basis.PayloadSha256:Text(trigger.PayloadSha256)}};
    }
    private static EsDailyField<T> Choose<T>(EsDailyField<T> supplied,EsDailyField<T> retained) where T:class=>supplied.Status==EsDailyFieldStatus.NotCaptured?retained:supplied;
    public static EsDailyField<T> Unavailable<T>(string reason) where T:class=>new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason=reason};
    public static EsDailyField<string> Text(string? value)=>value is null?new():EsDailyField<string>.Present(value);
    public static EsDailyField<EsDailyNumber> Number(long? value,string unit)=>value.HasValue?EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,BuilderVersion,ExactText:value.Value.ToString(CultureInfo.InvariantCulture))):new();
}
