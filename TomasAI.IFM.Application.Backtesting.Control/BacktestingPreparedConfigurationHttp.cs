using System.Collections.Immutable;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed record BacktestingPreparedSelectInput(long ExpectedSelectionVersion,Guid ProfileId,long Revision,DateOnly SessionDate,ImmutableArray<string> Strategies);
public static class BacktestingPreparedConfigurationHttp
{
 public static IServiceCollection AddBacktestingPreparedConfiguration(this IServiceCollection services)
 {services.TryAddSingleton<BacktestingPreparedConfigurationCoordinator>(s=>new(s.GetRequiredService<IBacktestingPreparedStore>(),s.GetRequiredService<BacktestingResidentSession>(),s.GetServices<IBacktestingPreparedInputPreparer>(),s.GetService<BacktestingPreparedResidentLoader>()));return services;}
 // Called inside the resident authenticated route group. No legacy coordinator, file selection or automatic schema install.
 internal static void MapPreparedConfiguration(this RouteGroupBuilder group)
 {
  group.MapResearchCases();
  group.MapGet("/configuration/editor",(Func<HttpContext,Task<IResult>>)(h=>Invoke(h,(c,t)=>c.EditorAsync(t))));
  group.MapPost("/configuration/impact",(BacktestingPreparedDraft d,HttpContext h)=>Invoke(h,(c,t)=>c.ImpactAsync(d,t)));
  group.MapGet("/configurations",(Func<HttpContext,Task<IResult>>)(h=>Invoke(h,(c,t)=>c.ListAsync(t))));
  group.MapGet("/configuration",(Func<HttpContext,Task<IResult>>)(h=>Invoke(h,(c,t)=>c.SelectedAsync(t))));
  group.MapPost("/configuration/apply",(BacktestingPreparedDraft d,HttpContext h)=>Invoke(h,(c,t)=>c.ApplyAsync(d,false,t)));
  group.MapPost("/configuration/prepare",(BacktestingPreparedDraft d,HttpContext h)=>Invoke(h,(c,t)=>c.ApplyAsync(d,true,t)));
  group.MapPost("/configuration/select",(BacktestingPreparedSelectInput d,HttpContext h)=>Invoke(h,(c,t)=>c.SelectAsync(d.ExpectedSelectionVersion,d.ProfileId,d.Revision,d.SessionDate,d.Strategies,t)));
 }
 static async Task<IResult> Invoke<T>(HttpContext h,Func<BacktestingPreparedConfigurationCoordinator,CancellationToken,Task<T>> action)
 {
  if(h.RequestServices.GetService<IBacktestingPreparedStore>() is null)return Results.Json(new{Code="BACKTEST.PREPARED.STORE_NOT_CONFIGURED"},statusCode:503);
  try{return Results.Json(await action(h.RequestServices.GetRequiredService<BacktestingPreparedConfigurationCoordinator>(),h.RequestAborted).ConfigureAwait(false));}
  catch(BacktestingControlFailure error){return Results.Json(new{Code=error.Message},statusCode:error.Status);}
 }
}
