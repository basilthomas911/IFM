using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Invokes endpoint delegates in memory. No HTTP listener or application service starts.</summary>
public sealed class BacktestingResidentHttpTests
{
 sealed class HasBody:Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature{public bool CanHaveBody=>true;}
 const string Token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 sealed class Routes(IServiceProvider services):IEndpointRouteBuilder
 {public IServiceProvider ServiceProvider=>services;public ICollection<EndpointDataSource> DataSources{get;}=[];public IApplicationBuilder CreateApplicationBuilder()=>new ApplicationBuilder(services);}
 sealed class Runner:IBacktestingResidentRunner
 {public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext context,CancellationToken token)=>Task.FromResult(new BacktestingResidentRunResult(BacktestingResidentOutcome.NoTrade,"Unit-only",JsonSerializer.SerializeToElement(new{charts=new{unit="actual-port-value"}})));}
 static async Task<DefaultHttpContext> Invoke(Routes routes,string route,IServiceProvider services,string method="GET",object? body=null,bool authorized=true,Guid? id=null,long? generation=null,string? workflowId=null)
 {
  var endpoint=routes.DataSources.SelectMany(d=>d.Endpoints).OfType<RouteEndpoint>().Single(e=>e.RoutePattern.RawText==route);
  var http=new DefaultHttpContext{RequestServices=services};http.Connection.RemoteIpAddress=IPAddress.Loopback;http.Request.Method=method;http.Response.Body=new MemoryStream();
  if(authorized)http.Request.Headers.Authorization="Bearer "+Token;
  if(id is{} run){http.Request.RouteValues["runId"]=run.ToString();http.Request.Headers["X-IFM-Backtesting-Run"]=run.ToString();}
  if(workflowId is not null)http.Request.RouteValues["workflowUpdateId"]=workflowId;
  if(generation is{} g)http.Request.Headers["X-IFM-Backtesting-Generation"]=g.ToString();
  if(body is not null){http.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>(new HasBody());var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body));http.Request.Body=new MemoryStream(bytes);http.Request.ContentType="application/json";http.Request.ContentLength=bytes.Length;}
  await endpoint.RequestDelegate!(http);return http;
 }
 static JsonDocument Json(DefaultHttpContext http){http.Response.Body.Position=0;return JsonDocument.Parse(http.Response.Body);}
 [Fact]public async Task Existing_auth_and_camelcase_decimal_string_start_reach_only_unconfigured_resident()
 {
  await using var services=new ServiceCollection().AddLogging().AddRouting().AddBacktestingResidentSession().BuildServiceProvider();var routes=new Routes(services);routes.MapBacktestingResidentControl(new(Token));
  Assert.Equal(401,(await Invoke(routes,"/api/backtesting/status",services,authorized:false)).Response.StatusCode);
  using(var status=Json(await Invoke(routes,"/api/backtesting/status",services))){Assert.Equal("ConfigurationRequired",status.RootElement.GetProperty("sessionState").GetString());Assert.False(status.RootElement.GetProperty("canStart").GetBoolean());}
  var input=new{operationId=Guid.NewGuid(),startDate="2026-11-03",endDateInclusive="2026-11-03",initialCapitalUsd="50000",sourceManifestSha256=new string('b',64),strategyPresetSha256=new string('c',64)};
  var reply=await Invoke(routes,"/api/backtesting/start",services,"POST",input);Assert.Equal(503,reply.Response.StatusCode);using var error=Json(reply);Assert.Equal("BACKTEST.RESIDENT.CONFIGURATION_REQUIRED",error.RootElement.GetProperty("code").GetString());
 }
 [Fact]public async Task Terminal_charts_read_only_the_bounded_resident_result_and_keep_generation_fence()
 {
  await using var services=new ServiceCollection().AddLogging().AddRouting().AddBacktestingResidentSession().BuildServiceProvider();var s=services.GetRequiredService<BacktestingResidentSession>();var day=new DateOnly(2026,11,3);s.Bind(new(Guid.NewGuid(),1,new("Unit",new('b',64),new('c',64),day,day),["MorningBull"],128),new Runner());var run=s.Start(new(Guid.NewGuid(),day,day,50000,new('b',64),new('c',64)));await s.Completion;
  var routes=new Routes(services);routes.MapBacktestingResidentControl(new(Token));var reply=await Invoke(routes,"/api/backtesting/runs/{runId:guid}/charts",services,id:run.RunId,generation:run.Generation);Assert.Equal(200,reply.Response.StatusCode);using var result=Json(reply);Assert.Equal("actual-port-value",result.RootElement.GetProperty("unit").GetString());Assert.Equal(409,(await Invoke(routes,"/api/backtesting/runs/{runId:guid}/charts",services,id:run.RunId,generation:run.Generation+1)).Response.StatusCode);Assert.Equal(503,(await Invoke(routes,"/api/backtesting/run/workflows/{workflowUpdateId:guid}",services,id:run.RunId,generation:run.Generation,workflowId:"11111111-1111-1111-1111-111111111111")).Response.StatusCode);Assert.Equal(409,(await Invoke(routes,"/api/backtesting/run/workflows/{workflowUpdateId:guid}",services,id:run.RunId,generation:run.Generation+1,workflowId:"11111111-1111-1111-1111-111111111111")).Response.StatusCode);
 }
}



