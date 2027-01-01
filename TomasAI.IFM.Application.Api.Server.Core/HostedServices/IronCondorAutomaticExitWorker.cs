using TomasAI.IFM.Domain.Trade.Persistence;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.HostedServices;
public sealed class IronCondorAutomaticExitWorker(IronCondorAutomaticExitDispatcher dispatcher,IActorSupervisor supervisor,
    ILogger<IronCondorAutomaticExitWorker> logger, IronCondorCloseProgress progress,
    TimeProvider? timeProvider=null,IReplayBusinessScheduler? replayScheduler=null):BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken token)
        =>BusinessServiceSchedule.RunAsync(nameof(IronCondorAutomaticExitWorker),TimeSpan.FromSeconds(1),timeProvider??TimeProvider.System,
            replayScheduler,MaintainAsync,token);
    async ValueTask MaintainAsync(CancellationToken token)
    {
        if(!supervisor.IsReady)return;
        try {await dispatcher.RunOneAsync(token).ConfigureAwait(false);await progress.RunAsync(token).ConfigureAwait(false);}
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception error){logger.LogError(error,"Automatic iron-condor exit dispatch remains pending.");}
    }
}
