using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static class BacktestingResidentSaveHttp
{
 internal static void MapResidentSave(this RouteGroupBuilder group)
 {
  group.MapPost("/runs/{runId:guid}/save",(Guid runId,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session)=>Save(runId,input,http,session,false));
  group.MapPost("/runs/{runId:guid}/retry-save",(Guid runId,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session)=>Save(runId,input,http,session,true));
  group.MapPost("/runs/{runId:guid}/export",(Guid runId,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session)=>Export(runId,input,http,session,false));
  group.MapPost("/runs/{runId:guid}/retry-export",(Guid runId,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session)=>Export(runId,input,http,session,true));
  group.MapPost("/runs/{runId:guid}/discard",async(Guid runId,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session)=>
  {if(runId!=input.RunId)return Results.Json(new{Code="BACKTEST.RESIDENT.SAVE_FENCED"},statusCode:409);try{return Results.Json(BacktestingResidentDisplayProjection.Compact(await session.DiscardAsync(input,http.RequestAborted).ConfigureAwait(false)));}catch(BacktestingControlFailure e){return Results.Json(new{Code=e.Message},statusCode:e.Status);}});
 }
 static async Task<IResult> Save(Guid id,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session,bool retry)
 {
  if(id!=input.RunId)return Results.Json(new{Code="BACKTEST.RESIDENT.SAVE_FENCED"},statusCode:409);
  try{return Results.Json(BacktestingResidentDisplayProjection.Compact(await session.SaveAsync(input,retry,http.RequestAborted).ConfigureAwait(false)));}
  catch(BacktestingControlFailure e){return Results.Json(new{Code=e.Message},statusCode:e.Status);}
 }
 static async Task<IResult> Export(Guid id,BacktestingResidentSaveInput input,HttpContext http,BacktestingResidentSession session,bool retry)
 {
  if(id!=input.RunId)return Results.Json(new{Code="BACKTEST.RESIDENT.SAVE_FENCED"},statusCode:409);
  try{return Results.Json(BacktestingResidentDisplayProjection.Compact(await session.ExportAsync(input,retry,http.RequestAborted).ConfigureAwait(false)));}
  catch(BacktestingControlFailure e){return Results.Json(new{Code=e.Message},statusCode:e.Status);}
 }
}
