using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Registration;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Schema;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Normal application registrations for an explicitly owned financial scope. Saved configuration
/// is supplied from memory; this helper never imports history, creates an account or starts a strategy.
/// Source and financial owners must join before their owning scope disposes this graph.</summary>
public sealed class BacktestingNormalFinancialGraph : IAsyncDisposable
{
    readonly WebApplication application;
    readonly bool selectedFinancialActors;
    int startupAttempted;
    bool started, stopped, disposed;

    BacktestingNormalFinancialGraph(WebApplication application, Container container, ILogger logger,bool selectedFinancialActors)
    { this.application = application; Container = container; Logger = logger; this.selectedFinancialActors=selectedFinancialActors; }

    public IServiceProvider Services => application.Services;
    public Container Container { get; }
    public ILogger Logger { get; }
    public bool StartupAttempted => Volatile.Read(ref startupAttempted) != 0;
    public bool Started => started;

    /// <summary>Build registrations only. The callback installs actual scoped native/transport/financial
    /// dependencies, without resolving or starting them. Configuration comes from the resident host;
    /// no Development file or environment configuration is loaded as a fallback.</summary>
    public static BacktestingNormalFinancialGraph Create(string workspace, string mutableDirectory,
        IReadOnlyDictionary<string, string?> configuration, ReplayTimeProvider clock,
        StorageWorkloadSelection storageSelection,
        Action<WebApplicationBuilder, Container, ILogger> configureOwnedServices)
        =>Create(workspace,mutableDirectory,configuration,clock,storageSelection,configureOwnedServices,null);

    public static BacktestingNormalFinancialGraph Create(string workspace,string mutableDirectory,
        IReadOnlyDictionary<string,string?> configuration,ReplayTimeProvider clock,StorageWorkloadSelection storageSelection,
        Action<WebApplicationBuilder,Container,ILogger> configureOwnedServices,IReadOnlyCollection<Type>? selectedHostedServices)
        =>Create(workspace,mutableDirectory,configuration,clock,storageSelection,configureOwnedServices,selectedHostedServices,null);

    public static BacktestingNormalFinancialGraph Create(string workspace,string mutableDirectory,
        IReadOnlyDictionary<string,string?> configuration,ReplayTimeProvider clock,StorageWorkloadSelection storageSelection,
        Action<WebApplicationBuilder,Container,ILogger> configureOwnedServices,IReadOnlyCollection<Type>? selectedHostedServices,
        IReadOnlyCollection<Type>? selectedActorImplementations)
        =>CreateCore(workspace,mutableDirectory,configuration,clock,storageSelection,configureOwnedServices,selectedHostedServices,selectedActorImplementations);

    /// <summary>Application-lifetime registration with an explicit resident clock port.
    /// Run state remains selected by original context; this method starts no actors.</summary>
    public static BacktestingNormalFinancialGraph CreateResident(string workspace,string mutableDirectory,
        IReadOnlyDictionary<string,string?> configuration,TimeProvider clock,StorageWorkloadSelection storageSelection,
        Action<WebApplicationBuilder,Container,ILogger> configureOwnedServices,IReadOnlyCollection<Type> selectedHostedServices,
        IReadOnlyCollection<Type> selectedActorImplementations)
    {
        if(clock is not ResidentReplayTimeProvider)throw new ArgumentException("BACKTEST.RESIDENT.EXPLICIT_CLOCK_PORT_REQUIRED",nameof(clock));
        return CreateCore(workspace,mutableDirectory,configuration,clock,storageSelection,configureOwnedServices,selectedHostedServices,selectedActorImplementations);
    }

