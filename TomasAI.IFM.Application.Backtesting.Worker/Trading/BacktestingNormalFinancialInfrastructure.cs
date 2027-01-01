using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Explicit immutable financial setup. No product or qualification-fixture defaults are supplied.</summary>
public sealed record BacktestingNormalFinancialSettings(string Account, decimal InitialCapitalUsd,
    decimal CommissionPerContractSideUsd, TimeSpan MaximumQuoteAge, string FuturesCashPolicy,
    decimal? IntradayFuturesMarginPerContractUsd, int SlippageTicks, TimeSpan? BrokerResponseLatency)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CapitalPolicyVersion {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResearchCostProfileVersion {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? ResearchSessionDate {get;init;}
    public void ValidateResearchCosts(DateOnly? expectedSessionDate = null)
    {
        if (ResearchCostProfileVersion is null && ResearchSessionDate is null) return;
        if (ResearchCostProfileVersion != ResearchIbkrCostProfile.Version || ResearchSessionDate is not {} date ||
            expectedSessionDate is {} expected && expected != date || CapitalPolicyVersion is not null ||
            CommissionPerContractSideUsd != ResearchIbkrCostProfile.FeePerSide(date) || SlippageTicks != 0 ||
            FuturesCashPolicy != FuturesCashAccountingPolicy.IntradayEsVariationMargin)
            throw new InvalidDataException("BACKTEST.FINANCIAL.RESEARCH_IBKR_COST_PROFILE_MISMATCH");
    }
    public EmulatorScenario BindResearchCosts(EmulatorScenario scenario)
    {
        ValidateResearchCosts();
        return ResearchCostProfileVersion is null ? scenario : scenario with {
            ResearchCostProfileVersion=ResearchCostProfileVersion,ResearchSessionDate=ResearchSessionDate,
            ModeledExecutionCostPerContractSideUsd=ResearchIbkrCostProfile.SlippagePerSideUsd };
    }
}

/// <summary>Normal emulator registrations shared by host compositions. Registration performs no ledger load,
/// account reset, grant preparation, service start or submission. Each call requires a fresh Run-owned container.</summary>
public static class BacktestingNormalFinancialInfrastructure
{
    static void ValidateCapitalProfile(BacktestingNormalFinancialSettings settings)
    {
        settings.ValidateResearchCosts();
        if(settings.CapitalPolicyVersion is null)return;
        if(settings.CapitalPolicyVersion!=EmulatorScenario.StoneXPolicyVersion || settings.FuturesCashPolicy!=FuturesCashAccountingPolicy.IntradayEsVariationMargin ||
           settings.CommissionPerContractSideUsd!=2.19m || settings.IntradayFuturesMarginPerContractUsd!=1450m || settings.SlippageTicks!=1)
            throw new InvalidDataException("BACKTEST.FINANCIAL.STONEX_PROFILE_MISMATCH");
    }
    /// <summary>Bind the same explicit cash policy for accounting as for this run's emulator.
    /// Both owner containers must agree before the paper owner can resolve its accounting service.</summary>
    public static void ConfigureCashAccounting(IServiceCollection services, Container container,
        BacktestingNormalFinancialSettings settings)
    {
        ValidateCapitalProfile(settings);
        var policy = new FuturesCashAccountingPolicy(settings.FuturesCashPolicy);
        if (policy.Version is not (FuturesCashAccountingPolicy.LegacyPrincipal or FuturesCashAccountingPolicy.IntradayEsVariationMargin))
            throw new InvalidDataException("BACKTEST.FINANCIAL.UNKNOWN_FUTURES_CASH_POLICY");
        services.RemoveAll<FuturesCashAccountingPolicy>();
        services.AddSingleton(policy);
        container.RegisterInstance(policy);
    }

    public static void Configure(Container container, ReplayTimeProvider clock,
        BacktestingEmulatorClock emulatorClock, BacktestingBrokerObservationContext observations,
        BacktestingNormalFinancialSettings settings, ILogger logger, Action<IEmulatorLedgerStore> observeStore)
    {
        ArgumentNullException.ThrowIfNull(container); ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(emulatorClock); ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(logger); ArgumentNullException.ThrowIfNull(observeStore);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.Account);
        ValidateCapitalProfile(settings);
        var scenario = emulatorClock.CreateScenario(settings.Account, settings.InitialCapitalUsd,
            settings.CommissionPerContractSideUsd, settings.MaximumQuoteAge,
            futuresCashPolicy: settings.FuturesCashPolicy,
            intradayFuturesMarginPerContractUsd: settings.IntradayFuturesMarginPerContractUsd,
            slippageTicks: settings.SlippageTicks, brokerResponseLatency: settings.BrokerResponseLatency) with{CapitalPolicyVersion=settings.CapitalPolicyVersion};
        scenario=settings.BindResearchCosts(scenario);
        container.RegisterInstance(scenario);
        container.RegisterInstance<IEmulatorClock>(emulatorClock);
        container.RegisterSingleton<EmulatorLedger>(() =>
        {
            var store = container.GetInstance<IEmulatorLedgerStore>();
            observeStore(store);
            return new(scenario, emulatorClock, store, observations);
        });
        container.RegisterSingleton<ITradeBroker>(() => new InteractiveBrokersEmulatorTradeBroker(
            container.GetInstance<IFrameworkOrderExecutionBroker>(), container.GetInstance<IFrameworkBrokerAccount>(),
            logger, clock, observations, BrokerQuoteIngressOwner.NativeReplay));
    }
}
