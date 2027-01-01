using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingResidentApplicationRuntime
{
    /// <summary>A per-Run provider chooses concrete mutable owners without a DI graph or IDisposable tracking leak.
    /// Normal application services still come from the existing resident provider.</summary>
    public IServiceProvider CreateRunServiceProvider(ResidentReplayRunContext context, IServiceProvider applicationServices)
    {
        ArgumentNullException.ThrowIfNull(applicationServices);
        using (Router.EnterRun(context)) _ = FinancialAccessor.RequireCurrent();
        return new RunProvider(this, context, applicationServices);
    }
    public object? ResolveRunService(Type type)
    {
        var context = Router.RequireCurrent(); var state = FinancialAccessor.RequireCurrent();
        if (type == typeof(TimeProvider) || type == typeof(ReplayTimeProvider)) return context.Clock;
        if (type == typeof(ReplayBusinessScheduler)) return state.Scheduler;
        if (type == typeof(EsDailyReplayExecutionBinding)) return state.Paper.Replay;
        if (type == typeof(ITradeBroker)) return state.Paper.Broker;
        if (type == typeof(IntrinsicTimeStrategyWorkflowOptions)) return state.Paper.Workflow;
        if (type == typeof(EmulatorLedger)) return state.Emulator.Ledger;
        if (type == typeof(BacktestingEmulatorClock) || type == typeof(IEmulatorClock)) return state.Emulator.Clock;
        if (type == typeof(EmulatorScenario)) return RequireCurrentServices().Scenario;
        if (type == typeof(BacktestingBrokerObservationContext)) return RequireCurrentServices().Observations;
        if (type == typeof(IEmulatorLedgerStore)) return RequireCurrentServices().LedgerStore;
        return null;
    }
    sealed class RunProvider(BacktestingResidentApplicationRuntime owner, ResidentReplayRunContext context,
        IServiceProvider application) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            using var scope = owner.Router.EnterRun(context);
            return owner.ResolveRunService(serviceType) ?? application.GetService(serviceType);
        }
    }
}
