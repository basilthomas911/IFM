using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;
using TomasAI.IFM.Application.Api.Server.Core.MarketData.InstrumentDefinitions;
using TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class EsOnlyMaintenanceAdmissionTests
{
    [Fact]
    public void Effective_configuration_records_selected_workload()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["TradingWorkload:Profile"]="EsOnly.v1"
        }).Build();
        Assert.Equal("EsOnly.v1",SessionCaptureConfiguration.Export(config).Settings["TradingWorkload:Profile"]);
    }

    [Theory]
    [InlineData("--repair-es-option-premium-only")]
    [InlineData("--publish-oct1-option-pricing-reference-only")]
    [InlineData("--publish-option-pricing-reference-only")]
    [InlineData("--REPAIR-ES-OPTION-PREMIUM-ONLY")]
    public async Task Option_maintenance_is_rejected_before_database_or_provider_setup(string flag)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName="Development",Args=[] });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["TradingWorkload:Profile"]="EsOnly.v1",
            ["Storage:PostgresConnection"]="invalid-no-database-access-permitted",
            ["MarketDataHost:NatsUrl"]="invalid-no-provider-access-permitted"
        });
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>ApiServerModes.RunBeforeBuildAsync(builder,[flag]));
        Assert.StartsWith("WORKLOAD.DISABLED:",error.Message);
    }

    [Fact]
    public async Task Broad_definition_maintenance_is_skipped_before_transport_creation()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["TradingWorkload:Profile"]="EsOnly.v1",
            ["MarketDataHost:NatsUrl"]="invalid-no-transport-access-permitted"
        }).Build();
        await InstrumentDefinitionMaintenance.RunAsync(config,CancellationToken.None);
    }
}
