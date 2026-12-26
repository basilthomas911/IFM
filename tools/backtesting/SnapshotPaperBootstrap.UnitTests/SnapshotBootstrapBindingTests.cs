using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class SnapshotBootstrapBindingTests
{
 sealed class Env(string name):IHostEnvironment
 {public string EnvironmentName{get;set;}=name;public string ApplicationName{get;set;}="ControlledBindingOnly";public string ContentRootPath{get;set;}=Path.GetTempPath();public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
 public class Broker:DispatchProxy
 {public string Alias="Owned.Emulator";public BrokerEnvironment Kind=BrokerEnvironment.Emulator;public int FinancialCalls;protected override object? Invoke(MethodInfo? method,object?[]? args)=>method?.Name switch{"get_Environment"=>Kind,"get_AccountAlias"=>Alias,_=>Unexpected()};object Unexpected(){FinancialCalls++;throw new InvalidOperationException("No financial operation permitted by guard fixture");}}
 [Theory][InlineData("valid")][InlineData("development")][InlineData("missing-source")][InlineData("foreign-source")][InlineData("wrong-account")][InlineData("live-broker")][InlineData("no-frame")]
 public async Task SnapshotBootstrapRequiresActualOwnedReplayBindingBeforeAnyFinancialOperation(string field)
 {
  var run=Guid.NewGuid();var generation=Guid.NewGuid();var id=new EsDailySessionEntityId(run,new(2026,11,4),"ES20261218","ControlledBinding_NoFinancialSession");
  EsDailyNumber N(string v,string unit)=>new(EsDailyNumericType.Int64,unit,"ControlledBindingOnly",v);
  await using var clock=new SnapshotFinancialClock(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),run,generation,new(4,4),_=>ValueTask.CompletedTask);
  var replay=new EsDailyReplayExecutionBinding(clock,clock,"Owned.Emulator",101,701);
  replay.Bind(new("Owned.Emulator",101,701,run,1,new('a',64),1,id.Date,id.Contract,[],Guid.NewGuid(),Guid.NewGuid(),1,"Owned.Reference"){Automatic=true,ExpectedAssignmentRevision=1});
  if(field!="missing-source")replay.BindSnapshotSource(field=="foreign-source"?id with{ScopeId=Guid.NewGuid()}:id,Guid.NewGuid(),new EsDailyJournalReadLimits(100,10,10,100,4096,8192,8192,65536,16,10000));
  var broker=DispatchProxy.Create<ITradeBroker,Broker>();var probe=(Broker)(object)broker;if(field=="wrong-account")probe.Alias="Foreign";if(field=="live-broker")probe.Kind=BrokerEnvironment.Live;
  using var paper=new EsDailyPaperOwner(null!,new Env(field=="development"?"Development":"Backtesting"),broker,null!,null!,null!,null!,null!,null!,new(),new(),null!,null!,clock,NullLogger<EsDailyPaperOwner>.Instance,replay);
  using var frame=field=="no-frame"?null:clock.EnterReplayFrame(run,generation,Guid.NewGuid());
  var method=typeof(EsDailyPaperOwner).GetMethod("RequireSnapshotBootstrapBinding",BindingFlags.Instance|BindingFlags.NonPublic)!;
  if(field=="valid")method.Invoke(paper,[id]);else Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(()=>method.Invoke(paper,[id])).InnerException);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>paper.RetireUntradedSnapshotStartupAsync(default));
  Assert.Equal(0,probe.FinancialCalls);Assert.False(paper.Ready);
 }
}
