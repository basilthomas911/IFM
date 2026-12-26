using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery;

/// <summary>Pure persisted-row presentation; never runs a strategy, repairs rows, or infers a broker receipt.</summary>
public sealed class SnapshotReadModelMapper(EsDailyCanonicalLimits limits,SnapshotQueryBounds bounds)
{
    static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
    public SnapshotEvaluationView Map(EsDailySignalAuditRow row,IReadOnlyList<SnapshotPersistedOperatorRow> operatorRows)
    {
        ValidateBounds(bounds);
        Check(row.SnapshotJson);Check(row.OperatorLinksJson);if(row.FinalizedJson is not null)Check(row.FinalizedJson);
        if(operatorRows.Count>5)throw new InvalidDataException("More than five operator rows.");
        var snapshot=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(row.SnapshotJson),limits);
        if(snapshot.Identity.EvaluationId!=row.EvaluationId||snapshot.SnapshotHash!=row.SnapshotHash)
            throw new InvalidDataException("Persisted snapshot identity/hash conflict.");
        var results=new SortedDictionary<int,(EsDailyOperatorResult Result,string Hash)>();
        foreach(var stored in operatorRows)
        {
            Check(stored.ResultJson);
            if(stored.CanonicalBytes.Length>bounds.MaximumRowBytes)throw new InvalidDataException("Canonical row exceeds bound.");
            using var doc=JsonDocument.Parse(stored.ResultJson,new(){MaxDepth=limits.MaxDepth});
            var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(doc.RootElement),limits);
            var result=doc.RootElement.Deserialize<EsDailyOperatorResult>(Json)??throw new InvalidDataException("Missing operator payload.");
            var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonical));
            if(stored.Ordinal is <1 or >5||(int)result.Operator!=stored.Ordinal||result.DecisionId!=stored.DecisionId||
               result.Identity!=snapshot.Identity||result.SnapshotHash!=snapshot.SnapshotHash||hash!=stored.ContentSha256||
               !canonical.AsSpan().SequenceEqual(stored.CanonicalBytes)||!EsDailyContractStructure.ValidateTerminalResult(result,limits).IsEmpty||
               !results.TryAdd(stored.Ordinal,(result,hash)))
                throw new InvalidDataException("Operator canonical/identity/ordinal conflict.");
        }
        if(results.Values.Select(v=>v.Result.DecisionId).Distinct(StringComparer.Ordinal).Count()!=results.Count)
            throw new InvalidDataException("Duplicate decision identity across operators.");
        var unresolved=new HashSet<int>();
        // Exact ordered earlier-stage roster; a repeated Regime reference cannot stand in for Market.
        // A genuinely absent earlier projection is visible lag, not an invented negative business outcome.
        foreach(var (ordinal,value) in results)
        {
            if(value.Result.PreviousResults.Length!=ordinal-1)throw new InvalidDataException("Incomplete prior-result roster.");
            for(var i=1;i<ordinal;i++)
            {
                var prior=value.Result.PreviousResults[i-1];
                if(prior.Operator!=(EsDailyOperator)i||string.IsNullOrWhiteSpace(prior.DecisionId)||
                   prior.ContentSha256.Length!=64||prior.ContentSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))||
                   value.Result.PreviousResults.Take(i-1).Any(p=>p.DecisionId==prior.DecisionId))
                    throw new InvalidDataException("Prior-result identity/hash/order conflict.");
                if(!results.TryGetValue(i,out var actual)){unresolved.Add(ordinal);continue;}
                if(prior.DecisionId!=actual.Result.DecisionId||prior.ContentSha256!=actual.Hash)
                    throw new InvalidDataException("Prior-result identity/hash/order conflict.");
            }
        }
        using(var links=JsonDocument.Parse(row.OperatorLinksJson,new(){MaxDepth=limits.MaxDepth}))
        {
            if(links.RootElement.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Operator links must be an object.");
            var seen=new HashSet<int>();
            foreach(var link in links.RootElement.EnumerateObject())
            {
                if(!int.TryParse(link.Name,out var ordinal)||!seen.Add(ordinal)||!results.TryGetValue(ordinal,out var actual)||
                   link.Value.GetProperty("decisionId").GetString()!=actual.Result.DecisionId||
                   link.Value.GetProperty("executionStatus").GetString()!=actual.Result.ExecutionStatus.ToString()||
                   (link.Value.GetProperty("businessDecision").ValueKind==JsonValueKind.Null?null:link.Value.GetProperty("businessDecision").GetString())!=actual.Result.BusinessDecision?.ToString())
                    throw new InvalidDataException("Denormalized operator link conflict.");
            }
            if(seen.Count!=results.Count)throw new InvalidDataException("Missing operator link.");
        }
        EsDailyStrategyEvaluationFinalized? final=null;
        if(row.FinalizedJson is not null)
        {
            final=JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(row.FinalizedJson,Json)??throw new InvalidDataException("Empty finalization.");
            if(!EsDailyContractStructure.IsSupported(final.Schema,"EsDailyStrategyEvaluationFinalized")||
               final.Identity!=snapshot.Identity||final.SnapshotHash!=snapshot.SnapshotHash||!final.Aggregate.Finalized||
               final.TerminalResults.Length!=5||results.Count!=5)throw new InvalidDataException("Finalization identity/roster conflict.");
            for(var i=1;i<=5;i++)
            {
                var reference=final.TerminalResults[i-1];var actual=results[i];
                if(reference.Operator!=(EsDailyOperator)i||reference.DecisionId!=actual.Result.DecisionId||reference.ContentSha256!=actual.Hash)
                    throw new InvalidDataException("Finalization canonical reference conflict.");
            }
            if(final.Aggregate.RecordingState!=row.RecordingState)throw new InvalidDataException("Recording dimension conflict.");
        }
        var slots=Enumerable.Range(1,5).Select(i=>results.TryGetValue(i,out var actual)
            ?new SnapshotOperatorSlot((EsDailyOperator)i,unresolved.Contains(i)?"ObservedPriorUnavailable":"Observed",actual.Result,actual.Hash)
            :new SnapshotOperatorSlot((EsDailyOperator)i,"NotObserved",null,null)).ToImmutableArray();
        var cut=snapshot.ObservationCut.Value;
        var receipts=final?.FinancialReceipts??[];
        return new(snapshot.Identity,row.SnapshotHash,new(cut?.SignalCreatedNs??new(),cut?.ExchangeEventNs??new(),cut?.OriginalCreatedOnNs??new(),cut?.ClockDomain??new()),
            slots,new(row.RecordingState,final is null?"Partial":"Finalized",results.Count==5,final is not null,"NotObserved"),
            new(receipts.Length==0?"NotObserved":"RecordedReceipts",final?.Aggregate.FinancialEffect,final?.Aggregate.HandoffDisposition,receipts),
            final?.Aggregate,results.TryGetValue(5,out var risk)&&risk.Result.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&risk.Result.BusinessDecision==EsDailyBusinessDecision.RiskApproved,snapshot);
    }
    void Check(string json){if(Encoding.UTF8.GetByteCount(json)>bounds.MaximumRowBytes)throw new InvalidDataException("Persisted JSON row exceeds declared byte bound.");}
    public static void ValidateBounds(SnapshotQueryBounds b)
    {
        if(b.MaximumPage is <1 or >100||b.MaximumRowBytes is <1024 or >4*1_048_576||
           b.MaximumResponseBytes<b.MaximumRowBytes||b.MaximumResponseBytes>128*1_048_576||b.TimeoutMilliseconds is <1 or >30000)
            throw new ArgumentOutOfRangeException(nameof(b));
    }
}
