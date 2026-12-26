using NSubstitute;
using Ifm.SnapshotFinancialProtection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public class ActualOwnerBindingTests
{
 [Fact]public async Task Real_clock_adapter_cannot_claim_an_unstarted_paper_owner_is_ready_or_query_its_database()
 {
  EsDailyNumber Number(string value,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",value);
  var mapping=new EsDailyClockMapping("ControlledIdentity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",Number("0","ns"),Number("0","ns"),Number("1","ratio"),Number("1","ratio"));var run=Guid.NewGuid();var generation=Guid.NewGuid();
  await using var clock=new SnapshotFinancialClock(mapping,run,generation,new(16,128),_=>ValueTask.CompletedTask,1000);using var frame=clock.EnterReplayFrame(run,generation,Guid.NewGuid());using var timer=clock.Schedule("ControlledTimerDoesNotStartHost",Timeout.InfiniteTimeSpan,Timeout.InfiniteTimeSpan,_=>ValueTask.CompletedTask);await clock.AdvanceAndDrainAsync(1000,0,default);
  var paper=new EsDailyPaperOwner(null!,null!,null!,null!,null!,null!,null!,null!,null!,new(),new(),null!,null!,clock,null!,new(clock,clock,"Controlled",100,200));
  var original=Substitute.For<IEventSourceActorDbContext>();var source=new EsDailySourceReadStore(original);var owner=FinancialProtectionBindings.CreateOwner(clock,run,generation,paper,new(Guid.NewGuid(),new(2026,11,4),"ES20261218","Controlled"),Guid.NewGuid());
  var file=Directory.GetFiles(@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\w04\private\components\sp10-batch-fb3cd0a62cdc40b5b3d53bce519571ad\runtime\preserved","prepared-*.risk-v1",SearchOption.AllDirectories)[0];var input=EsDailySnapshotRiskInputCodec.Decode(File.ReadAllBytes(file));Assert.Null(await owner.AcquireAsync(input,default));Assert.False(paper.Ready);Assert.Empty(original.ReceivedCalls());paper.Dispose();
 }
}

