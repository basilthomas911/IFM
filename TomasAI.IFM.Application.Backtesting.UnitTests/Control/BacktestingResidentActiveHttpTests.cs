using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Control projection coverage only; no listener, source calculation or financial qualification.</summary>
public sealed class BacktestingResidentActiveHttpTests
{
 const string Token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 sealed class Routes(IServiceProvider services):IEndpointRouteBuilder
 {public IServiceProvider ServiceProvider=>services;public ICollection<EndpointDataSource> DataSources{get;}=[];public IApplicationBuilder CreateApplicationBuilder()=>new ApplicationBuilder(services);}
 sealed class Latch
 {public readonly TaskCompletionSource<bool> Published=new(TaskCreationOptions.RunContinuationsAsynchronously);public readonly TaskCompletionSource<bool> Release=new(TaskCreationOptions.RunContinuationsAsynchronously);}
 sealed class Runner(Latch[] latches):IBacktestingResidentRunner
 {
  int calls;
  public async Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)
  {
   var latch=latches[calls++];var trigger=Guid.NewGuid();
   var identity=new EsDailyIdentity(new("EsDailyStrategySnapshot"),run.RunId.ToString("N"),run.RunId.ToString("N"),trigger,"unit-evaluation","unit-snapshot","unit-group",EsDailyStrategyCode.MorningBull,"Daily","UnitOnly");
   var snapshot=new EsDailyStrategySnapshot{Identity=identity,SnapshotHash=new('c',64)};
   var decisions=Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyOperatorResult{DecisionId="unit/"+op,Identity=identity,SnapshotHash=snapshot.SnapshotHash,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotEligible,EvaluatorVersion="UnitOnly",ReasonCode="UNIT_ONLY",Explanation="Projection test only."}).ToImmutableArray();
   run.Results!.Publish(new(1,[snapshot],decisions));latch.Published.SetResult(true);
   await latch.Release.Task.WaitAsync(token);
   return new(BacktestingResidentOutcome.NoTrade,"Unit-only projection result",JsonSerializer.SerializeToElement(new{scope="UnitOnly"}));
  }
 }
 static async Task<(int Status,JsonElement Body)> Get(Routes routes,IServiceProvider services,string path,Guid run,long generation,Guid? workflow=null,Guid? routeRun=null)
 {
  var endpoint=routes.DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().Single(e=>e.RoutePattern.RawText==path);
  var http=new DefaultHttpContext{RequestServices=services};http.Connection.RemoteIpAddress=IPAddress.Loopback;http.Request.Method="GET";http.Request.Headers.Authorization="Bearer "+Token;
  http.Request.Headers["X-IFM-Backtesting-Run"]=run.ToString();http.Request.Headers["X-IFM-Backtesting-Generation"]=generation.ToString();
  if(workflow is{} id)http.Request.RouteValues["workflowUpdateId"]=id.ToString();if(routeRun is{} rr)http.Request.RouteValues["runId"]=rr.ToString();
  http.Response.Body=new MemoryStream();await endpoint.RequestDelegate!(http);http.Response.Body.Position=0;using var body=JsonDocument.Parse(http.Response.Body);return(http.Response.StatusCode,body.RootElement.Clone());
 }
 [Fact]public async Task Active_projections_are_generation_fenced_and_never_mix_previous_run_rows()
 {
  await using var services=new ServiceCollection().AddLogging().AddRouting().AddBacktestingResidentSession().BuildServiceProvider();var session=services.GetRequiredService<BacktestingResidentSession>();
  var day=new DateOnly(2026,11,4);var latches=new[]{new Latch(),new Latch()};session.Bind(new(Guid.NewGuid(),1,new("Projection unit fixture",new('a',64),new('b',64),day,day),["MorningBull"],256),new Runner(latches));
  var routes=new Routes(services);routes.MapBacktestingResidentControl(new(Token));Guid? oldTrigger=null;BacktestingRunReceipt? previous=null;
  try{foreach(var latch in latches)
  {
   var run=session.Start(new(Guid.NewGuid(),day,day,50000,new('a',64),new('b',64)));
   try
   {
    await latch.Published.Task.WaitAsync(TimeSpan.FromSeconds(5));var output=session.Output(run.RunId);var view=output.View!;var trigger=view.Batches.Single().Snapshots.Single().Identity.OriginalTriggerId;
    Assert.False(output.Run.IsTerminal);Assert.True(view.IsPartial);
    foreach(var path in new[]{"/api/backtesting/run/publications","/api/backtesting/run/charts","/api/backtesting/run/workflows/{workflowUpdateId:guid}"})
    {
     var reply=await Get(routes,services,path,run.RunId,run.Generation,trigger);Assert.Equal(200,reply.Status);
     Assert.Equal(run.RunId,reply.Body.GetProperty("runId").GetGuid());Assert.Equal(run.Generation,reply.Body.GetProperty("generation").GetInt64());Assert.Equal(view.Revision,reply.Body.GetProperty("revision").GetInt64());Assert.Equal(view.SourceEpoch,reply.Body.GetProperty("sourceEpoch").GetGuid());
     Assert.Equal(409,(await Get(routes,services,path,run.RunId,run.Generation+1,trigger)).Status);
     if(oldTrigger is{} old)Assert.DoesNotContain(old.ToString(),reply.Body.GetRawText());
    }
    var workflow=await Get(routes,services,"/api/backtesting/run/workflows/{workflowUpdateId:guid}",run.RunId,run.Generation,trigger);Assert.Equal(1,workflow.Body.GetProperty("snapshots").GetArrayLength());Assert.Equal(5,workflow.Body.GetProperty("decisions").GetArrayLength());
    if(previous is{} prior)
    {
     Assert.Equal(409,(await Get(routes,services,"/api/backtesting/run/publications",prior.RunId,prior.Generation)).Status);
     Assert.Equal(404,(await Get(routes,services,"/api/backtesting/run/workflows/{workflowUpdateId:guid}",run.RunId,run.Generation,oldTrigger)).Status);
     Assert.Equal(404,(await Get(routes,services,"/api/backtesting/runs/{runId:guid}/charts",prior.RunId,prior.Generation,routeRun:prior.RunId)).Status);
    }
    previous=run;oldTrigger=trigger;
   }
   finally{latch.Release.TrySetResult(true);await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));}
  }}finally{foreach(var latch in latches)latch.Release.TrySetResult(true);using var join=new CancellationTokenSource(TimeSpan.FromSeconds(5));await session.StopAndJoinAsync(join.Token);}
 }
}
