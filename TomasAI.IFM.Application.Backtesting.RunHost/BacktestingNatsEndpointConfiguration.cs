using TomasAI.IFM.Application.Backtesting.Messaging;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Direct configuration readers, including ordinary Market Close,
/// must use the same isolated server as the injected actor transports.</summary>
public static class BacktestingNatsEndpointConfiguration
{
    static readonly string[] Keys = ["Nats:Url", "MarketDataHost:NatsUrl", "JetStreamEndOfDayPurge:Url"];
    public static void Apply(IConfigurationManager configuration)
    {
        configuration.AddInMemoryCollection(Keys.Select(key => new KeyValuePair<string,string?>(key,
            TomasAI.IFM.Application.Backtesting.Messaging.BacktestingNatsOptions.DedicatedUrl)));
        Require(configuration);
    }
    public static void Require(IConfiguration configuration)
    {
        foreach(var key in Keys)
            if(!string.Equals(configuration[key],BacktestingNatsOptions.DedicatedUrl,StringComparison.Ordinal))
                throw new InvalidOperationException("BACKTEST.NATS.CONFIGURATION_ENDPOINT_FENCED:"+key);
    }
}
