using System.Text.Json;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

public sealed class SourceWaveTests
{
 const string FrozenProfilePath=@"D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\IM00-frozen-profile.json";
 const string CaseRoot=@"D:\IFM\Backtesting\B3-Candidate-Components\morning-bull-exp050-profit-v1\final-case-v1";
 static PreparedWave Load(bool retirePaths=false)
 {
  using var frozen=new FrozenProfile(FrozenProfilePath,Path.Combine(CaseRoot,"case.json"));
  var root=Path.Combine(@"D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\runner-tests",Guid.NewGuid().ToString("N"));
  var input=Path.Combine(root,"input");if(retirePaths)Directory.CreateDirectory(input);
  InputPin Copy(InputPin pin,string name){if(!retirePaths)return pin;var output=Path.Combine(input,name);File.Copy(pin.Path,output);return pin with{Path=output};}
  var c=Copy(frozen.CasePin,"case.json");var tape=Copy(frozen.Input("complete-future-tape.json"),"wave.json");
  var other=new Dictionary<string,InputPin>{{"Raw.DBN",Copy(frozen.Input("source.dbn"),"source.dbn")},{"calibration.json",Copy(frozen.Input("calibration.json"),"calibration.json")}};
  var context=PreparedContextLoader.Load(c,tape,other,e=>e.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!);var wave=new PreparedWave(context);
  if(retirePaths){var retired=Path.Combine(root,"input-after-load");Assert.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,Path.GetFullPath(input));Assert.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,Path.GetFullPath(retired));Directory.Move(input,retired);}
  return wave;
 }
 [Fact]public void Financial_schedule_uses_only_loaded_memory_and_preserves_actual_source_coordinates_and_fresh_ids()
 {
  var wave=Load(true);var firstScope=new FinancialPreparedWaveScope(Guid.NewGuid(),"FinancialFresh","first",wave.Contract,wave.Day,Guid.NewGuid(),1406);
  var first=FinancialSchedule.Prepare(wave,firstScope);var second=FinancialSchedule.Prepare(wave,firstScope with{RunId=Guid.NewGuid(),EvaluationScopeId="second",NativeTradeEpoch=Guid.NewGuid()});
  Assert.Equal(40,first.Length);Assert.Equal(1407,first[0].OriginalRawOrdinal);Assert.Equal(first.Length,second.Length);
  Assert.Empty(first.Select(i=>i.Trigger.OriginalTriggerId).Intersect(second.Select(i=>i.Trigger.OriginalTriggerId)));
  foreach(var item in first){var row=wave.Source[(int)item.OriginalRawOrdinal-1];Assert.Equal(row.EventNs,item.Trigger.EventNs);Assert.Equal(row.ReceiveNs,item.Trigger.KnowledgeCutNs);Assert.Equal(row.Hash,item.Trigger.PayloadSha256);Assert.Equal(firstScope.NativeTradeEpoch.ToString("D"),item.Trigger.SourceEpoch);Assert.Equal(wave.Source.Take((int)row.Ordinal).LongCount(r=>r.Action=="T"),item.Trigger.SourceOrdinal);Assert.Equal(item.Trigger.SourceOrdinal,item.SourceView!.SourceOrdinal);Assert.Equal(item.Trigger.SourceEpoch,item.SourceView.SourceEpoch);Assert.True(item.SourceView.AvailableNs<=item.Trigger.KnowledgeCutNs);Assert.Equal(4,item.SourceView.Targets.Count);}
  Assert.Equal("Bull.ATRmax10",wave.Context.OpeningSnapshots[0].MorningBull.Value!.History.Value!.ClockId.Value);
 }
 [Fact]public void Schedule_refuses_missed_opening_without_replaying_it()
 {var wave=Load();var scope=new FinancialPreparedWaveScope(Guid.NewGuid(),"financial","scope",wave.Contract,wave.Day,Guid.NewGuid(),1407);Assert.Contains("OPENING_ALREADY_PASSED",Assert.Throws<InvalidDataException>(()=>FinancialSchedule.Prepare(wave,scope)).Message);}
 [Fact]public void Schedule_refuses_wrong_account_session_contract_binding()
 {var wave=Load();var scope=new FinancialPreparedWaveScope(Guid.NewGuid(),"financial","scope","ES20270319",wave.Day,Guid.NewGuid(),1406);Assert.Contains("EXACT_SCOPE",Assert.Throws<InvalidDataException>(()=>FinancialSchedule.Prepare(wave,scope)).Message);}
}
