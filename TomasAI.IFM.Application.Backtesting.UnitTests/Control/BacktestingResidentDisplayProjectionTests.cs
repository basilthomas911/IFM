using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Bounded read-model tests with controlled data; not strategy/financial qualification.</summary>
public sealed class BacktestingResidentDisplayProjectionTests
{
 static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
 static JsonElement Wire(object value)=>JsonSerializer.SerializeToElement(value,Json);
 static EsDailyField<EsDailyNumber> Ns(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","UnitOnly",ExactText:n.ToString(CultureInfo.InvariantCulture)));
 static BacktestingResidentOutput Fixture(int count=4,int explanationLength=32,bool missingPrice=false)
 {
  var id=Guid.NewGuid();var day=new DateOnly(2026,11,4);var at=DateTimeOffset.Parse("2026-11-04T14:30:03Z",CultureInfo.InvariantCulture);var batches=ImmutableArray.CreateBuilder<BacktestingResidentResultBatch>();
  for(var i=0;i<count;i++)
  {
   var trigger=Guid.NewGuid();var snapshots=new[]{EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear}.Select(strategy=>
   {
    var identity=new EsDailyIdentity(new("EsDailyStrategySnapshot"),id.ToString("N"),id.ToString("N"),trigger,"evaluation/"+i+strategy,"snapshot/"+i+strategy,"group/"+i,strategy,"Daily","UnitOnly");
    var price=new EsDailyNumber(EsDailyNumericType.Decimal,"points","UnitOnly",ExactText:(6000+i).ToString(CultureInfo.InvariantCulture));
    return new EsDailyStrategySnapshot{Identity=identity,SnapshotHash=new('c',64),ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){OriginalCreatedOnNs=Ns(1793802603000001000+i*1000000000L),ExchangeEventNs=Ns(1793802603000001000+i*1000000000L),KnowledgeCutNs=Ns(1793802603000002000+i*1000000000L)}),Trigger=EsDailyField<EsDailyTrigger>.Present(new(){Price=missingPrice?new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Value=price,Reason="Unit missing wrapper with carried value"}:EsDailyField<EsDailyNumber>.Present(price)})};
   }).ToImmutableArray();
   var decisions=snapshots.SelectMany(s=>Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyOperatorResult{Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId=s.Identity.SnapshotId+op,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="UNIT_ONLY",Explanation=new('x',explanationLength),EvaluatorVersion="UnitOnly"})).ToImmutableArray();
   batches.Add(new(i+1,snapshots,decisions));
  }
  var run=new BacktestingRunReceipt(id,1,11,Guid.NewGuid(),"Completed",new('a',64),"","","Unit only",at,at,true);
  return new(run,Guid.NewGuid(),1,["MorningBull"],"Completed","SaveFailed",new(BacktestingResidentOutcome.NoTrade,"UnitOnly",Wire(new{scope="UnitOnly"})),null,new(id,1,11,Guid.NewGuid(),0,batches.ToImmutable(),false),new(1,2,3,4,5,6),[new("1",at,"Replay","First status line"),new("2",at,"Save","Second status line")],"UNIT_SAVE_FAILURE",null,day);
 }
 [Fact]public void Display_pages_fit_transport_and_preserve_every_selected_row_and_operator()
 {
  var output=Fixture(4,100000);var first=Wire(BacktestingResidentDisplayProjection.Display(output,0,4));var rows=first.GetProperty("rows");Assert.InRange(rows.GetArrayLength(),1,3);Assert.False(first.GetProperty("displayTruncated").GetBoolean());Assert.Equal(4,first.GetProperty("totalRows").GetInt32());
  var all=new List<long>();long after=0;
  do{var page=Wire(BacktestingResidentDisplayProjection.Display(output,after,4));Assert.True(System.Text.Encoding.UTF8.GetByteCount(page.GetRawText())<=BacktestingResidentDisplayProjection.MaximumResponseBytes);foreach(var row in page.GetProperty("rows").EnumerateArray()){Assert.Equal("MorningBull",row.GetProperty("strategy").GetString());Assert.Equal(5,row.GetProperty("operators").GetArrayLength());Assert.Equal(100000,row.GetProperty("operators")[0].GetProperty("explanation").GetString()!.Length);Assert.NotNull(row.GetProperty("timeUtc").GetString());all.Add(row.GetProperty("rowSequence").GetInt64());}if(page.GetProperty("nextAfterRow").ValueKind==JsonValueKind.Null)break;after=page.GetProperty("nextAfterRow").GetInt64();}while(true);
  Assert.Equal(new long[]{1,2,3,4},all);Assert.Equal(4,output.View!.Batches.Length);Assert.Equal(2,first.GetProperty("statusRows").GetArrayLength());
 }
 [Fact]public void Compact_output_keeps_execution_save_status_and_phase_measurements_without_full_view()
 {
  var output=Fixture();var value=Wire(BacktestingResidentDisplayProjection.Compact(output));Assert.Equal(JsonValueKind.Null,value.GetProperty("view").ValueKind);Assert.Equal("Completed",value.GetProperty("executionOutcome").GetString());Assert.Equal("SaveFailed",value.GetProperty("saveState").GetString());Assert.Equal("UNIT_SAVE_FAILURE",value.GetProperty("saveError").GetString());Assert.Equal(6,value.GetProperty("measurements").GetProperty("saveMilliseconds").GetDouble());Assert.Equal(2,value.GetProperty("statusRows").GetArrayLength());Assert.NotNull(output.View);
 }
 [Fact]public void Charts_use_actual_ES_points_and_keep_unavailable_prices_VX_and_outlook_honest()
 {
  var output=Fixture(2);var page=Wire(BacktestingResidentDisplayProjection.Charts(output,"2026-11-04"));var points=page.GetProperty("charts").GetProperty("ES").GetProperty("series")[0].GetProperty("points");Assert.Equal(2,points.GetArrayLength());Assert.Equal(6000,points[0][1].GetDouble());Assert.Equal(6001,points[1][1].GetDouble());Assert.Empty(page.GetProperty("charts").GetProperty("VX").GetProperty("series").EnumerateArray());Assert.Equal(JsonValueKind.Null,page.GetProperty("outlook").ValueKind);Assert.True(page.GetProperty("noCoverage").TryGetProperty("VX",out _));
  var missing=Wire(BacktestingResidentDisplayProjection.Charts(Fixture(2,32,true),null));Assert.Empty(missing.GetProperty("charts").GetProperty("ES").GetProperty("series").EnumerateArray());Assert.True(missing.GetProperty("noCoverage").TryGetProperty("ES",out _));
 }
 [Fact]public void Invalid_cursors_and_oversized_single_rows_fail_explicitly_without_dropping_data()
 {
  var output=Fixture();Assert.Equal(400,Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Display(output,-1)).Status);Assert.Equal(409,Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Display(output,5)).Status);Assert.Equal(404,Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Charts(output,"2026-11-05")).Status);Assert.Equal(413,Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Display(Fixture(1,400000))).Status);
 }
 [Fact]public void Discard_keeps_scope_outcome_and_status_while_resetting_paging_and_chart_data()
 {
  var output=Fixture();var epoch=output.View!.SourceEpoch;var discarded=output with{View=null,Result=null,SaveState="Discarded",SourceEpoch=epoch};var page=Wire(BacktestingResidentDisplayProjection.Display(discarded,4));Assert.Empty(page.GetProperty("rows").EnumerateArray());Assert.Equal(epoch,page.GetProperty("sourceEpoch").GetGuid());Assert.Equal("Completed",page.GetProperty("executionOutcome").GetString());Assert.Equal("Discarded",page.GetProperty("saveState").GetString());Assert.Equal(2,page.GetProperty("statusRows").GetArrayLength());var chart=Wire(BacktestingResidentDisplayProjection.Charts(discarded,null));Assert.Contains("discarded",chart.GetProperty("noCoverage").GetProperty("ES").GetString());Assert.Empty(chart.GetProperty("charts").GetProperty("ES").GetProperty("series").EnumerateArray());
 }
}
