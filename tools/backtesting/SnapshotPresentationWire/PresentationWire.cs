using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Ifm.SnapshotReadModelQuery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotPresentationWire;

public sealed record SnapshotPresentationPage(string Schema,string CursorOrder,bool HasMore,string? NextEvaluationId,ImmutableArray<SnapshotPresentationEvaluation> Evaluations);
public sealed record SnapshotPresentationTime(string Status,string? ExactNanoseconds,string Encoding,string? ClockDomain,string? OriginalNumberJson,string? Reason);
public sealed record SnapshotPresentationCheck(string RuleCode,string State,string Explanation,string ActualCanonicalJson,string RequiredCanonicalJson,ImmutableArray<string> MissingFields,string? UpstreamDecisionId);
public sealed record SnapshotPresentationOperator(int Ordinal,string Operator,string ProjectionState,string? DecisionId,string? ContentSha256,
    string? ExecutionStatus,string? BusinessDecision,string? ReasonCode,string? Explanation,ImmutableArray<EsDailyResultReference> PreviousResults,ImmutableArray<SnapshotPresentationCheck> Checks);
public sealed record SnapshotPresentationFinancial(string ObservationState,string? RecordedFinancialEffect,string? HandoffDisposition,ImmutableArray<string> ActualReceiptJson);
public sealed record SnapshotPresentationEvaluation(string EvaluationId,string SnapshotId,string SnapshotHash,string GroupId,string Strategy,
    string OriginalTriggerId,string Horizon,string? Contract,string? ValueDate,SnapshotPresentationTime OriginalSignalTime,
    string? OriginalExchangeTimeJson,string? OriginalCreatedTimeJson,ImmutableArray<SnapshotPresentationOperator> Operators,
    SnapshotRecordingView Recording,SnapshotPresentationFinancial Financial,bool RiskApproved);

/// <summary>Additive JSON presentation v1. No legacy Guid, double timestamp, guessed financial status or graph source.</summary>
public static class PresentationWire
{
    public const string Version="EsDailySnapshotPresentation.v1";
    static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
    public static SnapshotPresentationPage Create(SnapshotSessionPage page)=>new(Version,page.CursorOrder,page.HasMore,page.NextEvaluationId,
        page.Evaluations.Select(view=>new SnapshotPresentationEvaluation(view.Identity.EvaluationId,view.Identity.SnapshotId,view.SnapshotHash,view.Identity.GroupId,
            view.Identity.StrategyCode.ToString(),view.Identity.OriginalTriggerId.ToString("D"),view.Identity.Horizon,
            view.ReadonlySnapshot.InstrumentSession.Value?.Contract.Value,view.ReadonlySnapshot.InstrumentSession.Value?.ValueDate.Value,
            Time(view.OriginalTime.SignalCreatedNs,view.OriginalTime.ClockDomain),FieldJson(view.OriginalTime.ExchangeEventNs),FieldJson(view.OriginalTime.OriginalCreatedOnNs),
            view.Operators.Select(slot=>new SnapshotPresentationOperator((int)slot.Operator,slot.Operator.ToString(),slot.ProjectionState,
                slot.ActualResult?.DecisionId,slot.ContentSha256,slot.ActualResult?.ExecutionStatus.ToString(),slot.ActualResult?.BusinessDecision?.ToString(),
                slot.ActualResult?.ReasonCode,slot.ActualResult?.Explanation,slot.ActualResult?.PreviousResults??[],
                slot.ActualResult?.Checks.Select(c=>new SnapshotPresentationCheck(c.RuleCode,c.State,c.Explanation,
                    JsonSerializer.Serialize(c.Actual,Json),JsonSerializer.Serialize(c.Required,Json),c.MissingFields,c.UpstreamDecisionId)).ToImmutableArray()??[])).ToImmutableArray(),
            view.Recording,new(view.Financial.ObservationState,view.Financial.RecordedFinancialEffect,view.Financial.HandoffDisposition,
                view.Financial.ActualFinancialReceipts.Select(r=>JsonSerializer.Serialize(r,Json)).ToImmutableArray()),view.RiskApproved)).ToImmutableArray());
    public static SnapshotPresentationTime Time(EsDailyField<EsDailyNumber> field,EsDailyField<string> clock)
    {
        var exact=field.Status==EsDailyFieldStatus.Present&&field.Value is{NumericType:EsDailyNumericType.Int64,Unit:"nanoseconds"} number&&
            long.TryParse(number.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _)?number.ExactText:null;
        // Closed named clock contracts only; never infer UTC from a substring, local DateTime or display text.
        var known=clock.Status==EsDailyFieldStatus.Present&&clock.Value is "Original.UTC" or "UTC" or "UTC.UnixNanoseconds" or "Original completion DateTime UTC only; native exchange clock unavailable";
        return new(field.Status.ToString(),exact,exact is not null&&known?"UnixNanoseconds.v1":"Uninterpreted",clock.Value,
            field.Value is null?null:JsonSerializer.Serialize(field.Value,Json),field.Reason);
    }
    static string? FieldJson<T>(EsDailyField<T> field) where T:class=>JsonSerializer.Serialize(field,Json);
    public static byte[] Serialize(SnapshotPresentationPage page,int maximumBytes=32*1_048_576)
    {
        if(maximumBytes is <1024 or >32*1_048_576||page.Schema!=Version||page.Evaluations.Length>100)throw new ArgumentException("Invalid bounded presentation page.");
        using var stream=new LimitedStream(maximumBytes);JsonSerializer.Serialize(stream,page,Json);return stream.ToArray();
    }
    sealed class LimitedStream(int maximum):Stream
    {
        readonly MemoryStream storage=new();
        public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;
        public override long Length=>storage.Length;public override long Position{get=>storage.Position;set=>throw new NotSupportedException();}
        public override void Write(byte[] b,int offset,int count)=>Write(b.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> bytes){if(bytes.Length>maximum-storage.Length)throw new InvalidDataException("Presentation byte bound exceeded.");storage.Write(bytes);}
        public byte[] ToArray()=>storage.ToArray();public override void Flush()=>storage.Flush();
        public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long l)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing){if(disposing)storage.Dispose();base.Dispose(disposing);}
    }
}
