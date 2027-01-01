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
    return new EsDailyStrategySnapshot{Identity=identity,SnapshotHash=new('c',64),ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){GeneratedNs=Ns(1793802603000001000+i*1000000000L),SignalCreatedNs=Ns(1793802603000002000+i*1000000000L),OriginalCreatedOnNs=Ns(1793802603000000000+i*1000000000L),ExchangeEventNs=Ns(1793802603000001000+i*1000000000L),KnowledgeCutNs=Ns(1793802603000002000+i*1000000000L)}),Trigger=EsDailyField<EsDailyTrigger>.Present(new(){PublicationKind=EsDailyField<string>.Present("FuturesItiSignalGeneratedCompleteEvent"),Mode=EsDailyField<string>.Present("TrendDirectionChanged"),Trend=EsDailyField<string>.Present("UpTrend"),Price=missingPrice?new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Value=price,Reason="Unit missing wrapper with carried value"}:EsDailyField<EsDailyNumber>.Present(price)})};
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
  Assert.Equal(new long[]{1,2,3,4},all);Assert.Equal(4,output.View!.Batches.Length);Assert.Equal(2+rows.GetArrayLength(),first.GetProperty("statusRows").GetArrayLength());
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
 [Fact]public void Shared_snapshot_uses_retained_markers_Eastern_time_and_stable_concise_workflow_statuses()
 {
  var output=Fixture(2);var page=Wire(BacktestingResidentDisplayProjection.Display(output));var snapshot=page.GetProperty("snapshot");
  Assert.Equal(2,snapshot.GetProperty("rows").GetArrayLength());Assert.Equal(2,snapshot.GetProperty("signals").GetArrayLength());
  var row=snapshot.GetProperty("rows")[0];var signal=snapshot.GetProperty("signals")[0];
  Assert.Equal(row.GetProperty("triggerIdentity").GetString(),signal.GetProperty("identity").GetString());Assert.Equal(6000,signal.GetProperty("price").GetDouble());Assert.Equal("Up",signal.GetProperty("direction").GetString());
  Assert.Equal("2026-11-04 09:30:03.000",row.GetProperty("occurredOn").GetString());Assert.Single(row.GetProperty("actors").EnumerateArray());
  var status=page.GetProperty("statusRows")[2];Assert.Equal("",status.GetProperty("phase").GetString());Assert.StartsWith("No Trade: ",status.GetProperty("message").GetString());
  var repeat=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("statusRows")[2];Assert.Equal(status.GetProperty("id").GetString(),repeat.GetProperty("id").GetString());Assert.Equal(status.GetProperty("time").GetString(),repeat.GetProperty("time").GetString());
 }
 [Fact]public void Projection_rejects_foreign_generation_and_unselected_workflow_details()
 {
  var output=Fixture(1);Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Display(output with{View=output.View! with{Generation=2}}));
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Charts(output with{View=output.View! with{RunId=Guid.NewGuid()}},null));
  var trigger=output.View!.Batches[0].Snapshots[0].Identity.OriginalTriggerId;
  Assert.Equal(404,Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Workflow(output,trigger,"MorningBear")).Status);
 }
 [Fact]public void Milestone_updates_keep_workflow_rows_but_never_create_ITI_markers()
 {
  var output=Fixture(2);var batch=output.View!.Batches[1];
  var snapshots=batch.Snapshots.Select(s=>s with{Trigger=EsDailyField<EsDailyTrigger>.Present(s.Trigger.Value! with{PublicationKind=EsDailyField<string>.Present("NativePriceMilestone")})}).ToImmutableArray();
  output=output with{View=output.View with{Batches=output.View.Batches.SetItem(1,batch with{Snapshots=snapshots})}};
  var shared=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("snapshot");
  Assert.Equal(2,shared.GetProperty("rows").GetArrayLength());Assert.Single(shared.GetProperty("signals").EnumerateArray());Assert.Equal("Daily",shared.GetProperty("strategyTimeframes")[0].GetProperty("id").GetString());
 }
 [Fact]public void Qualified_prepared_ITI_kind_is_a_marker_and_missing_inputs_are_strategy_errors()
 {
  var output=Fixture(1);var batch=output.View!.Batches[0];
  batch=batch with{Snapshots=batch.Snapshots.Select(s=>s with{Trigger=EsDailyField<EsDailyTrigger>.Present(s.Trigger.Value! with{PublicationKind=EsDailyField<string>.Present("Prepared.ExistingAsymmetricIti.v1")})}).ToImmutableArray(),Decisions=batch.Decisions.Select(d=>d with{BusinessDecision=EsDailyBusinessDecision.InputUnavailable,Explanation="Captured input unavailable: Market"}).ToImmutableArray()};
  output=output with{View=output.View with{Batches=[batch]}};var page=Wire(BacktestingResidentDisplayProjection.Display(output));
  Assert.Single(page.GetProperty("snapshot").GetProperty("signals").EnumerateArray());Assert.StartsWith("Strategy Error: ",page.GetProperty("statusRows")[2].GetProperty("message").GetString());
 }
 static BacktestingResidentOutput Prefix(int count,EsDailyBusinessDecision? terminal=null,EsDailyExecutionStatus status=EsDailyExecutionStatus.Evaluated)
 {
  var output=Fixture(1);var batch=output.View!.Batches[0];
  batch=batch with{Decisions=batch.Decisions.Where(d=>(int)d.Operator<=count).Select(d=>d with{ExecutionStatus=(int)d.Operator==count?status:EsDailyExecutionStatus.Evaluated,BusinessDecision=(int)d.Operator==count&&terminal is not null?terminal:d.Operator switch{EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,EsDailyOperator.RiskManagement=>EsDailyBusinessDecision.RiskApproved,_=>EsDailyBusinessDecision.Eligible},Explanation="Actual "+d.Operator+" decision"}).ToImmutableArray()};
  return output with{View=output.View with{Batches=[batch]}};
 }
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
 public void Every_processed_decision_through_first_no_trade_is_visible_once(int stage)
 {
  var page=Wire(BacktestingResidentDisplayProjection.Display(Prefix(stage,EsDailyBusinessDecision.NotEligible)));var row=page.GetProperty("rows")[0];var grid=page.GetProperty("snapshot").GetProperty("rows")[0];
  Assert.Equal(stage,row.GetProperty("operators").GetArrayLength());Assert.Equal(stage,grid.GetProperty("actors").GetArrayLength());Assert.Equal("No Trade",grid.GetProperty("endState").GetString());
  for(var i=0;i<stage;i++)Assert.Equal(i==stage-1?"No Trade":"Continued",grid.GetProperty("actors")[i].GetProperty("state").GetString());
  Assert.Single(page.GetProperty("statusRows").EnumerateArray().Where(s=>s.GetProperty("message").GetString()!.StartsWith("No Trade:",StringComparison.Ordinal)));
 }
 [Fact]public void Historical_blocked_tail_remains_in_detail_without_five_blue_indicators()
 {
  var output=Prefix(5);var batch=output.View!.Batches[0];batch=batch with{Decisions=batch.Decisions.Select(d=>d with{BusinessDecision=d.Operator==EsDailyOperator.MarketCondition?EsDailyBusinessDecision.NotEligible:d.Operator>EsDailyOperator.MarketCondition?EsDailyBusinessDecision.BlockedByUpstream:d.BusinessDecision}).ToImmutableArray()};output=output with{View=output.View with{Batches=[batch]}};
  var page=Wire(BacktestingResidentDisplayProjection.Display(output));Assert.Equal(5,page.GetProperty("rows")[0].GetProperty("operators").GetArrayLength());var actors=page.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("actors");Assert.Equal(2,actors.GetArrayLength());Assert.Equal("Continued",actors[0].GetProperty("state").GetString());Assert.Equal("No Trade",actors[1].GetProperty("state").GetString());
 }
 [Theory][InlineData("InputUnavailable")][InlineData("ConfigurationUnavailable")]
 public void Input_errors_end_once_in_red_and_do_not_become_no_trade(string decision)
 {
  var page=Wire(BacktestingResidentDisplayProjection.Display(Prefix(2,Enum.Parse<EsDailyBusinessDecision>(decision))));var grid=page.GetProperty("snapshot").GetProperty("rows")[0];Assert.Equal("Strategy Error",grid.GetProperty("endState").GetString());Assert.Equal(2,grid.GetProperty("actors").GetArrayLength());Assert.Equal("Continued",grid.GetProperty("actors")[0].GetProperty("state").GetString());Assert.Equal("Error",grid.GetProperty("actors")[1].GetProperty("state").GetString());
 }
 [Fact]public void Positive_prefix_and_risk_approval_are_pending_not_no_trade_or_submission()
 {
  foreach(var count in new[]{2,5}){var page=Wire(BacktestingResidentDisplayProjection.Display(Prefix(count)));var row=page.GetProperty("snapshot").GetProperty("rows")[0];Assert.Equal("Pending",row.GetProperty("endState").GetString());Assert.Equal(2,page.GetProperty("statusRows").GetArrayLength());if(count==5)Assert.Equal("Processing",row.GetProperty("actors")[4].GetProperty("state").GetString());}
 }
 [Fact]public void Date_time_is_generated_time_and_unknown_generation_never_falls_back_to_event_time()
 {
  var output=Prefix(1,EsDailyBusinessDecision.NotEligible);var batch=output.View!.Batches[0];var snapshots=batch.Snapshots.Select(s=>s with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present(s.ObservationCut.Value! with{GeneratedNs=Ns(1793802604123000000),SignalCreatedNs=Ns(1793802605000000000),OriginalCreatedOnNs=Ns(1793802400000000000)})}).ToImmutableArray();
  var generated=output with{View=output.View with{Batches=[batch with{Snapshots=snapshots}]}};Assert.Equal("2026-11-04 09:30:04.123",Wire(BacktestingResidentDisplayProjection.Display(generated)).GetProperty("snapshot").GetProperty("rows")[0].GetProperty("occurredOn").GetString());
  var unknown=snapshots.Select(s=>s with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present(s.ObservationCut.Value! with{GeneratedNs=new(),SignalCreatedNs=new()})}).ToImmutableArray();var page=Wire(BacktestingResidentDisplayProjection.Display(output with{View=output.View with{Batches=[batch with{Snapshots=unknown}]}}));var row=page.GetProperty("snapshot").GetProperty("rows")[0];Assert.Equal("",row.GetProperty("occurredOn").GetString());Assert.Equal("Strategy Error",row.GetProperty("endState").GetString());
 }
 [Fact]public void After_observer_failure_is_workflow_error_without_rewriting_successful_operator()
 {
  var output=Prefix(2);var batch=output.View!.Batches[0];batch=batch with{WorkflowFailures=batch.Snapshots.ToImmutableDictionary(s=>s.Identity.SnapshotId,s=>new EsDailyWorkflowFailure(EsDailyOperator.MarketCondition,"After","ObserverFailure","The observer failed after the actual operator result."))};
  var page=Wire(BacktestingResidentDisplayProjection.Display(output with{View=output.View with{Batches=[batch]}}));var row=page.GetProperty("rows")[0];var grid=page.GetProperty("snapshot").GetProperty("rows")[0];
  Assert.Equal("StrategyError",row.GetProperty("terminalState").GetString());Assert.Equal("Strategy Error",grid.GetProperty("endState").GetString());Assert.Equal(2,grid.GetProperty("actors").GetArrayLength());Assert.All(grid.GetProperty("actors").EnumerateArray(),a=>Assert.Equal("Continued",a.GetProperty("state").GetString()));Assert.Contains("After",row.GetProperty("terminalExplanation").GetString());
 }
 [Fact]public void Saved_explanations_remain_exact_in_actor_tooltips_terminal_console_and_dev_details_roots()
 {
  var output=Prefix(3,EsDailyBusinessDecision.NotEligible);var batch=output.View!.Batches[0];var exact="Observed  2.50 points; required 3.00 points.\n"+new string('x',210);batch=batch with{Decisions=batch.Decisions.Select((d,i)=>d with{Explanation=i+": "+exact}).ToImmutableArray()};output=output with{View=output.View with{Batches=[batch]}};
  var page=Wire(BacktestingResidentDisplayProjection.Display(output));var row=page.GetProperty("rows")[0];var actors=page.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("actors");var actual=batch.Decisions.Where(d=>d.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).ToArray();
  Assert.Equal(3,actors.GetArrayLength());for(var i=0;i<3;i++){Assert.Equal(actual[i].Explanation,row.GetProperty("operators")[i].GetProperty("explanation").GetString());Assert.Equal(actual[i].Explanation,actors[i].GetProperty("value").GetString());}
  var transport=EsDailySnapshotJson.CreateOptions();var restored=JsonSerializer.Deserialize<BacktestingResidentResultBatch>(JsonSerializer.SerializeToUtf8Bytes(batch,transport),transport)!;Assert.Equal(batch.Decisions.Select(d=>d.Explanation),restored.Decisions.Select(d=>d.Explanation));
  Assert.EndsWith(actual[^1].Explanation,page.GetProperty("statusRows").EnumerateArray().Single(s=>s.GetProperty("message").GetString()!.StartsWith("No Trade:")).GetProperty("message").GetString());
  var detail=Wire(BacktestingResidentDisplayProjection.Workflow(output,batch.Snapshots[0].Identity.OriginalTriggerId,"MorningBull"));var roots=detail.GetProperty("roots");Assert.Equal(new[]{"Workflow","ITI Signal","Workflow Pipeline"},roots.EnumerateArray().Select(r=>r.GetProperty("label").GetString()));var stages=roots[2].GetProperty("children");Assert.Equal(3,stages.GetArrayLength());
  for(var i=0;i<3;i++)Assert.Equal(actual[i].Explanation,stages[i].GetProperty("properties").EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="Explanation").GetProperty("value").GetString());
 }
 [Fact]public void Details_show_actual_atr_cohort_and_locked_threshold_as_distinct_values()
 {
  var output=Prefix(3,EsDailyBusinessDecision.NotEligible);var batch=output.View!.Batches[0];var snapshot=batch.Snapshots[0];
  EsDailyField<EsDailyNumber> D(string value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","UnitOnly",ExactText:value));
  snapshot=snapshot with{DcIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(new(){Atr14=D("6.843271991084389"),CohortId=EsDailyField<string>.Present("actual-cohort"),IntervalNs=Ns(300000000000),BarEndNs=Ns(1793802600000000000)}),MorningBull=EsDailyField<EsDailyMorningBullPayload>.Present(new(){Wave=EsDailyField<EsDailyWaveFacts>.Present(new(){LockedThreshold=D("10")})})};output=output with{View=output.View with{Batches=[batch with{Snapshots=batch.Snapshots.SetItem(0,snapshot)}]}};
  var detail=Wire(BacktestingResidentDisplayProjection.Workflow(output,snapshot.Identity.OriginalTriggerId,"MorningBull"));var p=detail.GetProperty("roots")[1].GetProperty("properties").EnumerateArray().ToDictionary(x=>x.GetProperty("name").GetString()!,x=>x.GetProperty("value").GetString());Assert.Equal("6.843271991084389",p["DC 5-minute ATR14"]);Assert.Equal("10",p["Locked Entry Threshold"]);Assert.Equal("actual-cohort",p["ATR Cohort"]);
 }
 [Fact]public void Daily_graph_matches_development_direction_and_overshoot_filter_without_filtering_grid_rows()
 {
  string[] modes=["Trending","TrendExtremeChanged","TrendDirectionChanged","TrendReversalChanged","PredictedIntervalChanged","HoldTradeChanged","InTradeChanged","TrendOvershootExtended","TrendOvershootReversal"];
  var output=Fixture(modes.Length);output=output with{View=output.View! with{Batches=output.View.Batches.Select((b,i)=>b with{Snapshots=b.Snapshots.Select(s=>s with{Trigger=s.Trigger with{Value=s.Trigger.Value! with{Mode=EsDailyField<string>.Present(modes[i])}}}).ToImmutableArray()}).ToImmutableArray()}};
  var shared=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("snapshot");Assert.Equal(modes.Length,shared.GetProperty("rows").GetArrayLength());Assert.Equal(new[]{"Up","OvershootExtended","OvershootReversal"},shared.GetProperty("signals").EnumerateArray().Select(s=>s.GetProperty("direction").GetString()));
  var batch=output.View.Batches[2];var down=output with{View=output.View with{Batches=[batch with{Snapshots=batch.Snapshots.Select(s=>s with{Trigger=s.Trigger with{Value=s.Trigger.Value! with{Trend=EsDailyField<string>.Present("DownTrend")}}}).ToImmutableArray()}]}};
  Assert.Equal("Down",Wire(BacktestingResidentDisplayProjection.Display(down)).GetProperty("snapshot").GetProperty("signals")[0].GetProperty("direction").GetString());
  var price=down with{View=down.View! with{Batches=[down.View.Batches[0] with{Snapshots=down.View.Batches[0].Snapshots.Select(s=>s with{Trigger=s.Trigger with{Value=s.Trigger.Value! with{PublicationKind=EsDailyField<string>.Present("Prepared.NativePriceMilestone")}}}).ToImmutableArray()}]}};var pricePage=Wire(BacktestingResidentDisplayProjection.Display(price)).GetProperty("snapshot");Assert.Empty(pricePage.GetProperty("signals").EnumerateArray());Assert.Single(pricePage.GetProperty("rows").EnumerateArray());
 }
 [Theory][InlineData("Bull.First25Crossing","MorningBull-Entry")][InlineData("Bull.First15Crossing","Price Milestone")][InlineData("Bear.FirstExtension","Price Milestone")]
 public void Entry_label_comes_from_actual_milestone_kind_even_when_regime_rejects(string kind,string expected)
 {
  var output=Prefix(1,EsDailyBusinessDecision.NotEligible);var batch=output.View!.Batches[0];var milestone=EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(new{Milestones=new[]{new{Kind=kind}}}));
  var snapshots=batch.Snapshots.Select(s=>s with{Trigger=s.Trigger with{Value=s.Trigger.Value! with{PublicationKind=EsDailyField<string>.Present("ES.Daily.NativePriceMilestone.v1")}},Extensions=s.Extensions.SetItem("ES.Daily.NativePriceMilestone.v1",milestone)}).ToImmutableArray();output=output with{View=output.View with{Batches=[batch with{Snapshots=snapshots}]}};
  var shared=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("snapshot");Assert.Equal(expected,shared.GetProperty("rows")[0].GetProperty("signal").GetString());Assert.Single(shared.GetProperty("rows")[0].GetProperty("actors").EnumerateArray());Assert.Empty(shared.GetProperty("signals").EnumerateArray());
 }
 [Fact]public void Normal_ES_bars_use_causal_six_hour_window_and_preserve_authentic_trigger_values()
 {
  const long end=1_800_000_000_000_000_000L;const long step=15_000_000_000L;
  var source=new BacktestingPreparedEsBarSource(new("UnitOnly",new('a',64),"UnitOnly",false,"ActualTestAvailability"),[
   new(end-21_600_000_000_000L-step,end-step,999,1,2),
   new(end-step,end-step,6000.25m,6010.5,5990.5),
   new(end,end+1,6001,6011,5991)]);
  var wire=Wire(BacktestingResidentDisplayProjection.ResidentEsBarHistory(source,end,"2026-11-09"));
  Assert.Single(wire.EnumerateArray());var bar=wire[0];
  Assert.Equal("FifteenSeconds",bar.GetProperty("barRateType").GetString());
  Assert.Equal("6000.25",bar.GetProperty("barValue").GetString());
  Assert.Equal(6010.5,bar.GetProperty("upTrendTrigger").GetDouble());Assert.Equal(5990.5,bar.GetProperty("downTrendTrigger").GetDouble());
  Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks((end-step)/100),DateTimeOffset.Parse(bar.GetProperty("barDate").GetString()!,CultureInfo.InvariantCulture));
  Assert.Empty(BacktestingResidentDisplayProjection.ResidentEsBarHistory(source,null,"2026-11-09"));
  Assert.Empty(BacktestingResidentDisplayProjection.ResidentEsBarHistory(null,end,"2026-11-09"));
 }
}
