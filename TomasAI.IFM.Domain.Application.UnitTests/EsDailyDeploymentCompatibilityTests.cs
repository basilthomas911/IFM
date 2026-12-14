using NSubstitute;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyDeploymentCompatibilityTests
{
    [Theory]
    [InlineData(EsDailyDeploymentPhase.PortfolioPublished, false)]
    [InlineData(EsDailyDeploymentPhase.PortfolioPublished, true)]
    [InlineData(EsDailyDeploymentPhase.Activated, false)]
    [InlineData(EsDailyDeploymentPhase.Activated, true)]
    public async Task Explicit_owner_effect_reuses_exact_published_profiles_without_reactivating_historical_session(EsDailyDeploymentPhase phase, bool four)
    {
        var (effects, deployment, db, actors, api) = Fixture(phase, missing: false, four: four);
        var before = MessagePack.MessagePackSerializer.Serialize(deployment);
        Assert.True(await effects.VerifyMarketPermissionPreparationAsync(deployment, default));
        Assert.All(db.ReceivedCalls(), c => Assert.Equal(nameof(IConfigurationDbReadContext.GetEffectiveMarketConditionAssessmentAsync), c.GetMethodInfo().Name));
        db.ClearReceivedCalls();
        var prepared = await effects.StepAsync(deployment, default);
        Assert.Equal(deployment.Receipt with { MarketPermissionPreparationRequested = false, MarketPermissionVersion = 1 }, prepared);
        Assert.Equal(before, MessagePack.MessagePackSerializer.Serialize(deployment));
        Assert.Empty(actors.ReceivedCalls());
        Assert.All(api.ReceivedCalls(), c => Assert.Equal(nameof(IParameterSetsApi.StateAsync), c.GetMethodInfo().Name));
        Assert.All(db.ReceivedCalls(), c => Assert.Contains(c.GetMethodInfo().Name, new[] {
            nameof(IConfigurationDbReadContext.GetMarketConditionAssessmentAsync), nameof(IConfigurationDbReadContext.GetEffectiveMarketConditionAssessmentAsync) }));
    }

    [Fact]
    public async Task Readonly_preparation_verification_does_not_publish_missing_permission_or_claim_activation()
    {
        var (effects, deployment, db, actors, api) = Fixture(EsDailyDeploymentPhase.Activated, missing: true);
        Assert.False(await effects.VerifyMarketPermissionPreparationAsync(deployment, default));
        Assert.Empty(actors.ReceivedCalls());
        Assert.All(db.ReceivedCalls(), c => Assert.Equal(nameof(IConfigurationDbReadContext.GetEffectiveMarketConditionAssessmentAsync), c.GetMethodInfo().Name));
        Assert.All(api.ReceivedCalls(), c => Assert.Equal(nameof(IParameterSetsApi.StateAsync), c.GetMethodInfo().Name));
        Assert.Equal(0, deployment.Receipt.MarketPermissionVersion);
    }

    [Fact]
    public async Task Completed_archive_input_does_not_lookup_or_repair_a_deployment_or_dispatch_business_commands()
    {
        var source = Substitute.For<IEventSourceActorDbContext>(); var actors = Substitute.For<IActorService>();
        var coordinator = new EsDailySessionCoordinator(Substitute.For<IParameterSetsApi>(), actors, new(source),
            Substitute.For<IMarketSessionCalendar>(), TimeProvider.System, Substitute.For<IActorSupervisor>(), new(source, Substitute.For<IDbContextFactory>()));
        var archive = new EsDailySessionDefinition { Completed = true,
            ArchiveImport = new("fixture", "fixture", "fixture", "fixture", 1, 1, "fixture", true) };
        var method = typeof(EsDailySessionCoordinator).GetMethod("ResolveExistingSessionAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var result = await (Task<EsDailySessionDefinition>)method.Invoke(coordinator, new object?[] { archive, null, null, CancellationToken.None })!;
        Assert.Same(archive, result); Assert.Empty(source.ReceivedCalls()); Assert.Empty(actors.ReceivedCalls());
    }

    static (EsDailyDeploymentEffects Effects, EsDailyDeploymentDefinition Deployment, IConfigurationDbContext Db, IActorService Actors, IParameterSetsApi Api)
        Fixture(EsDailyDeploymentPhase phase, bool missing, bool four = false)
    {
        var api = Substitute.For<IParameterSetsApi>(); var actors = Substitute.For<IActorService>();
        var source = Substitute.For<IEventSourceActorDbContext>();
        var db = Substitute.For<IConfigurationDbContext>(); var databases = Substitute.For<IDbContextFactory>(); databases.ConfigurationDb.Returns(db);
        var count = four ? 4 : 3;
        var kinds = four ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds;
        var children = Enumerable.Range(0, count + 2).Select(_ => new ParameterVersionRef(Guid.NewGuid(), 1, "fixture", new('a', 64))).ToArray();
        var root = new EsDailyPortfolioParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1,
            Strategies = children[..count], Filter = children[count], Guard = children[count + 1] };
        var value = ParameterSetValue.From(root);
        var reference = new ParameterVersionRef(value.SetId, value.Version, value.ComponentCode, ParameterValueCodec.Hash(value));
        var version = new ParameterSetVersion(reference, "controlled compatibility fixture", "not historical trading evidence", value.SchemaVersion,
            ParameterVersionStatus.Published, "", new(2026, 11, 1), "fixture") { Parameters = value };
        api.StateAsync(reference.SetId, default).Returns(new ServiceOk<ParameterSetSnapshot>(new(reference.SetId, 1, [version], [])));
        var at = new DateTime(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
        var deployment = new EsDailyDeploymentDefinition(new(Guid.NewGuid()), 1, new() { Portfolio = root,
            Strategies = kinds.Select(EsDailyStrategyParameterSet.Create).ToArray(),
            Activation = new() { RthOpenUtc = at } }, new() { Phase = phase, Portfolio = reference, Children = children,
                MarketPermissionPreparationRequested = true, SessionRevision = 7, AssignmentRevision = 4,
                Activation = new() { RthOpenUtc = at.AddYears(-1) } }, []);
        foreach (var kind in kinds)
        {
            var expected = EsDailyMarketPermission.Create(new(reference.SetId, reference.Version, reference.ComponentCode, reference.PayloadSha256), EsDailyPolicyIds.For(kind));
            var published = new ResolvedMarketConditionAssessmentParameterSet(expected, MarketConditionAssessmentHash.Parameters(expected), at.AddDays(-2), ConfigurationParameterSetStatus.Published);
            db.GetMarketConditionAssessmentAsync(expected.ParameterSetId, expected.Version, default).Returns(published);
            db.GetEffectiveMarketConditionAssessmentAsync(at, expected.MarketProfileId, "ES", TimeFrameType.Daily, default).Returns(missing ? null : published);
        }
        var publisher = new EsDailyExecutionCatalogPublisher(databases, Substitute.For<IReferenceCommandApi>(), Substitute.For<IInstrumentDefinitionStore>(), NullLogger<EsDailyExecutionCatalogPublisher>.Instance);
        return (new(api, actors, source, new(source), Substitute.For<IMarketSessionCalendar>(), Substitute.For<IEsDailySessionAdmission>(), publisher), deployment, db, actors, api);
    }
}
