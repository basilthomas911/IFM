using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Transitions shared-lane history through committed retirement before selecting recovery's grant cut.</summary>
public static class EsDailyGrantRecoveryCheckpoint
{
    public static async Task<EsDailyTradeExecutionCheckpointEvent?> PrepareAsync(EsDailyExecutionGrant grant,
        EsDailyTradeExecutionCommandState state, DateTime now,
        Func<EsDailyExecutionGrant,CancellationToken,Task<EsDailyStandingGrantRetiredEvent?>> retirement,
        Func<PrepareEsDailyExecutionGrantCommand,CancellationToken,Task> commit,
        Func<CancellationToken,Task<EsDailyTradeExecutionCommandState>> reload,CancellationToken token)
    {
        var checkpoint=state.Revision==0?null:state.CaptureCheckpoint(EsDailyTradeExecutionCommandState.SourceStream(grant.Lane),now);
        if(checkpoint?.Grant is {} previous && (previous.GrantId!=grant.GrantId || checkpoint.OwnerGeneration!=grant.OwnerGeneration))
        {
            var proof=await retirement(previous,token).ConfigureAwait(false);
            await commit(new(){CommandId=Guid.NewGuid(),EntityId=new(grant.Lane),OwnerGeneration=grant.OwnerGeneration,Grant=grant,Retirement=proof,
                Subject=new(ActorType.Command,PrepareEsDailyExecutionGrantCommand.Actor,PrepareEsDailyExecutionGrantCommand.Verb,grant.Lane)},token).ConfigureAwait(false);
            state=await reload(token).ConfigureAwait(false);
            checkpoint=state.CaptureCheckpoint(EsDailyTradeExecutionCommandState.SourceStream(grant.Lane),now);
            if(checkpoint.Grant?.GrantId!=grant.GrantId || checkpoint.OwnerGeneration!=grant.OwnerGeneration)
                throw new InvalidDataException("ES_DAILY.GRANT_ROLLOVER_NOT_COMMITTED");
        }
        return checkpoint;
    }
}
