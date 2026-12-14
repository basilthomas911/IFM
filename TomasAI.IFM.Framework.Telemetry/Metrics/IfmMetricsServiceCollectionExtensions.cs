using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace TomasAI.IFM.Framework.Telemetry.Metrics;

/// <summary>Registers the process-wide IFM metrics pipeline and OTLP exporter.</summary>
public static class IfmMetricsServiceCollectionExtensions
{
    const string ActorMeterName = "TomasAI.IFM.Shared.EventModelActor";
    const string NatsMeterName = "TomasAI.IFM.Framework.Messaging.Nats";
    const string EventProjectorMeterName = "TomasAI.IFM.Application.EventProjector";
    const string FmpProviderMeterName = "TomasAI.IFM.Framework.MarketData.FMP";
    const string FmpImportMeterName = "TomasAI.IFM.Application.MarketData.FMP";
    const string MarketConditionInstrumentationName = "TomasAI.IFM.Domain.Trade.MarketCondition";
    const string PortfolioInstrumentationName = "TomasAI.IFM.Domain.Portfolio";
    const string PortfolioFinancialInstrumentationName = "TomasAI.IFM.PortfolioFinancial";

    extension(IServiceCollection services)
    {
        /// <summary>
        /// Adds IFM, .NET runtime, ASP.NET Core, Kestrel, and HTTP client metrics when
        /// <c>Telemetry:Metrics:Enabled</c> is true.
        /// </summary>
        public IServiceCollection AddIfmMetrics(
            IConfiguration configuration,
            string defaultServiceName)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentException.ThrowIfNullOrWhiteSpace(defaultServiceName);

            var section = configuration.GetSection("Telemetry:Metrics");
            if (!section.GetValue("Enabled", false))
                return services;

            var serviceName = section.GetValue<string>("ServiceName");
            if (string.IsNullOrWhiteSpace(serviceName))
                serviceName = defaultServiceName;

            var endpointText = section.GetValue<string>("OtlpEndpoint");
            var protocolText = section.GetValue<string>("OtlpProtocol");

            var telemetry = services
                .AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(serviceName, serviceInstanceId: ProcessGcRunIdentity.InstanceId)
                    .AddAttributes([new KeyValuePair<string, object>("process.pid", Environment.ProcessId),
                        new("process.start_time", ProcessGcRunIdentity.StartedUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture))]))
                .WithMetrics(metrics =>
                {
                    AddMeters(metrics).AddIfmBoundedMetricViews()
        .AddOtlpExporter(options => ConfigureExporter(options, endpointText, protocolText));
                });

            if (configuration.GetValue("Telemetry:Traces:Enabled", false))
                telemetry.WithTracing(tracing =>
                {
                    tracing.AddSource("TomasAI.IFM.OptionFeed").AddSource("TomasAI.IFM.ActorTracing").AddSource("TomasAI.IFM.StrategyWorkflow")
                        .AddSource("TomasAI.IFM.Trade.Persistence").AddSource(MarketConditionInstrumentationName)
                        .AddSource(PortfolioInstrumentationName)
                        .AddSource(PortfolioFinancialInstrumentationName)
                        .AddSource("Npgsql")
                        .AddSource("TomasAI.IFM.Storage.Postgres")
                        .AddSource("TomasAI.IFM.Serialization")
                        .AddSource("TomasAI.IFM.Nats.Transport")
                        .AddSource("TomasAI.IFM.EsDaily.Intake")
        .AddOtlpExporter(options => ConfigureExporter(options, endpointText, protocolText));
                });

            return services;
        }
    }
    /// <summary>Right-sizes only instruments with a statically bounded set of dimensions.
    /// Business/actor instruments keep their existing cardinality and all tag keys.</summary>
    public static MeterProviderBuilder AddIfmBoundedMetricViews(this MeterProviderBuilder metrics)
        => metrics.AddView(instrument => instrument.Meter.Name == ProcessGcStatisticsRecorder.MeterName
            || instrument.Meter.Name == "System.Runtime" && instrument.Name.StartsWith("dotnet.gc.", StringComparison.Ordinal)
            ? new MetricStreamConfiguration { CardinalityLimit = 32 } : null);
    static MeterProviderBuilder AddMeters(MeterProviderBuilder metrics)
        => metrics
                    .AddMeter("TomasAI.IFM.MarketData.Eod")
                    .AddMeter("TomasAI.IFM.OptionChainCache")
                .AddMeter("TomasAI.IFM.Logging")
                .AddMeter("TomasAI.IFM.Logging.Console")
                .AddMeter("TomasAI.IFM.ActorLogging")
                .AddMeter("TomasAI.IFM.ResidentActors")
                .AddMeter("TomasAI.IFM.SupervisorHistory")
                .AddMeter("TomasAI.IFM.Startup.InFlight")
                .AddMeter("TomasAI.IFM.IndicatorStartup")
                .AddMeter("TomasAI.IFM.ScheduledTasks")
                    .AddMeter(ActorMeterName)
                    .AddMeter(NatsMeterName)
                    .AddMeter(EventProjectorMeterName)
                    .AddMeter(FmpProviderMeterName)
                    .AddMeter(FmpImportMeterName)
                    .AddMeter(MarketConditionInstrumentationName)
                    .AddMeter(PortfolioInstrumentationName)
                    .AddMeter(PortfolioFinancialInstrumentationName)
                    .AddMeter("TomasAI.IFM.Storage.Postgres")
                    .AddMeter("TomasAI.IFM.RiskManagement")
                    .AddMeter("TomasAI.IFM.Strategy.Decisions")
                    .AddMeter(ProcessGcStatisticsRecorder.MeterName)
                    .AddMeter("System.Runtime")
                    .AddMeter("Microsoft.AspNetCore.Hosting")
                    .AddMeter("Microsoft.AspNetCore.Server.Kestrel")
                    .AddMeter("System.Net.Http")
                    .AddMeter("System.Net.NameResolution");

    static void ConfigureExporter(OtlpExporterOptions options, string? endpointText, string? protocolText)
    {
        if (!string.IsNullOrWhiteSpace(endpointText))
        {
            if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint))
                throw new InvalidOperationException($"Telemetry:Metrics:OtlpEndpoint '{endpointText}' is not an absolute URI.");
            options.Endpoint = endpoint;
        }
        options.Protocol = string.Equals(protocolText, "http/protobuf", StringComparison.OrdinalIgnoreCase)
            ? OtlpExportProtocol.HttpProtobuf : OtlpExportProtocol.Grpc;
    }
}
