using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Ifm.SnapshotReadModelQuery;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace Ifm.SnapshotReadModelQuery.UnitTests;

// Controlled stored-row shapes produced by genuine snapshot/canonical codecs; no evaluator or expected result is run.
internal sealed class Fixture
{
    internal static readonly EsDailyCanonicalLimits Limits=new(128,1_048_576,100000);
    internal static readonly SnapshotQueryBounds Bounds=new();
    internal readonly EsDailyStrategySnapshot Snapshot;
    internal readonly List<EsDailyOperatorResult> Results=[];
    internal readonly List<SnapshotPersistedOperatorRow> Operators=[];
    internal EsDailySignalAuditRow Row;
    internal Fixture(EsDailyStrategyCode target=EsDailyStrategyCode.MorningBull,int count=5,bool finalized=true,bool originalTime=true,Guid? trigger=null)
    {
        Snapshot=EsDailySnapshotCapture.Capture(new("query-test","isolated",trigger??Guid.NewGuid(),
            EventNs:200,SignalCreatedNs:originalTime?100:null,OriginalCreatedOnNs:90,ClockDomain:"UTC.UnixNanoseconds",
            InstrumentFacts:EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ES-test"),ValueDate=EsDailyField<string>.Present("2026-12-19")})),null,Limits).Single(s=>s.Identity.StrategyCode==target);
        for(var i=1;i<=count;i++)Results.Add(new(){Identity=Snapshot.Identity,SnapshotHash=Snapshot.SnapshotHash!,
            DecisionId="opaque-decision-"+i,Operator=(EsDailyOperator)i,ExecutionStatus=EsDailyExecutionStatus.Evaluated,
            BusinessDecision=i switch{1 or 2=>EsDailyBusinessDecision.Eligible,3=>EsDailyBusinessDecision.Selected,4=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved},
            EvaluatorVersion="ControlledPersistedShape.v1",ReasonCode="CONTROLLED.STAGE."+i,Explanation="Exact stored explanation for operator "+i,
            PreviousResults=Results.Select(Reference).ToImmutableArray(),Checks=[new("source-check","Performed","Stored check explanation",new EsDailyCanonicalValue.Integer("7"),new EsDailyCanonicalValue.Integer("6"),[])]});
        Operators.AddRange(Results.Select(Stored));
        var final=finalized?new EsDailyStrategyEvaluationFinalized(new("EsDailyStrategyEvaluationFinalized"),"final-event",Snapshot.Identity,
            Snapshot.SnapshotHash!,Results.Select(Reference).ToImmutableArray(),new("Applicable","RiskApproved","Ready","Complete","None","NotDispatchedByProfile","Pure risk approved; collector only",true,[]),[],null):null;
        Row=new(Snapshot.Identity.EvaluationId,Snapshot.SnapshotHash!,Encoding.UTF8.GetString(EsDailySnapshotWire.Serialize(Snapshot,Limits)),Links(Results),finalized?"Complete":"Partial",final is null?null:JsonSerializer.Serialize(final,Json),null);
    }
    internal static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
    internal static string Hash(EsDailyOperatorResult result)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),Limits);
    internal static EsDailyResultReference Reference(EsDailyOperatorResult result)=>new(result.DecisionId,Hash(result),result.Operator);
    internal static SnapshotPersistedOperatorRow Stored(EsDailyOperatorResult result)
    {
        var json=JsonSerializer.Serialize(result,Json);using var doc=JsonDocument.Parse(json);
        return new((int)result.Operator,result.DecisionId,Hash(result),json,EsDailyCanonical.Encode(EsDailyCanonical.FromJson(doc.RootElement),Limits));
    }
    internal static string Links(IEnumerable<EsDailyOperatorResult> results)=>JsonSerializer.Serialize(results.ToDictionary(r=>((int)r.Operator).ToString(System.Globalization.CultureInfo.InvariantCulture),r=>new{r.DecisionId,r.ExecutionStatus,r.BusinessDecision}),Json);
    internal SnapshotEvaluationView Map()=>new SnapshotReadModelMapper(Limits,Bounds).Map(Row,Operators);
}
