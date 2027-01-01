using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static class BacktestingPreparedResidentHttp
{
 public static IServiceCollection AddBacktestingPreparedResidentLoader(this IServiceCollection services)
 {services.TryAddSingleton<BacktestingPreparedResidentLoader>();return services;}
 internal static void MapPreparedResident(this RouteGroupBuilder group)
 {
  group.MapGet("/prepared-session",(BacktestingPreparedResidentLoader loader)=>Results.Json(loader.Status()));
  group.MapPost("/prepared-session/strategies",(BacktestingPreparedResidentStrategies input,BacktestingPreparedResidentLoader loader)=>{try{return Results.Json(loader.SelectResidentStrategies(input.Strategies));}catch(BacktestingControlFailure error){return Results.Json(new{Code=error.Message},statusCode:error.Status);}});
  group.MapPost("/configuration/load",(Func<HttpContext,Task<IResult>>)(async h=>{try{var loader=h.RequestServices.GetRequiredService<BacktestingPreparedResidentLoader>();await loader.LoadSelectedAsync(h.RequestAborted).ConfigureAwait(false);return Results.Json(loader.Status());}catch(BacktestingControlFailure error){return Results.Json(new{Code=error.Message},statusCode:error.Status);}}));
 }
}
public sealed record BacktestingPreparedResidentStrategies(System.Collections.Immutable.ImmutableArray<string> Strategies);
