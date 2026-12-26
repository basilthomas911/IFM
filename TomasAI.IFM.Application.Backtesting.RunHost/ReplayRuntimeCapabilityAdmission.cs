using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Admission observes actual prepared adapters, activated timer registrations and reset-owned destinations.
/// It does not infer semantic qualification or financial lifecycle success from a reflected method count.</summary>
public static class ReplayRuntimeCapabilityAdmission
{
    public const string Dr1Manifest="bcfee99230fbde89feaf52d59e4dcf6a6b239b766c04195e56044ace39943741";
    public const string DailyFuturesProfileSha256="90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c";
    public const int DailyFuturesStartupCausalReceiptLimit=100_000;
    sealed class OwnedEffect(string effect,HarnessRunScope owner,ReplayApplicationSession session,object implementation):IHarnessEffectOwner
    {
        public string Effect{get;}=effect;
        public void RequireOwned(HarnessRunScope scope)
        {
            new HarnessEffectLease(Effect,owner).RequireOwned(scope);
            var targets=session.Services.GetRequiredService<BacktestingRunTargets>();
            if(targets.Identity.RunId!=owner.RunId||targets.Identity.Generation!=owner.Generation
                ||Path.GetFullPath(targets.MutableDirectory)!=Path.GetFullPath(owner.MutableRoot)
                ||session.Clock.Identity.RunId!=owner.RunId||session.Clock.Identity.Generation!=owner.Generation||implementation is null)
                throw new InvalidOperationException("HARNESS.RUNTIME.EFFECT_DESTINATION_MISMATCH");
            BacktestingRunStoragePaths.Require(session.Services.GetRequiredService<IConfiguration>(),owner.MutableRoot);
        }
    }
    public static async Task<object> AdmitAsync(ReplayApplicationSession session,HarnessCase data,HarnessCapabilityProfile profile,
        object financialReadiness,string targetSha256,TomasAI.IFM.Application.Backtesting.MarketData.ReplayReferenceDataPackage references,CancellationToken token)
    {
        var scope=session.Services.GetRequiredService<HarnessRunScope>();
        var policy=session.Services.GetRequiredService<TradingWorkloadPolicy>();
        if(policy.Profile!=TradingWorkloadPolicy.DailyFuturesProfile||session.Startup.State!=TomasAI.IFM.Domain.Application.Shared.ApplicationLifecycleState.Running
            ||session.Barrier.OutstandingCount!=0)throw new InvalidOperationException("HARNESS.RUNTIME.ACTIVATION_REQUIRED");
        var admissionFrame=session.Barrier.BeginFrame(session.Clock.Identity,
            checked(session.Barrier.QuiescentFrameSequence(session.Clock.Identity)+1));
        using var admissionScope=session.Work.EnterRoot(admissionFrame);
        var initialMaintenance=await ReplayStartupSchedulerPump.DispatchAsync(session.Market.BusinessSchedule,session.Clock,
            admissionFrame,session.EmulatorStore,token).ConfigureAwait(false);
        var capabilities=new HarnessCapabilities(scope);
        var startupActivities=session.Services.GetRequiredService<TomasAI.IFM.Domain.Application.Shared.IApplicationStartupActivities>();
        if(startupActivities is not ReplayStartupActivities startupBoundary||!ReferenceEquals(startupBoundary.Inner,
            session.Services.GetRequiredService<ApiApplicationStartupActivities>())||!ReferenceEquals(startupActivities,
            session.Services.GetRequiredService<SimpleInjector.Container>().GetInstance<TomasAI.IFM.Domain.Application.Shared.IApplicationStartupActivities>()))
            throw new InvalidOperationException("HARNESS.RUNTIME.NORMAL_STARTUP_ACTIVITY_OWNER_MISMATCH");
        var timers=session.Market.BusinessSchedule.RegisteredOwners.ToHashSet(StringComparer.Ordinal);
        var business=session.Services.GetRequiredService<ApplicationBusinessServices>();
        var destinations=await ReplayRuntimeDestinationProof.VerifyAsync(session,targetSha256,token).ConfigureAwait(false);
        var calendarReadback=await ReplayCalendarReadbackProbe.VerifyAsync(session,references,token).ConfigureAwait(false);
        var appliedParameters=await ReplayAppliedParameterGenerationProof.VerifyAsync(session,data,token).ConfigureAwait(false);
        var qualifiedSeedOwner=session.Services.GetRequiredService<TomasAI.IFM.Application.Backtesting.Worker.Preparation.ReplayQualifiedIndicatorSeedPreparation>();
        var qualifiedSeedPreparation=qualifiedSeedOwner.Receipt
            ??throw new InvalidOperationException("HARNESS.RUNTIME.QUALIFIED_SEED_PREPARATION_REQUIRED");
        var rawReadOwner=session.Market.RawArchiveReads??throw new InvalidOperationException("HARNESS.RUNTIME.RAW_ARCHIVE_OWNER_REQUIRED");
        var rawquoteIngress=session.Services.GetRequiredService<ReplayAuthenticatedArchiveTickPublisher>();
        var storedIndicators=session.Services.GetRequiredService<ReplayStoredIndicatorPreparation>();
        if(storedIndicators.Receipt is null||!ReferenceEquals(storedIndicators.WarmupOwner,session.Services.GetRequiredService<StoredSessionIndicatorWarmup>())
            ||!ReferenceEquals(storedIndicators.HealthReader,session.Services.GetRequiredService<IIndicatorHealthReader>())
            ||session.Services.GetService<ApplicationAnalyticsScope>() is not null)
            throw new InvalidOperationException("HARNESS.RUNTIME.NORMAL_ALL_FRAME_INDICATOR_OWNER_REQUIRED");
        var actualFactory=session.Services.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>();
        if(actualFactory is not ReplayArchiveRawDbContextFactory||!ReferenceEquals(actualFactory,session.Services.GetRequiredService<SimpleInjector.Container>()
            .GetInstance<TomasAI.IFM.Application.Storage.IDbContextFactory>()))
            throw new InvalidOperationException("HARNESS.RUNTIME.RAW_ARCHIVE_DB_FACTORY_OWNER_MISMATCH");
        var raw=session.Services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.HostedServices.RawFuturesStorageConsumer>();
        var rawHealth=await raw.CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext(),token).ConfigureAwait(false);
        var rawDrain=await raw.InspectDrainAsync(token).ConfigureAwait(false);
        if(!AppContext.TryGetSwitch("IFM.RawFuturesDurableStorage",out var rawDurableIngress)||!rawDurableIngress)
            throw new InvalidOperationException("HARNESS.RUNTIME.RAW_INGRESS_STORAGE_BYPASS_NOT_SELECTED");
        var sourceHealth=session.Services.GetService<TomasAI.IFM.Application.MarketData.Storage.IRawFuturesStorageSourceHealth>();
        var repeatHealthWatch=System.Diagnostics.Stopwatch.StartNew();
        if(sourceHealth is ReplayFileRawSourceHealth&&!await sourceHealth.IsHealthyAsync(token).ConfigureAwait(false))
            throw new InvalidOperationException("HARNESS.RUNTIME.FILE_RAW_SOURCE_RECHECK_FAILED");
        repeatHealthWatch.Stop();
        if(rawHealth.Status!=Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy||!rawDrain.Ready||rawDrain.Pending!=0
            ||rawDrain.Unacknowledged!=0||raw.StoredRecords!=0)
            throw new InvalidOperationException("HARNESS.RUNTIME.FILE_RAW_SOURCE_OR_PASSIVE_CONSUMER_NOT_QUALIFIED");
        var bollinger=new ReplayNormalBollingerHistoryProbe(session.Services.GetRequiredService<IActorService>());
        var hosted=session.Services.GetServices<IHostedService>().ToArray();
        if(hosted.OfType<DeferredBusinessService>().Any(service=>!policy.RunsService(service.ServiceName)&&service.IsActivated))
            throw new InvalidOperationException("HARNESS.RUNTIME.EXCLUDED_OPTION_SERVICE_ACTIVE");
        var adapters=new Dictionary<string,object>(StringComparer.Ordinal)
        {
            ["market-application"]=session.Market.ApplicationAdapter,["market-host"]=session.Market.HostAdapter,
            ["business-services"]=business,["financial-authority"]=financialReadiness,["market-outlook-query"]=bollinger,
            ["qualified-indicator-preparation"]=qualifiedSeedOwner,
            ["applied-parameter-generation"]=session.Services.GetRequiredService<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterRuntimeSnapshot>(),
            ["raw-archive-read-owner"]=rawReadOwner,["rawquote-ingress"]=rawquoteIngress,["stored-indicator-preparation"]=storedIndicators
        };
        var effectImplementations=new Dictionary<string,object>(StringComparer.Ordinal)
        {
            ["native-source"]=session.Market,["historical-files"]=session.Market.HostAdapter,
            ["actor-transport"]=session.Services.GetRequiredService<IActorService>(),
            ["financial-store"]=session.Services.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>(),
            ["emulator-ledger"]=session.EmulatorStore
        };
        foreach(var component in profile.Read().Components)
        {
            if(!adapters.TryGetValue(component.Id,out var adapter))throw new InvalidDataException("HARNESS.RUNTIME.UNKNOWN_COMPONENT:"+component.Id);
            var actual=HarnessAdapterBinding.ImplementedSignatures(adapter);
            var effects=component.ExternalEffects.ToDictionary(name=>name,name=>(IHarnessEffectOwner)new OwnedEffect(name,scope,session,
                effectImplementations.TryGetValue(name,out var instance)?instance:throw new InvalidDataException("HARNESS.RUNTIME.UNKNOWN_EFFECT:"+name)),StringComparer.Ordinal);
            capabilities.Bind(new(component.Id,adapter,HarnessAdapterBinding.ImplementationHash(adapter),actual,timers,effects));
        }
        var result=capabilities.Resolve(data,profile);result.RequireComplete();
        var bbHistory=await bollinger.QueryAsync(session.Market.Api.GetRuntimeStatus().ActiveValueDate
            ??throw new InvalidOperationException("HARNESS.RUNTIME.ACTIVE_DATE_REQUIRED"),token).ConfigureAwait(false);
        admissionFrame.CompleteAfterDurableEffectsRegistered();
        await session.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
        return new{Version=1,scope.RunId,scope.Generation,Workload=policy.Profile,profile.Sha256,
            AdmissionMaintenance=initialMaintenance,CausalReceipts=session.Work.CaptureUsage(),
            StartupActivityBoundary=startupActivities.GetType().FullName,NormalStartupActivities=startupBoundary.Inner.GetType().FullName,
            Result=result,Destinations=destinations,AppliedParameters=appliedParameters,CalendarReadback=calendarReadback,QualifiedSeedPreparation=qualifiedSeedPreparation,
            StoredIndicatorPreparation=storedIndicators.Receipt,RawArchiveReads=rawReadOwner.Evidence,RawQuoteIngress=rawquoteIngress.Evidence,RawStorage=new{Enabled=rawDrain.Enabled,rawDrain.Ready,rawDrain.Pending,rawDrain.Unacknowledged,
                raw.StoredRecords,RawDurableIngressSelected=rawDurableIngress,SourceHealthOwner=sourceHealth?.GetType().FullName,
                Authentication=sourceHealth is ReplayFileRawSourceHealth fileHealth?fileHealth.AuthenticationEvidence:null,RepeatedSourceHealthCheck=repeatHealthWatch.Elapsed,
                NoCqlNamespaceClaim=session.Services.GetRequiredService<StorageWorkloadSelection>().RequiresScylla==false},
            CalendarImportOwner=session.Services.GetRequiredService<TomasAI.IFM.Application.MarketData.FinancialModelingPrep.IFmpMarketDataImportCoordinator>().GetType().FullName,
            NormalBollingerQuery=new{Count=bbHistory.Length,
                SourceSha256=System.Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bbHistory))),
                MinimumValueDate=bbHistory.Min(row=>row.Metadata.ValueDate),MaximumValueDate=bbHistory.Max(row=>row.Metadata.ValueDate)},
            LogicalTimerOwners=timers.Order(StringComparer.Ordinal).ToArray(),
            ActualAdapters=adapters.Select(pair=>new{Id=pair.Key,Type=pair.Value.GetType().FullName,Sha256=HarnessAdapterBinding.ImplementationHash(pair.Value)}).ToArray(),
            ActualHostedServices=hosted.Select(service=>new{Name=service is DeferredBusinessService deferred?deferred.ServiceName:service.GetType().Name,
                Activated=service is not DeferredBusinessService d||d.IsActivated}).OrderBy(service=>service.Name,StringComparer.Ordinal).ToArray(),
            RegisteredActorFactories=session.Services.GetRequiredService<IActorRegistry>().ActorTypes.Select(type=>type.FullName).Order(StringComparer.Ordinal).ToArray(),
            SemanticLifecycleQualified=false};
    }
}
