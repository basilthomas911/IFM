using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using TomasAI.IFM.Framework.Telemetry.Metrics;
using Xunit;

namespace TomasAI.IFM.Framework.Telemetry.UnitTests;

public sealed class StrategyTracingRegistrationTests
{
    sealed class Capture(ConcurrentQueue<string> names) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        { foreach(var span in batch) names.Enqueue(span.Source.Name); return ExportResult.Success; }
    }
    [Fact]
    public void Enabled_application_otel_pipeline_exports_all_strategy_component_sources()
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Telemetry:Metrics:Enabled"]="true",["Telemetry:Traces:Enabled"]="true",
            ["Telemetry:Metrics:OtlpEndpoint"]="http://127.0.0.1:9",["Telemetry:Metrics:OtlpProtocol"]="grpc"
        }).Build();
        var captured=new ConcurrentQueue<string>();var services=new ServiceCollection();services.AddLogging();
        services.AddIfmMetrics(configuration,"IFM.Trace.Registration.Test");
        services.AddOpenTelemetry().WithTracing(builder=>builder.AddProcessor(new SimpleActivityExportProcessor(new Capture(captured))));
        using var provider=services.BuildServiceProvider();var tracing=provider.GetRequiredService<TracerProvider>();
        foreach(var name in new[]{"Npgsql","TomasAI.IFM.Storage.Postgres","TomasAI.IFM.Serialization","TomasAI.IFM.Nats.Transport","TomasAI.IFM.EsDaily.Intake"})
        {
            using var source=new ActivitySource(name);using(var span=source.StartActivity("registration-probe"))Assert.NotNull(span);
            Assert.Contains(name,captured);
        }
    }
}
