using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Uses the same typed repository publication boundary as Development's assessment provisioner.
/// It imports authored profiles instead of deriving defaults, and never installs prepared workflow state.</summary>
public sealed class ReplayAssessmentProfilesPreparation(Func<ReplayAssessmentProfileArchive> preparedArchive,
    IConfigurationDbContext configuration,ReplayTimeProvider clock,ReplayCausalBarrier barrier):IApplicationStartupPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context,CancellationToken token)
    {
        if(clock.ReplayFrameId is not {} frame)throw new InvalidOperationException("REPLAY.ASSESSMENT_PROFILES.STARTUP_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);var archive=preparedArchive();archive.RequireAvailable(clock);var inputs=archive.Read();
        foreach(var input in inputs)
        {
            var existing=await configuration.GetMarketConditionAssessmentAsync(input.Parameters.ParameterSetId,input.Parameters.Version,token).ConfigureAwait(false);
            if(existing is not null)RequireSame(input,existing,allowDraft:true);
            var effective=await configuration.GetEffectiveMarketConditionAssessmentAsync(clock.GetUtcNow().UtcDateTime,
                input.Parameters.MarketProfileId,input.Parameters.InstrumentRoot,input.Parameters.TargetHorizon,token).ConfigureAwait(false);
            if(effective is not null)RequireSame(input,effective,allowDraft:false);
            var regime=await configuration.GetEffectiveRegimeDiscoveryAsync(clock.GetUtcNow().UtcDateTime,input.Parameters.TargetHorizon,token).ConfigureAwait(false);
            if(regime is null||regime.ParameterSet.ParameterSetId!=input.Parameters.HorizonProfile.RegimeProfileId
                ||regime.ParameterSet.Version!=input.Parameters.HorizonProfile.RegimeProfileVersion)
                throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.REGIME_BINDING_MISMATCH");
        }
        foreach(var input in inputs)
        {
            var existing=await configuration.GetMarketConditionAssessmentAsync(input.Parameters.ParameterSetId,input.Parameters.Version,token).ConfigureAwait(false);
            if(existing is null)await configuration.InsertMarketConditionAssessmentDraftAsync(input.Parameters,input.Description,input.CreatedBy,token).ConfigureAwait(false);
            else RequireSame(input,existing,allowDraft:true);
            if(existing?.Status!=ConfigurationParameterSetStatus.Published)
                await configuration.PublishAsync(StrategyParameterSetKind.MarketConditionAssessment,input.Parameters.ParameterSetId,input.Parameters.Version,input.EffectiveFromUtc,token).ConfigureAwait(false);
            var applied=await configuration.GetEffectiveMarketConditionAssessmentAsync(clock.GetUtcNow().UtcDateTime,
                input.Parameters.MarketProfileId,input.Parameters.InstrumentRoot,input.Parameters.TargetHorizon,token).ConfigureAwait(false);
            if(applied is null)throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.PUBLICATION_NOT_VISIBLE");
            RequireSame(input,applied,allowDraft:false);
        }
    }
    static void RequireSame(ReplayAssessmentProfileInput input,ResolvedMarketConditionAssessmentParameterSet actual,bool allowDraft)
    {
        if(actual.ParameterSet.ParameterSetId!=input.Parameters.ParameterSetId||actual.ParameterSet.Version!=input.Parameters.Version
            ||actual.PayloadSha256!=input.PayloadSha256||MarketConditionAssessmentHash.Parameters(actual.ParameterSet)!=input.PayloadSha256
            ||actual.Status!=ConfigurationParameterSetStatus.Published&&(!allowDraft||actual.Status!=ConfigurationParameterSetStatus.Draft)
            ||actual.Status==ConfigurationParameterSetStatus.Published&&actual.EffectiveFromUtc!=input.EffectiveFromUtc)
            throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.COMMITTED_PROFILE_MISMATCH");
    }
}
