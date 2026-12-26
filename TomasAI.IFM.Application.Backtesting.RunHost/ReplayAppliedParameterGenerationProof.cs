using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Domain.Reference.ParameterSets.Startup.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Reads the actual normal process snapshot and durable startup generation. Never installs or repairs one.</summary>
public static class ReplayAppliedParameterGenerationProof
{
    public static void Apply(IServiceCollection services,IConfiguration config,HarnessCase data)
    {
        if(config["TradingWorkload:Profile"]!="DailyFutures.v1"||!config.GetValue<bool>("ParameterSets:SingleUserDevelopmentEnabled")||data.Publications.Length==0)
            throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.EXPLICIT_CAPTURED_FEATURE_REQUIRED");
        var model=new ParameterRuntimeSnapshotModel(true);
        services.RemoveAll<IParameterRuntimeSnapshot>();services.AddSingleton<IParameterRuntimeSnapshot>(model);
        // This is the same cross-container owner required by normal workflow consumers.
        var container=(SimpleInjector.Container)services.Single(row=>row.ServiceType==typeof(SimpleInjector.Container)).ImplementationInstance!;
        container.RegisterInstance<IParameterRuntimeSnapshot>(model);
    }
    public static async Task<object> VerifyAsync(ReplayApplicationSession session,HarnessCase data,CancellationToken token)
    {
        var runtime=session.Services.GetRequiredService<IParameterRuntimeSnapshot>();
        if(!ReferenceEquals(runtime,session.Services.GetRequiredService<SimpleInjector.Container>().GetInstance<IParameterRuntimeSnapshot>()))
            throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.CROSS_CONTAINER_OWNER_MISMATCH");
        if(!runtime.Enabled||runtime.RunId is not {} runId||runId==Guid.Empty||runId!=session.Startup.ProcessBootId)
            throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.ACTUAL_APPLIED_GENERATION_REQUIRED");
        var response=await session.Services.GetRequiredService<IParameterSetsApi>().StartupRunAsync(runId,token).ConfigureAwait(false);
        if(!response.Success||response.Value is not {} durable||durable.RunId!=runId)
            throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.DURABLE_GENERATION_READ_FAILED:"+response.ErrorMessage);
        // The normal immutable-generation constructor repeats assignment identity, publication and dependency checks.
        var verified=new ParameterStartupSnapshotModel(durable.RunId,durable.Scopes,durable.Versions.ToDictionary(row=>row.Reference));
        if(durable.Plan.StartupRunId!=runId||durable.Plan.AssignmentFingerprint!=verified.Fingerprint)
            throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.DURABLE_FINGERPRINT_MISMATCH");
        var proof=new List<object>();
        foreach(var publication in data.Publications)
        {
            var scope=durable.Scopes.SingleOrDefault(row=>row.Scope.ScopeSha256==publication.Scope&&row.Scope.ComponentCode==publication.Component)
                ??throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.PINNED_SCOPE_NOT_APPLIED");
            var resolution=runtime.Resolve(scope.Scope);
            if(!resolution.IsConfigured||resolution.IsDisabled||resolution.Applied is not {} applied
                ||applied.StartupRunId!=runId||applied.Assignment!=scope||!scope.Enabled
                ||scope.Revision!=publication.AssignmentRevision||applied.Version.Reference!=scope.Reference
                ||scope.Reference.SetId!=publication.SetId||scope.Reference.Version!=publication.Version
                ||scope.Reference.ComponentCode!=publication.Component||scope.Reference.PayloadSha256!=publication.PayloadSha256
                ||applied.Version.Status!=ParameterVersionStatus.Published)
                throw new InvalidOperationException("HARNESS.PARAMETER_RUNTIME.PINNED_PUBLICATION_NOT_READY");
            proof.Add(new{scope.AssignmentId,Scope=scope.Scope,scope.Revision,scope.Reference,applied.StartupRunId,applied.Version.Status});
        }
        var config=session.Services.GetRequiredService<IConfiguration>();
        var workload=session.Services.GetRequiredService<TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy>();
        var effective=new Dictionary<string,string?>
        {
            ["TradingWorkload:Profile"]=workload.Profile,
            ["ParameterRuntime:Enabled"]=runtime.Enabled.ToString(),
            ["ParameterSets:SingleUserDevelopmentEnabled"]=config["ParameterSets:SingleUserDevelopmentEnabled"],
            ["AppSettings:IntrinsicTimeStrategyWorkflow:LocalDecisionRuntimeEnabled"]=config["AppSettings:IntrinsicTimeStrategyWorkflow:LocalDecisionRuntimeEnabled"],
            ["AppSettings:Fmp:Schedule:Enabled"]=config["AppSettings:Fmp:Schedule:Enabled"],
            ["AppSettings:HistoricalAnalyticsWarmup:Enabled"]=config["AppSettings:HistoricalAnalyticsWarmup:Enabled"],
            ["RawFuturesStorage:Enabled"]=config["RawFuturesStorage:Enabled"],
            ["MarketDataRecovery:Enabled"]=config["MarketDataRecovery:Enabled"],
            ["AppSettings:IntrinsicTimeStrategyWorkflow:Enabled"]=config["AppSettings:IntrinsicTimeStrategyWorkflow:Enabled"],
            ["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]=config["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]
        };
        return new{RuntimeType=runtime.GetType().FullName,RuntimeStartupRunId=runId,HarnessRunId=session.Clock.Identity.RunId,
            DistinctIdentityContracts=true,AssignmentFingerprint=verified.Fingerprint,PlanFingerprint=durable.Plan.Fingerprint,
            durable.CreatedAtUtc,ActualPinnedAssignments=proof.ToArray(),EffectiveConfiguration=effective,
            ResolvedOptions=new{
                FmpScheduleEnabled=session.Services.GetService<TomasAI.IFM.Application.Api.Server.Core.MarketData.Imports.FmpImportScheduleOptions>()?.Enabled,
                HistoricalWarmupEnabled=session.Services.GetService<TomasAI.IFM.Application.MarketData.Historical.HistoricalAnalyticsWarmupOptions>()?.Enabled,
                RawFuturesStorageEnabled=session.Services.GetService<TomasAI.IFM.Application.MarketData.Storage.RawFuturesStorageOptions>()?.Enabled},
            EffectiveConfigurationSha256=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(effective)))};
    }
}
