using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Contracts.Portfolio;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Shared.Workloads;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

namespace Ifm.SnapshotNormalQualification;

public sealed record DeferredNormalService(int Ordinal, string ServiceType, string? ImplementationType,
    string? Factory, bool IsKeyed);

public sealed record NormalSnapshotBindingInspection(string ConsumerType, string IngressType,
    string AuditSinkType, string PhysicalClockType, EsDailyClockMapping Mapping,
    EsDailySnapshotNonfinancialRoleOptions Role, bool SameSelectionHandoffClockOwner,
    bool FinancialCommitPermitted, int CollectedCount);

public sealed record NormalIdleAuditLifecycleInspection(EsDailyAuditSinkStatus Before,
    EsDailyAuditSinkStatus Started, EsDailyAuditSinkStatus Drained, EsDailyAuditSinkStatus Stopped);
public sealed record NormalAuditGraphInspection(string ProjectorType,bool SameProjectorSingleton,bool SameDeliveryProjector,
    string ContextType,string AppenderType,string SourceType,string SourceWriterType,string TransactionType,string QueriesType,
    string EventSchemaType,string SnapshotSchemaType,long DeniedPortfolioReads,bool ProjectorStarted=false,bool DatabaseAccessed=false,bool MicrosoftProjectorRegistrationPresent=false);

/// <summary>
/// Installed after the actual public normal registration and before provider construction.
/// Never resolves the hosted-service collection, including the normal deferred wrappers.
/// This is an in-process capability restriction, not an OS/network/database isolation claim.
/// </summary>
public sealed class NormalQualificationBoundary
{
    readonly object gate = new();
    readonly List<string> denied = [];
    const int MaximumDiagnostics = 128;
    bool built;
    ServiceDescriptor[] installed = [];
    Container? injector;
    InstanceProducer[] installedInjector = [];
    bool initializeIntegration;
    DenyPortfolioFundOrderReader? deniedFundReader;
    NormalAuditPrivateBindings? privateBindings;
    public IReadOnlyList<DeferredNormalService> Deferred { get; }
    public IReadOnlyList<string> ReplacedInjectorRegistrations { get; private set; } = [];
    public IReadOnlyList<string> Denied { get { lock (gate) return denied.ToArray(); } }

    NormalQualificationBoundary(IReadOnlyList<DeferredNormalService> deferred) => Deferred = deferred;

