using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace TomasAI.IFM.IntegrationTesting;

/// <summary>
/// Starts the application through its normal entry point on a real Kestrel listener
/// bound to an operating-system-assigned loopback port.
/// </summary>
/// <typeparam name="TEntryPoint">The application entry-point type.</typeparam>
public class KestrelWebApplicationFactory<TEntryPoint> : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    const string ActorRuntimeStartupSignalTypeName =
        "TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.IActorRuntimeStartupSignal";

    static readonly Lazy<KestrelWebApplicationFactory<TEntryPoint>> Shared =
        new(() => new KestrelWebApplicationFactory<TEntryPoint>(useOwnHost: true));

    static Action<IServiceCollection>? configureSharedServices;
    static Func<IServiceProvider, Task>? stopHost;

    readonly Action<IWebHostBuilder>? configureWebHost;
    readonly bool useOwnHost;
    readonly string stateRoot = Path.Combine(AppContext.BaseDirectory, "qualification", "hosts", Guid.NewGuid().ToString("N"));
    IServiceProvider? readyServices;
    IServiceProvider? startedServices;
    readonly object disposalGate = new();
    Task? disposal;

    /// <summary>Creates a production-shaped integration host on an isolated port.</summary>
    public KestrelWebApplicationFactory()
        : this(useOwnHost: false)
    {
    }

    KestrelWebApplicationFactory(bool useOwnHost)
    {
        this.useOwnHost = useOwnHost;
        UseKestrel(0);
    }

    KestrelWebApplicationFactory(Action<IWebHostBuilder> configureWebHost)
        : this(useOwnHost: true)
    {
        this.configureWebHost = configureWebHost;
    }

    /// <summary>
    /// Gets application services after the domain actor runtime has finished starting.
    /// </summary>
    public new IServiceProvider Services
    {
        get
        {
            if (!useOwnHost)
                return Shared.Value.Services;

            if (readyServices is not null)
                return readyServices;

            var services = startedServices = base.Services;
            // The runtime startup signal lives in Api.Server.Core after the host split.
            // Resolve it from loaded service assemblies rather than only the executable.
            var startupSignalType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(ActorRuntimeStartupSignalTypeName))
                .FirstOrDefault(type => type is not null);
            if (startupSignalType is null)
                return readyServices = services;

            var startupSignal = services.GetService(startupSignalType);
            var waitAsync = startupSignalType.GetMethod("WaitAsync", [typeof(CancellationToken)]);
            if (startupSignal is null || waitAsync is null)
                return readyServices = services;

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var readiness = (Task?)waitAsync.Invoke(startupSignal, [timeout.Token]);
            readiness?.GetAwaiter().GetResult();

            return readyServices = services;
        }
    }
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1000",Justification="The assembly-shared integration host is scoped by its generic entry point type.")]

    /// <summary>Gets the ready shared host, if started, without creating a host during cleanup.</summary>
    public static IServiceProvider? StartedSharedServices
        => Shared.IsValueCreated ? Shared.Value.readyServices : null;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1000",Justification="The assembly-shared integration host is scoped by its generic entry point type.")]

    /// <summary>Starts the assembly-shared host and waits for the actor runtime to become ready.</summary>
    /// <returns>The ready shared host service provider.</returns>
    public static IServiceProvider StartShared()
        => Shared.Value.Services;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1000",Justification="The assembly-shared integration host is scoped by its generic entry point type.")]

    /// <summary>Configures services on the assembly-shared host before it is created.</summary>
    /// <param name="configuration">The service configuration to apply.</param>
    public static void ConfigureSharedServices(Action<IServiceCollection> configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Shared.IsValueCreated)
            throw new InvalidOperationException("The shared integration host has already been created.");
        configureSharedServices += configuration;
    }

    /// <summary>Configures the lifecycle handoff to await before disposing host dependencies.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "Host lifecycle configuration is scoped by its generic entry point type.")]
    public static void ConfigureHostShutdown(Func<IServiceProvider, Task> shutdown)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        stopHost = shutdown;
    }

    /// <summary>Finishes application-owned actor cleanup before Microsoft DI disposes its dependencies.</summary>
    public override ValueTask DisposeAsync()
    {
        lock (disposalGate)
            return new ValueTask(disposal ??= DisposeHostAsync());
    }

    async Task DisposeHostAsync()
    {
        try
        {
            if (useOwnHost && startedServices is not null && stopHost is not null)
                await stopHost(startedServices).ConfigureAwait(false);
        }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
    /// <summary>Creates an HTTP client for the assembly-shared default host.</summary>
    /// <returns>A client bound to the shared host's isolated Kestrel port.</returns>
    public new HttpClient CreateClient()
    {
        if (!useOwnHost) return Shared.Value.CreateClient();
        var client = base.CreateClient();
        startedServices = base.Services;
        return client;
    }

    /// <summary>Creates a configured HTTP client for the assembly-shared default host.</summary>
    /// <param name="options">Client configuration.</param>
    /// <returns>A client bound to the shared host's isolated Kestrel port.</returns>
    public new HttpClient CreateClient(WebApplicationFactoryClientOptions options)
    {
        if (!useOwnHost) return Shared.Value.CreateClient(options);
        var client = base.CreateClient(options);
        startedServices = base.Services;
        return client;
    }
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1000",Justification="The assembly-shared integration host is scoped by its generic entry point type.")]

    /// <summary>Stops and disposes the assembly-shared default host when it was created.</summary>
    public static async ValueTask DisposeSharedAsync()
    {
        if (Shared.IsValueCreated)
            await (Shared.Value.DisposeAsync()).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates another isolated Kestrel host with additional web-host configuration.
    /// </summary>
    /// <param name="configuration">Configuration applied before the application starts.</param>
    /// <returns>A separately owned Kestrel application factory.</returns>
    public new KestrelWebApplicationFactory<TEntryPoint> WithWebHostBuilder(
        Action<IWebHostBuilder> configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new KestrelWebApplicationFactory<TEntryPoint>(builder =>
        {
            configureWebHost?.Invoke(builder);
            configuration(builder);
            var configuredBroker = Environment.GetEnvironmentVariable("IFM_CONFIGURED_TEST_NATS_URL");
            if (!string.IsNullOrWhiteSpace(configuredBroker))
                builder.UseSetting("IFM_TEST_NATS_URL", configuredBroker)
                    .UseSetting("MarketDataHost:NatsUrl", configuredBroker);
        });
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder
            .UseSetting("AppSettings:Fmp:Enabled", "false")
            .UseSetting("AppSettings:HistoricalAnalyticsWarmup:Enabled", "false")
            .UseSetting("AppSettings:IntrinsicTimeStrategyWorkflow:Enabled", "false")
            .UseSetting("AppSettings:IntrinsicTimeStrategyWorkflow:ProvisionDevelopmentMarketConditionAssessmentDefaults", "false")
            .UseSetting("AppSettings:IntrinsicTimeStrategyWorkflow:DevelopmentPortfolio:Enabled", "false")
            .UseSetting("ApplicationStartup:AutoStartAfterBootstrap", "false")
            .UseSetting("MarketDataRecovery:Enabled", "false")
            .UseSetting("MarketDataRecovery:HardRecovery:Pipeline:Enabled", "false");
        // The shared fixture host remains alive while configured child hosts run.
        // Each child's exclusive file owners need their own paths before eager API registration.
        // Explicit caller settings, including intentional restart paths, are applied afterward.
        if (useOwnHost && configureWebHost is not null)
            foreach (var setting in IsolatedHostStatePaths.Settings(stateRoot))
                builder.UseSetting(setting.Key, setting.Value);
        if (useOwnHost && configureSharedServices is not null)
            builder.ConfigureServices(configureSharedServices);
        configureWebHost?.Invoke(builder);
    }
}
