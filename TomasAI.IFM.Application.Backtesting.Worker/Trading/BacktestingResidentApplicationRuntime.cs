using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Application-lifetime ports with explicitly registered original Run capabilities.
/// It owns no broker credentials, database creation, actor reset or financial-completion claim.</summary>
public sealed partial class BacktestingResidentApplicationRuntime : IDbConnectionScopeAccessor
{
    readonly object sync = new();
    readonly ConditionalWeakTable<ResidentReplayRunContext, Binding> runs = new();
    int installed;
    public BacktestingResidentApplicationRuntime(ResidentReplayRunRouter router)
    {
        Router = router ?? throw new ArgumentNullException(nameof(router)); Clock = new(router);
        Scheduler = new(router, Clock); ClockBinding = new(Clock); FinancialAccessor = new(router);
    }
    public ResidentReplayRunRouter Router { get; }
    public ResidentReplayTimeProvider Clock { get; }
    public ResidentReplayBusinessScheduler Scheduler { get; }
    public ResidentReplayClockBinding ClockBinding { get; }
    public BacktestingResidentFinancialRunAccessor FinancialAccessor { get; }

    /// <summary>Bind passive capabilities once before resolving this Run's scoped services.
    /// Dispose the returned lease only after the original material/audit consumers have joined.</summary>
    public IDisposable BindRun(ResidentReplayRunContext context, BacktestingResidentRunServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(services.Metadata); ArgumentNullException.ThrowIfNull(services.PreparedDeployment);
        ArgumentNullException.ThrowIfNull(services.OpeningCapital); ArgumentNullException.ThrowIfNull(services.Scenario);
        ArgumentNullException.ThrowIfNull(services.Observations); ArgumentNullException.ThrowIfNull(services.LedgerStore);
        ArgumentNullException.ThrowIfNull(services.Storage);
        using (Router.EnterRun(context))
        {
            var financial = FinancialAccessor.RequireCurrent();
            if (services.Storage.RunId != context.RunId || services.Scenario.AccountAlias != financial.Paper.Broker.AccountAlias ||
                services.Scenario.IsolationScope != context.Clock.ClockDomainId)
                throw new InvalidDataException("BACKTEST.RESIDENT.RUN_SERVICE_OWNER_MISMATCH");
            services.Storage.RequireActive();
            services.Observations.VerifyOwner(financial.Emulator.Clock, services.Scenario.AccountAlias);
            lock (sync)
            {
                if (runs.TryGetValue(context, out _)) throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_SERVICES_BIND_IS_ONE_SHOT");
                var binding = new Binding(this, services); runs.Add(context, binding); return binding;
            }
        }
    }

    public BacktestingResidentRunServices RequireCurrentServices()
    {
        var context = Router.RequireCurrent();
        lock (sync)
        {
            if (!runs.TryGetValue(context, out var entry) || entry.Services is not { } services)
                throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_SERVICES_NOT_BOUND_OR_RELEASED");
            return services;
        }
    }
    DbConnectionScope IDbConnectionScopeAccessor.RequireCurrent() => RequireCurrentServices().Storage;

    sealed class Binding(BacktestingResidentApplicationRuntime owner, BacktestingResidentRunServices services) : IDisposable
    {
        internal BacktestingResidentRunServices? Services = services;
        public void Dispose() { lock (owner.sync) Services = null; }
    }

    sealed class MetadataPort(BacktestingResidentApplicationRuntime owner) : IParameterAccessPolicy
    {
        public void Demand(ParameterCapability capability) => owner.RequireCurrentServices().Metadata.Demand(capability);
    }
    sealed class PreparedPort(BacktestingResidentApplicationRuntime owner) : IEsDailyPreparedDeploymentScope, IEsDailyPreparedExecutionPublicationScope
    {
        public void RequireCurrent(EsDailyDeploymentRequest request) => owner.RequireCurrentServices().PreparedDeployment.RequireCurrent(request);
        public void RequireExecutionPublication(EsDailyDeploymentDefinition deployment, EsDailyPortfolioParameterSet profile)
        {
            if (owner.RequireCurrentServices().PreparedDeployment is not IEsDailyPreparedExecutionPublicationScope selected)
                throw new UnauthorizedAccessException("BACKTEST.RESIDENT.EXACT_EXECUTION_PUBLICATION_SCOPE_REQUIRED");
            selected.RequireExecutionPublication(deployment, profile);
        }
    }
    sealed class OpeningPort(BacktestingResidentApplicationRuntime owner) : IBacktestingOpeningCapitalAuthority
    {
        public Guid OpeningOperationId => owner.RequireCurrentServices().OpeningCapital.OpeningOperationId;
        public bool Allows(IFinancialRequest request, FinancialBookConfiguration book, LedgerPostingRequest posting)
            => owner.RequireCurrentServices().OpeningCapital.Allows(request, book, posting);
        public bool AllowsQualification(ConfigureLedgerCommand request, FinancialBookConfiguration book, LedgerPostingCompletedEvent opening)
            => owner.RequireCurrentServices().OpeningCapital.AllowsQualification(request, book, opening);
    }
}
