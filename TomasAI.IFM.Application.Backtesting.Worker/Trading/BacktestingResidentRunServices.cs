using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Actual Run-owned capabilities and targets selected by the resident registration.
/// None is a new application service graph or an actor initialization request.</summary>
public sealed record BacktestingResidentRunServices(IParameterAccessPolicy Metadata,
    IEsDailyPreparedDeploymentScope PreparedDeployment, IBacktestingOpeningCapitalAuthority OpeningCapital,
    EmulatorScenario Scenario, BacktestingBrokerObservationContext Observations,
    IEmulatorLedgerStore LedgerStore, DbConnectionScope Storage);
