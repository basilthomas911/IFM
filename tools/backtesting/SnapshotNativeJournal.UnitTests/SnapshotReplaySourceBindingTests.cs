using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class SnapshotReplaySourceBindingTests
{
 static EsDailyJournalReadLimits Limits()=>new(2048,64,64,8192,1048576,2097152,8388608,67108864,32,100000);
 static EsDailyClockMapping Mapping(){EsDailyNumber Number(string value,string unit)=>new(EsDailyNumericType.Int64,unit,"SyntheticControlled",value);return new("ControlledIdentity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",Number("0","ns"),Number("0","ns"),Number("1","ratio"),Number("1","ratio"));}
 [Fact]public async Task Explicit_snapshot_source_is_immutable_and_never_inferred_from_the_clock()
 {
  var run=Guid.NewGuid();await using var clock=new SnapshotFinancialClock(Mapping(),run,Guid.NewGuid(),new(16,128),_=>ValueTask.CompletedTask,1000);var binding=new EsDailyReplayExecutionBinding(clock,clock,"ControlledOnly",7,101);Assert.Null(binding.SnapshotSource);
  var id=new EsDailySessionEntityId(run,new(2026,11,4),"ES20261218","ControlledSourceOnly");var epoch=Guid.NewGuid();var limits=Limits();binding.BindSnapshotSource(id,epoch,limits);binding.BindSnapshotSource(id,epoch,limits);var original=binding.SnapshotSource!;original.Require(id,epoch,limits);
  Assert.Throws<InvalidOperationException>(()=>binding.BindSnapshotSource(id,Guid.NewGuid(),limits));Assert.Equal(original,binding.SnapshotSource);Assert.Throws<InvalidDataException>(()=>original.Require(id,epoch,limits with{MaximumFrames=2049}));Assert.Throws<InvalidDataException>(()=>original.Require(id with{Contract="ES20270319"},epoch,limits));
 }
 [Fact]public void Invalid_source_or_unbounded_recipe_is_rejected_before_it_can_be_installed()
 {
  var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","ControlledSourceOnly");Assert.Throws<ArgumentException>(()=>new EsDailySnapshotReplaySourceBinding(id,Guid.Empty,Limits()).Validate());Assert.Throws<ArgumentException>(()=>new EsDailySnapshotReplaySourceBinding(id,Guid.NewGuid(),Limits() with{MaximumRowsPerPage=int.MaxValue}).Validate());
 }
}
