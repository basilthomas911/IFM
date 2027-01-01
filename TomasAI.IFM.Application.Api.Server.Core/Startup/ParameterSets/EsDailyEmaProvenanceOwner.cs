using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyExactEmaReceipt(FuturesEmaSignalGeneratedEvent Event,long ActualEventLogId);
/// <summary>Bounded cold factual reads only, outside ITI capture. No strategy invocation, replay, write or financial effect.</summary>
public sealed class EsDailyEmaProvenanceOwner(IServiceProvider services,EsDailyEmaProvenanceMemory memory,
 TimeProvider clock,ILogger<EsDailyEmaProvenanceOwner> logger):BackgroundService
{
 protected override async Task ExecuteAsync(CancellationToken token)
 {
  if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)return;
  using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(250));
  do{try{await RefreshRequestedAsync(token).ConfigureAwait(false);}catch(OperationCanceledException)when(token.IsCancellationRequested){return;}catch(Exception error){logger.LogWarning("Cold EMA provenance remains unavailable: {Category}",error.GetType().Name);}}while(await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
 }
 public Task RefreshRequestedAsync(CancellationToken token)=>RefreshRequestedAsync(async(id,ct)=>{
  var row=await services.GetRequiredService<IEventSourceActorDbContext>().GetEventLogByEventIdAsync(id,ct).ConfigureAwait(false);
  return row?.ToDomainEvent() is FuturesEmaSignalGeneratedEvent value?new(value,row.EventVersion):null;
 },token);
 public async Task RefreshRequestedAsync(Func<long,CancellationToken,Task<EsDailyExactEmaReceipt?>> read,CancellationToken token)
 {
  foreach(var request in memory.TakeReady(clock.GetUtcNow())){
   token.ThrowIfCancellationRequested();var receipt=await read(request.EventLogId,token).ConfigureAwait(false);
   if(receipt is null||receipt.ActualEventLogId!=request.EventLogId||receipt.Event.Id!=request.EventId)continue;
   var source=receipt.Event;memory.Observe(new(source.Id,receipt.ActualEventLogId,source.FuturesEmaSignal,source.Observation,source.ReceivedOn,null,clock.GetUtcNow(),FuturesEmaSourceObservationKind.ColdExactReceiptRead));
  }
 }
}
