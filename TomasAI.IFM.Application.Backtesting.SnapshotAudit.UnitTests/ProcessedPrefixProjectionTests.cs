using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

public sealed class ProcessedPrefixProjectionTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static string Hash(EsDailyOperatorResult r)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits);
 static EsDailyOperatorResult[] Results(EsDailyStrategySnapshot s,int count,bool continued=false,bool afterTerminal=false)
 {
  var actual=new List<EsDailyOperatorResult>();for(var i=1;i<=count;i++)actual.Add(new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId=Guid.NewGuid().ToString("D"),Operator=(EsDailyOperator)i,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=i==count&&!continued||afterTerminal&&i==1?EsDailyBusinessDecision.NotEligible:EsDailyBusinessDecision.Eligible,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="ProjectionFixture",ReasonCode="UNIT.PREFIX",Explanation="Supplied processed-prefix recording fixture",PreviousResults=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray()});return actual.ToArray();
 }
 static EsDailyAuditEvent Final(EsDailyStrategySnapshot s,EsDailyOperatorResult[] actual,int major=2,bool omitFirst=false,EsDailyWorkflowFailure? failure=null)
 {
  var id=Guid.NewGuid();var refs=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray();if(omitFirst)refs=refs.RemoveAt(0);
  return EsDailyAuditEventFactory.Create(new EsDailyStrategyEvaluationFinalized(new("EsDailyStrategyEvaluationFinalized",Major:major),id.ToString("D"),s.Identity,s.SnapshotHash!,refs,new("Applicable",failure is null?"NoTrade":"StrategyError","Ready","Complete","Unknown","NotObserved","Actual terminal decision",true,[]),[],null){WorkflowFailure=failure},id,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(s.Identity.GroupId),s.Identity.EvaluationId,DateTime.UtcNow,Limits);
 }
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)]
 public async Task Finalized_prefix_projects_every_actual_decision_without_requiring_later_operators(int count)
 {
  var s=EsDailySnapshotCapture.Capture(new("prefix-projection","scope",Guid.NewGuid()),null,Limits)[0];var actual=Results(s,count);var tx=new PrefixTransaction(actual);
  Assert.True(await new EsDailySnapshotProjection("replacement",Limits).ApplyAsync(tx,Final(s,actual),1));Assert.NotNull(tx.FinalizedJson);
  using var json=JsonDocument.Parse(tx.FinalizedJson!);Assert.Equal(count,json.RootElement.GetProperty("terminalResults").GetArrayLength());
 }
 [Theory][InlineData(true,false,false)][InlineData(false,true,false)][InlineData(false,false,true)]
 public async Task Nonterminal_gapped_or_continued_after_terminal_prefix_cannot_be_finalized(bool continued,bool gap,bool afterTerminal)
 {
  var s=EsDailySnapshotCapture.Capture(new("prefix-projection","scope",Guid.NewGuid()),null,Limits)[0];var actual=Results(s,2,continued,afterTerminal);var tx=new PrefixTransaction(actual);
  await Assert.ThrowsAsync<InvalidDataException>(()=>new EsDailySnapshotProjection("replacement",Limits).ApplyAsync(tx,Final(s,actual,omitFirst:gap),1));Assert.Null(tx.FinalizedJson);
 }
 [Fact]public void Legacy_five_slot_references_remain_explicitly_supported_but_short_legacy_finalizations_do_not()
 {
  var refs=Enumerable.Range(1,5).Select(i=>new EsDailyResultReference("old-"+i,new('a',64),(EsDailyOperator)i)).ToImmutableArray();
  Assert.True(EsDailyProcessedDecisionSequence.OrderedReferences(refs,legacyFiveSlots:true));Assert.False(EsDailyProcessedDecisionSequence.OrderedReferences(refs.Take(3).ToImmutableArray(),legacyFiveSlots:true));Assert.True(EsDailyProcessedDecisionSequence.SupportsFinalization(new("EsDailyStrategyEvaluationFinalized")));Assert.True(EsDailyProcessedDecisionSequence.SupportsFinalization(new("EsDailyStrategyEvaluationFinalized",Major:2)));
 }
 [Fact]public async Task Explicit_actual_boundary_error_can_finalize_positive_prefix_without_fabricating_operator_error()
 {
  var s=EsDailySnapshotCapture.Capture(new("prefix-projection","scope",Guid.NewGuid()),null,Limits)[0];var actual=Results(s,2,continued:true);var tx=new PrefixTransaction(actual);var failure=new EsDailyWorkflowFailure(EsDailyOperator.MarketCondition,"After","InjectedObserverFailure","Supplied actual observer fault");
  Assert.True(await new EsDailySnapshotProjection("replacement",Limits).ApplyAsync(tx,Final(s,actual,failure:failure),1));Assert.NotNull(tx.FinalizedJson);
  var invalid=new PrefixTransaction(actual);await Assert.ThrowsAsync<InvalidDataException>(()=>new EsDailySnapshotProjection("replacement",Limits).ApplyAsync(invalid,Final(s,actual,failure:failure with{Operator=EsDailyOperator.RegimeDiscovery}),1));Assert.Null(invalid.FinalizedJson);
 }
 sealed class PrefixTransaction(EsDailyOperatorResult[] actual):IEnlistedPostgresTransaction
 {
  public string? FinalizedJson;
  public Task<int> ExecuteAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){if(sql.Contains("SET finalized_data="))FinalizedJson=(string)values[1]!;return Task.FromResult(1);}
  public Task<object?> ScalarAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null)=>Task.FromResult<object?>(null);
  public Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] values,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null)
  {
   var output=new List<T>();if(!sql.Contains("SELECT decision_id,content_hash,operator_ordinal,result_data::text"))return Task.FromResult<IReadOnlyList<T>>(output);
   var data=new DataTable();data.Columns.Add("decision",typeof(string));data.Columns.Add("hash",typeof(string));data.Columns.Add("ordinal",typeof(int));data.Columns.Add("json",typeof(string));foreach(var r in actual)data.Rows.Add(r.DecisionId,Hash(r),(int)r.Operator,JsonSerializer.Serialize(r,EsDailySnapshotJson.CreateOptions()));using var reader=data.CreateDataReader();while(reader.Read())output.Add(map(reader));return Task.FromResult<IReadOnlyList<T>>(output);
  }
 }
}