    public static NormalQualificationBoundary RegisterNormalRoot(IServiceCollection services,
        ConfigurationManager configuration, ILogger logger, IHostEnvironment environment,
        TimeProvider physicalTime, Container injector)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.EnvironmentName is not ("Development" or "Production")
            || configuration[TradingWorkloadPolicy.ConfigurationKey] != TradingWorkloadPolicy.DailyFuturesProfile)
            throw new InvalidOperationException("NORMAL.QUALIFICATION.EXPLICIT_NORMAL_DAILY_FUTURES_ROLE_REQUIRED");
        if (!services.Any(d => ReferenceEquals(d.ImplementationInstance, injector)))
            throw new InvalidOperationException("NORMAL.QUALIFICATION.EXPLICIT_CONTAINER_REQUIRED");
        CoreServiceRegistration.RegisterServices(services, configuration, logger, environment, physicalTime);
        var boundary = Install(services, injector);
        boundary.initializeIntegration = true;
        return boundary;
    }

    /// <summary>Closed, explicitly different nonfinancial audit binding; no arbitrary override callback.</summary>
    public static NormalQualificationBoundary RegisterNormalAuditRoot(IServiceCollection services,
        ConfigurationManager configuration, ILogger logger, IHostEnvironment environment,
        TimeProvider physicalTime, Container injector, NormalAuditPrivateBindings? bindings = null,
        NormalAuditTransportLimits? transport = null,
        TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres? verifiedPostgres = null)
        => RegisterAuditRoot(services,configuration,logger,environment,physicalTime,injector,bindings,transport,verifiedPostgres,true);
    public static NormalQualificationBoundary RegisterSharedReferenceAuditRoot(IServiceCollection services,
        ConfigurationManager configuration, ILogger logger,IHostEnvironment environment,TimeProvider physicalTime,Container injector,NormalAuditPrivateBindings? bindings=null,NormalAuditTransportLimits? transport=null,TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres? verifiedPostgres=null)
        => RegisterAuditRoot(services,configuration,logger,environment,physicalTime,injector,bindings,transport,verifiedPostgres,false);
    static NormalQualificationBoundary RegisterAuditRoot(IServiceCollection services,
        ConfigurationManager configuration,ILogger logger,IHostEnvironment environment,TimeProvider physicalTime,Container injector,
        NormalAuditPrivateBindings? bindings,NormalAuditTransportLimits? transport,
        TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres? verifiedPostgres,bool frozenProjectorCompatibility)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.EnvironmentName is not ("Development" or "Production")
            || configuration[TradingWorkloadPolicy.ConfigurationKey] != TradingWorkloadPolicy.DailyFuturesProfile
            || !services.Any(d => ReferenceEquals(d.ImplementationInstance, injector)))
            throw new InvalidOperationException("NORMAL.QUALIFICATION.EXPLICIT_NORMAL_DAILY_FUTURES_ROLE_REQUIRED");
        CoreServiceRegistration.RegisterServices(services, configuration, logger, environment, physicalTime);
        var denied = new DenyPortfolioFundOrderReader();
        if(frozenProjectorCompatibility)
        {
        // Explicit compatibility binding for frozen Core2420: its unchanged normal audit
        // factory asks Microsoft DI for the projector that the normal root owns in SI.
        // Both paths return the SAME genuine registered singleton; no projector is replaced.
        services.TryAddSingleton<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>(_=>
            injector.GetInstance<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>());
        // A factory-returned singleton is owned by Microsoft DI. Transfer disposal
        // ownership for this exact registration to avoid disposing its async workers twice.
        var projectorRegistration=injector.GetCurrentRegistrations().Single(p=>p.ServiceType==typeof(TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>));
        projectorRegistration.Registration.SuppressDisposal=true;
        }
        services.RemoveAll<IPortfolioFundOrderReader>();
        services.AddSingleton<IPortfolioFundOrderReader>(denied);
        if ((bindings is null) != (transport is null)) throw new InvalidDataException("NORMAL.AUDIT_PROBE.COMPLETE_RESOURCE_BINDING_REQUIRED");
        if (bindings is not null)
        {
            if (bindings.NormalEnvironment != environment.EnvironmentName)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.NORMAL_ENVIRONMENT_MISMATCH");
            if (verifiedPostgres?.VerifiedIdentity is not { } verified || verifiedPostgres.RunId != bindings.Request.RunId
                || verifiedPostgres.Generation != bindings.Request.Generation || verified.Database != bindings.Provisioning.PostgresDatabase
                || verified.Principal != bindings.Provisioning.RuntimePrincipal)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.VERIFIED_POSTGRES_REQUIRED");
            transport!.Validate(bindings.Resources);
            services.RemoveAll<TomasAI.IFM.Shared.Storage.IDbConnectionSettings>();
            services.AddSingleton(bindings.Settings);
            services.RemoveAll<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>();
            services.AddSingleton<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(verifiedPostgres);
            services.RemoveAll<TomasAI.IFM.Application.Storage.EventSourceDb.PostgresQueryTimeout>();
            services.AddSingleton(new TomasAI.IFM.Application.Storage.EventSourceDb.PostgresQueryTimeout(TimeSpan.FromSeconds(bindings.Resources.IoSeconds)));
            services.RemoveAll<TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager>();
            services.AddSingleton(_ => bindings.CreateConnectionManager());
            services.AddSingleton(p => new NormalAuditNatsOptions(bindings.Request.NatsUrl,
                p.GetRequiredService<TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager>(), physicalTime, transport, bindings.Resources));
            services.RemoveAll<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsProducerOptions>();
            services.RemoveAll<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsConsumerOptions>();
            services.RemoveAll<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamProducerOptions>();
            services.RemoveAll<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamConsumerOptions>();
            services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsProducerOptions>(p => p.GetRequiredService<NormalAuditNatsOptions>());
            services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsConsumerOptions>(p => p.GetRequiredService<NormalAuditNatsOptions>());
            services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamProducerOptions>(p => p.GetRequiredService<NormalAuditNatsOptions>());
            services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamConsumerOptions>(p => p.GetRequiredService<NormalAuditNatsOptions>());
        }
        var boundary = Install(services, injector);
        boundary.initializeIntegration = true;
        boundary.deniedFundReader = denied;
        boundary.privateBindings = bindings;
        return boundary;
    }

    public static NormalQualificationBoundary Install(IServiceCollection services, Container injector)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(injector);
        if (injector.IsLocked) throw new InvalidOperationException("NORMAL.QUALIFICATION.CONTAINER_ALREADY_USED");
        if (services.Count > 4096 || services.Any(d => d.ServiceType == typeof(NormalQualificationBoundary)))
            throw new InvalidOperationException("NORMAL.QUALIFICATION.REGISTRATION_BOUND_OR_DUPLICATE");
        var deferred = services.Select((descriptor, index) => (descriptor, index))
            .Where(x => typeof(IHostedService).IsAssignableFrom(x.descriptor.ServiceType))
            .Select(x => new DeferredNormalService(x.index, x.descriptor.ServiceType.FullName!,
                x.descriptor.IsKeyedService ? null : x.descriptor.ImplementationType?.FullName,
                x.descriptor.IsKeyedService ? null : x.descriptor.ImplementationFactory?.Method.ToString(),
                x.descriptor.IsKeyedService)).ToArray();
        var boundary = new NormalQualificationBoundary(deferred);
        for (var index = services.Count - 1; index >= 0; --index)
        {
            var descriptor = services[index];
            if (typeof(IHostedService).IsAssignableFrom(descriptor.ServiceType))
            {
                services.RemoveAt(index);
                continue;
            }
            if (!ForbiddenResolutionType(descriptor.ServiceType)) continue;
            if (descriptor.IsKeyedService || descriptor.ServiceType.ContainsGenericParameters)
            {
                services.RemoveAt(index);
                continue;
            }
            var subject = descriptor.ServiceType;
            services[index] = ServiceDescriptor.Describe(subject,
                _ => throw boundary.Deny(subject), descriptor.Lifetime);
        }
        // Singleton delegates can execute while Simple Injector BUILDS an expression. An
        // ExpressionBuilt handler alone is too late: replace known forbidden producers first.
        var forbidden = injector.GetCurrentRegistrations().Where(p => ForbiddenResolutionType(p.ServiceType)
            || ForbiddenResolutionType(p.ImplementationType)
            || typeof(IHostedService).IsAssignableFrom(p.ServiceType)).ToArray();
        var overriding = injector.Options.AllowOverridingRegistrations;
        injector.Options.AllowOverridingRegistrations = true;
        try
        {
            foreach (var producer in forbidden)
            {
                var subject = producer.ServiceType;
                injector.Register(subject, () => throw boundary.Deny(subject), Lifestyle.Transient);
            }
        }
        finally { injector.Options.AllowOverridingRegistrations = overriding; }
        boundary.ReplacedInjectorRegistrations = forbidden.Select(p => p.ServiceType.FullName!).ToArray();
        injector.ExpressionBuilt += (_, args) =>
        {
            if (ForbiddenResolutionType(args.RegisteredServiceType)
                || ForbiddenResolutionType(args.Expression.Type)
                || typeof(IHostedService).IsAssignableFrom(args.RegisteredServiceType))
                throw boundary.Deny(args.RegisteredServiceType);
        };
        // This role never globally verifies or activates the ordinary host graph. Resolve
        // only this already-created boundary to seal the registry against later overrides.
        injector.Options.EnableAutoVerification = false;
        injector.RegisterInstance(boundary);
        boundary.injector = injector;
        boundary.installedInjector = injector.GetCurrentRegistrations();
        services.AddSingleton(boundary);
        boundary.installed = services.ToArray();
        return boundary;
    }

    public NormalSnapshotFacade Build(IServiceCollection services)
    {
        lock (gate)
        {
            if (built) throw new InvalidOperationException("NORMAL.QUALIFICATION.ALREADY_BUILT");
            if (services.Any(d => typeof(IHostedService).IsAssignableFrom(d.ServiceType)))
                throw new InvalidOperationException("NORMAL.QUALIFICATION.HOST_SERVICE_REINTRODUCED");
            if (!services.SequenceEqual(installed))
                throw new InvalidOperationException("NORMAL.QUALIFICATION.REGISTRATIONS_CHANGED_AFTER_BOUNDARY");
            if (!injector!.GetCurrentRegistrations().SequenceEqual(installedInjector))
                throw new InvalidOperationException("NORMAL.QUALIFICATION.INJECTOR_REGISTRATIONS_CHANGED_AFTER_BOUNDARY");
            built = true;
        }
        var provider = services.BuildServiceProvider(new ServiceProviderOptions
            { ValidateScopes = true, ValidateOnBuild = false });
        try
        {
            // Real normal integration needs the restricted provider before SI can lock.
            // No hosted-service collection or ordinary business graph is resolved here.
            if (initializeIntegration) provider.UseSimpleInjector(injector!);
            _ = injector!.GetInstance<NormalQualificationBoundary>();
            return new NormalSnapshotFacade(provider, deniedFundReader, privateBindings);
        }
        catch { provider.Dispose(); throw; }
    }

    InvalidOperationException Deny(Type type)
    {
        lock (gate) { if (denied.Count < MaximumDiagnostics) denied.Add(type.FullName ?? type.Name); }
        return new InvalidOperationException("NORMAL.QUALIFICATION.FINANCIAL_OR_HOST_RESOLUTION_DENIED:" + type.FullName);
    }

    public static bool ForbiddenFinancialType(Type type)
    {
        var name = type.FullName ?? type.Name;
        return name.StartsWith("TomasAI.IFM.Application.TradeBroker.", StringComparison.Ordinal)
            || name.StartsWith("TomasAI.IFM.Framework.TradeBroker.", StringComparison.Ordinal)
            || name.StartsWith("TomasAI.IFM.Domain.Portfolio.Execution.", StringComparison.Ordinal)
            || name.StartsWith("TomasAI.IFM.Domain.Portfolio.Financial.Repository.", StringComparison.Ordinal)
            || name.StartsWith("TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository.", StringComparison.Ordinal)
            || name is "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioEntryCommitApi"
                or "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioOrderCompositionApi"
                or "TomasAI.IFM.Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi";
    }

    static bool ForbiddenResolutionType(Type type) => ForbiddenFinancialType(type)
        || (type.FullName ?? "").StartsWith("Hazelcast.", StringComparison.Ordinal)
        || type.FullName == "Microsoft.Extensions.Caching.Distributed.IDistributedCache";
}

