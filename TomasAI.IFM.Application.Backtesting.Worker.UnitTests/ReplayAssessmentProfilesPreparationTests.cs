using System.Security.Cryptography;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayAssessmentProfilesPreparationTests
{
    sealed class Fixture
    {
        public readonly ReplayTimeProvider Clock=new(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        public readonly ReplayCausalBarrier Barrier;
        public readonly IConfigurationDbContext Db=Substitute.For<IConfigurationDbContext>();
        public readonly Dictionary<Guid,ResolvedMarketConditionAssessmentParameterSet> Stored=[];
        public readonly ReplayAssessmentProfileInput[] Inputs;
        public int Inserts,Publishes;
        public bool InvalidRegime;
        public Fixture()
        {
            Barrier=new(Clock.Identity);
            Inputs=new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly}.Select(horizon=>
            {
                var p=MarketConditionAssessmentParameterSet.CreateDefault("ES.Standard",horizon,Guid.NewGuid(),Guid.NewGuid(),2);
                return new ReplayAssessmentProfileInput(p,MarketConditionAssessmentHash.Parameters(p),Clock.GetUtcNow().AddHours(-1).UtcDateTime,
                    Clock.GetUtcNow().AddHours(1).UtcDateTime,"Controlled authored profile","Harness.Component");
            }).ToArray();
            Db.GetMarketConditionAssessmentAsync(Arg.Any<Guid>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>Stored.GetValueOrDefault(call.Arg<Guid>()));
            Db.GetEffectiveMarketConditionAssessmentAsync(Arg.Any<DateTime>(),Arg.Any<string>(),Arg.Any<string>(),Arg.Any<TimeFrameType>(),Arg.Any<CancellationToken>()).Returns(call=>Stored.Values.SingleOrDefault(p=>p.Status==ConfigurationParameterSetStatus.Published&&p.ParameterSet.TargetHorizon==call.Arg<TimeFrameType>()));
            Db.GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(),Arg.Any<TimeFrameType>(),Arg.Any<CancellationToken>()).Returns(call=>
            {
                var input=Inputs.Single(p=>p.Parameters.TargetHorizon==call.Arg<TimeFrameType>());
                var p=RegimeDiscoveryParameterSet.CreateDefault(InvalidRegime?Guid.NewGuid():input.Parameters.HorizonProfile.RegimeProfileId,Guid.NewGuid(),input.Parameters.TargetHorizon)
                    with{Version=input.Parameters.HorizonProfile.RegimeProfileVersion};
                return new ResolvedRegimeDiscoveryParameterSet(p,RegimeDiscoveryParameterPayload.Serialize(p),RegimeDiscoveryParameterPayload.ComputeSha256(p),Clock.GetUtcNow().AddHours(-1).UtcDateTime);
            });
            Db.InsertMarketConditionAssessmentDraftAsync(Arg.Any<MarketConditionAssessmentParameterSet>(),Arg.Any<string>(),Arg.Any<string>(),Arg.Any<CancellationToken>()).Returns(call=>
            {var p=call.Arg<MarketConditionAssessmentParameterSet>();Stored.Add(p.ParameterSetId,new(p,MarketConditionAssessmentHash.Parameters(p),null,ConfigurationParameterSetStatus.Draft));Inserts++;return Task.CompletedTask;});
            Db.PublishAsync(Arg.Any<StrategyParameterSetKind>(),Arg.Any<Guid>(),Arg.Any<int>(),Arg.Any<DateTime>(),Arg.Any<CancellationToken>()).Returns(call=>
            {var id=call.Arg<Guid>();Stored[id]=Stored[id] with{Status=ConfigurationParameterSetStatus.Published,EffectiveFromUtc=call.Arg<DateTime>()};Publishes++;return Task.CompletedTask;});
        }
        public async Task RunAsync(long sequence)
        {
            var bytes=ReplayAssessmentProfileArchive.Write(Inputs);var archive=new ReplayAssessmentProfileArchive(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));
            var frame=Barrier.BeginFrame(Clock.Identity,sequence);
            using(Clock.EnterReplayFrame(Clock.Identity.RunId,Clock.WorkerGenerationId,frame.FrameId))
                try{await new ReplayAssessmentProfilesPreparation(()=>archive,Db,Clock,Barrier).PrepareAsync(new(new(2026,11,4),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()),default);}
                finally{frame.CompleteAfterDurableEffectsRegistered();}
        }
    }
    [Fact]
    public async Task Normal_repository_import_is_idempotent_and_restores_three_authored_profiles()
    {
        var f=new Fixture();await f.RunAsync(1);await f.RunAsync(2);Assert.Equal(3,f.Inserts);Assert.Equal(3,f.Publishes);
        Assert.All(f.Inputs,input=>Assert.Equal(input.PayloadSha256,f.Stored[input.Parameters.ParameterSetId].PayloadSha256));
    }
    [Fact]
    public async Task A_committed_draft_resumes_without_recreating_it()
    {
        var f=new Fixture();var input=f.Inputs[0];f.Stored.Add(input.Parameters.ParameterSetId,new(input.Parameters,input.PayloadSha256,null,ConfigurationParameterSetStatus.Draft));
        await f.RunAsync(1);Assert.Equal(2,f.Inserts);Assert.Equal(3,f.Publishes);
    }
    [Fact]
    public async Task Wrong_regime_binding_fails_before_any_write()
    {var f=new Fixture{InvalidRegime=true};await Assert.ThrowsAsync<InvalidDataException>(()=>f.RunAsync(1));Assert.Equal(0,f.Inserts);Assert.Equal(0,f.Publishes);}
    [Fact]
    public async Task Expired_publication_cannot_be_reused_after_its_retirement_cut()
    {
        var f=new Fixture();f.Inputs[0]=f.Inputs[0] with{ExclusiveEndUtc=f.Clock.GetUtcNow().UtcDateTime};
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>f.RunAsync(1));Assert.Equal(0,f.Inserts);
    }
    [Fact]
    public void Source_preflight_pins_regime_bindings_and_refuses_to_cross_a_publication_change()
    {
        var f=new Fixture();var bytes=ReplayAssessmentProfileArchive.Write(f.Inputs);
        var assessment=new ReplayAssessmentProfileArchive(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var profiles=f.Inputs.Select(input=>
        {
            var p=RegimeDiscoveryParameterSet.CreateDefault(input.Parameters.HorizonProfile.RegimeProfileId,Guid.NewGuid(),input.Parameters.TargetHorizon,
                version:input.Parameters.HorizonProfile.RegimeProfileVersion);
            return new ReplayRegimeProfileInput(p,RegimeDiscoveryParameterPayload.ComputeSha256(p),input.EffectiveFromUtc,"Controlled","Harness.Component");
        }).ToArray();
        ReplayRegimeProfileArchive Regimes(){var wire=ReplayRegimeProfileArchive.Write(profiles);return new(wire,Convert.ToHexStringLower(SHA256.HashData(wire)));}
        var now=f.Clock.GetUtcNow();assessment.RequireCoverage(now,now.AddHours(1),Regimes());
        Assert.Throws<ReplayNoCoverageException>(()=>assessment.RequireCoverage(now,now.AddHours(1).AddTicks(1),Regimes()));
        var wrong=profiles[0].Parameters with{ParameterSetId=Guid.NewGuid()};
        profiles[0]=profiles[0] with{Parameters=wrong,PayloadSha256=RegimeDiscoveryParameterPayload.ComputeSha256(wrong)};
        Assert.Throws<InvalidDataException>(()=>assessment.RequireCoverage(now,now.AddMinutes(1),Regimes()));
        Assert.Equal(0,f.Inserts);
    }
}
