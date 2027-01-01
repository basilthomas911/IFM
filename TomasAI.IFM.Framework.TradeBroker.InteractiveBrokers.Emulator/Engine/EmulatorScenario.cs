using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Conservative synthetic execution settings; no broker-equivalent margin is implied.</summary>
public sealed record EmulatorScenario(
    string AccountAlias,
    string Currency,
    decimal StartingCash,
    decimal PerLegCommission,
    TimeSpan MaximumQuoteAge,
    int MaximumStrategyUnitsPerFill = int.MaxValue,
    EmulatorFaultProfile? Faults = null,
    string IsolationScope = "isolated-test",
    bool RequirePublishedMarketQuotes = false,
    string FuturesCashPolicy = EmulatorFuturesCashPolicies.LegacyPrincipal,
    decimal? IntradayFuturesMarginPerContractUsd = null,
    int ReplaySlippageTicks = 0, TimeSpan? ReplayBrokerResponseLatency = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CapitalPolicyVersion {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResearchCostProfileVersion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? ResearchSessionDate { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ModeledExecutionCostPerContractSideUsd { get; init; }
    public const string StoneXPolicyVersion="StoneX.Capped15.Buffered.v1";
    public static EmulatorScenario StoneXPaper(string account,decimal cash,string scope,bool requirePublishedQuotes=true)=>
        new(account,"USD",cash,2.19m,TimeSpan.FromSeconds(2),IsolationScope:scope,RequirePublishedMarketQuotes:requirePublishedQuotes,
            FuturesCashPolicy:EmulatorFuturesCashPolicies.IntradayEsVariationMargin,IntradayFuturesMarginPerContractUsd:1450m,ReplaySlippageTicks:1){CapitalPolicyVersion=StoneXPolicyVersion};
    public static EmulatorScenario Development(string accountAlias) => new(accountAlias, "USD", 1_000_000m, 0.65m, TimeSpan.FromSeconds(2));
}

public static class EmulatorFuturesCashPolicies
{
    public const string LegacyPrincipal = "LegacyPrincipal.v1";
    public const string IntradayEsVariationMargin = "IntradayEsVariationMargin.v1";
}
