using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
/// <summary>Controlled query-row components only. No PostgreSQL execution or persisted/observed research parity claim.</summary>
public sealed class HistoricalAuditDecodeComponentTests
{
 static readonly EsDailyCanonicalLimits Limits=ProfileBindingTests.Limits;static readonly string Hash=new('a',64);
 sealed class Sink:IEsDailySnapshotDecisionSink{public readonly List<(EsDailyStrategySnapshot,EsDailyOperatorResult)> Rows=[];public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken token){Rows.Add((s,r));return ValueTask.CompletedTask;}}
 sealed record Fixture(SnapshotHistoricalResolvedGroup Group,SnapshotHistoricalReadbackSubject Subject,SnapshotPostgresIdentity Source,SnapshotHistoricalAuditQueryRow[] Rows);
 static async Task<Fixture> Build(){
  var snapshots=EsDailySnapshotCapture.Capture(new("ControlledAuditDecode","NoActualDatabase",Guid.NewGuid()),null,Limits);var sink=new Sink();long now=1;var workflow=new EsDailySnapshotWorkflow(sink,()=>++now,Limits,"ControlledPhysicalDiagnostic");var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","ControlledClock",ExactText:"0");var one=n with{Unit="ratio",ExactText="1"};var clock=new EsDailyClockMapping("Controlled","1","Source","Scenario","UTC",n,n,one,one);
  foreach(var s in snapshots)await workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),clock,s.Identity.EvaluationId));
  var groupId=snapshots[0].Identity.GroupId;var input=new EsDailyHistoricalSnapshotGroup(groupId,"ControlledProducer",Hash,EsDailyHistoricalScenarioCodec.GroupHash(snapshots,Limits));var producer=new EsDailyHistoricalProducerManifest(1,EsDailyHistoricalScenarioCodec.ProducerContract,input.ProducerId,Hash,"Ticks",new("Inventory","controlled",Hash),[],[new("Market",EsDailyHistoricalFieldOriginKind.Absent,[],null,null,"Not supplied in component fixture")],ImmutableDictionary<string,string>.Empty.Add(groupId,input.SnapshotGroupSha256));
  var rows=sink.Rows.Select((item,index)=>Row(item.Item1,item.Item2,index+1)).ToArray();return new(new(input,producer,snapshots),new(Guid.NewGuid(),1,Hash,Hash),new("ifm_snapshot_run_"+new string('a',32),"ifm_snapshot_role_"+new string('a',32),64,false,false),rows);
 }
 static SnapshotHistoricalAuditQueryRow Row(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,long revision){var id=Guid.NewGuid();var payload=new EsDailyStrategyPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded"),id.ToString("D"),snapshot,result,null);var source=EsDailyAuditEventFactory.Create(payload,id,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(snapshot.Identity.GroupId),snapshot.Identity.EvaluationId,DateTime.UtcNow,Limits);var json=JsonSerializer.Serialize(result,EsDailySnapshotJson.CreateOptions());using var doc=JsonDocument.Parse(json);var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(doc.RootElement),Limits);return new(snapshot.Identity.EvaluationId,(int)result.Operator,result.DecisionId,snapshot.SnapshotHash,hash,json,id,source.AggregateId,revision,source.PayloadSha256,source.PayloadSchemaName,"Projected",source.PayloadUtf8.ToArray());}
 static EsDailyHistoricalAuditReadback Decode(Fixture f,IReadOnlyList<SnapshotHistoricalAuditQueryRow> rows)=>SnapshotHistoricalAuditReadbackReader.Decode(f.Group,f.Subject,f.Source,"ActualComponentQueryObservation",100,rows,Limits);
 [Theory][InlineData(true)][InlineData(false)]
 public async Task Compact_records_require_the_persisted_original_snapshot(bool originalAvailable)
 {
  var f=await Build();var rows=f.Rows.ToArray();var first=rows[0];using var doc=JsonDocument.Parse(first.EventPayload!);
  var old=JsonSerializer.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(doc.RootElement,EsDailySnapshotJson.CreateOptions())!;
  var source=EsDailyAuditEventFactory.Create(new EsDailyStrategyCompactPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded",Major:2),first.OriginEvent.ToString("D"),old.Result,null),first.OriginEvent,Guid.NewGuid(),first.OriginStream!,old.Snapshot.Identity.EvaluationId,DateTime.UtcNow,Limits);
  rows[0]=first with{EventPayload=source.PayloadUtf8.ToArray(),EventPayloadHash=source.PayloadSha256,SnapshotJson=originalAvailable?JsonSerializer.Serialize(old.Snapshot,EsDailySnapshotJson.CreateOptions()):null};
  var actual=Decode(f,rows);Assert.Equal(originalAvailable?20:19,actual.RecordedDecisions.Length);
  if(originalAvailable)Assert.Empty(actual.MissingOrConflictingEvidence);else Assert.NotEmpty(actual.MissingOrConflictingEvidence);
 }
 [Fact]public async Task CompleteRowsRetainResultEventSnapshotHashesWithoutAliasingRevisionAsEventLogId(){var f=await Build();var actual=Decode(f,f.Rows);Assert.Equal(20,actual.RecordedDecisions.Length);Assert.Empty(actual.MissingOrConflictingEvidence);Assert.All(actual.RecordedDecisions,r=>{Assert.NotNull(r.RecordedSnapshot);Assert.NotNull(r.ResultContentSha256);Assert.NotNull(r.EventPayloadSha256);Assert.Equal(EsDailyFieldStatus.Present,r.PersistedEventReceipt.StreamRevision.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,r.PersistedEventReceipt.LogId.Status);});}
 [Fact]public async Task MissingRowsRemainMissingInsteadOfManufacturingTwentyAuditLinks(){var f=await Build();var actual=Decode(f,f.Rows[..19]);Assert.Equal(19,actual.RecordedDecisions.Length);Assert.Contains(actual.MissingOrConflictingEvidence,m=>m.StartsWith("RESEARCH.AUDIT.MISSING:",StringComparison.Ordinal));}
 [Fact]public async Task WrongPayloadOrEmbeddedSnapshotCannotQualifyAReadModelResult(){var f=await Build();var changed=f.Rows.ToArray();changed[0]=changed[0] with{EventPayloadHash=new string('b',64)};Assert.Equal(19,Decode(f,changed).RecordedDecisions.Length);var first=f.Rows[0];using var doc=JsonDocument.Parse(first.EventPayload!);var payload=JsonSerializer.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(doc.RootElement,EsDailySnapshotJson.CreateOptions())!;changed[0]=Row(payload.Snapshot with{Provenance=EsDailyField<EsDailyProvenance>.Present(new(){Classification=EsDailyField<string>.Present("Changed after capture")})},payload.Result,1);Assert.NotEmpty(Decode(f,changed).MissingOrConflictingEvidence);}
 [Fact]public async Task ExtraOrConflictingGroupRowsAreExplicitAndBounded(){var f=await Build();var extra=f.Rows.Append(f.Rows[0]).ToArray();Assert.Contains(Decode(f,extra).MissingOrConflictingEvidence,m=>m=="RESEARCH.AUDIT.GROUP_ROW_LIMIT_EXCEEDED");Assert.Throws<InvalidDataException>(()=>Decode(f,extra.Append(f.Rows[0]).ToArray()));var wrong=f.Rows.ToArray();wrong[0]=wrong[0] with{OriginStream="another-stream"};Assert.Equal(19,Decode(f,wrong).RecordedDecisions.Length);}
}
