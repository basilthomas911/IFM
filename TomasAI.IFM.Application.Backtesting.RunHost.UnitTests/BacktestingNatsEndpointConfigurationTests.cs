using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingNatsEndpointConfigurationTests
{
    [Fact]
    public void Normal_close_listener_and_maintenance_read_dedicated_routes_even_with_Development_configuration()
    {
        var configuration=new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string,string?>{
            ["Nats:Url"]="nats://localhost:4222",["MarketDataHost:NatsUrl"]="nats://localhost:4222",
            ["JetStreamEndOfDayPurge:Url"]="nats://localhost:4222"});
        BacktestingNatsEndpointConfiguration.Apply(configuration);
        Assert.Equal(BacktestingNatsOptions.DedicatedUrl,configuration["Nats:Url"]);
        Assert.Equal(configuration["Nats:Url"],configuration["MarketDataHost:NatsUrl"]);
        Assert.Equal(configuration["Nats:Url"],configuration["JetStreamEndOfDayPurge:Url"]);
    }

    [Theory][InlineData("Nats:Url")][InlineData("MarketDataHost:NatsUrl")][InlineData("JetStreamEndOfDayPurge:Url")]
    public void Later_foreign_or_missing_override_fails_closed(string key)
    {
        var configuration=new ConfigurationManager();BacktestingNatsEndpointConfiguration.Apply(configuration);
        configuration[key]="nats://localhost:4222";
        Assert.Throws<InvalidOperationException>(()=>BacktestingNatsEndpointConfiguration.Require(configuration));
        configuration[key]=null;
        Assert.Throws<InvalidOperationException>(()=>BacktestingNatsEndpointConfiguration.Require(configuration));
    }
}
