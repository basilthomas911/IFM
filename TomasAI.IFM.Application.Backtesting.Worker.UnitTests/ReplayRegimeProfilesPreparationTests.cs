using System.Security.Cryptography;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.Configuration.Strategy;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Import/projection boundary regressions with controlled stores. No database, application host or financial lifecycle is started.</summary>
public sealed class ReplayRegimeProfilesPreparationTests
{
    static readonly DateTimeOffset Start=DateTimeOffset.Parse("2026-11-04T14:30:00Z");
    static ReplayRegimeProfileInput[] Inputs()=>new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly}.Select(horizon=>
    {
        var profile=RegimeDiscoveryParameterSet.CreateDefault(Guid.NewGuid(),Guid.NewGuid(),horizon);
        return new ReplayRegimeProfileInput(profile,RegimeDiscoveryParameterPayload.ComputeSha256(profile),Start.AddHours(-1).UtcDateTime,"Controlled unchanged profile","Backtesting.CaseData");
    }).ToArray();
    static ReplayRegimeProfileArchive Archive(ReplayRegimeProfileInput[] inputs)
    {var bytes=ReplayRegimeProfileArchive.Write(inputs);return new(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));}

    sealed class Fixture
    {
        public readonly ReplayTimeProvider Clock=new(Start,new(Guid.NewGuid(),1));
        public readonly ReplayCausalBarrier Barrier;
        public readonly IActorService Actors=Substitute.For<IActorService>();
        public readonly IConfigurationDbContext Configuration=Substitute.For<IConfigurationDbContext>();
        public readonly Dictionary<Guid,ResolvedRegimeDiscoveryParameterSet> Projected=[];
        public readonly List<(string Operation,Guid Id)> Commands=[];
        public Guid? InterruptPublish;
        public Fixture()
        {
            Barrier=new(Clock.Identity);
            Configuration.GetRegimeDiscoveryAsync(Arg.Any<Guid>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>Projected.GetValueOrDefault(call.Arg<Guid>()));
            Configuration.GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(),Arg.Any<TimeFrameType>(),Arg.Any<CancellationToken>()).Returns(call=>
                Projected.Values.SingleOrDefault(profile=>profile.ParameterSet.TargetHorizon==call.Arg<TimeFrameType>()&&profile.EffectiveFromUtc!=DateTime.MinValue&&profile.EffectiveFromUtc<=call.Arg<DateTime>()));
            Actors.RequestAsync<CreateRegimeDiscoveryParameterSetCommand,RegimeDiscoveryParameterSetEntityId>(Arg.Any<CreateRegimeDiscoveryParameterSetCommand>(),Arg.Any<CancellationToken>()).Returns(call=>
            {
                var command=call.Arg<CreateRegimeDiscoveryParameterSetCommand>();Commands.Add(("create",command.CommandId));
                Projected.Add(command.EntityId.ParameterSetId,new(command.ParameterSet,RegimeDiscoveryParameterPayload.Serialize(command.ParameterSet),RegimeDiscoveryParameterPayload.ComputeSha256(command.ParameterSet),DateTime.MinValue));
                return new ValueTask<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
            Actors.RequestAsync<PublishRegimeDiscoveryParameterSetCommand,RegimeDiscoveryParameterSetEntityId>(Arg.Any<PublishRegimeDiscoveryParameterSetCommand>(),Arg.Any<CancellationToken>()).Returns(call=>
            {
                var command=call.Arg<PublishRegimeDiscoveryParameterSetCommand>();Commands.Add(("publish",command.CommandId));
                if(InterruptPublish==command.EntityId.ParameterSetId){InterruptPublish=null;throw new IOException("Controlled interruption after draft projection");}
                Projected[command.EntityId.ParameterSetId]=Projected[command.EntityId.ParameterSetId] with {EffectiveFromUtc=command.EffectiveFromUtc};
                return new ValueTask<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        }
        public async Task RunAsync(ReplayRegimeProfileArchive archive,long sequence)
        {
            var frame=Barrier.BeginFrame(Clock.Identity,sequence);
            using(Clock.EnterReplayFrame(Clock.Identity.RunId,Clock.WorkerGenerationId,frame.FrameId))
                try{await new ReplayRegimeProfilesPreparation(archive,Actors,Configuration,Clock,Barrier).PrepareAsync(new(new(2026,11,4),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()),default);}
                finally{frame.CompleteAfterDurableEffectsRegistered();}
        }
    }
    [Fact]
    public async Task All_three_normal_profiles_are_published_and_read_back_without_installing_a_ready_cache()
    {
        var fixture=new Fixture();var inputs=Inputs();await fixture.RunAsync(Archive(inputs),1);
        Assert.Equal(6,fixture.Commands.Count);Assert.Equal(3,fixture.Projected.Count);
        Assert.All(inputs,input=>Assert.Equal(input.PayloadSha256,fixture.Projected[input.Parameters.ParameterSetId].PayloadSha256));
        Assert.Equal(Start,fixture.Clock.GetUtcNow());
    }
    [Fact]
    public async Task Interrupted_import_reuses_exact_command_ids_and_does_not_recreate_a_committed_draft()
    {
        var fixture=new Fixture();var inputs=Inputs();var archive=Archive(inputs);fixture.InterruptPublish=inputs[1].Parameters.ParameterSetId;
        await Assert.ThrowsAsync<IOException>(()=>fixture.RunAsync(archive,1));
        var failed=fixture.Commands.Last();await fixture.RunAsync(archive,2);
        Assert.Equal(2,fixture.Commands.Count(command=>command==failed));Assert.Equal(3,fixture.Commands.Count(command=>command.Operation=="create"));
        Assert.Equal(6,fixture.Commands.Select(command=>command.Id).Distinct().Count());Assert.Equal(3,fixture.Projected.Count);
    }
    [Fact]
    public async Task Conflicting_immutable_content_fails_before_any_configuration_command()
    {
        var fixture=new Fixture();var inputs=Inputs();var first=inputs[0];
        fixture.Projected.Add(first.Parameters.ParameterSetId,new(first.Parameters,"",new string('0',64),first.EffectiveFromUtc));
        await Assert.ThrowsAsync<InvalidDataException>(()=>fixture.RunAsync(Archive(inputs),1));Assert.Empty(fixture.Commands);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Source_preflight_authenticates_bytes_and_rejects_future_publications(bool future)
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-regime-profile-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var fixture=new Fixture();var inputs=Inputs();
            if(future)inputs[0]=inputs[0] with{EffectiveFromUtc=Start.AddSeconds(1).UtcDateTime};
            var bytes=ReplayRegimeProfileArchive.Write(inputs);var path=Path.Combine(root,"profiles.messagepack");await File.WriteAllBytesAsync(path,bytes);
            var file=new ReplayLocalFile(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
            if(future)await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>ReplayRegimeProfileArchive.LoadAsync(file,fixture.Clock,default));
            else
            {
                var admitted=await ReplayRegimeProfileArchive.LoadAsync(file,fixture.Clock,default);
                Assert.Equal(file.Sha256,admitted.Sha256);
                bytes[^1]^=1;await File.WriteAllBytesAsync(path,bytes);
                await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayRegimeProfileArchive.LoadAsync(file,fixture.Clock,default));
                Assert.Equal(3,admitted.Read().Length);
            }
            Assert.Empty(fixture.Commands);
        }
        finally{Directory.Delete(root,true);}
    }
    [Fact]
    public async Task Future_publication_fails_before_any_configuration_command()
    {
        var fixture=new Fixture();var inputs=Inputs();inputs[0]=inputs[0] with {EffectiveFromUtc=Start.AddSeconds(1).UtcDateTime};
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>fixture.RunAsync(Archive(inputs),1));Assert.Empty(fixture.Commands);
    }
    [Fact]
    public void Decimal_scale_and_source_fingerprints_survive_archive_roundtrip_and_detachment()
    {
        var inputs=Inputs();var archive=Archive(inputs);var copy=archive.Read();
        Assert.Equal(inputs.Select(input=>input.PayloadSha256),copy.Select(input=>RegimeDiscoveryParameterPayload.ComputeSha256(input.Parameters)));
        copy[0]=copy[0] with {PayloadSha256="modified detached copy"};Assert.Equal(inputs[0].PayloadSha256,archive.Read()[0].PayloadSha256);
        Assert.Throws<InvalidDataException>(()=>new ReplayRegimeProfileArchive(ReplayRegimeProfileArchive.Write(inputs),new string('0',64)));
        Assert.Throws<InvalidDataException>(()=>Archive(inputs.Take(2).ToArray()));
    }
}
