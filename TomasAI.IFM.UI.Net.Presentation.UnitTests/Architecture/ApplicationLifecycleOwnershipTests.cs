namespace TomasAI.IFM.UI.Net.Presentation.UnitTests.Architecture;

public sealed class ApplicationLifecycleOwnershipTests
{
    readonly string root = FindRepositoryRoot();

    [Fact]
    public void UI_initialization_has_no_automatic_backend_lifecycle_mutation()
    {
        var source = File.ReadAllText(Path.Combine(
            root,
            "TomasAI.IFM.UI.Net.ViewModels",
            "App",
            "IFMAppViewModel.cs"));
        var startup = Slice(source, "Task StartApplicationCoreAsync", "async Task MonitorMarketSessionAsync");
        var stop = Slice(source, "async Task StopCoreAsync", "async Task ShutdownCorePresentationAsync");
        var transition = Slice(source, "async Task ApplyMarketSessionTransitionAsync", "internal void ApplyMarketSessionSnapshot");

        Assert.DoesNotContain("ImportReferenceDataAtStartupAsync", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureHistoricalAnalyticsWarmupAsync", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("EnableTradeLiveFeed", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("StartFuturesIntradaySignalServices", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("EnableMarketDataFeedResetListener", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("DisableTradeLiveFeed", stop, StringComparison.Ordinal);
        Assert.DoesNotContain("StopFuturesIntradaySignalServices", stop, StringComparison.Ordinal);
        Assert.DoesNotContain("EnableTradeLiveFeed", transition, StringComparison.Ordinal);
        Assert.DoesNotContain("DisableTradeLiveFeed", transition, StringComparison.Ordinal);
    }

    [Fact]
    public void API_registers_actor_dispatch_and_not_the_legacy_rollover_host()
    {
        var facade = File.ReadAllText(Path.Combine(root, "TomasAI.IFM.Application.Api.Server", "Startup.cs"));
        Assert.Contains("CoreServiceRegistration.RegisterServices", facade, StringComparison.Ordinal);
        var local = Core("DependencyInjection/MarketData/RegisterMarketDataRuntimeServices.cs");
        var remote = Core("DependencyInjection/MarketData/RegisterRemoteMarketDataRuntimeServices.cs");
        foreach (var registration in new[] { local, remote })
            Assert.Contains("AddHostedService<ApplicationStartupCommandDispatcher>()", registration, StringComparison.Ordinal);
        var registrations = string.Join("\n", Directory.EnumerateFiles(Path.Combine(root,
            "TomasAI.IFM.Application.Api.Server.Core", "DependencyInjection"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.DoesNotContain("AddHostedService<FuturesContractRolloverStartupService>()", registrations, StringComparison.Ordinal);
        var health = Core("DependencyInjection/Observability/RegisterHostOptionsAndHealth.cs");
        Assert.Contains("tags: [\"bootstrap\", \"launch\", \"ready\"]", health, StringComparison.Ordinal);
        Assert.Contains("AddCheck<ActorRuntimeHealthCheck>(\"actor_runtime\", tags: [\"actor\", \"bootstrap\", \"launch\", \"ready\"])", health, StringComparison.Ordinal);
        var pipeline = Core("Http/Middleware/ApiRequestPipeline.cs");
        Assert.Contains("/health/bootstrap", pipeline, StringComparison.Ordinal);
        Assert.Contains("/health/actors", pipeline, StringComparison.Ordinal);
    }

    [Fact]
    public void Market_data_health_is_operational_readiness_not_ui_launch_readiness()
    {
        var source = Core("DependencyInjection/Observability/RegisterHostOptionsAndHealth.cs");

        Assert.Contains(
            """AddCheck<MarketDataRuntimeHealthCheck>("market_data_runtime", tags: ["application", "ready"])""",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            """AddCheck<MarketDataRuntimeHealthCheck>("market_data_runtime", tags: ["application", "launch", "ready"])""",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Actor_startup_is_bounded_and_actor_health_gates_application_readiness()
    {
        var actorStartup = File.ReadAllText(Path.Combine(
            root,
            "TomasAI.IFM.Application.Contracts.Supervisor",
            "Service",
            "Lifecycle",
            "SupervisorManagedActorLifecycle.cs"));
        var apiStartup = Core("DependencyInjection/Observability/RegisterHostOptionsAndHealth.cs");
        var actorMaps = Core("Actors/Registration/ActorMaps.cs");

        Assert.Contains("Parallel.ForEachAsync(", actorStartup, StringComparison.Ordinal);
        Assert.Contains("options.MaximumConcurrency", actorStartup, StringComparison.Ordinal);
        Assert.Contains("ISupervisorBootstrap", actorMaps, StringComparison.Ordinal);
        Assert.Contains("StartSupervisorAsync", actorMaps, StringComparison.Ordinal);
        Assert.Contains("StartupActorsAsync", actorMaps, StringComparison.Ordinal);
        Assert.DoesNotContain("ActorRuntimeStartup", actorMaps, StringComparison.Ordinal);
        Assert.Contains(
            "AddCheck<ActorRuntimeHealthCheck>(\"actor_runtime\", tags: [\"actor\", \"bootstrap\", \"launch\", \"ready\"])",
            apiStartup,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Lifecycle_listener_setup_reports_to_console_and_terminal_failures_remain_visible()
    {
        var source = File.ReadAllText(Path.Combine(
            root,
            "TomasAI.IFM.UI.Net.ViewModels",
            "App",
            "IFMAppViewModel.cs"));
        var applicationListener = Slice(source, "Task StartApplicationEventsListener", "void StartupOpenTrades");
        var feedListener = Slice(source, "Task StartMarketDataFeedStatusListener", "readonly Dictionary<string, Guid> notifiedDatasetRecoveries");
        Assert.DoesNotContain("PublishError", applicationListener, StringComparison.Ordinal);
        Assert.DoesNotContain("PublishError", feedListener, StringComparison.Ordinal);
        Assert.Contains("WriteStatusConsoleAsync", applicationListener, StringComparison.Ordinal);
        Assert.Contains("WriteStatusConsoleAsync", feedListener, StringComparison.Ordinal);
        var terminal = Slice(source, "public ValueTask ApplyMarketDataFeedStatusAsync", "Task StopMarketDataFeedStatusListener");
        Assert.Contains("case MarketDataDatasetRecoveryFailedEvent", terminal, StringComparison.Ordinal);
        Assert.Contains("case OptionMarketDataFeedFailedEvent", terminal, StringComparison.Ordinal);
        Assert.Contains("PublishError", terminal, StringComparison.Ordinal);
        Assert.Contains("ShouldNotifyRecovery", terminal, StringComparison.Ordinal);
    }

    string Core(string relativePath) => File.ReadAllText(Path.Combine(root,
        "TomasAI.IFM.Application.Api.Server.Core", relativePath.Replace('/', Path.DirectorySeparatorChar)));

    static string Slice(string source, string start, string end)
    {
        var startIndex = source.IndexOf(start, StringComparison.Ordinal);
        var endIndex = source.IndexOf(end, startIndex, StringComparison.Ordinal);
        Assert.True(startIndex >= 0, $"Missing source marker {start}.");
        Assert.True(endIndex > startIndex, $"Missing source marker {end}.");
        return source[startIndex..endIndex];
    }

    static string FindRepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(source)!);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TomasAI.IFM.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate IFM repository root.");
    }
}
