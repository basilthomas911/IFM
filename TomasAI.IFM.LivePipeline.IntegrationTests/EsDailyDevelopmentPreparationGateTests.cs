using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class EsDailyDevelopmentPreparationGateTests
{
    [Fact] public void Existing_binary_constructor_signature_is_retained_and_DI_can_select_environment_aware_constructor()
    {
        var prior=typeof(EsDailyExecutionPlan).Assembly.GetType(typeof(EsDailyDeploymentEffects).FullName!)!;
        static string TypeName(Type type)=>type.IsGenericType ? type.GetGenericTypeDefinition().FullName+"<"+string.Join(",",type.GetGenericArguments().Select(TypeName))+">" : type.FullName!;
        var oldConstructors=prior.GetConstructors().Select(c=>string.Join("|",c.GetParameters().Select(p=>TypeName(p.ParameterType)))).ToArray();
        var current=typeof(EsDailyDeploymentEffects).GetConstructors();
        foreach(var signature in oldConstructors)
            Assert.Contains(current,c=>string.Join("|",c.GetParameters().Select(p=>TypeName(p.ParameterType)))==signature);
        Assert.Contains(current,c=>c.GetParameters() is {Length:10} parameters && parameters[^1].ParameterType==typeof(IHostEnvironment));
        var(s,_)=Fixture();
        var legacy=new EsDailyDeploymentEffects(Substitute.For<IParameterSetsApi>(),Substitute.For<IActorService>(),Substitute.For<IEventSourceActorDbContext>(),
            new EsDailySourceReadStore(Substitute.For<IEventSourceActorDbContext>()),Substitute.For<IMarketSessionCalendar>(),Substitute.For<IEsDailySessionAdmission>(),null,null,null);
        Assert.False(legacy.DeferActivation(s));
        var environment=Substitute.For<IHostEnvironment>();environment.EnvironmentName.Returns(Environments.Production);
        using var services=new ServiceCollection().AddSingleton(Substitute.For<IParameterSetsApi>())
            .AddSingleton(Substitute.For<IActorService>()).AddSingleton(Substitute.For<IEventSourceActorDbContext>())
            .AddSingleton(new EsDailySourceReadStore(Substitute.For<IEventSourceActorDbContext>()))
            .AddSingleton(Substitute.For<IMarketSessionCalendar>()).AddSingleton(Substitute.For<IEsDailySessionAdmission>())
            .AddSingleton(environment).AddSingleton<EsDailyDeploymentEffects>().BuildServiceProvider();
        var resolved=services.GetRequiredService<EsDailyDeploymentEffects>();
        var capturedEnvironment=typeof(EsDailyDeploymentEffects).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
            .Single(f=>f.FieldType==typeof(IHostEnvironment)).GetValue(resolved);
        Assert.Same(environment,capturedEnvironment);
    }

    [Fact] public void Authored_file_is_read_without_any_development_configuration_mutation()
    {
        var(s,p)=Fixture();var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            Assert.False(EsDailyDevelopmentPreparationGate.ReadAndShouldDefer(true,s,path));
            File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(p));
            Assert.True(EsDailyDevelopmentPreparationGate.ReadAndShouldDefer(true,s,path));
            File.WriteAllText(path,"invalid json");
            Assert.False(EsDailyDevelopmentPreparationGate.ReadAndShouldDefer(false,s,path));
            Assert.Throws<System.Text.Json.JsonException>(()=>EsDailyDevelopmentPreparationGate.ReadAndShouldDefer(true,s,path));
        }
        finally {File.Delete(path);}
    }

    [Fact] public void Exact_development_preparation_defers_source_saga_without_pinning_or_mutating_it()
    {
        var (source, plan) = Fixture();
        Assert.True(EsDailyDevelopmentPreparationGate.ShouldDefer(true, source, plan));
        Assert.Equal(EsDailyDeploymentPhase.Assigned, source.Receipt.Phase);
        Assert.Null(source.Receipt.Activation);
        Assert.Null(source.Request.Portfolio.SingleActorExecution);
    }

    [Theory]
    [InlineData("scope")][InlineData("version")][InlineData("hash")][InlineData("contract")]
    [InlineData("date")][InlineData("account")][InlineData("portfolio")][InlineData("fund")]
    [InlineData("assignment")][InlineData("event")][InlineData("automatic")][InlineData("grant")][InlineData("generation")]
    public void Mismatched_authored_plan_never_claims_source_preparation(string field)
    {
        var (source, p) = Fixture();
        p = field switch
        {
            "scope"=>p with{SetId=Guid.NewGuid()},"version"=>p with{Version=p.Version+1},
            "hash"=>p with{Hash=new('f',64)},"contract"=>p with{Contract="ES20261218"},
            "date"=>p with{FirstSession=p.FirstSession.AddDays(1)},"account"=>p with{Account="Other"},
            "portfolio"=>p with{Portfolio=p.Portfolio+1},"fund"=>p with{Fund=p.Fund+1},
            "assignment"=>p with{ExpectedAssignmentRevision=p.ExpectedAssignmentRevision+1},
            "event"=>p with{PublishedEventId=0},"automatic"=>p with{Automatic=false},
            "grant"=>p with{GrantId=Guid.Empty},"generation"=>p with{OwnerGeneration=Guid.Empty},_=>throw new Exception()
        };
        Assert.False(EsDailyDevelopmentPreparationGate.ShouldDefer(true, source, p));
    }

    [Theory][InlineData("root-payload")][InlineData("source-version")][InlineData("source-hash")]
    [InlineData("source-component")][InlineData("source-scope")][InlineData("assignment-id")]
    [InlineData("foreign-assignment-id")][InlineData("assignment-revision")][InlineData("request-revision")][InlineData("request-scope")]
    [InlineData("children")][InlineData("enabled-successor")][InlineData("phase")]
    public void Nonmatching_committed_source_or_successor_is_not_deferred(string field)
    {
        var (s, p) = Fixture();
        s=field switch
        {
            "root-payload"=>s with{Request=s.Request with{Portfolio=s.Request.Portfolio with{MaximumContracts=2}}},
            "source-version"=>s with{Receipt=s.Receipt with{Portfolio=s.Receipt.Portfolio! with{Version=9}}},
            "source-hash"=>s with{Receipt=s.Receipt with{Portfolio=s.Receipt.Portfolio! with{PayloadSha256=new('e',64)}}},
            "source-component"=>s with{Receipt=s.Receipt with{Portfolio=s.Receipt.Portfolio! with{ComponentCode="foreign"}}},
            "source-scope"=>s with{Receipt=s.Receipt with{Portfolio=s.Receipt.Portfolio! with{SetId=Guid.NewGuid()}}},
            "assignment-id"=>s with{Receipt=s.Receipt with{AssignmentId=Guid.Empty}},
            "foreign-assignment-id"=>s with{Receipt=s.Receipt with{AssignmentId=Guid.NewGuid()}},
            "assignment-revision"=>s with{Receipt=s.Receipt with{AssignmentRevision=99}},
            "request-revision"=>s with{Request=s.Request with{ExpectedAssignmentRevision=99}},
            "request-scope"=>s with{Request=s.Request with{SessionId=s.Request.SessionId with{ScopeId=Guid.NewGuid()}}},
            "children"=>s with{Receipt=s.Receipt with{Children=[]}},
            "enabled-successor"=>s with{Request=s.Request with{Portfolio=s.Request.Portfolio with{SingleActorExecution=new(){Enabled=true}}}},
            "phase"=>s with{Receipt=s.Receipt with{Phase=EsDailyDeploymentPhase.Activated}},_=>throw new Exception()
        };
        Assert.False(EsDailyDevelopmentPreparationGate.ShouldDefer(true,s,p));
    }

    [Fact] public void Production_missing_plan_and_default_legacy_behavior_are_unchanged()
    {
        var (s,p)=Fixture();
        Assert.False(EsDailyDevelopmentPreparationGate.ShouldDefer(false,s,p));
        Assert.False(EsDailyDevelopmentPreparationGate.ShouldDefer(true,s,null));
        Assert.False(EsDailyDevelopmentPreparationGate.ShouldDefer(true,s,p with{Automatic=false}));
        Assert.False(Effects().DeferActivation(s));
        var environment=Substitute.For<IHostEnvironment>();environment.EnvironmentName.Returns(Environments.Production);
        Assert.False(Effects(environment:environment).DeferActivation(s));
    }

    [Fact] public void Existing_replay_gate_has_priority_without_reading_development_plan()
    {
        var(s,_)=Fixture();var gate=Substitute.For<IEsDailyDeploymentActivationGate>();gate.DeferActivation(s).Returns(true);
        Assert.True(Effects(gate).DeferActivation(s));gate.Received(1).DeferActivation(s);
    }

    static EsDailyDeploymentEffects Effects(IEsDailyDeploymentActivationGate? gate=null,IHostEnvironment? environment=null)
        =>new(Substitute.For<IParameterSetsApi>(),Substitute.For<IActorService>(),Substitute.For<IEventSourceActorDbContext>(),
            new EsDailySourceReadStore(Substitute.For<IEventSourceActorDbContext>()),Substitute.For<IMarketSessionCalendar>(),
            Substitute.For<IEsDailySessionAdmission>(),activationGate:gate,environment:environment);

    static (EsDailyDeploymentDefinition,EsDailyExecutionPlan) Fixture()
    {
        var id=Guid.NewGuid();var children=Enumerable.Range(0,6).Select(i=>new ParameterVersionRef(Guid.NewGuid(),2,"child"+i,new('a',64))).ToArray();
        var root=new EsDailyPortfolioParameterSet{ParameterSetId=id,Version=4,Enabled=true,AccountAlias="IFM-EMULATOR-PAPER",PortfolioId=101,FundId=701,
            Environment=TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator,Strategies=children[..4],Filter=children[4],Guard=children[5]};
        var value=ParameterSetValue.From(root);var hash=ParameterValueCodec.Hash(value);
        var request=new EsDailyDeploymentRequest{SessionId=new(id,new(2026,12,18),"ES20270319","RawWithInitialBarCalibration.v1"),Portfolio=root,
            Strategies=Enum.GetValues<EsDailyStrategyKind>().Select(EsDailyStrategyParameterSet.Create).ToArray(),ExpectedAssignmentRevision=3};
        var source=new EsDailyDeploymentDefinition(new(Guid.NewGuid()),5,request,new(){Phase=EsDailyDeploymentPhase.Assigned,
            Portfolio=new(id,4,value.ComponentCode,hash),Children=children,AssignmentId=EsDailyParameterScopeModel.AssignmentId(EsDailyParameterScopeModel.Create(root.AccountAlias,701,101)),AssignmentRevision=4},[]);
        var plan=new EsDailyExecutionPlan(root.AccountAlias,101,701,id,4,hash,123,new(2026,12,18),"ES20270319",[],Guid.NewGuid(),Guid.NewGuid(),1,"IFM-EMULATOR-PAPER-V3")
            {Automatic=true,ExpectedAssignmentRevision=4};
        return(source,plan);
    }
}
