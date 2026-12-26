using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeNormalRoot;
public sealed record NativeIndicatorInitialization(string EmaOwnerStatus,string AtrInputStatus,string AtrCommandStatus,
 Guid? ActualAtrCommandId,int OriginalSeedBars,DateTimeOffset ObservedLogicalUtc,string SourceQualification);

/// <summary>Calls the existing normal EMA owner and normal ATR command from original file-backed seed
/// reads. It does not calculate an alternate indicator or certify a cohort/receipt merely from acceptance.</summary>
internal sealed class NativeIndicatorSourceInitialization(IServiceProvider provider,AttemptSupervisor owner,string contract,DateOnly date,TimeProvider clock)
{
 EmaRegimeWarmupService? ema;
 public NativeIndicatorInitialization? Latest{get;private set;}
 public Task RefreshAsync(CancellationToken token)=>owner.RunIoAsync(async ct=>
 {
  string es="Unavailable",input="Unavailable",accepted="NotSubmitted";Guid? commandId=null;var count=0;
  try{ema??=ActivatorUtilities.CreateInstance<EmaRegimeWarmupService>(provider);es=await ema.RestoreOrSeedAsync(contract,TimeFrameType.Daily,ct)?"NormalOwnerReturnedWarm":"NormalOwnerUnavailable";}
  catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}catch(Exception error){es="Unavailable:"+error.GetType().Name;}
  try
  {
   var bars=await provider.GetRequiredService<IMarketDataApi>().ReadIndicatorSeedBarsAsync(contract,TimeFrameType.FiveMinutes,ct);count=bars.Length;
   if(bars.Length==48)
   {
    input="OriginalQualifiedSeedOwnerReturned48";var entity=new FuturesAtrSignalEntityId(contract,date,TimeFrameType.FiveMinutes,14);
    var command=new StartFuturesAtrSignalCommand(entity){CommandId=Guid.CreateVersion7(),PostEvents=true,HistoricalSeed=bars,
     Subject=new(ActorType.Command,StartFuturesAtrSignalCommand.Actor,StartFuturesAtrSignalCommand.Verb,entity.Format())};
    var result=await provider.GetRequiredService<IActorService>().RequestAsync<StartFuturesAtrSignalCommand,FuturesAtrSignalEntityId>(command,ct);
    accepted=result.Success?"ActualNormalCommandAccepted":"ActualNormalCommandRejected";commandId=command.CommandId;
   }
   else input="OriginalSeedOwnerIncomplete";
  }
  catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}catch(Exception error){input="Unavailable:"+error.GetType().Name;}
  Latest=new(es,input,accepted,commandId,count,clock.GetUtcNow(),"Owning-read/command observations only; actual independent EMA/ATR event/log/cohort receipts remain required.");
  return true;
 },token);
}
