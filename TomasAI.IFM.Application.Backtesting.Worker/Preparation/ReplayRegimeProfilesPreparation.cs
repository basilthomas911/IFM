using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.Shared.Configuration.Strategy;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Restores the same effective profiles consumed by ordinary workflow preparation, using normal audited commands/projections.</summary>
public sealed class ReplayRegimeProfilesPreparation(Func<ReplayRegimeProfileArchive> preparedArchive,IActorService actors,IConfigurationDbContext configuration,
    ReplayTimeProvider clock,ReplayCausalBarrier barrier):IApplicationStartupPreparation
{
    public ReplayRegimeProfilesPreparation(ReplayRegimeProfileArchive archive,IActorService actors,IConfigurationDbContext configuration,
        ReplayTimeProvider clock,ReplayCausalBarrier barrier):this(()=>archive,actors,configuration,clock,barrier){}
    public async Task PrepareAsync(ApplicationStartupContext context,CancellationToken token)
    {
        var archive=preparedArchive();
        if(clock.ReplayFrameId is not {} frame)throw new InvalidOperationException("REPLAY.REGIME_PROFILES.STARTUP_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);archive.RequireAvailable(clock);
        var inputs=archive.Read();
        // Validate every existing immutable identity before sending any write.
        foreach(var input in inputs)
        {
            var existing=await configuration.GetRegimeDiscoveryAsync(input.Parameters.ParameterSetId,input.Parameters.Version,token).ConfigureAwait(false);
            if(existing is not null)RequireSame(input,existing,allowDraft:true);
            var effective=await configuration.GetEffectiveRegimeDiscoveryAsync(clock.GetUtcNow().UtcDateTime,input.Parameters.TargetHorizon,token).ConfigureAwait(false);
            if(effective is not null&&effective.EffectiveFromUtc>=input.EffectiveFromUtc)RequireSame(input,effective,allowDraft:false);
        }
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        foreach(var input in inputs)
        {
            var id=new RegimeDiscoveryParameterSetEntityId(input.Parameters.ParameterSetId,input.Parameters.Version);
            var existing=await configuration.GetRegimeDiscoveryAsync(id.ParameterSetId,id.Version,deadline.Token).ConfigureAwait(false);
            if(existing is null)
            {
                var create=new CreateRegimeDiscoveryParameterSetCommand {CommandId=Operation(archive,input,"create"),EntityId=id,ParameterSet=input.Parameters,
                    Description=input.Description,CreatedBy=input.CreatedBy,Subject=new(ActorType.Command,CreateRegimeDiscoveryParameterSetCommand.Actor,CreateRegimeDiscoveryParameterSetCommand.Verb,id.Format())};
                var accepted=await actors.RequestAsync<CreateRegimeDiscoveryParameterSetCommand,RegimeDiscoveryParameterSetEntityId>(create,deadline.Token).ConfigureAwait(false);
                if(!accepted.Success)throw new InvalidOperationException("REPLAY.REGIME_PROFILES.CREATE_REJECTED:"+accepted.ErrorMessage);
            }
            else RequireSame(input,existing,allowDraft:true);
            var publish=new PublishRegimeDiscoveryParameterSetCommand {CommandId=Operation(archive,input,"publish"),EntityId=id,EffectiveFromUtc=input.EffectiveFromUtc,
                Subject=new(ActorType.Command,PublishRegimeDiscoveryParameterSetCommand.Actor,PublishRegimeDiscoveryParameterSetCommand.Verb,id.Format())};
            var published=await actors.RequestAsync<PublishRegimeDiscoveryParameterSetCommand,RegimeDiscoveryParameterSetEntityId>(publish,deadline.Token).ConfigureAwait(false);
            if(!published.Success)throw new InvalidOperationException("REPLAY.REGIME_PROFILES.PUBLISH_REJECTED:"+published.ErrorMessage);
            while(true)
            {
                var selected=await configuration.GetEffectiveRegimeDiscoveryAsync(clock.GetUtcNow().UtcDateTime,input.Parameters.TargetHorizon,deadline.Token).ConfigureAwait(false);
                if(selected is not null&&selected.EffectiveFromUtc>=input.EffectiveFromUtc){RequireSame(input,selected,allowDraft:false);break;}
                await Task.Delay(TimeSpan.FromMilliseconds(20),TimeProvider.System,deadline.Token).ConfigureAwait(false);
            }
        }
    }
    Guid Operation(ReplayRegimeProfileArchive archive,ReplayRegimeProfileInput input,string operation)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"ReplayRegimeProfiles.v1/{clock.Identity.RunId:N}/{clock.Identity.Generation}/{archive.Sha256}/{input.Parameters.ParameterSetId:N}/{input.Parameters.Version}/{operation}")).AsSpan(0,16));
    static void RequireSame(ReplayRegimeProfileInput expected,ResolvedRegimeDiscoveryParameterSet actual,bool allowDraft)
    {
        if(actual.ParameterSet.ParameterSetId!=expected.Parameters.ParameterSetId||actual.ParameterSet.Version!=expected.Parameters.Version
            ||!string.Equals(actual.PayloadSha256,expected.PayloadSha256,StringComparison.OrdinalIgnoreCase)
            ||!string.Equals(RegimeDiscoveryParameterPayload.ComputeSha256(actual.ParameterSet),expected.PayloadSha256,StringComparison.OrdinalIgnoreCase)
            ||actual.EffectiveFromUtc!=expected.EffectiveFromUtc&&(!allowDraft||actual.EffectiveFromUtc!=DateTime.MinValue))
            throw new InvalidDataException("REPLAY.REGIME_PROFILES.COMMITTED_PROFILE_MISMATCH");
    }
}
