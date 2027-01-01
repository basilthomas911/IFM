using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.CaseData;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Startup.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Normal startup activity and runtime snapshot, with a controlled model-backed transport/persistence boundary; no host or database starts.</summary>
public sealed class DailyFuturesParameterStartupComponentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Normal_apply_installs_only_the_actual_validated_generation_and_rejects_a_corrupt_fingerprint(bool corrupt)
    {
        var start=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");var clock=new ReplayTimeProvider(start,new(Guid.NewGuid(),1));
        using var frame=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,Guid.NewGuid());
        var owner=new ModelBackedParameterTransport(start.UtcDateTime){CorruptFingerprint=corrupt};owner.Bind();
        var runtime=new ParameterRuntimeSnapshotModel(true);var boot=Guid.NewGuid();
        var original=RegimeDiscoveryParameterSet.CreateDefault(Guid.NewGuid(),Guid.NewGuid(),TimeFrameType.Daily,version:2);
        byte[]? actualCaseImport=null;
        if(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_PARAMETER_IMPORT") is {} casePath)
        {
            actualCaseImport=File.ReadAllBytes(casePath);
            var archive=new ReplayParameterImportArchive(actualCaseImport,Convert.ToHexStringLower(SHA256.HashData(actualCaseImport)));
            original=archive.Read().Steps.Single(step=>step.Operation==ReplayParameterImportOperation.Assign).Version.Values().Get<RegimeDiscoveryParameterSet>();
        }
        ParameterSetVersion Version(int number)
        {
            var values=ParameterSetValue.From(original).WithIdentity(original.ParameterSetId,number);
            return new(new(values.SetId,number,values.ComponentCode,ParameterValueCodec.Hash(values)),"Original Daily profile","Explicit draft chain to original v2",
                values.SchemaVersion,ParameterVersionStatus.Published,"",start.UtcDateTime,"Controlled case author"){Parameters=values};
        }
        var scope=WorkflowParameterScopeModel.Create(IntrinsicTimeStrategyWorkflowDefinition.Id,TimeFrameType.Daily);
        var steps=ReplayAuthoredDailyParameterInput.Create(new(original,RegimeDiscoveryParameterPayload.ComputeSha256(original),
            start.AddHours(-1).UtcDateTime,"Controlled original profile","Harness.Component"),start).Steps;
        var bytes=actualCaseImport??ReplayParameterImportArchive.Write(new(1,steps));
        await new ReplayParameterImport(owner.Api,clock).ImportAsync(new(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes))),default);
        Assert.Null(runtime.RunId);
        var constructor=typeof(ApiApplicationStartupActivities).GetConstructors().Single();
        var args=constructor.GetParameters().Select(parameter=>parameter.Name switch
        {
            "parameterSetsApi"=>(object)owner.Api,"parameterRuntime"=>runtime,"timeProvider"=>clock,"workload"=>TradingWorkloadPolicy.DailyFutures,
            _=>parameter.HasDefaultValue?parameter.DefaultValue:parameter.ParameterType.IsInterface?Substitute.For([parameter.ParameterType],[]):Activator.CreateInstance(parameter.ParameterType)
        }).ToArray();
        var activities=(ApiApplicationStartupActivities)constructor.Invoke(args);
        var context=new ApplicationStartupContext(new(2026,11,4),boot,Guid.NewGuid(),Guid.NewGuid());
        if(corrupt)
        {
            await Assert.ThrowsAsync<InvalidDataException>(async()=>await activities.ApplyParameterSetsAsync(context,default));
            Assert.Null(runtime.RunId);return;
        }
        Assert.Equal(ApplicationStartupActivityOutcome.Started,await activities.ApplyParameterSetsAsync(context,default));
        Assert.Equal(boot,runtime.RunId);var resolved=runtime.Resolve(scope);Assert.True(resolved.IsConfigured);
        Assert.Equal(Version(2).Reference,resolved.Applied!.Version.Reference);
        await owner.Api.Received(1).ApplyStartupAsync(Arg.Is<ApplySignalStartupPlanCommand>(command=>command.RunId==boot&&command.CommandId==boot),Arg.Any<CancellationToken>());
        await owner.Api.Received(1).StartupRunAsync(boot,Arg.Any<CancellationToken>());
        var services=new ServiceCollection();using var container=new SimpleInjector.Container();container.Options.AllowOverridingRegistrations=true;
        services.AddSingleton(container);services.AddSingleton(owner.Api);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["TradingWorkload:Profile"]="DailyFutures.v1",["ParameterSets:SingleUserDevelopmentEnabled"]="true" }).Build();
        services.AddSingleton<IConfiguration>(config);services.AddSingleton(TradingWorkloadPolicy.DailyFutures);
        var pinned=new HarnessCase(1,"parameter-proof","",start,start.AddMinutes(1),null!,null!,
            [new(scope.ComponentCode,original.ParameterSetId,2,Version(2).Reference.PayloadSha256,start,start,scope.ScopeSha256,resolved.Applied.Assignment.Revision)],[],[],[]);
        ReplayAppliedParameterGenerationProof.Apply(services,config,pinned);
        using var provider=services.BuildServiceProvider();var actual=provider.GetRequiredService<IParameterRuntimeSnapshot>();
        Assert.Same(actual,container.GetInstance<IParameterRuntimeSnapshot>());
        var session=new ReplayApplicationSession(provider,null!,null!,null!,clock,null!,null!,new(){ProcessBootId=boot},"");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ReplayAppliedParameterGenerationProof.VerifyAsync(session,pinned,default));
        actual.Apply((await owner.Api.StartupRunAsync(boot)).Value!);
        Assert.NotNull(await ReplayAppliedParameterGenerationProof.VerifyAsync(session,pinned,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ReplayAppliedParameterGenerationProof.VerifyAsync(session with{Startup=new(){ProcessBootId=Guid.NewGuid()}},pinned,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ReplayAppliedParameterGenerationProof.VerifyAsync(session,pinned with{Publications=[pinned.Publications[0] with{PayloadSha256=new string('0',64)}]},default));
        Assert.Equal(start,clock.GetUtcNow());
    }
}