    static BacktestingNormalFinancialGraph CreateCore(string workspace,string mutableDirectory,
        IReadOnlyDictionary<string,string?> configuration,TimeProvider clock,StorageWorkloadSelection storageSelection,
        Action<WebApplicationBuilder,Container,ILogger> configureOwnedServices,IReadOnlyCollection<Type>? selectedHostedServices,
        IReadOnlyCollection<Type>? selectedActorImplementations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(mutableDirectory);
        ArgumentNullException.ThrowIfNull(configuration); ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(storageSelection); ArgumentNullException.ThrowIfNull(configureOwnedServices);
        if (!Path.IsPathFullyQualified(workspace) || !Path.IsPathFullyQualified(mutableDirectory))
            throw new ArgumentException("BACKTEST.FINANCIAL.EXPLICIT_ABSOLUTE_PATHS_REQUIRED");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { EnvironmentName = "Backtesting", ContentRootPath = workspace, Args = [] });
        var frameworkHosted=builder.Services.Where(d=>d.ServiceType==typeof(IHostedService)).ToArray();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(configuration);
        var configuredRoot = builder.Configuration["Backtesting:MutableDirectory"];
        if (!string.IsNullOrWhiteSpace(configuredRoot) &&
            !string.Equals(Path.GetFullPath(configuredRoot), Path.GetFullPath(mutableDirectory), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.OWNED_DIRECTORY_MISMATCH");
        builder.Configuration["Backtesting:MutableDirectory"] = Path.GetFullPath(mutableDirectory);
        builder.Configuration["ApplicationStartup:AutoStartAfterBootstrap"] = "false";
        if (string.IsNullOrWhiteSpace(builder.Configuration["Storage:PostgresConnection"]))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.EXPLICIT_STORAGE_TARGET_REQUIRED");
        // These are ordinary mutable output locations, not preparation or a database reset.
        builder.Configuration.AddInMemoryCollection(BacktestingRunStoragePaths.Create(mutableDirectory));
        BacktestingRunStoragePaths.Require(builder.Configuration, mutableDirectory);
        var logPath = builder.Configuration["Logging:File:Path"];
        var ownedPrefix = Path.GetFullPath(mutableDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (string.IsNullOrWhiteSpace(logPath) || !Path.IsPathFullyQualified(logPath) ||
            !Path.GetFullPath(logPath).StartsWith(ownedPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.OWNED_LOG_PATH_REQUIRED");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        CoreServiceRegistration.ConfigureApiServer(builder, out var logger);
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(storageSelection);
        CoreServiceRegistration.RegisterServices(builder.Services, builder.Configuration, logger, builder.Environment, clock,selectedActorImplementations);
        var container = (Container)builder.Services.Single(d => d.ServiceType == typeof(Container)).ImplementationInstance!;
        container.Options.AllowOverridingRegistrations = true;
        configureOwnedServices(builder, container, logger);
        if(selectedHostedServices is not null)
        {
            if(selectedHostedServices.Count==0||selectedHostedServices.Any(t=>!typeof(IHostedService).IsAssignableFrom(t)))
                throw new ArgumentException("Explicit actual hosted implementation types required.");
            builder.Services.RemoveAll<IHostedService>();
            foreach(var descriptor in frameworkHosted)builder.Services.Add(descriptor);
            foreach(var type in selectedHostedServices.Distinct())
            {
                if(!builder.Services.Any(d=>d.ServiceType==type))builder.Services.AddSingleton(type);
                builder.Services.AddSingleton(typeof(IHostedService),provider=>provider.GetRequiredService(type));
            }
        }
        return new(builder.Build(), container, logger,selectedActorImplementations is not null);
    }

    /// <summary>Explicit effect boundary. Admission is checked before schema/service work. The native owner
    /// initializer binds real source ports after schema readiness and before hosted services consume them.
    /// A failed start leaves this object owned by the caller; it is never disposed implicitly.</summary>
    public Task StartAsync(Func<CancellationToken, ValueTask> requireRuntimeAdmission,
        Func<BacktestingNormalFinancialGraph, CancellationToken, Task> initializeSource,
        CancellationToken token)
        =>StartAsync(requireRuntimeAdmission,initializeSource,null,token);

    public Task StartAsync(Func<CancellationToken, ValueTask> requireRuntimeAdmission,
        Func<BacktestingNormalFinancialGraph, CancellationToken, Task> initializeSource,
        Func<IDisposable>? enterInitializedSourceScope,CancellationToken token)
        =>StartCoreAsync(requireRuntimeAdmission,initializeSource,enterInitializedSourceScope,token,false);

    // This internal route requires the exact current stopped seed receipt; ordinary callers still initialize schema.
    internal Task StartFromCleanSeedAsync(BacktestingPreparedFinancialHostSetup setup,BacktestingPreparedFinancialSeedReceipt receipt,
        Func<CancellationToken,ValueTask> requireRuntimeAdmission,Func<BacktestingNormalFinancialGraph,CancellationToken,Task> initializeSource,
        Func<IDisposable> enterInitializedSourceScope,CancellationToken token)
    {
        receipt.Require(setup);
        return StartCoreAsync(requireRuntimeAdmission,initializeSource,enterInitializedSourceScope,token,true);
    }
    async Task StartCoreAsync(Func<CancellationToken, ValueTask> requireRuntimeAdmission,
        Func<BacktestingNormalFinancialGraph, CancellationToken, Task> initializeSource,
        Func<IDisposable>? enterInitializedSourceScope,CancellationToken token,bool preparedSchema)
    {
        ArgumentNullException.ThrowIfNull(requireRuntimeAdmission); ArgumentNullException.ThrowIfNull(initializeSource);
        ObjectDisposedException.ThrowIf(disposed, this);
        await requireRuntimeAdmission(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref startupAttempted, 1, 0) != 0)
            throw new InvalidOperationException("BACKTEST.FINANCIAL.GRAPH_START_IS_ONE_SHOT");
        application.Services.UseSimpleInjector(Container);
        // Resolve this required startup repository directly so normal DI failures are not hidden by its legacy nullable bridge.
        _ = new TomasAI.IFM.Application.Storage.DbContextResolver(type => Container.GetInstance(type))
            .Resolve<TomasAI.IFM.Application.Storage.ReferenceDb.ReferenceDbContext>();
        if(!preparedSchema)await Services.GetRequiredService<ApplicationSchemaInitializer>().InitializeAsync(token).ConfigureAwait(false);
        var bootstrap = ActorSystemBootstrap.For(Services.GetRequiredService<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        await initializeSource(this, token).ConfigureAwait(false);
        using var sourceScope=enterInitializedSourceScope?.Invoke();
        await application.StartAsync(token).ConfigureAwait(false);
        if(selectedFinancialActors)
        {
            // Same exact-family startup used by the qualified financial root; no legacy feed/workflow actors.
            var supervisor=Services.GetRequiredService<IActorSupervisor>();
            await TomasAI.IFM.Application.EventModelActor.ActorRuntimeStartup.StartAsync(supervisor,Logger,
                new ActorRuntimeStartupOptions{MaximumConcurrency=1},token).ConfigureAwait(false);
            var expected=Services.GetRequiredService<IActorRegistry>().ActorTypes.Select(t=>t.GetGenericArguments()[0]).ToHashSet();
            var actual=supervisor.Children.Values.Select(actor=>actor.GetType()).ToArray();
            if(!supervisor.IsReady||actual.Length!=expected.Count||!expected.SetEquals(actual))
                throw new InvalidOperationException("BACKTEST.RAM.ACTUAL_SELECTED_ACTOR_POPULATION_REQUIRED");
        }
        else await application.MapEventModelActorsAsync(Logger, token).ConfigureAwait(false);
        if (!await Services.GetRequiredService<IApplicationBootstrapReadiness>().IsHealthyAsync(token).ConfigureAwait(false))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.NORMAL_ACTOR_BOOTSTRAP_UNHEALTHY");
        bootstrap.Complete();
        await bootstrap.ActivateControlPlaneAsync(token).ConfigureAwait(false);
        Services.GetRequiredService<ActorRuntimeStartupSignal>().Complete();
        // Normal financial preparation and business activation remain owned by the caller.
        // Neither bootstrap readiness nor a successful Start is a financial join receipt.
        started = true;
    }

    public async Task StopAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (stopped || !StartupAttempted) return;
        if(selectedFinancialActors)await Services.GetRequiredService<IActorSupervisor>().ShutdownAsync(token).ConfigureAwait(false);
        await application.StopAsync(token).ConfigureAwait(false);
        stopped = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        // Control/the financial scope verifies actual flat/drained/joined before calling here.
        // Preserve the object and its remaining resources if any disposal step fails.
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        await application.DisposeAsync().ConfigureAwait(false);
        await Container.DisposeAsync().ConfigureAwait(false);
        disposed = true;
    }
}
