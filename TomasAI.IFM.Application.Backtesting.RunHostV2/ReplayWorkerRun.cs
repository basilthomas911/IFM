using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseData;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.Sessions;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Backtesting.RunHost.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Real process lifecycle; retained receipts report actual startup,
/// normal financial preparation and read-only final reconciliation.</summary>
public sealed class ReplayWorkerRun : IReplayApplicationRun
{
    ReplayOrderingRuntime? ordering;
    public ReplayOrderingRuntime? Ordering=>ordering;
    readonly BacktestingWorkerInvocation invocation;
    readonly ReplayApplicationPreset preset;
    readonly ReplayEsDataset dataset;
    readonly ReplayFrozenSessionSource? sources;
    ReplaySessionPlanPreflightReceipt? range;
    public ReplayOrderingRuntime BindOrdering(ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry)
    {
        if(ordering is not null)throw new InvalidOperationException("ORDER.WORKER_ALREADY_BOUND");
        var binding=((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).Invocation.Ordering??throw new InvalidDataException("ORDER.WORKER_PROFILE_REQUIRED");
        WorkerV2Files.Verify(binding.Profile);var bytes=WorkerV2Files.Read(binding.Profile.Path,1024*1024);
        return ordering=ReplayQualifiedOrderingBinding.Bind(bytes,binding.Profile.Sha256,binding.SourcesSha256,binding.TimerProfileSha256,clock,barrier,registry,ReplayQualifiedOrderingBinding.RuntimeMarketSourceSchemas(dataset));
    }
    string? finalOrderingEvidenceSha;
    async Task<string> CaptureOrderingEvidenceAsync(CancellationToken token,bool final=false)
    {
        var bound=ordering??throw new InvalidOperationException("ORDER.WORKER_PROFILE_REQUIRED");
        if(final&&finalOrderingEvidenceSha is not null)return finalOrderingEvidenceSha;
        var hash=await EvidenceAsync(Path.Combine(invocation.MutableDirectory,final?"ordering-final-evidence.json":"ordering-clock-evidence.json"),new{Version=1,Scope="ObservedRunOrderingAndClock_NotIndependentStartupOrLifecycleQualification",bound.ProfileAuthoritySha256,bound.Ledger.Identity,OrderingContract=bound.Profile.OrderingContract,RootTrace=bound.Ledger.Snapshot(),NormalCausalTrace=bound.NormalCausalTrace(),ClockReceipts=bound.ClockReceipts(),VerifiedSourceCoverage=bound.VerifiedCoverage(),bound.FinalBoundary,PendingCausalQueue=bound.PendingCausalQueue(),bound.PendingCausalQueueByteContract,MemoryAccountingScope="Pending metadata canonical UTF-8 bytes; process memory supervision separately covers SDK buffers and managed allocation overhead",NormalStartupProven=false,FinancialLifecycleProven=false,TradingAuthorized=false},token);
        if(final)finalOrderingEvidenceSha=hash;return hash;
    }
    public ReplayEsDataset InitialDataset=>dataset;
    public bool SingleActorQualification => preset.CaseData is not null;
    public int StartupCausalReceiptLimit=>preset.Resources?.StartupCausalReceiptLimit??10_000;
    public DateTimeOffset? IndicatorSeedAsOfUtc=>preset.IndicatorSeedAsOfUtc;
    public string? IndicatorSeedAvailabilityContract=>preset.IndicatorSeedAvailabilityContract;
    public string WorkloadProfile => preset.WorkloadProfile??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.FullProfile;
    readonly ReplayWorkerCommandChannel commands;
    readonly bool startupQualificationOnly;
    ReplayPortfolioFinancialInput? financialInput;
    readonly string capability;
    ReplayApplicationSession? current;
    ReplayPortfolioFinancialReadiness? capital;
    ReplayFinancialReconciliationReport? financial;
    bool financialAtCutPublished;
    BacktestingChartPublisher? charts;
    ReplayResultsPublisher? resultsPublisher;
    ReplayParameterImportArchive? parameterArchive;
    ReplayRegimeProfileArchive? regimeProfiles;
    ReplayAssessmentProfileArchive? assessmentProfiles;
    HarnessCapabilityProfile? capabilityProfile;
    readonly bool chartsEnabled = Environment.GetEnvironmentVariable("IFM_BACKTEST_QUALIFICATION_DISABLE_CHARTS") != "1";
    public decimal InitialCapitalUsd => invocation.Input.InitialCapitalUsd;
    public string AccountAlias => preset.FinancialRecipe.AccountAlias;
    public int PortfolioId => preset.FinancialRecipe.PortfolioId;
    public int FundId => preset.FinancialRecipe.FundId;
    public EsDailyStopRiskPolicy StopRiskPolicy => preset.StopRiskPolicy;
    public decimal CommissionPerContractSideUsd => preset.CommissionPerContractSideUsd;
    public int SlippageTicks => preset.SlippageTicks;
    public TimeSpan BrokerResponseLatency => preset.BrokerResponseLatency;
    public string FuturesCashPolicy => preset.FuturesCashPolicy;
    public decimal IntradayFuturesMarginPerContractUsd => preset.IntradayFuturesMarginPerContractUsd;
    public ReplayQuoteProjectionSettings? QuoteProjection => preset.QuoteProjection;
    public TimeSpan MaximumQuoteAge => preset.MaximumQuoteAge;
    public TimeSpan PhysicalLifetime => preset.PhysicalLifetime;
    public CancellationToken StartupCancellation => commands.StartupCancellation;

    public ReplayWorkerRun(BacktestingWorkerInvocation invocation, ReplayApplicationPreset preset, ReplayEsDataset dataset,
        ReplayWorkerCommandChannel commands,bool startupQualificationOnly=false)
        :this(invocation,preset,dataset,commands,null,startupQualificationOnly){}
    public ReplayWorkerRun(BacktestingWorkerInvocation invocation, ReplayApplicationPreset preset, ReplayFrozenSessionSource sources,
        ReplayWorkerCommandChannel commands,bool startupQualificationOnly=false):this(invocation,preset,sources.First,commands,sources,startupQualificationOnly){}
    ReplayWorkerRun(BacktestingWorkerInvocation invocation, ReplayApplicationPreset preset, ReplayEsDataset dataset,
        ReplayWorkerCommandChannel commands,ReplayFrozenSessionSource? sources,bool startupQualificationOnly)
    {
        EsDailyLegacyRouteAdmission.Require(preset.FinancialRecipe.CapitalPolicyVersion, preset.FinancialRecipe.Limits.MaximumContracts);
        preset = preset with { CaseData = preset.CaseData is {} input ? new HarnessCaseSnapshot(input).Read() : null };
        if(preset.WorkloadProfile=="DailyFutures.v1"&&sources?.IsRange==true)
            throw new ReplayNoCoverageException("DailyFileReplayMultiSessionRawReadOwner");
        this.invocation = invocation; this.preset = preset; this.dataset = dataset; this.commands = commands;
        this.sources=sources;
        this.startupQualificationOnly=startupQualificationOnly;
        if (preset.QualificationCase is not null && preset.CaseData is null)
            throw new InvalidDataException("BACKTEST.EXECUTION.CASE_DATA_MIGRATION_REQUIRED");
        if (preset.CaseData is {} authored)
        {
            if(preset.Resources?.StartupCausalReceiptLimit!=ReplayRuntimeCapabilityAdmission.DailyFuturesStartupCausalReceiptLimit)
                throw new InvalidDataException("HARNESS.PROFILE.STARTUP_RESOURCE_LIMIT_REQUIRED");
            ReplayCaseFilePreflight.RequireIndicatorSeedSnapshot(dataset,preset);
            if(preset.WorkloadProfile!=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFuturesProfile)
                throw new InvalidDataException("HARNESS.PROFILE.EXPLICIT_DAILY_FUTURES_WORKLOAD_REQUIRED");
            if(preset.CapabilityProfile is null)throw new InvalidDataException("HARNESS.PROFILE.INDEPENDENT_PROFILE_REQUIRED");
            HarnessCaseReader.Validate(authored);
            if (preset.ParameterImport is null || authored.Publications.Length == 0
                || preset.ParameterImport.Bytes is <= 0 or > 32 * 1024 * 1024)
                throw new InvalidDataException("HARNESS.PARAMETERS.AUTHORED_IMPORT_REQUIRED");
            ReplayNormalMarketCoverage.RequireDataset(authored,dataset);
            if (preset.Version != 2 || authored.Funding.InitialCapitalUsd != InitialCapitalUsd
                || authored.Funding.ExchangeMarginPerContractUsd != IntradayFuturesMarginPerContractUsd
                || authored.Funding.MaximumContracts != preset.FinancialRecipe.Limits.MaximumContracts
                || authored.Funding.PerTradeRiskFraction != preset.StopRiskPolicy.PerTradeRiskFraction
                || authored.Funding.MaximumRiskPerTradeUsd != preset.FinancialRecipe.Limits.MaximumRiskPerTradeUsd)
                throw new InvalidDataException("BACKTEST.EXECUTION.CASE_FINANCIAL_INPUT_MISMATCH");
        }
        if (dataset.ReplayExecutable is null)
            throw new ReplayNoCoverageException("SeparateRustFileReplayProcess");
        preset.QuoteProjection?.Validate();
        if (preset.Version is not (1 or 2) || preset.Version == 2 && preset.CaseData is null || preset.CommissionPerContractSideUsd < 0 || preset.MaximumQuoteAge <= TimeSpan.Zero
            || preset.FuturesCashPolicy != "IntradayEsVariationMargin.v1" || preset.IntradayFuturesMarginPerContractUsd <= 0)
            throw new InvalidDataException("BACKTEST.WORKER.EXPLICIT_FUTURES_SETTLEMENT_POLICY_REQUIRED");
        if (preset.MaximumQuoteAge <= TimeSpan.Zero
            || preset.PhysicalLifetime <= TimeSpan.Zero || preset.PhysicalLifetime > TimeSpan.FromDays(1)
            || preset.PhysicalStallBudget <= TimeSpan.Zero || preset.PhysicalStallBudget > TimeSpan.FromMinutes(10)
            || preset.SourceReadBudget <= TimeSpan.Zero || preset.SourceReadBudget > TimeSpan.FromMinutes(30))
            throw new InvalidDataException("BACKTEST.WORKER.EXPLICIT_EXECUTION_INPUT_REQUIRED");
        if (preset.SlippageTicks is < 0 or > 1000 || preset.BrokerResponseLatency < TimeSpan.Zero
            || preset.BrokerResponseLatency > TimeSpan.FromMinutes(1))
            throw new InvalidDataException("BACKTEST.WORKER.EXECUTION_PROFILE_OUT_OF_RANGE");
        if (invocation.Input.StartDate != dataset.ValueDate || invocation.Input.EndDateInclusive != (sources?.Sessions[^1].ValueDate??dataset.ValueDate))
            throw new ReplayNoCoverageException("MultiSessionWorkerRange");
        preset.FinancialRecipe.Validate(); preset.StopRiskPolicy.Validate();
        if (FinancialCanonicalHash.Compute(preset.FinancialRecipe) != preset.FinancialRecipeSha256
            || preset.FinancialRecipe.FuturesCashPolicy != FuturesCashPolicy
            || preset.StopRiskPolicy.RoundTripCommissionUsd != 2 * CommissionPerContractSideUsd
            || preset.StopRiskPolicy.ExecutionAllowanceTicks < 2 * preset.SlippageTicks)
            throw new InvalidDataException("BACKTEST.WORKER.FROZEN_FINANCIAL_OR_RISK_POLICY_MISMATCH");
        capability = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    }
    Guid Operation(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"BacktestingWorker.v1/{invocation.Run.Id.Value:N}/{invocation.Run.Generation}/{invocation.Run.RequestSha256}/{name}")).AsSpan(0, 16));

    public void VerifyControllerOwnership(string workspace)
    {
        if (Path.GetFullPath(workspace) != Path.GetFullPath(Directory.GetCurrentDirectory()))
            throw new InvalidOperationException("BACKTEST.WORKER.WORKSPACE_CHANGED");
        WorkerEpochProtocolScope.Current!.RequireAsync(WorkerEpochEffect.Startup,CancellationToken.None).GetAwaiter().GetResult();
    }
    public void ConfigureEffectiveWorkload(IServiceCollection services,Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        if(preset.CaseData is {} data)ReplayAppliedParameterGenerationProof.Apply(services,configuration,data);
    }
    public void ConfigureServices(IServiceCollection services, ReplayTimeProvider clock, ReplayCausalBarrier barrier)
    {
        if (preset.RegimeProfiles is not null)
            services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplayRegimeProfilesPreparation(
                () => regimeProfiles ?? throw new InvalidOperationException("HARNESS.REGIME_PROFILES.SOURCE_PREFLIGHT_REQUIRED"),
                provider.GetRequiredService<IActorService>(), provider.GetRequiredService<IDbContextFactory>().ConfigurationDb, clock, barrier));
        if (preset.AssessmentProfiles is not null)
            services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplayAssessmentProfilesPreparation(
                () => assessmentProfiles ?? throw new InvalidOperationException("HARNESS.ASSESSMENT_PROFILES.SOURCE_PREFLIGHT_REQUIRED"),
                provider.GetRequiredService<IDbContextFactory>().ConfigurationDb, clock, barrier));
        if (preset.CaseData is {} caseData)
            services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplayParameterStartupPreparation(
                () => parameterArchive ?? throw new InvalidOperationException("HARNESS.PARAMETERS.SOURCE_PREFLIGHT_REQUIRED"),
                new HarnessCaseSnapshot(caseData), provider.GetRequiredService<IParameterSetsApi>(), clock,
                provider.GetRequiredService<HarnessRunScope>()));
        if(preset.PreparedHistoryFixture is {} fixture)
            services.AddSingleton(EsDailyPreparedHistoryFixture.Load(fixture.Path,fixture.Bytes,fixture.Sha256,
                preset.HistoricalManifest.Sha256,dataset.ValueDate));
        if (SingleActorQualification)
        {
            services.AddSingleton<IEsDailyDeploymentActivationGate>(new ReplaySingleActorActivationGate(clock.Identity.RunId));
            services.AddSingleton(provider => new EsDailyReplayExecutionBinding(clock,
                provider.GetRequiredService<IReplayBusinessScheduler>(),AccountAlias,PortfolioId,FundId));
            services.AddSingleton(provider => ActivatorUtilities.CreateInstance<EsDailyPaperOwner>(provider,
                provider.GetRequiredService<SimpleInjector.Container>().GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>(),
                new Func<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>(() =>
                    provider.GetRequiredService<SimpleInjector.Container>().GetInstance<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>())));
            services.AddHostedService(provider => provider.GetRequiredService<EsDailyPaperOwner>());
            services.AddSingleton<IReplaySingleActorTradeSource>(provider => new ReplaySingleActorTradeSource(
                () => provider.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence,
                provider.GetRequiredService<IDbContextFactory>().ActorEventSourceDb,PortfolioId,FundId,AccountAlias));
        }
        var options = services.Last(value => value.ServiceType == typeof(IntrinsicTimeStrategyWorkflowOptions));
        services.RemoveAll<IntrinsicTimeStrategyWorkflowOptions>();
        services.AddSingleton(provider =>
        {
            var value = (IntrinsicTimeStrategyWorkflowOptions)(options.ImplementationInstance ?? options.ImplementationFactory!(provider));
            if (!value.Enabled || value.LocalDecisionRuntimeEnabled)
                throw new InvalidOperationException("BACKTEST.OPENING.SELECTED_ES_DAILY_RUNTIME_REQUIRED");
            if (preset.CaseData is {} authored) ReplayWorkflowProfile.ApplyAssignments(value, authored, authored.StartUtc);
            value.AuthorizeBacktestingOpenings(clock, provider.GetRequiredService<SimpleInjector.Container>()
                .GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>());
            return value;
        });
        services.RemoveAll<EsDailyExecutionCatalogPublisher>();
        services.AddSingleton(provider => new EsDailyExecutionCatalogPublisher(provider.GetRequiredService<IDbContextFactory>(),
            provider.GetRequiredService<TomasAI.IFM.Domain.Reference.Shared.ServiceApi.IReferenceCommandApi>(),
            provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>(),
            provider.GetRequiredService<ILogger<EsDailyExecutionCatalogPublisher>>()) { StopRiskPolicy = StopRiskPolicy });
        var grant = preset.FinancialRecipe.CreateOpeningGrant(InitialCapitalUsd, dataset.ValueDate, invocation.Run.RequestSha256,
            Operation("opening"), Operation("opening-source"), Operation("qualification"));
        var authority = new ReplayOpeningCapitalAuthority(clock, barrier, grant);
        services.AddSingleton(authority); services.AddSingleton<IBacktestingOpeningCapitalAuthority>(authority);
        var cashPolicy = new TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy(FuturesCashPolicy);
        services.RemoveAll<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy>();
        services.AddSingleton(cashPolicy);
        var container = (SimpleInjector.Container)services.Single(value => value.ServiceType == typeof(SimpleInjector.Container)).ImplementationInstance!;
        container.RegisterInstance(cashPolicy);
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<ReplayPortfolioFinancialPreparation>(provider,
            clock, barrier, new Func<bool>(() => ActorSystemBootstrap.For(provider.GetRequiredService<IActorSupervisor>()).BusinessIsActive), authority));
    }
    public void ConfigureEndpoints(WebApplication application)
    {
        var access = new BacktestingControlHttpAccess(capability);
        application.MapBacktestingReadonlyPublications(() => Volatile.Read(ref current), invocation.Run.Id.Value, invocation.Run.Generation, dataset.Contract,
            access, () => Volatile.Read(ref financial), new(PortfolioId, FundId, "Future"));
        application.MapBacktestingReadonlyCharts(() => Volatile.Read(ref charts), invocation.Run.Id.Value, invocation.Run.Generation, access);
        application.MapBacktestingReadonlyResults(() => Volatile.Read(ref resultsPublisher), invocation.Run.Id.Value, invocation.Run.Generation, access);
    }

    readonly object sourcePreparationGate = new();
    Task? sourcePreparation;
    public Task PrepareSourcesAsync(IServiceProvider services, ReplayTimeProvider clock, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (clock.Identity.RunId != invocation.Run.Id.Value || clock.Identity.Generation != invocation.Run.Generation)
            throw new InvalidDataException("BACKTEST.WORKER.SOURCE_PREFLIGHT_IDENTITY_MISMATCH");
        lock (sourcePreparationGate) return sourcePreparation ??= PrepareRangeSourcesAsync(services, clock, token);
    }
    async Task PrepareRangeSourcesAsync(IServiceProvider services, ReplayTimeProvider clock, CancellationToken token)
    {
        // Authentication may happen before quiet native priming. This is a detached input-qualification view,
        // not advancement of the running business clock; ordinary preparations recheck the actual clock before commands.
        var publicationCut=new ReplayTimeProvider(dataset.BusinessStartUtc,clock.Identity);
        if(preset.CaseData is {} profiledCase)
        {
            var input=preset.CapabilityProfile!;
            if(input.Sha256!=ReplayRuntimeCapabilityAdmission.DailyFuturesProfileSha256)
                throw new InvalidDataException("HARNESS.PROFILE.HOST_APPROVED_PROFILE_REQUIRED");
            if(input.Bytes is <1 or >HarnessCaseReader.MaximumBytes)throw new InvalidDataException("HARNESS.PROFILE.BOUNDED_FILE_REQUIRED");
            await using var verified=await VerifiedReplayArchive.OpenAsync(input.Path,input.Bytes,input.Sha256,token).ConfigureAwait(false);
            var bytes=new byte[checked((int)input.Bytes)];await verified.Input.ReadExactlyAsync(bytes,token).ConfigureAwait(false);
            capabilityProfile=new(bytes,input.Sha256,ReplayRuntimeCapabilityAdmission.Dr1Manifest);
            if(profiledCase.ReferenceManifestSha256!=capabilityProfile.Sha256)throw new InvalidDataException("HARNESS.PROFILE.CASE_REFERENCE_MISMATCH");
        }
        if (preset.RegimeProfiles is {} profiles)
        {
            regimeProfiles = await ReplayRegimeProfileArchive.LoadAsync(profiles, publicationCut, token).ConfigureAwait(false);
        }
        if (preset.AssessmentProfiles is {} assessmentInput)
        {
            assessmentProfiles = await ReplayAssessmentProfileArchive.LoadAsync(assessmentInput, publicationCut, token).ConfigureAwait(false);
            assessmentProfiles.RequireCoverage(dataset.BusinessStartUtc,sources?.Sessions[^1].BusinessExclusiveEndUtc??dataset.BusinessExclusiveEndUtc,
                regimeProfiles??throw new InvalidDataException("HARNESS.ASSESSMENT_PROFILES.PAIRED_REGIME_ARCHIVE_REQUIRED"));
        }
        if (preset.CaseData is {} caseData)
        {
            var input = preset.ParameterImport!;
            await using var verified = await VerifiedReplayArchive.OpenAsync(input.Path, input.Bytes, input.Sha256, token).ConfigureAwait(false);
            var bytes = new byte[checked((int)input.Bytes)];
            await verified.Input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            var prepared = new ReplayParameterImportArchive(bytes, input.Sha256);
            ReplayParameterStartupPreparation.RequirePinnedPublications(caseData, prepared);
            parameterArchive = prepared;
        }
        if(sources is{IsRange:true})
        {
            var calendar=services.GetRequiredService<IMarketSessionCalendar>();
            var native=services.GetRequiredService<IReplayNativeServices>();
            var slices=sources.Sessions.Select((source,index)=>new ReplaySessionSlice(index+1,
                index==0?clock.WorkerGenerationId:Operation($"session/{index+1}/{source.ValueDate:yyyyMMdd}"),
                calendar.GetSession(source.ValueDate),source)).ToArray();
            var plan=new ReplaySessionPlan(1,"ES.Daily.EmulatorResearch.v1",clock.Identity,
                invocation.Input.StartDate,invocation.Input.EndDateInclusive,invocation.Input.StrategyPresetSha256,
                new(AccountAlias,PortfolioId,FundId,"USD",InitialCapitalUsd,FuturesCashPolicy),
                [EsDailyStrategyKind.MorningBull,EsDailyStrategyKind.AfternoonBullFade,EsDailyStrategyKind.AfternoonBearExtension],
                preset.HistoricalManifest,slices);
            range=await new ReplaySessionPlanPreflight(calendar,native,native.ProjectDefinition,native.ProjectFuture)
                .ValidateAsync(plan,preset.SourceReadBudget,token).ConfigureAwait(false);
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"session-plan-preflight.json"),range,token).ConfigureAwait(false);
        }
    }
    public async Task PrepareCapitalAsync(ReplayApplicationSession session, CancellationToken token)
    {
        if(session.Services.GetService<EsDailyPreparedHistoryFixture>() is {} prepared)
        {
            var history=await session.Services.GetRequiredService<EsDailySourceReadStore>()
                .HistorySnapshotAsync(new(invocation.Run.Id.Value,"RawWithInitialBarCalibration.v1"),token)
                ?? throw new InvalidDataException("BACKTEST.HISTORY.FIXTURE_IMPORTED_HISTORY_MISSING");
            var digest=prepared.VerifyImported(history.Definition);
            var guards=history.Definition.Calibrations.OrderBy(x=>x.Guard.ForecastMonth).Select(x=>new {
                x.Guard.ForecastMonth,x.Guard.AtrQ40,x.Guard.EfficiencyQ40,x.Guard.VwapQ80,x.Guard.RthReturnQ80,x.Guard.DownsideQ60,
                x.Guard.HistoryStart,x.Guard.HistoryWaves,x.Guard.Signal15Samples,x.Guard.MaximumEvidenceNs}).ToArray();
            if(guards.Length==0)throw new InvalidDataException("BACKTEST.HISTORY.FRESH_CALIBRATION_MISSING");
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"history-reuse.json"),new {Version=1,
                RunId=invocation.Run.Id.Value,invocation.Run.Generation,HistoryScope=history.Definition.Id.ScopeId,
                Prepared=prepared.Usage,ImportedFeaturesSha256=digest,
                GuardValuesSha256=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(guards))),Guards=guards,
                FreshCalibrationIds=history.Definition.Calibrations.Select(x=>x.Id).ToArray(),
                FreshCompletionEventIds=history.Definition.Sessions.Select(x=>x.CompletionEventId).ToArray()},token);
            if(SingleActorQualification)
            {
                var checkpoint=session.EmulatorStore.Load() ?? throw new InvalidDataException("BACKTEST.HISTORY.FRESH_LEDGER_MISSING");
                var book=await session.Services.GetRequiredService<IDbContextFactory>().PortfolioDb.ReadBookAsync(PortfolioId,token);
                if(book is not null || checkpoint.Cash!=InitialCapitalUsd || checkpoint.Orders.Length!=0 || checkpoint.Positions.Length!=0 ||
                    checkpoint.SubmissionIdentities is {Length:>0})
                    throw new InvalidDataException("BACKTEST.HISTORY.TRADING_STATE_WAS_REUSED");
                await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"fresh-trading-state.json"),new {Version=1,
                    RunId=invocation.Run.Id.Value,invocation.Run.Generation,InitialCashUsd=checkpoint.Cash,Orders=0,Positions=0,
                    PriorFinancialBook=false,PriorSubmissionIdentities=0,FreshFinancialAuthority=true},token);
            }
        }
        var db = session.Services.GetRequiredService<IDbContextFactory>().ConfigurationDb;
        EsDailyStrategyKind[] kinds = SingleActorQualification
            ? [EsDailyStrategyKind.MorningBull,EsDailyStrategyKind.MorningBear,EsDailyStrategyKind.AfternoonBullFade,EsDailyStrategyKind.AfternoonBearExtension]
            : [EsDailyStrategyKind.MorningBull, EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension];
        var publications = await Task.WhenAll(kinds.Select(async kind =>
            await db.GetStrategyCatalogAsync(EsDailyPolicyIds.ExecutionDeployment(kind), token).ConfigureAwait(false)
                ?? throw new InvalidDataException("BACKTEST.FINANCIAL.EXECUTION_PUBLICATION_MISSING"))).ConfigureAwait(false);
        await ReplayEsFundingPolicyPreflight.ValidateAsync(db, publications, IntradayFuturesMarginPerContractUsd,
            CommissionPerContractSideUsd, session.Clock.GetUtcNow().UtcDateTime, token,SingleActorQualification).ConfigureAwait(false);
        var baseline = preset.FinancialRecipe.Author(InitialCapitalUsd, publications,SingleActorQualification);
        financialInput = new(1, invocation.Run.RequestSha256, FinancialCanonicalHash.Compute(baseline), baseline,
            dataset.ValueDate, InitialCapitalUsd, Operation("opening"), Operation("opening-source"), Operation("qualification"));
        await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory, "resolved-financial-input.json"),
            JsonSerializer.SerializeToUtf8Bytes(financialInput), token).ConfigureAwait(false);
        capital = await session.Services.GetRequiredService<ReplayPortfolioFinancialPreparation>().PrepareAsync(financialInput, token).ConfigureAwait(false);
        if (SingleActorQualification)
            await ReplaySingleActorQualification.PrepareAsync(session,dataset.Contract,Operation,token).ConfigureAwait(false);
        Volatile.Write(ref current, session);
    }
    public async Task ReplayAndReconcileAsync(ReplayApplicationSession session, CancellationToken token)
    {
        if (capital is null || financialInput is null || session.Startup.State != TomasAI.IFM.Domain.Application.Shared.ApplicationLifecycleState.Running
            || session.Barrier.OutstandingCount != 0)
            throw new InvalidOperationException("BACKTEST.WORKER.READINESS_NOT_QUALIFIED");
        if (sourcePreparation is not { IsCompletedSuccessfully: true } || sources is { IsRange: true } && range is null)
            throw new InvalidOperationException("BACKTEST.WORKER.SOURCE_PREFLIGHT_REQUIRED");
        // Qualify the real completion graph before Ready or market admission.
        // Keep this same instance for final capture; do not reconcile early.
        var reconciler = ReplayFinancialReconciliationComposition.Create(session.Services,
            session.Ledger, session.EmulatorStore, session.Clock);
        var subscriptionReconciler = new ReplaySubscriptionReconciliationComposition(session.Services, session.Market,
            new TomasAI.IFM.Application.Backtesting.Reset.BacktestingRunTargets(session.Clock.Identity, invocation.Run.InfrastructureInstance, ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).Invocation.RuntimeStateRoot ?? throw new InvalidDataException("WORKER.V2.STATE_ROOT_REQUIRED")));
        await using var authorityMaintenance = ActivatorUtilities.CreateInstance<ReplayFinancialAuthorityMaintenance>(
            session.Services, session.Clock, session.Barrier,
            session.Services.GetRequiredService<IDbContextFactory>().PortfolioDb, session.Ledger, session.EmulatorStore);
        authorityMaintenance.Start(financialInput, session.Market.BusinessSchedule,
            () => session.Market.Api.GetRuntimeStatus().ActiveValueDate
                ?? TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(session.Clock.GetUtcNow()),
            SingleActorQualification ? session.Services.GetRequiredService<EsDailyPaperOwner>().ActiveGrant
                ?? throw new InvalidOperationException("BACKTEST.EXECUTION.OWNER_NOT_ARMED") : null,
            SingleActorQualification ? session.Services.GetRequiredService<EsDailyPaperOwner>().ReconcileReplayFillsAsync : null);
        var requiredTimerOwners = ReplayAnalyticsComposition.RequiredTimerOwners(preset.CaseData is not null,
            session.Services.GetRequiredService<TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy>())
            .Append(ReplayFinancialAuthorityMaintenance.Owner)
            .Concat(SingleActorQualification ? new[] { "EsDailyExecution.Monitor","EsDailyExecution.Refill","EsDailyExecution.Exposure" } : []).ToArray();
        await session.Market.BusinessSchedule.WaitForOwnersAsync(requiredTimerOwners,
            TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        if(preset.CaseData is {} admittedCase)
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"runtime-capability-admission.json"),
                await ReplayRuntimeCapabilityAdmission.AdmitAsync(session,admittedCase,
                    capabilityProfile??throw new InvalidOperationException("HARNESS.PROFILE.PREFLIGHT_REQUIRED"),capital,
                    invocation.Run.TargetRegistrySha256,dataset.ReferenceData??throw new InvalidOperationException("HARNESS.RUNTIME.REFERENCE_INPUT_REQUIRED"),token).ConfigureAwait(false),token).ConfigureAwait(false);
        var capabilityPath = Path.Combine(invocation.MutableDirectory, "observer-capability.txt");
        await WriteAtomicAsync(capabilityPath, Encoding.UTF8.GetBytes(capability), token).ConfigureAwait(false);
        var boundOrdering=ordering??throw new InvalidOperationException("ORDER.WORKER_PROFILE_REQUIRED");
        boundOrdering.RequireClockOwner("MarketApplication",((IReplayClockBinding)session.Market.ApplicationAdapter).BusinessClock);
        boundOrdering.RequireClockOwner("MarketHost",((IReplayClockBinding)session.Market.HostAdapter).BusinessClock);
        await session.Market.ObserveOrderingClockHandshakeAsync(token);
        var actualOrderingClockProof=boundOrdering.RequireObservedClockProof(["MicrosoftDI.TimeProvider","SimpleInjector.TimeProvider","ActorReplayClockBinding","EmulatorClock","MarketApplication","MarketHost"]);
        var orderingEvidenceSha256=await CaptureOrderingEvidenceAsync(token);
        var readyEvidence = Path.Combine(invocation.MutableDirectory, "readiness-evidence.json");
        var readyHash = await EvidenceAsync(readyEvidence, new { invocation.Run.Id, invocation.Run.Generation,
            Startup = session.Startup, Capital = capital, session.Clock.ClockDomainId, LogicalUtc = session.Clock.GetUtcNow(),
            RequiredLogicalTimerOwners = requiredTimerOwners,
            OrderingProfileSha256=boundOrdering.ProfileAuthoritySha256,OrderingClockProof=actualOrderingClockProof,OrderingEvidenceSha256=orderingEvidenceSha256,
            InactiveServices = ReplayAnalyticsComposition.InactiveServices(preset.CaseData is not null)
        }, token).ConfigureAwait(false);
        using var process = Process.GetCurrentProcess();
        var ready = new BacktestingWorkerReadiness(1, invocation.Run.Id.Value, invocation.Run.Generation,
            invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, StackProcessIdentity.Capture(process),
            "Running", true, true, true, readyEvidence, readyHash, session.ApiBaseUrl, capabilityPath);
        await WriteAtomicAsync(invocation.ReadinessReceiptPath, JsonSerializer.SerializeToUtf8Bytes(ready), token).ConfigureAwait(false);
        commands.MarkReady(readyHash);
        if(startupQualificationOnly)
        {
            var checkpoint=session.EmulatorStore.Load()??throw new InvalidOperationException("HARNESS.STARTUP_QUALIFICATION.DURABLE_LEDGER_REQUIRED");
            if(checkpoint.Orders.Length!=0||checkpoint.Positions.Length!=0||checkpoint.Observations.Length!=0)
                throw new InvalidOperationException("HARNESS.STARTUP_QUALIFICATION.TRADING_STATE_NOT_FRESH");
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"startup-only-qualification.json"),new {
                Version=1,Mode="StartupOnly",invocation.Run.Id,invocation.Run.Generation,ActualStartup=session.Startup,
                ActualCapital=capital,ReadinessEvidenceSha256=readyHash,Orders=checkpoint.Orders.Length,Positions=checkpoint.Positions.Length,
                BrokerObservations=checkpoint.Observations.Length,MarketReplayStarted=false,FullLifecycleStarted=false,
                session.Clock.ClockDomainId,LogicalUtc=session.Clock.GetUtcNow()},token).ConfigureAwait(false);
            return;
        }
        using var observerStop = new CancellationTokenSource();
        var resultSessions = (sources?.Sessions ?? [dataset]).Select(source => new BacktestingResultSession(
            source.ValueDate, source.BusinessStartUtc, source.BusinessExclusiveEndUtc)).ToArray();
        await using var resultsObserver = BacktestingResultsComposition.Create(session.Services, session.Clock,
            invocation, financialInput!, preset.FinancialRecipe, CommissionPerContractSideUsd,
            resultSessions, () => session.Ledger.Snapshot());
        Volatile.Write(ref resultsPublisher, resultsObserver);
        Task observerTask = Task.CompletedTask;
        ReplayStageTimingDescriptor? stageTimingArtifact = null;
        ReplayMeterTimings? meterTimings = null;
        object? meterTimingArtifact = null;
        var stageTimingScope = new ReplayStageTimingScope(invocation.Run.Id.Value,invocation.Run.Generation,
            invocation.Run.RequestSha256,invocation.Run.TargetRegistrySha256,invocation.Input.SourceManifestSha256,invocation.Input.StrategyPresetSha256);
        try
        {
        var resultsTask = Task.Run(() => resultsObserver.RunAsync(observerStop.Token), CancellationToken.None);
        observerTask = resultsTask;
        if (chartsEnabled)
        {
            var reader = BacktestingChartComposition.CreateReader(session.Services, session.Clock, preset.FinancialRecipe,
                invocation.Input.StartDate, () => session.Ledger.Snapshot(),
                currentSession: () => CaptureChartContexts().LastOrDefault(context =>
                    context.ValueDate == session.Market.Api.GetRuntimeStatus().ActiveValueDate));
            charts = new(invocation.Run.Id.Value, invocation.Run.Generation, session.Clock.WorkerGenerationId, CaptureChartContexts,
                reader, Path.Combine(invocation.MutableDirectory, "readonly-charts"));
            charts.BindSupervision(((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).PhysicalSupervision!.Owner);
            observerTask = Task.WhenAll(resultsTask, Task.Run(() => charts.RunAsync(observerStop.Token), CancellationToken.None));
        }
        var operation = await commands.WaitForReplayAsync(token).ConfigureAwait(false);
        session.Market.StageTimings?.Enable();
        meterTimings = new ReplayMeterTimings();
        using var intakeTimings=new ReplayIntakeTimings();
        // Physical diagnostics only. None of these measurements participates in
        // replay scheduling, business decisions, acknowledgements or timeouts.
        var replayWatch = Stopwatch.StartNew();
        var replayCpuStart = process.TotalProcessorTime;
        var replayAllocationStart = GC.GetTotalAllocatedBytes(precise: false);
        ReplaySessionRangeCompletion? sessionRange=null;
        ReplayCompletion replay;
        if(range is null)
            replay=await session.Market.RunAsync(preset.PhysicalStallBudget,preset.SourceReadBudget,token,commands.StopAdmission).ConfigureAwait(false);
        else
        {
            await using var lifecycle=ActivatorUtilities.CreateInstance<ReplayEsSessionApplicationLifecycle>(session.Services,range);
            sessionRange=await ReplayEsSessionRangeRunner.RunAsync(session.Market,range,lifecycle,session.EmulatorStore,
                session.Services.GetRequiredService<IMarketSessionCalendar>(),preset.PhysicalStallBudget,preset.SourceReadBudget,token,commands.StopAdmission).ConfigureAwait(false);
            replay=new(sessionRange.MarketFrames,sessionRange.TimerFrames,sessionRange.EndedAtUtc,sessionRange.Stopped);
        }
        if (SingleActorQualification && !replay.Stopped)
        {
            // The owner retired its flat grant inside the admitted monitor frame; EOF performs read-only verification.
            if (session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence is not { Retired:true })
                throw new InvalidOperationException("BACKTEST.EXECUTION.FLAT_GRANT_NOT_RETIRED");
            await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"single-actor-original-evidence.json"),
                JsonSerializer.SerializeToUtf8Bytes(session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence),token);
            var owner=session.Services.GetRequiredService<EsDailyPaperOwner>();
            await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"lifecycle-entry-original.json"),
                JsonSerializer.SerializeToUtf8Bytes(ReplayLifecycleEvidence.Capture(preset.CaseData!,owner.ReplayEvidence!)),token);
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"execution-monitor-work.json"),new {
                Version=1,RunId=invocation.Run.Id.Value,Generation=invocation.Run.Generation,
                owner.AccountingReconciliations,owner.AccountingUnchangedChecks,
                owner.ExitJournalQueries,owner.ExitJournalSourceRows,owner.ExitJournalFrames,
                FinalReconciliationRequired=true,DurableFinancialPostingChanged=false },token);
        }
        if (session.Market.HasPendingQuoteProjection)throw new InvalidOperationException("BACKTEST.WORKER.QUOTE_PROJECTION_DRAIN_INCOMPLETE");
        if (session.Barrier.OutstandingCount != 0) throw new InvalidOperationException("BACKTEST.WORKER.CAUSAL_DRAIN_INCOMPLETE");
        await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory, "financial-authority-maintenance.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { Owner = ReplayFinancialAuthorityMaintenance.Owner,
                ReplayFinancialAuthorityMaintenance.Interval, authorityMaintenance.Renewals, authorityMaintenance.LastRenewal,
                authorityMaintenance.StandingGrantValidations }), token).ConfigureAwait(false);
        await CaptureOrderingEvidenceAsync(token,final:true);
        var replayWallMilliseconds = replayWatch.Elapsed.TotalMilliseconds;
        var replayCpuMilliseconds = (process.TotalProcessorTime - replayCpuStart).TotalMilliseconds;
        await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"replay-intake-timings.json"),new {
            RunId=invocation.Run.Id.Value,Generation=invocation.Run.Generation,Timings=intakeTimings.StopAndSnapshot() },token);
        var replayManagedAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false) - replayAllocationStart;
        meterTimingArtifact = await ReplayMeterTimingEvidenceWriter.CaptureAsync(meterTimings,
            invocation.MutableDirectory, stageTimingScope, token).ConfigureAwait(false);
        if(session.Market.StageTimings is { } stageTimings)
            stageTimingArtifact = await ReplayStageTimingEvidence.WriteAsync(invocation.MutableDirectory,stageTimingScope,
                session.Clock.GetUtcNow(),stageTimings.Snapshot()).ConfigureAwait(false);
        financial = await reconciler.CaptureAndReconcileAsync(financialInput, requireFlat: !replay.Stopped, token,
            expectedMarginPerContractUsd: IntradayFuturesMarginPerContractUsd,
            expectedCommissionPerContractSideUsd: CommissionPerContractSideUsd,
            expectedFuturesCashPolicy: FuturesCashPolicy).ConfigureAwait(false);
        if (!replay.Stopped && SingleActorQualification && (!financial.Reconciled || financial.EstablishedTrades != 1 || financial.ClosedTrades != 1 ||
            !preset.CaseData!.Lifecycle.Matches(financial.NetPnlUsd,
                session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence?.ExitReason) || financial.StrategyTrades is not { Length:1 } ||
            financial.StrategyTrades[0].Policy != preset.CaseData!.Lifecycle.StrategyPolicy ||
            session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence is not { Retired:true }))
            throw new InvalidDataException("BACKTEST.EXECUTION.AUTHORED_LIFECYCLE_NOT_QUALIFIED:"+preset.QualificationCase);
        var subscriptions = await subscriptionReconciler.CaptureAsync(financial, requireFlat: !replay.Stopped, token).ConfigureAwait(false);
        await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory, "subscription-reconciliation-original.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { invocation.Run.Id, invocation.Run.Generation,
                invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, Evidence = subscriptions }), token).ConfigureAwait(false);
        var requiredProjections = await new ReplayRequiredProjectionReconciliation(
            session.Services.GetRequiredService<IDbContextFactory>().ActorEventSourceDb,
            session.Services.GetRequiredService<IActorSupervisor>().RuntimeContext.CaptureProjectionContractPlan)
            .CaptureAsync(token).ConfigureAwait(false);
        await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory, "required-projection-reconciliation-original.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { invocation.Run.Id, invocation.Run.Generation,
                invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, Evidence = requiredProjections }), token).ConfigureAwait(false);
        PublishFinancialAtCut(session,financial,subscriptions.Summary.Reconciled,requiredProjections.Summary.Reconciled);
        await observerStop.CancelAsync().ConfigureAwait(false);
        try { await observerTask.ConfigureAwait(false); } catch (OperationCanceledException) when (observerStop.IsCancellationRequested) { }
        BacktestingResultsArtifact? resultsArchive = financial.Reconciled
            ? await resultsObserver.FinalizeAsync(financial, token).ConfigureAwait(false)
            : await resultsObserver.RetainQualifiedPrefixAsync(token).ConfigureAwait(false);
        BacktestingChartArchive? chartArchive = charts is null ? null : await charts.CompleteAndArchiveAsync(token).ConfigureAwait(false);
        var evidencePath = Path.Combine(invocation.MutableDirectory, "completion-evidence.json");
        var hash = await EvidenceAsync(evidencePath, new { Replay = replay, SessionRange=sessionRange,
            QuoteProjection = new { Policy=preset.QuoteProjection?.PolicyVersion??"Immediate.v1", Capacity=preset.QuoteProjection?.Capacity??1,
                Remaining=session.Market.HasPendingQuoteProjection, NativeAndInlineBrokerEveryRawRecord=true }, Financial = financial,
            Subscriptions = subscriptions.Summary, RequiredProjections = requiredProjections.Summary,
            Results = new { Availability = resultsArchive is null ? "NoCoverage" : resultsArchive.Qualifier is null ? "Ready" : "Partial", Artifact = resultsArchive,
                Reason = resultsArchive?.Qualifier ?? (resultsArchive is null ? "Actual financial reconciliation is not qualified." : null) }, ChartsEnabled = chartsEnabled, ChartArchive = chartArchive,
            Performance = new { Version = 1, Phase = "ReplayThroughCausalDrain", ReplayWallMilliseconds = replayWallMilliseconds,
                ProcessCpuMilliseconds = replayCpuMilliseconds, ManagedAllocatedBytes = replayManagedAllocatedBytes,
                ThroughReconciliationAndArchiveWallMilliseconds = replayWatch.Elapsed.TotalMilliseconds,
                IncludesConcurrentObserver = chartsEnabled, ExcludesStartupAndWarmup = true, StageTimings = stageTimingArtifact,
                OwnerMeterTimings = meterTimingArtifact },
            HistoricalStrategyRoundTrips = "Inspect actual opening/closing evidence; no empty-run trading qualification is implied." }, token).ConfigureAwait(false);
        var fullyReconciled = financial.Reconciled && subscriptions.Summary.Reconciled && requiredProjections.Summary.Reconciled;
        var completion = new BacktestingWorkerCompletion(1, invocation.Run.Id.Value, invocation.Run.Generation, operation,
            invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256,
            fullyReconciled ? replay.Stopped ? "Stopped" : "Completed" : "Failed", true, true,
            financial.Reconciled, evidencePath, hash, ReplayCompletionDetail.Create(fullyReconciled, financial.Differences, subscriptions.Summary.Differences, requiredProjections.Summary.Differences),
            chartArchive is null ? null : new(chartArchive.Path, chartArchive.Bytes, chartArchive.Sha256, chartArchive.PointCount, chartArchive.Revision), resultsArchive);
        await WriteAtomicAsync(invocation.CompletionReceiptPath, JsonSerializer.SerializeToUtf8Bytes(completion), token).ConfigureAwait(false);
        if (!financial.Reconciled) throw new InvalidDataException("BACKTEST.WORKER.FINANCIAL_RECONCILIATION_FAILED");
        if (!subscriptions.Summary.Reconciled) throw new InvalidDataException("BACKTEST.WORKER.SUBSCRIPTION_RECONCILIATION_FAILED");
        if (!requiredProjections.Summary.Reconciled) throw new InvalidDataException("BACKTEST.WORKER.REQUIRED_PROJECTION_RECONCILIATION_FAILED");
        }
        finally
        {
            if(ordering is not null&&finalOrderingEvidenceSha is null){try{await CaptureOrderingEvidenceAsync(CancellationToken.None,final:true);}catch(Exception ex){Console.Error.WriteLine("ORDER.FINAL_EVIDENCE_CAPTURE_FAILED: "+ex.GetType().Name);}}
            if (financial is null && financialInput is not null) {
                try { var pendingCapture=reconciler.CaptureAndReconcileAsync(financialInput,false,CancellationToken.None,
                    IntradayFuturesMarginPerContractUsd,CommissionPerContractSideUsd,FuturesCashPolicy);
                    ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).TrackOwnedTask(pendingCapture);
                    financial=await pendingCapture.WaitAsync(TimeSpan.FromSeconds(30));
                }
                catch { /* Missing or failed proof remains Incomplete; never infer empty finance. */ }
            }
            if(!financialAtCutPublished&&financial is not null)PublishFinancialAtCut(session,financial);
            if (meterTimings is not null)
            {
                if (meterTimingArtifact is null)
                    meterTimingArtifact = await ReplayMeterTimingEvidenceWriter.CaptureAsync(meterTimings,
                        invocation.MutableDirectory, stageTimingScope, CancellationToken.None).ConfigureAwait(false);
                meterTimings.Dispose();
            }
            if(stageTimingArtifact is null && session.Market.StageTimings is { } failedStageTimings)
                stageTimingArtifact = await ReplayStageTimingEvidence.WriteAsync(invocation.MutableDirectory,stageTimingScope,
                    session.Clock.GetUtcNow(),failedStageTimings.Snapshot()).ConfigureAwait(false);
            await observerStop.CancelAsync().ConfigureAwait(false);
            try { await observerTask.ConfigureAwait(false); } catch (OperationCanceledException) when (observerStop.IsCancellationRequested) { }
        }

        IReadOnlyList<BacktestingChartReadContext> CaptureChartContexts()
        {
            var now = session.Clock.GetUtcNow();
            return (sources?.Sessions ?? [dataset]).Select((source, index) => (source, index))
                .Where(item => item.source.InitialHistoryStartUtc <= now)
                .Select(item => new BacktestingChartReadContext(invocation.Run.Id.Value, invocation.Run.Generation,
                    session.Clock.WorkerGenerationId, item.index == 0 ? session.Clock.WorkerGenerationId : Operation($"session/{item.index + 1}/{item.source.ValueDate:yyyyMMdd}"),
                    item.source.Contract, item.source.ValueDate, now < item.source.BusinessExclusiveEndUtc ? now : item.source.BusinessExclusiveEndUtc)).ToArray();
        }
    }
    static async Task<string> EvidenceAsync(string path, object value, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value); await WriteAtomicAsync(path, bytes, token).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
    void PublishFinancialAtCut(ReplayApplicationSession session,ReplayFinancialReconciliationReport report,bool subscriptionsQualified=false,bool requiredProjectionsQualified=false)
    {
        var checkpoint=session.EmulatorStore.Load()??throw new InvalidDataException("WORKER.V2.ORIGINAL_CHECKPOINT_REQUIRED");
        var unexpected=report.OpenPositions!=0||report.HeldCapacityRows!=0||report.WorkingCapacityRows!=0||report.PositionCapacityRows!=0||checkpoint.Positions.Any(x=>x.SignedQuantity!=0);
        var kernel=(WorkerV2Kernel)WorkerEpochProtocolScope.Current!;
        var proof=new WorkerV2FinancialAtCut(2,invocation.Run.Id.Value,invocation.Run.Generation,kernel.Invocation.SubmittedRequestSha256,kernel.Invocation.ResolvedCaseSha256,
            kernel.LastCut,JsonSerializer.SerializeToElement(report),JsonSerializer.SerializeToElement(checkpoint),report.Reconciled,subscriptionsQualified,requiredProjectionsQualified,
            unexpected,checkpoint.PendingReplayOperations?.Length??0,true);
        var original=JsonSerializer.SerializeToUtf8Bytes(proof);
        var pendingPath=Path.Combine(invocation.MutableDirectory,"financial-pending-original.json");
        string[] originals=[];
        if(checkpoint.PendingReplayOperations is {Length:>0}){WorkerV2Files.WriteImmutableBytes(pendingPath,JsonSerializer.SerializeToUtf8Bytes(checkpoint.PendingReplayOperations));originals=[pendingPath];}
        ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).PublishFinancial(original,proof.Complete,true,originals);
        financialAtCutPublished=true;
    }
    internal static async Task WriteAtomicAsync(string path, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { await file.WriteAsync(bytes, token).ConfigureAwait(false); file.Flush(flushToDisk: true); }
        File.Move(temporary, path, overwrite: false);
    }
}