/// <summary>No general provider, broker, actor producer or host-start operation is exposed.</summary>
public sealed class NormalSnapshotFacade : IAsyncDisposable
{
    readonly ServiceProvider provider;
    readonly DenyPortfolioFundOrderReader? deniedFundReader;
    readonly NormalAuditPrivateBindings? privateBindings;
    internal NormalSnapshotFacade(ServiceProvider provider, DenyPortfolioFundOrderReader? deniedFundReader = null, NormalAuditPrivateBindings? privateBindings = null)
    { this.provider = provider; this.deniedFundReader = deniedFundReader; this.privateBindings = privateBindings; }
    public long DeniedPortfolioReadAttempts => deniedFundReader?.Attempts ?? 0;
    public bool HasClosedAuditReadRestriction => deniedFundReader is not null;
    /// <summary>Resolves the exact audit graph without starting workers, opening a connection or exposing a provider.</summary>
    public NormalAuditGraphInspection InspectCommittedAuditOwners()
    {
        if(deniedFundReader is null)throw new InvalidOperationException("NORMAL.AUDIT.GRAPH_CLOSED_ROLE_REQUIRED");
        var resolver=provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IContainerInstance>();
        var projector=resolver.Resolve<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>();
        var microsoft=provider.GetService<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>();
        var context=resolver.Resolve<TomasAI.IFM.Shared.EventModelActor.Contracts.ICommandActorContext<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>();
        var delivery=provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events.IEsDailyCommittedAuditDelivery>();
        var deliveryProjector=delivery.GetType().GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Single(f=>typeof(TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector).IsAssignableFrom(f.FieldType)).GetValue(delivery);
        var source=provider.GetRequiredService<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>();
        return new(projector.GetType().FullName!,microsoft is null||ReferenceEquals(projector,microsoft),ReferenceEquals(projector,deliveryProjector),context.GetType().FullName!,
            provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotAuditAppender>().GetType().FullName!,source.GetType().FullName!,source.DbWriter.GetType().FullName!,
            provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>().GetType().FullName!,provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotQueries>().GetType().FullName!,
            provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.Schema.EventSourceSchemaDb>().GetType().FullName!,provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotSchemaDb>().GetType().FullName!,DeniedPortfolioReadAttempts,MicrosoftProjectorRegistrationPresent:microsoft is not null);
    }
    /// <summary>Requires independently admitted owned resources; does not evaluate a strategy.</summary>
    public Task<NormalAuditOwningEvidence> ProbeOwnedNormalAuditAsync(
        TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotRuntimeProfileBinding binding,
        TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor owner,
        TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres verifiedPostgres,
        NormalAuditOwnedAdmission admission,
        NormalAuditDecodedSources decoded,
        EsDailyCanonicalLimits limits, NormalAuditComponentControl control, CancellationToken token)
    {
        if (deniedFundReader is null || privateBindings is null) throw new InvalidOperationException("NORMAL.AUDIT_PROBE.CLOSED_OWNED_RESOURCE_ROLE_REQUIRED");
        if (privateBindings.Provisioning != admission.Provisioning || privateBindings.Resources.Sha256 != binding.Resources.Sha256)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.CLOSED_RESOURCE_ASSOCIATION_MISMATCH");
        return new NormalAuditOwningDriver().RunAsync(this, () =>
        {
            var resolver = provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IContainerInstance>();
            var projector = resolver.Resolve<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>();
            var context = resolver.Resolve<TomasAI.IFM.Shared.EventModelActor.Contracts.ICommandActorContext<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor>>();
            if (projector is not TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector.IntrinsicTimeStrategyWorkflowEventProjector actual
                || context is not TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandContext actualContext)
                throw new InvalidOperationException("NORMAL.AUDIT_PROBE.ACTUAL_NORMAL_OWNERS_REQUIRED");
            return new(actual, actualContext, provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotAuditAppender>(),
                provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(),
                new TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailyCommittedAuditReader(actual.DbEventSource.DbReader),
                provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotQueries>(),
                (NormalAuditNatsOptions)provider.GetRequiredService<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsProducerOptions>());
        }, async ct => { await owner.RunIoAsync(async inner => { await provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.Schema.EventSourceSchemaDb>().CreateAllAsync(); await provider.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotSchemaDb>().CreateAllAsync(); return true; }, ct); },
        ct => privateBindings.ObserveAsync(decoded.ExpectedCase, limits, ct), binding, owner, verifiedPostgres, admission, decoded.Sources, decoded.Artifact.Sources, limits, control, token);
    }
    public IEsDailySnapshotCommandConsumer Consumer => provider.GetRequiredService<IEsDailySnapshotCommandConsumer>();
    public IEsDailySnapshotIngress Ingress => provider.GetRequiredService<IEsDailySnapshotIngress>();
    /// <summary>Closed technical metadata only. No generic resolver or executor escapes the facade.</summary>
    public NormalSnapshotBindingInspection InspectBindings()
    {
        var owner = provider.GetRequiredService<EsDailySnapshotNonfinancialRole>();
        var clock = provider.GetRequiredService<IEsDailySnapshotPhysicalClock>();
        var selection = provider.GetRequiredService<IEsDailySnapshotSelectionBinding>();
        var handoff = provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial.IEsDailySnapshotPostDecisionHandoff>();
        var audit = provider.GetRequiredService<IEsDailySnapshotDecisionSink>();
        var same = ReferenceEquals(owner, clock) && ReferenceEquals(owner, selection) && ReferenceEquals(owner, handoff);
        if (!same || owner.Capability.AllowFinancialCommit)
            throw new InvalidOperationException("NORMAL.QUALIFICATION.ROLE_OWNER_OR_EFFECT_MISMATCH");
        return new(Consumer.GetType().FullName!, Ingress.GetType().FullName!, audit.GetType().FullName!,
            clock.GetType().FullName!, clock.Mapping, owner.Options, same, owner.Capability.AllowFinancialCommit, owner.Collected.Length);
    }
    /// <summary>Only the actual bounded audit lifecycle, with an empty queue and no source append.</summary>
    public async Task<NormalIdleAuditLifecycleInspection> ProbeIdleAuditLifecycleAsync(CancellationToken token)
    {
        if (provider.GetRequiredService<IEsDailySnapshotDecisionSink>() is not EsDailyBoundedAuditSink audit)
            throw new InvalidOperationException("NORMAL.QUALIFICATION.EXPLICIT_BOUNDED_AUDIT_REQUIRED");
        var before = audit.Status;
        if (before.RetainedItems != 0 || before.Committed != 0 || before.ActiveAppends != 0)
            throw new InvalidOperationException("NORMAL.QUALIFICATION.IDLE_AUDIT_REQUIRED");
        var lifecycle = new EsDailyAuditSinkLifecycle(provider);
        await lifecycle.StartAsync(token);
        var started = audit.Status;
        await audit.DrainAsync(token);
        var drained = audit.Status;
        await lifecycle.StopAsync(token);
        return new(before, started, drained, audit.Status);
    }
    public ValueTask DisposeAsync() => provider.DisposeAsync();
}
