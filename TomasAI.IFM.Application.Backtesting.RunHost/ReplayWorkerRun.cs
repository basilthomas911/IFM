using System.Diagnostics;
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
    readonly BacktestingWorkerInvocation invocation;
    readonly ReplayApplicationPreset preset;
    readonly ReplayEsDataset dataset;
    readonly ReplayFrozenSessionSource? sources;
    ReplaySessionPlanPreflightReceipt? range;
    public ReplayEsDataset InitialDataset=>dataset;
    public bool SingleActorQualification => ReplaySingleActorQualification.IsSupported(preset.QualificationCase);
    readonly ReplayWorkerCommandChannel commands;
    ReplayPortfolioFinancialInput? financialInput;
    readonly string capability;
    ReplayApplicationSession? current;
    ReplayPortfolioFinancialReadiness? capital;
    ReplayFinancialReconciliationReport? financial;
    BacktestingChartPublisher? charts;
    ReplayResultsPublisher? resultsPublisher;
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
        ReplayWorkerCommandChannel commands)
        :this(invocation,preset,dataset,commands,null){}
    public ReplayWorkerRun(BacktestingWorkerInvocation invocation, ReplayApplicationPreset preset, ReplayFrozenSessionSource sources,
        ReplayWorkerCommandChannel commands):this(invocation,preset,sources.First,commands,sources){}
    ReplayWorkerRun(BacktestingWorkerInvocation invocation, ReplayApplicationPreset preset, ReplayEsDataset dataset,
        ReplayWorkerCommandChannel commands,ReplayFrozenSessionSource? sources)
    {
        this.invocation = invocation; this.preset = preset; this.dataset = dataset; this.commands = commands;
        this.sources=sources;
        if (preset.QualificationCase is not null && !SingleActorQualification)
            throw new InvalidDataException("BACKTEST.EXECUTION.UNKNOWN_QUALIFICATION_CASE");
        if (dataset.ReplayExecutable is null)
            throw new ReplayNoCoverageException("SeparateRustFileReplayProcess");
        preset.QuoteProjection?.Validate();
        if (preset.Version != 1 || preset.CommissionPerContractSideUsd < 0 || preset.MaximumQuoteAge <= TimeSpan.Zero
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
        if (ReplaySingleActorQualification.IsMorningBear(preset.QualificationCase) || ReplaySingleActorQualification.IsAfternoon(preset.QualificationCase))
            ReplaySingleActorQualification.ValidateFunding(InitialCapitalUsd,IntradayFuturesMarginPerContractUsd,
                preset.FinancialRecipe.Limits.MaximumContracts,preset.StopRiskPolicy.PerTradeRiskFraction,
                preset.FinancialRecipe.Limits.MaximumRiskPerTradeUsd);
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
        if (new StackProcessInspector().Inspect(invocation.Controller) != ProcessIdentityStatus.Live)
            throw new InvalidOperationException("BACKTEST.WORKER.CONTROLLER_EXITED");
    }
    public void ConfigureServices(IServiceCollection services, ReplayTimeProvider clock, ReplayCausalBarrier barrier)
    {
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
            new TomasAI.IFM.Application.Backtesting.Reset.BacktestingRunTargets(session.Clock.Identity, invocation.Run.InfrastructureInstance, "E:/IFM/Backtesting"));
        await using var authorityMaintenance = ActivatorUtilities.CreateInstance<ReplayFinancialAuthorityMaintenance>(
            session.Services, session.Clock, session.Barrier,
            session.Services.GetRequiredService<IDbContextFactory>().PortfolioDb, session.Ledger, session.EmulatorStore);
        authorityMaintenance.Start(financialInput, session.Market.BusinessSchedule,
            () => session.Market.Api.GetRuntimeStatus().ActiveValueDate
                ?? TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(session.Clock.GetUtcNow()),
            SingleActorQualification ? session.Services.GetRequiredService<EsDailyPaperOwner>().ActiveGrant
                ?? throw new InvalidOperationException("BACKTEST.EXECUTION.OWNER_NOT_ARMED") : null,
            SingleActorQualification ? session.Services.GetRequiredService<EsDailyPaperOwner>().ReconcileReplayFillsAsync : null);
        var requiredTimerOwners = ApplicationAnalyticsScope.RequiredLogicalTimerOwners
            .Append(ReplayFinancialAuthorityMaintenance.Owner)
            .Concat(SingleActorQualification ? new[] { "EsDailyExecution.Monitor","EsDailyExecution.Refill","EsDailyExecution.Exposure" } : []).ToArray();
        using var vxRecording=preset.VxMarketHistory is {} vxFile ? ReplayVxMarketHistory.Start(session,vxFile,dataset.ValueDate,dataset.Contract) : null;
        await session.Market.BusinessSchedule.WaitForOwnersAsync(requiredTimerOwners,
            TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        var capabilityPath = Path.Combine(invocation.MutableDirectory, "observer-capability.txt");
        await WriteAtomicAsync(capabilityPath, Encoding.UTF8.GetBytes(capability), token).ConfigureAwait(false);
        var readyEvidence = Path.Combine(invocation.MutableDirectory, "readiness-evidence.json");
        var readyHash = await EvidenceAsync(readyEvidence, new { invocation.Run.Id, invocation.Run.Generation,
            Startup = session.Startup, Capital = capital, session.Clock.ClockDomainId, LogicalUtc = session.Clock.GetUtcNow(),
            RequiredLogicalTimerOwners = requiredTimerOwners,
            InactiveServices = ApplicationAnalyticsScope.InactiveServices.ToDictionary(pair => pair.Key.Name, pair => pair.Value)
        }, token).ConfigureAwait(false);
        using var process = Process.GetCurrentProcess();
        var ready = new BacktestingWorkerReadiness(1, invocation.Run.Id.Value, invocation.Run.Generation,
            invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, StackProcessIdentity.Capture(process),
            "Running", true, true, true, readyEvidence, readyHash, session.ApiBaseUrl, capabilityPath);
        commands.MarkReady();
        await WriteAtomicAsync(invocation.ReadinessReceiptPath, JsonSerializer.SerializeToUtf8Bytes(ready), token).ConfigureAwait(false);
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
                    context.ValueDate == session.Market.Api.GetRuntimeStatus().ActiveValueDate),
                vxHistory:preset.VxMarketHistory is {} chartVxFile ? ReplayVxMarketHistory.Load(chartVxFile,dataset.ValueDate) : null);
            charts = new(invocation.Run.Id.Value, invocation.Run.Generation, session.Clock.WorkerGenerationId, CaptureChartContexts,
                reader, Path.Combine(invocation.MutableDirectory, "readonly-charts"));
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
        if (SingleActorQualification)
        {
            if (replay.Stopped) throw new InvalidOperationException("BACKTEST.EXECUTION.INCOMPLETE_QUALIFICATION");
            var uiProof=await ReplayHappyWorkflowQualification.VerifyAsync(session.Services.GetRequiredService<IDbContextFactory>().TradeDb,
                new(PortfolioId,FundId,"Future"),dataset.Contract,dataset.ValueDate,
                DateTime.SpecifyKind(dataset.ValueDate.ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc),
                session.Clock.GetUtcNow().UtcDateTime,token);
            await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"workflow-ui-proof.json"),JsonSerializer.SerializeToUtf8Bytes(uiProof),token);
            // The owner retired its flat grant inside the admitted monitor frame; EOF performs read-only verification.
            if (session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence is not { Retired:true })
                throw new InvalidOperationException("BACKTEST.EXECUTION.FLAT_GRANT_NOT_RETIRED");
            await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"single-actor-original-evidence.json"),
                JsonSerializer.SerializeToUtf8Bytes(session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence),token);
            var owner=session.Services.GetRequiredService<EsDailyPaperOwner>();
            if (ReplaySingleActorQualification.IsMorningBear(preset.QualificationCase))
                await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"morning-bear-entry-original.json"),
                    JsonSerializer.SerializeToUtf8Bytes(ReplayMorningBearQualification.Capture(owner.ReplayEvidence!)),token);
            if (ReplaySingleActorQualification.IsAfternoon(preset.QualificationCase))
                await WriteAtomicAsync(Path.Combine(invocation.MutableDirectory,"afternoon-entry-original.json"),
                    JsonSerializer.SerializeToUtf8Bytes(ReplayAfternoonQualification.Capture(preset.QualificationCase!,owner.ReplayEvidence!)),token);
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
        if (SingleActorQualification && (!financial.Reconciled || financial.EstablishedTrades != 1 || financial.ClosedTrades != 1 ||
            !ReplaySingleActorQualification.MatchesOutcome(preset.QualificationCase,financial.NetPnlUsd,
                session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence?.ExitReason) || financial.StrategyTrades is not { Length:1 } ||
            financial.StrategyTrades[0].Policy != ReplaySingleActorQualification.ExpectedPolicy(preset.QualificationCase) ||
            session.Services.GetRequiredService<EsDailyPaperOwner>().ReplayEvidence is not { Retired:true }))
            throw new InvalidDataException("BACKTEST.EXECUTION.NAMED_LIFECYCLE_NOT_QUALIFIED:"+preset.QualificationCase);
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
        await observerStop.CancelAsync().ConfigureAwait(false);
        try { await observerTask.ConfigureAwait(false); } catch (OperationCanceledException) when (observerStop.IsCancellationRequested) { }
        BacktestingResultsArtifact? resultsArchive = financial.Reconciled
            ? await resultsObserver.FinalizeAsync(financial, token).ConfigureAwait(false)
            : await resultsObserver.RetainQualifiedPrefixAsync(token).ConfigureAwait(false);
        BacktestingChartArchive? chartArchive = charts is null ? null : await charts.CompleteAndArchiveAsync(token).ConfigureAwait(false);
        if(SingleActorQualification && preset.VxMarketHistory is not null)
        {
            var hotCache=session.Services.GetRequiredService<SimpleInjector.Container>()
                .GetInstance<TomasAI.IFM.Application.MarketData.MarketOutlook.IMarketOutlookHotCache>();
            var hasOutlook=hotCache.TryGetCurrent(new(dataset.Contract,dataset.ValueDate),out var outlook);
            var notices=session.Services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.HostedServices.MarketOutlookConsolePublisher>().ReadRecentNotices();
            var now=session.Clock.GetUtcNow();
            if(!hasOutlook || outlook.ContractId!=dataset.Contract || outlook.ValueDate!=dataset.ValueDate ||
                outlook.MarketDataAsOfUtc>now.UtcDateTime || outlook.UpdatedAtUtc>now.UtcDateTime ||
                outlook.VixFuturesPrice is not >0 || outlook.FuturesEodData.ClosePrice<=0 || notices.Length<2 || chartArchive is null)
                throw new InvalidDataException("BACKTEST.HAPPY.UI_DISPLAY_NOT_QUALIFIED");
            await EvidenceAsync(Path.Combine(invocation.MutableDirectory,"ui-display-proof.json"),new {
                Version=1,Passed=true,Contract=dataset.Contract,ValueDate=dataset.ValueDate,LogicalUtc=now,
                Outlook=BacktestingMarketOutlookWire.Serialize(outlook),ConsoleNotices=notices,
                VxEvidence=preset.VxMarketHistory,ChartArchive=chartArchive,
                NativePresentation="Shared Development Market Outlook, ES/VX chart and appended Status Console components" },token);
        }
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
    internal static async Task WriteAtomicAsync(string path, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { await file.WriteAsync(bytes, token).ConfigureAwait(false); file.Flush(flushToDisk: true); }
        File.Move(temporary, path, overwrite: false);
    }
}
