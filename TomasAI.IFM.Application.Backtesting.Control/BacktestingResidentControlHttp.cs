using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static class BacktestingResidentControlHttp
{
 public static IServiceCollection AddBacktestingResidentSession(this IServiceCollection services)
 {services.ConfigureHttpJsonOptions(options=>{options.SerializerOptions.NumberHandling|=System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());});services.TryAddSingleton<TimeProvider>(TimeProvider.System);services.TryAddSingleton<BacktestingResidentSession>();services.TryAddSingleton<BacktestingResidentFinancialEvidenceCatalog>(_=>new());services.AddBacktestingPreparedConfiguration();services.AddBacktestingPreparedResidentLoader();return services;}
 public static IEndpointRouteBuilder MapBacktestingResidentControl(this IEndpointRouteBuilder endpoints,BacktestingControlHttpAccess access)
 {
  ArgumentNullException.ThrowIfNull(access);var group=endpoints.MapGroup("/api/backtesting");
  group.AddEndpointFilter(async(context,next)=>access.Allows(context.HttpContext)?await next(context).ConfigureAwait(false):Results.Unauthorized());
  group.MapPreparedConfiguration();
  group.MapPreparedResident();
  group.MapResidentSave();
  group.MapGet("/financial-evidence",(BacktestingResidentFinancialEvidenceCatalog catalog)=>Read(()=>Results.Json(catalog.Read())));
  group.MapGet("/financial-evidence/{referenceId}",(string referenceId,BacktestingResidentFinancialEvidenceCatalog catalog)=>Read(()=>Results.Json(catalog.Read(referenceId))));
  group.MapGet("/status",(BacktestingResidentSession s)=>Results.Json(s.Status()));
  group.MapGet("/inputs",(BacktestingResidentSession s)=>Results.Json(s.Inputs()));
  group.MapPost("/start",(BacktestingStartInput input,BacktestingResidentSession s)=>Read(()=>Results.Json(s.Start(input),statusCode:202)));
  group.MapPost("/stop",async(BacktestingStopInput input,HttpContext http,BacktestingResidentSession s)=>
  {try{return Results.Json(await s.StopAsync(input,http.RequestAborted).ConfigureAwait(false));}catch(BacktestingControlFailure error){return Error(error);}});
  group.MapGet("/runs/{runId:guid}",(Guid runId,BacktestingResidentSession s)=>Read(()=>Results.Json(s.Run(runId))));
  group.MapGet("/operations/{operationId:guid}",(Guid operationId,BacktestingResidentSession s)=>Read(()=>Results.Json(s.Operation(operationId))));
  group.MapGet("/runs/{runId:guid}/output",(Guid runId,HttpContext http,BacktestingResidentSession s)=>Read(()=>Compact(s,runId,http)));
  group.MapGet("/runs/{runId:guid}/results",(Guid runId,HttpContext http,BacktestingResidentSession s)=>Read(()=>Compact(s,runId,http)));
  group.MapGet("/runs/{runId:guid}/display",(Guid runId,HttpContext http,BacktestingResidentSession s)=>Read(()=>Display(s,runId,http)));
  group.MapGet("/runs/{runId:guid}/charts",(Guid runId,HttpContext http,BacktestingResidentSession s)=>Read(()=>Projection(s,runId,http,"charts")));
  group.MapGet("/run/charts",(HttpContext http,BacktestingResidentSession s)=>Read(()=>Projection(s,LiveRun(s),http,"charts")));
  group.MapGet("/run/publications",(HttpContext http,BacktestingResidentSession s)=>Read(()=>Projection(s,LiveRun(s),http,"publications")));
  group.MapGet("/run/workflows/{workflowUpdateId:guid}",(Guid workflowUpdateId,HttpContext http,BacktestingResidentSession s)=>Read(()=>
  {
   if(workflowUpdateId==Guid.Empty)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.WORKFLOW_ID_INVALID");
   var run=LiveRun(s);var output=s.Output(run);RequireObserver(output,run,http);
   return Results.Json(BacktestingResidentDisplayProjection.Workflow(output,workflowUpdateId,http.Request.Query["strategy"].FirstOrDefault()));
  }));
  return endpoints;
 }
 static Guid LiveRun(BacktestingResidentSession s)=>s.Status().CurrentRun?.RunId??throw new BacktestingControlFailure(404,"BACKTEST.RUN.NOT_FOUND");
 static IResult Projection(BacktestingResidentSession s,Guid id,HttpContext http,string property)
 {
  var output=s.Output(id);
  RequireObserver(output,id,http);
  if(output.Result?.Data is{ValueKind:JsonValueKind.Object} data&&data.TryGetProperty(property,out var value))return Results.Json(value);
  if(output.View is not null||output.RuntimeView is not null)
  {
   if(property=="publications")return Results.Json(BacktestingResidentDisplayProjection.Display(output,QueryNumber(http,"afterRow",0),checked((int)QueryNumber(http,"limit",64))));
   if(property=="charts")return Results.Json(BacktestingResidentDisplayProjection.Charts(output,http.Request.Query["valueDate"].FirstOrDefault()??http.Request.Query["date"].FirstOrDefault(),http.Request.Query["after"].FirstOrDefault(),checked((int)QueryNumber(http,"limit",2048))));
  }
  return Results.Json(new{Code="BACKTEST.RESIDENT.PROJECTION_UNAVAILABLE",Projection=property},statusCode:503);
 }
 static IResult Compact(BacktestingResidentSession s,Guid id,HttpContext http)
 {var output=s.Output(id);RequireObserver(output,id,http);return Results.Json(BacktestingResidentDisplayProjection.Compact(output));}
 static IResult Display(BacktestingResidentSession s,Guid id,HttpContext http)
 {var output=s.Output(id);RequireObserver(output,id,http);return Results.Json(BacktestingResidentDisplayProjection.Display(output,QueryNumber(http,"afterRow",0),checked((int)QueryNumber(http,"limit",64))));}
 static long QueryNumber(HttpContext http,string name,long fallback)
 {
  var values=http.Request.Query[name];if(values.Count==0)return fallback;
  if(values.Count!=1||!long.TryParse(values[0],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var value)||value>int.MaxValue)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.DISPLAY_CURSOR_INVALID");
  return value;
 }
 static void RequireObserver(BacktestingResidentOutput output,Guid id,HttpContext http)
 {
  if(http.Request.Headers["X-IFM-Backtesting-Run"].Count!=1||!Guid.TryParse(http.Request.Headers["X-IFM-Backtesting-Run"][0],out var requested)||requested!=id
   ||http.Request.Headers["X-IFM-Backtesting-Generation"].Count!=1||!long.TryParse(http.Request.Headers["X-IFM-Backtesting-Generation"][0],out var generation)||generation!=output.Run.Generation)
   throw new BacktestingControlFailure(409,"BACKTEST.OBSERVER.GENERATION_FENCED");
  http.Response.Headers["X-IFM-Backtesting-Run"]=id.ToString("D");http.Response.Headers["X-IFM-Backtesting-Generation"]=output.Run.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture);http.Response.Headers["X-IFM-Backtesting-Revision"]=output.Run.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
 }
 static IResult Read(Func<IResult> action){try{return action();}catch(BacktestingControlFailure error){return Error(error);}}
 static IResult Error(BacktestingControlFailure error)=>Results.Json(new{Code=error.Message},statusCode:error.Status);
}




